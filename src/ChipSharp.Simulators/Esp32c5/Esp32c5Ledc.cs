namespace ChipSharp.Simulators.Esp32c5;

/// <summary>
/// Where an LEDC of the C5's generation keeps what <see cref="Esp32c5Ledc"/> models: its channels (0x14 apart from 0), its
/// timers' CONF registers (8 apart from 0xA0) and their fields, the bits of a channel's DUTY, the counter's widest
/// resolution, and whether a duty of 100% (2^DUTY_RES) is broken at that widest resolution. The ESP32-C5's (TIMER_DUTY_RES
/// 0-4, CLK_DIV_TIMER 5-22, PAUSE 23, RST 24, PARA_UP 26; 6 channels; 20 bits, SOC_LEDC_TIMER_BIT_WIDTH) and the ESP32-S3's
/// (DUTY_RES 0-3, CLK_DIV 4-21, PAUSE 22, RST 23, PARA_UP 25; 8 channels; 14 bits, whose 100% is broken: ESP-IDF's ledc.c,
/// "On ESP32, ESP32S2, ESP32S3, ... due to a hardware bug, 100% duty cycle (i.e. 2**duty_res) is not reachable when the
/// binded timer selects the maximum duty resolution"; the C5 is not in its list): their SVDs and soc_caps.h.
/// </summary>
internal sealed record LedcLayout(int Channels, uint BitsMask, int DividerShift, int PauseBit, int ResetBit, int ParaUpBit,
    uint DutyMask, int WidestBits, bool FullDutyBrokenAtWidest, string ChipName)
{
    /// <summary>The ESP32-C5's LEDC.</summary>
    public static LedcLayout Esp32c5 { get; } = new(6, 0x1F, 5, 23, 24, 26, 0x1FFFFFF, 20, false, "ESP32-C5");

    /// <summary>The ESP32-C6's LEDC: the C5's timers, channels and 20 bits (soc_caps.h SOC_LEDC_TIMER_BIT_WIDTH 20, 6 channels).</summary>
    public static LedcLayout Esp32c6 { get; } = new(6, 0x1F, 5, 23, 24, 26, 0x1FFFFFF, 20, false, "ESP32-C6");

    /// <summary>The ESP32-S3's LEDC.</summary>
    public static LedcLayout Esp32s3 { get; } = new(8, 0xF, 4, 22, 23, 25, 0x7FFFF, 14, true, "ESP32-S3");

    /// <summary>
    /// The ESP32-C3's LEDC: the S3's timers and fields with 6 channels (its SVD; soc_caps.h SOC_LEDC_CHANNEL_NUM 6,
    /// SOC_LEDC_TIMER_BIT_WIDTH 14), and its 100% broken at 14 bits too (ESP-IDF's ledc.c names the C3).
    /// </summary>
    public static LedcLayout Esp32c3 { get; } = new(6, 0xF, 4, 22, 23, 25, 0x7FFFF, 14, true, "ESP32-C3");
}

