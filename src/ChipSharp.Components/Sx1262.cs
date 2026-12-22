using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An SX1262 LoRa radio on an SPI bus (Semtech's SX1262, and the modules made with it: Waveshare's Pico-LoRa-SX1262 and
/// Core1262, Ebyte's E22-900M22S, the radio of Heltec's WiFi LoRa 32 V3): packets of up to 255 bytes over long distances at
/// low speed, between radios with the same settings, an <see cref="Sx1276"/> among them. Plain LoRa packets, not LoRaWAN: no
/// network, no addresses, no encryption and no acknowledgements. <see cref="Spi.Open"/> the bus (mode 0, up to 16 MHz), make
/// one with its chip select, BUSY and reset pins and what its module needs, and <see cref="Open"/> it on a frequency that may
/// be used where you are:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
/// var radio = new Sx1262(bus: 0, cs: 17, busy: 21, reset: 20, tcxo: Sx1262Tcxo.Millivolts1800);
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
/// one band too. <see cref="TimeOnAir"/> says how long a packet takes, to keep to a duty cycle. The power is 2 dBm, unless
/// the program asks for more. Never send without an antenna.
/// </para>
/// <para>
/// The members are <see cref="Sx1276"/>'s, and mean the same: a program changes radio with the line that makes it. What is
/// new is what a module needs, which its maker says: the voltage of its TCXO when it has one (<see cref="Sx1262Tcxo"/>;
/// without it the chip has no clock, and <see cref="Open"/> says false with <see cref="Sx1262Error.Clock"/>), and how its
/// antenna switch is driven: by the chip's DIO2 pin, which most modules use, or by pins of the board (Ebyte's RXEN and TXEN).
/// docs/components/serial-bus-parts.md has the common modules by name.
/// </para>
/// <para>
/// The facts are Semtech's data sheet "SX1261/2" DS.SX1261-2.W.APP Rev. 1.2 (June 2019,
/// https://files.waveshare.com/upload/e/e1/DS_SX1261-2_V1.2.pdf): commands of an opcode and values (10, 11), each only while
/// the BUSY pin is low (8.3.1); the order of 14.2 to 14.4; a calibration of the whole chip once its clock is chosen (9.2.1),
/// and one of the image rejection for the band (table 9-2; between those bands, 4 MHz to each side, by the step of Semtech's
/// own driver); the remedies of chapter 15 for the 500 kHz bandwidth, the amplifier's clamp and the IQ setting (15.1, 15.2,
/// 15.4; 15.3 is for a header kind not used here). Two things are not in it, but in Semtech's driver
/// (github.com/Lora-net/sx126x_driver, sx126x_regs.h): how a sync word of one byte is written in the chip's two, and the
/// register that says whether a packet came with a CRC.
/// </para>
/// <para>
/// The power goes from -9 to 22 dBm (13.4.4), with the amplifier set as table 13-21 has it for 22 dBm, never beyond its
/// limits (13.1.14), and the chip's own current limit of 140 mA. A module with an amplifier of its own behind the chip
/// (Ebyte's E22-900M30S) sends far more than <c>power</c> says: read its manual. The spreading factors 5 and 6 are left out,
/// as an <see cref="Sx1276"/> does not understand them (6.1.1.1), and frequencies below 400 MHz, where the data sheet leaves
/// open which bandwidths work.
/// </para>
/// <para>
/// <see cref="Send"/> waits until the packet has gone, as long as <see cref="Sx1276.Send"/>; it gives up a quarter over the
/// packet's own time, and the chip stops by itself a little later. Between <see cref="StartListening"/> and
/// <see cref="StopListening"/> the chip receives by itself and keeps the last packet (<see cref="Available"/>,
/// <see cref="Receive"/>); one not read before the next has come is lost. The chip's DIO1 pin is high while a packet waits,
/// for a program that wants a pin's interrupt; this driver does not need it. Every wait for BUSY ends after some 0.1 s (0.2 s
/// on an Uno).
/// </para>
/// <para>
/// A packet received with a wrong CRC, or sent without one, is dropped and counted (<see cref="Damaged"/>), so the
/// other side must send a CRC, which some libraries do only when asked. The bytes a packet says it has are held to the
/// program's buffer.
/// </para>
/// <para>
/// 1.8 to 3.7 V: a 3.3 V part whose pins must not see 5 V, so an Uno needs level shifters. A struct of 32 bytes, no heap;
/// nothing stops the program: a value out of range says false, and one made with <c>default</c> has no pins, so
/// <see cref="Open"/> says false. <see cref="Open"/> and <see cref="Send"/> wait, so an interrupt handler cannot call them.
/// Not for an SX1261: its amplifier wants other settings.
/// </para>
/// <para>
/// How far it is proven: <see cref="Sx1262Core{TDevice}"/> runs on the simulated Pico (rp2040js) and Uno (avr8js) against a
/// model of the chip and a second radio written from the data sheet (tools/rp2040-sim/devices/sx1262.mjs). It has not been
/// tried with a real module, nor over the air with an SX1276.
/// </para>
/// </remarks>
public struct Sx1262
{
    private Sx1262Core<Sx1262Device> _core;

    /// <summary>
    /// The radio on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select (NSS) on
    /// <paramref name="cs"/> (made an output, high), its BUSY pin on <paramref name="busy"/> (made an input; it must be
    /// wired) and its reset pin on <paramref name="reset"/> (made an output, low, which holds it in reset until
    /// <see cref="Open"/>; -1 when it is not wired).
    /// </summary>
    /// <param name="bus">The SPI bus.</param>
    /// <param name="cs">The pin of NSS.</param>
    /// <param name="busy">The pin of BUSY.</param>
    /// <param name="reset">The pin of NRESET, or -1.</param>
    /// <param name="tcxo">The voltage of the module's TCXO, which the chip's DIO3 supplies; None for a module with a crystal.</param>
    /// <param name="dio2Switch">Whether DIO2 drives the module's antenna switch, high while it sends; no harm when it is not wired.</param>
    /// <param name="receiveEnable">A pin of the board wired to the antenna switch, high while it receives (Ebyte's RXEN), or -1.</param>
    /// <param name="transmitEnable">A pin of the board wired to the antenna switch, high while it sends (Ebyte's TXEN, when it is not wired to DIO2), or -1.</param>
    /// <param name="dcDc">Whether the module has the coils of the chip's DC-DC converter, which halves the receiver's current; false always works.</param>
    public Sx1262(int bus, int cs, int busy, int reset = -1, Sx1262Tcxo tcxo = Sx1262Tcxo.None, bool dio2Switch = true,
        int receiveEnable = -1, int transmitEnable = -1, bool dcDc = false) =>
        _core = new Sx1262Core<Sx1262Device>(new Sx1262Device(bus, cs, busy, reset, receiveEnable, transmitEnable), tcxo, dio2Switch, dcDc);

    /// <summary>
    /// Starts the radio on <paramref name="frequency"/> hertz (400 to 960 MHz, as far as the module and the law go), standing
    /// by: nothing is sent. Both sides need the same frequency, <paramref name="spreadingFactor"/> (7 to 12: each one more is
    /// slower and reaches further) and <paramref name="bandwidth"/> (narrower is slower and reaches further).
    /// <paramref name="codingRate"/> 5 to 8 is what 4 bits are sent as, and <paramref name="power"/> -9 to 22 dBm. True when
    /// the radio is ready; false when none answered, its clock did not start, or for a value out of range:
    /// <see cref="Error"/> says which.
    /// </summary>
    public bool Open(int frequency, int spreadingFactor = 7, LoRaBandwidth bandwidth = LoRaBandwidth.Khz125,
        int codingRate = 5, int power = 2) =>
        _core.Open(frequency, spreadingFactor, bandwidth, codingRate, power);

    /// <summary>
    /// Marks this program's packets: radios with another <paramref name="word"/> (0 to 255) do not hear them, nor this one
    /// theirs. 18 after <see cref="Open"/>, as an <see cref="Sx1276"/>'s; 52 is LoRaWAN's. Not a protection: anyone can set it.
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

    /// <summary>True when a whole packet waits; a damaged one is dropped here. It does not wait for one.</summary>
    public bool Available => _core.Available;

    /// <summary>
    /// Takes the packet that waits into <paramref name="packet"/>, as much of it as fits: how many bytes were put there, 0
    /// when none waits. A packet may have 255 bytes. <see cref="Rssi"/> and <see cref="Snr"/> are then this packet's.
    /// </summary>
    public int Receive(Span<byte> packet) => _core.Receive(packet);

    /// <summary>How strong the last packet received was, in dBm: -30 is near, -120 about the end; 0 before the first.</summary>
    public readonly int Rssi => _core.Rssi;

    /// <summary>How far the last packet received stood out of the noise, in dB: LoRa still hears it at -7 (spreading factor 7) to -20 (12).</summary>
    public readonly int Snr => _core.Snr;

    /// <summary>How many packets were dropped since <see cref="Open"/> because their CRC was wrong or missing.</summary>
    public readonly int Damaged => _core.Damaged;

    /// <summary>Why the last <see cref="Open"/>, <see cref="SyncWord"/> or <see cref="Send"/> said false, or a wait for BUSY ended in vain.</summary>
    public readonly Sx1262Error Error => _core.Error;

    /// <summary>
    /// Puts the radio to sleep, which takes almost no current; <see cref="Send"/> and <see cref="StartListening"/> wake it and
    /// set it up again, some 15 ms. A packet not read is lost.
    /// </summary>
    public void Sleep() => _core.Sleep();
}

/// <summary>
/// The voltage of an SX1262 module's TCXO, a crystal oscillator held exact over temperature, which the chip's DIO3 pin supplies
/// (data sheet, table 13-35). The module's maker says it. The supply must be 0.2 V more.
/// </summary>
public enum Sx1262Tcxo : byte
{
    /// <summary>The module has a plain crystal, or its TCXO has a supply of its own.</summary>
    None = 0,

    /// <summary>1.6 V.</summary>
    Millivolts1600 = 1,

    /// <summary>1.7 V: Waveshare's Pico-LoRa-SX1262 and Core1262.</summary>
    Millivolts1700 = 2,

    /// <summary>1.8 V: Ebyte's E22-900M22S, Heltec's WiFi LoRa 32 V3.</summary>
    Millivolts1800 = 3,

    /// <summary>2.2 V.</summary>
    Millivolts2200 = 4,

    /// <summary>2.4 V.</summary>
    Millivolts2400 = 5,

    /// <summary>2.7 V.</summary>
    Millivolts2700 = 6,

    /// <summary>3.0 V.</summary>
    Millivolts3000 = 7,

    /// <summary>3.3 V, which needs a supply of 3.5 V.</summary>
    Millivolts3300 = 8,
}

/// <summary>Why an <see cref="Sx1262"/> said false.</summary>
public enum Sx1262Error : byte
{
    /// <summary>Nothing failed.</summary>
    None = 0,

    /// <summary>A value out of range, or a packet of 0 or more than 255 bytes. Nothing was sent.</summary>
    Argument = 1,

    /// <summary>Not open: <see cref="Sx1262.Open"/> was not called, or said false.</summary>
    NotOpen = 2,

    /// <summary>The BUSY pin stayed high: the module has no power, or BUSY is wired to another pin.</summary>
    Busy = 3,

    /// <summary>Nothing answered on the SPI bus as an SX1262 does: a wire of the bus or the chip select is wrong.</summary>
    NoAnswer = 4,

    /// <summary>The chip's 32 MHz clock did not start: the wrong <see cref="Sx1262Tcxo"/> for this module.</summary>
    Clock = 5,

    /// <summary>The chip said that its calibration or its synthesizer failed.</summary>
    Calibration = 6,

    /// <summary>The packet had not gone in time.</summary>
    Timeout = 7,
}

/// <summary>
/// An SX1262 as its logic reaches it: an SPI device (its <see cref="ISpiDevice.Enable"/> is the reset pin), its BUSY pin, and
/// the pins of the antenna switch.
/// </summary>
public interface ISx1262Device : ISpiDevice
{
    /// <summary>True while the BUSY pin is high: the chip takes no command.</summary>
    bool Busy { get; }

    /// <summary>Turns the antenna switch to the receiver, to the sender, or to neither.</summary>
    void Antenna(bool receive, bool transmit);
}

/// <summary>An SX1262 on an SPI bus of the board, through <see cref="SpiDevice"/> and <see cref="Pin"/>.</summary>
/// <remarks>A readonly struct of 6 bytes. One made with <c>default</c> has no pins and is always busy, so nothing is sent to it.</remarks>
public readonly struct Sx1262Device : ISx1262Device
{
    private readonly SpiDevice _spi;
    private readonly byte _busy;                  // each pin + 1; 0: none
    private readonly byte _receive;
    private readonly byte _transmit;

    /// <summary>The chip's pins, as <see cref="Sx1262"/>'s constructor says; the antenna switch's are made outputs, low.</summary>
    public Sx1262Device(int bus, int cs, int busy, int reset = -1, int receiveEnable = -1, int transmitEnable = -1)
    {
        _spi = new SpiDevice(bus, cs, reset);
        _busy = Stored(busy);
        _receive = Stored(receiveEnable);
        _transmit = Stored(transmitEnable);
        if (_busy != 0)
        {
            Pin.Input(busy);
        }

        Low(_receive);
        Low(_transmit);
    }

    /// <inheritdoc/>
    public bool Busy => _busy == 0 || Pin.Read(_busy - 1);

    /// <inheritdoc/>
    public void Transfer(Span<byte> bytes) => _spi.Transfer(bytes);

    /// <inheritdoc/>
    public void Enable(bool high) => _spi.Enable(high);

    /// <inheritdoc/>
    public void Wait(int microseconds) => _spi.Wait(microseconds);

    /// <inheritdoc/>
    public void Antenna(bool receive, bool transmit)
    {
        // the one that goes low first, so that both are never high
        if (_receive != 0 && !receive)
        {
            Pin.Write(_receive - 1, false);
        }

        if (_transmit != 0)
        {
            Pin.Write(_transmit - 1, transmit);
        }

        if (_receive != 0 && receive)
        {
            Pin.Write(_receive - 1, true);
        }
    }

    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;

    private static void Low(byte stored)
    {
        if (stored != 0)
        {
            Pin.Write(stored - 1, false);
            Pin.Output(stored - 1);
        }
    }
}

/// <summary>
/// The logic of <see cref="Sx1262"/> over any <see cref="ISx1262Device"/>: the chip's commands, the settings, a packet's time.
/// <see cref="Sx1262"/> runs it over an <see cref="Sx1262Device"/>; a test on .NET runs it over a fake radio. Its members do
/// what <see cref="Sx1262"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each device type as a template, with no heap and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Sx1262Core<TDevice> where TDevice : struct, ISx1262Device
{
    // the commands (11)
    private const byte ClearIrqStatus = 0x02;
    private const byte ClearDeviceErrors = 0x07;
    private const byte SetDioIrqParams = 0x08;
    private const byte WriteRegister = 0x0D;
    private const byte WriteBuffer = 0x0E;
    private const byte GetIrqStatus = 0x12;
    private const byte GetRxBufferStatus = 0x13;
    private const byte GetPacketStatus = 0x14;
    private const byte GetDeviceErrors = 0x17;
    private const byte ReadRegister = 0x1D;
    private const byte ReadBuffer = 0x1E;
    private const byte SetStandby = 0x80;
    private const byte SetRx = 0x82;
    private const byte SetTx = 0x83;
    private const byte SetSleep = 0x84;
    private const byte SetRfFrequency = 0x86;
    private const byte Calibrate = 0x89;
    private const byte SetPacketType = 0x8A;
    private const byte SetModulationParams = 0x8B;
    private const byte SetPacketParams = 0x8C;
    private const byte SetTxParams = 0x8E;
    private const byte SetBufferBaseAddress = 0x8F;
    private const byte SetPaConfig = 0x95;
    private const byte SetRegulatorMode = 0x96;
    private const byte SetDio3AsTcxoCtrl = 0x97;
    private const byte CalibrateImage = 0x98;
    private const byte SetDio2AsRfSwitchCtrl = 0x9D;
    private const byte GetStatus = 0xC0;

    // the registers (12.1; HeaderCrc: Semtech's sx126x_regs.h)
    private const int IqPolarity = 0x0736;
    private const int SyncWordRegister = 0x0740;  // and the one after it
    private const int HeaderCrc = 0x076B;
    private const int TxModulation = 0x0889;
    private const int RxGain = 0x08AC;
    private const int TxClamp = 0x08D8;

    // values
    private const byte StandbyRc = 0;
    private const byte StandbyXosc = 1;
    private const int TxDone = 0x01;              // the IRQs (table 13-29), in the low byte; Timeout is bit 9
    private const int RxDone = 0x02;
    private const int CrcError = 0x40;
    private const int TimedOut = 0x200;
    private const int CrcOnPayload = 0x10;        // HeaderCrc
    private const int ClockError = 0x20;          // GetDeviceErrors (table 13-85): XOSC_START_ERR
    private const int CalibrationErrors = 0x4F;   // RC64K, RC13M, PLL, ADC, PLL_LOCK; a failed image calibration only hears worse
    private const byte Boosted = 0x96;            // RxGain (9.6)
    private const byte Ramp200 = 0x04;            // SetTxParams: the amplifier's ramp, 200 us
    private const int TcxoSteps = 320;            // 5 ms for the TCXO to settle, in steps of 15.625 us: what Zephyr's boards give it
    private const int Word = 0x12;
    private const int Preamble = 8;               // symbols, an SX1276's; the chip adds 4.25
    private const int Longest = 255;

    private const int Piece = 32;                 // the bytes of a packet in one transfer, on the stack

    private const byte Closed = 0;                // _state
    private const byte Ready = 1;
    private const byte Asleep = 2;

    private TDevice _device;
    private readonly Sx1262Tcxo _tcxo;
    private readonly bool _dio2Switch;
    private readonly bool _dcDc;
    private byte _state;
    private int _frequency;
    private byte _spreading;
    private byte _bandwidth;
    private byte _coding;                         // 1 to 4: 4/5 to 4/8
    private sbyte _power;
    private byte _word;
    private bool _listening;
    private sbyte _snr;                           // in quarters of a dB
    private byte _rssi;                           // in halves of a dB below 0 dBm
    private Sx1262Error _error;
    private int _damaged;

    /// <summary>The logic over <paramref name="device"/> for a module as <see cref="Sx1262"/>'s constructor describes it: nothing is sent until <see cref="Open"/>.</summary>
    public Sx1262Core(TDevice device, Sx1262Tcxo tcxo = Sx1262Tcxo.None, bool dio2Switch = true, bool dcDc = false)
    {
        _device = device;
        _tcxo = tcxo;
        _dio2Switch = dio2Switch;
        _dcDc = dcDc;
    }

    /// <inheritdoc cref="Sx1262.Open"/>
    public bool Open(int frequency, int spreadingFactor = 7, LoRaBandwidth bandwidth = LoRaBandwidth.Khz125,
        int codingRate = 5, int power = 2)
    {
        _state = Closed;
        _listening = false;
        _damaged = 0;
        _snr = 0;
        _rssi = 0;
        if (frequency is < 400_000_000 or > 960_000_000 || spreadingFactor is < 7 or > 12
            || (uint)bandwidth > (uint)LoRaBandwidth.Khz500 || codingRate is < 5 or > 8 || power is < -9 or > 22
            || _tcxo > Sx1262Tcxo.Millivolts3300)
        {
            return Failed(Sx1262Error.Argument);
        }

        _frequency = frequency;
        _spreading = (byte)spreadingFactor;
        _bandwidth = (byte)bandwidth;
        _coding = (byte)(codingRate - 4);
        _power = (sbyte)power;
        _word = Word;

        // the reset wants 100 us typically (8.1), the start after it 3.5 ms typically (table 8-2): ten and three times that
        _device.Antenna(receive: false, transmit: false);
        _device.Enable(false);
        _device.Wait(1_000);
        _device.Enable(true);
        _device.Wait(10_000);
        return Wake();
    }

    /// <inheritdoc cref="Sx1262.SyncWord"/>
    public bool SyncWord(int word)
    {
        if (_state == Closed || (uint)word > 255)
        {
            return Failed(_state == Closed ? Sx1262Error.NotOpen : Sx1262Error.Argument);
        }

        _error = Sx1262Error.None;
        _word = (byte)word;
        if (_state == Asleep)
        {
            return true;                           // it is sent when the radio wakes
        }

        if (!Command(SetStandby, StandbyRc) || !SendWord())
        {
            return false;
        }

        if (_listening)
        {
            StartListening();
        }

        return true;
    }

    /// <inheritdoc cref="Sx1262.Send"/>
    public bool Send(params ReadOnlySpan<byte> packet)
    {
        if (_state == Closed || packet.Length is 0 or > Longest)
        {
            return Failed(_state == Closed ? Sx1262Error.NotOpen : Sx1262Error.Argument);
        }

        _error = Sx1262Error.None;
        var sent = Awake() && Command(SetStandby, StandbyRc) && Clear() && Lengths(packet.Length) && Fill(packet);
        if (sent)
        {
            // 15.1: before every packet, bit 2 low for 500 kHz and high for the others
            Change(TxModulation, 0x04, _bandwidth == (byte)LoRaBandwidth.Khz500 ? 0 : 0x04);

            // the chip's own time-out, past this one's: it does not go on sending when the program has stopped
            var time = TimeOnAir(packet.Length);
            var steps = (time + (time >> 2) + 100_000) / 125 * 8;                  // of 15.625 us
            steps = steps > 0xFFFFFF ? 0xFFFFFF : steps;
            _device.Antenna(receive: false, transmit: true);
            sent = Command(SetTx, (byte)(steps >> 16), (byte)(steps >> 8), (byte)steps) && Gone(time);
            Command(SetStandby, StandbyRc);        // it does that itself when a packet has gone
            _device.Antenna(receive: false, transmit: false);
            Clear();
        }

        // before listening again, which may fail for a reason of its own
        var error = sent ? Sx1262Error.None : _error == Sx1262Error.None ? Sx1262Error.Timeout : _error;
        if (_listening)
        {
            StartListening();
        }

        _error = error;
        return sent;
    }

    /// <inheritdoc cref="Sx1262.TimeOnAir"/>
    public readonly int TimeOnAir(int length)
    {
        if (_state == Closed || length is < 1 or > Longest)
        {
            return 0;
        }

        // 6.1.4: 8 symbols, and as many blocks of coding rate + 4 as the rest of the bits need; with a CRC (16) and a header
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

    /// <inheritdoc cref="Sx1262.StartListening"/>
    public void StartListening()
    {
        if (_state == Closed)
        {
            _error = Sx1262Error.NotOpen;
            return;
        }

        // the length is the longest packet taken (table 13-68); with this time-out it receives until told otherwise (13.1.5)
        _listening = Awake() && Command(SetStandby, StandbyRc) && Clear() && Lengths(Longest);
        if (_listening)
        {
            _device.Antenna(receive: true, transmit: false);
            _listening = Command(SetRx, 0xFF, 0xFF, 0xFF);
        }
    }

    /// <inheritdoc cref="Sx1262.StopListening"/>
    public void StopListening()
    {
        _listening = false;
        if (_state == Ready)
        {
            Command(SetStandby, StandbyRc);
            _device.Antenna(receive: false, transmit: false);
        }
    }

    /// <inheritdoc cref="Sx1262.Available"/>
    public bool Available
    {
        get
        {
            // not of a radio that sleeps: its chip select would wake it
            var flags = _state == Ready ? Flags() : 0;
            if ((flags & RxDone) == 0)
            {
                return false;
            }

            if ((flags & CrcError) == 0 && (Read(HeaderCrc) & CrcOnPayload) != 0)
            {
                return true;
            }

            Clear();
            _damaged++;
            return false;
        }
    }

    /// <inheritdoc cref="Sx1262.Receive"/>
    public int Receive(Span<byte> packet)
    {
        if (!Available || !Clear())                // first, so that a packet that comes meanwhile is seen after this one
        {
            return 0;
        }

        Span<byte> bytes = stackalloc byte[3 + Piece];
        bytes.Clear();
        bytes[0] = GetPacketStatus;
        if (!Exchange(bytes[..5]))
        {
            return 0;
        }

        // the packet's own strength is the third value, which below the noise is less than the first, the channel's
        _snr = (sbyte)bytes[3];
        _rssi = _snr < 0 ? bytes[4] : bytes[2];
        bytes.Clear();
        bytes[0] = GetRxBufferStatus;
        if (!Exchange(bytes[..4]))
        {
            return 0;
        }

        int length = bytes[2];
        int start = bytes[3];
        if (length > packet.Length)
        {
            length = packet.Length;
        }

        for (var at = 0; at < length; at += Piece)
        {
            var count = length - at < Piece ? length - at : Piece;
            bytes.Clear();
            bytes[0] = ReadBuffer;
            bytes[1] = (byte)(start + at);         // the buffer of 256 bytes goes round
            if (!Exchange(bytes[..(3 + count)]))
            {
                return 0;
            }

            bytes.Slice(3, count).CopyTo(packet[at..]);
        }

        return length;
    }

    /// <inheritdoc cref="Sx1262.Rssi"/>
    public readonly int Rssi => -(_rssi >> 1);

    /// <inheritdoc cref="Sx1262.Snr"/>
    public readonly int Snr => _snr >> 2;

    /// <inheritdoc cref="Sx1262.Damaged"/>
    public readonly int Damaged => _damaged;

    /// <inheritdoc cref="Sx1262.Error"/>
    public readonly Sx1262Error Error => _error;

    /// <inheritdoc cref="Sx1262.Sleep"/>
    public void Sleep()
    {
        _listening = false;
        if (_state != Ready)
        {
            return;
        }

        // without its settings, which Wake sends again; it hears nothing for about 500 us while it goes to sleep (13.1.1)
        Command(SetStandby, StandbyRc);
        _device.Antenna(receive: false, transmit: false);
        if (Command(SetSleep, 0))
        {
            _state = Asleep;
            _device.Wait(1_000);
        }
    }

    /// <summary>A symbol's time in microseconds: 2 to the spreading factor chips, each 1 / bandwidth (6.1.1.1).</summary>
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

    /// <summary>The low data rate setting: for a symbol of 16.38 ms or more (6.1.1.4), an SX1276's rule too.</summary>
    private readonly bool Slow => Symbol > 16_000;

    private bool Awake() => _state == Ready || Wake();

    /// <summary>Wakes the chip, if it sleeps, with its chip select (9.3), and sends it every setting.</summary>
    private bool Wake()
    {
        Span<byte> bytes = [GetStatus, 0];
        _device.Transfer(bytes);

        // the clock first: a TCXO's supply, then the calibration, which failed at the start without it (9.2.1)
        _error = Sx1262Error.None;
        if (!Command(SetStandby, StandbyRc)
            || (_dcDc && !Command(SetRegulatorMode, 1))
            || !Command(ClearDeviceErrors, 0, 0)
            || (_tcxo != Sx1262Tcxo.None && !Command(SetDio3AsTcxoCtrl, (byte)(_tcxo - 1), 0, TcxoSteps >> 8, TcxoSteps & 0xFF))
            || !Command(Calibrate, 0x7F)
            || !ImageCalibration()
            || (_dio2Switch && !Command(SetDio2AsRfSwitchCtrl, 1))
            || !Command(SetPacketType, 1))         // LoRa
        {
            return false;
        }

        // an answer: the sync word read back
        if (!SendWord())
        {
            return false;
        }

        // the frequency x 2^25 / 32 MHz, that is x 16384 / 15625, in parts that stay within 32 bits (13.4.1)
        var steps = _frequency / 15_625 * 16_384 + _frequency % 15_625 * 16_384 / 15_625;

        // 22 dBm's settings of the amplifier (table 13-21), then the power
        if (!Command(SetRfFrequency, (byte)(steps >> 24), (byte)(steps >> 16), (byte)(steps >> 8), (byte)steps)
            || !Command(SetPaConfig, 0x04, 0x07, 0x00, 0x01)
            || !Command(SetTxParams, (byte)_power, Ramp200)
            || !Command(SetBufferBaseAddress, 0, 0)
            || !Command(SetModulationParams, _spreading, Bandwidth(_bandwidth), _coding, Slow ? (byte)1 : (byte)0)
            || !Lengths(Longest)
            || !Command(SetDioIrqParams, TimedOut >> 8, TxDone | RxDone | CrcError, 0, RxDone, 0, 0, 0, 0))
        {
            return false;
        }

        Change(TxClamp, 0x1E, 0x1E);               // 15.2
        Change(IqPolarity, 0x04, 0x04);            // 15.4
        Change(RxGain, 0xFF, Boosted);             // the receiver's better gain, which costs 0.6 mA

        // the clock has to start for this mode; what went wrong until here
        if (!Command(SetStandby, StandbyXosc))
        {
            return false;
        }

        Span<byte> errors = [GetDeviceErrors, 0, 0, 0];
        if (!Exchange(errors) || !Command(SetStandby, StandbyRc))
        {
            return false;
        }

        if ((errors[3] & (ClockError | CalibrationErrors)) != 0)
        {
            return Failed((errors[3] & ClockError) != 0 ? Sx1262Error.Clock : Sx1262Error.Calibration);
        }

        _state = Ready;
        return true;
    }

    /// <summary>
    /// The image calibration for the band the frequency is in (table 9-2), from and to a frequency in steps of 4 MHz; outside
    /// the table's bands, 4 MHz or more to each side.
    /// </summary>
    private bool ImageCalibration()
    {
        var megahertz = _frequency / 1_000_000;
        var (from, to) = megahertz switch
        {
            >= 430 and <= 440 => (0x6B, 0x6F),
            >= 470 and <= 510 => (0x75, 0x81),
            >= 779 and <= 787 => (0xC1, 0xC5),
            >= 863 and <= 870 => (0xD7, 0xDB),
            >= 902 and <= 928 => (0xE1, 0xE9),
            _ => (megahertz / 4 - 1, megahertz / 4 + 2),
        };
        return Command(CalibrateImage, (byte)from, (byte)to);
    }

    /// <summary><see cref="LoRaBandwidth"/> as table 13-48 numbers it.</summary>
    private static byte Bandwidth(byte bandwidth) => bandwidth switch
    {
        0 => 0x00,
        1 => 0x08,
        2 => 0x01,
        3 => 0x09,
        4 => 0x02,
        5 => 0x0A,
        6 => 0x03,
        7 => 0x04,
        8 => 0x05,
        _ => 0x06,
    };

    /// <summary>
    /// The sync word, whose two halves the chip has in the top halves of two registers, 4 below each (18, 0x12: 0x14 and
    /// 0x24; 52, 0x34: 0x34 and 0x44), and reads it back: false when nothing answers.
    /// </summary>
    private bool SendWord()
    {
        var high = (byte)((_word & 0xF0) | 4);
        var low = (byte)((_word << 4) | 4);
        if (!Command(WriteRegister, SyncWordRegister >> 8, SyncWordRegister & 0xFF, high, low))
        {
            return false;
        }

        Span<byte> bytes = [ReadRegister, SyncWordRegister >> 8, SyncWordRegister & 0xFF, 0, 0, 0];
        return Exchange(bytes) && ((bytes[4] == high && bytes[5] == low) || Failed(Sx1262Error.NoAnswer));
    }

    /// <summary>The form of the packets: an explicit header, a CRC, and the length to send or the most to receive (13.4.6.2).</summary>
    private bool Lengths(int length) => Command(SetPacketParams, 0, Preamble, 0, (byte)length, 1, 0);

    /// <summary>The packet into the chip's buffer.</summary>
    private bool Fill(ReadOnlySpan<byte> packet)
    {
        Span<byte> bytes = stackalloc byte[2 + Piece];
        for (var at = 0; at < packet.Length; at += Piece)
        {
            var count = packet.Length - at < Piece ? packet.Length - at : Piece;
            bytes[0] = WriteBuffer;
            bytes[1] = (byte)at;
            packet.Slice(at, count).CopyTo(bytes[2..]);
            if (!Exchange(bytes[..(2 + count)]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Waits until a packet of <paramref name="time"/> microseconds has gone, looking at every 16th of it, for a quarter more than that and 20 ms.</summary>
    private bool Gone(int time)
    {
        var step = (time >> 4) + 1_000;
        for (var i = 0; i < 20; i++)
        {
            _device.Wait(step);
            var flags = Flags();
            if ((flags & (TxDone | TimedOut)) != 0)
            {
                return (flags & TxDone) != 0;
            }
        }

        return false;
    }

    private bool Clear() => Command(ClearIrqStatus, 0x03, 0xFF);

    private int Flags()
    {
        Span<byte> bytes = [GetIrqStatus, 0, 0, 0];
        return Exchange(bytes) ? bytes[2] << 8 | bytes[3] : 0;
    }

    private int Read(int register)
    {
        Span<byte> bytes = [ReadRegister, (byte)(register >> 8), (byte)register, 0, 0];
        return Exchange(bytes) ? bytes[4] : 0;
    }

    /// <summary>The bits <paramref name="mask"/> of a register to <paramref name="value"/>, the others as they are.</summary>
    private void Change(int register, int mask, int value)
    {
        var now = Read(register);
        Command(WriteRegister, (byte)(register >> 8), (byte)register, (byte)((now & ~mask) | value));
    }

    /// <summary>One command and its values, once the chip is ready for it.</summary>
    private bool Command(params ReadOnlySpan<byte> command)
    {
        Span<byte> bytes = stackalloc byte[9];
        command.CopyTo(bytes);
        return Exchange(bytes[..command.Length]);
    }

    /// <summary>
    /// One transfer once BUSY is low: it rises at most 600 ns after the one before (8.3.1), and stays so while the chip works,
    /// 9 ms typically at the longest here (a TCXO's 5 ms and the calibration's 3.5; the data sheet gives no longest time). False
    /// after 0.1 s or a little more.
    /// </summary>
    private bool Exchange(Span<byte> bytes)
    {
        _device.Wait(1);
        for (var i = 0; i < 10_000; i++)
        {
            if (!_device.Busy)
            {
                _device.Transfer(bytes);
                return true;
            }

            _device.Wait(10);
        }

        return Failed(Sx1262Error.Busy);
    }

    private bool Failed(Sx1262Error error)
    {
        _error = error;
        return false;
    }
}
