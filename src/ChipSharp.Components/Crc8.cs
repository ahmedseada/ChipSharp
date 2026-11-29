namespace ChipSharp.Components;

/// <summary>
/// The 8-bit CRC that sensors put after the bytes they send, so that a program can tell a byte the bus changed from
/// the one the sensor meant: the SHT3x's (<see cref="Sht31"/>) and the AHT20's (<see cref="Aht20"/>).
/// <code>
/// Span&lt;byte&gt; word = stackalloc byte[2];
/// word[0] = 0xBE;
/// word[1] = 0xEF;
/// var crc = Crc8.Sensirion(word);                 // 0x92
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Sensirion"/> is the CRC Sensirion's SHT3x-DIS datasheet (v6, section 4.12, table 20) gives: the
/// polynomial 0x31 (x^8 + x^5 + x^4 + 1), the start value 0xFF, the bits most significant first (no reflection) and no
/// final XOR; its check value, of the bytes 0xBE 0xEF, is 0x92. The AHT20 (Aosong's datasheet, section 7.4) sends the
/// same CRC after its six bytes of status and measurement. The CRC of the bytes and their CRC together is 0, the usual
/// way to check them.
/// </para>
/// <para>
/// Plain C# over a span, four bits at a time with a table of 16 bytes, constant data in flash (a table of 256 would
/// take an eighth of an Uno's RAM, where the compiler puts a table of its own making for a loop of single bits):
/// nothing allocates, and it runs on .NET as on a chip.
/// </para>
/// </remarks>
public static class Crc8
{
    /// <summary>
    /// The CRC of <paramref name="data"/> as the SHT3x and the AHT20 compute it (polynomial 0x31, start 0xFF, no
    /// reflection, no final XOR): 0x92 for 0xBE 0xEF; 0xFF for no bytes.
    /// </summary>
    public static byte Sensirion(ReadOnlySpan<byte> data)
    {
        var crc = 0xFF;
        for (var i = 0; i < data.Length; i++)
        {
            // a byte is two steps of four bits: the upper four choose what the polynomial does to the eight
            crc ^= data[i];
            crc = ((crc << 4) & 0xFF) ^ Nibbles[crc >> 4];
            crc = ((crc << 4) & 0xFF) ^ Nibbles[crc >> 4];
        }

        return (byte)crc;
    }

    /// <summary>What four steps of the polynomial 0x31 make of each of 0x00 to 0xF0: constant data, in flash.</summary>
    private static ReadOnlySpan<byte> Nibbles =>
        [0x00, 0x31, 0x62, 0x53, 0xC4, 0xF5, 0xA6, 0x97, 0xB9, 0x88, 0xDB, 0xEA, 0x7D, 0x4C, 0x1F, 0x2E];
}
