namespace ChipSharp.Hardware;

/// <summary>
/// The board as a USB MIDI instrument or controller: the program plays notes in the music program of the PC (or phone, or
/// tablet) the board is plugged into, turns its knobs, and reads what it sends back. The console's serial port stays
/// beside it, on the same cable.
/// <code>
/// Pin.Input(14, Pull.Up);                             // a button from GPIO 14 to GND
/// while (true)
/// {
///     while (Pin.Read(14)) { }                        // wait for the button
///     UsbMidi.NoteOn(MidiNote.C4);                    // middle C
///     while (!Pin.Read(14)) { }                       // it sounds until the button is let go
///     UsbMidi.NoteOff(MidiNote.C4);
///     Timing.DelayMilliseconds(20);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The board makes no sound itself: a synthesizer or music program on the PC does, once its MIDI input is this device
/// ("ChipSharp ..." in its list). A MIDI port may be open in one program at a time on Windows.
/// </para>
/// <para>
/// <b>Channels are 1 to 16</b>, as musicians count them, and the first unless a call says another. <b>Notes</b> are
/// <see cref="MidiNote"/>'s names, where C4 is middle C, note 60 (some programs call the same key C3).
/// </para>
/// <para>
/// A message goes at once when the PC has taken those before it; 16 wait at most, and a call waits for room among them,
/// 0.1 s at most when the PC takes nothing (no program has the port open, on some systems): the message is then dropped.
/// Before a PC has set the device up (<see cref="IsConnected"/>) a call does nothing. When the program ends or fails, All
/// Notes Off goes to each channel it played on, so that no note hangs.
/// </para>
/// <para>
/// What the PC sends waits in the board, 16 messages at most, until <see cref="TryRead"/> takes it; the PC waits
/// meanwhile, so none is lost. Only channel messages are read: the clock, System Exclusive and the other system messages
/// are skipped.
/// </para>
/// <para>
/// It needs a board whose console is the chip's own USB port, and <c>chipsharp check</c> refuses it on any other:
/// pico-usb, rp2350-zero-usb, bluepill-usb, blackpill-f411-usb, weact-h743-usb, nrf52840-supermini-usb. The STM32F411 has
/// endpoints for one function only, so there it does not fit beside a keyboard or a disk. Native code only; not yet tried
/// on a real board. docs/hardware/usb-devices.md says more, with the USB ids and what they may be used for.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class UsbMidi
{
    /// <summary>True while a PC has set the USB device up: messages reach it.</summary>
    public static bool IsConnected => throw ChipOnly.Method("UsbMidi.IsConnected");

    /// <summary>
    /// Starts <paramref name="note"/>, <paramref name="velocity"/> (how hard the key is hit) 1 to 127. It sounds until
    /// <see cref="NoteOff"/>.
    /// </summary>
    public static void NoteOn(MidiNote note, int velocity = 100, int channel = 1) => throw ChipOnly.Method("UsbMidi.NoteOn");

    /// <summary>Ends <paramref name="note"/>.</summary>
    public static void NoteOff(MidiNote note, int channel = 1) => throw ChipOnly.Method("UsbMidi.NoteOff");

    /// <summary>
    /// Turns a knob or pedal: <paramref name="controller"/> at <paramref name="value"/>, 0 to 127. One without a name is
    /// its number, 0 to 127: <c>(MidiController)74</c>.
    /// </summary>
    public static void ControlChange(MidiController controller, int value, int channel = 1) =>
        throw ChipOnly.Method("UsbMidi.ControlChange");

    /// <summary>
    /// Chooses the instrument, 0 to 127 (many programs show them as 1 to 128).
    /// </summary>
    public static void ProgramChange(int program, int channel = 1) => throw ChipOnly.Method("UsbMidi.ProgramChange");

    /// <summary>Bends the channel's notes, -8192 (down) to 8191 (up); 0 is no bend. How far is the instrument's choice, often two semitones.</summary>
    public static void PitchBend(int bend, int channel = 1) => throw ChipOnly.Method("UsbMidi.PitchBend");

    /// <summary>Sends <paramref name="message"/>: one read, passed on, or one made with <see cref="MidiMessage"/>'s constructor.</summary>
    public static void Send(MidiMessage message) => throw ChipOnly.Method("UsbMidi.Send");

    /// <summary>The next message the PC sent, when there is one: true, and <paramref name="message"/>. It never waits.</summary>
    public static bool TryRead(out MidiMessage message) => throw ChipOnly.Method("UsbMidi.TryRead");
}

