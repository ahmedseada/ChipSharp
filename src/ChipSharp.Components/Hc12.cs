using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An HC-12 radio module on a serial port: a 433 MHz transceiver (433.4 to 473.0 MHz) that sends what the program writes
/// to its UART through the air to another HC-12, and gives the program what that one sent, so two boards talk as over a
/// serial cable, up to some hundreds of metres. With its SET pin wired the driver also sets its channel, power, mode and
/// speed, in the module's command mode:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);              // the module's RXD on GPIO 4, its TXD on GPIO 5
/// var radio = new Hc12(port: 1, set: 6);               // its SET pin on GPIO 6 (-1: not wired)
/// if (radio.Open()) { radio.Channel(21); radio.Power(Hc12Power.Plus11Dbm); }
/// radio.WriteByte((byte)'A');                          // to the other module
/// var c = radio.ReadByte();                            // what it sent; -1 when nothing came
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The module as HC Tech's "HC-12 Wireless RF UART Communication Module V2.4 User Manual" (2016-12-02) has it: 9600 baud
/// 8N1, channel 001 (433.4 MHz), mode FU3 and 20 dBm from the factory; two modules talk when their channel, mode and
/// speed are the same, half duplex. SET (pin 5, "the low level is effective", with its own 10 kOhm pull-up) low puts it in
/// command mode at the speed it has, "need to wait for the 40ms to send AT command", and high back, "need to wait for the
/// 80ms to enter the UART transmission mode"; after leaving command mode the module is reset, and needs "at least 200mS
/// before entering the AT command mode again". The commands, with no line end, and their replies: <c>AT</c>
/// <c>OK</c>; <c>AT+C021</c> <c>OK+C021</c> (channel 1 to 127, 400 kHz apart; past 100 the range "is not guaranteed");
/// <c>AT+P5</c> <c>OK+P5</c> (power 1 to 8: -1, 2, 5, 8, 11, 14, 17, 20 dBm); <c>AT+FU3</c> <c>OK+FU3</c> (the mode);
/// <c>AT+B19200</c> <c>OK+B19200</c> (the speed: 1200 to 115200); <c>AT+RC</c> <c>OK+RC001</c> (the channel it has);
/// <c>AT+SLEEP</c> <c>OK+SLEEP</c> (asleep once out of command mode, about 22 uA, until the next time in it);
/// <c>AT+DEFAULT</c> <c>OK+DEFAULT</c>. Every change stays when the power goes.
/// </para>
/// <para>
/// The driver pulls SET low for each command and lets it go after (<see cref="Pin.Low"/>, <see cref="Pin.Release"/>:
/// never driven high, so a 5 V board does not drive the module's 3.3 V pin), waiting the manual's 40 ms before the
/// command and 200 ms after it, so the UART stays at one speed and the module is back in transparent mode when a command
/// returns. A command says true when the module gave its reply within 500 ms. Without SET, <see cref="Open"/> sends
/// nothing and says true, and the commands say false: the module is used as it was set. Each command takes a quarter of a
/// second: set the module up at the program's start.
/// </para>
/// <para>
/// The modes (<see cref="Hc12Mode"/>): FU3, full speed, the air's rate following the UART's (5000 bps at 1200 to 2400
/// baud, up to 236000 bps at 115200), the further the slower; FU1, power saving (3.6 mA idle), 250000 bps in the air;
/// FU2, the most power saving (80 uA idle), 1200 to 4800 baud only (a faster speed is taken down to 4800), packets of up
/// to 20 bytes some seconds apart; FU4, the longest range, the UART at 1200 baud (set so by the mode) and 500 bps in the
/// air, packets of up to 60 bytes. After <see cref="Mode"/> or <see cref="Baud"/> open the UART at the module's new
/// speed. What goes through the air may lose bytes ("it is best to have an answer response and retransmission
/// mechanism"): a protocol of the program's own makes sure.
/// </para>
/// <para>
/// The module takes 3.2 to 5.5 V, at least 200 mA when it sends; its RXD and TXD are 3.3 V logic, each with 1 kOhm in
/// series inside, so a 5 V board's TX reaches it through that (the manual's MCU circuit wires them straight). It sends on
/// 433 MHz: use it where the band is open to such modules, at the power and on the channels allowed there.
/// </para>
/// <para>
/// A struct of the port, the pin and a few fields: keep it in one variable. The commands wait, so an interrupt handler
/// calls none of them. No heap, nothing allocates, nothing stops the program. The logic is <see cref="Hc12Core{TPort,
/// TPins}"/>, which runs on .NET too, so a test drives it against a model of the module; the driver runs on the simulated
/// Pico with one written from the manual (tools/rp2040-sim/devices/hc12.mjs: <c>--serial 1=hc12@6</c>), which answers the
/// commands and sends back what it hears. It has not been tried with real modules.
/// </para>
/// </remarks>
public struct Hc12 : ISerialPort
{
    private Hc12Core<UartPort, Hc12Pins> _core;

