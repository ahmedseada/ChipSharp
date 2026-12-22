using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Runtime.Atmega328p;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Arduino Nano, the targets "nano" (optiboot, 115200 baud) and "nano-old-bootloader" (ATmegaBOOT, 57600 baud): the
/// Uno's chip and clock (atmega328p.json), with the Nano's flash, bootloader speed, name and analog inputs in its board
/// file. A6 and A7, the TQFP's ADC6 and ADC7 (20 and 21), are analog inputs only: chipsharp check takes them for Adc and
/// refuses them for Pin, Pin.Watch and Pwm, where the Uno refuses 20 and 21 for all four; the runtime reads them, from
/// the board header it writes for the target (<see cref="Atmega328pRuntime.BoardHeader"/>), as avr8js does; both boards
/// build as chipsharp build builds them.
/// </summary>
public sealed class NanoBoardTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Both_Nanos_are_the_Unos_chip_and_clock_with_30_KB_of_flash_and_their_bootloaders_speed()
    {
        var uno = Shipped.Load("uno");
        var nano = Shipped.Load("nano");
        var old = Shipped.Load("nano-old-bootloader");

        Assert.Equal(["nano", "atmega328p", "avr"], nano.InheritanceChain);
        Assert.Equal(["nano-old-bootloader", "nano", "atmega328p", "avr"], old.InheritanceChain);
        Assert.All(new[] { nano, old }, board =>
        {
            Assert.True(board.IsComplete);
            // flashed by ChipSharp's own STK500 client (avr-serial), avrdude its fallback (--flasher avrdude)
            Assert.Equal(("llvm", "zig", "atmega328p", "hex", "avr-serial"),
                (board.Backend, board.Toolchain, board.Runtime, board.Image, board.Flasher));
            Assert.Equal(("16000000", "atmega328p"), (board.Setting("clockHz"), board.Setting("mmcu")));
            // 30 KB: the Nano's fuses keep a 2 KB boot section, whichever bootloader is in it (boards.txt: 30720)
            Assert.Equal(new MemoryRegion(0, 30720), board.Memory["flash"]);
            Assert.Equal(uno.Memory["ram"], board.Memory["ram"]);
            Assert.Equal("13", board.Pins["LED"]);
            Assert.Equal("Arduino Nano", board.Setting("boardName"));

            // the Uno's capabilities and events, but two more analog inputs
            Assert.Equal("8", board.Capabilities["adc"]);
            Assert.Equal(uno.Capabilities.Where(c => c.Key != "adc"), board.Capabilities.Where(c => c.Key != "adc"));
            Assert.Equal(uno.Settings["interrupts"]!.ToJsonString(), board.Settings["interrupts"]!.ToJsonString());
            var functions = board.Settings["pinFunctions"]!;
            Assert.Equal("[14,15,16,17,18,19,20,21]", functions["adc"]!.ToJsonString());
            Assert.Equal(uno.Settings["pinFunctions"]!["pwm"]!.ToJsonString(), functions["pwm"]!.ToJsonString());
            Assert.Equal("[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19]", functions["pin"]!.ToJsonString());
            Assert.Equal(functions["pin"]!.ToJsonString(), functions["pinEvent"]!.ToJsonString());
            var names = board.Settings["pinNames"]!.AsArray().Select(name => name!.GetValue<string>()).ToList();
            Assert.Equal([.. uno.Settings["pinNames"]!.AsArray().Select(name => name!.GetValue<string>()), "A6", "A7"], names);
        });
        Assert.Equal(new AvrdudeSettings("arduino", "atmega328p", 115200), AvrdudeSettings.Read(nano));
        Assert.Equal(new AvrdudeSettings("arduino", "atmega328p", 57600), AvrdudeSettings.Read(old));

        // the Uno keeps optiboot's 512 bytes, its DIP's six analog inputs and its name
        Assert.Equal(new MemoryRegion(0, 32256), uno.Memory["flash"]);
        Assert.Equal(("6", "[14,15,16,17,18,19]", "Arduino Uno"),
            (uno.Capabilities["adc"], uno.Settings["pinFunctions"]!["adc"]!.ToJsonString(), uno.Setting("boardName")));
    }

    [Fact]
    public void Check_takes_A6_and_A7_as_analog_inputs_on_the_Nano()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Adc.Input(14);
                    Adc.Input(20);
                    Adc.Input(21);
                    Console.WriteLine(Adc.Read(20) + Adc.Volts(21) + Adc.Read(14));
                    Pin.Output(13);
                    Pin.Watch(19);
                    Pwm.Output(9, 50);
                }

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(13);
            }
            """), Shipped.Load("nano"));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Fact]
    public void Check_refuses_A6_and_A7_as_pins_watched_pins_and_PWM_outputs_on_the_Nano()
    {
        var lines = Problems(Shipped.Load("nano"));

        Has(lines,
            "pin 20 (A6) cannot be a pin a program uses on the target 'nano'",
            "pin 21 (A7) cannot be a pin a program uses on the target 'nano'",
            "A pin a program uses can be pins 0 to 19 (D0 to A5).",
            "pin 20 (A6) cannot be watched (the pin event) on the target 'nano'",
            "pin 21 (A7) cannot be watched (the pin event) on the target 'nano'",
            "Watched (the pin event) can be pins 0 to 19 (D0 to A5).",
            "pin 21 (A7) cannot be a PWM output on the target 'nano'",
            "A PWM output can be pins 3 (D3), 5 (D5), 6 (D6), 9 (D9) or 11 (D11).",
            "GPIO 22 cannot be an analog input on the target 'nano'",
            "An analog input can be pins 14 to 21 (A0 to A7).");
        Assert.DoesNotContain(lines, line => line.StartsWith("pin 20 (A6) cannot be an analog input", StringComparison.Ordinal)
            || line.StartsWith("pin 21 (A7) cannot be an analog input", StringComparison.Ordinal));
    }

    [Fact]
    public void Check_refuses_20_and_21_on_the_Uno_for_Adc_Pin_Watch_and_PWM()
    {
        var lines = Problems(Shipped.Load("uno"));

        Has(lines,
            "GPIO 20 cannot be an analog input on the target 'uno'",
            "GPIO 21 cannot be an analog input on the target 'uno'",
            "An analog input can be pins 14 to 19 (A0 to A5).",
            "GPIO 20 cannot be a pin a program uses on the target 'uno'",
            "GPIO 21 cannot be a pin a program uses on the target 'uno'",
            "A pin a program uses can be pins 0 to 19 (D0 to A5).",
            "GPIO 20 cannot be watched (the pin event) on the target 'uno'",
            "GPIO 21 cannot be watched (the pin event) on the target 'uno'",
            "GPIO 21 cannot be a PWM output on the target 'uno'");
    }

    [Fact]
    public async Task Chipsharp_check_takes_and_refuses_the_Nanos_pins_as_the_whole_program_pass_does()
    {
        var takes = Dll(Path.Combine(_scratch, "takes"), "Analog", """
            using ChipSharp.Hardware;

            Adc.Input(20);
            Adc.Input(21);
            System.Console.WriteLine(Adc.Read(20) + Adc.Read(21));
            """);
        var refuses = Dll(Path.Combine(_scratch, "refuses"), "Pins", """
            using ChipSharp.Hardware;

            Pin.Output(20);
            Pwm.Output(21, 1000);
            """);

        var nano = await ChipSharpCli.RunAsync("check", takes, "-t", "nano");
        var old = await ChipSharpCli.RunAsync("check", takes, "-t", "nano-old-bootloader");
        var uno = await ChipSharpCli.RunAsync("check", takes, "-t", "uno");
        var pins = await ChipSharpCli.RunAsync("check", refuses, "-t", "nano");

        Assert.True(nano.ExitCode == 0, nano.Error);
        Assert.True(old.ExitCode == 0, old.Error);
        Assert.Equal(1, uno.ExitCode);
        Assert.Contains("GPIO 20 cannot be an analog input on the target 'uno'", uno.Error, StringComparison.Ordinal);
        Assert.Equal(1, pins.ExitCode);
        Assert.Contains("pin 20 (A6) cannot be a pin a program uses on the target 'nano'", pins.Error, StringComparison.Ordinal);
        Assert.Contains("pin 21 (A7) cannot be a PWM output on the target 'nano'", pins.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_runtime_writes_each_boards_analog_inputs_and_name_into_its_header()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("bare-chip", """{ "inherits": "atmega328p" }"""),
            ("four-inputs", """{ "inherits": "uno", "boardName": "Board \"4\"", "pinFunctions": { "adc": [14, 15, 16, 17] } }"""),
            ("gap", """{ "inherits": "nano", "pinFunctions": { "adc": [14, 15, 16, 17, 18, 19, 21] } }"""),
            ("nine", """{ "inherits": "nano", "pinFunctions": { "adc": [14, 15, 16, 17, 18, 19, 20, 21, 22] } }""")));
        static string Define(string header, string name) =>
            header.Split('\n').Single(line => line.StartsWith($"#define {name} ", StringComparison.Ordinal))[(name.Length + 9)..];

        var uno = Atmega328pRuntime.BoardHeader(Shipped.Load("uno"));
        var nano = Atmega328pRuntime.BoardHeader(Shipped.Load("nano"));

        Assert.Equal(("6u", "\"pins 14 to 19 (A0 to A5)\"", "\"A0 to A3\"", "\"the Arduino Uno\""),
            (Define(uno, "ATMEGA328P_ANALOG_INPUTS"), Define(uno, "ATMEGA328P_ANALOG_PINS"),
                Define(uno, "ATMEGA328P_ANALOG_BESIDE_I2C"), Define(uno, "ATMEGA328P_BOARD")));
        Assert.Equal(("8u", "\"pins 14 to 21 (A0 to A7)\"", "\"A0 to A3, A6 or A7\"", "\"the Arduino Nano\""),
            (Define(nano, "ATMEGA328P_ANALOG_INPUTS"), Define(nano, "ATMEGA328P_ANALOG_PINS"),
                Define(nano, "ATMEGA328P_ANALOG_BESIDE_I2C"), Define(nano, "ATMEGA328P_BOARD")));
        Assert.Equal(nano, Atmega328pRuntime.BoardHeader(Shipped.Load("nano-old-bootloader"))
            .Replace("'nano-old-bootloader'", "'nano'", StringComparison.Ordinal));
        Assert.Contains(new GeneratedFile(Atmega328pRuntime.BoardHeaderFileName, nano),
            new Atmega328pRuntime().Startup(Shipped.Load("nano")).Files);

        // a target without a board's name is named by its own; the name is a C string
        Assert.Equal("\"the target 'bare-chip'\"", Define(Atmega328pRuntime.BoardHeader(targets.Load("bare-chip")), "ATMEGA328P_BOARD"));
        var four = Atmega328pRuntime.BoardHeader(targets.Load("four-inputs"));
        Assert.Equal(("4u", "\"pins 14 to 17 (A0 to A3)\"", "\"A0 to A3\"", "\"the Board \\\"4\\\"\""),
            (Define(four, "ATMEGA328P_ANALOG_INPUTS"), Define(four, "ATMEGA328P_ANALOG_PINS"),
                Define(four, "ATMEGA328P_ANALOG_BESIDE_I2C"), Define(four, "ATMEGA328P_BOARD")));

        // the ADC reads pin 14 + n on its input n, ADC0 to ADC7: nothing else is an analog input of this chip
        Assert.All(new[] { "gap", "nine" }, name => Assert.StartsWith(
            $"Target '{name}': the atmega328p runtime reads the analog inputs A0 to A7 as pins 14 to 21, the ADC's inputs 0 to 7",
            Assert.Throws<ChipSharpException>(() => Atmega328pRuntime.BoardHeader(targets.Load(name))).Message));
    }

    [AvrFact]
    public async Task Chipsharp_build_makes_a_hex_for_both_Nanos_with_30_KB_of_flash()
    {
        var dll = Dll(Path.Combine(_scratch, "dll"), "NanoKnob", """
            using ChipSharp.Hardware;

            Adc.Input(20);
            Pin.Output(13);
            while (true)
            {
                Pin.Write(13, Adc.Read(20) > 512);
                Timing.DelayMilliseconds(100);
            }
            """);

        foreach (var target in new[] { "nano", "nano-old-bootloader" })
        {
            var output = Path.Combine(_scratch, target);
            var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", output, "--no-cache");

            Assert.True(exitCode == 0, error);
            var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(Path.Combine(output, "NanoKnob.hex"), lines[0]);
            Assert.Matches(@"^flash \d\.\d KB of 30 KB \(\d+\.\d%\), RAM \d+ bytes of 2 KB \(stack 512 bytes reserved\)$", lines[1]);
            Assert.StartsWith(":", await File.ReadAllTextAsync(lines[0]));
        }
    }

    [AvrSimulatorFact]
    public async Task The_Nanos_ADC_reads_A6_and_A7_in_avr8js_and_leaves_port_C_and_DIDR0_alone()
    {
        var hex = Build("nano", "Analog", """
            using System;
            using ChipSharp.Hardware;

            Say.Open();
            Registers.Write(0x28, 0xc0);         // PORTC: PC6's and bit 7's, which A6 and A7 must leave as they are
            I2c.Open(0, 18, 19, 100_000);         // A4 and A5 are the bus's now, A6 and A7 are not
            Adc.Input(14);
            Adc.Input(20);
            Adc.Input(21);
            Say.Hex((int)Registers.Read(0x7e));  // DIDR0: A0's digital input off, and nothing else
            Say.Space();
            Say.Hex((int)Registers.Read(0x28) & 0xc0);
            Say.Line();
            Show();
            Timing.DelayMilliseconds(50);
            Show();

            static void Show()
            {
                Say.Number(Adc.Read(20));
                Say.Space();
                Say.Number(Adc.Read(21));
                Say.Space();
                Say.Number((int)(Adc.Volts(21) * 1000));
                Say.Space();
                Say.Number(Adc.Read(14));
                Say.Line();
            }
            """ + UnoSay.Source);

        var run = await AvrSimulator.RunAsync(hex, 200,
            "--adc", "A6=1V", "--adc", "A7=700", "--adc", "A0=5V", "--adc", "A6=4V@20ms", "--adc", "A7=0V@20ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Contains("input: A6 4.000 V (819)", run.After("input: A6"));
        // volts / 5 V * 1024: 1 V reads 204, 4 V 819; 700 is 3.417 V
        Assert.Equal("01 C0\n204 700 3417 1023\n819 0 0 1023\n", Encoding.ASCII.GetString(run.Usart0));
    }

    public static TheoryData<string, string, string> Mistakes() => new()
    {
        {
            "nano", "Adc.Input(Value(22));",
            "System.ArgumentException: Pin 22 is not an analog input: on the Arduino Nano they are pins 14 to 21 (A0 to A7). " +
                "(Parameter 'pin')"
        },
        {
            "nano", "I2c.Open(0, 18, 19, 100_000); Adc.Input(Value(19));",
            "System.InvalidOperationException: Pin 19 (A5) is the I2C bus's (I2c.Open: SDA on A4, SCL on A5), so it cannot " +
                "be an analog input. Use A0 to A3, A6 or A7."
        },
        {
            "nano-old-bootloader", "Uart.Open(0, Value(4), 0, 9600);",
            "System.ArgumentException: Pin 4 cannot be UART0's TX: on the Arduino Nano it is pin 1 (D1). (Parameter 'tx')"
        },
        {
            "nano", "Pwm.Output(Value(20), 1000);",
            "System.ArgumentException: Pin 20 is not a PWM pin: on the Arduino Nano they are pins 3, 5, 6, 9 and 11 (D3, D5, " +
                "D6, D9, D11). (Parameter 'pin')"
        },
        {
            "uno", "Adc.Input(Value(20));",
            "System.ArgumentException: Pin 20 is not an analog input: on the Arduino Uno they are pins 14 to 19 (A0 to A5). " +
                "(Parameter 'pin')"
        },
    };

    /// <summary>The runtime's messages name the board and its analog inputs as its file does; the Uno's are as they were.</summary>
    [AvrSimulatorTheory]
    [MemberData(nameof(Mistakes))]
    public async Task A_mistake_the_chip_finds_names_the_board_and_its_analog_inputs(string target, string code, string message)
    {
        var hex = Build(target, "Mistake", $$"""
            using System;
            using ChipSharp.Hardware;

            {{code}}

            partial class Program
            {
                static int Value(int value) => value;
            }
            """);

        var run = await AvrSimulator.RunAsync(hex, 1000);

        Assert.Equal(3, run.ExitCode);
        Assert.Contains("the program hit a breakpoint", run.Stopped);
        Assert.Equal($"Unhandled exception. {message}\r\n", Encoding.UTF8.GetString(run.Usart0));
    }

    /// <summary>The lines of the check's problems with a program that gives 20, 21 and 22 to Adc, Pin, Pin.Watch and Pwm.</summary>
    private static List<string> Problems(TargetDescription target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Adc.Input(20);
                    Adc.Input(21);
                    Adc.Input(22);
                    Pin.Output(20);
                    Pin.Input(21, Pull.Up);
                    Pin.Write(20, true);
                    Pin.Toggle(21);
                    Console.WriteLine(Pin.Read(20));
                    Pin.Watch(20);
                    Pin.WatchRising(21);
                    Pwm.Output(21, 1000);
                }

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(13);
            }
            """), target);

        Assert.False(analysis.IsSupported);
        return [.. analysis.Groups.Select(group => group.Line)];
    }

    /// <summary>Each part is the start or the end of one of the lines.</summary>
    private static void Has(List<string> lines, params string[] parts) =>
        Assert.All(parts, part => Assert.True(lines.Any(line => line.StartsWith(part, StringComparison.Ordinal)
            || line.EndsWith(part, StringComparison.Ordinal)), $"no line starts or ends with \"{part}\":\n{string.Join("\n", lines)}"));

    /// <summary><paramref name="source"/> compiled against ChipSharp.Hardware into &lt;name&gt;.dll in <paramref name="folder"/>.</summary>
    private static string Dll(string folder, string name, string source)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return dll;
    }

    /// <summary>The C# program <paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it: the .hex.</summary>
    private string Build(string target, string name, string source)
    {
        var folder = Path.Combine(_scratch, target, name);
        var dll = Dll(folder, name, source);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }
}
