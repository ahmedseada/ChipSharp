using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An 8 MB serial PSRAM on an SPI bus, as sold under three names: AP Memory's APS6404L, Espressif's ESP-PSRAM64H and
/// Lyontek's LY68L6400 (the 2 MB and 4 MB parts of the same family too, by what their ID says). RAM a program reads and
/// writes by address, with no erase and no wear; what it holds goes when the power goes. <see cref="Spi.Open"/> the bus
/// (mode 0), make one with its chip select and the bus's clock, <see cref="Open"/> it, then read and write:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 33_000_000, mode: 0);
/// var ram = new Aps6404(bus: 0, cs: 17, frequency: 33_000_000);   // the clock given to Spi.Open
/// Bytes64 line = default;
/// if (ram.Open())                                                  // ram.Size: 8_388_608
/// {
///     ram.Write(7_340_032, line);                                // 7 MB in
///     ram.Read(7_340_032, line);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Not memory-mapped: on these chips the PSRAM sits on an ordinary SPI bus, outside the processor's address space, so it
/// is not heap and no C# object or array lives there (the PSRAM an ESP32 board has on its flash's bus, which the cache
/// maps, is that board's heap, which the runtime sets up: not this). A program keeps its big buffers or tables there and
/// copies the part it needs in and out through a span on the stack, as <see cref="Read"/> and <see cref="Write"/> do.
/// </para>
/// <para>
/// The chip as AP Memory's APS6404L-3SQR datasheet (rev. 2.3) has it, the LY68L6400's (rev. 1.2) the same: in SPI mode
/// (8.5) Read 03h (up to 33 MHz) and Fast Read 0Bh (a dummy byte after the address; up to 133 MHz, 84 MHz across a
/// page), Write 02h, each with a 3-byte address, high byte first; Reset Enable 66h then Reset 99h (12), which also ends
/// the chip's own start after power-up (7); Read ID 9Fh, three address bytes then the maker (0Dh for AP Memory), the
/// Known Good Die byte (5Dh: passed; 55h: failed, Table 4) and the first byte of the EID, whose bits 7 to 5 say the size
/// (0, 1, 2: 2, 4, 8 MB), as ESP-IDF's driver reads them (esp_quad_psram_defs_ap.h, with its 64 Mbit trial part whose
/// byte is 26h). <see cref="Open"/> resets it, then reads the ID (again when the first does not say 5Dh, as ESP-IDF does
/// for the 2 MB part): false for any other KGD or size, which is also what no chip gives (the bus reads all low or high).
/// </para>
/// <para>
/// Two limits on each transfer. Pages (8.2): a burst may cross a 1 KB page (512 bytes on the 2 MB part, ESP-IDF's
/// setting) only once, and then at 84 MHz at most: the driver splits every read and write at the pages, so none crosses.
/// And chip select (8.6, 14.6): the chip refreshes its cells only while chip select is high, so it must go high again
/// within tCEM, 8 us (4 us on the extended-temperature parts), or the memory fails. The time chip select is low is the
/// bus's and the processor's: its SPI code takes time for each byte too, and the chip select's pin writes. So the driver
/// takes the bus's clock, <c>frequency</c>, and sends no more in one transfer than takes 4 us at that clock, and 16
/// bytes at most (<see cref="Burst"/>): 16 bytes from 32 MHz on (the instruction and address, then 12 of data), 8 at
/// 16 MHz. The other half of tCEM is the processor's: in the simulated RP2040 a transfer of 24 bytes kept chip select
/// low 8.2 us at 31.25 MHz, where the bus alone takes 6.1; one of 16 bytes, 5.6 us. Above 33 MHz it reads with Fast
/// Read. Give it the clock the bus really runs at, never a higher one.
/// Below 10 MHz the shortest transfer, the instruction, the address and one byte, already takes longer than 4 us at the
/// bus, and below 5 MHz longer than tCEM; and a processor much slower than the RP2040 (the AVRs, the CH32V003, the
/// STM8) needs more than tCEM for those 5 bytes whatever the clock: the PSRAM is for the fast chips. Read ID is a 33 MHz
/// instruction on the APS6404L: open the bus at 33 MHz or less for <see cref="Open"/> (then faster, with
/// <see cref="Spi.Open"/> again, if wanted).
/// </para>
/// <para>
/// A struct of 12 bytes (the bus and the chip select, the ID, the transfer's length) and no heap. A transfer goes through
/// the stack (16 bytes of it). Nothing allocates and nothing stops the program: before <see cref="Open"/>, in
/// one made with <c>default</c>, for an address or a length outside the memory or an empty span, the methods say false
/// and send nothing. Nothing waits but a microsecond in <see cref="Open"/>. A 2.7 to 3.6 V chip: on a 5 V board it needs
/// a level shifter on SCK, MOSI and CS.
/// </para>
/// <para>
/// How it is tested so far: the logic is <see cref="Aps6404Core{TDevice}"/>, which runs on .NET too, and PC unit tests
/// drive it against a model of the chip in the test project (the reset, the ID of each size, no chip, a failed die, Read
/// and Fast Read, Write, pages that a burst must not cross, chip select low for no longer than the clock allows): reads
/// and writes at any address and length, split at the pages and at the burst, at several clocks. A PC test checks and
/// lowers it in a program as <c>chipsharp check</c> and <c>build</c> do, for the Uno (no heap). And end to end in the
/// simulators against their model of the chip (tools/rp2040-sim/devices/spi-memory.mjs, which says when a transfer
/// crosses a page or holds chip select low longer than tCEM at the bus's clock). A board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>): ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. On .NET itself making one reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; <see cref="SizeOf"/> and <see cref="Burst"/> run.
/// </para>
/// </remarks>
public struct Aps6404
{
    private Aps6404Core<SpiDevice> _core;

