// Ported to C# from c1570/rp2350js src/utils/load-firmware.ts, src/utils/load-uf2.ts and src/utils/load-hex.ts at
// commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit tools/rp2350-sim/setup.mjs pins), and the decodeBlock
// they import from the uf2 package (2.0.0, MIT, Copyright (C) 2021 Uri Shaked, the version tools/rp2350-sim's
// package-lock pins), changed: the modules' functions are the static class Firmware's; C# names and types (an address a
// uint, an option's number a double or a uint); LoadFirmwareOptions and LoadFirmwareResult classes; the file reads are
// .NET's (File.ReadAllBytes; a text file decoded as UTF-8 with its byte order mark kept, as Node's readFileSync keeps
// it); decodeBlock's UF2DecodeError is an InvalidDataException with its text; parseInt(text, 16) is ParseHex (the
// leading hex digits, NaN when there are none), and a typed array's write at an index it does not have is skipped, as
// JavaScript's is. Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>load-firmware.ts's LoadFirmwareOptions.</summary>
public sealed class LoadFirmwareOptions
{
    /// <summary>
    /// Search window size (bytes) used for vectored RAM boot of SRAM images. Defaults to 256 KB, which covers typical
    /// pico-sdk SRAM images. Set larger if your image is bigger.
    /// </summary>
    public uint? RamWindowSize { get; init; }

    /// <summary>
    /// When true (default), the chip is re-initialised after the load so the cores restart at the bootrom reset vector.
    /// For SRAM images on RP2350 the watchdog-scratch vectored-boot handshake is set up first so the bootrom scans the
    /// SRAM window, finds the IMAGE_DEF, and extracts the real entry PC + SP itself.
    /// When false, the caller takes responsibility for setting up the boot (e.g. writing to chip.core[i].PC directly,
    /// or calling chip.reset() themselves). The payload bytes are written into flash/SRAM but the cores and watchdog
    /// scratch are left untouched. Useful for tests that need to inspect pre-boot state, or for callers that want to
    /// override the entry via <see cref="EntryPc"/>.
    /// </summary>
    public bool? InitChip { get; init; }

    /// <summary>
    /// Optional explicit entry PC. When set AND <see cref="InitChip"/> is true, the bootrom-based handoff is bypassed:
    /// cores are restarted at entryPc directly (no watchdog scratch setup, no reset() re-run). Useful for synthetic
    /// test fixtures that have no picobin IMAGE_DEF block, or for forcing a specific entry into an image.
    /// </summary>
    public double? EntryPc { get; init; }
}

/// <summary>load-firmware.ts's LoadFirmwareResult.</summary>
public sealed class LoadFirmwareResult
{
    /// <summary>Detected source format: "hex" or "uf2".</summary>
    public required string Format { get; init; }

    /// <summary>True if the image was placed in SRAM, false if in flash.</summary>
    public required bool UseSram { get; init; }

    /// <summary>
    /// Lowest absolute address that received a byte from the image. Used as the SRAM window base for vectored RAM boot.
    /// </summary>
    public required uint LoadBase { get; init; }
}

/// <summary>
/// Firmware loading helpers.
/// </summary>
/// <remarks>
/// For SRAM images, watchdog scratch[4..7] is set up as a "vectored reboot" handshake that causes the bootrom to scan
/// the SRAM window for an IMAGE_DEF block and launch the firmware — replicating what nsboot does on real hardware after
/// a UF2 upload. For flash images, the bootrom does its normal flash scan.
///
/// The bootrom does NOT auto-scan SRAM on a plain reset; RAM boot requires the vectored-reboot handshake (see
/// vendor_docs/pico-bootrom-rp2350/src/main/arm/varm_boot_path.c). The layout of scratch[2..7] matches
/// s_varm_api_reboot in varm_apis.c:
///   scratch[2] = p0          (image_region_base for RAM_IMAGE)
///   scratch[3] = p1          (image_region_size for RAM_IMAGE)
///   scratch[4] = VECTORED_BOOT_MAGIC  (0xb007c0d3)
///   scratch[5] = REBOOT_TO_MAGIC_PC ^ -magic   (-magic = 0x4ff83f2d)
///   scratch[6] = boot_type   (e.g. BOOT_TYPE_RAM_IMAGE = 0x3)
///   scratch[7] = REBOOT_TO_MAGIC_PC            (= VECTORED_BOOT_MAGIC)
/// </remarks>
public static class Firmware
{
    private const uint FLASH_START_ADDRESS = 0x10000000;
    private const uint RAM_START_ADDRESS = 0x20000000;

