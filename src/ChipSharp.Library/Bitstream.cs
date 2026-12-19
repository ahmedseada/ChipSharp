namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Bitstream"/>: the runtime's functions (on the RP2040,
/// rp2040_bitstream.c, on PIO; on the AVRs, avr_bitstream.c), the bytes handed over as their first byte and their length
/// (no bytes as a reference to a local and 0).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Bitstream))]
internal static class Bitstream
{
    public static void Open(int pin, int zeroHigh, int oneHigh, int period, int reset) =>
        ChipRuntime.BitstreamOpen(pin, zeroHigh, oneHigh, period, reset);

    public static void Write(int pin, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.BitstreamWrite(pin, in none, 0);
        }
        else
        {
            ChipRuntime.BitstreamWrite(pin, in data[0], data.Length);
        }
    }
}
