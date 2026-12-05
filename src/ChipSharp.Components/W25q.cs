using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Winbond W25Q serial NOR flash on an SPI bus, the W25Q16 (2 MB) to the W25Q128 (16 MB), with 3-byte addresses: 256-byte
/// pages programmed, 4 KB sectors and 32 or 64 KB blocks erased, read from any address. <see cref="Spi.Open"/> the bus
/// (mode 0 or 3), make one with its chip select, <see cref="Open"/> it, then read, erase and program:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
/// var flash = new W25q(bus: 0, cs: 17);
/// Span&lt;byte&gt; bytes = stackalloc byte[16];
/// if (flash.Open())                               // flash.Size: 4_194_304 for a W25Q32
/// {
///     flash.EraseSector(0x1000);                  // 0x1000 to 0x1FFF all 0xFF (45 ms, at most 400)
///     flash.Program(0x1000, "hello"u8);           // bits from 1 to 0 only: program erased bytes
///     flash.Read(0x1000, bytes);                  // "hello", then 0xFF
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The chip as Winbond's W25Q16JV (rev. H), W25Q32JV (rev. G), W25Q64JV (rev. J) and W25Q128JV (rev. F) datasheets have
/// it; the sections are the W25Q128JV's, the others' the same under their own numbers. The instructions (8.1.2,
/// Instruction Set Table 1), each a byte with chip select low around it and its address high byte first: Read Data
/// 03h and Fast Read 0Bh (a dummy byte after the address, 8.2.7), Page Program 02h, Sector Erase 20h (4 KB), Block Erase
/// 52h (32 KB) and D8h (64 KB), Chip Erase C7h (60h is the same), Write Enable 06h and Write Disable 04h, Read Status
/// Register-1, -2, -3 05h, 35h, 15h and Write Status Register-1, -2, -3 01h, 31h, 11h, Power-down B9h, Release
/// Power-down ABh and the JEDEC ID 9Fh: the maker (EFh, Winbond), the memory type (40h; 70h for the IM and JM parts) and
/// the capacity, 15h to 18h for 2 to 16 MB, two to that power bytes (8.1.1). SPI mode 0 or 3 (6.1); Read Data up to
/// 50 MHz, the others up to 133 MHz at 3.0 to 3.6 V (9.6).
/// </para>
/// <para>
/// <see cref="Program"/> writes a page at a time and splits at the 256-byte pages itself: the chip would wrap past a
/// page's end to its start and program over what it was sent first (8.2.13). Programming turns bits from 1 to 0 only:
/// erase first (to all FFh, 8.2.15). Before each program, erase and status write it sends Write Enable and checks that
/// WEL (Status Register-1 bit 1) is set and BUSY (bit 0) clear; after it, it reads Status Register-1 until BUSY clears
/// (7.1.1), for at most the datasheets' maximum (9.6): 3 ms a page (tPP), 400 ms a sector (tSE), 1.6 s a 32 KB block
/// (tBE1), 2 s a 64 KB block (tBE2), 15 ms a status write (tW), and for the whole chip 25 s on the W25Q16, 50 on the
/// W25Q32, 100 on the W25Q64, 200 on the W25Q128 (tCE), in steps of 100 us (1 ms for the erases) that each last at least
/// that. A program or erase the chip has run clears WEL (7.1.2); WEL still set once BUSY is clear means it did not run
/// it, as it does not for a protected area (the protection tables' note 3), and then the driver sends Write Disable and
/// says false. The datasheets do not say that a refused one leaves WEL set: read back what matters
/// (<see cref="W25qBlocks"/> does).
/// </para>
/// <para>
/// Write protection (7.1.3 to 7.1.8): Status Register-1's BP2-BP0 (bits 4 to 2), TB (5) and SEC (6) and Status
/// Register-2's CMP (bit 6) say which part of the array a program or erase cannot change; BP 111 with CMP 0 protects all
/// of it on all four chips, BP 000 with CMP 0 none of it (the factory's). <see cref="Protect"/> sets one or the other;
/// <see cref="WriteStatus"/> writes any other setting as the tables have it. With WPS = 1 (Status Register-3 bit 2;
/// factory 0) the chip uses its Individual Block Locks instead, which this driver does not touch. Status Register-2's
/// LB3-LB1 are one-time programmable and its SRL locks the status registers: <see cref="WriteStatus"/> never sets one
/// that is not already set. Non-volatile writes, as 06h then 01h, 31h or 11h make them.
/// </para>
/// <para>
/// <see cref="Open"/> sends Release Power-down (a chip that is not powered down ignores it) and waits its 3 us (tRES1),
/// then reads the JEDEC ID: false when the capacity byte is not 15h to 18h or the maker 00h or FFh (no chip: the bus
/// reads all low or all high), and when the chip is still busy with an erase begun before the board reset (it ignores
/// all but status reads then: <see cref="Open"/> again later). It takes another maker's chip whose JEDEC ID says 2 to
/// 16 MB too; the driver follows Winbond's datasheets only (<c>JedecId &gt;&gt; 16</c> is 0xEF for Winbond's).
/// <see cref="Sleep"/> sends Power-down, after which the chip ignores everything but Release Power-down (8.2.21): the
/// flash says false (-1) until <see cref="Open"/> wakes it.
/// </para>
/// <para>
/// A struct of 8 bytes (the bus and the chip select, the JEDEC ID) and no heap. A read or a program moves 256 bytes at a
/// time through the stack (261 bytes of it, the instruction and the address with them), so a long read is one transfer a
/// 256 bytes. Nothing allocates and nothing stops the program: before <see cref="Open"/>, after <see cref="Sleep"/>,
/// in one made with <c>default</c>, for an address or a length outside the chip or an empty span, the methods say false
/// (-1) and send nothing. Every erase and program waits for the chip, so an interrupt handler cannot call them. A 2.7 to
/// 3.6 V chip: on the Uno the module needs a level shifter on SCK, MOSI and CS. 100,000 erases a sector at least, data
/// kept 20 years (features). <see cref="W25qBlocks"/> makes it a block device for <see cref="Fat{TDevice}"/>.
/// </para>
/// <para>
/// How it is tested so far: the logic is <see cref="W25qCore{TDevice}"/>, which runs on .NET too, and PC unit tests drive
/// it against a model of the chip in the test project (a fake <see cref="ISpiDevice"/> that decodes each instruction as
/// the datasheets have them, with pages that wrap, erases to FFh, BUSY, WEL and the protection bits): the JEDEC ID of
/// each size and no chip, reads at any address and length, programs split at the pages, each erase and its bound, the
/// status registers, protection on and off and a program it refuses, power-down. A PC test checks and lowers it in a
/// program as <c>chipsharp check</c> and <c>build</c> do, for the Uno (no heap, no floating point). And end to end on
/// the simulated Pico and Uno against the simulators' W25Q model (tools/rp2040-sim/devices/w25q.mjs, which takes each
/// instruction at chip select's rising edge and runs it for the datasheets' typical times): the JEDEC ID, an erase and
/// a program across page ends read back with both reads, protection refusing a program and an erase, a one-time bit
/// refused, power-down and its release. A board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>): ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. On .NET itself making one reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; <see cref="SizeOf"/> runs.
/// </para>
/// </remarks>
public struct W25q
{
    /// <summary>A page, what one Page Program takes at most: 256 bytes.</summary>
    public const int PageSize = 256;