/// <summary>
/// A MIDI channel message, <see cref="UsbMidi.TryRead"/>'s: what it is (<see cref="Kind"/>), its channel, and its one or
/// two numbers, under the name each kind has for them.
/// </summary>
/// <remarks>A struct of 4 bytes, no heap. Its members work on .NET as well.</remarks>
public readonly struct MidiMessage
{
    private readonly int _value; // the status byte, then the two data bytes, from the lowest bits

    /// <summary>
    /// A message of <paramref name="kind"/> on <paramref name="channel"/>, 1 to 16, with its data bytes as they are sent,
    /// 0 to 127 each; <paramref name="second"/> is 0 for a kind that has one alone.
    /// </summary>
    public MidiMessage(MidiMessageKind kind, int channel, int first, int second = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan((int)kind, (int)MidiMessageKind.NoteOff, nameof(kind));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((int)kind, (int)MidiMessageKind.PitchBend, nameof(kind));
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 16);
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(first, 127);
        ArgumentOutOfRangeException.ThrowIfNegative(second);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(second, 127);
        _value = (int)kind << 4 | (channel - 1) | first << 8 | second << 16;
    }

    /// <summary>What the message is. A Note On of velocity 0 means the note's end, and is a <see cref="MidiMessageKind.NoteOff"/> here.</summary>
    public MidiMessageKind Kind
    {
        get
        {
            var kind = (MidiMessageKind)(_value >> 4 & 15);
            return kind == MidiMessageKind.NoteOn && Second == 0 ? MidiMessageKind.NoteOff : kind;
        }
    }

    /// <summary>The channel, 1 to 16.</summary>
    public int Channel => (_value & 15) + 1;

    /// <summary>The first data byte, 0 to 127: a note, a controller, a program.</summary>
    public int First => _value >> 8 & 127;

    /// <summary>The second data byte, 0 to 127: a velocity, a controller's value; 0 for a kind with one alone.</summary>
    public int Second => _value >> 16 & 127;

    /// <summary>The note of a NoteOn, NoteOff or KeyPressure.</summary>
    public MidiNote Note => (MidiNote)First;

    /// <summary>How hard the key of a NoteOn was hit, 1 to 127.</summary>
    public int Velocity => Second;

    /// <summary>The controller of a ControlChange, whose new value is <see cref="Second"/>.</summary>
    public MidiController Controller => (MidiController)First;

    /// <summary>The bend of a PitchBend, -8192 to 8191.</summary>
    public int Bend => (First | Second << 7) - 8192;
}

/// <summary>What a <see cref="MidiMessage"/> is.</summary>
public enum MidiMessageKind
{
    /// <summary>A note ends: <see cref="MidiMessage.Note"/>.</summary>
    NoteOff = 8,

    /// <summary>A note starts: <see cref="MidiMessage.Note"/>, <see cref="MidiMessage.Velocity"/>.</summary>
    NoteOn = 9,

    /// <summary>One key held is pressed harder: <see cref="MidiMessage.Note"/>, and how hard, <see cref="MidiMessage.Second"/>.</summary>
    KeyPressure = 10,

    /// <summary>A knob or pedal moves: <see cref="MidiMessage.Controller"/>, and its value, <see cref="MidiMessage.Second"/>.</summary>
    ControlChange = 11,

    /// <summary>Another instrument: <see cref="MidiMessage.First"/>.</summary>
    ProgramChange = 12,

    /// <summary>The keys held are pressed harder: how hard, <see cref="MidiMessage.First"/>.</summary>
    ChannelPressure = 13,

    /// <summary>The pitch wheel moves: <see cref="MidiMessage.Bend"/>.</summary>
    PitchBend = 14,
}

