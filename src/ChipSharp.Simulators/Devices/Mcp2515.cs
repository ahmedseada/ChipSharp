using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>The other node of an MCP2515's bus: the chip's crystal (hertz), the bus's bitrate, and its fault (alone, short) or none.</summary>
public sealed record Mcp2515Options(double Crystal, int Bitrate, string? Fault);

/// <summary>
/// The Microchip MCP2515 CAN controller on an SPI bus, with its chip select on a pin of the program's, and a second node
/// on its CAN bus (--spi 0=mcp2515@PB2=8,500000), as its data sheet DS20001801J describes it and
/// tools/rp2040-sim/devices/mcp2515.mjs models it:
/// <list type="bullet">
/// <item>the instructions of table 12-1, each from chip select low to high, in SPI mode 0 or 3 up to 10 MHz</item>
/// <item>the registers of table 11-1 with their reset values; CNF1 to CNF3, the filters and the masks change in
/// configuration mode only (10.1), where alone the filters and masks read back</item>
/// <item>the mode changes once no frame waits to be sent (10.); configuration mode clears the error counters</item>
/// <item>of the transmit buffers that wait, the one of the highest priority goes first, then the highest-numbered
/// (3.2)</item>
/// <item>a frame received goes to RXB0 or RXB1 by the masks and filters (4.2, 4.5), which hold a standard frame's first
/// two data bytes to the extended bits; RXB0's goes to RXB1 when RXB0 is full and BUKT set (4.2.1); a full buffer loses
/// it and sets RX0OVR or RX1OVR</item>
/// <item>a frame no one acknowledges is sent again, TEC up 8 to 128; one that fails on the bus likewise, until bus-off
/// above 255, and back once the bus was idle for 128 times 11 bits (6.7)</item>
/// </list>
/// The bit timing the program sets, with the crystal given, makes the bitrate; a node at another bitrate hears nothing.
/// The length of a frame on the bus is counted without its stuff bits. Not modelled: sleep, one-shot, the RTS and buffer
/// pins, INT (its pin is nobody's here), receive errors.
/// <code>
/// --spi 0=mcp2515@PB2=8,500000          an 8 MHz crystal, a bus with another node at 500 kbit/s
/// --spi 0=mcp2515@PB2=16,125000,alone   no other node: nothing is acknowledged
/// --spi 0=mcp2515@PB2=8,500000,short    CAN_H and CAN_L shorted: every frame fails
/// </code>
/// The other node answers a data frame with the same data and kind under the next id, and a remote frame with a data
/// frame of that id and length, its bytes 1, 2, 3, ...; the standard id 1000 with one byte, n, asks it for n frames back
/// to back, ids 1100 and up, standard and extended in turn. It prints the bus's setting and each frame:
/// <code>
/// SPI0 MCP2515 500000 bit/s, sample point 75.0%, mode normal
/// SPI0 MCP2515 sent TXB2 std 291 [3] 01 02 03
/// SPI0 MCP2515 received std 292 [3] 01 02 03 into RXB0
/// SPI0 MCP2515 lost std 1102 [1] 02: both buffers full
/// </code>
/// </summary>
public sealed partial class Mcp2515 : ISpiDevice
{
    private const int Canstat = 0x0E, Canctrl = 0x0F, Tec = 0x1C, Rec = 0x1D, Cnf3 = 0x28, Cnf1 = 0x2A;
    private const int Canintf = 0x2C, Eflg = 0x2D, Cnf2 = 0x29;

    private static readonly int[] Txb = [0x30, 0x40, 0x50];
    private static readonly int[] Rxb = [0x60, 0x70];
    private static readonly int[] Filter = [0x00, 0x04, 0x08, 0x10, 0x14, 0x18];

    // the registers BIT MODIFY changes (table 11-1, the shaded ones); on another it writes the whole byte (12.10)
    private static readonly HashSet<int> BitModify = [0x0C, 0x0D, 0x0F, 0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D, 0x30, 0x40, 0x50, 0x60, 0x70];

    private static readonly Dictionary<int, string> Modes = new()
    {
        [0] = "normal",
        [1] = "sleep",
        [2] = "loopback",
        [3] = "listen-only",
        [4] = "configuration",
    };

