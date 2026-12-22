using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An SD bus as <see cref="SdCardSdioCore{TBus}"/> uses it: the members of ChipSharp.Hardware's <see cref="SdBus"/>, and a
/// wait. <see cref="ChipSdBus"/> is the chip's own; on .NET (in tests) a struct that answers as a card does. A struct
/// implements it, and code over it takes it as a type argument (<c>where TBus : struct, ISdBus</c>), so ChipSharp calls
/// the struct's methods directly, with no heap.
/// </summary>
public interface ISdBus
{
    /// <summary>
    /// Starts the bus with one data line and a clock of at most 400 kHz; false when it has no pins (made with
    /// <c>default</c>).
    /// </summary>
    bool Open();

    /// <summary>As <see cref="SdBus.Clock"/>: the fastest clock at or below <paramref name="hertz"/>, and its rate.</summary>
    int Clock(int hertz);

    /// <summary>As <see cref="SdBus.Width"/>: 1 or 4 data lines.</summary>
    void Width(int lines);

    /// <summary>As <see cref="SdBus.Command"/>: a command and its answer.</summary>
    SdBusResult Command(int index, uint argument, SdResponse response);

    /// <summary>As <see cref="SdBus.Response"/>: a word of the last answer, 0 its lowest 32 bits.</summary>
    uint Response(int word);

    /// <summary>As <see cref="SdBus.Read"/>: a command, its short answer and the 512 bytes that follow.</summary>
    SdBusResult Read(int index, uint argument, Span<byte> block);

    /// <summary>As <see cref="SdBus.Write"/>: a command, its short answer, 512 bytes, and the wait until they are taken.</summary>
    SdBusResult Write(int index, uint argument, ReadOnlySpan<byte> block);

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Delay(int microseconds);
}

/// <summary>The chip's own SD bus (ChipSharp.Hardware's <see cref="SdBus"/>) on the six pins it was made with.</summary>
public readonly struct ChipSdBus : ISdBus
{
    private readonly byte _clock, _command, _data0, _data1, _data2, _data3;   // each pin + 1, so that 0 is no pin

    /// <summary>The bus on these pins, not touched yet.</summary>
    public ChipSdBus(int clock, int command, int data0, int data1, int data2, int data3)
    {
        _clock = Stored(clock);
        _command = Stored(command);
        _data0 = Stored(data0);
        _data1 = Stored(data1);
        _data2 = Stored(data2);
        _data3 = Stored(data3);
    }

    /// <inheritdoc/>
    public bool Open()
    {
        if (_clock == 0 && _command == 0)
        {
            return false;
        }

        SdBus.Open(_clock - 1, _command - 1, _data0 - 1, _data1 - 1, _data2 - 1, _data3 - 1);
        return true;
    }

    /// <inheritdoc/>
    public int Clock(int hertz) => SdBus.Clock(hertz);

    /// <inheritdoc/>
    public void Width(int lines) => SdBus.Width(lines);

    /// <inheritdoc/>
    public SdBusResult Command(int index, uint argument, SdResponse response) => SdBus.Command(index, argument, response);

    /// <inheritdoc/>
    public uint Response(int word) => SdBus.Response(word);

    /// <inheritdoc/>
    public SdBusResult Read(int index, uint argument, Span<byte> block) => SdBus.Read(index, argument, block);

    /// <inheritdoc/>
    public SdBusResult Write(int index, uint argument, ReadOnlySpan<byte> block) => SdBus.Write(index, argument, block);

    /// <inheritdoc/>
    public void Delay(int microseconds) => Timing.DelayMicroseconds(microseconds);

    /// <summary>A pin as the fields keep it: its number + 1; 0 for one that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
