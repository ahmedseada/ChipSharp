using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The warnings of a program for its target: the places where it gives a ChipSharp.Hardware call, as a constant, a pin
/// the target allows with a caveat, its file's <c>"pinWarnings"</c> (an ESP32's strapping pins, the ESP32-CAM's microSD
/// slot's lines, a SuperMini's BOOT button): "GPIO 2 has a caveat on the target 'esp32-devkitc'", then what the file
/// says of it. A warning is no problem: the program compiles. They are notes of their own (see <see cref="Note"/>), one
/// group a pin, which <c>chipsharp check</c> and <c>build</c> print as "warning: ..." unless told
/// <c>--quiet-warnings</c>; a board file that inherits the target's takes one back with null.
/// </summary>
/// <remarks>
/// The pins are the constant arguments the target's rules check too (<see cref="SerialAnalogRules"/>,
/// <see cref="HardwareBuses"/>): the pin of Pin's, Adc's, Pwm's, Dac's, PulseCounter's and Bitstream's methods (Gate's
/// output too), and the pins of Uart.Open, I2c.Open and Spi.Open. The program's own methods are looked at, not the
/// library substitutes.
/// </remarks>
internal static class PinWarnings
{
    private const string Hardware = "ChipSharp.Hardware.";

    /// <summary>The warnings of <paramref name="methods"/> for <paramref name="target"/>, method by method; none without one.</summary>
    public static IReadOnlyList<Note> Find(TargetDescription? target, IReadOnlyList<IlMethod> methods)
    {
        if (target?.Settings["pinWarnings"] is null)
        {
            return [];
        }

        var warnings = new List<Note>();
        var differences = new Dictionary<int, Difference?>();
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? targets = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method: var callee } }
                    || callee.DeclaringType is not IlNamedType { FullName: var type }
                    || !type.StartsWith(Hardware, StringComparison.Ordinal)
                    || PinArguments(type[Hardware.Length..], callee) is not { Length: > 0 } arguments)
                {
                    continue;
                }

                targets ??= SerialAnalogRules.BranchTargets(instructions);
                foreach (var argument in arguments)
                {
                    if (SerialAnalogRules.ConstantArgument(method, instructions, i, argument, targets) is { } pin
                        && Warning(target, pin, differences) is { } difference)
                    {
                        warnings.Add(new Note(method, instructions[i], difference));
                    }
                }
            }
        }

        return warnings;
    }

    /// <summary>The warning of <paramref name="pin"/> on the target, made once a pin; null when its file has none.</summary>
    private static Difference? Warning(TargetDescription target, int pin, Dictionary<int, Difference?> made)
    {
        if (!made.TryGetValue(pin, out var difference))
        {
            var name = PinNames.Of(target, pin);
            difference = made[pin] = PinNames.Warning(target, pin) is { } caveat
                ? new Difference(name, $"{name} has a caveat on the target '{target.Name}'", $"{name} is {caveat}.")
                : null;
        }

        return difference;
    }

    /// <summary>
    /// The arguments of a call of ChipSharp.Hardware's <paramref name="type"/> that are pins: the first of the pins'
    /// classes (and Gate's output, the second), the pins of Uart's, I2c's and Spi's Open; none for the others.
    /// </summary>
    private static int[] PinArguments(string type, IlMethodReference callee) =>
        (type, callee.Name, callee.ParameterTypes.Count) switch
        {
            ("PulseCounter", "Gate", 4) => [0, 1],
            ("Pin" or "Adc" or "Pwm" or "Dac" or "PulseCounter" or "Bitstream", _, >= 1) => [0],
            ("Uart" or "I2c", "Open", 4) => [1, 2],
            ("Spi", "Open", 6) => [1, 2, 3],
            _ => [],
        };
}
