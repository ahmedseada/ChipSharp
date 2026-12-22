using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An nRF24L01+ 2.4 GHz radio module (Nordic Semiconductor's; the older nRF24L01 too) on an SPI bus: packets of 1 to
/// 32 bytes to and from other such radios, acknowledged and sent again by the radios themselves (Enhanced ShockBurst),
/// with the settings of the Arduino RF24 library's nodes. <see cref="Spi.Open"/> the bus (mode 0, up to 10 MHz), make
/// one with its CSN and CE pins, <see cref="Open"/> it, then send or listen:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
/// var radio = new Nrf24(bus: 0, cs: 17, ce: 20);
/// radio.Open();                                   // channel 76, 1 Mbps: as RF24's begin()
/// radio.Address("1Node"u8);                       // where packets go, and where its acknowledgements come
/// var acked = radio.Send(data);                   // true when the other radio acknowledged it
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The chip as Nordic's nRF24L01+ product specification (v1.0) has it: SPI mode 0, MSB first; each transfer, with CSN
/// low around it, starts with a command byte and the chip answers its STATUS register in the same byte (8.3.1, table
/// 20): R_REGISTER (0x00 | register), W_REGISTER (0x20 | register, only in power down or standby), R_RX_PAYLOAD
/// (0x61), W_TX_PAYLOAD (0xA0), FLUSH_TX (0xE1), FLUSH_RX (0xE2), R_RX_PL_WID (0x60), NOP (0xFF). The registers are
/// table 28's. CE, a pin of its own, puts it on the air: high listens in receive mode; a pulse of at least 10 us sends
/// a packet in transmit mode (6.1.5, 7.5).
/// </para>
/// <para>
/// <see cref="Open"/> sets what the RF24 library's <c>begin()</c> sets (RF24.cpp, <c>_init_radio</c>), so a node of it
/// with its defaults hears this one: after 5 ms for the radio to settle, retries every 1500 us, 15 of them
/// (SETUP_RETR 0x5F); the data rate (1 Mbps unless said; 2 Mbps; 250 kbps on the nRF24L01+ only) with the output power
/// left at its reset value, the highest (0 dBm); dynamic payloads off (FEATURE and DYNPD 0) or, with
/// <c>dynamic: true</c>, on for every pipe; auto-acknowledge on every pipe (EN_AA 0x3F); pipes 0 and 1 open
/// (EN_RXADDR 0x03); 32-byte payloads (RX_PW_P0 to P5); 5-byte addresses (SETUP_AW 3); the channel (76 unless said:
/// 2476 MHz); STATUS's flags cleared and both FIFOs flushed; CONFIG 0x0C (16-bit CRC, which auto-acknowledge needs),
/// read back to tell a radio is there, then PWR_UP and 5 ms for it to reach standby (1.5 ms at most, Tpd2stby, table
/// 16). Which chip it is comes from RF_SETUP's RF_DR_LOW bit (250 kbps), which the nRF24L01+ keeps and the nRF24L01,
/// which has none, reads as 0, as older RF24 versions told them apart (<see cref="Plus"/>); the nRF24L01's FEATURE
/// and DYNPD work only after its ACTIVATE command (0x50 0x73: nRF24L01 product specification v2.0), which
/// <see cref="Open"/> sends when <c>dynamic: true</c> finds FEATURE not written.
/// </para>
/// <para>
/// <see cref="Address"/> writes the address to TX_ADDR and to pipe 0's RX_ADDR_P0, where the acknowledgements come
/// (7.4; RF24's <c>openWritingPipe</c>). <see cref="Send"/>, in standby: W_TX_PAYLOAD (a static payload padded with
/// zeros to 32 bytes, as RF24 pads it), CE high for 15 us, then STATUS read every 100 us until TX_DS (sent and
/// acknowledged) or MAX_RT (15 retries without one: about 25 ms; FLUSH_TX then drops the packet), for at least 60 ms in
/// all; the flags cleared. <see cref="StartListening"/> sets PRIM_RX, clears the flags, closes pipe 0 (as RF24 does,
/// unless the program listens there) and raises CE; <see cref="StopListening"/> lowers CE, waits 130 us, clears
/// PRIM_RX and opens pipe 0 again for the acknowledgements; <see cref="Send"/> while listening does both around the send.
/// <see cref="Available"/> reads STATUS's RX_P_NO (7: the receive FIFO is empty); <see cref="Receive"/> reads
/// R_RX_PL_WID (dynamic payloads) and R_RX_PAYLOAD and clears RX_DR; a width over 32 means a corrupt FIFO, which it
/// flushes (the product specification's note on R_RX_PL_WID; RF24's <c>getDynamicPayloadSize</c>).
/// </para>
/// <para>
/// Power: 1.9 to 3.6 V (3.3 V on every board, also the Uno's 3.3 V pin), its inputs 5 V tolerant, so the Uno's SPI
/// pins drive it directly. Most modules need a 10 uF capacitor across VCC and GND, or the supply sags while they send
/// and they stop answering (RF24's "common issues"). <see cref="Open"/> (10 ms), <see cref="Send"/> (until the
/// acknowledgement or MAX_RT: about 25 ms at most) and <see cref="StopListening"/> (130 us) wait, so an interrupt
/// handler cannot call them.
/// </para>
/// <para>
/// A struct of 5 bytes (the bus, the pins, CONFIG as written and its flags), no heap: several radios at once, each with
/// pins of its own; one made with <c>default</c> has none and finds no radio. Nothing allocates and nothing stops the
/// program: a call before <see cref="Open"/> succeeded, a channel above 125, an unknown rate, a payload of 0 or more
/// than 32 bytes or an address that is not 5 bytes says false (or 0). A transfer is at most 33 bytes on the stack.
/// </para>
/// <para>
/// How it is proven, so far: the logic is <see cref="Nrf24Core{TDevice}"/>, which runs on .NET too, and PC unit tests
/// drive it against a model of the chip in the test project (a fake <see cref="ISpiDevice"/> with the register file,
/// the FIFOs and a radio on the other side that acknowledges or does not): the settings of <see cref="Open"/> against
/// RF24's defaults, register by register, on an nRF24L01+ and an nRF24L01 (no 250 kbps; ACTIVATE), no radio; a send
/// acknowledged, a send that reaches MAX_RT, CE's pulse; addresses and pipes; a receive of a static and of a dynamic
/// payload, a width of 33 flushed; listening around a send. A PC test checks and lowers a program of it as chipsharp
/// does for the Uno (no heap). Builds for each chip, their sizes, and runs on boards come later; no simulator has the
/// chip.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>): ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. On .NET itself making one reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Nrf24
{
    private Nrf24Core<SpiDevice> _core;

    /// <summary>
    /// An nRF24L01+ on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its CSN on
    /// <paramref name="cs"/> (made an output, high) and its CE on <paramref name="ce"/> (made an output, low: standby).
    /// </summary>
    public Nrf24(int bus, int cs, int ce) => _core = new Nrf24Core<SpiDevice>(new SpiDevice(bus, cs, ce));

    /// <summary>
    /// Sets the radio up as RF24's <c>begin()</c> does, on <paramref name="channel"/> (0 to 125: 2400 + channel MHz) at
    /// <paramref name="rate"/> kbps (1000, 2000, or 250 on an nRF24L01+), with 32-byte payloads or, with
    /// <paramref name="dynamic"/>, payloads of their own length (the other node must do the same), and powers it up into
    /// standby. True when a radio answered; false when none did, or for a channel, rate or option it does not take.
    /// It waits about 10 ms.
    /// </summary>
    public bool Open(int channel = 76, int rate = 1000, bool dynamic = false) => _core.Open(channel, rate, dynamic);

    /// <summary>True for an nRF24L01+ (it has 250 kbps), false for an nRF24L01, as <see cref="Open"/> found.</summary>
    public readonly bool Plus => _core.Plus;

    /// <summary>
    /// Where <see cref="Send"/> sends, the five bytes of <paramref name="five"/> (the first goes on the air first): TX_ADDR
    /// and pipe 0's RX_ADDR_P0, where the acknowledgements come. RF24's <c>openWritingPipe</c> takes the same bytes. True
    /// when set; false for a span that is not 5 bytes, or before <see cref="Open"/>.
    /// </summary>
    public bool Address(params ReadOnlySpan<byte> five) => _core.Address(five);

    /// <summary>
    /// Opens <paramref name="pipe"/> (1 to 5) to receive packets sent to <paramref name="address"/> (5 bytes; pipes 2 to 5
    /// take its first byte only and share the other four with pipe 1, as the chip has it). RF24's
    /// <c>openReadingPipe</c>. True when set; false for another pipe, a span that is not 5 bytes, or before
    /// <see cref="Open"/>.
    /// </summary>
    public bool Listen(int pipe, params ReadOnlySpan<byte> address) => _core.Listen(pipe, address);

    /// <summary>
    /// Sends <paramref name="payload"/> (1 to 32 bytes) to the <see cref="Address"/>: true when the other radio
    /// acknowledged it, false when 15 retries got no acknowledgement (the packet is dropped), for a payload of 0 or more
    /// than 32 bytes, or before <see cref="Open"/>. Listening stops for the send and starts again after it.
    /// </summary>
    public bool Send(params ReadOnlySpan<byte> payload) => _core.Send(payload);

    /// <summary>Starts listening on the pipes <see cref="Listen"/> opened: receive mode, CE high.</summary>
    public void StartListening() => _core.StartListening();

    /// <summary>Stops listening: standby (CE low), ready to <see cref="Send"/>.</summary>
    public void StopListening() => _core.StopListening();

    /// <summary>
    /// True when a packet waits in the receive FIFO, and <paramref name="pipe"/> is the pipe it came on (1 to 5); false,
    /// and -1, when none does. It does not wait.
    /// </summary>
    public bool Available(out int pipe) => _core.Available(out pipe);

    /// <summary>
    /// Takes the next packet out of the receive FIFO into <paramref name="payload"/> (as much of it as fits): the bytes
    /// put there; 0 when none waited, or when the FIFO held a width over 32 (corrupt: it is flushed). A static payload is
    /// 32 bytes; a dynamic one has its own length.
    /// </summary>
    public int Receive(Span<byte> payload) => _core.Receive(payload);

    /// <summary>The STATUS register as the radio has it now (a NOP): RX_DR 0x40, TX_DS 0x20, MAX_RT 0x10, RX_P_NO in bits 3 to 1; 0 before <see cref="Open"/>.</summary>
    public int Status => _core.Status;
}

/// <summary>
/// The logic of <see cref="Nrf24"/> over any <see cref="ISpiDevice"/> (its <see cref="ISpiDevice.Enable"/> is CE): the
/// chip's commands and registers, RF24's settings, the send and the receive. <see cref="Nrf24"/> runs it over a
/// <see cref="SpiDevice"/>; a test on .NET runs it over a fake radio. Its members do what <see cref="Nrf24"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device and 2 bytes; ChipSharp compiles it for each device type as a template, with no heap and no
/// boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Nrf24Core<TDevice> where TDevice : struct, ISpiDevice
{
    // the commands (product specification, table 20)
    private const int ReadRegister = 0x00;
    private const int WriteRegister = 0x20;
    private const int ReadPayload = 0x61;
    private const int WritePayload = 0xA0;
    private const int FlushTx = 0xE1;
    private const int FlushRx = 0xE2;
    private const int ReadWidth = 0x60;
    private const int Activate = 0x50;           // the nRF24L01's, with 0x73: FEATURE and DYNPD on (or off again)
    private const int Nop = 0xFF;

    // the registers (table 28)
    private const int Config = 0x00;
    private const int EnAa = 0x01;
    private const int EnRxAddr = 0x02;
    private const int SetupAw = 0x03;
    private const int SetupRetr = 0x04;
    private const int RfCh = 0x05;
    private const int RfSetup = 0x06;
    private const int StatusReg = 0x07;
    private const int RxAddrP0 = 0x0A;
    private const int RxAddrP1 = 0x0B;
    private const int TxAddr = 0x10;
    private const int RxPwP0 = 0x11;             // to RX_PW_P5, 0x16
    private const int Dynpd = 0x1C;
    private const int Feature = 0x1D;

    // bits: CONFIG's, STATUS's, RF_SETUP's, FEATURE's
    private const int EnCrc = 0x08;
    private const int Crco = 0x04;               // a 16-bit CRC
    private const int PwrUp = 0x02;
    private const int PrimRx = 0x01;
    private const int RxDr = 0x40;
    private const int TxDs = 0x20;
    private const int MaxRt = 0x10;
    private const int RfDrLow = 0x20;            // 250 kbps
    private const int RfDrHigh = 0x08;           // 2 Mbps
    private const int EnDpl = 0x04;

    // what _flags holds
    private const int Opened = 1;
    private const int PlusChip = 2;
    private const int DynamicPayloads = 4;

    // the steps of 100 us between looks at STATUS after a send: 60 ms at least, past 16 tries of 1500 us and the air time
    private const int Steps = 600;

    private TDevice _device;
    private byte _config;                        // CONFIG as last written
    private byte _flags;

    /// <summary>The logic over <paramref name="device"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Nrf24Core(TDevice device) => _device = device;

    /// <inheritdoc cref="Nrf24.Plus"/>
    public readonly bool Plus => (_flags & PlusChip) != 0;

    /// <inheritdoc cref="Nrf24.Open"/>
    public bool Open(int channel = 76, int rate = 1000, bool dynamic = false)
    {
        _config = 0;
        _flags = 0;
        var rateBits = rate == 1000 ? 0 : rate == 2000 ? RfDrHigh : rate == 250 ? RfDrLow : -1;
        if ((uint)channel > 125 || rateBits < 0)
        {
            return false;
        }

        _device.Enable(false);                     // CE low: standby, where the registers can be written
        _device.Wait(5_000);                       // RF24: the radio settles first, or the settings may not stick
        Write(SetupRetr, 0x5F);                    // ARD 5: (5 + 1) x 250 us; ARC 15 retries

        // the nRF24L01+ keeps RF_DR_LOW; the nRF24L01 has no 250 kbps and reads it 0
        var setup = Read(RfSetup) & ~(RfDrLow | RfDrHigh);
        Write(RfSetup, setup | RfDrLow);
        var plus = (Read(RfSetup) & RfDrLow) != 0;
        if (rateBits == RfDrLow && !plus)
        {
            return false;
        }

        Write(RfSetup, setup | rateBits);
        if (dynamic)
        {
            // the nRF24L01 ignores FEATURE until ACTIVATE turns it on (a second ACTIVATE turns it off: only when needed)
            Write(Feature, EnDpl);
            if (Read(Feature) != EnDpl)
            {
                Command(Activate, 0x73);
                Write(Feature, EnDpl);
                if (Read(Feature) != EnDpl)
                {
                    return false;
                }
            }

            Write(Dynpd, 0x3F);
        }
        else
        {
            Write(Feature, 0);
            Write(Dynpd, 0);
        }

        Write(EnAa, 0x3F);                         // auto-acknowledge on every pipe
        Write(EnRxAddr, 0x03);                     // pipes 0 and 1
        for (var pipe = 0; pipe < 6; pipe++)
        {
            Write(RxPwP0 + pipe, 32);
        }

        Write(SetupAw, 0x03);                      // 5-byte addresses
        Write(RfCh, channel);
        Write(StatusReg, RxDr | TxDs | MaxRt);
        Command(FlushRx, -1);
        Command(FlushTx, -1);
        Write(Config, EnCrc | Crco);
        if (Read(Config) != (EnCrc | Crco))
        {
            return false;                          // nothing answered as the chip does: all low or all high
        }

        _config = EnCrc | Crco | PwrUp;
        Write(Config, _config);
        _device.Wait(5_000);                       // power down to standby: 1.5 ms (Tpd2stby); RF24 waits 5
        _flags = (byte)(Opened | (plus ? PlusChip : 0) | (dynamic ? DynamicPayloads : 0));
        return true;
    }

    /// <inheritdoc cref="Nrf24.Address"/>
    public bool Address(params ReadOnlySpan<byte> five)
    {
        if ((_flags & Opened) == 0 || five.Length != 5)
        {
            return false;
        }

        Write(RxAddrP0, five);
        Write(TxAddr, five);
        return true;
    }

    /// <inheritdoc cref="Nrf24.Listen"/>
    public bool Listen(int pipe, params ReadOnlySpan<byte> address)
    {
        if ((_flags & Opened) == 0 || pipe < 1 || pipe > 5 || address.Length != 5)
        {
            return false;
        }

        if (pipe == 1)
        {
            Write(RxAddrP1, address);
        }
        else
        {
            Write(RxAddrP0 + pipe, address[0]);
        }

        Write(EnRxAddr, Read(EnRxAddr) | 1 << pipe);
        return true;
    }

    /// <inheritdoc cref="Nrf24.Send"/>
    public bool Send(params ReadOnlySpan<byte> payload)
    {
        if ((_flags & Opened) == 0 || payload.Length == 0 || payload.Length > 32)
        {
            return false;
        }

        var listening = (_config & PrimRx) != 0;
        if (listening)
        {
            StopListening();
        }

        Write(StatusReg, TxDs | MaxRt);

        // W_TX_PAYLOAD and the bytes: a static payload is padded with zeros to its 32
        Span<byte> bytes = stackalloc byte[33];
        bytes.Clear();
        bytes[0] = WritePayload;
        payload.CopyTo(bytes[1..]);
        _device.Transfer(bytes[..(1 + ((_flags & DynamicPayloads) != 0 ? payload.Length : 32))]);

        // a pulse of CE of at least 10 us sends it; the radio waits for the acknowledgement and retries on its own
        _device.Enable(true);
        _device.Wait(15);
        _device.Enable(false);
        var status = 0;
        for (var step = 0; step < Steps; step++)
        {
            status = Command(Nop, -1);
            if ((status & (TxDs | MaxRt)) != 0)
            {
                break;
            }

            _device.Wait(100);
        }

        Write(StatusReg, TxDs | MaxRt);
        var sent = (status & TxDs) != 0;
        if (!sent)
        {
            Command(FlushTx, -1);                  // MAX_RT (or no answer): the packet stays in the FIFO otherwise
        }

        if (listening)
        {
            StartListening();
        }

        return sent;
    }

    /// <inheritdoc cref="Nrf24.StartListening"/>
    public void StartListening()
    {
        if ((_flags & Opened) == 0)
        {
            return;
        }

        _config |= PrimRx;
        Write(Config, _config);
        Write(StatusReg, RxDr | TxDs | MaxRt);
        Write(EnRxAddr, Read(EnRxAddr) & ~1);      // pipe 0 is the sender's, for acknowledgements (RF24's way)
        _device.Enable(true);
    }

    /// <inheritdoc cref="Nrf24.StopListening"/>
    public void StopListening()
    {
        if ((_flags & Opened) == 0)
        {
            return;
        }

        _device.Enable(false);
        _device.Wait(130);                         // receive mode to standby, and the last acknowledgement out
        _config = (byte)(_config & ~PrimRx);
        Write(Config, _config);
        Write(EnRxAddr, Read(EnRxAddr) | 1);       // pipe 0 again, where acknowledgements come
    }

    /// <inheritdoc cref="Nrf24.Available"/>
    public bool Available(out int pipe)
    {
        pipe = -1;
        if ((_flags & Opened) == 0)
        {
            return false;
        }

        var number = Command(Nop, -1) >> 1 & 7;    // RX_P_NO: 7 when the receive FIFO is empty
        if (number > 5)
        {
            return false;
        }

        pipe = number;
        return true;
    }

    /// <inheritdoc cref="Nrf24.Receive"/>
    public int Receive(Span<byte> payload)
    {
        if ((_flags & Opened) == 0)
        {
            return 0;
        }

        var width = 32;
        Span<byte> bytes = stackalloc byte[33];
        if ((_flags & DynamicPayloads) != 0)
        {
            bytes[0] = ReadWidth;
            bytes[1] = Nop;
            _device.Transfer(bytes[..2]);
            if ((bytes[0] >> 1 & 7) > 5)
            {
                return 0;                          // nothing waits
            }

            width = bytes[1];
            if (width == 0 || width > 32)
            {
                Command(FlushRx, -1);              // a corrupt width: the FIFO is no good
                Write(StatusReg, RxDr);
                return 0;
            }
        }

        bytes.Fill(Nop);
        bytes[0] = ReadPayload;
        var frame = bytes[..(1 + width)];
        _device.Transfer(frame);
        if ((frame[0] >> 1 & 7) > 5)
        {
            return 0;                              // nothing waited (the STATUS before the read says so)
        }

        Write(StatusReg, RxDr);
        var count = width < payload.Length ? width : payload.Length;
        frame.Slice(1, count).CopyTo(payload);
        return count;
    }

    /// <inheritdoc cref="Nrf24.Status"/>
    public int Status => (_flags & Opened) == 0 ? 0 : Command(Nop, -1);

    /// <summary>The value of <paramref name="register"/>: R_REGISTER, then a byte that clocks it in.</summary>
    private int Read(int register)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)(ReadRegister | register);
        bytes[1] = Nop;
        _device.Transfer(bytes);
        return bytes[1];
    }

    /// <summary>Writes <paramref name="value"/> to <paramref name="register"/>: W_REGISTER, then the byte.</summary>
    private void Write(int register, int value) => Command(WriteRegister | register, value);

    /// <summary>Writes the bytes of <paramref name="value"/> (an address, 5 bytes) to <paramref name="register"/>, first byte first.</summary>
    private void Write(int register, ReadOnlySpan<byte> value)
    {
        Span<byte> bytes = stackalloc byte[6];
        bytes[0] = (byte)(WriteRegister | register);
        value.CopyTo(bytes[1..]);
        _device.Transfer(bytes[..(1 + value.Length)]);
    }

    /// <summary>
    /// Sends <paramref name="command"/>, and <paramref name="value"/> after it when it is not -1: the STATUS that came
    /// back with the command byte.
    /// </summary>
    private int Command(int command, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)command;
        bytes[1] = (byte)value;
        var frame = value < 0 ? bytes[..1] : bytes;
        _device.Transfer(frame);
        return frame[0];
    }
}
