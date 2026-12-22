namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Uart"/>: the spans byte by byte, through the runtime's functions
/// (on the RP2040, rp2040_uart.c), which check the port and its pins.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Uart))]
internal static class Uart
{
    public static void Open(int port, int tx, int rx, int baud) => ChipRuntime.UartOpen(port, tx, rx, baud);

    // the port opened as at 8N1, then its frame format: the runtime checks it (and the chip's formats)
    public static void Open(int port, int tx, int rx, int baud, UartParity parity, int dataBits, UartStopBits stopBits)
    {
        ChipRuntime.UartOpen(port, tx, rx, baud);
        ChipRuntime.UartFormat(port, (int)parity, dataBits, (int)stopBits);
    }

    public static void Write(int port, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            ChipRuntime.UartWriteByte(port, bytes[i]);
        }
    }

    public static void WriteByte(int port, byte value) => ChipRuntime.UartWriteByte(port, value);

    public static int Read(int port, Span<byte> buffer)
    {
        var count = 0;
        while (count < buffer.Length)
        {
            var value = ChipRuntime.UartReadByte(port);
            if (value < 0)
            {
                break;
            }

            buffer[count++] = (byte)value;
        }

        return count;
    }

    public static int ReadByte(int port) => ChipRuntime.UartReadByte(port);

    public static int Available(int port) => ChipRuntime.UartAvailable(port);

    public static void Watch(int port) => ChipRuntime.UartWatch(port);

    public static void Unwatch(int port) => ChipRuntime.UartUnwatch(port);

    public static void Close(int port) => ChipRuntime.UartClose(port);

    public static int DetectBaud(int port, int timeoutMicroseconds) => ChipRuntime.UartDetectBaud(port, timeoutMicroseconds);

    public static void WaitSent(int port) => ChipRuntime.UartWaitSent(port);

    public static bool Sending(int port) => ChipRuntime.UartSending(port);

    public static void SendBreak(int port, int breakMicroseconds, int markMicroseconds) =>
        ChipRuntime.UartSendBreak(port, breakMicroseconds, markMicroseconds);

    public static bool BreakReceived(int port) => ChipRuntime.UartBreakReceived(port);

    public static void DriverEnable(int port, int pin) => ChipRuntime.UartDriverEnable(port, pin);
}

/// <summary><see cref="ChipSharp.Hardware.UartParity"/>, with its values, which the runtime takes as they are.</summary>
[Substitute(typeof(ChipSharp.Hardware.UartParity))]
internal enum UartParity
{
    None = 0,
    Odd = 1,
    Even = 2,
}

/// <summary><see cref="ChipSharp.Hardware.UartStopBits"/>, with its values, which the runtime takes as they are.</summary>
[Substitute(typeof(ChipSharp.Hardware.UartStopBits))]
internal enum UartStopBits
{
    One = 1,
    Two = 2,
}
