using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>What <see cref="DmxReceiver.Update"/> found.</summary>
public enum DmxEvent
{
    /// <summary>Nothing new.</summary>
    None = 0,

    /// <summary>A frame of levels came: the slots the program asked for hold them.</summary>
    Frame = 1,

    /// <summary>
    /// A frame with another start code began (<see cref="DmxReceiver.StartCode"/>): its slots are no levels, and are not
    /// stored.
    /// </summary>
    OtherFrame = 2,

    /// <summary>No frame of levels for 1.25 seconds: the slots keep the last levels, and the program decides.</summary>
    SignalLost = 3,
}

/// <summary>
/// Receives DMX512, the protocol of stage lighting, through an RS485 transceiver on a serial port, and keeps the slots
/// the program asks for: a lamp's few, or all 512. Open the port as DMX512 has it, make one with the first slot wanted
/// (the lamp's address), and call <see cref="Update"/> over and over with a buffer as long as the slots wanted:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, Dmx.Baud, UartParity.None, dataBits: 8, UartStopBits.Two);
/// var dmx = new DmxReceiver(port: 1, firstSlot: 17);
/// Bytes8 slots = default;                              // slots 17 to 24
/// while (true)
/// {
///     switch (dmx.Update(slots))
///     {
///         case DmxEvent.Frame: Pwm.Duty(15, slots[0] / 255.0); break;
///         case DmxEvent.SignalLost: Console.WriteLine("no signal"); break;
///     }
/// }
/// </code>
/// DMX512 has no error check: a level can come wrong for a frame, so it must not control anything that could hurt
/// somebody.
/// </summary>
/// <remarks>
/// <para>
/// A frame begins at a break (<see cref="Uart.BreakReceived"/>); the byte after it is the start code, and the slots
/// follow (<see cref="Dmx"/> says where the numbers come from). Bytes before the first break, and bytes past slot 512,
/// are dropped, and nothing is ever written past the buffer. <see cref="DmxEvent.Frame"/> comes with the last slot the
/// program asked for, or, when a frame ends before it, at the next break: <see cref="Count"/> says how many came.
/// </para>
/// <para>
/// The serial port's interrupt receives the bytes into the runtime's buffer, 11.2 ms of them on a chip that keeps 256,
/// 2.8 ms with 64, 0.7 ms with the CH32V003's 16 (docs/components/dmx-lin.md has each chip). A program that calls
/// <see cref="Update"/> less often than that loses bytes, and the slots after them would come out in the wrong places:
/// Update sees that the buffer was full, drops the rest of that frame, and counts it in <see cref="Lost"/>. A program
/// that is busy for longer calls it from the port's event instead (<c>Uart.Watch</c>, <c>[Interrupt(Event.Uart)]</c>),
/// with the receiver in a static field its handler alone uses. There it does not see that a buffer of 16 bytes was full,
/// as 16 bytes at once are what a port with a FIFO brings: on the CH32V003 no other handler may take more than 0.6 ms.
/// </para>
/// <para>
/// A UART takes a line that stays low for a whole character as a break, not only one of 88 us, and it does not tell the
/// program which bytes came damaged. So noise can change a level, and noise that looks like a break or hides a byte moves
/// the slots after it, until the next frame 23 ms later.
/// </para>
/// <para>
/// A struct of a few fields, no heap. On .NET itself it reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; the logic is <see cref="DmxReceiverCore{TPort}"/>, which runs there
/// too.
/// </para>
/// </remarks>
public struct DmxReceiver
{
    private DmxReceiverCore<UartBreakPort> _core;

    /// <summary>
    /// A receiver on UART <paramref name="port"/>, which the program opens at <see cref="Dmx.Baud"/>, 8N2, before the first
    /// <see cref="Update"/>. <paramref name="firstSlot"/> (1 to 512) is the slot that goes to the buffer's first byte.
    /// </summary>
    public DmxReceiver(int port, int firstSlot = 1) =>
        _core = new DmxReceiverCore<UartBreakPort>(new UartBreakPort(port), firstSlot);

    /// <summary>
    /// Takes the bytes that have come, until something happens: a frame of levels, one of another kind, or the signal
    /// lost. <paramref name="slots"/> holds as many slots as the program wants, from the first one on; give it the same
    /// buffer each time. It never waits. After <see cref="DmxEvent.Frame"/> the slots are one frame's, until the next call.
    /// In the port's event call it with <paramref name="inHandler"/> true, until it returns <see cref="DmxEvent.None"/>:
    /// it then reads no clock, so <see cref="DmxEvent.SignalLost"/> never comes there.
    /// </summary>
    public DmxEvent Update(Span<byte> slots, bool inHandler = false) => _core.Update(slots, inHandler);

