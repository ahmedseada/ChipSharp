using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The W5500's registers and memory over an <see cref="ISpiDevice"/>, and its sockets' commands: what
/// <see cref="W5500Core{TDevice}"/> is built on. Numbers of 16 and 32 bits go most significant byte first.
/// </summary>
/// <remarks>
/// <para>
/// WIZnet, "W5500 Datasheet" version 1.1.0 (17 December 2022): the SPI frame of 2.2 (a 16-bit address, a control byte, the
/// data) in the variable length mode of 2.3, where chip select ends it; the blocks of 2.2.2; the registers of chapter 4.
/// Every loop here ends, whatever the chip answers, a chip that is not there too.
/// </para>
/// <para>
/// A block is named by its control byte: 0 for the common registers, <see cref="Block"/> for a socket's. Numbers are as narrow
/// as they can be, since an AVR passes each byte of them on its own.
/// </para>
/// </remarks>
internal struct W5500Bus<TDevice> where TDevice : struct, ISpiDevice
{
    // the blocks: bits 7 to 3 of the control byte, then RWB (1 to write) and the mode, 00 (2.2.2)
    public const byte Common = 0;
    public const byte ToSockets = 0xF8;           // the bits of a socket's block; the others are free for a caller's use
    private const byte Writing = 0x04;
    private const byte TransmitMemory = 0x08;     // from a socket's registers to its transmit memory
    private const byte ReceiveMemory = 0x10;

    // the common registers (4.1)
    public const byte Mode = 0x00;                // MR
    public const byte GatewayAddress = 0x01;      // GAR
    public const byte SubnetMask = 0x05;          // SUBR
    public const byte HardwareAddress = 0x09;     // SHAR, six bytes
    public const byte SourceAddress = 0x0F;       // SIPR
    public const byte RetryTime = 0x19;           // RTR, in steps of 100 us
    public const byte RetryCount = 0x1B;          // RCR
    public const byte Phy = 0x2E;                 // PHYCFGR
    public const byte Version = 0x39;             // VERSIONR: 4
    public const byte ResetBit = 0x80;            // MR's RST
    public const byte LinkBit = 0x01;             // PHYCFGR's LNK

    // a socket's registers (4.2)
    public const byte SocketMode = 0x00;          // Sn_MR
    public const byte SocketCommand = 0x01;       // Sn_CR
    public const byte SocketInterrupt = 0x02;     // Sn_IR
    public const byte SocketStatus = 0x03;        // Sn_SR
    public const byte SourcePort = 0x04;          // Sn_PORT
    public const byte PeerAddress = 0x0C;         // Sn_DIPR
    public const byte PeerPort = 0x10;            // Sn_DPORT
    public const byte SendRoom = 0x20;            // Sn_TX_FSR
    public const byte SendRead = 0x22;            // Sn_TX_RD: how far the chip has sent
    public const byte SendWrite = 0x24;           // Sn_TX_WR: how far the program has written
    public const byte Received = 0x26;            // Sn_RX_RSR
    public const byte ReceiveRead = 0x28;         // Sn_RX_RD: how far the program has read

    public const byte ModeTcp = 0x21;             // P 0001 with ND: acknowledge at once, not after the retry time of 200 ms
    public const byte ModeUdp = 0x02;             // P 0010

    // Sn_CR's commands
    public const byte CommandOpen = 0x01;
    public const byte CommandListen = 0x02;
    public const byte CommandConnect = 0x04;
    public const byte CommandDisconnect = 0x08;
    public const byte CommandClose = 0x10;
    public const byte CommandSend = 0x20;
    public const byte CommandReceive = 0x40;

    // Sn_IR's bits
    public const byte SendDone = 0x10;            // SENDOK
    public const byte TimedOut = 0x08;            // TIMEOUT: no answer to an ARP request, or to a TCP segment
    public const byte AllInterrupts = 0x1F;

    // Sn_SR's states
    public const byte StateClosed = 0x00;
    public const byte StateInit = 0x13;
    public const byte StateListen = 0x14;
    public const byte StateSynSent = 0x15;
    public const byte StateSynReceived = 0x16;
    public const byte StateEstablished = 0x17;
    public const byte StateCloseWait = 0x1C;      // the other end has closed its half
    public const byte StateUdp = 0x22;

    private const ushort BufferSize = 2048;       // each socket's memory each way, as after a reset (3.3)
    private const int Header = 3;
    private const int Piece = 32;                 // bytes of data in one transfer: the header and they go through the stack
    private const byte Tries = 200;               // 10 us apart at least

    public TDevice Device;

    public W5500Bus(TDevice device) => Device = device;

    /// <summary>The block of the chip's socket <paramref name="hardware"/>, 0 to 7: its registers.</summary>
    public static byte Block(int hardware) => (byte)(hardware << 5 | 0x08);

    public byte Read(byte block, byte register) => (byte)Get(block, register, 1);

    public ushort Read16(byte block, byte register) => (ushort)Get(block, register, 2);

    public uint Read32(byte block, byte register) => Get(block, register, 4);

    public void Write(byte block, byte register, byte value) => Put((byte)(block | Writing), register, value, 1);

    public void Write16(byte block, byte register, ushort value) => Put((byte)(block | Writing), register, value, 2);

    public void Write32(byte block, byte register, uint value) => Put((byte)(block | Writing), register, value, 4);

    /// <summary>Of a socket's receive memory, <paramref name="count"/> bytes, 1 to 4, as one number.</summary>
    public uint ReadReceived(byte block, ushort pointer, byte count) => Get((byte)(block + ReceiveMemory), pointer, count);

