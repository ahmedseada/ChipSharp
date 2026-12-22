using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>A name the ESP-AT modem's option gives, e.g. example.com=127.0.0.1:8080: its address, and its port or null.</summary>
public sealed record EspAtName(string Name, string Address, int? Port);

/// <summary>
/// The ESP-AT modem's options (espat.mjs's parseEspAt): its firmware ("1.6", "1.7", "2.2", "3.3"), whether it is silent,
/// whether it reaches other addresses than 127.0.0.1 (any), when it starts again (milliseconds, or null) and the names.
/// </summary>
public sealed record EspAtOptions(string Firmware, bool Silent, bool Any, double? Restart, IReadOnlyList<EspAtName> Names);

/// <summary>
/// An ESP-AT Wi-Fi modem on a UART (--serial 1=espat; the Uno's --serial 0=espat): an ESP8266 or ESP32 with Espressif's
/// AT firmware, whose links are real sockets of the PC (EspatSockets), so a simulated program talks to a server that runs
/// on it; tools/rp2040-sim/devices/espat.mjs in C#. From Espressif's documents: the ESP-AT user guide, releases 2.2.0.0 for
/// the ESP8266 and 3.3.0.0 and later ("TCP/IP AT Commands", "Wi-Fi AT Commands", "AT Command Set": the messages; a line of
/// at most 256 bytes; the escapes), its FAQ ("any serial port input is considered a command input"; "busy p..." while a
/// command runs); the ESP8266 Non-OS AT Instruction Set, version 3.0.5, for AT 1.7, whose +CIPRECVDATA has its two signs
/// the other way round than the document says (as the WiFiEspAT library's source notes).
/// <para>
/// What it takes: AT, ATE0, ATE1, AT+CWMODE, AT+CWJAP, AT+CWQAP, AT+CIFSR, AT+CIPMUX, AT+CIPDINFO, AT+CIPRECVTYPE or
/// AT+CIPRECVMODE, AT+CIPRECVDATA, AT+CIPRECVLEN?, AT+CIPDOMAIN, AT+CIPSTART (TCP, UDP), AT+CIPSEND, AT+CIPCLOSE,
/// AT+CIPSERVER, AT+CIPSTATE? or AT+CIPSTATUS, AT+CIPSTO, AT+RST, AT+GMR; anything else is ERROR. Any network can be
/// joined with any password, but for the network "none" (+CWJAP:3) and the password "wrong" (+CWJAP:2).
/// </para>
/// <code>
/// --serial 1=espat                       ESP-AT 2.2 (an ESP8266's): AT+CIPRECVMODE
/// --serial 1=espat@3.3                   ESP-AT 3.3 and later: AT+CIPRECVTYPE, no AT+CIPSTATUS
/// --serial 1=espat@1.7                   the ESP8266's AT 1.7: UDP not kept but sent on at once, CLOSED at once
/// --serial 1=espat@1.6                   an older one, which keeps nothing: no networking for EspAt
/// --serial 1=espat@example.com=127.0.0.1:8080
///                                        the name example.com, and its port 80 (any port) at 127.0.0.1:8080; without
///                                        a port, the port the program asks for. A name nobody gave is ERROR
/// --serial 1=espat@silent                a modem that never answers
/// --serial 1=espat@restart=1500          it starts again at 1500 ms: its connections, its network and its settings gone
/// --serial 1=espat@any                   other addresses than 127.0.0.1 too, and names the PC knows
/// </code>
/// Several go together with commas: 1=espat@3.3,example.com=127.0.0.1:8080,time.test=127.0.0.1:12300. It connects, and
/// sends datagrams, to 127.0.0.1 alone unless the option any is given, and its server (AT+CIPSERVER) listens on 127.0.0.1
/// whatever is given, on the program's port. A program reaches a server on the PC as 127.0.0.1, or by a name given here:
/// that gets an address of its own (203.0.113.1 and up, which RFC 5737 keeps for documents).
/// <para>
/// A command is answered a millisecond after its line; joining takes half a second; connecting, sending and names what
/// they take on the PC. While a connection is open or a command waits for the PC, the simulated clock does not run ahead
/// of the PC's, so that a program's timeout is as long as on a board. It prints what its network does: "ESP-AT joins lab",
/// "ESP-AT link 4: connected to 127.0.0.1:8080", "ESP-AT link 4: not connected to 127.0.0.1:81 (ECONNREFUSED)", "ESP-AT
/// listens on 127.0.0.1:8080", "ESP-AT link 0: a client from 127.0.0.1:50123", "ESP-AT link 3: UDP on port 5353", "ESP-AT
/// link 3: UDP on port 49765, which is taken: the PC's 61234", "ESP-AT link 4: ended by the other side, 1234 bytes
/// received", "ESP-AT starts again".
/// </para>
/// </summary>
public sealed partial class EspAtModem : ISerialDevice
{
    /// <summary>The options as the usage shows them (espat.mjs's ESPAT_USAGE).</summary>
    public static readonly string[] Usage = ["1.6", "1.7", "2.2", "3.3", "silent", "any", "restart=<ms>", "<name>=<address>[:<port>]"];

