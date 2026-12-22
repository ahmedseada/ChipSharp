namespace ChipSharp.Hardware;

/// <summary>
/// The chip's own CAN controllers, by bus number: CAN 2.0 (classic CAN), the two-wire bus of cars, machines and
/// industrial sensors, where every node hears every frame and each frame carries an id (11 bits, or 29 in an extended
/// frame) and up to 8 data bytes. The ESP32 family's TWAI controllers (ESP32, ESP32-S3, ESP32-C3: bus 0; ESP32-C6 and
/// ESP32-C5: buses 0 and 1), the Blue Pill's bxCAN (bus 0) and the STM32H743's FDCAN1 and FDCAN2 (buses 0 and 1, in
/// classic mode) have one. <see cref="Open(int, int, int, int)"/> a bus before using it.
/// </summary>
/// <remarks>
/// <para>
/// The chip's TX and RX pins go to a CAN transceiver (a TJA1050, MCP2551 or SN65HVD230 module), which drives the bus's
/// two wires, CAN_H and CAN_L; the bus needs a 120 ohm resistor at each of its two ends. Without a transceiver,
/// <see cref="CanMode.Loopback"/> lets a program hear its own frames, for a first test on one board.
/// </para>
/// <para>
/// From <see cref="Open(int, int, int, int)"/> on, the chip receives on its own: an interrupt moves each frame that arrives (and that the
/// filters let through: <see cref="Filter"/>) into a buffer of 16 frames per bus, also while the program is busy, so
/// <see cref="Receive"/> and <see cref="Available"/> never wait and can be called from an interrupt handler. When the
/// buffer is full, the frames that arrive after are lost, and <see cref="Lost"/> counts them.
/// </para>
/// <para>
/// A bus that does not exist, a pin that cannot be that bus's TX or RX, a bitrate the chip cannot make, an id too big
/// for its kind or more than 8 data bytes stop the program with a message saying so; <c>chipsharp check</c> finds the
/// buses, pins and bitrates a program gives as constants before it runs. A chip without a CAN controller has none of
/// this: an MCP2515 module on an SPI bus gives one (ChipSharp.Components' <c>ICanBus</c> is the same for both).
/// </para>
/// <para>
/// Nothing here uses the heap. These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Can
{
    /// <summary>How many filters each bus takes, numbered 0 to 7 (<see cref="Filter"/>), on every chip.</summary>
    public const int FilterCount = 8;

    /// <summary>
    /// Starts CAN bus <paramref name="bus"/> on the pins <paramref name="tx"/> (which sends, to the transceiver's TXD or
    /// CTX) and <paramref name="rx"/> (which receives, from its RXD or CRX) at <paramref name="bitrate"/> bits per
    /// second, taking part in the bus as a normal node (<see cref="CanMode.Normal"/>). The bitrates are the standard
    /// ones: 1_000_000, 800_000, 500_000, 250_000, 125_000, 100_000, 50_000, 20_000 and 10_000, as far as the chip's
    /// clock makes them exactly (the ESP32 makes 20_000 and up; the STM32H743 every one but 800_000). It receives every
    /// frame until <see cref="Filter"/> narrows that. Call it again to change the pins, the bitrate or the mode: the bus
    /// starts afresh, with what it had received dropped.
    /// </summary>
    public static void Open(int bus, int tx, int rx, int bitrate) => throw ChipOnly.Method("Can.Open");

    /// <summary>
    /// Starts CAN bus <paramref name="bus"/> as <see cref="Open(int, int, int, int)"/> does, in <paramref name="mode"/>:
    /// <see cref="CanMode.Normal"/>, <see cref="CanMode.Loopback"/> (the bus hears its own frames, with no other node
    /// and no transceiver) or <see cref="CanMode.ListenOnly"/> (it receives but never drives the bus).
    /// </summary>
    public static void Open(int bus, int tx, int rx, int bitrate, CanMode mode) => throw ChipOnly.Method("Can.Open");

    /// <summary>
    /// Sends <paramref name="frame"/>: its <see cref="CanFrame.Id"/>, of its kind (<see cref="CanFrame.Extended"/>),
    /// and its <see cref="CanFrame.Length"/> data bytes, or a remote frame (<see cref="CanFrame.Remote"/>) asking for
    /// that many. True once the frame waits in one of the controller's transmit buffers, which sends it as soon as the bus
    /// is free (and again after an error, until it goes); it does not wait for the frame to be on the bus. While every
    /// buffer is full it waits, as long as 16 of the longest frames take at the bitrate (20 ms at 125 kbit/s), then gives
    /// false: no other node acknowledges the frames (alone on the bus, or no transceiver), or the bus is off
    /// (<see cref="State"/>). In <see cref="CanMode.ListenOnly"/> it sends nothing and gives false.
    /// </summary>
    public static bool Send(int bus, in CanFrame frame) => throw ChipOnly.Method("Can.Send");

    /// <summary>
    /// Sends a data frame with the standard (11-bit) <paramref name="id"/>, 0 to 2047, and <paramref name="data"/>, 0 to
    /// 8 bytes, as <see cref="Send(int, in CanFrame)"/> does: <c>Can.Send(0, 291, 1, 2, 3)</c>. The bytes may be given one
    /// by one: C# keeps them on the stack.
    /// </summary>
    public static bool Send(int bus, int id, params ReadOnlySpan<byte> data) => throw ChipOnly.Method("Can.Send");

    /// <summary>
    /// Sends a data frame with the extended (29-bit) <paramref name="id"/>, 0 to 536_870_911, and
    /// <paramref name="data"/>, 0 to 8 bytes, as <see cref="Send(int, in CanFrame)"/> does.
    /// </summary>
    public static bool SendExtended(int bus, int id, params ReadOnlySpan<byte> data) =>
        throw ChipOnly.Method("Can.SendExtended");

    /// <summary>
    /// Takes the oldest frame received out of the bus's buffer: true and the frame, or false (and an empty frame) when
    /// none has arrived. It does not wait.
    /// </summary>
    public static bool Receive(int bus, out CanFrame frame) => throw ChipOnly.Method("Can.Receive");

    /// <summary>How many frames have arrived and wait to be taken with <see cref="Receive"/>.</summary>
    public static int Available(int bus) => throw ChipOnly.Method("Can.Available");

    /// <summary>
    /// Lets frames with a standard (11-bit) id through filter <paramref name="filter"/> (0 to 7) when the bits of their id
    /// that <paramref name="mask"/> has set are those of <paramref name="id"/>: a mask of 2047 (every bit) lets
    /// <paramref name="id"/> alone through, a mask of 2040 the eight ids from <paramref name="id"/> with its lowest three
    /// bits 0. Once a bus has a filter, only the frames that one of its filters lets through arrive; extended frames need
    /// a filter of their own (<see cref="FilterExtended"/>). Call it again with the same number to change that filter.
    /// </summary>
    public static void Filter(int bus, int filter, int id, int mask) => throw ChipOnly.Method("Can.Filter");

    /// <summary>
    /// Lets frames with an extended (29-bit) id through filter <paramref name="filter"/> (0 to 7) when the bits of their
    /// id that <paramref name="mask"/> has set are those of <paramref name="id"/> (536_870_911, every bit, for one id),
    /// as <see cref="Filter"/> does for standard ids.
    /// </summary>
    public static void FilterExtended(int bus, int filter, int id, int mask) => throw ChipOnly.Method("Can.FilterExtended");

    /// <summary>Takes every filter off the bus: every frame arrives again, as after <see cref="Open(int, int, int, int)"/>.</summary>
    public static void AcceptAll(int bus) => throw ChipOnly.Method("Can.AcceptAll");

    /// <summary>
    /// The bus's error state, from its controller's error counters (ISO 11898-1's fault confinement):
    /// <see cref="CanState.Active"/> while it works, <see cref="CanState.Warning"/> once a counter has reached 96,
    /// <see cref="CanState.Passive"/> at 128 (it no longer signals the errors it sees), <see cref="CanState.BusOff"/>
    /// once it has sent too many frames that failed (256): it is then off the bus until <see cref="Recover"/>.
    /// </summary>
    public static CanState State(int bus) => throw ChipOnly.Method("Can.State");

    /// <summary>The transmit error counter, 0 to 255 (more in bus-off): up 8 for a frame that failed, down 1 for one that went.</summary>
    public static int TransmitErrors(int bus) => throw ChipOnly.Method("Can.TransmitErrors");

    /// <summary>The receive error counter, 0 to 255: up for a frame received with an error, down for a good one.</summary>
    public static int ReceiveErrors(int bus) => throw ChipOnly.Method("Can.ReceiveErrors");

    /// <summary>How many frames were lost since <see cref="Open(int, int, int, int)"/>: they arrived while the bus's buffer (or the controller's own) was full.</summary>
    public static int Lost(int bus) => throw ChipOnly.Method("Can.Lost");

    /// <summary>
    /// Brings a bus that is off (<see cref="CanState.BusOff"/>) back: the frames still waiting to be sent are dropped, and
    /// the controller joins the bus again once it has seen it quiet for 128 times 11 bits (1.4 ms at 1 Mbit/s), the error
    /// counters back at 0. It does not wait for that; <see cref="State"/> says when it is back. On a bus that is not off
    /// it does nothing.
    /// </summary>
    public static void Recover(int bus) => throw ChipOnly.Method("Can.Recover");

    /// <summary>
    /// Stops <paramref name="bus"/>: the frames waiting to be sent and those received are dropped, the controller is off,
    /// and its TX and RX pins are inputs with no pull, as <see cref="Pin.Input(int)"/> leaves a pin. The bus is then as
    /// before <see cref="Open(int, int, int, int)"/>. A bus that is not open is left as it is.
    /// </summary>
    public static void Close(int bus) => throw ChipOnly.Method("Can.Close");
}

