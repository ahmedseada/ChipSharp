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
/// no runtime for yet (the block's <c>"capabilities"</c> turn them off: UART1 and UART2, I2C, SPI, PWM, the ADC, the
/// pulse counters, the bit streams and Ws2812Pin, Storage and the parts that keep data there, ConsolePort), saying
/// "X is not in a program that uses Wifi on 'esp32s3-devkitc' yet: such a program is built with ESP-IDF (...)"; the same
/// program without Wifi passes, as the freestanding build has them all. ADC2's pins (the block's <c>"adc2"</c>) are
/// refused while Wifi is on, on a board whose ESP-IDF build has the ADC (a test board's here: wave 2's piece E brings
/// it). The chips whose radio comes later (the ESP32, the C3, the C5, the C6, the Pico W) still refuse Wifi, in new words:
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
    [InlineData("esp32-devkitc")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c6-supermini")]
    [InlineData("pico-w")]
    public void A_chip_whose_radio_comes_later_refuses_Wifi_saying_what_is_planned_where_it_runs_now_and_EspAt_meanwhile(
        string board)
    {
        var target = Shipped.Load(board);

        var analysis = WholeProgramPass.Check(Load(Connects), target);

        // one line, at Wifi's four places: the radio's plan (the ESP32 in wave 2, the RISC-V chips after it, the Pico W's
        // CYW43439 later), the ESP-IDF build of the S3 that has it now, and a modem on a serial port for this board today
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
    /// Each kind an ESP-IDF build of wave 1 has no runtime for, on the DevKitC-1, whose freestanding build has them all:
    /// a statement that uses it (twice, where a class has two calls to make), and the names its refusal's X may give (the
    /// class, or the class a part gives its pin or its data to: PartPins, StorageRules).
    /// </summary>
    public static TheoryData<string, string, string[]> Kinds => new()
    {
        { "UART1", "Uart.Open(1, tx: 17, rx: 18, baud: 9600); Uart.WriteByte(1, 65);", ["Uart"] },
        { "I2C", "I2c.Open(0, sda: 8, scl: 9, frequency: 100_000); I2c.Probe(0, 0x3C);", ["I2c"] },
        { "SPI", "Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 1_000_000, mode: 0); Spi.Write(0, new byte[] { 1 });", ["Spi"] },
        { "PWM", "Pwm.Output(4, 1000); Pwm.Duty(4, 0.5);", ["Pwm"] },
        { "ADC", "Adc.Input(1); Console.WriteLine(Adc.Read(1));", ["Adc"] },
        { "the temperature sensor", "Console.WriteLine(Adc.Temperature());", ["Adc"] },
        { "pulse counters", "PulseCounter.Open(5); Console.WriteLine(PulseCounter.Read(5));", ["PulseCounter"] },
        { "bit streams", "Bitstream.Open(38, 300, 625, 1250, 300_000); Bitstream.Write(38, new byte[] { 1, 2, 3 });", ["Bitstream"] },
        { "Ws2812Pin", "var strip = new Ws2812Pin(38, new byte[3]); strip.Fill(1, 2, 3); strip.Show();", ["Ws2812Pin", "Bitstream"] },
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

    [Fact]
    public void Several_kinds_in_one_Wifi_program_are_one_line_each()
    {
        var analysis = WholeProgramPass.Check(Load(Program("""
            I2c.Open(0, sda: 8, scl: 9, frequency: 100_000);
            Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 1_000_000, mode: 0);
            Pwm.Output(4, 1000);
            Pwm.Output(6, 1000);
            Wifi.Connect("MyNetwork", "password");
            """)), Shipped.Load("esp32s3-devkitc"));

        var lines = analysis.Groups.Select(group => group.Line).Where(line => line.Contains(NotInWifiProgram, StringComparison.Ordinal))
            .ToList();
        Assert.Equal(3, lines.Count);
        Assert.Single(lines, line => line.Contains("Pwm", StringComparison.Ordinal) && line.Contains("2 places", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(11, false)]
    [InlineData(14, false)]
    [InlineData(18, false)]
    [InlineData(1, true)]
    [InlineData(10, true)]
    public void ADC2s_pins_are_refused_while_Wifi_is_on_where_the_ESP_IDF_build_has_the_ADC(int pin, bool adc1)
    {
        // a board whose ESP-IDF build has the ADC (wave 2's piece E brings it to the chip's block): ADC2 is the radio's
        // while Wi-Fi is on (the block's "adc2", GPIO 11-20 on the S3: esp32s3.json, ADC2's channels; the DevKitC-1
        // leaves 19 and 20 to its USB port); ADC1's GPIO 1-10 stay
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-idf-adc", """{ "inherits": "esp32s3-devkitc", "espIdf": { "capabilities": { "adc": 20 } } }""")));
        var target = targets.Load("esp32s3-idf-adc");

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
    public void On_the_shipped_DevKitC_1_whose_ESP_IDF_build_has_no_ADC_yet_an_ADC2_pin_is_refused_as_the_ADC()
    {
        // wave 1: the ADC as a whole is not in an ESP-IDF build yet, so the ADC's line, not ADC2's
        var analysis = WholeProgramPass.Check(Load(Program("Console.WriteLine(Adc.Read(11)); Wifi.Connect(\"MyNetwork\", \"password\");")),
            Shipped.Load("esp32s3-devkitc"));

        var line = Assert.Single(analysis.Groups, group => group.Line.Contains(NotInWifiProgram, StringComparison.Ordinal)).Line;
        Assert.Contains("Adc", line, StringComparison.Ordinal);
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
