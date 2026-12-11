using System.Globalization;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The ESP32's remote control peripheral (RMT at 0x3FF5_6000; TRM v5.9, chapter 30; registers by the SVD and ESP-IDF
/// v6.0's soc/esp32 rmt_reg.h and rmt_struct.h) as chipsim's "esp32" runs it: its eight channels' transmitters, which
/// ChipSharp's bit streams use (src/ChipSharp.Runtime.Esp32/esp32_bitstream.h). Espressif's QEMU has no model of it (its
/// "esp32.rmt" is an unimplemented device).
/// <para>
/// The RAM (0x3FF5_6800, 512 words in eight blocks of 64; TRM 30.2.2): channel n's memory is MEM_SIZE blocks from block
/// n. A word is two entries, the low 16 bits first, each a level (bit 15) for a period of ticks (bits 14-0); a period of 0
/// ends the transmission. The CPU reads and writes the RAM only with APB_CONF's APB_FIFO_MASK set (ESP-IDF's
/// rmt_ll_enable_mem_access_nonfifo: the FIFO, CHnDATA, is not modelled). A word the program has not written is not an
/// end word (the chip's are unknown).
/// </para>
/// <para>
/// A transmission (30.2.4): a write of CONF1 with TX_START while the channel is idle starts it, at that tick, from the
/// channel's read address (0 after CONF1's MEM_RD_RST, which the program must give: the address is where the last
/// transmission left it). The transmitter reads a word when it begins it (a word written after that is not sent until the
/// transmitter comes back to it) and drives each entry's level for its period, in ticks of the channel's clock: the APB
/// (CONF1's REF_ALWAYS_ON) over CONF0's DIV_CNT (0 is 256; 30.2.3). Every edge is at the tick of the transmission's start
/// plus the RMT ticks before it, each rounded to the simulator's tick on its own, so no error adds up. After its last word
/// it wraps to its first with APB_CONF's MEM_TX_WRAP_EN (else the run stops). Each time it has sent TX_LIM more words it
/// sets INT_RAW's TX_THR_EVENT bit (24 + n; 30.2.6: "the amount of data the transmitter has sent matches the value of
/// RMT_CHn_TX_LIM_REG", again every TX_LIM words, as ESP-IDF's ping-pong refills count on), at the moment it reads the
/// word after them. At an entry of period 0 it stops and sets TX_END (bit 3n). While idle the channel drives IDLE_OUT_LV
/// when IDLE_OUT_EN is set, and nothing (the pin let go) when it is clear. INT_ST is INT_RAW and INT_ENA, INT_CLR clears.
/// </para>
/// <para>
/// Strict: what ChipSharp's runtime does not use stops the run, saying so, rather than doing something the chip might
/// not: the carrier (CONF0's CARRIER_EN, 1 at reset), REF_TICK as the clock, the receiver (RX_EN), continuous mode, the
/// RAM's power down (channel 0's MEM_PD), MEM_OWNER 1 (the receiver's, 1 at reset), the FIFO (CHnDATA), the
/// status registers, an interrupt enabled (the source is not wired to the interrupt matrix), memory past the RAM's end,
/// a channel's registers written while it sends, and two channels sending from the same blocks at once.
/// </para>
/// Channel n's output signal is the GPIO matrix's 87 + n (gpio_sig_map.h RMT_SIG_OUT0_IDX): <see cref="EspGpio"/> asks
/// <see cref="Drive"/> for a pin that selects it and is told by <see cref="Changed"/>.
/// </summary>
internal sealed class EspRmt
{
    /// <summary>The RMT's registers (TRM Table 3.3-6) and RAM, a block of 0x1000 bytes.</summary>
    public const uint Base = 0x3FF5_6000;

    /// <summary>The GPIO matrix's output signal of channel 0 (RMT_SIG_OUT0_IDX); channel n's is 87 + n.</summary>
    public const int FirstSignal = 87;

    public const int Channels = 8;

    private const int BlockWords = 64, RamWords = 512;
    private const uint Conf0 = 0x20, Status = 0x60, IntRaw = 0xA0, IntSt = 0xA4, IntEna = 0xA8, IntClr = 0xAC,
        CarrierDuty = 0xB0, TxLim = 0xD0, ApbConf = 0xF0, Ram = 0x800;
    private const uint Conf0Reset = 0x3110_0002, Conf1Reset = 0x0000_0F20, CarrierReset = 0x0040_0040, TxLimReset = 0x80;
    private const uint CarrierEn = 1u << 28, MemPd = 1u << 30;
    private const uint TxStart = 1, RxEn = 1 << 1, MemRdRst = 1 << 3, MemOwner = 1 << 5, ContiMode = 1 << 6,
        RefAlwaysOn = 1 << 17, IdleOutLv = 1 << 18, IdleOutEn = 1 << 19;
    private const uint FifoMask = 1, WrapEn = 2;

