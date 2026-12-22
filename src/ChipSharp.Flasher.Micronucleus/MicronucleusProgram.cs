using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;

namespace ChipSharp.Flasher.Micronucleus;

/// <summary>
/// A program for a micronucleus bootloader, from its Intel HEX file: its bytes from address 0 to its end (0xFF where the
/// file loads nothing, as erased flash reads) and the word address its reset vector jumps to. <see cref="Pages"/> lays it
/// out in the bootloader's pages as micronucleus's host library does for firmware 2.x
/// (https://github.com/micronucleus/micronucleus, commandline/library/micronucleus_lib.c, micronucleus_writeFlash; MIT
/// licence, the file's header: "Reset vector patching is done in the host tool in micronucleus >=2"):
/// <list type="bullet">
/// <item>
/// The chip starts at address 0 after every reset, and must start in the bootloader, or no program can be written again
/// without an ISP programmer. So in page 0 the program's reset vector (its first instruction) is replaced by a jump to the
/// bootloader: an RJMP (0xC000 | (start / 2 - 1) and 0x0FFF: it wraps around the 8 KB of flash) when the bootloader starts
/// at 8 KB or below, else a JMP (0x940C, then the bootloader's word address). The firmware puts the same jump there itself
/// as the words come (firmware/main.c, writeWordToPageBuffer: "Will overwrite the bootloader reset vector sent from the
/// host with our fixed value ... only a safety net"; GPL, the facts only), unless it was built with
/// ENABLE_UNSAFE_OPTIMIZATIONS: so the host's jump must be right by itself, and is the firmware's. The library's JMP has
/// the bootloader's byte address where the firmware has its word address (which is what JMP takes); ChipSharp writes the
/// firmware's. The Digispark's ATtiny85 has 8 KB: an RJMP, the same in both.
/// </item>
/// <item>
/// The program's own reset vector goes to the bootloader's "tiny vector table", the 4 bytes just below the bootloader,
/// as a jump to where it went, which the bootloader takes when it leaves (firmware/main.c, leaveBootloader: it jumps 4
/// bytes before itself). The program's vector is read as the library reads it: a JMP (0x940C) goes to its second word, an
/// RJMP at address 0 to its 12 bits of offset plus 1. The new one is an RJMP from there (0xC000 | (target - address / 2 -
/// 1) and 0x0FFF) when that address is at 8 KB or below, else a JMP. A program that does not start with either is refused,
/// as the library refuses it ("the bootloader can not be inserted").
/// </item>
/// <item>
/// Pages are written from page 0 (always first: after an erase the bootloader takes the first page at address 0 whatever
/// its address says) up to the last one with program bytes, each padded with 0xFF, then the last page below the
/// bootloader, always ("so bootloader can insert the tiny vector table"), which holds the tiny table. The pages between
/// stay as the erase left them. The bootloader puts its oscillator's calibration 6 bytes before itself as that page is
/// written (OSCCAL_SAVE_CALIB): the room it reports leaves them out.
/// </item>
/// </list>
/// The instructions' encodings are the AVR Instruction Set Manual's (Microchip DS40002198): RJMP k is 1100 kkkk kkkk kkkk,
/// to PC + k + 1; JMP k is 1001 010k kkkk 110k and a second word of k, to k (words).
/// </summary>
internal sealed class MicronucleusProgram
{
    /// <summary>The instructions: RJMP's opcode and the mask of its top 4 bits, JMP's first word (k's top bits 0).</summary>
    internal const int Rjmp = 0xC000, RjmpMask = 0xF000, Jmp = 0x940C;

    /// <summary>Up to this address (in bytes) the library jumps with RJMP, above it with JMP.</summary>
    internal const int RjmpReach = 8192;

    private MicronucleusProgram(byte[] bytes, int resetTarget)
    {
        Bytes = bytes;
        ResetTarget = resetTarget;
    }

    /// <summary>The program's bytes from address 0 to its end, 0xFF where the file loads nothing.</summary>
    public byte[] Bytes { get; }

    /// <summary>Its end: the address after its last byte, which is its size as the bootloader counts it.</summary>
    public int End => Bytes.Length;

    /// <summary>The word address its reset vector jumps to.</summary>
    public int ResetTarget { get; }

