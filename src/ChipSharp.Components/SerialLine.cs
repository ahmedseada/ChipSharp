using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A serial port as a protocol with times of its own reaches it: <see cref="ISerialPort"/>'s two members, a clock, a
/// wait, and the driver-enable pin of an RS485 transceiver, if there is one. <see cref="SerialLine"/> is the real one; a
/// part's core (<see cref="Rs485Core{TLine}"/>, <see cref="ModbusMasterCore{TLine}"/>, <see cref="Tmc2209Core{TLine}"/>,
/// <see cref="DfPlayerCore{TLine}"/>) takes it as a type argument (<c>where TLine : struct, ISerialLine</c>), so ChipSharp
/// calls the struct's methods directly, with no heap, and a test on .NET gives the same core a fake device and a clock
/// of its own.
/// </summary>
public interface ISerialLine : ISerialPort
{
    /// <summary>
    /// The time now in microseconds, from any start: it wraps round, so only the difference of two is a time (up to half
    /// an hour).
    /// </summary>
    int Microseconds();

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);

    /// <summary>
    /// Turns the transceiver to sending (true: its driver on, the receiver off) or to receiving (false); nothing when
    /// the line has no driver-enable pin.
    /// </summary>
    void Drive(bool on);
}

/// <summary>
/// A serial port of the board with the chip's clock, and maybe an RS485 transceiver's driver-enable pin:
/// <see cref="Uart.Open"/> the port first, then a part made with its number (<c>new ModbusMaster(port: 1, ...)</c>)
/// makes one of these.
/// </summary>
/// <remarks>
/// A readonly struct of 2 bytes: the port, and the pin + 1, so that one made with no pin has none. Plain C# over
/// <see cref="Uart.ReadByte"/>, <see cref="Uart.WriteByte"/>, <see cref="Pin.Write"/>,
/// <see cref="Stopwatch.GetTimestamp"/> (microseconds on every chip) and <see cref="Timing.DelayMicroseconds"/>; on .NET
/// itself those reach ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct SerialLine : ISerialLine
{
    private readonly byte _port;
    private readonly byte _drive;              // the driver-enable pin + 1; 0: none

    /// <summary>
    /// UART <paramref name="port"/>, which <see cref="Uart.Open"/> has set up, with the transceiver's driver-enable pin on
    /// <paramref name="driverEnable"/> (made an output, low: receiving; -1 when there is none).
    /// </summary>
    public SerialLine(int port, int driverEnable = -1)
    {
        _port = (byte)port;
        _drive = (uint)driverEnable < 255 ? (byte)(driverEnable + 1) : (byte)0;
        if (_drive != 0)
        {
            Pin.Output(driverEnable);
            Pin.Write(driverEnable, false);
        }
    }

    /// <summary>The next byte the port received, or -1 when none has come (<see cref="Uart.ReadByte"/>).</summary>
    public int ReadByte() => Uart.ReadByte(_port);

    /// <summary>Sends <paramref name="value"/> (<see cref="Uart.WriteByte"/>): it returns once the UART has taken it, before it has left.</summary>
    public void WriteByte(byte value) => Uart.WriteByte(_port, value);

    /// <summary>The low 32 bits of the chip's clock, in microseconds.</summary>
    public int Microseconds() => (int)Stopwatch.GetTimestamp();

    /// <summary>Waits at least <paramref name="microseconds"/> (<see cref="Timing.DelayMicroseconds"/>).</summary>
    public void Wait(int microseconds) => Timing.DelayMicroseconds(microseconds);

    /// <summary>Sets the driver-enable pin high (sending) or low (receiving); nothing when there is none.</summary>
    public void Drive(bool on)
    {
        if (_drive != 0)
        {
            Pin.Write(_drive - 1, on);
        }
    }
}
