using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using ChipSharp.Abstractions;
using ChipSharp.Image.Uf2;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Simulators.Xtensa;

namespace ChipSharp.Simulators.Esp8266;

/// <summary>
/// An Espressif ESP8266EX (the WEMOS D1 Mini's ESP-12F: a 26 MHz crystal, 4 MB of flash), as chipsim's "esp8266" runs it,
/// from the facts targets/chip/esp8266.json cites (the SDKs' headers, esptool, QEMU's LX106): the core (<see cref="XtensaCpu"/>
/// on <see cref="XtensaCore.Lx106"/>: the call0 ABI, 15 interrupts, CCOUNT and CCOMPARE0), its memories and the peripherals
/// a runtime needs:
/// <list type="bullet">
/// <item>IRAM 0x40100000-0x40107FFF (the next 32 KB the flash cache's) and DRAM 0x3FFE8000-0x3FFFFFFF; the module's 4 MB
/// of SPI flash (<see cref="Flash"/>, erased but for the image's bytes from offset 0; --flash-file keeps the rest from
/// one run to the next), its first megabyte mapped at
/// 0x40200000-0x402FFFFF while the cache is on, read in whole words only (a byte or halfword load there, or in IRAM, is a
/// load/store error, EXCCAUSE 3, as on the chip; a store to the flash too); an unaligned access a load/store alignment
/// error (9: the LX106 has no unaligned access); a fetch from the flash while the cache is off stops the run. Any other
/// address is a bus error.</item>
/// <item>The ROM: a few of its functions, at their addresses (the NONOS SDK's eagle.rom.addr.v6.ld), as its code does
/// them: Cache_Read_Enable (0x40004678) and Cache_Read_Disable (0x400047F0) turn the flash's cache on and off; SPIRead
/// (0x40004B1C), SPIWrite (0x40004A4C), SPIEraseSector (0x40004A00), SPI_read_status (0x400043C8) and SPIUnlock
/// (0x40004878) work on the flash (<see cref="CallRom"/>: through the flash chip's struct the pointer at 0x3FFFC714 points
/// at, with the cache off, taking a W25Q32-class part's times). A call of any other ROM function stops the run (the
/// simulator does not have the ROM).</item>
/// <item>GPIO, the IO MUX and GPIO16 (<see cref="Esp8266Gpio"/>: interrupt 4), UART0 (<see cref="EspUart"/>, the same
/// register layout as the ESP32's UART0 (uart_register.h): FIFO, INT_*, CLKDIV, STATUS, CONF0, CONF1; its clock the bus's,
/// 52 MHz: interrupt 5), FRC1 (timer_register.h: LOAD, COUNT, CTRL, INT; counting down at the bus's clock over 1, 16 or 256,
/// its edge interrupt 9 through DPORT's EDGE_INT_ENABLE bit 1), FRC2 (its count, up), the hardware watchdog (WDT_CTL bit 0,
/// 0x60000900, on as the ROM leaves it: a run that has not stopped it within <see cref="WatchdogMilliseconds"/> stops as a
/// failure, the chip's reset; WDT_RST 0x73 feeds it) and DPORT's EDGE_INT_ENABLE, CACHE_FLASH_CTRL (bit 8: the cache on)
/// and CTL (bit 0, DOUBLE_CLK: the CPU at twice the bus's clock). Other peripheral registers keep what is written.</item>
/// </list>
/// Time: the CPU's cycles at 52 MHz (twice the crystal, where the ROM leaves it; 104 with DOUBLE_CLK), CCOUNT counting
/// them; a peripheral access 4 more. The CPU starts at the image's entry as the ROM jumps there: PS.UM, interrupts off,
/// VECBASE the ROM's (0x40000000), a1 the ROM's stack. The run stops as a failure at BREAK (the runtime's failure stop), at
/// an exception or interrupt whose vector is not the program's, at a ROM function the simulator does not have, at the
/// watchdog's reset; it has finished when the CPU waits (WAITI) with no interrupt that could wake it, once UART0 has sent
/// what it holds. Not checked against a real board (none has been tried).
/// </summary>
public sealed class Esp8266Chip : SimulatedChip, IXtensaBus
{
    private const int PeripheralCycles = 4;

    /// <summary>The bus's clock as the ROM leaves it: twice the 26 MHz crystal.</summary>
    public const long BusHertz = 52_000_000;

    /// <summary>How long the hardware watchdog the ROM leaves running lets the program run (the model's: undocumented).</summary>
    public const double WatchdogMilliseconds = 1000;

    /// <summary>The ROM's Cache_Read_Enable (eagle.rom.addr.v6.ld, esp8266.rom.ld).</summary>
    public const uint CacheReadEnable = 0x4000_4678;

    /// <summary>The ROM's Cache_Read_Disable.</summary>
    public const uint CacheReadDisable = 0x4000_47F0;

    /// <summary>The ROM's SPIRead(address, words, length): 0 when read.</summary>
    public const uint SpiRead = 0x4000_4B1C;

