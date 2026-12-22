using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// Sends DMX512, the protocol of stage lighting, through an RS485 transceiver on a serial port: dimmers, lamps and LED
/// drivers take their levels (0 to 255) from the slots of the frames it sends. Open the port as DMX512 has it, make one,
/// and send:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, Dmx.Baud, UartParity.None, dataBits: 8, UartStopBits.Two);
/// var dmx = new DmxSender(port: 1, driverEnable: 6);   // DE and /RE of a MAX485 on GPIO 6
/// Bytes32 levels = default;                             // slots 1 to 32, all 0
/// while (true)
/// {
///     levels[0] = 255;                                  // slot 1 full on
///     dmx.Update(levels);                               // 40 frames a second, a piece at each call
/// }
/// </code>
/// DMX512 has no error check and no answer: it must not control anything that could hurt somebody (hoists, moving
/// stages, fireworks).
/// </summary>
/// <remarks>
/// <para>
/// A frame is a break, the mark after it, the start code and up to 512 slots, a byte each (<see cref="Dmx"/> says where
/// the numbers come from). This one sends a break of 176 us and a mark of 16 us, both a little longer in fact
/// (<see cref="Uart.SendBreak"/> says how much); the standard's least are 92 and 12. Two breaks start at least 1204 us
/// apart: a frame of few slots is followed by more mark. A level goes on being sent until the program changes it, as
/// lamps expect: they take a second without frames as a lost signal.
/// </para>
/// <para>
/// <see cref="Send"/> sends a whole frame and returns once its last bytes are in the port's hardware: about 23 ms for 512
/// slots, 44 us a slot. <see cref="Update"/> sends up to 16 slots at each call and never waits for the frame: call it
/// over and over in the program's loop, or from the timer event. When the program is busy between two calls the line
/// rests high in the middle of the frame, which DMX512 allows for less than a second (the frames come less often); after
/// 0.9 s the frame is given up and a new one begins. An interrupt handler that runs while a frame goes out only makes a
/// mark longer, never a bit.
/// </para>
/// <para>
/// The driver-enable pin goes high at the first frame and stays high: the one sender of a DMX512 line drives it all the
/// time, also between two frames. So it is a plain output here, not <see cref="Uart.DriverEnable"/>'s pin, which goes
/// low after each run of bytes and would leave the line to float. <see cref="Stop"/> lets go of the line. Give DE a
/// resistor to GND (10 kOhm), which keeps the line released until the program starts.
/// </para>
/// <para>
/// A struct of a few fields, no heap; keep it in one place (a local, or a static field that the timer's handler alone
/// uses). On .NET itself it reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there;
/// the logic is <see cref="DmxSenderCore{TPort}"/>, which runs there too.
/// </para>
/// </remarks>
public struct DmxSender
{
    private DmxSenderCore<UartBreakPort> _core;
    private readonly short _driverEnable;
    private bool _driving;

    /// <summary>
    /// A sender on UART <paramref name="port"/>, which the program opens at <see cref="Dmx.Baud"/>, 8N2, before the first
    /// frame. <paramref name="driverEnable"/> is the pin on the transceiver's DE (and /RE), -1 when DE is wired high.
    /// <paramref name="rate"/> is how many frames a second <see cref="Update"/> sends, 2 to 830; 512 slots take 23 ms, so
    /// more than 43 a second are as many as go. Touches no pin yet.
    /// </summary>
    public DmxSender(int port, int driverEnable = -1, int rate = 40)
    {
        _core = new DmxSenderCore<UartBreakPort>(new UartBreakPort(port), rate);
        _driverEnable = (short)driverEnable;
    }

    /// <summary>
    /// Sends one frame now: <paramref name="slots"/>[0] is slot 1; at most 512 are sent. It waits while the frame goes
    /// out, 44 us a slot, and before it when the last frame began less than 1204 us ago. A frame that
    /// <see cref="Update"/> had begun is given up. <paramref name="startCode"/> is 0 for levels; the others are for
    /// frames of another kind, which lamps ignore.
    /// </summary>
    public void Send(ReadOnlySpan<byte> slots, byte startCode = Dmx.Levels)
    {
        Drive();
        _core.Send(slots, startCode);
    }