    /// <summary>
    /// The module on UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has set up at the
    /// module's speed (9600 from the factory), its SET pin on <paramref name="set"/> (let go: high, the transparent mode;
    /// -1 when it is not wired).
    /// </summary>
    public Hc12(int port, int set = -1) =>
        _core = new Hc12Core<UartPort, Hc12Pins>(new UartPort(port), new Hc12Pins(set));

    /// <summary>
    /// With SET: command mode, <c>AT</c> until the module answers <c>OK</c>, at most <paramref name="timeoutMilliseconds"/>
    /// (1 second unless the call says), transparent mode again: true when it answered. Without SET: true, nothing sent.
    /// </summary>
    public bool Open(int timeoutMilliseconds = 1_000) => _core.Open(timeoutMilliseconds);

    /// <summary>
    /// Sets the channel, 1 to 127 (<c>AT+C021</c>): 433.4 MHz + 400 kHz for each above 1 (<see cref="Hc12.Kilohertz"/>).
    /// True when the module took it; false before <see cref="Open"/>, without SET, for another channel, or when it did not
    /// answer.
    /// </summary>
    public bool Channel(int channel) => _core.Channel(channel);

    /// <summary>The power it sends with (<c>AT+P1</c> to <c>AT+P8</c>): true when it took it; false as for <see cref="Channel"/>.</summary>
    public bool Power(Hc12Power power) => _core.Power(power);

    /// <summary>
    /// The mode (<c>AT+FU1</c> to <c>AT+FU4</c>): true when it took it; then open the UART at the speed the mode left
    /// (FU4: 1200; FU2: 4800 at most). False as for <see cref="Channel"/>.
    /// </summary>
    public bool Mode(Hc12Mode mode) => _core.Mode(mode);

    /// <summary>
    /// The UART's speed, 1200, 2400, 4800, 9600, 19200, 38400, 57600 or 115200 (<c>AT+B</c>): true when it took it; then
    /// open the UART at the new speed. False as for <see cref="Channel"/>, or for another speed.
    /// </summary>
    public bool Baud(int baud) => _core.Baud(baud);

    /// <summary>The channel the module has, 1 to 127 (<c>AT+RC</c>); -1 before <see cref="Open"/>, without SET, or when it did not answer.</summary>
    public int ReadChannel() => _core.ReadChannel();

    /// <summary>
    /// Puts the module to sleep once out of command mode (<c>AT+SLEEP</c>, about 22 uA): it neither sends nor hears until
    /// <see cref="Wake"/>. True when it took it; false as for <see cref="Channel"/>.
    /// </summary>
    public bool Sleep() => _core.Sleep();

    /// <summary>Wakes the module from <see cref="Sleep"/>: command mode and back. False before <see cref="Open"/> or without SET.</summary>
    public bool Wake() => _core.Wake();