    /// <summary>The ROM's SPIWrite(address, words, length): 0 when written.</summary>
    public const uint SpiWrite = 0x4000_4A4C;

    /// <summary>The ROM's SPIEraseSector(sector): 0 when erased.</summary>
    public const uint SpiEraseSector = 0x4000_4A00;

    /// <summary>The ROM's SPI_read_status(chip, status): the flash's status register into *status once it is idle.</summary>
    public const uint SpiReadStatus = 0x4000_43C8;

    /// <summary>The ROM's SPIUnlock(): the flash's status register written 0.</summary>
    public const uint SpiUnlock = 0x4000_4878;

    /// <summary>
    /// The ROM's "flashchip" (eagle.rom.addr.v6.ld): a pointer to the flash chip's struct (device_id, chip_size, block_size,
    /// sector_size, page_size, status_mask), which the ROM's flash functions load first (their code: L32R of 0x3fffc714, then
    /// L32I of what it points to).
    /// </summary>
    public const uint FlashChipPointer = 0x3FFF_C714;

    /// <summary>The module's flash: the D1 Mini's ESP-12F has 4 MB.</summary>
    public const int FlashBytes = 0x40_0000;

    /// <summary>A 4 KB sector's erase, a W25Q32-class part's typical time (its datasheet's tSE: 45 ms, 400 ms at most).</summary>
    public const double SectorEraseMilliseconds = 45;

    private const uint IramStart = 0x4010_0000, IramEnd = 0x4010_8000, IramCacheEnd = 0x4011_0000;
    private const uint DramStart = 0x3FFE_8000, DramEnd = 0x4000_0000;
    private const uint FlashStart = 0x4020_0000, FlashEnd = 0x4030_0000;
    private const uint RomStart = 0x4000_0000, RomEnd = 0x4001_0000;
    private const uint DportStart = 0x3FF0_0000, DportEnd = 0x3FF0_0100;
    private const uint PeripheralStart = 0x6000_0000, PeripheralEnd = 0x6000_2000;

    private readonly XtensaCpu _cpu;
    private readonly byte[] _iram = new byte[IramCacheEnd - IramStart];
    private readonly byte[] _dram = new byte[DramEnd - DramStart];
    private readonly byte[] _flash;
    private readonly List<(int Start, int Length)> _imageInFlash = []; // the flash's bytes the image has
    private readonly Esp8266Gpio _gpio;
    private readonly EspUart _uart;
    private readonly Dictionary<uint, uint> _registers = [];
    private readonly int _imageBytes;
    private bool _cacheOn;
    private uint _edgeEnable, _dportCtl, _nmiEnable;
    private long _cpuHertz = BusHertz;
    private long _cycleFraction;
    private long _idleFraction;
    private bool _checkInterrupts = true;
    private bool _replan = true;
    private long _nextPeripheralEvent = long.MaxValue;

    // FRC1: its load, control, whether it counts (since when, from what count), its interrupt raised
    private uint _frc1Load = 0x7F_FFFF, _frc1Ctrl;
    private bool _frc1Running, _frc1Pending;
    private long _frc1Start;
    private uint _frc1StartCount;

    // FRC2: counting up from its start
    private uint _frc2Ctrl, _frc2Load;
    private long _frc2Start;

    // the hardware watchdog: on, and the tick it resets the chip at
    private uint _wdtCtl = 1;
    private long _wdtDeadline;

    private Esp8266Chip(string path, byte[] bytes)
    {
        _gpio = new Esp8266Gpio(this) { InterruptChanged = () => _replan = true };
        _uart = new EspUart(this, "UART0", false, () => BusHertz) { Changed = () => _replan = true, BusClockAlways = true };
        // the ROM's UART0 divider: 115200 baud at 80 MHz, 694, which the ROM's 52 MHz makes 74880 baud
        _uart.Write(0x14, 694);
        _cpu = new XtensaCpu(this, XtensaCore.Lx106) { InterruptStateChanged = () => _checkInterrupts = true };
        if (bytes.Length >= 4 && bytes[0] == 0x7F && bytes[1] == (byte)'E' && bytes[2] == (byte)'L' && bytes[3] == (byte)'F')
        {
            ElfFile elf;
            try
            {
                elf = ElfFile.Parse(bytes, path);
            }
            catch (ChipSharpException e)
            {
                throw new ImageException(e.Message);
            }

            if (elf.Machine != 94)
            {
                throw new ImageException($"'{path}' is not an Xtensa ELF file (e_machine {elf.Machine}).");
            }

            _flash = new byte[FlashBytes];
            Array.Fill(_flash, (byte)0xFF);
            foreach (var segment in elf.Segments.Where(s => s.Data.Length > 0))
            {
                Load(path, segment.PhysicalAddress, segment.Data, toFlash: true);
                _imageBytes += segment.Data.Length;
            }

            Entry = elf.Entry;
            Symbols = elf.Symbols;
        }
        else if (bytes.Length > 0 && bytes[0] == 0xE9)
        {
            // the flash from offset 0: the version 1 image the ROM loads, the rest mapped by the cache
            _flash = new byte[FlashBytes];
            Array.Fill(_flash, (byte)0xFF);
            bytes.AsSpan(0, Math.Min(bytes.Length, _flash.Length)).CopyTo(_flash);
            _imageInFlash.Add((0, Math.Min(bytes.Length, _flash.Length)));
            Entry = LoadVersion1(path, bytes);
            _imageBytes = bytes.Length;
        }
        else
        {
            throw new ImageException($"'{path}' is neither an ELF file nor an ESP8266 image (0xE9).");
        }

        _wdtDeadline = (long)(WatchdogMilliseconds * TicksPerSecond / 1000);
        _cpu.Pc = Entry;
        _cpu.Ps = XtensaCpu.PsUm | XtensaCpu.PsIntLevel;
        _cpu.A[0] = RomStart + 0x1000;
        _cpu.A[1] = 0x3FFF_FFE0;
        _gpio.Update();
    }

