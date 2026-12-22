namespace ChipSharp.Components;

/// <summary>
/// The BLE modules <see cref="Hm10"/> drives, by the commands each takes (their "AT dialects").
/// </summary>
public enum Hm10Variant
{
    /// <summary>
    /// <see cref="Hm10.Open"/> finds which: <c>AT</c> with no line end, answered <c>OK</c> by an HM-10 and <c>+OK</c> by a
    /// JDY-08; when nothing answers, a CR LF after it, answered <c>OK</c> by a CC41-A. Before <see cref="Hm10.Open"/>
    /// has found one, <see cref="Hm10.Variant"/> is this.
    /// </summary>
    Auto,

    /// <summary>
    /// Jinan Huamao's HM-10 (and HM-11), firmware HMSoft V5xx to V7xx, on a CC2540 or CC2541: commands with no line end,
    /// replies like <c>OK+Set:1</c> with none, the notices <c>OK+CONN</c> and <c>OK+LOST</c>.
    /// </summary>
    Hm10,

    /// <summary>
    /// The CC41-A (Bolutek's firmware), sold as an HM-10, and the BT05, MLT-BT05 and AT-09 boards with the same kind of
    /// firmware: commands ending in CR LF, replies like <c>+NAME=…</c> then <c>OK</c>, no notices.
    /// </summary>
    Cc41,

    /// <summary>The JDY-08 (Jindouyun, on a CC2541): commands with no line end, replies like <c>+OK</c>, no notices.</summary>
    Jdy08,
}

