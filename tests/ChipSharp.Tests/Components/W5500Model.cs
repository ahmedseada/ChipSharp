extern alias clocked;

using clocked::ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A register-level model of the W5500 for <see cref="W5500LogicTests"/>, from WIZnet's datasheet (version 1.1.0): SPI frames
/// of an address, a control byte and data; the common registers; eight sockets with their commands, states and 2 KB of
/// memory each way. A command is taken after a few reads of Sn_CR, a size may change between the reads of its two bytes, and
/// the memories' pointers start near their wrap now and then, as they may on the chip. What the datasheet forbids is kept in
/// <see cref="Violations"/>. It is wired to a <see cref="Lan"/> of hosts. It shares its reading of the datasheet with the
/// driver, so it shows that the two agree, not that a real chip does.
/// </summary>
internal sealed class W5500Model
{
    private long _resetAt = -1;
    private long _ready;

    public W5500Model(Lan lan)
    {
        Lan = lan;
        Sockets = [.. Enumerable.Range(0, 8).Select(number => new Socket(this, number))];
        PowerOn();
    }

    public Lan Lan { get; }

    public byte[] Common { get; } = new byte[0x3A];

    public Socket[] Sockets { get; }

    /// <summary>What the driver did that the datasheet forbids.</summary>
    public List<string> Violations { get; } = [];

    /// <summary>A chip that is not there leaves MISO at <see cref="Floating"/>.</summary>
    public bool Present { get; set; } = true;

    public byte Floating { get; set; } = 0xFF;

    /// <summary>The cable is in.</summary>
    public bool Link { get; set; } = true;

    /// <summary>A SEND stops after so many bytes; 0: never.</summary>
    public int PartialSend { get; set; }

    public uint Address => Word(0x0F);

    private uint Mask => Word(0x05);

    private uint Gateway => Word(0x01);

    public int RetryTime => Common[0x19] << 8 | Common[0x1A];

    public int RetryCount => Common[0x1B];

    public void PowerOn()
    {
        Array.Clear(Common);
        Common[0x19] = 0x07;                                                    // RTR: 200 ms, in steps of 100 us
        Common[0x1A] = 0xD0;
        Common[0x1B] = 8;                                                       // RCR
        Common[0x39] = 4;                                                       // VERSIONR
        foreach (var socket in Sockets)
        {
            socket.PowerOn();
        }
    }

    public void ResetPin(bool high)
    {
        if (!high)
        {
            _resetAt = TestClock.Microseconds;
            PowerOn();
        }
        else if (_resetAt >= 0)
        {
            Forbidden(TestClock.Microseconds - _resetAt < 500, "RSTn low for less than 500 us");
            _resetAt = -1;
            _ready = TestClock.Microseconds + 1_000;
        }
    }

    /// <summary>One SPI frame, the chip select low around it, at about 10 MHz.</summary>
    public void Frame(Span<byte> bytes)
    {
        Lan.Run(2 + bytes.Length);
        if (!Present || _resetAt >= 0)
        {
            bytes.Fill(Floating);
            return;
        }

        Forbidden(TestClock.Microseconds < _ready, "a frame before the PLL has locked");
        if (bytes.Length < 4)
        {
            Forbidden(true, $"a frame of {bytes.Length} bytes: the data phase has one at least");
            return;
        }

        Forbidden((bytes[2] & 3) != 0, "a frame not in the variable length mode");
        var address = bytes[0] << 8 | bytes[1];
        var block = bytes[2] >> 3;
        var write = (bytes[2] & 4) != 0;
        (bytes[0], bytes[1], bytes[2]) = (1, 2, 3);                             // MISO's in these phases
        for (var i = 3; i < bytes.Length; i++, address = (address + 1) & 0xFFFF)
        {
            var value = Access(block, address, write, bytes[i]);
            bytes[i] = write ? (byte)0x55 : value;
        }
    }

    /// <summary>A UDP datagram arrives for the chip, or for everybody.</summary>
    public void Arrive(uint from, int fromPort, uint to, int toPort, byte[] data)
    {
        var broadcast = to == uint.MaxValue || (Address != 0 && to == (Address | ~Mask));
        if (Link && Present && (broadcast || (to == Address && Address != 0)))
        {
            Sockets.FirstOrDefault(socket => socket.State == 0x22 && socket.Port == toPort)?.PutDatagram(from, fromPort, data);
        }
    }