    /// <summary>Loads an ELF file or an ESP8266 flash image (the .bin chipsharp build writes) into a new ESP8266.</summary>
    public static Esp8266Chip Load(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImageException($"cannot read '{path}': {e.Message}");
        }

        return new Esp8266Chip(path, bytes);
    }

    public override string Name => "ESP8266";

    /// <summary>Where the CPU starts.</summary>
    public uint Entry { get; }

    /// <summary>The ELF's symbols; none for a flash image.</summary>
    public IReadOnlyDictionary<string, uint> Symbols { get; } = new Dictionary<string, uint>();

    /// <summary>The CPU: its registers.</summary>
    public XtensaCpu Cpu => _cpu;

    /// <summary>Whether the flash's cache is on (the ROM's Cache_Read_Enable has run, and Cache_Read_Disable not since).</summary>
    public bool CacheOn => _cacheOn;

    /// <summary>The module's SPI flash, <see cref="FlashBytes"/> from offset 0: what the ROM's flash functions wrote is in it.</summary>
    public byte[] Flash => _flash;

    /// <summary>The module's SPI flash (<see cref="Flash"/>), which the ROM's flash functions write, for --flash-file.</summary>
    public override byte[]? KeptMemory => _flash;

    /// <summary>
    /// The flash kept, but for the bytes the image has, which stay the image's (it was flashed over them, as
    /// <c>chipsharp flash</c> writes the image alone): a program flashed again finds what the one before kept.
    /// </summary>
    public override void RestoreKeptMemory(byte[] kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var image = _imageInFlash.Select(range => (range.Start, Bytes: _flash.AsSpan(range.Start, range.Length).ToArray())).ToList();
        kept.AsSpan(0, Math.Min(kept.Length, _flash.Length)).CopyTo(_flash);
        foreach (var (start, bytes) in image)
        {
            bytes.CopyTo(_flash, start);
        }
    }

    public override IReadOnlyList<GpioPort> Ports => _gpio.Ports;

    public override ISerialInput? SerialInput => _uart;

    public override SerialMonitor? SerialOutput => _uart.Output;

    public override int ImageBytes => _imageBytes;

    public override byte[] Ram => _dram;

    public override int ProgramCounter => (int)_cpu.Pc;

    public override (GpioPort Port, int Bit)? FindPin(string name) => _gpio.Find(name) ?? base.FindPin(name);

    // ---- the image

    /// <summary>The version 1 image (esptool's ESP8266ROMFirmwareImage): its segments loaded where the ROM loads them; the entry.</summary>
    private uint LoadVersion1(string path, byte[] bytes)
    {
        if (bytes.Length < 8)
        {
            throw new ImageException($"'{path}' is too short for an ESP8266 image's header (8 bytes).");
        }

        var count = bytes[1];
        var at = 8;
        byte checksum = 0xEF;
        for (var s = 0; s < count; s++)
        {
            if (at + 8 > bytes.Length)
            {
                throw new ImageException($"'{path}': segment {s} of {count} is cut short.");
            }

            var address = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4));
            if (length < 0 || at + 8 + length > bytes.Length)
            {
                throw new ImageException($"'{path}': segment {s} of {count} is cut short.");
            }

            var data = bytes.AsSpan(at + 8, length).ToArray();
            foreach (var b in data)
            {
                checksum ^= b;
            }

            Load(path, address, data, toFlash: false);
            at += 8 + length;
        }

        var padded = (at + 1 + 15) & ~15;
        if (padded > bytes.Length || bytes[padded - 1] != checksum)
        {
            throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                $"'{path}': the image's checksum is wrong (0x{checksum:x2} expected), as the ROM would find."));
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4));
    }

    private void Load(string path, uint address, byte[] data, bool toFlash)
    {
        var end = (long)address + data.Length;
        if (address >= IramStart && end <= IramEnd)
        {
            data.CopyTo(_iram, (int)(address - IramStart));
        }
        else if (address >= DramStart && end <= DramEnd)
        {
            data.CopyTo(_dram, (int)(address - DramStart));
        }
        else if (toFlash && address >= FlashStart && end <= FlashEnd)
        {
            data.CopyTo(_flash, (int)(address - FlashStart));
            _imageInFlash.Add(((int)(address - FlashStart), data.Length));
        }
        else
        {
            var flash = toFlash ? string.Create(CultureInfo.InvariantCulture, $", the flash's map 0x{FlashStart:x8}-0x{FlashEnd - 1:x8}") : "";
            throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                $"'{path}' has {data.Length} bytes at 0x{address:x8}, where the ESP8266's ROM loads nothing: IRAM 0x{IramStart:x8}-0x{IramEnd - 1:x8}, DRAM 0x{DramStart:x8}-0x{DramEnd - 1:x8}{flash}"));
        }
    }

    // ---- the bus

    public uint Fetch(uint address)
    {
        if (address >= IramStart && address + 4 <= IramCacheEnd)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(_iram.AsSpan((int)(address - IramStart)));
        }

        if (address >= FlashStart && address + 4 <= FlashEnd)
        {
            if (!_cacheOn)
            {
                throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                    $"the program fetched code from the flash (0x{address:x8}) before its cache is on: the ROM's Cache_Read_Enable has not run"));
            }

            return BinaryPrimitives.ReadUInt32LittleEndian(_flash.AsSpan((int)(address - FlashStart)));
        }

        throw new XtensaBusError(address, XtensaCpu.InstrPifAddressError, string.Create(CultureInfo.InvariantCulture,
            $"an instruction fetch from 0x{address:x8}, where the ESP8266 has no memory the simulator has"));
    }

    public uint Read(uint address, int size)
    {
        if (address >= DramStart && address < DramEnd)
        {
            Aligned(address, size);
            var offset = (int)(address - DramStart);
            return size switch
            {
                1 => _dram[offset],
                2 => BinaryPrimitives.ReadUInt16LittleEndian(_dram.AsSpan(offset)),
                _ => BinaryPrimitives.ReadUInt32LittleEndian(_dram.AsSpan(offset)),
            };
        }

        if (address >= IramStart && address < IramCacheEnd)
        {
            WordsOnly(address, size, "IRAM");
            return BinaryPrimitives.ReadUInt32LittleEndian(_iram.AsSpan((int)(address - IramStart)));
        }

        if (address >= FlashStart && address < FlashEnd && _cacheOn)
        {
            WordsOnly(address, size, "the flash");
            return BinaryPrimitives.ReadUInt32LittleEndian(_flash.AsSpan((int)(address - FlashStart)));
        }

        if (InPeripherals(address))
        {
            return Narrow(ReadRegister(address & ~3u), (int)(address & 3) * 8, size);
        }

        throw new XtensaBusError(address, XtensaCpu.LoadStorePifAddressError, string.Create(CultureInfo.InvariantCulture,
            $"a load of {size} bytes from 0x{address:x8}, where the ESP8266 has no memory or register the simulator has"));
    }

    public void Write(uint address, int size, uint value)
    {
        if (address >= DramStart && address < DramEnd)
        {
            Aligned(address, size);
            var offset = (int)(address - DramStart);
            switch (size)
            {
                case 1: _dram[offset] = (byte)value; break;
                case 2: BinaryPrimitives.WriteUInt16LittleEndian(_dram.AsSpan(offset), (ushort)value); break;
                default: BinaryPrimitives.WriteUInt32LittleEndian(_dram.AsSpan(offset), value); break;
            }

            return;
        }

        if (address >= IramStart && address < IramCacheEnd)
        {
            WordsOnly(address, size, "IRAM");
            BinaryPrimitives.WriteUInt32LittleEndian(_iram.AsSpan((int)(address - IramStart)), value);
            return;
        }

        if (InPeripherals(address))
        {
            var shift = (int)(address & 3) * 8;
            var mask = size == 4 ? uint.MaxValue : ((1u << (8 * size)) - 1) << shift;
            var old = size == 4 ? 0 : ReadRegister(address & ~3u);
            WriteRegister(address & ~3u, (old & ~mask) | ((value << shift) & mask));
            return;
        }

        if (address >= FlashStart && address < FlashEnd)
        {
            throw new XtensaBusError(address, XtensaCpu.LoadStoreError, string.Create(CultureInfo.InvariantCulture,
                $"a store to the flash's map (0x{address:x8}), which the cache only reads"));
        }

        throw new XtensaBusError(address, XtensaCpu.LoadStorePifAddressError, string.Create(CultureInfo.InvariantCulture,
            $"a store of {size} bytes to 0x{address:x8}, where the ESP8266 has no memory or register the simulator has"));
    }

    public int AccessCycles(uint address) => InPeripherals(address) ? PeripheralCycles : 0;

    public bool HoldsProgram(uint address) => (address >= IramStart && address < IramEnd) ||
        (_cacheOn && address >= FlashStart && address < FlashEnd);

    private static bool InPeripherals(uint address) =>
        (address >= PeripheralStart && address < PeripheralEnd) || (address >= DportStart && address < DportEnd);

    private static void Aligned(uint address, int size)
    {
        if ((address & (uint)(size - 1)) != 0)
        {
            throw new XtensaBusError(address, XtensaCpu.LoadStoreAlignment, string.Create(CultureInfo.InvariantCulture,
                $"an unaligned access of {size} bytes at 0x{address:x8} (the LX106 has no unaligned loads or stores)"));
        }
    }

    private static void WordsOnly(uint address, int size, string memory)
    {
        if (size != 4)
        {
            throw new XtensaBusError(address, XtensaCpu.LoadStoreError, string.Create(CultureInfo.InvariantCulture,
                $"a load or store of {size} bytes at 0x{address:x8}: {memory} is read and written in whole words only"));
        }

        Aligned(address, size);
    }

    private static uint Narrow(uint word, int shift, int size) => (word >> shift) & (size == 4 ? uint.MaxValue : (1u << (8 * size)) - 1);

    private uint ReadRegister(uint address)
    {
        switch (address)
        {
            case DportStart: return _nmiEnable;
            case DportStart + 0x04: return _edgeEnable;
            case DportStart + 0x0C: return _cacheOn ? 1u << 8 : 0;
            case DportStart + 0x14: return _dportCtl;
            case >= PeripheralStart and < PeripheralStart + 0x80: return _uart.Read(address - PeripheralStart);
            case >= 0x6000_0300 and < 0x6000_0380: return _gpio.Read(address - 0x6000_0300);
            case 0x6000_0600: return _frc1Load;
            case 0x6000_0604: return Frc1Count();
            case 0x6000_0608: return _frc1Ctrl | (_frc1Pending ? 1u << 8 : 0);
            case 0x6000_0620: return _frc2Load;
            case 0x6000_0624: return Frc2Count();
            case 0x6000_0628: return _frc2Ctrl;
            case >= 0x6000_0700 and < 0x6000_0800 when _gpio.ReadRtc(address - 0x6000_0700) is { } rtc: return rtc;
            case >= 0x6000_0800 and < 0x6000_0848: return _gpio.ReadIoMux(address - 0x6000_0800);
            case 0x6000_0900: return _wdtCtl;
            default: return _registers.GetValueOrDefault(address);
        }
    }

    private void WriteRegister(uint address, uint value)
    {
        switch (address)
        {
            case DportStart: _nmiEnable = value; break;
            case DportStart + 0x04: _edgeEnable = value; _replan = true; break;
            case DportStart + 0x14:
                _dportCtl = value;
                _cpuHertz = (value & 1) != 0 ? 2 * BusHertz : BusHertz;
                break;
            case >= PeripheralStart and < PeripheralStart + 0x80: _uart.Write(address - PeripheralStart, value); _replan = true; break;
            case >= 0x6000_0300 and < 0x6000_0380: _gpio.Write(address - 0x6000_0300, value); _replan = true; break;
            case 0x6000_0600: _frc1Load = value & 0x7F_FFFF; RestartFrc1(); break;
            case 0x6000_0604: break;
            case 0x6000_0608:
                {
                    var wasRunning = (_frc1Ctrl & 0x80) != 0;
                    _frc1Ctrl = value & 0xFF;
                    if ((value & 0x80) == 0)
                    {
                        _frc1Running = false;
                    }
                    else if (!wasRunning)
                    {
                        RestartFrc1();
                    }

                    _replan = true;
                    break;
                }
            case 0x6000_060C:
                if ((value & 1) != 0)
                {
                    _frc1Pending = false;
                    _replan = true;
                }

                break;
            case 0x6000_0620: _frc2Load = value; _frc2Start = Ticks; break;
            case 0x6000_0628: _frc2Ctrl = value & 0xFF; _frc2Start = Ticks; break;
            case >= 0x6000_0700 and < 0x6000_0800 when _gpio.WriteRtc(address - 0x6000_0700, value): break;
            case >= 0x6000_0800 and < 0x6000_0848: _gpio.WriteIoMux(address - 0x6000_0800, value); break;
            case 0x6000_0900:
                _wdtCtl = value;
                _wdtDeadline = (value & 1) != 0 ? Ticks + (long)(WatchdogMilliseconds * TicksPerSecond / 1000) : long.MaxValue;
                _replan = true;
                break;
            case 0x6000_0914:
                if (value == 0x73 && (_wdtCtl & 1) != 0)
                {
                    _wdtDeadline = Ticks + (long)(WatchdogMilliseconds * TicksPerSecond / 1000);
                    _replan = true;
                }

                break;
            default: _registers[address] = value; break;
        }
    }

    // ---- FRC1 and FRC2

    private long Frc1Divider => (_frc1Ctrl & 0x3F) switch { 4 => 16, 8 => 256, _ => 1 };

    private double TicksPerCount(long divider) => (double)TicksPerSecond * divider / BusHertz;

    private void RestartFrc1()
    {
        _frc1Start = Ticks;
        _frc1StartCount = _frc1Load;
        _frc1Running = (_frc1Ctrl & 0x80) != 0;
        _replan = true;
    }

    private uint Frc1Count()
    {
        if (!_frc1Running)
        {
            return _frc1StartCount;
        }

        var counted = (long)((Ticks - _frc1Start) / TicksPerCount(Frc1Divider));
        return (uint)Math.Max(0, _frc1StartCount - counted);
    }

    private long Frc1Event => _frc1Running ? _frc1Start + (long)Math.Ceiling(Math.Max(_frc1StartCount, 1) * TicksPerCount(Frc1Divider)) : long.MaxValue;

    private uint Frc2Count()
    {
        if ((_frc2Ctrl & 0x80) == 0)
        {
            return _frc2Load;
        }

        var divider = (_frc2Ctrl & 0x3F) switch { 4 => 16L, 8 => 256L, _ => 1L };
        return unchecked(_frc2Load + (uint)(long)((Ticks - _frc2Start) / TicksPerCount(divider)));
    }

    // ---- running

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected override void Step(long limit)
    {
        if (_replan)
        {
            Replan();
        }

        if (_cpu.Waiting)
        {
            Sleep(limit);
            return;
        }

        var deadline = Math.Min(limit, _nextPeripheralEvent);
        var hooks = Hooks is not null;
        var profiler = Profiler;
        while (true)
        {
            if (_checkInterrupts)
            {
                _checkInterrupts = false;
                AddCycles(_cpu.TakeInterrupt());
            }

            var pc = _cpu.Pc;
            if (pc >= RomStart && pc < RomEnd)
            {
                // a ROM function: done at once, its time counted, back to a0
                if (!CallRom(pc))
                {
                    return;
                }
            }
            else
            {
                if (hooks)
                {
                    RunHook((int)pc);
                }

                var stackPointer = _cpu.A[1];
                var cycles = _cpu.Step();
                profiler?.Executed((int)pc, cycles, (int)stackPointer);
                AddCycles(cycles);
                if (_cpu.BreakHit)
                {
                    var (s, t) = _cpu.BreakOperands;
                    Fail(string.Create(CultureInfo.InvariantCulture,
                        $"the program hit a breakpoint (BREAK {s}, {t}) at pc 0x{pc:x8}, as a runtime does on a fatal error"));
                    return;
                }
            }

            if (StopReason is not null)
            {
                return;
            }

            if (_replan)
            {
                Replan();
                deadline = Math.Min(limit, _nextPeripheralEvent);
            }

            if (_cpu.Waiting || Ticks >= deadline || Ticks >= StepLimit)
            {
                break;
            }
        }

        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }
    }

    // ---- the ROM's functions

    /// <summary>
    /// The ROM function at <paramref name="pc"/>, done as the ROM's code does it (call0: the arguments in a2-a4, the result
    /// in a2, back to a0), its time passing as the CPU's cycles (CCOUNT counts on, the interrupts wait); false when the run
    /// stopped: a function the simulator does not have, or one called as it would not work on the chip.
    /// </summary>
    private bool CallRom(uint pc)
    {
        uint result;
        double microseconds;
        switch (pc)
        {
            case CacheReadEnable:
                // Cache_Read_Enable(0, 0, 1): the first megabyte of the flash mapped at 0x40200000
                _cacheOn = true;
                _cpu.Pc = _cpu.A[0];
                RomCycles(60);
                return true;
            case CacheReadDisable:
                _cacheOn = false;
                _cpu.Pc = _cpu.A[0];
                RomCycles(60);
                return true;
            case SpiRead or SpiWrite or SpiEraseSector or SpiReadStatus or SpiUnlock:
                if (!FlashCall(pc, out result, out microseconds))
                {
                    return false;
                }

                break;
            default:
                Fail(string.Create(CultureInfo.InvariantCulture,
                    $"the program called the ROM at 0x{pc:x8}: a ROM function the simulator does not have"));
                return false;
        }

        _cpu.A[2] = result;
        _cpu.Pc = _cpu.A[0];
        RomCycles((long)Math.Round(microseconds * _cpuHertz / 1_000_000));
        return true;
    }

    /// <summary>
    /// One of the ROM's flash functions (<see cref="SpiRead"/> and the others), as its code does it: the cache must be off
    /// (SPI0 is the cache's; the SDKs turn it off first), and the flash chip's sizes come from the struct the pointer at
    /// <see cref="FlashChipPointer"/> points to (SPI_read_status: from the struct a2 points to), which must be in RAM.
    /// Each refuses (1) an address past chip_size, SPIEraseSector a sector past chip_size / sector_size, SPIWrite a length
    /// not a whole number of words (SPI_page_program's check); the words are read from and written to 4-byte aligned RAM.
    /// The flash's times (a W25Q32-class part's, typical): a sector's erase <see cref="SectorEraseMilliseconds"/>, a page
    /// program command (32 bytes at most: SPI_page_program's) 30 us and 2.5 us a byte, a read 0.1 us a byte, the status
    /// register's write 10 ms.
    /// </summary>
    private bool FlashCall(uint pc, out uint result, out double microseconds)
    {
        result = 1;
        microseconds = 1;
        var name = pc switch
        {
            SpiRead => "SPIRead",
            SpiWrite => "SPIWrite",
            SpiEraseSector => "SPIEraseSector",
            SpiReadStatus => "SPI_read_status",
            _ => "SPIUnlock",
        };
        if (_cacheOn)
        {
            Fail($"the program called the ROM's {name} with the flash's cache on: the cache reads the flash through SPI0, " +
                "which the ROM's flash functions drive (the SDKs call Cache_Read_Disable first)");
            return false;
        }

        var chipAddress = pc == SpiReadStatus ? _cpu.A[2] : DramWord(FlashChipPointer);
        if (!InRam(chipAddress, 24))
        {
            Fail(pc == SpiReadStatus
                ? string.Create(CultureInfo.InvariantCulture,
                    $"the ROM's {name} got 0x{chipAddress:x8} for the flash chip's struct, which is not 24 bytes of RAM")
                : string.Create(CultureInfo.InvariantCulture,
                    $"the ROM's {name} found 0x{chipAddress:x8} at 0x{FlashChipPointer:x8} (its flashchip), not a pointer to the flash chip's struct in RAM"));
            return false;
        }

        var chipSize = RamWord(chipAddress + 4);
        var sectorSize = RamWord(chipAddress + 12);
        var pageSize = RamWord(chipAddress + 16);
        var (a2, a3, a4) = (_cpu.A[2], _cpu.A[3], _cpu.A[4]);
        switch (pc)
        {
            case SpiRead:
                if ((ulong)a2 + a4 <= chipSize)
                {
                    var words = (a4 + 3) / 4;
                    if (!RamWords(name, a3, words))
                    {
                        return false;
                    }

                    for (var i = 0u; i < words; i++)
                    {
                        var word = 0u;
                        for (var b = 0; b < 4; b++)
                        {
                            word |= (uint)_flash[(a2 + 4 * i + b) % FlashBytes] << (8 * b);
                        }

                        SetRamWord(a3 + 4 * i, word);
                    }

                    result = 0;
                    microseconds = 1 + 0.1 * a4;
                }

                break;
            case SpiWrite:
                if ((ulong)a2 + a4 <= chipSize && (a4 & 3) == 0)
                {
                    if (pageSize == 0)
                    {
                        Fail($"the ROM's {name} divides by the flash chip's page_size, which is 0");
                        return false;
                    }

                    if (!RamWords(name, a3, a4 / 4))
                    {
                        return false;
                    }

                    microseconds = 0;
                    for (var done = 0u; done < a4;)
                    {
                        var at = a2 + done;
                        var take = Math.Min(Math.Min(32u, pageSize - at % pageSize), a4 - done);
                        for (var i = 0u; i < take; i++)
                        {
                            var word = RamWord(a3 + ((done + i) & ~3u));
                            _flash[(at + i) % FlashBytes] &= (byte)(word >> (int)(8 * ((done + i) & 3)));
                        }

                        microseconds += 30 + 2.5 * take;
                        done += take;
                    }

                    result = 0;
                }

                break;
            case SpiEraseSector:
                if (sectorSize == 0)
                {
                    Fail($"the ROM's {name} divides by the flash chip's sector_size, which is 0");
                    return false;
                }

                if (a2 < chipSize / sectorSize && (a2 * sectorSize & 0xFFF) == 0)
                {
                    var at = (int)(a2 * sectorSize % FlashBytes);
                    _flash.AsSpan(at, 4096).Fill(0xFF);
                    result = 0;
                    microseconds = SectorEraseMilliseconds * 1000;
                }

                break;
            case SpiReadStatus:
                // nothing protected, not busy
                if (!RamWords(name, a3, 1))
                {
                    return false;
                }

                SetRamWord(a3, 0);
                result = 0;
                microseconds = 2;
                break;
            default:
                // SPIUnlock: the status register written 0
                result = 0;
                microseconds = 10_000;
                break;
        }

        return true;
    }

    /// <summary>The ROM's time: CCOUNT counts the cycles, and the simulated time passes.</summary>
    private void RomCycles(long cycles)
    {
        _cpu.Idle((ulong)cycles);
        AddCycles((int)cycles);
        _checkInterrupts = true;
    }

    private static bool InRam(uint address, uint bytes) => (address & 3) == 0 &&
        ((address >= DramStart && (ulong)address + bytes <= DramEnd) || (address >= IramStart && (ulong)address + bytes <= IramEnd));

    /// <summary>True when <paramref name="words"/> words at <paramref name="address"/> are aligned RAM; else the run stops.</summary>
    private bool RamWords(string function, uint address, uint words)
    {
        if (InRam(address, 4 * words))
        {
            return true;
        }

        Fail(string.Create(CultureInfo.InvariantCulture,
            $"the ROM's {function} got 0x{address:x8} for {4 * words} bytes of words, which are not 4-byte aligned RAM"));
        return false;
    }

    private uint DramWord(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(_dram.AsSpan((int)(address - DramStart)));

    private uint RamWord(uint address) => address >= DramStart
        ? DramWord(address)
        : BinaryPrimitives.ReadUInt32LittleEndian(_iram.AsSpan((int)(address - IramStart)));

    private void SetRamWord(uint address, uint value)
    {
        var to = address >= DramStart ? _dram.AsSpan((int)(address - DramStart)) : _iram.AsSpan((int)(address - IramStart));
        BinaryPrimitives.WriteUInt32LittleEndian(to, value);
    }

    private void AddCycles(int cycles)
    {
        _cycleFraction += cycles * TicksPerSecond;
        if (_cycleFraction >= _cpuHertz)
        {
            var ticks = _cycleFraction / _cpuHertz;
            Ticks += ticks;
            _cycleFraction -= ticks * _cpuHertz;
        }
    }

    private void Sleep(long limit)
    {
        if (_cpu.PendingLevel() > 0)
        {
            _cpu.Waiting = false;
            _checkInterrupts = true;
            return;
        }

        var serial = _uart.NextEvent;
        long next;
        if (!AnyInterruptCouldWake())
        {
            next = Math.Min(serial, _wdtDeadline);
            if (next == long.MaxValue)
            {
                Finish("the program has finished: the CPU waits for an interrupt (WAITI) with interrupts off (none enabled above PS.INTLEVEL)");
                return;
            }
        }
        else
        {
            next = Math.Min(Math.Min(serial, _wdtDeadline), NextWakeEvent());
            if (next == long.MaxValue && !(InputsAhead && InputsCouldWake()))
            {
                Finish("the program has finished: the CPU waits for an interrupt (WAITI) that nothing can raise any more");
                return;
            }
        }

        var to = Math.Min(Math.Min(limit, StepLimit), next);
        if (to > Ticks)
        {
            Idle(to - Ticks);
        }

        if (Ticks >= Math.Min(next, _nextPeripheralEvent))
        {
            AdvancePeripherals();
        }
    }

    private void Idle(long ticks)
    {
        _idleFraction += ticks * _cpuHertz;
        var cycles = _idleFraction / TicksPerSecond;
        _idleFraction -= cycles * TicksPerSecond;
        _cpu.Idle((ulong)cycles);
        Ticks += ticks;
    }

    private bool AnyInterruptCouldWake() =>
        _cpu.Wakes(6) || (_cpu.Wakes(9) && _frc1Running && (_edgeEnable & 2) != 0) ||
        (_cpu.Wakes(4) && (_gpio.InterruptPending || _gpio.InterruptsOn)) ||
        (_cpu.Wakes(5) && (_uart.InterruptPending || _uart.ReceiveInterrupts));

    private long NextWakeEvent()
    {
        var next = long.MaxValue;
        if (_cpu.Wakes(6))
        {
            var cycles = _cpu.CyclesToWakingCompare();
            if (cycles != ulong.MaxValue)
            {
                next = Ticks + (long)Math.Ceiling(cycles * (double)TicksPerSecond / _cpuHertz);
            }
        }

        if (_cpu.Wakes(9) && (_edgeEnable & 2) != 0)
        {
            next = Math.Min(next, Frc1Event);
        }

        return next;
    }

    private bool InputsCouldWake() => (_cpu.Wakes(4) && _gpio.InterruptsOn) || (_cpu.Wakes(5) && _uart.ReceiveInterrupts);

    private void AdvancePeripherals()
    {
        _uart.Advance();
        if (_frc1Running && Ticks >= Frc1Event)
        {
            var at = Frc1Event;
            _frc1Pending = true;
            // autoload (CTRL bit 6) counts again from LOAD; else on from its 23 bits' end
            _frc1Start = at;
            _frc1StartCount = (_frc1Ctrl & 0x40) != 0 ? _frc1Load : 0x7F_FFFF;
        }

        if (Ticks >= _wdtDeadline)
        {
            Fail(string.Create(CultureInfo.InvariantCulture,
                $"the hardware watchdog reset the chip: the program did not stop it (WDT_CTL bit 0, 0x60000900) or feed it within {WatchdogMilliseconds} ms"));
        }

        Replan();
    }

    private void Replan()
    {
        _replan = false;
        uint lines = 0;
        if (_gpio.InterruptPending)
        {
            lines |= 1u << 4;
        }

        if (_uart.InterruptPending)
        {
            lines |= 1u << 5;
        }

        if (_frc1Pending && (_edgeEnable & 2) != 0)
        {
            lines |= 1u << 9;
        }

        _cpu.SetLines(lines);
        _nextPeripheralEvent = Math.Min(Math.Min(_uart.NextEvent, Frc1Event), _wdtDeadline);
        _checkInterrupts = true;
    }
}