/// <summary>How a CAN bus takes part in the bus: <see cref="Can.Open(int, int, int, int, CanMode)"/>.</summary>
public enum CanMode
{
    /// <summary>A normal node: it sends, receives, and acknowledges the frames of the others.</summary>
    Normal = 0,

    /// <summary>
    /// The controller's self test: every frame it sends it also receives (the filters still apply), and it needs no other
    /// node to acknowledge them, so a program can try CAN on one board with no transceiver and nothing wired. On the
    /// STM32s the frames stay inside the chip (the TX pin stays high); on the ESP32s the TX pin still sends them, and the
    /// controller hears them back from it inside the chip.
    /// </summary>
    Loopback = 1,

    /// <summary>
    /// It receives every frame but never drives the bus: no acknowledgement and no error frame, so it can watch a bus
    /// without changing it. <see cref="Can.Send(int, in CanFrame)"/> gives false.
    /// </summary>
    ListenOnly = 2,
}

/// <summary>A CAN bus's error state: <see cref="Can.State"/>.</summary>
public enum CanState
{
    /// <summary>Error-active: both error counters below 96; the bus works.</summary>
    Active = 0,

    /// <summary>Still error-active, but a counter has reached 96: errors are frequent (a loose wire, a wrong bitrate).</summary>
    Warning = 1,

