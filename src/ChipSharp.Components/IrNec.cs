using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>What <see cref="NecDecoder.Feed"/> made of a burst or a space.</summary>
public enum NecResult : byte
{
    /// <summary>Nothing yet: a frame is under way, or what came was not NEC.</summary>
    None = 0,

    /// <summary>A whole frame: <see cref="NecDecoder.Address"/> and <see cref="NecDecoder.Command"/> are its.</summary>
    Frame = 1,

    /// <summary>A repeat code, sent while the key is held: the address and command are the last frame's.</summary>
    Repeat = 2,
}

/// <summary>
/// The NEC infrared protocol's decoder, fed with the bursts and spaces a 38 kHz receiver module sees, each with how
/// long it lasted; it says when they made a frame or a repeat code. <see cref="IrNec"/> feeds it from a pin; a program
/// can feed it itself. It touches no pin and no clock, so it runs on .NET as on a chip.
/// <code>
/// var nec = new NecDecoder();
/// if (nec.Feed(burst: true, microseconds: 560) == NecResult.Frame) { var key = nec.Command; }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The protocol as SB-Projects' "NEC protocol" page and the IRremote library have it: a frame is a 9 ms burst, a 4.5 ms
/// space, 32 bits least significant first (the address, its inverse, the command, its inverse), each a 562.5 us burst
/// and a space of 562.5 us (a 0) or 1687.5 us (a 1), and a last 562.5 us burst; while the key is held, a repeat code (a
/// 9 ms burst, a 2.25 ms space and a 562.5 us burst) follows every 108 ms. Extended NEC sends a 16-bit address instead
/// of the address and its inverse: <see cref="Extended"/>, and <see cref="Address"/> is then the 16 bits, the first
/// byte the low one. A command whose inverse does not match is no frame.
/// </para>
/// <para>
/// Each time may be off by a quarter, as IRremote allows (receivers stretch bursts and shorten spaces by tens of
/// microseconds); anything else, a burst or space of no NEC length, starts again from the leader. A repeat code counts
/// only after a frame with no silence of more than 150 ms since. A struct of 12 bytes and no heap.
/// </para>
/// </remarks>
public struct NecDecoder
{
    private const int LeaderBurst = 9_000;
    private const int LeaderSpace = 4_500;
    private const int RepeatSpace = 2_250;
    private const int Unit = 562;                  // a bit's burst, a 0's space and the last burst: 562.5 us
    private const int OneSpace = 1_687;            // a 1's space: 1687.5 us
    private const int Silence = 150_000;           // a space longer than this ends a key's repeats

    // where it is
    private const byte Idle = 0;                   // waiting for a leader's burst
    private const byte Leader = 1;                 // after it: a frame's space or a repeat's
    private const byte RepeatEnd = 2;              // after a repeat's space: its last burst
    private const byte BitBurst = 3;               // a bit's burst, or after the 32nd the last burst
    private const byte BitSpace = 4;               // a bit's space: 0 or 1

    private uint _bits;
    private byte _state;
    private byte _count;                           // the bits so far
    private bool _held;                            // a frame came, with no silence since: a repeat repeats it
    private byte _command;
    private ushort _address;
    private bool _extended;

    /// <summary>The last frame's address: 0 to 255, or with <see cref="Extended"/> 0 to 65535.</summary>
    public readonly int Address => _address;

    /// <summary>The last frame's command, 0 to 255: Wokwi's remote's Power is 162.</summary>
    public readonly int Command => _command;

    /// <summary>True when the last frame's address was 16 bits (extended NEC), not a byte and its inverse.</summary>
    public readonly bool Extended => _extended;

    /// <summary>True when a frame or repeat code is under way: past its leader's burst, not yet at its end.</summary>
    public readonly bool Receiving => _state != Idle;

    /// <summary>
    /// Takes the next burst (<paramref name="burst"/> true: the receiver's output was low) or space (high), which
    /// lasted <paramref name="microseconds"/>. <see cref="NecResult.Frame"/> when it ended a frame,
    /// <see cref="NecResult.Repeat"/> a repeat code after one, <see cref="NecResult.None"/> otherwise.
    /// </summary>
    public NecResult Feed(bool burst, int microseconds)
    {
        switch (_state)
        {
            case Leader:
                if (!burst && Near(microseconds, LeaderSpace))
                {
                    _state = BitBurst;
                    _count = 0;
                    _bits = 0;
                    return NecResult.None;
                }

                if (!burst && Near(microseconds, RepeatSpace))
                {
                    _state = RepeatEnd;
                    return NecResult.None;
                }

                break;

            case RepeatEnd:
                if (burst && Near(microseconds, Unit))
                {
                    _state = Idle;
                    return _held ? NecResult.Repeat : NecResult.None;
                }

                break;

            case BitBurst:
                if (burst && Near(microseconds, Unit))
                {
                    if (_count < 32)
                    {
                        _state = BitSpace;
                        return NecResult.None;
                    }

                    _state = Idle;
                    return Finish();
                }

                break;

            case BitSpace:
                if (!burst && (Near(microseconds, Unit) || Near(microseconds, OneSpace)))
                {
                    // least significant first: each bit comes in at the top
                    _bits >>= 1;
                    if (microseconds > (Unit + OneSpace) / 2)
                    {
                        _bits |= 0x8000_0000;
                    }

                    _count++;
                    _state = BitBurst;
                    return NecResult.None;
                }

                break;
        }

        // idle, or what came was not NEC there: it may be a new leader
        _state = Idle;
        if (burst && Near(microseconds, LeaderBurst))
        {
            _state = Leader;
        }
        else if (!burst && microseconds > Silence)
        {
            _held = false;
        }

        return NecResult.None;
    }

