using System.Globalization;
using System.Text;
using ChipSharp.Simulators.RiscV;

namespace ChipSharp.Simulators.Esp32c5;

/// <summary>
/// The ROM functions a start-up might call, done in C# instead of the ROM's code (the simulator has no copy of it), at
/// their addresses in components/esp_rom/esp32c5/ld/esp32c5.rom.ld and esp32c5.rom.libc.ld: rtc_get_reset_reason
/// (1, power-on), ets_printf (%d %i %u %x %X %c %s %p %%, with widths, zero padding and l; to UART0, as the ROM's console
/// writes), ets_delay_us (the time passes; interrupts come in between), ets_get_cpu_frequency and ets_update_cpu_frequency (the
/// ROM's ticks a microsecond), uart_tx_one_char (to UART0), uart_tx_flush (waits for UART0 to send what it holds),
/// ets_install_putc1, ets_install_putc2, ets_install_uart_printf and ets_install_usb_printf (nothing to do),
/// software_reset and software_reset_cpu (they stop the run: the chip would start again), memset and strlen; and the SPI
/// flash's, on a flash of their own (<see cref="SpiFlash"/>: the ESP image at its place and the rest erased, as big as
/// its header says, <see cref="PlaceImage"/>; an ELF file's, 2 MB erased), bounded by the ROM's flash chip's chip_size
/// in SRAM as the ROM leaves it (2 MB until the program writes another): esp_rom_spiflash_config_readmode (the simulated
/// flash reads alike in every mode), esp_rom_spiflash_unlock, esp_rom_spiflash_erase_sector (4 KB, 30 ms), esp_rom_spiflash_write (an address,
/// length and buffer that are multiples of 4, as the ROM takes them; a NOR flash's write, which only clears bits; 0.5 ms a
/// 256-byte page) and esp_rom_spiflash_read (the same), each returning 0 (ESP_ROM_SPIFLASH_RESULT_OK) or 1 (_ERR: an
/// address past the flash, a sector erased or a write not unlocked first) and printing what it erased and wrote
/// ("flash: erased 4096 bytes at 0x00100000"). Each returns to ra. A call of any other ROM address stops the run as a
/// failure, saying which. The ESP32-C6's ROM has the same functions at its own addresses (<see cref="Esp32c6Functions"/>),
/// and the ESP32-C3's (<see cref="Esp32c3Functions"/>).
/// </summary>
/// <param name="functions">The ROM's functions by address: the C5's (<see cref="Names"/>) when null.</param>
internal sealed class Esp32c5Rom(IEspRomChip chip, IReadOnlyDictionary<uint, string>? functions = null)
{
    /// <summary>
    /// The ESP32-C6's ROM functions, at their addresses in components/esp_rom/esp32c6/ld/esp32c6.rom.ld (v6.1.1):
    /// rtc_get_reset_reason 0x18, ets_printf 0x28, ets_install_putc1 0x2c, ets_install_putc2 0x30,
    /// ets_install_uart_printf 0x34, ets_install_usb_printf 0x38, ets_delay_us 0x40, ets_get_cpu_frequency 0x44,
    /// ets_update_cpu_frequency 0x48, uart_tx_one_char 0x58, uart_tx_flush 0x74, software_reset 0x90, software_reset_cpu
    /// 0x94, the SPI flash's _esp_rom_spiflash_erase_sector 0x128, _write 0x130, _read 0x134 (the ROM's internal ones,
    /// which ESP-IDF wraps), the public esp_rom_spiflash_erase_sector 0x144, _write 0x14c and _read 0x150 (the storage
    /// area's), esp_rom_spiflash_unlock 0x154, and esp32c6.rom.libc.ld's memset 0x4a8 and strlen 0x4c8.
    /// </summary>
    public static IReadOnlyDictionary<uint, string> Esp32c6Functions { get; } = new Dictionary<uint, string>
    {
        [0x4000_0018] = "rtc_get_reset_reason", [0x4000_0028] = "ets_printf", [0x4000_002C] = "ets_install_putc1",
        [0x4000_0030] = "ets_install_putc2", [0x4000_0034] = "ets_install_uart_printf",
        [0x4000_0038] = "ets_install_usb_printf", [0x4000_0040] = "ets_delay_us", [0x4000_0044] = "ets_get_cpu_frequency",
        [0x4000_0048] = "ets_update_cpu_frequency", [0x4000_0058] = "uart_tx_one_char", [0x4000_0074] = "uart_tx_flush",
        [0x4000_0090] = "software_reset", [0x4000_0094] = "software_reset_cpu",
        [0x4000_0128] = "esp_rom_spiflash_erase_sector", [0x4000_0130] = "esp_rom_spiflash_write",
        [0x4000_0134] = "esp_rom_spiflash_read", [0x4000_0154] = "esp_rom_spiflash_unlock", [0x4000_04A8] = "memset",
        [0x4000_0144] = "esp_rom_spiflash_erase_sector", [0x4000_014C] = "esp_rom_spiflash_write",
        [0x4000_0150] = "esp_rom_spiflash_read", [0x4000_017C] = "esp_rom_spiflash_config_readmode",
        [0x4000_04C8] = "strlen",
    };

