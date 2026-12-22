using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An open CAN bus as code over it reaches it: <see cref="Can"/>'s members for one bus, so that the same code runs over the
/// chip's own CAN controller (<see cref="CanBus"/>) or over an MCP2515 module (Mcp2515) on an SPI bus. Code that takes it as
/// a type argument (<c>where TBus : struct, ICanBus</c>) is compiled for the struct it gets, which ChipSharp calls
/// directly, with no heap and no boxing; a test on .NET gives the same code a fake instead.
/// <code>
/// static void Echo&lt;TBus&gt;(ref TBus bus) where TBus : struct, ICanBus
/// {
///     while (bus.Receive(out var frame))
///     {
///         frame.Id++;                      // answer each frame with the next id
///         bus.Send(frame);
///     }
/// }
///
/// Can.Open(0, tx: 5, rx: 4, bitrate: 500_000);
/// var bus = new CanBus(0);                 // the chip's own controller, bus 0
/// Echo(ref bus);
/// </code>
/// </summary>
/// <remarks>
/// Each member does what <see cref="Can"/>'s member of the same name does for its bus; see there. Opening the bus is the
/// part's own (Can.Open for the chip's controller: its pins and bitrate; an MCP2515's SPI bus, chip select and crystal),
/// so it is not here. Pass the part by <c>ref</c> when it keeps state, so that the code works on the caller's part and not
/// on a copy of it; <see cref="CanBus"/> keeps only its number.
/// </remarks>
public interface ICanBus
{
    /// <summary>How many filters the bus takes, numbered from 0 (<see cref="Can.FilterCount"/> on the chip's controllers).</summary>
    int FilterCount { get; }

    /// <summary>Sends a frame (<see cref="Can.Send(int, in CanFrame)"/>): true once it waits in a transmit buffer.</summary>
    bool Send(in CanFrame frame);

    /// <summary>The oldest frame received, or false when none has arrived (<see cref="Can.Receive"/>); it does not wait.</summary>
    bool Receive(out CanFrame frame);

    /// <summary>How many frames wait to be received (<see cref="Can.Available"/>).</summary>
    int Available { get; }

    /// <summary>Lets the standard ids through filter <paramref name="filter"/> whose bits in <paramref name="mask"/> are <paramref name="id"/>'s (<see cref="Can.Filter"/>).</summary>
    void Filter(int filter, int id, int mask);

    /// <summary>The same for extended ids (<see cref="Can.FilterExtended"/>).</summary>
    void FilterExtended(int filter, int id, int mask);

    /// <summary>Every filter off: every frame arrives (<see cref="Can.AcceptAll"/>).</summary>
    void AcceptAll();

    /// <summary>The bus's error state (<see cref="Can.State"/>).</summary>
    CanState State { get; }

    /// <summary>The transmit error counter (<see cref="Can.TransmitErrors"/>).</summary>
    int TransmitErrors { get; }

    /// <summary>The receive error counter (<see cref="Can.ReceiveErrors"/>).</summary>
    int ReceiveErrors { get; }

    /// <summary>The frames lost to full buffers since the bus was opened (<see cref="Can.Lost"/>).</summary>
    int Lost { get; }

    /// <summary>Brings a bus-off bus back (<see cref="Can.Recover"/>).</summary>
    void Recover();
}

/// <summary>
/// One of the chip's own CAN buses as an <see cref="ICanBus"/>: each member is <see cref="Can"/>'s for its bus number.
/// <c>new CanBus(0)</c>, once <c>Can.Open(0, ...)</c> has started bus 0, wherever code takes a
/// <c>TBus : struct, ICanBus</c>.
/// </summary>
/// <remarks>
/// A readonly struct of the bus's number. <c>chipsharp check</c> refuses it where it refuses <see cref="Can"/>: on a chip
/// without a CAN controller (docs/hardware/can.md). On .NET itself its members reach ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct CanBus : ICanBus
{
    private readonly int _bus;

    /// <summary>The chip's CAN bus <paramref name="bus"/>, which Can.Open starts.</summary>
    public CanBus(int bus) => _bus = bus;

    /// <summary>The bus's number.</summary>
    public int Number => _bus;

    /// <inheritdoc/>
    public int FilterCount => Can.FilterCount;

    /// <inheritdoc/>
    public bool Send(in CanFrame frame) => Can.Send(_bus, frame);

    /// <inheritdoc/>
    public bool Receive(out CanFrame frame) => Can.Receive(_bus, out frame);

    /// <inheritdoc/>
    public int Available => Can.Available(_bus);

    /// <inheritdoc/>
    public void Filter(int filter, int id, int mask) => Can.Filter(_bus, filter, id, mask);

    /// <inheritdoc/>
    public void FilterExtended(int filter, int id, int mask) => Can.FilterExtended(_bus, filter, id, mask);

    /// <inheritdoc/>
    public void AcceptAll() => Can.AcceptAll(_bus);

    /// <inheritdoc/>
    public CanState State => Can.State(_bus);

    /// <inheritdoc/>
    public int TransmitErrors => Can.TransmitErrors(_bus);

    /// <inheritdoc/>
    public int ReceiveErrors => Can.ReceiveErrors(_bus);

    /// <inheritdoc/>
    public int Lost => Can.Lost(_bus);

    /// <inheritdoc/>
    public void Recover() => Can.Recover(_bus);
}
