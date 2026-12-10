using System.Globalization;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// Where a chip's RMT of the second design (separate TX and RX channels: the ESP32-S3's, C3's, C5's and C6's; the ESP32's
/// first design, whose channels both send and receive, is <see cref="EspRmt"/>'s) keeps its
/// registers, from its base, and its sizes: the TX and RX channels, the first register of each kind (channel n's n
/// registers on, 4 bytes apart; an RX channel's CONF0 and CONF1 8 bytes apart), the RAM's offset (48 words a channel,
/// TX channels' blocks first), the GPIO matrix's signal of TX channel 0's output (n's is n more), the DATE register's
/// reset value, and the RX channels' interrupt bits (INT_RAW: TX channel n's TX_END n, error 4 + n, TX_THR_EVENT 8 + n
/// and TX_LOOP 12 + n on all four; RX channel m's RX_END, error and RX_THR_EVENT from <see cref="RxInterrupt0"/>, 4
/// apart). From each chip's SVD (chips/svd) and ESP-IDF v6.1.1 (rmt_reg.h, rmt_struct.h, soc_caps.h, gpio_sig_map.h,
/// the RAM's address RMTMEM in ld/&lt;chip&gt;.peripherals.ld); public for the tests, which hold them to the SVDs.
/// </summary>
public sealed record EspRmt2Layout(string ChipName, int TxChannels, int RxChannels, uint TxConf0, uint RxConf0,
    uint TxStatus, uint RxStatus, uint IntRaw, uint CarrierDuty, uint RxCarrierRm, uint TxLim, uint RxLim, uint SysConf,
    uint TxSim, uint RefCntRst, uint Ram, int Signal0, uint DateValue, int RxInterrupt0, uint RxConf0Reset)
{
    /// <summary>
    /// The ESP32-S3's (0x6001_6000): TX channels 0-3, RX channels 4-7 (CH4_RX_CONF0 at 0x30), INT_RAW at 0x70, TX_LIM at
    /// 0xA0, SYS_CONF at 0xC0, DATE at 0xCC; the RAM at 0x800 (RMTMEM 0x6001_6800); RMT_SIG_OUT0_IDX 81.
    /// </summary>
    public static EspRmt2Layout Esp32s3 { get; } = new("ESP32-S3", 4, 4, TxConf0: 0x20, RxConf0: 0x30, TxStatus: 0x50,
        RxStatus: 0x60, IntRaw: 0x70, CarrierDuty: 0x80, RxCarrierRm: 0x90, TxLim: 0xA0, RxLim: 0xB0, SysConf: 0xC0, TxSim: 0xC4,
        RefCntRst: 0xC8, Ram: 0x800, Signal0: 81, DateValue: 0x0210_1181, RxInterrupt0: 16, RxConf0Reset: 0x317F_FF02);

    /// <summary>
    /// The ESP32-C3's (0x6001_6000): TX channels 0-1, RX channels 2-3 (CH2_RX_CONF0 at 0x18), INT_RAW at 0x38, TX_LIM at
    /// 0x58, SYS_CONF at 0x68, DATE at 0xCC; the RAM at 0x400 (RMTMEM 0x6001_6400); RMT_SIG_OUT0_IDX 51.
    /// </summary>
    public static EspRmt2Layout Esp32c3 { get; } = new("ESP32-C3", 2, 2, TxConf0: 0x10, RxConf0: 0x18, TxStatus: 0x28,
        RxStatus: 0x30, IntRaw: 0x38, CarrierDuty: 0x48, RxCarrierRm: 0x50, TxLim: 0x58, RxLim: 0x60, SysConf: 0x68, TxSim: 0x6C,
        RefCntRst: 0x70, Ram: 0x400, Signal0: 51, DateValue: 0x0200_6231, RxInterrupt0: 2, RxConf0Reset: 0x30FF_FF02);

    /// <summary>The ESP32-C5's (0x6000_6000): the C3's registers; RMTMEM 0x6000_6400; RMT_SIG_OUT0_IDX 64.</summary>
    public static EspRmt2Layout Esp32c5 { get; } = Esp32c3 with { ChipName = "ESP32-C5", Signal0 = 64, DateValue = 0x0210_8213 };

    /// <summary>The ESP32-C6's (0x6000_6000): the C3's registers; RMTMEM 0x6000_6400; RMT_SIG_OUT0_IDX 71.</summary>
    public static EspRmt2Layout Esp32c6 { get; } = Esp32c3 with { ChipName = "ESP32-C6", Signal0 = 71, DateValue = 0x0210_8213 };

    /// <summary>A block of the RAM: 48 words (soc_caps.h SOC_RMT_MEM_WORDS_PER_CHANNEL).</summary>
    public const int BlockWords = 48;

    /// <summary>The RAM's words: a block for each channel.</summary>
    public int RamWords => BlockWords * (TxChannels + RxChannels);
}

