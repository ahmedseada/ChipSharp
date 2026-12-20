namespace ChipSharp.Components;

/// <summary>
/// A select-pin analog multiplexer: many signals on one pin of the board, picked by number. The chip is a row of
/// switches between its channels and one common pin; 1 to 4 select pins say which one is on, so 2 to 16 channels reach
/// one analog input (or one digital pin) of the board. One driver for the whole family: the 74HC4051 and CD4051B (8
/// channels, 3 select pins), the CD74HC4067 and CD4067B (16 channels, 4 select pins), the 74HCT versions, and the dual
/// and triple 74HC4052 and 74HC4053 (CD4052B, CD4053B), each as two or three of these on the same pins:
/// <code>
/// // a CD74HC4067 breakout: SIG on A0 (pin 14), S0 to S3 on D2 to D5, EN on D6
/// var sensors = new AnalogMux(common: 14, s0: 2, s1: 3, s2: 4, s3: 5, enable: 6);
/// for (var channel = 0; channel &lt; sensors.Channels; channel++)
///     Console.WriteLine($"{channel}: {sensors.Read(channel)}");    // Adc.Read of the channel, 0 to 1023 on the Uno
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it works, as TI's function tables have it: S0 is the lowest bit of the channel's number, S1 the next and so on
/// (CD74HC4051 Table 7-1, S2 S1 S0 to A0..A7, SCHS122O; CD74HC4067 Table 4-1, S0 to S3 to channels 0 to 15, SCHS209D;
/// CD4051B Table 7-1, C B A, SCHS047O); while the enable (E, EN, INH: active low) is high, every switch is open. The
/// switches pass a signal either way, so the same chip reads 16 sensors into one ADC pin, or takes one output of the
/// board to one of 16 places. <see cref="Select"/> drives the enable high, writes the select pins, drives the enable low
/// again and waits for the switch to settle; so with an enable pin wired no other channel is ever connected while the
/// select pins change (the CD4067B's channels overlap for a moment when the address changes, SCHS052D 8.1.1; the HC
/// parts break before they make, SCHS122O 7.3). Without one (EN tied to GND) the chip is always on, channel 0 from the
/// start, and <see cref="Off"/> cannot open the switches.
/// </para>
/// <para>
/// The wait after a switch (<c>settleMicroseconds</c>, 5 by default) covers the switch turning on and the common pin
/// charging to the new channel's voltage. The switches turn on within at most 490 ns on a CD74HC4051 at VCC = 2 V
/// (SCHS122O 5.8; far less at 5 V), 450 ns on a CD74HC4067 at 2 V and 90 ns at 4.5 V (SCHS209D section 11), and 720 ns
/// on a CD4051B at VDD = 5 V (SCHS047O 5.5), the slowest. Then the common's capacitance (50 pF on the CD74HC4067,
/// section 13; 25 pF on the CD74HC4051, 5.9) charges through the source: from a 10 kOhm source, the most the ATmega328P's
/// ADC is made for (7810D 23.6.1), within one step of 10 bits in about seven time constants, some 4.2 us. A source of
/// lower impedance (a 10 kOhm potentiometer is at most 2.5 kOhm) needs less: give 1, or 0 for none at all; a slower one
/// more. The ADC's own sampling comes on top, inside <see cref="ChipSharp.Hardware.Adc.Read"/>.
/// </para>
/// <para>
/// 3.3 V or 5 V: power the mux from the board's own supply, 3.3 V on a Pico or an ESP32, 5 V on an Uno. A channel's
/// signal must stay between GND (VEE on the 4051, 4052 and 4053, which may go below GND) and the mux's VCC (CD74HC4067
/// section 7; SCHS122O 5.4), and the common goes straight to the board's pin, so a mux at 5 V lets 5 V onto a 3.3 V
/// pin. The 74HC parts run from 2 V to 6 V; at 5 V their select pins need at least 3.15 V as high (VIH at 4.5 V,
/// SCHS209D section 8), which 3.3 V logic barely gives, so a 3.3 V board drives them powered at 3.3 V. The 74HCT parts
/// take 2 V as high but need 4.5 V to 5.5 V. The CD4051B and CD4067B run from 3 V to 20 V, slower and with more
/// resistance at the low end (their tables start at 5 V): at 3.3 V give them a longer wait.
/// </para>
/// <para>
/// The dual and triple parts. A 4052 (CD74HC4052 Table 7-2) is two 4-channel muxes whose S0 and S1 are the same pins:
/// make two of these with the same select and enable pins, one on each common (A, pin 13, and B, pin 3, on TI's CD74HC4052; X and Y on the CD4052B); each
/// <see cref="Read"/> sets both. A 4053 (Table 7-3) is three 2-channel switches, A on S0, B on S1, C on S2, sharing the
/// enable: make three with one select pin each. The enable is shared, so <see cref="Off"/> on one opens them all and the
/// next <see cref="Select"/> on any turns them all on.
/// </para>
/// <para>
/// The common, an analog input (<c>analog: true</c>, the default) or a digital pin (<c>analog: false</c>): digital,
/// <see cref="ReadDigital"/> makes it an input with no pull and <see cref="Write"/> an output, its level written before
/// it drives, each only when the way changes. A switch keeps nothing: the channel written last holds its level only
/// while it stays selected, and floats after (give it a pull resistor). Every pin is set up once, in the constructor:
/// the enable first, high, so that no channel is on while the rest is set up, the select pins low, the common an analog
/// or digital input.
/// </para>
/// <para>
/// A struct of a few bytes, no heap: several at once, on a chip without a heap too. It keeps the channel selected and the
/// common's way, so keep it in one place (a local, or a static field that is not readonly) and pass it with <c>ref</c>.
/// Nothing allocates and nothing stops the program: a channel it does not have, or a reading of the other kind, says
/// false (-1 for <see cref="Read"/>) and touches no pin; no S0, or select pins with a gap (S2 without S1), make a mux of
/// no channels, which touches no pin at all, as one made with <c>default</c>. Each call waits a few microseconds, so an
/// interrupt handler can call it, though not in the middle of the program's own call.
/// </para>
/// <para>
/// How it is proven, so far: the logic is <see cref="AnalogMuxCore{TPins}"/>, and PC unit tests drive it against a model
/// of the chips (fake pins that decode the select and enable pins as the tables above do and answer each channel's
/// reading): every channel of 2, 4, 8 and 16, the enable, no other channel while switching, the wait before each
/// reading, digital reads and writes, a 4052 and a 4053; and <c>chipsharp check</c> passes a program of it for the Uno,
/// with no heap. Builds for each chip, their sizes, and runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="MuxPins"/> (<see cref="ChipSharp.Hardware.Pin"/>, <see cref="ChipSharp.Hardware.Adc"/> and
/// <see cref="ChipSharp.Hardware.Timing.DelayMicroseconds"/>): ChipSharp compiles what a program calls of it with the
/// program. On .NET itself making one with pins reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct AnalogMux
{
    private AnalogMuxCore<MuxPins> _core;

    /// <summary>
    /// A mux whose common is on <paramref name="common"/> (made an analog input, or with <paramref name="analog"/> false
    /// a digital input; -1 when it goes elsewhere, and this only switches), its select pins S0 to S3 on
    /// <paramref name="s0"/> to <paramref name="s3"/> (made outputs, low; give as many as the chip has, from S0: 1 for 2
    /// channels, 2 for 4, 3 for 8, 4 for 16), its enable on <paramref name="enable"/> (made an output, high: off; -1
    /// when it is tied to GND), waiting <paramref name="settleMicroseconds"/> (0 to 65535) after each switch.
    /// </summary>
    public AnalogMux(int common, int s0, int s1 = -1, int s2 = -1, int s3 = -1, int enable = -1, bool analog = true,
        int settleMicroseconds = 5) =>
        _core = new AnalogMuxCore<MuxPins>(default, common, s0, s1, s2, s3, enable, analog, settleMicroseconds);

    /// <summary>The channels: 2, 4, 8 or 16 for 1 to 4 select pins; 0 for one with no select pins (or made with default).</summary>
    public readonly int Channels => _core.Channels;

    /// <summary>The channel connected now: the one selected last; -1 while it is off (and before any, with an enable pin).</summary>
    public readonly int Channel => _core.Channel;

    /// <summary>
    /// Connects <paramref name="channel"/> (0 to <see cref="Channels"/> - 1) to the common and waits for it to settle:
    /// true. False for a channel it does not have, and nothing changes.
    /// </summary>
    public bool Select(int channel) => _core.Select(channel);

    /// <summary>
    /// Selects <paramref name="channel"/>, waits, and reads the common with the ADC (<see cref="ChipSharp.Hardware.Adc.Read"/>):
    /// 0 to 1023 on the Uno, 0 to 4095 on the Pico. -1 for a channel it does not have, a digital mux or one with no common.
    /// </summary>
    public int Read(int channel) => _core.Read(channel);

    /// <summary>
    /// Selects <paramref name="channel"/>, waits, and reads the common's level (an input with no pull): true for high.
    /// False for a channel it does not have, an analog mux or one with no common.
    /// </summary>
    public bool ReadDigital(int channel) => _core.ReadDigital(channel);

    /// <summary>
    /// Drives the common to <paramref name="high"/> (an output) and connects it to <paramref name="channel"/>: that
    /// channel follows it while it stays selected. False for a channel it does not have, an analog mux or one with no common.
    /// </summary>
    public bool Write(int channel, bool high) => _core.Write(channel, high);

    /// <summary>
    /// Drives the enable high: every switch open, no channel connected, until the next call that selects one. False
    /// when there is no enable pin.
    /// </summary>
    public bool Off() => _core.Off();
}

