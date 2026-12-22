namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A Winbond W25Q serial NOR flash on an SPI bus, the W25Q16JV to the W25Q128JV (2 to 16 MB, 3-byte addresses), as their
/// datasheets describe it (W25Q16JV rev. H, W25Q32JV rev. G, W25Q64JV rev. J, W25Q128JV rev. F; the sections are the
/// W25Q128JV's) and tools/rp2040-sim/devices/w25q.mjs models it. Each instruction is the bytes sent while its chip select
/// is low, and is carried out when chip select goes high (<see cref="Deselect"/>), as the chip runs a program, an erase
/// or a status write only then (8.2.13 to 8.2.18):
/// <code>
/// 9Fh JEDEC ID        EFh, 40h, then the capacity: 15h (W25Q16) to 18h (W25Q128) (8.1.1)
/// 03h Read Data       three address bytes, then the bytes from there on (8.2.6)
/// 0Bh Fast Read       three address bytes, a dummy byte, then the bytes (8.2.7)
/// 02h Page Program    three address bytes and 1 to 256 bytes: bits from 1 to 0 only, the address wrapping to the
///                     page's start past its end, and past 256 bytes the last 256 sent (8.2.13)
/// 20h, 52h, D8h       Sector (4 KB), Block (32 KB), Block (64 KB) Erase of the one that holds the address: to FFh
/// C7h, 60h            Chip Erase
/// 06h, 04h            Write Enable, Write Disable: WEL (Status Register-1 bit 1)
/// 05h, 35h, 15h       Read Status Register-1, -2, -3, repeated for as long as chip select stays low
/// 01h, 31h, 11h       Write Status Register-1 (and -2, with a second byte), -2, -3: non-volatile
/// B9h, ABh            Power-down (then all but ABh ignored), Release Power-down (with 3 dummy bytes, the ID: 14h to 17h)
/// </code>
/// A program, an erase and a status write need WEL; each then runs for the datasheet's typical time (9.6: tPP 0.4 ms,
/// tSE 45 ms, tBE1 120 ms, tBE2 150 ms, tW 10 ms, tCE 5 s for each 2 MB) on the simulation's clock, with BUSY (bit 0) set
/// and every instruction but a status read ignored, then clears WEL. Status Register-1 holds SRP, SEC, TB and BP2-BP0; -2
/// SUS, CMP, LB3-LB1 (one-time: set, they stay set), QE (fixed at 1, as on the IQ and JQ parts) and SRL; -3 DRV1, DRV0
/// (25 % from the start) and WPS. /WP is high (the modules pull it up), so SRP locks nothing; SRL does. Protection:
/// BP2-BP0 111 with CMP 0, or 000 with CMP 1, protect all the array, 000 with CMP 0 or 111 with CMP 1 none of it (the
/// protection tables); a program or erase of a protected area is not carried out and leaves WEL set (the datasheets do not
/// say what WEL does then: the model's choice). Another BP setting is said once and taken as none.
/// <para>
/// What it does is printed with the bus's name before it:
/// <code>
/// SPI0 W25Q32 erase sector 0x001000          an erase (sector, block32, block64, chip) carried out
/// SPI0 W25Q32 program 0x001000, 256 bytes    a page program carried out
/// SPI0 W25Q32 status 1 = 1c                  a status register written
/// SPI0 W25Q32 program 0x000100 refused: protected   a program or erase the protection refused
/// SPI0 W25Q32 power-down, SPI0 W25Q32 released     power-down and its release
/// </code>
/// With a file (--spi 0=w25q32@PB2=flash.bin), the array starts with the file's bytes (the rest FFh) and is written back to
/// it when the run ends, so that a test can put a volume on it and read it after.
/// </para>
/// </summary>
public sealed class W25q : ISpiDevice
{
    // the typical times, in nanoseconds
    private const double Ms = 1e6, ProgramNanoseconds = 0.4 * Ms, StatusNanoseconds = 10 * Ms;

    private static readonly Dictionary<int, string> Names = new()
    {
        [0x15] = "W25Q16",
        [0x16] = "W25Q32",
        [0x17] = "W25Q64",
        [0x18] = "W25Q128",
    };

    private static readonly Dictionary<int, (int Size, double Nanoseconds, string Kind)> Erases = new()
    {
        [0x20] = (4096, 45 * Ms, "sector"),
        [0x52] = (32768, 120 * Ms, "block32"),
        [0xD8] = (65536, 150 * Ms, "block64"),
    };

