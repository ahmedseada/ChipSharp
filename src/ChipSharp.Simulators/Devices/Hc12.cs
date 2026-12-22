using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// An HC-12 433 MHz radio module on a UART, with its SET pin on a pin of the chip, and a second HC-12 in the air that
/// sends back what it hears (--serial &lt;uart&gt;=hc12@&lt;set pin&gt;[c&lt;its channel&gt;][none]), as HC Tech's "HC-12
/// Wireless RF UART Communication Module V2.4 User Manual" (2016-12-02) describes it, as tools/rp2040-sim/devices/hc12.mjs
/// models it:
/// <list type="bullet">
/// <item>from the factory: 9600 baud 8N1, channel 001 (433.4 MHz, 400 kHz a channel), FU3, power 8 (20 dBm)</item>
/// <item>SET low: command mode, at the speed the module has, the commands taken 40 ms after it fell ("need to wait for
/// the 40ms to send AT command"); SET high (let go: the module's 10 kOhm pull-up): the settings changed take effect, the
/// transparent mode 80 ms after it rose, and command mode again only 200 ms after that ("at least wait for 200mS before
/// entering the AT command mode again")</item>
/// <item>a command is the bytes that come with no pause of more than 3 byte times, with no line end (a CR LF after it is
/// taken too): AT, AT+Bxxxx, AT+Cxxx, AT+FUx, AT+Px, AT+Ry (B, C, F, P), AT+RX, AT+Udps, AT+V, AT+SLEEP, AT+DEFAULT,
/// each answered as the manual's examples are, with CR LF; anything else ERROR</item>
/// <item>FU4 sets the speed to 1200, FU2 takes one above 4800 down to 4800; AT+SLEEP puts it to sleep once out of command
/// mode (no bytes either way) until it is in command mode again</item>
/// <item>in transparent mode what the chip sends goes into the air, a packet at each line end or pause of 20 ms; the
/// other module, on channel 1 in FU3 at 9600 baud unless the option gives its channel (c21), hears a packet sent on its
/// channel in its mode at its speed, and sends it back 20 ms later (none: no other module)</item>
/// </list>
/// The chip's UART must be at the module's speed: a byte at another speed is said once and lost. What it prints:
/// <code>
/// HC-12 AT+C001: OK+C001              each command and its answer
/// HC-12 channel 1 (433.400 MHz), FU3, 9600 baud, 20 dBm    the settings, when they take effect
/// HC-12 sent "ChipSharp 1\n"          a packet into the air
/// HC-12 heard "ChipSharp 1\n"         the other module's packet, given to the chip
/// HC-12 nobody heard it: the other module is on channel 1, FU3, 9600 baud
/// </code>
/// and once each: "a command 12 ms after SET fell: the manual asks for 40 ms", "command mode 120 ms after SET rose: the
/// manual asks for 200 ms", "the UART at 19200 baud, the module at 9600: bytes lost". The model is written from the
/// manual by the same hand as the driver: it shows that the program and the driver work together, not that the manual
/// was read right. Only real modules show that.
/// </summary>
public sealed partial class Hc12 : ISerialDevice
{
    private const double MS = 1e6;
    private static readonly int[] BAUDS = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];
    private static readonly int[] POWERS = [-1, 2, 5, 8, 11, 14, 17, 20];

    private readonly SerialWire _wire;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly int _set;
    private readonly (int Channel, int Fu, int Baud)? _partner;
    private readonly HashSet<string> _said = [];
    private readonly DeviceAlarm _alarm;
    private Settings _settings = new(9600, 1, 3, 8);
    private Settings _next;                          // what command mode has set, from SET's rise on
    private bool _sleepNext;
    private bool _asleep;
    private bool _command;                           // in command mode
    private double _commandFrom;                     // when the commands are taken
    private double _transparentFrom;                 // when what comes is sent into the air
    private double _again = double.NegativeInfinity; // when command mode may come again
    private List<byte> _bytes = [];
    private List<byte> _packet = [];
    private string? _printedSettings;

    public Hc12(SerialWire wire, SimulatedChip chip, Action<string> report, string? option, ISerialPins? pins)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        var match = OptionPattern().Match(option ?? "");
        _wire = wire;
        _chip = chip;
        _report = text => report($"HC-12 {text}");
        _set = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        _partner = match.Groups[3].Success ? null
            : (match.Groups[2].Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 1, 3, 9600);
        _next = _settings;
        _alarm = chip.CreateAlarm(Pause);
        if (pins is null)
        {
            _report("no SET pin in this simulator: transparent mode only");
        }
        else
        {
            pins.Watch(_set, SetPin);
        }

        if (pins is not null && pins.Low(_set))
        {
            // SET low at power-up: command mode at 9600 8N1 (the second way)
            _command = true;
            _commandFrom = 0;
        }
    }

    /// <summary>
    /// What follows '@' for an hc12 (hc12.mjs's parseHc12, serial-devices.mjs's parse hook): null when it is a pin (0 to
    /// 29), maybe the other module's channel (1 to 127) and maybe none; the error's text otherwise.
    /// </summary>
    public static string? Parse(string? text)
    {
        var match = OptionPattern().Match(text ?? "");
        var channel = match.Success && match.Groups[2].Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
        return !match.Success || int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) > 29 || channel < 1 || channel > 127
            ? "an hc12 takes its SET pin after '@' (0 to 29), maybe c and the other module's channel (1 to 127), " +
                "and maybe none for no other module: 1=hc12@6, 1=hc12@6c3, 1=hc12@6none"
            : null;
    }

    public void Receive(byte value)
    {
        var now = _chip.Nanoseconds;
        var baudRate = _wire.Uart.BaudRate;
        if (baudRate != _settings.Baud && !(_command && _commandFrom == 0 && baudRate == 9600))
        {
            Once($"the UART at {JsText.Number(baudRate)} baud, the module at {Text(_settings.Baud)}: bytes lost");
            return;
        }

        if (_command)
        {
            if (now < _commandFrom)
            {
                Once($"a command {JsText.Fixed((now - _commandFrom + 40 * MS) / MS, 0)} ms after SET fell: the manual asks " +
                    "for 40 ms");
                return;
            }

            _bytes.Add(value);
            _alarm.Schedule(3 * ByteTime());
            return;
        }

        if (_asleep)
        {
            Once("asleep: what the chip sends is lost");
            return;
        }

        if (now < _transparentFrom)
        {
            Once($"a byte {JsText.Fixed((now - _transparentFrom + 80 * MS) / MS, 0)} ms after SET rose: the manual asks " +
                "for 80 ms");
        }

        _packet.Add(value);
        if (value == 10)
        {
            _alarm.Cancel();
            Send();
        }
        else
        {
            _alarm.Schedule(20 * MS);
        }
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Quoted(IEnumerable<byte> bytes) =>
        "\"" + string.Concat(bytes.Select(b => b == 10 ? "\\n" : b == 13 ? "\\r" : b is >= 32 and < 127 ? ((char)b).ToString()
            : $"\\x{b.ToString("x2", CultureInfo.InvariantCulture)}")) + "\"";

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report(text);
        }
    }

    private void SetPin(bool low)
    {
        var now = _chip.Nanoseconds;
        if (low && !_command)
        {
            if (now < _again)
            {
                Once($"command mode {JsText.Fixed((now - _again + 200 * MS) / MS, 0)} ms after SET rose: the manual asks " +
                    "for 200 ms");
            }

            _command = true;
            _commandFrom = now + 40 * MS;
            _next = _settings;
            _sleepNext = false;
            _asleep = false;               // command mode wakes it
            _bytes = [];
        }
        else if (!low && _command)
        {
            _command = false;
            _settings = _next;
            _asleep = _sleepNext;
            _transparentFrom = now + 80 * MS;
            _again = now + 200 * MS;       // reset, and command mode only 200 ms later
            _bytes = [];
            PrintSettings();
        }
    }

    private void PrintSettings()
    {
        var (baud, channel, fu, power) = _settings;
        var text = $"channel {Text(channel)} ({JsText.Fixed(433.4 + 0.4 * (channel - 1), 3)} MHz), FU{Text(fu)}, {Text(baud)} baud, " +
            $"{Text(POWERS[power - 1])} dBm{(_asleep ? ", asleep" : "")}";
        if (text != _printedSettings)
        {
            _report(text);
            _printedSettings = text;
        }
    }

    private double ByteTime() => 10 * 1e9 / (_wire.Uart.BaudRate is var baud && baud != 0 && !double.IsNaN(baud) ? baud : 9600);

    // A pause: the end of a command in command mode, of a packet in transparent mode.
    private void Pause()
    {
        if (_command)
        {
            Carry();
        }
        else if (_packet.Count > 0)
        {
            Send();
        }
    }

    private void Carry()
    {
        var text = string.Concat(_bytes.Select(b => (char)b));
        _bytes = [];
        text = LineEndPattern().Replace(text, "", 1);
        var answer = Answer(text);
        _report($"{text}: {answer.Replace("\r\n", " ", StringComparison.Ordinal).Trim()}");
        _wire.Send(Encoding.Latin1.GetBytes(answer), 2 * MS);
    }

    private string Answer(string text)
    {
        if (text == "AT")
        {
            return "OK\r\n";
        }

        Match m;
        if ((m = BaudPattern().Match(text)).Success && Number(m.Groups[1].Value) is var given && BAUDS.Any(baud => baud == given))
        {
            _next = _next with { Baud = _next.Fu == 4 ? 1200 : _next.Fu == 2 ? Math.Min(4800, (int)given) : (int)given };
            return $"OK+B{m.Groups[1].Value}\r\n";
        }

        if ((m = ChannelPattern().Match(text)).Success && Number(m.Groups[1].Value) is >= 1 and <= 127)
        {
            _next = _next with { Channel = (int)Number(m.Groups[1].Value) };
            return $"OK+C{m.Groups[1].Value}\r\n";
        }

        if ((m = FuPattern().Match(text)).Success)
        {
            _next = _next with { Fu = m.Groups[1].Value[0] - '0' };
            if (_next.Fu == 4)
            {
                _next = _next with { Baud = 1200 };
            }
            else if (_next.Fu == 2 && _next.Baud > 4800)
            {
                _next = _next with { Baud = 4800 };
            }

            return $"OK+FU{m.Groups[1].Value}\r\n";
        }

        if ((m = PowerPattern().Match(text)).Success)
        {
            _next = _next with { Power = m.Groups[1].Value[0] - '0' };
            return $"OK+P{m.Groups[1].Value}\r\n";
        }

        var (nextBaud, nextChannel, nextFu, nextPower) = _next;
        var rp = $"OK+RP:{(POWERS[nextPower - 1] >= 0 ? "+" : "")}{Text(POWERS[nextPower - 1])}dBm";
        var three = Text(nextChannel).PadLeft(3, '0');
        // (hc12.mjs's `text in replies` is also true of the names an object has from Object.prototype, "toString" and the
        // like, which make Node.js fail with a TypeError: here they are ERROR)
        var reply = text switch
        {
            "AT+RB" => $"OK+B{Text(nextBaud)}\r\n",
            "AT+RC" => $"OK+RC{three}\r\n",
            "AT+RF" => $"OK+FU{Text(nextFu)}\r\n",
            "AT+RP" => $"{rp}\r\n",
            "AT+RX" => $"OK+FU{Text(nextFu)}\r\nOK+B{Text(nextBaud)}\r\nOK+C{three}\r\n{rp}\r\n",
            "AT+V" => "www.hc01.com  HC-12_V2.4\r\n",
            _ => null,
        };
        if (reply is not null)
        {
            return reply;
        }

        if ((m = UartPattern().Match(text)).Success)
        {
            return $"OK+U{m.Groups[1].Value}{m.Groups[2].Value}{m.Groups[3].Value}\r\n";
        }

        if (text == "AT+SLEEP")
        {
            _sleepNext = true;
            return "OK+SLEEP\r\n";
        }

        if (text == "AT+DEFAULT")
        {
            _next = new Settings(9600, 1, 3, 8);
            return "OK+DEFAULT\r\n";
        }

        return "ERROR\r\n";
    }

    // Number(digits): ASCII digits as a double (Infinity past the largest)
    private static double Number(string digits) => double.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    // A packet into the air; the other module hears it on its channel, in its mode, at its speed, and sends it back.
    private void Send()
    {
        var bytes = _packet;
        _packet = [];
        _report($"sent {Quoted(bytes)}");
        var (baud, channel, fu, _) = _settings;
        if (_partner is not { } partner)
        {
            return;
        }

        if (partner.Channel != channel || partner.Fu != fu || partner.Baud != baud)
        {
            _report($"nobody heard it: the other module is on channel {Text(partner.Channel)}, FU{Text(partner.Fu)}, " +
                $"{Text(partner.Baud)} baud");
            return;
        }

        // the other module sends it back 20 ms later, and this one gives it to the chip as it comes
        _chip.CreateAlarm(() =>
        {
            if (_asleep || _command)
            {
                return;
            }

            _report($"heard {Quoted(bytes)}");
            _wire.Send(bytes);
        }).Schedule(20 * MS);
    }

    // The module's settings: its speed, channel, mode (FU) and power (1 to 8).
    private sealed record Settings(int Baud, int Channel, int Fu, int Power);

    // hc12.mjs's patterns (JavaScript's \d is [0-9], its $ without the m flag \z)
    [GeneratedRegex(@"^([0-9]{1,2})(?:c([0-9]{1,3}))?(none)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex OptionPattern();

    [GeneratedRegex(@"\r?\n\z|\r\z", RegexOptions.CultureInvariant)]
    private static partial Regex LineEndPattern();

    [GeneratedRegex(@"^AT\+B([0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex BaudPattern();

    [GeneratedRegex(@"^AT\+C([0-9]{3})\z", RegexOptions.CultureInvariant)]
    private static partial Regex ChannelPattern();

    [GeneratedRegex(@"^AT\+FU([1-4])\z", RegexOptions.CultureInvariant)]
    private static partial Regex FuPattern();

    [GeneratedRegex(@"^AT\+P([1-8])\z", RegexOptions.CultureInvariant)]
    private static partial Regex PowerPattern();

    [GeneratedRegex(@"^AT\+U([5-8])([NOE])([123])\z", RegexOptions.CultureInvariant)]
    private static partial Regex UartPattern();
}