/// <summary>
/// The logic of <see cref="AnalogMux"/> over the board's pins as an <see cref="IMuxPins"/>: the real board's
/// (<see cref="MuxPins"/>) in a program, a model of the chip in a test. Its members are <see cref="AnalogMux"/>'s.
/// </summary>
/// <typeparam name="TPins">The pins: <see cref="MuxPins"/> on a chip, a fake in tests.</typeparam>
public struct AnalogMuxCore<TPins> where TPins : struct, IMuxPins
{
    private const byte Analog = 0;
    private const byte DigitalIn = 1;
    private const byte DigitalOut = 2;

    private readonly uint _selects;             // S0 to S3, each its pin + 1 in a byte, S0 the lowest
    private readonly ushort _settle;            // microseconds after each switch
    private readonly byte _count;               // select pins, 1 to 4; 0 (made with default, or no S0): no mux
    private readonly byte _common;              // the common's pin + 1; 0: none
    private readonly byte _enable;              // the enable's pin + 1; 0: tied to GND
    private byte _mode;                         // the common: Analog, DigitalIn or DigitalOut
    private sbyte _channel;                     // the channel connected; -1 while off
    private TPins _pins;

    /// <summary>
    /// The mux of <see cref="AnalogMux(int, int, int, int, int, int, bool, int)"/>, over <paramref name="pins"/>: the
    /// same pins and settings, -1 for a pin that is not wired.
    /// </summary>
    public AnalogMuxCore(TPins pins, int common, int s0, int s1, int s2, int s3, int enable, bool analog, int settleMicroseconds)
    {
        _pins = pins;
        _channel = -1;

        // S0, then each pin that follows it; a pin after a gap (S2 without S1) makes no mux
        var selects = Pin1(s0) | (uint)Pin1(s1) << 8 | (uint)Pin1(s2) << 16 | (uint)Pin1(s3) << 24;
        var count = 0;
        while (count < 4 && ((selects >> (8 * count)) & 0xFF) != 0)
        {
            count++;
        }

        if (count == 0 || (count < 4 && selects >> (8 * count) != 0))
        {
            return;
        }

        _selects = selects;
        _count = (byte)count;
        _settle = settleMicroseconds <= 0 ? (ushort)0 : settleMicroseconds >= ushort.MaxValue ? ushort.MaxValue : (ushort)settleMicroseconds;
        _common = Pin1(common);
        _enable = Pin1(enable);
        _mode = analog ? Analog : DigitalIn;

        // the enable first, written high before it drives: no channel is on while the rest is set up
        if (_enable != 0)
        {
            _pins.Write(enable, true);
            _pins.Output(enable);
        }

        for (var i = 0; i < count; i++)
        {
            var pin = SelectPin(i);
            _pins.Write(pin, false);
            _pins.Output(pin);
        }

        if (_common != 0)
        {
            if (analog)
            {
                _pins.AnalogInput(common);
            }
            else
            {
                _pins.Input(common);
            }
        }

        _channel = _enable != 0 ? (sbyte)-1 : (sbyte)0;      // E tied to GND and S0 to S3 low: channel 0
    }

