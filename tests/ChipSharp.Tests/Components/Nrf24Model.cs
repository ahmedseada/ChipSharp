namespace ChipSharp.Tests.Components;

/// <summary>
/// A model of an nRF24L01+ (or, with <see cref="Plus"/> false, an nRF24L01) for <see cref="Nrf24LogicTests"/>: the
/// commands of the product specification's table 20, each answering STATUS in its first byte; the register file with
/// table 28's reset values and the 5-byte address registers; STATUS's flags cleared by writing 1s; RX_P_NO from the
/// receive FIFO (7 when empty); the FIFOs; W_REGISTER refused (an assertion) while CE is high, but for STATUS, as RF24
/// writes it while listening. The nRF24L01 keeps no RF_DR_LOW bit and ignores FEATURE and DYNPD until ACTIVATE 0x73
/// turns them on (a second turns them off). A rising CE with PWR_UP, PRIM_RX 0 and a packet in the transmit FIFO sends
/// it: the radio on the other side acknowledges it (TX_DS, the packet gone) or, with <see cref="Acks"/> false, does
/// not (MAX_RT, the packet still there).
/// </summary>
internal sealed class Nrf24Model : ISpiModel
{
    public const int Config = 0x00, EnAa = 0x01, EnRxAddr = 0x02, SetupAw = 0x03, SetupRetr = 0x04, RfCh = 0x05,
        RfSetup = 0x06, Status = 0x07, RxAddrP0 = 0x0A, RxAddrP1 = 0x0B, TxAddr = 0x10, RxPwP0 = 0x11, FifoStatus = 0x17,
        Dynpd = 0x1C, Feature = 0x1D;

    private readonly byte[] _registers = new byte[0x20];
    private bool _ce;
    private bool _features;

    public Nrf24Model()
    {
        _registers[Config] = 0x08;
        _registers[EnAa] = 0x3F;
        _registers[EnRxAddr] = 0x03;
        _registers[SetupAw] = 0x03;
        _registers[SetupRetr] = 0x03;
        _registers[RfCh] = 0x02;
        _registers[RfSetup] = 0x0F;
        _registers[0x0C] = 0xC3;
        _registers[0x0D] = 0xC4;
        _registers[0x0E] = 0xC5;
        _registers[0x0F] = 0xC6;
        Addresses[RxAddrP0] = [0xE7, 0xE7, 0xE7, 0xE7, 0xE7];
        Addresses[RxAddrP1] = [0xC2, 0xC2, 0xC2, 0xC2, 0xC2];
        Addresses[TxAddr] = [0xE7, 0xE7, 0xE7, 0xE7, 0xE7];
    }

    /// <summary>False: an nRF24L01, not the +.</summary>
    public bool Plus { get; init; } = true;

    /// <summary>When set, no chip: every byte back is this.</summary>
    public byte? Absent { get; init; }

    /// <summary>Whether the radio on the other side acknowledges what this one sends.</summary>
    public bool Acks { get; set; } = true;

    /// <summary>When set, R_RX_PL_WID answers this (a corrupt FIFO) instead of the packet's width.</summary>
    public byte? Width { get; set; }

    public Dictionary<int, byte[]> Addresses { get; } = [];

    /// <summary>The receive FIFO: what came, on which pipe.</summary>
    public Queue<(int Pipe, byte[] Data)> Received { get; } = new();

    /// <summary>The transmit FIFO: the payloads written.</summary>
    public List<byte[]> Transmit { get; } = [];

    /// <summary>The payloads sent and acknowledged.</summary>
    public List<byte[]> OnAir { get; } = [];

    /// <summary>Every transfer as the driver sent it, and CE's changes and the waits, in order.</summary>
    public List<string> Log { get; } = [];

    public bool Ce => _ce;

    public int this[int register] => Read(register);