    /// <summary>
    /// The ESP32-C3's ROM functions, at their addresses in components/esp_rom/esp32c3/ld/esp32c3.rom.ld (v6.1.1):
    /// rtc_get_reset_reason 0x18, ets_printf 0x40, ets_install_putc1 0x44, ets_install_uart_printf 0x48, ets_install_putc2
    /// 0x4c, ets_delay_us 0x50, uart_tx_one_char 0x68, uart_tx_flush 0x80, software_reset 0x90, software_reset_cpu 0x94,
    /// the SPI flash's esp_rom_spiflash_erase_sector 0x128, _write 0x12c, _read 0x130 and _unlock 0x140,
    /// ets_get_cpu_frequency 0x584 and ets_update_cpu_frequency 0x588, and esp32c3.rom.libc.ld's memset 0x354 and strlen
    /// 0x374. The C3's ROM has no ets_install_usb_printf.
    /// </summary>
    public static IReadOnlyDictionary<uint, string> Esp32c3Functions { get; } = new Dictionary<uint, string>
    {
        [0x4000_0018] = "rtc_get_reset_reason", [0x4000_0040] = "ets_printf", [0x4000_0044] = "ets_install_putc1",
        [0x4000_0048] = "ets_install_uart_printf", [0x4000_004C] = "ets_install_putc2", [0x4000_0050] = "ets_delay_us",
        [0x4000_0068] = "uart_tx_one_char", [0x4000_0080] = "uart_tx_flush", [0x4000_0090] = "software_reset",
        [0x4000_0094] = "software_reset_cpu", [0x4000_0128] = "esp_rom_spiflash_erase_sector",
        [0x4000_012C] = "esp_rom_spiflash_write", [0x4000_0130] = "esp_rom_spiflash_read",
        [0x4000_0140] = "esp_rom_spiflash_unlock", [0x4000_0354] = "memset", [0x4000_0374] = "strlen",
        [0x4000_0584] = "ets_get_cpu_frequency", [0x4000_0588] = "ets_update_cpu_frequency",
        [0x4000_0154] = "esp_rom_spiflash_config_readmode",
    };

    private readonly IReadOnlyDictionary<uint, string> _functions = functions ?? Functions;

    private static readonly Dictionary<uint, string> Functions = new()
    {
        [0x4000_0018] = "rtc_get_reset_reason", [0x4000_0024] = "ets_printf", [0x4000_0028] = "ets_install_putc1",
        [0x4000_002C] = "ets_install_putc2", [0x4000_0030] = "ets_install_uart_printf",
        [0x4000_0034] = "ets_install_usb_printf", [0x4000_003C] = "ets_delay_us", [0x4000_0040] = "ets_get_cpu_frequency",
        [0x4000_0044] = "ets_update_cpu_frequency", [0x4000_0054] = "uart_tx_one_char", [0x4000_0074] = "uart_tx_flush",
        [0x4000_0094] = "software_reset", [0x4000_0098] = "software_reset_cpu", [0x4000_04B8] = "memset",
        [0x4000_04D8] = "strlen", [0x4000_0154] = "esp_rom_spiflash_erase_sector",
        [0x4000_015C] = "esp_rom_spiflash_write", [0x4000_0160] = "esp_rom_spiflash_read",
        [0x4000_0164] = "esp_rom_spiflash_unlock", [0x4000_018C] = "esp_rom_spiflash_config_readmode",
    };

