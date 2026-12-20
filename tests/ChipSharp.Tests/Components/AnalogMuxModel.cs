using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A model, on .NET, of select-pin analog multiplexers wired to a board, as TI's function tables have them: the
/// CD74HC4067's Table 4-1 (SCHS209D), the CD74HC4051's, 4052's and 4053's Tables 7-1 to 7-3 (SCHS122O) and the
/// CD4051B's Table 7-1 (SCHS047O). The chip is one or more sections, each with its select pins (S0 first) and its common
/// pin, all sharing one active-low enable (E, INH; -1 when it is tied to GND, the chip always on): a 4051 or 4067 is one
/// section, a 4052 two sharing S0 and S1, a 4053 three with one select pin each. While the enable is high no channel is
/// connected; while it is low, a section connects the channel its select pins spell, S0 the lowest bit. A select or
/// enable pin the board has not made an output floats, and then the section's channel is unknown (-2).
/// </summary>
/// <remarks>
/// It records what a driver does to the board's pins (each call, in order, in <see cref="Log"/>), every change of what the
/// sections connect (<see cref="History"/>), what the common drove onto each channel (<see cref="Driven"/>), and the
/// time waited since the select and enable pins last changed: a reading taken sooner than <see cref="Settle"/>
/// microseconds after a switch is counted in <see cref="Unsettled"/> and answers -100, as a reading of a node still
/// charging would be wrong. An analog reading of a pin that is not an analog input, or a digital read of one that is not a
/// digital input, is counted in <see cref="Faults"/> and answers -1 (false). Time passes only in waits: nothing here
/// looks at a clock.
/// </remarks>
internal sealed class AnalogMuxModel
{
    private readonly Dictionary<int, bool> _levels = [];
    private readonly Dictionary<int, PinMode> _modes = [];
    private readonly int _enable;
    private readonly MuxSection[] _sections;
    private int[] _connected;

    public AnalogMuxModel(int enable, params MuxSection[] sections)
    {
        _enable = enable;
        _sections = sections;
        _connected = Connections();
        History.Add(_connected);
    }

    /// <summary>A 74HC4051 or CD4051B: one section of 8 channels, S0 to S2 on the board's <paramref name="selects"/>.</summary>
    public static AnalogMuxModel Of8(int common, int[] selects, int enable = -1) =>
        new(enable, new MuxSection(common, selects, 8));

    /// <summary>A CD74HC4067 or CD4067B: one section of 16 channels, S0 to S3 on the board's <paramref name="selects"/>.</summary>
    public static AnalogMuxModel Of16(int common, int[] selects, int enable = -1) =>
        new(enable, new MuxSection(common, selects, 16));

    /// <summary>The microseconds a switch needs before a reading is right; 1 by default, more than the slowest table's 720 ns.</summary>
    public int Settle { get; set; } = 1;

    /// <summary>Every call the driver made, in order: "out 2", "in 14", "analog 14", "write 2 1", "read 14", "adc 14", "wait 5".</summary>
    public List<string> Log { get; } = [];

    /// <summary>What each section connected after each change, starting with the state before any call (-1: none, -2: unknown).</summary>
    public List<int[]> History { get; } = [];

    /// <summary>The (section, channel, level) each time the common, an output, drove a channel to a new level.</summary>
    public List<(int Section, int Channel, bool High)> Driven { get; } = [];

    /// <summary>Readings taken before <see cref="Settle"/> microseconds had passed since the last switch.</summary>
    public int Unsettled { get; private set; }

    /// <summary>Readings of a pin in the wrong mode, writes to a pin that is not an output, and the like.</summary>
    public int Faults { get; private set; }

    /// <summary>The microseconds waited since the select or enable pins last changed level.</summary>
    public int SinceSwitch { get; private set; } = int.MaxValue / 2;

    /// <summary>The microseconds waited in all.</summary>
    public int Waited { get; private set; }

    /// <summary>What each section connects now: its channel, -1 for none (the enable high), -2 when a select pin floats.</summary>
    public int[] Connected => (int[])_connected.Clone();

    /// <summary>The level last written to <paramref name="pin"/> (false before any).</summary>
    public bool Level(int pin) => _levels.GetValueOrDefault(pin);

    /// <summary>What <paramref name="pin"/> is now: an output, a digital input, an analog input, or nothing yet.</summary>
    public PinMode Mode(int pin) => _modes.GetValueOrDefault(pin);

    /// <summary>The section <paramref name="index"/>, to set what its channels carry.</summary>
    public MuxSection Section(int index) => _sections[index];

    public void Output(int pin)
    {
        Log.Add($"out {pin}");
        _modes[pin] = PinMode.Output;
        Changed();
    }

    public void Input(int pin)
    {
        Log.Add($"in {pin}");
        _modes[pin] = PinMode.Input;
        Changed();
    }

