using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A chip's UART as the serial devices take it (rp2040js's RPUART, as tools/rp2040-sim/devices/serial-devices.mjs uses
/// it; tools/avr-sim/run.mjs gives the ATmega's USART the same way).
/// </summary>
public interface ISerialPort
{
    /// <summary>
    /// The speed the program set, in bits a second (rp2040js's baudRate: Math.round(clk_peri / (divisor * 16)), which is
    /// Infinity before the program sets a divisor); 0 or NaN for none, which the devices take as 115200 (the HC-12 9600).
    /// </summary>
    double BaudRate { get; }

    /// <summary>
    /// The PL011's UARTLCR_H as the program wrote it. A device reads the frame from PEN (bit 1, a parity bit) and STP2
    /// (bit 3, two stop bits); the Modbus unit WLEN (bits 5 and 6) and EPS (bit 2) too. A chip with another UART gives its
    /// frame in those bits (avr-sim: PEN and STP2 alone).
    /// </summary>
    uint LineCtrlRegister { get; }

    /// <summary>What takes each byte the program sends, the moment it writes it; a device puts itself here.</summary>
    Action<byte>? OnByte { get; set; }

    /// <summary>A byte for the program's receiver: its stop bit has just ended.</summary>
    void FeedByte(byte value);
}

/// <summary>
/// A chip's pins as a device with a pin of its own reaches them (the HC-12's SET), from the simulator that runs it.
/// </summary>
public interface ISerialPins
{
    /// <summary>Whether the pin is driven low (let go, a module's pull-up holds it high).</summary>
    bool Low(int pin);

    /// <summary>Calls <paramref name="changed"/> with whether the pin is low, each time that changes.</summary>
    void Watch(int pin, Action<bool> changed);
}

/// <summary>A device on a serial wire: it takes each byte the chip sends, once the byte's stop bit has ended.</summary>
public interface ISerialDevice
{
    void Receive(byte value);
}

/// <summary>
/// A --serial: the UART, the device, and what came after '@' (null for nothing), which the device reads; a device with
/// options of a kind of its own (the ESP-AT modem, the HC-12) has had them checked by <see cref="SerialDevices.Parse"/>.
/// </summary>
public sealed record SerialOption(int Port, string Device, string? Option);

/// <summary>
/// The two wires between a chip's UART and a device, each with its bytes in turn at the port's speed (serial-devices.mjs's
/// SerialWire). rp2040js hands a byte on the moment the program writes it; a wire takes its frame's bits' time for it
/// (ten at 8N1, eleven at 8E1). So the wire gives each byte its time on the wire at the port's speed, one after another,
/// and hands the device a byte when its stop bit has ended; what the device sends reaches the chip's RX the same way.
/// Times are the chip's (<see cref="SimulatedChip.Nanoseconds"/>), the alarms its own (<see cref="SimulatedChip.CreateAlarm"/>):
/// on an RP2 to the nanosecond as rp2040js's clock has them, on an AVR rounded to its cycles as avr-sim's clock rounds them.
/// </summary>
public sealed class SerialWire
{
    private readonly SimulatedChip _chip;

    public SerialWire(ISerialPort uart, SimulatedChip chip)
    {
        ArgumentNullException.ThrowIfNull(uart);
        ArgumentNullException.ThrowIfNull(chip);
        Uart = uart;
        _chip = chip;
        ToDevice = new Way(chip.CreateAlarm(() => Arrived(ToDevice!, value => Device!.Receive(value))));
        ToChip = new Way(chip.CreateAlarm(() => Arrived(ToChip!, value => Uart.FeedByte(value))));
    }

    /// <summary>The chip's UART.</summary>
    public ISerialPort Uart { get; }

    /// <summary>The device on the wires.</summary>
    public ISerialDevice? Device { get; set; }

    /// <summary>The wire from the chip's TX to the device.</summary>
    public Way ToDevice { get; }

    /// <summary>The wire from the device to the chip's RX.</summary>
    public Way ToChip { get; }

    /// <summary>One bit's time in nanoseconds, at the speed the program opened the port with.</summary>
    public double Bit => 1e9 / (Uart.BaudRate is var baud && baud != 0 && !double.IsNaN(baud) ? baud : 115200);

    /// <summary>The bits of a byte on the wire in the port's format (the PL011's LCR_H: PEN, STP2): start, data, parity, stop.</summary>
    public int Frame
    {
        get
        {
            var control = Uart.LineCtrlRegister;
            return 10 + (int)((control >> 1) & 1) + (int)((control >> 3) & 1);
        }
    }