    /// <summary>True while frames of levels come, at most 1.25 seconds apart; false before the first one.</summary>
    public readonly bool HasSignal => _core.HasSignal;

    /// <summary>
    /// How many of the program's slots the last frame of levels brought: all of them, or fewer when the frame was shorter;
    /// the others keep the levels they had.
    /// </summary>
    public readonly int Count => _core.Count;

    /// <summary>How many slots the last whole frame of levels had, 0 to 512, known once it has ended (at the next break).</summary>
    public readonly int Slots => _core.Slots;

    /// <summary>The start code of the last frame that began: 0 for levels.</summary>
    public readonly byte StartCode => _core.StartCode;

    /// <summary>
    /// How many frames were cut because <see cref="Update"/> was not called often enough and bytes were lost (it stops at
    /// 65535).
    /// </summary>
    public readonly int Lost => _core.Lost;
}

/// <summary>
/// The logic of <see cref="DmxReceiver"/> over any <see cref="IBreakPort"/>: the frames and their slots out of the breaks
/// and bytes. Its members do what <see cref="DmxReceiver"/>'s say. A test on .NET runs one over a line of its own.
/// </summary>
/// <remarks>
/// How it sees that the port's buffer ran over: the port does not say so, nor how many bytes it holds, which is 16, 32, 64
/// or 256 by the chip. It was full when as many as one of these waited, never more, and the program had been away for as
/// long as the line takes to fill it. The bytes that were in it are right, so they are used; what comes after them, up to
/// the next break once the buffer has been read empty, is not. When in doubt a frame is given up, not shown wrong.
/// </remarks>
public struct DmxReceiverCore<TPort> where TPort : struct, IBreakPort
{
    // _slot: the slots that have come since the start code, or what it waits for
    private const short AwaitBreak = -1;
    private const short AwaitStartCode = -2;
    private const short AwaitEmpty = -3;       // bytes were lost: nothing counts until the port's buffer is empty

    private const short AllGood = -1;          // _good: no byte was lost
    private const uint Always = uint.MaxValue; // _away: for longer than the port's buffer lasts
    private const int SmallestBuffer = 16;
    private const int BiggestBuffer = 256;
    private const int Fifo = 16;               // what the biggest one's chips may hold back in hardware
    private const int FastestSlot = 43;        // a slot's 44 us, from a sender whose clock is up to 2% fast
    private const int OneMoreSlot = 60;        // time for one more to come

    private TPort _port;
    private readonly short _first;             // the buffer's first slot, counted from 0
    private short _slot;
    private short _good;                       // the bytes still to read before the place where some were lost
    private ushort _taken;                     // the bytes read since the port's buffer was last empty
    private ushort _most;                      // the most bytes that have waited at once
    private ushort _count, _slots, _lost;
    private byte _startCode;
    private bool _told;                        // this frame's Frame has been returned
    private bool _signal;
    private uint _away;                        // the microseconds spent outside Update since the buffer was last empty
    private int _left;                         // when Update last returned
    private int _heard;                        // when the last frame of levels began

    /// <summary>The logic over <paramref name="port"/>, for the slots from <paramref name="firstSlot"/> on.</summary>
    public DmxReceiverCore(TPort port, int firstSlot = 1)
    {
        _port = port;
        _first = (short)(Math.Clamp(firstSlot, 1, Dmx.MaxSlots) - 1);
        _slot = AwaitBreak;
        _good = AllGood;
        _away = Always;
    }

    /// <inheritdoc cref="DmxReceiver.HasSignal"/>
    public readonly bool HasSignal => _signal;

    /// <inheritdoc cref="DmxReceiver.Count"/>
    public readonly int Count => _count;

    /// <inheritdoc cref="DmxReceiver.Slots"/>
    public readonly int Slots => _slots;

    /// <inheritdoc cref="DmxReceiver.StartCode"/>
    public readonly byte StartCode => _startCode;

    /// <inheritdoc cref="DmxReceiver.Lost"/>
    public readonly int Lost => _lost;

    /// <inheritdoc cref="DmxReceiver.Update"/>
    public DmxEvent Update(Span<byte> slots, bool inHandler = false)
    {
        if (inHandler)
        {
            // no clock, and 16 bytes at once are nothing special: the ports with a FIFO bring them so
            _away = Always;
            _most = (ushort)Math.Max((int)_most, SmallestBuffer + 1);
            var what = Take(slots, true);
            if (what == DmxEvent.None)
            {
                Emptied();
            }

            return what;
        }

        if (_away != Always)
        {
            _away += (uint)(_port.Now() - _left);
        }

        CheckLoss();
        var happened = Take(slots, false);
        _left = _port.Now();
        if (happened == DmxEvent.None)
        {
            Emptied();
            _away = 0;
            if (_signal && (uint)(_left - _heard) >= Dmx.SignalLostMicroseconds)
            {
                _signal = false;
                return DmxEvent.SignalLost;
            }
        }

        return happened;
    }

