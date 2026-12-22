using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>The other radio in an SX1276's air: its frequency (hertz), spreading factor and bandwidth (kHz, rounded).</summary>
public sealed record Sx1276Other(double Frequency, int Spreading, int Khz);

/// <summary>
/// A Semtech SX1276 LoRa radio on an SPI bus, with its chip select on a pin of the program's, and a second radio in the
/// air (--spi 0=sx1276@PB2=868100000), as its data sheet "SX1276/77/78/79" Rev. 4 (March 2015) describes it in LoRa mode
/// and tools/rp2040-sim/devices/sx1276.mjs models it:
/// <list type="bullet">
/// <item>a transfer is an address, its top bit set for a write, and bytes from that register on; the FIFO register stays
/// where it is and moves RegFifoAddrPtr instead (4.3, 4.1.2.3); SPI mode 0 up to 10 MHz</item>
/// <item>LoRa mode is taken in sleep only (6.4, RegOpMode); the LoRa registers are not there before it</item>
/// <item>sending: the FIFO's bytes from RegFifoTxBaseAddr, as many as RegPayloadLength says, are on the air for the time
/// of 4.1.1.7's formula; then TxDone, and it stands by</item>
/// <item>receiving (RXCONTINUOUS): each packet goes behind the one before in the FIFO, which wraps; RegFifoRxCurrentAddr
/// is where it starts, RegRxNbBytes how long it is, then RxDone, with PayloadCrcError when its CRC is wrong; a packet the
/// program did not take is overwritten in the registers by the next</item>
/// <item>RegIrqFlags' bits go when a 1 is written; sleep empties the FIFO</item>
/// </list>
/// The other radio is on the frequency given, at spreading factor 7 and 125 kHz unless said, sync word 18. It hears a
/// packet when all four agree and the settings are allowed, and 20 ms later sends the same bytes back at -57 dBm with an
/// SNR of 9.5 dB. Some packets ask for something else: "far" is answered at an SNR of -6 dB, "bad" with a wrong CRC,
/// "bare" without a CRC, "two" twice, the second time with an "!" behind, and "quiet" not at all. Not modelled: the FSK
/// modem, RXSINGLE and CAD, frequency hopping, two radios at once in the air.
/// <code>
/// --spi 0=sx1276@PB2=868100000           a radio at 868.1 MHz
/// --spi 0=sx1276@PB2=433500000,12,125    at spreading factor 12 and 125 kHz
/// </code>
/// It prints the settings when they change, and each packet:
/// <code>
/// SPI0 SX1276 868.100 MHz, SF7, 125 kHz, 4/5, sync 18, 2 dBm, CRC on
/// SPI0 SX1276 sent 5 bytes in 30.976 ms: 68 65 6c 6c 6f
/// SPI0 SX1276 received 5 bytes at 0: 68 65 6c 6c 6f
/// </code>
/// </summary>
public sealed partial class Sx1276 : ISpiDevice
{
    private const int Fifo = 0x00, OpMode = 0x01, PaConfig = 0x09, AddrPtr = 0x0D, TxBase = 0x0E, RxBase = 0x0F, RxCurrent = 0x10;
    private const int Irq = 0x12, RxBytes = 0x13, Snr = 0x19, Rssi = 0x1A, Hop = 0x1C, Config1 = 0x1D, Config2 = 0x1E;
    private const int Preamble = 0x20, Length = 0x22, RxByteAddr = 0x25, Config3 = 0x26, Sync = 0x39, Version = 0x42;

    private static readonly double[] Khz = [7.8125, 10.4166667, 15.625, 20.8333333, 31.25, 41.6666667, 62.5, 125, 250, 500];
    private static readonly HashSet<int> ReadOnly = [RxCurrent, RxBytes, Snr, Rssi, Hop, RxByteAddr, Version, 0x14, 0x15, 0x16, 0x17, 0x18, 0x1B];

    private readonly Sx1276Other _other;
    private readonly Action<string> _report;
    private readonly HashSet<string> _said = [];
    private readonly byte[] _registers = new byte[128];
    private readonly byte[] _fifo = new byte[256];
    private readonly DeviceAlarm _done;
    private readonly DeviceAlarm _arrives;
    private readonly List<(byte[] Bytes, double Snr, int Rssi, string? Crc)> _air = []; // what the other radio will send
    private int _bytes;
    private string _shown = "";
    private int _address;
    private bool _writes;
    private byte[] _packet = [];
    private double _took;