    /// <summary>
    /// A byte on <paramref name="way"/>: it starts no sooner than <paramref name="after"/> nanoseconds from now, and not
    /// before the byte ahead of it has ended; it arrives at the end of its stop bit.
    /// </summary>
    public void Put(Way way, byte value, double after)
    {
        ArgumentNullException.ThrowIfNull(way);
        var starts = Math.Max(_chip.Nanoseconds + after, way.Until);
        way.Until = starts + Frame * Bit;
        way.Queue.Enqueue((value, way.Until));
        if (way.Queue.Count == 1)
        {
            way.Alarm.Schedule(way.Until - _chip.Nanoseconds);
        }
    }

    /// <summary>What the device sends: the bytes in turn, the first one no sooner than <paramref name="after"/> nanoseconds from now.</summary>
    public void Send(IEnumerable<byte> bytes, double after = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        foreach (var value in bytes)
        {
            Put(ToChip, value, after);
        }
    }

    private void Arrived(Way way, Action<byte> deliver)
    {
        var (value, _) = way.Queue.Dequeue();
        if (way.Queue.Count > 0)
        {
            way.Alarm.Schedule(Math.Max(1, way.Queue.Peek().At - _chip.Nanoseconds));
        }

        deliver(value);
    }

    /// <summary>One of the two wires: the bytes on their way, and when the last of them ends.</summary>
    public sealed class Way(DeviceAlarm alarm)
    {
        /// <summary>When the last byte put on the wire ends, in nanoseconds (0 before any).</summary>
        public double Until { get; internal set; }

        internal Queue<(byte Value, double At)> Queue { get; } = new();

        internal DeviceAlarm Alarm { get; } = alarm;
    }
}

/// <summary>
/// The simulated devices on a UART's two wires (--serial &lt;uart&gt;=&lt;device&gt;[@&lt;option&gt;]), as
/// tools/rp2040-sim/devices/serial-devices.mjs puts them there for rp2040-sim's run.mjs and avr-sim's:
/// <code>
/// --serial 1=dfplayer[@boot|@nocard|@silent]   a DFPlayer Mini (DfPlayer)
/// --serial 1=tmc2209[@1|@2|@3|@noisy|@deaf]    a TMC2209 stepper driver's one-wire port (Tmc2209)
/// --serial 1=modbus[@8n1|@echo|@junk|...]      a Modbus RTU unit, number 17 (ModbusUnit has the options)
/// --serial 1=pms5003[@settled|@asleep|@noise|@silent]   a PMS5003 dust sensor (Pms5003)
/// --serial 1=mhz19[@settled|@noise|@silent]    an MH-Z19 CO2 sensor (MhZ19)
/// --serial 1=espat[@3.3|@1.7|@example.com=127.0.0.1:8080|...]
///                                              an ESP-AT Wi-Fi modem, its connections the PC's own sockets
///                                              (EspAtModem has the options; several with commas)
/// --serial 1=hc12@&lt;set pin&gt;[c&lt;channel&gt;][none]  an HC-12 433 MHz radio module, its SET on a pin, and another one
///                                              in the air on channel 1 (or the one given) that sends back what it
///                                              hears (Hc12); none: no other module
/// </code>
/// Each device prints its lines through the log it is given, as "UART1 DFPlayer ready, sources 2": the simulator puts
/// its time in front.
/// </summary>
public static partial class SerialDevices
{
    // serial-devices.mjs's DEVICES, in its order: each device's options (as the usage shows them), the hook that reads
    // options of a kind of its own (its error's text, or null), and what makes it
    private static readonly (string Name, string[] Options, Func<string?, string?>? Parse,
        Func<SerialWire, SimulatedChip, Action<string>, string?, ISerialPins?, ISerialDevice> Make)[] DEVICES =
    [
        ("dfplayer", DfPlayer.Options, null, (wire, chip, report, option, _) => new DfPlayer(wire, chip, report, option)),
        ("tmc2209", Tmc2209.Options, null, (wire, chip, report, option, _) => new Tmc2209(wire, chip, report, option)),
        ("modbus", ModbusUnit.Options, null, (wire, chip, report, option, _) => new ModbusUnit(wire, chip, report, option)),
        ("pms5003", Pms5003.Options, null, (wire, chip, report, option, _) => new Pms5003(wire, chip, report, option)),
        ("mhz19", MhZ19.Options, null, (wire, chip, report, option, _) => new MhZ19(wire, chip, report, option)),
        ("espat", EspAtModem.Usage, text => EspAtModem.Parse(text).Error,
            (wire, chip, report, option, _) => new EspAtModem(wire, chip, report, EspAtModem.Parse(option).Option!)),
        ("hc12", ["<set pin>[c<channel>][none]"], Hc12.Parse,
            (wire, chip, report, option, pins) => new Hc12(wire, chip, report, option, pins)),
    ];

