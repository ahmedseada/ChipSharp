using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// A program that is built with ESP-IDF: one that reaches an ESP-IDF feature (<see cref="EspIdfBuild.Features"/>: it
/// calls Wifi) on a target whose chip file has an <c>"espIdf"</c> block (every ESP32-S3 board in Wi-Fi wave 1). The
/// check sees the board as loaded, before the build's switch (src/ChipSharp.Build/ChipSharpBuilder.cs makes the
/// <see cref="EspIdfBuild.On"/> copy after the program is translated), so the rules here say what that copy will be:
/// <list type="bullet">
/// <item>it has the feature: <see cref="Lets"/>, which <see cref="WifiRules"/> asks before it refuses Wifi;</item>
/// <item>it lacks what the block's <c>"capabilities"</c> turn off (on the ESP32-S3 since Wi-Fi wave 2's piece E3:
/// ExternalFlash, which no ESP32 has in either build, and Uart.Close and DetectBaud, which the S3 has in no build; its
/// serial ports UART0-2 with the uart event, I2C and SPI (E1), PWM and the ADC with the temperature sensor (E2a), the
/// pulse counters and the bit streams with Ws2812Pin (E2b), Storage and the parts that keep data there, and ConsolePort
/// (E3) are on, the block saying nothing of them: targets/chip/esp32s3.json; the classic ESP32's PWM, ADC and DAC (E2a),
/// its serial ports with Uart.Close and DetectBaud, I2C, SPI, pulse counters and bit streams (E2b), Storage and
/// ConsolePort (E3) are on too: targets/chip/esp32.json; a block that turns a kind off has it refused here: the Wi-Fi
/// handoff of 2026-12-20, 2.2 and 4 C; a kind the chip has in no build, the S3's DAC and Uart.Close, the ESP32's
/// temperature sensor and both chips' ExternalFlash, is refused by its own rule with the freestanding build's words, as
/// <see cref="Lacks"/> leaves it): each kind is one problem, at all its places, which says so
/// (<see cref="Unsupported.NotInEspIdfBuild"/>). The same program without the feature is the freestanding build, which has
/// them all;</item>
/// <item>a bus clock the ESP-IDF build cannot make though the freestanding build can: the block's <c>"i2c"</c> and
/// <c>"spi"</c> <c>"frequency"</c>, where it gives one, narrow the target's own (the ESP32's: its I2C and SPI controllers
/// count the APB, which ESP-IDF runs at 80 MHz where the freestanding build has 40, so the slowest clocks are 2442 and 153
/// Hz, not 1221 and 77: src/ChipSharp.Runtime.EspIdf/espidf_i2c.c, espidf_spi.c), and a constant frequency of I2c.Open or
/// Spi.Open inside the target's range and outside the block's is a problem (<see cref="Unsupported.BusClockInEspIdfBuild"/>;
/// one outside the target's is <see cref="HardwareBuses"/>' to say);</item>
/// <item>while Wifi is on (WifiAccessPoint and EspNow too: <see cref="EspIdfFeature.UsesWifiRadio"/>), ADC2's pins (the
/// block's <c>"adc2"</c>) are the radio's: a constant pin of Adc.Input or Adc.Read among them is a problem (<see cref="Unsupported.Adc2WithWifi"/>) where the copy has the ADC (on the ESP32-S3
/// and the ESP32 since Wi-Fi wave 2's piece E2a; a pin that is not a constant the runtime stops at, with a message that
/// says the same: src/ChipSharp.Runtime.EspIdf/espidf_adc.c). The ESP32-S3 datasheet v2.2, 4.2.2.1 "SAR ADC": "the
/// ADC2_CHx analog functions ... cannot be used with Wi-Fi simultaneously", ADC2_CH0-9 on GPIO 11-20 (its table 2-8);
/// ESP-IDF v6.1.1's adc_oneshot.rst, "Hardware Limitations": "ADC2 is also used by Wi-Fi" (adc_oneshot_read then fails
/// with ESP_ERR_TIMEOUT: components/esp_adc/adc_oneshot.c, lines 228-230).</item>
/// </list>
/// Written over <see cref="EspIdfBuild.Features"/>, so that the next feature (Bluetooth LE, step 7) needed no change here
/// but its second class (<see cref="EspIdfFeature.HardwareClasses"/>). The whole-program pass applies it; checked without
/// a target, nothing is built with ESP-IDF.
/// </summary>
internal static class EspIdfRules
{
    private const string Adc = "ChipSharp.Hardware.Adc";