    /// <summary>A byte of its transmit memory, written.</summary>
    public void WriteSend(byte block, ushort pointer, byte value) =>
        Put((byte)(block + TransmitMemory + Writing), pointer, value, 1);

    /// <summary>Sn_SR.</summary>
    public byte Status(byte block) => Read(block, SocketStatus);

    /// <summary>
    /// A size the chip counts while it is read (Sn_RX_RSR, Sn_TX_FSR): its two bytes may be of two different values, so it
    /// is read until it is the same twice, as the datasheet asks (4.2, both registers' notes). 0, which is always safe,
    /// when it will not stay still or is more than there can be.
    /// </summary>
    public ushort Size(byte block, byte register)
    {
        var last = ushort.MaxValue;
        for (byte i = 0; i < Tries; i++)
        {
            var size = Read16(block, register);
            if (size == last)
            {
                return size <= BufferSize ? size : (ushort)0;
            }

            last = size;
        }

        return 0;
    }

    /// <summary>
    /// Gives a socket a command and waits until the chip has taken it, which it says by clearing the register (4.2, Sn_CR);
    /// what the command does may take longer. False when it did not in 2 ms: no chip.
    /// </summary>
    public bool Command(byte block, byte command)
    {
        Write(block, SocketCommand, command);
        return Becomes(block, SocketCommand, 0);
    }

    /// <summary>Whether a register of a socket is <paramref name="value"/>, or gets there within 2 ms.</summary>
    public bool Becomes(byte block, byte register, byte value)
    {
        for (byte i = 0; i < Tries; i++)
        {
            if (Read(block, register) == value)
            {
                return true;
            }

            Device.Wait(10);
        }

        return false;
    }

    /// <summary>
    /// Opens a socket on <paramref name="port"/>, TCP or UDP (<see cref="ModeTcp"/>, <see cref="ModeUdp"/>), its buffers empty
    /// and with no other end; one that is open is closed first. False when the chip did not.
    /// </summary>
    public bool Open(byte block, byte mode, ushort port)
    {
        if (Status(block) != StateClosed)
        {
            Command(block, CommandClose);
        }

        Write(block, SocketMode, mode);
        Write16(block, SourcePort, port);
        Name(block, default);
        Write(block, SocketInterrupt, AllInterrupts);
        Command(block, CommandOpen);
        return Becomes(block, SocketStatus, mode == ModeUdp ? StateUdp : StateInit);
    }

    /// <summary>The other end of a socket, as its registers have it.</summary>
    public IpEndPoint Peer(byte block) => new(new IpAddress(Read32(block, PeerAddress)), Read16(block, PeerPort));

    /// <summary>Writes the other end into its registers.</summary>
    public void Name(byte block, IpEndPoint end)
    {
        Write32(block, PeerAddress, end.Address.Value);
        Write16(block, PeerPort, (ushort)end.Port);
    }

    /// <summary>
    /// Fills <paramref name="to"/> from a socket's receive memory, from <paramref name="pointer"/> on. The pointers count to
    /// 65535 and start again, whatever the buffer's size: the chip works out the place in its memory (3.3).
    /// </summary>
    public void ReadReceived(byte block, ushort pointer, scoped Span<byte> to)
    {
        Span<byte> frame = stackalloc byte[Header + Piece];
        while (to.Length > 0)
        {
            var count = Math.Min(to.Length, Piece);
            Start(frame, (byte)(block + ReceiveMemory), pointer);
            Device.Transfer(frame.Slice(0, Header + count));
            frame.Slice(Header, count).CopyTo(to);
            to = to.Slice(count);
            pointer += Piece;
        }
    }

    /// <summary>Writes the chip's hardware address, six bytes.</summary>
    public void WriteHardwareAddress(scoped ReadOnlySpan<byte> mac) => Fill(Common | Writing, HardwareAddress, mac);

    /// <summary>Writes <paramref name="from"/> into a socket's transmit memory, from <paramref name="pointer"/> on.</summary>
    public void WriteSend(byte block, ushort pointer, scoped ReadOnlySpan<byte> from) =>
        Fill((byte)(block + TransmitMemory + Writing), pointer, from);

    private void Fill(byte control, ushort pointer, scoped ReadOnlySpan<byte> from)
    {
        Span<byte> frame = stackalloc byte[Header + Piece];
        while (from.Length > 0)
        {
            var count = Math.Min(from.Length, Piece);
            Start(frame, control, pointer);
            from.Slice(0, count).CopyTo(frame.Slice(Header));
            Device.Transfer(frame.Slice(0, Header + count));
            from = from.Slice(count);
            pointer += Piece;
        }
    }

    private static void Start(Span<byte> frame, byte control, ushort address)
    {
        frame[0] = (byte)(address >> 8);
        frame[1] = (byte)address;
        frame[2] = control;
    }

    /// <summary>One frame that reads <paramref name="count"/> bytes, 1 to 4, as one number.</summary>
    private uint Get(byte control, ushort address, byte count)
    {
        Bytes8 frame = default;
        Span<byte> bytes = frame;
        Start(bytes, control, address);
        Device.Transfer(bytes.Slice(0, Header + count));
        uint value = 0;
        for (byte i = 0; i < count; i++)
        {
            value = value << 8 | frame[Header + i];
        }

        return value;
    }

    /// <summary>One frame that writes the last <paramref name="count"/> bytes, 1 to 4, of <paramref name="value"/>.</summary>
    private void Put(byte control, ushort address, uint value, byte count)
    {
        Bytes8 frame = default;
        Span<byte> bytes = frame;
        Start(bytes, control, address);
        for (var i = count; i > 0; i--)
        {
            frame[Header - 1 + i] = (byte)value;
            value >>= 8;
        }

        Device.Transfer(bytes.Slice(0, Header + count));
    }
}
