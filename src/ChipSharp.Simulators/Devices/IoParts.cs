using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// NXP's PCF8563 real-time clock (Rev. 11.1), at 0x51, as tools/rp2040-sim/devices/io-parts.mjs models it:
/// Control_status_1 (0x00, STOP bit 5) and _2 (0x01: AF bit 3, TF bit 2, AIE bit 1; AF and TF only cleared by a 0), the
/// time from 0x02 in BCD (VL_seconds with VL in bit 7, minutes, hours, days, weekdays 0 to 6, Century_months with C in
/// bit 7, years), the alarm (0x09 to 0x0C, AE in bit 7: not compared) and CLKOUT_control (0x0D). It keeps time with the
/// simulation's clock as the DS1307 model does (<see cref="Ds1307"/>): a start copies the time in, a write of the time sets
/// the clock when the transfer stops. pcf8563 (the PC's time), pcf8563@2026-12-22T18:00:00, or pcf8563@halted (a new chip:
/// VL set, from 1 January 2000). AF is set when the hour and minute the alarm compares come round. It prints
/// "PCF8563 0x51 set to 2026-12-22 18:00:00 (Tuesday, weekday 2), running", "PCF8563 0x51 CLKOUT off",
/// "PCF8563 0x51 alarm at 06:30".
/// </summary>
public sealed class Pcf8563 : RegisterDevice
{
    private static readonly string[] Days = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private DateTime _base;
    private double _baseNanoseconds;
    private bool _century;
    private bool _lowVoltage;
    private bool _wroteTime;
    private int? _alarmMinute; // the minute (of the day) the alarm last fired in