    /// <summary>
    /// The buses whose clock the block may narrow: the class, the name in messages, the block's (and the target's) setting,
    /// and where Open's frequency is among its parameters (I2c.Open(bus, sda, scl, frequency), Spi.Open(bus, sck, tx, rx,
    /// frequency, mode)).
    /// </summary>
    private static readonly (string Class, string Name, string Setting, int Parameters, int Frequency)[] Clocks =
    [
        ("ChipSharp.Hardware.I2c", "I2C", "i2c", 4, 3),
        ("ChipSharp.Hardware.Spi", "SPI", "spi", 6, 4),
    ];

    /// <summary>
    /// What an ESP-IDF build may lack, by the class of ChipSharp.Hardware whose calls need it (and, for two, the methods):
    /// the capabilities each needs (those of src/ChipSharp.Abstractions/HardwareContract.cs's guards, which
    /// <see cref="SerialAnalogRules"/>, <see cref="TargetRules"/> and the other rules check), and whether an ESP-IDF build
    /// has it at all yet (<c>Built</c>: true for each since Wi-Fi wave 2's piece E3 brought ConsolePort, whose guard, the
    /// console, every build has; a kind a later feature's build lacks whatever the capabilities say would be false).
    /// </summary>
    private static readonly Kind[] Kinds =
    [
        new("ChipSharp.Hardware.Uart", null, ["uart"], true, "serial ports of its own (the console stays on UART0)"),
        new("ChipSharp.Hardware.Uart", ["Close", "DetectBaud"], ["uart", "uartControl"], true, "Uart.Close and Uart.DetectBaud"),
        // Uart's line control, which no ESP-IDF build has yet ("uartLine": false in each block): Open with a frame format
        // (Open with 7 parameters only) and the five methods, each its own problem
        new("ChipSharp.Hardware.Uart", ["Open"], ["uart", "uartLine"], true, "frame formats for Uart.Open") { Parameters = 7 },
        new("ChipSharp.Hardware.Uart", ["WaitSent"], ["uart", "uartLine"], true, "Uart.WaitSent"),
        new("ChipSharp.Hardware.Uart", ["Sending"], ["uart", "uartLine"], true, "Uart.Sending"),
        new("ChipSharp.Hardware.Uart", ["SendBreak"], ["uart", "uartLine"], true, "Uart.SendBreak"),
        new("ChipSharp.Hardware.Uart", ["BreakReceived"], ["uart", "uartLine"], true, "Uart.BreakReceived"),
        new("ChipSharp.Hardware.Uart", ["DriverEnable"], ["uart", "uartLine"], true, "Uart.DriverEnable"),
        new("ChipSharp.Hardware.I2c", null, ["i2c"], true, "I2C buses"),
        new("ChipSharp.Hardware.Spi", null, ["spi"], true, "SPI buses"),
        // PWM, the ADC with the temperature sensor, and the DAC: on in the ESP32-S3's and the ESP32's blocks since Wi-Fi
        // wave 2's piece E2a (src/ChipSharp.Runtime.EspIdf/espidf_pwm.c, espidf_adc.c, espidf_dac.c), refused here for a
        // block that turns them off
        new("ChipSharp.Hardware.Pwm", null, ["pwm"], true, "PWM outputs"),
        new(Adc, null, ["adc"], true, "analog inputs"),
        new(Adc, ["Temperature"], ["adc", "adcTemperature"], true, "temperature sensor"),
        new("ChipSharp.Hardware.Dac", null, ["dac"], true, "DAC outputs"),
        new("ChipSharp.Hardware.PulseCounter", null, ["pulseCounter"], true, "pulse counters"),
        new("ChipSharp.Hardware.Bitstream", null, ["bitstream"], true, "bit streams (Ws2812Pin's among them)"),
        new("ChipSharp.Hardware.Storage", null, ["storage"], true, "storage (ESP-IDF has the flash)"),
        new("ChipSharp.Hardware.ExternalFlash", null, ["externalFlash"], true, "external flash"),
        // the SD/MMC host: the freestanding builds of the ESP32 and the ESP32-S3 have it (espressif_sdmmc.h), no ESP-IDF build
        new("ChipSharp.Hardware.SdBus", null, ["sdBus"], false, "SD bus"),
        // ConsolePort on UART0 (and the S3's USB Serial/JTAG port): src/ChipSharp.Runtime.EspIdf/espidf_console_port.c (E3)
        new("ChipSharp.Hardware.ConsolePort", null, ["console"], true, "console port as bytes"),
        // I2S: the freestanding builds of the ESP32 and the ESP32-S3 have it (esp32_i2s.h, esp32s3_i2s.h); the ESP-IDF
        // build's comes later, so the blocks turn "i2s" off
        new("ChipSharp.Hardware.I2s", null, ["i2s"], false, "I2S buses"),
        // the chip as another's device: the freestanding builds have it (espressif_spi_peripheral.c, esp32s3_i2c_target.c),
        // no ESP-IDF build yet
        new("ChipSharp.Hardware.I2cTarget", null, ["i2cTarget"], false, "I2C device mode"),
        new("ChipSharp.Hardware.SpiPeripheral", null, ["spiPeripheral"], false, "SPI device mode"),
        new("ChipSharp.Hardware.Can", null, ["can"], true, "driver of the TWAI controller (Can)"),
        // a camera's bus is the same I2S's (esp32_camera.h), of the freestanding build alone
        new("ChipSharp.Hardware.CameraBus", null, ["camera"], false, "camera bus"),
    ];

