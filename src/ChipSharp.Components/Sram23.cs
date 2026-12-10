using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Microchip 23-series serial SRAM on an SPI bus: the 23K640 (8 KB), 23K256 and 23A256 (32 KB), 23LC512 (64 KB) and
/// 23LC1024, 23A1024 and 23LCV1024 (128 KB). RAM a program reads and writes by address, as fast as the bus goes, with no
/// erase, no pages and no wear; what it holds goes when the power goes (but on the 23LCV1024 with its battery). Give its
/// size; <see cref="Spi.Open"/> the bus (mode 0 or 3, up to 20 MHz), then <see cref="Open"/> it:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 16_000_000, mode: 0);
/// var ram = new Sram23(bus: 0, cs: 17, size: 131_072);     // a 23LC1024
/// Span&lt;byte&gt; line = stackalloc byte[64];
/// if (ram.Open())
/// {
///     ram.Write(0x1F000, line);                            // any address, any length that fits
///     ram.Read(0x1F000, line);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Not memory-mapped: the chip is not in the processor's address space, so it is not heap and no C# object or array
/// lives there. A program keeps its big buffers or tables there (a frame, a log, a lookup table) and copies the part it
/// needs in and out through a span on the stack, as <see cref="Read"/> and <see cref="Write"/> do.
/// </para>
/// <para>
/// The chip as Microchip's datasheets have it (23A256/23K256, DS22100C; 23A1024/23LC1024, DS20005142C): the instructions
/// (Table 2-1) READ 03h and WRITE 02h, each followed by the address, high byte first, then the data, and RDSR 05h and
/// WRSR 01h, which read and write the STATUS register (the MODE register of the 23LC1024). Up to 64 KB the address is
/// two bytes, the 128 KB parts take three. The register's bits 7 and 6 say how a read or write goes on past its first
/// byte (2.2): byte mode (00) stops there, page mode (10) wraps within 32 bytes, sequential mode (01) goes on through the
/// whole array, rolling over at its end. The 23K256 starts in byte mode, the 23LC1024 in sequential mode (Table 2-2 and
/// 2.5 of each): <see cref="Open"/> writes 40h, sequential mode, and reads the register back (its bits 7 and 6 only: the
/// others are reserved, and on the 23K256 bit 0 is HOLD, which 40h leaves enabled, so its HOLD pin must be high, as for
/// the 23LC1024, whose HOLD has no bit). False when they do not read back as 01: no chip (the bus reads all low or all
/// high), or one that is not a 23-series SRAM.
/// </para>
/// <para>
/// A struct of 12 bytes (the bus and the chip select, the size and whether it is open) and no heap. A read or a write
/// moves 128 bytes at a time through the stack (132 bytes of it, the instruction and the address with them), so a long
/// one is a transfer per 128 bytes, chip select high between them, which the chip does not mind. Nothing allocates and
/// nothing stops the program: before <see cref="Open"/>, in one made with <c>default</c>, for a size that is not one of
/// the list, an address or a length outside the memory or an empty span, the methods say false and send nothing.
/// Nothing waits. Supply 2.7 to 3.6 V for the 23K256, 2.5 to 5.5 V for the 23LC1024 (so on the Uno directly), 1.7 to
/// 1.95 V for the 23A256 and 1.7 to 2.2 V for the 23A1024.
/// </para>
/// <para>
/// How it is tested so far: the logic is <see cref="Sram23Core{TDevice}"/>, which runs on .NET too, and PC unit tests
/// drive it against a model of the chips in the test project (the instructions, the three modes, the byte mode the
/// 23K256 starts in, the address of two or three bytes): every size, no chip, reads and writes at any address and length,
/// 128 bytes a transfer. A PC test checks and lowers it in a program as <c>chipsharp check</c> and <c>build</c> do, for
/// the Uno (no heap). And end to end in the simulators against their model of the chips (tools/rp2040-sim/devices/
/// spi-memory.mjs). A board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/> and <see cref="Pin.Write"/>): ChipSharp compiles
/// what a program calls of it with the program, and nothing of it into one that does not. On .NET itself making one
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Sram23
{
    private Sram23Core<SpiDevice> _core;

    /// <summary>
    /// A 23-series SRAM of <paramref name="size"/> bytes (8192, 32768, 65536 or 131072) on the SPI <paramref name="bus"/>,
    /// which <see cref="Spi.Open"/> has set up, its chip select on <paramref name="cs"/> (made an output, high): nothing
    /// is sent until <see cref="Open"/>.
    /// </summary>
    public Sram23(int bus, int cs, int size) => _core = new Sram23Core<SpiDevice>(new SpiDevice(bus, cs), size);

    /// <summary>The memory's bytes, as given; 0 for a size that is not one of a 23-series SRAM, or one made with <c>default</c>.</summary>
    public readonly int Size => _core.Size;

    /// <summary>
    /// Puts the chip in sequential mode (a read or write goes on through the whole array) and reads that back: true when
    /// it did, and the other methods reach it; false when nothing answered or the size given is not one of the list.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>
    /// Fills <paramref name="data"/> from <paramref name="address"/> on, 128 bytes a transfer. True when it did; false
    /// for an empty span or one past the memory's end, and before <see cref="Open"/>.
    /// </summary>
    public bool Read(int address, Span<byte> data) => _core.Read(address, data);

    /// <summary>
    /// Writes <paramref name="data"/> from <paramref name="address"/> on, 128 bytes a transfer, with no wait. True when it
    /// sent it all; false for an empty span or one past the memory's end, and before <see cref="Open"/>.
    /// </summary>
    public bool Write(int address, ReadOnlySpan<byte> data) => _core.Write(address, data);

    /// <summary>
    /// The size of a 23-series SRAM, as given: <paramref name="size"/> when it is 8192 (23K640), 32768 (23K256, 23A256),
    /// 65536 (23LC512) or 131072 (23LC1024, 23A1024, 23LCV1024); 0 for any other.
    /// </summary>
    public static int SizeOf(int size) => size is 8192 or 32768 or 65536 or 131072 ? size : 0;
}

