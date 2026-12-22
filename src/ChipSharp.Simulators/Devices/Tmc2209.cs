using System.Globalization;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A TMC2209 stepper driver's serial port and registers on a UART (--serial 1=tmc2209), as Trinamic's "TMC2209
/// DATASHEET (Rev. 1.08 / 2022-MAY-25)" describes them, with no motor, as tools/rp2040-sim/devices/tmc2209.mjs models it:
/// <list type="bullet">
/// <item>one wire (figure 4.1): the chip's RX hears each byte its TX sends, then the driver's answers</item>
/// <item>a write is 05, the address, the register with bit 7 set, 32 bits (high byte first) and a CRC; a read is 05, the
/// address, the register and a CRC, answered with 05 FF, the register, the 32 bits and a CRC (4.1)</item>
/// <item>the CRC is the message's bits, each byte's lowest first, divided by x^8 + x^2 + x + 1 (4.2)</item>
/// <item>the answer comes SENDDELAY's pause after the request: 8 bit times for 0 and 1, 3 x 8 for 2 and 3, ... (5.1)</item>
/// <item>a pause of more than 63 bit times between two bytes ends the message, and after that, or a wrong CRC, the driver
/// listens again only once the wire has been idle for 12 bit times (4.1.1)</item>
/// <item>a message sent before the driver's output is off, 4 bit times after its answer (4.3), is lost</item>
/// <item>each write it takes adds one to IFCNT (4.1.1); a register that cannot be read answers 0</item>
/// </list>
/// <code>
/// --serial 1=tmc2209           a driver at address 0, just powered (GSTAT's reset flag set)
/// --serial 1=tmc2209@2         at address 1, 2 or 3
/// --serial 1=tmc2209@noisy     each third answer has a bit wrong
/// --serial 1=tmc2209@deaf      each third write is lost on the way
/// </code>
/// It prints each write it takes, with the current GCONF, CHOPCONF and IHOLD_IRUN give through 110 milliohm (9.):
/// "TMC2209 write IHOLD_IRUN 00021208: run 581 mA, hold 275 mA, 256 microsteps", "TMC2209 a message with a wrong CRC: 05
/// 00 02 8e".
/// </summary>
public sealed class Tmc2209 : ISerialDevice
{
    /// <summary>The options (tmc2209.mjs's TMC2209_OPTIONS).</summary>
    public static readonly string[] Options = ["1", "2", "3", "noisy", "deaf"];

    private static readonly Dictionary<int, string> NAMES = new()
    {
        [0x00] = "GCONF", [0x01] = "GSTAT", [0x03] = "SLAVECONF", [0x10] = "IHOLD_IRUN", [0x14] = "TCOOLTHRS", [0x40] = "SGTHRS",
        [0x6c] = "CHOPCONF",
    };

    private static readonly HashSet<int> READABLE = [0x00, 0x01, 0x02, 0x05, 0x06, 0x07, 0x12, 0x41, 0x6a, 0x6b, 0x6c, 0x6f, 0x70, 0x71, 0x72];

    private readonly SerialWire _wire;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly int _address;
    private readonly bool _noisy;
    private readonly bool _deaf;
    private readonly Dictionary<int, uint> _registers; // (a register's 32 bits: what JavaScript's numbers hold here, 0 to 2^32 - 1)
    private List<int> _bytes = [];
    private double _last = double.NegativeInfinity; // when the last byte ended
    private bool _lost;                             // out of step: waits for 12 idle bit times
    private double _busyUntil;                      // its own answer, and 4 bit times
    private int _answers;
    private int _writes;

    public Tmc2209(SerialWire wire, SimulatedChip chip, Action<string> report, string? option)
    {
        ArgumentNullException.ThrowIfNull(report);
        _wire = wire;
        _chip = chip;
        _report = text => report($"TMC2209 {text}");
        _address = option is { Length: 1 } digit && char.IsAsciiDigit(digit[0]) ? digit[0] - '0' : 0;
        _noisy = option == "noisy";
        _deaf = option == "deaf";
        _registers = new()
        {
            [0x00] = 0x101, [0x01] = 1, [0x02] = 0, [0x03] = 0, [0x06] = 0x21000040u | (uint)(_address << 2), [0x10] = 0x1f00,
            [0x12] = 0xfffff, [0x41] = 300, [0x6c] = 0x10000053, [0x6f] = 0xc01f0000,
        };
    }

