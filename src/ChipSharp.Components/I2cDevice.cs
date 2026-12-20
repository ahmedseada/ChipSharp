namespace ChipSharp.Components;

/// <summary>A chip on an I2C bus as a part's logic reaches it. Not written yet.</summary>
public interface II2cDevice
{
    /// <summary>Sends <paramref name="bytes"/> to the chip, from a start to a stop. True when it took them.</summary>
    bool Write(ReadOnlySpan<byte> bytes);

    /// <summary>Reads <paramref name="bytes"/> from the chip. True when it answered.</summary>
    bool Read(Span<byte> bytes);

    /// <summary>Sets the chip's own pin high or low; nothing when it has none.</summary>
    void Enable(bool high);

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);
}

/// <summary>A chip on an I2C bus of the board. Not written yet.</summary>
public readonly struct I2cDevice : II2cDevice
{
    /// <summary>Not written yet.</summary>
    public I2cDevice(int bus, int address, int pin = -1) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Write(ReadOnlySpan<byte> bytes) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Read(Span<byte> bytes) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public void Enable(bool high) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public void Wait(int microseconds) => throw new NotImplementedException();
}
