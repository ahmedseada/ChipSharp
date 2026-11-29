using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A 1-Wire bus of simulated devices, on .NET: what <see cref="OneWire.Next"/> and <see cref="Ds18b20"/>'s exchanges
/// run over in the tests. A struct, as their <c>where TBus : struct, IOneWireBus</c> wants, over the devices it was
/// made with: a reset reaches each device that is connected, a written bit each of them, and a read slot is the AND of
/// what each sends (a device that sends a 0 holds the line low), 1 when none does.
/// </summary>
internal readonly struct FakeOneWire(params FakeOneWireDevice[] devices) : IOneWireBus
{
    // new FakeOneWire() on a struct is default, with no array
    private readonly FakeOneWireDevice[] _devices = devices;

    private FakeOneWireDevice[] Devices => _devices ?? [];

    public bool Reset()
    {
        var present = false;
        foreach (var device in Devices)
        {
            if (device.Connected)
            {
                device.OnReset();
                present = true;
            }
        }

        return present;
    }

    public void WriteBit(bool bit)
    {
        foreach (var device in Devices)
        {
            if (device.Connected)
            {
                device.OnWrite(bit);
            }
        }
    }

    public bool ReadBit()
    {
        var line = true;
        foreach (var device in Devices)
        {
            if (device.Connected)
            {
                line &= device.OnRead();
            }
        }

        return line;
    }

    public void Write(byte value)
    {
        for (var bit = 0; bit < 8; bit++)
        {
            WriteBit((value & (1 << bit)) != 0);
        }
    }

    public byte Read()
    {
        var value = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            if (ReadBit())
            {
                value |= 1 << bit;
            }
        }

        return (byte)value;
    }
}

/// <summary>
/// A simulated 1-Wire device as the DS18B20 datasheet's "1-Wire signaling" and "ROM commands" describe one: after a
/// reset it takes a ROM command, SEARCH ROM (each of its ROM's bits sent, then its complement, then the master's choice
/// read: a device whose bit was not chosen drops out until the next reset), READ ROM, MATCH ROM (only the device with
/// those 64 bits listens on), SKIP ROM; then a function command, which a device of a kind (<see cref="FakeDs18b20"/>)
/// answers.
/// </summary>
internal class FakeOneWireDevice(ulong rom)
{
    private enum Mode { Idle, RomCommand, Search, Match, Function, Sending, Receiving, Converting }

    private readonly Queue<bool> _sending = new();
    private readonly List<byte> _received = [];
    private Mode _mode;
    private int _bit;                      // bits of the byte (or the ROM) so far
    private int _value;                    // the byte coming in
    private ulong _match;                  // MATCH ROM's 64 bits coming in
    private int _step;                     // the search, per bit: 0 its bit, 1 its complement, 2 the master's choice
    private int _expected;                 // bytes to receive
    private int _busy;                     // read slots to answer 0 while converting

    public ulong Rom { get; } = rom;

    /// <summary>False when the device is not on the bus (or has left it).</summary>
    public bool Connected { get; set; } = true;

    /// <summary>The search bits after which the device leaves the bus (-1: never), a device that comes loose.</summary>
    public int LeaveAfterSearchBits { get; set; } = -1;

    /// <summary>The function commands it was given, in order.</summary>
    public List<byte> Commands { get; } = [];

    public void OnReset()
    {
        _mode = Mode.RomCommand;
        _bit = 0;
        _value = 0;
        _sending.Clear();
    }

    public bool OnRead()
    {
        switch (_mode)
        {
            case Mode.Search when _step == 0:
                _step = 1;
                return RomBit(_bit);

            case Mode.Search when _step == 1:
                _step = 2;
                return !RomBit(_bit);

            case Mode.Sending:
                var bit = _sending.Dequeue();
                if (_sending.Count == 0)
                {
                    _mode = Mode.Idle;
                }

                return bit;

            case Mode.Converting:
                if (_busy > 0)
                {
                    _busy--;
                    return false;
                }

                return true;

            default:
                return true;
        }
    }

    public void OnWrite(bool bit)
    {
        switch (_mode)
        {
            case Mode.Search when _step == 2:
                if (bit != RomBit(_bit))
                {
                    _mode = Mode.Idle;
                    return;
                }

                _bit++;
                _step = 0;
                if (_bit == LeaveAfterSearchBits)
                {
                    Connected = false;
                }

                if (_bit == 64)
                {
                    _mode = Mode.Idle;
                }

                return;

            case Mode.Match:
                if (bit)
                {
                    _match |= 1UL << _bit;
                }

                if (++_bit == 64)
                {
                    _bit = 0;
                    _mode = _match == Rom ? Mode.Function : Mode.Idle;
                }

                return;

            case Mode.RomCommand or Mode.Function or Mode.Receiving:
                if (bit)
                {
                    _value |= 1 << _bit;
                }

                if (++_bit < 8)
                {
                    return;
                }

                var value = (byte)_value;
                _bit = 0;
                _value = 0;
                if (_mode == Mode.RomCommand)
                {
                    RomCommand(value);
                }
                else if (_mode == Mode.Function)
                {
                    _mode = Mode.Idle;
                    Commands.Add(value);
                    OnFunction(value);
                }
                else
                {
                    _received.Add(value);
                    if (_received.Count == _expected)
                    {
                        _mode = Mode.Idle;
                        OnReceived([.. _received]);
                    }
                }

                return;
        }
    }

