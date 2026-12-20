namespace ChipSharp.Components;

/// <summary>The board's pins, analog inputs and waits as <see cref="AnalogMuxCore{TPins}"/> reaches them. Not written yet.</summary>
public interface IMuxPins
{
    /// <summary>Makes <paramref name="pin"/> an output.</summary>
    void Output(int pin);

    /// <summary>Makes <paramref name="pin"/> a digital input with no pull.</summary>
    void Input(int pin);

    /// <summary>Drives <paramref name="pin"/> high or low.</summary>
    void Write(int pin, bool high);

    /// <summary>True when <paramref name="pin"/> is high.</summary>
    bool Read(int pin);

    /// <summary>Makes <paramref name="pin"/> an analog input.</summary>
    void AnalogInput(int pin);

    /// <summary>The ADC's reading of <paramref name="pin"/>.</summary>
    int AnalogRead(int pin);

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);
}

/// <summary>The board's own pins. Not written yet.</summary>
public readonly struct MuxPins : IMuxPins
{
    /// <summary>Not written yet.</summary>
    public void Output(int pin) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public void Input(int pin) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public void Write(int pin, bool high) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Read(int pin) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public void AnalogInput(int pin) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public int AnalogRead(int pin) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public void Wait(int microseconds) => throw new NotImplementedException();
}