/// <summary>The controllers of <see cref="UsbMidi.ControlChange"/> in common use; any other is its number, 0 to 127.</summary>
public enum MidiController
{
    /// <summary>The modulation wheel: vibrato, usually.</summary>
    ModulationWheel = 1,

    /// <summary>The channel's volume.</summary>
    Volume = 7,

    /// <summary>Left (0) to right (127); 64 is the middle.</summary>
    Pan = 10,

    /// <summary>A volume within the volume, for swells.</summary>
    Expression = 11,

    /// <summary>The sustain pedal: down from 64 on, up below.</summary>
    SustainPedal = 64,

    /// <summary>Every note of the channel ends; its value is 0.</summary>
    AllNotesOff = 123,
}

/// <summary>
/// A note, by its name and octave: the 88 keys of a piano, A0 to C8, where C4 is middle C, note 60. A black key has the
/// name of the white one below it with Sharp: B flat is ASharp. Any other of MIDI's notes is its number, 0 to 127:
/// <c>(MidiNote)12</c>.
/// </summary>
public enum MidiNote
{
    /// <summary>A of octave 0, the lowest key of a piano.</summary>
    A0 = 21,

    /// <summary>A sharp (B flat) of octave 0.</summary>
    ASharp0 = 22,

    /// <summary>B of octave 0.</summary>
    B0 = 23,

    /// <summary>C of octave 1.</summary>
    C1 = 24,

    /// <summary>C sharp (D flat) of octave 1.</summary>
    CSharp1 = 25,

    /// <summary>D of octave 1.</summary>
    D1 = 26,

    /// <summary>D sharp (E flat) of octave 1.</summary>
    DSharp1 = 27,

    /// <summary>E of octave 1.</summary>
    E1 = 28,

    /// <summary>F of octave 1.</summary>
    F1 = 29,

    /// <summary>F sharp (G flat) of octave 1.</summary>
    FSharp1 = 30,

    /// <summary>G of octave 1.</summary>
    G1 = 31,

    /// <summary>G sharp (A flat) of octave 1.</summary>
    GSharp1 = 32,

    /// <summary>A of octave 1.</summary>
    A1 = 33,

    /// <summary>A sharp (B flat) of octave 1.</summary>
    ASharp1 = 34,

    /// <summary>B of octave 1.</summary>
    B1 = 35,

    /// <summary>C of octave 2.</summary>
    C2 = 36,

    /// <summary>C sharp (D flat) of octave 2.</summary>
    CSharp2 = 37,

    /// <summary>D of octave 2.</summary>
    D2 = 38,

    /// <summary>D sharp (E flat) of octave 2.</summary>
    DSharp2 = 39,

    /// <summary>E of octave 2.</summary>
    E2 = 40,

    /// <summary>F of octave 2.</summary>
    F2 = 41,

    /// <summary>F sharp (G flat) of octave 2.</summary>
    FSharp2 = 42,

    /// <summary>G of octave 2.</summary>
    G2 = 43,

    /// <summary>G sharp (A flat) of octave 2.</summary>
    GSharp2 = 44,

    /// <summary>A of octave 2.</summary>
    A2 = 45,

    /// <summary>A sharp (B flat) of octave 2.</summary>
    ASharp2 = 46,

    /// <summary>B of octave 2.</summary>
    B2 = 47,

    /// <summary>C of octave 3.</summary>
    C3 = 48,

    /// <summary>C sharp (D flat) of octave 3.</summary>
    CSharp3 = 49,

    /// <summary>D of octave 3.</summary>
    D3 = 50,

    /// <summary>D sharp (E flat) of octave 3.</summary>
    DSharp3 = 51,

    /// <summary>E of octave 3.</summary>
    E3 = 52,

    /// <summary>F of octave 3.</summary>
    F3 = 53,

    /// <summary>F sharp (G flat) of octave 3.</summary>
    FSharp3 = 54,

    /// <summary>G of octave 3.</summary>
    G3 = 55,

    /// <summary>G sharp (A flat) of octave 3.</summary>
    GSharp3 = 56,

    /// <summary>A of octave 3.</summary>
    A3 = 57,

    /// <summary>A sharp (B flat) of octave 3.</summary>
    ASharp3 = 58,

