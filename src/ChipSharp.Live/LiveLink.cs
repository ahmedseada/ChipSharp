using System.IO.Ports;
using ChipSharp.Abstractions;

namespace ChipSharp.Live;

/// <summary>The link to the board: what the host writes to the chip's console input, and reads from its output.</summary>
public interface ILiveLink : IDisposable
{
    /// <summary>"COM5": where the board is, for messages.</summary>
    string Name { get; }

    /// <summary>Sends the bytes, all of them.</summary>
    void Write(ReadOnlySpan<byte> bytes);

    /// <summary>The bytes the chip sent, at most the buffer's, waiting at most <paramref name="timeout"/>: 0 when none came.</summary>
    int Read(Span<byte> buffer, TimeSpan timeout);
}

/// <summary>
/// A serial port as the link (System.IO.Ports): 8N1 at the console's speed, 115200 baud (the ESP32-C5's USB Serial/JTAG
/// takes any), with DTR and RTS left off, so that opening it neither resets an Uno (its auto-reset) nor puts an ESP32
/// into its download mode.
/// </summary>
public sealed class SerialLiveLink : ILiveLink
{
    /// <summary>The console's speed on every board ChipSharp has.</summary>
    public const int ConsoleBaud = 115200;

    private readonly SerialPort _port;

    private SerialLiveLink(SerialPort port)
    {
        _port = port;
    }

    public string Name => _port.PortName;

    /// <summary>Opens <paramref name="port"/>; a port that cannot be opened is a <see cref="ChipSharpException"/> that says why.</summary>
    public static SerialLiveLink Open(string port, int baud = ConsoleBaud)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        var serial = new SerialPort(port, baud, Parity.None, 8, StopBits.One)
        {
            DtrEnable = false,
            RtsEnable = false,
            Handshake = Handshake.None,
            ReadTimeout = 50,
            WriteTimeout = 5000,
        };
        try
        {
            serial.Open();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException)
        {
            serial.Dispose();
            throw new ChipSharpException(e is UnauthorizedAccessException
                ? $"Cannot open {port}: something else has it open (a serial monitor, the Arduino IDE, another chipsharp). " +
                  "Close it and run again."
                : $"Cannot open {port}: {e.Message}", e);
        }

        return new SerialLiveLink(serial);
    }

    public void Write(ReadOnlySpan<byte> bytes)
    {
        try
        {
            _port.BaseStream.Write(bytes);
            _port.BaseStream.Flush();
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
        {
            throw new ChipSharpException($"Cannot write to {Name}: {e.Message} (was the board unplugged?)", e);
        }
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        try
        {
            _port.ReadTimeout = Math.Max(1, (int)timeout.TotalMilliseconds);
            var bytes = new byte[buffer.Length];
            var count = _port.Read(bytes, 0, bytes.Length);
            bytes.AsSpan(0, count).CopyTo(buffer);
            return count;
        }
        catch (TimeoutException)
        {
            return 0;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            throw new ChipSharpException($"Cannot read from {Name}: {e.Message} (was the board unplugged?)", e);
        }
    }

    public void Dispose() => _port.Dispose();
}
