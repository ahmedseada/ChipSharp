using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Pro Micro's programs in the ATmega32U4 simulator (tools/avr-sim/run.mjs --chip atmega32u4, its USB controller and
/// host in tools/avr-sim/usb32u4.mjs), not yet tried on a real board: the PC enumerates the USB console as a CDC ACM
/// port with the descriptors the runtime writes, the console's lines arrive over its bulk IN endpoint once the port is
/// open (and not before), USART1 works beside it as Uart's port 0, the 1200-baud touch stores the bootloader's key where
/// Caterina reads it (or where a LUFA bootloader does) and resets the chip through the watchdog, also after the program
/// has ended or while it waits in Console.Read, and another speed or DTR on cancels it; the model reports a register
/// used against the datasheet (KILLBK set on an IN endpoint, UADD and ADDEN written at once); and a PWM pulse longer than
/// the period holds Timer0's and Timer3's pins high.
/// </summary>
public sealed class ProMicroSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private const string Ticks = """
        using System;
        using ChipSharp.Hardware;

        for (var tick = 0; ; tick++)
        {
            Console.WriteLine($"tick {tick}");
            Timing.DelayMilliseconds(100);
        }
        """;

    [AvrSimulatorFact]
    public async Task The_PC_enumerates_the_console_as_a_CDC_ACM_port_with_the_runtimes_descriptors()
    {
        var run = await RunAsync(Build("Ticks", Ticks), 400);

        Assert.Equal(
            [
                "USB attached, full speed",
                "USB bus reset",
                "USB SET_ADDRESS 5",
                "USB device 1209:0001, USB 2.00, class ef/02/01, endpoint 0 of 64 bytes",
                "USB configuration: 2 interfaces, CDC ACM (interface 0, data 1, with an interface association), notification " +
                    "IN 0x81, bulk IN 0x83 and OUT 0x02 of 64 bytes, 500 mA",
                "USB strings: manufacturer \"ChipSharp\", product \"ChipSharp Pro Micro\"",
                "USB SET_CONFIGURATION 1",
                "USB port opened: 115200 baud, DTR on",
            ],
            run.After("USB ").Where(line => !line.StartsWith("USB: ", StringComparison.Ordinal)));
        Assert.InRange(run.Time("USB attached"), 1, 3);           // the start-up: the PLL's lock and 1 ms
        Assert.InRange(run.Time("USB bus reset"), 100, 105);      // the host's 100 ms after the attach
        Assert.InRange(run.Time("USB SET_CONFIGURATION 1"), 115, 140);
        Assert.Empty(run.After("USB error"));
    }

    [AvrSimulatorFact]
    public async Task The_consoles_lines_arrive_once_the_port_is_open_and_not_before()
    {
        var run = await RunAsync(Build("Ticks", Ticks), 600, "--usb-open", "350");

        var lines = ConsoleLines(run);
        Assert.Equal(["tick 4", "tick 5"], lines.Take(2));
        Assert.All(lines.Select((line, i) => (line, i)), pair => Assert.Equal($"tick {pair.i + 4}", pair.line));
        Assert.InRange(run.Time("USB: tick 4"), 400, 405);
        Assert.Empty(run.After("USB error"));
    }

    [AvrSimulatorFact]
    public async Task USART1_is_Uart_port_0_on_D0_and_D1_beside_the_USB_console()
    {
        var hex = Build("Usart1", """
            using System;
            using ChipSharp.Hardware;

            Uart.Open(0, 1, 0, 115200);
            foreach (var c in "hello from USART1\r\n")
            {
                Uart.WriteByte(0, (byte)c);
            }

            Timing.DelayMilliseconds(200);
            Console.WriteLine($"{Uart.Available(0)} bytes on USART1");
            while (true)
            {
                while (Uart.Available(0) > 0)
                {
                    Uart.WriteByte(0, (byte)Uart.ReadByte(0));
                }
            }
            """);

        var run = await RunAsync(hex, 400, "--send", @"abc\n@100ms");

        Assert.Equal([117647], run.After("USART1 baud ").Select(line => int.Parse(line[12..], CultureInfo.InvariantCulture)));
        Assert.Equal("hello from USART1\r\nabc\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Equal(["hello from USART1", "abc"], run.After("USART1: ").Select(line => line[8..]));
        Assert.Equal(["4 bytes on USART1"], ConsoleLines(run));
        Assert.Empty(run.After("USART0"));
        Assert.Empty(run.After("USB error"));
    }

    /// <summary>
    /// The touch (the port at 1200 baud with DTR on, then off: CDC.cpp's trigger is SET_CONTROL_LINE_STATE with DTR off
    /// while the line coding is 1200) writes 0x7777 at 0x0800, keeps what was there at RAMEND - 1, and the watchdog
    /// resets the chip 16K cycles of its 128 kHz oscillator later (WDTO_120MS); under a LUFA bootloader (0xDCFB at
    /// FLASHEND - 1) the key goes at RAMEND - 1; DTR on again at another speed cancels it.
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_1200_baud_touch_stores_the_bootloaders_key_and_resets_the_chip_through_the_watchdog()
    {
        var hex = Build("Ticks", Ticks);

        var caterina = await RunAsync(hex, 1000, "--usb-touch", "400");
        var lufa = await RunAsync(hex, 1000, "--usb-touch", "400", "--bootloader", "lufa");
        var cancelled = await RunAsync(hex, 1000, "--usb-touch", "400", "--usb-port", "115200:on@450ms");

        var reset = Assert.Single(caterina.After("watchdog reset: "));
        Assert.StartsWith("watchdog reset: MCUSR WDRF set, the bootloader's key 0x7777 at 0x0800 and ", reset);
        Assert.EndsWith(" at 0x0afe (RAMEND - 1); Caterina stays in its bootloader when it finds 0x7777 where it looks", reset);
        Assert.InRange(caterina.Time("watchdog reset") - caterina.Time("USB port: 1200 baud, DTR off"), 120, 135);
        Assert.EndsWith("stopped: the watchdog reset the chip", caterina.Stopped);
        Assert.Equal(["tick 2", "tick 3"], ConsoleLines(caterina)); // the port is closed at 400 ms

        Assert.Contains("the bootloader's key 0x0000 at 0x0800 and 0x7777 at 0x0afe", Assert.Single(lufa.After("watchdog reset: ")));
        Assert.Empty(cancelled.After("watchdog reset"));
        Assert.EndsWith("1000 ms of simulated time have passed", cancelled.Stopped);
        Assert.Contains("tick 9", ConsoleLines(cancelled));
        Assert.All(new[] { caterina, lufa, cancelled }, run => Assert.Empty(run.After("USB error")));
    }

    /// <summary>
    /// The USB port stays on after the program ends (and in Console.Read's wait), so that the PC can still reset the
    /// board into its bootloader for the next upload: on the Pro Micro that reset is the program's own.
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_touch_resets_a_program_that_has_ended_and_one_waiting_in_Console_Read()
    {
        var ended = Build("Ended", """
            using System;
            using ChipSharp.Hardware;

            Timing.DelayMilliseconds(250);
            Console.WriteLine("done");
            """);
        var reading = Build("Reading", """
            using System;

            while (true)
            {
                Console.Write((char)Console.Read());
            }
            """);

        var end = await RunAsync(ended, 1000, "--usb-touch", "500");
        var read = await RunAsync(reading, 1000, "--usb-send", @"echo\r\n@300ms", "--usb-touch", "500");

        Assert.Equal(["done"], ConsoleLines(end));
        Assert.Contains("0x7777 at 0x0800", Assert.Single(end.After("watchdog reset: ")));
        Assert.Equal(["echo"], ConsoleLines(read));
        Assert.Contains("0x7777 at 0x0800", Assert.Single(read.After("watchdog reset: ")));
        Assert.All(new[] { end, read }, run => Assert.Empty(run.After("USB error")));
    }

    /// <summary>
    /// The model's own check: what the datasheet forbids is reported (and the run's exit code is 3), which is how the
    /// runtime's register writes are checked against it: here a program writes them itself, through Registers.
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_model_reports_KILLBK_on_an_IN_endpoint_and_UADD_with_ADDEN_at_once()
    {
        var hex = Build("Misuse", """
            using ChipSharp.Hardware;

            Timing.DelayMilliseconds(300);
            Interrupts.Off();
            Registers.Write(0xe9, 3);       // UENUM: endpoint 3, the console's bulk IN
            Registers.Write(0xe8, 0x7e);    // UEINTX: TXINI and FIFOCON cleared, bit 2 (KILLBK) set
            Registers.Write(0xe3, 0x86);    // UDADDR: UADD 6 and ADDEN at once
            Registers.Write(0xe9, 0);
            while (true)
            {
            }
            """);

        var run = await RunAsync(hex, 400);

        Assert.Equal(3, run.ExitCode);
        Assert.Equal(
            [
                "USB error: UEINTX written 0x7e on IN endpoint 3: KILLBK (bit 2) set, which kills the last bank written",
                "USB error: UDADDR written 0x86: UADD and ADDEN at once (\"ADDEN and UADD shall not be written at the same " +
                    "time\", DS 22.7)",
            ],
            run.After("USB error"));
    }

    /// <summary>
    /// A pulse longer than the period is the whole period on Timer0's and Timer3's pins (D3, D5), the pin held high: past
    /// 40 ms too, whose 640000 clocks an AVR's 16-bit unsigned int made 50176, a pulse of 3.2 ms at 31 Hz.
    /// </summary>
    [AvrSimulatorFact]
    public async Task A_pulse_longer_than_the_period_holds_Timer0s_and_Timer3s_pins_high_past_40_ms_too()
    {
        var hex = Build("PwmLong", """
            using ChipSharp.Hardware;

            Pwm.Output(3, 31);                  // Timer0: 16 MHz / 1024 / 510, 30.64 Hz, 32640 us a period
            Pwm.Output(5, 31);                  // Timer3, in its 8-bit phase correct mode: the same
            Pwm.PulseMicroseconds(3, 16_320);   // half the period: OCR 128, 2 * 128 counts of 64 us
            Pwm.PulseMicroseconds(5, 16_320);
            Timing.DelayMilliseconds(200);
            Pwm.PulseMicroseconds(3, 50_000);   // longer than the period, and than 40 ms
            Pwm.PulseMicroseconds(5, 2_000_000);
            Timing.DelayMilliseconds(200);
            """);

        var run = await RunAsync(hex, 1000);

        Assert.True(run.ExitCode == 0, run.ToString());
        foreach (var pin in new[] { "D3", "D5" })
        {
            var periods = run.Pwm.Where(p => p.Pin == pin).ToList();
            Assert.NotEmpty(periods);
            Assert.All(periods, period => Assert.InRange(period.HighMicroseconds, 16_383, 16_385));
            Assert.Contains(run.After(pin + " ")[^1], new[] { $"{pin} high", $"{pin} PWM steady high" });
        }
    }

    /// <summary>
    /// D9's short pulses and gaps on the Pro Micro, Timer1's compare A as on the Uno: 20, 25 and 40 us made at their counts,
    /// to the simulator's resolution.
    /// </summary>
    [AvrSimulatorFact]
    public async Task D9_makes_pulses_and_gaps_of_20_microseconds_and_up_at_their_counts()
    {
        var hex = Build("PwmD9Short", UnoAnalogPwmSimulatorTests.D9ShortPulses);

        var run = await RunAsync(hex, 200);

        Assert.True(run.ExitCode == 0, run.ToString());
        UnoAnalogPwmSimulatorTests.D9AtTheirCounts(run, [20, 25, 40, 980, 975, 960], UnoAnalogPwmSimulatorTests.Resolution16MHz);
    }

    /// <summary>The console's lines, read over the bulk IN endpoint (not what it wrote last with no line ending).</summary>
    internal static List<string> ConsoleLines(AvrSimulatorRun run) =>
    [
        .. run.After("USB: ").Where(line => !line.EndsWith(" (no line ending)", StringComparison.Ordinal)).Select(line => line[5..]),
    ];

    /// <summary>Runs the .hex in the simulator as the Pro Micro's ATmega32U4.</summary>
    internal static Task<AvrSimulatorRun> RunAsync(string hex, int milliseconds, params string[] options) =>
        AvrSimulator.RunAsync(hex, milliseconds, ["--chip", "atmega32u4", .. options]);

    /// <summary>The C# program <paramref name="source"/> built for the Pro Micro as chipsharp build builds it: the .hex.</summary>
    private string Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        if (!File.Exists(dll))
        {
            File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        }

        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "promicro",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }
}