    /// <summary>A sector, the least a Sector Erase erases: 4096 bytes.</summary>
    public const int SectorSize = 4096;

    private W25qCore<SpiDevice> _core;

    /// <summary>
    /// A W25Q on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select (/CS) on
    /// <paramref name="cs"/> (made an output, high): nothing is sent until <see cref="Open"/>.
    /// </summary>
    public W25q(int bus, int cs) => _core = new W25qCore<SpiDevice>(new SpiDevice(bus, cs));

    /// <summary>The logic, as <see cref="W25qBlocks"/> takes it.</summary>
    internal readonly W25qCore<SpiDevice> Core => _core;

    /// <summary>
    /// The JEDEC ID <see cref="Open"/> read, maker, memory type and capacity: 0xEF4016 for a W25Q32JV-IQ; 0 before it
    /// succeeded and after <see cref="Sleep"/>.
    /// </summary>
    public readonly int JedecId => _core.JedecId;

    /// <summary>The chip's bytes, from the JEDEC ID: 2_097_152 (W25Q16) to 16_777_216 (W25Q128); 0 before <see cref="Open"/>.</summary>
    public readonly int Size => _core.Size;

    /// <summary>
    /// Wakes the chip from power-down and reads its JEDEC ID: true when it is a flash of 2 to 16 MB, and the other
    /// methods reach it; false when nothing answered or the chip is busy.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>
    /// Fills <paramref name="data"/> from <paramref name="address"/> on (Read Data, 03h; SPI up to 50 MHz). True when it
    /// did; false for an empty span or one past the chip's end, and before <see cref="Open"/>.
    /// </summary>
    public bool Read(int address, Span<byte> data) => _core.Read(address, data);

