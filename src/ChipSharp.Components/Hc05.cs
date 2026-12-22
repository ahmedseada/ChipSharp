namespace ChipSharp.Components;

/// <summary>
/// An HC-05 classic Bluetooth module (Bluetooth 2.0, the Serial Port Profile) on a serial port, as a serial link to a
/// phone or a PC: once one has paired and connected, what the program sends goes to it and what it sends comes in,
/// through <see cref="ISerialPort"/>'s two members, so code written for a serial port runs over Bluetooth on any chip
/// with a UART. With its KEY pin wired, the driver also gives it a name, a pairing password and a speed, and reads its
/// address, in the module's command mode.
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);              // the module's RX on GPIO 4, its TX on GPIO 5
/// var bt = new Hc05(port: 1, key: 7, state: 6);        // its KEY (EN) pin on GPIO 7, STATE on GPIO 6 (-1: not wired)
/// if (bt.Open()) { bt.Name("ChipSharp"); bt.Password("4321"); }
/// while (true)
/// {
///     var c = bt.ReadByte();                           // what the phone sent; -1 when nothing came
///     if (c >= 0) bt.WriteByte((byte)c);               // back to it
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A phone pairs with it in its Bluetooth settings (password 1234 from the factory), then an app for classic Bluetooth
/// serial (Serial Bluetooth Terminal's "Bluetooth Classic" devices on Android) or a PC's Bluetooth COM port talks to it.
/// iPhones and iPads cannot: Apple's phones do not offer the Serial Port Profile to apps (Martyn Currey's HC-05 notes);
/// for them a BLE module (<see cref="Hm10"/>).
/// </para>
/// <para>
/// The commands as the module's papers have them: HC's "HC Serial Bluetooth Products User Instructional Manual"
/// (section 5): KEY, the module's pin 34, high puts it in command mode, "even though the module is at communication",
/// and low back; high at power-up gives command mode at 38400 baud, high after it command mode at the data speed, and
/// "if PIN34 keep high level, all the commands in the AT command set can be in application"; every command ends in
/// CR LF; pin 32 is low until a phone has connected, then high (the breakout boards' STATE pin); slave from the
/// factory (<c>AT+ROLE=0</c>), password 1234, 9600 baud. ITead's HC-05 data sheet (2010-06-18): <c>AT</c> <c>OK</c>,
/// <c>AT+NAME=&lt;name&gt;</c> <c>OK</c>, <c>AT+ROLE?</c> <c>+ROLE:&lt;n&gt;</c> <c>OK</c>, <c>AT+PSWD=&lt;digits&gt;</c>
/// <c>OK</c>, <c>AT+UART=&lt;baud&gt;,&lt;stop&gt;,&lt;parity&gt;</c> <c>OK</c>, <c>AT+ADDR?</c>
/// <c>+ADDR:1234:56:abcdef</c> (NAP:UAP:LAP) <c>OK</c>, <c>AT+RESET</c> <c>OK</c>; a failure <c>ERROR:(&lt;code&gt;)</c>
/// or <c>FAIL</c>. Firmware 3.0 (2017) wants the password in quotes (<c>AT+PSWD="1234"</c>, users' reports on Martyn
/// Currey's pages): <see cref="Password"/> sends it so when the plain form fails.
/// </para>
/// <para>
/// The driver uses the second way: it raises KEY for each command (first <c>AT</c> until the module answers, at the data
/// speed), then lowers it, so the UART stays at one speed. <see cref="Open"/> checks the role and makes the module a
/// slave if it is not one (a phone connects to a slave). Without KEY, <see cref="Open"/> sends nothing and says true,
/// and the commands say false: the module is used as it was set. A module whose speed is not known: hold KEY high while
/// powering it, open the UART at 38400 and call <see cref="Open"/> and <see cref="Baud"/> (the speed for the data).
/// </para>
/// <para>
/// <see cref="IsConnected"/> reads the STATE pin, false when it is not wired. The commands are refused (false, nothing
/// sent) while a phone is connected, so the program sets the module up at its start.
/// </para>
/// <para>
/// The module: on a breakout board (ZS-040: STATE, RXD, TXD, GND, VCC, EN) a regulator takes 3.6 to 6 V, but RXD and
/// EN (KEY on most of them; the button beside it ties pin 34 to 3.3 V) are 3.3 V inputs: from a 5 V board (the Uno)
/// each through a divider, 1 kΩ from the board's pin and 2 kΩ to GND; TXD and STATE go straight to the board. On the
/// Uno and the CH32V003 the one serial port, which the console shares: unplug the module's TXD while flashing the Uno.
/// </para>
/// <para>
/// A struct of the port, the pins and a few bytes: keep it in one variable. The commands wait, so an interrupt handler
/// calls none of them. No heap, nothing allocates, nothing stops the program. The logic is
/// <see cref="Hc05Core{TPort, TPins}"/>, which runs on .NET too: PC tests drive it against a model of the module.
/// </para>
/// </remarks>
public struct Hc05 : ISerialPort
{
    private Hc05Core<UartPort, ModulePins> _core;

