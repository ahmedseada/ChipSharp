namespace ChipSharp.Hardware;

/// <summary>
/// The bits and bytes of a number, by name: what a register or a packet holds, with no mask or shift written by hand
/// and no hex. Each is plain arithmetic on its arguments: nothing allocates, nothing waits, any chip and any interrupt
/// handler may call them.
/// <code>
/// var status = I2c.ReadByte(0, address, register: 0);
/// if (Bits.IsSet(status, 7)) Console.WriteLine("busy");             // bit 7, the top one
/// var mode = Bits.Field(status, shift: 4, width: 3);                 // bits 4 to 6, as a number 0 to 7
/// var control = Bits.With(0, 2, true);                               // 4: bit 2 set
/// Span&lt;byte&gt; packet = stackalloc byte[2];
/// packet[0] = Bits.HighByte(1500);                                   // 5: bits 8 to 15
/// packet[1] = Bits.LowByte(1500);                                    // 220
/// var again = Bits.Word(packet[0], packet[1]);                       // 1500
/// </code>
/// </summary>
/// <remarks>
/// A bit is numbered from 0, the least significant (worth 1), to 31; a byte from 0, the least significant, to 3. A bit or
/// byte number outside that gives what C#'s shifts give (they take the count's low 5 bits). Spans of bytes in a byte
/// order have .NET's <c>System.Buffers.Binary.BinaryPrimitives</c>, which ChipSharp compiles too. These run on .NET as
/// well.
/// </remarks>
public static class Bits
{
    /// <summary>True when bit <paramref name="bit"/> (0 to 31) of <paramref name="value"/> is 1.</summary>
    public static bool IsSet(int value, int bit) => ((value >> bit) & 1) != 0;

    /// <summary><paramref name="value"/> with bit <paramref name="bit"/> (0 to 31) made 1 when <paramref name="on"/>, else 0.</summary>
    public static int With(int value, int bit, bool on) => on ? value | (1 << bit) : value & ~(1 << bit);

    /// <summary>
    /// The number whose lowest <paramref name="width"/> bits are 1 and the rest 0: 255 for 8, 7 for 3, 0 for 0 or less,
    /// -1 (every bit) for 32 or more.
    /// </summary>
    public static int Mask(int width) => width <= 0 ? 0 : width >= 32 ? -1 : (1 << width) - 1;

    /// <summary>
    /// The <paramref name="width"/> bits of <paramref name="value"/> from bit <paramref name="shift"/> up, as a number
    /// from 0: <c>Field(0b0110_0000, shift: 5, width: 2)</c> is 3.
    /// </summary>
    public static int Field(int value, int shift, int width) => (value >> shift) & Mask(width);

    /// <summary>
    /// <paramref name="value"/> with its <paramref name="width"/> bits from bit <paramref name="shift"/> up replaced by
    /// the low bits of <paramref name="field"/>, the others kept: <c>WithField(0, shift: 5, width: 2, field: 3)</c> is
    /// 96.
    /// </summary>
    public static int WithField(int value, int shift, int width, int field)
    {
        var mask = Mask(width) << shift;
        return (value & ~mask) | ((field << shift) & mask);
    }

    /// <summary>The low 8 bits of <paramref name="value"/>, 0 to 255: 220 for 1500.</summary>
    public static byte LowByte(int value) => (byte)value;

    /// <summary>Bits 8 to 15 of <paramref name="value"/>, 0 to 255: 5 for 1500.</summary>
    public static byte HighByte(int value) => (byte)(value >> 8);

    /// <summary>
    /// Byte <paramref name="index"/> of <paramref name="value"/>, 0 its least significant and 3 its most: for
    /// 192.168.1.42 as one number, byte 3 is 192.
    /// </summary>
    public static byte ByteAt(int value, int index) => (byte)(value >> (index * 8));

    /// <summary>
    /// Byte <paramref name="index"/> of <paramref name="value"/>, 0 its least significant and 3 its most: for
    /// <c>Wifi.Address.Value</c> (192.168.1.42), byte 3 is 192.
    /// </summary>
    public static byte ByteAt(uint value, int index) => (byte)(value >> (index * 8));

    /// <summary>The 16-bit number of two bytes, <paramref name="high"/> the most significant: 1500 for 5 and 220.</summary>
    public static int Word(byte high, byte low) => high << 8 | low;
}
