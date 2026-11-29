using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A 4x4 membrane keypad (16 keys, "123A" / "456B" / "789C" / "*0#D"; Wokwi's too) on eight pins, its rows R1 to R4 and
/// its columns C1 to C4: a key joins its row to its column. Make one with its pins, then call <see cref="Read"/> often
/// (every 10 ms or so): it gives each key once as it is pressed:
/// <code>
/// var keys = new Keypad(firstRow: 2, firstColumn: 6);          // R1-R4 on D2-D5, C1-C4 on D6-D9 (the Uno)
/// while (true)
/// {
///     var key = keys.Read();                                   // '\0': nothing new
///     if (key != '\0') { Console.WriteLine(key); }
///     Timing.DelayMilliseconds(10);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The scan as Mark Stanley's and Alexander Brevig's Keypad library does it, rows and columns the other way round
/// (either works): the columns are inputs with the pull-up; each row in turn is driven low, its four columns read (a
/// pressed key's column reads low), then driven high a moment, so the line is back up before the next row, and let go
/// (an input with the pull-up). One row is driven at a time, so two keys pressed together never join two outputs. A
/// scan takes 4 × (drive, 4 reads, release): about 0.3 ms on the Uno, a few microseconds on the others.
/// <see cref="Scan"/> gives the 16 keys as 16 bits, bit 4 × row + column (row and column from 0, R1 and C1).
/// </para>
/// <para>
/// One key at a time: <see cref="Decode"/> says whether the bits are no key, one, or several. A keypad has no diodes,
/// so three keys pressed at three corners of a rectangle make the fourth look pressed too; several keys are taken as no
/// key, which covers that. A key must read the same for 10 ms (the Keypad library's debounce) before
/// <see cref="Update()"/> takes it, so the bounces of a contact as it closes or opens do not count; <see cref="Read"/>
/// is <see cref="Update()"/> giving the key when it is newly pressed. A key pressed and let go between two calls is not
/// seen: call it at least every 10 to 20 ms. <see cref="Key"/> is the layout; for another, use <see cref="Decode"/>'s
/// row and column. The debounce takes the scan and the time as numbers (<see cref="Update(uint, int)"/>), so it runs on
/// .NET too.
/// </para>
/// <para>
/// A struct of 16 bytes and no heap: several keypads at once, on a chip without a heap too. Keep it in a local or a
/// static field that is not <c>readonly</c>: <see cref="Read"/> and <see cref="Update()"/> change it. A keypad made
/// with <c>default</c> rather than <c>new</c> has no pins: it scans no key. Nothing waits, so an interrupt handler
/// could call it, but polling from Main is the usual way. Any voltage: the keypad is only switches.
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, each key's place in the layout, the decoding of one key, two and the
/// fourth corner of a rectangle, and the debounce over calls (bounces, a key held, released, two pressed together).
/// And a PC test that checks and lowers it in a program as <c>chipsharp check</c> and <c>build</c> do for the Uno and
/// the CH32V003 (no heap, no floating point). Builds for each chip, runs in the simulators and on a board
/// come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Input(int, Pull)"/>, <see cref="Pin.Write"/> and
/// <see cref="Pin.Read"/>, and <see cref="Environment.TickCount"/>: ChipSharp compiles what a
/// program calls of it with the program, and nothing of it into one that does not. The static methods and <see cref="Update(uint, int)"/> run on
/// .NET too; the rest reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Keypad
{
    private const int DebounceMilliseconds = 10;

    // each pin + 1, so that 0 (a keypad made with default) is pin -1, which Pin ignores (and reads low)
    private readonly byte _r1, _r2, _r3, _r4, _c1, _c2, _c3, _c4;
    private byte _seen;                    // the key the last scans saw, 1 + its bit; 0 none
    private byte _taken;                   // the key the debounce took; 0 none
    private int _since;                    // when _seen began: Environment.TickCount

    /// <summary>
    /// The keypad whose rows R1 to R4 are on <paramref name="r1"/> to <paramref name="r4"/> and columns C1 to C4 on
    /// <paramref name="c1"/> to <paramref name="c4"/>: makes all eight inputs with the pull-up.
    /// </summary>
    public Keypad(int r1, int r2, int r3, int r4, int c1, int c2, int c3, int c4)
    {
        _r1 = Stored(r1);
        _r2 = Stored(r2);
        _r3 = Stored(r3);
        _r4 = Stored(r4);
        _c1 = Stored(c1);
        _c2 = Stored(c2);
        _c3 = Stored(c3);
        _c4 = Stored(c4);
        _seen = 0;
        _taken = 0;
        _since = 0;
        Pin.Input(_r1 - 1, Pull.Up);
        Pin.Input(_r2 - 1, Pull.Up);
        Pin.Input(_r3 - 1, Pull.Up);
        Pin.Input(_r4 - 1, Pull.Up);
        Pin.Input(_c1 - 1, Pull.Up);
        Pin.Input(_c2 - 1, Pull.Up);
        Pin.Input(_c3 - 1, Pull.Up);
        Pin.Input(_c4 - 1, Pull.Up);
    }

    /// <summary>
    /// The keypad whose rows are on the four pins from <paramref name="firstRow"/> and columns on the four from
    /// <paramref name="firstColumn"/> (the 8 wires in a row, as the keypad's connector has them: R1 to R4, then C1 to
    /// C4).
    /// </summary>
    public Keypad(int firstRow, int firstColumn)
        : this(firstRow, firstRow + 1, firstRow + 2, firstRow + 3,
            firstColumn, firstColumn + 1, firstColumn + 2, firstColumn + 3)
    {
    }

    /// <summary>
    /// The key the debounce took, from the last <see cref="Update()"/> or <see cref="Read"/>: '\0' when none (or
    /// several).
    /// </summary>
    public readonly char Pressed => _taken == 0 ? '\0' : Key((_taken - 1) >> 2, (_taken - 1) & 3);

    /// <summary>
    /// Scans and debounces, and gives the key that is newly pressed, once: '\0' when none is, one already given is
    /// still held, or several are.
    /// </summary>
    public char Read() => Update() ? Pressed : '\0';

    /// <summary>
    /// Scans and debounces: true when the key taken changed (one pressed, let go, or another), <see cref="Pressed"/>
    /// now the new one.
    /// </summary>
    public bool Update() => Update(Scan(), Environment.TickCount);

    /// <summary>
    /// The debounce, over a <paramref name="scan"/> (<see cref="Scan"/>'s bits) at the time
    /// <paramref name="milliseconds"/> (<see cref="Environment.TickCount"/>): a key, or none, that the scans have seen
    /// for 10 ms is taken. True when that changed the key taken.
    /// </summary>
    public bool Update(uint scan, int milliseconds)
    {
        var seen = Decode(scan, out var row, out var column) == 1 ? (byte)(row * 4 + column + 1) : (byte)0;
        if (seen != _seen)
        {
            _seen = seen;
            _since = milliseconds;
            return false;
        }

        if (seen == _taken || milliseconds - _since < DebounceMilliseconds)
        {
            return false;
        }

        _taken = seen;
        return true;
    }

    /// <summary>
    /// The keys pressed now, one bit each: bit 4 × row + column, rows and columns from 0 (R1, C1). Several bits for
    /// several keys, and for the fourth corner a rectangle of three makes. 0 for a keypad with no pins.
    /// </summary>
    public readonly uint Scan() =>
        _r1 == 0 ? 0 : Row(_r1 - 1) | Row(_r2 - 1) << 4 | Row(_r3 - 1) << 8 | Row(_r4 - 1) << 12;

    /// <summary>
    /// How many keys <paramref name="scan"/> has: 0 (none), 1 (one, at <paramref name="row"/> and
    /// <paramref name="column"/>, from 0) or 2 (several, and no key's place: -1).
    /// </summary>
    public static int Decode(uint scan, out int row, out int column)
    {
        scan &= 0xFFFF;
        if (scan == 0 || (scan & (scan - 1)) != 0)
        {
            row = -1;
            column = -1;
            return scan == 0 ? 0 : 2;
        }

        var bit = 0;
        while ((scan & 1) == 0)
        {
            scan >>= 1;
            bit++;
        }

        row = bit >> 2;
        column = bit & 3;
        return 1;
    }

    /// <summary>
    /// The key at <paramref name="row"/> and <paramref name="column"/> (from 0) of "123A456B789C*0#D"; '\0' off the
    /// keypad.
    /// </summary>
    public static char Key(int row, int column) =>
        (uint)row < 4 && (uint)column < 4 ? (char)Layout[row * 4 + column] : '\0';

    /// <summary>The keys, row by row: constant data, in flash.</summary>
    private static ReadOnlySpan<byte> Layout => "123A456B789C*0#D"u8;

    /// <summary>
    /// One row's keys as 4 bits, C1 the lowest: the row driven low, its columns read, then high and let go.
    /// </summary>
    private readonly uint Row(int row)
    {
        Pin.Write(row, false);    // the level first: Output keeps the pin's latch, which Input's pull-up left high
        Pin.Output(row);
        var keys = (Pin.Read(_c1 - 1) ? 0u : 1u) | (Pin.Read(_c2 - 1) ? 0u : 2u)
            | (Pin.Read(_c3 - 1) ? 0u : 4u) | (Pin.Read(_c4 - 1) ? 0u : 8u);
        Pin.Write(row, true);
        Pin.Input(row, Pull.Up);
        return keys;
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