/// <summary>
/// The ESP32-C5's LED PWM controller (LEDC at 0x6000_7000; TRM chapter 26, behaviour as ESP-IDF's ledc_ll.h and ledc.c
/// drive it), as strict as the TRM says the hardware is: 4 timers that count the crystal (PCR_LEDC_SCLK_CONF: XTAL)
/// divided by CLK_DIV (Q10.8) from 0 to 2^DUTY_RES - 1 and wrap (overflow), and 6 channels that make a signal from their
/// timer's count: high from the count HPOINT for DUTY counts (DUTY has 4 fractional bits more, not dithered here), low
/// for the rest of the period, high all the time at 2^DUTY_RES (but where <see cref="LedcLayout.FullDutyBrokenAtWidest"/>
/// says that is broken at the widest resolution: low, with a line that says why), their idle level (IDLE_LV) while their
/// signal is off.
/// <para>
/// What is latched when (the TRM's 26.3.2, "To change the overflow value at runtime, first set the LEDC_TIMERx_DUTY_RES
/// field, and then set the LEDC_TIMERx_PARA_UP field. This will cause the newly configured values to take effect upon the
/// next overflow of the counter", and 26.3.3 for a channel): a timer counts with the DUTY_RES and CLK_DIV it has latched
/// (0 and 0 after reset: it does not count), and takes the fields it holds only when PARA_UP has been written, at its next
/// overflow, or at once while it is held in reset (RST, which holds the counter at 0, as it is after reset: no overflow
/// can come then, and ESP-IDF's ledc_timer_config sets PARA_UP with RST still set from reset). PAUSE stops the counter
/// where it is (and with it every overflow); RST holds it at 0 and its release starts a period. A channel takes TIMER_SEL,
/// SIG_OUT_EN, HPOINT and DUTY only when its PARA_UP has been written, at the next overflow of the timer it has latched
/// (its own comparator's: a channel whose timer is paused or held never takes them); IDLE_LV at once. A timer counts while
/// it is neither paused nor held and the LEDC's clocks are on. The periods start at exact times (no rounding carried
/// from one to the next).
/// </para>
/// A channel's signal goes to a pin through the GPIO matrix as the output signal with the channel's number (0 to 5):
/// <see cref="Esp32c5Gpio"/> asks <see cref="Level"/> and is told by <see cref="Changed"/> when it changes, and measures
/// the pin's edges as PWM. The ESP32-S3's LEDC is the same but for its <see cref="LedcLayout"/> (8 channels, its timers'
/// fields, 14 bits) and its clock (<see cref="SourceHertz"/>); its channel n's signal is the GPIO matrix's 73 + n there.
/// </summary>
internal sealed class Esp32c5Ledc
{
    private const int Timers = 4;
    private const uint ChannelStride = 0x14, TimerBase = 0xA0;
    private const uint SigOutEn = 1 << 2, IdleLv = 1 << 3, ChannelParaUp = 1 << 4, DutyStart = 1u << 31;

    private readonly SimulatedChip _chip;
    private readonly LedcLayout _layout;
    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Timer[] _timers;
    private readonly Channel[] _channels;

    public Esp32c5Ledc(SimulatedChip chip, LedcLayout? layout = null)
    {
        _chip = chip;
        _layout = layout ?? LedcLayout.Esp32c5;
        _timers = [.. Enumerable.Range(0, Timers).Select(n => new Timer(n))];
        _channels = [.. Enumerable.Range(0, _layout.Channels).Select(n => new Channel(n))];
    }

    private uint Pause => 1u << _layout.PauseBit;

    private uint Rst => 1u << _layout.ResetBit;

    private uint TimerParaUp => 1u << _layout.ParaUpBit;

    /// <summary>Called when the level of a channel's signal has changed, with the channel's number.</summary>
    public Action<int>? Changed { get; set; }

    /// <summary>Whether the LEDC's register and function clocks are on (PCR_LEDC_CONF and PCR_LEDC_SCLK_CONF).</summary>
    public Func<bool> ClocksOn { get; set; } = () => true;

    /// <summary>The timers' clock in hertz: the C5's crystal; the S3's LEDC_CONF's choice.</summary>
    public Func<double> SourceHertz { get; set; } = () => Esp32c5Map.XtalHz;

    /// <summary>The ticks of one period of the timer a channel is on, for the meter that measures its pin.</summary>
    public long PeriodTicks(int channel) => Math.Max(1, (long)Math.Round(PeriodOf(_timers[_channels[channel].Timer])));

    /// <summary>What a register holds (the S3's clock selection reads LEDC_CONF here).</summary>
    public uint Register(uint offset) => _registers.GetValueOrDefault(offset);

    /// <summary>The LEDC's reset (the S3's SYSTEM_PERIP_RST_EN0 bit): every register as after start-up, every signal low.</summary>
    public void Reset()
    {
        _registers.Clear();
        foreach (var timer in _timers)
        {
            timer.Version++;
            timer.Bits = 0;
            timer.Divider = 0;
            timer.Pending = false;
            timer.Paused = false;
            timer.Held = true;
            timer.Running = false;
            timer.Fraction = 0;
        }

        foreach (var channel in _channels)
        {
            channel.Version++;
            channel.Timer = 0;
            channel.SignalOn = false;
            channel.Idle = false;
            channel.Hpoint = 0;
            channel.Duty = 0;
            channel.Pending = false;
            Set(channel, false);
        }
    }

