using System.ComponentModel;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace ChipSharp.Flasher.Shared;

/// <summary>
/// A serial port held open for a conversation with a device: bytes written, bytes read with a time limit, the port
/// closed at the end (<see cref="Dispose"/>). For a flasher that talks to its programmer itself, frame after frame
/// (ChipSharp's client of the Easy PDK programmer's protocol), where <see cref="SerialQuery"/> asks one question. The port
/// opens as <see cref="SerialQuery.Ask"/> opens it: on Windows by its own calls (CreateFile, then one SetCommState with
/// the speed, 8N1, no flow control and DTR and RTS both off or both on, so that an ESP32 board's auto-reset circuit never
/// sees RTS on with DTR off), elsewhere with .NET's SerialPort, DTR and RTS on as the system raised them; then what the
/// device sent before is thrown away.
/// </summary>
public sealed class SerialConnection : IDisposable
{
    private readonly SafeFileHandle? _handle;
    private readonly SerialPort? _port;
    private readonly byte[] _buffer = new byte[512];
    private CommTimeouts _timeouts;

    private SerialConnection(string name, SafeFileHandle? handle, SerialPort? port)
    {
        Name = name;
        _handle = handle;
        _port = port;
    }

    /// <summary>The port's name, e.g. COM6.</summary>
    public string Name { get; }

    /// <summary>
    /// Opens <paramref name="port"/> at <paramref name="baud"/> baud, 8N1, with DTR and RTS on when
    /// <paramref name="linesOn"/> (a USB CDC console that sends only while the PC has the port open, the Pico's), else off
    /// (a USB-to-UART bridge, an ESP32 board's). An error that says why when the port cannot be opened (another program
    /// has it, it is gone).
    /// </summary>
    /// <exception cref="IOException">The port could not be opened.</exception>
    public static SerialConnection Open(string port, int baud, bool linesOn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        if (baud == 1200)
        {
            throw new ArgumentException("1200 baud resets a board with a USB console into its boot loader.", nameof(baud));
        }

        var name = port.Trim();
        try
        {
            var connection = OperatingSystem.IsWindows() ? OpenWindows(name, baud, linesOn) : OpenUnix(name, baud);
            connection.Drain(SerialQuery.Settle);
            return connection;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or Win32Exception or InvalidOperationException
                                      or ArgumentException)
        {
            throw new IOException(e is UnauthorizedAccessException ? Busy(name) : $"{name}: {e.Message}", e);
        }
    }

    /// <summary>Sends <paramref name="bytes"/>, all of them.</summary>
    /// <exception cref="IOException">The port took fewer (it is gone).</exception>
    public void Write(ReadOnlySpan<byte> bytes)
    {
        if (_port is not null)
        {
            _port.BaseStream.Write(bytes);
            _port.BaseStream.Flush();
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            var copy = bytes.ToArray();
            if (!WriteFile(_handle!, copy, copy.Length, out var written, IntPtr.Zero) || written != copy.Length)
            {
                throw new IOException($"{Name} took {written} of {copy.Length} bytes: it is gone, or busy.");
            }
        }
    }

    /// <summary>
    /// Reads what has come into <paramref name="buffer"/>, else waits up to <paramref name="timeout"/> for a byte: the
    /// count read, 0 when nothing came in time.
    /// </summary>
    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var milliseconds = (int)Math.Clamp(Math.Ceiling(timeout.TotalMilliseconds), 1, 60_000);
        var wanted = Math.Min(buffer.Length, _buffer.Length);
        int read;
        if (_port is not null)
        {
            _port.ReadTimeout = milliseconds;
            try
            {
                read = _port.BaseStream.Read(_buffer, 0, wanted);
            }
            catch (TimeoutException)
            {
                read = 0;
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            // a read that returns what is there, else waits until a byte comes or the time is up (COMMTIMEOUTS' remarks)
            _timeouts.ReadTotalTimeoutConstant = (uint)milliseconds;
            Check(SetCommTimeouts(_handle!, ref _timeouts));
            Check(ReadFile(_handle!, _buffer, wanted, out read, IntPtr.Zero));
        }
        else
        {
            read = 0;
        }

        _buffer.AsSpan(0, read).CopyTo(buffer);
        return read;
    }

    /// <summary>Closes the port.</summary>
    public void Dispose()
    {
        _handle?.Dispose();
        _port?.Dispose();
    }

    private static string Busy(string port) => $"{port} is busy: another program has it open, such as a serial monitor or chipsharp run";