    /// <summary>
    /// The capabilities the kinds stand for (each kind's): a guard of the hardware contract that an <c>"espIdf"</c> block
    /// turns off must be one of them, or a program would pass the check and fail ESP-IDF's link (EspIdfCheckTests).
    /// </summary>
    internal static IReadOnlySet<string> Capabilities { get; } =
        new HashSet<string>(Kinds.SelectMany(kind => kind.Capabilities), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True when a program that reaches <paramref name="feature"/> on <paramref name="target"/> is built with ESP-IDF and
    /// so has it: the target's chip file has an <c>"espIdf"</c> block, and the copy it makes for the feature has every
    /// guard of the feature's functions in the hardware contract ("wifi" for Wifi's four).
    /// </summary>
    /// <exception cref="ChipSharpException">The block lacks what the copy needs (its runtime, its heap).</exception>
    public static bool Lets(TargetDescription target, EspIdfFeature feature)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(feature);
        if (!EspIdfBuild.Available(target) || EspIdfBuild.IsOn(target))
        {
            return false;
        }

        var variant = EspIdfBuild.On(target, [feature]);
        return HardwareContract.Functions
            .Where(function => function.ExternalName?.StartsWith(feature.FunctionPrefix, StringComparison.Ordinal) == true)
            .All(function => HardwareContract.Has(variant, function.Guard));
    }

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that uses what the ESP-IDF build of
    /// <paramref name="target"/> lacks, in a program that is built with ESP-IDF. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || !EspIdfBuild.Available(target) || EspIdfBuild.IsOn(target))
        {
            return false;
        }

        var own = methods.Where(method => !LibrarySubstitutes.Defines(method)).ToList();
        if (Build(target, own) is not var (variant, features, uses))
        {
            return false;
        }

