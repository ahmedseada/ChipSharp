namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Memory chips on an SPI bus besides the W25Q flash (<see cref="W25q"/>): Microchip's 23-series serial SRAMs, the
/// APS6404L SPI PSRAM, SPI FRAMs (Fujitsu's MB85RS, Cypress's FM25) and 25-series EEPROMs (Microchip's 25LC), each as its
/// datasheet describes it and tools/rp2040-sim/devices/spi-memory.mjs models it. Each instruction is the bytes sent while
/// its chip select is low: a read answers byte by byte, and a write (and every other instruction) is carried out when chip
/// select goes high (<see cref="ISpiDevice.Deselect"/>):
/// <code>
/// 23k640, 23k256, 23lc512, 23lc1024   SRAM, 8 KB to 128 KB (DS22100C, DS20005142C): READ 03h, WRITE 02h with a
///                     16-bit address (24-bit on the 23LC1024), RDSR/RDMR 05h, WRSR/WRMR 01h; the mode in bits 7-6: byte
///                     (00, how the 23K parts start: one byte a read or write), page (10, 32 bytes, wrapping), sequential
///                     (01, how the 23LC parts start: on through the array, rolling over at its end)
/// aps6404             PSRAM, 8 MB (APS6404L-3SQR rev. 2.3): Reset Enable 66h then Reset 99h, Read ID 9Fh (three address
///                     bytes, then 0Dh, KGD 5Dh, EID 40h), Read 03h (up to 33 MHz), Fast Read 0Bh (a dummy byte), Write
///                     02h, 24-bit addresses; 1 KB pages, which a burst crosses (linear burst) but should not, and chip
///                     select low for at most tCEM, 8 us, or the chip cannot refresh
/// fm25l04, mb85rs16, mb85rs64, mb85rs256, mb85rs512, mb85rs1m, mb85rs2m, mb85rs4m   FRAM, 512 bytes to 512 KB
///                     (MB85RS64, DS501-00012-7v2-E): WREN 06h, WRDI 04h, RDSR 05h, WRSR 01h, READ 03h, WRITE 02h; the
///                     address in one byte with A8 in the op-code's bit 3 (512 bytes), two (to 64 KB) or three; a WRITE
///                     needs WEL, is stored at once, and clears WEL; BP1-BP0 protect the upper quarter, half or all of
///                     the array
/// 25lc010, 25lc040, 25lc160, 25lc256, 25lc512, 25lc1024   EEPROM, 128 bytes to 128 KB (DS20002131D), pages of 16, 16,
///                     16, 64, 128 and 256 bytes: the FRAM's instructions, and RDSR's WIP (bit 0); a WRITE needs WEL,
///                     stores its bytes within the address's page (wrapping past its end), then runs for 5 ms (tWC; the
///                     datasheet's most is 5 or 6), WIP set and every instruction but RDSR ignored, then clears WEL and
///                     WIP; a write the protection refuses leaves WEL set (the model's choice)
/// </code>
/// What each does is printed with the bus's name before it:
/// <code>
/// SPI0 23LC1024 mode sequential           a mode written
/// SPI0 23LC1024 write 0x01ff00, 128 bytes a write
/// SPI0 23K256 byte mode: a read or write of more than a byte takes the first only
/// SPI0 APS6404L reset                     the reset (66h then 99h)
/// SPI0 APS6404L read crossed a 1 KB page at 0x000400   (write too) a burst across a page
/// SPI0 APS6404L chip select low 9.6 us (40 bytes at 33333333 Hz): longer than tCEM, 8 us
/// SPI0 APS6404L read before the reset    a read or write before the power-up's reset
/// SPI0 APS6404L 12 writes, 14 reads, chip select low 5.8 us at most   at the end of the run
/// SPI0 MB85RS64 write 0x0100, 20 bytes    a write stored (refused: WEL clear, refused: protected)
/// SPI0 25LC256 write 0x0100, 64 bytes     a write stored (wrapped within its page; refused: protected)
/// SPI0 25LC256 status = 08                a status register written
/// SPI0 ... instruction 9fh is not modelled, SPI0 ... ignored: write in progress
/// </code>
/// With a file (--spi 0=mb85rs256@PB2=fram.bin), a memory starts with the file's bytes (the rest zeros) and they are
/// written back to it when the run ends, so that a test can put a volume on it, or read the one the program made, after.
/// </summary>
public static class SpiMemories
{
    private static readonly Dictionary<string, int> Srams = new(StringComparer.Ordinal)
    {
        ["23k640"] = 8192,
        ["23k256"] = 32768,
        ["23lc512"] = 65536,
        ["23lc1024"] = 131072,
    };