    /// <summary>A host connects to <paramref name="port"/> of the chip: refused when no socket listens there.</summary>
    public Peer Call(uint from, int fromPort, int port, Action<Peer>? setUp = null)
    {
        var peer = new Peer(Lan, from, fromPort);
        setUp?.Invoke(peer);
        Lan.After(200, () =>
        {
            var socket = Link ? Sockets.FirstOrDefault(s => s.State == 0x14 && s.Port == port) : null;
            if (socket is null)
            {
                peer.Refused = true;
                return;
            }

            socket.Take(peer);
        });
        return peer;
    }

    public void Forbidden(bool did, string what)
    {
        if (did)
        {
            Violations.Add($"at {TestClock.Milliseconds} ms: {what}");
        }
    }

    private uint Word(int at) => (uint)(Common[at] << 24 | Common[at + 1] << 16 | Common[at + 2] << 8 | Common[at + 3]);

    private byte Access(int block, int address, bool write, byte value)
    {
        if (block == 0)
        {
            return AccessCommon(address, write, value);
        }

        if ((block & 3) == 0)
        {
            Forbidden(true, $"the reserved block {block}");
            return 0;
        }

        var socket = Sockets[block >> 2];
        return (block & 3) switch
        {
            1 => socket.Register(address, write, value),
            2 => socket.SendMemory(address, write, value),
            _ => socket.ReceiveMemory(address, write),
        };
    }

    private byte AccessCommon(int address, bool write, byte value)
    {
        if (address >= Common.Length)
        {
            Forbidden(true, $"the common register {address:x}");
            return 0;
        }

        if (!write)
        {
            return address == 0x2E ? (byte)(0xB8 | (Link ? 7 : 0)) : Common[address];
        }

        if (address is 0x39 or (>= 0x28 and <= 0x2D))
        {
            Forbidden(true, $"wrote the read-only register {address:x}");
        }
        else if (address == 0 && (value & 0x80) != 0)
        {
            PowerOn();
        }
        else
        {
            Common[address] = value;
        }

        return 0;
    }

    /// <summary>One of the chip's sockets: Sn_MR, Sn_CR, Sn_IR, Sn_SR and the rest at their datasheet's numbers.</summary>
    internal sealed class Socket(W5500Model chip, int number)
    {
        private const int Size = 2048;
        private const int TakesAfter = 2;                                       // reads of Sn_CR until a command is taken

        private readonly byte[] _registers = new byte[0x30];
        private readonly byte[] _toSend = new byte[Size];
        private readonly byte[] _received = new byte[Size];
        private byte _mode;
        private byte _command;
        private byte _interrupts;
        private int _untilTaken;
        private int _sendRead;
        private int _sendWrite;
        private int _receiveRead;
        private int _receiveReadRegister;
        private int _receiveWrite;
        private bool _sending;
        private Peer? _peer;
        private int _life;                                                      // counts openings: a late event of an old one is dropped
        private int _sizes;

        public byte State { get; private set; }

        public int Port { get; private set; }

        private int Waiting => (_receiveWrite - _receiveRead) & 0xFFFF;

        private int Room => Size - ((_sendWrite - _sendRead) & 0xFFFF);

        private uint PeerAddress => (uint)(_registers[0x0C] << 24 | _registers[0x0D] << 16 | _registers[0x0E] << 8 | _registers[0x0F]);

        private int PeerPort => _registers[0x10] << 8 | _registers[0x11];

        public void PowerOn()
        {
            Array.Clear(_registers);
            _registers.AsSpan(6, 6).Fill(0xFF);
            _registers[0x16] = 0x80;
            _registers[0x1E] = _registers[0x1F] = 2;
            _registers[0x2C] = 0xFF;
            _mode = _command = _interrupts = State = 0;
            Port = _untilTaken = 0;
            Forget(0);
        }

        // the pointers at a start of the chip's choosing, and no peer
        private void Forget(int pointer)
        {
            _sendRead = _sendWrite = _receiveRead = _receiveReadRegister = _receiveWrite = pointer;
            _sending = false;
            _peer = null;
            _life++;
        }

