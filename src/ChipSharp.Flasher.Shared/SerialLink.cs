using System.IO.Ports;
using System.Net.Sockets;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.Shared;

/// <summary>
/// Where a flasher talks to a chip's bootloader itself (ChipSharp's own clients of the ESP ROM loader, of Optiboot's
/// STK500 and of Caterina's AVR109): a serial port (a board's USB-UART bridge, or the chip's own USB port), whose DTR and
/// RTS lines reset the chip (into an ESP's download mode, into an Uno's bootloader), or a TCP connection to a serial port
/// that is somewhere else (<c>socket://host:port</c>, pyserial's and esptool's spelling: Espressif's QEMU's
/// <c>-serial tcp::5555,server</c>, a simulated board), which has no such lines.
/// </summary>
public interface ISerialLink : IDisposable
{
    /// <summary>The port, as the messages name it: "COM5", "/dev/ttyUSB0", "socket://127.0.0.1:5555".</summary>
    string Name { get; }

    /// <summary>True when the link has DTR and RTS lines (a serial port), which reset the chip.</summary>
    bool HasResetLines { get; }

    /// <summary>Writes all of <paramref name="data"/>.</summary>
    void Write(ReadOnlySpan<byte> data);

    /// <summary>Reads what has come, up to the buffer's size, waiting at most <paramref name="timeout"/>; 0 when nothing came.</summary>
    int Read(Span<byte> buffer, TimeSpan timeout);

    /// <summary>Sets DTR, then RTS (each when given): Windows' usbser driver sends a DTR change with the next RTS change.</summary>
    void SetLines(bool? dtr, bool? rts);

    /// <summary>The serial port's speed, in bits a second; nothing for a TCP connection.</summary>
    void SetBaudRate(int baud);

    /// <summary>Drops what has come and was not read.</summary>
    void DiscardInput();
}

/// <summary>Opens the link <c>chipsharp flash --port</c> names.</summary>
public static class SerialLink
{
    /// <summary>The prefix of a TCP connection's name: <c>socket://127.0.0.1:5555</c>.</summary>
    public const string SocketPrefix = "socket://";

    /// <summary>The serial port <paramref name="port"/> at <paramref name="baud"/>, or the TCP connection it names.</summary>
    public static ISerialLink Open(string port, int baud)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        return port.StartsWith(SocketPrefix, StringComparison.OrdinalIgnoreCase)
            ? SocketLink.Connect(port)
            : PortLink.Open(port, baud);
    }
}

/// <summary>A serial port (System.IO.Ports), its DTR and RTS lines off when it opens.</summary>
internal sealed class PortLink : ISerialLink
{
    private readonly SerialPort _port;

    private PortLink(SerialPort port)
    {
        _port = port;
    }

    public string Name => _port.PortName;

    public bool HasResetLines => true;

    public static PortLink Open(string name, int baud)
    {
        var port = new SerialPort(name, baud, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = false,
            RtsEnable = false,
            ReadBufferSize = 1 << 16,
            WriteTimeout = 5000,
        };
        try
        {
            port.Open();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            port.Dispose();
            throw new ChipSharpException($"{name} could not be opened: {e.Message} Check that it is the board's port and that " +
                "nothing else has it open, such as a serial monitor.", e);
        }

        return new PortLink(port);
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        var bytes = data.ToArray();
        try
        {
            _port.Write(bytes, 0, bytes.Length);
        }
        catch (TimeoutException e)
        {
            throw new IOException($"{Name}: a write did not finish in {_port.WriteTimeout} ms.", e);
        }
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        _port.ReadTimeout = Math.Max(1, (int)timeout.TotalMilliseconds);
        var bytes = new byte[buffer.Length];
        try
        {
            var read = _port.Read(bytes, 0, bytes.Length);
            bytes.AsSpan(0, read).CopyTo(buffer);
            return read;
        }
        catch (TimeoutException)
        {
            return 0;
        }
    }

    public void SetLines(bool? dtr, bool? rts)
    {
        if (dtr is { } d)
        {
            _port.DtrEnable = d;
        }

        if (rts is { } r)
        {
            _port.RtsEnable = r;
        }
    }

    public void SetBaudRate(int baud) => _port.BaudRate = baud;

    public void DiscardInput() => _port.DiscardInBuffer();

    public void Dispose() => _port.Dispose();
}

/// <summary>A TCP connection to a serial port elsewhere (<c>socket://host:port</c>): no reset lines, no speed.</summary>
internal sealed class SocketLink : ISerialLink
{
    private readonly Socket _socket;

    private SocketLink(string name, Socket socket)
    {
        Name = name;
        _socket = socket;
    }

    public string Name { get; }

    public bool HasResetLines => false;

    public static SocketLink Connect(string name)
    {
        var address = name[SerialLink.SocketPrefix.Length..].TrimEnd('/');
        var colon = address.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(address[(colon + 1)..], out var port) || port is <= 0 or > 65535)
        {
            throw new ChipSharpException($"'{name}' is not a TCP serial port: write it socket://host:port, e.g. socket://127.0.0.1:5555.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            socket.Connect(address[..colon], port);
        }
        catch (SocketException e)
        {
            socket.Dispose();
            throw new ChipSharpException($"{name} could not be connected to: {e.Message}", e);
        }

        return new SocketLink(name, socket);
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            var sent = _socket.Send(data);
            data = data[sent..];
        }
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        if (!_socket.Poll((int)Math.Min(int.MaxValue, Math.Max(1, timeout.TotalMicroseconds)), SelectMode.SelectRead))
        {
            return 0;
        }

        var read = _socket.Receive(buffer);
        return read > 0 ? read : throw new IOException($"{Name}: the connection was closed.");
    }

    public void SetLines(bool? dtr, bool? rts)
    {
    }

    public void SetBaudRate(int baud)
    {
    }

    public void DiscardInput()
    {
        var scratch = new byte[4096];
        while (_socket.Available > 0)
        {
            _socket.Receive(scratch);
        }
    }

    public void Dispose() => _socket.Dispose();
}