    // Vectored-boot constants (see header comment for the layout rationale).
    private const uint VECTORED_BOOT_MAGIC = 0xb007c0d3;
    private const uint REBOOT_TO_MAGIC_PC = VECTORED_BOOT_MAGIC;
    private const uint NEG_MAGIC = unchecked(0u - VECTORED_BOOT_MAGIC); // 0x4ff83f2d
    private const uint BOOT_TYPE_RAM_IMAGE = 0x3;

    // RP2350 WATCHDOG_BASE = 0x400d8000, SCRATCH0 = 0x0c; scratch[i] = base + 0x0c + i*4
    private const uint WATCHDOG_SCRATCH0 = 0x400d800c;

    // the uf2 package's block layout
    private const int UF2_BLOCK_SIZE = 512;
    private const uint UF2_MAX_PAYLOAD_SIZE = 476;
    private static readonly (int Offset, uint Value)[] Uf2MagicValues =
    [
        (0, 0x0a324655),
        (4, 0x9e5d5157),
        (508, 0x0ab16f30),
    ];

    /// <summary>
    /// Load a UF2 firmware file into memory (load-uf2.ts's loadUF2). Each 512-byte UF2 block contains a payload and a
    /// target address. Blocks targeting 0x10000000+ go into flash; blocks targeting 0x20000000+ go into SRAM.
    /// </summary>
    public static void LoadUF2(string filename, IRPChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var data = File.ReadAllBytes(filename);
        var buffer = new byte[512];
        for (var offset = 0; offset + 512 <= data.Length; offset += 512)
        {
            data.AsSpan(offset, 512).CopyTo(buffer);
            var (flashAddress, payload) = DecodeBlock(buffer);
            if (flashAddress >= RAM_START_ADDRESS)
            {
                payload.CopyTo(chip.Sram, flashAddress - RAM_START_ADDRESS);
            }
            else
            {
                payload.CopyTo(chip.Flash, unchecked(flashAddress - FLASH_START_ADDRESS));
            }
        }
    }