    /// <summary>
    /// The PSRAM on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up at
    /// <paramref name="frequency"/> hertz (the same number: the driver keeps each transfer within the chip's tCEM at that
    /// clock), its chip select on <paramref name="cs"/> (made an output, high): nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Aps6404(int bus, int cs, int frequency) =>
        _core = new Aps6404Core<SpiDevice>(new SpiDevice(bus, cs), frequency);

    /// <summary>
    /// What Read ID said, the maker, the Known Good Die byte and the EID's first byte: 0x0D5D40 for example; 0 before
    /// <see cref="Open"/> succeeded.
    /// </summary>
    public readonly int Id => _core.Id;

    /// <summary>The chip's bytes, from its ID: 8_388_608 for the APS6404L (2 or 4 MB for the smaller parts); 0 before <see cref="Open"/>.</summary>
    public readonly int Size => _core.Size;

    /// <summary>
    /// Resets the chip (66h, 99h) and reads its ID: true when it says Known Good Die and a size of 2, 4 or 8 MB, and the
    /// other methods reach it; false when nothing answered. Read ID runs at up to 33 MHz.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>
    /// Fills <paramref name="data"/> from <paramref name="address"/> on, a transfer per burst (16 bytes at most, 12 of
    /// them data), none across a page. True
    /// when it did; false for an empty span or one past the chip's end, and before <see cref="Open"/>.
    /// </summary>
    public bool Read(int address, Span<byte> data) => _core.Read(address, data);

    /// <summary>
    /// Writes <paramref name="data"/> from <paramref name="address"/> on, a transfer per burst, none across a page, with
    /// no wait. True when it sent it all; false for an empty span or one past the chip's end, and before <see cref="Open"/>.
    /// </summary>
    public bool Write(int address, params ReadOnlySpan<byte> data) => _core.Write(address, data);

    /// <summary>
    /// The bytes of a chip whose Read ID said <paramref name="id"/> (maker, KGD, the EID's first byte): 0 unless the KGD
    /// byte is 0x5D; then 8 MB for an EID byte of 0x26, else by its bits 7 to 5: 2 MB for 0, 4 MB for 1, 8 MB for 2, 0
    /// for another.
    /// </summary>
    public static int SizeOf(int id)
    {
        if ((id >> 8 & 0xFF) != 0x5D)
        {
            return 0;
        }

        var eid = id & 0xFF;
        var density = eid >> 5;
        return eid == 0x26 ? 8 << 20 : density <= 2 ? 2 << 20 << density : 0;
    }

    /// <summary>
    /// The most bytes one transfer sends at <paramref name="frequency"/> hertz, the instruction and address included: as
    /// many as take 4 us at that clock (half of tCEM; the other half for the processor's own time), and 16 at most: 16
    /// from 32 MHz on, 8 at 16 MHz, 4 at 8 MHz; 0 below 2 MHz.
    /// </summary>
    public static int Burst(int frequency)
    {
        // 4 us at f hertz is f * 4 / 8 / 1_000_000 bytes: a byte a 2 MHz
        var bytes = frequency / 2_000_000;
        return bytes > Most ? Most : bytes < 0 ? 0 : bytes;
    }

    /// <summary>The most bytes of one transfer, whatever the clock: the processor's time for each byte counts too.</summary>
    internal const int Most = 16;
}

