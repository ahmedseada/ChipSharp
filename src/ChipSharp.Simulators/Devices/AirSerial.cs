using System.Globalization;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Plantower's PMS5003 dust sensor on a UART (--serial 1=pms5003), as its manual (V2.3, 2016-06-01) describes it, as
/// tools/rp2040-sim/devices/air-serial.mjs models it: 9600 baud; by itself a frame of 32 bytes (42 4D, the length 28, 13
/// words, the sum) every 800 ms, from 1 s after it wakes on; 0xE4 sleeps (0) and wakes (1), 0xE1 1 sends by itself. The
/// fan needs 30 s: until then the numbers are a tenth of what they are after (a choice made there). After: standard 12,
/// 25, 31, in the air 11, 23, 30 ug/m3 for PM1, PM2.5, PM10, and 1980, 612, 98, 11, 3, 1 grains.
/// <code>
/// pms5003@settled   running for long: its numbers are right from the start
/// pms5003@asleep    asleep, as a program before left it
/// pms5003@noise     settled; a bit of every second frame changes on its way, and stray bytes, a false start among
///                   them, come between the frames
/// pms5003@silent    it sends nothing
/// </code>
/// It prints "PMS5003 sleeps", "PMS5003 wakes", "PMS5003 a command with a wrong sum: ...".
/// </summary>
public sealed class Pms5003 : ISerialDevice
{
    /// <summary>The options (air-serial.mjs's PMS5003_OPTIONS).</summary>
    public static readonly string[] Options = ["settled", "asleep", "noise", "silent"];

    private const double MS = 1e6;

    private readonly SerialWire _wire;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly DeviceAlarm _alarm;
    private string? _option;
    private List<int> _bytes = [];
    private int _frames;
    private double? _awakeSince;

    public Pms5003(SerialWire wire, SimulatedChip chip, Action<string> report, string? option)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        _wire = wire;
        _chip = chip;
        _report = text => report($"PMS5003 {text}");
        _option = option;
        _awakeSince = option is "settled" or "noise" ? -60e9 : 0;
        _alarm = chip.CreateAlarm(Frame);
        if (option != "asleep" && option != "silent")
        {
            _alarm.Schedule(option is null ? 1000 * MS : 300 * MS);
        }
    }

    public void Receive(byte value)
    {
        _bytes.Add(value);
        if ((_bytes.Count == 1 && value != 0x42) || (_bytes.Count == 2 && value != 0x4d))
        {
            _bytes = [];
        }
        else if (_bytes.Count == 7)
        {
            var bytes = _bytes;
            _bytes = [];
            var sum = bytes.Take(5).Sum();
            if (sum != ((bytes[5] << 8) | bytes[6]))
            {
                _report($"a command with a wrong sum: {SerialDevices.Hex(bytes)}");
            }
            else if (bytes[2] == 0xe4 && _option != "silent")
            {
                var awake = _awakeSince is not null && _option != "asleep";
                if (bytes[4] == 0)
                {
                    _report("sleeps");
                    _awakeSince = null;
                    _alarm.Cancel();
                }
                else if (!awake)
                {
                    _report("wakes");
                    _option = null;
                    _awakeSince = _chip.Nanoseconds;
                    _alarm.Schedule(1000 * MS);
                }
            }
        }
    }

    private void Frame()
    {
        // (null, asleep, is 0 in JavaScript's subtraction)
        var settled = _chip.Nanoseconds - (_awakeSince ?? 0) >= 30e9;
        int[] words = [12, 25, 31, 11, 23, 30, 1980, 612, 98, 11, 3, 1, 0x9700];
        List<int> bytes = [0x42, 0x4d, 0x00, 28];
        for (var i = 0; i < words.Length; i++)
        {
            var word = settled || i == 12 ? words[i] : words[i] / 10;
            bytes.AddRange([word >> 8, word & 0xff]);
        }

        var sum = bytes.Sum();
        bytes.AddRange([sum >> 8, sum & 0xff]);
        _frames++;
        if (_option == "noise")
        {
            _wire.Send([0x00, 0x42, 0x42, 0x4d, 0x07]); // a start of a frame that is none
            if (_frames % 2 == 0)
            {
                bytes[13] ^= 0x04;
            }
        }

        _wire.Send(bytes.Select(b => (byte)b));
        _alarm.Schedule(800 * MS);
    }
}

/// <summary>
/// Winsen's MH-Z19B CO2 sensor on a UART (--serial 1=mhz19), as its manual (Version 1.2) describes it, as
/// tools/rp2040-sim/devices/air-serial.mjs models it: 9600 baud; nine bytes each way with their checksum. 0x86 gets the
/// CO2 20 ms later: 410 ppm in the 3 minutes after its power came on (a choice), then the manual's example, 544 ppm. 0x79
/// and 0x87 get nothing back, as the manual has it.
/// <code>
/// mhz19@settled     on for long: 544 ppm from the start
/// mhz19@noise       settled; every second answer has a wrong checksum, and stray bytes come before each
/// mhz19@silent      it answers nothing
/// </code>
/// It prints "MH-Z19 self-calibration off", "MH-Z19 a request with a wrong checksum: ff 01 86 00 00 00 00 00 78".
/// </summary>
public sealed class MhZ19 : ISerialDevice
{
    /// <summary>The options (air-serial.mjs's MHZ19_OPTIONS).</summary>
    public static readonly string[] Options = ["settled", "noise", "silent"];

    private const double MS = 1e6;

    private readonly SerialWire _wire;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly string? _option;
    private List<int> _bytes = [];
    private int _answers;

    public MhZ19(SerialWire wire, SimulatedChip chip, Action<string> report, string? option)
    {
        ArgumentNullException.ThrowIfNull(report);
        _wire = wire;
        _chip = chip;
        _report = text => report($"MH-Z19 {text}");
        _option = option;
    }

    public void Receive(byte value)
    {
        _bytes.Add(value);
        if (_bytes[0] != 0xff)
        {
            _bytes = []; // the console's text, on a board with one serial port
            return;
        }

        if (_bytes.Count < 9)
        {
            return;
        }

        var bytes = _bytes;
        _bytes = [];
        if ((bytes.Skip(1).Sum() & 0xff) != 0)
        {
            _report($"a request with a wrong checksum: {SerialDevices.Hex(bytes)}");
        }
        else if (bytes[2] == 0x79)
        {
            _report($"self-calibration {(bytes[3] == 0xa0 ? "on" : "off")}");
        }
        else if (bytes[2] == 0x87)
        {
            _report("sets its zero: what it measures now is 400 ppm");
        }
        else if (bytes[2] != 0x86)
        {
            _report($"command {bytes[2].ToString("x", CultureInfo.InvariantCulture)} is not modelled");
        }
        else if (_option != "silent")
        {
            var ppm = _option is null && _chip.Nanoseconds < 180e9 ? 410 : 544;
            int[] body = [0x86, ppm >> 8, ppm & 0xff, 0x00, 0x00, 0x00, 0x00];
            var check = -body.Sum() & 0xff;
            _answers++;
            var noise = _option == "noise";
            int[] start = noise ? [0x12, 0xff, 0xff] : [0xff];
            _wire.Send([.. start.Concat(body).Append(check ^ (noise && _answers % 2 == 0 ? 0x01 : 0)).Select(b => (byte)b)], 20 * MS);
        }
    }
}
