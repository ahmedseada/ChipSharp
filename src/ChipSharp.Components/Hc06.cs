namespace ChipSharp.Components;

/// <summary>The HC-06 firmwares <see cref="Hc06"/> drives, by the commands each takes.</summary>
public enum Hc06Variant
{
    /// <summary>
    /// <see cref="Hc06.Open"/> finds which: <c>AT</c> with no line end, answered <c>OK</c> by the old firmware; when
    /// nothing answers, a CR LF after it, answered <c>OK</c> by firmware 3. Before <see cref="Hc06.Open"/> has found one,
    /// <see cref="Hc06.Variant"/> is this.
    /// </summary>
    Auto,

    /// <summary>
    /// The old firmware, linvor V1.x and hc01.comV2.0: commands with no line end, each ended by a pause, replies with
    /// none (<c>OKsetname</c>, <c>OKsetPIN</c>, <c>OK9600</c>).
    /// </summary>
    Linvor,

    /// <summary>Firmware 3.x (2017 on): the HC-05's commands, each ending in CR LF, replies <c>OK</c> (users' reports; see <see cref="Hc06"/>).</summary>
    Version3,
}

/// <summary>
/// An HC-06 classic Bluetooth module (Bluetooth 2.0, the Serial Port Profile, slave only) on a serial port, as a
/// serial link to a phone or a PC: once one has paired and connected, what the program sends goes to it and what it
/// sends comes in, through <see cref="ISerialPort"/>'s two members. While none is connected the module takes commands
/// on the same wires: its name, its pairing password, its speed.
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);          // the module's RX on GPIO 4, its TX on GPIO 5
/// var bt = new Hc06(port: 1);                      // STATE: -1, not wired (most HC-06 boards)
/// if (bt.Open()) bt.Name("ChipSharp");             // before a phone connects
/// while (true)
/// {
///     var c = bt.ReadByte();                       // what the phone sent; -1 when nothing came
///     if (c >= 0) bt.WriteByte((byte)c);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Phones pair with it as with an <see cref="Hc05"/> (password 1234) and talk to it with an app for classic Bluetooth
/// serial; iPhones and iPads cannot (Apple's phones do not offer the Serial Port Profile to apps).
/// </para>
/// <para>
/// The commands: HC's "HC Serial Bluetooth Products User Instructional Manual" (section 4): "the command of HC-04/HC-06
/// doesn't have terminator", <c>AT</c> answered <c>OK</c> before a phone has paired, "Do not let the sending frequency of
/// AT command of HC-06 exceed 1Hz, because the command of HC-06 end or not is determined by the time interval", a name of
/// 20 characters at most, a new password in use only once the module has been without power for a while; name linvor,
/// password 1234, 9600 baud from the factory. Martyn Currey's HC-06 pages (linvor V1.8 and hc01.comV2.0):
/// <c>AT+NAME&lt;name&gt;</c> <c>OKsetname</c>, <c>AT+PIN&lt;digits&gt;</c> <c>OKsetPIN</c>, <c>AT+BAUD&lt;c&gt;</c>
/// <c>OK&lt;baud&gt;</c> (1 1200, 2 2400, 3 4800, 4 9600, 5 19200, 6 38400, 7 57600, 8 115200, 9 230400, A 460800,
/// B 921600, C 1382400), replies with no line end; no command reads the address. Firmware 3.x: users report on the same
/// pages that it wants CR LF and answers <c>AT+NAME=test</c> with <c>OK</c>, as an HC-05 does: <see cref="Open"/> finds
/// it, and the driver gives it the HC-05's commands (<see cref="Hc05Core{TPort, TPins}"/>, with no KEY), not tried on a
/// module.
/// </para>
/// <para>
/// The driver waits a second between the starts of two commands, for the old firmware. <see cref="IsConnected"/> reads
/// the STATE pin, which most HC-06 boards leave unwired or tie to the LED pin (pin 24, a square wave of 102 ms until a
/// phone has paired, then high): so it says true only when the pin stays high for 120 ms, reading it all that time,
/// and false when it is not wired. The commands are refused (false, nothing sent) while it says a phone is connected,
/// and while one is, a command would go to the phone: the program sets the module up at its start.
/// </para>
/// <para>
/// The module: as the <see cref="Hc05"/>'s board (RXD a 3.3 V input: a divider from a 5 V board), with no KEY. A struct of
/// the port, the pins and a few bytes: keep it in one variable. The commands wait, so an interrupt handler calls none of
/// them. No heap, nothing allocates, nothing stops the program. The logic is <see cref="Hc06Core{TPort, TPins}"/>, which
/// runs on .NET too: PC tests drive it against models of both firmwares.
/// </para>
/// </remarks>
public struct Hc06 : ISerialPort
{
    private Hc06Core<UartPort, ModulePins> _core;

