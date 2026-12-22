extern alias clocked;

using System.Text;
using clocked::ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>The firmwares whose networking differs: before 1.7 none that keeps what comes, 1.7's own forms, 2.x and from 3.3 on.</summary>
public enum EspAtFirmware
{
    V16,
    V17,
    V22,
    V33,
}

/// <summary>
/// A model of an ESP-AT modem's networking for <see cref="EspAtNetLogicTests"/>, from Espressif's documents and not from the
/// driver: the ESP-AT user guide (TCP/IP AT Commands and AT Messages, the releases 2.2.0.0 and 3.3.0.0) and the ESP8266
/// Non-OS AT Instruction Set 3.0.5 for 1.7. Its links are scripts in memory, and its time is the test's: each look at the
/// port that finds nothing takes 20 microseconds. It can answer late, lose bytes, say things in between, start again and
/// fall silent.
/// </summary>
internal sealed class EspAtNetModem(EspAtFirmware firmware)
{
    private readonly PriorityQueue<byte, (long Due, long Number)> _output = new();
    private readonly List<byte> _line = [];
    private readonly List<byte> _data = [];
    private long _numbers;
    private long _outputEnds;
    private bool _echo = true;
    private (int Link, int Count, string? Ip, int Port)? _awaited;
    private (long At, Action Then)? _busy;
    private int _written;

    /// <summary>One of the modem's five links.</summary>
    internal sealed class Link
    {
        public bool IsOpen { get; set; }

        public string Type { get; set; } = "TCP";

        public string Ip { get; set; } = "0.0.0.0";

        public int Port { get; set; }

        public int LocalPort { get; set; }

        public bool IsClient { get; set; }

        public List<(byte[] Data, string Ip, int Port)> Kept { get; } = [];

        public bool IsTold { get; set; }

        public bool IsEnding { get; set; }

        public int Count => Kept.Sum(k => k.Data.Length);

        public void Open(string type, string ip, int port, int localPort, bool isClient)
        {
            (IsOpen, Type, Ip, Port, LocalPort, IsClient, IsTold, IsEnding) = (true, type, ip, port, localPort, isClient, false, false);
            Kept.Clear();
        }
    }

    public Link[] Links { get; } = [new(), new(), new(), new(), new()];

    /// <summary>The commands it took.</summary>
    public List<string> Commands { get; } = [];

    /// <summary>The commands, the data between them as "&lt;n bytes&gt;", and those that came while it was busy.</summary>
    public List<string> Lines { get; } = [];

    public Dictionary<string, string> Names { get; } = new() { ["example.com"] = "93.184.216.34" };

    public Func<int, bool> Accepts { get; set; } = _ => true;

    public int ServerPort { get; private set; }

    public bool IsJoined { get; private set; }

    public bool IsMultiple { get; private set; }

    private bool TellsSender { get; set; }

    private bool Keeps { get; set; }

    /// <summary>How long a connection, sending and a name take, in milliseconds.</summary>
    public int ConnectTime { get; set; }

    public int SendTime { get; set; }

    public int NameTime { get; set; }

    /// <summary>The microseconds of a byte on the wire: 87 at 115200 baud; 0: at once.</summary>
    public int ByteTime { get; set; }

    /// <summary>The other end is gone while the next data is on its way.</summary>
    public bool FailsNextSend { get; set; }

    /// <summary>It answers nothing more.</summary>
    public bool Silent { get; set; }

    /// <summary>It tells of the bytes that a read left, and says ERROR to a read of none; some releases do neither.</summary>
    public bool TellsAgain { get; set; } = true;

    /// <summary>The number of the output byte from which <see cref="LostCount"/> are lost; -1: none.</summary>
    public int Lost { get; set; } = -1;

    public int LostCount { get; set; } = 1;

    /// <summary>How many bytes it has sent so far.</summary>
    public int Written => _written;

    /// <summary>What it says before an answer.</summary>
    public Func<string?>? Noise { get; set; }

    /// <summary>Another answer to a command; null: its own.</summary>
    public Func<string, string?>? Override { get; set; }

    /// <summary>The bytes the program sent on a link.</summary>
    public Action<int, byte[]>? Got { get; set; }

    public Action<int, string, int, byte[]>? GotDatagram { get; set; }

    /// <summary>Bytes without end, in place of all it would say.</summary>
    public Func<byte>? Endless { get; set; }

    private bool IsOld => firmware is EspAtFirmware.V16 or EspAtFirmware.V17;