/// <summary>
/// An HM-10 Bluetooth LE module, or one of its clones (the CC41-A, BT05, MLT-BT05, AT-09, JDY-08), on a serial port, as a
/// serial link to a phone: while no phone is connected the module takes commands (its name, its address, its speed),
/// and once one is, what the program sends goes to the phone and what the phone sends comes in, through
/// <see cref="ISerialPort"/>'s two members, so code written for a serial port runs over Bluetooth on any chip with a UART.
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);         // the module's RX on GPIO 4, its TX on GPIO 5
/// var ble = new Hm10(port: 1, state: 6);          // its STATE pin on GPIO 6 (-1 when not wired)
/// if (ble.Open()) ble.Name("ChipSharp");          // finds the module and which kind it is; the name phones see
/// while (true)
/// {
///     var c = ble.ReadByte();                     // what the phone sent, a byte at a time; -1 when nothing came
///     if (c >= 0) ble.WriteByte((byte)c);         // back to the phone
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The phone sees a BLE device of that name with one service (0xFFE0) and one characteristic (0xFFE1) for the data both
/// ways (the HM-10's data sheet, Product Parameters): apps such as Serial Bluetooth Terminal (with its "Bluetooth LE"
/// devices, on Android) or nRF Connect (Android and iPhone) talk to it. The module cannot have characteristics of the
/// program's own: for those, a chip's own BLE radio.
/// </para>
/// <para>
/// The kinds differ in their commands (<see cref="Hm10Variant"/>), and <see cref="Open"/> finds which unless told:
/// Jinan Huamao's HM-10 data sheet (V609/V705, 2019-08, section 8 "AT Commands"): commands in capitals with no line end
/// (V5xx takes none; V7xx answers with a CR LF only when the command had one), <c>AT</c> answered <c>OK</c>,
/// <c>AT+NAME&lt;name&gt;</c> <c>OK+Set:&lt;name&gt;</c> (12 characters at most), <c>AT+ADDR?</c>
/// <c>OK+ADDR:&lt;12 hex digits&gt;</c>, <c>AT+BAUD&lt;n&gt;</c> <c>OK+Set:&lt;n&gt;</c> (0 9600, 1 19200, 2 38400,
/// 3 57600, 4 115200, 5 4800, 6 2400, 8 230400; 7, 1200, is refused here: the data sheet warns that the module takes no
/// command after a start at it), <c>AT+RESET</c> <c>OK+RESET</c>, <c>AT+NOTI1</c> (then <c>OK+CONN</c> when a phone
/// connects and <c>OK+LOST</c> when it leaves; V6xx and V7xx come with it on), <c>AT+PIO11</c> (the STATE pin, the
/// module's PIO1, low until a phone connects, then high, where it blinks while none is with the default 0),
/// <c>AT+SLEEP</c> <c>OK+SLEEP</c> and <c>OK+WAKE</c> when woken by bytes on its RX (1 to 3 from V607 and V702 on,
/// more than 1024 before). Bolutek's BLE-CC41-A AT command sheet: every command ends in CR LF, <c>AT</c> <c>OK</c>,
/// <c>AT+NAME&lt;name&gt;</c> <c>+NAME=&lt;name&gt;</c> <c>OK</c>, <c>AT+BAUD&lt;n&gt;</c> <c>+BAUD=&lt;n&gt;</c>
/// <c>OK</c> (1 1200, 2 2400, 3 4800, 4 9600, 5 19200, 6 38400, 7 57600, 8 115200, 9 230400), 9600 baud from the
/// factory; <c>AT+LADDR</c> (its address) and <c>AT+RESET</c> are in its command list. Martyn Currey's HM-10 notes: the
/// BT05 boards "generally have a Bolutek firmware", and an MLT-BT05 wants CR LF. The JDY-08's user manual (Shenzhen Hong
/// Teng Yu Da, FCC ID 2AM2YJDY-08): no line end ("serial AT command does not need to add terminator \r\n"), replies
/// <c>+OK</c>, <c>AT+BOUD&lt;n&gt;</c> (sic; 0 115200, 1 57600, 2 38400, 3 19200, 4 9600) at 115200 from the factory,
/// <c>AT+MAC</c> its address, <c>AT+RST</c> a restart, its P16 (STATE) high while connected. What a JDY-08 answers to a
/// bare <c>AT</c> no source gives: <see cref="Open"/> takes <c>+OK</c> for a JDY-08 and <c>OK</c> for an HM-10, so a
/// JDY-08 that answers <c>OK</c> is best opened with <see cref="Hm10Variant.Jdy08"/>.
/// </para>
/// <para>
/// <see cref="IsConnected"/>: the STATE pin when it is wired (on an HM-10 <see cref="Open"/> sends <c>AT+PIO11</c> so
/// that it does not blink); without it, on an HM-10, the notices (<see cref="Open"/> sends <c>AT+NOTI1</c>), which
/// <see cref="ReadByte"/> takes out of the phone's bytes; on the others false. The commands are refused (false, nothing
/// sent) while a phone is connected, as far as the driver can tell: the HM-10 takes a bare <c>AT</c> then for an order
/// to end the connection, and the others pass a command on to the phone as data. So a program sets the name at its
/// start, and never sends the two letters <c>AT</c> on their own to a phone through an HM-10.
/// </para>
/// <para>
/// The module: 3.3 V. On the usual breakout boards (six pins: STATE, RXD, TXD, GND, VCC, EN or BRK) a regulator takes
/// 3.6 to 6 V on VCC, but RXD stays a 3.3 V input: from a 5 V board's TX (the Uno's) through a divider, 1 kΩ from the
/// TX to RXD and 2 kΩ from RXD to GND; TXD goes straight to the board's RX. Its TX to the board's RX, its RX to the
/// board's TX. The UART opens at the module's speed: 9600 for the HM-10 (115200 from V700 to V709), the CC41-A and most
/// clones, 115200 for the JDY-08. On the Uno and the CH32V003 the one serial port, which the console shares: unplug
/// the module's TXD while flashing the Uno.
/// </para>
/// <para>
/// A struct of the port, the pins and a few bytes of state: keep it in one variable (a copy has its own state).
/// Every member but <see cref="WriteByte"/> may read the port, and the commands wait, so an interrupt handler calls none
/// of them. No heap, nothing allocates, nothing stops the program. The logic is <see cref="Hm10Core{TPort, TPins}"/>,
/// which runs on .NET too: PC tests drive it against models of the three kinds of module.
/// </para>
/// </remarks>
public struct Hm10 : ISerialPort
{
    private Hm10Core<UartPort, ModulePins> _core;