        public byte SendMemory(int address, bool write, byte value)
        {
            if (!write)
            {
                return _toSend[address & (Size - 1)];
            }

            chip.Forbidden(((address - _sendWrite) & 0xFFFF) >= Room, $"socket {number}: wrote over bytes that are not sent yet");
            _toSend[address & (Size - 1)] = value;
            return 0;
        }

        public byte ReceiveMemory(int address, bool write)
        {
            chip.Forbidden(write, "wrote the receive memory");
            chip.Forbidden(((address - _receiveRead) & 0xFFFF) >= Waiting, $"socket {number}: read past what was received");
            return _received[address & (Size - 1)];
        }

        public byte Register(int address, bool write, byte value)
        {
            if (address >= _registers.Length)
            {
                chip.Forbidden(true, $"the socket register {address:x}");
                return 0;
            }

            if (!write)
            {
                return ReadRegister(address);
            }

            WriteRegister(address, value);
            return 0;
        }

        private byte ReadRegister(int address)
        {
            switch (address)
            {
                case 0x00: return _mode;
                case 0x01:
                    if (_untilTaken > 0 && --_untilTaken == 0)
                    {
                        var command = _command;
                        _command = 0;
                        Execute(command);
                    }

                    return _command;
                case 0x02: return _interrupts;
                case 0x03: return State;
                case 0x04: return (byte)(Port >> 8);
                case 0x05: return (byte)Port;
                case 0x20: return (byte)(Torn(Room) >> 8);
                case 0x21: return (byte)Room;
                case 0x22: return (byte)(_sendRead >> 8);
                case 0x23: return (byte)_sendRead;
                case 0x24: return (byte)(_sendWrite >> 8);
                case 0x25: return (byte)_sendWrite;
                case 0x26: return (byte)(Torn(Waiting) >> 8);
                case 0x27: return (byte)Waiting;
                case 0x28: return (byte)(_receiveReadRegister >> 8);
                case 0x29: return (byte)_receiveReadRegister;
                case 0x2A: return (byte)(_receiveWrite >> 8);
                case 0x2B: return (byte)_receiveWrite;
                default: return _registers[address];
            }
        }

        // the high byte of a size that changed before its low one was read: the datasheet has it read until it is the same twice
        private int Torn(int size) => size > 0 && ++_sizes % 7 == 3 ? size ^ 0x0100 : size;

        private void WriteRegister(int address, byte value)
        {
            switch (address)
            {
                case 0x00:
                    chip.Forbidden(State != 0, $"socket {number}: Sn_MR written while it is open");
                    _mode = value;
                    break;
                case 0x01:
                    chip.Forbidden(_untilTaken > 0, $"socket {number}: a command before the last one was taken");
                    (_command, _untilTaken) = (value, TakesAfter);
                    break;
                case 0x02:
                    _interrupts &= (byte)~value;
                    break;
                case 0x04:
                case 0x05:
                    chip.Forbidden(State != 0, $"socket {number}: Sn_PORT written while it is open");
                    Port = address == 0x04 ? value << 8 | (Port & 0xFF) : (Port & 0xFF00) | value;
                    break;
                case >= 0x0C and <= 0x11:
                    chip.Forbidden(_sending, $"socket {number}: its destination changed while it sends");
                    _registers[address] = value;
                    break;
                case 0x24:
                    _sendWrite = value << 8 | (_sendWrite & 0xFF);
                    break;
                case 0x25:
                    chip.Forbidden(_sending, $"socket {number}: Sn_TX_WR moved while it sends");
                    _sendWrite = (_sendWrite & 0xFF00) | value;
                    break;
                case 0x28:
                    _receiveReadRegister = value << 8 | (_receiveReadRegister & 0xFF);
                    break;
                case 0x29:
                    _receiveReadRegister = (_receiveReadRegister & 0xFF00) | value;
                    break;
                case 0x03 or 0x20 or 0x21 or 0x22 or 0x23 or 0x26 or 0x27 or 0x2A or 0x2B:
                    chip.Forbidden(true, $"socket {number}: wrote the read-only register {address:x}");
                    break;
                default:
                    _registers[address] = value;
                    break;
            }
        }