    /// <summary>
    /// The module on UART <paramref name="port"/>, which <see cref="ChipSharp.Hardware.Uart.Open(int, int, int, int)"/> has set up at the
    /// module's data speed (9600 from the factory), its KEY pin on <paramref name="key"/> (made an output, low: data mode)
    /// and its STATE pin on <paramref name="state"/> (made an input); -1 for a pin that is not wired.
    /// </summary>
    public Hc05(int port, int key = -1, int state = -1) =>
        _core = new Hc05Core<UartPort, ModulePins>(new UartPort(port), new ModulePins(state, key));

    /// <summary>
    /// With KEY: command mode, <c>AT</c> until the module answers, at most <paramref name="timeoutMilliseconds"/> (3
    /// seconds unless the call says), its role made slave if it was not, data mode again: true when it did all that.
    /// Without KEY: true, nothing sent.
    /// </summary>
    public bool Open(int timeoutMilliseconds = 3_000) => _core.Open(timeoutMilliseconds);

    /// <summary>True while a phone is connected: the STATE pin high; false when it is not wired.</summary>
    public bool IsConnected => _core.IsConnected;

    /// <summary>
    /// Gives the module the name phones see, 1 to 20 printable ASCII characters (<c>AT+NAME=</c>): true when it took it;
    /// false before <see cref="Open"/>, without KEY, while a phone is connected, for another name, or when it did not answer.
    /// </summary>
    public bool Name(string name) => _core.Name(name);

    /// <summary>Gives the module the password a phone pairs with, 4 digits (<c>AT+PSWD=</c>): true when it took it; false as for <see cref="Name"/>.</summary>
    public bool Password(string digits) => _core.Password(digits);

    /// <summary>
    /// Sets the module's data speed (<c>AT+UART=&lt;baud&gt;,0,0</c>: 1 stop bit, no parity), 4800 to 1382400, and
    /// starts it again at it: true when it took it; then open the UART at the new speed and call <see cref="Open"/>
    /// again before the next command. False as for <see cref="Name"/>, or for another speed.
    /// </summary>
    public bool Baud(int baud) => _core.Baud(baud);

    /// <summary>
    /// Reads the module's Bluetooth address (<c>AT+ADDR?</c>) into the first 6 bytes of <paramref name="address"/>, the
    /// most significant first: true when it gave it; false as for <see cref="Name"/>, or for a span of fewer than 6.
    /// </summary>
    public bool Address(Span<byte> address) => _core.Address(address);

    /// <summary>Starts the module again (<c>AT+RESET</c>), in data mode: true when it answered.</summary>
    public bool Restart() => _core.Restart();

    /// <summary>The next byte the phone sent (0 to 255), or -1 when none has come.</summary>
    public int ReadByte() => _core.ReadByte();

    /// <summary>Sends <paramref name="value"/> to the phone (the module drops it while none is connected).</summary>
    public void WriteByte(byte value) => _core.WriteByte(value);
}

/// <summary>
/// The logic of <see cref="Hc05"/> over any <see cref="ISerialPort"/> and <see cref="IModulePins"/>: KEY, the commands
/// and the waits for their replies, the data both ways. <see cref="Hc05"/> runs one over a <see cref="UartPort"/> and
/// <see cref="ModulePins"/>; a test on .NET runs one over a model of the module. Its members do what
/// <see cref="Hc05"/>'s say. It is itself an <see cref="ISerialPort"/>.
/// </summary>
/// <remarks>
/// A struct of the port, the pins and a few fields; ChipSharp compiles it for each port and pins type as a template,
/// with no heap and no boxing. <see cref="Hc06Core{TPort, TPins}"/> runs one for an HC-06 with firmware 3, which takes
/// the HC-05's commands with no KEY while no phone is connected.
/// </remarks>
public struct Hc05Core<TPort, TPins> : ISerialPort where TPort : struct, ISerialPort where TPins : struct, IModulePins
{
    // the waits, in milliseconds
    private const int Answer = 300;            // for the answer to an AT, while the module goes into command mode
    private const int Limit = 1_000;           // for the reply to a command, and for command mode in a command

    private ModuleLink<TPort, TPins> _link;
    private bool _open;
    private readonly bool _direct;             // an HC-06 with firmware 3: commands with no KEY

    /// <summary>The logic over <paramref name="port"/> and <paramref name="pins"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Hc05Core(TPort port, TPins pins) => _link = new ModuleLink<TPort, TPins>(port, pins);

    /// <summary>The logic for an HC-06 with firmware 3 (<paramref name="direct"/>): the commands go straight to the module, with no KEY.</summary>
    internal Hc05Core(TPort port, TPins pins, bool direct)
    {
        _link = new ModuleLink<TPort, TPins>(port, pins);
        _direct = direct;
    }