    /// <summary>Error-passive: a counter has reached 128; the controller still sends and receives, but no longer signals errors.</summary>
    Passive = 2,

    /// <summary>Bus-off: the transmit counter passed 255; the controller is off the bus until <see cref="Can.Recover"/>.</summary>
    BusOff = 3,
}

/// <summary>
/// One CAN frame: its id, of one of the two kinds (standard, 11 bits; extended, 29 bits), whether it is a remote frame
/// (a request for data, with none of its own), and up to 8 data bytes. A struct of 20 bytes: it lives on the stack or in a
/// static field, with no heap. <c>default</c> is a standard data frame with id 0 and no data.
/// </summary>
/// <remarks>
/// <code>
/// var frame = new CanFrame(291, 1, 2, 3);      // standard id 291, three bytes
/// Can.Send(0, frame);
/// if (Can.Receive(0, out var got))
///     Console.WriteLine($"{got.Id}: {got.Length} bytes, the first {got.Data[0]}");
/// </code>
/// </remarks>
public struct CanFrame
{
    /// <summary>The highest standard (11-bit) id: 2047, every one of its bits set (a filter's mask for one id).</summary>
    public const int MaxStandardId = 2047;

    /// <summary>The highest extended (29-bit) id: 536_870_911, every one of its bits set (a filter's mask for one id).</summary>
    public const int MaxExtendedId = 536_870_911;

    /// <summary>The id: 0 to <see cref="MaxStandardId"/>, or to <see cref="MaxExtendedId"/> when <see cref="Extended"/>.</summary>
    public int Id;

    /// <summary>True for an extended (29-bit) id, false for a standard (11-bit) one.</summary>
    public bool Extended;

    /// <summary>True for a remote frame: a request for <see cref="Length"/> bytes, which carries no data itself.</summary>
    public bool Remote;

    /// <summary>How many of <see cref="Data"/>'s bytes the frame has (or asks for, when <see cref="Remote"/>): 0 to 8.</summary>
    public int Length;

    /// <summary>The data bytes: the first <see cref="Length"/> are the frame's (the others 0 in a frame received).</summary>
    public Bytes8 Data;

    /// <summary>
    /// A data frame with the standard (11-bit) <paramref name="id"/> and <paramref name="data"/>, 0 to 8 bytes (more is
    /// kept as the length, and <see cref="Can.Send(int, in CanFrame)"/> stops the program for it).
    /// </summary>
    public CanFrame(int id, params ReadOnlySpan<byte> data)
    {
        Id = id;
        Length = data.Length;
        for (var i = 0; i < data.Length && i < Bytes8.Length; i++)
        {
            Data[i] = data[i];
        }
    }
}
