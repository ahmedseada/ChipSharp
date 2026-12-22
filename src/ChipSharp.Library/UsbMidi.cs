namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.UsbMidi"/>: the numbers checked against what a MIDI data byte holds
/// (0 to 127) and the message handed to the runtime as its status byte and its two data bytes, from the lowest bits.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.UsbMidi))]
internal static class UsbMidi
{
    public static bool IsConnected => ChipRuntime.UsbMidiConnected();

    public static void NoteOn(MidiNote note, int velocity, int channel)
    {
        if (velocity < 1 || velocity > 127)
        {
            Runtime.ThrowValue("The velocity of a note is 1 to 127.", "velocity", velocity);
        }

        Send(MidiMessageKind.NoteOn, Note(note), velocity, channel);
    }

    public static void NoteOff(MidiNote note, int channel) => Send(MidiMessageKind.NoteOff, Note(note), 64, channel);

    public static void ControlChange(MidiController controller, int value, int channel)
    {
        MidiMessage.CheckData((int)controller, "controller");
        MidiMessage.CheckData(value, "value");
        Send(MidiMessageKind.ControlChange, (int)controller, value, channel);
    }

    public static void ProgramChange(int program, int channel)
    {
        MidiMessage.CheckData(program, "program");
        Send(MidiMessageKind.ProgramChange, program, 0, channel);
    }

    public static void PitchBend(int bend, int channel)
    {
        if (bend < -8192 || bend > 8191)
        {
            Runtime.ThrowValue("A pitch bend is -8192 to 8191.", "bend", bend);
        }

        var value = bend + 8192;
        Send(MidiMessageKind.PitchBend, value & 127, value >> 7, channel);
    }

    public static void Send(MidiMessage message)
    {
        if (message.Packed == 0)
        {
            Runtime.ThrowValue("This is no MIDI message: default(MidiMessage) has no kind.", "message", 0);
        }

        ChipRuntime.UsbMidiSend(message.Packed);
    }

    public static bool TryRead(out MidiMessage message)
    {
        var packed = ChipRuntime.UsbMidiRead();
        message = packed < 0 ? default : new MidiMessage(packed);
        return packed >= 0;
    }

    private static void Send(MidiMessageKind kind, int first, int second, int channel)
    {
        MidiMessage.CheckChannel(channel);
        ChipRuntime.UsbMidiSend((int)kind << 4 | (channel - 1) | first << 8 | second << 16);
    }

    private static int Note(MidiNote note)
    {
        var number = (int)note;
        if (number < 0 || number > 127)
        {
            Runtime.ThrowValue("A MIDI note is 0 to 127.", "note", number);
        }

        return number;
    }
}

/// <summary><see cref="ChipSharp.Hardware.MidiMessage"/>: the same one int.</summary>
[Substitute(typeof(ChipSharp.Hardware.MidiMessage))]
internal readonly struct MidiMessage
{
    private readonly int _value;

    /// <summary>The message the runtime read: its status byte and data bytes, which it checked.</summary>
    internal MidiMessage(int value) => _value = value;

    public MidiMessage(MidiMessageKind kind, int channel, int first, int second)
    {
        var number = (int)kind;
        if (number < (int)MidiMessageKind.NoteOff || number > (int)MidiMessageKind.PitchBend)
        {
            Runtime.ThrowValue("This is no kind of MidiMessageKind.", "kind", number);
        }

        CheckChannel(channel);
        CheckData(first, "first");
        CheckData(second, "second");
        _value = number << 4 | (channel - 1) | first << 8 | second << 16;
    }

    internal int Packed => _value;

    public MidiMessageKind Kind
    {
        get
        {
            var kind = (MidiMessageKind)(_value >> 4 & 15);
            return kind == MidiMessageKind.NoteOn && Second == 0 ? MidiMessageKind.NoteOff : kind;
        }
    }

    public int Channel => (_value & 15) + 1;

    public int First => _value >> 8 & 127;

    public int Second => _value >> 16 & 127;

    public MidiNote Note => (MidiNote)First;

    public int Velocity => Second;

    public MidiController Controller => (MidiController)First;

    public int Bend => (First | Second << 7) - 8192;

    internal static void CheckChannel(int channel)
    {
        if (channel < 1 || channel > 16)
        {
            Runtime.ThrowValue("A MIDI channel is 1 to 16.", "channel", channel);
        }
    }

    internal static void CheckData(int value, string parameter)
    {
        if (value < 0 || value > 127)
        {
            Runtime.ThrowValue("A number in a MIDI message is 0 to 127.", parameter, value);
        }
    }
}