    /// <summary>
    /// The RAM's words before the program writes them: unknown on the chip, here entries high for 32767 ticks, not end
    /// words, so that a word sent unwritten shows (a reset of the RMT leaves the RAM as it was).
    /// </summary>
    private const uint NotWritten = 0xFFFF_FFFF;

    private readonly SimulatedChip _chip;
    private readonly Func<long> _apbHertz;
    private readonly Action<string> _fail;
    private readonly uint[] _conf0 = new uint[Channels];
    private readonly uint[] _conf1 = new uint[Channels];
    private readonly uint[] _carrier = new uint[Channels];
    private readonly uint[] _limit = new uint[Channels];
    private readonly uint[] _ram = new uint[RamWords];
    private readonly Channel[] _channels = [.. Enumerable.Range(0, Channels).Select(n => new Channel(n))];
    private uint _raw, _enable, _apbConf;

    /// <param name="chip">The chip, for the time and the events.</param>
    /// <param name="apbHertz">The APB's clock, which the channels count.</param>
    /// <param name="fail">Stops the run as a failure, saying why: what the model does not have.</param>
    public EspRmt(SimulatedChip chip, Func<long> apbHertz, Action<string> fail)
    {
        _chip = chip;
        _apbHertz = apbHertz;
        _fail = fail;
        Array.Fill(_ram, NotWritten);
        Reset();
    }

    /// <summary>Called when a channel's output has changed (its level, or whether it drives).</summary>
    public Action? Changed { get; set; }

    /// <summary>What channel <paramref name="channel"/>'s output does now: its level, or let go while idle without IDLE_OUT_EN.</summary>
    public EspDrive Drive(int channel)
    {
        var c = _channels[channel];
        return c.Sending ? new EspDrive(c.High)
            : (_conf1[channel] & IdleOutEn) != 0 ? new EspDrive((_conf1[channel] & IdleOutLv) != 0)
            : new EspDrive(false, Released: true);
    }

    /// <summary>The RMT's reset (DPORT_PERIP_RST_EN's RMT bit, 9): every register as after start-up, every channel idle.</summary>
    public void Reset()
    {
        Array.Fill(_conf0, Conf0Reset);
        Array.Fill(_conf1, Conf1Reset);
        Array.Fill(_carrier, CarrierReset);
        Array.Fill(_limit, TxLimReset);
        _raw = _enable = _apbConf = 0;
        foreach (var channel in _channels)
        {
            channel.Version++;
            channel.Sending = false;
            channel.High = false;
            channel.ReadIndex = 0;
        }

        Changed?.Invoke();
    }

    public uint Read(uint offset)
    {
        if (offset >= Ram)
        {
            return RamAccess(offset, "read") ? _ram[(offset - Ram) / 4] : 0;
        }

        if (offset is >= Conf0 and < Status)
        {
            var channel = (int)(offset - Conf0) / 8;
            return (offset - Conf0) % 8 == 0 ? _conf0[channel] : _conf1[channel];
        }

        if (offset is >= CarrierDuty and < TxLim)
        {
            return _carrier[(offset - CarrierDuty) / 4];
        }

        if (offset is >= TxLim and < ApbConf)
        {
            return _limit[(offset - TxLim) / 4];
        }

        switch (offset)
        {
            case IntRaw:
                return _raw;
            case IntSt:
                return _raw & _enable;
            case IntEna:
                return _enable;
            case ApbConf:
                return _apbConf;
        }

        Unknown(offset, "read");
        return 0;
    }