    /// <summary>
    /// The SPI flash's size when no image says another: 2 MB, the least the modules have, and the size the ROM's flash
    /// functions take until a program tells them the board's (<see cref="PlaceImage"/>).
    /// </summary>
    public const int SpiFlashSize = 2 * 1024 * 1024;

    private byte[]? _spiFlash;
    private int _spiFlashSize = SpiFlashSize;
    private bool _unlocked;
    private uint _chipData;

    /// <summary>The SPI flash the esp_rom_spiflash functions erase, write and read; erased (0xFF) until they do.</summary>
    public byte[] SpiFlash => _spiFlash ??= Erased(_spiFlashSize);

    private static byte[] Erased(int size)
    {
        var flash = new byte[size];
        Array.Fill(flash, (byte)0xFF);
        return flash;
    }

    /// <summary>
    /// The flash as the chip's would be after esptool wrote <paramref name="image"/> (an ESP image's bytes): the image at
    /// <paramref name="romOffset"/>, the ROM's boot offset, or at 0x10000 for an app (ESP-IDF's bootloader starts it
    /// there: an app has the bootloader's zero-length segments, a ROM-direct image none), the rest erased, the flash as
    /// big as the header says (its byte 3's high nibble: 1 MB times 2 to its power, at most 16 MB). And the ROM's flash
    /// data as the ROM leaves it in SRAM: the pointer at <paramref name="legacyData"/> (rom_spiflash_legacy_data) to its
    /// flash chip (esp_rom_spiflash_chip_t) 64 bytes below, whose chip_size, 2 MB, bounds the flash functions until a
    /// program writes the board's (as ESP-IDF's bootloader_flash_update_size does). A flash file restored after this
    /// (--flash-file) takes the image's place. Without an image (an ELF file) the flash is erased, 2 MB.
    /// </summary>
    public void PlaceImage(byte[]? image, uint romOffset, uint legacyData, bool app)
    {
        if (image is { Length: >= 24 } && image[0] == 0xE9)
        {
            _spiFlashSize = Math.Min(16 << 20, (1 << 20) << Math.Min(4, image[3] >> 4));
            _spiFlash = null;
            var offset = app ? 0x10000 : (int)romOffset;
            if (offset + image.Length <= SpiFlash.Length)
            {
                image.CopyTo(SpiFlash, offset);
            }
        }

        _chipData = legacyData - 64;
        chip.Write(legacyData, 4, _chipData);
        chip.Write(_chipData, 4, 0x0016_40EF);          // device_id: a W25Q-class part's JEDEC id
        chip.Write(_chipData + 4, 4, SpiFlashSize);      // chip_size
        chip.Write(_chipData + 8, 4, 64 * 1024);         // block_size
        chip.Write(_chipData + 12, 4, 4096);             // sector_size
        chip.Write(_chipData + 16, 4, 256);              // page_size
        chip.Write(_chipData + 20, 4, 0xFFFF);           // status_mask
    }

    /// <summary>
    /// The size the ROM's flash functions take: their flash chip's chip_size (<see cref="PlaceImage"/>), never more than
    /// the flash has; the flash's own size without one.
    /// </summary>
    private long RomChipSize => _chipData == 0 ? SpiFlash.Length : Math.Min(SpiFlash.Length, chip.Read(_chipData + 4, 4));

    private uint _ticksPerMicrosecond = 48;
    private long? _waitUntil;

    /// <summary>The functions the simulator has, by address.</summary>
    public static IReadOnlyDictionary<uint, string> Names => Functions;

