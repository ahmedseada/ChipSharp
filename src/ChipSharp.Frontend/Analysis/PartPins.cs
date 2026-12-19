using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The parts of ChipSharp.Components whose constructor takes a pin that the part later gives to a ChipSharp.Hardware
/// class: <c>new Ws2812Pin(8, colours)</c>, whose <c>Show</c> calls <c>Bitstream.Open(_pin, ...)</c>. The part keeps the
/// pin in a field, where it is no constant any more, so the target's rules for that class (<see cref="SerialAnalogRules"/>:
/// its <c>"pinFunctions"</c>; <see cref="PinWarnings"/>: its <c>"pinWarnings"</c>) look at the constructor's argument
/// instead, at the program's own call: a WS2812 chain on the C6 SuperMini's USB pin (GPIO 12) or on an ESP32's input-only
/// GPIO 34 is refused before the program runs, as <c>Bitstream.Open(12, ...)</c> is.
/// </summary>
internal static class PartPins
{
    private const string Ws2812Pin = "ChipSharp.Components.Ws2812Pin";

    /// <summary>
    /// For a call of a part's constructor that takes a pin (<c>call</c> on a local, or <c>newobj</c>): the
    /// ChipSharp.Hardware class the pin goes to (its full name), the argument that is the pin, and its use as
    /// <see cref="PinNames.WarningUses"/> names it. Null for any other instruction.
    /// </summary>
    public static (string Hardware, int Argument, string Use)? Of(IlInstruction instruction) =>
        instruction is
        {
            OpCode: IlOpCode.Call or IlOpCode.Newobj,
            Operand: IlMethodOperand
            {
                Method: { Name: ".ctor", DeclaringType: IlNamedType { FullName: Ws2812Pin }, ParameterTypes: [var pin, ..] },
            },
        }
        && pin == IlType.Int32
            ? ("ChipSharp.Hardware.Bitstream", 0, "bitstream")
            : null;
}
