using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Image.Esp;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// The ESP32's runtime (src/ChipSharp.Runtime.Esp32) in Espressif's QEMU (<see cref="XtensaQemu"/>), whose esp32 machine
/// boots the chip's own ROM: C# programs built for esp32-devkitc as <c>chipsharp build</c> builds them, their ROM-direct
/// image (Name.rom.bin) at the ROM's 0x1000 or their app (Name.bin) at 0x10000 behind a prebuilt ESP-IDF bootloader, in
/// the DevKitC's 4 MB of flash. QEMU models what the timing needs (the CPU's clock source in RTC_CNTL_CLK_CONF, which
/// TIMG's and the CPU's clocks follow; RTC_CNTL's slow clock, 150 kHz, a clock the switch does not move), UART0 both ways,
/// the interrupt matrix and TIMG's alarms. It does not model the GPIO (its registers read 0), IO_MUX or RTCIO
/// (unimplemented devices): for those, what the program writes is what QEMU's memory trace logs
/// (memory_region_ops_write), checked against the TRM; chipsim's esp32 models the pins (the conformance suite's
/// esp32-devkitc cases). The backend suite runs the corpora on esp32-devkitc+qemu.
/// </summary>
public sealed class Esp32RuntimeQemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>RTC_CNTL's slow clock in QEMU: the 150 kHz RC oscillator (esp32_rtc_cntl.c), from its virtual clock.</summary>
    private const double RtcSlowHertz = 150_000;

    /// <summary>-icount's shift for a run the ROM boots: 64 ns an instruction (the ROM's own waits take long at 4 ns).</summary>
    private const int FlashShift = 6;

    /// <summary>
    /// Times six 200 ms delays by the runtime's clock (Stopwatch, TIMG0's timer 0) and by RTC_CNTL's slow clock, which
    /// the CPU's clock source does not change (RTC_CNTL_TIME_UPDATE latches it into TIME0).
    /// </summary>
    private const string TimingProgram = """
        using System;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        static uint Rtc()
        {
            Registers.Write(0x3ff4800c, 0x80000000);
            return Registers.Read(0x3ff48010);
        }

        for (var i = 0; i < 6; i++)
        {
            var start = Stopwatch.GetTimestamp();
            var rtc = Rtc();
            Timing.DelayMilliseconds(200);
            var end = Stopwatch.GetTimestamp();
            var rtcEnd = Rtc();
            Console.Write("us ");
            Console.Write(end - start);
            Console.Write(" rtc ");
            Console.WriteLine(rtcEnd - rtc);
        }
        """;

    /// <summary>A line of <see cref="TimingProgram"/>.</summary>
    private static readonly Regex TimingLine = new(@"^us (\d+) rtc (\d+)\r?$", RegexOptions.Multiline);

    [QemuTheory]
    [InlineData("rom")]
    [InlineData("espflash-4.7.0")]
    [InlineData("arduino-esp32-3.3.13")]
    public async Task A_delay_takes_the_same_time_by_the_RTCs_clock_booted_by_the_ROM_and_behind_both_ESP_IDF_bootloaders(string route)
    {
        if (route != "rom" && XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        var program = Build(TimingProgram, "Timing");
        var folder = Path.Combine(_scratch, "qemu");
        var run = await XtensaQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = route == "rom" ? program.Rom : Flash(program.App, IdfBootloader.Named(route)),
            Symbols = program.Elf,
            IcountShift = FlashShift,
            Milliseconds = 3000,
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        // six delays, each 200 ms by both clocks: TIMG0 counts the crystal's time whatever the ROM or the bootloader left
        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = TimingLine.Matches(run.Text);
        Assert.True(lines.Count == 6, run.ToString());
        foreach (Match line in lines)
        {
            var microseconds = long.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture);
            var rtc = long.Parse(line.Groups[2].Value, CultureInfo.InvariantCulture) * 1e6 / RtcSlowHertz;
            Assert.True(microseconds >= 200_000 && rtc >= 199_000, $"{route}: {line.Value}");
            Assert.True(Math.Abs(microseconds / rtc - 1) < 0.01, $"{route}: {line.Value}: the runtime's clock against the RTC's");
        }

        // the CPU's clock source (RTC_CNTL_CLK_CONF's SOC_CLK_SEL): the bootloaders put it on the PLL (1), the ROM leaves
        // the crystal (0); the start-up writes the crystal last, then UART0's divider for 115200 at its 40 MHz
        var writes = Writes(folder);
        var sources = writes.Where(w => w.Address == 0x3ff48070).Select(w => (w.Value >> 27) & 3).ToList();
        Assert.Equal(route != "rom", sources.Contains(1u));
        Assert.Equal(0u, sources[^1]);
        Assert.Equal(347u | (3u << 20), writes.Last(w => w.Address == 0x3ff40014).Value);
    }

    [QemuFact]
    public async Task Console_ReadLine_reads_what_the_terminal_sends_the_timer_event_runs_and_a_failure_says_why_on_UART0()
    {
        const string source = """
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("ready");
            var line = Console.ReadLine();
            Console.Write("got: ");
            Console.WriteLine(line);
            Timing.EveryMilliseconds(20);
            Timing.DelayMilliseconds(205);
            Timing.Stop();
            Console.Write("ticks: ");
            Console.WriteLine(Ticks.Count);
            var numbers = new int[3];
            Console.WriteLine(numbers[line!.Length]);

            static class Ticks
            {
                public static volatile int Count;

                [Interrupt(Event.Timer)]
                static void Tick() => Count++;
            }
            """;
        var program = Build(source, "Events");

        // the ROM boots it, as the board does; the line comes 50 ms after the start, while Console.ReadLine sleeps
        var run = await XtensaQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = program.Rom,
            Symbols = program.Elf,
            IcountShift = FlashShift,
            Milliseconds = 2000,
            Sends = [new QemuSend(0, Encoding.UTF8.GetBytes("héllo\n"), 50)],
        });

        // the line as UTF-8 came in (the é two bytes), ten times 20 ms in 205, the index 6 outside the array, and the
        // failure stop
        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("ready\r\ngot: héllo\r\nticks: 10\r\nUnhandled exception. System.IndexOutOfRangeException: Index was " +
            "outside the bounds of the array.\r\n", run.Text);
    }

    [QemuFact]
    public async Task Pins_set_their_pads_in_IO_MUX_the_RTC_pads_pulls_in_RTCIO_and_watch_by_level_as_QEMUs_trace_shows()
    {
        const string source = """
            using System;
            using ChipSharp.Hardware;

            Pin.Output(25);
            Pin.Write(25, true);
            Pin.Input(33, Pull.Up);
            Pin.Input(5, Pull.Down);
            Pin.Input(4);
            Pin.Input(36, Pull.Up);
            Pin.Output(34);
            Pin.WatchRising(33);
            Console.WriteLine("pins");

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(25);
            """;
        var program = Build(source, "Pins");
        var folder = Path.Combine(_scratch, "qemu");

        var run = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(QemuMachine.Esp32, program.Elf) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        // QEMU's IO_MUX and RTCIO read 0 (unimplemented devices), so a read-modify-write logs only its own bits: each
        // write below is the bits the runtime sets (TRM v5, IO_MUX and RTCIO registers; esp32_runtime.c's table)
        Assert.True(run.Text == "pins\r\n", run.ToString());
        var writes = Writes(folder).SkipWhile(w => w.Address != 0x3ff66000).ToList(); // from the start-up's clock switch on
        bool Wrote(uint address, uint value) => writes.Any(w => w.Address == address && w.Value == value);

        // GPIO25 (IO_MUX 0x24, PAD_DAC1 in RTCIO 0x84): the RTC's MUX_SEL cleared, the GPIO function (2) with FUN_IE, the
        // matrix's simple output (256), GPIO_ENABLE's bit, then high
        Assert.True(Wrote(0x3ff48484, 0));
        Assert.True(Wrote(0x3ff49024, (2u << 12) | (1u << 9)));
        Assert.True(Wrote(0x3ff44594, 0x100));
        Assert.True(Wrote(0x3ff44024, 1u << 25));
        Assert.True(Wrote(0x3ff44008, 1u << 25));
        // GPIO33, an RTC pad (32K_XN, IO_MUX 0x20): its pull-up is RTCIO XTAL_32K_PAD's X32N_RUE (bit 27), never IO_MUX's
        // FUN_WPU (ESP32 errata GPIO-3.6); its output off in GPIO_ENABLE1_W1TC
        Assert.True(Wrote(0x3ff4848c, 1u << 27));
        Assert.DoesNotContain(writes, w => w.Address == 0x3ff49020 && (w.Value & (1u << 8)) != 0);
        Assert.True(Wrote(0x3ff44034, 1u << 1));
        // GPIO5, not an RTC pad (IO_MUX 0x6c): its pull-down is IO_MUX's FUN_WPD (bit 7)
        Assert.True(Wrote(0x3ff4906c, 1u << 7));
        // GPIO4 without a pull (TOUCH_PAD0, which resets with a pull-down): RTCIO's MUX_SEL, RUE and RDE cleared
        Assert.True(Wrote(0x3ff48494, 0));
        // GPIO36 has no pull (SENSOR_PADS): no write sets one; GPIO34 is an input only: Pin.Output writes nothing for it
        Assert.DoesNotContain(writes, w => w.Address == 0x3ff4847c && w.Value != 0);
        Assert.DoesNotContain(writes, w => w.Address == 0x3ff445b8 || (w.Address == 0x3ff44030 && (w.Value & (1u << 2)) != 0));
        // the pin event: GPIO33's interrupt the level it is not at (it reads low: 5, high) for the PRO CPU (INT_ENA 4),
        // its status cleared, the source GPIO (22) routed to CPU interrupt 9
        Assert.True(Wrote(0x3ff4410c, (5u << 7) | (4u << 13)));
        Assert.True(Wrote(0x3ff44058, 1u << 1));
        Assert.True(Wrote(0x3ff00104 + 4 * 22, 9));
        // and the start-up: every source routed to 6 (none), then TG0_T0_LEVEL's (14) to the delays' 2
        Assert.True(Wrote(0x3ff00104 + 4 * 68, 6));
        Assert.True(Wrote(0x3ff00104 + 4 * 14, 2));
    }

    /// <summary>A program built for esp32-devkitc: its .elf, the app (Name.bin) and the ROM-direct image (Name.rom.bin).</summary>
    private sealed record Esp32Program(string Elf, string App, string Rom);

    /// <summary>Builds <paramref name="source"/> (with ChipSharp.Hardware) for esp32-devkitc as <c>chipsharp build</c> does.</summary>
    private Esp32Program Build(string source, string name)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32-devkitc"),
            KeepIntermediates = true,
        });
        return new Esp32Program(Path.ChangeExtension(result.OutputPath, ".elf"), result.OutputPath, result.FlashPath);
    }

    /// <summary>
    /// The DevKitC's 4 MB of flash (erased, 0xff) with ESP-IDF's bootloader at the ROM's 0x1000, its single-app partition
    /// table at 0x8000 and the app at 0x10000.
    /// </summary>
    private string Flash(string app, IdfBootloader bootloader)
    {
        var flash = new byte[4 * 1024 * 1024];
        Array.Fill(flash, (byte)0xff);
        foreach (var (offset, file) in new[]
        {
            (EspChip.Esp32.RomBootOffset, bootloader.File("esp32")), (0x8000u, XtensaImageTools.PartitionTable), (0x10000u, app),
        })
        {
            File.ReadAllBytes(file).CopyTo(flash, offset);
        }

        var path = Path.Combine(_scratch, "flash.bin");
        File.WriteAllBytes(path, flash);
        return path;
    }

    /// <summary>The register writes QEMU's memory trace logged in the run's folder, in order: the address and the value.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine.Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    private static readonly Regex WriteLine = new(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b");
}