    /// <summary>Back to waiting for a leader, keeping the last frame (a repeat code still repeats it).</summary>
    public void Restart() => _state = Idle;

    /// <summary>The 32 bits as a frame: its command must come with its inverse.</summary>
    private NecResult Finish()
    {
        var low = (int)(_bits & 0xFF);
        var high = (int)((_bits >> 8) & 0xFF);
        var command = (int)((_bits >> 16) & 0xFF);
        if ((command ^ (int)(_bits >> 24)) != 0xFF)
        {
            return NecResult.None;
        }

        _extended = (low ^ high) != 0xFF;
        _address = (ushort)(_extended ? high << 8 | low : low);
        _command = (byte)command;
        _held = true;
        return NecResult.Frame;
    }

    /// <summary>True when <paramref name="microseconds"/> is within a quarter of <paramref name="nominal"/>.</summary>
    private static bool Near(int microseconds, int nominal) =>
        microseconds >= nominal - nominal / 4 && microseconds <= nominal + nominal / 4;
}

/// <summary>
/// An infrared receiver module for 38 kHz (a VS1838B, a TSOP382xx, Wokwi's IR receiver) on one pin, decoding the NEC
/// protocol of most small remotes (<see cref="NecDecoder"/>). Either poll it, with <see cref="Receive"/>:
/// <code>
/// var ir = new IrNec(pin: 15);
/// if (ir.Receive(out var address, out var command, out var repeat, timeoutMilliseconds: 500))
/// {
///     Console.WriteLine(command);                  // 162: Power, on Wokwi's remote (address 0)
/// }
/// </code>
/// or let the pin's event decode it while the program does other things: <see cref="Watch"/> the pin, call
/// <see cref="OnPinChanged"/> from the program's own <c>[Interrupt(Event.Pin)]</c> method, and take what came with
/// <see cref="TryRead"/>:
/// <code>
/// IrNec.Watch(15);
/// while (true) { if (IrNec.TryRead(out var address, out var command, out var repeat)) { ... } }
///
/// [Interrupt(Event.Pin)]
/// static void PinChanged() => IrNec.OnPinChanged();
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The module's output is low while it sees a burst of 38 kHz light and high otherwise; it has its own pull-up, and
/// takes 3.3 or 5 V (power it from the board's logic voltage). NEC's times are multiples of 562.5 us, against Pin.Read
/// loops of 0.2 to 29 us and pin events that start 0.5 to 13 us after the edge on the chips here: either way meets them
/// on every chip, with a quarter's tolerance.
/// </para>
/// <para>
/// <see cref="Receive"/> polls the pin and reads the clock at each look (<see cref="Stopwatch"/>, microseconds on a
/// chip), feeding the decoder the time between changes, until a frame or a repeat code, or the timeout (200 ms unless
/// said) with no frame under way; a frame started before the timeout is waited for (up to 110 ms more). A repeat code
/// says the last frame's address and command, with <c>repeat</c> true. The struct (16 bytes, no heap) keeps the
/// decoder, so a repeat that comes in a later <see cref="Receive"/> still repeats.
/// </para>
/// <para>
/// The pin's event is a program's, not a library's (ChipSharp compiles the <c>[Interrupt]</c> methods of the program
/// only), so the program's method calls <see cref="OnPinChanged"/>, and calls the other drivers that need the event
/// from it too. That method is told no pin, so <see cref="OnPinChanged"/> reads the watched pin and does nothing when
/// it has not changed. One receiver this way, the one <see cref="Watch"/> was given; its state is in static fields
/// (about 24 bytes of RAM), those Main reads volatile. <see cref="TryRead"/> takes each frame or repeat once; one that
/// comes before the last was taken replaces it. On the CH32V003 a watched pin must have an EXTI line of its own (PC3
/// and PD3 share one).
/// </para>
/// <para>
/// How it is tested so far: <see cref="NecDecoder"/> on .NET, fed with the times of frames (Wokwi's remote's keys, an
/// extended address), repeat codes, times off by a fifth (taken) and by two fifths (refused), a wrong inverse, noise
/// bursts and silences; and a PC test that checks and lowers it in a program as <c>chipsharp check</c> and <c>build</c>
/// do for the Uno and the CH32V003 (no heap, no floating point), the pin event's handler too (and refused without one).
/// The pin's side (<see cref="Receive"/>, <see cref="OnPinChanged"/>) runs only on a chip: builds for each chip, runs
/// in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Input(int, Pull)"/>, <see cref="Pin.Read"/>, <see cref="Pin.Watch"/> and
/// <see cref="Stopwatch"/>: ChipSharp compiles what a program calls of it with the program, and nothing of it into one
/// that does not. On .NET itself <c>new</c> and <see cref="Watch"/> reach ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct IrNec
{
    private const int FrameMicroseconds = 110_000;     // a frame's 67.5 ms, a repeat's 108 ms period, and a margin

    private readonly byte _pin;                         // the pin + 1, so that 0 (default) is no pin
    private NecDecoder _decoder;

    // the receiver of the pin's event: what Main and the handler share is volatile
    private static volatile int _watched;               // the watched pin + 1
    private static volatile int _level;                 // its level at the last change: 1 high
    private static volatile int _received;              // 0, or the result << 24 | address << 8 | command
    private static int _edge;                           // the handler's: the clock at the last change (its low 32 bits)
    private static NecDecoder _events;                  // the handler's

    /// <summary>The receiver whose output is on <paramref name="pin"/>: makes it an input with the pull-up.</summary>
    public IrNec(int pin)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        _decoder = default;
        Pin.Input(_pin - 1, Pull.Up);
    }

    /// <summary>
    /// Polls the pin until a frame or a repeat code: true with its <paramref name="address"/> and
    /// <paramref name="command"/> (a repeat's are the last frame's, with <paramref name="repeat"/> true); false, with
    /// 0s, when <paramref name="timeoutMilliseconds"/> passed with no frame under way, or the receiver has no pin.
    /// </summary>
    public bool Receive(out int address, out int command, out bool repeat, int timeoutMilliseconds = 200)
    {
        address = 0;
        command = 0;
        repeat = false;
        var pin = _pin - 1;
        if (pin < 0)
        {
            return false;
        }

        _decoder.Restart();
        var bound = timeoutMilliseconds * 1000;
        var start = Stopwatch.GetTimestamp();
        var edge = start;
        var high = Pin.Read(pin);
        while (true)
        {
            var now = Stopwatch.GetTimestamp();
            if (Pin.Read(pin) != high)
            {
                // the level that ended: low was a burst
                var result = _decoder.Feed(!high, Microseconds(now - edge));
                high = !high;
                edge = now;
                if (result != NecResult.None)
                {
                    address = _decoder.Address;
                    command = _decoder.Command;
                    repeat = result == NecResult.Repeat;
                    return true;
                }
            }
            else if (now - start > bound && (!_decoder.Receiving || now - start > bound + FrameMicroseconds))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Makes <paramref name="pin"/> the receiver of the pin's event: an input with the pull-up, watched
    /// (<see cref="Pin.Watch"/>). The program's <c>[Interrupt(Event.Pin)]</c> method must call
    /// <see cref="OnPinChanged"/>.
    /// </summary>
    public static void Watch(int pin)
    {
        Pin.Input(pin, Pull.Up);
        _level = Pin.Read(pin) ? 1 : 0;
        _received = 0;
        _watched = (uint)pin < 255 ? pin + 1 : 0;
        Pin.Watch(pin);
    }

    /// <summary>
    /// What the program's <c>[Interrupt(Event.Pin)]</c> method calls: when the watched pin has changed, feeds the
    /// decoder the level that ended and keeps what it made of it for <see cref="TryRead"/>. Nothing waits.
    /// </summary>
    public static void OnPinChanged()
    {
        var pin = _watched - 1;
        if (pin < 0)
        {
            return;
        }

        var level = Pin.Read(pin) ? 1 : 0;
        if (level == _level)
        {
            // another pin's change
            return;
        }

        // the difference of two low halves is right for any time under 35 minutes
        var now = (int)Stopwatch.GetTimestamp();
        var lasted = now - _edge;
        _edge = now;
        _level = level;

        // a rise ends a burst
        var result = _events.Feed(level == 1, lasted < 0 ? int.MaxValue : lasted);
        if (result != NecResult.None)
        {
            _received = (int)result << 24 | _events.Address << 8 | _events.Command;
        }
    }

    /// <summary>
    /// Takes the frame or repeat code the pin's event decoded since the last call: true with its
    /// <paramref name="address"/> and <paramref name="command"/> (<paramref name="repeat"/> for a repeat code); false,
    /// with 0s, when nothing came.
    /// </summary>
    public static bool TryRead(out int address, out int command, out bool repeat)
    {
        var received = _received;
        if (received == 0)
        {
            address = 0;
            command = 0;
            repeat = false;
            return false;
        }

        _received = 0;
        address = (received >> 8) & 0xFFFF;
        command = received & 0xFF;
        repeat = received >> 24 == (int)NecResult.Repeat;
        return true;
    }

    /// <summary>Clock ticks (microseconds on a chip) as an int: int.MaxValue past it.</summary>
    private static int Microseconds(long ticks) => ticks < int.MaxValue ? (int)ticks : int.MaxValue;
}