/// <summary>
/// The logic of <see cref="Aps6404"/> over any <see cref="ISpiDevice"/>: its instructions, the ID, the splits at the
/// pages and at the burst. <see cref="Aps6404"/> runs it over a <see cref="SpiDevice"/>; a test on .NET runs it over a fake
/// chip. Its members do what <see cref="Aps6404"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device, the ID and the transfer's length; ChipSharp compiles it for each device type as a template,
/// with no heap and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Aps6404Core<TDevice> where TDevice : struct, ISpiDevice
{
    // the instructions in SPI mode (8.5)
    private const int ReadData = 0x03;
    private const int FastReadData = 0x0B;
    private const int WriteData = 0x02;
    private const int ResetEnable = 0x66;
    private const int Reset = 0x99;
    private const int ReadId = 0x9F;

    private const int Frame = Aps6404.Most;        // the most bytes of one transfer: Burst's ceiling
    private const int ReadLimit = 33_000_000;      // Read 03h's and Read ID's highest clock

    private TDevice _device;
    private int _id;                               // what Read ID said; 0 until Open succeeded
    private readonly byte _burst;                  // the bytes of a transfer, instruction and address included
    private readonly bool _fast;                   // Fast Read (0Bh) for the reads, above 33 MHz

    /// <summary>The logic over <paramref name="device"/>, whose bus runs at <paramref name="frequency"/> hertz: nothing is sent until <see cref="Open"/>.</summary>
    public Aps6404Core(TDevice device, int frequency)
    {
        _device = device;
        _id = 0;
        _burst = (byte)Aps6404.Burst(frequency);
        _fast = frequency > ReadLimit;
    }

    /// <inheritdoc cref="Aps6404.Id"/>
    public readonly int Id => _id;

    /// <inheritdoc cref="Aps6404.Size"/>
    public readonly int Size => Aps6404.SizeOf(_id);

    /// <inheritdoc cref="Aps6404.Open"/>
    public bool Open()
    {
        _id = 0;
        Command(ResetEnable);
        Command(Reset);
        _device.Wait(1);                           // tRST: 50 ns before the next instruction

        var id = Identify();
        if (Aps6404.SizeOf(id) == 0)
        {
            id = Identify();
        }

        if (Aps6404.SizeOf(id) == 0)
        {
            return false;
        }

        _id = id;
        return true;
    }

    /// <inheritdoc cref="Aps6404.Read"/>
    public bool Read(int address, Span<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        var header = _fast ? 5 : 4;
        Span<byte> frame = stackalloc byte[Frame];
        for (var next = 0; next < data.Length;)
        {
            var at = address + next;
            var count = Count(at, data.Length - next, header);
            Header(_fast ? FastReadData : ReadData, at, frame);
            frame.Slice(4, header - 4 + count).Clear();
            _device.Transfer(frame.Slice(0, header + count));
            frame.Slice(header, count).CopyTo(data.Slice(next));
            next += count;
        }

        return true;
    }

    /// <inheritdoc cref="Aps6404.Write"/>
    public bool Write(int address, params ReadOnlySpan<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[Frame];
        for (var next = 0; next < data.Length;)
        {
            var at = address + next;
            var count = Count(at, data.Length - next, 4);
            Header(WriteData, at, frame);
            data.Slice(next, count).CopyTo(frame.Slice(4));
            _device.Transfer(frame.Slice(0, 4 + count));
            next += count;
        }

        return true;
    }

    /// <summary>
    /// How many of <paramref name="remaining"/> bytes from <paramref name="address"/> one transfer takes, after a header of
    /// <paramref name="header"/> bytes: up to the page's end, no more than the burst allows, and one at least.
    /// </summary>
    private readonly int Count(int address, int remaining, int header)
    {
        var page = Size == 2 << 20 ? 512 : 1024;
        var room = page - (address & (page - 1));
        var count = remaining < room ? remaining : room;
        var burst = _burst - header;
        if (burst < 1)
        {
            burst = 1;
        }

        return count < burst ? count : burst;
    }

    /// <summary>Read ID: the instruction, three address bytes, then the maker, the KGD byte and the EID's first byte.</summary>
    private int Identify()
    {
        Span<byte> bytes = stackalloc byte[7];
        bytes.Clear();
        bytes[0] = ReadId;
        _device.Transfer(bytes);
        return bytes[4] << 16 | bytes[5] << 8 | bytes[6];
    }

    /// <summary>An instruction of one byte alone.</summary>
    private void Command(int instruction)
    {
        Span<byte> bytes = stackalloc byte[1];
        bytes[0] = (byte)instruction;
        _device.Transfer(bytes);
    }

    /// <summary>Whether <paramref name="length"/> bytes (at least one) from <paramref name="address"/> are in the chip, which is open.</summary>
    private readonly bool Fits(int address, int length) => _id != 0 && address >= 0 && length > 0 && length <= Size - address;

    /// <summary>The instruction and the 3-byte address, high byte first, in the first four bytes of <paramref name="frame"/>.</summary>
    private static void Header(int instruction, int address, Span<byte> frame)
    {
        frame[0] = (byte)instruction;
        frame[1] = (byte)(address >> 16);
        frame[2] = (byte)(address >> 8);
        frame[3] = (byte)address;
    }
}