    public void Transfer(Span<byte> bytes)
    {
        Log.Add(Convert.ToHexString(bytes));
        if (Absent is { } level)
        {
            bytes.Fill(level);
            return;
        }

        var command = bytes[0];
        var answer = new byte[bytes.Length];
        answer[0] = (byte)Read(Status);
        if (command <= 0x1F)
        {
            for (var i = 1; i < bytes.Length; i++)
            {
                answer[i] = Addresses.TryGetValue(command, out var address) ? address[(i - 1) % 5] : (byte)Read(command);
            }
        }
        else if (command <= 0x3F)
        {
            Write(command & 0x1F, bytes[1..].ToArray());
        }
        else if (command == 0x61 && Received.Count == 0)
        {
            // an empty FIFO reads as anything: STATUS's RX_P_NO 7 said so first
        }
        else if (command == 0x61)
        {
            var (pipe, data) = Received.Dequeue();
            var width = (_registers[Dynpd] & (1 << pipe)) != 0 && (_registers[Feature] & 0x04) != 0 ? data.Length
                : _registers[RxPwP0 + pipe];
            Assert.Equal(width + 1, bytes.Length);
            data.AsSpan(0, Math.Min(data.Length, width)).CopyTo(answer.AsSpan(1));
        }
        else if (command == 0xA0)
        {
            Assert.InRange(bytes.Length, 2, 33);
            Assert.True(Transmit.Count < 3, "the transmit FIFO holds 3 payloads");
            Transmit.Add(bytes[1..].ToArray());
        }
        else if (command == 0xE1)
        {
            Transmit.Clear();
        }
        else if (command == 0xE2)
        {
            Received.Clear();
        }
        else if (command == 0x60)
        {
            answer[1] = Width ?? (byte)(Received.Count > 0 ? Received.Peek().Data.Length : 0);
        }
        else if (command == 0x50)
        {
            Assert.Equal(0x73, bytes[1]);
            if (!Plus)
            {
                _features = !_features;
            }
        }
        else
        {
            Assert.Equal(0xFF, command);
        }

        answer.CopyTo(bytes);
    }

    public void Enable(bool high)
    {
        Log.Add(high ? "CE high" : "CE low");
        var rising = high && !_ce;
        _ce = high;
        if (rising && (_registers[Config] & 0x03) == 0x02 && Transmit.Count > 0)
        {
            if (Acks)
            {
                OnAir.Add(Transmit[0]);
                Transmit.RemoveAt(0);
                _registers[Status] |= 0x20;                                // TX_DS
            }
            else
            {
                _registers[Status] |= 0x10;                                // MAX_RT: 15 retries, no acknowledgement
            }
        }
    }

    public void Wait(int microseconds) => Log.Add($"wait {microseconds}");

    /// <summary>A packet that came on <paramref name="pipe"/>: RX_DR.</summary>
    public void Receive(int pipe, params byte[] data)
    {
        Received.Enqueue((pipe, data));
        _registers[Status] |= 0x40;
    }

    private int Read(int register)
    {
        switch (register)
        {
            case Status:
                return (_registers[Status] & 0x70) | (Received.Count > 0 ? Received.Peek().Pipe << 1 : 0x0E)
                    | (Transmit.Count >= 3 ? 1 : 0);
            case FifoStatus:
                return (Transmit.Count == 0 ? 0x10 : 0) | (Transmit.Count >= 3 ? 0x20 : 0) | (Received.Count == 0 ? 0x01 : 0);
            case Feature or Dynpd when !Plus && !_features:
                return 0;
            default:
                return _registers[register];
        }
    }

    private void Write(int register, byte[] value)
    {
        Assert.True(!_ce || register == Status, $"W_REGISTER 0x{register:X2} while CE is high");
        if (Addresses.ContainsKey(register))
        {
            Assert.Equal(5, value.Length);
            Addresses[register] = value;
            return;
        }

        var b = Assert.Single(value);
        switch (register)
        {
            case Status:
                _registers[Status] &= (byte)~(b & 0x70);
                break;
            case RfSetup:
                _registers[RfSetup] = (byte)(Plus ? b : b & ~0x20);
                break;
            case Feature or Dynpd when !Plus && !_features:
                break;
            default:
                _registers[register] = b;
                break;
        }
    }
}