    public void Receive(byte value)
    {
        _wire.Uart.FeedByte(value); // the one wire: the chip hears itself
        var bit = _wire.Bit;
        var now = _chip.Nanoseconds;
        var gap = (now - _last) / bit - 10; // idle bits before this byte
        _last = now;
        if (now - 10 * bit < _busyUntil)
        {
            _report($"a byte while it was answering: {SerialDevices.Hex([value])}");
            _bytes = [];
            _lost = true;
            return;
        }

        if (_bytes.Count > 0 && gap + 10 > 63)
        {
            _report($"a pause of {JsText.Number(JsText.Round(gap))} bit times in a message");
            _bytes = [];
        }

        if (_lost && gap < 12)
        {
            return;
        }

        _lost = false;
        _bytes.Add(value);
        if ((_bytes[0] & 0x0f) != 5)
        {
            _report($"no sync: {SerialDevices.Hex(_bytes)}");
            _bytes = [];
            _lost = true;
            return;
        }

        if (_bytes.Count < 4 || (_bytes.Count < 8 && (_bytes[2] & 0x80) != 0))
        {
            return;
        }

        var message = _bytes;
        _bytes = [];
        if (CrcOf(message.GetRange(0, message.Count - 1)) != message[^1])
        {
            _report($"a message with a wrong CRC: {SerialDevices.Hex(message)}");
            _lost = true;
            return;
        }

        if (message[1] != _address)
        {
            return;
        }

        if (message.Count == 4)
        {
            Answer(message[2]);
        }
        else
        {
            Write(message[2] & 0x7f, message.GetRange(3, 4).Aggregate(0u, (all, b) => (all * 256) + (uint)b));
        }
    }

    // The remainder of the bits, then eight zeros, by the polynomial 1 0000 0111.
    private static int CrcOf(List<int> bytes)
    {
        var bits = new List<int>();
        foreach (var b in bytes)
        {
            for (var i = 0; i < 8; i++)
            {
                bits.Add((b >> i) & 1);
            }
        }

        bits.AddRange([0, 0, 0, 0, 0, 0, 0, 0]);
        int[] polynomial = [1, 0, 0, 0, 0, 0, 1, 1, 1];
        for (var i = 0; i + 8 < bits.Count; i++)
        {
            if (bits[i] == 1)
            {
                for (var k = 0; k < polynomial.Length; k++)
                {
                    bits[i + k] ^= polynomial[k];
                }
            }
        }

        return bits.GetRange(bits.Count - 8, 8).Aggregate(0, (value, b) => (value << 1) | b);
    }

    private void Answer(int register)
    {
        var value = READABLE.Contains(register) ? _registers.GetValueOrDefault(register) : 0;
        var message = new List<int>
        {
            5, 0xff, register, (int)(value >> 24), (int)((value >> 16) & 0xff), (int)((value >> 8) & 0xff), (int)(value & 0xff),
        };
        message.Add(CrcOf(message));
        if (_noisy && ++_answers % 3 == 0)
        {
            message[5] ^= 0x10;
            _report("answers with a bit wrong");
        }

        var delay = (int)(_registers[0x03] >> 8) & 0xf;
        var pause = 8 * ((delay >> 1) * 2 + 1) * _wire.Bit;
        _wire.Send(message.Select(b => (byte)b), pause);
        _busyUntil = _chip.Nanoseconds + pause + (80 + 4) * _wire.Bit;
        _last = _busyUntil;
    }

    private void Write(int register, uint value)
    {
        if (_deaf && ++_writes % 3 == 0)
        {
            _report($"misses a write to {register.ToString("x2", CultureInfo.InvariantCulture)}");
            return;
        }

        _registers[0x02] = (_registers[0x02] + 1) & 0xff;
        if (register == 0x01)
        {
            _registers[0x01] = _registers[0x01] & ~value; // a 1 clears its flag
        }
        else if (register != 0x02 && register != 0x06)
        {
            _registers[register] = value;
        }

        var name = NAMES.GetValueOrDefault(register) ?? register.ToString("x2", CultureInfo.InvariantCulture);
        _report($"write {name} {value.ToString("x8", CultureInfo.InvariantCulture)}{Meaning(register)}");
    }

    private string Meaning(int register)
    {
        var chopper = _registers[0x6c];
        if (register != 0x10 && register != 0x6c)
        {
            return "";
        }

        var levels = _registers[0x10];
        var full = (chopper & (1 << 17)) != 0 ? 180 : 325;
        string Current(uint scale) =>
            JsText.Number(JsText.Round((scale + 1) / 32.0 * full / (110 + 20) / 1.4142135623730951 * 1000));
        return $": run {Current((levels >> 8) & 31)} mA, hold {Current(levels & 31)} mA, " +
            $"{(256 >> (int)((chopper >> 24) & 15)).ToString(CultureInfo.InvariantCulture)} microsteps" +
            $"{((_registers[0x00] & 1) != 0 ? ", times the trimmer" : "")}";
    }
}
