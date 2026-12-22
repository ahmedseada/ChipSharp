using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The warnings of a program for its target: the places where it gives a ChipSharp.Hardware call, as a constant, a pin
/// the target allows with a caveat, its file's <c>"pinWarnings"</c> (an ESP32's strapping pins, the ESP32-CAM's microSD
/// slot's lines, a SuperMini's BOOT button): "GPIO 2 has a caveat on the target 'esp32-devkitc'", then what the file
/// says of it. A warning is no problem: the program compiles. They are notes of their own (see <see cref="Note"/>), one
/// group a pin, which <c>chipsharp check</c> and <c>build</c> print as "warning: ..." unless told
/// <c>--quiet-warnings</c>; a board file that inherits the target's takes one back with null. A pin used as the board
/// means it, a use its entry's <c>"except"</c> names (the LED's pin as an output, the BOOT button's as an input, the
/// board's SDA label's for I2C), gets no warning: only its other uses do (see <see cref="PinNames.WarningUses"/>).
/// </summary>
/// <remarks>
/// The pins are the constant arguments the target's rules check too (<see cref="SerialAnalogRules"/>,
/// <see cref="HardwareBuses"/>): the pin of Pin's, Adc's, Pwm's, Dac's, PulseCounter's and Bitstream's methods (Gate's
/// output too), the pins of Uart.Open, I2c.Open, Spi.Open, I2cTarget.Open and SpiPeripheral.Open, Uart.DriverEnable's pin, and the pin of
/// ChipSharp.Components' Ws2812Pin, a bit stream's (<see cref="PartPins"/>). The program's own methods are looked at, not
/// the library substitutes. The pins of SdBus.Open and of <c>new SdCardSdio(...)</c> have warnings of their own, the
/// target's <c>"sdBus.pinWarnings"</c>, where its file gives them (the ESP32 boards').
/// </remarks>
internal static class PinWarnings
{
    private const string Hardware = "ChipSharp.Hardware.";

    /// <summary>The warnings of <paramref name="methods"/> for <paramref name="target"/>, method by method; none without one.</summary>
    public static IReadOnlyList<Note> Find(TargetDescription? target, IReadOnlyList<IlMethod> methods)
    {
        if (target is null || target.Settings["pinWarnings"] is null && target.Settings["sdBus"] is null)
        {
            return [];
        }

        var warnings = new List<Note>();
        var differences = new Dictionary<int, (Difference, IReadOnlyList<string>)?>();
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? targets = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (SdBusRules.TakesPins(instructions[i]))
                {
                    // the SD bus's lines have warnings of their own: what matters to a card on them (PinNames.SdBusWarning)
                    targets ??= SerialAnalogRules.BranchTargets(instructions);
                    for (var line = 0; line < SdBusRules.LineCount; line++)
                    {
                        if (SerialAnalogRules.ConstantArgument(method, instructions, i, line, targets) is { } wired
                            && PinNames.SdBusWarning(target, wired) is { } text)
                        {
                            warnings.Add(new Note(method, instructions[i], Caveat(target, wired, text)));
                        }
                    }

                    continue;
                }

                (int Argument, string Use)[] arguments;
                if (PartPins.Of(instructions[i]) is (_, var partArgument, var partUse))
                {
                    arguments = [(partArgument, partUse)]; // a part's constructor that takes a pin (Ws2812Pin's)
                }
                else if (instructions[i] is not { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method: var callee } }
                    || callee.DeclaringType is not IlNamedType { FullName: var type }
                    || !type.StartsWith(Hardware, StringComparison.Ordinal)
                    || (arguments = PinArguments(type[Hardware.Length..], callee)).Length == 0)
                {
                    continue;
                }

                targets ??= SerialAnalogRules.BranchTargets(instructions);
                foreach (var (argument, use) in arguments)
                {
                    if (SerialAnalogRules.ConstantArgument(method, instructions, i, argument, targets) is { } pin
                        && Warning(target, pin, differences) is { } warning
                        && !(warning.Except.Contains(use)
                            || use == Read && (warning.Except.Contains("input") || warning.Except.Contains("output"))))
                    {
                        warnings.Add(new Note(method, instructions[i], warning.Difference));
                    }
                }
            }
        }

        return warnings;
    }

    /// <summary>
    /// The warning of <paramref name="pin"/> on the target and the uses it leaves out, made once a pin; null when its
    /// file has none.
    /// </summary>
    private static (Difference Difference, IReadOnlyList<string> Except)? Warning(TargetDescription target, int pin,
        Dictionary<int, (Difference, IReadOnlyList<string>)?> made)
    {
        if (!made.TryGetValue(pin, out var warning))
        {
            warning = made[pin] = PinNames.Warning(target, pin) is { } caveat ? (Caveat(target, pin, caveat.Text), caveat.Except) : null;
        }

        return warning;
    }

    /// <summary>The warning of <paramref name="pin"/> on the target: "GPIO 2 has a caveat ...", then "GPIO 2 is" and <paramref name="text"/>.</summary>
    private static Difference Caveat(TargetDescription target, int pin, string text)
    {
        var name = PinNames.Of(target, pin);
        return new Difference(name, $"{name} has a caveat on the target '{target.Name}'", $"{name} is {text}.");
    }

    /// <summary>Pin.Read's use: an input's or an output's, which a warning leaves out when it leaves out either.</summary>
    private const string Read = "read";

    /// <summary>
    /// The arguments of a call of ChipSharp.Hardware's <paramref name="type"/> that are pins, each with its use (see
    /// <see cref="PinNames.WarningUses"/>): the first of the pins' classes (and Gate's output, the second), the pins of
    /// Uart's (with a frame format too), I2c's and Spi's Open, and Uart.DriverEnable's pin, an output; none for the others.
    /// </summary>
    private static (int Argument, string Use)[] PinArguments(string type, IlMethodReference callee) =>
        (type, callee.Name, callee.ParameterTypes.Count) switch
        {
            ("Pin", "Output" or "Write" or "Toggle" or "Low" or "Release", >= 1) => [(0, "output")],
            ("Pin", "Read", 1) => [(0, Read)],
            ("Pin", _, >= 1) => [(0, "input")],
            ("PulseCounter", "Gate", 4) => [(0, "pulseCounter"), (1, "output")],
            ("PulseCounter", _, >= 1) => [(0, "pulseCounter")],
            ("Adc", _, >= 1) => [(0, "adc")],
            ("Pwm", _, >= 1) => [(0, "pwm")],
            ("Dac", _, >= 1) => [(0, "dac")],
            ("Bitstream", _, >= 1) => [(0, "bitstream")],
            ("Uart", "Open", 4 or 7) => [(1, "uart"), (2, "uart")],
            ("Uart", "DriverEnable", 2) => [(1, "output")],
            ("I2c", "Open", 4) => [(1, "i2c"), (2, "i2c")],
            ("Spi", "Open", 6) => [(1, "spi"), (2, "spi"), (3, "spi")],
            ("I2s", "Open", 8) => [(1, "i2s"), (2, "i2s"), (3, "i2s"), (4, "i2s")],
            ("I2cTarget", "Open", 6) => [(1, "i2c"), (2, "i2c")],
            ("SpiPeripheral", "Open", 8) => [(1, "spi"), (2, "spi"), (3, "spi"), (4, "spi")],
            _ => [],
        };
}