    /// <summary>Runs the ROM function at <paramref name="address"/> and returns to ra; its cycles.</summary>
    public int Call(uint address, RiscVCpu cpu)
    {
        var a0 = cpu.X[10];
        var cycles = 20;
        switch (_functions.GetValueOrDefault(address))
        {
            case "rtc_get_reset_reason":
                cpu.X[10] = 1;
                break;
            case "ets_printf":
                var text = Format(cpu);
                foreach (var b in text)
                {
                    chip.RomPutChar(b);
                }

                cpu.X[10] = (uint)text.Length;
                cycles += 10 * text.Length;
                break;
            case "ets_install_putc1" or "ets_install_putc2" or "ets_install_uart_printf" or "ets_install_usb_printf":
                break;
            case "ets_delay_us":
                _waitUntil ??= chip.Ticks + (long)a0 * SimulatedChip.TicksPerSecond / 1_000_000;
                if (Wait(_waitUntil.Value, out cycles))
                {
                    return cycles;
                }

                _waitUntil = null;
                break;
            case "ets_get_cpu_frequency":
                cpu.X[10] = _ticksPerMicrosecond;
                break;
            case "ets_update_cpu_frequency":
                _ticksPerMicrosecond = a0;
                break;
            case "uart_tx_one_char":
                chip.RomPutChar((byte)a0);
                cpu.X[10] = 0;
                break;
            case "uart_tx_flush":
                if (Wait(chip.UartIdleTick, out cycles))
                {
                    return cycles;
                }

                break;
            case "software_reset" or "software_reset_cpu":
                throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                    $"the program reset the chip ({_functions[address]} in the ROM, called from 0x{cpu.X[1] - 4:x8}): it would start again"));
            case "memset":
                for (uint i = 0; i < cpu.X[12]; i++)
                {
                    chip.Write(a0 + i, 1, cpu.X[11]);
                }

                cycles += (int)(cpu.X[12] / 4);
                break;
            case "esp_rom_spiflash_config_readmode":
                // the read mode: the simulated flash reads alike in every mode
                cpu.X[10] = 0;
                break;
            case "esp_rom_spiflash_unlock":
                _unlocked = true;
                cpu.X[10] = 0;
                break;
            case "esp_rom_spiflash_erase_sector":
                cpu.X[10] = 1;
                if (_unlocked && a0 < RomChipSize / 4096)
                {
                    Array.Fill(SpiFlash, (byte)0xFF, (int)a0 * 4096, 4096);
                    chip.Print(string.Create(CultureInfo.InvariantCulture, $"flash: erased 4096 bytes at 0x{a0 * 4096:x8}"));
                    cpu.X[10] = 0;
                    cycles += (int)(chip.CpuHertz * 30 / 1000);
                }

                break;
            case "esp_rom_spiflash_write" or "esp_rom_spiflash_read":
                cycles += SpiFlashTransfer(_functions[address] == "esp_rom_spiflash_write", a0, cpu.X[11], cpu.X[12], cpu);
                break;
            case "strlen":
                uint length = 0;
                while (chip.Read(a0 + length, 1) != 0)
                {
                    length++;
                }