    // what the device sent before the conversation (old console output), read for a while and thrown away
    private void Drain(TimeSpan time)
    {
        if (_handle is not null && OperatingSystem.IsWindows())
        {
            Check(PurgeComm(_handle, PurgeRxClear | PurgeTxClear));
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Span<byte> scratch = stackalloc byte[256];
        while (clock.Elapsed < time && Read(scratch, time - clock.Elapsed) > 0)
        {
        }
    }

    [SupportedOSPlatform("windows")]
    private static SerialConnection OpenWindows(string port, int baud, bool linesOn)
    {
        var handle = CreateFileW(@"\\.\" + port, GenericRead | GenericWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new IOException(error switch
            {
                ErrorAccessDenied => Busy(port),
                ErrorFileNotFound => $"{port} is not there: unplugged?",
                _ => $"{port}: {new Win32Exception(error).Message}",
            });
        }

        try
        {
            var dcb = new Dcb { Length = (uint)Marshal.SizeOf<Dcb>() };
            Check(GetCommState(handle, ref dcb));
            dcb.BaudRate = (uint)baud;
            dcb.ByteSize = 8;
            dcb.Parity = 0;     // NOPARITY
            dcb.StopBits = 0;   // ONESTOPBIT
            dcb.XonChar = 0x11; // unused, but SetCommState refuses a DCB whose XON and XOFF are the same char
            dcb.XoffChar = 0x13;

            // fBinary, and nothing else but DTR's and RTS's control: no parity check, no CTS or DSR flow, no XON/XOFF, no
            // abort on an error; DTR and RTS both "enable" (on) or both "disable" (off), in the one SetCommState
            var lines = linesOn ? 1u : 0u;
            dcb.Flags = FlagBinary | lines << DtrControlShift | lines << RtsControlShift;
            Check(SetCommState(handle, ref dcb));

            var connection = new SerialConnection(port, handle, null)
            {
                _timeouts = new CommTimeouts
                {
                    ReadIntervalTimeout = uint.MaxValue,
                    ReadTotalTimeoutMultiplier = uint.MaxValue,
                    WriteTotalTimeoutConstant = 5000,
                },
            };
            return connection;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SerialConnection OpenUnix(string port, int baud)
    {
        var serial = new SerialPort(port, baud, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = true,
            RtsEnable = true,
            WriteTimeout = 5000,
        };
        try
        {
            serial.Open();
            return new SerialConnection(port, null, serial);
        }
        catch
        {
            serial.Dispose();
            throw;
        }
    }

    private static void Check(bool done)
    {
        if (!done)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, OpenExisting = 3;
    private const int ErrorFileNotFound = 2, ErrorAccessDenied = 5;
    private const uint PurgeTxClear = 0x0004, PurgeRxClear = 0x0008;

    /// <summary>DCB's bit fields: fBinary (bit 0), fDtrControl (bits 4-5), fRtsControl (bits 12-13).</summary>
    private const uint FlagBinary = 1;
    private const int DtrControlShift = 4, RtsControlShift = 12;

    /// <summary>Windows' DCB (winbase.h): the port's settings.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Dcb
    {
        public uint Length;
        public uint BaudRate;
        public uint Flags;
        public ushort Reserved;
        public ushort XonLimit;
        public ushort XoffLimit;
        public byte ByteSize;
        public byte Parity;
        public byte StopBits;
        public byte XonChar;
        public byte XoffChar;
        public byte ErrorChar;
        public byte EofChar;
        public byte EventChar;
        public ushort Reserved1;
    }

    /// <summary>Windows' COMMTIMEOUTS, in milliseconds.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CommTimeouts
    {
        public uint ReadIntervalTimeout;
        public uint ReadTotalTimeoutMultiplier;
        public uint ReadTotalTimeoutConstant;
        public uint WriteTotalTimeoutMultiplier;
        public uint WriteTotalTimeoutConstant;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, IntPtr security, uint creation,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool GetCommState(SafeFileHandle file, ref Dcb dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool SetCommState(SafeFileHandle file, ref Dcb dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool SetCommTimeouts(SafeFileHandle file, ref CommTimeouts timeouts);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool PurgeComm(SafeFileHandle file, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool ReadFile(SafeFileHandle file, [Out] byte[] buffer, int count, out int read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool WriteFile(SafeFileHandle file, byte[] buffer, int count, out int written, IntPtr overlapped);
}
