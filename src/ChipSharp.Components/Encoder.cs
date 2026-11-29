using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A rotary encoder with two contacts, A and B (CLK and DT on a KY-040 module), each from its pin to GND: a knob that
/// turns without end, in steps (detents) you feel. Make one for each knob; <c>new</c> makes both pins inputs with their
/// pull-ups; then call <see cref="Update"/> often, and <see cref="Position"/> counts the detents, up clockwise:
/// <code>
/// var knob = new Encoder(a: 2, b: 3);       // CLK on GPIO 2, DT on GPIO 3
/// var button = new Button(4);               // the knob's push switch, SW, is a button
/// while (true)
/// {
///     if (knob.Update() != 0) Console.WriteLine(knob.Position);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A and B close and open a quarter of a cycle apart (quadrature). A KY-040 rests with both open (both pins high, its
/// own 10 kOhm pull-ups and the pins' pull-ups holding them) and goes through one whole cycle of four changes for each
/// detent: turned clockwise, A closes first, then B, then A opens, then B (A falls before B, as Wokwi's KY-040 has it);
/// anticlockwise B goes first. It has 20 detents a turn (some 30). The decoding is Ben Buxton's full-step state table
/// (github.com/buxtronix/arduino, libraries/Rotary/Rotary.cpp, "Rotary encoders, done properly"): it counts a detent
/// only once A and B have gone through the whole valid cycle and come back to rest, so a contact that bounces, a jump
/// of both at once (an invalid change) or half a cycle and back counts nothing. Its steps are <see cref="Step"/>, over
/// a constant table of 28 bytes in flash, which runs on .NET too. An encoder that rests at every half cycle as well
/// (some do, with both closed at alternate detents) counts one for every two detents with this table.
/// </para>
/// <para>
/// <see cref="Update"/> must see every change: turned fast, about 10 detents in 100 ms, that is 400 changes a second,
/// so call it every millisecond or less, or from the program's pin event, run by every change of A and B
/// (<c>Pin.Watch(a); Pin.Watch(b);</c>). It does not wait, so an interrupt handler can call it, but a struct is not a
/// value a handler can share with <c>Main</c> (C# cannot make it volatile, and <c>chipsharp check</c> refuses a struct
/// field the handler and <c>Main</c> both use): keep the encoder in a static field the handler alone uses, made in its
/// initializer, and share the position in a <c>static volatile int</c>:
/// <code>
/// static Encoder knob = new Encoder(2, 3);  // made before Main, used by the handler alone
/// static volatile int position;
///
/// [Interrupt(Event.Pin)]
/// static void Turned() => position += knob.Update();
/// </code>
/// (with <c>Pin.Watch(2); Pin.Watch(3);</c> in <c>Main</c>). Or keep the state in a <c>static volatile int</c> and
/// call <see cref="Step"/>. The handler is not told which pin changed, and needs not be: <see cref="Update"/> reads
/// both. On the CH32V003 a pin event watches one pin of each number (PC3 or PD3, not both), so A and B need pins of
/// different numbers there (e.g. PC3 and PD4).
/// </para>
/// <para>
/// A struct of 8 bytes (7 on the Uno) and no heap: as many encoders as a program has pins for, on a chip without a heap
/// too. Nothing allocates and nothing stops the program; an encoder made with <c>default</c> has no pins and never
/// moves, nor does one on a pin number outside 0 to 254.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Step"/> by PC unit tests (whole cycles both ways, a bounce at each end, an
/// invalid jump, half a cycle and back); the struct by PC tests that check and lower a program of it as chipsharp does
/// for the Uno and the CH32V003 (no heap, its table constant data), and that check one keeping it in a static field
/// its pin event's handler alone uses (passed) and one sharing that field with <c>Main</c> (refused). Builds for each
/// chip, their sizes, and runs in the simulators and on a board come later: a real KY-040 on a board will be its first
/// run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Input(int, Pull)"/> and <see cref="Pin.Read"/>: ChipSharp compiles what a program
/// calls of it with the program, and nothing of it into one that does not. On .NET itself <c>new</c> reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Encoder
{
    // in the table: a detent clockwise (+1) or anticlockwise (-1) ends with this change
    private const int Clockwise = 0x10;
    private const int Anticlockwise = 0x20;

    private readonly byte _a, _b;          // each pin + 1, so that 0 (an encoder made with default) is none
    private byte _state;                   // Step's
    private int _position;

    /// <summary>
    /// An encoder whose A (CLK) is on <paramref name="a"/> and B (DT) on <paramref name="b"/>: makes both inputs with
    /// their pull-ups. <see cref="Position"/> starts at 0.
    /// </summary>
    public Encoder(int a, int b)
    {
        _a = (uint)a < 255 ? (byte)(a + 1) : (byte)0;
        _b = (uint)b < 255 ? (byte)(b + 1) : (byte)0;
        Pin.Input(_a - 1, Pull.Up);
        Pin.Input(_b - 1, Pull.Up);
    }

    /// <summary>
    /// Reads A and B and decodes them: +1 when a detent clockwise ended at this call, -1 when one anticlockwise did,
    /// else 0; <see cref="Position"/> moves by as much. It does not wait.
    /// </summary>
    public int Update()
    {
        if (_a == 0 || _b == 0)
        {
            return 0;
        }

        _state = (byte)Step(_state, Pin.Read(_a - 1), Pin.Read(_b - 1), out var delta);
        _position += delta;
        return delta;
    }

    /// <summary>The detents turned since <c>new</c> (or since it was set), up clockwise, down anticlockwise.</summary>
    public int Position
    {
        readonly get => _position;
        set => _position = value;
    }

    /// <summary>
    /// One step of the decoding, for a program that keeps the state itself (e.g. in a <c>static volatile int</c> an
    /// interrupt handler shares): the new state, from <paramref name="state"/> (what Step gave last time; 0 at the
    /// start) and the pins' levels now (<paramref name="a"/>, <paramref name="b"/>: true for high, the contact open);
    /// <paramref name="delta"/> is +1 when a detent clockwise (A falling first) ended with this change, -1 for one
    /// anticlockwise, else 0. A state outside 0 to 6 counts as 0.
    /// </summary>
    public static int Step(int state, bool a, bool b, out int delta)
    {
        var next = Table[((uint)state < 7 ? state : 0) * 4 + (a ? 2 : 0) + (b ? 1 : 0)];
        delta = (next & Clockwise) != 0 ? 1 : (next & Anticlockwise) != 0 ? -1 : 0;
        return next & 0x0F;
    }

    /// <summary>
    /// Buxton's full-step table (Rotary.cpp's <c>ttable</c>): the next state for each state and the pins' levels (A in
    /// bit 1, B in bit 0), with the detent that ends there. The states: 0 at rest, 1 to 3 clockwise (A fell first: 2,
    /// both closed: 3, B alone closed: 1), 4 to 6 anticlockwise (B fell first: 4, both closed: 6, A alone closed: 5).
    /// Constant data, in flash.
    /// </summary>
    private static ReadOnlySpan<byte> Table =>
    [
        0, 2, 4, 0,                             // 0, at rest: A falls first (01) or B does (10)
        3, 0, 1, 0 | Clockwise,                 // 1, clockwise, B alone closed: both open again, a detent
        3, 2, 0, 0,                             // 2, clockwise, A fell
        3, 2, 1, 0,                             // 3, clockwise, both closed
        6, 0, 4, 0,                             // 4, anticlockwise, B fell
        6, 5, 0, 0 | Anticlockwise,             // 5, anticlockwise, A alone closed: both open again, a detent
        6, 5, 4, 0,                             // 6, anticlockwise, both closed
    ];
}
