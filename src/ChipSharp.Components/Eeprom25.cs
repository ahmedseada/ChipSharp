using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A 25-series serial EEPROM on an SPI bus: Microchip's 25AA and 25LC (25LC010A to 25LC1024, 128 bytes to 128 KB),
/// Atmel's AT25 and ST's M95 EEPROMs, with the same instructions, up to 512 KB. Bytes that stay when the power goes, for
/// settings, counters, calibration: written a page at a time, each page a few milliseconds, a million writes a byte.
/// Give its size; <see cref="Spi.Open"/> the bus (mode 0 or 3), then <see cref="Open"/> it:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
/// var memory = new Eeprom25(bus: 0, cs: 17, size: 32768);       // a 25LC256 (its pages 64 bytes)
/// Span&lt;byte&gt; settings = stackalloc byte[16];
/// if (memory.Open())
/// {
///     memory.Write(0x0100, settings);                            // waits for each page to be stored (6 ms at most)
///     memory.Read(0x0100, settings);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The chip as Microchip's 25LC080C to 25LC256 datasheet (DS20002131D) has it: the instructions (Table 3-1) READ 03h,
/// WRITE 02h, WREN 06h and WRDI 04h (set and clear the write enable latch, WEL), RDSR 05h and WRSR 01h (the status
/// register: WPEN, BP1 and BP0, WEL, and WIP, write in progress, bit 0), each READ and WRITE followed by the address,
/// high byte first: one byte up to 256 bytes, the address's bit 8 in the instruction's bit 3 on the 512-byte parts
/// (25LC040A, AT25040B, M95040), two bytes up to 64 KB, three from 128 KB on. A read goes on through the whole array
/// (3.2); a write takes the bytes of one page only, and past the page's end wraps to its start, over what it was sent
/// first (3.3, its note): <see cref="Write"/> splits at the pages itself.
/// </para>
/// <para>
/// The pages differ between makers and between versions of the same size (the 25LC080C's are 16 bytes, the 25LC080D's
/// 32): without <c>page</c> the driver takes the smallest any 25-series EEPROM of that size has (<see cref="PageSize"/>),
/// which is right for all of them; the part's own page, given, makes fewer write cycles (16 for a 25LC040A, whose default
/// is 8). Pages above 128 bytes are written 128 bytes at a time, the driver's buffer.
/// </para>
/// <para>
/// Each page: WREN, then RDSR until it says WEL set and WIP clear (the chip takes a WRITE only then), the WRITE, then RDSR
/// every 100 us until WIP clears, for up to 20 ms (tWC is 6 ms at most on the 25LC256, 5 or 10 ms on other parts; the
/// datasheet's 3.3 and 3.5). The chip clears WEL when it has stored the page (3.4); WEL still set means it did not, as for
/// a block its BP1 and BP0 protect, and then the driver sends WRDI. Then it reads the page back and compares: a page that
/// does not read back as written (protected, or worn out) makes the write say false. The driver leaves the protection as
/// it is (BP1 and BP0, 00 from the factory: none).
/// </para>
/// <para>
/// A struct of 12 bytes (the bus and the chip select, the size, the page and whether it is open) and no heap. A read or a
/// write moves 128 bytes at a time through the stack (132 bytes of it, the instruction and the address with them).
/// Nothing allocates and nothing stops the program: before <see cref="Open"/>, in one made with <c>default</c>, for a
/// size that is not a power of two from 128 to 524_288, a page that is not a power of two from 8 to 256 (nor larger than
/// the memory), an address or a length outside the memory or an empty span, the methods say false and send nothing. A
/// write waits for every page, so an interrupt handler cannot call it. A million writes a byte, kept 200 years (the
/// 25LC256's features): write a byte when it has changed, not in a loop. 2.5 to 5.5 V for the 25LC parts (on the Uno
/// directly), 1.8 V up for the 25AA; up to 5 MHz on the 25LC080C to 25LC256 (more on some parts: see the part's
/// datasheet).
/// </para>
/// <para>
/// How it is tested so far: the logic is <see cref="Eeprom25Core{TDevice}"/>, which runs on .NET too, and PC unit tests
/// drive it against a model of the chips in the test project (the instructions, WEL and WIP, pages that wrap, the block
/// protection, the write cycle; an address of one byte, of one byte with A8 in the instruction, of two and of three):
/// every size and page, no chip, a busy chip, reads at any address and length, writes split at the pages, each waited
/// for and read back, one the protection refuses. A PC test checks and lowers it in a program as <c>chipsharp check</c>
/// and <c>build</c> do, for the Uno (no heap). And end to end in the simulators against their model of the chips
/// (tools/rp2040-sim/devices/spi-memory.mjs). A board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>): ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. On .NET itself making one reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; <see cref="PageSize"/> runs.
/// </para>
/// </remarks>
public struct Eeprom25
{
    private Eeprom25Core<SpiDevice> _core;