    /// <summary>
    /// Sends the next piece, at most 16 slots, of a frame of <paramref name="slots"/>, or begins the next frame when it
    /// is time for one; true when the frame's last slots went to the port. Nothing is sent, and it returns at once, while
    /// the piece before is still going out. Call it often. A slot changed in the middle of a frame goes out in this frame
    /// or in the next.
    /// </summary>
    public bool Update(ReadOnlySpan<byte> slots, byte startCode = Dmx.Levels)
    {
        Drive();
        return _core.Update(slots, startCode);
    }

    /// <summary>
    /// Lets go of the line: waits until the last slot has gone, then takes the driver-enable pin low. Lamps then take the
    /// signal as lost. The next frame drives the line again.
    /// </summary>
    public void Stop()
    {
        _core.Stop();
        if (_driving && _driverEnable >= 0)
        {
            Pin.Write(_driverEnable, false);
        }

        _driving = false;
    }

    // the port rests high by now, so the line goes from released to a mark
    private void Drive()
    {
        if (_driving)
        {
            return;
        }

        _driving = true;
        if (_driverEnable >= 0)
        {
            Pin.Write(_driverEnable, true);
            Pin.Output(_driverEnable);
        }
    }
}

/// <summary>
/// The logic of <see cref="DmxSender"/> over any <see cref="IBreakPort"/>: when a frame begins, its break, and its slots
/// in pieces. Its members do what <see cref="DmxSender"/>'s say. A test on .NET runs one over a line of its own.
/// </summary>
public struct DmxSenderCore<TPort> where TPort : struct, IBreakPort
{
    // both longer than the standard's least (92 and 12 us) by more than a chip's clock is ever off
    private const int BreakMicroseconds = 176;
    private const int MarkMicroseconds = 16;
    private const int Piece = 16;
    private const int GiveUpMicroseconds = 900_000;
    private const short None = -1;

    private TPort _port;
    private readonly int _period;
    private int _began;                        // when the last frame's break began
    private int _wrote;                        // when the last piece was written
    private short _next;                       // the slot that goes next (0 for slot 1), None between frames
    private bool _sent;                        // a frame has begun before, so _began holds

    /// <summary>The logic over <paramref name="port"/>, at <paramref name="rate"/> frames a second (2 to 830).</summary>
    public DmxSenderCore(TPort port, int rate = 40)
    {
        _port = port;
        _period = Math.Max(1_000_000 / Math.Clamp(rate, 2, 830), Dmx.ShortestFrameMicroseconds);
        _next = None;
    }

    /// <inheritdoc cref="DmxSender.Send"/>
    public void Send(ReadOnlySpan<byte> slots, byte startCode = Dmx.Levels)
    {
        Begin(startCode);
        var count = Math.Min(slots.Length, Dmx.MaxSlots);
        for (var i = 0; i < count; i++)
        {
            _port.WriteByte(slots[i]);
        }

        _next = None;
    }

    /// <inheritdoc cref="DmxSender.Update"/>
    public bool Update(ReadOnlySpan<byte> slots, byte startCode = Dmx.Levels)
    {
        var now = _port.Now();
        if (_next < 0)
        {
            // (unsigned: a time long past is not taken for one to come)
            if (_sent && (uint)(now - _began) < (uint)_period || _port.Sending())
            {
                return false;
            }

            Begin(startCode);
        }
        else if ((uint)(now - _wrote) >= GiveUpMicroseconds)
        {
            Begin(startCode);                  // the receivers wait no longer for the rest
        }
        else if (_port.Sending())
        {
            return false;
        }

        var count = Math.Min(slots.Length, Dmx.MaxSlots);
        var end = Math.Min(_next + Piece, count);
        for (int i = _next; i < end; i++)
        {
            _port.WriteByte(slots[i]);
        }

        _wrote = _port.Now();
        _next = end < count ? (short)end : None;
        return _next < 0;
    }

    /// <inheritdoc cref="DmxSender.Stop"/>
    public void Stop()
    {
        _port.WaitSent();
        _next = None;
    }

    // a frame's break, mark and start code, no sooner than 1204 us after the last one's
    private void Begin(byte startCode)
    {
        _port.WaitSent();
        while (_sent && (uint)(_port.Now() - _began) < Dmx.ShortestFrameMicroseconds)
        {
        }

        _began = _port.Now();
        _sent = true;
        _port.SendBreak(BreakMicroseconds, MarkMicroseconds);
        _port.WriteByte(startCode);
        _next = 0;
    }
}
