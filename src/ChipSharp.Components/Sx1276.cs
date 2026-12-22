using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An SX1276 LoRa radio on an SPI bus (Semtech's SX1276 to SX1279, and the RFM95W to RFM98W modules made with them):
/// packets of up to 255 bytes over long distances at low speed, between radios with the same settings. Plain LoRa
/// packets, not LoRaWAN: no network, no addresses, no encryption and no acknowledgements. <see cref="Spi.Open"/> the
/// bus (mode 0, up to 10 MHz), make one with its chip select and reset pins, and <see cref="Open"/> it on a frequency
/// that may be used where you are:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
/// var radio = new Sx1276(bus: 0, cs: 17, reset: 20);
/// if (radio.Open(frequency))                        // hertz: your country's band, and your module's
/// {
///     radio.Send("hello"u8);
///     radio.StartListening();
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The frequency has no default on purpose. Which bands may be used without a licence, how much power, and how much of
/// the time a sender may be on the air (its duty cycle) are each country's law; the module's antenna circuit is made for
/// one band too. <see cref="TimeOnAir"/> says how long a packet takes, to keep to a duty cycle. The power is the least the
/// module has, 2 dBm, unless the program asks for more. Never send without an antenna.
/// </para>
/// <para>
/// The facts are Semtech's data sheet "SX1276/77/78/79" Rev. 4 (March 2015): SPI mode 0, an address byte whose top bit is
/// a write (4.3), the LoRa registers of 6.4. <see cref="Open"/> gives a reset pulse of 100 us and waits 5 ms (7.2.2),
/// reads the chip's version (0x12), puts it in LoRa mode, which only sleep allows (4.1.3.1), and sets the frequency in
/// steps of 61 Hz (4.1.4), the spreading factor, the bandwidth, the coding rate, an explicit header and a CRC on every
/// packet. The spreading factor 6 is left out: it needs a header of its own kind (4.1.1.2). The low data rate setting is
/// on when a symbol takes more than 16 ms, as the chip demands (4.1.1.6), and the gain is the chip's own to choose.
/// </para>
/// <para>
/// The power goes out at the PA_BOOST pin, the one the RFM95W's antenna is on: 2 to 17 dBm (5.4.2). The chip's 20 dBm mode
/// is left out, as it may be on for one percent of the time only (5.4.3).
/// </para>
/// <para>
/// <see cref="Send"/> waits until the packet has gone, which is long at the slow settings: 41 ms for 10 bytes as
/// <see cref="Open"/> sets it, 1 s at spreading factor 12; it gives up a quarter over the packet's own time. Between
/// <see cref="StartListening"/> and <see cref="StopListening"/> the chip receives by itself and keeps the last packet
/// (<see cref="Available"/>, <see cref="Receive"/>); one not read before the next has come is lost. Nobody
/// acknowledges a packet: a program that must know asks for an answer.
/// </para>
/// <para>
/// A packet received with a wrong CRC, or sent without one, is dropped and counted (<see cref="Damaged"/>), so the
/// other side must send a CRC, which some libraries do only when asked. The bytes a packet says it has are held to the
/// program's buffer.
/// </para>
/// <para>
/// 1.8 to 3.7 V: a 3.3 V part whose pins must not see 5 V, so a Uno needs level shifters. A struct of 16 bytes, no heap;
/// nothing stops the program: a value out of range says false. <see cref="Open"/> and <see cref="Send"/> wait, so an
/// interrupt handler cannot call them.
/// </para>
/// <para>
/// Not here: Semtech's errata note of the chip (its better sensitivity at 500 kHz and its remedy for a spurious
/// reception), which was not to be had when this was written. How far it is proven: <see cref="Sx1276Core{TDevice}"/> runs on
/// the simulated Pico (rp2040js) against a model of the chip and a second radio written from the data sheet
/// (tools/rp2040-sim/devices/sx1276.mjs). It has not been tried with a real module.
/// </para>
/// </remarks>
public struct Sx1276
{
    private Sx1276Core<SpiDevice> _core;

    /// <summary>
    /// The radio on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select (NSS) on
    /// <paramref name="cs"/> (made an output, high) and its reset pin on <paramref name="reset"/> (made an output, low,
    /// which holds it in reset until <see cref="Open"/>; -1 when it is not wired).
    /// </summary>
    public Sx1276(int bus, int cs, int reset = -1) => _core = new Sx1276Core<SpiDevice>(new SpiDevice(bus, cs, reset));

    /// <summary>
    /// Starts the radio on <paramref name="frequency"/> hertz (137 to 175, 410 to 525 or 779 to 1020 MHz, as far as the
    /// module and the law go), standing by: nothing is sent. Both sides need the same frequency,
    /// <paramref name="spreadingFactor"/> (7 to 12: each one more is slower and reaches further) and
    /// <paramref name="bandwidth"/> (narrower is slower and reaches further). <paramref name="codingRate"/> 5 to 8 is
    /// what 4 bits are sent as, and <paramref name="power"/> 2 to 17 dBm. True when a radio answered; false when none did
    /// or for a value out of range.
    /// </summary>
    public bool Open(int frequency, int spreadingFactor = 7, LoRaBandwidth bandwidth = LoRaBandwidth.Khz125,
        int codingRate = 5, int power = 2) =>
        _core.Open(frequency, spreadingFactor, bandwidth, codingRate, power);

    /// <summary>
    /// Marks this program's packets: radios with another <paramref name="word"/> (0 to 255) do not hear them, nor this one
    /// theirs. 18 after <see cref="Open"/>, the chip's own; 52 is LoRaWAN's. Not a protection: anyone can set it.
    /// </summary>
    public bool SyncWord(int word) => _core.SyncWord(word);

    /// <summary>
    /// Sends <paramref name="packet"/>, 1 to 255 bytes, and waits until it has gone: true then, false when the radio did not
    /// say so in time, for another length, or before <see cref="Open"/>. Listening stops for it and starts again after it;
    /// a packet received and not read is lost.
    /// </summary>
    public bool Send(params ReadOnlySpan<byte> packet) => _core.Send(packet);

    /// <summary>
    /// How long a packet of <paramref name="length"/> bytes (1 to 255) is on the air with the settings of
    /// <see cref="Open"/>, in microseconds (41_216 for 10 bytes at the usual ones); 0 for another length or before it. A
    /// duty cycle of 1% then means to stay quiet for 99 times that.
    /// </summary>
    public readonly int TimeOnAir(int length) => _core.TimeOnAir(length);

    /// <summary>Starts receiving, until <see cref="StopListening"/> or <see cref="Sleep"/>.</summary>
    public void StartListening() => _core.StartListening();

    /// <summary>Stops receiving: the radio stands by.</summary>
    public void StopListening() => _core.StopListening();

    /// <summary>True when a whole packet waits; a damaged one is dropped here. It does not wait.</summary>
    public bool Available => _core.Available;

    /// <summary>
    /// Takes the packet that waits into <paramref name="packet"/>, as much of it as fits: how many bytes were put there, 0
    /// when none waits. A packet may have 255 bytes. <see cref="Rssi"/> and <see cref="Snr"/> are then this packet's.
    /// </summary>
    public int Receive(Span<byte> packet) => _core.Receive(packet);

    /// <summary>How strong the last packet received was, in dBm: -30 is near, -120 about the end.</summary>
    public readonly int Rssi => _core.Rssi;

    /// <summary>How far the last packet received stood out of the noise, in dB: LoRa still hears it at -7 (spreading factor 7) to -20 (12).</summary>
    public readonly int Snr => _core.Snr;

    /// <summary>How many packets were dropped since <see cref="Open"/> because their CRC was wrong or missing.</summary>
    public readonly int Damaged => _core.Damaged;

    /// <summary>Puts the radio to sleep, which takes almost no current; <see cref="Send"/> and <see cref="StartListening"/> wake it.</summary>
    public void Sleep() => _core.Sleep();
}

/// <summary>The width of a LoRa signal: both sides need the same. The narrow ones need a more exact crystal than most modules have.</summary>
public enum LoRaBandwidth
{
    /// <summary>7.8 kHz.</summary>
    Khz8 = 0,

    /// <summary>10.4 kHz.</summary>
    Khz10 = 1,

    /// <summary>15.6 kHz.</summary>
    Khz16 = 2,

    /// <summary>20.8 kHz.</summary>
    Khz21 = 3,

    /// <summary>31.25 kHz.</summary>
    Khz31 = 4,

    /// <summary>41.7 kHz.</summary>
    Khz42 = 5,

    /// <summary>62.5 kHz.</summary>
    Khz62 = 6,

    /// <summary>125 kHz, what most use.</summary>
    Khz125 = 7,

    /// <summary>250 kHz.</summary>
    Khz250 = 8,

    /// <summary>500 kHz.</summary>
    Khz500 = 9,
}

/// <summary>
/// The logic of <see cref="Sx1276"/> over any <see cref="ISpiDevice"/> (its <see cref="ISpiDevice.Enable"/> is the reset
/// pin): the chip's registers, the settings, a packet's time. <see cref="Sx1276"/> runs it over a <see cref="SpiDevice"/>; a
/// test on .NET runs it over a fake radio. Its members do what <see cref="Sx1276"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each device type as a template, with no heap and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Sx1276Core<TDevice> where TDevice : struct, ISpiDevice
{
    // the registers (6.4)
    private const int Fifo = 0x00;
    private const int OpMode = 0x01;
    private const int FrfMsb = 0x06;              // then the middle and the low byte
    private const int PaConfig = 0x09;
    private const int Lna = 0x0C;
    private const int FifoAddrPtr = 0x0D;
    private const int FifoTxBaseAddr = 0x0E;
    private const int FifoRxBaseAddr = 0x0F;
    private const int FifoRxCurrentAddr = 0x10;
    private const int IrqFlags = 0x12;
    private const int RxNbBytes = 0x13;
    private const int PktSnrValue = 0x19;
    private const int PktRssiValue = 0x1A;
    private const int HopChannel = 0x1C;
    private const int ModemConfig1 = 0x1D;
    private const int ModemConfig2 = 0x1E;
    private const int PayloadLength = 0x22;
    private const int ModemConfig3 = 0x26;
    private const int SyncWordRegister = 0x39;
    private const int Version = 0x42;
    private const int WriteBit = 0x80;

    // bits and values
    private const int LongRange = 0x80;           // OpMode: LoRa, and the low band's registers below 525 MHz
    private const int LowFrequency = 0x08;
    private const int SleepMode = 0;
    private const int Standby = 1;
    private const int Transmit = 3;
    private const int ReceiveOn = 5;              // RXCONTINUOUS
    private const int ModeBits = 7;
    private const int Boost = 0x80;               // PaConfig: PA_BOOST
    private const int HighGain = 0x23;            // Lna: the highest gain to begin with, LnaBoostHf on
    private const int CrcOn = 0x04;               // ModemConfig2, and in HopChannel 0x40: the packet's own word on it
    private const int CrcOnPayload = 0x40;
    private const int SlowSymbols = 0x08;         // ModemConfig3: LowDataRateOptimize
    private const int AutomaticGain = 0x04;
    private const int RxDone = 0x40;              // IrqFlags
    private const int CrcError = 0x20;
    private const int TxDone = 0x08;
    private const int Chip = 0x12;
    private const int Word = 0x12;
    private const int Preamble = 8;               // symbols, the registers' reset value; the chip adds 4.25

    private const int Piece = 32;                 // the bytes of a packet in one transfer, on the stack

    private TDevice _device;
    private byte _mode;                           // OpMode without the mode's bits; 0: not open
    private byte _spreading;
    private byte _bandwidth;
    private byte _coding;                         // 1 to 4: 4/5 to 4/8
    private bool _listening;
    private sbyte _snr;                           // in quarters of a dB
    private byte _rssi;
    private int _damaged;

    /// <summary>The logic over <paramref name="device"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Sx1276Core(TDevice device) => _device = device;

    /// <inheritdoc cref="Sx1276.Open"/>
    public bool Open(int frequency, int spreadingFactor = 7, LoRaBandwidth bandwidth = LoRaBandwidth.Khz125,
        int codingRate = 5, int power = 2)
    {
        _mode = 0;
        _listening = false;
        _damaged = 0;
        _snr = 0;
        _rssi = 0;
        var low = frequency is >= 137_000_000 and <= 175_000_000 or >= 410_000_000 and <= 525_000_000;
        if (!(low || frequency is >= 779_000_000 and <= 1_020_000_000) || spreadingFactor is < 7 or > 12
            || (uint)bandwidth > (uint)LoRaBandwidth.Khz500 || codingRate is < 5 or > 8 || power is < 2 or > 17)
        {
            return false;
        }

        _device.Enable(false);
        _device.Wait(100);
        _device.Enable(true);
        _device.Wait(5_000);
        if (Read(Version) != Chip)
        {
            return false;
        }

        // LoRa mode is taken in sleep only; the chip wakes from its reset standing by in the other mode
        var mode = LongRange | (low ? LowFrequency : 0);
        Write(OpMode, SleepMode);
        Write(OpMode, mode | SleepMode);
        if (Read(OpMode) != (mode | SleepMode))
        {
            return false;
        }

        // frequency x 2^19 / 32 MHz, that is x 256 / 15625, in parts that stay within 32 bits
        var steps = frequency / 15_625 * 256 + frequency % 15_625 * 256 / 15_625;
        Write(FrfMsb, steps >> 16);
        Write(FrfMsb + 1, steps >> 8);
        Write(FrfMsb + 2, steps);
        Write(PaConfig, Boost | (power - 2));
        Write(FifoTxBaseAddr, 0);
        Write(FifoRxBaseAddr, 0);
        if (!low)
        {
            Write(Lna, HighGain);
        }

        _spreading = (byte)spreadingFactor;
        _bandwidth = (byte)bandwidth;
        _coding = (byte)(codingRate - 4);
        Write(ModemConfig1, _bandwidth << 4 | _coding << 1);
        Write(ModemConfig2, _spreading << 4 | CrcOn);
        Write(ModemConfig3, AutomaticGain | (Slow ? SlowSymbols : 0));
        Write(SyncWordRegister, Word);             // its reset value, for a radio whose reset pin is not wired
        _mode = (byte)mode;
        Enter(Standby);
        _device.Wait(1_000);                       // its crystal takes 250 us from sleep (2.5.2)
        return true;
    }

    /// <inheritdoc cref="Sx1276.SyncWord"/>
    public bool SyncWord(int word)
    {
        if (_mode == 0 || (uint)word > 255)
        {
            return false;
        }

        // the settings change while the radio stands by or sleeps (4.1.6)
        if (_listening)
        {
            Enter(Standby);
        }

        Write(SyncWordRegister, word);
        if (_listening)
        {
            StartListening();
        }

        return true;
    }

    /// <inheritdoc cref="Sx1276.Send"/>
    public bool Send(params ReadOnlySpan<byte> packet)
    {
        if (_mode == 0 || packet.Length is 0 or > 255)
        {
            return false;
        }

        if ((Read(OpMode) & ModeBits) == SleepMode)
        {
            Enter(Standby);
            _device.Wait(1_000);
        }
        else
        {
            Enter(Standby);
        }

        Write(IrqFlags, 0xFF);
        Write(FifoAddrPtr, 0);
        Write(PayloadLength, packet.Length);
        Span<byte> bytes = stackalloc byte[1 + Piece];
        for (var at = 0; at < packet.Length; at += Piece)
        {
            var count = packet.Length - at < Piece ? packet.Length - at : Piece;
            bytes[0] = WriteBit | Fifo;
            packet.Slice(at, count).CopyTo(bytes[1..]);
            _device.Transfer(bytes[..(1 + count)]);
        }

        Enter(Transmit);

        // looked at every 16th of the packet's time, for a quarter more than that and 20 ms
        var time = TimeOnAir(packet.Length);
        var step = (time >> 4) + 1_000;
        var sent = false;
        for (var i = 0; i < 20 && !sent; i++)
        {
            _device.Wait(step);
            sent = (Read(IrqFlags) & TxDone) != 0;
        }

        Write(IrqFlags, 0xFF);
        if (!sent)
        {
            Enter(Standby);                        // it does that itself when a packet has gone
        }

        if (_listening)
        {
            StartListening();
        }

        return sent;
    }

    /// <inheritdoc cref="Sx1276.TimeOnAir"/>
    public readonly int TimeOnAir(int length)
    {
        if (_mode == 0 || length is < 1 or > 255)
        {
            return 0;
        }

        // 4.1.1.7: 8 symbols, and as many blocks of coding rate + 4 as the rest of the bits need; with a CRC (16) and a header
        var bits = 8 * length - 4 * _spreading + 28 + 16;
        var block = 4 * (_spreading - (Slow ? 2 : 0));
        var symbols = Preamble + 4 + 8;
        while (bits > 0)
        {
            symbols += _coding + 4;
            bits -= block;
        }

        var symbol = Symbol;
        return symbols * symbol + (symbol >> 2);
    }

    /// <inheritdoc cref="Sx1276.StartListening"/>
    public void StartListening()
    {
        if (_mode == 0)
        {
            return;
        }

        Enter(Standby);
        Write(IrqFlags, 0xFF);
        Write(FifoAddrPtr, 0);
        Enter(ReceiveOn);
        _listening = true;
    }

    /// <inheritdoc cref="Sx1276.StopListening"/>
    public void StopListening()
    {
        _listening = false;
        if (_mode != 0)
        {
            Enter(Standby);
        }
    }

    /// <inheritdoc cref="Sx1276.Available"/>
    public bool Available
    {
        get
        {
            var flags = _mode == 0 ? 0 : Read(IrqFlags);
            if ((flags & RxDone) == 0)
            {
                return false;
            }

            if ((flags & CrcError) == 0 && (Read(HopChannel) & CrcOnPayload) != 0)
            {
                return true;
            }

            Write(IrqFlags, 0xFF);
            _damaged++;
            return false;
        }
    }

    /// <inheritdoc cref="Sx1276.Receive"/>
    public int Receive(Span<byte> packet)
    {
        if (!Available)
        {
            return 0;
        }

        Write(IrqFlags, 0xFF);                     // first, so that a packet that comes meanwhile is seen after this one
        var length = Read(RxNbBytes);
        _snr = (sbyte)Read(PktSnrValue);
        _rssi = (byte)Read(PktRssiValue);
        Write(FifoAddrPtr, Read(FifoRxCurrentAddr));
        if (length > packet.Length)
        {
            length = packet.Length;
        }

        Span<byte> bytes = stackalloc byte[1 + Piece];
        for (var at = 0; at < length; at += Piece)
        {
            var count = length - at < Piece ? length - at : Piece;
            bytes.Clear();
            bytes[0] = Fifo;
            _device.Transfer(bytes[..(1 + count)]);
            bytes.Slice(1, count).CopyTo(packet[at..]);
        }

        return length;
    }

    /// <inheritdoc cref="Sx1276.Rssi"/>
    public readonly int Rssi =>
        // 5.5.5: from -157 dBm at the high bands' input and -164 at the low ones', less the SNR when it is below 0
        _rssi == 0 ? 0 : ((_mode & LowFrequency) != 0 ? -164 : -157) + _rssi + (_snr < 0 ? _snr >> 2 : 0);

    /// <inheritdoc cref="Sx1276.Snr"/>
    public readonly int Snr => _snr >> 2;

    /// <inheritdoc cref="Sx1276.Damaged"/>
    public readonly int Damaged => _damaged;

    /// <inheritdoc cref="Sx1276.Sleep"/>
    public void Sleep()
    {
        _listening = false;
        if (_mode != 0)
        {
            Enter(SleepMode);
        }
    }

    /// <summary>A symbol's time in microseconds: 2 to the spreading factor chips, each 1 / bandwidth (4.1.1.4).</summary>
    private readonly int Symbol => (_bandwidth switch
    {
        0 => 128,                                  // 7.8125 kHz
        1 => 96,
        2 => 64,
        3 => 48,
        4 => 32,
        5 => 24,
        6 => 16,
        7 => 8,                                    // 125 kHz
        8 => 4,
        _ => 2,
    }) << _spreading;

    private readonly bool Slow => Symbol > 16_000;

    private void Enter(int mode) => Write(OpMode, _mode | mode);

    private int Read(int register)
    {
        Span<byte> bytes = [(byte)register, 0];
        _device.Transfer(bytes);
        return bytes[1];
    }

    private void Write(int register, int value)
    {
        Span<byte> bytes = [(byte)(WriteBit | register), (byte)value];
        _device.Transfer(bytes);
    }
}
