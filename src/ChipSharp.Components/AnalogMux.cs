namespace ChipSharp.Components;

/// <summary>A select-pin analog multiplexer (74HC4051, CD74HC4067, CD4051B, CD4067B, 4052, 4053). Not written yet.</summary>
public struct AnalogMux
{
    private AnalogMuxCore<MuxPins> _core;

    /// <summary>Not written yet.</summary>
    public AnalogMux(int common, int s0, int s1 = -1, int s2 = -1, int s3 = -1, int enable = -1, bool analog = true,
        int settleMicroseconds = 5)
    {
        _core = default;
        throw new NotImplementedException();
    }

    /// <summary>Not written yet.</summary>
    public readonly int Channels => _core.Channels;

    /// <summary>Not written yet.</summary>
    public readonly int Channel => _core.Channel;

    /// <summary>Not written yet.</summary>
    public bool Select(int channel) => _core.Select(channel);

    /// <summary>Not written yet.</summary>
    public int Read(int channel) => _core.Read(channel);

    /// <summary>Not written yet.</summary>
    public bool ReadDigital(int channel) => _core.ReadDigital(channel);

    /// <summary>Not written yet.</summary>
    public bool Write(int channel, bool high) => _core.Write(channel, high);

    /// <summary>Not written yet.</summary>
    public bool Off() => _core.Off();
}

/// <summary>The logic of <see cref="AnalogMux"/>, over any pins. Not written yet.</summary>
/// <typeparam name="TPins">The pins: <see cref="MuxPins"/> on a chip, a fake in tests.</typeparam>
public struct AnalogMuxCore<TPins> where TPins : struct, IMuxPins
{
    /// <summary>Not written yet.</summary>
    public AnalogMuxCore(TPins pins, int common, int s0, int s1, int s2, int s3, int enable, bool analog,
        int settleMicroseconds) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public readonly int Channels => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public readonly int Channel => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Select(int channel) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public int Read(int channel) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool ReadDigital(int channel) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Write(int channel, bool high) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Off() => throw new NotImplementedException();
}
