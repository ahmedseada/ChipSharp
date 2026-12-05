
using ChipSharp.Chips;
using ChipSharp.Image.Esp;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32c5;
using ChipSharp.Simulators.Esp32c6;
using ChipSharp.Simulators.RiscV;
using ChipSharp.Tests.Esp32c6;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// The ESP32-C6 in chipsim: PLIC_MX (<see cref="EspCpuInterrupts"/>: enable, type, priorities and threshold, an edge's
/// clear, the status) and the RISC-V core's PLIC trap model (mtvec vectored and 256-byte aligned, mcause, mie and mip, no
/// CLIC CSRs), the C3-layout GPIO (OUT_SEL's simple output 128), the 77-source interrupt matrix, the ROM's addresses and the
/// image's chip ID 13; and programs ChipSharp builds for the SuperMini, whose start-up and runtime set those up: the
/// vector table at mtvec | 1, the lines the runtime uses enabled in PLIC_MX and in mie, the watchdogs stopped, the end at
/// the halt and the failure at ebreak. The simulator's addresses are the C6's SVD's and its chip file's.
/// </summary>
public sealed class Esp32c6SimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void PLIC_MX_lets_in_the_highest_priority_line_that_is_enabled_in_it_and_in_mie_and_above_the_threshold()
    {
        var plic = new EspCpuInterrupts();
        plic.SetLine(16, true);
        plic.SetLine(17, true);

        Assert.Null(plic.Best(uint.MaxValue)); // nothing enabled
        plic.Write(EspCpuInterrupts.EnableOffset, (1u << 16) | (1u << 17));
        Assert.Null(plic.Best(uint.MaxValue)); // priority 0 never interrupts
        plic.Write(EspCpuInterrupts.Priority0Offset + 4 * 16, 1);
        plic.Write(EspCpuInterrupts.Priority0Offset + 4 * 17, 1);
        plic.Write(EspCpuInterrupts.ThresholdOffset, 1);
        Assert.Equal(16, plic.Best(uint.MaxValue));          // equal priorities: the lowest line
        Assert.Null(plic.Best(0));                           // mie masks every line
        Assert.Equal(17, plic.Best(1u << 17));
        plic.Write(EspCpuInterrupts.Priority0Offset + 4 * 17, 3);
        Assert.Equal(17, plic.Best(uint.MaxValue));          // the higher priority
        plic.Write(EspCpuInterrupts.ThresholdOffset, 2);
        Assert.Equal(17, plic.Best(uint.MaxValue));          // 16's priority 1 is below the threshold
        Assert.True(plic.CouldWake(17, uint.MaxValue));
        Assert.False(plic.CouldWake(16, uint.MaxValue));
        Assert.Equal((1u << 16) | (1u << 17), plic.Read(EspCpuInterrupts.StatusOffset));

        // a level line asks while its input is high; an edge line from its rising edge until CLEAR
        plic.SetLine(17, false);
        Assert.Null(plic.Best(uint.MaxValue));
        plic.Write(EspCpuInterrupts.TypeOffset, 1u << 17);
        plic.SetLine(17, true);
        plic.SetLine(17, false);
        Assert.Equal(17, plic.Best(uint.MaxValue));
        plic.Write(EspCpuInterrupts.ClearOffset, 1u << 17);
        Assert.Null(plic.Best(uint.MaxValue));
        Assert.Equal((3u, 2u), (plic.Read(EspCpuInterrupts.Priority0Offset + 4 * 17), plic.Read(EspCpuInterrupts.ThresholdOffset)));
    }

    /// <summary>A bus of 64 KB of RAM at 0x4080_0000, for the core alone.</summary>
    private sealed class Ram : IRiscVBus
    {
        private readonly byte[] _bytes = new byte[0x10000];

        public uint Fetch(uint address) => Read(address, 4);

        public uint Read(uint address, int size)
        {
            var offset = address - 0x4080_0000;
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
            var offset = address - 0x4080_0000;
            for (var b = 0; b < size; b++)
            {
                _bytes[offset + b] = (byte)(value >> (8 * b));
            }
        }

        public int AccessCycles(uint address) => 0;
    }

    [Fact]
    public void The_C6_core_traps_through_its_vectored_mtvec_with_mcause_the_line_and_has_mie_and_mip_but_no_CLIC()
    {
        var ram = new Ram();
        var cpu = new RiscVCpu(ram, RiscVCore.Esp32c6) { Pc = 0x4080_0000, PendingLines = () => 1u << 20 };

        Assert.Equal(1u, cpu.Mtvec);                            // mode 1 from reset
        cpu.Mtvec = 0x4080_0145;
        Assert.Equal(0x4080_0101u, cpu.Mtvec);                  // the base 256-byte aligned, the mode hardwired to 1
        cpu.Mstatus = RiscVCpu.MstatusMie;
        cpu.TakeVectoredInterrupt(20);
        Assert.Equal(0x4080_0100u + 4 * 20, cpu.Pc);            // the table's entry for line 20
        Assert.Equal(0x8000_0014u, cpu.Mcause);
        Assert.Equal(0x4080_0000u, cpu.Mepc);
        Assert.False(cpu.InterruptsEnabled);
        Assert.Equal(RiscVCpu.MstatusMpie | RiscVCpu.MstatusMpp, cpu.Mstatus & (RiscVCpu.MstatusMpie | RiscVCpu.MstatusMpp));

        // csrs mie, a0; csrr a1, mip; csrr a2, mintthresh (the CLIC's: illegal), then mret
        cpu.X[10] = 1u << 16;
        uint[] code = [0x3045_2073, 0x3440_25F3, 0x3470_2673];
        for (var i = 0; i < code.Length; i++)
        {
            ram.Write(0x4080_0200 + 4 * (uint)i, 4, code[i]);
        }

        cpu.Pc = 0x4080_0200;
        cpu.Step();
        cpu.Step();
        Assert.Equal(1u << 16, cpu.Mie);
        Assert.Equal(1u << 20, cpu.X[11]);
        cpu.Step();
        Assert.Equal(0x4080_0100u, cpu.Pc);                     // the illegal instruction goes to the table's base
        Assert.Equal((uint)RiscVCpu.IllegalInstruction, cpu.Mcause);
    }

    [Fact]
    public void The_simulators_addresses_and_sources_are_the_C6s_SVDs_and_chip_files()
    {
        var svd = Svd.Read(Path.Combine(Repository.Root, "chips", "svd", "esp32c6.svd"));
        foreach (var (name, address) in Esp32c6Map.Peripherals)
        {
            var peripheral = svd.Peripherals.Single(p => p.Name == name);
            Assert.True(peripheral.Base == address, $"{name}: the simulator has 0x{address:x8}, the SVD 0x{peripheral.Base:x8}");
        }

        foreach (var (name, source) in Esp32c6Map.Interrupts)
        {
            Assert.True(svd.Interrupts.First(i => i.Name == name).Number == source, name);
        }

        var chip = ChipCatalog.Read(Path.Combine(Repository.Root, "chips", "esp32c6.json"));
        Assert.Equal((ulong)Esp32c6Map.PlicMx, chip.Peripheral("PLIC_MX")!.Base);
        Assert.Equal((ulong)Esp32c6Map.InterruptMatrix + 4 * Esp32c6Map.Uart0Source, chip.Register("INTERRUPT_CORE0_UART0_INTR_MAP")!.Address);
        Assert.Equal((ulong)Esp32c6Map.SourceCount, chip.Constants.Single(c => c.Name == "INTERRUPT_SOURCES").Value);
        var sram = chip.Memory.Single(m => m.Name == "sram");
        Assert.Equal((ulong)Esp32c6Map.SramEnd, sram.Origin + sram.Size);
        Assert.Equal(EspCpuInterrupts.Lines, (int)Esp32c6Build.Board.Settings["vectors"]!);
        Assert.InRange(Esp32c6Map.RomStack, chip.Constants.Single(c => c.Name == "ROM_RESERVED_START").Value, Esp32c6Map.SramEnd);

        // the GPIO block's registers at the C3's offsets: a chip's OUT_SEL of each pin reads the simple output, 128, from reset;
        // a pin's input selection and its pad register keep what is written at the chip file's addresses
        var c6 = new Esp32c6Chip(new Esp32c5Image { Segments = [], Entry = Esp32c6Map.SramStart, Format = "ELF" });
        var outSel = (uint)chip.Register("GPIO_FUNC0_OUT_SEL_CFG")!.Address;
        Assert.Equal(chip.Register("GPIO_FUNC0_OUT_SEL_CFG")!.Reset, (ulong)c6.Read(outSel + 4 * 30, 4));
        Assert.Equal(128ul, chip.Register("GPIO_FUNC0_OUT_SEL_CFG")!.Reset);
        var inSel = (uint)chip.Register("GPIO_FUNC0_IN_SEL_CFG")!.Address;
        c6.Write(inSel + 4 * 64, 4, 0x80 | 7);
        Assert.Equal(0x87u, c6.Read(inSel + 4 * 64, 4));
        var pin = (uint)chip.Register("GPIO_PIN0")!.Address;
        c6.Write(pin + 4 * 9, 4, 1u << 13);
        Assert.Equal(1u << 13, c6.Read(pin + 4 * 9, 4) & (1u << 13));
        Assert.Equal(0x0220_3110u, c6.Read(Esp32c6Map.InterruptMatrix + 0x7FC, 4));
    }

    [Fact]
    public void An_image_for_another_chip_is_refused_and_the_C6s_loads()
    {
        var path = Path.Combine(_scratch, "c5.bin");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(path, new EspImage { Entry = 0x4080_0000, ChipId = 23, Segments = [new EspSegment(0x4080_0000, new byte[16])] }.Write());
        var c6 = Path.Combine(_scratch, "c6.bin");
        File.WriteAllBytes(c6, new EspImage { Entry = 0x4080_0000, ChipId = 13, Segments = [new EspSegment(0x4080_0000, new byte[16])] }.Write());

        Assert.Contains("chip ID 23, not the ESP32-C6's (13)", Assert.Throws<ImageException>(() => Esp32c6Chip.Load(path)).Message);
        Assert.Equal(0x4080_0000, Esp32c6Chip.Load(c6).ProgramCounter);
    }

    [Esp32c5Fact]
    public void A_C_sharp_programs_start_up_sets_the_vector_table_the_lines_and_mie_and_runs_to_its_end()
    {
        var ended = Esp32c6Build.Build("""
            using ChipSharp.Hardware;
            class Program
            {
                static int Main()
                {
                    Pin.Output(14);
                    Pin.Write(14, true);
                    Timing.DelayMilliseconds(5);
                    int sum = 0;
                    for (int i = 0; i < 100; i++) sum += i;
                    return sum == 4950 ? 0 : 1;
                }
            }
            """, "ended", Path.Combine(_scratch, "ended"));
        var failed = Esp32c6Build.Build("""
            using System;
            class Program { static int Main() { Span<int> values = stackalloc int[3]; int i = 3; return values[i]; } }
            """, "failed", Path.Combine(_scratch, "failed"));

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32c6", Image = ended.Elf, Milliseconds = 2000 });

        // past the watchdogs' times: the start-up stopped them, and the program ended after its delay
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
        Assert.InRange(run.Times("stopped:")[0], 5, 6);
        Assert.Contains(run.Pins, p => p is { Pin: "GPIO14", State: "high" });
        var chip = (Esp32c6Chip)run.Chip;
        Assert.Equal(0u, chip.Read(ended.File.Symbols["chipsharp_exit_code"], 4));
        Assert.Equal(ended.File.Symbols["chipsharp_vector_table"] | 1, chip.Cpu.Mtvec);
        Assert.Equal(0u, ended.File.Symbols["chipsharp_vector_table"] % 256);
        // the delays' line, 16: SYSTIMER_TARGET0 routed to it, enabled in PLIC_MX and mie, priority 1, threshold 1
        Assert.Equal(16u, chip.Read(Esp32c6Map.InterruptMatrix + 4 * Esp32c6Map.SystimerTarget0Source, 4));
        Assert.NotEqual(0u, chip.Plic.Enabled & (1u << 16));
        Assert.NotEqual(0u, chip.Cpu.Mie & (1u << 16));
        Assert.Equal((1u, 1u), (chip.Plic.Priority(16), chip.Plic.Threshold));
        // the pin is the simple GPIO output, 128, on the C6
        Assert.Equal(128u, chip.Read(Esp32c6Map.Gpio + 0x554 + 4 * 14, 4)); // GPIO_FUNC14_OUT_SEL_CFG

        run = Simulation.Run(new SimulationOptions { Chip = "esp32c6", Image = failed.Elf, Milliseconds = 100 });
        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.StartsWith("stopped: the program hit a breakpoint (ebreak)", run.Stopped, StringComparison.Ordinal);
    }

    [Esp32c5Fact]
    public void Without_the_start_ups_watchdog_stop_the_ROMs_flash_boot_watchdog_resets_the_chip()
    {
        // a program whose chipsharp_chip_boot is empty: the watchdogs the ROM left run on, and MWDT0's flash boot stage resets
        var program = Esp32c6Build.Build("""
            using ChipSharp.Hardware;
            class Program { static void Main() { while (true) { Timing.DelayMilliseconds(10); } } }
            """, "kept", Path.Combine(_scratch, "kept"));
        var image = Esp32c5Image.Load(program.Elf, Esp32c5Image.Esp32c6ChipId, "ESP32-C6");
        var at = program.File.Symbols["chipsharp_chip_boot"];
        var segment = image.Segments.Single(s => at >= s.Address && at < s.Address + s.Bytes.Length);
        var boot = at - segment.Address;
        var bytes = segment.Bytes.ToArray();
        // ret (c.jr ra) at chipsharp_chip_boot: nothing stopped, mtvec left in direct mode (read 1 here: the base, chipsharp_trap's page)
        bytes[boot] = 0x82;
        bytes[boot + 1] = 0x80;
        var chip = new Esp32c6Chip(new Esp32c5Image
        {
            Segments = [.. image.Segments.Select(s => s == segment ? new Esp32c5Segment(s.Address, bytes) : s)],
            Entry = image.Entry, Symbols = image.Symbols, Format = image.Format,
        });

        chip.Run(SimulatedChip.TicksPerSecond * 3);

        Assert.NotNull(chip.StopReason);
        Assert.Contains("watchdog", chip.StopReason, StringComparison.OrdinalIgnoreCase);
        Assert.InRange(chip.Ticks / (double)SimulatedChip.TicksPerSecond, 0.1, 2.5);

    }
}