    /// <summary>As <see cref="Read"/>, with Fast Read (0Bh): a dummy byte after the address, for SPI above 50 MHz.</summary>
    public bool FastRead(int address, Span<byte> data) => _core.FastRead(address, data);

    /// <summary>
    /// Programs <paramref name="data"/> from <paramref name="address"/> on, a page (256 bytes) at a time, each waited for
    /// (3 ms at most): bits go from 1 to 0 only, so the bytes must have been erased. True when the chip ran every page;
    /// false for an empty span, one past the chip's end, a protected area, or a chip that stays busy.
    /// </summary>
    public bool Program(int address, ReadOnlySpan<byte> data) => _core.Program(address, data);

    /// <summary>Erases the 4 KB sector that holds <paramref name="address"/> to 0xFF and waits for it (400 ms at most).</summary>
    public bool EraseSector(int address) => _core.EraseSector(address);

    /// <summary>Erases the 32 KB block that holds <paramref name="address"/> and waits for it (1.6 s at most).</summary>
    public bool EraseBlock32(int address) => _core.EraseBlock32(address);

    /// <summary>Erases the 64 KB block that holds <paramref name="address"/> and waits for it (2 s at most).</summary>
    public bool EraseBlock64(int address) => _core.EraseBlock64(address);

    /// <summary>
    /// Erases the whole chip and waits for it: 5 to 40 s, at most 25 s for each 2 MB. False when any of it is protected
    /// (the chip does not run it).
    /// </summary>
    public bool EraseChip() => _core.EraseChip();

    /// <summary>Whether the chip is busy programming, erasing or writing a status register (BUSY); false before <see cref="Open"/>.</summary>
    public bool IsBusy() => _core.IsBusy();

    /// <summary>
    /// Status Register <paramref name="register"/> (1, 2 or 3): 1 has BUSY (bit 0), WEL (1), BP0-BP2 (2 to 4), TB (5),
    /// SEC (6) and SRP (7); 2 has SRL (0), QE (1), LB1-LB3 (3 to 5), CMP (6) and SUS (7); 3 has WPS (2) and the output
    /// drive. -1 for another register or before <see cref="Open"/>.
    /// </summary>
    public int ReadStatus(int register) => _core.ReadStatus(register);

