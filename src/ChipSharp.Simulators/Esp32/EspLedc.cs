namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The ESP32's LED PWM controller (LEDC at 0x3FF5_9000; TRM v5, chapter 28; registers by the SVD) as chipsim's "esp32"
/// runs it: eight high-speed channels on four high-speed timers and eight low-speed channels on four low-speed timers, a
/// channel on a timer of its own group (CONF0's TIMER_SEL). A timer counts its clock (a high-speed one APB_CLK with
/// TICK_SEL 1, else REF_TICK's 1 MHz; a low-speed one SLOW_CLK with TICK_SEL 1, the APB with LEDC_CONF's APB_CLK_SEL or the
/// 8 MHz RC_FAST without, else REF_TICK) divided by CLK_DIV (Q10.8) from 0 to 2^DUTY_RES - 1 and wraps (28.2.2); it counts
/// while it is neither paused nor in reset. A high-speed timer takes a new divider and resolution at its next overflow
/// ("glitch-free"), a low-speed one only when its PARA_UP is written (28.2.2). A channel's output is high from the count
/// HPOINT for DUTY counts (DUTY's 4 fractional bits not dithered here), low for the rest of the period, high all the time
/// at 2^DUTY_RES or more (28.2.3), its idle level (CONF0's IDLE_LV) while its signal is off (SIG_OUT_EN 0). A new duty:
/// on a high-speed channel CONF1's DUTY_START takes HPOINT and DUTY; on a low-speed one CONF0's PARA_UP takes them (with
/// DUTY_START set as ESP-IDF sets both); the channel uses them from its timer's next period, and DUTY_START reads 1 until
/// the step of the fade that follows is done (DUTY_NUM x DUTY_CYCLE periods: the period after), then clears itself and
/// sets INT_RAW's DUTY_CHNG_END bit of the channel (28.2.4). The fade's steps themselves (DUTY_SCALE) are not modelled: a
/// duty holds its value. Channel n's signal is the GPIO matrix's output 71 + n (gpio_sig_map.h: LEDC_HS_SIG_OUT0_IDX 71,
/// LEDC_LS_SIG_OUT0_IDX 79): <see cref="EspGpio"/> asks <see cref="Level"/> for a pin that selects it and is told by
/// <see cref="Changed"/> when it changes, and measures the pin's edges as PWM.
/// </summary>
internal sealed class EspLedc(SimulatedChip chip, Func<long> apbHertz)
{
    /// <summary>The GPIO matrix's output signal of channel 0 (LEDC_HS_SIG_OUT0_IDX); channel n's is 71 + n.</summary>
    public const int FirstSignal = 71;

    public const int Channels = 16;

    private const int Timers = 8;
    private const uint ChannelStride = 0x14, TimerBase = 0x140, IntRaw = 0x180, IntSt = 0x184, IntEna = 0x188, IntClr = 0x18C,
        Conf = 0x190;
    private const uint SigOutEn = 1 << 2, IdleLv = 1 << 3, ChannelParaUp = 1 << 4, DutyStart = 1u << 31;
    private const uint TimerPause = 1 << 23, TimerRst = 1 << 24, TickSel = 1 << 25, TimerParaUp = 1 << 26;

    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Timer[] _timers = [.. Enumerable.Range(0, Timers).Select(n => new Timer(n))];
    private readonly Channel[] _channels = [.. Enumerable.Range(0, Channels).Select(n => new Channel(n))];
    private uint _raw;

    /// <summary>Called when the level of a channel's signal has changed, with the channel's number.</summary>
    public Action<int>? Changed { get; set; }

    /// <summary>The level of a channel's signal now.</summary>
    public bool Level(int channel) => _channels[channel].High;

    /// <summary>The ticks of one period of the timer a channel is on, for the meter that measures its pin.</summary>
    public long PeriodTicks(int channel) => Math.Max(1, _timers[TimerOf(_channels[channel])].PeriodTicks(this));