/// <summary><see cref="ChipSharp.Hardware.MidiMessageKind"/>, with its values.</summary>
[Substitute(typeof(ChipSharp.Hardware.MidiMessageKind))]
internal enum MidiMessageKind
{
    NoteOff = 8,
    NoteOn = 9,
    KeyPressure = 10,
    ControlChange = 11,
    ProgramChange = 12,
    ChannelPressure = 13,
    PitchBend = 14,
}

/// <summary><see cref="ChipSharp.Hardware.MidiController"/>, with its values.</summary>
[Substitute(typeof(ChipSharp.Hardware.MidiController))]
internal enum MidiController
{
    ModulationWheel = 1,
    Volume = 7,
    Pan = 10,
    Expression = 11,
    SustainPedal = 64,
    AllNotesOff = 123,
}

/// <summary><see cref="ChipSharp.Hardware.MidiNote"/>, with its values.</summary>
[Substitute(typeof(ChipSharp.Hardware.MidiNote))]
internal enum MidiNote
{
    A0 = 21,
    ASharp0 = 22,
    B0 = 23,
    C1 = 24,
    CSharp1 = 25,
    D1 = 26,
    DSharp1 = 27,
    E1 = 28,
    F1 = 29,
    FSharp1 = 30,
    G1 = 31,
    GSharp1 = 32,
    A1 = 33,
    ASharp1 = 34,
    B1 = 35,
    C2 = 36,
    CSharp2 = 37,
    D2 = 38,
    DSharp2 = 39,
    E2 = 40,
    F2 = 41,
    FSharp2 = 42,
    G2 = 43,
    GSharp2 = 44,
    A2 = 45,
    ASharp2 = 46,
    B2 = 47,
    C3 = 48,
    CSharp3 = 49,
    D3 = 50,
    DSharp3 = 51,
    E3 = 52,
    F3 = 53,
    FSharp3 = 54,
    G3 = 55,
    GSharp3 = 56,
    A3 = 57,
    ASharp3 = 58,
    B3 = 59,
    C4 = 60,
    CSharp4 = 61,
    D4 = 62,
    DSharp4 = 63,
    E4 = 64,
    F4 = 65,
    FSharp4 = 66,
    G4 = 67,
    GSharp4 = 68,
    A4 = 69,
    ASharp4 = 70,
    B4 = 71,
    C5 = 72,
    CSharp5 = 73,
    D5 = 74,
    DSharp5 = 75,
    E5 = 76,
    F5 = 77,
    FSharp5 = 78,
    G5 = 79,
    GSharp5 = 80,
    A5 = 81,
    ASharp5 = 82,
    B5 = 83,
    C6 = 84,
    CSharp6 = 85,
    D6 = 86,
    DSharp6 = 87,
    E6 = 88,
    F6 = 89,
    FSharp6 = 90,
    G6 = 91,
    GSharp6 = 92,
    A6 = 93,
    ASharp6 = 94,
    B6 = 95,
    C7 = 96,
    CSharp7 = 97,
    D7 = 98,
    DSharp7 = 99,
    E7 = 100,
    F7 = 101,
    FSharp7 = 102,
    G7 = 103,
    GSharp7 = 104,
    A7 = 105,
    ASharp7 = 106,
    B7 = 107,
    C8 = 108,
}