    /// <summary>The usage of the option (serial-devices.mjs's SERIAL_USAGE).</summary>
    public static string Usage { get; } = $"[--serial <uart>=<{string.Join('|', DEVICES.Select(device => device.Name))}>[@<option>]]...";

    /// <summary>
    /// The device a --serial value names, e.g. "1=dfplayer@boot" (serial-devices.mjs's parseSerialOption); a
    /// <see cref="UsageException"/> with serial-devices.mjs's message when it is not valid. A device with options of a kind
    /// of its own reads them itself. <paramref name="uarts"/>: the chip's (the Uno has 0 alone).
    /// </summary>
    public static SerialOption Parse(string? value, IReadOnlyList<int> uarts)
    {
        ArgumentNullException.ThrowIfNull(uarts);
        var match = SerialPattern().Match(value ?? "");
        var device = match.Success && uarts.Contains(match.Groups[1].Value[0] - '0')
            ? Array.FindIndex(DEVICES, entry => entry.Name == match.Groups[2].Value) : -1;
        var option = match.Success && match.Groups[3].Success ? match.Groups[3].Value : null;
        var port = match.Success ? match.Groups[1].Value[0] - '0' : 0;
        if (device >= 0 && DEVICES[device].Parse is { } parse)
        {
            return parse(option) is { } error ? throw new UsageException($"--serial {value}: {error}")
                : new SerialOption(port, match.Groups[2].Value, option);
        }

        if (device < 0 || (option is not null && !DEVICES[device].Options.Contains(option)))
        {
            throw new UsageException($"--serial takes a UART ({string.Join(" or ", uarts)}), a device and maybe an option of its own: " +
                $"{string.Join(", ", DEVICES.Select(entry => $"{entry.Name}[@{string.Join('|', entry.Options)}]"))}, " +
                $"e.g. {uarts[^1].ToString(CultureInfo.InvariantCulture)}=dfplayer, not '{value ?? "undefined"}'.");
        }

        return new SerialOption(port, match.Groups[2].Value, option);
    }

    /// <summary>
    /// Puts the devices of <paramref name="options"/> on their UARTs (serial-devices.mjs's startSerialDevices). The device
    /// takes the port's bytes; on UART0 the console's lines are still printed too (what <see cref="ISerialPort.OnByte"/>
    /// had keeps them). <paramref name="log"/> takes each line a device prints, as "UART1 ..."; the simulator puts its time
    /// in front. <paramref name="pins"/>: how a device with a pin of its own reaches the chip's pins (the HC-12's SET);
    /// null where the simulator gives none. Returns what ends the run for them: the PC's sockets of an ESP-AT modem closed
    /// (a Node.js process closes them as it ends; chipsim's run may be one of many in its process).
    /// </summary>
    public static Action Start(IReadOnlyList<SerialOption> options, IReadOnlyList<ISerialPort> uarts, SimulatedChip chip,
        Action<string> log, ISerialPins? pins = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(uarts);
        ArgumentNullException.ThrowIfNull(log);
        var finish = new List<Action>();
        foreach (var (port, name, option) in options)
        {
            var uart = uarts[port];
            var wire = new SerialWire(uart, chip);
            var number = port.ToString(CultureInfo.InvariantCulture);
            var device = DEVICES.First(entry => entry.Name == name).Make(wire, chip, text => log($"UART{number} {text}"), option, pins);
            wire.Device = device;
            if (device is EspAtModem modem)
            {
                finish.Add(modem.Finish);
            }

            var console = port == 0 ? uart.OnByte : null;
            uart.OnByte = value =>
            {
                console?.Invoke(value);
                wire.Put(wire.ToDevice, value, 0);
            };
        }

        return () => finish.ForEach(action => action());
    }

    /// <summary>"7e ff 06": bytes in two hex digits each, a space between them (the devices' hex(bytes)).</summary>
    internal static string Hex(IEnumerable<int> bytes) =>
        string.Join(' ', bytes.Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));

    // serial-devices.mjs's pattern: JavaScript's '.' without the s flag is any character but a line terminator, its $ (no m
    // flag) the end of the text
    [GeneratedRegex(@"^([01])=([a-z0-9]+)(?:@([^\n\r\u2028\u2029]+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SerialPattern();
}
