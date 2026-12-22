using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Image.Hex;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Attiny85;
using ChipSharp.Runtime.Avr;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The ATtiny85, the target "attiny85" (the chip on its own at 8 MHz, flashed through an Arduino Uno as ISP) and its board
/// "digispark" (16.5 MHz, micronucleus), not yet tried on a real chip: their target files (8 KB of flash, 6012 bytes below
/// micronucleus, 512 bytes of RAM, 15 vectors, the console's pin), what chipsharp check takes and refuses on them (no
/// UART, no Console.Read), the runtime "attiny85" (registered, native only, the board header it writes with the timing
/// it takes from the clock, every function of the hardware contract) and programs built for them as chipsharp build
/// builds them: the vector table of 15 RJMPs with the runtime's handlers in it, and no instruction the avr25 core lacks
/// (MUL, JMP, CALL). Checked on the PC only, as the examples are (Attiny85ExampleTests).
/// </summary>
public sealed class Attiny85BoardTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_ATtiny85_on_its_own_runs_at_8_MHz_with_its_8_KB_flashed_through_an_Uno_as_ISP()
    {
        var chip = Shipped.Load("attiny85");

        Assert.Equal(["attiny85", "avr"], chip.InheritanceChain);
        Assert.True(chip.IsComplete);
        // through ArduinoISP by ChipSharp's own client (avr-serial), avrdude its fallback (--flasher avrdude)
        Assert.Equal(("llvm", "zig", "attiny85", "hex", "avr-serial"), (chip.Backend, chip.Toolchain, chip.Runtime, chip.Image, chip.Flasher));
        Assert.Equal("[\"avrdude\"]", chip.Settings["tools"]!["fallback"]!.ToJsonString());
        Assert.Equal(("8000000", "attiny85", "15", "ATtiny85"),
            (chip.Setting("clockHz"), chip.Setting("mmcu"), chip.Setting("vectors"), chip.Setting("boardName")));
        // 8 KB of flash; 512 bytes of RAM from 0x60 (iotn85.h: RAMSTART 0x60, RAMEND 0x25f)
        Assert.Equal(new MemoryRegion(0, 8192), chip.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x60, 512), chip.Memory["ram"]);
        // through ISP: STK500 v1 at 19200 baud (ArduinoISP's), the flash erased first, the port given
        Assert.Equal(new AvrdudeSettings("stk500v1", "attiny85", 19200, Touch1200: false, Isp: true), AvrdudeSettings.Read(chip));
        Assert.Equal(("3", "115200"), (chip.Setting("consoleTx.pin"), chip.Setting("consoleTx.baud")));

        var functions = chip.Settings["pinFunctions"]!;
        Assert.Equal("[0,1,2,3,4]", functions["pin"]!.ToJsonString());
        Assert.Equal("[0,1,2,3,4]", functions["pinEvent"]!.ToJsonString());
        Assert.Equal("[2,3,4]", functions["adc"]!.ToJsonString());
        Assert.Equal("[1,4]", functions["pwm"]!.ToJsonString());
        Assert.Equal(("3", "2", "0", "true", "false"), (chip.Capabilities["adc"], chip.Capabilities["pwm"],
            chip.Capabilities["uart"], chip.Capabilities["adcTemperature"], chip.Capabilities["consoleInput"]));
        Assert.Equal([15, 16], Interrupts.ForTarget(chip).Values.OrderBy(i => i.Number).Select(i => i.Number));

        // native only: no interpreter settings, no live loader; the runtime is the build's
        Assert.Null(chip.Settings["vm"]);
        Assert.Null(DefaultComponents.LiveLoader("attiny85"));
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), chip, "Test", _scratch));
        Assert.IsType<Attiny85Runtime>(registry.Get<IArchRuntime>("attiny85"));
        Assert.Equal(15, AvrRuntime.VectorCount(chip));
    }

    [Fact]
    public void The_Digispark_is_the_ATtiny85_at_16_5_MHz_with_6012_bytes_below_micronucleus()
    {
        var board = Shipped.Load("digispark");

        Assert.Equal(["digispark", "attiny85", "avr"], board.InheritanceChain);
        Assert.True(board.IsComplete);
        // ChipSharp's own micronucleus 2.x client (micronucleus-usb), the micronucleus tool its fallback
        Assert.Equal(("attiny85", "micronucleus-usb", "60"), (board.Runtime, board.Flasher, board.Setting("micronucleus.timeout")));
        Assert.Equal("[\"micronucleus\"]", board.Settings["tools"]!["fallback"]!.ToJsonString());
        Assert.Equal(("16500000", "Digispark", "1"), (board.Setting("clockHz"), board.Setting("boardName"), board.Pins["LED"]));
        // Digistump's boards.txt: digispark-tiny.upload.maximum_size=6012
        Assert.Equal(new MemoryRegion(0, 6012), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x60, 512), board.Memory["ram"]);
        // the console on P0, off the USB pins (P3, P4) and the LED (P1)
        Assert.Equal(("0", "115200"), (board.Setting("consoleTx.pin"), board.Setting("consoleTx.baud")));
        Assert.Equal("[\"P0\",\"P1\",\"P2\",\"P3\",\"P4\",\"P5\"]", board.Settings["pinNames"]!.ToJsonString());
        // Timer1's one frequency for its two outputs, from the chip's file
        Assert.Equal("[4,1031250]", board.Settings["pwm"]!["frequency"]!.ToJsonString());
        Assert.Equal("[1,4]", board.Settings["pwm"]!["timers"]![0]!["pins"]!.ToJsonString());
    }

    [Fact]
    public void The_runtimes_files_are_the_AVR_runtimes_its_own_and_the_board_header_with_no_live_loader()
    {
        var board = Shipped.Load("digispark");
        var runtime = new Attiny85Runtime();

        Assert.Equal(
            [.. new AvrRuntime().Startup(board).Files.Select(f => f.FileName), Attiny85Runtime.BoardHeaderFileName,
                Attiny85Runtime.SourceFileName, Attiny85Runtime.ConsoleFileName, Attiny85Runtime.FloatTextFileName,
                Attiny85Runtime.UsiFileName, Attiny85Runtime.AdcFileName, Attiny85Runtime.PwmFileName,
                Attiny85Runtime.FailuresFileName, AvrRuntime.BitstreamChipFileName, AvrRuntime.BitstreamFileName,
                AvrRuntime.BitstreamLoopsFileName],
            runtime.Startup(board).Files.Select(f => f.FileName));
        Assert.Equal([AvrRuntime.VectorsFileName, Attiny85Runtime.InterruptsFileName, Attiny85Runtime.EventsFileName],
            runtime.InterruptEntry(board).Files.Select(f => f.FileName));
        Assert.IsNotAssignableFrom<ILiveLoaderRuntime>(runtime);

        // the handlers by avr-libc's vector numbers (iotnx5.h; the datasheet's Table 9-1 less one): INT0, PCINT0 and
        // TIM0_COMPA through the events' entries, TIM0_OVF (the clock) in C
        var entries = Attiny85Runtime.Source(Attiny85Runtime.InterruptsFileName).Content.ReplaceLineEndings("\n");
        foreach (var (vector, source) in new[] { (1, 0), (2, 1), (10, 2) })
        {
            Assert.Contains($"    entry {vector}, {source}\n", entries);
        }

        Assert.Contains("    rcall chipsharp_interrupt\n", entries); // avr25: no CALL
        Assert.Contains("__attribute__((signal)) void __vector_5(void)",
            Attiny85Runtime.Source(Attiny85Runtime.SourceFileName).Content);
        // OSCCAL (0x51) is micronucleus's to tune: the runtime never names it
        Assert.All(runtime.Startup(board).Files.Concat(runtime.InterruptEntry(board).Files)
                .Where(f => f.FileName.StartsWith("attiny85_", StringComparison.Ordinal)),
            file =>
            {
                Assert.DoesNotContain("#define OSCCAL", file.Content, StringComparison.Ordinal);
                Assert.DoesNotContain("0x51", file.Content, StringComparison.Ordinal);
            });
        Assert.DoesNotContain(runtime.Startup(board).Files, f => f.FileName.Contains("live", StringComparison.Ordinal));
    }

    /// <summary>
    /// The board header: the board's name, the console's pin and its bit's cycles (69 at 8 MHz, 143 at 16.5 MHz, in a loop
    /// of 4 cycles a turn, 9 + 4 * DELAY + EXTRA), Timer0's clock / 64 (a count of 8 us at 8 MHz, of 128/33 us at 16.5 MHz,
    /// a round of 2048 us and of 992 32/33 us), the ADC's prescaler (125 and 129 kHz), the analog inputs and PWM pins.
    /// </summary>
    [Fact]
    public void The_runtime_writes_the_boards_name_console_timing_analog_inputs_and_PWM_pins_into_its_header()
    {
        var chip = Attiny85Runtime.BoardHeader(Shipped.Load("attiny85"));
        var digispark = Attiny85Runtime.BoardHeader(Shipped.Load("digispark"));

        string[] chipLines =
        [
            "#define ATTINY85_BOARD \"the ATtiny85\"", "#define ATTINY85_CLOCK_HZ 8000000ul", "#define ATTINY85_CONSOLE_PIN 3",
            "#define ATTINY85_CONSOLE_PIN_NAME \"pin 3 (PB3)\"", "#define ATTINY85_CONSOLE_BAUD 115200ul",
            "#define ATTINY85_CONSOLE_DELAY 15", "#define ATTINY85_CONSOLE_EXTRA 0", "#define ATTINY85_TIMER0_CLOCK 3",
            "#define ATTINY85_COUNT_SHIFT 3", "#define ATTINY85_COUNT_DIVIDER 1u", "#define ATTINY85_ROUND_US 2048ul",
            "#define ATTINY85_ROUND_PARTS 0u", "#define ATTINY85_CYCLES_PER_US 8", "#define ATTINY85_ADC_PRESCALER 6u",
            "#define ATTINY85_ANALOG_MASK 0x1cu", "#define ATTINY85_ANALOG_PINS \"pins 2 to 4 (PB2 to PB4)\"",
            "#define ATTINY85_PWM_MASK 0x12u", "#define ATTINY85_PWM_PINS \"pins 1 (PB1) and 4 (PB4)\"",
        ];
        Assert.All(chipLines, line => Assert.Contains(line + "\n", chip, StringComparison.Ordinal));
        Assert.Contains("each bit 69 cycles (115942 baud, 0.6% fast)", chip, StringComparison.Ordinal);

        string[] digisparkLines =
        [
            "#define ATTINY85_BOARD \"the Digispark\"", "#define ATTINY85_CLOCK_HZ 16500000ul", "#define ATTINY85_CONSOLE_PIN 0",
            "#define ATTINY85_CONSOLE_PIN_NAME \"pin 0 (P0)\"", "#define ATTINY85_CONSOLE_DELAY 33",
            "#define ATTINY85_CONSOLE_EXTRA 2", "#define ATTINY85_TIMER0_CLOCK 3", "#define ATTINY85_COUNT_SHIFT 7",
            "#define ATTINY85_COUNT_DIVIDER 33u", "#define ATTINY85_ROUND_US 992ul", "#define ATTINY85_ROUND_PARTS 32u",
            "#define ATTINY85_CYCLES_PER_US 17", "#define ATTINY85_ADC_PRESCALER 7u",
            "#define ATTINY85_ANALOG_PINS \"pins 2 to 4 (P2 to P4)\"", "#define ATTINY85_PWM_PINS \"pins 1 (P1) and 4 (P4)\"",
        ];
        Assert.All(digisparkLines, line => Assert.Contains(line + "\n", digispark, StringComparison.Ordinal));
        Assert.Contains("each bit 143 cycles (115385 baud, 0.2% fast)", digispark, StringComparison.Ordinal);
        // x * 33 by shifts and adds the optimizer cannot make a multiplication again: x and x << 5
        Assert.Contains("    term = x << 0;\n    ATTINY85_OPAQUE(term);\n    sum += term;\n    term = x << 5;\n", digispark,
            StringComparison.Ordinal);
        Assert.Contains(new GeneratedFile(Attiny85Runtime.BoardHeaderFileName, digispark),
            new Attiny85Runtime().Startup(Shipped.Load("digispark")).Files);
    }

    [Fact]
    public void A_board_with_a_clock_console_analog_input_or_PWM_pin_the_runtime_cannot_have_is_refused()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("slow-console", """{ "inherits": "digispark", "consoleTx": { "baud": 1200 } }"""),
            ("odd-baud", """{ "inherits": "attiny85", "consoleTx": { "baud": 1000000 } }"""),
            ("reset-console", """{ "inherits": "attiny85", "consoleTx": { "pin": 5 } }"""),
            ("odd-clock", """{ "inherits": "attiny85", "clockHz": 7372800 }"""),
            ("slow-ok", """{ "inherits": "attiny85", "consoleTx": { "baud": 9600 } }"""),
            ("bad-adc", """{ "inherits": "attiny85", "pinFunctions": { "adc": [1, 2] } }"""),
            ("bad-pwm", """{ "inherits": "attiny85", "pinFunctions": { "pwm": [0] } }""")));

        string Refused(string name) =>
            Assert.Throws<ChipSharpException>(() => Attiny85Runtime.BoardHeader(targets.Load(name))).Message;

        Assert.Equal("Target 'slow-console': the console's 1200 baud is too slow for the clock's Timer0: a byte would take " +
            "longer than half its round. Give \"consoleTx.baud\" 9600 or more.", Refused("slow-console"));
        Assert.StartsWith("Target 'odd-baud': the console cannot send at 1000000 baud with a 8000000 Hz clock (a bit would be " +
            "8 cycles", Refused("odd-baud"));
        Assert.Equal("Target 'reset-console': \"consoleTx.pin\" is 5; the console sends on a pin of PB0-PB4 (0 to 4).",
            Refused("reset-console"));
        Assert.StartsWith("Target 'odd-clock': the runtime cannot time a 7372800 Hz clock", Refused("odd-clock"));
        Assert.Equal("Target 'bad-adc': the attiny85 runtime has no analog input on 1 (\"pinFunctions.adc\"): its analog " +
            "inputs are pins 2, 3, 4.", Refused("bad-adc"));
        Assert.StartsWith("Target 'bad-pwm': the attiny85 runtime has no PWM output on 0", Refused("bad-pwm"));
        // 9600 baud: Timer0 / 256, whose round (8.2 ms) is longer than two bytes (2.1 ms)
        var slow = Attiny85Runtime.BoardTiming.Of(targets.Load("slow-ok"));
        Assert.Equal((256, 4, 833L), (slow.Timer0Prescaler, slow.Timer0ClockSelect, slow.CyclesPerBit));
    }

    [Fact]
    public void Check_takes_the_ATtiny85s_pins_buses_and_events()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    I2c.Open(0, 0, 2, 100000);
                    Adc.Input(4);
                    Console.WriteLine(Adc.Read(4));
                    Console.WriteLine(Adc.Temperature());
                    Pwm.Output(1, 1000);
                    Pin.Output(3);
                    Pin.Input(2, Pull.Up);
                    Pin.WatchFalling(2);
                    Timing.EveryMilliseconds(10);
                }

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(3);

                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(3);
            }
            """), Shipped.Load("attiny85"));

        Assert.True(analysis.IsSupported, analysis.Summary);

        var spi = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Spi.Open(0, 2, 1, 0, 1000000, 0);
                    Span<byte> bytes = stackalloc byte[2];
                    Spi.Write(0, bytes);
                }
            }
            """), Shipped.Load("digispark"));
        Assert.True(spi.IsSupported, spi.Summary);
    }

    [Fact]
    public void Check_refuses_a_UART_Console_Read_the_reset_pin_and_PWM_where_Timer1_has_no_output()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Pin.Output(5);
                    Pwm.Output(0, 1000);
                    Adc.Input(1);
                    Uart.Open(0, 1, 0, 9600);
                    Console.WriteLine(Console.Read());
                    Pin.Input(2, Pull.Down);
                    Pwm.Output(1, 1);
                }
            }
            """), Shipped.Load("digispark"));

        Assert.False(analysis.IsSupported);
        var lines = analysis.Groups.Select(group => group.Line).ToList();
        string[] parts =
        [
            "pin 5 (P5) cannot be a pin a program uses on the target 'digispark'",
            "pin 0 (P0) cannot be a PWM output on the target 'digispark'",
            "pin 1 (P1) cannot be an analog input on the target 'digispark'",
        ];
        Assert.All(parts, part => Assert.True(lines.Any(line => line.StartsWith(part, StringComparison.Ordinal)),
            $"no line starts with \"{part}\":\n{string.Join("\n", lines)}"));
        Assert.Contains(lines, line => line.Contains("Uart", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Console.Read", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Pull.Down", StringComparison.Ordinal) || line.Contains("pull-down",
            StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("1 Hz", StringComparison.Ordinal) || line.Contains("frequency",
            StringComparison.Ordinal));
    }

    /// <summary>
    /// A program that references every function the ATtiny85's runtime must define (the hardware contract's for its
    /// capabilities), linked with the runtime: a function missing, or defined with other types than the header's, fails.
    /// All of them together (the double ones with their software float) are more than 8 KB, so they are linked for a
    /// board of the chip's with more flash, which only this test has.
    /// </summary>
    [AvrFact]
    public void The_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("attiny85-linked", """{ "inherits": "attiny85", "memory": { "flash": { "size": "64K" } } }"""),
            ("digispark-linked", """{ "inherits": "digispark", "memory": { "flash": { "size": "64K" } } }""")));
        foreach (var name in new[] { "attiny85-linked", "digispark-linked" })
        {
            var board = targets.Load(name);
            var names = HardwareContract.For(board).Select(f => f.Name).ToList();
            var program = new StringBuilder()
                .Append("#include \"").Append(HardwareContract.HeaderFileName).Append("\"\n\n")
                .Append("typedef void (*function)(void);\n\nstatic volatile function const used[] =\n{\n")
                .Append(string.Concat(names.Select(n => $"    (function){n},\n")))
                .Append("};\n\nchipsharp_i32 chipsharp_entry(void)\n{\n    chipsharp_i32 count = 0;\n")
                .Append("    for (unsigned int i = 0; i < sizeof used / sizeof used[0]; i++)\n    {\n")
                .Append("        count += used[i] != 0;\n    }\n\n    return count;\n}\n")
                .ToString();
            var runtime = new Attiny85Runtime();
            var code = new GeneratedCode(
            [
                .. runtime.Startup(board).Files, .. runtime.InterruptEntry(board).Files, .. runtime.Atomics(board).Files,
                .. ConsolePortRuntime.Files, // a program that calls ConsolePort has the runtime's sign of it
                .. runtime.Storage(board).Files, // and one that uses Storage the EEPROM's files
                new GeneratedFile("contract.c", program),
            ]);

            var elf = new ClangToolchain(new ClangToolchainOptions
            {
                Driver = ClangDriver.Zig, OutputFolder = Path.Combine(_scratch, name), ProgramName = "Contract", UseCache = false,
            }).Build(code, board).Path;

            var symbols = ElfFile.Read(elf).Symbols;
            Assert.Contains("ChipSharp_Runtime_I2cOpen", names);
            Assert.Contains("ChipSharp_Runtime_SpiTransfer", names);
            Assert.DoesNotContain("ChipSharp_Runtime_ConsoleRead", names);
            Assert.DoesNotContain("ChipSharp_Runtime_UartOpen", names);
            Assert.All(names, n => Assert.True(symbols.ContainsKey(n), $"{n} is not in the program for {name}"));
            Assert.Empty(Avr25Missing(elf));
        }
    }

    /// <summary>
    /// A program that uses the events, the PWM outputs, an analog input and the console, built as chipsharp build builds
    /// it for the chip: it fits its 8 KB, its vector table is 15 RJMPs, those the runtime handles (INT0, PCINT0, TIM0_OVF,
    /// TIM0_COMPA) to handlers of their own, every other one to the unhandled stop, and its code has no instruction the
    /// avr25 core lacks, nor the double arithmetic (Pwm.Duty reads the double's bits).
    /// </summary>
    [AvrFact]
    public void A_program_with_the_events_and_peripherals_fits_the_chip_with_the_runtimes_vectors_and_avr25_code()
    {
        var hex = Build("Everything", "attiny85", """
            using System;
            using ChipSharp.Hardware;

            Adc.Input(2);
            Pwm.Output(1, 1000);
            Pwm.Duty(1, 0.25);
            Pwm.Output(4, 1000);
            Pwm.PulseMicroseconds(4, 300);
            Pin.Input(2, Pull.Up);
            Pin.WatchFalling(2);
            Pin.Watch(0);
            Timing.EveryMilliseconds(100);
            while (true)
            {
                Console.WriteLine(Adc.Read(2));
                Timing.DelayMilliseconds(500);
            }

            partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed() => Pwm.Stop(4);

                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(0);
            }
            """);

        var image = ProMicroBoardTests.Flash(hex);
        Assert.InRange(image.Length, 1, 8192);
        var vectors = Vectors(image);
        Assert.Equal(15, vectors.Count);
        var unhandled = vectors[12]; // WDT: nothing handles it
        int[] handled = [1, 2, 5, 10];
        Assert.All(handled, vector => Assert.NotEqual(unhandled, vectors[vector]));
        Assert.Equal(handled.Length, handled.Select(vector => vectors[vector]).Distinct().Count());
        Assert.All(Enumerable.Range(1, 14).Except(handled), vector => Assert.Equal(unhandled, vectors[vector]));

        var elf = Path.ChangeExtension(hex, ".elf");
        var symbols = ElfFile.Read(elf).Symbols;
        Assert.Equal(symbols["chipsharp_reset"] / 2, vectors[0]);
        Assert.Equal(symbols["__vector_5"] / 2, vectors[5]);
        Assert.Equal(symbols["chipsharp_unhandled_interrupt"] / 2, unhandled);
        Assert.Equal(0x800260u, symbols["__chipsharp_stack_top"]);
        Assert.Empty(Avr25Missing(elf));
        // no double arithmetic for Pwm.Duty: the runtime reads the double's bits
        Assert.DoesNotContain("__muldf3", symbols.Keys);
        Assert.DoesNotContain("__adddf3", symbols.Keys);
    }

    /// <summary>The C# program <paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it: the .hex.</summary>
    private string Build(string name, string target, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        }).OutputPath;
    }

    /// <summary>
    /// The vector table at the start of the image, 2 bytes an entry while each is an RJMP (1100 kkkk kkkk kkkk: the word
    /// address relative to the next, which wraps round the 4K words of 8 KB): each entry's target, as a word address.
    /// </summary>
    internal static List<uint> Vectors(byte[] image)
    {
        var targets = new List<uint>();
        for (var at = 0; at + 2 <= image.Length && targets.Count < 15; at += 2)
        {
            var word = (ushort)(image[at] | image[at + 1] << 8);
            if ((word & 0xf000) != 0xc000)
            {
                break;
            }

            var offset = (word & 0x800) != 0 ? (word & 0xfff) - 0x1000 : word & 0xfff;
            targets.Add((uint)((at / 2 + 1 + offset + 0x1000) % 0x1000));
        }

        return targets;
    }

    /// <summary>
    /// The instructions in the .elf's code that the avr25 core does not have (MUL, MULS, MULSU, FMUL*, JMP, CALL, ELPM,
    /// EIJMP, EICALL), each as "address: mnemonic", walking its executable sections an instruction at a time.
    /// </summary>
    internal static List<string> Avr25Missing(string elf)
    {
        var data = File.ReadAllBytes(elf);
        var sectionHeaders = BitConverter.ToUInt32(data, 0x20);
        var size = BitConverter.ToUInt16(data, 0x2e);
        var count = BitConverter.ToUInt16(data, 0x30);
        var found = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var header = (int)sectionHeaders + i * size;
            var (type, flags) = (BitConverter.ToUInt32(data, header + 4), BitConverter.ToUInt32(data, header + 8));
            if (type != 1 || (flags & 4) == 0)
            {
                continue; // not PROGBITS with SHF_EXECINSTR
            }

            var (address, offset, length) = (BitConverter.ToUInt32(data, header + 12), BitConverter.ToUInt32(data, header + 16),
                BitConverter.ToUInt32(data, header + 20));
            for (var at = 0u; at + 1 < length;)
            {
                var word = BitConverter.ToUInt16(data, (int)(offset + at));
                var mnemonic = (word & 0xfc00) == 0x9c00 ? "mul" : (word & 0xff00) == 0x0200 ? "muls"
                    : (word & 0xff00) == 0x0300 ? "mulsu/fmul" : (word & 0xfe0e) == 0x940c ? "jmp"
                    : (word & 0xfe0e) == 0x940e ? "call" : word is 0x95d8 or 0x9419 or 0x9519 || (word & 0xfe0e) == 0x9006
                        ? "elpm/eijmp/eicall" : null;
                if (mnemonic is not null)
                {
                    found.Add($"0x{address + at:x4}: {mnemonic}");
                }

                var twoWords = (word & 0xfe0f) is 0x9000 or 0x9200 || (word & 0xfe0c) == 0x940c;
                at += twoWords ? 4u : 2u;
            }
        }

        return found;
    }
}