    /// <summary>
    /// The module on UART <paramref name="port"/>, which <see cref="ChipSharp.Hardware.Uart.Open(int, int, int, int)"/> has set up at the
    /// module's speed, its STATE pin on <paramref name="state"/> (made an input; -1 when it is not wired). Nothing is
    /// sent until <see cref="Open"/>.
    /// </summary>
    public Hm10(int port, int state = -1) => _core = new Hm10Core<UartPort, ModulePins>(new UartPort(port), new ModulePins(state));

    /// <summary>
    /// Finds the module, at most <paramref name="timeoutMilliseconds"/> (3 seconds unless the call says), while no phone
    /// is connected: <c>AT</c> every few hundred ms in the form of <paramref name="variant"/> (each form in turn for
    /// <see cref="Hm10Variant.Auto"/>) until it answers; on an HM-10 then <c>AT+NOTI1</c>, and <c>AT+PIO11</c> when the
    /// STATE pin is wired. True when it answered (and took those); false when it did not, and then the commands send
    /// nothing. On an HM-10 a phone connected at the time is let go (its bare <c>AT</c>).
    /// </summary>
    public bool Open(Hm10Variant variant = Hm10Variant.Auto, int timeoutMilliseconds = 3_000) => _core.Open(variant, timeoutMilliseconds);

    /// <summary>The kind of module <see cref="Open"/> found; <see cref="Hm10Variant.Auto"/> before.</summary>
    public readonly Hm10Variant Variant => _core.Variant;

    /// <summary>
    /// True while a phone is connected: the STATE pin when it is wired; else, on an HM-10, as its last notice said
    /// (<c>OK+CONN</c>, <c>OK+LOST</c>; while none is connected this reads what the module sent, and once one is,
    /// <see cref="ReadByte"/> is what sees the <c>OK+LOST</c>: a program that only sends wires STATE); else false.
    /// </summary>
    public bool IsConnected => _core.IsConnected;

    /// <summary>
    /// Gives the module the name phones see, 1 to 12 printable ASCII characters, which it keeps (a module may show it
    /// only after it has started again: <see cref="Restart"/>): true when it took it; false before <see cref="Open"/>,
    /// while a phone is connected, for another name, or when it did not answer.
    /// </summary>
    public bool Name(string name) => _core.Name(name);

    /// <summary>
    /// Reads the module's Bluetooth address into the first 6 bytes of <paramref name="address"/>, the most significant
    /// first (as the module prints it): true when it gave it; false as for <see cref="Name"/>, or for a span of fewer than 6.
    /// </summary>
    public bool Address(Span<byte> address) => _core.Address(address);

    /// <summary>
    /// Sets the module's UART speed to <paramref name="baud"/> and starts it again, at that speed: true when it took it;
    /// then open the UART at the new speed and call <see cref="Open"/> again before the next command. False as for
    /// <see cref="Name"/>, or for a speed the module does not have: the HM-10 2400 to 230400 (not 1200), the CC41-A 1200
    /// to 230400, the JDY-08 9600 to 115200.
    /// </summary>
    public bool Baud(int baud) => _core.Baud(baud);

    /// <summary>Starts the module again (<c>AT+RESET</c>, the JDY-08's <c>AT+RST</c>) and waits until it answers: true when it did.</summary>
    public bool Restart() => _core.Restart();

    /// <summary>
    /// Puts an HM-10 to sleep (<c>AT+SLEEP</c>; 50 to 200 µA instead of 8.5 mA, as its data sheet has it): no phone
    /// can connect until <see cref="Wake"/>. False on the CC41-A and the JDY-08 (the JDY-08 wakes only by a pin), as for
    /// <see cref="Name"/>.
    /// </summary>
    public bool Sleep() => _core.Sleep();

