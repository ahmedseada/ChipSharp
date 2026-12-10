using System.ComponentModel;
using System.Diagnostics;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace ChipSharp.Flasher.Shared;

/// <summary>
/// A question for a device on a serial port (<see cref="SerialQuery.Ask"/>): the bytes to send at <paramref name="Baud"/>
/// baud, 8N1, how long to wait for the answer, and when it is whole.
/// </summary>
/// <param name="Bytes">What to send.</param>
/// <param name="Baud">The speed; never 1200, which resets a board with a USB console into its boot loader (<see cref="SerialTouch"/>).</param>
/// <param name="Timeout">How long to wait for the answer once the question is sent.</param>
/// <param name="IsWhole">Given the bytes that came so far: true when no more are needed (the answer is whole, or cannot be one).</param>
/// <param name="LinesOn">
/// DTR and RTS, set once as the port opens and never toggled. Off (the default) for a USB-to-UART bridge and an ESP32's
/// own USB Serial/JTAG: an ESP32 board's auto-reset circuit resets the chip while RTS is on and DTR off, and a Nano's
/// resets it as DTR comes on. On for a USB CDC console that sends only while the PC has the port open (DTR or RTS on:
/// ChipSharp's own on the RP2040, the RP2350 and the ATmega32U4, pico-sdk's), which has no reset circuit. On Linux and
/// macOS the system raises both as any program opens a port; they are left on there (clearing them one at a time would
/// pass through RTS on and DTR off).
/// </param>
public sealed record SerialQuestion(byte[] Bytes, int Baud, TimeSpan Timeout, Func<IReadOnlyList<byte>, bool> IsWhole,
    bool LinesOn = false);

/// <summary>
/// What a port answered a <see cref="SerialQuestion"/>: the bytes that came before the answer was whole or the time was up
/// (none when nothing came); or, when the port could not be opened or asked, why (<paramref name="Failed"/>: another
/// program has it, it is gone).
/// </summary>
public sealed record SerialReply(IReadOnlyList<byte> Bytes, string? Failed = null);

/// <summary>
/// Asks a device on a serial port a question and reads its answer: the port opened with DTR and RTS as the question says
/// (set in the port's first settings, never toggled), what it sent before thrown away, the question sent, the answer read
/// until it is whole or the time is up, and the port closed. For a flasher that finds its programmer by asking it (the
/// Easy PDK programmer's version request).
/// </summary>
public static class SerialQuery
{
    /// <summary>How long the bytes the device sent before the question (old console output) are read and thrown away.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Asks <paramref name="port"/> <paramref name="question"/>. On Windows the port is opened by its own calls
    /// (CreateFile, then one SetCommState with the speed, 8N1, no flow control and DTR and RTS both off or both on): .NET's
    /// SerialPort sets DTR off first and RTS a call later, keeping in between the RTS the driver had (on, for a port fresh
    /// from its driver), which is an ESP32 board's reset. Elsewhere it is .NET's SerialPort with DTR and RTS on, as the
    /// system raised them.
    /// </summary>
    public static SerialReply Ask(string port, SerialQuestion question)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        ArgumentNullException.ThrowIfNull(question);
        if (question.Baud == 1200)
        {
            throw new ArgumentException("1200 baud resets a board with a USB console into its boot loader.", nameof(question));
        }

