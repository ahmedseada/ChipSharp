using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Bitstream on a target: a program that calls it needs a target whose file says
/// <c>"bitstream": true</c> among its capabilities, a chip that can time a pin bit by bit (today the RP2040's and the
/// RP2350's PIO, the RMT of the ESP32, S3, C3, C5 and C6, and on the ATmega328P, the ATmega32U4 and the ATtiny85 a loop
/// counted in the clock's cycles); and where the chip's file gives the clocks its bit streams are made for
/// (<c>"bitstream": { "clockHz": [lowest, highest] }</c>: an AVR's loop, which a clock below 8 MHz has no room for), a
/// target whose "clockHz" is one of them. On any other a call is a problem, which says so. The whole-program pass applies
/// it when it checks a program for a target; checked without one, a program may use Bitstream.
/// </summary>
internal static class BitstreamRules
{
    private const string Bitstream = "ChipSharp.Hardware.Bitstream";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Bitstream, on a target
    /// without the capability "bitstream" or whose clock its bit streams are not made for. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        var unsupported = !target.HasCapability("bitstream") ? Unsupported.NoBitstream(target.Name)
            : ClockOutside(target) is var (clock, lowest, highest) ? Unsupported.BitstreamClock(target.Name, clock, lowest, highest)
            : null;
        if (unsupported is null)
        {
            return false;
        }

        var found = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            foreach (var instruction in method.Body?.Instructions ?? [])
            {
                if (instruction is
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: Bitstream } },
                    })
                {
                    problems.Add(Problem.At(method, instruction, unsupported));
                    found = true;
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The target's "clockHz" and the chip's "bitstream.clockHz", lowest and highest, when the clock is outside them; null
    /// when it is inside, or the target gives no clock or its chip no clocks for its bit streams.
    /// </summary>
    private static (long Clock, long Lowest, long Highest)? ClockOutside(TargetDescription target)
    {
        if (target.Settings["bitstream"]?["clockHz"] is not JsonArray { Count: 2 } range
            || range[0] is not JsonValue first || !first.TryGetValue(out long lowest)
            || range[1] is not JsonValue second || !second.TryGetValue(out long highest)
            || !long.TryParse(target.Setting("clockHz"), NumberStyles.None, CultureInfo.InvariantCulture, out var clock))
        {
            return null;
        }

        return clock < lowest || clock > highest ? (clock, lowest, highest) : null;
    }
}