    /// <summary>
    /// Wakes an HM-10 that <see cref="Sleep"/> put to sleep: bytes on its RX until it says <c>OK+WAKE</c> (3 from V607
    /// and V702 on, else 1100: over a second at 9600 baud). True when it did.
    /// </summary>
    public bool Wake() => _core.Wake();

    /// <summary>The next byte the phone sent (0 to 255), or -1 when none has come; on an HM-10 the notices are taken out (see <see cref="Hm10Core{TPort, TPins}.ReadByte"/>).</summary>
    public int ReadByte() => _core.ReadByte();

    /// <summary>Sends <paramref name="value"/> to the phone, while one is connected (else the module reads it as part of a command).</summary>
    public void WriteByte(byte value) => _core.WriteByte(value);
}

/// <summary>
/// The logic of <see cref="Hm10"/> over any <see cref="ISerialPort"/> and <see cref="IModulePins"/>: the commands of
/// the three kinds of module, the waits for their replies, the notices, the data both ways. <see cref="Hm10"/> runs one
/// over a <see cref="UartPort"/> and <see cref="ModulePins"/>; a test on .NET runs one over a model of a module. Its
/// members do what <see cref="Hm10"/>'s say. It is itself an <see cref="ISerialPort"/>.
/// </summary>
/// <remarks>
/// A struct of the port, the pins and a few fields; ChipSharp compiles it for each port and pins type as a template,
/// with no heap and no boxing (<c>where TPort : struct</c>).
/// </remarks>
public struct Hm10Core<TPort, TPins> : ISerialPort where TPort : struct, ISerialPort where TPins : struct, IModulePins
{
    // the waits, in milliseconds
    private const int Answer = 300;            // for the answer to an AT, while Open looks for the module
    private const int Limit = 1_000;           // for the reply to a command
    private const int Hold = 20;               // between the bytes of a notice: the module sends one at once
    private const int Again = 3_000;           // for the module to answer again after a restart
    private const int Settle = 100;            // after a wake, before the next command

    private ModuleLink<TPort, TPins> _link;
    private Hm10Variant _variant;              // Auto until Open found the module
    private bool _open;
    private bool _asleep;

    // a notice's bytes ReadByte has read that turned out not to be one, given back as data
    private int _word;                         // which notice they began (1 OK+CONN, 2 OK+LOST, 0 OK+ either)
    private int _next;                         // the next of them to give back
    private int _release;                      // how many of them are still to give back
    private int _pending;                      // the byte after them + 1; 0 for none

    /// <summary>The logic over <paramref name="port"/> and <paramref name="pins"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Hm10Core(TPort port, TPins pins) => _link = new ModuleLink<TPort, TPins>(port, pins);

    /// <inheritdoc cref="Hm10.Open"/>
    public bool Open(Hm10Variant variant = Hm10Variant.Auto, int timeoutMilliseconds = 3_000)
    {
        _variant = Hm10Variant.Auto;
        _open = _asleep = false;
        _link.Notices = _link.Connected = false;
        _release = _pending = 0;
        if (timeoutMilliseconds <= 0 || variant < Hm10Variant.Auto || variant > Hm10Variant.Jdy08)
        {
            return false;
        }

        _variant = Find(variant, timeoutMilliseconds);
        if (_variant == Hm10Variant.Auto)
        {
            return false;
        }

        if (_variant == Hm10Variant.Hm10)
        {
            // OK+CONN and OK+LOST, which IsConnected follows; and the STATE pin (PIO1) steady, not blinking
            if (!Set("AT+NOTI"u8, null, '1') || (_link.Pins.State() >= 0 && !Set("AT+PIO1"u8, null, '1')))
            {
                _variant = Hm10Variant.Auto;
                return false;
            }

            _link.Notices = true;
        }

        _open = true;
        return true;
    }