    /// <summary>The channels: 2, 4, 8 or 16; 0 for no mux.</summary>
    public readonly int Channels => _count == 0 ? 0 : 1 << _count;

    /// <summary>The channel connected now; -1 while off, and for no mux.</summary>
    public readonly int Channel => _count == 0 ? -1 : _channel;

    /// <summary>Connects <paramref name="channel"/> and waits for it to settle; false for a channel it does not have.</summary>
    public bool Select(int channel)
    {
        if ((uint)channel >= (uint)Channels)
        {
            return false;
        }

        Route(channel);
        Connect(channel);
        return true;
    }

    /// <summary>Selects <paramref name="channel"/> and reads the common with the ADC; -1 for a bad channel, a digital mux or no common.</summary>
    public int Read(int channel)
    {
        if (_mode != Analog || _common == 0 || (uint)channel >= (uint)Channels)
        {
            return -1;
        }

        Route(channel);
        Connect(channel);
        return _pins.AnalogRead(_common - 1);
    }

    /// <summary>Selects <paramref name="channel"/> and reads the common's level; false for a bad channel, an analog mux or no common.</summary>
    public bool ReadDigital(int channel)
    {
        if (_mode == Analog || _common == 0 || (uint)channel >= (uint)Channels)
        {
            return false;
        }

        if (_mode == DigitalOut)
        {
            _pins.Input(_common - 1);           // stop driving before another channel is connected
            _mode = DigitalIn;
        }

        Route(channel);
        Connect(channel);
        return _pins.Read(_common - 1);
    }

