namespace ChipSharp.Hardware;

/// <summary>
/// The console's own port, as raw bytes both ways: every byte value 0 to 255 goes out and comes in as it is, with no
/// UTF-8 and no line endings added, for a binary link with a PC (a programmer's protocol, say). The port is the one
/// <c>Console.Write</c> writes to on the board: a UART through the board's USB bridge (the ESP32's UART0, the Uno's
/// USART0, the Blue Pill's USART1, ...), or the chip's own USB port (the ESP32-S3's, ESP32-C3's, ESP32-C5's and
/// ESP32-C6's USB Serial/JTAG; the CDC serial port of the boards pico-usb, rp2350-zero-usb and promicro), or the PC's
/// standard output and input.
/// <code>
/// ConsolePort.Open();
/// Span&lt;byte&gt; frame = stackalloc byte[64];
/// while (true)
/// {
///     var count = ConsolePort.Read(frame);   // what has arrived, at once
///     ConsolePort.Write(frame[..count]);     // back as it came
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A program that uses ConsolePort owns the console's port: the runtime writes none of its own text there, from
/// start-up on. Its failure messages ("Unhandled exception. ...") go nowhere: a program that fails stops without a word.
/// <c>chipsharp check</c> refuses Console (Write, WriteLine, Read, ReadLine) in such a program, as text and bytes on one
/// port would mix. What the chip's boot ROM prints at reset is not the runtime's, and stays (the ESP32 family's boot
/// messages: see docs/hardware/console-port.md for each board).
/// </para>
/// <para>
/// Bytes that arrive wait in a buffer until the program reads them. On a USB port the PC waits while the buffer is full,
/// so no byte is lost however long the program takes. On a UART nothing tells the sender to wait: bytes that come while
/// the buffer is full are lost, so read them in time.
/// </para>
/// <para>
/// Every chip with a console has it: its target file says <c>"console": true</c>, and <c>chipsharp check</c> refuses
/// ConsolePort on any other (a board file that turns the console off). The ATtiny85's console and the Padauk chips' only
/// send (a pin driven bit by bit), so there Read finds nothing. Native code only: a program built for the interpreter
/// cannot use it.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class ConsolePort
{
    /// <summary>
    /// Sets the console's port up for bytes: on a UART, its pins at 115200 baud, 8N1, receiving into a buffer from now
    /// on; on a USB port nothing more, as it is up from start-up. Again changes nothing. The other methods set the port
    /// up themselves when the program has not called Open.
    /// </summary>
    public static void Open() => throw ChipOnly.Method("ConsolePort.Open");

    /// <summary>
    /// Sends <paramref name="bytes"/> as they are, waiting while the port has no room for them: on a UART until its send
    /// FIFO takes each byte; on a USB port while a PC is there to take them (with none, they are dropped).
    /// </summary>
    public static void Write(ReadOnlySpan<byte> bytes) => throw ChipOnly.Method("ConsolePort.Write");

    /// <summary>Sends one byte, as <see cref="Write"/> does.</summary>
    public static void WriteByte(byte value) => throw ChipOnly.Method("ConsolePort.WriteByte");

    /// <summary>
    /// Moves the bytes that have arrived into <paramref name="buffer"/>, as many as it holds, and returns how many it
    /// moved: 0 when none has arrived. It does not wait.
    /// </summary>
    public static int Read(Span<byte> buffer) => throw ChipOnly.Method("ConsolePort.Read");

    /// <summary>The next byte that has arrived (0 to 255), or -1 when none has. It does not wait.</summary>
    public static int ReadByte() => throw ChipOnly.Method("ConsolePort.ReadByte");

    /// <summary>How many bytes have arrived and wait to be read.</summary>
    public static int Available() => throw ChipOnly.Method("ConsolePort.Available");

    /// <summary>
    /// Waits until what was written has left the chip: on a UART its last stop bit; on a USB port the last packet, taken
    /// by the PC, which ends the transfer (an empty packet after a full one). Without a PC it returns at once.
    /// </summary>
    public static void Flush() => throw ChipOnly.Method("ConsolePort.Flush");

    /// <summary>
    /// True while a PC is at the other end: on a CDC serial port (pico-usb, rp2350-zero-usb, promicro), while a program
    /// on the PC has the port open (DTR or RTS on); on the ESP32 family's USB Serial/JTAG port, while the board is
    /// plugged into a PC that runs its USB (its frames come), open or not; on a UART and on the PC, always (they cannot
    /// tell).
    /// </summary>
    public static bool Connected() => throw ChipOnly.Method("ConsolePort.Connected");
}