    /// <summary>The LEDC's reset (DPORT_PERIP_RST_EN's LEDC bit): every register as after start-up, every signal low.</summary>
    public void Reset()
    {
        _registers.Clear();
        _raw = 0;
        foreach (var timer in _timers)
        {
            timer.Version++;
            timer.Active = default;
            timer.Running = false;
        }

        foreach (var channel in _channels)
        {
            channel.Version++;
            channel.Pending = null;
            channel.Duty = (0, 0);
            channel.StartPeriods = 0;
            Set(channel, false);
        }
    }

    public uint Read(uint offset)
    {
        if (offset < ChannelStride * Channels)
        {
            var channel = _channels[offset / ChannelStride];
            var value = _registers.GetValueOrDefault(offset, offset % ChannelStride == 0x0C ? 0x4000_0000u : 0u);
            return (offset % ChannelStride) switch
            {
                0x00 => value & ~ChannelParaUp, // PARA_UP clears when taken
                0x0C => (value & ~DutyStart) | (channel.StartPeriods > 0 ? DutyStart : 0),
                0x10 => (uint)channel.Duty.Counts << 4, // DUTY_R
                _ => value,
            };
        }

        if (offset is >= TimerBase and < TimerBase + 8 * Timers)
        {
            var timer = _timers[(offset - TimerBase) / 8];
            return (offset - TimerBase) % 8 == 0
                ? _registers.GetValueOrDefault(offset, TimerRst) & ~TimerParaUp
                : (uint)timer.Count(this);
        }

        return offset switch
        {
            IntRaw => _raw,
            IntSt => _raw & _registers.GetValueOrDefault(IntEna),
            _ => _registers.GetValueOrDefault(offset),
        };
    }

    public void Write(uint offset, uint value)
    {
        if (offset < ChannelStride * Channels)
        {
            WriteChannel(_channels[offset / ChannelStride], offset % ChannelStride, value);
            return;
        }

        if (offset is >= TimerBase and < TimerBase + 8 * Timers)
        {
            if ((offset - TimerBase) % 8 == 0)
            {
                WriteTimer(_timers[(offset - TimerBase) / 8], value);
            }

            return;
        }

        if (offset == IntClr)
        {
            _raw &= ~value;
            return;
        }

        _registers[offset] = value;
        if (offset == Conf)
        {
            foreach (var timer in _timers)
            {
                Refresh(timer);
            }
        }
    }

    private void WriteChannel(Channel channel, uint register, uint value)
    {
        var baseOffset = (uint)channel.Number * ChannelStride;
        var lowSpeed = channel.Number >= 8;
        _registers[baseOffset + register] = value & (register == 0x00 ? 0x1Fu : 0xFFFF_FFFFu);
        switch (register)
        {
            case 0x00:
                if (lowSpeed && (value & ChannelParaUp) != 0 && (_registers.GetValueOrDefault(baseOffset + 0x0C) & DutyStart) != 0)
                {
                    Take(channel);
                }

                RefreshChannel(channel);
                break;
            case 0x0C:
                if (!lowSpeed && (value & DutyStart) != 0)
                {
                    Take(channel);
                }

                break;
        }
    }

    /// <summary>The channel takes its HPOINT and DUTY, which it uses from its timer's next period (DUTY_START set until then).</summary>
    private void Take(Channel channel)
    {
        var baseOffset = (uint)channel.Number * ChannelStride;
        channel.Pending = ((int)(_registers.GetValueOrDefault(baseOffset + 0x04) & 0xF_FFFF),
            (int)((_registers.GetValueOrDefault(baseOffset + 0x08) >> 4) & 0x1F_FFFF));
        channel.StartPeriods = 2; // taken at the next period, the fade's one step done at the one after
        Refresh(_timers[TimerOf(channel)]);
    }