    /// <inheritdoc cref="Hm10.Variant"/>
    public readonly Hm10Variant Variant => _variant;

    /// <inheritdoc cref="Hm10.IsConnected"/>
    public bool IsConnected
    {
        get
        {
            var state = _link.Pins.State();
            if (state >= 0)
            {
                return state == 1;
            }

            if (!_link.Notices)
            {
                return false;
            }

            // while no phone is connected only the module's own words come: read them for an OK+CONN
            while (!_link.Connected && Take(stop: true) != -1)
            {
            }

            return _link.Connected;
        }
    }

    /// <inheritdoc cref="Hm10.Name"/>
    public bool Name(string name)
    {
        if (!Ready() || !ModuleLink<TPort, TPins>.Printable(name, 1, 12))
        {
            return false;
        }

        switch (_variant)
        {
            case Hm10Variant.Hm10:
                return Set("AT+NAME"u8, name, -1);                         // OK+Set:<name>
            case Hm10Variant.Jdy08:
                Send("AT+NAME"u8, name, -1);
                return _link.Expect("OK"u8, null, -1, Limit);               // +OK
            default:
                return Lines("AT+NAME"u8, name, -1);                       // +NAME=<name>, OK
        }
    }

    /// <inheritdoc cref="Hm10.Address"/>
    public bool Address(Span<byte> address)
    {
        if (!Ready() || address.Length < 6)
        {
            return false;
        }

        switch (_variant)
        {
            case Hm10Variant.Hm10:
                Send("AT+ADDR?"u8, null, -1);                                // OK+ADDR:<12 hex digits>
                return _link.Address(address, Limit);
            case Hm10Variant.Jdy08:
                Send("AT+MAC"u8, null, -1);                                  // the 12 digits after a : or =
                return _link.Address(address, Limit);
            default:
                return Lines("AT+LADDR"u8, null, -1, address) && _link.Addressed;   // +LADDR=<address>, OK
        }
    }

    /// <inheritdoc cref="Hm10.Baud"/>
    public bool Baud(int baud)
    {
        var code = Code(baud);
        if (!Ready() || code < 0)
        {
            return false;
        }

        bool set;
        switch (_variant)
        {
            case Hm10Variant.Hm10:
                set = Set("AT+BAUD"u8, null, code);                         // OK+Set:<code>
                break;
            case Hm10Variant.Jdy08:
                Send("AT+BOUD"u8, null, code);                               // +OK
                set = _link.Expect("OK"u8, null, -1, Limit);
                break;
            default:
                set = Lines("AT+BAUD"u8, null, code);                        // +BAUD=<code>, OK
                break;
        }

        if (!set)
        {
            return false;
        }

        // the module takes the new speed when it starts again; its answer to that may come at either speed
        Reset();
        _open = false;
        return true;
    }

    /// <inheritdoc cref="Hm10.Restart"/>
    public bool Restart()
    {
        if (!Ready() || !Reset())
        {
            return false;
        }

        _link.Connected = false;
        return Find(_variant, Again) != Hm10Variant.Auto;     // AT until it answers: it is starting
    }

    /// <inheritdoc cref="Hm10.Sleep"/>
    public bool Sleep()
    {
        if (!Ready() || _variant != Hm10Variant.Hm10)
        {
            return false;
        }

        Send("AT+SLEEP"u8, null, -1);
        _asleep = _link.Expect("OK+SLEEP"u8, null, -1, Limit);
        return _asleep;
    }

    /// <inheritdoc cref="Hm10.Wake"/>
    public bool Wake()
    {
        if (!_open || !_asleep)
        {
            return false;
        }

        // V607 and V702 on wake at 1 to 3 bytes; the firmware before them at more than 1024
        _link.Drain();
        Filler(3);
        if (!_link.Expect("OK+WAKE"u8, null, -1, Limit))
        {
            Filler(1_100);
            if (!_link.Expect("OK+WAKE"u8, null, -1, Limit))
            {
                return false;
            }
        }

        // the bytes sent after it woke end, with a pause, as a burst of their own, which it ignores: not the next command's start
        _link.Wait(Settle);
        _link.Drain();
        _asleep = false;
        return true;
    }