    /// <summary>
    /// Writes <paramref name="value"/> to Status Register <paramref name="register"/> (1, 2 or 3), non-volatile, and waits
    /// for it (15 ms at most). False for another register, a value that would set Status Register-2's one-time LB1-LB3
    /// or its SRL (bits 3 to 5, 0) where they are clear, and when the register does not read back as written (SRP with
    /// /WP low locks the registers; WEL, BUSY, SUS, QE and the reserved bits are not compared).
    /// </summary>
    public bool WriteStatus(int register, int value) => _core.WriteStatus(register, value);

    /// <summary>
    /// With <paramref name="on"/>, the whole array read-only (BP2-BP0 111, TB and SEC 0, CMP 0); without, none of it
    /// (BP2-BP0, TB, SEC and CMP 0). True when the status registers say so after.
    /// </summary>
    public bool Protect(bool on) => _core.Protect(on);

    /// <summary>Sends Power-down: the chip ignores all but <see cref="Open"/> until then, and the methods say false.</summary>
    public void Sleep() => _core.Sleep();

    /// <summary>
    /// The bytes of a chip whose JEDEC ID is <paramref name="jedecId"/> (maker, type, capacity): two to the capacity byte
    /// for 0x15 to 0x18 (2 to 16 MB); 0 for another capacity, or a maker byte of 0x00 or 0xFF (no chip).
    /// </summary>
    public static int SizeOf(int jedecId)
    {
        var maker = jedecId >> 16 & 0xFF;
        var capacity = jedecId & 0xFF;
        return maker is 0x00 or 0xFF || capacity is < 0x15 or > 0x18 ? 0 : 1 << capacity;
    }
}

