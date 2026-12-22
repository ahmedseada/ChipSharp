using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>The W5500's words (--spi &lt;bus&gt;=w5500@&lt;cs&gt;[,&lt;reset&gt;][=&lt;word&gt;,...]): w5500.mjs's settings.</summary>
public sealed record W5500Settings(IReadOnlyDictionary<int, int> Maps, double Lease, bool Taken, bool Any,
    IReadOnlyList<(double At, string What)> Events);

/// <summary>
/// A simulated WIZnet W5500 Ethernet chip on an SPI bus, on a small network whose other end is this PC, as
/// tools/rp2040-sim/devices/w5500.mjs models it: the sockets of the program under test are real sockets of the PC's
/// (<see cref="PcSockets"/>), so it talks to servers and clients that run on the PC.
/// <code>
/// --spi &lt;bus&gt;=w5500@&lt;cs&gt;[,&lt;reset&gt;][=&lt;word&gt;[@&lt;ms&gt;ms],...]
/// </code>
/// The network, the same numbers as in Espressif's QEMU: the chip is 10.0.2.15, its router and the PC are 10.0.2.2, the
/// name server is 10.0.2.3. What the program sends to 10.0.2.2 goes to 127.0.0.1 on the PC, on the same port, TCP and UDP;
/// a caller of the program comes from 10.0.2.2. A port the program listens on, and each of its UDP sockets once it has
/// talked to the PC, gets a free port of 127.0.0.1, which is printed. Nothing else of the PC or its network can be reached,
/// nor reaches the program. DHCP (10.0.2.2) and DNS (10.0.2.3) are the model's own: pc.test is 10.0.2.2, www.pc.test an
/// alias of it, and no other name exists. The words, separated by commas:
/// <code>
/// 80:8080              port 80 of the program is port 8080 of the PC, not a free one (UDP too)
/// lease:20             an address is lent for 20 seconds, not an hour
/// nodhcp, dhcp         the DHCP server is silent, or answers (it does unless a word says otherwise)
/// taken                another device has 10.0.2.15: the server offers 10.0.2.16 after a DHCPDECLINE
/// unplug, plug         the cable out and in (in at the start)
/// restart              the chip loses its supply for a moment: all its registers as after power-up
/// any                  any address is reached as it is, from the PC's own network, and what the program listens on is
///                      open to it
/// </code>
/// nodhcp, dhcp, unplug, plug and restart may have a time: unplug@2000ms. The chip is written from WIZnet's W5500 datasheet
/// 1.1.0 and its application notes on TCP and UDP. What the datasheet forbids is printed as "W5500 misuse: ...", once
/// each. Time: the program's milliseconds are the simulator's, the PC's servers live in real ones. While a socket is open
/// the model does not let the simulated time run ahead of the real time: it waits, inside an SPI transfer, for what the PC
/// has to say. Runs that reach the PC's sockets do not repeat exactly.
/// </summary>
public sealed partial class W5500 : ISpiDevice
{
    private const uint Chip = 0x0A00020F, Pc = 0x0A000202, Names = 0x0A000203, Mask = 0xFFFFFF00, Broadcast = 0xFFFFFFFF;
    private const int CommonSize = 0x3A, SocketSize = 0x30, Buffer = 2048;
    private const int Shar = 0x09, Sipr = 0x0F, Subr = 0x05, Gar = 0x01, Rtr = 0x19, Rcr = 0x1B, Phycfgr = 0x2E, Versionr = 0x39;
    private const int Open = 0x01, Listen = 0x02, ConnectCommand = 0x04, Discon = 0x08, Close = 0x10, Send = 0x20, Recv = 0x40;
    private const int Con = 0x01, Disconnected = 0x02, Received = 0x04, Timeout = 0x08, SendOk = 0x10;
    private const int Closed = 0x00, Init = 0x13, Listening = 0x14, SynSent = 0x15, Established = 0x17, FinWait = 0x18,
        CloseWait = 0x1C, LastAck = 0x1D, Udp = 0x22;
    private const double CommandNanos = 2000; // until a command is carried out: a guess, the datasheet has no number

    private static readonly Dictionary<string, (uint? Address, string? Alias)> Hosts = new(StringComparer.Ordinal)
    {
        ["pc.test"] = (Pc, null),
        ["www.pc.test"] = (null, "pc.test"),
    };

