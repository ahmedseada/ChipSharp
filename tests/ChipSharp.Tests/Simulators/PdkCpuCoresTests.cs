using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's Padauk CPU on each of its cores (<see cref="Pdk14Cpu"/> with <see cref="PdkCore"/> PDK13, PDK14, PDK15):
/// <see cref="Pdk14CpuTests"/>'s cases written once as operations and encoded for each core by
/// <see cref="PdkCore.Encode"/>, so that each core gives the same A, FLAG, RAM, PC and cycles (an instruction a core lacks
/// is left out there); every operation's cycles; the PDK15's own table reads, nmov and swap m; and the CPU's errors.
/// </summary>
public sealed class PdkCpuCoresTests
{
    private const byte Z = Pdk14Cpu.Z, C = Pdk14Cpu.C, AC = Pdk14Cpu.AC, OV = Pdk14Cpu.OV;

    /// <summary>Where the tests' stack starts: inside the PDK13's 64 bytes, as everything here.</summary>
    private const byte Stack = 0x30;

    public static TheoryData<int> Cores => new() { 13, 14, 15 };

    private sealed class PlainIo : IPdk14Io
    {
        public readonly byte[] Registers = new byte[128];

        public ushort Timer16 { get; set; }

        public bool WatchdogReset { get; private set; }

        public byte Read(int address) => Registers[address];

        public void Write(int address, byte value) => Registers[address] = value;

        public void ResetWatchdog() => WatchdogReset = true;
    }

    private static PdkCore Core(int number) => PdkCore.All.Single(core => core.Number == number);

    /// <summary>A CPU of <paramref name="number"/>'s core, its whole program memory and RAM, these instructions from word 0.</summary>
    private static (Pdk14Cpu Cpu, PlainIo Io) Cpu(int number, params (PdkOp Op, int Operand, int Bit)[] program)
    {
        var core = Core(number);
        var rom = new ushort[core.ProgramWords];
        for (var i = 0; i < program.Length; i++)
        {
            rom[i] = core.Encode(program[i].Op, program[i].Operand, program[i].Bit);
        }

        var io = new PlainIo();
        return (new Pdk14Cpu(rom, new byte[core.RamBytes], io, core) { Sp = Stack }, io);
    }

    private static (PdkOp, int, int) I(PdkOp op, int operand = 0, int bit = 0) => (op, operand, bit);