    /// <summary>The LEDC's clocks (or its clock source) may have changed: each timer counts, or stops, as they say now.</summary>
    public void ClocksChanged()
    {
        foreach (var timer in _timers)
        {
            Reevaluate(timer);
        }
    }

    /// <summary>The level of a channel's signal now.</summary>
    public bool Level(int channel) => _channels[channel].High;

    public uint Read(uint offset)
    {
        if (offset < ChannelStride * (uint)_channels.Length)
        {
            var value = _registers.GetValueOrDefault(offset);
            return (offset % ChannelStride) switch
            {
                0x00 => value & ~ChannelParaUp, // PARA_UP clears when written
                0x0C => value & ~DutyStart,
                _ => value,
            };
        }

        if (TimerOf(offset) is { } timer)
        {
            // RST is set after reset; PARA_UP reads 1 until the timer has taken its fields (ESP-IDF's C5 ledc_ll.h: "we
            // don't wait for the bit gets cleared since it can take quite long depends on the pwm frequency")
            var value = _registers.GetValueOrDefault(offset, Rst) & ~TimerParaUp;
            return value | (timer.Pending ? TimerParaUp : 0);
        }

        return _registers.GetValueOrDefault(offset);
    }

    public void Write(uint offset, uint value)
    {
        if (offset < ChannelStride * (uint)_channels.Length)
        {
            _registers[offset] = value;
            if (offset % ChannelStride == 0x00)
            {
                WriteConf0(_channels[(int)(offset / ChannelStride)], value);
            }

            return;
        }

        if (TimerOf(offset) is { } timer)
        {
            _registers[offset] = value & ~TimerParaUp;
            WriteTimer(timer, value);
            return;
        }

        _registers[offset] = value;
        ClocksChanged(); // LEDC_CONF's clock source, among others
    }

    private Timer? TimerOf(uint offset) =>
        offset is >= TimerBase and < TimerBase + 8 * Timers && (offset - TimerBase) % 8 == 0 ? _timers[(offset - TimerBase) / 8] : null;

    private void WriteConf0(Channel channel, uint value)
    {
        channel.Idle = (value & IdleLv) != 0; // at once
        if ((value & ChannelParaUp) != 0)
        {
            channel.Pending = true; // TIMER_SEL, SIG_OUT_EN, HPOINT and DUTY at the next overflow of the latched timer
        }

        if (!channel.SignalOn)
        {
            Set(channel, channel.Idle);
        }
    }

    private void WriteTimer(Timer timer, uint value)
    {
        timer.Paused = (value & Pause) != 0;
        timer.Held = (value & Rst) != 0;
        if ((value & TimerParaUp) != 0)
        {
            timer.Pending = true;
        }

        if (timer.Held)
        {
            // held at 0: no overflow can come, so the fields asked for are taken now
            if (timer.Pending)
            {
                Latch(timer);
            }

            timer.Fraction = 0;
        }

        Reevaluate(timer);
    }

    /// <summary>The timer takes the DUTY_RES and CLK_DIV its register holds.</summary>
    private void Latch(Timer timer)
    {
        var conf = _registers.GetValueOrDefault(TimerBase + 8 * (uint)timer.Number, Rst);
        timer.Bits = (int)(conf & _layout.BitsMask);
        timer.Divider = (conf >> _layout.DividerShift) & 0x3FFFF;
        timer.Pending = false;
    }

    private bool Counts(Timer timer) =>
        !timer.Paused && !timer.Held && timer.Divider != 0 && ClocksOn() && SourceHertz() > 0;