    /// <summary>B of octave 3.</summary>
    B3 = 59,

    /// <summary>C of octave 4: middle C, about 262 Hz.</summary>
    C4 = 60,

    /// <summary>C sharp (D flat) of octave 4.</summary>
    CSharp4 = 61,

    /// <summary>D of octave 4.</summary>
    D4 = 62,

    /// <summary>D sharp (E flat) of octave 4.</summary>
    DSharp4 = 63,

    /// <summary>E of octave 4.</summary>
    E4 = 64,

    /// <summary>F of octave 4.</summary>
    F4 = 65,

    /// <summary>F sharp (G flat) of octave 4.</summary>
    FSharp4 = 66,

    /// <summary>G of octave 4.</summary>
    G4 = 67,

    /// <summary>G sharp (A flat) of octave 4.</summary>
    GSharp4 = 68,

    /// <summary>A of octave 4: 440 Hz, what instruments tune to.</summary>
    A4 = 69,

    /// <summary>A sharp (B flat) of octave 4.</summary>
    ASharp4 = 70,

    /// <summary>B of octave 4.</summary>
    B4 = 71,

    /// <summary>C of octave 5.</summary>
    C5 = 72,

    /// <summary>C sharp (D flat) of octave 5.</summary>
    CSharp5 = 73,

    /// <summary>D of octave 5.</summary>
    D5 = 74,

    /// <summary>D sharp (E flat) of octave 5.</summary>
    DSharp5 = 75,

    /// <summary>E of octave 5.</summary>
    E5 = 76,

    /// <summary>F of octave 5.</summary>
    F5 = 77,

    /// <summary>F sharp (G flat) of octave 5.</summary>
    FSharp5 = 78,

    /// <summary>G of octave 5.</summary>
    G5 = 79,

    /// <summary>G sharp (A flat) of octave 5.</summary>
    GSharp5 = 80,

    /// <summary>A of octave 5.</summary>
    A5 = 81,

    /// <summary>A sharp (B flat) of octave 5.</summary>
    ASharp5 = 82,

    /// <summary>B of octave 5.</summary>
    B5 = 83,

    /// <summary>C of octave 6.</summary>
    C6 = 84,

    /// <summary>C sharp (D flat) of octave 6.</summary>
    CSharp6 = 85,

    /// <summary>D of octave 6.</summary>
    D6 = 86,

    /// <summary>D sharp (E flat) of octave 6.</summary>
    DSharp6 = 87,

    /// <summary>E of octave 6.</summary>
    E6 = 88,

    /// <summary>F of octave 6.</summary>
    F6 = 89,

    /// <summary>F sharp (G flat) of octave 6.</summary>
    FSharp6 = 90,

    /// <summary>G of octave 6.</summary>
    G6 = 91,

    /// <summary>G sharp (A flat) of octave 6.</summary>
    GSharp6 = 92,

    /// <summary>A of octave 6.</summary>
    A6 = 93,

    /// <summary>A sharp (B flat) of octave 6.</summary>
    ASharp6 = 94,

    /// <summary>B of octave 6.</summary>
    B6 = 95,

    /// <summary>C of octave 7.</summary>
    C7 = 96,

    /// <summary>C sharp (D flat) of octave 7.</summary>
    CSharp7 = 97,

    /// <summary>D of octave 7.</summary>
    D7 = 98,

    /// <summary>D sharp (E flat) of octave 7.</summary>
    DSharp7 = 99,

    /// <summary>E of octave 7.</summary>
    E7 = 100,

    /// <summary>F of octave 7.</summary>
    F7 = 101,

    /// <summary>F sharp (G flat) of octave 7.</summary>
    FSharp7 = 102,

    /// <summary>G of octave 7.</summary>
    G7 = 103,

    /// <summary>G sharp (A flat) of octave 7.</summary>
    GSharp7 = 104,

    /// <summary>A of octave 7.</summary>
    A7 = 105,

    /// <summary>A sharp (B flat) of octave 7.</summary>
    ASharp7 = 106,

    /// <summary>B of octave 7.</summary>
    B7 = 107,

    /// <summary>C of octave 8, the highest key of a piano.</summary>
    C8 = 108,
}