    private static readonly string[] FIRMWARE = ["1.6", "1.7", "2.2", "3.3"];
    private const string HERE = "127.0.0.1";
    private const double MS = 1e6;
    private const int LINKS = 5;
    private const int MOST_LINE = 256;
    private const int MOST_SEND = 2048;
    private const int ROOM = 5760; // what a link keeps: a connection's other side waits when it is full, a datagram is lost
    private const int OLD_ROOM = 2920; // and in AT 1.7

    private readonly SerialWire _wire;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly EspAtOptions _option;
    private readonly bool _old;
    private readonly DeviceAlarm _alarm;
    private readonly DeviceAlarm _answer;
    private readonly OrderedDictionary<string, Named> _names = new(StringComparer.Ordinal);
    // where a datagram's answer comes from, as the program knows it
    private readonly Dictionary<string, (string Address, double Port)> _routes = new(StringComparer.Ordinal);
    private List<byte> _line = [];
    private Action _now = () => { }; // what the alarm of the command that runs does
    private Action<string?> _asked = _ => { }; // what a name's address asked of the PC goes to
    private bool _running;
    private int _connections;
    private EspatSockets? _sockets;
    private bool _polling;
    private double _simulated;
    private double _real;
    private bool _echo;
    private bool _joined;
    private bool _several;
    private bool _informs;
    private bool _keeps;
    private int _port;
    private Link?[] _links = new Link?[LINKS];
    private Sending? _sending;

    public EspAtModem(SerialWire wire, SimulatedChip chip, Action<string> report, EspAtOptions option)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(option);
        _wire = wire;
        _chip = chip;
        _report = text => report($"ESP-AT {text}");
        _option = option;
        _old = option.Firmware[0] == '1';
        _alarm = chip.CreateAlarm(Poll);
        _answer = chip.CreateAlarm(() => _now());
        for (var i = 0; i < option.Names.Count; i++)
        {
            var entry = option.Names[i];
            _names[entry.Name] = new Named(entry.Address, entry.Port, $"203.0.113.{(i + 1).ToString(CultureInfo.InvariantCulture)}");
        }