    public Pcf8563(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("PCF8563")
    {
        ArgumentNullException.ThrowIfNull(chip);
        _address = address;
        _chip = chip;
        _log = log;
        var (time, halted) = Ds1307.ParseStart(at) ?? throw new ArgumentException($"'{at}' is no PCF8563 start.", nameof(at));
        _base = new DateTime(time.Ticks - (time.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        _baseNanoseconds = chip.Nanoseconds;
        _lowVoltage = halted;
        Registers[0x0D] = 0x80; // CLKOUT 32768 Hz at power-on
        Registers.AsSpan(0x09, 4).Fill(0x80); // the alarm off
        CopyTime();
    }

    public override bool Start(bool read)
    {
        if ((Registers[0x00] & 0x20) == 0 && !_wroteTime)
        {
            CopyTime();
        }

        return base.Start(read);
    }

    public override bool Write(byte value)
    {
        if (Chosen && Pointer == 0x01)
        {
            // AF and TF are only cleared by a 0: a 1 leaves them as they are
            var old = Registers[0x01];
            Registers[0x01] = (byte)((value & 0x13) | (old & value & 0x0C));
            Pointer = 0x02;
            return true;
        }

        return base.Write(value);
    }

    public override void Stop()
    {
        if (!_wroteTime)
        {
            return;
        }

        _wroteTime = false;
        var r = Registers;
        // as io-parts.mjs's Date.UTC takes them: a field past its range rolls over into the next
        var time = new DateTime(2000 + FromBcd(r[0x08]), 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(FromBcd(r[0x07] & 0x1F) - 1)
            .AddDays(FromBcd(r[0x05] & 0x3F) - 1).AddHours(FromBcd(r[0x04] & 0x3F)).AddMinutes(FromBcd(r[0x03] & 0x7F))
            .AddSeconds(FromBcd(r[0x02] & 0x7F));
        _base = time;
        _baseNanoseconds = _chip.Nanoseconds;
        _century = (r[0x07] & 0x80) != 0;
        _lowVoltage = (r[0x02] & 0x80) != 0;
        var weekday = r[0x06] & 7;
        _log(string.Create(CultureInfo.InvariantCulture,
            $"PCF8563 0x{_address:x} set to {time:yyyy-MM-dd HH:mm:ss}{(_century ? " (C set)" : "")} " +
            $"({(weekday < 7 ? Days[weekday] : "?")}, weekday {weekday}), {((r[0x00] & 0x20) != 0 ? "stopped" : "running")}" +
            $"{(_lowVoltage ? ", VL set" : "")}"));
    }

    protected override void Written(int register, byte value)
    {
        if (register is >= 0x02 and <= 0x08)
        {
            _wroteTime = true;
        }
        else if (register == 0x0D)
        {
            string[] rates = ["32768 Hz", "1024 Hz", "32 Hz", "1 Hz"];
            _log($"PCF8563 0x{_address:x} CLKOUT {((value & 0x80) != 0 ? rates[value & 3] : "off")}");
        }
        else if (register == 0x0A && (value & 0x80) == 0)
        {
            _log($"PCF8563 0x{_address:x} alarm at {FromBcd(value & 0x3F).ToString("00", CultureInfo.InvariantCulture)}:" +
                FromBcd(Registers[0x09] & 0x7F).ToString("00", CultureInfo.InvariantCulture));
        }
    }

    private static byte ToBcd(int value) => (byte)(((value / 10 % 10) << 4) | (value % 10));

    private static int FromBcd(int value) => ((value >> 4) * 10) + (value & 0x0F);

    private DateTime Now() => _base.AddSeconds(Math.Floor((_chip.Nanoseconds - _baseNanoseconds) / 1e9));

    private void CopyTime()
    {
        var time = Now();
        var r = Registers;
        r[0x02] = (byte)(ToBcd(time.Second) | (_lowVoltage ? 0x80 : 0));
        r[0x03] = ToBcd(time.Minute);
        r[0x04] = ToBcd(time.Hour);
        r[0x05] = ToBcd(time.Day);
        r[0x06] = (byte)time.DayOfWeek;
        r[0x07] = (byte)(ToBcd(time.Month) | (_century ? 0x80 : 0));
        r[0x08] = ToBcd(time.Year % 100);

        // the alarm: the fields with AE clear must match
        var minute = (time.Hour * 60) + time.Minute;
        var compares = new[] { (0x09, r[0x03]), (0x0A, r[0x04]), (0x0B, r[0x05]), (0x0C, r[0x06]) }
            .Where(entry => (r[entry.Item1] & 0x80) == 0).ToList();
        if (compares.Count > 0 && compares.All(entry => (r[entry.Item1] & 0x7F) == entry.Item2) && _alarmMinute != minute)
        {
            r[0x01] |= 0x08;
            _alarmMinute = minute;
        }
    }
}

/// <summary>
/// Microchip's MCP4725 12-bit DAC (DS22039D), at 0x60 to 0x67, as tools/rp2040-sim/devices/io-parts.mjs models it: the
/// fast-mode write (two bytes, PD in bits 5:4), the write of the DAC register (0x40 + PD x 2, then two data bytes) and of
/// the DAC and the EEPROM (0x60 + PD x 2: RDY/BSY reads 0 for 50 ms, the longest its datasheet gives, and a write in that
/// time is not taken), and the read (five bytes: status, the DAC register, the EEPROM). The EEPROM holds 2048 from the
/// factory, half the supply (table 5-3), and the output starts there. It prints "MCP4725 0x60 output 2048 of 4096",
/// "MCP4725 0x60 stored 0", "MCP4725 0x60 off, 500 kOhm to GND".
/// </summary>
public sealed class Mcp4725(int address, SimulatedChip chip, Action<string> log) : II2cDevice
{
    private readonly List<byte> _bytes = [];
    private int _dac = 2048;
    private int _powerDown;
    private int _eeprom = 2048;
    private int _eepromPowerDown;
    private double _busyUntil;
    private int _index;

    public string Name => "MCP4725";

    public bool Start(bool read)
    {
        _bytes.Clear();
        _index = 0;
        return true;
    }

    public bool Write(byte value)
    {
        if (chip.Nanoseconds < _busyUntil)
        {
            return true; // the EEPROM is being written: acknowledged, and not taken
        }

        _bytes.Add(value);
        var first = _bytes[0];
        var fast = (first & 0xC0) == 0;
        // fast mode: pairs of bytes, each a write; the others: three bytes
        if (fast && _bytes.Count == 2)
        {
            Output(((first & 0x0F) << 8) | _bytes[1], (first >> 4) & 3);
            _bytes.Clear();
        }
        else if (!fast && _bytes.Count == 3)
        {
            var step = (_bytes[1] << 4) | (_bytes[2] >> 4);
            var pd = (first >> 1) & 3;
            Output(step, pd);
            if ((first & 0xE0) == 0x60)
            {
                _eeprom = step;
                _eepromPowerDown = pd;
                _busyUntil = chip.Nanoseconds + 50e6;
                log($"MCP4725 0x{address:x} stored {step}");
            }

            _bytes.Clear();
        }

        return true;
    }

    public byte Read()
    {
        var ready = chip.Nanoseconds >= _busyUntil;
        int[] state = [(ready ? 0x80 : 0) | (_powerDown << 1), _dac >> 4, (_dac & 0x0F) << 4, (_eepromPowerDown << 5) | (_eeprom >> 8),
            _eeprom & 0xFF];
        var value = _index < 5 ? (byte)state[_index] : (byte)0xFF;
        _index++;
        return value;
    }

    public void Stop()
    {
    }

    private void Output(int step, int pd)
    {
        _dac = step;
        _powerDown = pd;
        var name = $"MCP4725 0x{address:x}";
        log(pd == 0 ? $"{name} output {step} of 4096" : $"{name} off, {new[] { "", "1", "100", "500" }[pd]} kOhm to GND");
    }
}

/// <summary>
/// NXP's MPR121 touch controller (Rev. 4), at 0x5A to 0x5D, as tools/rp2040-sim/devices/io-parts.mjs models it: 8-bit
/// registers; the touch status (0x00, 0x01), the filtered data (0x04 on) and the baselines (0x1E on) of the electrodes
/// ECR (0x5E) runs, from the first reading on (the samples of 0x5D's SFI x its ESI). With the auto-configuration on
/// (0x7B's ACE) an untouched electrode reads its target (0x7F x 4), without it 800; a touched one 30 less, and it counts
/// as touched when that is more than its touch threshold (0x41 on). A soft reset (0x63 to 0x80) puts CONFIG1 (0x5C) at
/// 0x10 and CONFIG2 (0x5D) at 0x24; registers 0x2B to 0x5D and 0x5F to 0x7F written while electrodes run are not taken
/// (printed). mpr121@&lt;touched electrodes, as a number: 5 for 0 and 2&gt; (none unless given), or mpr121@overcurrent: OVCF
/// (0x01 bit 7) set and stop mode once it has run, as with REXT's current too high. It prints "MPR121 0x5a running 12
/// electrodes", "MPR121 0x5a write 41 refused: electrodes running".
/// </summary>
public sealed partial class Mpr121 : RegisterDevice
{
    private static readonly int[] Samples = [4, 6, 10, 18]; // SFI

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly bool _overCurrent;
    private readonly int _touched;
    private double _since; // when it began to run
    private bool _stopped; // by an over-current

    public Mpr121(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("MPR121")
    {
        _address = address;
        _chip = chip;
        _log = log;
        var touched = at is null ? (int?)0 : ParseTouched(at) ?? throw new ArgumentException($"'{at}' is no touch.", nameof(at));
        _overCurrent = touched == -1;
        _touched = _overCurrent ? 0 : touched!.Value;
        Reset();
    }

    /// <summary>
    /// What follows '@' in --i2c 0:0x5a=mpr121@&lt;this&gt;: the touched electrodes as a number (0 to 4095), or overcurrent
    /// (-1 here); null for anything else.
    /// </summary>
    public static int? ParseTouched(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text == "overcurrent")
        {
            return -1;
        }

        return DigitsPattern().IsMatch(text) && text.TrimStart('0').Length <= 4 && int.Parse(text, CultureInfo.InvariantCulture) is var touched &&
            touched <= 4095 ? touched : null;
    }

    public override bool Write(byte value)
    {
        if (Chosen)
        {
            var register = Pointer;
            var locked = Running() > 0 && (register is (>= 0x2B and <= 0x5D) or (>= 0x5F and <= 0x7F));
            if (locked)
            {
                _log($"MPR121 0x{_address:x} write {JsText.Hex(register)} refused: electrodes running");
                Pointer = (Pointer + 1) & 0xFF;
                return true;
            }
        }

        return base.Write(value);
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0x80 && value == 0x63)
        {
            Reset();
        }
        else if (register == 0x5E)
        {
            var count = Running();
            _since = _chip.Nanoseconds;
            _log($"MPR121 0x{_address:x} {(count > 0 ? $"running {count} electrodes" : "stopped")}");
        }
    }

    protected override byte Value(int register)
    {
        var interval = Samples[(Registers[0x5D] >> 3) & 3] * Math.Pow(2, Registers[0x5D] & 7) * 1e6;
        var ready = Running() > 0 && _chip.Nanoseconds - _since >= interval;
        if (_overCurrent && ready)
        {
            Registers[0x5E] &= 0xC0; // stop mode
            _stopped = true;
        }

        var count = ready && !_overCurrent ? Running() : 0;
        var target = (Registers[0x7B] & 1) != 0 ? Registers[0x7F] * 4 : 800;
        var mask = 0;
        for (var electrode = 0; electrode < count; electrode++)
        {
            if (((_touched >> electrode) & 1) != 0 && Registers[0x41 + (2 * electrode)] < 30)
            {
                mask |= 1 << electrode;
            }
        }

        if (register == 0x00)
        {
            return (byte)(mask & 0xFF);
        }

        if (register == 0x01)
        {
            return (byte)((mask >> 8) | (_stopped ? 0x80 : 0));
        }

        if (register is >= 0x04 and <= 0x1B)
        {
            var electrode = (register - 0x04) >> 1;
            var data = electrode < count ? target - (((_touched >> electrode) & 1) * 30) : 0;
            return (byte)((register & 1) != 0 ? data >> 8 : data & 0xFF);
        }

        if (register is >= 0x1E and <= 0x2A)
        {
            return (byte)(register - 0x1E < count ? target >> 2 : 0);
        }

        return Registers[register];
    }

    private void Reset()
    {
        Array.Clear(Registers);
        _stopped = false;
        Registers[0x5C] = 0x10;
        Registers[0x5D] = 0x24;
    }

    private int Running() => Math.Min(Registers[0x5E] & 0x0F, 12);

    [GeneratedRegex(@"^\d+\z")]
    private static partial Regex DigitsPattern();
}

/// <summary>
/// NXP's or TI's PCF8575 16-bit I/O expander, at 0x20 to 0x27, as tools/rp2040-sim/devices/io-parts.mjs models it: a
/// write is P07..P00 then P17..P10, and so on in pairs; a read gives the pins' levels in the same order: what was written,
/// and 0 where pcf8575@&lt;pins held low, as a number: 32768 for P17&gt; pulls a pin written 1 low. It prints nothing of its
/// own.
/// </summary>
public sealed partial class Pcf8575 : II2cDevice
{
    private readonly int _low;
    private int _outputs = 0xFFFF;
    private int _index;
    private int _pending;

    public Pcf8575(string? at) => _low = at is null ? 0 : ParsePins(at) ?? throw new ArgumentException($"'{at}' is no pins.", nameof(at));

    public string Name => "PCF8575";

    /// <summary>What follows '@' in --i2c 0:0x20=pcf8575@&lt;this&gt;: the pins held low as a number, 0 to 65535; null for anything else.</summary>
    public static int? ParsePins(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return DigitsPattern().IsMatch(text) && text.TrimStart('0').Length <= 5 && int.Parse(text, CultureInfo.InvariantCulture) is var pins &&
            pins <= 65535 ? pins : null;
    }

    public bool Start(bool read)
    {
        _index = 0;
        return true;
    }

    public bool Write(byte value)
    {
        if (_index % 2 == 0)
        {
            _pending = value;
        }
        else
        {
            _outputs = _pending | (value << 8);
        }

        _index++;
        return true;
    }

    public byte Read()
    {
        var levels = _outputs & ~_low;
        var value = (byte)(_index % 2 == 0 ? levels & 0xFF : levels >> 8);
        _index++;
        return value;
    }

    public void Stop()
    {
    }

    [GeneratedRegex(@"^\d+\z")]
    private static partial Regex DigitsPattern();
}