/// <summary>
/// The logic of <see cref="Sram23"/> over any <see cref="ISpiDevice"/>: its instructions, the mode and the addresses.
/// <see cref="Sram23"/> runs it over a <see cref="SpiDevice"/>; a test on .NET runs it over a fake chip. Its members do
/// what <see cref="Sram23"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device, the size and whether it is open; ChipSharp compiles it for each device type as a template, with
/// no heap and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Sram23Core<TDevice> where TDevice : struct, ISpiDevice
{
    // the instructions (Table 2-1)
    private const int ReadData = 0x03;
    private const int WriteData = 0x02;
    private const int ReadMode = 0x05;
    private const int WriteMode = 0x01;

    // the STATUS (MODE) register: bits 7 and 6, 01 for sequential mode
    private const int ModeBits = 0xC0;
    private const int Sequential = 0x40;

    private const int Chunk = 128;                 // the bytes of a read or a write in one transfer

    private TDevice _device;
    private readonly int _size;                    // 0 for a size that is not one of the list
    private bool _open;

    /// <summary>The logic over <paramref name="device"/>, for a chip of <paramref name="size"/> bytes: nothing is sent until <see cref="Open"/>.</summary>
    public Sram23Core(TDevice device, int size)
    {
        _device = device;
        _size = Sram23.SizeOf(size);
        _open = false;
    }

    /// <inheritdoc cref="Sram23.Size"/>
    public readonly int Size => _size;

    /// <inheritdoc cref="Sram23.Open"/>
    public bool Open()
    {
        _open = false;
        if (_size == 0)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = WriteMode;
        bytes[1] = Sequential;
        _device.Transfer(bytes);
        bytes[0] = ReadMode;
        bytes[1] = 0;
        _device.Transfer(bytes);
        _open = (bytes[1] & ModeBits) == Sequential;
        return _open;
    }

    /// <inheritdoc cref="Sram23.Read"/>
    public bool Read(int address, Span<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        var header = Header();
        Span<byte> frame = stackalloc byte[4 + Chunk];
        for (var next = 0; next < data.Length;)
        {
            var count = data.Length - next < Chunk ? data.Length - next : Chunk;
            Put(ReadData, address + next, frame);
            frame.Slice(header, count).Clear();
            _device.Transfer(frame.Slice(0, header + count));
            frame.Slice(header, count).CopyTo(data.Slice(next));
            next += count;
        }

        return true;
    }

    /// <inheritdoc cref="Sram23.Write"/>
    public bool Write(int address, ReadOnlySpan<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        var header = Header();
        Span<byte> frame = stackalloc byte[4 + Chunk];
        for (var next = 0; next < data.Length;)
        {
            var count = data.Length - next < Chunk ? data.Length - next : Chunk;
            Put(WriteData, address + next, frame);
            data.Slice(next, count).CopyTo(frame.Slice(header));
            _device.Transfer(frame.Slice(0, header + count));
            next += count;
        }

        return true;
    }

    /// <summary>The instruction and address bytes before the data: 3 up to 64 KB (two address bytes), 4 above (three).</summary>
    private readonly int Header() => _size > 65536 ? 4 : 3;

    /// <summary>The instruction, then the address, high byte first, in two or three bytes, at the start of <paramref name="frame"/>.</summary>
    private readonly void Put(int instruction, int address, Span<byte> frame)
    {
        frame[0] = (byte)instruction;
        if (_size > 65536)
        {
            frame[1] = (byte)(address >> 16);
            frame[2] = (byte)(address >> 8);
            frame[3] = (byte)address;
        }
        else
        {
            frame[1] = (byte)(address >> 8);
            frame[2] = (byte)address;
        }
    }

    /// <summary>Whether <paramref name="length"/> bytes (at least one) from <paramref name="address"/> are in the memory, which is open.</summary>
    private readonly bool Fits(int address, int length) => _open && address >= 0 && length > 0 && length <= _size - address;
}