    /// <inheritdoc cref="Hc05.Open"/>
    public bool Open(int timeoutMilliseconds = 3_000)
    {
        _open = false;
        if (timeoutMilliseconds <= 0)
        {
            return false;
        }

        if (!_direct && !_link.Pins.Key(false))
        {
            _open = true;                          // no KEY: nothing to say to it; the module is used as it is set
            return true;
        }

        if (!Enter(timeoutMilliseconds))
        {
            return false;
        }

        // kept a slave, the module's default: a phone connects to it
        var done = _direct || (Command("AT+ROLE?"u8, null) && _link.Fields == 1
            && (_link.Value == 0 || Command("AT+ROLE=0"u8, null)));
        Leave();
        _open = done;
        return done;
    }

    /// <inheritdoc cref="Hc05.IsConnected"/>
    public bool IsConnected => _link.Steady(0) == 1;

    /// <inheritdoc cref="Hc05.Name"/>
    public bool Name(string name)
    {
        if (!ModuleLink<TPort, TPins>.Printable(name, 1, 20) || !Begin())
        {
            return false;
        }

        var done = Command("AT+NAME="u8, name);
        Leave();
        return done;
    }

    /// <inheritdoc cref="Hc05.Password"/>
    public bool Password(string digits)
    {
        if (!ModuleLink<TPort, TPins>.Digits(digits, 4) || !Begin())
        {
            return false;
        }

        // firmware 2.0 takes AT+PSWD=1234; firmware 3.0 wants the digits in quotes
        var done = Command("AT+PSWD="u8, digits);
        if (!done)
        {
            _link.Drain();
            _link.Write("AT+PSWD=\""u8);
            _link.Write(digits);
            _link.Write("\"\r\n"u8);
            done = _link.Lines(Limit, default) == ModuleLink<TPort, TPins>.Ok;
        }

        Leave();
        return done;
    }

    /// <inheritdoc cref="Hc05.Baud"/>
    public bool Baud(int baud)
    {
        if (baud is not (4800 or 9600 or 19200 or 38400 or 57600 or 115200 or 230400 or 460800 or 921600 or 1382400)
            || !Begin())
        {
            return false;
        }

        _link.Drain();
        _link.Write("AT+UART="u8);
        _link.Number(baud);
        _link.Write(",0,0\r\n"u8);
        var done = _link.Lines(Limit, default) == ModuleLink<TPort, TPins>.Ok;
        if (done)
        {
            // the new speed from the module's next start: start it again now, KEY low as it starts (data mode)
            Command("AT+RESET"u8, null);
            _open = false;
        }

        Leave();
        return done;
    }

    /// <inheritdoc cref="Hc05.Address"/>
    public bool Address(Span<byte> address)
    {
        if (address.Length < 6 || !Begin())
        {
            return false;
        }

        _link.Drain();
        _link.Write("AT+ADDR?\r\n"u8);
        var done = _link.Lines(Limit, address) == ModuleLink<TPort, TPins>.Ok && _link.Addressed;
        Leave();
        return done;
    }

    /// <inheritdoc cref="Hc05.Restart"/>
    public bool Restart()
    {
        if (!Begin())
        {
            return false;
        }

        var done = Command("AT+RESET"u8, null);
        Leave();
        return done;
    }

    /// <inheritdoc cref="Hc05.ReadByte"/>
    public int ReadByte() => _link.Port.ReadByte();

    /// <inheritdoc cref="Hc05.WriteByte"/>
    public void WriteByte(byte value) => _link.Port.WriteByte(value);

    /// <summary>Open, a phone not connected (an HC-06's core asks that itself), and in command mode: ready for a command.</summary>
    private bool Begin() => _open && (_direct || !IsConnected) && Enter(Limit);

    /// <summary>
    /// KEY high (none for an HC-06), then <c>AT</c>, each at least <see cref="Answer"/> ms after the one before, until
    /// the module answers <c>OK</c>, at most <paramref name="limit"/> ms: true when it did; false, KEY low again, when not.
    /// </summary>
    private bool Enter(int limit)
    {
        if (!_direct && !_link.Pins.Key(true))
        {
            return false;
        }

        var deadline = _link.Clock + limit;
        while (true)
        {
            var started = _link.Clock;
            _link.Drain();
            _link.Write("AT\r\n"u8);
            if (_link.Lines(Answer, default) == ModuleLink<TPort, TPins>.Ok)
            {
                return true;
            }

            if (_link.Clock - deadline >= 0)
            {
                Leave();
                return false;
            }

            if (_link.Clock - started < Answer)
            {
                _link.Wait(Answer - (_link.Clock - started));  // an ERROR at once: not too often
            }
        }
    }

    /// <summary>KEY low: data mode.</summary>
    private void Leave()
    {
        if (!_direct)
        {
            _link.Pins.Key(false);
        }
    }

    /// <summary>Sends <paramref name="command"/> and <paramref name="text"/> (when not null) with CR LF, and waits for its OK.</summary>
    private bool Command(ReadOnlySpan<byte> command, string? text)
    {
        _link.Drain();
        _link.Write(command);
        if (text is not null)
        {
            _link.Write(text);
        }

        _link.Write("\r\n"u8);
        return _link.Lines(Limit, default) == ModuleLink<TPort, TPins>.Ok;
    }
}
