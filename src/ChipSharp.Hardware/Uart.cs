namespace ChipSharp.Hardware;

/// <summary>
/// The chip's serial ports (UARTs), by number: on the Raspberry Pi Pico, UART0 and UART1, 8 data bits, no parity, one
/// stop bit unless <see cref="Open(int, int, int, int, UartParity, int, UartStopBits)"/> gives another frame format.
/// <see cref="Open(int, int, int, int)"/> a port before using it. UART0 is also the console's: <c>Console.Write</c>
/// sends on it and <c>Console.Read</c> and <c>Console.ReadLine</c> read from it (on GPIO 0 and 1 at 115200 baud, unless
/// the program opens UART0 on other pins or at another speed).
/// </summary>
/// <remarks>
/// <para>
/// From <see cref="Open(int, int, int, int)"/> on, the chip receives on its own: an interrupt moves each byte that
/// arrives into a buffer of 256 bytes per port, also while the program is busy, so <see cref="Read"/>,
/// <see cref="ReadByte"/> and <see cref="Available"/> never wait and can be called from an interrupt handler. When the
/// buffer is full, the bytes that arrive after are lost. <see cref="Watch"/> runs the program's
/// <c>[Interrupt(Event.Uart)]</c> method each time bytes arrive.
/// </para>
/// <para>
/// A program that polls has each byte as soon as its last bit is in. On the chips whose UART has a receive FIFO (the
/// RP2040, the RP2350 and the ESP32s but the ESP8266) the event comes later, once 16 bytes wait or the line has been quiet
/// for a while (32 bits on the Pico), and a watched port gives its bytes with it: docs/hardware/uart.md, How soon a byte is
/// there.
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

    /// <summary>
    /// Opens UART <paramref name="port"/> as <see cref="Open(int, int, int, int)"/> does, with another frame format: its
    /// <paramref name="parity"/>, <paramref name="dataBits"/> (7 or 8) and <paramref name="stopBits"/>, in the order of
    /// .NET's <c>SerialPort</c>. <c>Uart.Open(1, 4, 5, 19200, UartParity.Even, 8, UartStopBits.One)</c> is Modbus RTU's
    /// 8E1; <c>Uart.Open(1, 4, 5, 250000, UartParity.None, 8, UartStopBits.Two)</c> is DMX512's 8N2.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every chip sends 8N1, 8E1, 8O1 and 8N2; which other formats a chip has is in docs/hardware/uart.md (the
    /// STM32s, the CH32V003 and the STM8S103 send 7 data bits only with a parity bit; the nRF52840 sends 8 data bits only,
    /// with even parity or none). <c>chipsharp check</c> refuses a format the target does not have, given as constants,
    /// and so does the runtime while the program runs. A byte received with a wrong parity or stop bit is kept as it
    /// came, as with 8N1. With 7 data bits, a byte's highest bit is not sent, and bytes received have it 0.
    /// </para>
    /// <para>
    /// A later <see cref="Open(int, int, int, int)"/> of the port is 8N1 again. <c>chipsharp check</c> refuses it for a
    /// target whose runtime does not have it yet (<c>"uartLine"</c> not true), as <see cref="WaitSent"/>,
    /// <see cref="Sending"/>, <see cref="SendBreak"/>, <see cref="BreakReceived"/> and <see cref="DriverEnable"/>.
    /// </para>
    /// </remarks>
    public static void Open(int port, int tx, int rx, int baud, UartParity parity, int dataBits, UartStopBits stopBits) =>
        throw ChipOnly.Method("Uart.Open");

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
    /// <see cref="Open(int, int, int, int)"/>: the other methods stop the program until a later Open starts it again (on
    /// any of its pins, at any speed). A port that is not open is left as it is. When the console is on the port (UART0
    /// on the Pico), the console's next text starts it again as at start-up: on GPIO 0 and 1 at 115200 baud. A
    /// driver-enable pin (<see cref="DriverEnable"/>) is left low, an output.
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

    /// <summary>
    /// Waits until everything sent on <paramref name="port"/> has left the chip: the send FIFO empty and the last byte's
    /// stop bit gone from the TX pin. Then the driver-enable pin, if the port has one (<see cref="DriverEnable"/>), is
    /// low. At once when nothing is being sent.
    /// </summary>
    /// <remarks>
    /// For a reply's timeout that starts when the request has gone, or before <see cref="Close"/>, a change of speed, or
    /// sleep. It waits at most for what the FIFO holds (32 bytes on the Pico), so an interrupt handler may call it.
    /// </remarks>
    public static void WaitSent(int port) => throw ChipOnly.Method("Uart.WaitSent");

    /// <summary>
    /// True while <paramref name="port"/> is still sending: bytes in its send FIFO, or the last byte's stop bit not yet
    /// gone. It does not wait.
    /// </summary>
    public static bool Sending(int port) => throw ChipOnly.Method("Uart.Sending");

    /// <summary>
    /// Sends a break on <paramref name="port"/>: once everything before it has gone, holds the TX line low for
    /// <paramref name="breakMicroseconds"/>, then high (the mark after the break) for
    /// <paramref name="markMicroseconds"/>, and returns; the next byte starts at once after. DMX512's frame starts with
    /// <c>Uart.SendBreak(port, 176, 12)</c> (a break of at least 92 us, a mark of at least 12); LIN's with a break of 13
    /// bits and a delimiter of 1 (at 19200 baud, <c>Uart.SendBreak(port, 677, 52)</c>), then the sync byte 0x55.
    /// </summary>
    /// <remarks>
    /// The times are at least those given (a few microseconds more at most); 0 or less is none. It waits, the
    /// interrupts on, so the program's other events still run; an interrupt handler may call it too. On a port with a
    /// driver-enable pin (<see cref="DriverEnable"/>) the pin goes high before the break and stays high after it: the
    /// bytes sent after it turn it off after their last stop bit (or <see cref="WaitSent"/> does).
    /// </remarks>
    public static void SendBreak(int port, int breakMicroseconds, int markMicroseconds) =>
        throw ChipOnly.Method("Uart.SendBreak");

    /// <summary>
    /// True once for each break that has arrived on <paramref name="port"/> (the RX line low for longer than a whole
    /// character), when the program has read every byte that came before it; false otherwise. It does not wait.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A break is where a DMX512 frame or a LIN header starts, so the bytes before it and after it must not be mixed up:
    /// from a break on, <see cref="Read"/>, <see cref="ReadByte"/> and <see cref="Available"/> stop at it (they give the
    /// bytes before it, then nothing) until <see cref="BreakReceived"/> has returned true, and then go on with the bytes
    /// after it. The break's own zero byte is not in the buffer. A second break that comes before the first has been
    /// taken drops the bytes between the two (the port keeps one break waiting). A watched port
    /// (<see cref="Watch"/>) runs the <c>[Interrupt(Event.Uart)]</c> method for a break too.
    /// </para>
    /// <para>
    /// Only the build of a program that calls it watches for breaks: in every other program a break arrives as a zero
    /// byte, as before.
    /// </para>
    /// </remarks>
    public static bool BreakReceived(int port) => throw ChipOnly.Method("Uart.BreakReceived");

    /// <summary>
    /// Gives <paramref name="port"/> an RS485 driver-enable pin: from now on the pin is high while the port sends (from
    /// before the first start bit) and low once the last stop bit has gone, the line free for the other end's answer. For
    /// a MAX485-style transceiver with DE and /RE tied together: low receives, high sends. <paramref name="pin"/> goes
    /// low at once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where the chip's UART switches the pin itself, the runtime lets it (the STM32H743's USART1 when the pin is its
    /// DE pin, PA12); elsewhere the runtime's interrupt turns it off when the UART says the last stop bit has gone (on the
    /// Pico, a timer alarm checks the UART at the end of each byte's time). docs/hardware/uart.md says for each chip.
    /// </para>
    /// <para>
    /// The pin stays the port's until a later <see cref="Open(int, int, int, int)"/>, which leaves it low with no port
    /// (call <see cref="DriverEnable"/> again after it), or <see cref="Close"/>, which leaves it low.
    /// </para>
    /// </remarks>
    public static void DriverEnable(int port, int pin) => throw ChipOnly.Method("Uart.DriverEnable");
}

/// <summary>
/// The parity bit of a serial port's frame (<see cref="Uart.Open(int, int, int, int, UartParity, int, UartStopBits)"/>),
/// with the values of .NET's <c>System.IO.Ports.Parity</c>.
/// </summary>
public enum UartParity
{
    /// <summary>No parity bit, as in 8N1.</summary>
    None = 0,

    /// <summary>A parity bit that makes the number of 1 bits odd, as in 8O1.</summary>
    Odd = 1,

    /// <summary>A parity bit that makes the number of 1 bits even, as in 8E1 (Modbus RTU's default).</summary>
    Even = 2,
}

/// <summary>
/// The stop bits of a serial port's frame (<see cref="Uart.Open(int, int, int, int, UartParity, int, UartStopBits)"/>),
/// with the values of .NET's <c>System.IO.Ports.StopBits</c>.
/// </summary>
public enum UartStopBits
{
    /// <summary>One stop bit, as in 8N1.</summary>
    One = 1,

    /// <summary>Two stop bits, as in 8N2 (DMX512's).</summary>
    Two = 2,
}