    /// <summary>Starts the timer's counter (from where it stopped: 0 after a reset) or stops it, as it now counts or not.</summary>
    private void Reevaluate(Timer timer)
    {
        var counts = Counts(timer);
        if (counts == timer.Running)
        {
            if (!counts && timer.Held)
            {
                HoldChannels(timer); // the counter at 0
            }

            return;
        }

        var version = ++timer.Version;
        var now = (double)_chip.Ticks;
        if (!counts)
        {
            var period = PeriodOf(timer);
            timer.Fraction = timer.Held || period <= 0 ? 0 : Math.Clamp((now - timer.Start) / period, 0, 1);
            timer.Running = false;
            HoldChannels(timer);
            return;
        }

        timer.Running = true;
        var length = PeriodOf(timer);
        timer.Start = now - timer.Fraction * length;
        foreach (var channel in ChannelsOn(timer))
        {
            Waveform(channel, timer);
        }

        Schedule(timer.Start + length, () => Overflow(timer, version));
    }

    /// <summary>The counter stopped: the channels on it keep their levels, at their next edge no more (at 0 when held).</summary>
    private void HoldChannels(Timer timer)
    {
        foreach (var channel in ChannelsOn(timer))
        {
            channel.Version++;
            if (timer.Held)
            {
                Set(channel, LevelAt(channel, timer, 0));
            }
        }
    }

    /// <summary>The counter overflows: the timer's fields (with PARA_UP), the channels' (with theirs), then the next period.</summary>
    private void Overflow(Timer timer, int version)
    {
        if (version != timer.Version)
        {
            return;
        }

        timer.Start += PeriodOf(timer);
        if (timer.Pending)
        {
            Latch(timer);
        }

        foreach (var channel in ChannelsOn(timer).ToList())
        {
            if (channel.Pending)
            {
                TakeChannel(channel, timer);
            }
        }

        if (!Counts(timer))
        {
            timer.Fraction = 0;
            timer.Running = false;
            timer.Version++;
            HoldChannels(timer);
            return;
        }

        foreach (var channel in ChannelsOn(timer))
        {
            Waveform(channel, timer);
        }

        Schedule(timer.Start + PeriodOf(timer), () => Overflow(timer, version));
    }

    /// <summary>The channel takes its TIMER_SEL, SIG_OUT_EN, HPOINT and DUTY (at an overflow of its timer).</summary>
    private void TakeChannel(Channel channel, Timer timer)
    {
        var baseOffset = (uint)channel.Number * ChannelStride;
        var conf0 = _registers.GetValueOrDefault(baseOffset);
        channel.Pending = false;
        channel.SignalOn = (conf0 & SigOutEn) != 0;
        channel.Hpoint = _registers.GetValueOrDefault(baseOffset + 0x04) & 0xFFFFF;
        channel.Duty = (_registers.GetValueOrDefault(baseOffset + 0x08) & _layout.DutyMask) >> 4;
        channel.Version++;
        var selected = (int)(conf0 & 3);
        if (selected != timer.Number)
        {
            channel.Timer = selected;
            var other = _timers[selected];
            if (other.Running)
            {
                Waveform(channel, other); // the rest of the period it is in
            }
            else
            {
                Set(channel, other.Held ? LevelAt(channel, other, 0) : channel.High);
            }
        }
    }

    private IEnumerable<Channel> ChannelsOn(Timer timer) => _channels.Where(channel => channel.Timer == timer.Number);

    /// <summary>The duty a channel's comparator makes, in counts: at the S3's widest resolution, 2^bits is broken (none).</summary>
    private long EffectiveDuty(Channel channel, Timer timer)
    {
        var counts = 1L << timer.Bits;
        if (_layout.FullDutyBrokenAtWidest && timer.Bits == _layout.WidestBits && channel.Duty >= counts)
        {
            if (!channel.BrokenPrinted)
            {
                channel.BrokenPrinted = true;
                _chip.Print($"LEDC channel {channel.Number}: a duty of 2^{timer.Bits} at the timer's widest resolution, " +
                    $"{timer.Bits} bits, which the {_layout.ChipName} cannot make (ESP-IDF's ledc.c: 100% duty is not " +
                    "reachable at the maximum duty resolution, a hardware bug): the signal stays low");
            }

            return 0;
        }

        return channel.Duty;
    }

