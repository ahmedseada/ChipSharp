using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>The SX1262's option after '=': the other radio (<see cref="Sx1276Other"/>'s) and the module's TCXO in millivolts (0: a crystal).</summary>
public sealed record Sx1262Other(double Frequency, int Spreading, int Khz, int Tcxo);

/// <summary>
/// A Semtech SX1262 LoRa radio on an SPI bus, with its chip select, its BUSY pin and maybe its reset and DIO1 on pins of the
/// program's, and a second radio in the air (--spi 0=sx1262@PB2,PB1,PB0=868100000), as its data sheet "SX1261/2"
/// DS.SX1261-2.W.APP Rev. 1.2 (June 2019) describes it in LoRa mode and tools/rp2040-sim/devices/sx1262.mjs models it:
/// <list type="bullet">
/// <item>a transfer is a command, an opcode and its values (11); it takes one only while BUSY is low, and what comes while
/// BUSY is high is said and lost. After a command that writes, BUSY rises 600 ns later (8.3.1) and stays high while the chip
/// works</item>
/// <item>how long it works: half as long again as the data sheet's typical times (5.3 ms from the start or from sleep, 5.3
/// ms for a calibration of everything, 190 us to sending, 125 us to receiving); 10 us for a setting, 3 ms for an image
/// calibration; a TCXO's delay on top each time the 32 MHz clock starts</item>
/// <item>NRESET high after low starts it; the chip select going low wakes it from sleep (13.1.1); for 500 us after SetSleep
/// it hears nothing</item>
/// <item>a module with a TCXO (tcxo1700 to tcxo3300 after the option's values) has no clock until SetDIO3AsTcxoCtrl gives it
/// its voltage (13.3.6): XOSC_START_ERR and failed calibrations (9.2.1), and no sending</item>
/// <item>SetPacketType first, then the modulation, then the packet's form (14.4); sending takes the time of 6.1.4's formula,
/// then TxDone; SetTx's time-out ends it; receiving goes on (13.1.5)</item>
/// <item>a packet received goes behind the one before in the buffer of 256 bytes, which wraps; one longer than
/// SetPacketParams' length is not taken (table 13-68); an IRQ is noted only when SetDioIrqParams' mask has it, and shows on
/// DIO1 when DIO1's mask has it (13.3.2)</item>
/// </list>
/// The other radio is on the frequency given, at spreading factor 7 and 125 kHz unless said, sync word 18. It hears a packet
/// when all four agree, and 20 ms later sends the same bytes back at -57 dBm with an SNR of 9.5 dB; "far" is answered at an
/// SNR of -6 dB, "bad" with a wrong CRC, "bare" without a CRC, "two" twice, the second time with an "!" behind, and "quiet"
/// not at all. It prints the settings when they change, and each packet:
/// <code>
/// SPI0 SX1262 868.100 MHz, SF7, 125 kHz, 4/5, sync 18, 2 dBm, CRC on, DIO2 the antenna switch
/// SPI0 SX1262 sent 5 bytes in 30.976 ms: 68 65 6c 6c 6f
/// SPI0 SX1262 received 5 bytes at 0: 68 65 6c 6c 6f
/// </code>
/// </summary>
public sealed partial class Sx1262 : ISpiDevice
{
    private const double RiseNs = 600, SettingNs = 10e3, StartNs = 5.25e6, CalibrateNs = 5.25e6, ImageNs = 3e6;
    private const double ToXoscNs = 47e3, ToRxNs = 125e3, ToTxNs = 190e3, DeafNs = 500e3;
    private const int TxDone = 0x001, RxDone = 0x002, CrcErr = 0x040, TimeoutIrq = 0x200, XoscStartErr = 0x20, CalibrationErrs = 0x1F;
    private const int IqPolarity = 0x736, Sync = 0x740, HeaderCrc = 0x76B, TxModulation = 0x889, TxClamp = 0x8D8, Ocp = 0x8E7;

    private static readonly Dictionary<int, double> KhzOf = new()
    {
        [0] = 7.8125, [8] = 10.4166667, [1] = 15.625, [9] = 20.8333333, [2] = 31.25, [10] = 41.6666667, [3] = 62.5, [4] = 125, [5] = 250,
        [6] = 500,
    };

    private static readonly int[] Millivolts = [1600, 1700, 1800, 2200, 2400, 2700, 3000, 3300];

