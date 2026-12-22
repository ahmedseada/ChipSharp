using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// <c>chipsharp check</c> for a program that uses ChipSharp.Hardware's Wifi now that the ESP32-S3 builds such a program
/// with ESP-IDF (Wi-Fi wave 1's piece C: the handoff of 2026-12-20, 2.1 and 4 C; the owner's decision of 2026-11-29): the
/// check sees the board as loaded, before the build's switch, and a board whose chip file has an <c>"espIdf"</c> block
/// (every S3 board) lets the program call Wifi. In such a program it refuses, once per kind, what the ESP-IDF build has
/// no runtime for yet (the block's <c>"capabilities"</c> turn them off: Storage and the parts that keep data there,
/// ConsolePort; UART1 and UART2, I2C and SPI are on since Wi-Fi wave 2's piece E1: EspIdfPeripheralsE1Tests; PWM, the ADC
/// and the temperature sensor since E2a: EspIdfAnalogE2aTests; the pulse counters, the bit streams and Ws2812Pin since
/// E2b: EspIdfTimingE2bTests), saying
/// "X is not in a program that uses Wifi on 'esp32s3-devkitc' yet: such a program is built with ESP-IDF (...)"; the same
/// program without Wifi passes, as the freestanding build has them all. ADC2's pins (the block's <c>"adc2"</c>) are
/// refused while Wifi is on, now that the shipped block has the ADC (E2a), with ADC1's pins named in the hint. The chips
/// whose radio comes later (the C3, the C5, the C6, the Pico W) still refuse Wifi, in new words:
/// what is planned, that the ESP32-S3 runs it now, and ChipSharp.Components.EspAt, a modem on a serial port, meanwhile.
/// </summary>
public sealed class EspIdfCheckTests : IDisposable
{
    /// <summary>The words of the refusal of each kind the ESP-IDF build has no runtime for yet (the handoff, 2.1), after its X.</summary>
    private const string NotInWifiProgram = " is not in a program that uses Wifi on 'esp32s3-devkitc' yet";

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A program that uses each of Wifi's members once (WifiCheckTests' Connects): four places.</summary>
    private const string Connects = """
        using ChipSharp.Hardware;

        class Program
        {
            static volatile bool connected;
            static volatile uint address;

            static void Main()
            {
                connected = Wifi.Connect("MyNetwork", "password");
                address = Wifi.Address.Value;
                connected = Wifi.IsConnected;
                Wifi.Disconnect();
            }
        }
        """;

    /// <summary>
    /// A Wi-Fi program with everything an ESP-IDF build of wave 1 has (the handoff, 14 item 2): pins, delays, the clock,
    /// the timer and pin events, Interrupts.Off, the console both ways, the heap, try/catch.
    /// </summary>
    private const string WithWhatItHas = """
        using System;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int ticks;

            static void Main()
            {
                Pin.Output(4);
                Pin.Input(5, Pull.Up);
                Pin.WatchRising(5);
                Timing.EveryMilliseconds(10);
                var started = Stopwatch.GetTimestamp();
                if (Wifi.Connect("MyNetwork", "password", 10_000))
                {
                    Console.WriteLine("connected: " + Wifi.Address);
                }

                try
                {
                    var values = new int[2];
                    Console.WriteLine(values[Console.Read()]);
                }
                catch (IndexOutOfRangeException e)
                {
                    Console.WriteLine(e.Message);
                }

                var state = Interrupts.Off();
                Interrupts.Restore(state);
                Timing.DelayMilliseconds(1);
                Console.WriteLine(DateTime.Now.Second + " " + Stopwatch.GetElapsedTime(started).TotalMilliseconds + " " + ticks);
                Wifi.Disconnect();
            }

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(4);
        }
        """;

    [Theory]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32s3-n16r8")]
    public void An_S3_board_lets_a_program_use_Wifi_through_its_ESP_IDF_build(string board)
    {
        var target = Shipped.Load(board);
        Assert.False(target.HasCapability("wifi"));                  // the chip's own build still has no Wi-Fi

        var connects = WholeProgramPass.Check(Load(Connects), target);
        var everything = WholeProgramPass.Check(Load(WithWhatItHas), target);

        Assert.True(connects.IsSupported, connects.Summary);
        Assert.True(everything.IsSupported, everything.Summary);
    }

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c6-supermini")]
    [InlineData("pico-w")]
    public void A_chip_whose_radio_comes_later_refuses_Wifi_saying_what_is_planned_where_it_runs_now_and_EspAt_meanwhile(
        string board)
    {
        var target = Shipped.Load(board);

        var analysis = WholeProgramPass.Check(Load(Connects), target);

        // one line, at Wifi's four places: the radio's plan (the RISC-V chips in wave 2's D2, the Pico W's CYW43439
        // later), the ESP-IDF builds of the S3 and the ESP32 that have it now, and a modem on a serial port for this board today
        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups, group => group.Line.Contains("Wifi", StringComparison.Ordinal)).Line;
        Assert.StartsWith("ChipSharp.Hardware.Wifi", line, StringComparison.Ordinal);
        Assert.Contains($"'{board}'", line, StringComparison.Ordinal);
        Assert.Contains("4 places in Program.Main", line, StringComparison.Ordinal);
        Assert.Contains("planned", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("esp32s3-devkitc", line, StringComparison.Ordinal);
        Assert.Contains("ChipSharp.Components.EspAt", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each kind the S3's ESP-IDF build has no runtime for yet (wave 1's, less E1's serial ports, I2C and SPI, E2a's PWM,
    /// ADC and temperature sensor, and E2b's pulse counters, bit streams and Ws2812Pin: <see cref="BroughtByE2"/>), on the
    /// DevKitC-1, whose freestanding build has them all:
    /// a statement that uses it (twice, where a class has two calls to make), and the names its refusal's X may give (the
    /// class, or the class a part gives its pin or its data to: PartPins, StorageRules).
    /// </summary>
    public static TheoryData<string, string, string[]> Kinds => new()
    {
        { "Storage", "Span<byte> b = stackalloc byte[4]; Storage.Read(0, b); Storage.Write(0, b);", ["Storage"] },
        { "Settings", "Settings.SetInt(1, 42); Console.WriteLine(Settings.GetInt(1));", ["Settings", "Storage"] },
        { "ConsolePort", "ConsolePort.Open(); ConsolePort.WriteByte(65);", ["ConsolePort"] },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void In_a_Wifi_program_what_the_ESP_IDF_build_has_no_runtime_for_yet_is_refused_once_saying_so(string kind,
        string statement, string[] names)
    {
        var target = Shipped.Load("esp32s3-devkitc");
        var console = kind == "ConsolePort" ? "" : "Console.WriteLine(\"start\");";

        var wifi = WholeProgramPass.Check(Load(Program(console + statement + " Wifi.Connect(\"MyNetwork\", \"password\");")),
            target);
        var freestanding = WholeProgramPass.Check(Load(Program(console + statement)), target);

        // one line for the kind (both its calls), in the handoff's words, naming the class; Wifi itself is not refused
        Assert.False(wifi.IsSupported, kind);
        var line = Assert.Single(wifi.Groups, group => group.Line.Contains(NotInWifiProgram, StringComparison.Ordinal)).Line;
        Assert.Contains(names, name => line.Contains(name, StringComparison.Ordinal));
        Assert.Contains("built with ESP-IDF", line, StringComparison.Ordinal);
        Assert.DoesNotContain(wifi.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.Wifi", StringComparison.Ordinal));
        Assert.True(freestanding.IsSupported, $"{kind} without Wifi: {freestanding.Summary}");
    }

    /// <summary>
    /// What Wi-Fi wave 2's pieces E2a (PWM, the ADC, the temperature sensor) and E2b (the pulse counters, the bit streams,
    /// Ws2812Pin) brought to the S3's ESP-IDF build: the statements the rows of <see cref="Kinds"/> had for them before.
    /// </summary>
    public static TheoryData<string, string> BroughtByE2 => new()
    {
        { "esp32s3-devkitc", "Pwm.Output(4, 1000); Pwm.Duty(4, 0.5);" },
        { "esp32s3-devkitc", "Adc.Input(1); Console.WriteLine(Adc.Read(1));" },
        { "esp32s3-devkitc", "Console.WriteLine(Adc.Temperature());" },
        { "esp32s3-devkitc", "PulseCounter.Open(5); Console.WriteLine(PulseCounter.Read(5));" },
        { "esp32s3-devkitc", "Bitstream.Open(38, 300, 625, 1250, 300_000); Bitstream.Write(38, new byte[] { 1, 2, 3 });" },
        { "esp32s3-devkitc", "var strip = new Ws2812Pin(38, new byte[3]); strip.Fill(1, 2, 3); strip.Show();" },
        { "esp32s3-n16r8", "Pwm.Output(4, 1000); Adc.Input(1); Console.WriteLine(Adc.Read(1) + \" \" + Adc.Temperature());" },
        { "esp32s3-n16r8", "PulseCounter.Open(5); Bitstream.Open(4, 300, 625, 1250, 300_000); Bitstream.Write(4, new byte[] { 1 });" },
    };

    [Theory]
    [MemberData(nameof(BroughtByE2))]
    public void In_a_Wifi_program_what_Wi_Fi_wave_2s_E2a_and_E2b_brought_to_the_S3_passes_as_without_Wifi(string board,
        string statement)
    {
        var target = Shipped.Load(board);

        var wifi = WholeProgramPass.Check(Load(Program("Console.WriteLine(\"start\");" + statement +
            " Wifi.Connect(\"MyNetwork\", \"password\");")), target);
        var freestanding = WholeProgramPass.Check(Load(Program("Console.WriteLine(\"start\");" + statement)), target);

        Assert.True(wifi.IsSupported, wifi.Summary);
        Assert.True(freestanding.IsSupported, freestanding.Summary);
    }

    [Fact]
    public void Several_kinds_in_one_Wifi_program_are_one_line_each()
    {
        // the kinds still off in the S3's block (Storage, twice, and ConsolePort) are one line each; E2a's and E2b's
        // (Adc, PulseCounter, Pwm), which were refused here before, are none
        var analysis = WholeProgramPass.Check(Load(Program("""
            Span<byte> b = stackalloc byte[4];
            Storage.Read(0, b);
            Storage.Write(0, b);
            ConsolePort.Open();
            Adc.Input(1);
            PulseCounter.Open(5);
            Pwm.Output(4, 1000);
            Pwm.Output(6, 1000);
            Wifi.Connect("MyNetwork", "password");
            """)), Shipped.Load("esp32s3-devkitc"));

        var lines = analysis.Groups.Select(group => group.Line).Where(line => line.Contains(NotInWifiProgram, StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, lines.Count);
        Assert.Single(lines, line => line.Contains("Storage", StringComparison.Ordinal) && line.Contains("2 places", StringComparison.Ordinal));
        Assert.Single(lines, line => line.Contains("ConsolePort", StringComparison.Ordinal));
        Assert.DoesNotContain(analysis.Groups, group => group.Line.Contains("Pwm", StringComparison.Ordinal)
            || group.Line.Contains("Adc", StringComparison.Ordinal) || group.Line.Contains("PulseCounter", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(11, false)]
    [InlineData(14, false)]
    [InlineData(18, false)]
    [InlineData(1, true)]
    [InlineData(10, true)]
    public void ADC2s_pins_are_refused_while_Wifi_is_on_where_the_ESP_IDF_build_has_the_ADC(int pin, bool adc1)
    {
        // the shipped DevKitC-1, whose ESP-IDF build has the ADC since Wi-Fi wave 2's E2a: ADC2 is the radio's while Wi-Fi
        // is on (the block's "adc2", GPIO 11-20 on the S3: esp32s3.json, ADC2's channels; the DevKitC-1 leaves 19 and 20 to
        // its USB port); ADC1's GPIO 1-10 stay
        var target = Shipped.Load("esp32s3-devkitc");

        var wifi = WholeProgramPass.Check(Load(Program($"Console.WriteLine(Adc.Read({pin})); Wifi.Connect(\"MyNetwork\", \"password\");")),
            target);
        var freestanding = WholeProgramPass.Check(Load(Program($"Console.WriteLine(Adc.Read({pin}));")), target);

        Assert.True(freestanding.IsSupported, freestanding.Summary);
        if (adc1)
        {
            Assert.True(wifi.IsSupported, wifi.Summary);
            return;
        }

        Assert.False(wifi.IsSupported);
        var line = Assert.Single(wifi.Groups, group => group.Line.Contains("ADC2", StringComparison.Ordinal)).Line;
        Assert.Contains($"GPIO {pin}", line, StringComparison.Ordinal);
        Assert.Matches("Wi-?Fi", line);
    }

    [Fact]
    public void On_the_shipped_DevKitC_1_whose_ESP_IDF_build_has_the_ADC_now_an_ADC2_pin_is_refused_as_ADC2s_not_as_the_ADC()
    {
        // wave 1 refused the ADC as a whole here (the ADC's "not in a program that uses Wifi" line); since Wi-Fi wave 2's
        // E2a the block has the ADC, so the line is ADC2's, naming ADC1's pins
        var analysis = WholeProgramPass.Check(Load(Program("Console.WriteLine(Adc.Read(11)); Wifi.Connect(\"MyNetwork\", \"password\");")),
            Shipped.Load("esp32s3-devkitc"));

        Assert.DoesNotContain(analysis.Groups, group => group.Line.Contains(NotInWifiProgram, StringComparison.Ordinal));
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("Adc cannot read GPIO 11 in a program that uses Wifi on 'esp32s3-devkitc': GPIO 11 is one of ADC2's",
            line, StringComparison.Ordinal);
        Assert.EndsWith("Use one of ADC1's pins instead: GPIO 1, 2, 3, 4, 5, 6, 7, 8, 9, 10.", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32s3-n16r8")]
    public void Every_guard_an_ESP_IDF_build_turns_off_is_one_the_check_refuses(string board)
    {
        // a contract function whose guard the board has and its ESP-IDF build does not: the runtime there does not define
        // it, so the check must refuse its class in a Wifi program (EspIdfRules' kinds), not leave it to ESP-IDF's link
        var target = Shipped.Load(board);
        var variant = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        var off = HardwareContract.Functions
            .Where(function => function.Guard is { } guard && !guard.StartsWith("interrupts.", StringComparison.Ordinal)
                && HardwareContract.Has(target, guard) && !HardwareContract.Has(variant, guard))
            .Select(function => function.Guard!).Distinct().Order(StringComparer.Ordinal).ToList();

        Assert.NotEmpty(off);
        Assert.All(off, guard => Assert.Contains(guard, EspIdfRules.Capabilities));
        Assert.True(HardwareContract.Has(variant, "wifi"));
    }

    /// <summary><paramref name="statements"/> as a program's Main, with ChipSharp.Hardware and ChipSharp.Components.</summary>
    private static string Program(string statements) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                {{statements}}
            }
        }
        """;

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "EspIdfCheck");
        return IlAssembly.Load(bytes, "EspIdfCheck.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
