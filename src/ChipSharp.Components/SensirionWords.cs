using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The transfers of Sensirion's sensors with 16-bit commands (<see cref="Scd4x"/>, <see cref="Sgp30"/>), over
/// <see cref="I2c"/>: a command of two bytes, the most significant first, and after it 16-bit words, each followed by its
/// CRC (<see cref="Crc8.Sensirion"/>), both ways. A program links only the ones its parts call.
/// </summary>
internal static class SensirionWords
{
    /// <summary>Sends <paramref name="command"/> alone. False when the sensor does not take it.</summary>
    public static bool Command(int bus, int address, int command)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)(command >> 8);
        bytes[1] = (byte)command;
        return I2c.Write(bus, address, bytes);
    }

    /// <summary>
    /// Sends <paramref name="command"/> and the 16-bit <paramref name="word"/> with its CRC, in one transfer. False
    /// when the sensor does not take it.
    /// </summary>
    public static bool Command(int bus, int address, int command, int word)
    {
        Span<byte> bytes = stackalloc byte[5];
        bytes[0] = (byte)(command >> 8);
        bytes[1] = (byte)command;
        bytes[2] = (byte)(word >> 8);
        bytes[3] = (byte)word;
        bytes[4] = Crc8.Sensirion(bytes[2..4]);
        return I2c.Write(bus, address, bytes);
    }

    /// <summary>
    /// Reads as many words as <paramref name="words"/> holds (3 at most) from the sensor. True when it answered and every
    /// word's CRC is right; false otherwise, and then <paramref name="words"/> is not to be used.
    /// </summary>
    public static bool Read(int bus, int address, Span<ushort> words)
    {
        Span<byte> bytes = stackalloc byte[9];
        bytes = bytes[..(words.Length * 3)];
        if (!I2c.Read(bus, address, bytes))
        {
            return false;
        }

        for (var i = 0; i < words.Length; i++)
        {
            // a word and its CRC together have the CRC 0
            if (Crc8.Sensirion(bytes.Slice(i * 3, 3)) != 0)
            {
                return false;
            }

            words[i] = (ushort)(bytes[i * 3] << 8 | bytes[i * 3 + 1]);
        }

        return true;
    }
}