    /// <summary>
    /// Minimal Intel HEX loader (load-hex.ts's loadHex, part of AVR8js, Copyright (C) 2019, Uri Shaked).
    /// </summary>
    public static void LoadHex(string source, byte[] target, double baseAddress = 0)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        var highAddressBytes = 0;
        foreach (var line in source.Split('\n'))
        {
            if (line.Length > 0 && line[0] == ':' && Substring(line, 7, 9) == "04")
            {
                highAddressBytes = ToInt32(ParseHex(Substring(line, 9, 13)));
            }

            if (line.Length > 0 && line[0] == ':' && Substring(line, 7, 9) == "00")
            {
                var bytes = ParseHex(Substring(line, 1, 3));
                var addr = ((highAddressBytes << 16) | ToInt32(ParseHex(Substring(line, 3, 7)))) - baseAddress;
                for (var i = 0; i < bytes; i++)
                {
                    SetByte(target, addr + i, ParseHex(Substring(line, 9 + i * 2, 11 + i * 2)));
                }
            }
        }
    }

    /// <summary>
    /// Set up watchdog scratch[2..7] for a vectored RAM boot. After this is called (and the chip is reset to its
    /// bootrom reset vector), the bootrom will scan [windowBase, windowBase + windowSize) for an IMAGE_DEF block and
    /// launch the firmware it finds there. No-op if the chip is not an RP2350 (RP2040 has no vectored boot).
    /// </summary>
    public static void SetupVectoredRamBoot(IRPChip chip, uint windowBase, uint windowSize)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (chip.Identifier != "rp2350")
        {
            return;
        }

        static uint W(uint i) => WATCHDOG_SCRATCH0 + i * 4;
        chip.WriteUint32(W(2), windowBase);
        chip.WriteUint32(W(3), windowSize);
        chip.WriteUint32(W(4), VECTORED_BOOT_MAGIC);
        chip.WriteUint32(W(5), REBOOT_TO_MAGIC_PC ^ NEG_MAGIC);
        chip.WriteUint32(W(6), BOOT_TYPE_RAM_IMAGE);
        chip.WriteUint32(W(7), REBOOT_TO_MAGIC_PC);
    }

    /// <summary>
    /// Load raw Intel HEX contents into the chip's flash or SRAM (auto-detected from the address records). Returns the
    /// load base and which region was used.
    /// </summary>
    public static LoadFirmwareResult LoadFirmwareFromHex(IRPChip chip, string hex, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var (useSram, loadBase) = InspectHex(hex);
        if (useSram)
        {
            LoadHex(hex, chip.Sram, RAM_START_ADDRESS);
        }
        else
        {
            LoadHex(hex, chip.Flash, FLASH_START_ADDRESS);
        }

        if (!string.IsNullOrEmpty(path))
        {
            TryLoadDisassembly(path, chip, "hex");
        }

        return new LoadFirmwareResult { Format = "hex", UseSram = useSram, LoadBase = loadBase };
    }

    /// <summary>
    /// Load a UF2 file into the chip's flash or SRAM (auto-detected from the first block's target address).
    /// </summary>
    public static LoadFirmwareResult LoadFirmwareFromUF2(IRPChip chip, string path)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var data = File.ReadAllBytes(path);
        var buffer = new byte[512];
        var useSram = false;
        var loadBase = double.PositiveInfinity;

        for (var offset = 0; offset + 512 <= data.Length; offset += 512)
        {
            data.AsSpan(offset, 512).CopyTo(buffer);
            var (flashAddress, payload) = DecodeBlock(buffer);
            if (flashAddress >= RAM_START_ADDRESS)
            {
                payload.CopyTo(chip.Sram, flashAddress - RAM_START_ADDRESS);
                useSram = true;
            }
            else
            {
                payload.CopyTo(chip.Flash, unchecked(flashAddress - FLASH_START_ADDRESS));
            }

            if (flashAddress < loadBase)
            {
                loadBase = flashAddress;
            }
        }

        if (double.IsPositiveInfinity(loadBase))
        {
            loadBase = FLASH_START_ADDRESS;
        }

        TryLoadDisassembly(path, chip, "uf2");
        return new LoadFirmwareResult { Format = "uf2", UseSram = useSram, LoadBase = (uint)loadBase };
    }

    /// <summary>
    /// Load firmware from a file path. Auto-detects HEX vs UF2 by extension, auto-detects SRAM vs flash from the
    /// image's address records, and (unless options.InitChip is false) initialises the chip so the cores start ready to
    /// boot the loaded image.
    /// </summary>
    /// <remarks>
    /// Boot behaviour depends on the options:
    ///   - Default (InitChip=true, no EntryPc): for SRAM images on RP2350, watchdog scratch[4..7] is set up as a
    ///     vectored-boot handshake, then the chip is reset. The bootrom scans the SRAM window on the next step(), finds
    ///     the IMAGE_DEF, and jumps to the firmware's real entry. For flash images, the bootrom does its normal flash
    ///     scan after reset.
    ///   - EntryPc set: bypass the bootrom handoff; reset the chip and then set both cores' PC to entryPc directly. Use
    ///     this for synthetic fixtures without an IMAGE_DEF, or to force a specific entry.
    ///   - InitChip=false: just write the payload bytes (flash or SRAM) and leave cores / watchdog untouched. Caller is
    ///     responsible for bootstrapping.
    /// Adjacent .dis files (same basename) are loaded automatically when present.
    /// </remarks>
    public static LoadFirmwareResult LoadFirmware(IRPChip chip, string path, LoadFirmwareOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(path);
        LoadFirmwareResult result;
        if (path.Length >= 4 && path[^4..] == ".uf2")
        {
            result = LoadFirmwareFromUF2(chip, path);
        }
        else
        {
            result = LoadFirmwareFromHex(chip, ReadUtf8(path), path);
        }

        var initChip = options is not null ? options.InitChip ?? true : true;
        var entryPc = options?.EntryPc;

        if (!initChip)
        {
            return result;
        }

        if (entryPc is { } entry)
        {
            // Caller override: skip the bootrom handoff and set PC directly.
            chip.Reset();
            var pc = Rp2.Js.ToUint32(entry);
            chip.Core[0].PC = pc;
            chip.Core[1].PC = pc;
            return result;
        }

        if (result.UseSram && chip.Identifier == "rp2350")
        {
            // Scratch survives reset, so set up the vectored-boot handshake first.
            SetupVectoredRamBoot(chip, result.LoadBase, options?.RamWindowSize ?? 0x40000);
        }

        if (result.UseSram && chip.Identifier == "rp2040")
        {
            chip.Reset();
            chip.Core[0].PC = result.LoadBase;
            return result;
        }

        // Reset so cores restart at the bootrom vector, which then performs the
        // vectored-boot handoff (SRAM) or flash scan.
        chip.Reset();
        return result;
    }

    /// <summary>
    /// Determine whether a HEX image targets SRAM or flash by scanning the extended-linear-address records. Also
    /// returns the lowest absolute data address seen.
    /// </summary>
    private static (bool UseSram, uint LoadBase) InspectHex(string hex)
    {
        var highAddressBytes = 0;
        var useSram = false;
        var loadBase = double.PositiveInfinity;
        foreach (var line in hex.Split('\n'))
        {
            if (line.Length == 0 || line[0] != ':')
            {
                continue;
            }

            var recordType = Substring(line, 7, 9);
            if (recordType == "04")
            {
                highAddressBytes = ToInt32(ParseHex(Substring(line, 9, 13)));
                if (unchecked((uint)(highAddressBytes << 16)) >= RAM_START_ADDRESS)
                {
                    useSram = true;
                }
            }
            else if (recordType == "00")
            {
                var byteCount = ParseHex(Substring(line, 1, 3));
                if (byteCount > 0)
                {
                    var addr = unchecked((uint)((highAddressBytes << 16) | ToInt32(ParseHex(Substring(line, 3, 7)))));
                    if (addr < loadBase)
                    {
                        loadBase = addr;
                    }
                }
            }
            else if (recordType == "01")
            {
                break;
            }
        }

        if (double.IsPositiveInfinity(loadBase))
        {
            loadBase = FLASH_START_ADDRESS;
        }

        return (useSram, (uint)loadBase);
    }

    private static void TryLoadDisassembly(string path, IRPChip chip, string ext)
    {
        var disPath = path[..(path.Length - ext.Length - 1)] + ".dis";
        // No catch in the C build, and its readFileSync aborts on missing files.
        if (!File.Exists(disPath))
        {
            return;
        }

        chip.LoadDisassembly(ReadUtf8(disPath));
    }

    /// <summary>The uf2 package's decodeBlock: a block's flash address and payload, after its checks.</summary>
    private static (uint FlashAddress, byte[] Payload) DecodeBlock(byte[] data)
    {
        if (data.Length != UF2_BLOCK_SIZE)
        {
            throw new InvalidDataException(
                "Invalid UF2 block size. Block size must be exactly " +
                $"{UF2_BLOCK_SIZE.ToString(CultureInfo.InvariantCulture)} bytes.");
        }

        foreach (var (offset, value) in Uf2MagicValues)
        {
            var actual = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
            if (actual != value)
            {
                throw new InvalidDataException(
                    $"Invalid magic value at offset {offset.ToString(CultureInfo.InvariantCulture)}: expected " +
                    $"0x{value.ToString("x", CultureInfo.InvariantCulture)}, but found " +
                    $"0x{actual.ToString("x", CultureInfo.InvariantCulture)}.");
            }
        }

        var flashAddress = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        var payloadSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        if (payloadSize > UF2_MAX_PAYLOAD_SIZE)
        {
            throw new InvalidDataException(
                $"Invalid payload size {payloadSize.ToString(CultureInfo.InvariantCulture)}. Should be " +
                $"{UF2_MAX_PAYLOAD_SIZE.ToString(CultureInfo.InvariantCulture)} bytes or less.");
        }

        return (flashAddress, data.AsSpan(32, (int)payloadSize).ToArray());
    }

    /// <summary>JavaScript's string.substring(start, end) for start not past end: clamped to the string.</summary>
    private static string Substring(string text, int start, int end)
    {
        start = Math.Min(start, text.Length);
        end = Math.Min(end, text.Length);
        return text[start..end];
    }

    /// <summary>
    /// JavaScript's parseInt(text, 16): its leading hex digits (after spaces and a sign), NaN if none.
    /// </summary>
    private static double ParseHex(string text)
    {
        var i = 0;
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        var negative = false;
        if (i < text.Length && (text[i] == '+' || text[i] == '-'))
        {
            negative = text[i] == '-';
            i++;
        }

        if (i + 1 < text.Length && text[i] == '0' && (text[i + 1] == 'x' || text[i + 1] == 'X'))
        {
            i += 2;
        }

        double value = 0;
        var digits = 0;
        for (; i < text.Length && Uri.IsHexDigit(text[i]); i++, digits++)
        {
            value = value * 16 + Convert.ToInt32(text[i].ToString(), 16);
        }

        if (digits == 0)
        {
            return double.NaN;
        }

        return negative ? -value : value;
    }

    private static int ToInt32(double value) => Rp2.Js.ToInt32(value);

    /// <summary>
    /// readFileSync(path, 'utf-8'): the file as UTF-8, a byte order mark kept as U+FEFF, as Node keeps.
    /// </summary>
    private static string ReadUtf8(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));

    /// <summary>
    /// target[index] = value on a Uint8Array: skipped at an index it does not have; the value's low 8 bits.
    /// </summary>
    private static void SetByte(byte[] target, double index, double value)
    {
        if (index >= 0 && index < target.Length && index == Math.Floor(index))
        {
            target[(long)index] = unchecked((byte)Rp2.Js.ToUint32(value));
        }
    }
}