    public int ReadByte()
    {
        if (Endless is { } endless)
        {
            TestClock.Microseconds += 20;
            return endless();
        }

        Tick();
        if (_output.TryPeek(out _, out var at) && at.Due <= TestClock.Microseconds)
        {
            return _output.Dequeue();
        }

        TestClock.Microseconds += 20;
        return -1;
    }

    public void WriteByte(byte value)
    {
        Tick();
        TestClock.Microseconds += ByteTime;
        if (Silent)
        {
            return;
        }

        if (_awaited is not null)
        {
            TakeData(value);
            return;
        }

        _line.Add(value);
        if (_line is not [.., (byte)'\r', (byte)'\n'])
        {
            return;
        }

        var line = Encoding.UTF8.GetString([.. _line[..^2]]);
        _line.Clear();
        if (line.Length == 0)
        {
            return;
        }

        if (_busy is not null)
        {
            Lines.Add("(busy) " + line);
            Say("busy p...\r\n");
            return;
        }

        Commands.Add(line);
        Lines.Add(line);
        if (_echo)
        {
            Say(line + "\r\r\n");
        }

        if (Noise?.Invoke() is { } noise)
        {
            Say(Encoding.Latin1.GetBytes(noise));
        }

        if (Override?.Invoke(line) is { } other)
        {
            Say(other);
            return;
        }

        Do(line);
    }

    public void Say(string text) => Say(Encoding.UTF8.GetBytes(text));

    private void Say(byte[] bytes)
    {
        foreach (var b in bytes)
        {
            _outputEnds = Math.Max(_outputEnds, TestClock.Microseconds) + ByteTime;
            var number = _written++;
            if (Lost < 0 || number < Lost || number >= Lost + LostCount)
            {
                _output.Enqueue(b, (_outputEnds, _numbers++));
            }
        }
    }

    /// <summary>Data comes from the other end of a link: kept until it is read, or handed on at once in 1.7's UDP.</summary>
    public void Arrive(int number, byte[] data, string? ip = null, int port = 0)
    {
        var link = Links[number];
        var (from, fromPort) = (ip ?? link.Ip, ip is null ? link.Port : port);
        if (!Keeps || IsUdpOf17(link))
        {
            Say(TellsSender ? $"\r\n+IPD,{number},{data.Length},\"{from}\",{fromPort}:" : $"\r\n+IPD,{number},{data.Length}:");
            Say(data);
            return;
        }

        link.Kept.Add((data, from, fromPort));
        if (!link.IsTold)
        {
            Say("\r\n");
            Tell(number);
        }
    }

    /// <summary>The other end closes: 1.7 says so at once, later ones once the bytes have been read.</summary>
    public void End(int number)
    {
        if (firmware == EspAtFirmware.V17)
        {
            Links[number].IsOpen = false;
            Say($"{number},CLOSED\r\n");
        }
        else
        {
            Links[number].IsEnding = true;
            FinishEnd(number);
        }
    }

    /// <summary>A client connects to the modem's server, on the lowest free link.</summary>
    public void Client(string ip, int port)
    {
        var number = Array.FindIndex(Links, link => !link.IsOpen);
        Assert.True(ServerPort != 0 && number >= 0);
        Links[number].Open("TCP", ip, port, ServerPort, isClient: true);
        Say($"{number},CONNECT\r\n");
    }

    /// <summary>The modem starts again, as after a dip of its supply: its start-up text, and "ready".</summary>
    public void Restart()
    {
        foreach (var link in Links)
        {
            link.IsOpen = false;
            link.Kept.Clear();
        }

        IsMultiple = TellsSender = Keeps = IsJoined = false;
        (ServerPort, _echo, _awaited, _busy) = (0, true, null, null);
        _data.Clear();
        _line.Clear();
        Say(Encoding.Latin1.GetBytes(
            "\r\nets Jan  8 2013,rst cause:2, boot mode:(3,6)\r\n\u0003\u00fe\0rl\0l\u009c\r\n\r\nready\r\n"));
    }

    private bool IsUdpOf17(Link link) => firmware == EspAtFirmware.V17 && link.Type == "UDP";

    private void Tick()
    {
        if (_busy is { } busy && TestClock.Microseconds >= busy.At)
        {
            _busy = null;
            busy.Then();
        }
    }

    private void After(int milliseconds, Action then)
    {
        if (milliseconds == 0)
        {
            then();
        }
        else
        {
            _busy = (TestClock.Microseconds + 1_000L * milliseconds, then);
        }
    }

