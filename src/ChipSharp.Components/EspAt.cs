using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Wi-Fi modem on a serial port: an ESP-01 module, or any ESP8266 or ESP32 with Espressif's AT firmware (ESP-AT), as
/// <see cref="Wifi"/> with the same four members, so that a program moves between a chip's own radio and a modem by a
/// using alias: <c>using Wifi = ChipSharp.Components.EspAt;</c>, the module's serial setup, and the rest as it is.
/// Connect and address only, as <see cref="Wifi"/>: nothing sends or receives data over it yet.
/// <code>
/// using Wifi = ChipSharp.Components.EspAt;
///
/// Uart.Open(1, tx: 4, rx: 5, baud: 115200);       // the module's RX on GPIO 4, its TX on GPIO 5
/// EspAt.Open(1);                                  // finds the modem: AT, ATE0, AT+CWMODE=1
/// if (Wifi.Connect("MyNetwork", "password"))      // AT+CWJAP, then AT+CIFSR
///     Console.WriteLine(Wifi.Address);            // 192.168.1.42
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The commands as Espressif's ESP-AT user guide has them (Basic AT Commands, Wi-Fi AT Commands), 115200 baud 8N1 by
/// default (Hardware connection), each a line ending in CR LF. <see cref="Open"/> sends <c>AT</c> every 200 ms until
/// the modem answers <c>OK</c> (it may still be starting: it says <c>ready</c> when it has), then <c>ATE0</c> (no echo),
/// <c>AT+CWMODE=1</c> (station) and <c>AT+CWQAP</c>: it leaves any network the modem joined on its own (ESP-AT keeps
/// the last one in its flash and joins it at power-up), so that the program starts on none, as <see cref="Wifi"/>
/// does. It does not reset the module. <see cref="Connect"/> sends <c>AT+CWJAP="&lt;network&gt;","&lt;password&gt;"</c>,
/// the name and password in UTF-8 with a backslash before each <c>"</c>, <c>,</c> and <c>\</c> (the user guide's note
/// on AT+CWJAP), waits for its <c>OK</c> (<c>WIFI CONNECTED</c> and <c>WIFI GOT IP</c> come before it) or its
/// <c>FAIL</c> (after <c>+CWJAP:&lt;n&gt;</c>, kept in <see cref="Reason"/>), then <c>AT+CIFSR</c> every 250 ms until
/// its <c>+CIFSR:STAIP</c> line has an address other than 0.0.0.0. <see cref="Disconnect"/> sends <c>AT+CWQAP</c>. The
/// old ESP8266 AT firmware 1.x of many ESP-01s takes the same commands and answers the same.
/// </para>
/// <para>
/// Each command waits for its own <c>OK</c>, <c>ERROR</c> or <c>FAIL</c>, reading what came before it first (the lines
/// the modem sends on its own: a <c>WIFI DISCONNECT</c> ends <see cref="IsConnected"/>). A modem still on the command
/// before answers <c>busy p...</c> and drops the new one, which is sent again when the one before has ended (or after a
/// second). The modem answers no command until a join has ended (ESP-AT's own limit: about 15 s), so a
/// <see cref="Connect"/> whose time ran out first leaves it joining; it is not <see cref="IsConnected"/>, as
/// <see cref="Wifi"/> says, and the next <see cref="Connect"/> or <see cref="Disconnect"/> leaves the network first,
/// waiting for the join to end if it must. Waits are counted with <see cref="Stopwatch.GetTimestamp"/>, so
/// <see cref="Connect"/> takes at most its timeout; the modem's replies are parsed byte by byte as they come
/// (<see cref="EspAtParser"/>), with no line buffer.
/// </para>
/// <para>
/// Where <see cref="Wifi"/> stops the program (a name of more than 32 bytes of UTF-8, a password of more than 64, null,
/// a timeout of 0 or less), <see cref="Connect"/> says false at once and sends nothing: a throw needs a heap, which the
/// small chips the modem is for have none of. So it does for a name or password with a control character (below U+0020):
/// a CR LF would end the command, and what follows would be the modem's next one. Otherwise the members are <see cref="Wifi"/>'s, signature for signature:
/// <see cref="Address"/> an <see cref="IpAddress"/>, <see cref="IpAddress.None"/> while not connected.
/// </para>
/// <para>
/// The module: 3.3 V, with peaks of about 300 mA while it sends, so a 3.3 V regulator of its own rather than a board's
/// 3V3 pin at its limit; CH_PD (EN) high; its TX to the board's RX and its RX to the board's TX. On the Raspberry Pi
/// Pico, UART1 (UART0 is the console's); on the CH32V003 and the Uno the one serial port, which the console then shares
/// (the modem ignores what is not a command). The ESP32-S3 boards have Wi-Fi of their own (<see cref="Wifi"/>, whose
/// program is built with ESP-IDF); the other ESP32s' radios come later.
/// </para>
/// <para>
/// One modem at a time: the last <see cref="Open"/> chooses its port. Before an <see cref="Open"/> that succeeded,
/// nothing is sent: <see cref="Connect"/> says false, <see cref="IsConnected"/> false, <see cref="Address"/> 0.0.0.0.
/// The state is a static field of about 40 bytes; no heap, nothing allocates, nothing stops the program. Every member
/// reads the port (and <see cref="Open"/>, <see cref="Connect"/> and <see cref="Disconnect"/> wait), so an interrupt
/// handler calls none of them.
/// </para>
/// <para>
/// How it is proven, so far: the logic is <see cref="EspAtCore{TPort}"/>, which runs on .NET too, and PC unit tests drive
/// it against a model of an ESP-AT modem in the test project (a fake <see cref="ISerialPort"/> that answers each command
/// line as the user guide has it): the commands of <see cref="Open"/>, an echo before <c>ATE0</c>, a modem that starts
/// late and one that never answers; a join and its address, a wrong password, the escapes and UTF-8 of a name, the
/// limits, an address that comes late, a join whose time ran out and the <c>busy p...</c> after it, a connection lost,
/// a <see cref="Connect"/> while connected, <see cref="Disconnect"/>; the parser with every line it knows, split and
/// mixed. That the members are <see cref="Wifi"/>'s, by reflection; that a program with the alias passes the check for
/// the Uno and the CH32V003 with no heap, where the same program with <see cref="Wifi"/> is refused there. Builds for
/// each chip, their sizes, and runs with a module on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="UartPort"/> (<see cref="Uart.ReadByte"/>, <see cref="Uart.WriteByte"/>) and
/// <see cref="Stopwatch"/>: ChipSharp compiles what a program calls of it with the program, and nothing of it into one
/// that does not. On .NET itself <see cref="Open"/> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; before it, the members do nothing.
/// </para>
/// </remarks>
public static class EspAt
{
    private static EspAtCore<UartPort> _modem;

