using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A ferroelectric RAM (FRAM, FeRAM) on an SPI bus: Fujitsu's (now RAMXEED's) MB85RS16 to MB85RS4MT, 2 KB to 512 KB, and
/// the Cypress and Infineon FM25 and CY15B parts with the same instructions, 512 bytes to 2 MB. Bytes that stay when the
/// power goes, written as fast as the bus goes, with no erase, no pages, no wait and a trillion writes a byte. Give its
/// size; <see cref="Spi.Open"/> the bus (mode 0 or 3), then <see cref="Open"/> it:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
/// var memory = new Mb85rs(bus: 0, cs: 17, size: 8192);          // an MB85RS64V
/// Span&lt;byte&gt; counter = [0, 0, 0, 0];                       // on the stack
/// if (memory.Open())
/// {
///     memory.Read(256, counter);
///     counter[0]++;
///     memory.Write(256, counter);                                // stored at once: no wait, no wear to speak of
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The chip as Fujitsu's MB85RS64 datasheet (DS501-00012-7v2-E) has it, the larger parts' the same but for a 3-byte
/// address: the op-codes WREN 06h and WRDI 04h (set and clear the write enable latch, WEL), RDSR 05h and WRSR 01h (the
/// status register: WPEN, BP1 and BP0, WEL, and bit 0 fixed at 0), READ 03h and WRITE 02h, each followed by the address,
/// high byte first: two bytes up to 64 KB, three from 128 KB on; the 512-byte parts (FM25L04B, FM25040B) take one, with
/// the address's bit 8 in the op-code's bit 3. A read or a write goes on from its address for as long as chip select is
/// low; a write is stored as its bytes arrive, and WEL clears when chip select goes high after it. SPI mode 0 or 3, up to
/// 20 MHz on the MB85RS64 (40 or 50 MHz on larger and newer parts).
/// </para>
/// <para>
/// <see cref="Open"/> sends WREN, reads the status register (WEL set, bit 0 clear), then WRDI and reads it again (WEL
/// clear): a chip is there and takes instructions; false for no chip (the bus reads all low or all high). Each write
/// sends WREN and checks WEL first, as the chip ignores a WRITE without it. The driver leaves the block protection as it
/// is (BP1 and BP0, 00 from the factory: none): a write into a protected block is not stored and the chip does not say
/// so (WEL clears all the same), so a program that sets them reads back what matters.
/// </para>
/// <para>
/// A struct of 12 bytes (the bus and the chip select, the size and whether it is open) and no heap. A read or a write
/// moves 128 bytes at a time through the stack (132 bytes of it, the op-code and the address with them). Nothing
/// allocates and nothing stops the program: before <see cref="Open"/>, in one made with <c>default</c>, for a size that
/// is not a power of two from 512 to 2_097_152, an address or a length outside the memory or an empty span, the methods
/// say false and send nothing. Nothing waits. 10^12 writes a byte, kept 10 years at 85 °C (the MB85RS64's features).
/// Supply 2.7 to 3.6 V for the MB85RS64, 3.0 to 5.5 V for the MB85RS64V (on the Uno directly), 1.8 to 3.6 V for others:
/// see the part's datasheet.
/// </para>
/// <para>
/// How it is tested so far: the logic is <see cref="Mb85rsCore{TDevice}"/>, which runs on .NET too, and PC unit tests
/// drive it against a model of the chips in the test project (the op-codes, WEL, the block protection, an address of one
/// byte with A8 in the op-code, two or three bytes): every size, no chip, reads and writes at any address and length, 128
/// bytes a transfer, each write after WREN. A PC test checks and lowers it in a program as <c>chipsharp check</c> and
/// <c>build</c> do, for the Uno (no heap). And end to end in the simulators against their model of the chips
/// (tools/rp2040-sim/devices/spi-memory.mjs). A board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/> and <see cref="Pin.Write"/>): ChipSharp compiles
/// what a program calls of it with the program, and nothing of it into one that does not. On .NET itself making one
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Mb85rs
{
    private Mb85rsCore<SpiDevice> _core;

    /// <summary>
    /// An SPI FRAM of <paramref name="size"/> bytes (8192 for an MB85RS64V, 32768 for an MB85RS256B, 262144 for an
    /// MB85RS2MTA) on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select on
    /// <paramref name="cs"/> (made an output, high): nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mb85rs(int bus, int cs, int size) => _core = new Mb85rsCore<SpiDevice>(new SpiDevice(bus, cs), size);

    /// <summary>The logic, for <see cref="Mb85rsBlocks"/>.</summary>
    internal readonly Mb85rsCore<SpiDevice> Core => _core;

    /// <summary>The memory's bytes, as given; 0 for a size that is not a power of two from 512 to 2 MB, or one made with <c>default</c>.</summary>
    public readonly int Size => _core.Size;

    /// <summary>
    /// Sets and clears the write enable latch and reads it each time: true when the chip followed, and the other methods
    /// reach it; false when nothing answered or the size given is not one of an FRAM.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>
    /// Fills <paramref name="data"/> from <paramref name="address"/> on, 128 bytes a transfer. True when it did; false for
    /// an empty span or one past the memory's end, and before <see cref="Open"/>.
    /// </summary>
    public bool Read(int address, Span<byte> data) => _core.Read(address, data);

    /// <summary>
    /// Writes <paramref name="data"/> from <paramref name="address"/> on, 128 bytes a transfer, each after WREN, with no
    /// wait. True when the chip took every transfer (WEL set before each); false for an empty span, one past the memory's
    /// end, before <see cref="Open"/>, or when the chip stopped answering.
    /// </summary>
    public bool Write(int address, params ReadOnlySpan<byte> data) => _core.Write(address, data);

    /// <summary>
    /// The size of an SPI FRAM, as given: <paramref name="size"/> when it is a power of two from 512 (FM25L04B) to
    /// 2_097_152 (CY15B116QN); 0 for any other.
    /// </summary>
    public static int SizeOf(int size) => size >= 512 && size <= 2 << 20 && (size & (size - 1)) == 0 ? size : 0;
}