/// <summary>
/// The logic of <see cref="W25q"/> over any <see cref="ISpiDevice"/>: its instructions, the waits on BUSY and the checks
/// of WEL. <see cref="W25q"/> runs it over a <see cref="SpiDevice"/>; a test on .NET runs it over a fake chip. Its
/// members do what <see cref="W25q"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device and the JEDEC ID; ChipSharp compiles it for each device type as a template, with no heap and no
/// boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct W25qCore<TDevice> where TDevice : struct, ISpiDevice
{
    // the instructions (8.1.2, Instruction Set Table 1)
    private const int WriteEnable = 0x06;
    private const int WriteDisable = 0x04;
    private const int ReadStatus1 = 0x05;
    private const int ReadStatus2 = 0x35;
    private const int ReadStatus3 = 0x15;
    private const int WriteStatus1 = 0x01;
    private const int WriteStatus2 = 0x31;
    private const int WriteStatus3 = 0x11;
    private const int ReadData = 0x03;
    private const int FastReadData = 0x0B;
    private const int PageProgram = 0x02;
    private const int SectorErase = 0x20;
    private const int BlockErase32 = 0x52;
    private const int BlockErase64 = 0xD8;
    private const int ChipErase = 0xC7;
    private const int PowerDown = 0xB9;
    private const int ReleasePowerDown = 0xAB;
    private const int ReadJedecId = 0x9F;

    // Status Register-1's bits (Figure 4a)
    private const int Busy = 0x01;
    private const int Wel = 0x02;
    private const int BlockProtect = 0x1C;         // BP2, BP1, BP0
    private const int Protection = 0x7C;           // SEC, TB, BP2, BP1, BP0
    private const int Writable1 = 0xFC;            // all but WEL and BUSY, which only say

    // Status Register-2's bits: CMP; LB3, LB2, LB1 (one-time programmable) and SRL (Figure 4b)
    private const int Complement = 0x40;
    private const int Locks = 0x39;

    // Status Register-3's: DRV1, DRV0 and WPS (Figure 4c)
    private const int Writable3 = 0x64;

    // the waits on BUSY, each the datasheets' maximum (9.6) in steps of 100 us or 1 ms
    private const int Fine = 100;
    private const int Coarse = 1_000;
    private const int ProgramSteps = 30;           // tPP 3 ms
    private const int StatusSteps = 150;           // tW 15 ms
    private const int SectorSteps = 400;           // tSE 400 ms
    private const int Block32Steps = 1_600;        // tBE1 1.6 s
    private const int Block64Steps = 2_000;        // tBE2 2 s
    private const int ChipStepsPer2Mb = 25_000;    // tCE: 25, 50, 100 and 200 s for 2, 4, 8 and 16 MB

    private const int Chunk = W25q.PageSize;       // the bytes of a read or a program in one transfer

    private TDevice _device;
    private int _id;                               // the JEDEC ID; 0 until Open succeeded

    /// <summary>The logic over <paramref name="device"/>: nothing is sent until <see cref="Open"/>.</summary>
    public W25qCore(TDevice device) => _device = device;

    /// <inheritdoc cref="W25q.JedecId"/>
    public readonly int JedecId => _id;

    /// <inheritdoc cref="W25q.Size"/>
    public readonly int Size => W25q.SizeOf(_id);

    /// <inheritdoc cref="W25q.Open"/>
    public bool Open()
    {
        _id = 0;
        Command(ReleasePowerDown);
        _device.Wait(3);                           // tRES1: 3 us before the chip takes another instruction

        Span<byte> id = stackalloc byte[4];
        id[0] = ReadJedecId;
        _device.Transfer(id);
        var jedec = id[1] << 16 | id[2] << 8 | id[3];
        if (W25q.SizeOf(jedec) == 0)
        {
            return false;
        }

        _id = jedec;
        return true;
    }

    /// <inheritdoc cref="W25q.Read"/>
    public bool Read(int address, Span<byte> data) => Fetch(ReadData, 4, address, data);

    /// <inheritdoc cref="W25q.FastRead"/>
    public bool FastRead(int address, Span<byte> data) => Fetch(FastReadData, 5, address, data);

    /// <inheritdoc cref="W25q.Program"/>
    public bool Program(int address, ReadOnlySpan<byte> data)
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
            var room = Chunk - (at & (Chunk - 1));
            var count = data.Length - next < room ? data.Length - next : room;
            Header(PageProgram, at, frame);
            data.Slice(next, count).CopyTo(frame.Slice(4));
            if (!Enabled())
            {
                return false;
            }

            _device.Transfer(frame.Slice(0, 4 + count));
            if (!Finished(ProgramSteps, Fine))
            {
                return false;
            }

            next += count;
        }

        return true;
    }

    /// <inheritdoc cref="W25q.EraseSector"/>
    public bool EraseSector(int address) => Erase(SectorErase, address, SectorSteps);

    /// <inheritdoc cref="W25q.EraseBlock32"/>
    public bool EraseBlock32(int address) => Erase(BlockErase32, address, Block32Steps);

    /// <inheritdoc cref="W25q.EraseBlock64"/>
    public bool EraseBlock64(int address) => Erase(BlockErase64, address, Block64Steps);

    /// <inheritdoc cref="W25q.EraseChip"/>
    public bool EraseChip()
    {
        if (_id == 0 || !Enabled())
        {
            return false;
        }

        Command(ChipErase);
        return Finished(ChipStepsPer2Mb * (Size >> 21), Coarse);
    }

    /// <inheritdoc cref="W25q.IsBusy"/>
    public bool IsBusy() => _id != 0 && (Status(ReadStatus1) & Busy) != 0;

    /// <inheritdoc cref="W25q.ReadStatus"/>
    public int ReadStatus(int register) => _id == 0 || (uint)(register - 1) > 2 ? -1 : Status(Reader(register));

    /// <inheritdoc cref="W25q.WriteStatus"/>
    public bool WriteStatus(int register, int value)
    {
        if (_id == 0 || (uint)(register - 1) > 2 || (register == 2 && (value & ~Status(ReadStatus2) & Locks) != 0)
            || !Enabled())
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)(register == 1 ? WriteStatus1 : register == 2 ? WriteStatus2 : WriteStatus3);
        bytes[1] = (byte)value;
        _device.Transfer(bytes);

        // the bits a write sets, read back: Status Register-1's but WEL and BUSY; -2's CMP, LB3-LB1 and SRL (QE is fixed
        // at 1 on the IQ and JQ parts, 7.1.4); -3's DRV1, DRV0 and WPS
        var written = register == 1 ? Writable1 : register == 2 ? Complement | Locks : Writable3;
        return Finished(StatusSteps, Fine) && ((Status(Reader(register)) ^ value) & written) == 0;
    }

    /// <inheritdoc cref="W25q.Protect"/>
    public bool Protect(bool on)
    {
        var one = ReadStatus(1);
        var two = ReadStatus(2);
        if (one < 0)
        {
            return false;
        }

        // CMP off first (it turns BP's meaning round), then BP, TB and SEC; SRP as it was
        var bits = on ? BlockProtect : 0;
        return ((two & Complement) == 0 || WriteStatus(2, two & ~Complement))
            && ((one & Protection) == bits || WriteStatus(1, (one & Writable1 & ~Protection) | bits));
    }

    /// <inheritdoc cref="W25q.Sleep"/>
    public void Sleep()
    {
        if (_id != 0)
        {
            Command(PowerDown);
            _device.Wait(3);                       // tDP: in power-down within 3 us
            _id = 0;
        }
    }

    /// <summary>
    /// Reads <paramref name="data"/> from <paramref name="address"/> with <paramref name="instruction"/>, whose header
    /// (the instruction, the address and a Fast Read's dummy byte) is <paramref name="header"/> bytes: 256 bytes a transfer.
    /// </summary>
    private bool Fetch(int instruction, int header, int address, Span<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[5 + Chunk];
        for (var next = 0; next < data.Length;)
        {
            var count = data.Length - next < Chunk ? data.Length - next : Chunk;
            Header(instruction, address + next, frame);
            frame.Slice(4, header - 4 + count).Clear();
            _device.Transfer(frame.Slice(0, header + count));
            frame.Slice(header, count).CopyTo(data.Slice(next));
            next += count;
        }

        return true;
    }

    /// <summary>Sends <paramref name="instruction"/>, which takes an address, for the block or sector that holds <paramref name="address"/>.</summary>
    private bool Erase(int instruction, int address, int steps)
    {
        if (!Fits(address, 1) || !Enabled())
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[4];
        Header(instruction, address, frame);
        _device.Transfer(frame);
        return Finished(steps, Coarse);
    }

    /// <summary>
    /// Write Enable, then Status Register-1: true when WEL is set and BUSY clear, so the chip takes a program, an erase or
    /// a status write.
    /// </summary>
    private bool Enabled()
    {
        Command(WriteEnable);
        return (Status(ReadStatus1) & (Busy | Wel)) == Wel;
    }

    /// <summary>
    /// Waits until BUSY clears, for <paramref name="steps"/> steps of <paramref name="microseconds"/> at most: true when it
    /// has and WEL is clear (the chip ran it). WEL still set: it did not, and Write Disable clears it.
    /// </summary>
    private bool Finished(int steps, int microseconds)
    {
        for (var step = 0; ; step++)
        {
            var status = Status(ReadStatus1);
            if ((status & Busy) == 0)
            {
                if ((status & Wel) == 0)
                {
                    return true;
                }

                Command(WriteDisable);
                return false;
            }

            if (step == steps)
            {
                return false;
            }

            _device.Wait(microseconds);
        }
    }

    /// <summary>The instruction that reads Status Register <paramref name="register"/>, 1 to 3: 05h, 35h, 15h.</summary>
    private static int Reader(int register) => register == 1 ? ReadStatus1 : register == 2 ? ReadStatus2 : ReadStatus3;

    /// <summary>The status register a read instruction reads: the instruction, then a byte clocked in.</summary>
    private int Status(int instruction)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)instruction;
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