    /// <summary>
    /// The modem on UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has set up (at 115200 baud unless the
    /// modem was set otherwise): true when it answered within <paramref name="timeoutMilliseconds"/> (3 seconds unless
    /// the call says), echo off, a station on no network. False when it did not, and then nothing else sends.
    /// </summary>
    public static bool Open(int port, int timeoutMilliseconds = 3_000)
    {
        _modem = new EspAtCore<UartPort>(new UartPort(port));
        return _modem.Open(timeoutMilliseconds);
    }

    /// <summary>
    /// Joins the network named <paramref name="network"/> with <paramref name="password"/> (<c>""</c> for an open
    /// network) and waits until it has an address, at most <paramref name="timeoutMilliseconds"/> (30 seconds unless the
    /// call says), as <see cref="Wifi.Connect"/>: true once it has one, and <see cref="Address"/> is it; false when the
    /// time ran out first, the modem said the join failed (<see cref="Reason"/> says why), before <see cref="Open"/>,
    /// or at once for a name of more than 32 bytes of UTF-8, a password of more than 64, a control character in either,
    /// null, or a timeout of 0 or less.
    /// A Connect while connected leaves that network first.
    /// </summary>
    public static bool Connect(string network, string password, int timeoutMilliseconds = 30_000) =>
        _modem.Connect(network, password, timeoutMilliseconds);

    /// <summary>
    /// True from a <see cref="Connect"/> that returned true until <see cref="Disconnect"/>, or until the modem says
    /// <c>WIFI DISCONNECT</c> (the connection is lost); a connection lost is not taken back when the modem joins again on
    /// its own: call <see cref="Connect"/>. It reads what the modem sent.
    /// </summary>
    public static bool IsConnected => _modem.IsConnected;

