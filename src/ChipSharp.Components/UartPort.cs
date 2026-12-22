using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A serial port as a part's logic reaches it: the next byte received, if one has come, and a byte to send.
/// <see cref="UartPort"/> is the real one; a part's core (<see cref="EspAtCore{TPort}"/>) takes the port as a type
/// argument (<c>where TPort : struct, ISerialPort</c>), so ChipSharp calls the struct's methods directly, with no heap,
/// and a test on .NET gives the same core a fake device on the other end instead.
/// </summary>
public interface ISerialPort
{
    /// <summary>The next byte received (0 to 255), or -1 when none has come; it does not wait.</summary>
    int ReadByte();

    /// <summary>Sends <paramref name="value"/>.</summary>
    void WriteByte(byte value);
}

/// <summary>
/// A serial port of the board, through <see cref="Uart"/>: <see cref="Uart.Open(int, int, int, int)"/> it at the device's speed first,
/// then make one with its number.
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 115200);
/// var port = new UartPort(1);
/// port.WriteByte((byte)'A');
/// </code>
/// </summary>
/// <remarks>
/// A readonly struct of 1 byte. Plain C# over <see cref="Uart.ReadByte"/> and <see cref="Uart.WriteByte"/>, which never
/// wait for a byte to come (the port's 256-byte buffer holds what arrived) and wait only while the send FIFO is full;
/// on .NET itself they reach ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct UartPort : ISerialPort
{
    private readonly byte _port;

    /// <summary>UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has set up.</summary>
    public UartPort(int port) => _port = (byte)port;

    /// <summary>The next byte the port received, or -1 when none has come (<see cref="Uart.ReadByte"/>).</summary>
    public int ReadByte() => Uart.ReadByte(_port);

    /// <summary>Sends <paramref name="value"/> (<see cref="Uart.WriteByte"/>).</summary>
    public void WriteByte(byte value) => Uart.WriteByte(_port, value);
}
