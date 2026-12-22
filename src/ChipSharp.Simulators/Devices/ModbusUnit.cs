using System.Globalization;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A Modbus RTU unit on an RS485 bus on a UART (--serial 1=modbus), number 17, as the "MODBUS over Serial Line
/// Specification and Implementation Guide" V1.02 and the "MODBUS Application Protocol Specification" V1.1b3 describe one,
/// as tools/rp2040-sim/devices/modbus-unit.mjs models it:
/// <list type="bullet">
/// <item>its port is 8E1 (serial line, 2.5.1), 8N1 with @8n1: bytes in another format are noise to it</item>
/// <item>a frame ends with 3.5 characters of quiet (2.5.1.1; 1.75 ms above 19200 baud); more than 1.5 characters (0.75
/// ms) between two bytes spoil it, and so does a wrong CRC (6.2.2): the unit says nothing</item>
/// <item>functions 1 to 6, 15 and 16 (application protocol, chapter 6), refused with the function's top bit and 1 (no
/// such function), 2 (no such address) or 3 (a count out of range)</item>
/// <item>unit 0 is every unit: it acts and says nothing (serial line, 2.2)</item>
/// </list>
/// It has 200 coils, 300 inputs, 200 holding registers and 20 input registers, 0 but for the ones of the application
/// protocol's own examples: coils 19 to 37 CD 6B 05 (6.1), inputs 196 to 217 AC DB 35 (6.2), holding registers 107 to
/// 109 555, 0 and 100 (6.3), input register 8 10 (6.4). It answers 2 ms after the frame's end, or
/// <code>
/// --serial 1=modbus@echo      the board's receiver stays on while it sends (/RE to ground): it hears its own bytes
/// --serial 1=modbus@echoless  the same with no unit on the bus: it hears itself and nothing else
/// --serial 1=modbus@junk      a 00 comes before each answer, as when a transceiver turns round
/// --serial 1=modbus@wrong     each second answer has a bit wrong
/// --serial 1=modbus@cut       each second answer stops after three bytes
/// --serial 1=modbus@other     the late answer of unit 18 comes first
/// --serial 1=modbus@fast      it answers after 3.5 characters and nothing more
/// --serial 1=modbus@slow      it answers after 1.2 s
/// --serial 1=modbus@noise     someone else sends without a pause
/// </code>
/// It prints each frame it takes and what it does, and a frame sent too soon after another: "Modbus 11 03 00 6b 00 03 76
/// 87: registers 107 to 109", "Modbus answers 11 03 06 02 2b 00 00 00 64 c8 ba".
/// </summary>
public sealed class ModbusUnit : ISerialDevice
{
    /// <summary>The options (modbus-unit.mjs's MODBUS_OPTIONS).</summary>
    public static readonly string[] Options = ["8n1", "echo", "echoless", "junk", "wrong", "cut", "other", "fast", "slow", "noise"];

    private const int UNIT = 17;

    private readonly SerialWire _wire;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly string? _option;
    private readonly int[] _coils = BitsFrom(200, 19, [0xcd, 0x6b, 0x05], 19);
    private readonly int[] _inputs = BitsFrom(300, 196, [0xac, 0xdb, 0x35], 22);
    private readonly int[] _holding = new int[200];
    private readonly int[] _input = new int[20];
    private readonly DeviceAlarm _end;
    private readonly DeviceAlarm? _noise;
    private List<int> _bytes = [];
    private double _last = double.NegativeInfinity;
    private bool _spoilt;
    private int _answers;
    private bool _once;

    public ModbusUnit(SerialWire wire, SimulatedChip chip, Action<string> report, string? option)
    {
        ArgumentNullException.ThrowIfNull(wire);
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        _wire = wire;
        _chip = chip;
        _report = text => report($"Modbus {text}");
        _option = option;
        (_holding[107], _holding[108], _holding[109]) = (555, 0, 100);
        _input[8] = 10;
        _end = chip.CreateAlarm(Frame);
        if (option == "noise")
        {
            _noise = chip.CreateAlarm(() =>
            {
                _wire.Send([0x55]);
                _noise!.Schedule(_wire.Frame * _wire.Bit);
            });
            _noise.Schedule(1e6);
        }
    }

    public void Receive(byte value)
    {
        if (_option?.StartsWith("echo", StringComparison.Ordinal) == true)
        {
            _wire.Uart.FeedByte(value);
        }

        var format = _wire.Uart.LineCtrlRegister & 0x6e; // WLEN, STP2, EPS, PEN
        if (format != (_option == "8n1" ? 0x60 : 0x66))
        {
            if (!_once)
            {
                _report($"cannot read the port's format (it is {(_option == "8n1" ? "8N1" : "8E1")})");
                _once = true;
            }

            return;
        }

        var now = _chip.Nanoseconds;
        var gap = now - _last - _wire.Frame * _wire.Bit;
        if (_bytes.Count > 0 && gap > Quiet(1.5))
        {
            _report($"a gap of {JsText.Fixed(gap / 1e3, 0)} us inside a frame");
            _spoilt = true;
        }
        else if (_bytes.Count == 0 && gap < Quiet(3.5) - 1e3)
        {
            _report($"a frame {JsText.Fixed(gap / 1e3, 0)} us after the last byte, not {JsText.Fixed(Quiet(3.5) / 1e3, 0)}");
        }

        _bytes.Add(value);
        _last = now;
        _end.Schedule(Quiet(3.5));
    }