    private readonly W5500Settings _settings;
    private readonly (GpioPort Port, int Bit)? _reset;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly Socket[] _sockets = [.. Enumerable.Range(0, 8).Select(number => new Socket(number))];
    private readonly byte[] _common = new byte[CommonSize];
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);
    private readonly HashSet<int> _servers = []; // the program's TCP ports
    private readonly HashSet<int> _udp = []; // and its UDP ports that talked to the PC
    private readonly Dictionary<string, Socket> _owners = new(StringComparer.Ordinal); // the PC's socket -> the chip's
    private readonly Stopwatch _real = Stopwatch.StartNew();
    private bool _link = true;
    private bool _dhcp = true;
    private uint _offer = Chip;
    private PcSockets? _pc; // the PC's sockets, once the program needs one
    private int _ids;
    private (double Simulated, double Real)? _lead; // where simulated and real time were last the same
    private string _shown = "";
    private int _at;
    private int _pointer;
    private int _control;

    public W5500(W5500Settings settings, (GpioPort Port, int Bit)? reset, SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(report);
        _settings = settings;
        _reset = reset;
        _chip = chip;
        _log = text => report($"W5500 {text}");
        PowerOn();
        Deselect();
        foreach (var (at, what) in settings.Events)
        {
            if (at == 0)
            {
                Happen(what);
            }
            else
            {
                chip.CreateAlarm(() =>
                {
                    _log($"event: {what}");
                    Happen(what);
                }).Schedule(at);
            }
        }
    }

    public string Name => "W5500";

    /// <summary>The option's words, as w5500.mjs's parseW5500 takes them; null when one is not valid (none: no words).</summary>
    public static W5500Settings? ParseWords(string? text)
    {
        var maps = new Dictionary<int, int>();
        var lease = 3600.0;
        var taken = false;
        var any = false;
        var events = new List<(double At, string What)>();
        foreach (var word in string.IsNullOrEmpty(text) ? [] : text.Split(','))
        {
            var timed = TimedPattern().Match(word);
            var map = MapPattern().Match(word);
            var leased = LeasePattern().Match(word);
            if (timed.Success)
            {
                events.Add((timed.Groups[2].Success ? double.Parse(timed.Groups[2].Value, CultureInfo.InvariantCulture) * 1e6 : 0,
                    timed.Groups[1].Value));
            }
            else if (map.Success && Port(map.Groups[1].Value) && Port(map.Groups[2].Value))
            {
                maps[(int)Number(map.Groups[1].Value)] = (int)Number(map.Groups[2].Value);
            }
            else if (leased.Success && Number(leased.Groups[1].Value) is >= 1 and <= 0xFFFFFFFF)
            {
                lease = Number(leased.Groups[1].Value);
            }
            else if (word is "taken")
            {
                taken = true;
            }
            else if (word is "any")
            {
                any = true;
            }
            else
            {
                return null;
            }
        }

        return new W5500Settings(maps, lease, taken, any, events);

        static double Number(string digits) => double.Parse(digits, CultureInfo.InvariantCulture);
        static bool Port(string digits) => Number(digits) is >= 1 and <= 65535;
    }

    // ---- the chip's supply, its cable and its reset ----

    private void PowerOn()
    {
        foreach (var socket in _sockets)
        {
            Release(socket);
            socket.PowerOn();
        }

        Array.Clear(_common);
        _common[Rtr] = 0x07; // RTR, RCR, PTIMER
        _common[Rtr + 1] = 0xD0;
        _common[Rtr + 2] = 0x08;
        _common[Rtr + 3] = 0x28;
        _common[0x26] = 0xFF; // PMRU
        _common[0x27] = 0xFF;
        _common[Versionr] = 4;
        _shown = "";
    }

    private void Happen(string what)
    {
        switch (what)
        {
            case "unplug":
                _link = false;
                break;
            case "plug":
                _link = true;
                break;
            case "nodhcp":
                _dhcp = false;
                break;
            case "dhcp":
                _dhcp = true;
                break;
            default:
                PowerOn();
                break;
        }
    }

    private void Misuse(string what)
    {
        if (_said.Add(what))
        {
            _log($"misuse: {what}");
        }
    }

    private uint Number(int at) => BinaryPrimitives.ReadUInt32BigEndian(_common.AsSpan(at, 4));

    private uint Address => Number(Sipr);

    // ---- SPI: a 16-bit address, a control byte, the data, until chip select rises (2.2, 2.3) ----

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (_reset is { } reset && !SpiParts.Level(reset))
        {
            return 0; // held in reset
        }

        if (_at == 0)
        {
            ListenToPc();
            if (mode is not 0 and not 3)
            {
                Misuse($"SPI mode {mode}");
            }

            if (hertz > 33_400_000)
            {
                Misuse($"an SPI clock of {hertz} Hz: 33.3 MHz is the fastest that is guaranteed");
            }
        }

        _at++;
        if (_at <= 2)
        {
            _pointer = ((_pointer << 8) | value) & 0xFFFF;
            return (byte)_at;
        }

        if (_at == 3)
        {
            _control = value;
            if ((value & 3) != 0)
            {
                Misuse($"the fixed length mode {value & 3}, with chip select wired");
            }

            return 3;
        }

        var answer = Access(_control >> 3, _pointer, (_control & 4) != 0, value);
        _pointer = (_pointer + 1) & 0xFFFF;
        return (byte)(answer & 0xFF);
    }

    public void Deselect()
    {
        if (_at is > 0 and < 4)
        {
            Misuse($"a frame of {_at} bytes");
        }

        _at = 0;
        _pointer = 0;
        ShowAddress();
    }

    public void Finish() => _pc?.Finish();

    private int Access(int block, int at, bool write, byte value)
    {
        if (block == 0)
        {
            return CommonRegister(at, write, value);
        }

        var socket = _sockets[block >> 2];
        switch (block & 3)
        {
            case 1:
                return SocketRegister(socket, at, write, value);
            case 2:
                if (!write)
                {
                    return socket.Tx[at % Buffer];
                }

                if (((at - socket.Written) & 0xFFFF) >= socket.Room)
                {
                    Misuse($"socket {socket.Number}: transmit memory written that is not free");
                }

                socket.Tx[at % Buffer] = value;
                return 0;
            case 3:
                if (write || ((at - socket.Taken) & 0xFFFF) >= socket.Size)
                {
                    Misuse($"socket {socket.Number}: receive memory {(write ? "written" : "read past what has come")}");
                }

                return socket.Rx[at % Buffer];
            default:
                Misuse($"the reserved block {block}");
                return 0;
        }
    }

    private int CommonRegister(int at, bool write, byte value)
    {
        if (at >= CommonSize)
        {
            Misuse($"the common register {at}");
            return 0;
        }

        if (!write)
        {
            return at == Phycfgr ? 0xB8 | (_link ? 7 : 0) : _common[at];
        }

        if (at == 0 && (value & 0x80) != 0)
        {
            PowerOn();
            _log("reset");
        }
        else if (at == Versionr || at is >= 0x28 and < 0x2E)
        {
            Misuse($"the read-only common register {at} written");
        }
        else
        {
            _common[at] = value;
        }

        return 0;
    }

    // the chip's addresses, a line when they have changed (a frame at a time, so that no half of one is shown)
    private void ShowAddress()
    {
        var hardware = _common.AsSpan(Shar, 6);
        var text = $"{Mac(hardware)} is {Dotted(Address)}, mask {Dotted(Number(Subr))}, router {Dotted(Number(Gar))}";
        if (text != _shown)
        {
            if (hardware.ContainsAnyExcept((byte)0))
            {
                _log(text);
            }

            _shown = text;
        }
    }

    private int SocketRegister(Socket socket, int at, bool write, byte value)
    {
        if (at >= SocketSize)
        {
            Misuse($"the socket register {at}");
            return 0;
        }

        if (!write)
        {
            int? half = (at & ~1) switch
            {
                0x20 => socket.Room,
                0x22 => socket.Sent,
                0x24 => socket.Written,
                0x26 => socket.Size,
                0x28 => socket.Read,
                0x2A => socket.Filled,
                _ => null,
            };
            return at == 1 ? socket.Command : at == 2 ? socket.Interrupts : at == 3 ? socket.Status
                : half is { } word ? ((at & 1) != 0 ? word & 0xFF : word >> 8) : socket.Registers[at];
        }

        int Merge(int old) => (at & 1) != 0 ? (old & 0xFF00) | value : (old & 0xFF) | (value << 8);
        if (at == 1)
        {
            if (socket.Command != 0)
            {
                Misuse($"socket {socket.Number}: a command before the last was taken");
            }

            socket.Command = value;
            _chip.CreateAlarm(() =>
            {
                socket.Command = 0;
                Execute(socket, value);
            }).Schedule(CommandNanos);
        }
        else if (at == 2)
        {
            socket.Interrupts &= ~value;
        }
        else if (at is 0x24 or 0x25)
        {
            if (socket.Sending)
            {
                Misuse($"socket {socket.Number}: Sn_TX_WR written while it sends");
            }

            socket.Written = Merge(socket.Written);
        }
        else if (at is 0x28 or 0x29)
        {
            socket.Read = Merge(socket.Read);
        }
        else if (at == 3 || at is >= 0x20 and < 0x2C)
        {
            Misuse($"socket {socket.Number}: the read-only register {at} written");
        }
        else
        {
            if (at is 0 or 4 or 5 && socket.Status != Closed)
            {
                Misuse($"socket {socket.Number}: its mode or port written while it is open");
            }

            if (at is >= 0x0C and < 0x12 && socket.Sending)
            {
                Misuse($"socket {socket.Number}: its destination written while it sends");
            }

            socket.Registers[at] = value;
        }

        return 0;
    }

    // ---- the commands (4.2, Sn_CR) ----

    private void Execute(Socket socket, int command)
    {
        void Wrong() => Misuse($"socket {socket.Number}: command {command} in state {socket.Status}");
        var connected = socket.Status is Established or CloseWait;
        switch (command)
        {
            case Open:
            {
                if (socket.Status != Closed)
                {
                    Wrong();
                }

                Release(socket);
                var protocol = socket.Registers[0] & 0x0F;
                socket.Status = protocol == 1 ? Init : protocol == 2 ? Udp : Closed;
                break;
            }

            case Listen:
                if (socket.Status != Init)
                {
                    Wrong();
                    break;
                }

                socket.Status = Listening;
                Serve(socket.Port);
                break;
            case ConnectCommand:
                if (socket.Status != Init)
                {
                    Wrong();
                    break;
                }

                Connect(socket);
                break;
            case Discon:
                if (!connected)
                {
                    Wrong();
                    break;
                }

                if (socket.Sending || socket.Sent != socket.Written)
                {
                    Misuse($"socket {socket.Number}: DISCON with bytes that are not sent");
                }

                socket.Status = socket.Status == CloseWait ? LastAck : FinWait;
                _pc!.End(socket.Id);
                break;
            case Close:
                Release(socket);
                socket.Status = Closed;
                break;
            case Send:
                if (socket.Sending)
                {
                    Misuse($"socket {socket.Number}: SEND before the last has ended");
                }
                else if (socket.Status == Udp)
                {
                    SendDatagram(socket);
                }
                else if (connected)
                {
                    var bytes = socket.Outgoing();
                    socket.Sending = true;
                    _log($"socket {socket.Number} sends {bytes.Length} bytes");
                    _pc!.Write(socket.Id, bytes);
                }
                else
                {
                    Wrong();
                }

                break;
            case Recv:
                if (((socket.Read - socket.Taken) & 0xFFFF) > socket.Size)
                {
                    Misuse($"socket {socket.Number}: RECV past what has come");
                }

                socket.Taken = socket.Read;
                Fill(socket);
                break;
            default:
                Wrong();
                break;
        }
    }

    // ends what is behind a socket, at once
    private void Release(Socket socket)
    {
        if (socket.Id is { } id)
        {
            _owners.Remove(id);
            _pc!.Drop(id);
        }

        socket.Clear();
    }

    // after a time of the chip's, unless the socket has become another's
    private void Later(Socket socket, double nanoseconds, Action action)
    {
        var epoch = socket.Epoch;
        _chip.CreateAlarm(() =>
        {
            if (socket.Epoch == epoch)
            {
                action();
            }
        }).Schedule(nanoseconds);
    }

    // Who answers for an address (ARP), or for the router's when it is outside the network: "pc", "names", "outside" (with
    // the word any), "nobody", "another", or null for nobody at all.
    private string? WhoHas(uint address)
    {
        var inside = ((address ^ Address) & Number(Subr)) == 0;
        if (!_link || (!inside && Number(Gar) != Pc))
        {
            return null;
        }

        return address == Pc ? "pc" : address == Names ? "names" : !inside ? (_settings.Any ? "outside" : "nobody")
            : _settings.Taken && address == Chip && Address != Chip ? "another" : null;
    }

    // nobody answered: RCR + 1 requests, RTR apart (4.1, ARPTO); or, for TCP, segments sent again and again (TCPTO)
    private double ArpNanos => ((_common[Rtr] << 8) | _common[Rtr + 1]) * 1e5 * (_common[Rcr] + 1);

    private double TcpNanos
    {
        get
        {
            var total = 0.0;
            for (int n = 0, time = (_common[Rtr] << 8) | _common[Rtr + 1]; n <= _common[Rcr]; n++)
            {
                total += time;
                time = time * 2 > 65535 ? time : time * 2;
            }

            return total * 1e5;
        }
    }

    private void TimeOut(Socket socket, double nanoseconds, string what) => Later(socket, nanoseconds, () =>
    {
        _log($"socket {socket.Number}: nobody answered for {what}");
        socket.Interrupts |= Timeout;
        socket.Sending = false;
        if (socket.Status != Udp)
        {
            Release(socket);
            socket.Status = Closed;
        }
    });

    // ---- TCP ----

    // the PC's sockets, from the first time the program needs them
    private PcSockets ReachPc() => _pc ??= new PcSockets(_settings.Any);

    private void Own(Socket socket, string id)
    {
        socket.Id = id;
        _owners[id] = socket;
    }

    private void Connect(Socket socket)
    {
        var (peer, peerPort, number) = (socket.Peer, socket.PeerPort, socket.Number);
        var who = WhoHas(peer);
        socket.Status = SynSent;
        _log($"socket {number} connects to {Dotted(peer)}:{peerPort} from port {socket.Port}");
        if (who is "pc" or "outside")
        {
            Own(socket, $"connection{++_ids}");
            ReachPc().Connect(socket.Id!, who == "pc" ? "127.0.0.1" : Dotted(peer), peerPort);
        }
        else
        {
            TimeOut(socket, who is null ? ArpNanos : TcpNanos, Dotted(peer));
        }
    }

    // a port of the program's: one of the PC's for as long as the simulation runs
    private void Serve(int port)
    {
        if (_servers.Add(port))
        {
            ReachPc().Listen($"server{port}", _settings.Maps.TryGetValue(port, out var mapped) ? mapped : 0);
        }
    }

    private static void Establish(Socket socket)
    {
        // the pointers start again with the connection (4.2, Sn_TX_RD, Sn_TX_WR)
        socket.Sent = socket.Written = socket.Acknowledged = socket.Filled = socket.Read = socket.Taken = 0;
        socket.Status = Established;
        socket.Interrupts |= Con;
    }

    // what waits for a socket goes into its memory, as far as there is room; the end comes after it
    private void Fill(Socket socket)
    {
        while (socket.Waiting.Count > 0 && socket.Size < Buffer && _link)
        {
            var bytes = socket.Waiting[0];
            var room = Buffer - socket.Size;
            socket.Put(bytes.AsSpan(0, Math.Min(room, bytes.Length)));
            if (bytes.Length > room)
            {
                socket.Waiting[0] = bytes[room..];
            }
            else
            {
                socket.Waiting.RemoveAt(0);
                _pc!.More(socket.Id);
            }
        }

        if (socket.Ended && socket.Waiting.Count == 0 && socket.Status == Established)
        {
            socket.Status = CloseWait;
            socket.Interrupts |= Disconnected;
        }
    }

    // ---- what the PC's sockets say ----

    private void ListenToPc()
    {
        if (_pc is null)
        {
            return;
        }

        // the simulated time may not be ahead of the real one: what is ahead is waited for, or until a message comes
        var simulated = _chip.Nanoseconds / 1e6;
        var real = _real.Elapsed.TotalMilliseconds;
        _lead ??= (simulated, real);
        var ahead = simulated - _lead.Value.Simulated - (real - _lead.Value.Real);
        if (ahead < 0)
        {
            _lead = (simulated, real);
            ahead = 0;
        }

        for (var message = _pc.Take(ahead > 1 ? ahead : 0); message is not null; message = _pc.Take())
        {
            Told(message);
        }
    }

    private void Told(PcMessage message)
    {
        if (message.Id is not { } id)
        {
            return;
        }

        if (id.StartsWith("server", StringComparison.Ordinal))
        {
            ToldOfServer(int.Parse(id.AsSpan(6), CultureInfo.InvariantCulture), message);
        }
        else if (id.StartsWith("udp", StringComparison.Ordinal))
        {
            ToldOfUdp(int.Parse(id.AsSpan(3), CultureInfo.InvariantCulture), message);
        }
        else if (_owners.TryGetValue(id, out var socket))
        {
            ToldOf(socket, message);
        }
    }

    private void ToldOf(Socket socket, PcMessage message)
    {
        var number = socket.Number;
        switch (message.Kind)
        {
            case "connected":
                _log($"socket {number} connected");
                Establish(socket);
                break;
            case "refused" or "failed":
                _log($"socket {number} {message.Kind}");
                _owners.Remove(socket.Id!);
                socket.Clear();
                socket.Status = Closed;
                break;
            case "written":
                socket.Sent = socket.Acknowledged = socket.Written;
                socket.Sending = false;
                socket.Interrupts |= SendOk;
                break;
            case "data":
                _log($"socket {number} receives {message.Bytes!.Length} bytes");
                socket.Waiting.Add(message.Bytes);
                Fill(socket);
                break;
            case "ended":
                socket.Ended = true;
                Fill(socket);
                break;
            default:
                // over: both ends said so, or the other one broke it off
                _log($"socket {number} {(message.Kind == "reset" ? "is broken off" : "is closed")}");
                _owners.Remove(socket.Id!);
                socket.Id = null;
                socket.Sending = false;
                if (message.Kind == "reset" || socket.Status is FinWait or LastAck)
                {
                    socket.Status = Closed;
                    socket.Interrupts |= Disconnected;
                }

                break;
        }
    }

    private void ToldOfServer(int port, PcMessage message)
    {
        if (message.Kind == "listening")
        {
            _log($"port {port} is {(_settings.Any ? "port" : "127.0.0.1:")}{(_settings.Any ? " " : "")}{message.Port} on the PC");
            return;
        }

        if (message.Kind != "caller")
        {
            _log($"port {port}: the PC gives no port for it ({message.Why})");
            return;
        }

        var socket = _link ? _sockets.FirstOrDefault(one => one.Status == Listening && one.Port == port) : null;
        if (socket is null)
        {
            _log($"port {port}: a caller turned away, nobody listens");
            _pc!.Drop(message.Caller);
            return;
        }

        var seen = message.Address == "127.0.0.1" ? Pc : Ip(message.Address!);
        Own(socket, message.Caller!);
        socket.SetPeer(seen, message.Port);
        _log($"socket {socket.Number} takes a caller on port {port}: {Dotted(seen)}:{message.Port}");
        Establish(socket);
    }

    private void ToldOfUdp(int port, PcMessage message)
    {
        if (message.Kind == "bound")
        {
            _log($"UDP port {port} is 127.0.0.1:{message.Port} on the PC");
        }
        else
        {
            Arrive(message.Address == "127.0.0.1" ? Pc : Ip(message.Address!), message.Port, port, message.Bytes!);
        }
    }

    // ---- UDP ----

    // a datagram for the program: into the memory of the socket that has the port, with 8 bytes in front (its sender, its
    // length: WIZnet's application note on UDP, "Receiving process"), or lost when there is no room
    private void Arrive(uint from, int port, int to, byte[] bytes)
    {
        var socket = _link ? _sockets.FirstOrDefault(one => one.Status == Udp && one.Port == to) : null;
        if (socket is null || socket.Size + 8 + bytes.Length > Buffer)
        {
            _log($"UDP port {to}: {bytes.Length} bytes from {Dotted(from)}:{port} lost, {(socket is null ? "nobody has it" : "no room")}");
            return;
        }

        socket.Put([(byte)(from >> 24), (byte)(from >> 16), (byte)(from >> 8), (byte)from, (byte)(port >> 8), (byte)port,
            (byte)(bytes.Length >> 8), (byte)bytes.Length]);
        socket.Put(bytes);
    }

    private void SendDatagram(Socket socket)
    {
        var (peer, peerPort, port) = (socket.Peer, socket.PeerPort, socket.Port);
        var bytes = socket.Outgoing();
        if (bytes.Length is 0 or > 1472)
        {
            Misuse($"socket {socket.Number}: a datagram of {bytes.Length} bytes");
        }

        socket.Sending = true;
        var who = peer == Broadcast ? (_link ? "everyone" : null) : WhoHas(peer);
        if (who is null)
        {
            TimeOut(socket, peer == Broadcast ? 1e5 : ArpNanos, Dotted(peer));
            return;
        }

        // the wire's time at 100 Mbit/s, 0.08 us a byte, and a guess at the chip's
        Later(socket, 2e4 + bytes.Length * 200, () =>
        {
            socket.Sent = socket.Acknowledged = socket.Written;
            socket.Sending = false;
            socket.Interrupts |= SendOk;
            if (peerPort == 67 && who is "everyone" or "pc")
            {
                AskedForAddress(bytes, peer);
            }
            else if (peerPort == 53 && who == "names")
            {
                AskedForName(bytes, port);
            }
            else if (who is "pc" or "outside")
            {
                ToPc(port, who == "pc" ? "127.0.0.1" : Dotted(peer), peerPort, bytes);
            }
        });
    }

    private void ToPc(int port, string address, int to, byte[] bytes)
    {
        if (_udp.Add(port))
        {
            ReachPc().OpenUdp($"udp{port}");
        }

        _log($"UDP port {port} sends {bytes.Length} bytes to {address}:{to} on the PC");
        _pc!.Send($"udp{port}", address, to, bytes);
    }

    // ---- the router's DHCP server (RFC 2131, RFC 2132) and the name server (RFC 1035) ----

    private void Answer(uint from, int port, int to, byte[] bytes) =>
        _chip.CreateAlarm(() => Arrive(from, port, to, bytes)).Schedule(1e6);

    private void AskedForAddress(byte[] message, uint to)
    {
        if (message.Length < 240 || message[0] != 1 || BinaryPrimitives.ReadUInt32BigEndian(message.AsSpan(236)) != 0x63825363)
        {
            _log($"DHCP: {message.Length} bytes that are no message");
            return;
        }

        var options = new Dictionary<int, byte[]>();
        for (var at = 240; at < message.Length && message[at] != 255;)
        {
            if (message[at] == 0)
            {
                at++;
            }
            else if (at + 1 >= message.Length)
            {
                options[message[at]] = []; // its length is undefined: the option is empty, and the walk ends (NaN)
                break;
            }
            else
            {
                options[message[at]] = message[Math.Min(at + 2, message.Length)..Math.Min(at + 2 + message[at + 1], message.Length)];
                at += 2 + message[at + 1];
            }
        }

        int? kind = options.TryGetValue(53, out var kinds) && kinds.Length > 0 ? kinds[0] : null;
        // (a requested address shorter than 4 bytes: Node.js's readUInt32BE throws)
        var wanted = options.TryGetValue(50, out var requested)
            ? requested.Length >= 4 ? BinaryPrimitives.ReadUInt32BigEndian(requested) : throw new ArgumentOutOfRangeException(nameof(message),
                "The value of \"offset\" is out of range. It must be >= 0 and <= " + (requested.Length - 4) + ". Received 0")
            : BinaryPrimitives.ReadUInt32BigEndian(message.AsSpan(12));
        var name = kind switch
        {
            1 => "DISCOVER",
            3 => "REQUEST",
            4 => "DECLINE",
            7 => "RELEASE",
            { } other => other.ToString(CultureInfo.InvariantCulture),
            null => "undefined",
        };
        _log($"DHCP {name}{(kind == 1 ? "" : $" {Dotted(wanted)}")} from {Mac(message.AsSpan(28, 6))}" +
            $"{(to == Broadcast ? "" : $", to {Dotted(to)}")}{(_dhcp ? "" : ": no answer")}");
        if (kind == 4)
        {
            _offer = Chip + 1;
        }

        if (!_dhcp || (kind != 1 && kind != 3))
        {
            return;
        }

        var good = kind == 1 || wanted == _offer;
        var reply = new byte[300];
        reply[0] = 2;
        reply[1] = 1;
        reply[2] = 6;
        message.AsSpan(4, 4).CopyTo(reply.AsSpan(4));
        message.AsSpan(10, 6).CopyTo(reply.AsSpan(10));
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(16), good ? _offer : 0);
        message.AsSpan(28, 16).CopyTo(reply.AsSpan(28));
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(236), 0x63825363);
        var lease = (uint)_settings.Lease;
        byte[] options2 =
        [
            53, 1, (byte)(kind == 1 ? 2 : good ? 5 : 6), 54, 4, .. Bytes(Pc),
            .. good ? [51, 4, .. Bytes(lease), 1, 4, .. Bytes(Mask), 3, 4, .. Bytes(Pc), 6, 4, .. Bytes(Names)] : Array.Empty<byte>(),
            255,
        ];
        options2.CopyTo(reply, 240);
        _log($"DHCP {(kind == 1 ? "OFFER" : good ? "ACK" : "NAK")} {(good ? $"{Dotted(_offer)} for {JsText.Number(_settings.Lease)} s" : "")}".TrimEnd());
        Answer(Pc, 67, 68, reply);

        static byte[] Bytes(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
    }

    private void AskedForName(byte[] message, int port)
    {
        var labels = new List<string>();
        var at = 12;
        while (at < message.Length && message[at] > 0)
        {
            var start = Math.Min(at + 1, message.Length);
            labels.Add(Encoding.Latin1.GetString(message, start, Math.Min(at + 1 + message[at], message.Length) - start));
            at += 1 + message[at];
        }

        var name = string.Join('.', labels).ToLowerInvariant();
        var end = at + 5;
        var records = new List<byte[]>();
        var owner = name;
        for (; Hosts.TryGetValue(owner, out var host) && host.Alias is { } alias; owner = alias)
        {
            var data = alias.Split('.').SelectMany(label => (byte[])[(byte)label.Length, .. Encoding.Latin1.GetBytes(label)]).Append((byte)0).ToArray();
            records.Add([0xC0, 12, 0, 5, 0, 1, 0, 0, 0, 60, 0, (byte)data.Length, .. data]);
        }

        uint? found = Hosts.TryGetValue(owner, out var named) ? named.Address : null;
        if (found is { } address)
        {
            // the record's name: the question's, or the alias's data, which starts 12 bytes into the record before
            var pointer = records.Count == 0 ? 12 : end + 12;
            records.Add([(byte)(0xC0 | (pointer >> 8)), (byte)pointer, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, (byte)(address >> 24),
                (byte)(address >> 16), (byte)(address >> 8), (byte)address]);
        }

        byte[] reply = [.. message.AsSpan(0, Math.Min(end, message.Length)), .. records.SelectMany(record => record)];
        if (reply.Length < 8)
        {
            // Node.js's writeUInt16BE throws past the buffer's end
            throw new ArgumentOutOfRangeException(nameof(message), "Attempt to access memory outside buffer bounds");
        }

        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2), (ushort)(found is null ? 0x8183 : 0x8180));
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(6), (ushort)records.Count);
        _log($"DNS {name}: {(found is { } shown ? Dotted(shown) : "no such name")}");
        Answer(Names, 53, port, reply);
    }

    private static uint Ip(string text) => text.Split('.').Aggregate(0u, (value, part) => value * 256 + uint.Parse(part, CultureInfo.InvariantCulture));

    private static string Dotted(uint address) => $"{address >> 24}.{(address >> 16) & 0xFF}.{(address >> 8) & 0xFF}.{address & 0xFF}";

    private static string Mac(ReadOnlySpan<byte> bytes)
    {
        var parts = new string[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            parts[i] = JsText.Hex(bytes[i]);
        }

        return string.Join(':', parts);
    }

    [GeneratedRegex(@"^(nodhcp|dhcp|unplug|plug|restart)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z")]
    private static partial Regex TimedPattern();

    [GeneratedRegex(@"^([0-9]+):([0-9]+)\z")]
    private static partial Regex MapPattern();

    [GeneratedRegex(@"^lease:([0-9]+)\z")]
    private static partial Regex LeasePattern();

    /// <summary>One of the chip's eight sockets: its registers, its memory, and the PC's socket behind it (<see cref="Id"/>).</summary>
    private sealed class Socket
    {
        public Socket(int number)
        {
            Number = number;
            PowerOn();
        }

        public int Number { get; }

        public byte[] Registers { get; private set; } = [];

        public byte[] Tx { get; private set; } = [];

        public byte[] Rx { get; private set; } = [];

        /// <summary>What Sn_CR shows.</summary>
        public int Command { get; set; }

        public int Interrupts { get; set; }

        public int Status { get; set; }

        // the pointers, 16 bits
        public int Sent { get; set; }

        public int Written { get; set; }

        public int Acknowledged { get; set; }

        public int Filled { get; set; }

        public int Read { get; set; }

        public int Taken { get; set; }

        public bool Sending { get; set; }

        public string? Id { get; set; }

        public List<byte[]> Waiting { get; private set; } = [];

        public bool Ended { get; set; }

        public int Epoch { get; private set; }

        public int Port => Word(0x04);

        public uint Peer => ((uint)Word(0x0C) << 16) | (uint)Word(0x0E);

        public int PeerPort => Word(0x10);

        /// <summary>Sn_RX_RSR.</summary>
        public int Size => (Filled - Taken) & 0xFFFF;

        /// <summary>Sn_TX_FSR.</summary>
        public int Room => Buffer - ((Written - Acknowledged) & 0xFFFF);

        public void PowerOn()
        {
            Registers = new byte[SocketSize];
            Array.Fill(Registers, (byte)0xFF, 0x06, 6); // Sn_DHAR
            Registers[0x16] = 0x80; // Sn_TTL
            Registers[0x1E] = Registers[0x1F] = 2; // Sn_RXBUF_SIZE, Sn_TXBUF_SIZE
            Registers[0x2C] = 0xFF; // Sn_IMR
            Registers[0x2D] = 0x40; // Sn_FRAG
            Tx = new byte[Buffer];
            Rx = new byte[Buffer];
            Command = 0;
            Interrupts = 0;
            Status = Closed;
            Clear();
        }

        public void Clear()
        {
            Sent = Written = Acknowledged = Filled = Read = Taken = 0;
            Sending = false;
            Id = null;
            Waiting = [];
            Ended = false;
            Epoch++;
        }

        public void SetPeer(uint address, int port)
        {
            Registers[0x0C] = (byte)(address >> 24);
            Registers[0x0D] = (byte)(address >> 16);
            Registers[0x0E] = (byte)(address >> 8);
            Registers[0x0F] = (byte)address;
            Registers[0x10] = (byte)(port >> 8);
            Registers[0x11] = (byte)port;
        }

        public void Put(ReadOnlySpan<byte> bytes)
        {
            foreach (var value in bytes)
            {
                Rx[Filled % Buffer] = value;
                Filled = (Filled + 1) & 0xFFFF;
            }

            Interrupts |= Received;
        }

        // the bytes between what was sent and what was written
        public byte[] Outgoing()
        {
            var bytes = new byte[(Written - Sent) & 0xFFFF];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Tx[(Sent + i) % Buffer];
            }

            return bytes;
        }

        private int Word(int at) => (Registers[at] << 8) | Registers[at + 1];
    }
}