    [Theory]
    [MemberData(nameof(Cores))]
    public void The_alu_sets_the_same_flags_on_every_core(int number)
    {
        (PdkOp Op, int K, byte A, bool Carry, byte Result, int Flags)[] cases =
        [
            (PdkOp.AddAK, 0x01, 0x7F, false, 0x80, AC | OV),
            (PdkOp.AddAK, 0x01, 0xFF, false, 0x00, Z | C | AC),
            (PdkOp.AddAK, 0x80, 0x80, false, 0x00, Z | C | OV),
            (PdkOp.AddAK, 0x10, 0x05, false, 0x15, 0),
            (PdkOp.SubAK, 0x01, 0x00, false, 0xFF, C | AC),
            (PdkOp.SubAK, 0x01, 0x80, false, 0x7F, AC | OV),
            (PdkOp.SubAK, 0x10, 0x10, false, 0x00, Z),
            (PdkOp.AddcA, 0, 0xFF, true, 0x00, Z | C | AC),
            (PdkOp.SubcA, 0, 0x00, true, 0xFF, C | AC),
            (PdkOp.SubcA, 0, 0x05, false, 0x05, 0),
            (PdkOp.AndAK, 0x0F, 0xF0, true, 0x00, Z | C),
            (PdkOp.OrAK, 0x80, 0x01, false, 0x81, 0),
            (PdkOp.XorAK, 0xFF, 0xFF, false, 0x00, Z),
        ];
        foreach (var (op, k, a, carry, result, flags) in cases)
        {
            var (cpu, _) = Cpu(number, I(op, k));
            cpu.A = a;
            cpu.Flags = carry ? C : (byte)0;

            Assert.Equal(1, cpu.Step());

            Assert.True((result, flags) == (cpu.A, cpu.Flags), $"PDK{number} {PdkCore.Mnemonic(op)} 0x{k:x2} on 0x{a:x2}");
        }
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Memory_operations_read_and_write_RAM_on_every_core(int number)
    {
        var (cpu, _) = Cpu(number, I(PdkOp.MovAK, 5), I(PdkOp.AddMA, 0x20), I(PdkOp.SubAM, 0x20), I(PdkOp.AddcM, 0x21),
            I(PdkOp.XchM, 0x22), I(PdkOp.MovMA, 0x23), I(PdkOp.MovAM, 0x23), I(PdkOp.ClearM, 0x23), I(PdkOp.IncM, 0x24),
            I(PdkOp.DecM, 0x24));
        cpu.Ram[0x20] = 10;
        cpu.Ram[0x21] = 0xFF;
        cpu.Ram[0x22] = 0x77;

        cpu.Step();
        cpu.Step();
        Assert.Equal(15, cpu.Ram[0x20]);
        cpu.Step();
        Assert.Equal((0xF6, C | AC), (cpu.A, cpu.Flags));
        cpu.Step();
        Assert.Equal((0x00, Z | C | AC), (cpu.Ram[0x21], cpu.Flags));
        cpu.Step();
        Assert.Equal((0x77, 0xF6), (cpu.A, cpu.Ram[0x22]));
        cpu.Step();
        cpu.Step();
        Assert.Equal((0x77, 0x77, 0), (cpu.Ram[0x23], cpu.A, cpu.Flags & Z));
        cpu.Step();
        Assert.Equal(0, cpu.Ram[0x23]);
        cpu.Step();
        cpu.Step();
        Assert.Equal((0, (int)Z), (cpu.Ram[0x24], cpu.Flags & Z));
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void A_skip_skips_the_next_instruction_in_2_cycles_on_every_core(int number)
    {
        (PdkOp Op, int K, byte A, bool Skips)[] cases =
        [
            (PdkOp.CeqsnAK, 5, 5, true), (PdkOp.CeqsnAK, 5, 6, false), (PdkOp.CneqsnAK, 5, 6, true), (PdkOp.CneqsnAK, 5, 5, false),
            (PdkOp.IzsnA, 0, 0xFF, true), (PdkOp.DzsnA, 0, 0x02, false), (PdkOp.DzsnA, 0, 0x01, true),
        ];
        foreach (var (op, k, a, skips) in cases.Where(item => Core(number).Has(item.Op)))
        {
            var (cpu, _) = Cpu(number, I(op, k), I(PdkOp.Nop), I(PdkOp.Nop));
            cpu.A = a;

            var cycles = cpu.Step();

            Assert.True((skips ? 2 : 1, skips ? 2 : 1) == (cpu.Pc, cycles), $"PDK{number} {PdkCore.Mnemonic(op)} on 0x{a:x2}");
        }
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Bit_tests_and_sets_of_memory_and_io_on_every_core(int number)
    {
        // set1 0x0f.3; t1sn 0x0f.3 (skips); nop; set0 0x0f.3; t0sn 0x0f.3 (skips); nop; set1.io 0x05.7; t0sn.io 0x05.7
        var (cpu, io) = Cpu(number, I(PdkOp.Set1M, 0x0F, 3), I(PdkOp.T1snM, 0x0F, 3), I(PdkOp.Nop), I(PdkOp.Set0M, 0x0F, 3),
            I(PdkOp.T0snM, 0x0F, 3), I(PdkOp.Nop), I(PdkOp.Set1Io, 0x05, 7), I(PdkOp.T0snIo, 0x05, 7));

        cpu.Step();
        Assert.Equal(0x08, cpu.Ram[0x0F]);
        cpu.Step();
        Assert.Equal(3, cpu.Pc);
        cpu.Step();
        Assert.Equal(0, cpu.Ram[0x0F]);
        cpu.Step();
        Assert.Equal(6, cpu.Pc);
        cpu.Step();
        Assert.Equal(0x80, io.Registers[5]);
        cpu.Step();
        Assert.Equal(8, cpu.Pc);
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Shifts_and_the_rest_of_A_on_every_core(int number)
    {
        (PdkOp Op, byte A, bool Carry, byte Result, bool CarryAfter)[] cases =
        [
            (PdkOp.SrA, 0x81, false, 0x40, true), (PdkOp.SlA, 0x81, false, 0x02, true), (PdkOp.SrcA, 0x02, true, 0x81, false),
            (PdkOp.SlcA, 0x80, true, 0x01, true), (PdkOp.SwapA, 0x12, false, 0x21, false), (PdkOp.NotA, 0x0F, false, 0xF0, false),
            (PdkOp.NegA, 0x01, false, 0xFF, false),
        ];
        foreach (var (op, a, carry, result, carryAfter) in cases)
        {
            var (cpu, _) = Cpu(number, I(op));
            cpu.A = a;
            cpu.Flags = carry ? C : (byte)0;

            cpu.Step();

            Assert.True((result, carryAfter) == (cpu.A, (cpu.Flags & C) != 0), $"PDK{number} {PdkCore.Mnemonic(op)}");
        }
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Call_ret_and_ret_k_use_the_stack_upwards_on_every_core(int number)
    {
        var core = Core(number);
        var (cpu, _) = Cpu(number, I(PdkOp.Call, 0x100));
        cpu.Rom[0x100] = core.Encode(PdkOp.Call, 0x200);
        cpu.Rom[0x101] = core.Encode(PdkOp.Ret);
        cpu.Rom[0x200] = core.Encode(PdkOp.RetK, 0x42);

        Assert.Equal(2, cpu.Step());
        Assert.Equal((0x100, Stack + 2, 0x01, 0x00), (cpu.Pc, cpu.Sp, cpu.Ram[Stack], cpu.Ram[Stack + 1]));
        Assert.Equal(2, cpu.Step());
        Assert.Equal((0x200, Stack + 4, 0x01, 0x01), (cpu.Pc, cpu.Sp, cpu.Ram[Stack + 2], cpu.Ram[Stack + 3]));
        Assert.Equal(2, cpu.Step());
        Assert.Equal((0x101, Stack + 2, 0x42), (cpu.Pc, cpu.Sp, cpu.A));
        Assert.Equal(2, cpu.Step());
        Assert.Equal((0x001, Stack), (cpu.Pc, (int)cpu.Sp));
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Pushaf_puts_A_then_FLAG_and_popaf_takes_them_back_on_every_core(int number)
    {
        var (cpu, _) = Cpu(number, I(PdkOp.Pushaf), I(PdkOp.MovAK, 0), I(PdkOp.Popaf));
        cpu.A = 0x5A;
        cpu.Flags = C | OV;

        cpu.Step();
        Assert.Equal((0x5A, C | OV, Stack + 2), (cpu.Ram[Stack], cpu.Ram[Stack + 1], cpu.Sp));
        cpu.Step();
        cpu.Flags = 0;
        cpu.Step();
        Assert.Equal((0x5A, C | OV, (int)Stack), (cpu.A, cpu.Flags, (int)cpu.Sp));
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Idxm_ldt16_and_stt16_reach_RAM_through_their_word_on_every_core(int number)
    {
        var (cpu, io) = Cpu(number, I(PdkOp.IdxmMA, 0x10), I(PdkOp.IdxmAM, 0x12), I(PdkOp.Stt16, 0x14), I(PdkOp.Ldt16, 0x16));
        cpu.Ram[0x10] = 0x20;
        cpu.Ram[0x12] = 0x21;
        cpu.Ram[0x21] = 0x99;
        cpu.Ram[0x14] = 0x34;
        cpu.Ram[0x15] = 0x12;
        cpu.A = 0x77;

        Assert.Equal(2, cpu.Step());
        Assert.Equal(0x77, cpu.Ram[0x20]);
        Assert.Equal(2, cpu.Step());
        Assert.Equal(0x99, cpu.A);
        Assert.Equal(1, cpu.Step());
        Assert.Equal(0x1234, io.Timer16);
        io.Timer16 = 0xBEEF;
        Assert.Equal(1, cpu.Step());
        Assert.Equal((0xEF, 0xBE), (cpu.Ram[0x16], cpu.Ram[0x17]));
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Pcadd_jumps_from_its_own_address_by_A_on_every_core(int number)
    {
        var (cpu, _) = Cpu(number, I(PdkOp.Nop), I(PdkOp.PcaddA));
        cpu.Pc = 1;
        cpu.A = 3;

        Assert.Equal(2, cpu.Step());

        Assert.Equal(4, cpu.Pc);
    }

    [Theory]
    [InlineData(14)]
    [InlineData(15)]
    public void Swapc_exchanges_an_io_bit_with_C_on_the_cores_that_have_it(int number)
    {
        var (cpu, io) = Cpu(number, I(PdkOp.SwapcIo, 0x05, 3));
        io.Registers[5] = 0x08;
        cpu.Flags = 0;

        Assert.Equal(1, cpu.Step());

        Assert.Equal((0x00, C), (io.Registers[5], cpu.Flags));
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void The_interrupt_pushes_the_pc_jumps_to_0x10_and_reti_turns_interrupts_back_on_on_every_core(int number)
    {
        var (cpu, _) = Cpu(number, I(PdkOp.Engint), I(PdkOp.Nop));
        cpu.Rom[0x10] = Core(number).Encode(PdkOp.Reti);

        cpu.Step();
        Assert.True(cpu.InterruptsEnabled);
        Assert.Equal(2, cpu.Interrupt());
        Assert.Equal((0x10, false, Stack + 2), (cpu.Pc, cpu.InterruptsEnabled, cpu.Sp));
        Assert.Equal(2, cpu.Step());
        Assert.Equal((1, true, Stack), (cpu.Pc, cpu.InterruptsEnabled, (int)cpu.Sp));
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Flag_and_sp_are_io_registers_and_the_stack_starts_where_the_program_first_puts_SP(int number)
    {
        // mov a, #0x0f; mov.io flag, a; mov a, #0x20; mov.io sp, a; mov.io a, sp; mov a, #0x24; mov.io sp, a
        var (cpu, _) = Cpu(number, I(PdkOp.MovAK, 0x0F), I(PdkOp.MovIoA, Pdk14Cpu.FlagAddress), I(PdkOp.MovAK, 0x20),
            I(PdkOp.MovIoA, Pdk14Cpu.SpAddress), I(PdkOp.MovAIo, Pdk14Cpu.SpAddress), I(PdkOp.MovAK, 0x24),
            I(PdkOp.MovIoA, Pdk14Cpu.SpAddress));

        cpu.Step();
        cpu.Step();
        Assert.Equal(0x0F, cpu.Flags);
        Assert.Null(cpu.StackStart); // Sp set from outside is not the program's
        cpu.Step();
        cpu.Step();
        Assert.Equal((byte?)0x20, cpu.StackStart);
        cpu.Step();
        Assert.Equal((0x20, 0x20), (cpu.Sp, cpu.A));
        cpu.Step();
        cpu.Step();
        Assert.Equal((0x24, (byte?)0x20), (cpu.Sp, cpu.StackStart)); // the first write only
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Sleep_reset_and_wdreset_on_every_core(int number)
    {
        var (cpu, io) = Cpu(number, I(PdkOp.Stopsys), I(PdkOp.Stopexe), I(PdkOp.Wdreset), I(PdkOp.Reset));

        cpu.Step();
        Assert.Equal(Pdk14Sleep.StopSys, cpu.Sleep);
        cpu.Step();
        Assert.Equal(Pdk14Sleep.StopExe, cpu.Sleep);
        cpu.Step();
        cpu.Step();
        Assert.True(io.WatchdogReset);
        Assert.True(cpu.ResetRequested);
    }

    /// <summary>
    /// Every operation of each core, once: 2 cycles for goto, call, ret, ret k, reti, pcadd, idxm, ldsptl/ldspth,
    /// ldtabl/ldtabh and a skip that skips; 1 for the rest; and the interrupt 2 (the test above).
    /// </summary>
    [Theory]
    [MemberData(nameof(Cores))]
    public void Each_operation_takes_its_datasheet_cycles_on_every_core(int number)
    {
        PdkOp[] two =
        [
            PdkOp.Goto, PdkOp.Call, PdkOp.Ret, PdkOp.RetK, PdkOp.Reti, PdkOp.PcaddA, PdkOp.IdxmMA, PdkOp.IdxmAM, PdkOp.Ldsptl,
            PdkOp.Ldspth, PdkOp.Ldtabl, PdkOp.Ldtabh,
        ];
        PdkOp[] skips =
        [
            PdkOp.IzsnA, PdkOp.DzsnA, PdkOp.IzsnM, PdkOp.DzsnM, PdkOp.CeqsnAM, PdkOp.CneqsnAM, PdkOp.CeqsnAK, PdkOp.CneqsnAK,
            PdkOp.T0snIo, PdkOp.T1snIo, PdkOp.T0snM, PdkOp.T1snM,
        ];
        foreach (var op in Core(number).Operations.Distinct())
        {
            // an operand its field takes: 0x20 for goto and call, else 0x10, 0x0f (a PDK13 bit instruction on RAM) or none
            var operand = op is PdkOp.Goto or PdkOp.Call ? 0x20
                : new[] { 0x10, 0x0F, 0x00 }.First(value => Encodes(Core(number), op, value));
            var (cpu, _) = Cpu(number, I(op, operand));
            cpu.Ram[0x10] = 0x18;               // idxm's pointer, and ldtabl's word address (0x0018)
            cpu.Ram[Stack - 2] = 0x05;          // what ret, reti and popaf take
            cpu.Ram[Stack] = 0x08;              // ldsptl's word address (0x0008)

            var cycles = cpu.Step();

            var expected = two.Contains(op) ? 2 : skips.Contains(op) ? (cpu.Pc == 2 ? 2 : 1) : 1;
            Assert.True(expected == cycles, $"PDK{number} {PdkCore.Mnemonic(op)}: {cycles} cycles");
        }
    }

    [Theory]
    [MemberData(nameof(Cores))]
    public void Ldsptl_and_ldspth_read_the_program_word_whose_address_the_stack_holds(int number)
    {
        var (cpu, _) = Cpu(number, I(PdkOp.Ldsptl), I(PdkOp.Ldspth));
        cpu.Rom[0x123] = 0x1A7E;
        cpu.Ram[Stack] = 0x23;
        cpu.Ram[Stack + 1] = 0x01;

        Assert.Equal(2, cpu.Step());
        Assert.Equal(0x7E, cpu.A);
        Assert.Equal(2, cpu.Step());
        Assert.Equal(0x1A, cpu.A);
    }

    [Fact]
    public void The_PDK15s_ldtabl_and_ldtabh_read_the_program_word_whose_address_RAM_holds()
    {
        var (cpu, _) = Cpu(15, I(PdkOp.Ldtabl, 0x10), I(PdkOp.Ldtabh, 0x10));
        cpu.Rom[0x123] = 0x5A7E;
        cpu.Ram[0x10] = 0x23;
        cpu.Ram[0x11] = 0x01;

        Assert.Equal(2, cpu.Step());
        Assert.Equal(0x7E, cpu.A);
        Assert.Equal(2, cpu.Step());
        Assert.Equal(0x5A, cpu.A);
    }

    [Fact]
    public void The_PDK15s_nmov_negates_into_A_or_RAM_with_Z_and_swap_m_leaves_the_flags()
    {
        var (cpu, _) = Cpu(15, I(PdkOp.NmovAM, 0x40), I(PdkOp.NmovAM, 0x41), I(PdkOp.NmovMA, 0x42), I(PdkOp.SwapM, 0x43));
        cpu.Ram[0x40] = 0x01;
        cpu.Ram[0x41] = 0x00;
        cpu.Ram[0x43] = 0x12;

        cpu.Step(); // a <- -m
        Assert.Equal((0xFF, 0), (cpu.A, cpu.Flags & Z));
        cpu.Step();
        Assert.Equal((0x00, (int)Z), (cpu.A, cpu.Flags & Z));
        cpu.A = 0x05;
        cpu.Step(); // m <- -a
        Assert.Equal((0xFB, 0), (cpu.Ram[0x42], cpu.Flags & Z));
        cpu.Flags = C | OV;
        cpu.Step();
        Assert.Equal((0x21, C | OV), (cpu.Ram[0x43], cpu.Flags));
    }

    [Fact]
    public void Program_memory_must_be_2_to_the_n_words_at_most_the_cores()
    {
        var io = new PlainIo();

        Assert.StartsWith("A PDK13 core has 2^n words of program memory, at most 1024.",
            Assert.Throws<ArgumentException>(() => new Pdk14Cpu(new ushort[2048], new byte[64], io, PdkCore.Pdk13)).Message,
            StringComparison.Ordinal);
        Assert.StartsWith("A PDK15 core has 2^n words of program memory, at most 4096.",
            Assert.Throws<ArgumentException>(() => new Pdk14Cpu(new ushort[3072], new byte[256], io, PdkCore.Pdk15)).Message,
            StringComparison.Ordinal);
        Assert.Same(PdkCore.Pdk14, new Pdk14Cpu(new ushort[2048], new byte[128], io).Core);
    }

    [Fact]
    public void An_instruction_the_core_does_not_have_or_the_chip_may_not_have_stops_the_run_and_says_which()
    {
        var (cpu, _) = Cpu(15);
        cpu.Rom[0] = 0x0300;
        var unknown = Assert.Throws<ProgramFault>(() => cpu.Step());
        var xor = PdkCore.Pdk15.Encode(PdkOp.XorIoA, 0x10);
        var rom = new ushort[4096];
        rom[0] = xor;
        var chip = new Pdk14Cpu(rom, new byte[256], new PlainIo(), PdkCore.Pdk15,
            new Dictionary<PdkOp, string> { [PdkOp.XorIoA] = "the reason" });

        var refused = Assert.Throws<ProgramFault>(() => chip.Step());

        Assert.Equal("the program ran an instruction the PDK15 core does not have, 0x0300, at pc 0x000", unknown.Message);
        Assert.Equal(0x0090, xor);
        Assert.Equal("the program ran xor io, a (0x0090) at pc 0x000: the reason", refused.Message);
        // the same word on a CPU of the core without the chip's list runs
        var other = new Pdk14Cpu(rom, new byte[256], new PlainIo(), PdkCore.Pdk15);
        Assert.Equal(1, other.Step());
    }

    private static bool Encodes(PdkCore core, PdkOp op, int operand)
    {
        try
        {
            core.Encode(op, operand);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
