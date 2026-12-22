using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Image.Hex;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Atmega32u4;
using ChipSharp.Runtime.Avr;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Pro Micro (5 V, 16 MHz), the target "promicro" on the chip "atmega32u4", not yet tried on a real board: its
/// target files (the Leonardo's pin numbers, 28 KB of flash below Caterina, 2558 bytes of RAM, avrdude's avr109 with the
/// 1200-baud touch), what chipsharp check takes and refuses on it, the runtime "atmega32u4" (registered, native only, the
/// board header it writes, the USB descriptors, every function of the hardware contract), and programs built for it as
/// chipsharp build builds them: the image below 0x7000, the vector table of 43 entries with the runtime's handlers in
/// it. Checked on the PC only, as the board's own examples are (ProMicroExampleTests).
/// </summary>
public sealed class ProMicroBoardTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_Pro_Micro_is_an_ATmega32U4_at_16_MHz_with_28_KB_below_Caterina_flashed_with_avr109()
    {
        var board = Shipped.Load("promicro");
        var chip = Shipped.Load("atmega32u4");

        Assert.Equal(["promicro", "atmega32u4", "avr"], board.InheritanceChain);
        Assert.True(board.IsComplete);
        // flashed by ChipSharp's own client (avr-serial, avr109 here), avrdude its fallback (--flasher avrdude)
        Assert.Equal(("llvm", "zig", "atmega32u4", "hex", "avr-serial"),
            (board.Backend, board.Toolchain, board.Runtime, board.Image, board.Flasher));
        Assert.Equal(("16000000", "atmega32u4", "43"), (board.Setting("clockHz"), board.Setting("mmcu"), board.Setting("vectors")));
        // Caterina's 4 KB from 0x7000 (boards.txt: upload.maximum_size=28672); 2.5 KB of RAM from 0x100 but the bootloader
        // key's two bytes at RAMEND - 1 and RAMEND (0xafe, 0xaff)
        Assert.Equal(new MemoryRegion(0, 28672), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0, 32768), chip.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x100, 2558), board.Memory["ram"]);
        Assert.Equal(new AvrdudeSettings("avr109", "atmega32u4", 57600, Touch1200: true), AvrdudeSettings.Read(board));
        Assert.Equal(("Pro Micro", "17", "30"), (board.Setting("boardName"), board.Pins["RX_LED"], board.Pins["TX_LED"]));
        Assert.Equal(("0x1209", "0x0001", "ChipSharp Pro Micro"),
            (board.Setting("usb.vid"), board.Setting("usb.pid"), board.Setting("usb.product")));

        // the Pro Micro's headers by the Leonardo's numbers, and its two LEDs (17, 30)
        var functions = board.Settings["pinFunctions"]!;
        Assert.Equal("[0,1,2,3,4,5,6,7,8,9,10,14,15,16,17,18,19,20,21,30]", functions["pin"]!.ToJsonString());
        Assert.Equal("[0,1,2,3,7,8,9,10,14,15,16,17]", functions["pinEvent"]!.ToJsonString());
        Assert.Equal("[4,6,8,9,10,18,19,20,21]", functions["adc"]!.ToJsonString());
        Assert.Equal("[3,5,9]", functions["pwm"]!.ToJsonString());
        Assert.Equal(("[1]", "[0]"), (functions["uart0.tx"]!.ToJsonString(), functions["uart0.rx"]!.ToJsonString()));
        Assert.Equal(("9", "3", "1", "false"),
            (board.Capabilities["adc"], board.Capabilities["pwm"], board.Capabilities["uart"], board.Capabilities["adcTemperature"]));
        Assert.Equal(["43", "44", "45"], Interrupts.ForTarget(board).Values.OrderBy(i => i.Number).Select(i => i.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        // native only: no interpreter settings, no live loader; the runtime is the build's
        Assert.Null(board.Settings["vm"]);
        Assert.Null(DefaultComponents.LiveLoader("atmega32u4"));
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), board, "Test", _scratch));
        Assert.IsType<Atmega32u4Runtime>(registry.Get<IArchRuntime>("atmega32u4"));
        Assert.Equal(43, AvrRuntime.VectorCount(board));
    }

    [Fact]
    public void The_runtimes_files_are_the_AVR_runtimes_its_own_and_the_board_header_with_no_live_loader()
    {
        var board = Shipped.Load("promicro");
        var runtime = new Atmega32u4Runtime();

        Assert.Equal(
            [.. new AvrRuntime().Startup(board).Files.Select(f => f.FileName), Atmega32u4Runtime.BoardHeaderFileName,
                Atmega32u4Runtime.SourceFileName, Atmega32u4Runtime.UsbFileName, Atmega32u4Runtime.ConsoleFileName,
                Atmega32u4Runtime.FloatTextFileName, Atmega32u4Runtime.UartFileName, Atmega32u4Runtime.I2cFileName,
                Atmega32u4Runtime.SpiFileName, Atmega32u4Runtime.AdcFileName, Atmega32u4Runtime.PwmFileName,
                Atmega32u4Runtime.FailuresFileName, AvrRuntime.BitstreamChipFileName, AvrRuntime.BitstreamFileName,
                AvrRuntime.BitstreamLoopsFileName],
            runtime.Startup(board).Files.Select(f => f.FileName));
        Assert.Equal([AvrRuntime.VectorsFileName, Atmega32u4Runtime.InterruptsFileName, Atmega32u4Runtime.EventsFileName],
            runtime.InterruptEntry(board).Files.Select(f => f.FileName));
        Assert.IsNotAssignableFrom<ILiveLoaderRuntime>(runtime);

        // the handlers by avr-libc's vector numbers (iom32u4.h; the datasheet's Table 9-1 less one): the events' entries,
        // and the C handlers of TIMER1_OVF, USB_GEN and USB_COM
        var entries = Atmega32u4Runtime.Source(Atmega32u4Runtime.InterruptsFileName).Content;
        foreach (var (vector, source) in new[] { (1, 0), (2, 1), (3, 2), (4, 3), (7, 4), (9, 5), (18, 6), (25, 7), (17, 8) })
        {
            Assert.Contains($"    entry {vector}, {source}\n", entries.ReplaceLineEndings("\n"));
        }

        Assert.Contains("__attribute__((signal)) void __vector_20(void)", Atmega32u4Runtime.Source(Atmega32u4Runtime.SourceFileName).Content);
        var usb = Atmega32u4Runtime.Source(Atmega32u4Runtime.UsbFileName).Content;
        Assert.Contains("__attribute__((signal)) void __vector_10(void)", usb);
        Assert.Contains("__attribute__((signal)) void __vector_11(void)", usb);
        // the interpreter's files are not shipped: native only
        Assert.DoesNotContain(runtime.Startup(board).Files, f => f.FileName.Contains("live", StringComparison.Ordinal));
    }

    [Fact]
    public void The_runtime_writes_the_boards_name_analog_inputs_and_PWM_pins_into_its_header()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("bad-adc", """{ "inherits": "promicro", "pinFunctions": { "adc": [4, 5] } }"""),
            ("bad-pwm", """{ "inherits": "promicro", "pinFunctions": { "pwm": [6] } }""")));

        var promicro = Atmega32u4Runtime.BoardHeader(Shipped.Load("promicro"));
        var chip = Atmega32u4Runtime.BoardHeader(Shipped.Load("atmega32u4"));

        Assert.Contains("#define ATMEGA32U4_BOARD \"the Pro Micro\"\n", promicro, StringComparison.Ordinal);
        Assert.Contains("#define ATMEGA32U4_ANALOG_MASK 0x003c0750ul\n", promicro, StringComparison.Ordinal);
        Assert.Contains("#define ATMEGA32U4_ANALOG_PINS \"pins 4 (D4), 6 (D6), 8 to 10 (D8 to D10) and 18 to 21 (A0 to A3)\"\n",
            promicro, StringComparison.Ordinal);
        Assert.Contains("#define ATMEGA32U4_PWM_MASK 0x00000228ul\n", promicro, StringComparison.Ordinal);
        Assert.Contains("#define ATMEGA32U4_PWM_PINS \"pins 3 (D3), 5 (D5) and 9 (D9)\"\n", promicro, StringComparison.Ordinal);
        Assert.Contains("#define ATMEGA32U4_BOARD \"the target 'atmega32u4'\"\n", chip, StringComparison.Ordinal);
        Assert.Contains("#define ATMEGA32U4_ANALOG_MASK 0x00fc1750ul\n", chip, StringComparison.Ordinal);
        Assert.Contains("#define ATMEGA32U4_PWM_PINS \"pins 3 (D3), 5 (D5), 9 (D9) and 11 (D11)\"\n", chip, StringComparison.Ordinal);
        // the descriptors only where the USB file asks for them
        Assert.Contains("#if defined(ATMEGA32U4_USB_DESCRIPTORS)", promicro, StringComparison.Ordinal);
        Assert.Contains("static const __flash unsigned char usb_device_descriptor[18]", promicro, StringComparison.Ordinal);
        Assert.Contains("static const __flash unsigned char usb_configuration_descriptor[75]", promicro, StringComparison.Ordinal);
        Assert.Contains(new GeneratedFile(Atmega32u4Runtime.BoardHeaderFileName, promicro),
            new Atmega32u4Runtime().Startup(Shipped.Load("promicro")).Files);

        Assert.Equal("Target 'bad-adc': the atmega32u4 runtime has no analog input on 5 (\"pinFunctions.adc\"): its analog " +
            "inputs are pins 4, 6, 8, 9, 10, 12, 18, 19, 20, 21, 22, 23.",
            Assert.Throws<ChipSharpException>(() => Atmega32u4Runtime.BoardHeader(targets.Load("bad-adc"))).Message);
        Assert.StartsWith("Target 'bad-pwm': the atmega32u4 runtime has no PWM output on 6",
            Assert.Throws<ChipSharpException>(() => Atmega32u4Runtime.BoardHeader(targets.Load("bad-pwm"))).Message);
    }

    /// <summary>
    /// The USB descriptors, byte for byte: Arduino's CDC function (ArduinoCore-avr: USBCore.cpp's USB_DeviceDescriptorIAD,
    /// CDC.cpp's _cdcInterface, USBCore.h's D_* macros), with pid.codes' test ids, no serial number, bus-powered without
    /// remote wake-up.
    /// </summary>
    [Fact]
    public void The_USB_descriptors_are_Arduinos_CDC_function_with_pid_codes_test_ids()
    {
        var usb = Atmega32u4Runtime.UsbDescriptors(Shipped.Load("promicro"));

        Assert.Equal((0x1209, 0x0001), (usb.VendorId, usb.ProductId));
        Assert.Equal((Atmega32u4Runtime.TestVendorId, Atmega32u4Runtime.TestProductId), (usb.VendorId, usb.ProductId));
        Assert.Equal(
            [
                18, 1, 0x00, 0x02, 0xef, 0x02, 0x01, 64, 0x09, 0x12, 0x01, 0x00, 0x00, 0x01, 1, 2, 0, 1,
            ],
            usb.Device);
        Assert.Equal(
            [
                // D_CONFIG: 75 bytes, 2 interfaces, configuration 1, bus-powered (0x80), 500 mA
                9, 2, 75, 0, 2, 1, 0, 0x80, 250,
                // D_IAD(0, 2, CDC_COMMUNICATION_INTERFACE_CLASS, CDC_ABSTRACT_CONTROL_MODEL, 0)
                8, 11, 0, 2, 2, 2, 0, 0,
                // D_INTERFACE(CDC_ACM_INTERFACE, 1, CDC_COMMUNICATION_INTERFACE_CLASS, CDC_ABSTRACT_CONTROL_MODEL, 0)
                9, 4, 0, 0, 1, 2, 2, 0, 0,
                5, 0x24, 0x00, 0x10, 0x01,      // D_CDCCS(CDC_HEADER, 0x10, 0x01)
                5, 0x24, 0x01, 1, 1,            // D_CDCCS(CDC_CALL_MANAGEMENT, 1, 1)
                4, 0x24, 0x02, 6,               // D_CDCCS4(CDC_ABSTRACT_CONTROL_MANAGEMENT, 6)
                5, 0x24, 0x06, 0, 1,            // D_CDCCS(CDC_UNION, CDC_ACM_INTERFACE, CDC_DATA_INTERFACE)
                7, 5, 0x81, 3, 0x10, 0, 0x40,   // D_ENDPOINT(IN 1, INTERRUPT, 0x10, 0x40)
                9, 4, 1, 0, 2, 0x0a, 0, 0, 0,   // D_INTERFACE(CDC_DATA_INTERFACE, 2, CDC_DATA_INTERFACE_CLASS, 0, 0)
                7, 5, 0x02, 2, 64, 0, 0,        // D_ENDPOINT(OUT 2, BULK, USB_EP_SIZE, 0)
                7, 5, 0x83, 2, 64, 0, 0,        // D_ENDPOINT(IN 3, BULK, USB_EP_SIZE, 0)
            ],
            usb.Configuration);
        Assert.Equal(75, usb.Configuration.Length);
        Assert.Equal([4, 3, 0x09, 0x04], usb.Languages);
        Assert.Equal([.. new byte[] { 20, 3 }, .. Encoding.Unicode.GetBytes("ChipSharp")], usb.Manufacturer);
        Assert.Equal([.. new byte[] { 40, 3 }, .. Encoding.Unicode.GetBytes("ChipSharp Pro Micro")], usb.Product);
        Assert.Equal("ChipSharp ATmega32U4", Shipped.Load("atmega32u4").Setting("usb.product"));
        Assert.Contains("pid.codes' Test PID, for testing only", Atmega32u4Runtime.BoardHeader(Shipped.Load("promicro")),
            StringComparison.Ordinal);

        // a board of its own gives its ids and names; they are checked
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own", """{ "inherits": "promicro", "usb": { "vid": "0x16C0", "pid": "0x05E1", "product": "Mine" } }"""),
            ("bad-vid", """{ "inherits": "promicro", "usb": { "vid": "1209" } }"""),
            ("bad-name", """{ "inherits": "promicro", "usb": { "manufacturer": "Café" } }""")));
        var own = Atmega32u4Runtime.UsbDescriptors(targets.Load("own"));
        Assert.Equal([0xc0, 0x16, 0xe1, 0x05], own.Device[8..12]);
        Assert.DoesNotContain("Test PID", Atmega32u4Runtime.BoardHeader(targets.Load("own")), StringComparison.Ordinal);
        Assert.Equal("Target 'bad-vid': \"usb.vid\" must be a USB id of 16 bits in hex, e.g. \"0x1209\", not '1209'.",
            Assert.Throws<ChipSharpException>(() => Atmega32u4Runtime.UsbDescriptors(targets.Load("bad-vid"))).Message);
        Assert.StartsWith("Target 'bad-name': \"usb.manufacturer\" must be a name of 1 to 126 printable ASCII characters",
            Assert.Throws<ChipSharpException>(() => Atmega32u4Runtime.UsbDescriptors(targets.Load("bad-name"))).Message);
    }

    [Fact]
    public void Check_takes_the_Pro_Micros_pins_and_USART1_as_UART0()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Uart.Open(0, 1, 0, 115200);
                    Uart.WriteByte(0, 65);
                    I2c.Open(0, 2, 3, 100000);
                    Spi.Open(0, 15, 16, 14, 1000000, 0);
                    Adc.Input(18);
                    Adc.Input(4);
                    Console.WriteLine(Adc.Read(18) + Adc.Read(4));
                    Pwm.Output(5, 1000);
                    Pwm.Output(9, 50);
                    Pin.Output(17);
                    Pin.Output(30);
                    Pin.Watch(7);
                    Pin.WatchFalling(16);
                    Console.WriteLine(Console.Read());
                }

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(17);
            }
            """), Shipped.Load("promicro"));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Fact]
    public void Check_refuses_the_pins_the_Pro_Micro_does_not_have_and_the_temperature_sensor()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Pin.Output(13);
                    Pin.Watch(4);
                    Pwm.Output(6, 1000);
                    Adc.Input(22);
                    Uart.Open(1, 1, 0, 9600);
                    Console.WriteLine(Adc.Temperature());
                }

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(17);
            }
            """), Shipped.Load("promicro"));

        Assert.False(analysis.IsSupported);
        var lines = analysis.Groups.Select(group => group.Line).ToList();
        string[] parts =
        [
            "pin 13 (D13) cannot be a pin a program uses on the target 'promicro'",
            "pin 4 (D4) cannot be watched (the pin event) on the target 'promicro'",
            "pin 6 (D6) cannot be a PWM output on the target 'promicro'",
            "pin 22 (A4) cannot be an analog input on the target 'promicro'",
        ];
        Assert.All(parts, part => Assert.True(lines.Any(line => line.StartsWith(part, StringComparison.Ordinal)),
            $"no line starts with \"{part}\":\n{string.Join("\n", lines)}"));
        Assert.Contains(lines, line => line.Contains("UART1", StringComparison.Ordinal) || line.Contains("port 1", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Temperature", StringComparison.Ordinal) || line.Contains("temperature", StringComparison.Ordinal));
    }

    /// <summary>
    /// A program that references every function the Pro Micro's runtime must define (the hardware contract's for its
    /// capabilities), linked with the runtime: a function missing, or defined with other types than the header's, fails.
    /// </summary>
    [AvrFact]
    public void The_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        var board = Shipped.Load("promicro");
        var names = HardwareContract.For(board).Select(f => f.Name).ToList();
        var program = new StringBuilder()
            .Append("#include \"").Append(HardwareContract.HeaderFileName).Append("\"\n\n")
            .Append("typedef void (*function)(void);\n\nstatic volatile function const used[] =\n{\n")
            .Append(string.Concat(names.Select(name => $"    (function){name},\n")))
            .Append("};\n\nchipsharp_i32 chipsharp_entry(void)\n{\n    chipsharp_i32 count = 0;\n")
            .Append("    for (unsigned int i = 0; i < sizeof used / sizeof used[0]; i++)\n    {\n")
            .Append("        count += used[i] != 0;\n    }\n\n    return count;\n}\n")
            .ToString();
        var runtime = new Atmega32u4Runtime();
        var code = new GeneratedCode(
        [
            .. runtime.Startup(board).Files, .. runtime.InterruptEntry(board).Files, .. runtime.Atomics(board).Files,
            .. ConsolePortRuntime.Files, // a program that calls ConsolePort has the runtime's sign of it
            .. runtime.Storage(board).Files, // and one that uses Storage the EEPROM's files
            .. Contract.ContractParts.Files(runtime, board), // and one that uses the serial line control its part
            new GeneratedFile("contract.c", program),
        ]);

        var elf = new ClangToolchain(new ClangToolchainOptions
        {
            Driver = ClangDriver.Zig, OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }).Build(code, board).Path;

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        Assert.Contains("ChipSharp_Runtime_UartOpen", names);
        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    /// <summary>
    /// A program that uses every peripheral, built as chipsharp build builds it: it fits below Caterina (0x7000), its
    /// vector table has 43 entries, those the runtime handles (INT0-INT3, INT6, PCINT0, USB_GEN, USB_COM, TIMER1_COMPA,
    /// TIMER1_COMPB, TIMER1_OVF, USART1_RX) jump to handlers of their own, every other one to the unhandled stop, and
    /// RAM's last two bytes are left to the bootloader's key.
    /// </summary>
    [AvrFact]
    public void A_program_with_every_peripheral_builds_below_Caterina_with_the_runtimes_vectors()
    {
        var hex = Build("Everything", """
            using System;
            using ChipSharp.Hardware;

            Uart.Open(0, 1, 0, 115200);
            I2c.Open(0, 2, 3, 100000);
            Spi.Open(0, 15, 16, 14, 1000000, 0);
            Adc.Input(18);
            Pwm.Output(5, 1000);
            Pwm.Output(9, 50);
            Pwm.Duty(5, 0.25);
            Pin.Output(17);
            Pin.WatchFalling(2);
            Uart.Watch(0);
            Timing.EveryMilliseconds(100);
            while (true)
            {
                Console.WriteLine(Adc.Read(18));
                Console.WriteLine(Console.Read());
            }

            partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(17);

                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(30);

                [Interrupt(Event.Uart)]
                static void Received() => Uart.WriteByte(0, (byte)Uart.ReadByte(0));
            }
            """);

        var image = Flash(hex);
        Assert.InRange(image.Length, 1, 0x7000);
        var vectors = Vectors(image);
        Assert.Equal(43, vectors.Count);
        var unhandled = vectors[12]; // WDT: nothing handles it
        int[] handled = [1, 2, 3, 4, 7, 9, 10, 11, 17, 18, 20, 25];
        Assert.All(handled, vector => Assert.NotEqual(unhandled, vectors[vector]));
        Assert.Equal(handled.Length, handled.Select(vector => vectors[vector]).Distinct().Count());
        Assert.All(Enumerable.Range(1, 42).Except(handled), vector => Assert.Equal(unhandled, vectors[vector]));
        Assert.NotEqual(unhandled, vectors[0]);

        var symbols = ElfFile.Read(Path.ChangeExtension(hex, ".elf")).Symbols;
        Assert.Equal(0x800afeu, symbols["__chipsharp_stack_top"]);
        Assert.Equal(symbols["__vector_10"] / 2, vectors[10]);
        Assert.Equal(symbols["__vector_11"] / 2, vectors[11]);
        Assert.Equal(symbols["chipsharp_unhandled_interrupt"] / 2, unhandled);
    }

    /// <summary>The C# program <paramref name="source"/> built for the Pro Micro as chipsharp build builds it: the .hex.</summary>
    private string Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "promicro",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        }).OutputPath;
    }

    /// <summary>The flash image of a .hex from address 0, the bytes it does not load 0xff.</summary>
    internal static byte[] Flash(string hex)
    {
        var file = IntelHexFile.Read(hex);
        var end = file.Blocks.Max(block => block.Address + (uint)block.Data.Length);
        var image = Enumerable.Repeat((byte)0xff, (int)end).ToArray();
        foreach (var (address, data) in file.Blocks)
        {
            data.CopyTo(image, (int)address);
        }

        return image;
    }

    /// <summary>
    /// The vector table at the start of the image, 4 bytes an entry while each is a JMP (1001 010k kkkk 110k, then the
    /// low 16 bits of the word address): each entry's target, as a word address.
    /// </summary>
    internal static List<uint> Vectors(byte[] image)
    {
        var targets = new List<uint>();
        for (var at = 0; at + 4 <= image.Length; at += 4)
        {
            var first = (ushort)(image[at] | image[at + 1] << 8);
            if ((first & 0xfe0e) != 0x940c)
            {
                break;
            }

            var high = (uint)((first >> 3 & 0x3e) | (first & 1)) << 16;
            targets.Add(high | (uint)(image[at + 2] | image[at + 3] << 8));
        }

        return targets;
    }
}