    private static readonly Dictionary<string, int> Frams = new(StringComparer.Ordinal)
    {
        ["fm25l04"] = 512,
        ["mb85rs16"] = 2048,
        ["mb85rs64"] = 8192,
        ["mb85rs256"] = 32768,
        ["mb85rs512"] = 65536,
        ["mb85rs1m"] = 131072,
        ["mb85rs2m"] = 262144,
        ["mb85rs4m"] = 524288,
    };

    private static readonly Dictionary<string, (int Size, int Page)> Eeproms = new(StringComparer.Ordinal)
    {
        ["25lc010"] = (128, 16),
        ["25lc040"] = (512, 16),
        ["25lc160"] = (2048, 16),
        ["25lc256"] = (32768, 64),
        ["25lc512"] = (65536, 128),
        ["25lc1024"] = (131072, 256),
    };

    /// <summary>The memories by the names the option takes, in spi-memory.mjs's order.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Srams.Keys, "aps6404", .. Frams.Keys, .. Eeproms.Keys];

    /// <summary>The memory <paramref name="name"/> names, with the chip's time, the bus's report and the file of its bytes (null for none).</summary>
    public static ISpiDevice Make(string name, SimulatedChip chip, Action<string> report, string? file)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Srams.TryGetValue(name, out var size))
        {
            return new Sram23(name.ToUpperInvariant(), size, chip, report, file);
        }

        if (Frams.TryGetValue(name, out size))
        {
            return new Fram(name.ToUpperInvariant(), size, chip, report, file);
        }

        if (Eeproms.TryGetValue(name, out var eeprom))
        {
            return new Eeprom25(name.ToUpperInvariant(), eeprom.Size, eeprom.Page, chip, report, file);
        }

        return name == "aps6404" ? new Aps6404(chip, report, file) : throw new ArgumentException($"no memory '{name}'", nameof(name));
    }

    /// <summary>The address bytes of a memory of a size: one up to 512 bytes, two up to 64 KB, three above.</summary>
    internal static int AddressBytes(int size) => size <= 512 ? 1 : size <= 65536 ? 2 : 3;

    /// <summary>
    /// The address a READ or WRITE names: its bytes after the instruction, with A8 from the instruction's bit 3 on the
    /// 512-byte parts, the bits above the array ignored; a byte not sent counts as 0, as spi-memory.mjs's undefined does.
    /// </summary>
    internal static int AddressOf(IReadOnlyList<byte> bytes, int size)
    {
        var count = AddressBytes(size);
        var address = 0;
        for (var i = 1; i <= count; i++)
        {
            address = (address << 8) | Byte(bytes, i);
        }

        if (size == 512)
        {
            address |= (bytes[0] & 0x08) << 5;
        }

        return address & (size - 1);
    }

    internal static int Byte(IReadOnlyList<byte> bytes, int index) => index < bytes.Count ? bytes[index] : 0;
}

/// <summary>What the memories share: the array and its file, the bytes of this select, the lines said once.</summary>
public abstract class SpiMemory : ISpiDevice
{
    private readonly string? _file;
    private readonly HashSet<string> _said = [];

    protected SpiMemory(string name, int size, SimulatedChip chip, Action<string> report, string? file)
    {
        Name = name;
        Size = size;
        Chip = chip;
        Report = report;
        _file = file;
        Memory = new byte[size];
        if (!string.IsNullOrEmpty(file) && File.Exists(file))
        {
            var bytes = File.ReadAllBytes(file);
            bytes.AsSpan(0, Math.Min(bytes.Length, size)).CopyTo(Memory);
        }
    }

    public string Name { get; }

    /// <summary>The array, for a test to read.</summary>
    public byte[] Memory { get; }

    protected int Size { get; }

    protected SimulatedChip Chip { get; }

    protected Action<string> Report { get; }

    /// <summary>What was sent since chip select went low.</summary>
    protected List<byte> Bytes { get; } = [];

    public abstract byte? Transfer(byte value, int mode, int hertz);

    public abstract void Deselect();

    /// <summary>The run ends: the array back to its file, if it has one.</summary>
    public virtual void Finish()
    {
        if (!string.IsNullOrEmpty(_file))
        {
            File.WriteAllBytes(_file, Memory);
        }
    }

    /// <summary>A line said once.</summary>
    protected void Once(string text)
    {
        if (_said.Add(text))
        {
            Report($"{Name} {text}");
        }
    }

