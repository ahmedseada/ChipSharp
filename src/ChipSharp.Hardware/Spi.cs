namespace ChipSharp.Hardware;

/// <summary>
/// The chip's SPI buses: a clock (SCK), the chip's data out (TX, also called MOSI or SDO) and its data in (RX, MISO,
/// SDI), for fast devices: shift registers, memories, converters, radios. <see cref="Open"/> a bus before using it.
/// With every byte the chip sends it receives one, most significant bit first. On the Raspberry Pi Pico there are two,
/// bus 0 and bus 1 (SPI0 and SPI1), each on pins of its own: for bus 0 SCK on GPIO 2, 6, 18 or 22, TX on 3, 7, 19 or 23
/// and RX on 0, 4, 16 or 20; for bus 1 SCK on GPIO 10, 14 or 26, TX on 11, 15 or 27 and RX on 8, 12, 24 or 28. On the
/// Arduino Uno there is one, bus 0, with SCK on D13, TX (MOSI) on D11 and RX (MISO) on D12; D10 (SS) is made an output
/// while it is open, so that the chip stays the bus's controller: it is the usual chip select.
/// </summary>
/// <remarks>
/// <para>
/// Chip select stays a <see cref="Pin"/> the program drives, so that one bus serves several devices, each with a pin
/// of its own: make it an output, high from the start (<c>Pin.Write(17, true); Pin.Output(17);</c>), then around
/// each transfer drive it low, transfer, and drive it high again. The methods return once the last bit has left, so
/// the pin can go high right after. A 74HC595 shift register takes its latch (RCLK) the same way: its outputs show
/// what it was sent when the pin goes high.
/// </para>
/// <para>
/// SPI has no answer to wait for, so the methods return nothing. A bus, a pin, a frequency or a mode the chip does not
/// have is a mistake in the program: <c>chipsharp check</c> names it when the value is a constant, and on the chip the
/// program stops with a message that says what is wrong. Nothing allocates.
/// </para>
/// <para>
/// These methods run on a chip whose target has SPI (<c>"spi": true</c> among its capabilities), in a program built
/// with ChipSharp. On .NET itself they throw <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Spi
{
    /// <summary>
    /// Sets up <paramref name="bus"/> as the bus's controller on the pins <paramref name="sck"/>, <paramref name="tx"/>
    /// and <paramref name="rx"/> (-1 for none: no <paramref name="rx"/> for a device that only listens, such as a shift
    /// register; no <paramref name="tx"/> for one that only talks), with its clock at <paramref name="frequency"/>
    /// hertz, from 2_000 to 62_500_000 (the chip takes the nearest it can make below it; the Uno makes 16 MHz / 2, 4, 8,
    /// ..., 128, from 125_000 to 8_000_000), in SPI
    /// <paramref name="mode"/> 0 to 3: 0 (the clock low when idle, bits read on its rising edge) suits most devices,
    /// 1 reads on the falling edge, 2 and 3 are 0 and 1 with the clock high when idle. Call it again to change the
    /// frequency or the mode, e.g. for another device on the same bus.
    /// </summary>
    public static void Open(int bus, int sck, int tx, int rx, int frequency, int mode) => throw ChipOnly.Method("Spi.Open");

    /// <summary>
    /// Sends <paramref name="data"/>, and drops what comes back. The bytes may be given one by one,
    /// <c>Spi.Write(bus, command, value)</c>: C# keeps them on the stack, with no heap.
    /// </summary>
    public static void Write(int bus, params ReadOnlySpan<byte> data) => throw ChipOnly.Method("Spi.Write");

    /// <summary>Fills <paramref name="data"/> with what the device sends while the chip sends zeros.</summary>
    public static void Read(int bus, Span<byte> data) => throw ChipOnly.Method("Spi.Read");

    /// <summary>
    /// Sends <paramref name="write"/> and, at the same time, fills <paramref name="read"/>, which must be as long, with
    /// what comes back: the byte that arrives while the first is sent is <c>read[0]</c>, and so on. The two may be the
    /// same span.
    /// </summary>
    public static void Transfer(int bus, ReadOnlySpan<byte> write, Span<byte> read) => throw ChipOnly.Method("Spi.Transfer");

    // ---- one byte as a value: no buffer of your own ---------------------------------------------------------------

    /// <summary>Sends the one byte <paramref name="value"/>, and drops what comes back (a command, a shift register's byte).</summary>
    public static void WriteByte(int bus, byte value) => throw ChipOnly.Method("Spi.WriteByte");

    /// <summary>Reads one byte while the chip sends a zero: the byte, 0 to 255.</summary>
    public static int ReadByte(int bus) => throw ChipOnly.Method("Spi.ReadByte");

    /// <summary>
    /// Sends the one byte <paramref name="value"/> and returns the byte that came back at the same time, 0 to 255.
    /// </summary>
    public static int TransferByte(int bus, byte value) => throw ChipOnly.Method("Spi.TransferByte");

    // ---- frames of 1 to 16 bits, for parts whose frames are not bytes -----------------------------------------------

    /// <summary>
    /// Sends <paramref name="frames"/>, each its lowest <paramref name="bits"/> bits (1 to 16), the most significant first,
    /// one right after another, and drops what comes back: <c>Spi.WriteFrames(0, 9, command, (ushort)(256 + value))</c>. The bits
    /// of a frame above its size are ignored. When the frames do not fill whole bytes, 1 to 7 zeros follow the last
    /// (<see cref="SpareBits.Last"/>), which the part must not mind.
    /// </summary>
    /// <remarks>
    /// The frames go out in the bus's bytes on every chip, a few at a time through 32 bytes of stack, however many they are:
    /// between two parts only the clock pauses. For frames that come one by one, or go out more than once, see
    /// <see cref="SpiFrames"/>.
    /// </remarks>
    public static void WriteFrames(int bus, int bits, params ReadOnlySpan<ushort> frames) => throw ChipOnly.Method("Spi.WriteFrames");

    /// <summary>
    /// The same with the spare bits where <paramref name="spare"/> says:
    /// <c>Spi.WriteFrames(0, 12, [level], SpareBits.First)</c> for a part that keeps the last bits it gets. (They come after
    /// the frames, in a span or in brackets, so that no frame can be taken for them.)
    /// </summary>
    public static void WriteFrames(int bus, int bits, ReadOnlySpan<ushort> frames, SpareBits spare) =>
        throw ChipOnly.Method("Spi.WriteFrames");

    /// <summary>
    /// Sends <paramref name="write"/> as <see cref="WriteFrames(int, int, ReadOnlySpan{ushort})"/> does and, at the same time,
    /// fills <paramref name="read"/>, which must be as long, with what comes back: the frame that arrives while the first is
    /// sent is <c>read[0]</c>, in its lowest <paramref name="bits"/> bits, the others 0, and so on. The two may be the same
    /// span, not two that overlap in part. What comes back with the spare bits is dropped, wherever
    /// <paramref name="spare"/> puts them.
    /// </summary>
    public static void TransferFrames(int bus, int bits, ReadOnlySpan<ushort> write, Span<ushort> read,
        SpareBits spare = SpareBits.Last) => throw ChipOnly.Method("Spi.TransferFrames");
}