    private readonly int _capacity;
    private readonly int _size;
    private readonly string? _file;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly byte[] _memory;
    private readonly List<byte> _bytes = []; // what was sent since chip select went low
    private int _status1; // SRP, SEC, TB, BP2-BP0
    private int _status2 = 0x02; // QE
    private int _status3 = 0x60; // DRV1, DRV0: 25 %
    private bool _wel;
    private double _busyUntil; // when the program, erase or status write that runs ends (nanoseconds); 0: none runs
    private bool _poweredDown;
    private bool _warned;

    /// <summary>The capacity byte of a device the option names: w25q16 to w25q128.</summary>
    public static IReadOnlyDictionary<string, int> Devices { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["w25q16"] = 0x15,
        ["w25q32"] = 0x16,
        ["w25q64"] = 0x17,
        ["w25q128"] = 0x18,
    };

    public W25q(int capacity, string? file, SimulatedChip chip, Action<string> report)
    {
        Name = Names[capacity];
        _capacity = capacity;
        _size = 1 << capacity;
        _file = file;
        _chip = chip;
        _report = report;
        _memory = new byte[_size];
        Array.Fill(_memory, (byte)0xFF);
        if (!string.IsNullOrEmpty(file) && File.Exists(file))
        {
            var bytes = File.ReadAllBytes(file);
            bytes.AsSpan(0, Math.Min(bytes.Length, _size)).CopyTo(_memory);
        }
    }

    public string Name { get; }

    /// <summary>The array, for a test to read.</summary>
    public byte[] Memory => _memory;

    /// <summary>One byte from the bus while chip select is low; the byte the chip sends back meanwhile.</summary>
    public byte? Transfer(byte value, int mode, int hertz)
    {
        Settle();
        var index = _bytes.Count;
        _bytes.Add(value);
        if (index == 0 || _poweredDown)
        {
            return 0xFF;
        }

        var instruction = _bytes[0];
        if (Busy() && instruction is not (0x05 or 0x35 or 0x15))
        {
            return 0xFF;
        }

        return instruction switch
        {
            0x9F => index <= 3 ? new[] { (byte)0xEF, (byte)0x40, (byte)_capacity }[index - 1] : (byte)0xFF,
            0x05 => (byte)(_status1 | (_wel ? 0x02 : 0) | (Busy() ? 0x01 : 0)),
            0x35 => (byte)_status2,
            0x15 => (byte)_status3,
            0x03 => index >= 4 ? _memory[(Address(_bytes) + index - 4) % _size] : (byte)0xFF,
            0x0B => index >= 5 ? _memory[(Address(_bytes) + index - 5) % _size] : (byte)0xFF,
            0xAB => index >= 4 ? (byte)(_capacity - 1) : (byte)0xFF,
            _ => 0xFF,
        };
    }

    /// <summary>Chip select high: the instruction sent is carried out.</summary>
    public void Deselect()
    {
        var sent = _bytes.ToArray();
        _bytes.Clear();
        Settle();
        if (sent.Length == 0)
        {
            return;
        }

        var instruction = sent[0];
        if (_poweredDown)
        {
            if (instruction == 0xAB)
            {
                _poweredDown = false;
                _report($"{Name} released");
            }

            return;
        }

        if (Busy())
        {
            return;
        }

        switch (instruction)
        {
            case 0x06:
                _wel = sent.Length == 1 || _wel;
                break;
            case 0x04:
                _wel = sent.Length != 1 && _wel;
                break;
            case 0x01 or 0x31 or 0x11:
                WriteStatus(instruction, sent);
                break;
            case 0x02:
                Program(sent);
                break;
            case 0x20 or 0x52 or 0xD8:
                if (sent.Length == 4 && _wel)
                {
                    var (size, nanoseconds, kind) = Erases[instruction];
                    var start = Address(sent) & ~(size - 1);
                    Erase(start, size, nanoseconds, $"erase {kind} 0x{JsText.Hex(start, 6)}");
                }

                break;
            case 0xC7 or 0x60:
                if (sent.Length == 1 && _wel)
                {
                    Erase(0, _size, 5000 * Ms * (_size >> 21), "erase chip");
                }

                break;
            case 0xB9:
                if (sent.Length == 1)
                {
                    _poweredDown = true;
                    _report($"{Name} power-down");
                }

                break;
            case 0x9F or 0x05 or 0x35 or 0x15 or 0x03 or 0x0B or 0xAB:
                break;
            default:
                _report($"{Name} instruction {JsText.Hex(instruction)}h is not modelled");
                break;
        }
    }