    /// <summary>The channel's level at <paramref name="count"/> of its timer's period.</summary>
    private bool LevelAt(Channel channel, Timer timer, double count)
    {
        if (!channel.SignalOn)
        {
            return channel.Idle;
        }

        var counts = 1L << timer.Bits;
        var duty = EffectiveDuty(channel, timer);
        if (duty <= 0)
        {
            return false;
        }

        if (duty >= counts)
        {
            return true;
        }

        var rise = Math.Min(channel.Hpoint, counts);
        var fall = Math.Min(channel.Hpoint + duty, counts);
        return count >= rise && count < fall;
    }

    /// <summary>The channel's waveform for the rest of its timer's period: its level now, and its edges still to come.</summary>
    private void Waveform(Channel channel, Timer timer)
    {
        var version = ++channel.Version;
        var length = PeriodOf(timer);
        var counts = 1L << timer.Bits;
        var now = (double)_chip.Ticks;
        var at = length <= 0 ? 0 : (now - timer.Start) * counts / length;
        Set(channel, LevelAt(channel, timer, at));
        if (!channel.SignalOn)
        {
            return;
        }

        var duty = EffectiveDuty(channel, timer);
        if (duty <= 0 || duty >= counts)
        {
            return;
        }

        var rise = timer.Start + length * Math.Min(channel.Hpoint, counts) / counts;
        var fall = timer.Start + length * Math.Min(channel.Hpoint + duty, counts) / counts;
        if (rise > now)
        {
            Schedule(rise, () =>
            {
                if (version == channel.Version)
                {
                    Set(channel, true);
                }
            });
        }

        if (fall > now && fall < timer.Start + length)
        {
            Schedule(fall, () =>
            {
                if (version == channel.Version)
                {
                    Set(channel, false);
                }
            });
        }
    }

    private void Schedule(double tick, Action action) => _chip.At(Math.Max(_chip.Ticks, (long)Math.Round(tick)), action);

    private void Set(Channel channel, bool high)
    {
        if (channel.High != high)
        {
            channel.High = high;
            Changed?.Invoke(channel.Number);
        }
    }

    /// <summary>A timer's period in ticks of 16 MHz (exact): 2^bits counts of divider/256 cycles of the source.</summary>
    private double PeriodOf(Timer timer) =>
        (double)(1L << timer.Bits) * timer.Divider / 256 * SimulatedChip.TicksPerSecond / Math.Max(1, SourceHertz());

    private sealed class Timer(int number)
    {
        public int Number { get; } = number;

        /// <summary>The resolution and divider the counter uses (latched).</summary>
        public int Bits { get; set; }

        public uint Divider { get; set; }

        /// <summary>PARA_UP was written: the register's fields are taken at the next overflow.</summary>
        public bool Pending { get; set; }

        public bool Paused { get; set; }

        /// <summary>RST: the counter held at 0 (as after reset).</summary>
        public bool Held { get; set; } = true;

        public bool Running { get; set; }

        /// <summary>The tick (exact) the counter's period began.</summary>
        public double Start { get; set; }

        /// <summary>How far into its period a stopped counter is, 0 to 1.</summary>
        public double Fraction { get; set; }

        public int Version { get; set; }
    }

    private sealed class Channel(int number)
    {
        public int Number { get; } = number;

        /// <summary>What the channel uses (latched at an overflow of its timer).</summary>
        public int Timer { get; set; }

        public bool SignalOn { get; set; }

        public long Hpoint { get; set; }

        public long Duty { get; set; }

        /// <summary>IDLE_LV, at once.</summary>
        public bool Idle { get; set; }

        /// <summary>PARA_UP was written: TIMER_SEL, SIG_OUT_EN, HPOINT and DUTY are taken at the next overflow.</summary>
        public bool Pending { get; set; }

        public bool High { get; set; }

        public bool BrokenPrinted { get; set; }

        public int Version { get; set; }
    }
}