    /// <summary>Chip select high: what was sent, and a new instruction from the next byte on.</summary>
    protected byte[] Take()
    {
        var sent = Bytes.ToArray();
        Bytes.Clear();
        return sent;
    }
}

/// <summary>A 23-series serial SRAM.</summary>
public sealed class Sram23 : SpiMemory
{
    private readonly int _header;
    private readonly bool _hold; // the 23K parts' HOLD bit (0)
    private int _mode;

    public Sram23(string name, int size, SimulatedChip chip, Action<string> report, string? file)
        : base(name, size, chip, report, file)
    {
        _header = 1 + SpiMemories.AddressBytes(size);
        _hold = size <= 32768;
        _mode = size <= 32768 ? 0x00 : 0x40;
    }

    public override byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 20e6)
        {
            Once($"clock {hertz} Hz, above its 20 MHz");
        }

        var index = Bytes.Count;
        Bytes.Add(value);
        var instruction = Bytes[0];
        if (instruction == 0x05 && index >= 1)
        {
            return (byte)_mode;
        }

        if (instruction == 0x03 && index >= _header)
        {
            return Place(SpiMemories.AddressOf(Bytes, Size), index - _header) is { } at ? Memory[at] : (byte)0xFF;
        }

        return 0xFF;
    }

    public override void Deselect()
    {
        var sent = Take();
        if (sent.Length == 0)
        {
            return;
        }

        var instruction = sent[0];
        if (instruction == 0x01 && sent.Length == 2)
        {
            _mode = sent[1] & (_hold ? 0xC1 : 0xC0);
            Report($"{Name} mode {new[] { "byte", "sequential", "page", "reserved" }[_mode >> 6]}");
        }
        else if (instruction == 0x02 && sent.Length > _header)
        {
            var address = SpiMemories.AddressOf(sent, Size);
            for (var index = _header; index < sent.Length; index++)
            {
                if (Place(address, index - _header) is { } at)
                {
                    Memory[at] = sent[index];
                }
            }

            Report($"{Name} write 0x{JsText.Hex(address, Size > 65536 ? 6 : 4)}, {sent.Length - _header} bytes");
        }
        else if (instruction != 0x03 && instruction != 0x05)
        {
            Report($"{Name} instruction {JsText.Hex(instruction)}h is not modelled");
        }

        if (instruction is 0x02 or 0x03 && (_mode & 0xC0) == 0 && sent.Length > _header + 1)
        {
            Once("byte mode: a read or write of more than a byte takes the first only");
        }
    }

    // Where a read's or write's byte goes, by the mode: byte mode the first only, page mode within 32 bytes, sequential
    // mode on, rolling over at the end; null: nowhere.
    private int? Place(int address, int index) => (_mode & 0xC0) switch
    {
        0x00 => index == 0 ? address : null,
        0x80 => (address & ~31) | ((address + index) & 31),
        _ => (address + index) % Size,
    };
}

/// <summary>The APS6404L (ESP-PSRAM64H, LY68L6400) in SPI mode.</summary>
public sealed class Aps6404 : SpiMemory
{
    private const double TcemNanoseconds = 8000;
    private const int Page = 1024;

    private bool _resetEnabled;
    private bool _ready; // the power-up's reset done
    private double _started; // when this instruction's first byte came
    private int _hertz;
    private int _writes;
    private int _reads;
    private double _longest; // the longest chip select low, nanoseconds

    public Aps6404(SimulatedChip chip, Action<string> report, string? file)
        : base("APS6404L", 8 << 20, chip, report, file)
    {
    }

    public override byte? Transfer(byte value, int mode, int hertz)
    {
        var index = Bytes.Count;
        if (index == 0)
        {
            _started = Chip.Nanoseconds;
        }

        if (mode != 0)
        {
            Once($"SPI mode {mode}: the chip takes mode 0");
        }

        _hertz = hertz;
        Bytes.Add(value);
        switch (Bytes[0])
        {
            case 0x9F:
                return index is >= 4 and <= 6 ? new byte[] { 0x0D, 0x5D, 0x40 }[index - 4] : index >= 7 ? (byte)0x00 : (byte)0xFF;
            case 0x03:
                if (_hertz > 33e6)
                {
                    Once($"Read (03h) at {_hertz} Hz, above its 33 MHz");
                }

                return index >= 4 ? Memory[(Address(Bytes) + index - 4) % Size] : (byte)0xFF;
            case 0x0B:
                return index >= 5 ? Memory[(Address(Bytes) + index - 5) % Size] : (byte)0xFF;
            default:
                return 0xFF;
        }
    }