    // The specification's procedure, bit by bit (6.2.2).
    private static int[] CrcOf(IEnumerable<int> bytes)
    {
        var crc = 0xffff;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xa001 : crc >> 1;
            }
        }

        return [crc & 0xff, crc >> 8];
    }

    private static int[] BitsFrom(int length, int at, int[] bytes, int count)
    {
        var bits = new int[length];
        for (var i = 0; i < count; i++)
        {
            bits[at + i] = (bytes[i >> 3] >> (i & 7)) & 1;
        }

        return bits;
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    // 3.5 characters of 11 bits, and 1.5; above 19200 baud 1750 and 750 us (2.5.1.1)
    private double Quiet(double characters) =>
        _wire.Bit < 1e9 / 19200 - 1 ? (characters == 3.5 ? 1750e3 : 750e3) : characters * 11 * _wire.Bit;

    private void Frame()
    {
        var bytes = _bytes;
        var spoilt = _spoilt;
        _bytes = [];
        _spoilt = false;
        if (spoilt || bytes.Count < 4 || bytes.Count > 256 ||
            SerialDevices.Hex(CrcOf(bytes.Take(bytes.Count - 2))) != SerialDevices.Hex(bytes.Skip(bytes.Count - 2)))
        {
            _report($"not a frame: {SerialDevices.Hex(bytes)}");
            return;
        }

        if (_option == "echoless" || (bytes[0] != UNIT && bytes[0] != 0))
        {
            _report($"{SerialDevices.Hex(bytes)}: not for this unit");
            return;
        }

        var answer = Act(bytes.GetRange(1, bytes.Count - 3), SerialDevices.Hex(bytes));
        if (bytes[0] == 0)
        {
            return;
        }

        List<int> frame = [UNIT, .. answer];
        frame.AddRange(CrcOf(frame));
        var odd = ++_answers % 2 == 0;
        var sent = frame;
        if (_option == "wrong" && odd)
        {
            sent = [.. frame.Select((b, i) => i == 2 ? b ^ 0x08 : b)];
        }
        else if (_option == "cut" && odd)
        {
            sent = frame.GetRange(0, 3);
        }
        else if (_option == "junk")
        {
            sent = [0, .. frame];
        }
        else if (_option == "other")
        {
            List<int> other = [18, .. answer];
            sent = [.. other, .. CrcOf(other)];
        }

        _report($"answers {SerialDevices.Hex(sent)}");
        _wire.Send(sent.Select(b => (byte)b), _option == "fast" ? 0 : _option == "slow" ? 1200e6 : 2e6);
        _last = _wire.ToChip.Until;
        if (_option == "other")
        {
            _wire.Send(frame.Select(b => (byte)b), 30e6);
            _report($"answers {SerialDevices.Hex(frame)}");
            _last = _wire.ToChip.Until;
        }
    }

    private List<int> Act(List<int> request, string shown)
    {
        var code = request[0];
        List<int> Refuse(int reason)
        {
            _report($"{shown}: refused, {Text(reason)}");
            return [code | 0x80, reason];
        }

        // request[at] << 8 | request[at + 1], a byte past the end undefined: 0 there
        int Byte(int at) => at < request.Count ? request[at] : 0;
        int Word(int at) => (Byte(at) << 8) | Byte(at + 1);
        var (address, second) = (Word(1), Word(3));
        if (!new[] { 1, 2, 3, 4, 5, 6, 15, 16 }.Contains(code))
        {
            return Refuse(1);
        }

        var single = code is 5 or 6;
        var count = single ? 1 : second;
        var (store, most, name) = code switch
        {
            1 => (_coils, 2000, "coils"),
            2 => (_inputs, 2000, "inputs"),
            3 => (_holding, 125, "registers"),
            4 => (_input, 125, "input registers"),
            5 => (_coils, 1, "coils"),
            6 => (_holding, 1, "registers"),
            15 => (_coils, 1968, "coils"),
            _ => (_holding, 123, "registers"),
        };
        var bits = store == _coils || store == _inputs;
        var bytes = bits ? (count + 7) / 8 : 2 * count;
        if (count < 1 || count > most || (code >= 15 && (request.Count <= 5 || request[5] != bytes || request.Count != 6 + bytes)) ||
            (code == 5 && second != 0 && second != 0xff00) || (code < 15 && request.Count != 5))
        {
            return Refuse(3);
        }

        if (address + count > store.Length)
        {
            return Refuse(2);
        }

        var range = $"{name} {Text(address)}{(count > 1 ? $" to {Text(address + count - 1)}" : "")}";
        if (code <= 4)
        {
            _report($"{shown}: {range}");
            var values = store[address..(address + count)];
            List<int> answer = [code, bytes];
            if (bits)
            {
                for (var i = 0; i < bytes; i++)
                {
                    var packed = 0;
                    for (var k = 0; k < 8 && 8 * i + k < values.Length; k++)
                    {
                        packed |= values[8 * i + k] << k;
                    }

                    answer.Add(packed);
                }
            }
            else
            {
                foreach (var value in values)
                {
                    answer.AddRange([value >> 8, value & 0xff]);
                }
            }

            return answer;
        }

        for (var i = 0; i < count; i++)
        {
            store[address + i] = code == 5 ? (second == 0 ? 0 : 1) : code == 6 ? second
                : code == 15 ? (request[6 + (i >> 3)] >> (i & 7)) & 1 : Word(6 + 2 * i);
        }

        _report($"{shown}: {range} = {string.Join(' ', store[address..(address + count)].Select(Text))}");
        return request.GetRange(0, 5);
    }
}