    /// <summary>
    /// A 25-series EEPROM of <paramref name="size"/> bytes (32768 for a 25LC256) on the SPI <paramref name="bus"/>, which
    /// <see cref="Spi.Open"/> has set up, its chip select on <paramref name="cs"/> (made an output, high), its pages of
    /// <paramref name="page"/> bytes (0: the smallest of any part of that size, <see cref="PageSize"/>): nothing is sent
    /// until <see cref="Open"/>.
    /// </summary>
    public Eeprom25(int bus, int cs, int size, int page = 0) =>
        _core = new Eeprom25Core<SpiDevice>(new SpiDevice(bus, cs), size, page);

    /// <summary>The logic, for <see cref="Eeprom25Blocks"/>.</summary>
    internal readonly Eeprom25Core<SpiDevice> Core => _core;

    /// <summary>The memory's bytes, as given; 0 for a size or page that is not one of a 25-series EEPROM, or one made with <c>default</c>.</summary>
    public readonly int Size => _core.Size;

    /// <summary>
    /// Sets and clears the write enable latch and reads it each time: true when the chip followed and is not busy, and
    /// the other methods reach it; false when nothing answered, the chip is still storing a page, or the size or page
    /// given is not one of a 25-series EEPROM.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>
    /// Fills <paramref name="data"/> from <paramref name="address"/> on, 128 bytes a transfer. True when it did; false for
    /// an empty span or one past the memory's end, and before <see cref="Open"/>.
    /// </summary>
    public bool Read(int address, Span<byte> data) => _core.Read(address, data);

    /// <summary>
    /// Writes <paramref name="data"/> from <paramref name="address"/> on, a page at a time, and waits for each (6 ms at
    /// most on the 25LC256). True when every page was stored and reads back as written; false for an empty span, one past
    /// the memory's end, before <see cref="Open"/>, for a protected block, or a chip that does not answer or stays busy.
    /// </summary>
    public bool Write(int address, ReadOnlySpan<byte> data) => _core.Write(address, data);

    /// <summary>
    /// The smallest page any 25-series EEPROM of <paramref name="size"/> bytes has (Microchip's 25AA and 25LC, Atmel's
    /// AT25, ST's M95): 8 for 128 to 512 bytes, 16 for 1 and 2 KB, 32 for 4 and 8 KB, 64 for 16 and 32 KB, 128 for 64 KB,
    /// 256 for 128 KB to 512 KB; 0 for any other size.
    /// </summary>
    public static int PageSize(int size) => size switch
    {
        128 or 256 or 512 => 8,
        1024 or 2048 => 16,
        4096 or 8192 => 32,
        16384 or 32768 => 64,
        65536 => 128,
        131072 or 262144 or 524288 => 256,
        _ => 0,
    };
}