    public void Write(int pin, bool high)
    {
        Log.Add($"write {pin} {(high ? 1 : 0)}");
        _levels[pin] = high;
        Changed();
    }

    public bool Read(int pin)
    {
        Log.Add($"read {pin}");
        if (Mode(pin) != PinMode.Input)
        {
            Faults++;
            return false;
        }

        var section = SectionOf(pin);
        if (section < 0)
        {
            return Level(pin);
        }

        var channel = _connected[section];
        if (channel < 0)
        {
            Faults++;                                     // a common connected to nothing floats
            return false;
        }

        if (SinceSwitch < Settle)
        {
            Unsettled++;
            return !_sections[section].Levels[channel];
        }

        return _sections[section].Levels[channel];
    }

    public void AnalogInput(int pin)
    {
        Log.Add($"analog {pin}");
        _modes[pin] = PinMode.Analog;
        Changed();
    }

    public int AnalogRead(int pin)
    {
        Log.Add($"adc {pin}");
        var section = SectionOf(pin);
        if (Mode(pin) != PinMode.Analog || section < 0)
        {
            Faults++;
            return -1;
        }

        var channel = _connected[section];
        if (channel < 0)
        {
            Faults++;
            return -1;
        }

        if (SinceSwitch < Settle)
        {
            Unsettled++;
            return -100;
        }

        return _sections[section].Readings[channel];
    }

    public void Wait(int microseconds)
    {
        Log.Add($"wait {microseconds}");
        if (microseconds < 0)
        {
            Faults++;
            return;
        }

        SinceSwitch += microseconds;
        Waited += microseconds;
    }

    /// <summary>The calls of <see cref="Log"/> from <paramref name="start"/> on.</summary>
    public string[] Since(int start) => Log.Skip(start).ToArray();

    private int SectionOf(int pin) => Array.FindIndex(_sections, s => s.Common == pin);

    private void Changed()
    {
        var connected = Connections();
        if (!connected.SequenceEqual(_connected))
        {
            SinceSwitch = 0;
            _connected = connected;
            History.Add(connected);
        }

        for (var section = 0; section < _sections.Length; section++)
        {
            var common = _sections[section].Common;
            var channel = connected[section];
            if (channel >= 0 && Mode(common) == PinMode.Output)
            {
                var level = Level(common);
                if (_sections[section].Driven[channel] != level)
                {
                    _sections[section].Driven[channel] = level;
                    Driven.Add((section, channel, level));
                }
            }
        }
    }

    private int[] Connections()
    {
        var result = new int[_sections.Length];
        var floating = _enable >= 0 && Mode(_enable) != PinMode.Output;
        var off = _enable >= 0 && Level(_enable);
        for (var section = 0; section < _sections.Length; section++)
        {
            var selects = _sections[section].Selects;
            if (floating || selects.Any(pin => Mode(pin) != PinMode.Output))
            {
                result[section] = -2;
                continue;
            }

            if (off)
            {
                result[section] = -1;
                continue;
            }

            var channel = 0;
            for (var i = 0; i < selects.Length; i++)
            {
                channel |= (Level(selects[i]) ? 1 : 0) << i;
            }

            result[section] = channel;
        }

        return result;
    }
}

/// <summary>What a pin of the board is, as the model sees it.</summary>
internal enum PinMode
{
    None,
    Output,
    Input,
    Analog,
}

/// <summary>
/// One section of a multiplexer: its common pin on the board, its select pins (S0 first) on the board, and what its
/// channels carry: an ADC reading each (by default 100 times the channel number plus 7) and a digital level each (by
/// default true on the odd channels); <see cref="Driven"/> is what the common drove onto each channel last.
/// </summary>
internal sealed class MuxSection(int common, int[] selects, int channels)
{
    public int Common { get; } = common;

    public int[] Selects { get; } = selects;

    public int[] Readings { get; } = Enumerable.Range(0, channels).Select(c => 100 * c + 7).ToArray();

    public bool[] Levels { get; } = Enumerable.Range(0, channels).Select(c => c % 2 == 1).ToArray();

    public bool?[] Driven { get; } = new bool?[channels];
}

/// <summary>
/// The <see cref="IMuxPins"/> an <see cref="AnalogMuxCore{TPins}"/> runs over on .NET: a struct (as the core's constraint
/// wants) that hands every pin call, reading and wait to the model, a class, so that every copy reaches the same board.
/// </summary>
internal readonly struct FakeMuxPins(AnalogMuxModel model) : IMuxPins
{
    public void Output(int pin) => model.Output(pin);

    public void Input(int pin) => model.Input(pin);

    public void Write(int pin, bool high) => model.Write(pin, high);

    public bool Read(int pin) => model.Read(pin);

    public void AnalogInput(int pin) => model.AnalogInput(pin);

    public int AnalogRead(int pin) => model.AnalogRead(pin);

    public void Wait(int microseconds) => model.Wait(microseconds);
}
