using ChipSharp.Chips;
using ChipSharp.Image.Esp;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32c3;
using ChipSharp.Simulators.Esp32c5;
using ChipSharp.Simulators.RiscV;
using ChipSharp.Tests.Esp32c3;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// The ESP32-C3 in chipsim: the RISC-V core's C3 model (the C6's PLIC trap model: mtvec vectored and 256-byte aligned,
/// mcause the line; no mie or mip, whose csr is an illegal instruction, and no A), INTC (the C6's PLIC_MX registers at 0x104
/// in the interrupt matrix), the C3-layout GPIO (OUT_SEL's simple output 128, IN_SEL's matrix bit 6), the 62-source
/// interrupt matrix, SRAM1 on both buses (the same bytes, 0x700000 apart; no fetch from the data bus, no byte through the
/// instruction bus), SYSTEM's peripheral clocks, the ROM's addresses and the image's chip ID 5; and programs ChipSharp builds
/// for the SuperMini, whose start-up and runtime set those up: the vector table at mtvec | 1, the lines the runtime uses
/// enabled in INTC alone, the CPU on the crystal, the watchdogs stopped, the end at the halt and the failure at ebreak. The
/// simulator's addresses are the C3's SVD's and its chip file's.
/// </summary>
public sealed class Esp32c3SimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A bus of 64 KB of RAM at 0x4038_0000, for the core alone.</summary>
    private sealed class Ram : IRiscVBus
    {
        private readonly byte[] _bytes = new byte[0x10000];

        public uint Fetch(uint address) => Read(address, 4);

        public uint Read(uint address, int size)
        {
            var offset = address - 0x4038_0000;
            if (offset + size > _bytes.Length)
            {
                throw new RiscVAccessFault(address);
            }

            uint value = 0;
            for (var b = 0; b < size; b++)
            {
                value |= (uint)_bytes[offset + b] << (8 * b);
            }

            return value;
        }

        public void Write(uint address, int size, uint value)
        {
            var offset = address - 0x4038_0000;
            for (var b = 0; b < size; b++)
            {
                _bytes[offset + b] = (byte)(value >> (8 * b));
            }
        }

        public int AccessCycles(uint address) => 0;
    }

    [Fact]
    public void The_C3_core_traps_through_its_vectored_mtvec_and_has_no_mie_no_mip_and_no_A()
    {
        var ram = new Ram();
        var cpu = new RiscVCpu(ram, RiscVCore.Esp32c3) { Pc = 0x4038_0000 };

        Assert.False(RiscVCore.Esp32c3.HasMie);
        Assert.True(RiscVCore.Esp32c6.HasMie);
        Assert.Equal(1u, cpu.Mtvec);                            // mode 1 from reset
        cpu.Mtvec = 0x4038_0145;
        Assert.Equal(0x4038_0101u, cpu.Mtvec);                  // the base 256-byte aligned, the mode hardwired to 1
        cpu.Mstatus = RiscVCpu.MstatusMie;
        cpu.TakeVectoredInterrupt(17);
        Assert.Equal(0x4038_0100u + 4 * 17, cpu.Pc);            // the table's entry for line 17
        Assert.Equal(0x8000_0011u, cpu.Mcause);
        Assert.Equal(0x4038_0000u, cpu.Mepc);
        Assert.False(cpu.InterruptsEnabled);

        // csrs mie, a0: illegal on the C3 (no mie); csrr a1, mip: illegal; amoadd.w a0, a1, (a2): illegal (no A)
        uint[] code = [0x3045_2073, 0x3440_25F3, 0x00B6_252F];
        for (var i = 0; i < code.Length; i++)
        {
            ram.Write(0x4038_0200 + 4 * (uint)i, 4, code[i]);
            cpu.Pc = 0x4038_0200 + 4 * (uint)i;
            cpu.Step();
            Assert.Equal(0x4038_0100u, cpu.Pc);                 // each goes to the table's base: an exception
            Assert.Equal((uint)RiscVCpu.IllegalInstruction, cpu.Mcause);
        }
    }

    [Fact]
    public void INTC_is_the_C6s_controller_at_0x104_in_the_interrupt_matrix_and_takes_a_line_without_mie()
    {
        var c3 = new Esp32c3Chip(new Esp32c5Image { Segments = [], Entry = Esp32c3Map.IramStart, Format = "ELF" });
        var matrix = Esp32c3Map.InterruptMatrix;

        // CPU_INT_ENABLE 0x104, TYPE 0x108, PRI_n 0x114 + 4n, THRESH 0x194 (interrupt_core0_reg.h)
        c3.Write(matrix + 0x104, 4, 1u << 16);
        c3.Write(matrix + 0x114 + 4 * 16, 4, 1);
        c3.Write(matrix + 0x194, 4, 1);
        Assert.Equal(1u << 16, c3.Intc.Enabled);
        Assert.Equal((1u, 1u), (c3.Intc.Priority(16), c3.Intc.Threshold));
        Assert.Equal(1u << 16, c3.Read(matrix + 0x104, 4));
        Assert.Equal(1u, c3.Read(matrix + 0x114 + 4 * 16, 4));

        // a source's map register at 4 × the source; the line asks while the source does, and the core takes it with
        // nothing of its own to set: FROM_CPU_INTR0 (SYSTEM's CPU_INTR_FROM_CPU_0, source 50) routed to line 16
        c3.Write(matrix + 4 * Esp32c3Map.FromCpu0Source, 4, 16);
        c3.Write(Esp32c3Map.System + 0x28, 4, 1);
        c3.Write(Esp32c3Map.IramStart + 0x1000, 4, 0x0000_006F);   // j . : something to run until the line is taken
        c3.Write(Esp32c3Map.IramStart + 4 * 16, 4, 0x0000_006F);   // and j . at the table's entry for line 16
        c3.Cpu.Pc = Esp32c3Map.IramStart + 0x1000;
        c3.Cpu.Mstatus = RiscVCpu.MstatusMie;
        c3.Cpu.Mtvec = 0x4038_0000;
        c3.Run(SimulatedChip.TicksPerSecond / 1_000_000);
        Assert.Equal(0x8000_0010u, c3.Cpu.Mcause);
        Assert.Equal(0x4038_0000u + 4 * 16, c3.Cpu.Pc);
        Assert.Equal(1u << 16, c3.Read(matrix + 0x110, 4));    // CPU_INT_EIP_STATUS: line 16 asks
        Assert.Equal(1u << (Esp32c3Map.FromCpu0Source - 32), c3.Read(matrix + 0xFC, 4)); // INTR_STATUS_1
    }

    [Fact]
    public void SRAM1_is_one_memory_on_both_buses_fetched_from_the_instruction_bus_and_bytes_from_the_data_bus()
    {
        var c3 = new Esp32c3Chip(new Esp32c5Image { Segments = [], Entry = Esp32c3Map.IramStart, Format = "ELF" });

        c3.Write(Esp32c3Map.DramStart + 0x100, 4, 0x1234_5678);
        Assert.Equal(0x1234_5678u, c3.Fetch(Esp32c3Map.IramStart + 0x100));
        Assert.Equal(0x1234_5678u, c3.Read(Esp32c3Map.IramStart + 0x100, 4)); // a word through the instruction bus
        Assert.Equal(0x56u, c3.Read(Esp32c3Map.DramStart + 0x101, 1));
        Assert.Throws<RiscVAccessFault>(() => c3.Read(Esp32c3Map.IramStart + 0x101, 1));
        Assert.Throws<RiscVAccessFault>(() => c3.Fetch(Esp32c3Map.DramStart + 0x100));
        Assert.Throws<RiscVAccessFault>(() => c3.Read(0x4037_C000, 4)); // the instruction cache, not RAM
        Assert.Equal(Esp32c3Map.IramDramOffset, 0x70_0000u);
    }

    [Fact]
    public void The_simulators_addresses_and_sources_are_the_C3s_SVDs_and_chip_files()
    {
        var svd = Svd.Read(Path.Combine(Repository.Root, "chips", "svd", "esp32c3.svd"));
        foreach (var (name, address) in Esp32c3Map.Peripherals)
        {
            var peripheral = svd.Peripherals.Single(p => p.Name == name);
            Assert.True(peripheral.Base == address, $"{name}: the simulator has 0x{address:x8}, the SVD 0x{peripheral.Base:x8}");
        }

        foreach (var (name, source) in Esp32c3Map.Interrupts)
        {
            Assert.True(svd.Interrupts.First(i => i.Name == name).Number == source, name);
        }

        var chip = ChipCatalog.Read(Path.Combine(Repository.Root, "chips", "esp32c3.json"));
        Assert.Equal((ulong)Esp32c3Map.InterruptMatrix + 4 * Esp32c3Map.Uart0Source, chip.Register("INTERRUPT_CORE0_UART_INTR_MAP")!.Address);
        Assert.Equal((ulong)Esp32c3Map.InterruptMatrix + Esp32c3Map.IntcOffset, chip.Register("INTERRUPT_CORE0_CPU_INT_ENABLE")!.Address);
        Assert.Equal((ulong)Esp32c3Map.InterruptMatrix + Esp32c3Map.IntcOffset + EspCpuInterrupts.ThresholdOffset,
            chip.Register("INTERRUPT_CORE0_CPU_INT_THRESH")!.Address);
        Assert.Equal((ulong)Esp32c3Map.SourceCount, chip.Constants.Single(c => c.Name == "INTERRUPT_SOURCES").Value);
        var iram = chip.Memory.Single(m => m.Name == "iram");
        var dram = chip.Memory.Single(m => m.Name == "dram");
        Assert.Equal(((ulong)Esp32c3Map.IramStart, (ulong)Esp32c3Map.IramEnd), (iram.Origin, iram.Origin + iram.Size));
        Assert.Equal(((ulong)Esp32c3Map.DramStart, (ulong)Esp32c3Map.DramEnd), (dram.Origin, dram.Origin + dram.Size));
        Assert.Equal(EspCpuInterrupts.Lines, (int)Esp32c3Build.Board.Settings["vectors"]!);
        Assert.InRange(Esp32c3Map.RomStack, chip.Constants.Single(c => c.Name == "ROM_RESERVED_START").Value, Esp32c3Map.DramEnd);

        // the GPIO block's registers at the C6's offsets: a chip's OUT_SEL of each pin reads the simple output, 128, from
        // reset; a pin's input selection (its matrix bit 6) and its pad register keep what is written at the chip file's
        // addresses; the SYSTEM clock register reads its reset value
        var c3 = new Esp32c3Chip(new Esp32c5Image { Segments = [], Entry = Esp32c3Map.IramStart, Format = "ELF" });
        var outSel = (uint)chip.Register("GPIO_FUNC0_OUT_SEL_CFG")!.Address;
        Assert.Equal(chip.Register("GPIO_FUNC0_OUT_SEL_CFG")!.Reset, (ulong)c3.Read(outSel + 4 * 21, 4));
        Assert.Equal(128ul, chip.Register("GPIO_FUNC0_OUT_SEL_CFG")!.Reset);
        var inSel = (uint)chip.Register("GPIO_FUNC0_IN_SEL_CFG")!.Address;
        c3.Write(inSel + 4 * 64, 4, 0x40 | 7);
        Assert.Equal(0x47u, c3.Read(inSel + 4 * 64, 4));
        var pin = (uint)chip.Register("GPIO_PIN0")!.Address;
        c3.Write(pin + 4 * 9, 4, 1u << 13);
        Assert.Equal(1u << 13, c3.Read(pin + 4 * 9, 4) & (1u << 13));
        Assert.Equal(chip.Register("SYSTEM_PERIP_CLK_EN0")!.Reset, (ulong)c3.Read((uint)chip.Register("SYSTEM_PERIP_CLK_EN0")!.Address, 4));
        Assert.Equal(chip.Register("GPIO_REG_DATE")!.Reset, (ulong)c3.Read((uint)chip.Register("GPIO_REG_DATE")!.Address, 4));
        Assert.Equal(0x0200_7210u, c3.Read(Esp32c3Map.InterruptMatrix + 0x7FC, 4));
    }

    [Fact]
    public void An_image_for_another_chip_is_refused_and_the_C3s_loads()
    {
        var path = Path.Combine(_scratch, "c6.bin");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(path, new EspImage { Entry = 0x4080_0000, ChipId = 13, Segments = [new EspSegment(0x4080_0000, new byte[16])] }.Write());
        var c3 = Path.Combine(_scratch, "c3.bin");
        File.WriteAllBytes(c3, new EspImage
        {
            Entry = 0x4038_0000, ChipId = 5, Segments = [new EspSegment(0x3FC8_1000, new byte[16]), new EspSegment(0x4038_0000, new byte[16])],
        }.Write());

        Assert.Contains("chip ID 13, not the ESP32-C3's (5)", Assert.Throws<ImageException>(() => Esp32c3Chip.Load(path)).Message);
        Assert.Equal(0x4038_0000, Esp32c3Chip.Load(c3).ProgramCounter);
    }

    [Esp32c5Fact]
    public void A_C_sharp_programs_start_up_sets_the_vector_table_and_the_lines_in_INTC_alone_and_runs_to_its_end()
    {
        var ended = Esp32c3Build.Build("""
            using ChipSharp.Hardware;
            class Program
            {
                static int Main()
                {
                    Pin.Output(10);
                    Pin.Write(10, true);
                    Timing.DelayMilliseconds(5);
                    int sum = 0;
                    for (int i = 0; i < 100; i++) sum += i;
                    return sum == 4950 ? 0 : 1;
                }
            }
            """, "ended", Path.Combine(_scratch, "ended"));
        var failed = Esp32c3Build.Build("""
            using System;
            class Program { static int Main() { Span<int> values = stackalloc int[3]; int i = 3; return values[i]; } }
            """, "failed", Path.Combine(_scratch, "failed"));

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32c3", Image = ended.Elf, Milliseconds = 2000 });

        // past the watchdogs' times: the start-up stopped them, and the program ended after its delay
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
        Assert.InRange(run.Times("stopped:")[0], 5, 6);
        Assert.Contains(run.Pins, p => p is { Pin: "GPIO10", State: "high" });
        Assert.DoesNotContain(run.Lines, line => line.Contains("CPU clock", StringComparison.Ordinal)); // 40 MHz, as the ROM left it
        var chip = (Esp32c3Chip)run.Chip;
        Assert.Equal(0u, chip.Read(ended.File.Symbols["chipsharp_exit_code"], 4));
        Assert.Equal(ended.File.Symbols["chipsharp_vector_table"] | 1, chip.Cpu.Mtvec);
        Assert.Equal(0u, ended.File.Symbols["chipsharp_vector_table"] % 256);
        // the delays' line, 16: SYSTIMER_TARGET0 routed to it, enabled in INTC, priority 1, threshold 1; and the CPU on the
        // crystal undivided (SYSCLK_CONF's PRE_DIV_CNT 0, SOC_CLK_SEL 0)
        Assert.Equal(16u, chip.Read(Esp32c3Map.InterruptMatrix + 4 * Esp32c3Map.SystimerTarget0Source, 4));
        Assert.NotEqual(0u, chip.Intc.Enabled & (1u << 16));
        Assert.Equal((1u, 1u), (chip.Intc.Priority(16), chip.Intc.Threshold));
        Assert.Equal(0u, chip.Read(Esp32c3Map.System + 0x58, 4) & 0xFFF);
        Assert.Equal(40_000_000, chip.CpuHertz);
        // the pin is the simple GPIO output, 128, on the C3
        Assert.Equal(128u, chip.Read(Esp32c3Map.Gpio + 0x554 + 4 * 10, 4)); // GPIO_FUNC10_OUT_SEL_CFG

        run = Simulation.Run(new SimulationOptions { Chip = "esp32c3", Image = failed.Elf, Milliseconds = 100 });
        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.StartsWith("stopped: the program hit a breakpoint (ebreak)", run.Stopped, StringComparison.Ordinal);
    }

    [Esp32c5Fact]
    public void Without_the_start_ups_watchdog_stop_the_ROMs_flash_boot_watchdog_resets_the_chip()
    {
        // a program whose chipsharp_chip_boot is empty: the watchdogs the ROM left run on, and a flash boot stage resets
        var program = Esp32c3Build.Build("""
            using ChipSharp.Hardware;
            class Program { static void Main() { while (true) { Timing.DelayMilliseconds(10); } } }
            """, "kept", Path.Combine(_scratch, "kept"));
        var image = Esp32c5Image.Load(program.Elf, Esp32c3Chip.EspChipId, "ESP32-C3");
        var at = program.File.Symbols["chipsharp_chip_boot"];
        var segment = image.Segments.Single(s => at >= s.Address && at < s.Address + s.Bytes.Length);
        var boot = at - segment.Address;
        var bytes = segment.Bytes.ToArray();
        // ret (c.jr ra) at chipsharp_chip_boot: nothing stopped, mtvec left in direct mode (read 1 here: the base, chipsharp_trap's page)
        bytes[boot] = 0x82;
        bytes[boot + 1] = 0x80;
        var chip = new Esp32c3Chip(new Esp32c5Image
        {
            Segments = [.. image.Segments.Select(s => s == segment ? new Esp32c5Segment(s.Address, bytes) : s)],
            Entry = image.Entry, Symbols = image.Symbols, Format = image.Format,
        });

        chip.Run(SimulatedChip.TicksPerSecond * 3);

        Assert.NotNull(chip.StopReason);
        Assert.Contains("watchdog", chip.StopReason, StringComparison.OrdinalIgnoreCase);
        Assert.InRange(chip.Ticks / (double)SimulatedChip.TicksPerSecond, 0.1, 2.5);
    }

    /// <summary>
    /// A program that names mie, as the C6's runtime does, traps at the illegal instruction on the C3 and stops (its
    /// runtime's trap entry ends at ebreak): chipsim catches a runtime that does what the C3's ROM never does.
    /// </summary>
    [Esp32c5Fact]
    public void A_program_that_writes_mie_stops_at_the_illegal_instruction()
    {
        var program = Esp32c3Build.Build("""
            using ChipSharp.Hardware;
            class Program { static void Main() { Timing.DelayMilliseconds(1); } }
            """, "mie", Path.Combine(_scratch, "mie"));
        var image = Esp32c5Image.Load(program.Elf, Esp32c3Chip.EspChipId, "ESP32-C3");
        var at = program.File.Symbols["chipsharp_chip_boot"];
        var segment = image.Segments.Single(s => at >= s.Address && at < s.Address + s.Bytes.Length);
        var bytes = segment.Bytes.ToArray();
        // csrw mie, zero (0x30401073) as chipsharp_chip_boot's first instruction
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan((int)(at - segment.Address)), 0x3040_1073);
        var chip = new Esp32c3Chip(new Esp32c5Image
        {
            Segments = [.. image.Segments.Select(s => s == segment ? new Esp32c5Segment(s.Address, bytes) : s)],
            Entry = image.Entry, Symbols = image.Symbols, Format = image.Format,
        });

        chip.Run(SimulatedChip.TicksPerSecond / 10);

        Assert.NotNull(chip.StopReason);
        Assert.Equal((uint)RiscVCpu.IllegalInstruction, chip.Cpu.Mcause);
        Assert.Equal(0x3040_1073u, chip.Cpu.Mtval);
        Assert.Equal(at, chip.Cpu.Mepc);
        Assert.Contains("illegal instruction 0x30401073", chip.Cpu.LastException, StringComparison.Ordinal);
    }
}
