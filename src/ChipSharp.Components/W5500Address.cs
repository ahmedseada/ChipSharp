using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>An address that a DHCP server lent, or is being asked for: where the exchange stands (RFC 2131, figure 5) and its times.</summary>
internal struct DhcpLease
{
    public const byte None = 0;                   // no DHCP: a fixed address, or none
    public const byte Selecting = 1;              // DHCPDISCOVER goes out until a server offers an address
    public const byte Requesting = 2;             // the one offered is asked for
    public const byte Refused = 3;                // another device has it: a pause, then from the start
    public const byte Bound = 4;                  // the address is good; so it is in the two after it
    public const byte Renewing = 5;               // T1 is over: its server is asked for more time
    public const byte Rebinding = 6;              // T2 too: any server is

    public byte State;
    public byte Socket;                           // the number + 1 of the socket an exchange has; 0 between two
    public byte Step;                             // seconds from this state's next message to the one after it: 4, then twice as many
    public uint Identifier;                       // xid
    public uint Server;                           // its server identifier
    public uint Source;                           // the address its offer came from
    public uint Offered;
    public uint Length;                           // in seconds; uint.MaxValue: for ever
    public uint RenewAfter;                       // T1
    public uint RebindAfter;                      // T2
    public uint Age;                              // seconds since the server was asked for it
    public int Counted;                           // Environment.TickCount when Age was right
    public int Sent;                              // when the last message went out
    public int Pause;                             // and the milliseconds from then to the next
}

/// <summary>A datagram in a UDP socket's receive memory, and one that is written into its transmit memory: neither is copied anywhere.</summary>
internal struct W5500Message<TDevice> : INetMessage where TDevice : struct, ISpiDevice
{
    private const int MostReads = 8_192;          // 16 times the longest DNS answer: a message made to be read over and over ends here

    private W5500Bus<TDevice> _chip;
    private readonly byte _block;
    private readonly ushort _data;
    private readonly ushort _room;
    private ushort _reads;

    /// <summary>The datagram of <paramref name="length"/> bytes at <paramref name="data"/>, and one that starts where the socket's next goes.</summary>
    public W5500Message(W5500Bus<TDevice> chip, byte block, ushort data = 0, ushort length = 0)
    {
        _chip = chip;
        _block = block;
        _data = data;
        _room = _chip.Read16(block, W5500Bus<TDevice>.SendWrite);
        Length = length;
    }

    public readonly ushort Length { get; }

    public ushort Written { get; private set; }

    public short At(ushort offset)
    {
        if (offset >= Length || _reads == MostReads)
        {
            return -1;
        }

        _reads++;
        return (byte)_chip.ReadReceived(_block, (ushort)(_data + offset), 1);
    }

    public void Put(byte value) => _chip.WriteSend(_block, (ushort)(_room + Written++), value);
}

/// <content>The chip's address, by DHCP or fixed, and names: what the W5500 does not do itself.</content>
public partial struct W5500Core<TDevice>
{
    private const byte NamePort = 53;             // RFC 1035, 4.2.1
    private const int AskAgain = 2_000;           // a question or its answer may be lost: 2 seconds at least (4.2.1)
    private const byte DiscardPort = 9;           // nobody listens there (RFC 863), or drops what comes
    private const uint HomeMask = 0xFFFFFF00;     // 255.255.255.0, when the server names none that is one

