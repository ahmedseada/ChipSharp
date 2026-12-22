using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A serial port whose frames begin at a break, as a protocol's logic reaches it: DMX512's (<see cref="DmxSender"/>,
/// <see cref="DmxReceiver"/>) and LIN's (<see cref="LinCommander"/>, <see cref="LinResponder"/>).
/// <see cref="UartBreakPort"/> is the real one; a core (<see cref="DmxReceiverCore{TPort}"/>) takes the port as a type
/// argument (<c>where TPort : struct, IBreakPort</c>), so ChipSharp calls the struct's methods directly, with no heap,
/// and a test on .NET gives the same core a line of its own making.
/// </summary>
public interface IBreakPort : ISerialPort
{
    /// <summary>How many bytes wait to be read, up to the next break (<see cref="Uart.Available"/>).</summary>
    int Available();

    /// <summary>
    /// True once for each break, when every byte before it has been read (<see cref="Uart.BreakReceived"/>);
    /// <see cref="ISerialPort.ReadByte"/> stops at a break until then.
    /// </summary>
    bool BreakReceived();

    /// <summary>
    /// Once everything before it has gone, a break and the mark after it, each at least so long
    /// (<see cref="Uart.SendBreak"/>).
    /// </summary>
    void SendBreak(int breakMicroseconds, int markMicroseconds);

    /// <summary>True while bytes are still going out (<see cref="Uart.Sending"/>); it does not wait.</summary>
    bool Sending();

    /// <summary>Waits until the last stop bit has gone (<see cref="Uart.WaitSent"/>).</summary>
    void WaitSent();

    /// <summary>The time in microseconds, its low 32 bits: only differences of it are used.</summary>
    int Now();
}

/// <summary>
/// A serial port of the board, through <see cref="Uart"/>, whose frames begin at a break. The program opens it first
/// (<see cref="Uart.Open(int, int, int, int, UartParity, int, UartStopBits)"/>).
/// </summary>
/// <remarks>
/// A readonly struct of 1 byte, plain C# over <see cref="Uart"/> and <see cref="Stopwatch.GetTimestamp"/> (microseconds on
/// a chip). A target whose serial ports have no breaks (<c>"uartLine"</c> not true) is refused by
/// <c>chipsharp check</c>. On .NET itself its methods reach ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct UartBreakPort : IBreakPort
{
    private readonly byte _port;

    /// <summary>UART <paramref name="port"/>, which the program opens before it uses this.</summary>
    public UartBreakPort(int port) => _port = (byte)port;

    /// <inheritdoc/>
    public int ReadByte() => Uart.ReadByte(_port);

    /// <inheritdoc/>
    public void WriteByte(byte value) => Uart.WriteByte(_port, value);

    /// <inheritdoc/>
    public int Available() => Uart.Available(_port);

    /// <inheritdoc/>
    public bool BreakReceived() => Uart.BreakReceived(_port);

    /// <inheritdoc/>
    public void SendBreak(int breakMicroseconds, int markMicroseconds) =>
        Uart.SendBreak(_port, breakMicroseconds, markMicroseconds);

    /// <inheritdoc/>
    public bool Sending() => Uart.Sending(_port);

    /// <inheritdoc/>
    public void WaitSent() => Uart.WaitSent(_port);

    /// <inheritdoc/>
    public int Now() => (int)Stopwatch.GetTimestamp();
}