    /// <summary>The program in the Intel HEX file <paramref name="path"/>, for the target <paramref name="targetName"/> (for messages).</summary>
    /// <exception cref="ChipSharpException">It cannot be read, is not Intel HEX, holds nothing, or does not start with a jump.</exception>
    public static MicronucleusProgram Read(string path, string targetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (File.Exists(path) && !IntelHexFile.IsIntelHex(path))
        {
            throw new ChipSharpException($"'{Path.GetFileName(path)}' is not an Intel HEX file: give the flasher " +
                $"{MicronucleusUsbFlasher.FlasherName} the .hex chipsharp build wrote for target '{targetName}'.");
        }

        return From(IntelHexFile.Read(path), Path.GetFileName(path), targetName);
    }

    /// <summary>The program <paramref name="file"/> holds; <paramref name="name"/> names it in messages.</summary>
    /// <exception cref="ChipSharpException">It holds nothing, reaches past 64 KB, or does not start with a jump.</exception>
    public static MicronucleusProgram From(IntelHexFile file, string name, string targetName)
    {
        ArgumentNullException.ThrowIfNull(file);
        var advice = $"give it the .hex chipsharp build wrote for target '{targetName}'";
        if (file.Blocks.Count == 0)
        {
            throw new ChipSharpException($"'{name}' holds no program (it loads no bytes): {advice}.");
        }

        var end = file.Blocks.Max(block => (long)block.Address + block.Data.Length);
        if (end > 65536)
        {
            throw new ChipSharpException($"'{name}' loads bytes up to address {end}, past the 64 KB a micronucleus " +
                $"bootloader writes: {advice}.");
        }

        var bytes = new byte[end];
        Array.Fill(bytes, (byte)0xFF);
        foreach (var (address, data) in file.Blocks)
        {
            data.CopyTo(bytes, (int)address);
        }

        var first = Word(bytes, 0);
        var target = first == Jmp && end >= 4 ? Word(bytes, 2)
            : (first & RjmpMask) == Rjmp ? (first & 0x0FFF) + 1
            : throw new ChipSharpException($"'{name}' does not start with a jump (its reset vector, the instruction at " +
                "address 0, is no RJMP or JMP), and the bootloader needs one: it moves that jump to its own table and puts " +
                $"its own in its place. Give it the .hex chipsharp build wrote for target '{targetName}'.");
        return new MicronucleusProgram(bytes, target);
    }

    /// <summary>
    /// The pages to write to a bootloader that says <paramref name="info"/>, in the order to write them, each a whole page
    /// at its address: page 0 with the jump to the bootloader, the program's pages, and the last page below the bootloader
    /// with the tiny table. The program must fit (<see cref="MicronucleusInfo.Room"/>).
    /// </summary>
    public IReadOnlyList<(int Address, byte[] Data)> Pages(MicronucleusInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (End > info.Room || !info.IsUsable)
        {
            throw new InvalidOperationException($"The program ({End} bytes) does not fit the bootloader's {info.Room} bytes.");
        }

        var start = info.BootloaderStart;
        var size = info.PageSize;
        var flash = new byte[start];
        Array.Fill(flash, (byte)0xFF);
        Bytes.CopyTo(flash, 0);
        Jump(flash, 0, start / 2, far: start > RjmpReach);
        var table = start - MicronucleusInfo.TinyTableSize;
        Jump(flash, table, ResetTarget, far: table > RjmpReach);

        var pages = new List<(int Address, byte[] Data)>();
        var last = (End - 1) / size;
        for (var page = 0; page <= last; page++)
        {
            pages.Add((page * size, flash[(page * size)..((page + 1) * size)]));
        }

        if (last < info.Pages - 1)
        {
            pages.Add((start - size, flash[(start - size)..]));
        }

        return pages;
    }

    /// <summary>Puts at <paramref name="at"/> a jump to the word address <paramref name="target"/>: a JMP when <paramref name="far"/>, else an RJMP.</summary>
    internal static void Jump(byte[] flash, int at, int target, bool far)
    {
        if (far)
        {
            flash[at] = Jmp & 0xFF;
            flash[at + 1] = Jmp >> 8;
            flash[at + 2] = (byte)target;
            flash[at + 3] = (byte)(target >> 8);
        }
        else
        {
            var rjmp = Rjmp | ((target - at / 2 - 1) & 0x0FFF);
            flash[at] = (byte)rjmp;
            flash[at + 1] = (byte)(rjmp >> 8);
        }
    }

    /// <summary>The little-endian word at <paramref name="at"/>, 0xFF for a byte past the end.</summary>
    private static int Word(byte[] bytes, int at) =>
        (at < bytes.Length ? bytes[at] : 0xFF) | (at + 1 < bytes.Length ? bytes[at + 1] : 0xFF) << 8;
}