    /// <summary>
    /// The module on UART <paramref name="port"/>, which <see cref="ChipSharp.Hardware.Uart.Open(int, int, int, int)"/> has set up at the
    /// module's speed (9600 from the factory), its STATE pin on <paramref name="state"/> (made an input; -1 when it is not
    /// wired). Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Hc06(int port, int state = -1) => _core = new Hc06Core<UartPort, ModulePins>(new UartPort(port), new ModulePins(state));

    /// <summary>
    /// Finds the module, at most <paramref name="timeoutMilliseconds"/> (4 seconds unless the call says), while no phone
    /// is connected: <c>AT</c> in <paramref name="variant"/>'s form (both in turn for <see cref="Hc06Variant.Auto"/>)
    /// until it answers. True when it did; false when not, and then the commands send nothing.
    /// </summary>
    public bool Open(Hc06Variant variant = Hc06Variant.Auto, int timeoutMilliseconds = 4_000) => _core.Open(variant, timeoutMilliseconds);

    /// <summary>The firmware <see cref="Open"/> found; <see cref="Hc06Variant.Auto"/> before.</summary>
    public readonly Hc06Variant Variant => _core.Variant;

    /// <summary>True while a phone is connected: the STATE pin high for 120 ms (it reads it that long); false when it is not wired.</summary>
    public bool IsConnected => _core.IsConnected;

    /// <summary>
    /// Gives the module the name phones see, 1 to 20 printable ASCII characters: true when it took it; false before
    /// <see cref="Open"/>, while a phone is connected, for another name, or when it did not answer.
    /// </summary>
    public bool Name(string name) => _core.Name(name);

    /// <summary>
    /// Gives the module the password a phone pairs with, 4 digits: true when it took it (in use once the module has been
    /// without power for a while, says HC's manual); false as for <see cref="Name"/>.
    /// </summary>
    public bool Password(string digits) => _core.Password(digits);

    /// <summary>
    /// Sets the module's speed, 1200 to 1382400 (firmware 3: 4800 to 1382400), which it takes at once: true when it took
    /// it; then open the UART at the new speed and call <see cref="Open"/> again before the next command. False as for
    /// <see cref="Name"/>, or for another speed.
    /// </summary>
    public bool Baud(int baud) => _core.Baud(baud);

    /// <summary>
    /// Reads the module's Bluetooth address into the first 6 bytes of <paramref name="address"/>, the most significant
    /// first: firmware 3 only (<c>AT+ADDR?</c>); false on the old firmware, which has no such command, as for
    /// <see cref="Name"/>, or for a span of fewer than 6.
    /// </summary>
    public bool Address(Span<byte> address) => _core.Address(address);

    /// <summary>The next byte the phone sent (0 to 255), or -1 when none has come.</summary>
    public int ReadByte() => _core.ReadByte();

    /// <summary>Sends <paramref name="value"/> to the phone, while one is connected (else the module reads it as part of a command).</summary>
    public void WriteByte(byte value) => _core.WriteByte(value);
}

/// <summary>
/// The logic of <see cref="Hc06"/> over any <see cref="ISerialPort"/> and <see cref="IModulePins"/>: the commands of
/// both firmwares, the waits, the data both ways. <see cref="Hc06"/> runs one over a <see cref="UartPort"/> and
/// <see cref="ModulePins"/>; a test on .NET runs one over a model of the module. Its members do what
/// <see cref="Hc06"/>'s say. It is itself an <see cref="ISerialPort"/>.
/// </summary>
/// <remarks>
/// A struct of the port, the pins, an <see cref="Hc05Core{TPort, TPins}"/> for firmware 3, and a few fields; ChipSharp
/// compiles it for each port and pins type as a template, with no heap and no boxing.
/// </remarks>
public struct Hc06Core<TPort, TPins> : ISerialPort where TPort : struct, ISerialPort where TPins : struct, IModulePins
{
    // the waits, in milliseconds
    private const int Answer = 1_500;          // for the old firmware's answer: it takes a pause for a command's end
    private const int Limit = 2_000;           // for the reply to a command
    private const int Gap = 1_000;             // between the starts of two commands: at most one a second
    private const int Blink = 120;             // the STATE pin high this long: a phone is connected (not the LED's square wave of 102 ms)

    private ModuleLink<TPort, TPins> _link;
    private Hc05Core<TPort, TPins> _three;     // firmware 3: the HC-05's commands
    private Hc06Variant _variant;
    private bool _open;
    private int _sent;                         // the clock when the last command went

    /// <summary>The logic over <paramref name="port"/> and <paramref name="pins"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Hc06Core(TPort port, TPins pins)
    {
        _link = new ModuleLink<TPort, TPins>(port, pins);
        _three = new Hc05Core<TPort, TPins>(port, pins, direct: true);
        _sent = -Gap;                              // the first command goes at once
    }