    /// <summary>A function command, after the ROM command chose this device: none here.</summary>
    protected virtual void OnFunction(byte command)
    {
    }

    /// <summary>The bytes <see cref="Expect"/> asked for, all come.</summary>
    protected virtual void OnReceived(byte[] bytes)
    {
    }

    /// <summary>Sends <paramref name="bytes"/> in the next read slots, each least significant bit first.</summary>
    protected void Send(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                _sending.Enqueue((value & (1 << bit)) != 0);
            }
        }

        _mode = Mode.Sending;
    }

    /// <summary>Takes the next <paramref name="count"/> bytes written, then <see cref="OnReceived"/>.</summary>
    protected void Expect(int count)
    {
        _expected = count;
        _received.Clear();
        _mode = Mode.Receiving;
    }

    /// <summary>Answers the next <paramref name="slots"/> read slots with 0 (busy), and 1 after.</summary>
    protected void Busy(int slots)
    {
        _busy = slots;
        _mode = Mode.Converting;
    }

    private void RomCommand(byte command)
    {
        switch (command)
        {
            case OneWire.SearchRom:
                _mode = Mode.Search;
                _step = 0;
                break;

            case OneWire.MatchRom:
                _mode = Mode.Match;
                _match = 0;
                break;

            case OneWire.SkipRom:
                _mode = Mode.Function;
                break;

            case OneWire.ReadRom:
                Span<byte> id = stackalloc byte[8];
                BitConverter.TryWriteBytes(id, Rom);
                Send(id);
                break;

            default:
                _mode = Mode.Idle;
                break;
        }
    }

    private bool RomBit(int bit) => (Rom >> bit & 1) != 0;
}

/// <summary>
/// A simulated DS18B20 (datasheet "Function commands", "Memory"): CONVERT T stores <see cref="Sixteenths"/> at its
/// resolution (the bits the resolution leaves undefined set to 1, so a reader must clear them) and answers
/// <see cref="ConversionSlots"/> read slots with 0 first; READ SCRATCHPAD sends its 9 bytes (the first
/// <see cref="SpoiledReads"/> of them with a bit of the temperature turned over); WRITE SCRATCHPAD takes TH, TL and
/// the configuration. It starts as a DS18B20 does at power-up: +85 °C, TH 0x4B, TL 0x46, 12 bits.
/// </summary>
internal sealed class FakeDs18b20(ulong rom) : FakeOneWireDevice(rom)
{
    public byte[] Scratchpad { get; } = Pad(0x0550, 0x4B, 0x46, 0x7F);

    /// <summary>The temperature it measures, in sixteenths of a degree.</summary>
    public int Sixteenths { get; set; }

    /// <summary>The read slots a conversion answers 0 before it is done.</summary>
    public int ConversionSlots { get; set; } = 5;

    /// <summary>The scratchpad reads still to spoil.</summary>
    public int SpoiledReads { get; set; }

    /// <summary>The scratchpad with its CRC, as the sensor computes it.</summary>
    public static byte[] Pad(int sixteenths, byte th, byte tl, byte configuration)
    {
        byte[] pad = [(byte)sixteenths, (byte)(sixteenths >> 8), th, tl, configuration, 0xFF, 0x0C, 0x10, 0];
        pad[8] = Crc8.Maxim(pad.AsSpan(0, 8));
        return pad;
    }

    protected override void OnFunction(byte command)
    {
        switch (command)
        {
            case Ds18b20.ConvertT:
                var undefined = (1 << (12 - Ds18b20.BitsOf(Scratchpad[4]))) - 1;
                var stored = Sixteenths | undefined;
                Scratchpad[0] = (byte)stored;
                Scratchpad[1] = (byte)(stored >> 8);
                Scratchpad[8] = Crc8.Maxim(Scratchpad.AsSpan(0, 8));
                Busy(ConversionSlots);
                break;

            case Ds18b20.ReadScratchpad:
                var sent = Scratchpad.ToArray();
                if (SpoiledReads > 0)
                {
                    SpoiledReads--;
                    sent[0] ^= 0x04;
                }

                Send(sent);
                break;

            case Ds18b20.WriteScratchpad:
                Expect(3);
                break;
        }
    }

    protected override void OnReceived(byte[] bytes)
    {
        // TH, TL, and the configuration, of which only R1 and R0 are written (its other bits read as 0x1F)
        Scratchpad[2] = bytes[0];
        Scratchpad[3] = bytes[1];
        Scratchpad[4] = (byte)(bytes[2] & 0x60 | 0x1F);
        Scratchpad[8] = Crc8.Maxim(Scratchpad.AsSpan(0, 8));
    }
}