    public Sx1276(Sx1276Other other, SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        _other = other;
        _report = text => report($"SX1276 {text}");
        foreach (var (register, value) in new[]
        {
            (OpMode, 0x09), (6, 0x6C), (7, 0x80), (PaConfig, 0x4F), (0x0B, 0x2B), (0x0C, 0x20), (TxBase, 0x80), (Config1, 0x72),
            (Config2, 0x70), (0x1F, 0x64), (Preamble + 1, 8), (Length, 1), (0x23, 0xFF), (0x31, 0xC3), (0x37, 0x0A), (Sync, 0x12),
            (Version, 0x12), (0x4D, 0x84),
        })
        {
            _registers[register] = (byte)value;
        }

        _done = chip.CreateAlarm(Gone);
        _arrives = chip.CreateAlarm(Arrived);
    }

    public string Name => "SX1276";

    private int Mode => _registers[OpMode] & 7;

    /// <summary>The text after = of the option: the other radio's frequency, spreading factor and kHz; null when it is none.</summary>
    public static Sx1276Other? ParseOther(string? text)
    {
        var match = OtherPattern().Match(text ?? "");
        if (!match.Success)
        {
            return null;
        }

        var khz = match.Groups[3].Success ? double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 125;
        return Khz.Any(width => JsText.Round(width) == khz)
            ? new Sx1276Other(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), Spreading(match.Groups[2]), (int)khz)
            : null;