    private void WriteTimer(Timer timer, uint value)
    {
        var offset = TimerBase + 8 * (uint)timer.Number;
        var lowSpeed = timer.Number >= 4;
        _registers[offset] = value;
        var settings = new TimerSettings((int)(value & 0x1F), (value >> 5) & 0x3FFFF, (value & TickSel) != 0);
        if ((value & TimerRst) != 0 || !timer.Running)
        {
            // held at 0, or not counting: a high-speed timer takes the settings at once; a low-speed one at PARA_UP
            if (!lowSpeed || (value & TimerParaUp) != 0)
            {
                timer.Active = settings;
            }
        }
        else if (lowSpeed && (value & TimerParaUp) != 0)
        {
            timer.Active = settings;
        }
        else if (!lowSpeed)
        {
            timer.Pending = settings; // at the next overflow
        }

        Refresh(timer);
    }

    private int TimerOf(Channel channel) =>
        (channel.Number >= 8 ? 4 : 0) + (int)(_registers.GetValueOrDefault((uint)channel.Number * ChannelStride) & 3);

    /// <summary>The ticks of the timer's clock source a second.</summary>
    private double ClockHertz(Timer timer)
    {
        if (!timer.Active.ApbSource)
        {
            return 1_000_000; // REF_TICK
        }

        if (timer.Number < 4)
        {
            return apbHertz();
        }

        return (_registers.GetValueOrDefault(Conf) & 1) != 0 ? apbHertz() : 8_000_000;
    }

    /// <summary>Starts the timer's periods when it counts (from now), or stops them when it does not.</summary>
    private void Refresh(Timer timer)
    {
        var conf = _registers.GetValueOrDefault(TimerBase + 8 * (uint)timer.Number, TimerRst);
        var counting = (conf & (TimerPause | TimerRst)) == 0 && timer.Active.Divider >= 256 && ClocksOn();
        if (counting == timer.Running)
        {
            return;
        }

        timer.Running = counting;
        var version = ++timer.Version;
        if (counting)
        {
            timer.Start = chip.Ticks;
            Period(timer, version);
        }
        else
        {
            foreach (var channel in _channels.Where(c => TimerOf(c) == timer.Number))
            {
                channel.Version++;
                RefreshChannel(channel);
            }
        }
    }

    /// <summary>Whether the LEDC's clock is on (DPORT's LEDC_CLK_EN): its timers count only then.</summary>
    public Func<bool> ClocksOn { get; set; } = () => true;

    /// <summary>
    /// A period of the timer starts (at <see cref="Timer.Start"/>, exact: the event that runs this may come a little after
    /// it, when the CPU's instruction ends, and the periods do not carry that on): its pending settings, then each of its
    /// channels' period.
    /// </summary>
    private void Period(Timer timer, int version)
    {
        if (version != timer.Version)
        {
            return;
        }

        if (timer.Pending is { } pending)
        {
            timer.Active = pending;
            timer.Pending = null;
        }

        var start = timer.Start;
        var period = Math.Max(1, timer.PeriodExact(this));
        var counts = 1L << timer.Active.Bits;
        foreach (var channel in _channels.Where(c => TimerOf(c) == timer.Number))
        {
            ChannelPeriod(channel, timer, start, period, counts);
        }

        timer.Epoch = (long)Math.Round(start);
        timer.Start = start + period;
        chip.At(Math.Max(chip.Ticks, (long)Math.Round(timer.Start)), () => Period(timer, version));
    }

