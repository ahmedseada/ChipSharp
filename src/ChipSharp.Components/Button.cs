using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A push button (or any switch) on a pin, debounced: its contacts bounce for a few milliseconds when it is pressed and
/// let go, and the button counts a change only once the pin has stayed at its new level for 10 ms. Make one for each
/// button; <c>new</c> makes the pin an input (with its pull-up, for a button to GND) and reads where it is; then call
/// <see cref="Update"/> often, from the program's loop:
/// <code>
/// var button = new Button(pin: 2);          // between GPIO 2 and GND, the pin's pull-up on
/// while (true)
/// {
///     button.Update();
///     if (button.Pressed) Pin.Toggle(25);   // once a press, however much the contacts bounce
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A mechanical contact bounces for typically under 10 ms when it closes or opens; Jack Ganssle measured most under
/// 6 ms, a few far longer ("A Guide to Debouncing", 2004, part 1). The debouncing is Bounce2's (Thomas Fredericks,
/// Bounce2.cpp, its default mode, <c>interval(10)</c>): <see cref="Update"/> reads the pin and notes the time each read
/// differs from the one before; once a read has been the same for the debounce time since, and differs from the
/// debounced state, that state changes. So a press counts 10 ms after the last bounce, and a glitch shorter than 10 ms
/// counts not at all. Its steps are <see cref="Step"/>, which runs on .NET too.
/// </para>
/// <para>
/// By default the button is active low, between the pin and GND with the pin's own pull-up, which every chip has: the
/// pin reads high until the button pulls it low. With <c>activeLow: false</c> it is active high, the pin an input with
/// no pull: wire a pull-down resistor (or a button module that drives the pin). Times come from
/// <see cref="Stopwatch.GetTimestamp"/>, microseconds on a chip, kept as its low 32 bits and compared by subtraction,
/// which is right for any debounce time up to 35 minutes.
/// </para>
/// <para>
/// <see cref="Update"/> must run at least once while the button is pressed for longer than the debounce time, and best
/// every millisecond or so: a press counts at the first <see cref="Update"/> 10 ms after the last bounce. It does not
/// wait, so a timer's interrupt handler can call it (<c>Timing.EveryMilliseconds(1)</c>), but a struct is not a value
/// a handler can share with <c>Main</c> (C# cannot make it volatile, and <c>chipsharp check</c> refuses a struct field
/// the handler and <c>Main</c> both use): keep the button in a static field the handler alone uses, made in its
/// initializer (<c>static Button button = new Button(2);</c>, which runs before <c>Main</c>), and share what it found
/// in a <c>static volatile int</c>. Or keep the state in <c>static volatile int</c> fields and call <see cref="Step"/>.
/// </para>
/// <para>
/// A struct of 12 bytes (11 on the Uno) and no heap, so a program has as many buttons as it has pins, on a chip
/// without a heap too. Nothing allocates and nothing stops the program; a button made with <c>default</c> rather than
/// <c>new</c> has no pin and never changes, nor does one on a pin number outside 0 to 254.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Step"/> by PC unit tests (bounces shorter than the debounce time, a glitch, a
/// long press, a release, the clock going round); the struct by a PC test that checks and lowers a program of it as
/// chipsharp does for the Uno and the CH32V003 (no heap, no floating-point code). Builds for each chip, their sizes,
/// and runs in the simulators and on a board come later: a real button on a board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Input(int, Pull)"/>, <see cref="Pin.Read"/> and <see cref="Stopwatch.GetTimestamp"/>:
/// ChipSharp compiles what a program calls of it with the program, and nothing of it into one that does not. On .NET
/// itself <c>new</c> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Button
{
    /// <summary>In <see cref="Step"/>'s state: the debounced state, set while the button is down (pressed).</summary>
    public const int StateDown = 1;

    /// <summary>In <see cref="Step"/>'s state: the pin as last read, set when it read "down".</summary>
    public const int StateRead = 2;

    /// <summary>In <see cref="Step"/>'s state: set when the debounced state changed at that step.</summary>
    public const int StateChanged = 4;

    private readonly byte _pin;            // the pin + 1, so that 0 (a button made with default) is none
    private readonly bool _activeHigh;
    private byte _state;                   // Step's
    private int _since;                    // when the pin last read otherwise than the time before
    private readonly int _debounce;        // in microseconds

    /// <summary>
    /// A button on <paramref name="pin"/>: makes it an input, with the pin's pull-up when <paramref name="activeLow"/>
    /// (a button to GND, the default), else with no pull (a button to the supply, with a pull-down resistor); reads it,
    /// so a button held at start-up is <see cref="Down"/> at once. A change counts once the pin has stayed at its new
    /// level for <paramref name="debounceMilliseconds"/> (10 by default; 0 counts every change).
    /// </summary>
    public Button(int pin, bool activeLow = true, int debounceMilliseconds = 10)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        _activeHigh = !activeLow;
        _debounce = debounceMilliseconds > 0 ? debounceMilliseconds * 1000 : 0;
        if (activeLow)
        {
            Pin.Input(_pin - 1, Pull.Up);
        }
        else
        {
            Pin.Input(_pin - 1);
        }

        _since = Now();
        _state = (byte)(Read() ? StateDown | StateRead : 0);
    }

    /// <summary>
    /// Reads the pin and debounces it; true when the debounced state changed at this call (the button was pressed or
    /// let go): then <see cref="Pressed"/> or <see cref="Released"/> says which. It does not wait.
    /// </summary>
    public bool Update()
    {
        if (_pin == 0)
        {
            return false;
        }

        _state = (byte)Step(_state, Read(), Now(), ref _since, _debounce);
        return (_state & StateChanged) != 0;
    }

    /// <summary>Whether the button is down (pressed), debounced: as the last <see cref="Update"/> found it.</summary>
    public readonly bool Down => (_state & StateDown) != 0;

    /// <summary>Whether the last <see cref="Update"/> found the button pressed: true for that one call only.</summary>
    public readonly bool Pressed => (_state & (StateChanged | StateDown)) == (StateChanged | StateDown);

    /// <summary>Whether the last <see cref="Update"/> found the button let go: true for that one call only.</summary>
    public readonly bool Released => (_state & (StateChanged | StateDown)) == StateChanged;

    /// <summary>
    /// One step of the debouncing, for a program that keeps the state itself (e.g. in <c>static volatile int</c> fields
    /// an interrupt handler shares): the new state, from <paramref name="state"/> (what Step gave last time; 0 at the
    /// start, up), whether the pin reads "down" now (<paramref name="down"/>) and the time now in microseconds
    /// (<paramref name="now"/>, e.g. the low 32 bits of <see cref="Stopwatch.GetTimestamp"/>). When the read differs from
    /// the one before, <paramref name="since"/> becomes <paramref name="now"/>; when it has been the same for
    /// <paramref name="debounce"/> microseconds since and differs from the debounced state, the debounced state takes it.
    /// The state's bits: <see cref="StateDown"/> the debounced state, <see cref="StateRead"/> the read, and
    /// <see cref="StateChanged"/> set when the debounced state changed at this step.
    /// </summary>
    public static int Step(int state, bool down, int now, ref int since, int debounce)
    {
        var read = down ? StateRead : 0;
        if ((state & StateRead) != read)
        {
            // the pin moved: the time starts again
            since = now;
        }

        var debounced = down ? StateDown : 0;
        if ((state & StateDown) != debounced && (uint)(now - since) >= (uint)debounce)
        {
            since = now;
            return debounced | read | StateChanged;
        }

        return (state & StateDown) | read;
    }

    /// <summary>Whether the pin reads "down": low for an active-low button, high for an active-high one.</summary>
    private readonly bool Read() => Pin.Read(_pin - 1) == _activeHigh;

    /// <summary>The time now, in microseconds: the low 32 bits of the chip's clock.</summary>
    private static int Now() => (int)Stopwatch.GetTimestamp();
}
