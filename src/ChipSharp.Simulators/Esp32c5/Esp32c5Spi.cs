using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Esp32c5;

/// <summary>
/// The ESP32-C5's general-purpose SPI controller GP-SPI2 (TRM chapter 29; registers by the SVD, behaviour as ESP-IDF's
/// spi_ll.h drives it) as a controller at 0x6008_1000, driving an <see cref="SpiBus"/> and its devices: a "user"
/// transaction (CMD's USR) of MS_DLEN + 1 bits (whole bytes) in full duplex, from the data registers W0-W15 (byte 0 the
/// lowest byte of W0), most significant bit first, the answers coming back into them, as SPI_DMA_INT_RAW's TRANS_DONE
/// (bit 12) says once the bits' time has passed (the clock from the crystal over SPI_CLOCK's CLKDIV_PRE and CLKCNT_N, or
/// the crystal itself with CLK_EQU_SYSCLK, from PCR_SPI2_CLKM_CONF). CMD's UPDATE takes the settings over and clears at
/// once: the controller works with SPI_CLOCK, SPI_USER, SPI_MS_DLEN and SPI_MISC as they were then, not as they are
/// written (the TRM's SPI_UPDATE: "synchronize SPI registers from APB clock domain into SPI module clock domain"; ESP-IDF's
/// spi_ll_apply_config before each transaction). The mode is SPI_MISC's CK_IDLE_EDGE and SPI_USER's CK_OUT_EDGE. A MISO that is not connected to a pin (the input
/// signal FSPIQ without a pin selected) reads 0. The ESP32-S3's GP-SPI2 and GP-SPI3 are the same controller (their SVD's
/// registers at the same offsets, with the same fields), their clock in their own CLK_GATE (0xE8: MST_CLK_SEL, the crystal
/// or the PLL's 80 MHz) where the C5's is in PCR: <paramref name="sourceHertz"/> is given CLK_GATE and says the clock
/// SPI_CLOCK divides.
/// </summary>
internal sealed class Esp32c5Spi(SimulatedChip chip, SpiBus bus, Func<uint, double> sourceHertz, Func<bool> misoConnected)
{
    private const uint Cmd = 0x00, Clock = 0x0C, User = 0x10, MsDlen = 0x1C, Misc = 0x20, DmaIntClr = 0x38, DmaIntRaw = 0x3C,
        W0 = 0x98, ClkGate = 0xE8;
    private const uint Update = 1u << 23, Usr = 1u << 24, TransDone = 1u << 12;

    private static readonly uint[] Synchronized = [Clock, User, MsDlen, Misc];

    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Dictionary<uint, uint> _taken = [];
    private readonly uint[] _data = new uint[16];
    private uint _raw;
    private uint _pending;
    private long _doneAt;

    /// <summary>The bus the controller drives: SPI0.</summary>
    public SpiBus Bus { get; } = bus;

    /// <summary>
    /// The clock of the C5's controller from PCR_SPI2_CLKM_CONF (<paramref name="configuration"/>): its source (bits 20-21:
    /// the crystal, PLL_F160M, RC_FAST) over its divider (bits 12-19) plus 1.
    /// </summary>
    public static double PcrSourceHertz(uint configuration)
    {
        var source = ((configuration >> 20) & 3) switch
        {
            0 => Esp32c5Map.XtalHz,
            1 => Esp32c5Map.Pll160Hz,
            2 => Esp32c5Map.RcFastHz,
            _ => 120_000_000L,
        };
        return (double)source / (((configuration >> 12) & 0xFF) + 1);
    }

    /// <summary>Whether the clock idles high (mode 2 or 3: SPI_MISC's CK_IDLE_EDGE), what SCK's pin shows between transfers.</summary>
    public bool ClockIdleHigh => (Taken(Misc) & (1u << 29)) != 0;

    /// <summary>A register as the controller took it with CMD's UPDATE.</summary>
    private uint Taken(uint offset) => _taken.GetValueOrDefault(offset);

    /// <summary>The controller's reset (the S3's SYSTEM_PERIP_RST_EN0 bit): its registers as after start-up.</summary>
    public void Reset()
    {
        _registers.Clear();
        _taken.Clear();
        Array.Clear(_data);
        _raw = 0;
        _pending = 0;
        _doneAt = 0;
    }

    public uint Read(uint offset)
    {
        Settle();
        switch (offset)
        {
            case Cmd:
                return chip.Ticks < _doneAt ? Usr : 0;
            case DmaIntRaw:
                return _raw;
            case >= W0 and < W0 + 4 * 16:
                return _data[(offset - W0) / 4];
            default:
                return _registers.GetValueOrDefault(offset);
        }
    }

    public void Write(uint offset, uint value)
    {
        Settle();
        switch (offset)
        {
            case Cmd:
                if ((value & Update) != 0)
                {
                    foreach (var register in Synchronized)
                    {
                        _taken[register] = _registers.GetValueOrDefault(register);
                    }
                }

                if ((value & Usr) != 0)
                {
                    Start();
                }

                return;
            case DmaIntClr:
                _raw &= ~value;
                return;
            case >= W0 and < W0 + 4 * 16:
                _data[(offset - W0) / 4] = value;
                return;
            default:
                _registers[offset] = value;
                return;
        }
    }

    private void Settle()
    {
        if (_pending != 0 && chip.Ticks >= _doneAt)
        {
            _raw |= _pending;
            _pending = 0;
        }
    }

    /// <summary>The SPI clock in hertz.</summary>
    private double Hertz
    {
        get
        {
            var clock = Taken(Clock);
            var hertz = sourceHertz(_registers.GetValueOrDefault(ClkGate));
            return (clock & 0x8000_0000) != 0 ? hertz : hertz / (((clock >> 18) & 0xF) + 1) / (((clock >> 12) & 0x3F) + 1);
        }
    }

    private void Start()
    {
        var bytes = (int)(((Taken(MsDlen) & 0x3FFFF) + 1) / 8);
        var idleHigh = (Taken(Misc) & (1u << 29)) != 0;
        var outEdge = (Taken(User) & (1u << 9)) != 0;
        var mode = idleHigh ? (outEdge ? 2 : 3) : (outEdge ? 1 : 0);
        var hertz = Hertz;
        var connected = misoConnected();
        for (var i = 0; i < Math.Min(bytes, 64); i++)
        {
            var word = i / 4;
            var shift = 8 * (i % 4);
            var answer = Bus.Transfer((byte)(_data[word] >> shift), mode, (int)Math.Round(hertz));
            _data[word] = (_data[word] & ~(0xFFu << shift)) | ((connected ? (uint)answer : 0u) << shift);
        }

        _doneAt = chip.Ticks + (long)(bytes * 8 * SimulatedChip.TicksPerSecond / hertz);
        _pending = TransDone;
    }
}
