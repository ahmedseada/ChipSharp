using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A serial port as a part whose protocol has times of its own reaches it: <see cref="ISerialPort"/>'s two members, a
/// clock and a wait. <see cref="SerialLine"/> is the real one; a part's core takes the line as a type argument
/// (<c>where TLine : struct, ISerialLine</c>), so ChipSharp calls the struct's methods directly, with no heap, and a
/// test on .NET gives the same core a fake device and a clock of its own.
/// </summary>
public interface ISerialLine : ISerialPort
{
    /// <summary>
    /// The time now in microseconds, from any start. It wraps round, so only the difference of two is a time (as a
    /// <c>uint</c>, up to 71 minutes).
    /// </summary>
    int Microseconds();

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);

    /// <summary>Waits until the last stop bit of what was sent has left the pin.</summary>
    void WaitSent();
}

/// <summary>
/// A serial port of the board with the chip's clock: <see cref="Uart.Open(int, int, int, int)"/> the port first; a part made with its number
/// makes one of these.
/// </summary>
/// <remarks>
/// A readonly struct of 1 byte. Plain C# over <see cref="Uart.ReadByte"/>, <see cref="Uart.WriteByte"/>,
/// <see cref="Stopwatch.GetTimestamp"/> (microseconds on every chip) and <see cref="Timing.DelayMicroseconds"/>; on .NET
/// itself those reach ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct SerialLine : ISerialLine
{
    private readonly byte _port;

    /// <summary>UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has set up.</summary>
    public SerialLine(int port) => _port = (byte)port;

    /// <summary>The next byte the port received, or -1 when none has come (<see cref="Uart.ReadByte"/>).</summary>
    public int ReadByte() => Uart.ReadByte(_port);

    /// <summary>Sends <paramref name="value"/> (<see cref="Uart.WriteByte"/>): it returns once the UART has taken it, before it has left.</summary>
    public void WriteByte(byte value) => Uart.WriteByte(_port, value);

    /// <summary>The low 32 bits of the chip's clock, in microseconds.</summary>
    public int Microseconds() => (int)Stopwatch.GetTimestamp();

    /// <summary>Waits at least <paramref name="microseconds"/> (<see cref="Timing.DelayMicroseconds"/>).</summary>
    public void Wait(int microseconds) => Timing.DelayMicroseconds(microseconds);

    /// <summary>Waits until the last stop bit has left the pin (<see cref="Uart.WaitSent"/>).</summary>
    public void WaitSent() => Uart.WaitSent(_port);
}
