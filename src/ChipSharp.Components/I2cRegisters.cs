using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The register transfers most I2C sensors take, over <see cref="I2c"/>: a register's number, then its value (bytes),
/// or a 16-bit word most significant byte first (the INA219's, the ADS1115's). A program links only the ones its parts
/// call.
/// </summary>
internal static class I2cRegisters
{
    /// <summary>
    /// Reads as many bytes as <paramref name="values"/> holds from <paramref name="register"/> on: the register's number,
    /// then a repeated start and the read. False when the device does not answer.
    /// </summary>
    public static bool Read(int bus, int address, int register, Span<byte> values)
    {
        Span<byte> pointer = stackalloc byte[1];
        pointer[0] = (byte)register;
        return I2c.WriteRead(bus, address, pointer, values);
    }

    /// <summary>Writes <paramref name="value"/> (a byte) to <paramref name="register"/>. False when the device does not take it.</summary>
    public static bool Write(int bus, int address, int register, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)register;
        bytes[1] = (byte)value;
        return I2c.Write(bus, address, bytes);
    }

    /// <summary>
    /// The 16-bit <paramref name="value"/> of <paramref name="register"/> (0 to 65535), sent most significant byte first:
    /// the register's number, a repeated start and two bytes. False, and 0, when the device does not answer.
    /// </summary>
    public static bool ReadWord(int bus, int address, int register, out int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        var answered = Read(bus, address, register, bytes);
        value = answered ? bytes[0] << 8 | bytes[1] : 0;
        return answered;
    }

    /// <summary>
    /// Writes the 16-bit <paramref name="value"/> to <paramref name="register"/>, most significant byte first, in one
    /// transfer of three bytes. False when the device does not take it.
    /// </summary>
    public static bool WriteWord(int bus, int address, int register, int value)
    {
        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = (byte)register;
        bytes[1] = (byte)(value >> 8);
        bytes[2] = (byte)value;
        return I2c.Write(bus, address, bytes);
    }
}