                cpu.X[10] = length;
                cycles += (int)length;
                break;
            default:
                throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                    $"the program called the ROM at 0x{address:x8} (from 0x{cpu.X[1]:x8}), which the simulator does not " +
                    $"have: it has {string.Join(", ", _functions.Values)}{(cpu.LastException is { } trap ? $"; before, it caused {trap}" : "")}"));
        }

        cpu.Pc = cpu.X[1] & ~1u;
        return cycles;
    }

    /// <summary>
    /// esp_rom_spiflash_write (<paramref name="write"/>) or _read: <paramref name="length"/> bytes between the flash at
    /// <paramref name="flash"/> and memory at <paramref name="memory"/>, all multiples of 4; a0 0, or 1 when the ROM would
    /// refuse it. Its cycles.
    /// </summary>
    private int SpiFlashTransfer(bool write, uint flash, uint memory, uint length, RiscVCpu cpu)
    {
        cpu.X[10] = 1;
        if (flash % 4 != 0 || memory % 4 != 0 || length % 4 != 0 || (long)flash + length > RomChipSize || (write && !_unlocked))
        {
            return 20;
        }

        for (uint i = 0; i < length; i++)
        {
            if (write)
            {
                SpiFlash[flash + i] &= (byte)chip.Read(memory + i, 1);
            }
            else
            {
                chip.Write(memory + i, 1, SpiFlash[flash + i]);
            }
        }

        if (write)
        {
            chip.Print(string.Create(CultureInfo.InvariantCulture, $"flash: wrote {length} bytes at 0x{flash:x8}"));
        }

        cpu.X[10] = 0;
        return (int)(write ? chip.CpuHertz * length / 256 / 2000 : length / 4);
    }

    /// <summary>
    /// A ROM function that waits (ets_delay_us, uart_tx_flush) until <paramref name="until"/>: true, and its cycles, while
    /// it still waits: the PC stays on it, and time passes up to the next event (an interrupt can come in between, as
    /// the ROM's loop lets it).
    /// </summary>
    private bool Wait(long until, out int cycles)
    {
        var remaining = until == long.MaxValue ? 0 : until - chip.Ticks;
        var ticks = Math.Min(remaining, chip.TicksToDeadline);
        cycles = (int)Math.Max(1, Math.Min(int.MaxValue, (ticks * chip.CpuHertz + SimulatedChip.TicksPerSecond - 1) / SimulatedChip.TicksPerSecond));
        return remaining > 0;
    }

    /// <summary>ets_printf's text: the format at a0, its arguments in a1-a7 and then on the stack.</summary>
    private byte[] Format(RiscVCpu cpu)
    {
        var format = String(cpu.X[10]);
        var argument = 0;
        uint Next() => argument < 7 ? cpu.X[11 + argument++] : chip.Read(cpu.X[2] + 4 * (uint)(argument++ - 7), 4);
        var text = new StringBuilder();
        for (var i = 0; i < format.Length; i++)
        {
            if (format[i] != '%' || i + 1 == format.Length)
            {
                text.Append(format[i]);
                continue;
            }

            i++;
            var zero = format[i] == '0';
            var width = 0;
            while (i < format.Length && char.IsAsciiDigit(format[i]))
            {
                width = width * 10 + format[i++] - '0';
            }

            while (i < format.Length && format[i] == 'l')
            {
                i++;
            }

            if (i == format.Length)
            {
                break;
            }

            var piece = format[i] switch
            {
                'd' or 'i' => ((int)Next()).ToString(CultureInfo.InvariantCulture),
                'u' => Next().ToString(CultureInfo.InvariantCulture),
                'x' => Next().ToString("x", CultureInfo.InvariantCulture),
                'X' => Next().ToString("X", CultureInfo.InvariantCulture),
                'p' => "0x" + Next().ToString("x8", CultureInfo.InvariantCulture),
                'c' => ((char)(byte)Next()).ToString(),
                's' => String(Next()),
                '%' => "%",
                var other => "%" + other,
            };
            text.Append(piece.PadLeft(width, zero && format[i] is not ('s' or 'c') ? '0' : ' '));
        }

        return Encoding.Latin1.GetBytes(text.ToString());
    }

    private string String(uint address)
    {
        var bytes = new List<byte>();
        for (var b = chip.Read(address, 1); b != 0 && bytes.Count < 4096; b = chip.Read(address + (uint)bytes.Count, 1))
        {
            bytes.Add((byte)b);
        }

        return Encoding.Latin1.GetString([.. bytes]);
    }
}

/// <summary>What the ROM's functions (<see cref="Esp32c5Rom"/>) need of the chip they run on: the ESP32-C5's or the ESP32-C6's.</summary>
internal interface IEspRomChip
{
    long Ticks { get; }

    /// <summary>The CPU's clock, in hertz.</summary>
    long CpuHertz { get; }

    /// <summary>The tick UART0 will have sent what it holds, or long.MaxValue when it sends nothing.</summary>
    long UartIdleTick { get; }

    /// <summary>The ticks to the next event, at least 1: how long a wait in the ROM may last.</summary>
    long TicksToDeadline { get; }

    /// <summary>A byte the ROM's console functions write: to UART0's TX FIFO.</summary>
    void RomPutChar(byte value);

    uint Read(uint address, int size);

    void Write(uint address, int size, uint value);

    void Print(string text);
}