    /// <inheritdoc cref="Hc06.Open"/>
    public bool Open(Hc06Variant variant = Hc06Variant.Auto, int timeoutMilliseconds = 4_000)
    {
        _variant = Hc06Variant.Auto;
        _open = false;
        if (timeoutMilliseconds <= 0 || variant < Hc06Variant.Auto || variant > Hc06Variant.Version3)
        {
            return false;
        }

        if (variant == Hc06Variant.Version3)
        {
            return Three(timeoutMilliseconds);
        }

        var deadline = _link.Clock + timeoutMilliseconds;
        while (true)
        {
            Pace();
            _link.Drain();
            _link.Write("AT"u8);
            _sent = _link.Clock;
            if (_link.Expect("OK"u8, null, -1, Answer))
            {
                _variant = Hc06Variant.Linvor;
                _open = true;
                return true;
            }

            if (variant == Hc06Variant.Auto)
            {
                _link.Write("\r\n"u8);                                       // AT and CR LF: firmware 3's form
                if (_link.Lines(Answer / 5, default) == ModuleLink<TPort, TPins>.Ok)
                {
                    return Three(timeoutMilliseconds);
                }
            }

            if (_link.Clock - deadline >= 0)
            {
                return false;
            }
        }
    }

    /// <inheritdoc cref="Hc06.Variant"/>
    public readonly Hc06Variant Variant => _variant;

    /// <inheritdoc cref="Hc06.IsConnected"/>
    public bool IsConnected => _link.Steady(Blink) == 1;

    /// <inheritdoc cref="Hc06.Name"/>
    public bool Name(string name)
    {
        if (!Ready() || !ModuleLink<TPort, TPins>.Printable(name, 1, 20))
        {
            return false;
        }

        if (_variant == Hc06Variant.Version3)
        {
            return _three.Name(name);
        }

        Send("AT+NAME"u8, name, -1);
        return _link.Expect("OKsetname"u8, null, -1, Limit);
    }

    /// <inheritdoc cref="Hc06.Password"/>
    public bool Password(string digits)
    {
        if (!Ready() || !ModuleLink<TPort, TPins>.Digits(digits, 4))
        {
            return false;
        }

        if (_variant == Hc06Variant.Version3)
        {
            return _three.Password(digits);
        }

        Send("AT+PIN"u8, digits, -1);
        return _link.Expect("OKsetPIN"u8, null, -1, Limit);
    }

    /// <inheritdoc cref="Hc06.Baud"/>
    public bool Baud(int baud)
    {
        if (!Ready())
        {
            return false;
        }

        bool done;
        if (_variant == Hc06Variant.Version3)
        {
            done = _three.Baud(baud);
        }
        else
        {
            var code = baud switch
            {
                1200 => '1', 2400 => '2', 4800 => '3', 9600 => '4', 19200 => '5', 38400 => '6', 57600 => '7',
                115200 => '8', 230400 => '9', 460800 => 'A', 921600 => 'B', 1382400 => 'C', _ => -1,
            };
            if (code < 0)
            {
                return false;
            }

            Send("AT+BAUD"u8, null, code);
            done = _link.Expect("OK"u8, baud, Limit);                       // OK<baud>, then the new speed
        }

        _open &= !done;
        return done;
    }

    /// <inheritdoc cref="Hc06.Address"/>
    public bool Address(Span<byte> address) => Ready() && _variant == Hc06Variant.Version3 && _three.Address(address);

    /// <inheritdoc cref="Hc06.ReadByte"/>
    public int ReadByte() => _link.Port.ReadByte();

    /// <inheritdoc cref="Hc06.WriteByte"/>
    public void WriteByte(byte value) => _link.Port.WriteByte(value);

    /// <summary>Firmware 3: its core opened; true when it answered.</summary>
    private bool Three(int timeoutMilliseconds)
    {
        if (!_three.Open(timeoutMilliseconds))
        {
            return false;
        }

        _variant = Hc06Variant.Version3;
        _open = true;
        return true;
    }

    /// <summary>Open, and no phone connected as far as the driver can tell.</summary>
    private bool Ready() => _open && !IsConnected;

    /// <summary>Waits until a second has gone since the last command went: the old firmware ends a command by a pause.</summary>
    private void Pace()
    {
        var since = _link.Clock - _sent;
        if (since < Gap)
        {
            _link.Wait(Gap - since);
        }
    }

    /// <summary>An old-firmware command: <paramref name="command"/>, <paramref name="text"/> and <paramref name="last"/>, with no line end, a second after the one before.</summary>
    private void Send(ReadOnlySpan<byte> command, string? text, int last)
    {
        Pace();
        _link.Drain();
        _link.Write(command);
        if (text is not null)
        {
            _link.Write(text);
        }

        if (last >= 0)
        {
            _link.Port.WriteByte((byte)last);
        }

        _sent = _link.Clock;
    }
}