    /// <summary>The address the network gave, e.g. 192.168.1.42, as <c>AT+CIFSR</c> said it; <see cref="IpAddress.None"/>, 0.0.0.0, while not <see cref="IsConnected"/>.</summary>
    public static IpAddress Address => _modem.Address;

    /// <summary>Leaves the network (<c>AT+CWQAP</c>): not <see cref="IsConnected"/> and no <see cref="Address"/> until the next <see cref="Connect"/>; nothing when not connected.</summary>
    public static void Disconnect() => _modem.Disconnect();

    /// <summary>Why the last <see cref="Connect"/> failed, as the modem said (<c>+CWJAP:&lt;n&gt;</c>): 1 a timeout, 2 a wrong password, 3 no such network, 4 another failure; 0 when it did not say.</summary>
    public static int Reason => _modem.Reason;
}

/// <summary>
/// The logic of <see cref="EspAt"/> over any <see cref="ISerialPort"/>: the commands, the waits for their replies and
/// what the modem says on its own. <see cref="EspAt"/> runs one over a <see cref="UartPort"/>; a test on .NET runs one
/// over a fake modem. Its members do what <see cref="EspAt"/>'s say. It is an <see cref="IWifi"/>, as
/// <see cref="WifiRadio"/> is, so that code written once over <c>TWifi : struct, IWifi</c> runs over the modem or the
/// chip's own radio.
/// </summary>
/// <remarks>
/// A struct of the port, an <see cref="EspAtParser"/> and a few fields; ChipSharp compiles it for each port type as a
/// template, with no heap and no boxing (<c>where TPort : struct</c>). It keeps state, so code over
/// <see cref="IWifi"/> takes it by <c>ref</c>: <c>Join(ref modem)</c>.
/// </remarks>
public struct EspAtCore<TPort> : IWifi where TPort : struct, ISerialPort
{
    // the commands it sends
    private const int At = 0;
    private const int EchoOff = 1;
    private const int Station = 2;
    private const int Quit = 3;
    private const int Join = 4;
    private const int Ask = 5;                  // AT+CIFSR: the address

    // the waits, in milliseconds
    private const int Retry = 200;              // between ATs while the modem starts
    private const int Again = 1_000;            // before a command dropped with busy is sent again, at most
    private const int Look = 250;               // between AT+CIFSRs while the address has not come
    private const int CommandLimit = 2_000;     // a command that is not a join
    private const int JoinLimit = 20_000;       // a join the modem is still on: its own limit is about 15 s

    private TPort _port;
    private EspAtParser _parser;
    private IpAddress _address;                 // as the last +CIFSR:STAIP said
    private int _reason;
    private bool _open;
    private bool _connected;                    // as the program sees it: IsConnected
    private bool _joined;                       // the modem said it joined a network, and has not left it
    private bool _joining;                      // a join ran out of time: the modem may still be on it

    /// <summary>The logic over <paramref name="port"/>: nothing is sent until <see cref="Open"/>.</summary>
    public EspAtCore(TPort port) => _port = port;

    /// <inheritdoc cref="EspAt.Open"/>
    public bool Open(int timeoutMilliseconds = 3_000)
    {
        _parser = default;
        _address = default;
        _reason = 0;
        _open = _connected = _joined = _joining = false;
        if (timeoutMilliseconds <= 0)
        {
            return false;
        }

        // AT every 200 ms until it answers OK: it may still be starting
        var deadline = Deadline(timeoutMilliseconds);
        while (true)
        {
            var until = Deadline(Retry);
            if (until - deadline > 0)
            {
                until = deadline;
            }

            if (Exchange(At, null, null, until) == EspAtReply.Ok)
            {
                break;
            }

            while (Stopwatch.GetTimestamp() - until < 0)
            {
                Drain();
            }

            if (Stopwatch.GetTimestamp() - deadline >= 0)
            {
                return false;
            }
        }

        if (Exchange(EchoOff, null, null, deadline) != EspAtReply.Ok || Exchange(Station, null, null, deadline) != EspAtReply.Ok
            || Exchange(Quit, null, null, deadline) != EspAtReply.Ok)
        {
            return false;
        }

        _joined = false;
        _open = true;
        return true;
    }

