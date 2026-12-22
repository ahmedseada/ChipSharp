namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.I2c"/>: each span handed to the chip's runtime
/// (<see cref="ChipRuntime"/>) as a reference to its first byte and its length; <see cref="WriteRead"/> as a write
/// without a stop and a read after a repeated start; <see cref="Scan"/> as a <see cref="Probe"/> of each address.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.I2c))]
internal static class I2c
{
    /// <summary>The first and last addresses a scan tries: 0x00 to 0x07 and 0x78 to 0x7F are reserved.</summary>
    private const int FirstAddress = 0x08;
    private const int LastAddress = 0x77;

    public static void Open(int bus, int sda, int scl, int frequency) => ChipRuntime.I2cOpen(bus, sda, scl, frequency);

    public static bool Write(int bus, int address, ReadOnlySpan<byte> data) => Send(bus, address, data, true);

    public static bool Read(int bus, int address, Span<byte> data)
    {
        if (data.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.I2cRead(bus, address, ref none, 0);
        }

        return ChipRuntime.I2cRead(bus, address, ref data[0], data.Length);
    }

    public static bool WriteRead(int bus, int address, ReadOnlySpan<byte> write, Span<byte> read)
    {
        if (write.IsEmpty)
        {
            return Read(bus, address, read);
        }

        if (read.IsEmpty)
        {
            return Write(bus, address, write);
        }

        return Send(bus, address, write, false) && ChipRuntime.I2cRead(bus, address, ref read[0], read.Length);
    }

    public static bool Probe(int bus, int address)
    {
        byte answer = 0;
        return ChipRuntime.I2cRead(bus, address, ref answer, 1);
    }

    public static int Scan(int bus, Span<byte> addresses)
    {
        var found = 0;
        for (var address = FirstAddress; address <= LastAddress && found < addresses.Length; address++)
        {
            if (Probe(bus, address))
            {
                addresses[found] = (byte)address;
                found++;
            }
        }

        return found;
    }

    public static int ReadByte(int bus, int address)
    {
        byte value = 0;
        return ChipRuntime.I2cRead(bus, address, ref value, 1) ? value : -1;
    }

    public static int ReadByte(int bus, int address, int register)
    {
        byte value = 0;
        return Register(bus, address, register) && ChipRuntime.I2cRead(bus, address, ref value, 1) ? value : -1;
    }

    public static bool WriteByte(int bus, int address, byte value) => ChipRuntime.I2cWrite(bus, address, in value, 1, true);

    public static bool WriteByte(int bus, int address, int register, byte value)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)register;
        bytes[1] = value;
        return ChipRuntime.I2cWrite(bus, address, in bytes[0], 2, true);
    }

    public static bool ReadRegisters(int bus, int address, int register, Span<byte> data)
    {
        if (data.IsEmpty)
        {
            return false;
        }

        return Register(bus, address, register) && ChipRuntime.I2cRead(bus, address, ref data[0], data.Length);
    }

    public static int ReadUInt16BigEndian(int bus, int address, int register)
    {
        Span<byte> bytes = stackalloc byte[2];
        return ReadRegisters(bus, address, register, bytes) ? bytes[0] << 8 | bytes[1] : -1;
    }

    public static int ReadUInt16LittleEndian(int bus, int address, int register)
    {
        Span<byte> bytes = stackalloc byte[2];
        return ReadRegisters(bus, address, register, bytes) ? bytes[1] << 8 | bytes[0] : -1;
    }

    public static bool TryReadInt16BigEndian(int bus, int address, int register, out short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        var answered = ReadRegisters(bus, address, register, bytes);
        value = answered ? (short)(bytes[0] << 8 | bytes[1]) : (short)0;
        return answered;
    }

    public static bool TryReadInt16LittleEndian(int bus, int address, int register, out short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        var answered = ReadRegisters(bus, address, register, bytes);
        value = answered ? (short)(bytes[1] << 8 | bytes[0]) : (short)0;
        return answered;
    }

    public static bool WriteUInt16BigEndian(int bus, int address, int register, int value)
    {
        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = (byte)register;
        bytes[1] = (byte)(value >> 8);
        bytes[2] = (byte)value;
        return ChipRuntime.I2cWrite(bus, address, in bytes[0], 3, true);
    }

    public static bool WriteUInt16LittleEndian(int bus, int address, int register, int value)
    {
        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = (byte)register;
        bytes[1] = (byte)value;
        bytes[2] = (byte)(value >> 8);
        return ChipRuntime.I2cWrite(bus, address, in bytes[0], 3, true);
    }

    public static bool TryReadUInt32BigEndian(int bus, int address, int register, out uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        var answered = ReadRegisters(bus, address, register, bytes);
        value = answered ? (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3] : 0u;
        return answered;
    }

    public static bool TryReadUInt32LittleEndian(int bus, int address, int register, out uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        var answered = ReadRegisters(bus, address, register, bytes);
        value = answered ? (uint)bytes[3] << 24 | (uint)bytes[2] << 16 | (uint)bytes[1] << 8 | bytes[0] : 0u;
        return answered;
    }

    public static bool WriteUInt32BigEndian(int bus, int address, int register, uint value)
    {
        Span<byte> bytes = stackalloc byte[5];
        bytes[0] = (byte)register;
        bytes[1] = (byte)(value >> 24);
        bytes[2] = (byte)(value >> 16);
        bytes[3] = (byte)(value >> 8);
        bytes[4] = (byte)value;
        return ChipRuntime.I2cWrite(bus, address, in bytes[0], 5, true);
    }

    public static bool WriteUInt32LittleEndian(int bus, int address, int register, uint value)
    {
        Span<byte> bytes = stackalloc byte[5];
        bytes[0] = (byte)register;
        bytes[1] = (byte)value;
        bytes[2] = (byte)(value >> 8);
        bytes[3] = (byte)(value >> 16);
        bytes[4] = (byte)(value >> 24);
        return ChipRuntime.I2cWrite(bus, address, in bytes[0], 5, true);
    }

    /// <summary>
    /// The register's number (its low 8 bits) sent to the device without a stop, so that the read after it starts with a
    /// repeated start: true when the device answered and took it.
    /// </summary>
    private static bool Register(int bus, int address, int register)
    {
        var number = (byte)register;
        return ChipRuntime.I2cWrite(bus, address, in number, 1, false);
    }

    private static bool Send(int bus, int address, ReadOnlySpan<byte> data, bool stop)
    {
        if (data.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.I2cWrite(bus, address, in none, 0, stop);
        }

        return ChipRuntime.I2cWrite(bus, address, in data[0], data.Length, stop);
    }
}