    /// <summary>
    /// The next byte the phone sent (0 to 255), or -1 when none has come. On an HM-10 the notices <c>OK+CONN</c>
    /// (with the phone's address after it when the module was set <c>AT+NOTP1</c>) and <c>OK+LOST</c> are taken out
    /// and kept for <see cref="IsConnected"/>: an <c>O</c> holds the bytes back until the rest of a notice has come or
    /// not, waiting at most 20 ms for each next byte; bytes that turn out not to be one come as they were.
    /// </summary>
    public int ReadByte() => Take(stop: false);

    /// <inheritdoc cref="Hm10.WriteByte"/>
    public void WriteByte(byte value) => _link.Port.WriteByte(value);

    /// <summary>
    /// A byte of the phone's (-1: none has come), the notices taken out; with <paramref name="stop"/>, -2 after a notice
    /// rather than going on to the next byte.
    /// </summary>
    private int Take(bool stop)
    {
        while (true)
        {
            if (_release > 0)
            {
                _release--;
                return ModuleLink<TPort, TPins>.Notice(_word, _next++);
            }

            if (_pending != 0)
            {
                var held = _pending - 1;
                _pending = 0;
                return held;
            }

            var c = _link.Port.ReadByte();
            if (c != 'O' || !_link.Notices)
            {
                return c;
            }

            // OK+CONN or OK+LOST may start here
            var matched = 1;
            var word = 0;
            var next = -1;
            while (matched < 7)
            {
                next = _link.Next(_link.Clock + Hold);
                if (next < 0)
                {
                    break;
                }

                if (matched == 3)
                {
                    word = next == 'C' ? 1 : next == 'L' ? 2 : 0;
                    if (word == 0)
                    {
                        break;
                    }
                }
                else if (next != ModuleLink<TPort, TPins>.Notice(word, matched))
                {
                    break;
                }

                matched++;
            }

            if (matched == 7)
            {
                _link.Connected = word == 1;
                if (word == 1)
                {
                    SkipAddress();
                }

                if (stop)
                {
                    return -2;
                }

                continue;
            }

            // not a notice: the bytes as they came, the one that differed after them
            _word = word;
            _next = 1;
            _release = matched - 1;
            _pending = next + 1;
            return 'O';
        }
    }

    /// <summary>After <c>OK+CONN</c>: the <c>:</c> and 12 hex digits of the phone's address, there when the module was set <c>AT+NOTP1</c>.</summary>
    private void SkipAddress()
    {
        var c = _link.Next(_link.Clock + Hold);
        if (c != ':')
        {
            _pending = c + 1;                      // the phone's first byte, or none
            return;
        }

        for (var i = 0; i < 12; i++)
        {
            c = _link.Next(_link.Clock + Hold);
            if (ModuleLink<TPort, TPins>.Hex(c) < 0)
            {
                _pending = c + 1;
                return;
            }
        }
    }

    /// <summary>
    /// <see cref="Probe"/> again and again, each at least <see cref="Answer"/> ms after the one before, until one answers
    /// or <paramref name="limit"/> ms have gone: the kind that answered, Auto for none.
    /// </summary>
    private Hm10Variant Find(Hm10Variant variant, int limit)
    {
        var deadline = _link.Clock + limit;
        while (true)
        {
            var started = _link.Clock;
            var found = Probe(variant);
            if (found != Hm10Variant.Auto)
            {
                return found;
            }

            if (_link.Clock - deadline >= 0)
            {
                return Hm10Variant.Auto;
            }

            if (_link.Clock - started < Answer)
            {
                _link.Wait(Answer - (_link.Clock - started));  // something else answered at once: not too often
            }
        }
    }