    /// <inheritdoc cref="EspAt.Connect"/>
    public bool Connect(string network, string password, int timeoutMilliseconds = 30_000)
    {
        _connected = false;
        _address = default;
        _reason = 0;
        if (!_open || network is null || password is null || timeoutMilliseconds <= 0 || Utf8Length(network) > 32
            || Utf8Length(password) > 64)
        {
            return false;
        }

        var deadline = Deadline(timeoutMilliseconds);
        Drain();                                   // a WIFI DISCONNECT, or the end of a join that ran out of time
        if (_joined || _joining)
        {
            // on a network (or maybe, after a join that ran out of time): leave it first
            if (Exchange(Quit, null, null, deadline) != EspAtReply.Ok)
            {
                return false;
            }

            _joined = _joining = false;
        }

        var reply = Exchange(Join, network, password, deadline);
        if (reply != EspAtReply.Ok)
        {
            _joining = reply == EspAtReply.None;   // the time ran out: the modem goes on with it
            return false;
        }

        _joined = true;

        // the address: AT+CIFSR until the network has given one
        while (true)
        {
            if (Exchange(Ask, null, null, deadline) == EspAtReply.None)
            {
                return false;
            }

            if (_address != IpAddress.None)
            {
                break;
            }

            var until = Deadline(Look);
            if (until - deadline >= 0)
            {
                return false;
            }

            while (Stopwatch.GetTimestamp() - until < 0)
            {
                Drain();
            }
        }

        _connected = true;
        return true;
    }

    /// <inheritdoc cref="EspAt.IsConnected"/>
    public bool IsConnected
    {
        get
        {
            if (_open)
            {
                Drain();
            }

            return _connected;
        }
    }

    /// <inheritdoc cref="EspAt.Address"/>
    public IpAddress Address
    {
        get
        {
            if (_open)
            {
                Drain();
            }

            return _connected ? _address : default;
        }
    }

    /// <inheritdoc cref="EspAt.Reason"/>
    public readonly int Reason => _reason;

    /// <inheritdoc cref="EspAt.Disconnect"/>
    public void Disconnect()
    {
        _connected = false;
        if (!_open)
        {
            return;
        }

        Drain();
        if (!_joined && !_joining)
        {
            return;                                // on no network: nothing to leave
        }

        // a join that ran out of time may hold the modem up to its own limit
        var deadline = Deadline(_joining ? JoinLimit : CommandLimit);
        if (Exchange(Quit, null, null, deadline) == EspAtReply.Ok)
        {
            _joined = _joining = false;
        }
    }

    /// <summary>
    /// Sends <paramref name="command"/> and waits for its OK, ERROR or FAIL until <paramref name="deadline"/> (a
    /// <see cref="Stopwatch"/> timestamp): that reply, or <see cref="EspAtReply.None"/> when the time ran out. A command
    /// the modem dropped as busy is sent again once the one before has ended, or after <see cref="Again"/>.
    /// </summary>
    private EspAtReply Exchange(int command, string? network, string? password, long deadline)
    {
        Drain();
        Send(command, network, password);
        var sent = true;
        var since = 0L;
        while (true)
        {
            var now = Stopwatch.GetTimestamp();
            if (now - deadline >= 0)
            {
                return EspAtReply.None;
            }

            var c = _port.ReadByte();
            if (c < 0)
            {
                if (!sent && now - since >= Ticks(Again))
                {
                    Send(command, network, password);
                    sent = true;
                }

                continue;
            }

            var reply = Note(_parser.Feed((byte)c));
            if (reply == EspAtReply.Busy)
            {
                sent = false;                      // dropped: the modem is still on the command before
                since = now;
            }
            else if (reply is EspAtReply.Ok or EspAtReply.Error or EspAtReply.Fail)
            {
                if (sent)
                {
                    return reply;
                }

                Send(command, network, password);  // the command before has ended: ours now
                sent = true;
            }
        }
    }

    /// <summary>Feeds the parser what the modem has sent: lines on its own, or the end of a command before.</summary>
    private void Drain()
    {
        for (var c = _port.ReadByte(); c >= 0; c = _port.ReadByte())
        {
            var reply = Note(_parser.Feed((byte)c));
            if (_joining && reply is EspAtReply.Ok or EspAtReply.Error or EspAtReply.Fail)
            {
                _joining = false;                  // the join that ran out of time has ended
                _joined |= reply == EspAtReply.Ok;
            }
        }
    }

