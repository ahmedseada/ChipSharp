namespace ChipSharp.Simulators.Devices;

/// <summary>
/// An I2C device made of 16-bit registers, the most significant byte first, behind a pointer, as the INA226, MCP9808,
/// LM75 and MAX17048 have them (tools/rp2040-sim/devices/word-registers.mjs in C#): a write's first byte chooses the
/// register, the next two (one for a register of 8 bits) write it; a read reads the chosen register, high byte first, and
/// again from its high byte after its low one (the pointer stays where it was put, as the datasheets have it). A device
/// of this kind gives its registers' values (<see cref="Value"/>) and what writing them does (<see cref="Written"/>);
/// <see cref="Widths"/> names the registers of 8 bits.
/// </summary>
public abstract class WordRegisterDevice(string name, IReadOnlyDictionary<int, int>? widths = null) : II2cDevice
{
    private readonly List<byte> _pending = []; // this write's bytes after the pointer

    public string Name { get; } = name;

    /// <summary>The registers' words.</summary>
    protected ushort[] Words { get; } = new ushort[256];

    /// <summary>The registers of 8 bits (register, 1).</summary>
    protected IReadOnlyDictionary<int, int> Widths { get; } = widths ?? new Dictionary<int, int>();

    protected int Pointer { get; set; }

    protected bool Chosen { get; set; }

    /// <summary>The next byte a read gives of the register.</summary>
    protected int Index { get; set; }

    public virtual bool Start(bool read)
    {
        Index = 0;
        if (!read)
        {
            Chosen = false;
            _pending.Clear();
        }

        return true;
    }

    public virtual bool Write(byte value)
    {
        if (!Chosen)
        {
            Pointer = value;
            Chosen = true;
            return true;
        }

        _pending.Add(value);
        var width = Widths.GetValueOrDefault(Pointer, 2);
        if (_pending.Count == width)
        {
            var word = width == 1 ? _pending[0] : (_pending[0] << 8) | _pending[1];
            _pending.Clear();
            if (Writable(Pointer))
            {
                Words[Pointer] = (ushort)word;
                Written(Pointer, word);
            }
        }

        return true;
    }

    public virtual byte Read()
    {
        var width = Widths.GetValueOrDefault(Pointer, 2);
        var word = Value(Pointer) & 0xFFFF;
        var value = (byte)(width == 1 ? word & 0xFF : Index % 2 == 0 ? word >> 8 : word & 0xFF);
        Index++;
        return value;
    }

    public virtual void Stop()
    {
    }

    /// <summary>Whether a write reaches the register (a read-only one keeps its value).</summary>
    protected virtual bool Writable(int register) => true;

    protected virtual int Value(int register) => Words[register];

    protected virtual void Written(int register, int word)
    {
    }

    /// <summary>
    /// The Sensirion CRC-8 (polynomial 0x31, start 0xFF, no reflection, no final XOR) of bytes, as the SHT3x and SHT4x put
    /// after each pair: 0x92 for 0xBE 0xEF.
    /// </summary>
    public static byte SensirionCrc(params byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var crc = 0xFF;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80) != 0 ? ((crc << 1) ^ 0x31) & 0xFF : (crc << 1) & 0xFF;
            }
        }

        return (byte)crc;
    }
}