    /// <summary>The run ends: the array back to its file, if it has one.</summary>
    public void Finish()
    {
        if (!string.IsNullOrEmpty(_file))
        {
            File.WriteAllBytes(_file, _memory);
        }
    }

    // The address in a sent instruction's bytes 1 to 3; a byte not sent counts as 0, as w25q.mjs's undefined does.
    private static int Address(IReadOnlyList<byte> sent) =>
        (Byte(sent, 1) << 16) | (Byte(sent, 2) << 8) | Byte(sent, 3);

    private static int Byte(IReadOnlyList<byte> sent, int index) => index < sent.Count ? sent[index] : 0;

    private bool Busy() => _busyUntil != 0;

    // A program, erase or status write whose time has passed is over: BUSY and WEL clear.
    private void Settle()
    {
        if (_busyUntil != 0 && _chip.Nanoseconds >= _busyUntil)
        {
            _busyUntil = 0;
            _wel = false;
        }
    }

    private void Run(double nanoseconds) => _busyUntil = _chip.Nanoseconds + nanoseconds;

    // Whether the whole array is protected (BP2-BP0 and CMP); the settings between, which the model does not have, are
    // said once and taken as none.
    private bool Protected()
    {
        var bp = (_status1 >> 2) & 7;
        var cmp = (_status2 & 0x40) != 0;
        if (bp != 0 && bp != 7)
        {
            if (!_warned)
            {
                _report($"{Name} protection BP {Convert.ToString(bp, 2).PadLeft(3, '0')} is not modelled: taken as none");
                _warned = true;
            }

            return false;
        }

        return (bp == 7) != cmp;
    }

    private bool Refused(string what)
    {
        if (!Protected())
        {
            return false;
        }

        _report($"{Name} {what} refused: protected");
        return true;
    }

    private void Program(byte[] sent)
    {
        if (sent.Length < 5 || !_wel)
        {
            return;
        }

        var address = Address(sent);
        if (Refused($"program 0x{JsText.Hex(address, 6)}"))
        {
            return;
        }

        // the page's buffer: each byte at its place in the page, wrapping, the last sent at a place kept
        var page = address & ~0xFF;
        var data = new Dictionary<int, byte>();
        var order = new List<int>();
        for (var index = 4; index < sent.Length; index++)
        {
            var offset = (address + index - 4) & 0xFF;
            if (data.TryAdd(offset, sent[index]))
            {
                order.Add(offset);
            }
            else
            {
                data[offset] = sent[index];
            }
        }

        foreach (var offset in order)
        {
            _memory[page + offset] &= data[offset];
        }

        _report($"{Name} program 0x{JsText.Hex(address, 6)}, {sent.Length - 4} bytes");
        Run(ProgramNanoseconds);
    }

    private void Erase(int start, int size, double nanoseconds, string what)
    {
        if (Refused(what))
        {
            return;
        }

        _memory.AsSpan(start, size).Fill(0xFF);
        _report($"{Name} {what}");
        Run(nanoseconds);
    }

    private void WriteStatus(int instruction, byte[] sent)
    {
        if (sent.Length < 2 || sent.Length > (instruction == 0x01 ? 3 : 2) || !_wel || (_status2 & 0x01) != 0)
        {
            return;
        }

        if (instruction == 0x01)
        {
            _status1 = sent[1] & 0xFC;
            _report($"{Name} status 1 = {JsText.Hex(_status1)}");
        }

        // Status Register-2: 31h's byte, or 01h's second; CMP and SRL as written, LB3-LB1 set for good, QE fixed at 1
        int? two = instruction == 0x31 ? sent[1] : instruction == 0x01 && sent.Length == 3 ? sent[2] : null;
        if (two is { } written)
        {
            var locks = written & ~_status2 & 0x39;
            _status2 = (_status2 & 0x38) | (written & 0x79) | 0x02;
            _report($"{Name} status 2 = {JsText.Hex(_status2)}" + (locks != 0 ? $" (set for good: {JsText.Hex(locks)})" : ""));
        }

        if (instruction == 0x11)
        {
            _status3 = sent[1] & 0x64;
            _report($"{Name} status 3 = {JsText.Hex(_status3)}");
        }

        Run(StatusNanoseconds);
    }
}