/// <summary>
/// The logic of <see cref="Eeprom25"/> over any <see cref="ISpiDevice"/>: its instructions, the waits on WIP, the checks
/// of WEL and the read-back. <see cref="Eeprom25"/> runs it over a <see cref="SpiDevice"/>; a test on .NET runs it over a
/// fake chip. Its members do what <see cref="Eeprom25"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device, the size, the page and whether it is open; ChipSharp compiles it for each device type as a
/// template, with no heap and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Eeprom25Core<TDevice> : IByteMemory where TDevice : struct, ISpiDevice
{
    // the instructions (Table 3-1)
    private const int WriteEnable = 0x06;
    private const int WriteDisable = 0x04;
    private const int ReadStatus = 0x05;
    private const int ReadData = 0x03;
    private const int WriteData = 0x02;

    // the status register (Table 3-2): WEL and WIP
    private const int Wel = 0x02;
    private const int Wip = 0x01;

    // the wait for a page: RDSR every 100 us, 200 times at most (20 ms)
    private const int Step = 100;
    private const int Steps = 200;

    private const int Chunk = 128;                 // the bytes of a read or a write in one transfer

    private TDevice _device;
    private readonly int _size;                    // 0 for a size or a page that is not one of a 25-series EEPROM
    private readonly byte _page;                   // the bytes of one write: the page, 128 at most
    private bool _open;

    /// <summary>
    /// The logic over <paramref name="device"/>, for a chip of <paramref name="size"/> bytes and pages of
    /// <paramref name="page"/> (0: <see cref="Eeprom25.PageSize"/>): nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Eeprom25Core(TDevice device, int size, int page)
    {
        _device = device;
        var pages = page == 0 ? Eeprom25.PageSize(size) : page;
        var valid = Eeprom25.PageSize(size) != 0 && pages >= 8 && pages <= 256 && pages <= size && (pages & (pages - 1)) == 0;
        _size = valid ? size : 0;
        _page = (byte)(!valid ? 0 : pages > Chunk ? Chunk : pages);
        _open = false;
    }

    /// <inheritdoc cref="Eeprom25.Size"/>
    public readonly int Size => _size;

    /// <inheritdoc cref="Eeprom25.Open"/>
    public bool Open()
    {
        _open = false;
        if (_size == 0)
        {
            return false;
        }

        Command(WriteEnable);
        var enabled = Status();
        Command(WriteDisable);
        _open = (enabled & (Wel | Wip)) == Wel && (Status() & (Wel | Wip)) == 0;
        return _open;
    }

    /// <inheritdoc cref="Eeprom25.Read"/>
    public bool Read(int address, Span<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[4 + Chunk];
        for (var next = 0; next < data.Length;)
        {
            var count = data.Length - next < Chunk ? data.Length - next : Chunk;
            Fetch(address + next, count, frame);
            frame.Slice(Header(ReadData, 0, frame), count).CopyTo(data.Slice(next));
            next += count;
        }

        return true;
    }

    /// <inheritdoc cref="Eeprom25.Write"/>
    public bool Write(int address, ReadOnlySpan<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[4 + Chunk];
        for (var next = 0; next < data.Length;)
        {
            // up to the end of the address's page: past it the chip would wrap to the page's start
            var at = address + next;
            var room = _page - (at & (_page - 1));
            var count = data.Length - next < room ? data.Length - next : room;
            var bytes = data.Slice(next, count);
            var header = Header(WriteData, at, frame);
            bytes.CopyTo(frame.Slice(header));
            if (!Enabled())
            {
                return false;
            }

            _device.Transfer(frame.Slice(0, header + count));
            if (!Finished())
            {
                return false;
            }

            // read back: a protected block or a worn-out byte does not hold what was sent
            Fetch(at, count, frame);
            if (!frame.Slice(header, count).SequenceEqual(bytes))
            {
                return false;
            }

            next += count;
        }

        return true;
    }

    /// <summary>READ of <paramref name="count"/> bytes from <paramref name="address"/>: they are in <paramref name="frame"/> after the header.</summary>
    private void Fetch(int address, int count, Span<byte> frame)
    {
        var header = Header(ReadData, address, frame);
        frame.Slice(header, count).Clear();
        _device.Transfer(frame.Slice(0, header + count));
    }

    /// <summary>WREN, then RDSR: true when WEL is set and WIP clear, so the chip takes a WRITE.</summary>
    private bool Enabled()
    {
        Command(WriteEnable);
        return (Status() & (Wel | Wip)) == Wel;
    }

    /// <summary>
    /// Waits until WIP clears, for 20 ms at most: true when it has and WEL is clear (the chip stored the page). WEL still
    /// set: it did not, and WRDI clears it.
    /// </summary>
    private bool Finished()
    {
        for (var step = 0; ; step++)
        {
            var status = Status();
            if ((status & Wip) == 0)
            {
                if ((status & Wel) == 0)
                {
                    return true;
                }

                Command(WriteDisable);
                return false;
            }

            if (step == Steps)
            {
                return false;
            }

            _device.Wait(Step);
        }
    }

    /// <summary>
    /// The instruction and the address at the start of <paramref name="frame"/>, high byte first; how many bytes: 2 up to
    /// 512 bytes (one address byte; on the 512-byte parts bit 8 in the instruction's bit 3), 3 up to 64 KB, 4 above.
    /// </summary>
    private readonly int Header(int instruction, int address, Span<byte> frame)
    {
        if (_size <= 512)
        {
            frame[0] = (byte)(_size == 512 ? instruction | (address >> 5 & 0x08) : instruction);
            frame[1] = (byte)address;
            return 2;
        }

        frame[0] = (byte)instruction;
        if (_size <= 65536)
        {
            frame[1] = (byte)(address >> 8);
            frame[2] = (byte)address;
            return 3;
        }

        frame[1] = (byte)(address >> 16);
        frame[2] = (byte)(address >> 8);
        frame[3] = (byte)address;
        return 4;
    }

    /// <summary>The status register: RDSR, then a byte clocked in.</summary>
    private int Status()
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = ReadStatus;
        bytes[1] = 0;
        _device.Transfer(bytes);
        return bytes[1];
    }

    /// <summary>An instruction of one byte alone.</summary>
    private void Command(int instruction)
    {
        Span<byte> bytes = stackalloc byte[1];
        bytes[0] = (byte)instruction;
        _device.Transfer(bytes);
    }

    /// <summary>Whether <paramref name="length"/> bytes (at least one) from <paramref name="address"/> are in the memory, which is open.</summary>
    private readonly bool Fits(int address, int length) => _open && address >= 0 && length > 0 && length <= _size - address;
}
