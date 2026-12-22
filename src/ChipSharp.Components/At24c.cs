using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An AT24C serial EEPROM on an I2C bus, at 0x50 to 0x57 (its A2, A1 and A0 pins): bytes that stay when the power goes,
/// from the 24C01's 128 to the 24C512's 64 KB, for settings, counters, calibration. Give its size in bytes (4096 for
/// an AT24C32, 256 for a 24C02); <see cref="I2c.Open"/> the bus, then <see cref="Open"/> it:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var memory = new At24c(bus: 0, AddressPins.A0 | AddressPins.A1 | AddressPins.A2, size: 4096);   // a DS3231 module's AT24C32
/// if (memory.Open())
/// {
///     memory.Write(256, 42);                  // one byte; it waits for the chip to store it
///     int value = memory.Read(256);           // 42, or -1 when the chip does not answer
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to one, as Microchip's datasheets have it (AT24C256C, sections 6 to 8; AT24C32E; AT24C02C and
/// AT24C16C): from the AT24C32 (4 KB) on, a memory address is two bytes, high first; up to the 24C16 (2 KB), one byte,
/// and the 24C04, 24C08 and 24C16 take the address's bits 8 to 10 in the device address's bits 0 to 2, so a 24C16
/// answers at all of 0x50 to 0x57 and a 24C04 at two of them (give the base, 0x50). A read sends the address, then
/// reads after a repeated start; <see cref="Read(int, Span{byte})"/> reads any length in one transfer (a 256-byte
/// block at a time on the parts of one address byte). A write sends the address and the bytes, but only up to the end
/// of the page the address is in: a byte beyond it would wrap to the page's start, so
/// <see cref="Write(int, ReadOnlySpan{byte})"/> splits at the pages (8 bytes on the 24C01 and 24C02, 16 to the 24C16,
/// 32 on the 24C32 and 24C64, 64 on the 24C128 and 24C256, 128 on the 24C512).
/// </para>
/// <para>
/// After each page the chip stores it, for at most 5 ms (10 ms on older parts), and answers nothing meanwhile: the
/// driver asks it (<see cref="I2c.Probe"/>, the datasheets' acknowledge polling) every half millisecond until it
/// answers, for up to 20 ms, and says false if it never does. So a write waits, and an interrupt handler cannot call
/// it. Each byte takes about a million writes (and keeps its value 100 years): do not write one in a loop, but when it
/// has changed. WP (write protect) to GND, as most modules have it.
/// </para>
/// <para>
/// A readonly struct of 4 bytes, no heap: several memories at once, on a chip without a heap too. A write uses 130
/// bytes of the stack for a page and its address. Nothing allocates and nothing stops the program: an address or a
/// length outside the memory, a size that is not one of an AT24C (128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768
/// or 65536), or a memory made with <c>default</c> makes the methods say false (-1). The DS3231 "ZS-042" modules have
/// an AT24C32 at 0x57 (their A0 to A2 pulled high).
/// </para>
/// <para>
/// How it is proven, for now: on .NET, <see cref="PageSize"/>, <see cref="Chunk"/>, <see cref="DeviceAddress"/> and
/// <see cref="Header"/> (the page splits for every page size and start, the 24C04 to 24C16's device addresses, the
/// address bytes) against the datasheets; and <c>chipsharp check</c> passes it, with no heap, in a program for the Uno
/// (on the PC too). Its flash on each chip: the table in docs/components/i2c-spi-parts.md (a byte read or written alone
/// takes a path of its own, with no loop over pages: a program that does only that has a few dozen bytes of it). Runs
/// on each chip, in the simulators and on boards, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.WriteRead"/>, <see cref="I2c.Probe"/> and
/// <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program calls of it with the program.
/// <see cref="PageSize"/>, <see cref="Chunk"/>, <see cref="DeviceAddress"/> and <see cref="Header"/> run on .NET too;
/// the rest reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct At24c : IByteMemory
{
    // the largest page (the 24C512's) and the two address bytes before it
    private const int Largest = 128 + 2;

    // waiting for a page to be stored: up to 40 asks, half a millisecond apart
    private const int Asks = 40;
    private const int AskMicroseconds = 500;

    private const int FirstAddress = 0x50;     // A2, A1 and A0 low (1010 A2 A1 A0)

    private readonly byte _bus;
    private readonly byte _address;            // the device address of the memory's first byte
    private readonly byte _bits;               // the size as a power of two, 7 to 16; 0 for no memory
    private readonly byte _page;               // the page size, 8 to 128; 0 for no memory

    /// <summary>
    /// An AT24C of <paramref name="size"/> bytes (4096 for an AT24C32) at <paramref name="address"/> (0x50 to 0x57; the
    /// base, 0x50, for a 24C04 to 24C16) on <paramref name="bus"/>, which <see cref="I2c.Open"/> has set up. It only
    /// keeps them: <see cref="Open"/> asks the chip.
    /// </summary>
    public At24c(int bus, int address = 0x50, int size = 4096)
    {
        _bus = (byte)bus;
        _address = (byte)(address & 0x7F);
        _page = (byte)PageSize(size);
        _bits = 0;
        for (var bits = 7; _page != 0 && bits <= 16; bits++)
        {
            if (size == 1 << bits)
            {
                _bits = (byte)bits;
            }
        }
    }

    /// <summary>
    /// An AT24C of <paramref name="size"/> bytes on <paramref name="bus"/> whose address pins <paramref name="pins"/> names
    /// as high, the others low: <c>new At24c(bus: 0, AddressPins.A0 | AddressPins.A1 | AddressPins.A2)</c> for a DS3231
    /// module's AT24C32 with its three pads open (Microchip's AT24C32/AT24C64 datasheets: 1010 A2 A1 A0). A 24C04 to 24C16
    /// uses some of those bits for its memory's address instead, and leaves its pins unconnected: give them
    /// <see cref="AddressPins.None"/>. It only keeps them: <see cref="Open"/> asks the chip.
    /// </summary>
    public At24c(int bus, AddressPins pins, int size = 4096)
        : this(bus, FirstAddress | ((int)pins & 7), size)
    {
    }

    /// <summary>The memory's size in bytes; 0 for a size that is not one of an AT24C, or a memory made with <c>default</c>.</summary>
    public int Size => _bits == 0 ? 0 : 1 << _bits;

    /// <summary>
    /// True when the chip answers at its address; false when nothing answers or the size given is not one of an AT24C,
    /// and then the other methods say false (-1) too, as they do when it does not answer.
    /// </summary>
    public bool Open() => _bits != 0 && I2c.Probe(_bus, _address);

    /// <summary>
    /// Fills <paramref name="data"/> with the bytes from <paramref name="address"/> on. True when the chip answered;
    /// false for an empty span, or one that goes past the memory's end.
    /// </summary>
    public bool Read(int address, Span<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        // the parts of one address byte, a block of 256 at a time, as each block is a device address of its own; the
        // others in one go
        var size = Size;
        var block = size <= 2048 ? 256 : size;
        Span<byte> header = stackalloc byte[2];
        for (var rest = data; !rest.IsEmpty;)
        {
            // (a length that is never out of the span, but which the compiler, seeing it so, checks no more)
            var at = address + data.Length - rest.Length;
            var length = Chunk(at, rest.Length, block);
            if ((uint)length > (uint)rest.Length)
            {
                length = rest.Length;
            }

            var bytes = Header(at, size, header);
            if (!I2c.WriteRead(_bus, DeviceAddress(_address, at, size), header[..bytes], rest[..length]))
            {
                return false;
            }

            rest = rest[length..];
        }

        return true;
    }

    /// <summary>The byte at <paramref name="address"/>, 0 to 255; -1 when the chip does not answer or it is not in the memory.</summary>
    public int Read(int address)
    {
        // Read(address, one byte) in one transfer, without the loop over blocks a span needs
        if (!Fits(address, 1))
        {
            return -1;
        }

        var size = Size;
        Span<byte> header = stackalloc byte[2];
        Span<byte> one = stackalloc byte[1];
        var bytes = Header(address, size, header);
        return I2c.WriteRead(_bus, DeviceAddress(_address, address, size), header[..bytes], one) ? one[0] : -1;
    }

    /// <summary>
    /// Writes <paramref name="data"/> from <paramref name="address"/> on, a page at a time, and waits for the chip to
    /// store each page (5 ms at most each). True when it took and stored every page; false for an empty span, one that
    /// goes past the memory's end, or when the chip does not answer.
    /// </summary>
    public bool Write(int address, params ReadOnlySpan<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        var size = Size;
        Span<byte> transfer = stackalloc byte[Largest];
        for (var next = 0; next < data.Length;)
        {
            // the address bytes, then the bytes up to the page's end (the conditions past the first never stop the copy
            // sooner: they show the compiler that each index is in its span, so it has no checks to make)
            var at = address + next;
            var end = next + Chunk(at, data.Length - next, _page);
            var count = Header(at, size, transfer);
            while (next < end && (uint)next < (uint)data.Length && (uint)count < (uint)transfer.Length)
            {
                transfer[count++] = data[next++];
            }

            var device = DeviceAddress(_address, at, size);
            if (!I2c.Write(_bus, device, transfer[..count]) || !Stored(device))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Writes <paramref name="value"/> at <paramref name="address"/> and waits for the chip to store it. True when it
    /// did; false when the chip does not answer or the address is not in the memory.
    /// </summary>
    public bool Write(int address, byte value)
    {
        // Write(address, one byte): its address bytes and it, in one page, without the loop over pages a span needs
        if (!Fits(address, 1))
        {
            return false;
        }

        var size = Size;
        Span<byte> transfer = stackalloc byte[3];
        var bytes = Header(address, size, transfer);
        transfer[bytes] = value;
        var device = DeviceAddress(_address, address, size);
        return I2c.Write(_bus, device, transfer[..(bytes + 1)]) && Stored(device);
    }

    /// <summary>
    /// The page size of an AT24C of <paramref name="size"/> bytes: 8 for 128 and 256 (24C01, 24C02), 16 for 512 to 2048
    /// (24C04 to 24C16), 32 for 4096 and 8192 (24C32, 24C64), 64 for 16384 and 32768 (24C128, 24C256), 128 for 65536
    /// (24C512); 0 for any other size.
    /// </summary>
    public static int PageSize(int size) => size switch
    {
        128 or 256 => 8,
        512 or 1024 or 2048 => 16,
        4096 or 8192 => 32,
        16384 or 32768 => 64,
        65536 => 128,
        _ => 0,
    };

    /// <summary>
    /// How many of <paramref name="remaining"/> bytes to write at <paramref name="address"/> in one go: up to the end of
    /// its page of <paramref name="pageSize"/> bytes (a power of two), and no more than there are.
    /// </summary>
    public static int Chunk(int address, int remaining, int pageSize)
    {
        var room = pageSize - (address & (pageSize - 1));
        return remaining < room ? remaining : room;
    }

    /// <summary>
    /// The device address that reaches <paramref name="memoryAddress"/> on an AT24C of <paramref name="size"/> bytes at
    /// <paramref name="baseAddress"/>: for the parts of one address byte (up to 2048 bytes) the memory address's bits
    /// 8 to 10 in its bits 0 to 2 (0x50 + 5 for 0x5AB on a 24C16); the base itself for the larger parts.
    /// </summary>
    public static int DeviceAddress(int baseAddress, int memoryAddress, int size) =>
        size <= 2048 ? baseAddress | ((memoryAddress >> 8) & 7) : baseAddress;

    /// <summary>
    /// The memory address bytes a transfer to <paramref name="memoryAddress"/> starts with, on an AT24C of
    /// <paramref name="size"/> bytes, into <paramref name="header"/>; how many: 2 (high byte, low byte) from 4096 bytes
    /// on, 1 (the low byte; the rest is in the device address) below.
    /// </summary>
    public static int Header(int memoryAddress, int size, Span<byte> header)
    {
        if (size <= 2048)
        {
            header[0] = (byte)memoryAddress;
            return 1;
        }

        header[0] = (byte)(memoryAddress >> 8);
        header[1] = (byte)memoryAddress;
        return 2;
    }

    /// <summary>Whether <paramref name="length"/> bytes (at least one) from <paramref name="address"/> are in the memory.</summary>
    private bool Fits(int address, int length) => _bits != 0 && address >= 0 && length > 0 && length <= Size - address;

    /// <summary>Asks the chip at <paramref name="device"/> until it answers: it has stored the page. False when it never does.</summary>
    private bool Stored(int device)
    {
        for (var ask = 0; ask < Asks; ask++)
        {
            if (I2c.Probe(_bus, device))
            {
                return true;
            }

            Timing.DelayMicroseconds(AskMicroseconds);
        }

        return false;
    }
}
