using System.Runtime.CompilerServices;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An MCP2515 CAN controller on an SPI bus (the blue module with a TJA1050 transceiver and an 8 MHz crystal, among
/// others): a CAN 2.0 bus for a chip that has no controller of its own. It is an <see cref="ICanBus"/> with the frames,
/// modes and states of <see cref="Can"/>, so code written over the one runs over the other. <see cref="Spi.Open"/> the bus
/// (mode 0, up to 10 MHz), make one with its chip select, <see cref="Open"/> it with the bus's bitrate and the module's
/// own crystal:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
/// var bus = new Mcp2515(bus: 0, cs: 17);
/// if (bus.Open(bitrate: 500_000, crystal: 8_000_000))
/// {
///     bus.Send(291, 1, 2, 3);                      // standard id 291, three bytes
///     if (bus.Receive(out var frame))
///         Console.WriteLine($"{frame.Id}: {frame.Length} bytes");
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The facts are Microchip's data sheet DS20001801J ("MCP2515 Stand-Alone CAN Controller with SPI Interface"): SPI modes
/// 0 and 3 up to 10 MHz, the instructions of table 12-1, the registers of chapters 3 to 7 and 10. <see cref="Open"/>
/// resets the chip, which starts it in its configuration mode (10.1), and reads its registers back to tell that a chip is
/// there.
/// </para>
/// <para>
/// The bit timing (5.) depends on the crystal on the module, which nothing can read: a wrong <c>crystal</c> gives a wrong
/// bitrate and no frame gets through, so look at the metal can (8.000 or 16.000). The sample point is
/// <see cref="Can"/>'s, 87.5% of the bit (80% at 800 kbit/s, 75% at 1 Mbit/s), except from 8 MHz, whose clock is too
/// coarse for that at 500 kbit/s (75%), 100 and 20 kbit/s (85%). 8 MHz makes neither 800 kbit/s nor 1 Mbit/s: the chip's
/// bit has at least 5 quanta of a quarter of a microsecond.
/// </para>
/// <para>
/// Sending: the chip has three transmit buffers and, among those of the same priority, sends the highest-numbered one first
/// (3.2). So the driver fills them from the highest down and starts at the top again once all have gone: frames leave in
/// the order they were given.
/// </para>
/// <para>
/// Receiving: the chip holds two frames, and no interrupt moves them on, so at 500 kbit/s a third may be lost a quarter of a
/// millisecond after the first came: call <see cref="Receive"/> often, or filter. The chip's INT pin is low while a frame
/// waits, for a pin the program reads or watches. A frame of the first buffer's that comes while it is full goes to the
/// second (BUKT, 4.2.1), and the driver gives them out in the order they came.
/// </para>
/// <para>
/// Filters: the chip has six and only two masks (4.5), one for filters 0 and 1 and one for 2 to 5. The driver gives it the
/// widest masks that let every filter's frames through and holds each frame it reads to the filters themselves, so each
/// filter's own mask counts, as on the chips' own controllers. Every frame the chip lets through that no filter wants costs
/// its reading; filters 0 and 1 with one mask, and 2 to 5 with another, cost nothing.
/// </para>
/// <para>
/// Where it differs from <see cref="Can"/>, because the chip does: six filters, not eight
/// (<see cref="FilterCount"/>); two frames of buffer, not 16; a change of the filters takes the chip off the bus for a moment and
/// clears its error counters (10.1); <see cref="Lost"/> counts the times the chip said that it lost a frame, which may
/// have been several; a bus that went off comes back by itself once it has been idle for 128 times 11 bits (6.7), so
/// <see cref="Recover"/> only drops the frames that wait; in <see cref="CanMode.ListenOnly"/> the chip may hand on
/// frames that had an error (10.3). And as the parts of this library do, nothing here stops the program: a frame that is
/// none (an id too big, more than 8 bytes) is not sent (false), and a filter that is none is not set.
/// </para>
/// <para>
/// Power: the chip takes 2.7 to 5.5 V, but the transceiver on the blue module, a TJA1050, needs 5 V, and the module's one
/// VCC pin feeds both: at 5 V its SO pin sends 5 V, too much for a 3.3 V board's pin without a level shifter or a divider.
/// The bus needs a 120 ohm resistor at each end (the module's jumper J1).
/// </para>
/// <para>
/// A struct of 64 bytes, no heap. Every wait ends: <see cref="Open"/> and the filters within 100 ms, <see cref="Send(in CanFrame)"/>
/// after the time of 16 of the longest frames. No two calls may run at once: an interrupt handler that uses it needs the
/// program to leave it alone, and the SPI bus with it.
/// </para>
/// <para>
/// How far it is proven: <see cref="Mcp2515Core{TDevice}"/> runs on the simulated Pico (rp2040js) against a model of the
/// chip and a second node written from the data sheet (tools/rp2040-sim/devices/mcp2515.mjs). It has not been tried with a
/// real module or on a real bus.
/// </para>
/// </remarks>
public struct Mcp2515 : ICanBus
{
    private Mcp2515Core<SpiDevice> _core;

    /// <summary>
    /// The chip on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select on
    /// <paramref name="cs"/> (made an output, high). Nothing is sent yet.
    /// </summary>
    public Mcp2515(int bus, int cs) => _core = new Mcp2515Core<SpiDevice>(new SpiDevice(bus, cs));

    /// <summary>
    /// Starts the chip on a CAN bus of <paramref name="bitrate"/> bits per second (1_000_000, 800_000, 500_000, 250_000,
    /// 125_000, 100_000, 50_000, 20_000 or 10_000; the first two not from 8 MHz), with the module's crystal of
    /// <paramref name="crystal"/> hertz, 8_000_000 or 16_000_000, in <paramref name="mode"/>. It receives every frame until
    /// a filter narrows that. False when no chip answered, or for another bitrate or crystal.
    /// </summary>
    public bool Open(int bitrate, int crystal, CanMode mode = CanMode.Normal) => _core.Open(bitrate, crystal, mode);

    /// <summary>How many filters it takes, numbered from 0: 6.</summary>
    public readonly int FilterCount => _core.FilterCount;

    /// <summary>
    /// Sends <paramref name="frame"/>: true once it waits in one of the chip's three buffers, which sends it when the bus is
    /// free, and again until another node has acknowledged it. While there is no room it waits, as long as 16 of the
    /// longest frames take (5 ms at 500 kbit/s), then says false. False at once when the bus is off, in
    /// <see cref="CanMode.ListenOnly"/>, and for an id or a length that no frame has.
    /// </summary>
    public bool Send(in CanFrame frame) => _core.Send(frame);

    /// <summary>Sends a data frame with the standard (11-bit) <paramref name="id"/>, 0 to 2047, and <paramref name="data"/>, 0 to 8 bytes, as <see cref="Send(in CanFrame)"/> does.</summary>
    public bool Send(int id, params ReadOnlySpan<byte> data) => _core.Send(id, data);

    /// <summary>Sends a data frame with the extended (29-bit) <paramref name="id"/>, 0 to 536_870_911, and <paramref name="data"/>, 0 to 8 bytes, as <see cref="Send(in CanFrame)"/> does.</summary>
    public bool SendExtended(int id, params ReadOnlySpan<byte> data) => _core.SendExtended(id, data);

    /// <summary>The oldest frame the chip holds, or false (and an empty frame) when it has none; it does not wait.</summary>
    public bool Receive(out CanFrame frame) => _core.Receive(out frame);

    /// <summary>How many frames the chip holds: 0 to 2. One that no filter wants may be among them, which <see cref="Receive"/> passes over.</summary>
    public int Available => _core.Available;

    /// <summary>
    /// Lets the standard ids through filter <paramref name="filter"/> (0 to 5) whose bits in <paramref name="mask"/> are
    /// <paramref name="id"/>'s; once there is a filter, only what one lets through arrives.
    /// </summary>
    public void Filter(int filter, int id, int mask) => _core.Filter(filter, id, mask);

    /// <summary>The same for extended ids.</summary>
    public void FilterExtended(int filter, int id, int mask) => _core.FilterExtended(filter, id, mask);

    /// <summary>Every filter off: every frame arrives.</summary>
    public void AcceptAll() => _core.AcceptAll();

    /// <summary>The bus's error state, as the chip has it now.</summary>
    public CanState State => _core.State;

    /// <summary>The transmit error counter, 0 to 255.</summary>
    public int TransmitErrors => _core.TransmitErrors;

    /// <summary>The receive error counter, 0 to 255.</summary>
    public int ReceiveErrors => _core.ReceiveErrors;

    /// <summary>How many times since <see cref="Open"/> the chip has said that a frame came while its buffers were full; each may stand for several.</summary>
    public int Lost => _core.Lost;

    /// <summary>
    /// On a bus that is off, drops the frames that wait to be sent; the chip comes back by itself once the bus has been idle
    /// for 128 times 11 bits. On any other bus it does nothing.
    /// </summary>
    public void Recover() => _core.Recover();
}

/// <summary>
/// The logic of <see cref="Mcp2515"/> over any <see cref="ISpiDevice"/>: the chip's instructions and registers, the bit
/// timing, the order of the frames and the filters. <see cref="Mcp2515"/> runs it over a <see cref="SpiDevice"/>; a test on
/// .NET runs it over a fake chip. Its members do what <see cref="Mcp2515"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each device type as a template, with no heap and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Mcp2515Core<TDevice> : ICanBus where TDevice : struct, ISpiDevice
{
    // the instructions (DS20001801J, table 12-1)
    private const int ResetChip = 0xC0;
    private const int ReadFrom = 0x03;
    private const int WriteTo = 0x02;
    private const int BitModify = 0x05;
    private const int ReadStatus = 0xA0;
    private const int ReadBuffer = 0x90;          // RXB0 from its SIDH; RXB1: 4 more
    private const int LoadBuffer = 0x40;          // TXB0 from its SIDH; each buffer after it 2 more
    private const int RequestToSend = 0x80;       // a bit for each buffer

    // the registers (table 11-1)
    private const int Rxf0Sidh = 0x00;            // to RXF2, four bytes each; RXF3 to RXF5 from 0x10
    private const int Canstat = 0x0E;
    private const int Canctrl = 0x0F;
    private const int Tec = 0x1C;
    private const int Rec = 0x1D;
    private const int Rxm0Sidh = 0x20;            // and RXM1, 0x24
    private const int Cnf3 = 0x28;                // then CNF2, CNF1, CANINTE, CANINTF, EFLG
    private const int Eflg = 0x2D;
    private const int Rxb0Ctrl = 0x60;
    private const int Rxb1Ctrl = 0x70;

    // bits
    private const int ModeBits = 0xE0;            // REQOP in CANCTRL, OPMOD in CANSTAT (10-1, 10-2)
    private const int Configuration = 0x80;
    private const int ListenOnly = 0x60;
    private const int Loopback = 0x40;
    private const int AbortAll = 0x10;            // ABAT
    private const int Rollover = 0x04;            // RXB0CTRL's BUKT (4-1)
    private const int BusOff = 0x20;              // EFLG's TXBO (6-3)
    private const int ErrorPassive = 0x18;        // TXEP, RXEP
    private const int ErrorWarning = 0x01;        // EWARN
    private const int Overflows = 0xC0;           // RX1OVR, RX0OVR
    private const int ExtendedId = 0x08;          // EXIDE in TXBnSIDL and RXFnSIDL, IDE in RXBnSIDL
    private const int StandardRemote = 0x10;      // SRR in RXBnSIDL
    private const int Remote = 0x40;              // RTR in the DLC registers
    private const int FirstFull = 0x01;           // READ STATUS (figure 12-8): RX0IF, RX1IF, and each TXREQ
    private const int SecondFull = 0x02;

    private const int Filters = 6;
    private const int StandardShift = 18;         // a standard id's place in the 29 bits that the registers compare

    private TDevice _device;
    private FilterIds _ids;                       // each filter's id
    private FilterIds _masks;                     // and its mask
    private byte _used;                           // the filters that are set, a bit each
    private byte _extended;                       // and those for extended ids
    private byte _mode;                           // CANCTRL's REQOP while it runs
    private bool _open;
    private bool _secondFirst;                    // the second buffer's frame is older than the first's
    private ushort _patience;                     // how long Send waits for room, in steps of 100 us
    private int _lost;

    [InlineArray(Filters)]
    private struct FilterIds
    {
        private int _first;
    }

    /// <summary>The logic over <paramref name="device"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Mcp2515Core(TDevice device) => _device = device;

    /// <inheritdoc cref="Mcp2515.FilterCount"/>
    public readonly int FilterCount => Filters;

    /// <inheritdoc cref="Mcp2515.Open"/>
    public bool Open(int bitrate, int crystal, CanMode mode = CanMode.Normal)
    {
        _open = false;
        _used = 0;
        _lost = 0;
        _secondFirst = false;
        var timing = Timing(bitrate, crystal);
        if (timing == 0 || (uint)mode > (uint)CanMode.ListenOnly)
        {
            return false;
        }

        Instruction(ResetChip);
        _device.Wait(1_000);                       // 128 clocks of its crystal, 16 us at 8 MHz (8.1), once it swings
        if ((Read(Canstat) & ModeBits) != Configuration)
        {
            return false;
        }

        // CNF3, CNF2 and CNF1 one after another, then CANINTE: INT low while a frame waits in either buffer
        Span<byte> bytes = [WriteTo, Cnf3, (byte)timing, (byte)(timing >> 8), (byte)(timing >> 16), 3];
        _device.Transfer(bytes);
        if (Read(Cnf3) != (timing & 0xFF) || Read(Cnf3 + 1) != (timing >> 8 & 0xFF) || Read(Cnf3 + 2) != timing >> 16)
        {
            return false;
        }

        Write(Rxb0Ctrl, Rollover);                 // RXM 00: by the filters, in both
        Write(Rxb1Ctrl, 0);
        WriteFilters();

        // 2560 bits: 16 of the longest frames (29-bit id, 8 bytes, every stuff bit), in steps of 100 us
        _patience = (ushort)(bitrate >= 500_000 ? 52 : bitrate >= 250_000 ? 103 : bitrate >= 125_000 ? 205
            : bitrate >= 100_000 ? 256 : bitrate >= 50_000 ? 512 : bitrate >= 20_000 ? 1280 : 2560);
        _mode = (byte)(mode == CanMode.Loopback ? Loopback : mode == CanMode.ListenOnly ? ListenOnly : 0);
        _open = Enter(_mode);
        return _open;
    }

    /// <inheritdoc cref="Mcp2515.Send(in CanFrame)"/>
    public bool Send(in CanFrame frame)
    {
        if (!_open || _mode == ListenOnly || (uint)frame.Length > 8
            || (uint)frame.Id > (frame.Extended ? (uint)CanFrame.MaxExtendedId : (uint)CanFrame.MaxStandardId))
        {
            return false;
        }

        // the buffer below the lowest that waits, or the highest when none does: the chip sends them from the top down
        var buffer = 0;
        for (var step = 0; ; step++)
        {
            if ((Read(Eflg) & BusOff) != 0 || step > _patience)
            {
                return false;
            }

            var status = Status();
            buffer = (status & 0x04) != 0 ? -1 : (status & 0x10) != 0 ? 0 : (status & 0x40) != 0 ? 1 : 2;
            if (buffer >= 0)
            {
                break;
            }

            _device.Wait(100);
        }

        Span<byte> bytes = stackalloc byte[14];
        bytes[0] = (byte)(LoadBuffer | buffer << 1);
        Place(bytes[1..], frame.Extended ? frame.Id : frame.Id << StandardShift, frame.Extended);
        bytes[5] = (byte)(frame.Length | (frame.Remote ? Remote : 0));
        var count = frame.Remote ? 0 : frame.Length;
        for (var i = 0; i < count; i++)
        {
            bytes[6 + i] = frame.Data[i];
        }

        _device.Transfer(bytes[..(6 + count)]);
        Instruction(RequestToSend | 1 << buffer);
        return true;
    }

    /// <inheritdoc cref="Mcp2515.Send(int, ReadOnlySpan{byte})"/>
    public bool Send(int id, params ReadOnlySpan<byte> data) => data.Length <= 8 && Send(new CanFrame(id, data));

    /// <inheritdoc cref="Mcp2515.SendExtended"/>
    public bool SendExtended(int id, params ReadOnlySpan<byte> data) =>
        data.Length <= 8 && Send(new CanFrame(id, data) { Extended = true });

    /// <inheritdoc cref="Mcp2515.Receive"/>
    public bool Receive(out CanFrame frame)
    {
        // a frame that no filter wants is passed over, a few at most: a busy bus must not hold the program here
        for (var tries = 0; _open && tries < 4; tries++)
        {
            var full = Status() & (FirstFull | SecondFull);
            if (full == 0)
            {
                break;
            }

            if (full == (FirstFull | SecondFull))
            {
                CountLost();
            }

            var second = (full & FirstFull) == 0 || (_secondFirst && (full & SecondFull) != 0);
            Take(second, out frame);

            // the second buffer fills while the first is full, so what it holds now is older than what the first gets next
            _secondFirst = !second && (Status() & SecondFull) != 0;
            if (Wanted(frame))
            {
                return true;
            }
        }

        frame = default;
        return false;
    }

    /// <inheritdoc cref="Mcp2515.Available"/>
    public int Available
    {
        get
        {
            var full = _open ? Status() & (FirstFull | SecondFull) : 0;
            return (full & 1) + (full >> 1);
        }
    }

    /// <inheritdoc cref="Mcp2515.Filter"/>
    public void Filter(int filter, int id, int mask) => Narrow(filter, id, mask, CanFrame.MaxStandardId, extended: false);

    /// <inheritdoc cref="Mcp2515.FilterExtended"/>
    public void FilterExtended(int filter, int id, int mask) =>
        Narrow(filter, id, mask, CanFrame.MaxExtendedId, extended: true);

    /// <inheritdoc cref="Mcp2515.AcceptAll"/>
    public void AcceptAll()
    {
        _used = 0;
        Refilter();
    }

    /// <inheritdoc cref="Mcp2515.State"/>
    public CanState State
    {
        get
        {
            var flags = _open ? Read(Eflg) : 0;
            return (flags & BusOff) != 0 ? CanState.BusOff
                : (flags & ErrorPassive) != 0 ? CanState.Passive
                : (flags & ErrorWarning) != 0 ? CanState.Warning
                : CanState.Active;
        }
    }

    /// <inheritdoc cref="Mcp2515.TransmitErrors"/>
    public int TransmitErrors => _open ? Read(Tec) : 0;

    /// <inheritdoc cref="Mcp2515.ReceiveErrors"/>
    public int ReceiveErrors => _open ? Read(Rec) : 0;

    /// <inheritdoc cref="Mcp2515.Lost"/>
    public int Lost
    {
        get
        {
            CountLost();
            return _lost;
        }
    }

    /// <inheritdoc cref="Mcp2515.Recover"/>
    public void Recover()
    {
        if (_open && (Read(Eflg) & BusOff) != 0)
        {
            Write(Canctrl, _mode | AbortAll);
            _device.Wait(100);
            Write(Canctrl, _mode);
        }
    }

    /// <summary>
    /// CNF1, CNF2 and CNF3 (registers 5-1 to 5-3), the first in the highest byte, for a bitrate and a crystal; 0 for a pair
    /// the chip does not make. A quantum is 2 x (BRP + 1) of the crystal's periods (5.1); a bit is one quantum, then the
    /// propagation segment, phase 1, the sample, and phase 2 (at least 2 quanta, 5.2.5).
    /// </summary>
    private static int Timing(int bitrate, int crystal)
    {
        if (crystal == 16_000_000)
        {
            return bitrate switch
            {
                1_000_000 => Bit(2, 3, 2, 1),
                800_000 => Bit(3, 4, 2, 1),
                500_000 => Bit(7, 6, 2, 1),
                250_000 => Bit(7, 6, 2, 2),
                125_000 => Bit(7, 6, 2, 4),
                100_000 => Bit(7, 6, 2, 5),
                50_000 => Bit(7, 6, 2, 10),
                20_000 => Bit(7, 6, 2, 25),
                10_000 => Bit(7, 6, 2, 50),
                _ => 0,
            };
        }

        return crystal != 8_000_000 ? 0 : bitrate switch
        {
            500_000 => Bit(2, 3, 2, 1),
            250_000 => Bit(7, 6, 2, 1),
            125_000 => Bit(7, 6, 2, 2),
            100_000 => Bit(8, 8, 3, 2),
            50_000 => Bit(7, 6, 2, 5),
            20_000 => Bit(8, 8, 3, 10),
            10_000 => Bit(7, 6, 2, 25),
            _ => 0,
        };
    }

    // a jump width of one quantum, as phase 2 must be longer than it (5.5); BTLMODE, so that phase 2 is CNF3's
    private static int Bit(int propagation, int phase1, int phase2, int prescaler) =>
        (prescaler - 1) << 16 | (0x80 | (phase1 - 1) << 3 | (propagation - 1)) << 8 | (phase2 - 1);

    /// <summary>Reads a receive buffer and frees it (READ RX BUFFER, 12.4: its flag clears when chip select goes high).</summary>
    private void Take(bool second, out CanFrame frame)
    {
        Span<byte> bytes = stackalloc byte[14];
        bytes.Clear();
        bytes[0] = (byte)(ReadBuffer | (second ? 4 : 0));
        _device.Transfer(bytes);

        frame = default;
        var id = bytes[1] << 21 | (bytes[2] & 0xE0) << 13 | (bytes[2] & 3) << 16 | bytes[3] << 8 | bytes[4];
        frame.Extended = (bytes[2] & ExtendedId) != 0;
        frame.Id = frame.Extended ? id : id >> StandardShift;
        frame.Remote = frame.Extended ? (bytes[5] & Remote) != 0 : (bytes[2] & StandardRemote) != 0;

        // the length is the sender's: 9 to 15 may be on the bus and mean 8 bytes
        var length = bytes[5] & 0x0F;
        frame.Length = length > 8 ? 8 : length;
        for (var i = 0; i < frame.Length && !frame.Remote; i++)
        {
            frame.Data[i] = bytes[6 + i];
        }
    }

    /// <summary>Whether a filter lets the frame through, by its own mask; every one does when none is set.</summary>
    private readonly bool Wanted(in CanFrame frame)
    {
        for (var i = 0; i < Filters; i++)
        {
            if ((_used >> i & 1) != 0 && (_extended >> i & 1) != 0 == frame.Extended
                && ((frame.Id ^ _ids[i]) & _masks[i]) == 0)
            {
                return true;
            }
        }

        return _used == 0;
    }

    private void Narrow(int filter, int id, int mask, int most, bool extended)
    {
        if ((uint)filter >= Filters || (uint)id > (uint)most || (uint)mask > (uint)most)
        {
            return;
        }

        var bit = 1 << filter;
        _ids[filter] = id;
        _masks[filter] = mask;
        _used |= (byte)bit;
        _extended = (byte)(extended ? _extended | bit : _extended & ~bit);
        Refilter();
    }

    /// <summary>Gives the chip the filters: its registers take them in its configuration mode only (4.5).</summary>
    private void Refilter()
    {
        if (_open && Enter(Configuration))
        {
            WriteFilters();
            _open = Enter(_mode);
        }
    }

    /// <summary>
    /// The two masks and the six filters: filters 0 and 1 share the first mask, 2 to 5 the second. A mask is the bits that
    /// each of its filters compares, so that none loses a frame. A place with no filter repeats one that is there.
    /// </summary>
    private void WriteFilters()
    {
        for (var group = 0; group < 2; group++)
        {
            var from = group == 0 ? 0 : 2;
            var to = group == 0 ? 2 : Filters;
            if ((_used & (group == 0 ? 0b000011 : 0b111100)) == 0 && _used != 0)
            {
                (from, to) = group == 0 ? (2, Filters) : (0, 2);
            }

            var mask = _used == 0 ? 0 : CanFrame.MaxExtendedId;
            var some = 0;
            for (var i = from; i < to; i++)
            {
                if ((_used >> i & 1) != 0)
                {
                    // a standard filter compares no bit of an extended id's: the chip would hold the data to them (4.5)
                    mask &= (_extended >> i & 1) != 0 ? _masks[i] : _masks[i] << StandardShift;
                    some = i;
                }
            }

            Write(Rxm0Sidh + 4 * group, mask, extended: false);
            for (var place = group == 0 ? 0 : 2; place < (group == 0 ? 2 : Filters); place++)
            {
                var i = place >= from && place < to && (_used >> place & 1) != 0 ? place : some;

                // with no filter at all, one place takes every standard frame and the next every extended one
                var extended = _used == 0 ? (place & 1) != 0 : (_extended >> i & 1) != 0;
                var id = _used == 0 ? 0 : extended ? _ids[i] : _ids[i] << StandardShift;
                Write(Rxf0Sidh + 4 * place + (place > 2 ? 4 : 0), id, extended);
            }
        }
    }

    /// <summary>
    /// Asks for a mode and waits until the chip is in it. It changes only once no frame waits to be sent (10.), so after 40
    /// ms, the time of the three buffers' frames at 10 kbit/s, those are dropped.
    /// </summary>
    private bool Enter(int mode)
    {
        Write(Canctrl, mode);                      // CLKEN 0: nothing on the module needs its clock output
        for (var step = 0; step < 1000; step++)
        {
            if ((Read(Canstat) & ModeBits) == mode)
            {
                Write(Canctrl, mode);
                return true;
            }

            if (step == 400)
            {
                Write(Canctrl, mode | AbortAll);
            }

            _device.Wait(100);
        }

        return false;
    }

    /// <summary>Counts the chip's word that it lost a frame, and takes it back (EFLG, 6-3).</summary>
    private void CountLost()
    {
        if (_open && (Read(Eflg) & Overflows) != 0)
        {
            _lost++;
            Span<byte> bytes = [BitModify, Eflg, Overflows, 0];
            _device.Transfer(bytes);
        }
    }

    /// <summary>
    /// An id in the four bytes that a buffer, a filter and a mask have for it (3-3 to 3-6): the standard id's 11 bits first,
    /// then whether it is extended, and the other 18.
    /// </summary>
    private static void Place(Span<byte> bytes, int id, bool extended)
    {
        bytes[0] = (byte)(id >> 21);
        bytes[1] = (byte)(id >> 13 & 0xE0 | id >> 16 & 3 | (extended ? ExtendedId : 0));
        bytes[2] = (byte)(id >> 8);
        bytes[3] = (byte)id;
    }

    private void Write(int register, int id, bool extended)
    {
        Span<byte> bytes = stackalloc byte[6];
        bytes[0] = WriteTo;
        bytes[1] = (byte)register;
        Place(bytes[2..], id, extended);
        _device.Transfer(bytes);
    }

    private void Write(int register, int value)
    {
        Span<byte> bytes = [WriteTo, (byte)register, (byte)value];
        _device.Transfer(bytes);
    }

    private int Read(int register)
    {
        Span<byte> bytes = [ReadFrom, (byte)register, 0];
        _device.Transfer(bytes);
        return bytes[2];
    }

    private int Status()
    {
        Span<byte> bytes = [ReadStatus, 0];
        _device.Transfer(bytes);
        return bytes[1];
    }

    private void Instruction(int instruction)
    {
        Span<byte> bytes = [(byte)instruction];
        _device.Transfer(bytes);
    }
}
