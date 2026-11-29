using System.Globalization;
using System.Text;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's ESP32 and ESP32-S3 (<see cref="EspXtensaChip"/>): programs built with esp-clang (<see cref="XtensaProgram"/>)
/// driving the peripherals QEMU models too little to check against: a GPIO output's levels and times, an input's edges
/// through the interrupt matrix to a level-1 interrupt, UART0's echo of what --send sends, a timer group's alarm, the
/// watchdogs the ROM leaves running, the stops (BREAK, a call of the ROM, an exception with the ROM's vectors), the CPU's
/// clock, the S3's SYSTIMER and USB Serial/JTAG console, and an ESP image loaded as the ROM loads it.
/// </summary>
public sealed class Esp32SimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The chips' registers the programs use (chip.h has UART0's, TIMG0's, the RTC watchdog's).</summary>
    private const string Registers = """
        #include "xt.h"
        #if defined(CHIP_ESP32S3)
        #define GPIO_BASE 0x60004000
        #define PIN0 0x74
        #define FUNC_OUT0 0x554
        #define IO_MUX(n) (0x60009004 + 4 * (n))
        #define GPIO_FUNCTION 1
        #define INT_ENA_CPU (1u << 13)
        #define SOURCE_GPIO 16
        #define SOURCE_TG0_T0 50
        #define TIMG_INT 0x70
        #define OUT_PIN 4
        #define IN_PIN 15
        #define CPU_MHZ 40
        /* the input's pull-up: IO MUX's FUN_WPU, as on every pad of the S3 */
        static inline void in_pull_up(void) { REG(IO_MUX(IN_PIN)) |= 1u << 8; }
        #else
        #define GPIO_BASE 0x3FF44000
        #define PIN0 0x88
        #define FUNC_OUT0 0x530
        static const uint32_t io_mux[40] = { [25] = 0x24, [26] = 0x28, [33] = 0x20 };
        #define IO_MUX(n) (0x3FF49000 + io_mux[n])
        #define GPIO_FUNCTION 2
        #define INT_ENA_CPU (1u << 15)
        #define SOURCE_GPIO 22
        #define SOURCE_TG0_T0 14
        #define TIMG_INT 0x98
        #define OUT_PIN 25
        #define IN_PIN 33
        #define CPU_MHZ 40
        /* GPIO33 is an RTC pad: its pull-up is RTCIO XTAL_32K_PAD's X32N_RUE, not IO MUX's FUN_WPU (ESP32 errata GPIO-3.6) */
        static inline void in_pull_up(void) { REG(0x3FF4848C) |= 1u << 27; }
        #endif
        static inline uint32_t ccount(void) { uint32_t v; __asm__ volatile ("rsr.ccount %0" : "=r"(v)); return v; }
        static inline void delay_us(uint32_t us) { uint32_t start = ccount(); while (ccount() - start < us * CPU_MHZ) {} }
        static inline void intenable(uint32_t v) { __asm__ volatile ("wsr.intenable %0; rsync" :: "r"(v)); }
        static inline void waiti0(void) { __asm__ volatile ("waiti 0" ::: "memory"); }
        static void gpio_output(int pin)
        {
            REG(IO_MUX(pin)) = (REG(IO_MUX(pin)) & ~(7u << 12)) | (GPIO_FUNCTION << 12);
            REG(GPIO_BASE + FUNC_OUT0 + 4 * pin) = 0x100;
            REG(GPIO_BASE + 0x24) = 1u << pin;
        }
        static void gpio_write(int pin, int high) { REG(GPIO_BASE + (high ? 0x08 : 0x0C)) = 1u << pin; }
        """;

    /// <summary>
    /// A level-1 interrupt handler that calls the program's on_interrupt, a C function (the windowed ABI), as ESP-IDF's
    /// dispatch does: a0-a15, SAR, EPC1 and PS saved, PS with EXCM clear (WOE, level 1) for the call, CALLX4 with a stack
    /// of its own, everything restored, RFE. An exception (EXCCAUSE not 4) reports and stops.
    /// </summary>
    private const string Handler = """
            .text
            .literal_position
            .align 4
            .global level1_vector
        level1_vector:
            wsr.excsave1 a0
            movi a0, saved
            s32i a1, a0, 4
            s32i a2, a0, 8
            s32i a3, a0, 12
            s32i a4, a0, 16
            s32i a5, a0, 20
            s32i a6, a0, 24
            s32i a7, a0, 28
            s32i a8, a0, 32
            s32i a9, a0, 36
            s32i a10, a0, 40
            s32i a11, a0, 44
            s32i a12, a0, 48
            s32i a13, a0, 52
            s32i a14, a0, 56
            s32i a15, a0, 60
            rsr.excsave1 a2
            s32i a2, a0, 0
            rsr.exccause a2
            bnei a2, 4, 9f
            rsr.epc1 a2
            s32i a2, a0, 64
            rsr.sar a2
            s32i a2, a0, 68
            rsr.ps a2
            s32i a2, a0, 72
            movi a5, irq_stack + 1024
            movi a2, (1 << 18) | 1
            wsr.ps a2
            rsync
            movi a4, on_interrupt
            l32i a4, a4, 0
            callx4 a4
            movi a0, saved
            l32i a2, a0, 72
            wsr.ps a2
            rsync
            l32i a2, a0, 64
            wsr.epc1 a2
            l32i a2, a0, 68
            wsr.sar a2
            l32i a1, a0, 4
            l32i a2, a0, 8
            l32i a3, a0, 12
            l32i a4, a0, 16
            l32i a5, a0, 20
            l32i a6, a0, 24
            l32i a7, a0, 28
            l32i a8, a0, 32
            l32i a9, a0, 36
            l32i a10, a0, 40
            l32i a11, a0, 44
            l32i a12, a0, 48
            l32i a13, a0, 52
            l32i a14, a0, 56
            l32i a15, a0, 60
            l32i a0, a0, 0
            rfe
        9:  j unexpected
            .data
            .align 16
        saved:
            .space 80
        irq_stack:
            .space 1040
        """;

    public static TheoryData<string> Chips() => ["esp32", "esp32s3"];

    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public async Task A_gpio_output_prints_its_levels_at_their_times(string chip)
    {
        var program = await BuildAsync(chip, """
            int main(void)
            {
                gpio_output(OUT_PIN);
                for (int i = 0; i < 3; i++)
                {
                    gpio_write(OUT_PIN, 1); delay_us(1000);
                    gpio_write(OUT_PIN, 0); delay_us(1000);
                }
                return 0;
            }
            """);

        var run = program.RunChipsim(100);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("has finished", run.Stopped, StringComparison.Ordinal);
        var pin = chip == "esp32" ? "GPIO25" : "GPIO4";
        var changes = run.Pins.Where(p => p.Pin == pin).ToList();
        Assert.Equal(["low", "high", "low", "high", "low", "high", "low"], changes.Select(c => c.State));
        for (var i = 2; i < changes.Count; i++)
        {
            Assert.InRange(changes[i].Milliseconds - changes[i - 1].Milliseconds, 0.999, 1.01);
        }
    }

    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public async Task An_inputs_edges_interrupt_through_the_matrix(string chip)
    {
        var program = await BuildAsync(chip, """
            volatile uint32_t edges;
            void interrupted(void) { edges++; REG(GPIO_BASE + 0x4C) = 0xFFFFFFFF; REG(GPIO_BASE + 0x58) = 0xFFFFFFFF; }
            void (*on_interrupt)(void) = interrupted;
            int main(void)
            {
                REG(IO_MUX(IN_PIN)) = (REG(IO_MUX(IN_PIN)) & ~(7u << 12)) | (GPIO_FUNCTION << 12) | (1u << 9);
                in_pull_up();
                REG(GPIO_BASE + PIN0 + 4 * IN_PIN) = (2u << 7) | INT_ENA_CPU;      /* falling edges, to the PRO CPU */
                REG(INTR_MAP_BASE + 4 * SOURCE_GPIO) = 9;
                intenable(1u << 9);
                while (edges < 2) waiti0();
                intenable(0);
                puts0("edges "); hex32(edges); putc0('\n');
                return 0;
            }
            """, Handler);
        var pin = chip == "esp32" ? "GPIO33" : "GPIO15";

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = chip,
            Image = program.Elf,
            Milliseconds = 100,
            Inputs = [new(pin, false, 2), new(pin, true, 3), new(pin, false, 4), new(pin, true, 5)],
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["edges 00000002 "], run.SerialLines);
        Assert.InRange(run.Times("UART0: edges")[0], 4, 4.2);
    }

    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public async Task Uart0_echoes_what_it_receives(string chip)
    {
        var program = await BuildAsync(chip, """
            int main(void)
            {
                REG(UART0_BASE + 0x14) = 347 | (3u << 20);   /* 115200 baud from the 40 MHz clock */
                int got = 0;
                while (got < 3)
                {
                    if ((REG(UART0_BASE + 0x1C) & 0xFF) != 0)
                    {
                        char c = (char)REG(UART0_BASE);
                        putc0(c >= 'a' && c <= 'z' ? (char)(c - 32) : c);
                        got++;
                    }
                }
                while (((REG(UART0_BASE + 0x1C) >> 16) & 0xFF) != 0) {}
                return 0;
            }
            """);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = chip,
            Image = program.Elf,
            Milliseconds = 100,
            Sends = [new SerialSend("hi\n"u8.ToArray(), 1)],
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["HI"], run.SerialLines);
        Assert.Contains("UART0 baud 115212", run.Output, StringComparison.Ordinal);
    }

    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public async Task A_timer_groups_alarm_interrupts_every_millisecond(string chip)
    {
        var program = await BuildAsync(chip, """
            volatile uint32_t alarms;
            void interrupted(void)
            {
                REG(TIMG0_BASE + TIMG_INT + 0xC) = 1;               /* INT_CLR_TIMERS: T0 */
                REG(TIMG0_BASE + 0x00) |= 1u << 10;                 /* ALARM_EN again */
                gpio_write(OUT_PIN, ++alarms & 1);
            }
            void (*on_interrupt)(void) = interrupted;
            int main(void)
            {
                gpio_output(OUT_PIN);
                /* T0: counting up at APB (40 MHz, as the ROM leaves both) over 40: 1 MHz, autoreload, an alarm at 1000 */
                REG(TIMG0_BASE + 0x10) = 1000; REG(TIMG0_BASE + 0x14) = 0;
                REG(TIMG0_BASE + 0x18) = 0; REG(TIMG0_BASE + 0x1C) = 0; REG(TIMG0_BASE + 0x20) = 1;
                REG(TIMG0_BASE + TIMG_INT) = 1;
                REG(INTR_MAP_BASE + 4 * SOURCE_TG0_T0) = 9;
                intenable(1u << 9);
                REG(TIMG0_BASE + 0x00) = (1u << 31) | (1u << 30) | (1u << 29) | ((uint32_t)CPU_MHZ << 13) | (1u << 11) | (1u << 10);
                while (alarms < 4) waiti0();
                intenable(0);
                return 0;
            }
            """, Handler);

        var run = program.RunChipsim(100);

        Assert.True(run.ExitCode == 0, run.ToString());
        var pin = chip == "esp32" ? "GPIO25" : "GPIO4";
        var times = run.Pins.Where(p => p.Pin == pin && p.State is "high" or "low").Select(p => p.Milliseconds).ToList();
        Assert.Equal(5, times.Count); // low at the start, then four alarms
        for (var i = 2; i < times.Count; i++)
        {
            Assert.InRange(times[i] - times[i - 1], 0.999, 1.01);
        }
    }

    [XtensaTheory]
    [InlineData("esp32", "MWDT0", 650)]
    [InlineData("esp32s3", "MWDT0", 650)]
    public async Task The_watchdog_the_ROM_leaves_running_resets_the_chip(string chip, string watchdog, double milliseconds)
    {
        var program = await BuildAsync(chip, """
            void watchdogs_off(void) {}
            int main(void) { for (;;) {} }
            """);

        var run = program.RunChipsim(3000);

        Assert.Equal(3, run.ExitCode);
        Assert.Contains($"({watchdog}) reset the chip", run.Stopped, StringComparison.Ordinal);
        Assert.Contains("flash boot protection", run.Stopped, StringComparison.Ordinal);
        Assert.InRange(double.Parse(run.Lines[^1][1..11], CultureInfo.InvariantCulture), milliseconds - 1, milliseconds + 1);
    }

    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public async Task The_S3s_super_watchdog_resets_it_unless_fed(string chip)
    {
        var program = await BuildAsync(chip, """
            void watchdogs_off(void)
            {
                REG(TIMG0_BASE + 0x64) = 0x50D83AA1; REG(TIMG0_BASE + 0x48) = 0; REG(TIMG0_BASE + 0x64) = 0;
                REG(RTC_WDT_PROTECT) = 0x50D83AA1; REG(RTC_WDT_CONFIG0) = 0; REG(RTC_WDT_PROTECT) = 0;
            }
            int main(void) { for (;;) {} }
            """);

        var run = program.RunChipsim(3000);

        if (chip == "esp32")
        {
            Assert.True(run.ExitCode == 0, run.ToString()); // no super watchdog
            Assert.Contains("3000 ms of simulated time have passed", run.Stopped, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(3, run.ExitCode);
            Assert.Contains("the super watchdog (SWD) reset the chip", run.Stopped, StringComparison.Ordinal);
        }
    }

    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public async Task The_stops_tell_a_failure_from_the_end(string chip)
    {
        var breaks = await BuildAsync(chip, "int main(void) { __asm__ volatile (\"break 1, 15\"); return 0; }");
        var run = breaks.RunChipsim(100);
        Assert.Equal(3, run.ExitCode);
        Assert.StartsWith("stopped: the program hit a breakpoint (BREAK 1, 15) at pc 0x", run.Stopped, StringComparison.Ordinal);

        var rom = await BuildAsync(chip, "int main(void) { ((void (*)(void))0x40000400)(); return 0; }", folder: "rom");
        run = rom.RunChipsim(100);
        Assert.Equal(3, run.ExitCode);
        Assert.Contains("called the ROM at 0x40000400", run.Stopped, StringComparison.Ordinal);

        var vectors = await BuildAsync(chip, """
            int main(void) { __asm__ volatile ("movi a2, 0x40000000; wsr.vecbase a2; rsync; ill" ::: "a2"); return 0; }
            """, folder: "vectors");
        run = vectors.RunChipsim(100);
        Assert.Equal(3, run.ExitCode);
        Assert.Contains("the program raised an illegal instruction (EXCCAUSE 0)", run.Stopped, StringComparison.Ordinal);
        Assert.Contains("VECBASE is still the ROM's", run.Stopped, StringComparison.Ordinal);

        var ends = await BuildAsync(chip, "int main(void) { return 0; }", folder: "ends");
        run = ends.RunChipsim(100);
        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("stopped: the program has finished: the CPU waits for an interrupt (WAITI) with interrupts off",
            run.Stopped, StringComparison.Ordinal);
    }

    [XtensaTheory]
    [InlineData("esp32", "RTC_CNTL", "(volatile uint32_t *)0x3FF48070", "(volatile uint32_t *)0x3FF0003C")]
    [InlineData("esp32s3", "SYSTEM", "(volatile uint32_t *)0x600C0060", "(volatile uint32_t *)0x600C0010")]
    public async Task The_cpu_clock_follows_its_registers(string chip, string block, string select, string period)
    {
        _ = block;
        var program = await BuildAsync(chip, $$"""
            int main(void)
            {
                uint32_t start = ccount();
                delay_us(10);
            #if defined(CHIP_ESP32S3)
                *{{period}} = 4 | 2;                                  /* the 480 MHz PLL, 240 MHz */
                *{{select}} = (*{{select}} & ~(3u << 10)) | (1u << 10);  /* SOC_CLK_SEL: PLL */
            #else
                *{{period}} = 2;                                      /* 240 MHz */
                *{{select}} = (*{{select}} & ~(3u << 27)) | (1u << 27);  /* SOC_CLK_SEL: PLL */
            #endif
                uint32_t at = ccount();
                while (ccount() - at < 240000) {}                     /* 1 ms at 240 MHz */
                (void)start;
                return 0;
            }
            """);

        var run = program.RunChipsim(100);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["CPU clock 240 MHz"], run.After("CPU clock"));
        Assert.InRange(double.Parse(run.Lines[^1][1..11], CultureInfo.InvariantCulture) - run.Times("CPU clock")[0], 0.99, 1.1);
    }

    /// <summary>
    /// The S3 as the ROM leaves it: on the crystal, undivided (SYSCLK_CONF's reset PRE_DIV_CNT of 1 is not applied while
    /// CLK_DIV_EN, bit 19, is clear); a write of the register sets it, so PRE_DIV_CNT 0 stays at 40 MHz and 1 halves it.
    /// The pin's changes, a CCOUNT loop apart, keep the time each clock gives.
    /// </summary>
    [XtensaTheory]
    [InlineData("esp32s3")]
    public async Task The_S3_starts_on_the_crystal_undivided_and_its_divider_counts_once_SYSCLK_CONF_is_written(string chip)
    {
        var program = await BuildAsync(chip, """
            static void cycles(uint32_t count) { uint32_t at = ccount(); while (ccount() - at < count) {} }
            volatile uint32_t read_at_reset, read_after;
            int main(void)
            {
                gpio_output(OUT_PIN);
                read_at_reset = REG(0x600C0060);
                gpio_write(OUT_PIN, 1);
                cycles(40000);                         /* 1 ms at 40 MHz */
                gpio_write(OUT_PIN, 0);
                REG(0x600C0060) = 0;                   /* PRE_DIV_CNT 0, SOC_CLK_SEL 0 (XTAL): still 40 MHz */
                read_after = REG(0x600C0060);
                cycles(40000);                         /* 1 ms */
                gpio_write(OUT_PIN, 1);
                REG(0x600C0060) = 1;                   /* PRE_DIV_CNT 1, applied now: 20 MHz */
                cycles(40000);                         /* 2 ms at 20 MHz */
                gpio_write(OUT_PIN, 0);
                return 0;
            }
            """);

        var run = program.RunChipsim(100);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["CPU clock 20 MHz"], run.After("CPU clock"));
        var s3 = (EspXtensaChip)run.Chip;
        Assert.Equal(0x0002_8001u, s3.Read(program.Symbols["read_at_reset"], 4));  // SOC_CLK_SEL 0, XTAL 40, PRE_DIV_CNT 1, CLK_DIV_EN 0
        Assert.Equal(0x000A_8000u, s3.Read(program.Symbols["read_after"], 4));     // CLK_DIV_EN now set
        var times = run.Pins.Where(p => p.Pin == "GPIO4" && p.State is "high" or "low").Select(p => p.Milliseconds).ToList();
        Assert.Equal(5, times.Count); // low (Output), then high, low, high, low
        Assert.InRange(times[2] - times[1], 0.99, 1.02);
        Assert.InRange(times[3] - times[2], 0.99, 1.02);
        Assert.InRange(times[4] - times[3], 1.99, 2.03);
        Assert.Equal(20_000_000, s3.CpuHertz);
    }

    [XtensaTheory]
    [InlineData("esp32s3")]
    public async Task The_S3s_systimer_alarms_and_its_usb_console_prints(string chip)
    {
        var program = await BuildAsync(chip, """
            volatile uint32_t alarms;
            void interrupted(void) { REG(0x6002306C) = 1; alarms++; }   /* SYSTIMER INT_CLR: target 0 */
            void (*on_interrupt)(void) = interrupted;
            static void usb(const char *s)
            {
                while (*s) { while ((REG(0x60038004) & 2) == 0) {} REG(0x60038000) = (uint8_t)*s++; }
                REG(0x60038004) = 1;                                       /* WR_DONE */
            }
            int main(void)
            {
                REG(0x60023034) = (1u << 30) | 16000;                       /* target 0: period mode, 1 ms (16 MHz) */
                REG(0x60023050) = 1;                                        /* COMP0_LOAD */
                REG(0x60023000) |= 1u << 24;                                /* TARGET0_WORK_EN */
                REG(0x60023064) = 1;                                        /* INT_ENA */
                REG(INTR_MAP_BASE + 4 * 57) = 9;
                intenable(1u << 9);
                while (alarms < 3) waiti0();
                intenable(0);
                usb("alarms 3\n");
                delay_us(500);
                return 0;
            }
            """, Handler);

        var run = program.RunChipsim(100);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("alarms 3\n", Encoding.Latin1.GetString(run.SerialOf("USB")));
        Assert.InRange(run.Times("USB: alarms 3")[0], 3, 3.3);
    }

    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public async Task An_esp_image_runs_as_its_elf_does(string chip)
    {
        var program = await BuildAsync(chip, "int main(void) { puts0(\"from the image\\n\"); return 0; }");
        var image = EspXtensaImage.Load(program.Elf, chip == "esp32" ? 0 : 9, chip);
        var esp = Path.Combine(_scratch, "program.bin");
        await File.WriteAllBytesAsync(esp, new ChipSharp.Image.Esp.EspImage
        {
            Segments = [.. image.Segments.Select(s => new ChipSharp.Image.Esp.EspSegment(s.Address, s.Bytes))],
            Entry = image.Entry,
            ChipId = (ushort)(chip == "esp32" ? 0 : 9),
        }.Write());

        var run = Simulation.Run(new SimulationOptions { Chip = chip, Image = esp, Milliseconds = 100 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["from the image"], run.SerialLines);
        Assert.Throws<ImageException>(() => Simulation.Run(new SimulationOptions
        {
            Chip = chip == "esp32" ? "esp32s3" : "esp32",
            Image = esp,
        }));
    }

    /// <summary>
    /// The ROM-direct image ChipSharp.Image.Esp makes (Name.rom.bin) of the image tests' tiny program, which Espressif's
    /// QEMU boots with the chip's own ROM (XtensaEsptoolTests): chipsim loads its segments as the ROM does and runs the
    /// program from the ROM's hand-off to the message it writes to UART0.
    /// </summary>
    [XtensaTheory]
    [MemberData(nameof(Chips))]
    public void A_rom_direct_image_runs_as_the_chips_ROM_starts_it(string chip)
    {
        var test = EspImages.XtensaTestChip.Named(chip);
        var message = $"ChipSharp reached its entry on the {test.Chip.Name}";
        Directory.CreateDirectory(_scratch);
        var elf = test.BuildElf(_scratch, "XtBoot", message);
        var board = EspImages.XtensaTestChip.Boards(Path.Combine(_scratch, "targets")).Load(test.Target);
        var rom = Path.Combine(_scratch, "XtBoot.rom.bin");
        File.WriteAllBytes(rom, ChipSharp.Image.Esp.EspImageFormat.Make(
            ChipSharp.Image.Uf2.ElfFile.Parse(File.ReadAllBytes(elf), elf), board, elf, app: false).Write());

        var run = Simulation.Run(new SimulationOptions { Chip = chip, Image = rom, Milliseconds = 200 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(message, Encoding.Latin1.GetString(run.Serial), StringComparison.Ordinal);
    }

    private Task<XtensaProgram> BuildAsync(string chip, string main, string? assembly = null, string folder = "main")
    {
        var files = new Dictionary<string, string> { ["main.c"] = Registers + "\n" + main };
        if (assembly is not null)
        {
            files["handler.S"] = assembly;
        }

        return XtensaProgram.BuildAsync(chip, files, Path.Combine(_scratch, folder));
    }
}