    public override void Deselect()
    {
        var sent = Take();
        if (sent.Length == 0)
        {
            return;
        }

        // chip select's time low: what the simulation took, or the bits at the bus's clock, whichever is longer
        var bus = _hertz > 0 ? sent.Length * 8 * 1e9 / _hertz : 0;
        var low = Math.Max(Chip.Nanoseconds - _started, bus);
        _longest = Math.Max(_longest, low);
        if (low > TcemNanoseconds)
        {
            Report($"{Name} chip select low {JsText.Fixed(low / 1000, 1)} us ({sent.Length} bytes at {_hertz} Hz): longer than " +
                "tCEM, 8 us");
        }

        var instruction = sent[0];
        var resetEnabled = _resetEnabled;
        _resetEnabled = false;
        switch (instruction)
        {
            case 0x66:
                _resetEnabled = sent.Length == 1;
                break;
            case 0x99:
                if (sent.Length == 1 && resetEnabled)
                {
                    _ready = true;
                    Report($"{Name} reset");
                }

                break;
            case 0x9F:
                break;
            case 0x03 or 0x0B:
                var header = instruction == 0x03 ? 4 : 5;
                if (sent.Length > header)
                {
                    _reads++;
                    Check("read", sent, header);
                }

                break;
            case 0x02:
                if (sent.Length > 4)
                {
                    _writes++;
                    Check("write", sent, 4);
                    var address = Address(sent);
                    for (var index = 4; index < sent.Length; index++)
                    {
                        Memory[(address + index - 4) % Size] = sent[index];
                    }
                }

                break;
            default:
                Report($"{Name} instruction {JsText.Hex(instruction)}h is not modelled");
                break;
        }
    }

    public override void Finish()
    {
        base.Finish();
        if (_writes + _reads > 0)
        {
            Report($"{Name} {_writes} writes, {_reads} reads, chip select low {JsText.Fixed(_longest / 1000, 1)} us at most");
        }
    }

    private static int Address(IReadOnlyList<byte> sent) =>
        (SpiMemories.Byte(sent, 1) << 16) | (SpiMemories.Byte(sent, 2) << 8) | SpiMemories.Byte(sent, 3);

    // A read or write before the reset, or across a page.
    private void Check(string what, byte[] sent, int header)
    {
        if (!_ready)
        {
            Once($"{what} before the reset");
        }

        var first = Address(sent);
        var last = first + sent.Length - header - 1;
        if (first / Page != last / Page)
        {
            Report($"{Name} {what} crossed a 1 KB page at 0x{JsText.Hex(((first / Page) + 1) * Page, 6)}");
        }
    }
}

/// <summary>What the FRAMs and the EEPROMs share: WREN, WRDI, RDSR, READ, the status register's WPEN and BP1-BP0, WEL.</summary>
public abstract class Serial25 : SpiMemory
{
    protected Serial25(string name, int size, SimulatedChip chip, Action<string> report, string? file)
        : base(name, size, chip, report, file) => Header = 1 + SpiMemories.AddressBytes(size);

    protected int Header { get; }

    /// <summary>WPEN, BP1, BP0.</summary>
    protected int Status { get; set; }

    protected bool Wel { get; set; }

    /// <summary>The instruction with the 512-byte parts' A8 (bit 3) taken out.</summary>
    protected int Instruction(IReadOnlyList<byte> sent) =>
        Size == 512 && (sent[0] & 0xF7) <= 0x03 ? sent[0] & 0xF7 : sent[0];

    protected byte Read(int index) =>
        index >= Header ? Memory[(SpiMemories.AddressOf(Bytes, Size) + index - Header) % Size] : (byte)0xFF;

    /// <summary>Whether BP1-BP0 protect the address: 01 the upper quarter, 10 the upper half, 11 all.</summary>
    protected bool Protects(int address)
    {
        var bp = (Status >> 2) & 3;
        return bp == 3 || (bp == 2 && address >= Size / 2) || (bp == 1 && address >= Size / 4 * 3);
    }

    protected string Where(int address) => $"0x{JsText.Hex(address, Size > 65536 ? 6 : 4)}";
}

