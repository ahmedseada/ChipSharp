using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// An ESP32 general-purpose SPI controller (SPI2 at 0x3FF6_4000, SPI3 at 0x3FF6_5000; TRM v5, chapter 20; registers by the
/// SVD) as a controller, driving an <see cref="SpiBus"/> and its devices: a "user" transaction (CMD's USR, which reads 1
/// until it is done) of MOSI_DLEN + 1 bits (whole bytes) in full duplex (USER's DOUTDIN), from the data registers W0-W15
/// (byte 0 the lowest byte of W0), most significant bit first, the answers coming back into them; SLAVE's TRANS_DONE (bit
/// 4) is set once the bits' time has passed. The clock is the APB over SPI_CLOCK's CLKDIV_PRE + 1 and CLKCNT_N + 1, or the
/// APB itself with CLK_EQU_SYSCLK; the mode is PIN's CK_IDLE_EDGE (bit 29) and USER's CK_OUT_EDGE (bit 7), as ESP-IDF's
/// spi_ll_master_set_mode pairs them. Only the data phase is modelled (the command, address and dummy phases are not).
/// The controller reaches the bus only while its clock and MOSI reach pins (<see cref="OutputsConnected"/>: through the
/// GPIO matrix, or the bus's own IO MUX pins in their function 1); MISO reads what the bus answers while its input signal
/// reads a pin (<see cref="MisoConnected"/>), else 0. DPORT's reset of the controller (<see cref="Reset"/>) empties it.
/// </summary>
internal sealed class EspSpi(SimulatedChip chip, SpiBus bus, Func<long> apbHertz)
{
    private const uint Cmd = 0x00, Clock = 0x18, User = 0x1C, MosiDlen = 0x28, Pin = 0x34, Slave = 0x38, W0 = 0x80;
    private const uint Usr = 1u << 18, TransDone = 1u << 4;

    private readonly Dictionary<uint, uint> _registers = [];
    private readonly uint[] _data = new uint[16];
    private long _doneAt;

    /// <summary>The bus the controller drives.</summary>
    public SpiBus Bus { get; } = bus;

    /// <summary>Whether SCK and MOSI reach pins.</summary>
    public Func<bool> OutputsConnected { get; set; } = () => true;

    /// <summary>Whether MISO's input signal reads a pin.</summary>
    public Func<bool> MisoConnected { get; set; } = () => true;

    /// <summary>The level the clock idles at (PIN's CK_IDLE_EDGE), for a pin that carries it.</summary>
    public bool ClockIdleHigh => (_registers.GetValueOrDefault(Pin, 0x6u) & (1u << 29)) != 0;

    public void Reset()
    {
        _registers.Clear();
        Array.Clear(_data);
        _doneAt = 0;
    }

    public uint Read(uint offset)
    {
        switch (offset)
        {
            case Cmd:
                return chip.Ticks < _doneAt ? Usr : 0;
            case Slave:
                var slave = _registers.GetValueOrDefault(Slave) & ~TransDone;
                return slave | (_doneAt != 0 && chip.Ticks >= _doneAt && (_registers.GetValueOrDefault(Slave) & TransDone) != 0 ? TransDone : 0);
            case >= W0 and < W0 + 4 * 16:
                return _data[(offset - W0) / 4];
            case Pin:
                return _registers.GetValueOrDefault(Pin, 0x6u);
            default:
                return _registers.GetValueOrDefault(offset);
        }
    }

    public void Write(uint offset, uint value)
    {
        switch (offset)
        {
            case Cmd:
                if ((value & Usr) != 0)
                {
                    Start();
                }

                return;
            case >= W0 and < W0 + 4 * 16:
                _data[(offset - W0) / 4] = value;
                return;
            default:
                _registers[offset] = value;
                return;
        }
    }

    /// <summary>The SPI clock in hertz.</summary>
    private double Hertz
    {
        get
        {
            var clock = _registers.GetValueOrDefault(Clock, 0x8000_3043u);
            double apb = apbHertz();
            return (clock & 0x8000_0000) != 0 ? apb : apb / (((clock >> 18) & 0x1FFF) + 1) / (((clock >> 12) & 0x3F) + 1);
        }
    }

    private void Start()
    {
        var bytes = (int)Math.Min(64, ((_registers.GetValueOrDefault(MosiDlen) & 0xFF_FFFF) + 1) / 8);
        var idleHigh = ClockIdleHigh;
        var outEdge = (_registers.GetValueOrDefault(User) & (1u << 7)) != 0;
        var mode = idleHigh ? (outEdge ? 2 : 3) : (outEdge ? 1 : 0);
        var hertz = Hertz;
        var outputs = OutputsConnected();
        var miso = MisoConnected();
        for (var i = 0; i < bytes; i++)
        {
            var word = i / 4;
            var shift = 8 * (i % 4);
            var answer = outputs ? Bus.Transfer((byte)(_data[word] >> shift), mode, (int)Math.Round(hertz)) : (byte)0;
            _data[word] = (_data[word] & ~(0xFFu << shift)) | ((miso ? (uint)answer : 0u) << shift);
        }

        _doneAt = chip.Ticks + Math.Max(1, (long)Math.Ceiling(bytes * 8 * SimulatedChip.TicksPerSecond / hertz));
        _registers[Slave] = _registers.GetValueOrDefault(Slave) | TransDone; // TRANS_DONE, read as set once _doneAt has come
    }
}