        private void Execute(byte command)
        {
            switch (command)
            {
                case 0x01:                                                      // OPEN
                    chip.Forbidden(State != 0, $"socket {number}: OPEN in the state {State:x}");
                    Forget(chip.Lan.Random.Next(4) == 0 ? 0xFF00 : 0);
                    var opened = (_mode & 15) switch { 1 => (byte)0x13, 2 => (byte)0x22, _ => (byte)0 };
                    chip.Lan.After(5, () => State = opened);
                    break;
                case 0x02 when State == 0x13:                                   // LISTEN
                    State = 0x14;
                    break;
                case 0x04 when State == 0x13:                                   // CONNECT
                    chip.Lan.After(20, Connect);
                    break;
                case 0x08 when State is 0x17 or 0x1C:                           // DISCON
                    Disconnect();
                    break;
                case 0x10:                                                      // CLOSE
                    State = 0;
                    if (_peer is not null)
                    {
                        _peer.Socket = null;
                    }

                    Forget(_sendRead);
                    break;
                case 0x20:                                                      // SEND
                    chip.Forbidden(_sending, $"socket {number}: SEND before the last one has ended");
                    if (State == 0x22)
                    {
                        SendDatagram();
                    }
                    else
                    {
                        chip.Forbidden(State is not (0x17 or 0x1C), $"socket {number}: SEND in the state {State:x}");
                        _sending = true;
                        SendMore();
                    }

                    break;
                case 0x40:                                                      // RECV
                    chip.Forbidden(((_receiveReadRegister - _receiveRead) & 0xFFFF) > Waiting,
                        $"socket {number}: RECV past what was received");
                    _receiveRead = _receiveReadRegister;
                    Feed();
                    break;
                default:
                    chip.Forbidden(true, $"socket {number}: the command {command:x} in the state {State:x}");
                    break;
            }
        }

        private void Disconnect()
        {
            chip.Forbidden(_sending || _sendRead != _sendWrite, $"socket {number}: DISCON with bytes that are not sent");
            var passive = State == 0x1C;
            State = passive ? (byte)0x1D : (byte)0x18;
            var life = _life;
            chip.Lan.After(300, () =>
            {
                if (_peer is not { } peer || life != _life)
                {
                    return;
                }

                peer.FinReceived = true;
                if (passive || !peer.NeverCloses)
                {
                    State = 0;
                    _sending = false;
                    _interrupts |= 2;
                    peer.Socket = null;
                }
            });
        }

        private long ArpTimeout => (long)chip.RetryTime * 100 * (chip.RetryCount + 1);

        // on this network the host itself answers ARP, beyond it the gateway
        private bool IsReachable(uint to)
        {
            var hop = ((to ^ chip.Address) & chip.Mask) == 0 ? to : chip.Gateway;
            return chip.Link && (to == uint.MaxValue || chip.Lan.Hosts.ContainsKey(hop));
        }

        private void Connect()
        {
            State = 0x15;
            var life = _life;
            var (to, port) = (PeerAddress, PeerPort);
            void After(long microseconds, Action action) => chip.Lan.After(microseconds, () =>
            {
                if (life == _life)
                {
                    action();
                }
            });
            void TimeOut()
            {
                State = 0;
                _interrupts |= 8;
            }

            if (!IsReachable(to))
            {
                After(ArpTimeout, TimeOut);
            }
            else if (!chip.Lan.Hosts.TryGetValue(to, out var host) || host.Silent)
            {
                After(31_800_000, TimeOut);                                     // the SYN and its eight repeats
            }
            else
            {
                After(400, () =>
                {
                    if (!host.Tcp.TryGetValue(port, out var accept))
                    {
                        State = 0;                                              // the RST of a port nobody listens on
                        return;
                    }

                    _peer = new Peer(chip.Lan, to, port) { Socket = this };
                    Establish();
                    accept(_peer);
                });
            }
        }

        public void Take(Peer peer)
        {
            State = 0x16;
            _peer = peer;
            peer.Socket = this;
            (_registers[0x0C], _registers[0x0D]) = ((byte)(peer.Address >> 24), (byte)(peer.Address >> 16));
            (_registers[0x0E], _registers[0x0F]) = ((byte)(peer.Address >> 8), (byte)peer.Address);
            (_registers[0x10], _registers[0x11]) = ((byte)(peer.Port >> 8), (byte)peer.Port);
            chip.Lan.After(200, () =>
            {
                if (_peer == peer && State == 0x16)
                {
                    Establish();
                }
            });
        }