    public void Write(uint offset, uint value)
    {
        if (offset >= Ram)
        {
            if (RamAccess(offset, "wrote"))
            {
                _ram[(offset - Ram) / 4] = value;
            }

            return;
        }

        if (offset is >= Conf0 and < Status)
        {
            var channel = (int)(offset - Conf0) / 8;
            if (_channels[channel].Sending)
            {
                _fail(string.Create(CultureInfo.InvariantCulture, $"the program wrote the RMT's " +
                    $"CH{channel}CONF{(offset - Conf0) % 8 / 4} (0x{Base + offset:x8}, 0x{value:x8}) while channel " +
                    $"{channel} sends: chipsim's RMT does not model a change mid-transmission"));
                return;
            }

            if ((offset - Conf0) % 8 == 0)
            {
                _conf0[channel] = value;
            }
            else
            {
                WriteConf1(channel, value);
            }

            return;
        }

        if (offset is >= CarrierDuty and < TxLim)
        {
            _carrier[(offset - CarrierDuty) / 4] = value;
            return;
        }

        if (offset is >= TxLim and < ApbConf)
        {
            _limit[(offset - TxLim) / 4] = value & 0x1FF;
            return;
        }

        switch (offset)
        {
            case IntClr:
                _raw &= ~value;
                return;
            case IntEna:
                _enable = value;
                if (value != 0)
                {
                    _fail(string.Create(CultureInfo.InvariantCulture, $"the program enabled the RMT's interrupts " +
                        $"(INT_ENA 0x{value:x8}): chipsim's RMT does not raise its interrupt source (ChipSharp's runtime " +
                        $"polls INT_RAW)"));
                }

                return;
            case ApbConf:
                _apbConf = value & (FifoMask | WrapEn);
                return;
        }

        Unknown(offset, "wrote");
    }

    /// <summary>CONF1 of an idle channel: its idle output; MEM_RD_RST takes the read address back to the first word; TX_START starts it.</summary>
    private void WriteConf1(int channel, uint value)
    {
        var before = Drive(channel);
        _conf1[channel] = value;
        if ((value & MemRdRst) != 0)
        {
            _channels[channel].ReadIndex = 0;
        }

        if ((value & TxStart) != 0)
        {
            Start(channel);
        }

        if (Drive(channel) != before)
        {
            Changed?.Invoke();
        }
    }

    private void Start(int n)
    {
        var channel = _channels[n];
        var conf0 = _conf0[n];
        var conf1 = _conf1[n];
        var blocks = (int)((conf0 >> 24) & 0xF);
        var first = BlockWords * n;
        var why = (conf0 & CarrierEn) != 0 ? "its carrier on (CONF0's CARRIER_EN, 1 at reset): chipsim's RMT has no carrier"
            : (_conf0[0] & MemPd) != 0 ? "the RAM powered down (CH0CONF0's MEM_PD)"
            : (conf1 & RefAlwaysOn) == 0 ? "REF_TICK as its clock (CONF1's REF_ALWAYS_ON 0): chipsim's RMT counts the APB only"
            : (conf1 & RxEn) != 0 ? "its receiver on too (RX_EN): chipsim's RMT has no receiver"
            : (conf1 & ContiMode) != 0 ? "continuous mode (TX_CONTI_MODE): chipsim's RMT does not model it"
            : (conf1 & MemOwner) != 0 ? "its RAM the receiver's (CONF1's MEM_OWNER 1, as at reset): chipsim's RMT sends " +
                "from RAM the transmitter owns (MEM_OWNER 0, TRM 30.2.2), as ChipSharp's runtime gives it"
            : blocks == 0 || first + BlockWords * blocks > RamWords
                ? string.Create(CultureInfo.InvariantCulture, $"MEM_SIZE {blocks}, past the RAM's 8 blocks from block {n}")
            : null;
        if (why is null && _channels.FirstOrDefault(other => other.Sending
            && other.First < first + BlockWords * blocks && first < other.First + other.Size) is { } busy)
        {
            why = string.Create(CultureInfo.InvariantCulture, $"channel {busy.Number} sending from the same blocks");
        }

        if (why is not null)
        {
            _fail(string.Create(CultureInfo.InvariantCulture, $"the program started the RMT's channel {n} with {why}"));
            return;
        }

        channel.Version++;
        channel.Sending = true;
        channel.First = first;
        channel.Size = BlockWords * blocks;
        channel.Divider = (conf0 & 0xFF) is 0 ? 256 : (int)(conf0 & 0xFF);
        channel.ApbHertz = _apbHertz();
        channel.StartTick = _chip.Ticks;
        channel.Elapsed = 0;
        channel.Sent = 0;
        var version = channel.Version;
        _chip.At(channel.StartTick, () => ReadWord(channel, version));
    }