/// <summary>
/// An Espressif RMT of the second design, its TX channels (ESP32-C3 TRM v1.4, chapter 33; ESP32-S3 TRM pre-release v0.5,
/// chapter 33; behaviour as ESP-IDF v6.1.1's rmt_ll.h and rmt_tx.c drive it), as strict as the TRM says the hardware is,
/// and stricter: what it does not model stops the run, saying so (<see cref="Unmodeled"/>).
/// <list type="bullet">
/// <item>The RAM: 48 words a channel, written by the CPU directly (SYS_CONF's APB_FIFO_MASK 1, "NONFIFO mode": 33.3.2; FIFO
/// mode, through CHnDATA, is not modelled), each word two entries, a level (bit 15) and a duration in ticks (14-0), the
/// first in the low half; a duration of 0 the end-marker. A TX channel reads its own block (MEM_SIZE 1) or, with MEM_SIZE
/// m, the next m - 1 channels' too.</item>
/// <item>CONF_UPDATE (33.3.6, Table 33.3-1): a TX channel works with the DIV_CNT, idle level (IDLE_OUT_EN, IDLE_OUT_LV),
/// carrier, continuous mode, TX_LIM and TX_STOP it last took at CONF_UPDATE, and with the wrap and MEM_SIZE then
/// (33.3.4.2); what CONF0 and TX_LIM hold meanwhile does nothing. After reset it has CONF0's and TX_LIM's reset values,
/// the carrier on among them.</item>
/// <item>TX_START: the transmitter sends from its read address (MEM_RD_RST puts it at its block's first word), entry by
/// entry, each level for its duration in ticks of the channel's clock (rmt_sclk over DIV_CNT, 0 being 256: 33.3.3), every
/// edge driven at the tick the transmission's start and the ticks before it make, rounded on its own, so no error adds
/// up. At its block's end it goes on at its first word with MEM_TX_WRAP_EN ("the transmitter sends the data from RAM in
/// loops till an end-marker is encountered", 33.3.4.2), else it stops with the channel's error bit (33.3.7: "the
/// transmitter still tries to read data from RAM when the RAM is empty"). Each time it has sent TX_LIM words it sets
/// TX_THR_EVENT and counts again ("triggered when the amount of data the transmitter has sent matches the value of
/// RMT_CHn_TX_LIM_REG", 33.3.7; ESP-IDF's ping-pong refills a half at each), a word read as it begins. At an end-marker it
/// stops, sets TX_END, and the line takes the idle level: IDLE_OUT_LV with IDLE_OUT_EN, else the end-marker's level
/// (33.3.4.1). An entry no longer than 5 APB cycles and 6 of rmt_sclk stops the run (C3 TRM 33.3.2, equation 33.1).</item>
/// <item>INT_RAW, INT_ST (INT_RAW and INT_ENA), INT_CLR. The interrupt itself is not modelled: a program that enables one
/// stops the run.</item>
/// <item>Not modelled, and stopping the run when a transmission would use them: the carrier, continuous and loop mode,
/// starting channels together (TX_SIM), DMA, the RX channels (RX_EN), the status registers, CHnDATA.</item>
/// </list>
/// A TX channel's output goes to a pin through the GPIO matrix as the signal <see cref="EspRmt2Layout.Signal0"/> + n:
/// the chip asks <see cref="Level"/> and is told by <see cref="Changed"/> when it changes. The chip gives the clocks:
/// rmt_sclk (<see cref="SclkHertz"/>, from SYS_CONF on the S3 and the C3, <see cref="SysConfSclk"/>; from PCR on the C5
/// and the C6) and APB.
/// </summary>
internal sealed class EspRmt2
{
    private const uint Conf0Reset = 0x0071_0200, TxLimReset = 0x80, RxConf1Reset = 0x1E8, RxLimReset = 0x80,
        SysConfReset = 0x0500_0010, CarrierDutyReset = 0x0040_0040;