    /// <summary>One <c>AT</c> in <paramref name="variant"/>'s form (each form in turn for Auto): the kind that answered, Auto for none.</summary>
    private Hm10Variant Probe(Hm10Variant variant)
    {
        _link.Drain();
        if (variant != Hm10Variant.Cc41)
        {
            _link.Write("AT"u8);
            if (_link.Expect("OK"u8, null, -1, Answer))
            {
                // OK+LOST: the HM-10 let a phone go; the rest is read before the next command
                return variant != Hm10Variant.Auto ? variant : _link.Before == '+' ? Hm10Variant.Jdy08 : Hm10Variant.Hm10;
            }

            if (variant != Hm10Variant.Auto)
            {
                return Hm10Variant.Auto;
            }

            _link.Write("\r\n"u8);                                           // AT and CR LF: the CC41-A's form
        }
        else
        {
            _link.Write("AT\r\n"u8);
        }

        return _link.Lines(Answer, default) == ModuleLink<TPort, TPins>.Ok ? Hm10Variant.Cc41 : Hm10Variant.Auto;
    }

    /// <summary>Open, awake, and no phone connected as far as the driver can tell.</summary>
    private bool Ready() => _open && !_asleep && !IsConnected;

    /// <summary>The module's restart command; true when it answered.</summary>
    private bool Reset()
    {
        switch (_variant)
        {
            case Hm10Variant.Hm10:
                Send("AT+RESET"u8, null, -1);
                return _link.Expect("OK+RESET"u8, null, -1, Limit);
            case Hm10Variant.Jdy08:
                Send("AT+RST"u8, null, -1);
                return _link.Expect("OK"u8, null, -1, Limit);               // +OK
            default:
                return Lines("AT+RESET"u8, null, -1);
        }
    }

    /// <summary>The module's code for <paramref name="baud"/>, as a digit; -1 for a speed it does not have.</summary>
    private readonly int Code(int baud)
    {
        switch (_variant)
        {
            case Hm10Variant.Hm10:
                return baud switch
                {
                    9600 => '0', 19200 => '1', 38400 => '2', 57600 => '3', 115200 => '4', 4800 => '5', 2400 => '6',
                    230400 => '8', _ => -1,
                };
            case Hm10Variant.Jdy08:
                return baud switch { 115200 => '0', 57600 => '1', 38400 => '2', 19200 => '3', 9600 => '4', _ => -1 };
            case Hm10Variant.Cc41:
                return baud switch
                {
                    1200 => '1', 2400 => '2', 4800 => '3', 9600 => '4', 19200 => '5', 38400 => '6', 57600 => '7',
                    115200 => '8', 230400 => '9', _ => -1,
                };
            default:
                return -1;
        }
    }

    /// <summary>Sends <paramref name="command"/>, <paramref name="text"/> (when not null) and <paramref name="last"/> (when 0 or more), with no line end, after reading what came before.</summary>
    private void Send(ReadOnlySpan<byte> command, string? text, int last)
    {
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
    }

    /// <summary>An HM-10 setting: sends it and waits for <c>OK+Set:</c> and the same value.</summary>
    private bool Set(ReadOnlySpan<byte> command, string? text, int last)
    {
        Send(command, text, last);
        return _link.Expect("OK+Set"u8, text, last, Limit);
    }

    /// <summary>A CC41-A command: sends it with CR LF and waits for its OK.</summary>
    private bool Lines(ReadOnlySpan<byte> command, string? text, int last) => Lines(command, text, last, default);

    private bool Lines(ReadOnlySpan<byte> command, string? text, int last, Span<byte> address)
    {
        Send(command, text, last);
        _link.Write("\r\n"u8);
        return _link.Lines(Limit, address) == ModuleLink<TPort, TPins>.Ok;
    }

    /// <summary>Sends <paramref name="count"/> bytes that make no command, to wake an HM-10 (its data sheet's example: "I am iron man, …").</summary>
    private void Filler(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _link.Port.WriteByte((byte)'I');
        }
    }
}