        private void Establish()
        {
            State = 0x17;
            _interrupts |= 1;
            _receiveRead = _receiveReadRegister = _receiveWrite = 0;
            _sendRead = _sendWrite = chip.Lan.Random.Next(3) == 0 ? 0xFE00 : 0;
            _peer!.Opened?.Invoke(_peer);
            Feed();
        }

        /// <summary>Sends on: again when the other end's window opens.</summary>
        public void SendMore()
        {
            if (!_sending || _peer is not { } peer)
            {
                return;
            }

            var count = Math.Min(Math.Min((_sendWrite - _sendRead) & 0xFFFF, 1_460), peer.Window);
            count = chip.PartialSend > 0 ? Math.Min(count, chip.PartialSend) : count;
            if ((count == 0 && _sendRead != _sendWrite) || !chip.Link)
            {
                return;                                                         // the window is shut, or the cable out
            }

            var data = Bytes(count);
            peer.Window -= peer.Window == int.MaxValue ? 0 : count;
            var life = _life;
            chip.Lan.After(150 + count, () =>
            {
                if (life != _life || State == 0)
                {
                    return;
                }

                _sendRead = (_sendRead + count) & 0xFFFF;
                peer.Received.AddRange(data);
                peer.DataCame?.Invoke(peer, data);
                if (_sendRead == _sendWrite || chip.PartialSend > 0)
                {
                    _sending = false;
                    _interrupts |= 0x10;
                }
                else
                {
                    SendMore();
                }
            });
        }

        private byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(i => _toSend[(_sendRead + i) & (Size - 1)])];

        private void SendDatagram()
        {
            var data = Bytes((_sendWrite - _sendRead) & 0xFFFF);
            chip.Forbidden(data.Length is 0 or > 1472, $"socket {number}: a datagram of {data.Length} bytes");
            _sending = true;
            var life = _life;
            var (to, toPort, from, fromPort) = (PeerAddress, PeerPort, chip.Address, Port);
            if (!IsReachable(to))
            {
                chip.Lan.After(ArpTimeout, () =>
                {
                    if (life == _life)
                    {
                        _sending = false;
                        _interrupts |= 8;
                    }
                });
                return;
            }

            chip.Lan.After(100 + data.Length, () =>
            {
                if (life != _life)
                {
                    return;
                }

                _sending = false;
                _sendRead = _sendWrite;
                _interrupts |= 0x10;
                foreach (var host in chip.Lan.Hosts.Values.Where(h => to == uint.MaxValue || h.Address == to).ToList())
                {
                    if (host.Udp.TryGetValue(toPort, out var received))
                    {
                        received(new Datagram(chip, from, fromPort, to, toPort, data));
                    }
                }
            });
        }

        /// <summary>A datagram behind the 8 bytes of the chip's own header: address, port, length. None when there is no room.</summary>
        public void PutDatagram(uint from, int port, byte[] data)
        {
            if (Waiting + 8 + data.Length <= Size)
            {
                Put([(byte)(from >> 24), (byte)(from >> 16), (byte)(from >> 8), (byte)from, (byte)(port >> 8), (byte)port,
                    (byte)(data.Length >> 8), (byte)data.Length, .. data]);
            }
        }

        /// <summary>Bytes in the receive memory as they are.</summary>
        public void Put(byte[] bytes)
        {
            foreach (var b in bytes)
            {
                _received[_receiveWrite & (Size - 1)] = b;
                _receiveWrite = (_receiveWrite + 1) & 0xFFFF;
            }

            _interrupts |= 4;
        }

        /// <summary>What the peer has sent goes into the memory as far as there is room, and then its end.</summary>
        public void Feed()
        {
            if (_peer is null || !chip.Link || State is not (0x17 or 0x18))
            {
                return;
            }

            while (_peer.ToChip.Count > 0 && Waiting < Size)
            {
                Put([_peer.ToChip.Dequeue()]);
            }

            if (_peer.HasEnded && _peer.ToChip.Count == 0 && State == 0x17)
            {
                State = 0x1C;
                _interrupts |= 2;
            }
        }