    // CHn_TX_CONF0's bits (the SVDs): TX_START, MEM_RD_RST, APB_MEM_RST, TX_CONTI_MODE, MEM_TX_WRAP_EN, IDLE_OUT_LV,
    // IDLE_OUT_EN, TX_STOP, CARRIER_EN, AFIFO_RST, CONF_UPDATE, the S3's DMA_ACCESS_EN
    private const uint TxStart = 1u << 0, MemRdRst = 1u << 1, ApbMemRst = 1u << 2, ContiMode = 1u << 3, WrapEn = 1u << 4,
        IdleOutLv = 1u << 5, IdleOutEn = 1u << 6, TxStop = 1u << 7, CarrierEn = 1u << 21, AfifoRst = 1u << 23,
        ConfUpdate = 1u << 24, DmaAccessEn = 1u << 25;

    // SYS_CONF's APB_FIFO_MASK (0) and MEM_FORCE_PD (2)
    private const uint ApbFifoMask = 1u << 0, MemForcePd = 1u << 2;

    private readonly SimulatedChip _chip;
    private readonly EspRmt2Layout _layout;
    private readonly TxChannel[] _tx;
    private readonly uint[] _ram;
    private readonly uint[] _rxConf0, _rxConf1, _rxCarrierRm, _rxLim;
    private uint _intRaw, _intEna, _sysConf, _txSim, _date;

    public EspRmt2(SimulatedChip chip, EspRmt2Layout layout)
    {
        _chip = chip;
        _layout = layout;
        _tx = [.. Enumerable.Range(0, layout.TxChannels).Select(n => new TxChannel(n))];
        _ram = new uint[layout.RamWords];
        _rxConf0 = new uint[layout.RxChannels];
        _rxConf1 = new uint[layout.RxChannels];
        _rxCarrierRm = new uint[layout.RxChannels];
        _rxLim = new uint[layout.RxChannels];
        Reset();
    }

    /// <summary>Called with a TX channel's number when its output's level has changed.</summary>
    public Action<int>? Changed { get; set; }

    /// <summary>Called with why when the program uses the RMT in a way the model does not: the chip stops the run.</summary>
    public Action<string>? Unmodeled { get; set; }

    /// <summary>rmt_sclk in hertz, given SYS_CONF (whose clock fields are the S3's and the C3's; the C5 and C6 use PCR's); 0 while it is off.</summary>
    public Func<uint, double> SclkHertz { get; set; } = _ => 0;

    /// <summary>APB's clock, which the shortest entry the RMT sends depends on.</summary>
    public Func<double> ApbHertz { get; set; } = () => 40_000_000;

    /// <summary>Whether the RAM is powered down (SYS_CONF's MEM_FORCE_PD; the C5's PCR_RMT_PD_CTRL).</summary>
    public Func<uint, bool> MemoryPoweredDown { get; set; } = sysConf => (sysConf & MemForcePd) != 0;

    /// <summary>
    /// rmt_sclk from SYS_CONF, the S3's and C3's way (ESP-IDF's rmt_ll_set_group_clock_src): SCLK_SEL (bits 25-24, 1 APB,
    /// 2 RC_FAST, 3 XTAL) over SCLK_DIV_NUM (11-4) + 1 + SCLK_DIV_A (17-12) / SCLK_DIV_B (23-18), while SCLK_ACTIVE (26).
    /// </summary>
    public static double SysConfSclk(uint sysConf, Func<int, double> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if ((sysConf & (1u << 26)) == 0)
        {
            return 0;
        }

        var a = (sysConf >> 12) & 0x3F;
        var b = (sysConf >> 18) & 0x3F;
        var divider = ((sysConf >> 4) & 0xFF) + 1 + (b == 0 ? 0 : (double)a / b);
        return source((int)((sysConf >> 24) & 3)) / divider;
    }