    /// <summary>Drives the common to <paramref name="high"/> and connects it to <paramref name="channel"/>; false for a bad channel, an analog mux or no common.</summary>
    public bool Write(int channel, bool high)
    {
        if (_mode == Analog || _common == 0 || (uint)channel >= (uint)Channels)
        {
            return false;
        }

        Route(channel);
        _pins.Write(_common - 1, high);         // the level first: an output starts at it
        if (_mode != DigitalOut)
        {
            _pins.Output(_common - 1);
            _mode = DigitalOut;
        }

        Connect(channel);
        return true;
    }

    /// <summary>Drives the enable high, no channel connected; false with no enable pin.</summary>
    public bool Off()
    {
        if (_count == 0 || _enable == 0)
        {
            return false;
        }

        _pins.Write(_enable - 1, true);
        _channel = -1;
        return true;
    }

    /// <summary>The enable high (every switch open, if it is wired), then the select pins for <paramref name="channel"/>.</summary>
    private void Route(int channel)
    {
        if (_enable != 0)
        {
            _pins.Write(_enable - 1, true);
        }

        for (var i = 0; i < _count; i++)
        {
            _pins.Write(SelectPin(i), ((channel >> i) & 1) != 0);
        }
    }

    /// <summary>The enable low again (the channel connected), then the wait for the switch to settle.</summary>
    private void Connect(int channel)
    {
        if (_enable != 0)
        {
            _pins.Write(_enable - 1, false);
        }

        if (_settle != 0)
        {
            _pins.Wait(_settle);
        }

        _channel = (sbyte)channel;
    }

    /// <summary>The pin of S<paramref name="index"/>.</summary>
    private readonly int SelectPin(int index) => (int)((_selects >> (8 * index)) & 0xFF) - 1;

    /// <summary>A pin + 1, as the fields keep it; 0 for -1 or a pin above 254, which no chip has.</summary>
    private static byte Pin1(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