    /// <summary>
    /// The factory's settings again (<c>AT+DEFAULT</c>): 9600 baud, channel 1, FU3, 20 dBm; then open the UART at 9600.
    /// True when it took it; false as for <see cref="Channel"/>.
    /// </summary>
    public bool FactoryDefaults() => _core.FactoryDefaults();

    /// <summary>The next byte the other module sent (0 to 255), or -1 when none has come.</summary>
    public int ReadByte() => _core.ReadByte();

    /// <summary>Sends <paramref name="value"/> to the other module.</summary>
    public void WriteByte(byte value) => _core.WriteByte(value);

    /// <summary>The frequency of <paramref name="channel"/> (1 to 127) in kilohertz: 433400 + 400 × (channel - 1); 0 for another.</summary>
    public static int Kilohertz(int channel) => channel is >= 1 and <= 127 ? 433_400 + 400 * (channel - 1) : 0;

    /// <summary>The frequency of <paramref name="channel"/> in whole megahertz, for a line of text (433 for channel 1); 0 for another channel.</summary>
    public static int Megahertz(int channel) => Kilohertz(channel) / 1000;
}

/// <summary>The power an <see cref="Hc12"/> sends with (its <c>AT+P</c>), from the lowest to the factory's.</summary>
public enum Hc12Power
{
    /// <summary>-1 dBm (<c>AT+P1</c>).</summary>
    Minus1Dbm = 1,

    /// <summary>2 dBm (<c>AT+P2</c>).</summary>
    Plus2Dbm = 2,

    /// <summary>5 dBm (<c>AT+P3</c>).</summary>
    Plus5Dbm = 3,

    /// <summary>8 dBm (<c>AT+P4</c>).</summary>
    Plus8Dbm = 4,

    /// <summary>11 dBm (<c>AT+P5</c>).</summary>
    Plus11Dbm = 5,

    /// <summary>14 dBm (<c>AT+P6</c>).</summary>
    Plus14Dbm = 6,

    /// <summary>17 dBm (<c>AT+P7</c>).</summary>
    Plus17Dbm = 7,

    /// <summary>20 dBm, 100 mW (<c>AT+P8</c>): the factory's, the furthest.</summary>
    Plus20Dbm = 8,
}

/// <summary>An <see cref="Hc12"/>'s transmission mode (its <c>AT+FU</c>): two modules talk only in the same one.</summary>
public enum Hc12Mode
{
    /// <summary>FU1: power saving, 3.6 mA idle, 250000 bps in the air, short range.</summary>
    PowerSaving = 1,

    /// <summary>FU2: the most power saving, 80 uA idle, 1200 to 4800 baud, packets of up to 20 bytes some seconds apart.</summary>
    LowPower = 2,

    /// <summary>FU3: full speed, the factory's; the air's rate follows the UART's.</summary>
    FullSpeed = 3,

    /// <summary>FU4: the longest range, 1200 baud and 500 bps in the air, packets of up to 60 bytes some seconds apart.</summary>
    LongRange = 4,
}

/// <summary>
/// The logic of <see cref="Hc12"/> over any <see cref="ISerialPort"/> and <see cref="IModulePins"/> (whose
/// <see cref="IModulePins.Key"/> is the SET pin's level): SET, the commands and the waits for their replies, the data both
/// ways. <see cref="Hc12"/> runs one over a <see cref="UartPort"/> and its SET pin; a test on .NET runs one over a model
/// of the module. Its members do what <see cref="Hc12"/>'s say. It is itself an <see cref="ISerialPort"/>.
/// </summary>
/// <remarks>
/// A struct of the port, the pins and a few fields; ChipSharp compiles it for each port and pins type as a template, with
/// no heap and no boxing. Time is the waits it asks of the pins (<see cref="IModulePins.Wait"/>).
/// </remarks>
public struct Hc12Core<TPort, TPins> : ISerialPort where TPort : struct, ISerialPort where TPins : struct, IModulePins
{
    // the waits, in milliseconds (the manual's NOTE and "To enter into the AT command mode")
    private const int Enter = 40;              // SET low to the first command
    private const int Back = 200;              // SET high to transparent mode (80) and to command mode again (200)
    private const int Answer = 300;            // for the OK of an AT, while the module goes into command mode
    private const int Limit = 500;             // for the reply to a command

