namespace ChipSharp.Simulators.Esp32c5;

/// <summary>
/// Where an LEDC of the C5's generation keeps what <see cref="Esp32c5Ledc"/> models: its channels (0x14 apart from 0), its
/// timers' CONF registers (8 apart from 0xA0) and their fields, the bits of a channel's DUTY. The ESP32-C5's
/// (TIMER_DUTY_RES 0-4, CLK_DIV_TIMER 5-22, PAUSE 23, RST 24, PARA_UP 26; 6 channels) and the ESP32-S3's (DUTY_RES 0-3,
/// CLK_DIV 4-21, PAUSE 22, RST 23, PARA_UP 25; 8 channels): their SVDs.
/// </summary>
internal sealed record LedcLayout(int Channels, uint BitsMask, int DividerShift, int PauseBit, int ResetBit, int ParaUpBit,
    uint DutyMask)
{
    /// <summary>The ESP32-C5's LEDC.</summary>
    public static LedcLayout Esp32c5 { get; } = new(6, 0x1F, 5, 23, 24, 26, 0x1FFFFFF);

    /// <summary>The ESP32-S3's LEDC.</summary>
    public static LedcLayout Esp32s3 { get; } = new(8, 0xF, 4, 22, 23, 25, 0x7FFFF);
}

/// <summary>
/// The ESP32-C5's LED PWM controller (LEDC at 0x6000_7000; TRM chapter 26, behaviour as ESP-IDF's ledc_ll.h and ledc.c
/// drive it): 4 timers that count the crystal (PCR_LEDC_SCLK_CONF: XTAL) divided by CLK_DIV (Q10.8) from 0 to 2^DUTY_RES
/// and wrap, and 6 channels that make a signal from a timer's count: high from the count 0 (HPOINT) for DUTY counts
/// (a channel's DUTY register has 4 fractional bits more), low for the rest of the period, high all the time at
/// 2^DUTY_RES, low at 0 or while the channel's signal is off (SIG_OUT_EN 0: its idle level). A new duty (PARA_UP) takes
/// effect at the start of the next period, and a timer's DUTY_RES and CLK_DIV (its PARA_UP) from its next period on; a
/// timer counts while it is not paused and the LEDC's clocks are on. A channel's signal goes to a pin through the GPIO
/// matrix as the output signal with the channel's number (0 to 5): <see cref="Esp32c5Gpio"/> asks <see cref="Level"/> and
/// is told by <see cref="Changed"/> when it changes, and measures the pin's edges as PWM. The ESP32-S3's LEDC is the same
/// but for its <see cref="LedcLayout"/> (8 channels, its timers' fields) and its clock (<see cref="SourceHertz"/>); its
/// channel n's signal is the GPIO matrix's 73 + n there.
/// </summary>
internal sealed class Esp32c5Ledc(SimulatedChip chip, LedcLayout? layout = null)
{
    private const int Timers = 4;
    private const uint ChannelStride = 0x14, TimerBase = 0xA0;

    private readonly LedcLayout _layout = layout ?? LedcLayout.Esp32c5;
    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Timer[] _timers = [.. Enumerable.Range(0, Timers).Select(_ => new Timer())];
    private readonly Channel[] _channels =
        [.. Enumerable.Range(0, (layout ?? LedcLayout.Esp32c5).Channels).Select(_ => new Channel())];

    private int Channels => _layout.Channels;

    /// <summary>Called when the level of a channel's signal has changed, with the channel's number.</summary>
    public Action<int>? Changed { get; set; }

    /// <summary>Whether the LEDC's register and function clocks are on (PCR_LEDC_CONF and PCR_LEDC_SCLK_CONF).</summary>
    public Func<bool> ClocksOn { get; set; } = () => true;

    /// <summary>The timers' clock in hertz: the C5's crystal; the S3's LEDC_CONF's choice.</summary>
    public Func<double> SourceHertz { get; set; } = () => Esp32c5Map.XtalHz;

    /// <summary>The ticks of one period of the timer a channel is on, for the meter that measures its pin.</summary>
    public long PeriodTicks(int channel) => Math.Max(1, PeriodOf(_timers[_channels[channel].Timer]));

    /// <summary>What a register holds (the S3's clock selection reads LEDC_CONF here).</summary>
    public uint Register(uint offset) => _registers.GetValueOrDefault(offset);

    /// <summary>The LEDC's reset (the S3's SYSTEM_PERIP_RST_EN0 bit): every register as after start-up, every signal low.</summary>
    public void Reset()
    {
        _registers.Clear();
        foreach (var timer in _timers)
        {
            timer.Bits = 0;
            timer.Divider = 0;
            timer.Paused = true;
        }

        for (var channel = 0; channel < Channels; channel++)
        {
            var state = _channels[channel];
            state.Version++;
            state.Running = false;
            state.SignalOn = false;
            state.Idle = false;
            state.PendingDuty = 0;
            Set(channel, false);
        }
    }