    /// <summary>The level of a TX channel's output now.</summary>
    public bool Level(int channel) => _tx[channel].High;

    /// <summary>The RMT's reset (its bit in the chip's reset register): every register as after reset, every output idle and low.</summary>
    public void Reset()
    {
        foreach (var channel in _tx)
        {
            channel.Version++;
            channel.Sending = false;
            channel.Conf0 = Conf0Reset;
            channel.Working = Conf0Reset;
            channel.Lim = TxLimReset;
            channel.WorkingLim = TxLimReset;
            channel.CarrierDuty = CarrierDutyReset;
            channel.ReadWord = 0;
            channel.EndLevel = false;
            Set(channel, false);
        }

        Array.Fill(_rxConf0, _layout.RxConf0Reset);
        Array.Fill(_rxConf1, RxConf1Reset);
        Array.Clear(_rxCarrierRm);
        Array.Fill(_rxLim, RxLimReset);
        Array.Clear(_ram);
        _intRaw = 0;
        _intEna = 0;
        _sysConf = SysConfReset;
        _txSim = 0;
        _date = _layout.DateValue;
    }

    public uint Read(uint offset)
    {
        var l = _layout;
        if (offset >= l.Ram)
        {
            return RamWord(offset) is { } word ? _ram[word] : 0;
        }

        if (Index(offset, l.TxConf0, l.TxChannels) is { } conf0)
        {
            return _tx[conf0].Conf0;
        }

        if (Index(offset, l.RxConf0, 2 * l.RxChannels) is { } rx)
        {
            return rx % 2 == 0 ? _rxConf0[rx / 2] : _rxConf1[rx / 2];
        }

        if (Index(offset, l.CarrierDuty, l.TxChannels) is { } duty)
        {
            return _tx[duty].CarrierDuty;
        }

        if (Index(offset, l.RxCarrierRm, l.RxChannels) is { } remove)
        {
            return _rxCarrierRm[remove];
        }

        if (Index(offset, l.TxLim, l.TxChannels) is { } lim)
        {
            return _tx[lim].Lim;
        }

        if (Index(offset, l.RxLim, l.RxChannels) is { } rxLim)
        {
            return _rxLim[rxLim];
        }

        switch (offset)
        {
            case var _ when offset == l.IntRaw:
                return _intRaw;
            case var _ when offset == l.IntRaw + 4:
                return _intRaw & _intEna;
            case var _ when offset == l.IntRaw + 8:
                return _intEna;
            case var _ when offset == l.SysConf:
                return _sysConf;
            case var _ when offset == l.TxSim:
                return _txSim;
            case var _ when offset == l.RefCntRst || offset == l.IntRaw + 12:
                return 0; // write-only
            case 0xCC:
                return _date;
        }

        Unmodeled?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"the program read the {l.ChipName}'s RMT register at offset 0x{offset:x3} ({What(offset)}), which the simulator does not model"));
        return 0;
    }

    public void Write(uint offset, uint value)
    {
        var l = _layout;
        if (offset >= l.Ram)
        {
            if (RamWord(offset) is { } word)
            {
                _ram[word] = value;
            }

            return;
        }

        if (Index(offset, l.TxConf0, l.TxChannels) is { } conf0)
        {
            WriteConf0(_tx[conf0], value);
            return;
        }

        if (Index(offset, l.RxConf0, 2 * l.RxChannels) is { } rx)
        {
            if (rx % 2 == 0)
            {
                _rxConf0[rx / 2] = value;
            }
            else
            {
                _rxConf1[rx / 2] = value;
                if ((value & 1) != 0)
                {
                    Unmodeled?.Invoke($"the program enabled RX channel {l.TxChannels + rx / 2} of the {l.ChipName}'s RMT (RX_EN): " +
                        "the simulator models its TX channels only");
                }
            }

            return;
        }

        if (Index(offset, l.CarrierDuty, l.TxChannels) is { } duty)
        {
            _tx[duty].CarrierDuty = value;
            return;
        }

        if (Index(offset, l.RxCarrierRm, l.RxChannels) is { } remove)
        {
            _rxCarrierRm[remove] = value;
            return;
        }

        if (Index(offset, l.TxLim, l.TxChannels) is { } lim)
        {
            _tx[lim].Lim = value & ~(1u << 20) & 0x3F_FFFF; // LOOP_COUNT_RESET (20) is a one-shot
            return;
        }

        if (Index(offset, l.RxLim, l.RxChannels) is { } rxLim)
        {
            _rxLim[rxLim] = value;
            return;
        }

        switch (offset)
        {
            case var _ when offset == l.IntRaw + 8:
                _intEna = value;
                if (value != 0)
                {
                    Unmodeled?.Invoke(string.Create(CultureInfo.InvariantCulture,
                        $"the program enabled the {l.ChipName}'s RMT interrupt (INT_ENA 0x{value:x8}), which the simulator does not model"));
                }

                return;
            case var _ when offset == l.IntRaw + 12:
                _intRaw &= ~value;
                return;
            case var _ when offset == l.SysConf:
                _sysConf = value;
                return;
            case var _ when offset == l.TxSim:
                _txSim = value;
                return;
            case var _ when offset == l.RefCntRst:
                return; // the channels' dividers restarted: their phase is not modelled
            case 0xCC:
                _date = value;
                return;
        }

        Unmodeled?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"the program wrote 0x{value:x8} to the {l.ChipName}'s RMT register at offset 0x{offset:x3} ({What(offset)}), which the " +
            $"simulator does not model"));
    }

    /// <summary>The register a program used that the model does not model, for the message.</summary>
    private string What(uint offset)
    {
        var l = _layout;
        return offset < l.TxConf0 ? "CHnDATA: FIFO access"
            : Index(offset, l.TxStatus, l.TxChannels) is not null ? "a TX channel's status"
            : Index(offset, l.RxStatus, l.RxChannels) is not null ? "an RX channel's status"
            : offset == l.IntRaw ? "INT_RAW, written"
            : "none";
    }

    /// <summary>The register's channel when <paramref name="offset"/> is one of <paramref name="count"/> from <paramref name="first"/>.</summary>
    private static int? Index(uint offset, uint first, int count) =>
        offset >= first && offset < first + 4 * (uint)count && (offset - first) % 4 == 0 ? (int)((offset - first) / 4) : null;

    /// <summary>The RAM's word at the offset, which the CPU reaches directly only with APB_FIFO_MASK and its power on.</summary>
    private int? RamWord(uint offset)
    {
        var word = (offset - _layout.Ram) / 4;
        if (word >= _layout.RamWords)
        {
            Unmodeled?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"the program used offset 0x{offset:x3} of the {_layout.ChipName}'s RMT, past its RAM's {_layout.RamWords} words"));
            return null;
        }

        if ((_sysConf & ApbFifoMask) == 0)
        {
            Unmodeled?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"the program used the {_layout.ChipName}'s RMT RAM at offset 0x{offset:x3} directly while SYS_CONF's APB_FIFO_MASK " +
                $"is 0: in FIFO mode the RAM is reached through CHnDATA, which the simulator does not model (TRM 33.3.2: set " +
                $"APB_FIFO_MASK for NONFIFO mode, as ESP-IDF's rmt_hal_init does)"));
            return null;
        }

        if (MemoryPoweredDown(_sysConf))
        {
            Unmodeled?.Invoke($"the program used the {_layout.ChipName}'s RMT RAM while it is powered down (MEM_FORCE_PD)");
            return null;
        }

        return (int)word;
    }

    private void WriteConf0(TxChannel channel, uint value)
    {
        if ((value & DmaAccessEn) != 0 && _layout.TxChannels == 4)
        {
            Unmodeled?.Invoke($"the program set TX channel {channel.Number}'s DMA_ACCESS_EN, which the simulator does not model");
            return;
        }

        // the one-shot bits read 0; TX_STOP stays until CONF_UPDATE takes it
        channel.Conf0 = value & ~(TxStart | MemRdRst | ApbMemRst | AfifoRst | ConfUpdate | DmaAccessEn);
        if ((value & MemRdRst) != 0)
        {
            if (channel.Sending)
            {
                Unmodeled?.Invoke($"the program reset TX channel {channel.Number}'s read address (MEM_RD_RST) while it sends");
                return;
            }

            channel.ReadWord = 0;
        }

        if ((value & ConfUpdate) != 0)
        {
            Update(channel);
        }

        if ((value & TxStart) != 0)
        {
            Start(channel);
        }
    }

    /// <summary>CONF_UPDATE: the channel takes CONF0's and TX_LIM's fields (and TX_STOP, which stops it at once).</summary>
    private void Update(TxChannel channel)
    {
        channel.Working = channel.Conf0;
        channel.WorkingLim = channel.Lim;
        if ((channel.Conf0 & TxStop) != 0)
        {
            channel.Conf0 &= ~TxStop;
            channel.Working &= ~TxStop;
            if (channel.Sending)
            {
                channel.Sending = false;
                channel.Version++;
            }
        }

        if (!channel.Sending)
        {
            Set(channel, Idle(channel));
        }
    }

    /// <summary>The level of an idle channel: IDLE_OUT_LV with IDLE_OUT_EN, else the last end-marker's.</summary>
    private static bool Idle(TxChannel channel) =>
        (channel.Working & IdleOutEn) != 0 ? (channel.Working & IdleOutLv) != 0 : channel.EndLevel;

    /// <summary>The channel's blocks: MEM_SIZE of them from its own.</summary>
    private int Blocks(TxChannel channel) => (int)((channel.Working >> 16) & 0xF);

    /// <summary>TX_START: checks what the model does not do, then the first entry at once.</summary>
    private void Start(TxChannel channel)
    {
        var why = channel.Sending ? "it was sending already"
            : (channel.Working & CarrierEn) != 0 ? "with the carrier on (CARRIER_EN, which takes effect at CONF_UPDATE and is 1 " +
                "after reset): the carrier is not modelled"
            : (channel.Working & ContiMode) != 0 ? "in continuous mode (TX_CONTI_MODE), which is not modelled"
            : (_txSim & (1u << _layout.TxChannels)) != 0 ? "with TX_SIM_EN set: starting channels together is not modelled"
            : Blocks(channel) == 0 || channel.Number + Blocks(channel) > _layout.TxChannels + _layout.RxChannels
                ? $"with MEM_SIZE {Blocks(channel)}: a channel has 1 to {_layout.TxChannels + _layout.RxChannels - channel.Number} blocks"
            : (_sysConf & ApbFifoMask) == 0 ? "with SYS_CONF's APB_FIFO_MASK 0 (FIFO mode), which is not modelled"
            : MemoryPoweredDown(_sysConf) ? "with its RAM powered down"
            : SclkHertz(_sysConf) <= 0 ? "with its clock (rmt_sclk) off"
            : null;
        if (why is not null)
        {
            Unmodeled?.Invoke($"the program started TX channel {channel.Number} of the {_layout.ChipName}'s RMT {why}");
            return;
        }

        var divider = (channel.Working >> 8) & 0xFF;
        channel.Sclk = SclkHertz(_sysConf);
        channel.Divider = divider == 0 ? 256 : divider;
        channel.TickSeconds = channel.Divider / channel.Sclk;
        channel.Sending = true;
        channel.Start = _chip.Ticks;
        channel.Elapsed = 0;
        channel.Half = 0;
        channel.Begun = false;
        channel.Sent = 0;
        var version = ++channel.Version;
        _chip.At(_chip.Ticks, () => Boundary(channel, version));
    }

    /// <summary>
    /// An entry's start: the word it is in (read as it begins, after the word before counts as sent), its level from now
    /// on, and the next entry's start; or the end (an end-marker), or an error (the block's end without wrap).
    /// </summary>
    private void Boundary(TxChannel channel, int version)
    {
        if (version != channel.Version)
        {
            return;
        }

        var words = EspRmt2Layout.BlockWords * Blocks(channel);
        if (channel.Half == 0)
        {
            if (channel.Begun)
            {
                var lim = (int)(channel.WorkingLim & 0x1FF);
                if (++channel.Sent >= lim && lim > 0)
                {
                    _intRaw |= 1u << (8 + channel.Number); // TX_THR_EVENT
                    channel.Sent = 0;
                }
            }

            channel.Begun = true;
            if (channel.ReadWord >= words)
            {
                if ((channel.Working & WrapEn) == 0)
                {
                    _intRaw |= 1u << (4 + channel.Number); // the error: the RAM read past its end
                    Stop(channel);
                    return;
                }

                channel.ReadWord = 0;
            }

            if (MemoryPoweredDown(_sysConf))
            {
                Stop(channel);
                Unmodeled?.Invoke($"TX channel {channel.Number} of the {_layout.ChipName}'s RMT read its RAM while it is powered down");
                return;
            }

            channel.Word = _ram[EspRmt2Layout.BlockWords * channel.Number + channel.ReadWord];
        }

        var entry = channel.Half == 0 ? channel.Word & 0xFFFF : channel.Word >> 16;
        var duration = entry & 0x7FFF;
        var level = (entry & 0x8000) != 0;
        if (duration == 0)
        {
            // the end-marker: idle, TX_END
            channel.EndLevel = level;
            _intRaw |= 1u << channel.Number;
            Stop(channel);
            return;
        }

        // the TRM's shortest entry (C3 TRM 33.3.2, equation 33.1): longer than 5 APB cycles and 6 of rmt_sclk
        var shortest = 5 / ApbHertz() + 6 / channel.Sclk;
        if (duration * channel.TickSeconds <= shortest)
        {
            Stop(channel);
            Unmodeled?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"TX channel {channel.Number} of the {_layout.ChipName}'s RMT was to send an entry of {duration} ticks " +
                $"({duration * channel.TickSeconds * 1e9:0.#} ns), no longer than the RMT sends: it must be longer than 5 APB " +
                $"cycles and 6 of its clock, {shortest * 1e9:0.#} ns (TRM, \"5 x Tapb_clk + 6 x Trmt_sclk < period x Tclk_div\")"));
            return;
        }

        Set(channel, level);
        channel.Elapsed += duration;
        if (channel.Half == 0)
        {
            channel.Half = 1;
        }
        else
        {
            channel.Half = 0;
            channel.ReadWord++;
        }

        // the next edge's tick from the start and every tick since (the product first, then the one division: exact for
        // the crystals' 40 and 48 MHz)
        var next = (long)Math.Round(channel.Start + (double)channel.Elapsed * channel.Divider * SimulatedChip.TicksPerSecond
            / channel.Sclk, MidpointRounding.AwayFromZero);
        _chip.At(Math.Max(_chip.Ticks, next), () => Boundary(channel, version));
    }

    private void Stop(TxChannel channel)
    {
        channel.Sending = false;
        channel.Version++;
        Set(channel, Idle(channel));
    }

    private void Set(TxChannel channel, bool high)
    {
        if (channel.High != high)
        {
            channel.High = high;
            Changed?.Invoke(channel.Number);
        }
    }

    private sealed class TxChannel(int number)
    {
        public int Number { get; } = number;

        /// <summary>What CONF0 and TX_LIM hold, and what the channel took of them at the last CONF_UPDATE.</summary>
        public uint Conf0 { get; set; }

        public uint Working { get; set; }

        public uint Lim { get; set; }

        public uint WorkingLim { get; set; }

        public uint CarrierDuty { get; set; }

        public bool Sending { get; set; }

        public int Version { get; set; }

        /// <summary>The transmitter's next word, from its block's first.</summary>
        public int ReadWord { get; set; }

        /// <summary>The entry to start next: 0 the word's low half, 1 its high half.</summary>
        public int Half { get; set; }

        /// <summary>The word being sent, read as it began.</summary>
        public uint Word { get; set; }

        /// <summary>A word has begun since TX_START (the next word's start counts it as sent).</summary>
        public bool Begun { get; set; }

        /// <summary>The words sent since TX_START or the last TX_THR_EVENT.</summary>
        public int Sent { get; set; }

        /// <summary>The tick the transmission started at, and its ticks of the channel's clock since.</summary>
        public double Start { get; set; }

        public long Elapsed { get; set; }

        /// <summary>rmt_sclk, the channel's DIV_CNT (256 for 0) and a tick of its clock in seconds, at TX_START.</summary>
        public double Sclk { get; set; }

        public uint Divider { get; set; }

        public double TickSeconds { get; set; }

        /// <summary>The last end-marker's level: the idle level without IDLE_OUT_EN.</summary>
        public bool EndLevel { get; set; }

        public bool High { get; set; }
    }
}