    private ModuleLink<TPort, TPins> _link;
    private bool _open;

    /// <summary>The logic over <paramref name="port"/> and <paramref name="pins"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Hc12Core(TPort port, TPins pins) => _link = new ModuleLink<TPort, TPins>(port, pins);

    /// <inheritdoc cref="Hc12.Open"/>
    public bool Open(int timeoutMilliseconds = 1_000)
    {
        _open = false;
        if (timeoutMilliseconds <= 0)
        {
            return false;
        }

        if (!_link.Pins.Key(true))
        {
            _open = true;                          // no SET: nothing to say to it; the module is used as it is set
            return true;
        }

        if (!Begin())
        {
            return false;
        }

        // AT until OK, at least Answer ms apart
        var deadline = _link.Clock + timeoutMilliseconds;
        var done = false;
        while (!done)
        {
            var started = _link.Clock;
            _link.Drain();
            _link.Write("AT"u8);
            done = _link.Expect("OK"u8, null, -1, Answer);
            if (!done && _link.Clock - deadline >= 0)
            {
                break;
            }

            if (!done && _link.Clock - started < Answer)
            {
                _link.Wait(Answer - (_link.Clock - started));
            }
        }

        End(done);
        _open = done;
        return done;
    }

    /// <inheritdoc cref="Hc12.Channel"/>
    public bool Channel(int channel)
    {
        if (channel is < 1 or > 127 || !Ready())
        {
            return false;
        }

        _link.Write("AT+C"u8);
        Digits3(channel);
        return End(_link.Expect("OK+C"u8, channel, Limit));
    }

    /// <inheritdoc cref="Hc12.Power"/>
    public bool Power(Hc12Power power)
    {
        var level = (int)power;
        if (level is < 1 or > 8 || !Ready())
        {
            return false;
        }

        _link.Write("AT+P"u8);
        _link.Number(level);
        return End(_link.Expect("OK+P"u8, level, Limit));
    }

    /// <inheritdoc cref="Hc12.Mode"/>
    public bool Mode(Hc12Mode mode)
    {
        var fu = (int)mode;
        if (fu is < 1 or > 4 || !Ready())
        {
            return false;
        }

        _link.Write("AT+FU"u8);
        _link.Number(fu);
        return End(_link.Expect("OK+FU"u8, fu, Limit));
    }

    /// <inheritdoc cref="Hc12.Baud"/>
    public bool Baud(int baud)
    {
        if (baud is not (1200 or 2400 or 4800 or 9600 or 19200 or 38400 or 57600 or 115200) || !Ready())
        {
            return false;
        }

        _link.Write("AT+B"u8);
        _link.Number(baud);
        return End(_link.Expect("OK+B"u8, baud, Limit));
    }

    /// <inheritdoc cref="Hc12.ReadChannel"/>
    public int ReadChannel()
    {
        if (!Ready())
        {
            return -1;
        }

        _link.Write("AT+RC"u8);
        var channel = -1;
        if (_link.Expect("OK+RC"u8, null, -1, Limit))
        {
            // its digits, up to the line's end
            var until = _link.Clock + Limit;
            for (var c = _link.Next(until); c is >= '0' and <= '9'; c = _link.Next(until))
            {
                channel = (channel < 0 ? 0 : channel * 10) + (c - '0');
            }
        }

        End(channel > 0);
        return channel is >= 1 and <= 127 ? channel : -1;
    }