    /// <summary>The transmitter begins its next word (wrapping to the first after the last): it reads it now.</summary>
    private void ReadWord(Channel channel, int version)
    {
        if (version != channel.Version)
        {
            return;
        }

        if (channel.ReadIndex >= channel.Size)
        {
            if ((_apbConf & WrapEn) == 0)
            {
                channel.Sending = false;
                _fail(string.Create(CultureInfo.InvariantCulture, $"the RMT's channel {channel.Number} sent the last " +
                    $"word of its memory with no end word in it and APB_CONF's MEM_TX_WRAP_EN clear: the TRM's " +
                    $"RMT_CHn_ERR (30.2.6)"));
                return;
            }

            channel.ReadIndex = 0;
        }

        channel.Word = _ram[channel.First + channel.ReadIndex];
        Entry(channel, version, 0);
    }

    /// <summary>Entry <paramref name="half"/> of the word: its level for its period, or the end of the transmission.</summary>
    private void Entry(Channel channel, int version, int half)
    {
        if (version != channel.Version)
        {
            return;
        }

        var entry = channel.Word >> (16 * half);
        var period = entry & 0x7FFF;
        if (period == 0)
        {
            channel.Sending = false;
            _raw |= 1u << (3 * channel.Number); // TX_END
            channel.High = false;
            Changed?.Invoke();
            return;
        }

        var high = (entry & 0x8000) != 0;
        if (channel.High != high)
        {
            channel.High = high;
            Changed?.Invoke();
        }

        channel.Elapsed += period;
        _chip.At(EdgeTick(channel), half == 0 ? () => Entry(channel, version, 1) : () => WordSent(channel, version));
    }

    /// <summary>A word has gone out: every TX_LIM words the threshold event, then the next word.</summary>
    private void WordSent(Channel channel, int version)
    {
        if (version != channel.Version)
        {
            return;
        }

        channel.Sent++;
        channel.ReadIndex++;
        var limit = _limit[channel.Number];
        if (limit != 0 && channel.Sent % limit == 0)
        {
            _raw |= 1u << (24 + channel.Number); // TX_THR_EVENT
        }

        ReadWord(channel, version);
    }

    /// <summary>The simulator's tick of the channel's next edge: its start plus the RMT ticks so far, rounded on its own.</summary>
    private long EdgeTick(Channel channel)
    {
        var scaled = (Int128)channel.Elapsed * channel.Divider * SimulatedChip.TicksPerSecond;
        return channel.StartTick + (long)((scaled + channel.ApbHertz / 2) / channel.ApbHertz);
    }

    /// <summary>Whether the CPU may read or write the RAM now: through APB_CONF's APB_FIFO_MASK (the run stops without).</summary>
    private bool RamAccess(uint offset, string what)
    {
        if ((_apbConf & FifoMask) != 0)
        {
            return true;
        }

        _fail(string.Create(CultureInfo.InvariantCulture, $"the program {what} the RMT's RAM at 0x{Base + offset:x8} with " +
            $"APB_CONF's APB_FIFO_MASK clear: the RAM is the CPU's only with it set (ESP-IDF's " +
            $"rmt_ll_enable_mem_access_nonfifo); chipsim's RMT has no FIFO"));
        return false;
    }

    private void Unknown(uint offset, string what) =>
        _fail(string.Create(CultureInfo.InvariantCulture, $"the program {what} the RMT's register at " +
            $"0x{Base + offset:x8}, which chipsim's RMT does not model (the FIFO, the status registers and the date are " +
            $"not; ChipSharp's runtime uses CONF0, CONF1, TX_LIM, INT_RAW, INT_CLR, APB_CONF and the RAM)"));

    private sealed class Channel(int number)
    {
        public int Number { get; } = number;

        /// <summary>Whether the transmitter sends; the level it drives meanwhile.</summary>
        public bool Sending { get; set; }

        public bool High { get; set; }

        /// <summary>Bumped when a transmission starts or the RMT is reset: the events of one before do nothing.</summary>
        public int Version { get; set; }

        /// <summary>The read address, in words from the channel's first; the words sent since the start.</summary>
        public int ReadIndex { get; set; }

        public long Sent { get; set; }

        /// <summary>The transmission's memory (its first word in the RAM and its words), clock and start, latched at TX_START.</summary>
        public int First { get; set; }

        public int Size { get; set; }

        public int Divider { get; set; }

        public long ApbHertz { get; set; }

        public long StartTick { get; set; }

        /// <summary>The RMT ticks from the start to the end of the entry being sent.</summary>
        public long Elapsed { get; set; }

        /// <summary>The word being sent, as the transmitter read it.</summary>
        public uint Word { get; set; }
    }
}
