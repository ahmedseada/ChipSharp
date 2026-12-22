namespace ChipSharp.Components;

/// <summary>
/// The 16-bit CRC at the end of a Modbus RTU frame, the low byte sent first.
/// <code>
/// var crc = Crc16.Modbus(2, 7);                    // 4673, sent as 65 and 18: the specification's own example
/// </code>
/// </summary>
/// <remarks>
/// "MODBUS over Serial Line Specification and Implementation Guide" V1.02 (Modbus-IDA, 2006-12-20,
/// https://www.modbus.org), 6.2.2: a register that starts as 0xFFFF; each byte is XORed into its low half and shifted
/// out in eight steps, least significant bit first, the polynomial 0xA001 (1 + x^2 + x^15 + x^16) XORed in after each 1.
/// Its worked example, the bytes 02 07, gives 0x1241. The eight steps of a byte come out as two shifts and the byte's
/// parity (each bit of the byte lands on two bits, 6 and 7 places up, and an odd byte flips the polynomial's ends), so
/// there is no table and no loop over the bits: nothing allocates, and it runs on .NET as on a chip.
/// </remarks>
public static class Crc16
{
    /// <summary>The value the CRC starts with, and the CRC of no bytes: 65535.</summary>
    public const ushort ModbusStart = 0xFFFF;

    /// <summary>
    /// The CRC of <paramref name="data"/> as Modbus RTU has it: 0x1241 for 02 07 (the specification's example), 0x4B37 for
    /// the nine characters "123456789" (CRC-16/MODBUS in the CRC RevEng catalogue, https://reveng.sourceforge.io); 0 for
    /// a frame followed by its own CRC, the low byte first.
    /// </summary>
    public static ushort Modbus(params ReadOnlySpan<byte> data)
    {
        var crc = ModbusStart;
        for (var i = 0; i < data.Length; i++)
        {
            crc = Modbus(crc, data[i]);
        }

        return crc;
    }

    /// <summary>
    /// The CRC of what <paramref name="crc"/> is of and then <paramref name="value"/>: for a frame that is never in one
    /// buffer, from <see cref="ModbusStart"/> on.
    /// </summary>
    public static ushort Modbus(ushort crc, byte value)
    {
        var bits = (crc ^ value) & 0xFF;
        var parity = bits ^ bits >> 4;
        parity ^= parity >> 2;
        parity ^= parity >> 1;
        return (ushort)(crc >> 8 ^ bits << 6 ^ bits << 7 ^ ((parity & 1) != 0 ? 0xC001 : 0));
    }
}
