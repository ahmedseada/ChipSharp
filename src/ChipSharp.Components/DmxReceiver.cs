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
/// with the receiver in a static field its handler alone uses.
/// </para>
/// <para>
/// A UART takes a line that stays low for a whole character as a break, not only one of 88 us, and it does not tell the
/// program which bytes came damaged. So noise can change a level for a frame, and noise that looks like a break cuts a
/// frame in two; the next frame, 23 ms later, is right again.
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
    /// </summary>
    public DmxEvent Update(Span<byte> slots) => _core.Update(slots);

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
public struct DmxReceiverCore<TPort> where TPort : struct, IBreakPort
{
    // _slot: the slots that have come since the start code, or
    private const short AwaitBreak = -2;       // nothing to take until a break
    private const short AwaitStartCode = -1;

    private const short AllGood = -1;          // _good: no byte was lost
    private const int SmallestBuffer = 16;     // of the chips' receive buffers; the others hold 32, 64 and 256
    private const int BiggestBuffer = 256;
    private const int Fifo = 16;               // what the biggest one's chips may hold back in hardware
    private const int FastestSlot = 43;        // a slot's 44 us, from a sender whose clock is up to 2% fast
    private const int OneMoreSlot = 60;        // time for one more to come

    private TPort _port;
    private readonly short _first;             // the buffer's first slot, counted from 0
    private short _slot;
    private short _good;                       // the bytes still to read before the place where some were lost
    private ushort _count, _slots, _lost;
    private ushort _most;                      // the most bytes that have waited at once
    private byte _startCode;
    private bool _told;                        // this frame's Frame has been returned
    private bool _signal;
    private bool _emptied;                     // the last Update left the port's buffer empty,
    private int _left;                         // at this time
    private int _heard;                        // when the last frame of levels began

    /// <summary>The logic over <paramref name="port"/>, for the slots from <paramref name="firstSlot"/> on.</summary>
    public DmxReceiverCore(TPort port, int firstSlot = 1)
    {
        _port = port;
        _first = (short)(Math.Clamp(firstSlot, 1, Dmx.MaxSlots) - 1);
        _slot = AwaitBreak;
        _good = AllGood;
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
    public DmxEvent Update(Span<byte> slots)
    {
        var happened = Take(slots);
        _emptied = happened == DmxEvent.None;
        if (_emptied)
        {
            _left = _port.Now();
            if (_signal && (uint)(_left - _heard) >= Dmx.SignalLostMicroseconds)
            {
                _signal = false;
                return DmxEvent.SignalLost;
            }
        }

        return happened;
    }

    // Reads the bytes that wait, up to the first thing to tell.
    private DmxEvent Take(Span<byte> slots)
    {
        var end = Math.Min(_first + slots.Length, Dmx.MaxSlots);
        var away = _emptied ? (uint)(_port.Now() - _left) : uint.MaxValue;
        var taken = 0;
        CheckLoss(taken, away);
        while (true)
        {
            var value = _port.ReadByte();
            if (value < 0)
            {
                if (!_port.BreakReceived())
                {
                    return DmxEvent.None;
                }

                if (_good == 0)
                {
                    Lose();                    // what came right after this break is lost too
                    continue;
                }

                CheckLoss(taken, away);
                var ended = _slot;
                _slot = AwaitStartCode;
                if (ended >= 0)
                {
                    _slots = (ushort)ended;
                    if (!_told)
                    {
                        _count = (ushort)Math.Max(ended - _first, 0);
                        return DmxEvent.Frame;
                    }
                }

                continue;
            }

            taken++;
            if (_good >= 0 && _good-- == 0)
            {
                Lose();                        // bytes are missing before this one: nobody knows which slot it is
            }

            if (_slot >= 0)
            {
                if (_slot == Dmx.MaxSlots)
                {
                    continue;                  // a frame too long: past slot 512 nothing counts
                }

                int slot = _slot++;
                if (slot >= _first && slot < end)
                {
                    slots[slot - _first] = (byte)value;
                    if (slot == end - 1)
                    {
                        _told = true;
                        _count = (ushort)(end - _first);
                        return DmxEvent.Frame;
                    }
                }
            }
            else if (_slot == AwaitStartCode)
            {
                _startCode = (byte)value;
                if (value != Dmx.Levels)
                {
                    _slot = AwaitBreak;
                    return DmxEvent.OtherFrame;
                }

                _slot = 0;
                _told = false;
                _signal = true;
                _heard = _port.Now();
            }
        }
    }

    // Whether the port's buffer was full when this Update came, so that the bytes after the ones in it are not the next
    // ones of the frame; taken bytes of them have been read. The port does not say how many it holds (16, 32, 64 or 256,
    // by the chip), so it was full when it held as many as one of these, has never held more, and the line had the time
    // to fill it since it was empty (away, in microseconds; the most there is when it was not).
    private void CheckLoss(int taken, uint away)
    {
        var waiting = _port.Available();       // (up to the next break)
        if (taken + waiting < SmallestBuffer || _good >= 0)
        {
            return;
        }

        _most = (ushort)Math.Max(_most, waiting);
        var size = BufferSize(_most);
        if (taken + waiting < size || away < (uint)((size == BiggestBuffer ? size - Fifo : size) * FastestSlot))
        {
            return;
        }

        if (waiting == size && size < BiggestBuffer)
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

        _good = (short)(size - taken);         // (below 0, and so none lost, when more than a buffer has been read)
    }

    private static int BufferSize(int most) => most <= 16 ? 16 : most <= 32 ? 32 : most <= 64 ? 64 : BiggestBuffer;

    // Gives up the frame under way, up to the next break.
    private void Lose()
    {
        if (_slot != AwaitBreak)
        {
            _lost = (ushort)Math.Min(_lost + 1, ushort.MaxValue);
        }

        _good = AllGood;
        _slot = AwaitBreak;
    }
}