        try
        {
            return OperatingSystem.IsWindows() ? AskWindows(port.Trim(), question) : AskUnix(port.Trim(), question);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidOperationException or Win32Exception)
        {
            return new SerialReply([], e is UnauthorizedAccessException ? Busy : e.Message);
        }
    }

    private const string Busy = "busy: another program has it open, such as a serial monitor or chipsharp run";

    private static long Milliseconds(TimeSpan time) => Math.Clamp((long)Math.Ceiling(time.TotalMilliseconds), 1, 60_000);

    [SupportedOSPlatform("windows")]
    private static SerialReply AskWindows(string port, SerialQuestion question)
    {
        using var handle = CreateFileW(@"\\.\" + port, GenericRead | GenericWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            return new SerialReply([], error switch
            {
                ErrorAccessDenied => Busy,
                ErrorFileNotFound => "not there: unplugged?",
                _ => new Win32Exception(error).Message,
            });
        }

        var dcb = new Dcb { Length = (uint)Marshal.SizeOf<Dcb>() };
        Check(GetCommState(handle, ref dcb));
        dcb.BaudRate = (uint)question.Baud;
        dcb.ByteSize = 8;
        dcb.Parity = 0;   // NOPARITY
        dcb.StopBits = 0; // ONESTOPBIT
        dcb.XonChar = 0x11; // unused, but SetCommState refuses a DCB whose XON and XOFF are the same char
        dcb.XoffChar = 0x13;

        // fBinary, and nothing else but DTR's and RTS's control: no parity check, no CTS or DSR flow, no XON/XOFF, no
        // abort on an error; DTR and RTS both "enable" (on) or both "disable" (off), in the one SetCommState
        var lines = question.LinesOn ? 1u : 0u;
        dcb.Flags = FlagBinary | lines << DtrControlShift | lines << RtsControlShift;
        Check(SetCommState(handle, ref dcb));

        var timeouts = new CommTimeouts
        {
            ReadIntervalTimeout = uint.MaxValue,
            ReadTotalTimeoutMultiplier = uint.MaxValue,
            WriteTotalTimeoutConstant = (uint)Milliseconds(question.Timeout),
        };

        // a read that returns what is there, else waits until a byte comes or the time is up (COMMTIMEOUTS' remarks)
        var buffer = new byte[256];
        int Read(long milliseconds)
        {
            timeouts.ReadTotalTimeoutConstant = (uint)Math.Clamp(milliseconds, 1, 60_000);
            Check(SetCommTimeouts(handle, ref timeouts));
            Check(ReadFile(handle, buffer, buffer.Length, out var read, IntPtr.Zero));
            return read;
        }

        timeouts.ReadTotalTimeoutConstant = (uint)Milliseconds(Settle);
        Check(SetCommTimeouts(handle, ref timeouts));
        Check(PurgeComm(handle, PurgeRxClear | PurgeTxClear));
        var settle = Stopwatch.StartNew();
        while (settle.Elapsed < Settle && Read(Milliseconds(Settle - settle.Elapsed)) > 0)
        {
        }

        Check(WriteFile(handle, question.Bytes, question.Bytes.Length, out var written, IntPtr.Zero));
        if (written != question.Bytes.Length)
        {
            return new SerialReply([]);
        }

        var received = new List<byte>();
        var clock = Stopwatch.StartNew();
        while (!question.IsWhole(received) && clock.Elapsed < question.Timeout)
        {
            received.AddRange(buffer.AsSpan(0, Read(Milliseconds(question.Timeout - clock.Elapsed))));
        }

        return new SerialReply(received);
    }

    private static SerialReply AskUnix(string port, SerialQuestion question)
    {
        using var serial = new SerialPort(port, question.Baud, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = true,
            RtsEnable = true,
            WriteTimeout = (int)Milliseconds(question.Timeout),
        };
        serial.Open();
        var buffer = new byte[256];
        int Read(long milliseconds)
        {
            serial.ReadTimeout = (int)milliseconds;
            try
            {
                return serial.BaseStream.Read(buffer, 0, buffer.Length);
            }
            catch (TimeoutException)
            {
                return 0;
            }
        }

        var settle = Stopwatch.StartNew();
        while (settle.Elapsed < Settle && Read(Milliseconds(Settle - settle.Elapsed)) > 0)
        {
        }

        serial.BaseStream.Write(question.Bytes);
        serial.BaseStream.Flush();
        var received = new List<byte>();
        var clock = Stopwatch.StartNew();
        while (!question.IsWhole(received) && clock.Elapsed < question.Timeout)
        {
            received.AddRange(buffer.AsSpan(0, Read(Milliseconds(question.Timeout - clock.Elapsed))));
        }

        return new SerialReply(received);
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