        var radio = features.Where(feature => feature.UsesWifiRadio).ToList();
        var adc2 = radio.Count > 0 && HardwareContract.Has(variant, "adc") ? Adc2Pins(target) : [];
        var kinds = new Dictionary<Kind, Unsupported>();
        var found = false;
        foreach (var method in own)
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? branches = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: var type } } callee },
                    })
                {
                    continue;
                }

                if (Lacks(target, variant, type, callee.Name, callee.ParameterTypes.Count) is { } kind)
                {
                    if (!kinds.TryGetValue(kind, out var unsupported))
                    {
                        unsupported = Unsupported.NotInEspIdfBuild(kind.Name, uses, target.Name, kind.Missing);
                        kinds[kind] = unsupported;
                    }

                    problems.Add(Problem.At(method, instructions[i], unsupported));
                    found = true;
                    continue;
                }

                if (callee.Name == "Open" && Clocks.FirstOrDefault(clock => clock.Class == type
                        && callee.ParameterTypes.Count == clock.Parameters) is { Class: not null } bus
                    && Range(target.Settings[EspIdfBuild.Key]?[bus.Setting]) is [var lowest, var highest])
                {
                    branches ??= SerialAnalogRules.BranchTargets(instructions);
                    if (SerialAnalogRules.ConstantArgument(method, instructions, i, bus.Frequency, branches) is { } hertz
                        && (hertz < lowest || hertz > highest)
                        && Range(target.Settings[bus.Setting]) is [var least, var most] && hertz >= least && hertz <= most)
                    {
                        problems.Add(Problem.At(method, instructions[i],
                            Unsupported.BusClockInEspIdfBuild(bus.Name, uses, target.Name, hertz, lowest, highest)));
                        found = true;
                    }
                }

                if (adc2.Count > 0 && type == Adc && callee is { Name: "Input" or "Read", ParameterTypes.Count: 1 })
                {
                    branches ??= SerialAnalogRules.BranchTargets(instructions);
                    if (SerialAnalogRules.ConstantArgument(method, instructions, i, 0, branches) is { } pin && adc2.Contains(pin))
                    {
                        problems.Add(Problem.At(method, instructions[i], Unsupported.Adc2WithWifi(target.Name, Names(radio), pin,
                            [.. AdcPins(target).Where(adc => !adc2.Contains(adc))])));
                        found = true;
                    }
                }
            }
        }

        return found;
    }

    /// <summary>The features' classes as a problem names them: "Wifi and Net".</summary>
    private static string Names(IEnumerable<EspIdfFeature> features) => string.Join(" and ",
        features.Select(feature => feature.HardwareClass[(feature.HardwareClass.LastIndexOf('.') + 1)..]));

    /// <summary>
    /// The ESP-IDF build <paramref name="target"/> makes of a program of <paramref name="methods"/>: the target's copy for
    /// it, the features it reaches, and their classes as messages name them ("Wifi and Ble"); null for a program that is
    /// not built with ESP-IDF, or a target that has no such build.
    /// </summary>
    internal static (TargetDescription Variant, IReadOnlyList<EspIdfFeature> Features, string Uses)? Build(
        TargetDescription target, IReadOnlyList<IlMethod> methods)
    {
        if (!EspIdfBuild.Available(target) || EspIdfBuild.IsOn(target)
            || Reached(methods.Where(method => !LibrarySubstitutes.Defines(method))) is not { Count: > 0 } features)
        {
            return null;
        }

        return (EspIdfBuild.On(target, features), features,
            string.Join(" and ", features.Select(feature => feature.HardwareClass[(feature.HardwareClass.LastIndexOf('.') + 1)..])));
    }

    /// <summary>
    /// The features whose ChipSharp.Hardware classes <paramref name="methods"/> call (Bluetooth LE's: Ble or BleSerial), in
    /// <see cref="EspIdfBuild.Features"/>' order.
    /// </summary>
    private static List<EspIdfFeature> Reached(IEnumerable<IlMethod> methods)
    {
        var called = new HashSet<string>(StringComparer.Ordinal);
        foreach (var instruction in methods.SelectMany(method => method.Body?.Instructions ?? []))
        {
            if (instruction is
                {
                    OpCode: IlOpCode.Call,
                    Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: var type } },
                })
            {
                called.Add(type);
            }
        }

        return [.. EspIdfBuild.Features.Where(feature => feature.HardwareClasses.Any(called.Contains))];
    }

    /// <summary>
    /// The kind a call of <paramref name="member"/> of <paramref name="type"/> is, when the ESP-IDF build
    /// (<paramref name="variant"/>) lacks it and the target as loaded has it (where the target lacks it too, its own rule
    /// says so); null otherwise. A class's own kind comes before its methods'.
    /// </summary>
    private static Kind? Lacks(TargetDescription target, TargetDescription variant, string type, string member,
        int parameters) =>
        Kinds.Where(kind => kind.Class == type && (kind.Members is null || kind.Members.Contains(member))
                && (kind.Parameters is null || kind.Parameters == parameters))
            .OrderBy(kind => kind.Members is null ? 0 : 1)
            .FirstOrDefault(kind => kind.Capabilities.All(capability => HardwareContract.Has(target, capability))
                && (!kind.Built || kind.Capabilities.Any(capability => !HardwareContract.Has(variant, capability))));

    /// <summary>
    /// ADC2's pins, the radio's while Wi-Fi is on: the block's <c>"adc2"</c> (the ESP32-S3's GPIO 11-20); none when it
    /// gives none.
    /// </summary>
    /// <exception cref="ChipSharpException">It is not a list of pin numbers.</exception>
    private static IReadOnlyList<int> Adc2Pins(TargetDescription target) =>
        target.Settings[EspIdfBuild.Key]?["adc2"] switch
        {
            null => [],
            JsonArray list when list.All(item => item is JsonValue value && value.TryGetValue(out int _)) =>
                [.. list.Select(item => item!.GetValue<int>())],
            _ => throw new ChipSharpException($"Target '{target.Name}': '{EspIdfBuild.Key}.adc2' must be a list of pin " +
                "numbers, ADC2's, e.g. [11, 12, 13]."),
        };

    /// <summary>
    /// A bus setting's <c>"frequency": [lowest, highest]</c>, in hertz (the target's <c>"i2c"</c>, or the block's, which
    /// narrows it); none when it gives none.
    /// </summary>
    /// <exception cref="ChipSharpException">It is not two whole numbers.</exception>
    private static IReadOnlyList<int> Range(JsonNode? setting) =>
        setting?["frequency"] switch
        {
            null => [],
            JsonArray list when list.Count == 2 && list.All(item => item is JsonValue value && value.TryGetValue(out int _)) =>
                [.. list.Select(item => item!.GetValue<int>())],
            _ => throw new ChipSharpException("A bus's \"frequency\" must be two whole numbers, the lowest and highest " +
                "clock in hertz, e.g. [2442, 1000000]."),
        };

    /// <summary>The pins the target's <c>"pinFunctions.adc"</c> gives, in order; none when it gives none.</summary>
    private static IReadOnlyList<int> AdcPins(TargetDescription target) =>
        target.Settings["pinFunctions"]?["adc"] is JsonArray list && list.All(item => item is JsonValue value && value.TryGetValue(out int _))
            ? [.. list.Select(item => item!.GetValue<int>())]
            : [];

    /// <summary>
    /// What an ESP-IDF build may lack: the calls of <paramref name="Class"/> (of its <paramref name="Members"/> only,
    /// when given) need <paramref name="Capabilities"/>; <paramref name="Built"/> is false when no ESP-IDF build has it
    /// yet whatever they say; <paramref name="Missing"/> says what it is in the problem's words.
    /// </summary>
    private sealed record Kind(string Class, string[]? Members, string[] Capabilities, bool Built, string Missing)
    {
        /// <summary>The members' number of parameters, when only those overloads are the kind's (Uart.Open's with a format).</summary>
        public int? Parameters { get; init; }

        /// <summary>What the problem names: the class, or its methods.</summary>
        public string Name => Members is null ? Class : $"{Class}.{string.Join(" and ", Members)}";
    }
}