    private static readonly (int Register, int Value)[] Resets =
    [
        (IqPolarity, 0x0D), (Sync, 0x14), (Sync + 1, 0x24), (HeaderCrc, 0), (TxModulation, 0x01), (0x8AC, 0x94), (TxClamp, 0xC8),
        (Ocp, 0x18), (0x902, 0), (0x911, 0x05), (0x912, 0x05), (0x944, 0),
    ];

    // the commands that write: how many values each takes
    private static readonly Dictionary<int, int> Writes = new()
    {
        [0x02] = 2, [0x07] = 2, [0x08] = 8, [0x80] = 1, [0x82] = 3, [0x83] = 3, [0x84] = 1, [0x86] = 4, [0x89] = 1, [0x8A] = 1,
        [0x8B] = 4, [0x8C] = 6, [0x8E] = 2, [0x8F] = 2, [0x93] = 1, [0x95] = 4, [0x96] = 1, [0x97] = 4, [0x98] = 2, [0x9D] = 1,
    };

    private static readonly int[] Reads = [0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x17, 0x1D, 0x1E, 0xC0];

    private readonly Sx1262Other _other;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly (GpioPort Port, int Bit) _busyPin;
    private readonly (GpioPort Port, int Bit)? _dio1;
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);
    private readonly List<int> _bytes = [];
    private readonly DeviceAlarm _edge;
    private readonly DeviceAlarm _end;
    private readonly DeviceAlarm _done;
    private readonly DeviceAlarm _arrives;
    private readonly byte[] _buffer = new byte[256];
    private string _shown = "";
    private List<(byte[] Bytes, double Snr, string? Crc)> _air = []; // what the other radio will send
    private double _busyFrom; // BUSY is high from, and until
    private double _busyUntil;
    private double _deafUntil;
    private bool _lost;
    private byte[] _packet = [];
    private double _took;
    private bool _late;

    // the settings start() puts back
    private string _mode = "rc";
    private int _status;
    private int _irq;
    private int _irqMask;
    private int _dio1Mask;
    private int _errors;
    private bool _voltageSet; // SetDIO3AsTcxoCtrl has given a voltage (null in it: one not in the table, JavaScript's undefined)
    private int? _voltage;
    private double _delay;
    private int _type;
    private double _steps;
    private (int Spreading, double? Khz, int Coding, int Slow)? _modulation;
    private (int Preamble, int Implicit, int Length, int Crc, int Inverted)? _form;
    private int[]? _pa;
    private int _power;
    private int[] _bases = [0, 0];
    private int _next;
    private (int Start, int Length, int Rssi, int Snr, int Signal) _last;
    private int[] _image = [0xE1, 0xE9];
    private bool _dio2;
    private bool _sleeping;
    private Dictionary<int, int> _registers = [];

    public Sx1262(Sx1262Other other, (GpioPort Port, int Bit) busy, (GpioPort Port, int Bit)? reset, (GpioPort Port, int Bit)? dio1,
        SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        _other = other;
        _chip = chip;
        _report = text => report($"SX1262 {text}");
        _busyPin = busy;
        _dio1 = dio1;
        _edge = chip.CreateAlarm(ShowBusy);
        _end = chip.CreateAlarm(ShowBusy);
        _done = chip.CreateAlarm(Gone);
        _arrives = chip.CreateAlarm(Arrived);
        Start();
        if (reset is { } pin)
        {
            DeviceCatalog.WatchLatch(chip, pin, Start);
        }
    }

    public string Name => "SX1262";

    /// <summary>
    /// The text after '=' of the option: the other radio's frequency, spreading factor and kHz (Sx1276's) and the module's
    /// TCXO (",tcxo1800"; 0: a crystal); null when it is none (sx1262.mjs's parseSx1262).
    /// </summary>
    public static Sx1262Other? ParseOther(string? text)
    {
        var match = OtherPattern().Match(text ?? "");
        var other = match.Success ? Sx1276.ParseOther(match.Groups[1].Value) : null;
        var tcxo = match.Success && match.Groups[2].Success ? double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        return other is null || (tcxo != 0 && !Millivolts.Any(millivolts => millivolts == tcxo))
            ? null : new Sx1262Other(other.Frequency, other.Spreading, other.Khz, (int)tcxo);
    }

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode != 0)
        {
            Once($"SPI mode {mode}: the chip takes mode 0");
        }

        if (hertz > 16e6)
        {
            Once($"clock {hertz} Hz, above its 16 MHz");
        }

        if (_bytes.Count == 0)
        {
            // the chip select has gone low
            if (_sleeping && _chip.Nanoseconds >= _deafUntil)
            {
                _report("woken");
                Start();
                _lost = true;
            }
            else
            {
                _lost = _sleeping || _chip.Nanoseconds < _busyUntil;
                if (_lost)
                {
                    _report($"command {JsText.Hex(value)} {(_sleeping ? "while it goes to sleep" : "before BUSY is low")}: lost");
                }
            }
        }

        _bytes.Add(value);
        return _lost ? (byte)0 : (byte)Answer(_bytes.Count - 1);
    }

    // NSS goes high: the command is carried out.
    public void Deselect()
    {
        if (_bytes.Count == 0)
        {
            return;
        }

        var opcode = _bytes[0];
        var v = _bytes.Skip(1).ToArray();
        _bytes.Clear();
        if (_lost || Reads.Contains(opcode))
        {
            return;
        }

        if (opcode is 0x0D or 0x0E)
        {
            if (v.Length < (opcode == 0x0D ? 3 : 2))
            {
                Fails(4, $"command {JsText.Hex(opcode)} with nothing to write");
            }
            else if (opcode == 0x0D)
            {
                for (var i = 2; i < v.Length; i++)
                {
                    SetRegister(((v[0] << 8) | v[1]) + i - 2, v[i]);
                }
            }
            else
            {
                for (var i = 1; i < v.Length; i++)
                {
                    _buffer[(v[0] + i - 1) & 0xFF] = (byte)v[i];
                }
            }

            Work(SettingNs);
            return;
        }

        if (!Writes.TryGetValue(opcode, out var count))
        {
            Fails(4, $"opcode {JsText.Hex(opcode)}, which this model does not know");
        }
        else if (v.Length != count)
        {
            Fails(4, $"command {JsText.Hex(opcode)} with {v.Length} values, not {count}");
        }
        else
        {
            Work(Run(opcode, v) ?? SettingNs);
            return;
        }

        Work(SettingNs);
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report(text);
        }
    }

    // From the power, the reset or a cold sleep: every setting as the data sheet's defaults, and a calibration of its own.
    private void Start()
    {
        _done.Cancel();
        (_mode, _status, _irq, _irqMask, _dio1Mask, _errors) = ("rc", 0, 0, 0, 0, 0);
        (_voltageSet, _voltage, _delay, _type, _steps) = (false, null, 0, 0, 0);
        (_modulation, _form, _pa, _power, _bases, _next) = (null, null, null, 14, [0, 0], 0);
        _last = (0, 0, 0, 0, 0);
        (_image, _dio2, _sleeping) = ([0xE1, 0xE9], false, false);
        _registers = Resets.ToDictionary(reset => reset.Register, reset => reset.Value);
        Calibrate(0x7F);
        ShowDio1();
        Work(StartNs, 0);
    }

    private bool Clocked => _other.Tcxo == 0 || (_voltageSet && _voltage is { } voltage && voltage >= _other.Tcxo);

    private void Calibrate(int what)
    {
        if (!Clocked)
        {
            _errors |= XoscStartErr | (what & CalibrationErrs);
        }
    }

    private bool Busy => _sleeping || (_chip.Nanoseconds >= _busyFrom && _chip.Nanoseconds < _busyUntil);

    private void ShowBusy() => SpiParts.Drive(_busyPin, Busy);

    private void ShowDio1()
    {
        if (_dio1 is { } pin)
        {
            SpiParts.Drive(pin, (_irq & _dio1Mask) != 0);
        }
    }

    private void Work(double nanoseconds, double rise = RiseNs)
    {
        var now = _chip.Nanoseconds;
        _busyFrom = now + rise;
        _busyUntil = now + rise + nanoseconds;
        ShowBusy();
        _edge.Schedule(rise + 1);
        _end.Schedule(rise + nanoseconds + 1);
    }

    // What comes back with byte number at of a command (tables 13-24 to 13-86).
    private int Answer(int at)
    {
        var b = _bytes;
        var status = (ModeCode(_mode) << 4) | (_status << 1);
        int From(int[] values, int first) => at < first ? status : at - first < values.Length ? values[at - first] : 0;
        if (at == 0)
        {
            return 0;
        }

        return b[0] switch
        {
            0x11 => From([_type], 2),
            0x12 => From([_irq >> 8, _irq & 0xFF], 2),
            0x13 => From([_last.Length, _last.Start], 2),
            0x14 => From([_last.Rssi, _last.Snr & 0xFF, _last.Signal], 2),
            0x17 => From([_errors >> 8, _errors & 0xFF], 2),
            0x1D => at < 4 ? status : _registers.TryGetValue(((b[1] << 8) | b[2]) + at - 4, out var value) ? value
                : Unknown(((b[1] << 8) | b[2]) + at - 4),
            0x1E => at < 3 ? status : _buffer[(b[1] + at - 3) & 0xFF],
            _ => status,
        };
    }

    private static int ModeCode(string mode) => mode switch { "rc" => 2, "xosc" => 3, "fs" => 4, "rx" => 5, _ => 6 };

    private int Unknown(int register)
    {
        Once($"register {register.ToString("x4", CultureInfo.InvariantCulture)} is not one this model has");
        return 0;
    }

    private void Fails(int status, string text)
    {
        _status = status;
        _report(text);
    }

    private void SetRegister(int register, int value)
    {
        if (!_registers.ContainsKey(register))
        {
            Unknown(register);
        }

        _registers[register] = value;
    }

    // The time a TCXO takes for the 32 MHz clock to start, from a mode without it.
    private double ClockTime => _mode == "rc" && _voltageSet ? _delay : 0;

    private double Enter(string mode, double nanoseconds)
    {
        if (!Clocked)
        {
            _errors |= XoscStartErr;
            Fails(5, $"no 32 MHz clock: the module's TCXO wants {_other.Tcxo} mV of DIO3, which gives " +
                $"{(_voltage is { } voltage ? voltage.ToString(CultureInfo.InvariantCulture) : "none")}");
            _mode = "rc";
            return _delay + SettingNs;
        }

        var time = nanoseconds + ClockTime;
        _mode = mode;
        return time;
    }

    // Carries a command out; the time it keeps BUSY high, or null for a setting's.
    private double? Run(int opcode, int[] v)
    {
        if (opcode is 0x86 or 0x8B or 0x8C or 0x8E or 0x8F or 0x95 && _type != 1)
        {
            Once($"command {JsText.Hex(opcode)} before SetPacketType says LoRa (14.4)");
        }

        if (opcode is 0x84 or 0x89 or 0x8A or 0x96 or 0x97 or 0x98 && _mode != "rc" && !(opcode == 0x84 && _mode == "xosc"))
        {
            var doing = _mode switch { "tx" => "sends", "rx" => "receives", _ => "has its 32 MHz clock on" };
            _report($"command {JsText.Hex(opcode)} while it {doing}: only standing by");
        }

        switch (opcode)
        {
            case 0x02:
                _irq &= ~((v[0] << 8) | v[1]);
                ShowDio1();
                return null;
            case 0x07:
                _errors = 0;
                return null;
            case 0x08:
                (_irqMask, _dio1Mask) = ((v[0] << 8) | v[1], (v[2] << 8) | v[3]);
                ShowDio1();
                return null;
            case 0x80:
                Stop();
                return v[0] == 1 ? Enter("xosc", ToXoscNs) : null;
            case 0x82:
                return Listen((v[0] << 16) | (v[1] << 8) | v[2]);
            case 0x83:
                return Send((v[0] << 16) | (v[1] << 8) | v[2]);
            case 0x84:
                _report($"sleeps {((v[0] & 4) != 0 ? "with" : "without")} its settings");
                if ((v[0] & 4) != 0)
                {
                    Once("a warm start is not modelled: its settings are lost");
                }

                _sleeping = true;
                _deafUntil = _chip.Nanoseconds + DeafNs;
                return null;
            case 0x86:
                _steps = (v[0] * 16777216.0) + ((v[1] << 16) | (v[2] << 8) | v[3]);
                return null;
            case 0x89:
                Calibrate(v[0]);
                return CalibrateNs + ClockTime;
            case 0x8A:
                _type = v[0];
                return null;
            case 0x8B:
                _modulation = (v[0], KhzOf.TryGetValue(v[1], out var khz) ? khz : null, v[2], v[3]);
                return null;
            case 0x8C:
                if (_modulation is null)
                {
                    Once("the packet's form before the modulation (14.4)");
                }

                _form = ((v[0] << 8) | v[1], v[2], v[3], v[4], v[5]);
                return null;
            case 0x8E:
                _power = (sbyte)v[0];
                return null;
            case 0x8F:
                _bases = v;
                _next = v[1];
                return null;
            case 0x95:
                _pa = v;
                _registers[Ocp] = v[2] == 0 ? 0x38 : 0x18; // table 5-2
                if (v[2] != 0 || v[0] > 4 || v[1] > 7 || v[3] != 1)
                {
                    _report($"the amplifier set to {Hex(v)}, beyond the limits of an SX1262 (13.1.14)");
                }

                return null;
            case 0x97:
                (_voltageSet, _voltage, _delay) = (true, v[0] < Millivolts.Length ? Millivolts[v[0]] : null,
                    ((v[1] << 16) | (v[2] << 8) | v[3]) * 15625.0);
                if (_other.Tcxo == 0)
                {
                    _report("DIO3 supplies a TCXO, and this module has a crystal");
                }
                else if (_voltage > _other.Tcxo)
                {
                    _report($"DIO3 gives {_voltage} mV to a TCXO for {_other.Tcxo}");
                }

                return null;
            case 0x98:
                _image = v;
                return Clocked ? ImageNs + ClockTime : null;
            case 0x9D:
                _dio2 = v[0] == 1;
                return null;
            default:
                return null; // the regulator (96), the mode after a packet (93): nothing to show
        }
    }

    private void Stop()
    {
        _done.Cancel();
        _mode = "rc";
    }

    private void Raise(int irq)
    {
        _irq |= irq & _irqMask;
        ShowDio1();
    }

    private double Frequency => _steps * 32e6 / 33554432.0;

    private double Symbol => Math.Pow(2, _modulation!.Value.Spreading) / (_modulation.Value.Khz ?? double.NaN); // ms

    private int? SyncWord
    {
        get
        {
            var (high, low) = (_registers[Sync], _registers[Sync + 1]);
            return (high & 15) == 4 && (low & 15) == 4 ? (high & 0xF0) | (low >> 4) : null;
        }
    }

    // What the radio would send or hear with, when it changed; and what is wrong with it. False when it cannot.
    private bool Show()
    {
        if (_type != 1 || _modulation is not { } m || _form is not { } form || _steps == 0 || m.Khz is not { } khz || m.Spreading < 5 ||
            m.Spreading > 12)
        {
            Fails(5, "not set up for LoRa");
            return false;
        }

        var word = SyncWord is { } sync ? JsText.Number(sync) : $"{JsText.Hex(_registers[Sync])} {JsText.Hex(_registers[Sync + 1])}";
        var text = $"{JsText.Fixed(Frequency / 1e6, 3)} MHz, SF{m.Spreading}, " +
            $"{JsText.Number(double.Parse(JsText.Fixed(khz, 1), CultureInfo.InvariantCulture))} kHz, 4/{m.Coding + 4}, " +
            $"sync {word}, {JsText.Number(_power)} dBm, CRC {(form.Crc != 0 ? "on" : "off")}{(_dio2 ? ", DIO2 the antenna switch" : "")}";
        if (text != _shown)
        {
            _shown = text;
            _report(text);
            if (m.Slow != (Symbol > 16 ? 1 : 0))
            {
                _report($"a symbol of {JsText.Fixed(Symbol, 1)} ms with the low data rate setting {(m.Slow != 0 ? "on" : "off")}");
            }

            if (Frequency < _image[0] * 4e6 || Frequency > _image[1] * 4e6)
            {
                _report($"its image calibration is for {_image[0] * 4} to {_image[1] * 4} MHz");
            }

            if ((_registers[IqPolarity] & 4) != (form.Inverted != 0 ? 0 : 4))
            {
                _report("register 0736 without the remedy of 15.4");
            }
        }

        return true;
    }

    // 6.1.4: the time of a packet, in ms
    private double Time(int length)
    {
        var (spreading, _, coding, slow) = _modulation!.Value;
        var (preamble, implicitHeader, _, crc, _) = _form!.Value;
        var bits = (8 * length) + (crc != 0 ? 16 : 0) - (4 * spreading) + (spreading > 6 ? 8 : 0) + (implicitHeader != 0 ? 0 : 20);
        var blocks = Math.Ceiling(Math.Max(bits, 0) / (4.0 * (spreading - (slow != 0 ? 2 : 0))));
        return (preamble + (spreading > 6 ? 4.25 : 6.25) + 8 + (blocks * (coding + 4))) * Symbol;
    }

    private double? Listen(int timeout)
    {
        Stop();
        if (!Show())
        {
            return null;
        }

        if (timeout != 0xFFFFFF)
        {
            Once($"receiving with the time-out {timeout.ToString("x6", CultureInfo.InvariantCulture)} is not modelled: it goes on");
        }

        return Enter("rx", ToRxNs);
    }

    private double? Send(int timeout)
    {
        Stop();
        if (!Show())
        {
            return null;
        }

        if (_pa is null)
        {
            _report("sends without SetPaConfig, as an SX1261");
        }

        if ((_registers[TxClamp] & 0x1E) != 0x1E)
        {
            Once("register 08d8 without the remedy of 15.2");
        }

        if ((_registers[TxModulation] & 4) != (_modulation!.Value.Khz == 500 ? 0 : 4))
        {
            Once("register 0889 without the remedy of 15.1");
        }

        var before = Enter("tx", ToTxNs);
        if (_mode != "tx")
        {
            return before;
        }

        _packet = [.. Enumerable.Range(0, _form!.Value.Length).Select(i => _buffer[(_bases[0] + i) & 0xFF])];
        _took = Time(_packet.Length);
        var most = timeout * 15.625e-3; // ms
        _late = timeout != 0 && most < _took;
        _done.Schedule(before + ((_late ? most : _took) * 1e6));
        return before;
    }

    private void Gone()
    {
        _mode = "rc";
        if (_late)
        {
            Raise(TimeoutIrq);
            _report($"did not send: its time-out came before the {JsText.Fixed(_took, 3)} ms of {_packet.Length} bytes");
            return;
        }

        Raise(TxDone);
        _status = 6;
        _report($"sent {_packet.Length} bytes in {JsText.Fixed(_took, 3)} ms: {Hex(_packet)}");
        var m = _modulation!.Value;
        var heard = Math.Abs(Frequency - _other.Frequency) < (m.Khz ?? double.NaN) * 250 && m.Spreading == _other.Spreading &&
            m.Khz is { } khz && JsText.Round(khz) == _other.Khz && SyncWord == 0x12;
        if (!heard)
        {
            _report("nobody hears it");
            return;
        }

        var text = Encoding.Latin1.GetString(_packet);
        if (text == "quiet")
        {
            return;
        }

        var answer = (_packet, text == "far" ? -6 : 9.5, text == "bad" ? "wrong" : text == "bare" ? null : "right");
        _air = text == "two" ? [answer, answer with { Item1 = [.. _packet, 0x21] }] : [answer];
        _arrives.Schedule((20 + Time(answer.Item1.Length)) * 1e6);
    }

    private void Arrived()
    {
        var (bytes, snr, crc) = _air[0];
        _air.RemoveAt(0);
        if (_air.Count > 0)
        {
            _arrives.Schedule((5 + Time(_air[0].Bytes.Length)) * 1e6);
        }

        if (_mode != "rx" || _sleeping)
        {
            _report($"does not listen: missed {Hex(bytes)}");
            return;
        }

        var length = _form!.Value.Length;
        if (bytes.Length > length)
        {
            _report($"takes at most {length} bytes: missed {Hex(bytes)}");
            return;
        }

        if ((_irq & RxDone) != 0)
        {
            _report("the packet before was not read");
        }

        var start = _next;
        for (var i = 0; i < bytes.Length; i++)
        {
            _buffer[(start + i) & 0xFF] = bytes[i];
        }

        _next = (start + bytes.Length) & 0xFF;
        // -57 dBm in the channel; under the noise the signal itself is weaker by its SNR
        _last = (start, bytes.Length, 114, (int)(snr * 4), snr < 0 ? (int)(114 - (2 * snr)) : 114);
        _registers[HeaderCrc] = crc is null ? 0 : 0x10;
        Raise(RxDone | (crc == "wrong" ? CrcErr : 0));
        _report($"received {bytes.Length} bytes at {start}{(crc == "wrong" ? " with a wrong CRC" : crc is null ? " without a CRC" : "")}: {Hex(bytes)}");
    }

    private static string Hex(IReadOnlyList<int> bytes) =>
        string.Join(' ', bytes.Take(16).Select(value => JsText.Hex(value))) + (bytes.Count > 16 ? $" and {bytes.Count - 16} more" : "");

    private static string Hex(byte[] bytes) => Hex([.. bytes.Select(value => (int)value)]);

    [GeneratedRegex(@"^(.*?)(?:,tcxo([0-9]+))?\z")]
    private static partial Regex OtherPattern();
}