        // a spreading factor too big for a number here is one no radio has: -1, which nothing hears
        static int Spreading(Group group) => !group.Success ? 7
            : int.TryParse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var factor) ? factor : -1;
    }

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode != 0)
        {
            Once($"SPI mode {mode}: the chip takes mode 0");
        }

        if (hertz > 10e6)
        {
            Once($"clock {hertz} Hz, above its 10 MHz");
        }

        if (_bytes++ == 0)
        {
            _address = value & 0x7F;
            _writes = (value & 0x80) != 0;
            return 0;
        }

        var register = _address;
        if (register != Fifo)
        {
            _address = (_address + 1) & 0x7F;
        }

        if (register is >= 0x0D and < 0x40 && (_registers[OpMode] & 0x80) == 0)
        {
            Once($"register {Hex([register])} in FSK mode: not the LoRa register");
            return 0;
        }

        if (register == Fifo)
        {
            if (Mode == 0)
            {
                Once("the FIFO in sleep: not there");
                return 0;
            }

            var at = _registers[AddrPtr];
            _registers[AddrPtr] = (byte)(at + 1);
            if (_writes)
            {
                _fifo[at] = value;
            }

            return _fifo[at];
        }

        if (!_writes)
        {
            return _registers[register];
        }

        Write(register, value);
        return 0;
    }

    public void Deselect() => _bytes = 0;

    // "68 65 6c": at most 16 bytes, and how many more
    private static string Hex(IReadOnlyList<int> bytes) =>
        string.Join(' ', bytes.Take(16).Select(value => JsText.Hex(value))) + (bytes.Count > 16 ? $" and {bytes.Count - 16} more" : "");

    private static string Hex(byte[] bytes) => Hex([.. bytes.Select(value => (int)value)]);

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report(text);
        }
    }

    private void Write(int register, int value)
    {
        if (ReadOnly.Contains(register))
        {
            return;
        }

        if (register == Irq)
        {
            _registers[Irq] &= (byte)~value;
            return;
        }

        if (register != OpMode)
        {
            if (register is 6 or 7 or 8 or Config1 or Config2 or Config3 or Sync && Mode > 1)
            {
                _report($"register {Hex([register])} written while it {(Mode == 3 ? "sends" : "receives")}");
            }

            _registers[register] = (byte)value;
            return;
        }

        var before = Mode;
        if (before != 0)
        {
            value = (value & 0x7F) | (_registers[OpMode] & 0x80);
        }

        _registers[OpMode] = (byte)value;
        if (Mode == before)
        {
            return;
        }

        _done.Cancel();
        if (Mode == 0)
        {
            Array.Clear(_fifo);
        }
        else if (Mode == 3)
        {
            Send();
        }
        else if (Mode == 5)
        {
            Show();
            _registers[RxByteAddr] = _registers[RxBase];
        }
        else if (Mode != 1)
        {
            _report($"mode {Mode} is not modelled");
        }
    }

    private Settings Now()
    {
        var r = _registers;
        var spreading = r[Config2] >> 4;
        var index = r[Config1] >> 4;
        var khz = index < Khz.Length ? Khz[index] : double.NaN;
        var symbol = Math.Pow(2, spreading) / khz; // ms
        return new Settings(((r[6] * 65536) + (r[7] * 256) + r[8]) * 32e6 / Math.Pow(2, 19), spreading, khz, symbol,
            (r[Config1] >> 1) & 7, r[Config1] & 1, (r[Config2] >> 2) & 1, (r[Config3] >> 3) & 1, (r[Preamble] * 256) + r[Preamble + 1]);
    }

    private void Show()
    {
        var s = Now();
        var pa = _registers[PaConfig];
        var text = $"{JsText.Fixed(s.Frequency / 1e6, 3)} MHz, SF{s.Spreading}, " +
            $"{JsText.Number(double.Parse(JsText.Fixed(s.Khz, 1), CultureInfo.InvariantCulture))} kHz, 4/{s.Coding + 4}, " +
            $"sync {_registers[Sync]}, {((pa & 0x80) != 0 ? $"{2 + (pa & 15)} dBm" : "the RFO pin")}, CRC {(s.Crc != 0 ? "on" : "off")}";
        if (text == _shown)
        {
            return;
        }

        _shown = text;
        _report(text);
        if (s.Slow != (s.Symbol > 16 ? 1 : 0))
        {
            _report($"a symbol of {JsText.Fixed(s.Symbol, 1)} ms with the low data rate setting {(s.Slow != 0 ? "on" : "off")}");
        }

        if ((s.Frequency < 525e6) != ((_registers[OpMode] & 8) != 0))
        {
            _report("the wrong band's registers (RegOpMode, LowFrequencyModeOn)");
        }
    }

    // 4.1.1.7: the time of a packet, in ms
    private double Time(int length)
    {
        var s = Now();
        var symbols = 8 + Math.Max(Math.Ceiling((double)((8 * length) - (4 * s.Spreading) + 28 + (16 * s.Crc) - (20 * s.Implicit)) /
            (4 * (s.Spreading - (2 * s.Slow)))) * (s.Coding + 4), 0);
        return (s.Preamble + 4.25 + symbols) * s.Symbol;
    }

    private void Send()
    {
        Show();
        var length = _registers[Length];
        var from = _registers[TxBase];
        _packet = [.. Enumerable.Range(0, length).Select(i => _fifo[(from + i) & 0xFF])];
        _took = Time(length);
        _done.Schedule(_took * 1e6);
    }

    private void Gone()
    {
        _registers[OpMode] = (byte)((_registers[OpMode] & ~7) | 1);
        _registers[Irq] |= 0x08;
        _report($"sent {_packet.Length} bytes in {JsText.Fixed(_took, 3)} ms: {Hex(_packet)}");
        var s = Now();
        var heard = Math.Abs(s.Frequency - _other.Frequency) < s.Khz * 250 && s.Spreading == _other.Spreading &&
            JsText.Round(s.Khz) == _other.Khz && _registers[Sync] == 0x12;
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

        var answer = (Bytes: _packet, Snr: text == "far" ? -6 : 9.5, Rssi: 100, Crc: text == "bad" ? "wrong" : text == "bare" ? null : "right");
        _air.Clear();
        _air.Add(answer);
        if (text == "two")
        {
            _air.Add(answer with { Bytes = [.. _packet, 0x21] });
        }

        _arrives.Schedule((20 + Time(answer.Bytes.Length)) * 1e6);
    }

    private void Arrived()
    {
        var (bytes, snr, rssi, crc) = _air[0];
        _air.RemoveAt(0);
        if (_air.Count > 0)
        {
            _arrives.Schedule((5 + Time(_air[0].Bytes.Length)) * 1e6);
        }

        var r = _registers;
        if (Mode != 5)
        {
            _report($"does not listen: missed {Hex(bytes)}");
            return;
        }

        var at = r[RxByteAddr];
        for (var i = 0; i < bytes.Length; i++)
        {
            _fifo[(at + i) & 0xFF] = bytes[i];
        }

        if ((r[Irq] & 0x40) != 0)
        {
            _report("the packet before was not read");
        }

        r[RxCurrent] = at;
        r[RxByteAddr] = (byte)(at + bytes.Length);
        r[RxBytes] = (byte)bytes.Length;
        r[Snr] = (byte)(sbyte)(snr * 4);
        r[Rssi] = (byte)rssi;
        r[Hop] = (byte)(crc is null ? 0 : 0x40);
        r[Irq] |= (byte)(0x50 | (crc == "wrong" ? 0x20 : 0));
        _report($"received {bytes.Length} bytes at {at}{(crc == "wrong" ? " with a wrong CRC" : crc is null ? " without a CRC" : "")}: " +
            Hex(bytes));
    }

    [GeneratedRegex(@"^(\d{9,10})(?:,(\d+),(\d+))?\z")]
    private static partial Regex OtherPattern();

    /// <summary>What the registers set: the frequency (hertz), the spreading factor, the bandwidth (kHz), a symbol's ms, and the rest.</summary>
    private readonly record struct Settings(double Frequency, int Spreading, double Khz, double Symbol, int Coding, int Implicit, int Crc,
        int Slow, int Preamble);
}