    /// <inheritdoc cref="Hc12.Sleep"/>
    public bool Sleep()
    {
        if (!Ready())
        {
            return false;
        }

        _link.Write("AT+SLEEP"u8);
        return End(_link.Expect("OK+SLEEP"u8, null, -1, Limit));
    }

    /// <inheritdoc cref="Hc12.Wake"/>
    public bool Wake()
    {
        if (!Ready())
        {
            return false;
        }

        End(false);
        return true;
    }

    /// <inheritdoc cref="Hc12.FactoryDefaults"/>
    public bool FactoryDefaults()
    {
        if (!Ready())
        {
            return false;
        }

        _link.Write("AT+DEFAULT"u8);
        return End(_link.Expect("OK+DEFAULT"u8, null, -1, Limit));
    }

    /// <inheritdoc cref="Hc12.ReadByte"/>
    public int ReadByte() => _link.Port.ReadByte();

    /// <inheritdoc cref="Hc12.WriteByte"/>
    public void WriteByte(byte value) => _link.Port.WriteByte(value);

    /// <summary>Open, and in command mode: ready for a command.</summary>
    private bool Ready() => _open && Begin();

    /// <summary>SET low, then the manual's 40 ms, and what came before thrown away: false, and nothing, with no SET.</summary>
    private bool Begin()
    {
        if (!_link.Pins.Key(false))
        {
            return false;
        }

        _link.Wait(Enter);
        _link.Drain();
        return true;
    }

    /// <summary>
    /// The rest of the reply's line (up to its LF, or 20 ms of nothing), so that it does not come in among the other
    /// module's bytes; then SET high and 200 ms. Says <paramref name="done"/>.
    /// </summary>
    private bool End(bool done)
    {
        if (done)
        {
            var until = _link.Clock + 20;
            for (var c = _link.Next(until); c >= 0 && c != '\n'; c = _link.Next(until))
            {
            }
        }

        _link.Pins.Key(true);
        _link.Wait(Back);
        _link.Drain();
        return done;
    }

    /// <summary>Sends <paramref name="value"/> (0 to 999) as three digits: 21 as 021.</summary>
    private void Digits3(int value)
    {
        _link.Port.WriteByte((byte)('0' + value / 100));
        _link.Port.WriteByte((byte)('0' + value / 10 % 10));
        _link.Port.WriteByte((byte)('0' + value % 10));
    }
}

/// <summary>
/// An HC-12's SET pin as <see cref="Hc12Core{TPort, TPins}"/> reaches it: <see cref="IModulePins.Key"/> high lets it go
/// (<see cref="Pin.Release"/>: the module's own 10 kOhm pull-up holds it high, the transparent mode), low pulls it low
/// (<see cref="Pin.Low"/>: command mode); no STATE pin; waits through <see cref="Timing.DelayMilliseconds"/>.
/// </summary>
/// <remarks>A readonly struct of 1 byte: the pin + 1, so that one made with <c>default</c> has none.</remarks>
internal readonly struct Hc12Pins : IModulePins
{
    private readonly byte _set;                // the SET pin + 1; 0: not wired

    /// <summary>The SET pin on <paramref name="set"/>, let go (high); -1 when it is not wired.</summary>
    public Hc12Pins(int set)
    {
        _set = (uint)set < 255 ? (byte)(set + 1) : (byte)0;
        if (_set != 0)
        {
            Pin.Release(set);
        }
    }

    /// <summary>No STATE pin: -1.</summary>
    public int State() => -1;

    /// <summary>SET let go (high) or pulled low: true; false when it is not wired.</summary>
    public bool Key(bool high)
    {
        if (_set == 0)
        {
            return false;
        }

        if (high)
        {
            Pin.Release(_set - 1);
        }
        else
        {
            Pin.Low(_set - 1);
        }

        return true;
    }

    /// <summary>Waits <paramref name="milliseconds"/> (<see cref="Timing.DelayMilliseconds"/>).</summary>
    public void Wait(int milliseconds) => Timing.DelayMilliseconds(milliseconds);
}