    private void ChannelPeriod(Channel channel, Timer timer, double periodStart, double period, long counts)
    {
        if (channel.StartPeriods > 0)
        {
            if (channel.Pending is { } duty && channel.StartPeriods == 2)
            {
                channel.Duty = duty;
                channel.Pending = null;
            }

            if (--channel.StartPeriods == 0)
            {
                _raw |= 1u << (channel.Number + 8); // DUTY_CHNG_END_HSCHn (8-15), _LSCHn (16-23)
            }
        }

        var version = ++channel.Version;
        var conf0 = _registers.GetValueOrDefault((uint)channel.Number * ChannelStride);
        if ((conf0 & SigOutEn) == 0)
        {
            Set(channel, (conf0 & IdleLv) != 0);
            return;
        }

        var (hpoint, dutyCounts) = channel.Duty;
        if (dutyCounts >= counts)
        {
            Set(channel, true);
            return;
        }

        if (dutyCounts <= 0)
        {
            Set(channel, false);
            return;
        }

        var start = (long)Math.Round(periodStart);
        var rise = (long)Math.Round(periodStart + period * Math.Min(hpoint, counts) / counts);
        var fall = (long)Math.Round(periodStart + period * Math.Min(hpoint + dutyCounts, counts) / counts);
        if (rise <= Math.Max(start, chip.Ticks))
        {
            Set(channel, true);
        }
        else
        {
            Set(channel, false);
            chip.At(rise, () =>
            {
                if (version == channel.Version)
                {
                    Set(channel, true);
                }
            });
        }

        if (fall < (long)Math.Round(periodStart + period))
        {
            chip.At(Math.Max(chip.Ticks, fall), () =>
            {
                if (version == channel.Version)
                {
                    Set(channel, false);
                }
            });
        }
    }

    /// <summary>A channel whose signal was turned off (or on) between periods: its idle level now, or its waveform from the next period.</summary>
    private void RefreshChannel(Channel channel)
    {
        var conf0 = _registers.GetValueOrDefault((uint)channel.Number * ChannelStride);
        if ((conf0 & SigOutEn) == 0 || !_timers[TimerOf(channel)].Running)
        {
            channel.Version++;
            Set(channel, (conf0 & SigOutEn) == 0 ? (conf0 & IdleLv) != 0 : channel.High);
        }
    }

    private void Set(Channel channel, bool high)
    {
        if (channel.High != high)
        {
            channel.High = high;
            Changed?.Invoke(channel.Number);
        }
    }

    private readonly record struct TimerSettings(int Bits, uint Divider, bool ApbSource);

    private sealed class Timer(int number)
    {
        public int Number { get; } = number;

        public TimerSettings Active { get; set; }

        public TimerSettings? Pending { get; set; }

        public bool Running { get; set; }

        public int Version { get; set; }

        public long Epoch { get; set; }

        /// <summary>The tick (exact) the next period starts at.</summary>
        public double Start { get; set; }

        /// <summary>The period in ticks of 16 MHz: 2^bits counts of divider/256 clock cycles.</summary>
        public long PeriodTicks(EspLedc ledc) => (long)Math.Round(PeriodExact(ledc));

        /// <summary>The period in ticks of 16 MHz, exact.</summary>
        public double PeriodExact(EspLedc ledc) => (double)(1L << Active.Bits) * Active.Divider / 256 *
            SimulatedChip.TicksPerSecond / ledc.ClockHertz(this);

        /// <summary>LEDC_xSTIMERn_VALUE: the count now.</summary>
        public long Count(EspLedc ledc)
        {
            var period = PeriodTicks(ledc);
            return !Running || period <= 0 ? 0 : (ledc.Now - Epoch) * (1L << Active.Bits) / period % (1L << Active.Bits);
        }
    }

    private long Now => chip.Ticks;

    private sealed class Channel(int number)
    {
        public int Number { get; } = number;

        /// <summary>The HPOINT and duty (in counts) the channel uses, and the ones taken for its next period.</summary>
        public (int Hpoint, int Counts) Duty { get; set; }

        public (int Hpoint, int Counts)? Pending { get; set; }

        /// <summary>Period starts to come before DUTY_START clears: 2 when a duty was taken, 0 when none is going on.</summary>
        public int StartPeriods { get; set; }

        public bool High { get; set; }

        public int Version { get; set; }
    }
}