    /// <summary>Takes what a reply says of the modem's network and address; the reply as it was.</summary>
    private EspAtReply Note(EspAtReply reply)
    {
        switch (reply)
        {
            case EspAtReply.Connected:
            case EspAtReply.GotIp:
                _joined = true;
                break;
            case EspAtReply.Disconnected:
                _joined = false;
                _connected = false;
                break;
            case EspAtReply.JoinFailed:
                _reason = _parser.Reason;
                break;
            case EspAtReply.Address:
                _address = _parser.Address;
                break;
        }

        return reply;
    }

    /// <summary>Sends <paramref name="command"/>'s line, CR LF at its end.</summary>
    private void Send(int command, string? network, string? password)
    {
        switch (command)
        {
            case At:
                Write("AT\r\n"u8);
                break;
            case EchoOff:
                Write("ATE0\r\n"u8);
                break;
            case Station:
                Write("AT+CWMODE=1\r\n"u8);
                break;
            case Quit:
                Write("AT+CWQAP\r\n"u8);
                break;
            case Ask:
                Write("AT+CIFSR\r\n"u8);
                break;
            default:
                Write("AT+CWJAP=\""u8);
                Quoted(network!);
                Write("\",\""u8);
                Quoted(password!);
                Write("\"\r\n"u8);
                break;
        }
    }

    /// <summary>Sends <paramref name="bytes"/>.</summary>
    private void Write(ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            _port.WriteByte(bytes[i]);
        }
    }

    /// <summary>
    /// Sends <paramref name="text"/> in UTF-8, a backslash before each <c>"</c>, <c>,</c> and <c>\</c>; a lone surrogate
    /// as U+FFFD, as .NET's encoder sends it.
    /// </summary>
    private void Quoted(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c is '"' or ',' or '\\')
            {
                _port.WriteByte((byte)'\\');
                _port.WriteByte((byte)c);
                continue;
            }

            if (c < 0x80)
            {
                _port.WriteByte((byte)c);
                continue;
            }

            if (c < 0x800)
            {
                _port.WriteByte((byte)(0xC0 | c >> 6));
                _port.WriteByte((byte)(0x80 | (c & 0x3F)));
                continue;
            }

            if (c is >= 0xD800 and <= 0xDBFF && i + 1 < text.Length && text[i + 1] is >= (char)0xDC00 and <= (char)0xDFFF)
            {
                var point = 0x10000 + ((c - 0xD800) << 10) + (text[++i] - 0xDC00);
                _port.WriteByte((byte)(0xF0 | point >> 18));
                _port.WriteByte((byte)(0x80 | (point >> 12 & 0x3F)));
                _port.WriteByte((byte)(0x80 | (point >> 6 & 0x3F)));
                _port.WriteByte((byte)(0x80 | (point & 0x3F)));
                continue;
            }

            if (c is >= 0xD800 and <= 0xDFFF)
            {
                c = 0xFFFD;
            }

            _port.WriteByte((byte)(0xE0 | c >> 12));
            _port.WriteByte((byte)(0x80 | (c >> 6 & 0x3F)));
            _port.WriteByte((byte)(0x80 | (c & 0x3F)));
        }
    }

    /// <summary>
    /// The bytes <paramref name="text"/> takes in UTF-8 (a pair of surrogates 4, a lone one 3, as .NET counts them), or
    /// more than any text here may take for one with a control character: a CR LF ends an AT command, so the rest of the
    /// text would be the modem's next command.
    /// </summary>
    private static int Utf8Length(string text)
    {
        var length = 0;
        for (var i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c < ' ')
            {
                return int.MaxValue;
            }

            if (c < 0x80)
            {
                length++;
            }
            else if (c < 0x800)
            {
                length += 2;
            }
            else if (c is >= 0xD800 and <= 0xDBFF && i + 1 < text.Length && text[i + 1] is >= (char)0xDC00 and <= (char)0xDFFF)
            {
                length += 4;
                i++;
            }
            else
            {
                length += 3;
            }
        }

        return length;
    }

    /// <summary>The <see cref="Stopwatch"/> timestamp <paramref name="milliseconds"/> from now.</summary>
    private static long Deadline(int milliseconds) => Stopwatch.GetTimestamp() + Ticks(milliseconds);

    /// <summary><paramref name="milliseconds"/> in <see cref="Stopwatch"/> ticks (a microsecond each on a chip).</summary>
    private static long Ticks(int milliseconds) => milliseconds * Stopwatch.Frequency / 1000;
}