    // Reads the bytes that wait, up to the first thing to tell. (An Uno has 704 clock cycles for each byte: the slots
    // nobody wants take the fewest.)
    private DmxEvent Take(Span<byte> slots, bool inHandler)
    {
        while (true)
        {
            var value = _port.ReadByte();
            if (value < 0)
            {
                if (!_port.BreakReceived())
                {
                    return DmxEvent.None;
                }

                if (Break())
                {
                    return DmxEvent.Frame;
                }

                continue;
            }

            _taken++;
            if (inHandler && _taken == SmallestBuffer + 1)
            {
                CheckLoss();
            }

            if (_good >= 0 && _good-- == 0)
            {
                Lose();                        // bytes are missing before this one: nobody knows which slot it is
            }

            var slot = _slot;
            if (slot < 0)
            {
                if (slot == AwaitStartCode && !Begin((byte)value))
                {
                    return DmxEvent.OtherFrame;
                }
            }
            else if (slot < Dmx.MaxSlots)      // (past slot 512 nothing counts)
            {
                _slot = (short)(slot + 1);
                var index = (ushort)(slot - _first);
                if (index < (uint)slots.Length)
                {
                    slots[index] = (byte)value;
                    if (index + 1 == slots.Length || slot == Dmx.MaxSlots - 1)
                    {
                        _told = true;
                        _count = (ushort)(index + 1);
                        return DmxEvent.Frame;
                    }
                }
            }
        }
    }

    // A break: the frame before it is over, true when it is still to be told.
    private bool Break()
    {
        if (_good == 0)
        {
            Lose();                            // what came right after this break is lost
        }

        if (_slot == AwaitEmpty)
        {
            return false;
        }

        CheckLoss();
        var ended = _slot;
        _slot = AwaitStartCode;
        if (ended < 0)
        {
            return false;
        }

        _slots = (ushort)ended;
        if (_told)
        {
            return false;
        }

        _count = (ushort)Math.Max(ended - _first, 0);
        return true;
    }

    // The start code: false for a frame of another kind.
    private bool Begin(byte startCode)
    {
        _startCode = startCode;
        if (startCode != Dmx.Levels)
        {
            _slot = AwaitBreak;
            return false;
        }

        _slot = 0;
        _told = false;
        _signal = true;
        _heard = _port.Now();
        return true;
    }

    // Whether the port's buffer may have run over since it was last empty (the type's remarks say how it is told): then
    // _good says after how many more bytes. Asked before the first byte is read and at each break, as Available counts
    // only up to one. The bytes read since count as ones that waited then, though some may have come later.
    private void CheckLoss()
    {
        var waiting = _port.Available();
        var held = _taken + waiting;
        if (held < SmallestBuffer || _good >= 0)
        {
            return;
        }

        _most = (ushort)Math.Max(_most, waiting);
        var size = BufferSize(_most);
        if (held < size || _away < (uint)((size == BiggestBuffer ? size - Fifo : size - 1) * FastestSlot))
        {
            return;
        }

        if (_away != Always && waiting == size && size < BiggestBuffer)
        {
            // as many as a smaller chip's buffer holds may wait in a bigger one: that takes one more in a moment
            var from = _port.Now();
            while ((uint)(_port.Now() - from) < OneMoreSlot)
            {
            }

            _most = (ushort)Math.Max(_most, _port.Available());
            if (_most > size)
            {
                return;
            }
        }

        _good = (short)Math.Max(size - _taken, 0);
    }

    private static int BufferSize(int most) => most <= 16 ? 16 : most <= 32 ? 32 : most <= 64 ? 64 : BiggestBuffer;

    // Gives up the frame under way, and what else is in the port's buffer.
    private void Lose()
    {
        if (_slot != AwaitBreak)
        {
            _lost = (ushort)Math.Min(_lost + 1, ushort.MaxValue);
        }

        _good = AllGood;
        _slot = AwaitEmpty;
    }

    // The port's buffer has been read empty: the next byte is one that has just come.
    private void Emptied()
    {
        if (_good >= 0)
        {
            Lose();                            // the lost ones are the next
        }

        _taken = 0;
        if (_slot == AwaitEmpty)
        {
            _slot = AwaitBreak;
        }
    }
}
