namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Bits"/>: the same arithmetic, which ChipSharp compiles where a
/// program calls it (and inlines where it can), so a named bit costs what the mask and shift written by hand cost.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Bits))]
internal static class Bits
{
    public static bool IsSet(int value, int bit) => ((value >> bit) & 1) != 0;

    public static int With(int value, int bit, bool on) => on ? value | (1 << bit) : value & ~(1 << bit);

    public static int Mask(int width) => width <= 0 ? 0 : width >= 32 ? -1 : (1 << width) - 1;

    public static int Field(int value, int shift, int width) => (value >> shift) & Mask(width);

    public static int WithField(int value, int shift, int width, int field)
    {
        var mask = Mask(width) << shift;
        return (value & ~mask) | ((field << shift) & mask);
    }

    public static byte LowByte(int value) => (byte)value;

    public static byte HighByte(int value) => (byte)(value >> 8);

    public static byte ByteAt(int value, int index) => (byte)(value >> (index * 8));

    public static byte ByteAt(uint value, int index) => (byte)(value >> (index * 8));

    public static int Word(byte high, byte low) => high << 8 | low;
}
