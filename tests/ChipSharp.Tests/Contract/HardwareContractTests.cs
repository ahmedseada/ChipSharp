using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Il;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Atmega328p;
using ChipSharp.Runtime.Ch32v003;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32c3;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Esp32c6;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Stm8s103;
using ChipSharp.Targets;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The hardware contract kept in step: its C header (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h) and its C# list
/// (ChipSharp.Abstractions' HardwareContract) say the same; the frontend maps ChipSharp.Hardware's calls, and
/// ChipSharp.Library's runtime functions are, the contract's; each chip's runtime ships the header, includes it in its C
/// and defines every function its target has (linked, so the symbols are checked too); and the header compiles for
/// every compiler a chip is built with.
/// </summary>
public sealed partial class HardwareContractTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_header_declares_the_functions_of_the_CSharp_list_in_its_order_with_their_types_and_guards()
    {
        var declared = HardwareHeader.Functions(HardwareHeader.Text);

        Assert.Equal(HardwareContract.Functions.Select(f => f.Name), declared.Select(f => f.Name));
        Assert.All(HardwareContract.Functions.Zip(declared), pair =>
        {
            var (function, header) = pair;
            Assert.Equal((function.Name, function.Returns, function.Section, function.Guard, function.Reentrant, function.NoReturn),
                (header.Name, header.Returns, header.Section, header.Guard, header.Reentrant, header.NoReturn));
            Assert.Equal(function.Parameters, header.Parameters);
        });
        // 113 with Console.KeyAvailable (wave 2's gaps), 118 with I2S's five (wave 3); 210 with networking's 30 (Net 16,
        // the access point 5, ESP-NOW 9), the USB classes' 22, device mode's 9, the SD bus's 8, the serial line control's
        // 6, CAN's 13 and the camera's 4; 227 with Thread's 17, 240 with Zigbee's 13; 245 with native Ethernet A's 5
        Assert.Equal(245, declared.Count);
    }

    [Fact]
    public void A_function_of_a_double_is_declared_only_where_C_has_a_64_bit_double()
    {
        var text = HardwareHeader.Text.ReplaceLineEndings("\n");
        var doubles = HardwareContract.Functions.Where(f => f.NeedsDouble64).Select(f => f.Name).ToList();

        Assert.Equal(["ChipSharp_Runtime_AdcTemperature", "ChipSharp_Runtime_AdcReference", "ChipSharp_Runtime_PwmDuty",
            "ChipSharp_Runtime_DacVolts"], doubles);
        var guarded = Regex.Matches(text, @"#if CHIPSHARP_DOUBLE64\n(?<body>.*?)#endif", RegexOptions.Singleline)
            .SelectMany(m => HardwareHeader.Functions("// ---- Doubles (chip) ----\n" + m.Groups["body"].Value))
            .Select(f => f.Name);
        Assert.Equal(doubles, guarded);
    }

    [Fact]
    public void Every_call_of_ChipSharp_Hardware_the_frontend_maps_is_a_function_of_the_contract_and_back()
    {
        var hardware = KnownExternals.All
            .Where(f => f.LibraryMethod.StartsWith("ChipSharp.Hardware.", StringComparison.Ordinal)).ToList();

        Assert.Equal(24, hardware.Count);
        Assert.All(hardware, external =>
        {
            var function = HardwareContract.ForCSharp(external.LibraryMethod);
            Assert.True(function is not null, $"{external.LibraryMethod} is not in the contract");
            Assert.Equal(function!.ExternalName, external.DisplayName);
            Assert.Equal(function.TirReturns(), external.ReturnType);
            Assert.Equal(function.TirParameters(), external.ParameterTypes);
            Assert.Equal(HardwareFunctionKind.Runtime, function.Kind);
        });
        Assert.Equal(HardwareContract.Functions.Where(f => f.CSharp?.StartsWith("ChipSharp.Hardware.", StringComparison.Ordinal) == true)
                .Select(f => f.CSharp).Order(StringComparer.Ordinal),
            hardware.Select(f => f.LibraryMethod).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_runtime_function_of_the_librarys_hardware_and_clock_is_a_function_of_the_contract_and_back()
    {
        // ChipRuntime: the buses, serial ports, analog inputs and outputs, PWM, bit streams, pulse counters, Wi-Fi, the
        // console's port and its input, the storage area, the external flash, Bluetooth LE and its serial link;
        // Runtime: the clock
        var chip = PublicStatic(LibrarySubstitutes.ChipRuntimeType);
        var clock = PublicStatic(LibrarySubstitutes.RuntimeType)
            .Where(m => m.Name.StartsWith("Clock", StringComparison.Ordinal) || m.Name == "LocalUtcOffset");
        List<IlMethod> methods = [.. chip, .. clock];

        // 73 with Console.KeyAvailable (wave 2's gaps), 78 with I2S's five (wave 3), 170 with the networking, USB class,
        // device mode, SD bus, serial line control, CAN and camera functions, 187 with Thread's 17, 200 with Zigbee's 13; 205
        // with native Ethernet A's 5
        Assert.Equal(205, chip.Count);
        Assert.All(methods, method =>
        {
            var csharp = $"{method.DeclaringType.Type.FullName}.{method.Name}";
            var function = HardwareContract.ForCSharp(csharp);
            Assert.True(function is not null, $"{csharp} is not in the contract");
            Assert.True(LibrarySubstitutes.TryMapRuntimeFunction(
                new IlMethodReference(method.DeclaringType.Type, method.Name, method.Signature, [], null), out var external));
            Assert.Equal(function!.ExternalName, external!.DisplayName);
            Assert.Equal(function.TirReturns(), external.ReturnType);
            Assert.Equal(function.TirParameters(), external.ParameterTypes);
        });
        Assert.Equal(
            HardwareContract.Functions.Where(f => f.CSharp?.StartsWith("ChipSharp.Library.", StringComparison.Ordinal) == true)
                .Select(f => f.CSharp).Order(StringComparer.Ordinal),
            methods.Select(m => $"{m.DeclaringType.Type.FullName}.{m.Name}").Order(StringComparer.Ordinal));
    }

    /// <summary>The public static methods of one of ChipSharp.Library's runtime classes.</summary>
    private static List<IlMethod> PublicStatic(string type) => [.. LibrarySubstitutes.Assembly.FindType(type)!.Methods
        .Where(m => m.IsStatic && (m.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public)];

    [Fact]
    public void A_target_has_the_functions_of_the_sections_it_has_the_guards_of()
    {
        static List<string> Sections(TargetDescription target) =>
            [.. HardwareContract.For(target).Select(f => f.Section).Distinct()];

        string[] every =
        [
            "Start-up and the program", "Pins", "Open drain", "Delays", "Registers", "Interrupts off", "Time zones",
            "Failure output and the stops",
        ];
        Assert.Equal(
            [
                "Start-up and the program", "Pins", "Open drain", "Pulses", "Delays", "Registers", "Interrupts off",
                "The timer event", "The pin event", "The clock", "Time zones", "The console", "The console's input",
                "The console's port", "Serial ports", "Serial port control", "Serial line control", "The I2C buses",
                "The SPI buses", "The I2C target", "The SPI peripheral", "Analog inputs", "PWM outputs", "Bit streams",
                "Pulse counters", "I2S audio", "Storage", "Failure output and the stops",
            ],
            Sections(Targets.Load("pico")));
        // the Uno: the Pico's but the pulse counters and I2S, which the RP2040's and the RP2350's PIO make, and the serial
        // ports' control, which its runtime does not have yet (its bit streams are a loop counted in cycles)
        Assert.Equal(Sections(Targets.Load("pico"))
                .Where(section => section is not ("Pulse counters" or "Serial port control" or "I2S audio")),
            Sections(Targets.Load("uno")));

        // the SDCC chips, as their files say today: the PFS154 its events, its clock, its console that only sends (no
        // input: "consoleInput": false) and PWM (and no pulse timing: "pulseIn": false), the STM8S103 all the Uno's sections
        // but the bit streams and device mode; neither has a 64-bit double
        Assert.Equal(
            [
                "Start-up and the program", "Pins", "Open drain", "Delays", "Registers", "Interrupts off", "The timer event",
                "The pin event", "The clock", "Time zones", "The console", "The console's port", "PWM outputs",
                "Failure output and the stops",
            ],
            Sections(Targets.Load("pfs154-bare")));
        Assert.DoesNotContain(HardwareContract.For(Targets.Load("pfs154-bare")), f => f.NeedsDouble64);
        Assert.All(every, section => Assert.Contains(section, Sections(Targets.Load("pfs154-bare"))));
        var stm8 = HardwareContract.For(Targets.Load("stm8s103-board"));
        Assert.Equal(Sections(Targets.Load("uno")).Where(section => section is not ("Bit streams" or "The I2C target"
            or "The SPI peripheral")), stm8.Select(f => f.Section).Distinct());
        Assert.DoesNotContain(stm8, f => f.NeedsDouble64);
        Assert.Contains(HardwareContract.For(Targets.Load("uno")), f => f.NeedsDouble64);
        Assert.DoesNotContain(HardwareContract.For(Targets.Load("pico")), f => f.Kind == HardwareFunctionKind.Program);

        // Wi-Fi: no chip's (each says "wifi": false, the ESP32s' and the Pico W's radios too), the PC's only; the
        // interpreter has none of it (its stable list stays as it was)
        string[] chips = ["pico", "pico-w", "uno", "nano", "pfs154-bare", "stm8s103-board", "esp32c5-devkitc",
            "esp32s3-devkitc", "esp32-devkitc", "ch32v003-evt", "esp32c6-supermini", "esp32c3-supermini"];
        Assert.All(chips, name => Assert.DoesNotContain("Wi-Fi", Sections(Targets.Load(name))));
        var wifi = HardwareContract.For(Targets.Load("host")).Where(f => f.Section == "Wi-Fi").ToList();
        Assert.Equal(["ChipSharp_Runtime_WifiConnect", "ChipSharp_Runtime_WifiConnected", "ChipSharp_Runtime_WifiAddress",
            "ChipSharp_Runtime_WifiDisconnect"], wifi.Select(f => f.Name));
        Assert.All(wifi, f => Assert.False(f.Interpreter));
        Assert.Equal([false, true, true, false], wifi.Select(f => f.Reentrant));

        // Bluetooth LE and its serial link: the PC's (its stand-in, "ble": true), no chip's yet (each chip's file says
        // "ble": false, the radio chips' and the Pico W's too); the native code's only; Advertise, Start, Stop and Write
        // wait, and BleSerial's Open, Write and Flush
        var ble = HardwareContract.Functions.Where(f => f.Guard == "ble").ToList();
        Assert.Equal(["ChipSharp_Runtime_BleAdvertise", "ChipSharp_Runtime_BleCharacteristic", "ChipSharp_Runtime_BleStart",
            "ChipSharp_Runtime_BleStop", "ChipSharp_Runtime_BleConnected", "ChipSharp_Runtime_BleWrite",
            "ChipSharp_Runtime_BleRead", "ChipSharp_Runtime_BleSubscribed", "ChipSharp_Runtime_BleSerialOpen",
            "ChipSharp_Runtime_BleSerialWrite", "ChipSharp_Runtime_BleSerialRead", "ChipSharp_Runtime_BleSerialAvailable",
            "ChipSharp_Runtime_BleSerialFlush", "ChipSharp_Runtime_BleSerialConnected"], ble.Select(f => f.Name));
        Assert.Equal(["Bluetooth LE", "Bluetooth LE serial"], ble.Select(f => f.Section).Distinct());
        Assert.All(ble, f => Assert.False(f.Interpreter));
        Assert.Equal([false, true, false, false, true, false, true, true, false, false, true, true, false, true],
            ble.Select(f => f.Reentrant));
        Assert.All(chips.Append("nrf52840-supermini").Append("rp2350-zero").Append("weact-h743"),
            name => Assert.DoesNotContain(HardwareContract.For(Targets.Load(name)), f => f.Guard == "ble"));
        Assert.Equal(ble, HardwareContract.For(Targets.Load("host")).Where(f => f.Guard == "ble"));
        Assert.Equal(ble, HardwareContract.For(Targets.Load("host-c")).Where(f => f.Guard == "ble"));

        // the bit streams: the RP2040's and the RP2350's, the ESP32's, the ESP32-S3's, C3's, C5's and C6's, the AVRs'
        // ("bitstream": true), the native code's only; Write waits
        var bitstream = HardwareContract.For(Targets.Load("pico")).Where(f => f.Section == "Bit streams").ToList();
        Assert.Equal(["ChipSharp_Runtime_BitstreamOpen", "ChipSharp_Runtime_BitstreamWrite"], bitstream.Select(f => f.Name));
        Assert.Equal(bitstream, HardwareContract.For(Targets.Load("rp2350-zero")).Where(f => f.Section == "Bit streams"));
        Assert.Equal(bitstream, HardwareContract.For(Targets.Load("esp32-devkitc")).Where(f => f.Section == "Bit streams"));
        Assert.Equal(bitstream, HardwareContract.For(Targets.Load("esp32s3-devkitc")).Where(f => f.Section == "Bit streams"));
        Assert.Equal(bitstream, HardwareContract.For(Targets.Load("esp32c3-supermini")).Where(f => f.Section == "Bit streams"));
        Assert.Equal(bitstream, HardwareContract.For(Targets.Load("esp32c5-devkitc")).Where(f => f.Section == "Bit streams"));
        Assert.Equal(bitstream, HardwareContract.For(Targets.Load("esp32c6-supermini")).Where(f => f.Section == "Bit streams"));
        Assert.All((string[])["uno", "nano", "promicro", "attiny85", "digispark"], name => Assert.Equal(bitstream,
            HardwareContract.For(Targets.Load(name)).Where(f => f.Section == "Bit streams")));
        Assert.All(bitstream, f => Assert.Equal(("bitstream", false), (f.Guard, f.Interpreter)));
        Assert.Equal([true, false], bitstream.Select(f => f.Reentrant));
        Assert.All(chips.Where(name => !name.StartsWith("pico", StringComparison.Ordinal)
                && name is not ("esp32-devkitc" or "esp32s3-devkitc" or "esp32c3-supermini" or "esp32c5-devkitc"
                    or "esp32c6-supermini" or "uno" or "nano")),
            name => Assert.DoesNotContain("Bit streams", Sections(Targets.Load(name))));

        // the analog outputs: the ESP32's and the STM32H743's ("dac": 2), after PWM; the native code's only, and a handler
        // may call each
        var dac = HardwareContract.For(Targets.Load("esp32-devkitc")).Where(f => f.Section == "Analog outputs").ToList();
        Assert.Equal(["ChipSharp_Runtime_DacOutput", "ChipSharp_Runtime_DacWrite", "ChipSharp_Runtime_DacVolts",
            "ChipSharp_Runtime_DacStop"], dac.Select(f => f.Name));
        Assert.Equal(dac, HardwareContract.For(Targets.Load("weact-h743")).Where(f => f.Section == "Analog outputs"));
        Assert.All(dac, f => Assert.Equal(("dac", false, true), (f.Guard, f.Interpreter, f.Reentrant)));
        var esp32 = Sections(Targets.Load("esp32-devkitc"));
        Assert.Equal(esp32.IndexOf("PWM outputs") + 1, esp32.IndexOf("Analog outputs"));
        Assert.All(chips.Where(name => name != "esp32-devkitc"),
            name => Assert.DoesNotContain("Analog outputs", Sections(Targets.Load(name))));

        // the console's port: every target with a console ("console": true, every chip's, the PFS154's that only sends
        // too), the PC's too; the native code's only; Flush waits
        var port = HardwareContract.For(Targets.Load("pico")).Where(f => f.Section == "The console's port").ToList();
        Assert.Equal(["ChipSharp_Runtime_ConsolePortOpen", "ChipSharp_Runtime_ConsolePortWrite", "ChipSharp_Runtime_ConsolePortRead",
            "ChipSharp_Runtime_ConsolePortAvailable", "ChipSharp_Runtime_ConsolePortFlush", "ChipSharp_Runtime_ConsolePortConnected"],
            port.Select(f => f.Name));
        Assert.All(port, f => Assert.Equal(("console", false), (f.Guard, f.Interpreter)));
        Assert.Equal([true, true, true, true, false, true], port.Select(f => f.Reentrant));
        Assert.All(chips.Append("host"), name => Assert.Contains("The console's port", Sections(Targets.Load(name))));
        Assert.DoesNotContain("The console's input", Sections(Targets.Load("pfs154-bare")));

        // the serial ports' control (Uart.Close, Uart.DetectBaud): the chips whose runtimes have it ("uartControl": true),
        // right after the serial ports; the native code's only; DetectBaud waits
        string[] control = ["pico", "pico-w", "rp2350-zero", "esp32-devkitc"];
        var close = HardwareContract.For(Targets.Load("pico")).Where(f => f.Section == "Serial port control").ToList();
        Assert.Equal(["ChipSharp_Runtime_UartClose", "ChipSharp_Runtime_UartDetectBaud"], close.Select(f => f.Name));
        Assert.All(close, f => Assert.Equal(("uartControl", false), (f.Guard, f.Interpreter)));
        Assert.Equal([true, false], close.Select(f => f.Reentrant));
        Assert.All(control, name =>
        {
            var sections = Sections(Targets.Load(name));
            Assert.Equal(sections.IndexOf("Serial ports") + 1, sections.IndexOf("Serial port control"));
        });
        Assert.All(chips.Except(control), name => Assert.DoesNotContain("Serial port control", Sections(Targets.Load(name))));

        // the storage area: every chip's but the PFS154's ("storage": true), not the PC's; the native code's only; Read,
        // Write and Erase wait
        var storage = HardwareContract.For(Targets.Load("pico")).Where(f => f.Section == "Storage").ToList();
        Assert.Equal(["ChipSharp_Runtime_StorageSize", "ChipSharp_Runtime_StorageEraseSize", "ChipSharp_Runtime_StorageWriteSize",
            "ChipSharp_Runtime_StorageRead", "ChipSharp_Runtime_StorageWrite", "ChipSharp_Runtime_StorageErase"],
            storage.Select(f => f.Name));
        Assert.All(storage, f => Assert.Equal(("storage", false), (f.Guard, f.Interpreter)));
        Assert.Equal([true, true, true, false, false, false], storage.Select(f => f.Reentrant));
        Assert.All(chips.Where(name => name != "pfs154-bare"), name => Assert.Contains("Storage", Sections(Targets.Load(name))));
        Assert.DoesNotContain("Storage", Sections(Targets.Load("pfs154-bare")));
        Assert.DoesNotContain("Storage", Sections(Targets.Load("host")));

        // the external flash: the WeAct H743's alone ("externalFlash": true in the board's file, not the chip's); the
        // native code's only; every function waits (the first call brings the flash up)
        var flash = HardwareContract.For(Targets.Load("weact-h743")).Where(f => f.Section == "External flash").ToList();
        Assert.Equal(["ChipSharp_Runtime_ExternalFlashSize", "ChipSharp_Runtime_ExternalFlashAddress",
            "ChipSharp_Runtime_ExternalFlashRead", "ChipSharp_Runtime_ExternalFlashWrite", "ChipSharp_Runtime_ExternalFlashErase"],
            flash.Select(f => f.Name));
        Assert.All(flash, f => Assert.Equal(("externalFlash", false, false), (f.Guard, f.Interpreter, f.Reentrant)));
        Assert.Equal(Sections(Targets.Load("weact-h743")).IndexOf("Storage") + 1,
            Sections(Targets.Load("weact-h743")).IndexOf("External flash"));
        Assert.All([.. chips, "stm32h743vi", "host"],
            name => Assert.DoesNotContain("External flash", Sections(Targets.Load(name))));
    }

    [Fact]
    public void The_sections_of_wave_3_and_the_protocols_are_the_native_codes_of_the_targets_with_their_guards()
    {
        static List<string> Sections(TargetDescription target) =>
            [.. HardwareContract.For(target).Select(f => f.Section).Distinct()];
        List<HardwareFunction> Of(string target, string section) =>
            [.. HardwareContract.For(Targets.Load(target)).Where(f => f.Section == section)];
        void Only(string section, string[] boards)
        {
            var all = new[]
            {
                "uno", "nano", "atmega328p-bare", "promicro", "digispark", "pico", "pico-w", "pico-usb", "pico-plus2",
                "rp2350-zero", "rp2350-zero-usb", "bluepill", "bluepill-usb", "blackpill-f411", "blackpill-f411-usb",
                "weact-h743", "weact-h743-usb", "nrf52840-supermini", "nrf52840-supermini-usb", "esp32-devkitc", "esp32-cam",
                "esp32s3-devkitc", "esp32s3-n16r8", "esp32c3-supermini", "esp32c5-devkitc", "esp32c6-supermini", "d1-mini",
                "ch32v003-evt", "stm8s103-board", "pfs154-bare", "pms150c-bare", "host", "host-c", "host-vm",
            };
            Assert.Equal(boards.Order(StringComparer.Ordinal),
                all.Where(name => Sections(Targets.Load(name)).Contains(section)).Order(StringComparer.Ordinal));
        }

        // I2S audio: the RP2040's and RP2350's (PIO) and the ESP32's and ESP32-S3's ("i2s": true), after the pulse
        // counters; Read and Write wait
        var i2s = Of("pico", "I2S audio");
        Assert.Equal(["ChipSharp_Runtime_I2sOpen", "ChipSharp_Runtime_I2sRead", "ChipSharp_Runtime_I2sWrite",
            "ChipSharp_Runtime_I2sAvailable", "ChipSharp_Runtime_I2sClose"], i2s.Select(f => f.Name));
        Assert.All(i2s, f => Assert.Equal(("i2s", false), (f.Guard, f.Interpreter)));
        Assert.Equal([true, false, false, true, true], i2s.Select(f => f.Reentrant));
        Only("I2S audio", ["pico", "pico-w", "pico-usb", "pico-plus2", "rp2350-zero", "rp2350-zero-usb", "esp32-devkitc",
            "esp32-cam", "esp32s3-devkitc", "esp32s3-n16r8"]);
        Assert.Equal(Sections(Targets.Load("pico")).IndexOf("Pulse counters") + 1, Sections(Targets.Load("pico")).IndexOf("I2S audio"));

        // the serial line control (frame formats, breaks, WaitSent, Sending, DriverEnable): every chip with a serial port
        // ("uartLine": true), right after the serial ports (and their control where a chip has it); WaitSent and SendBreak
        // wait
        var line = Of("uno", "Serial line control");
        Assert.Equal(["ChipSharp_Runtime_UartFormat", "ChipSharp_Runtime_UartWaitSent", "ChipSharp_Runtime_UartSending",
            "ChipSharp_Runtime_UartSendBreak", "ChipSharp_Runtime_UartBreakReceived", "ChipSharp_Runtime_UartDriverEnable"],
            line.Select(f => f.Name));
        Assert.All(line, f => Assert.Equal(("uartLine", false), (f.Guard, f.Interpreter)));
        Assert.Equal([true, false, true, false, true, true], line.Select(f => f.Reentrant));
        Only("Serial line control", ["uno", "nano", "atmega328p-bare", "promicro", "pico", "pico-w", "pico-usb", "pico-plus2",
            "rp2350-zero", "rp2350-zero-usb", "bluepill", "bluepill-usb", "blackpill-f411", "blackpill-f411-usb", "weact-h743",
            "weact-h743-usb", "nrf52840-supermini", "nrf52840-supermini-usb", "esp32-devkitc", "esp32-cam", "esp32s3-devkitc",
            "esp32s3-n16r8", "esp32c3-supermini", "esp32c5-devkitc", "esp32c6-supermini", "d1-mini", "ch32v003-evt",
            "stm8s103-board"]);
        Assert.All((string[])["uno", "pico", "esp32-devkitc", "weact-h743", "stm8s103-board"], name =>
        {
            var sections = Sections(Targets.Load(name));
            Assert.Equal(Math.Max(sections.IndexOf("Serial ports"), sections.IndexOf("Serial port control")) + 1,
                sections.IndexOf("Serial line control"));
        });

        // device mode: the I2C target on the ATmega328P, the RP2040 and RP2350, the STM32F103 and F411 and the ESP32-S3
        // (not the ESP32, whose controller cannot hold the clock), the SPI peripheral on those and the ESP32; after the
        // buses; every function may run in a handler
        var target = Of("pico", "The I2C target");
        var peripheral = Of("pico", "The SPI peripheral");
        Assert.Equal(["ChipSharp_Runtime_I2cTargetOpen", "ChipSharp_Runtime_I2cTargetRead", "ChipSharp_Runtime_I2cTargetRequested",
            "ChipSharp_Runtime_I2cTargetReply", "ChipSharp_Runtime_I2cTargetClose"], target.Select(f => f.Name));
        Assert.Equal(["ChipSharp_Runtime_SpiPeripheralOpen", "ChipSharp_Runtime_SpiPeripheralRead",
            "ChipSharp_Runtime_SpiPeripheralReply", "ChipSharp_Runtime_SpiPeripheralClose"], peripheral.Select(f => f.Name));
        Assert.All(target, f => Assert.Equal(("i2cTarget", false, true), (f.Guard, f.Interpreter, f.Reentrant)));
        Assert.All(peripheral, f => Assert.Equal(("spiPeripheral", false, true), (f.Guard, f.Interpreter, f.Reentrant)));
        string[] devices = ["uno", "nano", "atmega328p-bare", "pico", "pico-w", "pico-usb", "pico-plus2", "rp2350-zero",
            "rp2350-zero-usb", "bluepill", "bluepill-usb", "blackpill-f411", "blackpill-f411-usb", "esp32s3-devkitc",
            "esp32s3-n16r8"];
        Only("The I2C target", devices);
        Only("The SPI peripheral", [.. devices, "esp32-devkitc", "esp32-cam"]);
        Assert.Equal(Sections(Targets.Load("uno")).IndexOf("The SPI buses") + 1, Sections(Targets.Load("uno")).IndexOf("The I2C target"));

        // the SD bus: the STM32H743's, the F411's on blackpill-f411-usb (on blackpill-f411 its data line 2 is the console's
        // TX), the ESP32-S3's and the ESP32's; every function waits
        var sd = Of("weact-h743", "SD bus");
        Assert.Equal(["ChipSharp_Runtime_SdBusOpen", "ChipSharp_Runtime_SdBusClose", "ChipSharp_Runtime_SdBusClock",
            "ChipSharp_Runtime_SdBusWidth", "ChipSharp_Runtime_SdBusCommand", "ChipSharp_Runtime_SdBusResponse",
            "ChipSharp_Runtime_SdBusRead", "ChipSharp_Runtime_SdBusWrite"], sd.Select(f => f.Name));
        Assert.All(sd, f => Assert.Equal(("sdBus", false, false), (f.Guard, f.Interpreter, f.Reentrant)));
        Only("SD bus", ["weact-h743", "weact-h743-usb", "blackpill-f411-usb", "esp32-devkitc", "esp32-cam", "esp32s3-devkitc",
            "esp32s3-n16r8"]);

        // CAN: the chips with a controller ("can": how many buses); every function may run in a handler
        var can = Of("weact-h743", "CAN");
        Assert.Equal(["ChipSharp_Runtime_CanOpen", "ChipSharp_Runtime_CanSend", "ChipSharp_Runtime_CanReceive",
            "ChipSharp_Runtime_CanAvailable", "ChipSharp_Runtime_CanFilter", "ChipSharp_Runtime_CanAcceptAll",
            "ChipSharp_Runtime_CanState", "ChipSharp_Runtime_CanTransmitErrors", "ChipSharp_Runtime_CanReceiveErrors",
            "ChipSharp_Runtime_CanLost", "ChipSharp_Runtime_CanRecover", "ChipSharp_Runtime_CanClose"], can.Select(f => f.Name));
        Assert.All(can, f => Assert.Equal(("can", false, true), (f.Guard, f.Interpreter, f.Reentrant)));
        Only("CAN", ["bluepill", "bluepill-usb", "weact-h743", "weact-h743-usb", "esp32-devkitc", "esp32-cam",
            "esp32s3-devkitc", "esp32s3-n16r8", "esp32c3-supermini", "esp32c5-devkitc", "esp32c6-supermini"]);
        Assert.Equal(["1", "2", "1", "1", "1", "2", "2"], ((string[])["bluepill", "weact-h743", "esp32-devkitc",
            "esp32s3-devkitc", "esp32c3-supermini", "esp32c5-devkitc", "esp32c6-supermini"])
            .Select(name => Targets.Load(name).Capabilities["can"]));

        // the camera's bus: the ESP32-CAM's alone
        var camera = Of("esp32-cam", "Camera bus");
        Assert.Equal(["ChipSharp_Runtime_CameraBusOpen", "ChipSharp_Runtime_CameraBusClose", "ChipSharp_Runtime_CameraBusCapture",
            "ChipSharp_Runtime_CameraBusLength"], camera.Select(f => f.Name));
        Assert.All(camera, f => Assert.Equal(("camera", false), (f.Guard, f.Interpreter)));
        Only("Camera bus", ["esp32-cam"]);

        // the USB classes: the six boards whose console is the chip's own USB port ("usbClasses": true), three sections
        string[] usb = ["pico-usb", "rp2350-zero-usb", "bluepill-usb", "blackpill-f411-usb", "weact-h743-usb",
            "nrf52840-supermini-usb"];
        foreach (var (section, count) in new[] { ("USB HID", 12), ("USB MIDI", 3), ("USB disk", 8) })
        {
            var functions = Of("pico-usb", section);
            Assert.Equal(count, functions.Count);
            Assert.All(functions, f => Assert.Equal(("usbClasses", false), (f.Guard, f.Interpreter)));
            Only(section, usb);
        }

        // networking: the PC's (Winsock, "net": true; the ESP32s' in their ESP-IDF build alone); Wi-Fi's access point and
        // ESP-NOW the PC's stand-ins' too
        var net = Of("host", "Networking");
        Assert.Equal(16, net.Count);
        Assert.All(net, f => Assert.Equal(("net", false, false), (f.Guard, f.Interpreter, f.Reentrant)));
        Only("Networking", ["host", "host-c", "host-vm"]);
        Only("Wi-Fi access point", ["host", "host-c", "host-vm"]);
        Only("ESP-NOW", ["host", "host-c", "host-vm"]);
    }

    [Theory]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("pfs154-bare")]
    [InlineData("stm8s103-board")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("ch32v003-evt")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32c6-supermini")]
    [InlineData("esp32c3-supermini")]
    public void A_chip_runtime_ships_the_header_and_each_C_file_that_defines_a_function_of_the_contract_includes_it(
        string name)
    {
        var target = Targets.Load(name);
        var files = RuntimeFiles(target);

        Assert.Equal(HardwareHeader.Text.ReplaceLineEndings("\n"),
            Assert.Single(files, f => f.FileName == HardwareContract.HeaderFileName).Content.ReplaceLineEndings("\n"));
        var defining = files.Where(f => f.FileName.EndsWith(".c", StringComparison.Ordinal)
            && HardwareContract.Functions.Any(function => Defines(f.Content, function.Name))).ToList();
        Assert.NotEmpty(defining);
        // directly, or through a header of the runtime's that includes it (a chip family's shared device mode files take
        // their chip's own header, rp2040_device.h, esp32_device.h, which includes it)
        var including = new HashSet<string>(StringComparer.Ordinal) { HardwareContract.HeaderFileName };
        while (files.Where(f => f.FileName.EndsWith(".h", StringComparison.Ordinal) && !including.Contains(f.FileName)
            && including.Any(header => f.Content.Contains($"#include \"{header}\"", StringComparison.Ordinal))).ToList()
            is { Count: > 0 } more)
        {
            including.UnionWith(more.Select(f => f.FileName));
        }

        Assert.All(defining, file => Assert.True(including.Any(header => file.Content.Contains($"#include \"{header}\"",
            StringComparison.Ordinal)), $"{file.FileName} defines a function of the contract but does not include it"));
        // the shared files and compiler-rt's stay as they were: only the chip's and architecture's own include it, and the
        // RP2040's and RP2350's shared device mode files (chipsharp_rp2_*, a chip family's own, as a chip's files are)
        Assert.All(files.Where(f => f.FileName.StartsWith("chipsharp_", StringComparison.Ordinal) && f.FileName.EndsWith(".c",
                StringComparison.Ordinal) && !f.FileName.StartsWith("chipsharp_rp2_", StringComparison.Ordinal)),
            file => Assert.DoesNotContain("#include", file.Content));
    }

    [PicoFact]
    public void The_Picos_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        var pico = Targets.Load("pico").WithoutHeap();

        var elf = Link(pico, new ClangToolchain(new ClangToolchainOptions
        {
            OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }));

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.All(Referenced(pico), name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    [AvrFact]
    public void The_Unos_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        // all of them at once, device mode and the serial line control among them, do not fit in the ATmega328P's 32 KB (a
        // program has only those it uses): a board of the chip with 64 KB, for the link alone
        var uno = new TargetLoader(TargetsWith("uno-contract.json", """
            { "name": "uno-contract", "inherits": "uno", "memory": { "flash": { "size": "64K" } } }
            """)).Load("uno-contract");

        var elf = Link(uno, new ClangToolchain(new ClangToolchainOptions
        {
            Driver = ClangDriver.Zig, OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }));

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.All(Referenced(uno), name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    [PicoFact]
    public void The_CH32V003s_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        // all of them at once, the buses, the analog inputs and PWM with the console's every type, do not fit in the
        // CH32V003's 16 KB (a program has only those it uses): a board of the chip with 32 KB, for the link alone
        var ch32 = new TargetLoader(TargetsWith("ch32v003-contract.json", """
            { "name": "ch32v003-contract", "inherits": "ch32v003-evt", "memory": { "flash": { "size": "32K" } } }
            """)).Load("ch32v003-contract");

        var elf = Link(ch32, new ClangToolchain(new ClangToolchainOptions
        {
            OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }));

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.All(Referenced(ch32), name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    [XtensaFact]
    public void The_ESP32_S3s_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        var s3 = Targets.Load("esp32s3-devkitc").WithoutHeap();

        var elf = Link(s3, new ClangToolchain(new ClangToolchainOptions
        {
            OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }));

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.All(Referenced(s3), name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    [XtensaFact]
    public void The_ESP32s_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        var esp32 = Targets.Load("esp32-devkitc").WithoutHeap();

        var elf = Link(esp32, new ClangToolchain(new ClangToolchainOptions
        {
            OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }));

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.All(Referenced(esp32), name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    [PicoFact]
    public void The_STM32H743s_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        // the analog outputs among them (DAC1, in stm32h743_adc.c)
        var h743 = Targets.Load("weact-h743").WithoutHeap();
        Assert.Contains("ChipSharp_Runtime_DacVolts", Referenced(h743));

        var elf = Link(h743, new ClangToolchain(new ClangToolchainOptions
        {
            OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }));

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.All(Referenced(h743), name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    /// <summary>The shipped target files, copied into the scratch folder, with a board file of the test's.</summary>
    private string TargetsWith(string board, string json)
    {
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*.json",
            SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        File.WriteAllText(Path.Combine(targets, "board", board), json);
        return targets;
    }

    [SdccFact]
    public void The_STM8S103s_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        // all of them at once do not fit in the STM8S103F3's 8 KB (a program has only those it uses): a board of the
        // chip with the 32 KB the STM8's code addresses reach, for the link alone
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*.json",
            SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        File.WriteAllText(Path.Combine(targets, "board", "stm8s103-contract.json"), """
            { "name": "stm8s103-contract", "inherits": "stm8s103-board", "memory": { "flash": { "size": "32K" } } }
            """);
        var stm8 = new TargetLoader(targets).Load("stm8s103-contract");

        var ihx = Link(stm8, new SdccToolchain(new SdccToolchainOptions
        {
            OutputFolder = _scratch, ProgramName = "Contract", UseCache = false,
        }));

        // SDCC's map names each symbol with a '_' first, cut at 32 characters, and the module it is in (and sdcc fails a
        // program that uses a symbol nothing defines)
        var map = File.ReadAllText(Path.ChangeExtension(ihx, ".map"));
        Assert.All(Referenced(stm8), name => Assert.Matches($@"\s{Regex.Escape(("_" + name)[..Math.Min(32, name.Length + 1)])}\s",
            map));
    }

    [SdccTheory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void The_Padauk_runtime_defines_every_function_each_Padauk_boards_target_has(string board)
    {
        // the programs only link, never run: 16 bytes for the stack, not the target's 48, so that the RAM of a small chip
        // (the PMS171B's 96 bytes, the PMS152's 80) holds the variables of the runtime's files a part takes
        var target = CSdcc.WithStack(Targets.Load(board), "16");
        var names = Referenced(target);

        // all of them take more than 2K words of program memory: a part of them a program, as many parts as the chip's
        // words need (two on a chip with 2016 words, as the PFS154; three on the PMS171B's 1512, four on the PMS152's 1254)
        var words = SizeParser.Parse(target.Setting("memory.program.size")!) / 2;
        var count = (int)Math.Ceiling(2 * 2016.0 / words);
        List<List<string>> parts = [.. names.Chunk((names.Count + count - 1) / count).Select(part => part.ToList())];
        for (var i = 0; i < parts.Count; i++)
        {
            var folder = Path.Combine(_scratch, $"{board}-{i}");
            // the events' handlers, which the runtime's files of the events call
            var program = new StringBuilder()
                .Append("#include \"").Append(HardwareContract.HeaderFileName).Append("\"\n\n")
                .Append(string.Concat(Interrupts.ForTarget(target).Values.Select(e => $"void {e.Symbol}(void)\n{{\n}}\n\n")))
                .Append("chipsharp_i32 chipsharp_entry(void)\n{\n    return 0;\n}\n")
                .ToString();
            // and a goto to each function (SDCC's pdk14 port takes no table of their addresses in C), never run
            var references = new StringBuilder("    .module contract_references\n    .area CODE\n_contract_references::\n")
                .Append(string.Concat(parts[i].Select(name => $"    goto _{name}\n")))
                .ToString();

            new SdccToolchain(new SdccToolchainOptions { OutputFolder = folder, ProgramName = "Contract", UseCache = false })
                .Build(new GeneratedCode(
                [
                    .. RuntimeFiles(target), new GeneratedFile("contract.c", program),
                    new GeneratedFile("contract_references.s", references),
                ]), target);

            // the linker fails a program whose symbol nothing defines; and each is in the program
            var map = File.ReadAllText(Path.Combine(folder, "Contract.map"));
            Assert.All(parts[i], name => Assert.Contains("_" + name[..Math.Min(name.Length, 31)], map));
        }
    }

    [SdccFact]
    public void The_header_compiles_with_SDCC_for_the_Padauk_and_STM8_chips_with_reentrant_functions_on_the_Padauk()
    {
        // and the PDK13's and PDK15's ports (sdcc -mpdk13, -mpdk15), on the PMS150C's and PFS173's boards
        foreach (var target in new[] { SdccPrograms.Pfs154, SdccPrograms.Stm8s103, Targets.Load("pms150c-bare"), Targets.Load("pfs173-bare") })
        {
            var folder = Path.Combine(_scratch, target.Name);
            var code = new GeneratedCode(
            [
                new GeneratedFile(HardwareContract.HeaderFileName, HardwareHeader.Text),
                new GeneratedFile("contract.c", $$"""
                    #include "{{HardwareContract.HeaderFileName}}"

                    static volatile chipsharp_i32 last;

                    void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin) CHIPSHARP_REENTRANT
                    {
                        last = pin;
                    }

                    void ChipSharp_Runtime_DelayMilliseconds(chipsharp_i32 milliseconds)
                    {
                        last = milliseconds;
                    }

                    chipsharp_i32 chipsharp_entry(void)
                    {
                        ChipSharp_Runtime_PinToggle(13);
                        ChipSharp_Runtime_DelayMilliseconds(sizeof(chipsharp_i32) == 4 && sizeof(chipsharp_i64) == 8 ? 1 : -1);
                        return last;
                    }

                    void main(void)
                    {
                        chipsharp_entry();
                    }
                    """),
            ]);

            new SdccToolchain(new SdccToolchainOptions { OutputFolder = folder, ProgramName = "Contract", UseCache = false })
                .Build(code, target);

            // SDCC's Padauk ports keep a reentrant function's parameters on the stack, the others' at fixed addresses
            var assembly = File.ReadAllText(Path.Combine(folder, "contract.c.asm"));
            var pdk = target.Setting("sdcc.port")?.StartsWith("pdk", StringComparison.Ordinal) == true; // pdk13, pdk14, pdk15
            Assert.Equal(pdk, !assembly.Contains("_ChipSharp_Runtime_PinToggle_PARM_1", StringComparison.Ordinal)
                && assembly.Contains("_ChipSharp_Runtime_DelayMilliseconds_PARM_1", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_header_compiles_for_Arm_and_RISC_V_with_clang_strictly()
    {
        if (PicoTools.MissingLlvm.Value is not null)
        {
            return;
        }

        Directory.CreateDirectory(_scratch);
        File.WriteAllText(Path.Combine(_scratch, HardwareContract.HeaderFileName), HardwareHeader.Text);
        File.WriteAllText(Path.Combine(_scratch, "contract.c"), $"#include \"{HardwareContract.HeaderFileName}\"\n" +
            "_Static_assert(sizeof(chipsharp_i32) == 4 && sizeof(chipsharp_u32) == 4 && sizeof(chipsharp_i64) == 8 " +
            "&& sizeof(chipsharp_f64) == 8 && sizeof(chipsharp_u8) == 1, \"the contract's types\");\n");
        foreach (var triple in (string[])["thumbv6m-none-eabi", "riscv32-unknown-elf", "x86_64-pc-windows-msvc"])
        {
            var (exitCode, output) = Run(new ClangToolchain().FindClang(),
                [$"--target={triple}", "-ffreestanding", "-std=c11", "-Wall", "-Wextra", "-pedantic", "-Werror",
                    "-fsyntax-only", "contract.c"], _scratch);
            Assert.True(exitCode == 0, $"{triple}: {output}");
        }
    }

    [Fact]
    public void The_C_code_generator_declares_the_runtimes_functions_reentrant_where_the_contract_does_on_the_Padauk()
    {
        // each board's LED: PA4 on the PFS154, PB5 (13) on the STM8S103, whose TSSOP20 has no PA4 (chipsharp check refuses
        // a constant pin its chip's "ports" do not have)
        string Generated(string target)
        {
            var description = Targets.Load(target);
            var source = $$"""
                using ChipSharp.Hardware;

                Pin.Output({{description.Pins["LED"]}});
                while (true)
                {
                    Pin.Toggle({{description.Pins["LED"]}});
                    Timing.DelayMilliseconds(500);
                }
                """;
            var bytes = ChipSharp.Tests.Support.CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Blink");
            var module = ChipSharp.Frontend.Lowering.IlToTir.Lower(ChipSharp.Frontend.Analysis.WholeProgramPass.Analyze(
                IlAssembly.Load(bytes, "Blink.dll"), description));
            return Assert.Single(new ChipSharp.Backend.C.CCodeGenerator().Generate(module, description).Files).Content;
        }

        // SDCC's pdk14 keeps a function's parameters at fixed addresses unless it is __reentrant: the program's
        // prototype must say what the runtime's definition (CHIPSHARP_REENTRANT) does, or the call passes them wrong
        var padauk = Generated("pfs154-bare");
        Assert.Matches(@"void ChipSharp_Runtime_PinToggle\(u?int32_t \w+\) CS_REENTRANT;", padauk);
        Assert.Matches(@"void ChipSharp_Runtime_DelayMilliseconds\(u?int32_t \w+\);", padauk);
        Assert.Contains("#define CS_REENTRANT __reentrant", padauk);
        Assert.Matches(@"void ChipSharp_Runtime_PinToggle\(u?int32_t \w+\);", Generated("stm8s103-board"));
    }

    /// <summary>
    /// A program that references every function <paramref name="target"/>'s runtime must define, and every clear
    /// function its interrupts table names, linked with the runtime: a function missing, or defined with other types than
    /// the header's, fails the build (the C of the runtime includes the header).
    /// </summary>
    private string Link(TargetDescription target, IToolchain toolchain)
    {
        var names = Referenced(target);
        var program = new StringBuilder()
            .Append("#include \"").Append(HardwareContract.HeaderFileName).Append("\"\n\n")
            .Append(string.Concat(Interrupts.ForTarget(target).Values.Where(i => i.Clear is not null)
                .Select(i => $"void {i.Clear}(void);\n")))
            .Append("typedef void (*function)(void);\n\nstatic volatile function const used[] =\n{\n")
            .Append(string.Concat(names.Select(name => $"    (function){name},\n")))
            .Append("};\n\nchipsharp_i32 chipsharp_entry(void)\n{\n    chipsharp_i32 count = 0;\n")
            .Append("    for (unsigned int i = 0; i < sizeof used / sizeof used[0]; i++)\n    {\n")
            .Append("        count += used[i] != 0;\n    }\n\n    return count;\n}\n")
            .ToString();
        // a program that calls ConsolePort's functions has the runtime's sign of it, which the chips compile them with
        // (ConsolePortRuntime: without it, they are left out); one that calls Uart.Close or DetectBaud, theirs
        // (UartControlRuntime); one that reads Console.KeyAvailable, its own (ConsoleKeyRuntime: the STM8S103 compiles
        // the function only then, so that SDCC's linker, which takes a module whole, leaves it out of every other program)
        var code = new GeneratedCode(
        [
            .. RuntimeFiles(target),
            .. HardwareContract.Has(target, "console") ? ConsolePortRuntime.Files : Array.Empty<GeneratedFile>(),
            .. HardwareContract.Has(target, "consoleInput") ? ConsoleKeyRuntime.Files : Array.Empty<GeneratedFile>(),
            .. HardwareContract.Has(target, "uartControl") ? UartControlRuntime.Files : Array.Empty<GeneratedFile>(),
            new GeneratedFile("contract.c", program),
        ]);
        return toolchain.Build(code, target).Path;
    }

    /// <summary>The functions of the contract <paramref name="target"/> has, and the clear functions of its events.</summary>
    private static List<string> Referenced(TargetDescription target) =>
    [
        .. HardwareContract.For(target).Select(f => f.Name),
        .. Interrupts.ForTarget(target).Values.Select(i => i.Clear).OfType<string>(),
    ];

    /// <summary>Every file of the target's runtime, as a build takes them.</summary>
    private static List<GeneratedFile> RuntimeFiles(TargetDescription target)
    {
        var runtime = target.Runtime switch
        {
            "rp2040" => (IArchRuntime)new Rp2040Runtime(),
            "atmega328p" => new Atmega328pRuntime(),
            "padauk" => new PadaukRuntime(),
            "stm8s103f3" => new Stm8s103Runtime(),
            "esp32c5" => new Esp32c5Runtime(),
            "esp32c6" => new Esp32c6Runtime(),
            "esp32c3" => new Esp32c3Runtime(),
            "esp32" => new Esp32Runtime(),
            "esp32s3" => new Esp32s3Runtime(),
            "ch32v003" => new Ch32v003Runtime(),
            "stm32h743" => new ChipSharp.Runtime.Stm32h743.Stm32h743Runtime(),
            _ => throw new InvalidOperationException(target.Runtime),
        };
        // and the storage files, which a build adds for a program that uses Storage (IStorageRuntime), and the external
        // flash's, for one that uses ExternalFlash (IExternalFlashRuntime)
        return
        [
            .. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files, .. runtime.Atomics(target).Files,
            .. runtime is IStorageRuntime storage && HardwareContract.Has(target, "storage") ? storage.Storage(target).Files : [],
            .. runtime is IExternalFlashRuntime flash && HardwareContract.Has(target, "externalFlash")
                ? flash.ExternalFlash(target).Files : [],
            // and those of the parts only a program that uses them has: the serial line control, the USB classes, device
            // mode, the SD bus, CAN, the camera's bus
            .. ContractParts.Files(runtime, target),
        ];
    }

    /// <summary>Runs a tool in <paramref name="folder"/>: its exit code, and what it wrote.</summary>
    private static (int ExitCode, string Output) Run(string tool, IReadOnlyList<string> arguments, string folder)
    {
        var start = new ProcessStartInfo(tool)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Result + errors);
    }

    /// <summary>True when <paramref name="c"/> defines the function <paramref name="name"/> (not only declares it).</summary>
    private static bool Defines(string c, string name) =>
        Regex.IsMatch(c.ReplaceLineEndings("\n"), $@"\b{Regex.Escape(name)}\([^;{{]*\)[^;{{]*\n?\{{");

    [Fact]
    public void The_Ethernet_section_is_the_STM32H743_Ethernet_boards_and_the_ESP_IDF_build_of_an_ESP32_board_that_names_its_port()
    {
        // the board's own Ethernet port: the ESP32 Ethernet boards' in their ESP-IDF build alone (native Ethernet A:
        // EspIdfEthernetTests), not their freestanding build's; the STM32H743 Ethernet boards' own, under lwIP (native
        // Ethernet B), with Net's; no other target's; the native code's only, after Wi-Fi in the header
        string[] boards = ["wt32-eth01", "olimex-esp32-poe", "esp32-devkitc", "esp32s3-devkitc", "host", "pico-w", "uno", "weact-h743"];
        Assert.All(boards, name => Assert.DoesNotContain(HardwareContract.For(Targets.Load(name)), f => f.Section == "Ethernet"));
        Assert.All((string[])["nucleo-h743zi2", "weact-h743-lan8720"], name => Assert.Equal(["Ethernet", "Networking"],
            HardwareContract.For(Targets.Load(name)).Select(f => f.Section).Where(s => s is "Ethernet" or "Networking").Distinct()));
        var ethernet = HardwareContract.Functions.Where(f => f.Section == "Ethernet").ToList();
        Assert.Equal(5, ethernet.Count);
        Assert.All(ethernet, f => Assert.Equal(("ethernet", false), (f.Guard, f.Interpreter)));
        var names = HardwareContract.Functions.Select(f => f.Name).ToList();
        Assert.Equal(names.IndexOf("ChipSharp_Runtime_WifiDisconnect") + 1, names.IndexOf("ChipSharp_Runtime_EthernetConnect"));
    }
}