    private void Ok() => Say("\r\nOK\r\n");

    private void Error() => Say("\r\nERROR\r\n");

    private void Tell(int number)
    {
        Links[number].IsTold = true;
        Say($"+IPD,{number},{Links[number].Count}\r\n");
    }

    private void FinishEnd(int number)
    {
        var link = Links[number];
        if (link is { IsEnding: true, IsOpen: true, Count: 0 })
        {
            link.IsOpen = link.IsEnding = false;
            Say($"{number},CLOSED\r\n");
        }
    }

    private void TakeData(byte value)
    {
        var (number, count, ip, port) = _awaited!.Value;
        _data.Add(value);
        if (_data.Count < count)
        {
            return;
        }

        var data = _data.ToArray();
        _data.Clear();
        _awaited = null;
        Lines.Add($"<{count} bytes>");
        Say($"\r\nRecv {count} bytes\r\n");
        After(SendTime, () =>
        {
            var link = Links[number];
            link.IsOpen &= !FailsNextSend;
            FailsNextSend = false;
            if (!link.IsOpen)
            {
                Say("\r\nSEND FAIL\r\n");
                return;
            }

            Say("\r\nSEND OK\r\n");
            if (link.Type == "UDP")
            {
                GotDatagram?.Invoke(number, ip ?? link.Ip, ip is null ? link.Port : port, data);
            }
            else
            {
                Got?.Invoke(number, data);
            }
        });
    }

    private void Do(string line)
    {
        var parts = line[(line.IndexOf('=') + 1)..].Split(',');
        switch (line[..(line.IndexOf('=') + 1)])
        {
            case "":
                DoPlain(line);
                break;
            case "AT+CWMODE=" when parts is ["1"]:
                Ok();
                break;
            case "AT+CWJAP=":
                IsJoined = true;
                Say("WIFI CONNECTED\r\nWIFI GOT IP\r\n");
                Ok();
                break;
            case "AT+CIPMUX=" when parts is ["1"] && !Links.Any(link => link.IsOpen):
                IsMultiple = true;
                Ok();
                break;
            case "AT+CIPDINFO=":
                TellsSender = parts is ["1"];
                Ok();
                break;
            case "AT+CIPRECVMODE=" when parts is ["1"] && firmware is EspAtFirmware.V17 or EspAtFirmware.V22:
            case "AT+CIPRECVTYPE=" when parts is ["5", "1"] && firmware == EspAtFirmware.V33:
                Keeps = true;
                Ok();
                break;
            case "AT+CIPDOMAIN=":
                After(NameTime, () => Resolve(parts[0].Trim('"')));
                break;
            case "AT+CIPSTART=":
                Start(parts);
                break;
            case "AT+CIPSEND=" when Links[int.Parse(parts[0])].IsOpen && int.Parse(parts[1]) is >= 1 and <= 2048:
                _awaited = (int.Parse(parts[0]), int.Parse(parts[1]), parts.Length > 2 ? parts[2].Trim('"') : null,
                    parts.Length > 3 ? int.Parse(parts[3]) : 0);
                Say(IsOld ? "\r\nOK\r\n> " : "\r\nOK\r\n\r\n>");
                break;
            case "AT+CIPRECVDATA=" when Keeps:
                Read(int.Parse(parts[0]), int.Parse(parts[1]));
                break;
            case "AT+CIPCLOSE=" when IsMultiple:
                Close(int.Parse(parts[0]));
                break;
            case "AT+CIPSERVER=" when parts[0] == "0":
                ServerPort = 0;
                Ok();
                break;
            case "AT+CIPSERVER=" when IsMultiple && ServerPort == 0:
                ServerPort = int.Parse(parts[1]);
                Ok();
                break;
            default:
                Error();
                break;
        }
    }