        Fresh();
        if (option.Restart is { } restart)
        {
            chip.CreateAlarm(Restart).Schedule(restart * MS);
        }
    }

    /// <summary>
    /// The options of an --serial value, e.g. "3.3,example.com=127.0.0.1:8080" (null: none given), and the error's text,
    /// espat.mjs's word for word, when one is not valid.
    /// </summary>
    public static (EspAtOptions? Option, string? Error) Parse(string? text)
    {
        var firmware = "2.2";
        var silent = false;
        var any = false;
        double? restart = null;
        var names = new List<EspAtName>();
        foreach (var part in text is null ? [] : text.Split(','))
        {
            var name = NamePattern().Match(part);
            var again = RestartPattern().Match(part);
            if (FIRMWARE.Contains(part))
            {
                firmware = part;
            }
            else if (part is "silent" or "any")
            {
                silent |= part == "silent";
                any |= part == "any";
            }
            else if (again.Success)
            {
                restart = Number(again.Groups[1].Value);
            }
            else if (name.Success && name.Groups[2].Value.Split('.').All(n => Number(n) < 256) &&
                (name.Groups[3].Success ? Number(name.Groups[3].Value) : 1) is > 0 and < 65536)
            {
                names.Add(new EspAtName(name.Groups[1].Value.ToLowerInvariant(), name.Groups[2].Value,
                    name.Groups[3].Success ? (int)Number(name.Groups[3].Value) : null));
            }
            else
            {
                return (null, $"espat takes a firmware ({string.Join(", ", FIRMWARE)}), silent, any, restart=<milliseconds> and names " +
                    $"(example.com=127.0.0.1:8080), with commas between them, not '{part}'.");
            }
        }

        var other = names.FirstOrDefault(entry => entry.Address != HERE);
        return other is not null && !any
            ? (null, $"espat reaches {HERE} alone, the PC itself, unless the option any is given: not {other.Address}.")
            : (new EspAtOptions(firmware, silent, any, restart, names), null);
    }

    /// <summary>The run is over: the PC's sockets close.</summary>
    public void Finish() => _sockets?.Dispose();

    // ---- What the program sends --------------------------------------------------------------------------------------

    public void Receive(byte value)
    {
        if (_sending is { } sending)
        {
            // the bytes after the prompt
            sending.Data.Add(value);
            if (sending.Data.Count == sending.Count)
            {
                _sending = null;
                _running = true;
                Say($"\r\nRecv {Text(sending.Data.Count)} bytes\r\n");
                Send(sending.Link, [.. sending.Data], sending.Address, sending.Port);
            }

            return;
        }

        _line.Add(value);
        var end = _line.Count;
        if (end < 2 || _line[end - 2] != 0x0d || _line[end - 1] != 0x0a)
        {
            return;
        }

        var line = Encoding.UTF8.GetString([.. _line.Take(end - 2)]);
        _line = [];
        if (line.Length == 0)
        {
            return;
        }

        if (_running)
        {
            Say("busy p...\r\n");
            return;
        }

        if (_echo)
        {
            Say($"{line}\r\r\n");
        }

        After(1, () =>
        {
            if (end > MOST_LINE)
            {
                Error();
            }
            else
            {
                Command(line);
            }
        });
    }

    // JavaScript's Number(text) (ECMA-262 StringToNumber); undefined (null) is NaN
    private static double Number(string? text) => text is null ? double.NaN : Rp2.Rp2040Run.JsNumber(text);

    private static string Text(double value) => JsText.Number(value);

    // A link by the number the program gave: links[number], or null for one that is no index of the list
    private static bool IsIndex(double number, out int index)
    {
        index = (int)number;
        return number >= 0 && number < LINKS && index == number;
    }

    // The parts of a command after its "=": numbers and strings as text, the strings' quotes and backslashes taken off.
    private static List<string> Parts(string text)
    {
        var found = new List<StringBuilder> { new() };
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                found[^1].Append(text[++i]);
            }
            else if (text[i] == '"')
            {
                quoted = !quoted;
            }
            else if (text[i] == ',' && !quoted)
            {
                found.Add(new StringBuilder());
            }
            else
            {
                found[^1].Append(text[i]);
            }
        }

        return [.. found.Select(part => part.ToString())];
    }

    private static bool IsPort(string? text) =>
        PortPattern().IsMatch(text ?? "") && Number(text) > 0 && Number(text) < 65536;

    private static bool IsAddress(string text) =>
        AddressPattern().IsMatch(text) && text.Split('.').All(n => Number(n) < 256);

    // Buffer.from(text, 'latin1'): each UTF-16 unit's low byte
    private static byte[] Latin1(string text) => [.. text.Select(c => unchecked((byte)c))];

    // The settings after power-up.
    private void Fresh()
    {
        _echo = true;
        _joined = false;
        _several = false;
        _informs = false;
        _keeps = false;
        _port = 0;
        _links = new Link?[LINKS];
        _sending = null;
    }

    private void Restart()
    {
        _report("starts again");
        foreach (var link in _links)
        {
            if (link is not null)
            {
                Post(sockets => sockets.Close(link.Conn));
            }
        }

        if (_port != 0)
        {
            Post(sockets => sockets.Unlisten());
        }

        _answer.Cancel();
        _running = false;
        _line = [];
        Fresh();
        Say("\r\n ets Jan  8 2013,rst cause:2, boot mode:(3,6)\r\n\r\nready\r\n");
    }

    private void Say(string text) => Say(Latin1(text));

    private void Say(byte[] bytes)
    {
        if (!_option.Silent)
        {
            _wire.Send(bytes);
        }
    }

    private void Ok(string text = "")
    {
        _running = false;
        Say($"{text}\r\nOK\r\n");
    }

    private void Error(string text = "")
    {
        _running = false;
        Say($"{text}\r\nERROR\r\n");
    }

    // The command that runs goes on after a time.
    private void After(double milliseconds, Action action)
    {
        _running = true;
        _now = action;
        _answer.Schedule(milliseconds * MS);
    }

    private void Command(string line)
    {
        // AT, ATE0, or AT+NAME, AT+NAME? and AT+NAME=<parts>: anything else is no command
        var match = CommandPattern().Match(line);
        var key = !match.Success ? null : match.Groups[1].Success ? match.Groups[1].Value
            : match.Groups[2].Success ? match.Groups[2].Value + match.Groups[3].Value : "";
        var args = Parts(match.Success && match.Groups[4].Success ? match.Groups[4].Value : "");
        string? Arg(int index) => index < args.Count ? args[index] : null;
        switch (key)
        {
            case "":
                Ok();
                break;
            case "E0":
                _echo = false;
                Ok();
                break;
            case "E1":
                _echo = true;
                Ok();
                break;
            case "RST":
                Ok();
                Restart();
                break;
            case "GMR":
                Ok($"AT version:{_option.Firmware}.0.0 (the simulator's)\r\n");
                break;
            case "CWMODE=":
                if (Arg(0) is { Length: 1 } mode && mode[0] is >= '0' and <= '3')
                {
                    Ok();
                }
                else
                {
                    Error();
                }

                break;
            case "CIPSTO=":
                if (Number(Arg(0)) <= 7200)
                {
                    Ok();
                }
                else
                {
                    Error();
                }

                break;
            case "CWQAP":
                Say(_joined ? "WIFI DISCONNECT\r\n" : "");
                _joined = false;
                Ok();
                break;
            case "CWJAP=":
                Join(Arg(0), Arg(1));
                break;
            case "CIFSR":
                Ok($"+CIFSR:STAIP,\"{(_joined ? "192.168.4.77" : "0.0.0.0")}\"\r\n+CIFSR:STAMAC,\"de:ad:be:ef:00:01\"\r\n");
                break;
            case "CIPMUX=":
                if (_links.Any(link => link is not null))
                {
                    Error("link is builded\r\n");
                }
                else
                {
                    _several = Arg(0) == "1";
                    Ok();
                }

                break;
            case "CIPDINFO=":
                _informs = Arg(0) == "1";
                Ok();
                break;
            case "CIPRECVMODE=":
                if (_option.Firmware is "1.7" or "2.2")
                {
                    Keep(Arg(0) == "1");
                }
                else
                {
                    Error();
                }

                break;
            case "CIPRECVTYPE=":
                if (_option.Firmware == "3.3" && Arg(0) == "5")
                {
                    Keep(Arg(1) == "1");
                }
                else
                {
                    Error();
                }

                break;
            case "CIPRECVLEN?":
                Ok($"+CIPRECVLEN:{string.Join(',', _links.Select(link => link is not null ? Text(link.Bytes) : _old ? "" : "-1"))}\r\n");
                break;
            case "CIPRECVDATA=":
                Fetch(Number(Arg(0)), Number(Arg(1)));
                break;
            case "CIPDOMAIN=":
                Resolve(Arg(0)!, address =>
                {
                    if (address is null)
                    {
                        Error(_old ? "DNS Fail\r\n" : "");
                    }
                    else
                    {
                        Ok(_old ? $"+CIPDOMAIN:{address}\r\n" : $"+CIPDOMAIN:\"{address}\"\r\n");
                    }
                });
                break;
            case "CIPSTART=":
                Start(Arg(0), Arg(1), Arg(2), Arg(3), Arg(4));
                break;
            case "CIPSEND=":
                Prompt(Arg(0), Arg(1), Arg(2), Arg(3));
                break;
            case "CIPCLOSE=":
                Close(Number(Arg(0)));
                break;
            case "CIPSERVER=":
                Serve(Arg(0) == "1", Arg(1));
                break;
            case "CIPSTATE?":
                if (_old)
                {
                    Error();
                }
                else
                {
                    Ok(State("+CIPSTATE:"));
                }

                break;
            case "CIPSTATUS":
                if (_option.Firmware == "3.3")
                {
                    Error();
                }
                else
                {
                    Ok($"STATUS:3\r\n{State("+CIPSTATUS:")}");
                }

                break;
            default:
                Error();
                break;
        }
    }

    private void Join(string? network, string? password)
    {
        var reason = network == "none" ? 3 : password == "wrong" ? 2 : 0;
        After(300, () =>
        {
            if (reason != 0)
            {
                Say($"+CWJAP:{Text(reason)}\r\n");
                _running = false;
                Say(_old ? "\r\nFAIL\r\n" : "\r\nERROR\r\n");
                return;
            }

            _report($"joins {network}");
            _joined = true;
            Say("WIFI CONNECTED\r\n");
            After(200, () => Ok("WIFI GOT IP\r\n"));
        });
    }

    private void Keep(bool on)
    {
        _keeps = on;
        Ok();
    }

    private string State(string word) => string.Concat(_links.Select((link, i) => link is null || !link.Open ? ""
        : $"{word}{Text(i)},\"{(link.Udp ? "UDP" : "TCP")}\",\"{link.Address}\",{Text(link.Port)},{Text(link.Local)}," +
            $"{(link.Client ? 1 : 0)}\r\n"));

    // A link's data, at most count bytes: of several datagrams together, as the firmware keeps no boundary between them.
    private void Fetch(double number, double count)
    {
        var link = IsIndex(number, out var index) ? _links[index] : null;
        if (!_keeps || link is null || link.Bytes == 0 || !(count > 0) || (_old && count > MOST_SEND))
        {
            Error();
            return;
        }

        var (_, address, port) = link.Kept[0];
        var taken = new List<byte>();
        // (a count with a fraction: espat.mjs's subarray takes its whole bytes, and when a fraction is left with more bytes
        // kept, subarray(0, 0.5) takes none and its loop never ends: Node.js hangs. Here the fraction goes at the start:
        // the same bytes in every other case)
        var left = Math.Floor(count);
        while (left > 0 && link.Kept.Count > 0)
        {
            var first = link.Kept[0];
            var piece = first.Data[..(int)Math.Min(left, first.Data.Length)];
            taken.AddRange(piece);
            left -= piece.Length;
            link.Kept[0] = first with { Data = first.Data[piece.Length..] };
            if (link.Kept[0].Data.Length == 0)
            {
                link.Kept.RemoveAt(0);
            }
        }

        link.Bytes -= taken.Count;
        Say(_old ? $"+CIPRECVDATA,{Text(taken.Count)}:"
            : $"+CIPRECVDATA:{Text(taken.Count)},{(_informs ? $"\"{address}\",{Text(port)}," : "")}");
        Say([.. taken]);
        Ok();
        link.Told = false;
        Tell(index);
        Settle(index);
    }

    // A name's address: one of the options', or the PC's with the option any; a dotted one is itself.
    private void Resolve(string host, Action<string?> then)
    {
        var own = _names.GetValueOrDefault(host.ToLowerInvariant());
        if (!_joined)
        {
            then(null);
        }
        else if (own is not null || IsAddress(host))
        {
            then(own?.Own ?? host);
        }
        else if (_option.Any)
        {
            _running = true;
            _asked = then;
            Post(sockets => sockets.Resolve(host));
        }
        else
        {
            then(null);
        }
    }

    // Where an address the program knows is: a name's own address stands for what the option says.
    private (string Address, double Port) Place(string address, double port)
    {
        var own = _names.Values.FirstOrDefault(entry => entry.Own == address);
        return own is null ? (address, port) : (own.Address, own.Port ?? port);
    }

    private void Start(string? number, string? type, string? host, string? port, string? local)
    {
        var id = Number(number);
        if (!_joined || !_several || !(id >= 0 && id < LINKS) || (type != "TCP" && type != "UDP") || !IsPort(port))
        {
            Error();
            return;
        }

        // (a number with a fraction is no index: links[id] is undefined there, not null, so "ALREADY CONNECTED"; in AT 1.x
        // espat.mjs's over() then reads a field of undefined, and Node.js fails with a TypeError)
        if (!IsIndex(id, out var index) || (_links[index] is not null && !Over(index)))
        {
            Error("ALREADY CONNECTED\r\n");
            return;
        }

        Resolve(host!, address =>
        {
            if (address is null)
            {
                Error(_old ? "DNS Fail\r\n" : "");
                return;
            }

            var udp = type == "UDP";
            var conn = ++_connections;
            _running = true;
            var localPort = Number(local ?? "0");
            var link = _links[index] = new Link(conn, udp, address, Number(port),
                localPort != 0 && !double.IsNaN(localPort) ? localPort : 49152 + (conn % 16384), false);
            var there = Place(address, Number(port));
            link.There = $"{there.Address}:{Text(there.Port)}";
            if (udp)
            {
                var open = there.Address != HERE && there.Address != "0.0.0.0";
                // (a port Node.js's bind would refuse, which makes it fail: -1, refused here too)
                var bound = link.Local is >= 0 and <= 65535 && link.Local == Math.Floor(link.Local) ? (int)link.Local : -1;
                Post(sockets => sockets.Udp(conn, bound, open));
            }
            else
            {
                Post(sockets => sockets.Connect(conn, there.Address, (int)there.Port));
            }
        });
    }

    private void Prompt(string? number, string? count, string? host, string? port)
    {
        var link = IsIndex(Number(number), out var index) ? _links[index] : null;
        if (link is null || !link.Open || !(Number(count) > 0 && Number(count) <= MOST_SEND) || (host is not null && !IsPort(port)))
        {
            Error("link is not valid\r\n");
            return;
        }

        _sending = new Sending(index, Number(count), host, Number(port));
        Ok(); // the prompt has no line end; 1.x has a space after it
        Say(_old ? "> " : "\r\n>");
    }

    private void Send(int number, byte[] data, string? address, double port)
    {
        var link = _links[number];
        if (link is null)
        {
            _running = false;
            Say("\r\nSEND FAIL\r\n");
        }
        else if (link.Udp)
        {
            var given = port != 0 && !double.IsNaN(port) ? port : link.Port;
            var there = Place(address ?? link.Address, given);
            _routes[$"{there.Address}:{Text(there.Port)}"] = (address ?? link.Address, given);
            Post(sockets => sockets.Send(link.Conn, data, there.Address, (int)there.Port));
        }
        else
        {
            Post(sockets => sockets.Send(link.Conn, data, null, 0));
        }
    }

    private void Close(double number)
    {
        if (number == LINKS)
        {
            for (var i = 0; i < LINKS; i++)
            {
                if (_links[i] is not null)
                {
                    Shut(i);
                }
            }

            if (_several)
            {
                Ok();
            }
            else
            {
                Error();
            }
        }
        else if (!IsIndex(number, out var index) || _links[index] is not { Open: true })
        {
            Error("link is not valid\r\n");
        }
        else
        {
            Shut(index);
            Ok();
        }
    }

    private void Shut(int number)
    {
        var conn = _links[number]!.Conn;
        Post(sockets => sockets.Close(conn));
        _links[number] = null;
        Say($"{Text(number)},CLOSED\r\n");
    }

    private void Serve(bool on, string? port)
    {
        if (!on)
        {
            if (_port != 0)
            {
                Post(sockets => sockets.Unlisten());
            }

            _port = 0;
            Ok();
        }
        else if (!_several || _port != 0 || !IsPort(port ?? "333"))
        {
            Error();
        }
        else
        {
            _running = true;
            _port = (int)Number(port ?? "333");
            var listening = _port;
            Post(sockets => sockets.Listen(listening));
        }
    }

    // ---- What the network says ----------------------------------------------------------------------------------------

    // A link whose connection has ended, its last bytes not read: 1.x gives it again all the same, and they are lost.
    private bool Over(int number) => _old && _links[number]!.Ended && !_links[number]!.Open;

    // Data for a link: kept, and told of once until it is read; or sent on at once.
    private void Arrive(int number, byte[] data, string address, double port)
    {
        var link = _links[number]!;
        link.Total += data.Length;
        if (!_keeps || (link.Udp && _old))
        {
            Say($"\r\n+IPD,{Text(number)},{Text(data.Length)}{(_informs ? $",\"{address}\",{Text(port)}" : "")}:");
            Say(data);
            return;
        }

        if (link.Udp && link.Bytes + data.Length > ROOM)
        {
            _report($"link {Text(number)}: a datagram of {Text(data.Length)} bytes is lost, the modem is full");
            return;
        }

        link.Held.Add(new Piece(data, address, port));
        Tell(number);
    }

    // Moves what came into the room there is, and tells of it unless it has, and nothing was read since.
    private void Tell(int number)
    {
        var link = _links[number]!;
        var room = _old ? OLD_ROOM : ROOM;
        while (link.Held.Count > 0 && link.Bytes < room)
        {
            var (data, address, port) = link.Held[0];
            var piece = data[..Math.Min(room - link.Bytes, data.Length)];
            link.Kept.Add(new Piece(piece, address, port));
            link.Bytes += piece.Length;
            link.Held[0] = link.Held[0] with { Data = data[piece.Length..] };
            if (link.Held[0].Data.Length == 0)
            {
                link.Held.RemoveAt(0);
            }
        }

        if (link.Bytes > 0 && !link.Told)
        {
            link.Told = true;
            Say($"\r\n+IPD,{Text(number)},{Text(link.Bytes)}\r\n");
        }
    }

    // A link after a read, or after the other side ended it: CLOSED once every byte was read (since 2.x), or at once (1.x,
    // which has the bytes still); and more from the PC once those it gave are read.
    private void Settle(int number)
    {
        var link = _links[number]!;
        if (link.Ended && (_old || link.Bytes == 0))
        {
            if (link.Open)
            {
                link.Open = false;
                _report($"link {Text(number)}: ended by the other side, {Text(link.Total)} bytes received");
                Say($"{Text(number)},CLOSED\r\n");
            }

            if (link.Bytes == 0)
            {
                _links[number] = null;
            }
        }
        else if (!link.Udp && link.Bytes == 0)
        {
            Post(sockets => sockets.More(link.Conn));
        }
    }

    // A message from the PC's sockets.
    private void Take(EspAtNetMessage message)
    {
        switch (message.Kind)
        {
            case EspAtNet.Listening:
                if (message.Ok)
                {
                    _report($"listens on {HERE}:{Text(message.Port)}");
                    Ok();
                }
                else
                {
                    _report($"cannot listen on {HERE}:{Text(message.Port)} ({message.Why})");
                    _port = 0;
                    Error();
                }

                return;
            case EspAtNet.Resolved:
                _asked(message.Address);
                return;
            case EspAtNet.Client:
                // the server's client: the lowest link that is free (1.x gives one again whose bytes were not read)
                var free = -1;
                for (var i = 0; i < LINKS; i++)
                {
                    if (_links[i] is null || Over(i))
                    {
                        free = i;
                        break;
                    }
                }

                if (free < 0)
                {
                    Post(sockets => sockets.Close(message.Conn));
                    Say($"Have {Text(LINKS)} Connections\r\n");
                    return;
                }

                _links[free] = new Link(message.Conn, false, message.Address!, message.Port, _port, true) { Open = true };
                _report($"link {Text(free)}: a client from {message.Address}:{Text(message.Port)}");
                Say($"{Text(free)},CONNECT\r\n");
                return;
        }

        var number = Array.FindIndex(_links, link => link?.Conn == message.Conn);
        var found = number < 0 ? null : _links[number];
        if (message.Kind == EspAtNet.Sent)
        {
            _running = false;
            Say(message.Ok && found is not null ? "\r\nSEND OK\r\n" : "\r\nSEND FAIL\r\n");
        }
        else if (found is null)
        {
            return; // closed meanwhile
        }
        else if (message.Kind == EspAtNet.Connected)
        {
            found.Open = true;
            _report(!found.Udp ? $"link {Text(number)}: connected to {found.There}"
                : $"link {Text(number)}: UDP on port {Text(found.Local)}" +
                    $"{(message.Port == found.Local ? "" : $", which is taken: the PC's {Text(message.Port)}")}");
            Ok($"{Text(number)},CONNECT\r\n");
        }
        else if (message.Kind == EspAtNet.Failed)
        {
            _report(found.Udp ? $"link {Text(number)}: no UDP on port {Text(found.Local)} ({message.Why})"
                : $"link {Text(number)}: not connected to {found.There} ({message.Why})");
            _links[number] = null;
            Error(_old ? $"{Text(number)},CLOSED\r\n" : "");
        }
        else if (message.Kind == EspAtNet.Ended)
        {
            found.Ended = true;
            Settle(number);
        }
        else
        {
            // (a TCP piece has no address: its route is "undefined:undefined", which none is)
            var from = message.Address is not null && _routes.TryGetValue($"{message.Address}:{Text(message.Port)}", out var route)
                ? route : (message.Address!, message.Port);
            Arrive(number, message.Data!, found.Udp ? from.Item1 : found.Address, found.Udp ? from.Item2 : found.Port);
        }
    }

    // ---- The sockets ----------------------------------------------------------------------------------------------------

    private void Post(Action<EspatSockets> message)
    {
        _sockets ??= new EspatSockets(_option.Any);
        message(_sockets);
        if (!_polling)
        {
            _polling = true;
            _simulated = _chip.Nanoseconds;
            _real = RealMilliseconds();
            _alarm.Schedule(MS);
        }
    }

    // Each simulated millisecond while something is open or a command waits for the PC: what came of the sockets, and the
    // simulated clock held back to the PC's (a simulator slower than the PC's clock is not made up for later).
    private void Poll()
    {
        var sockets = _sockets!;
        var seen = sockets.Signal;
        for (var message = sockets.Receive(); message is not null; message = sockets.Receive())
        {
            Take(message);
        }

        _polling = _port != 0 || _running || _links.Any(link => link is not null);
        if (!_polling)
        {
            return;
        }

        var ahead = (_chip.Nanoseconds - _simulated) / MS - (RealMilliseconds() - _real);
        if (ahead > 0)
        {
            sockets.Wait(seen, ahead); // less, when the PC has something
        }
        else if (ahead < -50)
        {
            _simulated = _chip.Nanoseconds;
            _real = RealMilliseconds();
        }

        _alarm.Schedule(MS);
    }

    // The PC's time in milliseconds (performance.now())
    private static double RealMilliseconds() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    // A name of the option's: what it stands for (the option's address and port), and its own address (203.0.113.n)
    private sealed record Named(string Address, int? Port, string Own);

    // What a link keeps: a piece of what came, and where it came from
    private sealed record Piece(byte[] Data, string Address, double Port);

    // The bytes after the prompt: for which link, how many, and where to (UDP)
    private sealed record Sending(int Link, double Count, string? Address, double Port)
    {
        public List<byte> Data { get; } = [];
    }

    // A link: a connection of the program's, or a client of its server
    private sealed class Link(int conn, bool udp, string address, double port, double local, bool client)
    {
        public int Conn { get; } = conn;

        public bool Udp { get; } = udp;

        public string Address { get; } = address;

        public double Port { get; } = port;

        public double Local { get; } = local;

        public bool Client { get; } = client;

        public bool Open { get; set; }

        public List<Piece> Kept { get; } = [];

        public List<Piece> Held { get; } = [];

        public int Bytes { get; set; }

        public int Total { get; set; }

        public bool Told { get; set; }

        public bool Ended { get; set; }

        public string There { get; set; } = "";
    }

    // espat.mjs's patterns (JavaScript's \d is [0-9], its $ without the m flag \z; the name's /i only takes ASCII letters,
    // where .NET's IgnoreCase also takes the Kelvin sign for k)
    [GeneratedRegex(@"^([A-Za-z0-9.-]+)=([0-9]{1,3}(?:\.[0-9]{1,3}){3})(?::([0-9]+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^restart=([0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex RestartPattern();

    [GeneratedRegex(@"^[0-9]{1,5}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PortPattern();

    [GeneratedRegex(@"^[0-9]{1,3}(\.[0-9]{1,3}){3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    [GeneratedRegex(@"^AT(?:(E[01])|\+([A-Z]+)(=|\?|\z)(.*))?\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex CommandPattern();
}