    private readonly Mcp2515Options _options;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly HashSet<string> _said = [];
    private readonly byte[] _registers = new byte[128];
    private readonly List<(Frame Frame, int? From)> _wire = []; // what the bus still has to carry; From: a transmit buffer, or null: the other node
    private readonly DeviceAlarm _alarm;
    private readonly DeviceAlarm _back;
    private bool _busy;
    private int _bytes;
    private double _readyAt;
    private int _instruction;
    private Action? _after;
    private int _address;
    private int _mask;
    private int? _sending;
    private bool _failing;
    private bool _dropped;
    private bool _heard;

    public Mcp2515(Mcp2515Options options, SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        _options = options;
        _chip = chip;
        _report = text => report($"MCP2515 {text}");
        _alarm = chip.CreateAlarm(FrameEnded);
        _back = chip.CreateAlarm(Recovered);
        Reset();
    }

    public string Name => "MCP2515";

    private int Mode => _registers[Canstat] >> 5;

    /// <summary>The text after = of the option: the crystal, the bitrate and the fault; null when it is none.</summary>
    public static Mcp2515Options? ParseOptions(string? text)
    {
        var match = OptionPattern().Match(text ?? "");
        return match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var bitrate)
            ? new Mcp2515Options(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 1e6, bitrate,
                match.Groups[3].Success ? match.Groups[3].Value : null)
            : null;
    }

    // ---- SPI ----

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 10e6)
        {
            Once($"clock {hertz} Hz, above its 10 MHz");
        }

        var at = _bytes++;
        if (at == 0)
        {
            if (_chip.Nanoseconds < _readyAt)
            {
                Once("an instruction within 128 clocks of its reset");
            }

            _instruction = value;
            _after = null;
            if (value == 0xC0)
            {
                Reset();
            }
            else if ((value & 0xF8) == 0x80)
            {
                for (var i = 0; i < 3; i++)
                {
                    if (((value >> i) & 1) != 0)
                    {
                        Write(Txb[i], _registers[Txb[i]] | 0x08);
                    }
                }
            }
            else if ((value & 0xF9) == 0x90)
            {
                var buffer = (value >> 2) & 1;
                _address = Rxb[buffer] + (((value >> 1) & 1) == 0 ? 1 : 6);
                _after = () => _registers[Canintf] &= (byte)~(1 << buffer);
            }
            else if ((value & 0xF8) == 0x40 && (value & 7) < 6)
            {
                _address = Txb[(value >> 1) & 3] + ((value & 1) == 0 ? 1 : 6);
            }
            else if (value is not (0x02 or 0x03 or 0x05 or 0xA0 or 0xB0))
            {
                _report($"no instruction: {JsText.Hex(value)}");
            }

            return 0;
        }

        switch (_instruction)
        {
            case 0x03:
                if (at == 1)
                {
                    _address = value & 0x7F;
                    return 0;
                }

                return Read(_address++ & 0x7F);
            case 0x02:
                if (at == 1)
                {
                    _address = value & 0x7F;
                }
                else
                {
                    Write(_address++ & 0x7F, value);
                }

                return 0;
            case 0x05:
                if (at == 1)
                {
                    _address = value & 0x7F;
                }
                else if (at == 2)
                {
                    _mask = BitModify.Contains(_address) ? value : 0xFF;
                }
                else if (at == 3)
                {
                    Write(_address, (_registers[_address] & ~_mask) | (value & _mask));
                }

                return 0;
            case 0xA0:
                var flags = _registers[Canintf];
                return (byte)((flags & 3) | (Waits(0) << 2) | (((flags >> 2) & 1) << 3) | (Waits(1) << 4) |
                    (((flags >> 3) & 1) << 5) | (Waits(2) << 6) | (((flags >> 4) & 1) << 7));
            default:
                if ((_instruction & 0xF9) == 0x90)
                {
                    return _registers[_address++ & 0x7F];
                }

                if ((_instruction & 0xF8) == 0x40)
                {
                    Write(_address++ & 0x7F, value);
                }

                return 0;
        }
    }

    public void Deselect()
    {
        _bytes = 0;
        _after?.Invoke();
        _after = null;
    }

    private static bool IsFilter(int register) => (register < 0x1C && register % 16 < 12) || (register >= 0x20 && register < 0x28);

    private static string Shown(Frame frame) =>
        $"{(frame.Extended ? "ext" : "std")} {frame.Id} [{frame.Dlc}]{(frame.Remote ? " remote" : "")}" +
        (frame.Data.Count > 0 ? $" {JsText.Bytes(frame.Data)}" : "");

    private int Waits(int buffer) => (_registers[Txb[buffer]] >> 3) & 1;

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report(text);
        }
    }

    private void Reset()
    {
        Array.Clear(_registers);
        _registers[Canstat] = 0x80;
        _registers[Canctrl] = 0x87;
        _wire.Clear();
        _busy = false;
        _alarm.Cancel();
        _back.Cancel();
        _readyAt = _chip.Nanoseconds + (128e9 / _options.Crystal);
    }

    private byte Read(int register)
    {
        if ((register & 0x0F) is 0x0E or 0x0F)
        {
            return _registers[register & 0x0F]; // CANSTAT and CANCTRL are in every row
        }

        return IsFilter(register) && Mode != 4 ? (byte)0 : _registers[register];
    }

    private void Write(int register, int value)
    {
        if ((register & 0x0F) == 0x0F)
        {
            register = Canctrl;
        }

        if ((IsFilter(register) || register is >= Cnf3 and <= Cnf1) && Mode != 4)
        {
            _report($"register {JsText.Hex(register)} written outside configuration mode: it keeps its value");
            return;
        }

        if (register is Canstat or Tec or Rec || (register > 0x60 && register != 0x70))
        {
            return;
        }

        if (Txb.Any(start => register > start && register < start + 14 && (_registers[start] & 0x08) != 0))
        {
            _report($"register {JsText.Hex(register)} of a buffer that waits to be sent: it keeps its value");
            return;
        }

        var flags = register == Eflg ? (_registers[Eflg] & 0x3F) | (value & 0xC0) : value;
        _registers[register] = (byte)flags;
        if (register == Canctrl && (value & 0x10) != 0)
        {
            for (var i = 0; i < Txb.Length; i++)
            {
                if ((_registers[Txb[i]] & 0x08) != 0 && _sending != i)
                {
                    _registers[Txb[i]] = (byte)((_registers[Txb[i]] & ~0x08) | 0x40);
                    _report($"dropped TXB{i}");
                }
            }

            if (_failing)
            {
                _dropped = true; // the one on the bus goes when it fails next
            }
        }

        Pump();
    }

    // ---- The bus ----

    private (double Rate, double Sample) Bit()
    {
        var (cnf1, cnf2, cnf3) = (_registers[Cnf1], _registers[Cnf2], _registers[Cnf3]);
        var quantum = 2.0 * ((cnf1 & 0x3F) + 1) / _options.Crystal;
        var (propagation, phase1) = ((cnf2 & 7) + 1, ((cnf2 >> 3) & 7) + 1);
        var phase2 = (cnf2 & 0x80) != 0 ? (cnf3 & 7) + 1 : Math.Max(phase1, 2);
        var quanta = 1 + propagation + phase1 + phase2;
        var jump = (cnf1 >> 6) + 1;
        if (phase2 < 2 || propagation + phase1 < phase2 || phase2 <= jump)
        {
            Once($"a bit timing its rules (5.5) do not allow: {propagation} + {phase1} + {phase2}, jump {jump}");
        }

        return (1 / (quantum * quanta), (quanta - phase2) / (double)quanta);
    }

    // Whatever can happen next: a change of mode, the next frame on the bus.
    private void Pump()
    {
        if (_busy)
        {
            return;
        }

        var wanted = _registers[Canctrl] >> 5;
        var waiting = Enumerable.Range(0, 3).Where(i => (_registers[Txb[i]] & 0x08) != 0)
            .Select(i => (I: i, Priority: _registers[Txb[i]] & 3)).ToList();
        if (wanted != Mode && (waiting.Count == 0 || Mode == 3 || Mode == 4))
        {
            _registers[Canstat] = (byte)(wanted << 5);
            if (wanted == 4)
            {
                _registers[Tec] = _registers[Rec] = 0;
                _registers[Eflg] &= 0xC0;
                _back.Cancel();
            }
            else
            {
                var (rate, sample) = Bit();
                _report($"{JsText.Number(JsText.Round(rate))} bit/s, sample point {JsText.Fixed(100 * sample, 1)}%, mode " +
                    $"{(Modes.TryGetValue(wanted, out var name) ? name : wanted.ToString(CultureInfo.InvariantCulture))}");
                _heard = Math.Abs((rate / _options.Bitrate) - 1) < 0.005;
            }
        }

        if ((Mode != 0 && Mode != 2) || (_registers[Eflg] & 0x20) != 0)
        {
            return;
        }

        if (_wire.Count == 0 && waiting.Count > 0)
        {
            var next = waiting.OrderByDescending(entry => entry.Priority).ThenByDescending(entry => entry.I).First();
            _wire.Add((FrameOf(Txb[next.I]), next.I));
        }

        if (_wire.Count > 0)
        {
            _busy = true;
            _sending = _wire[0].From;
            var frame = _wire[0].Frame;
            var bits = (frame.Extended ? 67 : 47) + (frame.Remote ? 0 : 8 * frame.Data.Count);
            _alarm.Schedule(bits / Bit().Rate * 1e9);
        }
    }

    private Frame FrameOf(int start)
    {
        var r = _registers;
        var extended = (r[start + 2] & 0x08) != 0;
        var standard = (r[start + 1] << 3) | (r[start + 2] >> 5);
        var remote = (r[start + 5] & 0x40) != 0;
        var dlc = r[start + 5] & 0x0F;
        var id = extended ? (standard * 0x40000L) + (((r[start + 2] & 3) << 16) | (r[start + 3] << 8) | r[start + 4]) : standard;
        return new Frame(id, extended, remote, dlc, remote ? [] : r.AsSpan(start + 6, Math.Min(dlc, 8)).ToArray());
    }

    private void FrameEnded()
    {
        var (frame, from) = _wire[0];
        _wire.RemoveAt(0);
        _busy = false;
        _sending = null;
        if (from is not { } buffer)
        {
            Receive(frame);
        }
        else if (Mode == 2)
        {
            Sent(buffer, frame);
            Receive(frame);
        }
        else if (_options.Fault is not null || !_heard)
        {
            Failed(buffer, frame);
        }
        else
        {
            Sent(buffer, frame);
            Answer(frame);
        }

        Pump();
    }

    private void Sent(int from, Frame frame)
    {
        _failing = false;
        _registers[Txb[from]] &= unchecked((byte)~0x08);
        _registers[Canintf] |= (byte)(4 << from);
        _registers[Tec] = (byte)Math.Max(0, _registers[Tec] - 1);
        ErrorFlags();
        _report($"sent TXB{from} {Shown(frame)}");
    }

    // A frame that failed: no acknowledgement (TEC stays at 128, 6.7's figure and CAN's own exception), or an error.
    private void Failed(int from, Frame frame)
    {
        _failing = true;
        var isShort = _options.Fault == "short";
        var errors = _registers[Tec] + 8;
        if (_registers[Tec] == 0)
        {
            _report($"{(isShort ? "an error in" : "no acknowledgement of")} {Shown(frame)}: sent again and again");
        }

        if (_dropped)
        {
            _dropped = false;
            _failing = false;
            _registers[Txb[from]] = (byte)((_registers[Txb[from]] & ~0x08) | 0x40);
            _report($"dropped TXB{from}");
        }

        if (isShort && errors > 255)
        {
            _registers[Tec] = 255;
            _registers[Eflg] |= 0x20;
            _report("bus-off");
            _back.Schedule(128 * 11 / Bit().Rate * 1e9);
        }
        else
        {
            _registers[Tec] = (byte)(isShort ? errors : Math.Min(errors, 128));
        }

        ErrorFlags();
    }

    private void Recovered()
    {
        _registers[Tec] = _registers[Rec] = 0;
        _registers[Eflg] &= unchecked((byte)~0x20);
        ErrorFlags();
        _report("back on the bus");
        Pump();
    }

    private void ErrorFlags()
    {
        var tec = _registers[Tec];
        _registers[Eflg] = (byte)((_registers[Eflg] & 0xE0) | (tec >= 128 ? 0x10 : 0) | (tec >= 96 ? 0x05 : 0));
    }

    // The other node's part.
    private void Answer(Frame frame)
    {
        if (frame.Remote)
        {
            _wire.Add((frame with { Remote = false, Data = [.. Enumerable.Range(1, Math.Min(frame.Dlc, 8)).Select(i => (byte)i)] }, null));
        }
        else if (!frame.Extended && frame.Id == 1000 && frame.Data.Count == 1)
        {
            for (var i = 0; i < frame.Data[0]; i++)
            {
                _wire.Add((new Frame(1100 + i, i % 2 == 1, false, 1, [(byte)i]), null));
            }
        }
        else
        {
            _wire.Add((frame with { Id = (frame.Id + 1) % (frame.Extended ? 0x20000000 : 0x800) }, null));
        }
    }

    // ---- Receiving ----

    private long Four(int at) =>
        ((long)_registers[at] << 24) | ((long)_registers[at + 1] << 16) | ((long)_registers[at + 2] << 8) | _registers[at + 3];

    // A filter's four registers without the bits between the standard and the extended ones (EXIDE and the unused bits)
    private static long Strip(long value) => (value / 0x200000 * 0x200000) + (value % 0x40000);

    private bool Passes(Frame frame, int buffer)
    {
        if ((_registers[Rxb[buffer]] & 0x60) == 0x60)
        {
            return true;
        }

        // the frame as a filter's four registers would have it: the standard bits, then the extended ones or two data bytes
        var standard = frame.Extended ? frame.Id / 0x40000 : frame.Id;
        var rest = frame.Extended ? frame.Id % 0x40000
            : ((frame.Data.Count > 0 ? frame.Data[0] : 0) << 8) | (frame.Data.Count > 1 ? frame.Data[1] : 0);
        var held = (standard * 0x200000) + rest;
        var mask = Strip(Four(0x20 + (4 * buffer)));
        return Filter.Skip(buffer == 0 ? 0 : 2).Take(buffer == 0 ? 2 : 4).Any(start =>
            ((_registers[start + 1] & 0x08) != 0) == frame.Extended && ((Strip(Four(start)) ^ held) & mask & 0xFFFFFFFF) == 0);
    }

    private void Receive(Frame frame)
    {
        var full = _registers[Canintf] & 3;
        var into = Passes(frame, 0) ? 0 : Passes(frame, 1) ? 1 : -1;
        if (into == -1)
        {
            _report($"filtered out {Shown(frame)}");
            return;
        }

        if (into == 0 && (full & 1) != 0 && (_registers[Rxb[0]] & 0x04) != 0)
        {
            into = 1;
        }

        if (((full >> into) & 1) != 0)
        {
            _registers[Eflg] |= (byte)(into == 0 ? 0x40 : 0x80);
            _report($"lost {Shown(frame)}: {(full == 3 ? "both buffers" : $"RXB{into}")} full");
            return;
        }

        var start = Rxb[into];
        var standard = frame.Extended ? frame.Id / 0x40000 : frame.Id;
        var rest = frame.Extended ? frame.Id % 0x40000 : 0;
        var bytes = new List<byte>
        {
            (byte)(standard >> 3),
            (byte)(((standard & 7) << 5) | (frame.Extended ? 0x08L : frame.Remote ? 0x10L : 0L) | (rest >> 16)),
            (byte)((rest >> 8) & 0xFF),
            (byte)(rest & 0xFF),
            (byte)(frame.Dlc | (frame.Extended && frame.Remote ? 0x40 : 0)),
        };
        bytes.AddRange(frame.Data);
        // the bytes past the frame's are what was there before (4.1.2): here, all ones
        while (bytes.Count < 13)
        {
            bytes.Add(0xFF);
        }

        bytes.CopyTo(0, _registers, start + 1, bytes.Count);
        _registers[Canintf] |= (byte)(1 << into);
        _report($"received {Shown(frame)} into RXB{into}");
    }

    [GeneratedRegex(@"^(8|16),(\d+)(?:,(alone|short))?\z")]
    private static partial Regex OptionPattern();

    /// <summary>A CAN frame: its id (29 bits when extended), whether it is extended and remote, its DLC and its data.</summary>
    private sealed record Frame(long Id, bool Extended, bool Remote, int Dlc, IReadOnlyList<byte> Data);
}