/// <summary>An SPI FRAM: a WRITE is stored as it comes, and clears WEL.</summary>
public sealed class Fram(string name, int size, SimulatedChip chip, Action<string> report, string? file)
    : Serial25(name, size, chip, report, file)
{
    public override byte? Transfer(byte value, int mode, int hertz)
    {
        var index = Bytes.Count;
        Bytes.Add(value);
        if (index == 0)
        {
            return 0xFF;
        }

        return Instruction(Bytes) switch
        {
            0x05 => (byte)(Status | (Wel ? 0x02 : 0)),
            0x03 => Read(index),
            _ => 0xFF,
        };
    }

    public override void Deselect()
    {
        var sent = Take();
        if (sent.Length == 0)
        {
            return;
        }

        switch (Instruction(sent))
        {
            case 0x06:
                Wel = sent.Length == 1 || Wel;
                break;
            case 0x04:
                Wel = sent.Length != 1 && Wel;
                break;
            case 0x01:
                if (sent.Length == 2 && Wel)
                {
                    Status = sent[1] & 0xFC;
                    Report($"{Name} status = {JsText.Hex(Status)}");
                }

                Wel = false;
                break;
            case 0x02:
                if (sent.Length <= Header)
                {
                    break;
                }

                var address = SpiMemories.AddressOf(sent, Size);
                if (!Wel)
                {
                    Report($"{Name} write {Where(address)} refused: WEL clear");
                }
                else if (Protects(address))
                {
                    Report($"{Name} write {Where(address)} refused: protected");
                }
                else
                {
                    for (var index = Header; index < sent.Length; index++)
                    {
                        Memory[(address + index - Header) % Size] = sent[index];
                    }

                    Report($"{Name} write {Where(address)}, {sent.Length - Header} bytes");
                }

                Wel = false; // at chip select's rise after a WRITE, stored or not
                break;
            case 0x03 or 0x05:
                break;
            default:
                Report($"{Name} instruction {JsText.Hex(sent[0])}h is not modelled");
                break;
        }
    }
}

/// <summary>A 25-series EEPROM: a WRITE within its page, then the write cycle.</summary>
public sealed class Eeprom25 : Serial25
{
    private const double TwcNanoseconds = 5e6;

    private readonly int _page;
    private double _busyUntil; // when the write cycle ends (nanoseconds); 0: none runs

    public Eeprom25(string name, int size, int page, SimulatedChip chip, Action<string> report, string? file)
        : base(name, size, chip, report, file) => _page = page;

    public override byte? Transfer(byte value, int mode, int hertz)
    {
        var index = Bytes.Count;
        Bytes.Add(value);
        if (index == 0)
        {
            return 0xFF;
        }

        var instruction = Instruction(Bytes);
        if (instruction == 0x05)
        {
            var busy = Busy(); // first: a write cycle that has ended clears WEL
            return (byte)(Status | (Wel ? 0x02 : 0) | (busy ? 0x01 : 0));
        }

        return instruction == 0x03 && !Busy() ? Read(index) : (byte)0xFF;
    }

    public override void Deselect()
    {
        var sent = Take();
        if (sent.Length == 0)
        {
            return;
        }

        var instruction = Instruction(sent);
        if (Busy())
        {
            if (instruction != 0x05)
            {
                Report($"{Name} instruction {JsText.Hex(sent[0])}h ignored: write in progress");
            }

            return;
        }

        switch (instruction)
        {
            case 0x06:
                Wel = sent.Length == 1 || Wel;
                break;
            case 0x04:
                Wel = sent.Length != 1 && Wel;
                break;
            case 0x01:
                if (sent.Length == 2 && Wel)
                {
                    Status = sent[1] & 0x8C;
                    Report($"{Name} status = {JsText.Hex(Status)}");
                    _busyUntil = Chip.Nanoseconds + TwcNanoseconds;
                }

                break;
            case 0x02:
                if (sent.Length <= Header || !Wel)
                {
                    break;
                }

                var address = SpiMemories.AddressOf(sent, Size);
                if (Protects(address))
                {
                    Report($"{Name} write {Where(address)} refused: protected");
                    break;
                }

                // within the page: past its end the address wraps to the page's start
                var start = address & ~(_page - 1);
                var count = sent.Length - Header;
                for (var index = 0; index < count; index++)
                {
                    Memory[start + ((address + index) & (_page - 1))] = sent[Header + index];
                }

                var wrapped = (address & (_page - 1)) + count > _page ? " (wrapped within its page)" : "";
                Report($"{Name} write {Where(address)}, {count} bytes{wrapped}");
                _busyUntil = Chip.Nanoseconds + TwcNanoseconds;
                break;
            case 0x03 or 0x05:
                break;
            default:
                Report($"{Name} instruction {JsText.Hex(sent[0])}h is not modelled");
                break;
        }
    }

    private bool Busy()
    {
        if (_busyUntil != 0 && Chip.Nanoseconds >= _busyUntil)
        {
            _busyUntil = 0;
            Wel = false;
        }

        return _busyUntil != 0;
    }
}