    private void DoPlain(string line)
    {
        switch (line)
        {
            case "AT":
                Ok();
                break;
            case "ATE0":
                _echo = false;
                Ok();
                break;
            case "AT+CWQAP":
                IsJoined = false;
                Ok();
                break;
            case "AT+CIFSR":
                Say($"+CIFSR:STAIP,\"{(IsJoined ? "192.168.1.42" : "0.0.0.0")}\"\r\n+CIFSR:STAMAC,\"18:fe:34:a1:b2:c3\"\r\n");
                Ok();
                break;
            case "AT+CIPRECVLEN?":
                Say("+CIPRECVLEN:" + string.Join(",", Links.Select(link => link.IsOpen || link.Count > 0
                    ? $"{(IsUdpOf17(link) ? 0 : link.Count)}" : firmware == EspAtFirmware.V17 ? "" : "-1")) + "\r\n");
                Ok();
                break;
            case "AT+CIPSTATE?" when !IsOld:
                SayState("+CIPSTATE:");
                break;
            case "AT+CIPSTATUS" when firmware != EspAtFirmware.V33:
                Say("STATUS:3\r\n");
                SayState("+CIPSTATUS:");
                break;
            default:
                Error();
                break;
        }
    }

    private void SayState(string word)
    {
        for (var i = 0; i < Links.Length; i++)
        {
            var link = Links[i];
            if (link.IsOpen)
            {
                Say($"{word}{i},\"{link.Type}\",\"{link.Ip}\",{link.Port},{link.LocalPort},{(link.IsClient ? 1 : 0)}\r\n");
            }
        }

        Ok();
    }

    private void Resolve(string name)
    {
        if (Names.TryGetValue(name, out var ip))
        {
            Say(IsOld ? $"+CIPDOMAIN:{ip}\r\n" : $"+CIPDOMAIN:\"{ip}\"\r\n");
            Ok();
        }
        else
        {
            Say(IsOld ? "DNS Fail\r\n" : "");
            Error();
        }
    }

    private void Start(string[] parts)
    {
        var number = int.Parse(parts[0]);
        var link = Links[number];
        if (!IsMultiple || link.IsOpen)
        {
            Say(link.IsOpen ? "ALREADY CONNECTED\r\n" : "");
            Error();
            return;
        }

        After(ConnectTime, () =>
        {
            if (!Accepts(int.Parse(parts[3])))
            {
                Say(firmware == EspAtFirmware.V17 ? $"{number},CLOSED\r\n" : "");
                Error();
                return;
            }

            link.Open(parts[1].Trim('"'), parts[2].Trim('"'), int.Parse(parts[3]), parts.Length > 4 ? int.Parse(parts[4]) : 50000 + number,
                isClient: false);
            Say($"{number},CONNECT\r\n");
            Ok();
        });
    }

    private void Read(int number, int most)
    {
        var link = Links[number];
        if (link.Count == 0 || IsUdpOf17(link))
        {
            if (TellsAgain)
            {
                Error();
                return;
            }

            Say(firmware == EspAtFirmware.V17 ? "+CIPRECVDATA,0:\r\n" : TellsSender ? "+CIPRECVDATA:0,\"0.0.0.0\",0,\r\n" : "+CIPRECVDATA:0,\r\n");
            Ok();
            return;
        }

        var (_, ip, port) = link.Kept[0];
        var data = new List<byte>();
        while (data.Count < most && link.Kept.Count > 0)
        {
            var kept = link.Kept[0];
            var take = Math.Min(most - data.Count, kept.Data.Length);
            data.AddRange(kept.Data[..take]);
            link.Kept.RemoveAt(0);
            if (take < kept.Data.Length)
            {
                link.Kept.Insert(0, (kept.Data[take..], kept.Ip, kept.Port));
            }
        }

        Say(firmware == EspAtFirmware.V17 ? $"+CIPRECVDATA,{data.Count}:"
            : TellsSender ? $"+CIPRECVDATA:{data.Count},\"{ip}\",{port}," : $"+CIPRECVDATA:{data.Count},");
        Say([.. data]);
        Ok();
        link.IsTold = false;
        if (link.Count > 0 && TellsAgain)
        {
            Tell(number);
        }

        FinishEnd(number);
    }

    private void Close(int number)
    {
        if (number != 5 && !Links[number].IsOpen)
        {
            Say("link is not valid\r\n");
            Error();
            return;
        }

        for (var i = 0; i < Links.Length; i++)
        {
            if (Links[i].IsOpen && (number == 5 || number == i))
            {
                Links[i].IsOpen = Links[i].IsEnding = false;
                Links[i].Kept.Clear();
                Say($"{i},CLOSED\r\n");
            }
        }

        Ok();
    }
}

/// <summary>The serial port the modem is on.</summary>
internal readonly struct EspAtNetPort(EspAtNetModem modem) : ISerialPort
{
    private readonly EspAtNetModem _modem = modem;

    public int ReadByte() => _modem.ReadByte();

    public void WriteByte(byte value) => _modem.WriteByte(value);
}