    /// <inheritdoc cref="W5500.Address"/>
    public IpAddress Address => new(_chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SourceAddress));

    /// <inheritdoc cref="W5500.SubnetMask"/>
    public IpAddress SubnetMask => new(_chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SubnetMask));

    /// <inheritdoc cref="W5500.Gateway"/>
    public IpAddress Gateway => new(_chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.GatewayAddress));

    /// <inheritdoc cref="W5500.NameServer"/>
    public readonly IpAddress NameServer => _nameServer;

    /// <inheritdoc cref="W5500.UseAddress"/>
    public bool UseAddress(IpAddress address, IpAddress subnetMask, IpAddress gateway, IpAddress nameServer = default)
    {
        if (address == IpAddress.None)
        {
            return Fail(NetError.Failed);
        }

        if (!IsOpen)
        {
            return Fail(NetError.NoNetwork);
        }

        EndSockets();
        _lease = default;
        _nameServer = nameServer;
        Place(address.Value, subnetMask.Value, gateway.Value);
        return Done();
    }

    /// <inheritdoc cref="W5500.RequestAddress"/>
    public bool RequestAddress(int timeoutMilliseconds = 30_000)
    {
        if (timeoutMilliseconds <= 0)
        {
            return Fail(NetError.Failed);
        }

        if (!IsOpen)
        {
            return Fail(NetError.NoNetwork);
        }

        var start = Environment.TickCount;
        GiveUpAddress();
        while (true)
        {
            Advance();
            if (_lease.State == DhcpLease.Bound)
            {
                return Done();
            }

            if (IsOver(start, timeoutMilliseconds))
            {
                return Fail(IsLinked ? NetError.Timeout : NetError.NoNetwork);
            }
        }
    }

    /// <inheritdoc cref="W5500.KeepAddress"/>
    public bool KeepAddress()
    {
        if (!IsOpen)
        {
            return false;
        }

        if (_lease.State != DhcpLease.None)
        {
            var error = _error;
            Advance();
            _error = error;
        }

        return Address != IpAddress.None;
    }

    /// <inheritdoc cref="W5500.Resolve"/>
    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000)
    {
        _error = NetError.Failed;
        if (timeoutMilliseconds <= 0 || !DnsMessage.IsName(host))
        {
            return IpAddress.None;
        }

        if (IpAddress.TryParse(host, out var address))
        {
            _error = NetError.None;
            return address;
        }

        _error = !IsReady() ? NetError.NoNetwork : NetError.NotSupported;
        if (_error == NetError.NoNetwork || _nameServer == IpAddress.None)
        {
            return IpAddress.None;
        }

        var socket = OpenUdp();                   // on a port of its own each time, which nobody could foresee
        if (socket < 0)
        {
            return IpAddress.None;
        }

        var error = Ask(Block(socket), host, timeoutMilliseconds, out var value);
        Close(socket);
        _error = error;
        return new IpAddress(value);
    }

    /// <summary>
    /// Asks the name server until it answers or the time is over. Only a datagram from its address and port counts, with this
    /// question's identifier and the question itself (RFC 5452, 9.1); any other is dropped, and the wait goes on.
    /// </summary>
    private NetError Ask(byte block, string host, int timeout, out uint address)
    {
        address = 0;
        var start = Environment.TickCount;
        var server = new IpEndPoint(_nameServer, NamePort);
        var identifier = (ushort)_secret.Next();
        for (var left = timeout; left > 0;)
        {
            var question = new W5500Message<TDevice>(_chip, block);
            DnsMessage.Ask(ref question, identifier, host);
            Transmit(block, server, question.Written, left);
            var asked = Environment.TickCount;
            do
            {
                if (Look(block, out var datagram))
                {
                    var answer = new W5500Message<TDevice>(_chip, block, datagram.Data, datagram.Length);
                    var result = datagram.From == server ? DnsMessage.Read(ref answer, identifier, host, out address) : NetError.Timeout;
                    Drop(block, (ushort)(datagram.Data + datagram.Length));
                    _secret.Stir();
                    if (result != NetError.Timeout)
                    {
                        return result;
                    }
                }
                else
                {
                    _chip.Device.Wait(Nap);
                }

                left = NetText.Left(start, timeout);
            }
            while (left > 0 && NetText.Left(asked, AskAgain) > 0);
        }

        return NetError.Timeout;
    }

    // ---- DHCP (RFC 2131) ------------------------------------------------------------------------------------------------

    /// <summary>One step of the client: the times that are over, the messages that came, the one that is due. It does not wait for an answer.</summary>
    private void Advance()
    {
        CountAge();
        if (_lease.Socket != 0)
        {
            TakeReplies();
        }

        var since = (uint)(Environment.TickCount - _lease.Sent);
        if (_lease.State != DhcpLease.Bound && since >= (uint)_lease.Pause)
        {
            if (_lease.State == DhcpLease.Refused || (_lease.State == DhcpLease.Requesting && _lease.Step == 32))
            {
                Begin(DhcpLease.Selecting);       // the pause is over, or the server that offered has gone
            }

            if (IsLinked)
            {
                Request();
            }
        }
        else if (_lease.State >= DhcpLease.Bound && since > 10_000)
        {
            EndExchange();                        // no answer: the program may have the socket until the next try
        }
    }

    /// <summary>The seconds since the server gave the address, and what they mean (4.4.5).</summary>
    private void CountAge()
    {
        if (_lease.State < DhcpLease.Bound || _lease.Length == uint.MaxValue)
        {
            return;
        }

        // whole seconds are counted off, so that the 32 bits of milliseconds may start again (every 49.7 days)
        var seconds = (uint)(Environment.TickCount - _lease.Counted) / 1000;
        _lease.Counted += (int)(seconds * 1000);
        _lease.Age += seconds;
        if (_lease.Age >= _lease.Length)
        {
            GiveUpAddress();
        }
        else if (_lease.Age >= _lease.RebindAfter)
        {
            if (_lease.State != DhcpLease.Rebinding)
            {
                Begin(DhcpLease.Rebinding);
            }
        }
        else if (_lease.Age >= _lease.RenewAfter && _lease.State == DhcpLease.Bound)
        {
            Begin(DhcpLease.Renewing);
        }
    }

    /// <summary>Goes to a state whose first message is due at once, under a new identifier.</summary>
    private void Begin(byte state)
    {
        _lease.State = state;
        _lease.Step = 4;
        _lease.Pause = 0;
        _lease.Identifier = _secret.Next();
    }

    /// <summary>Sends the message of the state it is in, and works out when it goes again if nobody answers.</summary>
    private void Request()
    {
        if (_lease.Socket == 0)
        {
            var socket = Take(Datagrams, DhcpMessage.ClientPort);
            if (socket < 0)
            {
                return;                           // every socket is the program's: at the next call
            }

            _lease.Socket = (byte)(socket + 1);
        }

        _lease.Sent = Environment.TickCount;
        var requesting = _lease.State == DhcpLease.Requesting;
        SendMessage(_lease.State == DhcpLease.Selecting ? DhcpMessage.Discover : DhcpMessage.Request,
            requesting ? _lease.Offered : 0, requesting ? _lease.Server : 0,
            _lease.State == DhcpLease.Renewing ? _lease.Server : IpAddress.Broadcast.Value);
        if (_lease.State >= DhcpLease.Bound)
        {
            // half of what is left until T2, or of the address's time; at least a minute (4.4.5)
            var left = ((_lease.State == DhcpLease.Renewing ? _lease.RebindAfter : _lease.Length) - _lease.Age) / 2;
            _lease.Pause = (int)Math.Min(Math.Max(left, 60), 1_000_000) * 1000;
        }
        else
        {
            // 4 seconds, twice as long each time up to 64, each a second more or less (4.1)
            _lease.Pause = _lease.Step * 1_000 - 1_024 + ((int)_secret.Next() & 2_047);
            if (_lease.Step < 64)
            {
                _lease.Step *= 2;
            }
        }
    }

    private void SendMessage(byte kind, uint requested, uint server, uint to)
    {
        var block = Block(_lease.Socket - 1);
        var message = new W5500Message<TDevice>(_chip, block);
        DhcpMessage.Write(ref message, kind, _lease.Identifier, MacStart, MacEnd, Address.Value, requested, server);
        Transmit(block, new IpEndPoint(new IpAddress(to), DhcpMessage.ServerPort), message.Written, SendLimit);
    }

    /// <summary>
    /// The messages that came: only one from a server's port, with this exchange's identifier and this chip's hardware address
    /// is looked at. A few at a time, so that a flood of others does not hold the program.
    /// </summary>
    private void TakeReplies()
    {
        for (byte i = 0; i < 4 && _lease.Socket != 0; i++)
        {
            var block = Block(_lease.Socket - 1);
            if (!Look(block, out var datagram))
            {
                return;
            }

            var message = new W5500Message<TDevice>(_chip, block, datagram.Data, datagram.Length);
            var ours = DhcpMessage.Read(ref message, _lease.Identifier, MacStart, MacEnd, out var reply)
                && datagram.From.Port == DhcpMessage.ServerPort;
            Drop(block, (ushort)(datagram.Data + datagram.Length));
            _secret.Stir();
            if (ours)
            {
                Take(reply, datagram.From.Address.Value);
            }
        }
    }

    /// <summary>
    /// What a server said, by the state it is said in. The answer to a request counts from the server that was asked: the one
    /// whose offer was taken, by its identifier and the address it came from; when renewing, the address asked; when
    /// rebinding, any.
    /// </summary>
    private void Take(in DhcpReply reply, uint source)
    {
        var state = _lease.State;
        if (state == DhcpLease.Selecting)
        {
            if (reply.Kind == DhcpMessage.Offer && reply.Options[DhcpReply.Server] != 0 && IsHost(reply.Address))
            {
                _lease.Offered = reply.Address;
                _lease.Server = reply.Options[DhcpReply.Server];
                _lease.Source = source;
                _lease.State = DhcpLease.Requesting;                    // with the offer's identifier (4.4.1)
                _lease.Step = 4;
                _lease.Pause = 0;
            }

            return;
        }

        if (state is DhcpLease.Refused or DhcpLease.Bound
            || (state == DhcpLease.Requesting && (reply.Options[DhcpReply.Server] != _lease.Server || source != _lease.Source))
            || (state == DhcpLease.Renewing && source != _lease.Server))
        {
            return;
        }

        if (reply.Kind == DhcpMessage.Refuse)
        {
            GiveUpAddress();                      // from the start (3.1, 4.4.5), but not as fast as a server that always refuses
            _lease.Sent = Environment.TickCount;
            _lease.Pause = 2_000;
        }
        else if (reply.Kind == DhcpMessage.Acknowledge && reply.Options[DhcpReply.Lease] != 0
            && (state == DhcpLease.Requesting ? reply.Address == _lease.Offered : IsHost(reply.Address)))
        {
            if (state == DhcpLease.Requesting && IsTaken(reply.Address))
            {
                // 4.4.1: the server is told, and asked for another no sooner than after 10 seconds (3.1)
                SendMessage(DhcpMessage.Decline, reply.Address, _lease.Server, IpAddress.Broadcast.Value);
                EndExchange();
                Begin(DhcpLease.Refused);
                _lease.Sent = Environment.TickCount;
                _lease.Pause = 10_000;
            }
            else
            {
                Settle(reply);
            }
        }
    }

    /// <summary>The address is the chip's: its registers and its times. What a renewal does not say stays as it was.</summary>
    private void Settle(in DhcpReply reply)
    {
        EndExchange();
        if (Address.Value != reply.Address)
        {
            EndSockets();                         // they are the address's before (4.4.5)
        }

        // ones, then zeros
        var mask = reply.Options[DhcpReply.Mask];
        var gateway = reply.Options[DhcpReply.Router];
        Place(reply.Address, mask != 0 && (~mask & (~mask + 1)) == 0 ? mask : HomeMask, gateway != 0 ? gateway : Gateway.Value);
        if (reply.Options[DhcpReply.NameServer] != 0)
        {
            _nameServer = new IpAddress(reply.Options[DhcpReply.NameServer]);
        }

        if (reply.Options[DhcpReply.Server] != 0)
        {
            _lease.Server = reply.Options[DhcpReply.Server];
        }

        // T1 before T2 before the end, or the usual parts of the time: a half and seven eighths (4.4.5)
        var length = reply.Options[DhcpReply.Lease];
        var rebind = reply.Options[DhcpReply.RebindAfter];
        if (rebind == 0 || rebind >= length)
        {
            rebind = length - length / 8;
        }

        var renew = reply.Options[DhcpReply.RenewAfter];
        if (renew == 0 || renew >= rebind)
        {
            renew = Math.Min((length + 1) / 2, rebind);                 // (never 0: that would ask without a pause)
        }

        _lease.Length = length;
        _lease.RebindAfter = rebind;
        _lease.RenewAfter = renew;

        // its time runs from when it was asked for
        _lease.Age = 0;
        _lease.Counted = _lease.Sent;
        _lease.State = DhcpLease.Bound;
    }

    /// <summary>
    /// Whether another device answers for <paramref name="address"/>: a datagram to it makes the chip, which has no address
    /// yet, ask who has it (ARP) with a sender's address of 0, as RFC 2131, 4.4.1 wants it asked. It is asked twice in 0.4 s;
    /// the datagram goes only to one that is there, to a port where nobody listens.
    /// </summary>
    private bool IsTaken(uint address)
    {
        var block = Block(_lease.Socket - 1);
        var retries = _chip.Read(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.RetryCount);
        _chip.Write(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.RetryCount, 1);
        _chip.WriteSend(block, _chip.Read16(block, W5500Bus<TDevice>.SendWrite), 0);
        var taken = Transmit(block, new IpEndPoint(new IpAddress(address), DiscardPort), 1, SendLimit);
        _chip.Write(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.RetryCount, retries);
        return taken;
    }

    /// <summary>An address a device can have: not 0, not this device itself (127), no group and nothing above (RFC 1122, 3.2.1.3).</summary>
    private static bool IsHost(uint address) => address >> 24 is not (0 or 127 or >= 224);

    /// <summary>No address, no sockets on it, and another one is asked for.</summary>
    private void GiveUpAddress()
    {
        EndExchange();
        EndSockets();
        _nameServer = IpAddress.None;
        Place(0, 0, 0);
        Begin(DhcpLease.Selecting);
    }

    /// <summary>The chip's hardware address: its first two bytes, and the other four.</summary>
    private ushort MacStart => _chip.Read16(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.HardwareAddress);

    private uint MacEnd => _chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.HardwareAddress + 2);

    private void Place(uint address, uint mask, uint gateway)
    {
        _chip.Write32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.GatewayAddress, gateway);
        _chip.Write32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SubnetMask, mask);
        _chip.Write32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SourceAddress, address);
    }

    /// <summary>Gives the exchange's socket back.</summary>
    private void EndExchange()
    {
        if (_lease.Socket != 0)
        {
            var socket = _lease.Socket - 1;
            _lease.Socket = 0;
            Close(socket);
        }
    }

    /// <summary>Ends every connection and every UDP socket: the program finds them so, and closes them. A listener's next Accept has it listen again.</summary>
    private void EndSockets()
    {
        for (byte i = 0; i < Count; i++)
        {
            if ((_sockets[i] & Kinds) != 0)
            {
                _chip.Command(Block(i), W5500Bus<TDevice>.CommandClose);
            }
        }
    }
}
