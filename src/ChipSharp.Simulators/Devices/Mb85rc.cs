namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Fujitsu's (RAMXEED's) MB85RC I2C FRAMs, as their datasheets describe them (MB85RC64V, DS501-00013-8v1-E; the others the
/// same but for their address bits) and tools/rp2040-sim/devices/mb85rc.mjs models them: device type 1010, then three bits
/// of the device address, then R/W. A write's first bytes are the memory address, high byte first, and every byte after
/// them is stored at once, the address going up by one and rolling over at the array's end, with no page and no write
/// cycle: the chip answers its address again at once ("acknowledge polling not required"). A read reads from the
/// address on, likewise.
/// <code>
/// mb85rc04   512 bytes, one address byte, A8 the device address's bit 0 (A2, A1 pins): answers base and base + 1
/// mb85rc16   2 KB, one address byte, A10-A8 the device address's bits 2-0 (no pins): answers 0x50 to 0x57
/// mb85rc64, mb85rc256, mb85rc512   8, 32 and 64 KB, two address bytes, A2-A0 pins: answers its address
/// mb85rc1m   128 KB (MB85RC1MT), two address bytes, A16 the device address's bit 0 (A2, A1 pins): answers base and
///            base + 1
/// </code>
/// --i2c 0:0x50=mb85rc256 puts one at 0x50 (the base: 0x50 for an mb85rc16). What the bus does is printed by the bus
/// (<see cref="I2cBus"/>); the FRAM prints nothing of its own.
/// </summary>
public sealed class Mb85rc
{
    private readonly byte[] _memory;
    private readonly int _size;
    private readonly int _addressBytes;
    private int _pointer;
    private int _pending; // the address bytes this write has still to send

    /// <summary>The sizes by the names the option takes.</summary>
    public static IReadOnlyDictionary<string, int> Sizes { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["mb85rc04"] = 512,
        ["mb85rc16"] = 2048,
        ["mb85rc64"] = 8192,
        ["mb85rc256"] = 32768,
        ["mb85rc512"] = 65536,
        ["mb85rc1m"] = 131072,
    };

    public Mb85rc(string name, int address, int size)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name.ToUpperInvariant();
        _size = size;
        _memory = new byte[size];
        _addressBytes = size <= 2048 ? 1 : 2;

        // the device addresses it answers, each with the memory address's upper bits it stands for
        var upper = size <= 2048 ? (size >> 8) - 1 : size > 65536 ? 1 : 0;
        var baseAddress = address & ~upper & 0x7F;
        var shift = size <= 2048 ? 8 : 16;
        var views = new List<(int, II2cDevice)>();
        for (var bits = 0; bits <= upper; bits++)
        {
            views.Add((baseAddress | bits, new View(this, bits << shift)));
        }

        Views = views;
    }

    public string Name { get; }

    /// <summary>The device at each address it answers.</summary>
    public IReadOnlyList<(int Address, II2cDevice Device)> Views { get; }

    /// <summary>The memory, for a test to read.</summary>
    public byte[] Memory => _memory;

    // The device at one of its addresses: its upper address bits given by that address.
    private sealed class View(Mb85rc fram, int high) : II2cDevice
    {
        public string Name => fram.Name;

        public bool Start(bool read)
        {
            if (!read)
            {
                fram._pending = fram._addressBytes;
                fram._pointer = high;
            }

            return true;
        }

        public bool Write(byte value)
        {
            if (fram._pending > 0)
            {
                var low = fram._pending == 2 ? value << 8 : value;
                fram._pointer = fram._pending == fram._addressBytes ? high | low : fram._pointer | low;
                fram._pending--;
            }
            else
            {
                // an address past the array (bits above it, which mb85rc.mjs keeps) stores nothing and reads 0, as a
                // typed array's index past its end does there; the next address is within it again
                if (fram._pointer < fram._size)
                {
                    fram._memory[fram._pointer] = value;
                }

                fram._pointer = (fram._pointer + 1) % fram._size;
            }

            return true;
        }

        public byte Read()
        {
            var value = fram._pointer < fram._size ? fram._memory[fram._pointer] : (byte)0;
            fram._pointer = (fram._pointer + 1) % fram._size;
            return value;
        }

        public void Stop()
        {
        }
    }
}