/// <summary>
/// The logic of <see cref="Mb85rs"/> over any <see cref="ISpiDevice"/>: its op-codes, the write enable latch and the
/// addresses. <see cref="Mb85rs"/> runs it over a <see cref="SpiDevice"/>; a test on .NET runs it over a fake chip. Its
/// members do what <see cref="Mb85rs"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device, the size and whether it is open; ChipSharp compiles it for each device type as a template, with
/// no heap and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Mb85rsCore<TDevice> : IByteMemory where TDevice : struct, ISpiDevice
{
    // the op-codes
    private const int WriteEnable = 0x06;
    private const int WriteDisable = 0x04;
    private const int ReadStatus = 0x05;
    private const int ReadData = 0x03;
    private const int WriteData = 0x02;

    // the status register: WEL, and bit 0, fixed at 0
    private const int Wel = 0x02;
    private const int Low = 0x03;

    private const int Chunk = 128;                 // the bytes of a read or a write in one transfer

    private TDevice _device;
    private readonly int _size;                    // 0 for a size that is not one of an FRAM
    private bool _open;

    /// <summary>The logic over <paramref name="device"/>, for a chip of <paramref name="size"/> bytes: nothing is sent until <see cref="Open"/>.</summary>
    public Mb85rsCore(TDevice device, int size)
    {
        _device = device;
        _size = Mb85rs.SizeOf(size);
        _open = false;
    }

    /// <inheritdoc cref="Mb85rs.Size"/>
    public readonly int Size => _size;

    /// <inheritdoc cref="Mb85rs.Open"/>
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
        _open = (enabled & Low) == Wel && (Status() & Low) == 0;
        return _open;
    }

    /// <inheritdoc cref="Mb85rs.Read"/>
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
            var header = Header(ReadData, address + next, frame);
            frame.Slice(header, count).Clear();
            _device.Transfer(frame.Slice(0, header + count));
            frame.Slice(header, count).CopyTo(data.Slice(next));
            next += count;
        }

        return true;
    }

    /// <inheritdoc cref="Mb85rs.Write"/>
    public bool Write(int address, params ReadOnlySpan<byte> data)
    {
        if (!Fits(address, data.Length))
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[4 + Chunk];
        for (var next = 0; next < data.Length;)
        {
            var count = data.Length - next < Chunk ? data.Length - next : Chunk;
            var header = Header(WriteData, address + next, frame);
            data.Slice(next, count).CopyTo(frame.Slice(header));
            Command(WriteEnable);
            if ((Status() & Low) != Wel)
            {
                return false;
            }

            _device.Transfer(frame.Slice(0, header + count));
            next += count;
        }

        return true;
    }

    /// <summary>
    /// The op-code and the address at the start of <paramref name="frame"/>, high byte first; how many bytes: 2 for 512
    /// bytes (one address byte, bit 8 in the op-code's bit 3), 3 up to 64 KB, 4 above.
    /// </summary>
    private readonly int Header(int instruction, int address, Span<byte> frame)
    {
        if (_size == 512)
        {
            frame[0] = (byte)(instruction | (address >> 5 & 0x08));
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

    /// <summary>An op-code of one byte alone.</summary>
    private void Command(int instruction)
    {
        Span<byte> bytes = stackalloc byte[1];
        bytes[0] = (byte)instruction;
        _device.Transfer(bytes);
    }

    /// <summary>Whether <paramref name="length"/> bytes (at least one) from <paramref name="address"/> are in the memory, which is open.</summary>
    private readonly bool Fits(int address, int length) => _open && address >= 0 && length > 0 && length <= _size - address;
}
