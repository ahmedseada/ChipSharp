using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Image.Uf2;

namespace ChipSharp.Image.Hex;

/// <summary>
/// The "hex" image format: Intel HEX, the text file an AVR's programmers load into its flash (avrdude, the Arduino
/// IDE, Wokwi's "Upload Firmware"), and many other chips' too. It holds the bytes the .elf loads: every allocated
/// section with bytes in the file (code, constants, the starting values of .data), at its load address (.data's in
/// flash, not where it runs in RAM), in address order, every byte in the target's flash (<see cref="Code"/>). The file is what <c>llvm-objcopy -O ihex</c> writes, byte for
/// byte (<see cref="Write"/>). A program linked as Intel HEX already (SDCC's .ihx: a Padauk chip's word n in its bytes
/// 2n and 2n + 1, as its programmer reads it) is read back (<see cref="IntelHexFile"/>) and written the same way: its
/// bytes at their addresses, in address order and records of 16 bytes.
/// </summary>
public sealed class IntelHexImageFormat : IImageFormat
{
    /// <summary>The data bytes of a full data record, as objcopy writes them.</summary>
    public const int RecordSize = 16;

    /// <summary>Record types: data, end of file, extended segment address (bits 4-19), start segment address (CS:IP),
    /// extended linear address (bits 16-31), start linear address.</summary>
    public const byte DataRecord = 0x00, EndOfFileRecord = 0x01, ExtendedSegmentAddressRecord = 0x02,
        StartSegmentAddressRecord = 0x03, ExtendedLinearAddressRecord = 0x04, StartLinearAddressRecord = 0x05;

    public string Name => "hex";

    public void Package(LinkedBinary binary, TargetDescription target, Stream output)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(output);

        if (IntelHexFile.IsIntelHex(binary.Path))
        {
            var hex = IntelHexFile.Read(binary.Path);
            CheckBlocks(hex.Blocks, target, binary.Path);
            Write(hex.Blocks, hex.Entry, output);
            return;
        }