        public void PeerReset()
        {
            if (State is 0x16 or 0x17 or 0x18 or 0x1C)
            {
                State = 0;
                _peer!.Socket = null;
                Forget(_sendRead);
            }
        }

        /// <summary>The chip gave up repeating a segment that nobody acknowledged.</summary>
        public void TimeOut()
        {
            State = 0;
            _sending = false;
            _interrupts |= 8;
            _life++;
        }
    }
}

/// <summary>The driver's SPI device: a <see cref="W5500Model"/>.</summary>
internal readonly struct W5500ModelDevice(W5500Model chip) : ISpiDevice
{
    private readonly W5500Model _chip = chip;

    public void Transfer(Span<byte> bytes) => _chip.Frame(bytes);

    public void Enable(bool high) => _chip.ResetPin(high);

    public void Wait(int microseconds) => _chip.Lan.Run(microseconds);
}

/// <summary>A small network: what happens on it and when, by <see cref="TestClock"/>, and the hosts that are on it.</summary>
internal sealed class Lan
{
    private readonly PriorityQueue<Action, (long, long)> _events = new();
    private long _order;

    public Dictionary<uint, LanHost> Hosts { get; } = [];

    public Random Random { get; } = new(1);

    public static uint Ip(string address) => address.Split('.').Aggregate(0u, (all, part) => all << 8 | uint.Parse(part));

    public LanHost Add(string address)
    {
        var host = new LanHost(this, Ip(address));
        Hosts[host.Address] = host;
        return host;
    }

    public void After(long microseconds, Action action) => _events.Enqueue(action, (TestClock.Microseconds + microseconds, _order++));

    /// <summary>Lets the time pass, and what is due in it happen.</summary>
    public void Run(long microseconds)
    {
        var end = TestClock.Microseconds + microseconds;
        while (_events.TryPeek(out var action, out var at) && at.Item1 <= end)
        {
            _events.Dequeue();
            TestClock.Microseconds = Math.Max(TestClock.Microseconds, at.Item1);
            action();
        }

        TestClock.Microseconds = end;
    }
}

/// <summary>A host on the network: what it does with a datagram to a port, and with a caller.</summary>
internal sealed class LanHost(Lan lan, uint address)
{
    public Lan Lan { get; } = lan;

    public uint Address { get; } = address;

    /// <summary>It answers ARP, and no connection.</summary>
    public bool Silent { get; set; }

    public Dictionary<int, Action<Datagram>> Udp { get; } = [];

    public Dictionary<int, Action<Peer>> Tcp { get; } = [];
}

/// <summary>A UDP datagram the chip sent.</summary>
internal sealed record Datagram(W5500Model Chip, uint From, int FromPort, uint To, int ToPort, byte[] Data)
{
    /// <summary>An answer to it, from where it went unless said otherwise.</summary>
    public void Answer(byte[] data, uint? from = null, int? fromPort = null, long delay = 300, uint? to = null, int? toPort = null) =>
        Chip.Lan.After(delay, () => Chip.Arrive(from ?? To, fromPort ?? ToPort, to ?? From, toPort ?? FromPort, data));
}

/// <summary>The other end of a TCP connection of the chip's.</summary>
internal sealed class Peer(Lan lan, uint address, int port)
{
    public uint Address { get; } = address;

    public int Port { get; } = port;

    public W5500Model.Socket? Socket { get; set; }

    public Queue<byte> ToChip { get; } = new();

    public List<byte> Received { get; } = [];

    public Action<Peer, byte[]>? DataCame { get; set; }

    public Action<Peer>? Opened { get; set; }

    /// <summary>How many bytes it still takes before its window is shut.</summary>
    public int Window { get; set; } = int.MaxValue;

    /// <summary>It keeps its half open after the chip has closed its own.</summary>
    public bool NeverCloses { get; set; }

    public bool HasEnded { get; private set; }

    public bool FinReceived { get; set; }

    public bool Refused { get; set; }

    public void Send(ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            ToChip.Enqueue(b);
        }

        lan.After(200, () => Socket?.Feed());
    }

    public void End()
    {
        HasEnded = true;
        lan.After(200, () => Socket?.Feed());
    }

    public void Reset() => lan.After(100, () => Socket?.PeerReset());

    public void OpenWindow()
    {
        Window = int.MaxValue;
        lan.After(100, () => Socket?.SendMore());
    }
}