    /// <summary>The level of a channel's signal now.</summary>
    public bool Level(int channel) => _channels[channel].High;

    public uint Read(uint offset)
    {
        var value = _registers.GetValueOrDefault(offset);
        if (offset < ChannelStride * Channels)
        {
            return (offset % ChannelStride) switch
            {
                0x00 => value & ~(1u << 4), // PARA_UP clears when taken
                0x0C => value & ~(1u << 31), // DUTY_START too
                _ => value,
            };
        }

        return value;
    }

    public void Write(uint offset, uint value)
    {
        _registers[offset] = value;
        if (offset < ChannelStride * Channels)
        {
            var channel = (int)(offset / ChannelStride);
            if (offset % ChannelStride == 0x00)
            {
                var state = _channels[channel];
                state.Timer = (int)(value & 3);
                state.SignalOn = (value & 4) != 0;
                state.Idle = (value & 8) != 0;
                if ((value & (1u << 4)) != 0)
                {
                    state.PendingDuty = (_registers.GetValueOrDefault((uint)channel * ChannelStride + 0x08) & _layout.DutyMask) >> 4;
                    Refresh(channel);
                }
            }

            return;
        }

        if (offset is >= TimerBase and < TimerBase + 8 * Timers && (offset - TimerBase) % 8 == 0)
        {
            var timer = (int)((offset - TimerBase) / 8);
            var state = _timers[timer];
            var reset = 1u << _layout.ResetBit;
            state.Bits = (int)(value & _layout.BitsMask);
            state.Divider = (value >> _layout.DividerShift) & 0x3FFFF;
            state.Paused = (value & (1u << _layout.PauseBit)) != 0;
            if ((value & (reset | (1u << _layout.ParaUpBit))) != 0 || state.Paused)
            {
                for (var channel = 0; channel < Channels; channel++)
                {
                    if (_channels[channel].Timer == timer)
                    {
                        Refresh(channel, restart: (value & reset) != 0);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Starts a channel's waveform when its signal is on and its timer counts (from the next period boundary: now, for the
    /// first), or stops it (the signal at its idle level) when not; <paramref name="restart"/>: the timer was reset, so the
    /// periods start again now.
    /// </summary>
    private void Refresh(int channel, bool restart = false)
    {
        var state = _channels[channel];
        var timer = _timers[state.Timer];
        var counting = state.SignalOn && !timer.Paused && ClocksOn() && timer.Divider != 0 && SourceHertz() > 0;
        if (!counting)
        {
            state.Version++;
            state.Running = false;
            Set(channel, !state.SignalOn && state.Idle);
            return;
        }

        if (state.Running && !restart)
        {
            return;
        }

        var version = ++state.Version;
        state.Running = true;
        Period(channel, version, chip.Ticks);
    }

    /// <summary>One period of a channel, from <paramref name="start"/>: the pending duty taken, the signal high until the duty's counts have passed.</summary>
    private void Period(int channel, int version, long start)
    {
        var state = _channels[channel];
        if (version != state.Version)
        {
            return;
        }

        var timer = _timers[state.Timer];
        var period = Math.Max(1, PeriodOf(timer));
        var counts = 1L << timer.Bits;
        var duty = Math.Min(state.PendingDuty, counts);
        Set(channel, duty > 0);
        if (duty > 0 && duty < counts)
        {
            chip.At(start + (long)Math.Round((double)period * duty / counts), () =>
            {
                if (version == state.Version)
                {
                    Set(channel, false);
                }
            });
        }

        chip.At(start + period, () => Period(channel, version, start + period));
    }

    private void Set(int channel, bool high)
    {
        if (_channels[channel].High != high)
        {
            _channels[channel].High = high;
            Changed?.Invoke(channel);
        }
    }

    /// <summary>A timer's period in ticks of 16 MHz: 2^bits counts of divider/256 cycles of the source.</summary>
    private long PeriodOf(Timer timer) =>
        (long)Math.Round((double)(1L << timer.Bits) * timer.Divider / 256 * SimulatedChip.TicksPerSecond / Math.Max(1, SourceHertz()));

    private sealed class Timer
    {
        public int Bits { get; set; }

        public uint Divider { get; set; }

        public bool Paused { get; set; } = true;
    }

    private sealed class Channel
    {
        public int Timer { get; set; }

        public bool SignalOn { get; set; }

        public bool Idle { get; set; }

        public long PendingDuty { get; set; }

        public bool High { get; set; }

        public bool Running { get; set; }

        public int Version { get; set; }
    }
}
