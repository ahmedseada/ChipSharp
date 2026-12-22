namespace ChipSharp.Hardware;

/// <summary>
/// The chip's serial ports (UARTs), by number: on the Raspberry Pi Pico, UART0 and UART1, 8 data bits, no parity, one
/// stop bit. <see cref="Open"/> a port before using it. UART0 is also the console's: <c>Console.Write</c> sends on it
/// and <c>Console.Read</c> and <c>Console.ReadLine</c> read from it (on GPIO 0 and 1 at 115200 baud, unless the
/// program opens UART0 on other pins or at another speed).
/// </summary>
/// <remarks>
/// <para>
/// From <see cref="Open"/> on, the chip receives on its own: an interrupt moves each byte that arrives into a buffer
/// of 256 bytes per port, also while the program is busy, so <see cref="Read"/>, <see cref="ReadByte"/> and
/// <see cref="Available"/> never wait and can be called from an interrupt handler. When the buffer is full, the bytes
/// that arrive after are lost. <see cref="Watch"/> runs the program's <c>[Interrupt(Event.Uart)]</c> method each time
/// bytes arrive.
/// </para>
/// <para>
/// A port that is not open, or a pin that cannot be that port's TX or RX, stops the program with a message saying so;
/// <c>chipsharp check</c> finds the pins and ports a program gives as constants before it runs.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Uart
{
    /// <summary>
    /// Opens UART <paramref name="port"/> (0 or 1 on the Pico) on the pins <paramref name="tx"/> (which sends) and
    /// <paramref name="rx"/> (which receives), at <paramref name="baud"/> bits per second, 8N1. On the Pico, UART0's TX
    /// is GPIO 0, 12, 16 or 28 and its RX GPIO 1, 13, 17 or 29; UART1's TX is GPIO 4, 8, 20 or 24 and its RX GPIO 5,
    /// 9, 21 or 25. The speed can be from 120 to 7812500 baud.
    /// </summary>
    public static void Open(int port, int tx, int rx, int baud) => throw ChipOnly.Method("Uart.Open");

    /// <summary>Sends <paramref name="bytes"/>, waiting while the port's 32-byte send FIFO is full.</summary>
    public static void Write(int port, params ReadOnlySpan<byte> bytes) => throw ChipOnly.Method("Uart.Write");

    /// <summary>Sends one byte, waiting while the port's send FIFO is full.</summary>
    public static void WriteByte(int port, byte value) => throw ChipOnly.Method("Uart.WriteByte");

    /// <summary>
    /// Moves the bytes that have arrived into <paramref name="buffer"/>, as many as it holds, and returns how many it
    /// moved: 0 when none has arrived. It does not wait.
    /// </summary>
    public static int Read(int port, Span<byte> buffer) => throw ChipOnly.Method("Uart.Read");

    /// <summary>The next byte that has arrived (0 to 255), or -1 when none has. It does not wait.</summary>
    public static int ReadByte(int port) => throw ChipOnly.Method("Uart.ReadByte");

    /// <summary>How many bytes have arrived and wait to be read.</summary>
    public static int Available(int port) => throw ChipOnly.Method("Uart.Available");

    /// <summary>
    /// Runs the program's <c>[Interrupt(Event.Uart)]</c> method each time bytes arrive on <paramref name="port"/>, after
    /// they are in the buffer (at once when some are waiting already). One method handles every port watched; it can
    /// read them with <see cref="Read"/>, <see cref="ReadByte"/> and <see cref="Available"/>.
    /// </summary>
    public static void Watch(int port) => throw ChipOnly.Method("Uart.Watch");

    /// <summary>Stops watching <paramref name="port"/>: bytes that arrive still go into its buffer, but no longer run the method.</summary>
    public static void Unwatch(int port) => throw ChipOnly.Method("Uart.Unwatch");

    /// <summary>
    /// Stops <paramref name="port"/>: what it was sending goes out first, then the UART is off, the bytes waiting in its
    /// buffer are dropped, it is no longer watched, and its TX and RX pins are inputs with no pull, as
    /// <see cref="Pin.Input(int)"/> leaves a pin, so the chip drives neither line. The port is then as before
    /// <see cref="Open"/>: the other methods stop the program until a later <see cref="Open"/> starts it again (on any
    /// of its pins, at any speed). A port that is not open is left as it is. When the console is on the port (UART0 on
    /// the Pico), the console's next text starts it again as at start-up: on GPIO 0 and 1 at 115200 baud.
    /// </summary>
    public static void Close(int port) => throw ChipOnly.Method("Uart.Close");

    /// <summary>
    /// Finds the speed of the open <paramref name="port"/>'s other end from the next character it sends, and runs the
    /// port at that speed: for a device that picks its own speed and sends a 'U' (85, bits 01010101) first, as a Padauk chip's
    /// program does for its programmer. It waits for the RX line to go low (a start bit), times the character's edges,
    /// and returns the speed in baud: the standard speed (9600, 19200, 38400, 57600, 115200, ...) when the one measured
    /// is within 3 percent of it, else the speed measured. The port runs at the speed measured from the moment the
    /// character has ended, so the bytes after it go into the buffer; the character itself, and the bytes that were
    /// waiting, are dropped. 0 when <paramref name="timeoutMicroseconds"/>, counted from the call, pass first (or it is 0
    /// or less): the port then keeps its speed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A 'U' is the best character: its ten bits alternate. Any character that has a lone bit (one between two of the
    /// other level, the start bit too when the character's lowest bit is 1) works, as most do; one without (0, 240)
    /// measures too slow a speed. On the Pico the runtime times the edges itself on SysTick's 125 MHz, the interrupts off
    /// from the start bit to the character's end (a millisecond at 9600 baud); on the ESP32 the UART's autobaud hardware
    /// times them. The speeds it finds and how closely: docs/hardware/uart.md.
    /// </para>
    /// <para>
    /// It waits, so an interrupt handler does not call it. A port that is not open stops the program, as for
    /// <see cref="Read"/>. <c>chipsharp check</c> refuses it, and <see cref="Close"/>, for a target whose runtime does
    /// not have them yet (<c>"uartControl"</c> not true: so far the Pico's, the RP2350's and the ESP32's have them).
    /// </para>
    /// </remarks>
    public static int DetectBaud(int port, int timeoutMicroseconds) => throw ChipOnly.Method("Uart.DetectBaud");
}