        var elf = ElfFile.Read(binary.Path);
        Write(Blocks(elf, target, binary.Path), elf.Entry, output);
    }

    /// <summary>
    /// Writes <paramref name="blocks"/> (bytes and the address they load at) as Intel HEX, as llvm-objcopy does: in
    /// address order, each block in data records of <see cref="RecordSize"/> bytes (the last shorter), a record never
    /// crossing a 64 KB boundary. Addresses from 64 KB to 1 MB take an extended segment address record (02) before the
    /// first record past each 64 KB boundary, addresses past 1 MB an extended linear address record (04); below 64 KB
    /// neither is needed. Then the entry point, when it is not 0: a start segment address record (03, CS:IP) below
    /// 1 MB, else a start linear address record (05), which programmers of chips that start at a fixed address (an
    /// AVR at its reset vector) pass over; and the end-of-file record. Upper-case digits, lines ending in CR LF.
    /// </summary>
    public static void Write(IEnumerable<(uint Address, byte[] Data)> blocks, uint entry, Stream output)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(output);

        var text = new StringBuilder();
        ulong segment = 0; // the extended segment address in force, shifted: 0x10000 to 0xf0000
        ulong linear = 0;  // the extended linear address in force, shifted: 0x10000 and up
        foreach (var (address, data) in blocks.OrderBy(block => block.Address))
        {
            ArgumentNullException.ThrowIfNull(data);
            if ((ulong)address + (ulong)data.Length > 1UL << 32)
            {
                throw new ArgumentException(
                    $"{data.Length} bytes at 0x{address:x8} reach past the 4 GB Intel HEX addresses.", nameof(blocks));
            }

            ulong at = address;
            for (var done = 0; done < data.Length;)
            {
                if (at > segment + linear + 0xffff)
                {
                    if (at > 0xfffff)
                    {
                        if (segment != 0)
                        {
                            segment = 0;
                            Record(text, ExtendedSegmentAddressRecord, 0, [0, 0]);
                        }

                        linear = at & 0xffff0000;
                        Record(text, ExtendedLinearAddressRecord, 0, [(byte)(linear >> 24), (byte)(linear >> 16)]);
                    }
                    else
                    {
                        segment = at & 0xf0000;
                        Record(text, ExtendedSegmentAddressRecord, 0, [(byte)(segment >> 12), 0]);
                    }
                }

                var offset = at - linear - segment;
                var size = (int)Math.Min((ulong)Math.Min(RecordSize, data.Length - done), 0x10000 - offset);
                Record(text, DataRecord, (ushort)offset, data.AsSpan(done, size));
                done += size;
                at += (ulong)size;
            }
        }

        if (entry != 0)
        {
            Record(text, entry <= 0xfffff ? StartSegmentAddressRecord : StartLinearAddressRecord, 0, entry <= 0xfffff
                ? [(byte)((entry & 0xf0000) >> 12), 0, (byte)(entry >> 8), (byte)entry]
                : [(byte)(entry >> 24), (byte)(entry >> 16), (byte)(entry >> 8), (byte)entry]);
        }

        Record(text, EndOfFileRecord, 0, []);
        output.Write(Encoding.ASCII.GetBytes(text.ToString()));
    }

    /// <summary>
    /// One record: ':', the number of data bytes, the address, the type, the data, and the checksum, the two's
    /// complement of the sum of all of those bytes.
    /// </summary>
    private static void Record(StringBuilder text, byte type, ushort address, ReadOnlySpan<byte> data)
    {
        var sum = data.Length + (address >> 8) + (address & 0xff) + type;
        text.Append(':').Append(Hex(data.Length)).Append(Hex(address >> 8)).Append(Hex(address & 0xff)).Append(Hex(type));
        foreach (var value in data)
        {
            text.Append(Hex(value));
            sum += value;
        }

        text.Append(Hex(-sum & 0xff)).Append("\r\n");
    }

    private static string Hex(int value) => value.ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>
    /// The memory region an Intel HEX is the image of: the one the target's "link.code" names, else its region "flash".
    /// The file holds what a programmer writes there (avrdude's <c>-U flash:w</c>, stm8flash, easypdkprog): the code, the
    /// constants and .data's starting values, all at flash addresses. The target's other regions are not the file's: on
    /// an AVR, RAM and the data EEPROM are address spaces of their own whose addresses overlap the flash's (the EEPROM's
    /// from 0, the ATmega328P's RAM from 0x100), so bytes past the flash's end are in neither, though their addresses are.
    /// </summary>
    private static (string Name, MemoryRegion Region) Code(TargetDescription target)
    {
        if (target.Setting("link.code") is { } code && target.Memory.TryGetValue(code, out var named))
        {
            return (code, named);
        }

        return target.Memory.TryGetValue("flash", out var flash)
            ? ("flash", flash)
            : throw new ChipSharpException(
                $"Target '{target.Name}' has no flash to make a .hex of: its \"link.code\" must name the memory region the " +
                "program is written into (e.g. \"flash\").");
    }

    /// <summary>
    /// What is said of bytes an Intel HEX would load outside the target's code memory (<see cref="Code"/>): "which is not
    /// inside the flash of target 'uno' (0x00000000-0x00007dff), the memory a .hex is written into".
    /// </summary>
    private static string Outside(TargetDescription target, (string Name, MemoryRegion Region) code) =>
        $"which is not inside the {MemorySize.RegionName(code.Name)} of target '{target.Name}' " +
        $"(0x{code.Region.Origin:x8}-0x{code.Region.End - 1:x8}), the memory a .hex is written into";

    /// <summary>
    /// The allocated sections with bytes in the file, at their load addresses. Every byte must lie in the target's code
    /// memory (<see cref="Code"/>), and no two sections may load the same byte.
    /// </summary>
    private static List<(uint Address, byte[] Data)> Blocks(ElfFile elf, TargetDescription target, string path)
    {
        var blocks = elf.Sections
            .Where(section => section.IsAllocated && !section.NoBits && section.Data.Length > 0)
            .OrderBy(section => section.LoadAddress)
            .ToList();
        if (blocks.Count == 0)
        {
            throw new ChipSharpException($"'{path}' has nothing to load: no section has any bytes.");
        }

        var code = Code(target);
        ulong end = 0;
        foreach (var section in blocks)
        {
            var (start, last) = ((ulong)section.LoadAddress, (ulong)section.LoadAddress + (ulong)section.Data.Length);
            if (start < code.Region.Origin || last > code.Region.End)
            {
                throw new ChipSharpException(
                    $"'{path}' loads section {section.Name} ({section.Data.Length} bytes) at 0x{start:x8}-0x{last - 1:x8}, " +
                    $"{Outside(target, code)}.");
            }

            if (start < end)
            {
                throw new ChipSharpException(
                    $"'{path}' loads two sections at the same address: {section.Name} starts at 0x{start:x8}, before the " +
                    $"section ahead of it ends.");
            }

            end = last;
        }

        return [.. blocks.Select(section => (section.LoadAddress, section.Data))];
    }

    /// <summary>The blocks of an Intel HEX file: there must be some, and every byte must lie in the target's code memory (<see cref="Code"/>).</summary>
    private static void CheckBlocks(IReadOnlyList<(uint Address, byte[] Data)> blocks, TargetDescription target, string path)
    {
        if (blocks.Count == 0)
        {
            throw new ChipSharpException($"'{path}' has nothing to load: it has no data record.");
        }

        var code = Code(target);
        foreach (var (address, data) in blocks)
        {
            var (start, last) = ((ulong)address, (ulong)address + (ulong)data.Length);
            if (start < code.Region.Origin || last > code.Region.End)
            {
                throw new ChipSharpException(
                    $"'{path}' loads {data.Length} bytes at 0x{start:x8}-0x{last - 1:x8}, {Outside(target, code)}.");
            }
        }
    }
}
