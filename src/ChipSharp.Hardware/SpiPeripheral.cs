namespace ChipSharp.Hardware;

/// <summary>
/// The chip as an SPI peripheral: a device that another chip (the bus's controller, a second board's <see cref="Spi"/>)
/// selects and clocks. A transfer is everything from the select pin going low to it going high: the controller's bytes
/// come in while the program's go out, one for one. <see cref="Open"/> gives it the program's two buffers; from then on the
/// runtime moves the bytes, and the program deals with whole transfers, in its <c>[Interrupt(Event.SpiPeripheral)]</c>
/// method or by asking in Main's loop:
/// <code>
/// SpiPeripheral.Open(0, sck: 18, tx: 19, rx: 16, select: 17, mode: 1, Received, Prepared);
/// SpiPeripheral.Reply(0, 1, 2, 3);                              // what the first transfer gets
///
/// partial class Program
/// {
///     static readonly byte[] Received = new byte[16];           // the program's own memory, for as long as it runs
///     static readonly byte[] Prepared = new byte[16];
///
///     [Interrupt(Event.SpiPeripheral)]
///     static void OnTransfer()
///     {
///         Bytes16 command = default;
///         if (SpiPeripheral.Read(0, command) &gt; 0)
///         {
///             SpiPeripheral.Reply(0, (byte)(command[0] + 1));    // what the next transfer gets
///         }
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>SPI cannot wait</b>: the controller's clock takes a byte whether there is one or not, so the answer to a transfer
/// goes out in the next one, and must be there before it starts. A reply is sent once. A transfer that comes with no new
/// reply gets <see cref="Filler"/> bytes, so a late program shows as filler, never as an old answer; so does every byte
/// past the reply's end.
/// </para>
/// <para>
/// <b>What comes in</b> goes into the received buffer; bytes past its end are dropped, never stored. A transfer waits for
/// <see cref="Read"/>, and one that comes with it unread is lost (and gets filler). Between two transfers the chip needs
/// a moment to be ready again, the handler's time included; the controller leaves it that pause.
/// </para>
/// <para>
/// <b>In a handler</b> <see cref="Read"/> and <see cref="Reply"/> are safe: neither waits nor allocates. Bytes come while
/// other handlers run, so every handler of the program must be short: docs/hardware/spi-peripheral.md gives each chip's
/// fastest clock, its modes, its pause between transfers and what a byte that comes too soon does, and how to wire two
/// boards.
/// </para>
/// <para>
/// A chip has it when its target file says <c>"spiPeripheral": true</c>; <c>chipsharp check</c> refuses the class on
/// every other target. On .NET itself the methods throw <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class SpiPeripheral
{
    /// <summary>What a controller reads when there is no reply, and past a reply's end: 255.</summary>
    public const byte Filler = 255;

    /// <summary>
    /// Makes the chip a peripheral on <paramref name="bus"/>, 8 bits a byte, the most significant first, in the
    /// controller's SPI <paramref name="mode"/> (0 to 3, those the chip can: 1 and 3 on the RP2040 and the RP2350). Every
    /// pin is named as this chip sees it: <paramref name="tx"/> sends (to the controller's RX, MISO),
    /// <paramref name="rx"/> receives (from its TX, MOSI), <paramref name="sck"/> is its clock and
    /// <paramref name="select"/> its chip select, low while it talks to this chip.
    /// <paramref name="received"/> takes the controller's bytes and <paramref name="reply"/> keeps the bytes of
    /// <see cref="Reply"/>: at least one byte each, as long as the longest transfer. The runtime uses them from its
    /// interrupt until <see cref="Close"/>, so they must be <c>static readonly</c> arrays (or a static
    /// <see cref="Bytes32"/> and the like), which <c>chipsharp check</c> checks; the program uses <see cref="Read"/> and
    /// <see cref="Reply"/>, not the arrays themselves.
    /// </summary>
    public static void Open(int bus, int sck, int tx, int rx, int select, int mode, Span<byte> received, Span<byte> reply) =>
        throw ChipOnly.Method("SpiPeripheral.Open");

    /// <summary>
    /// Takes the bytes of the transfer that waits into <paramref name="data"/>, from its first, and returns how many that
    /// is; 0 when none waits. The transfer is gone after it: what <paramref name="data"/> has no room for is dropped, so
    /// make it as long as Open's received buffer. It does not wait.
    /// </summary>
    public static int Read(int bus, Span<byte> data) => throw ChipOnly.Method("SpiPeripheral.Read");

    /// <summary>
    /// What the next transfer gets, copied into the reply buffer, from its first byte, once; again before that transfer
    /// replaces it. False, and nothing changed, when it cannot be the next transfer's: one waits to be read first
    /// (<see cref="Read"/>), or the controller is in the middle of one. More bytes than the reply buffer holds stop the
    /// program with a message.
    /// </summary>
    public static bool Reply(int bus, params ReadOnlySpan<byte> data) => throw ChipOnly.Method("SpiPeripheral.Reply");

    /// <summary>
    /// Leaves the bus: the chip no longer answers its select pin, its pins are inputs with no pull, and the buffers are
    /// the program's again. Nothing for a bus that is not open.
    /// </summary>
    public static void Close(int bus) => throw ChipOnly.Method("SpiPeripheral.Close");
}
