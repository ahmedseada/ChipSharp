using ChipSharp.Image.Uf2;

namespace ChipSharp.Tests.Qemu;

/// <summary>A stop instruction of a program: where, which ("waiti", "break", "break.n"), its operands, the function it is in.</summary>
internal sealed record XtensaStop(uint Address, string Instruction, int Operand, string Function)
{
    public override string ToString() => $"{Instruction} {Operand} at 0x{Address:x8} ({Function})";
}

/// <summary>
/// Finds where an Xtensa program stops, as the hardware contract says the chips stop: it ended, the chip sleeps with
/// nothing to wake it (WAITI, at a level that masks the interrupts, or none enabled), in the runtime's chipsharp_halt; it failed, the
/// chip stops at its breakpoint (BREAK, BREAK.N), in chipsharp_halt_failure. The function's instructions are decoded
/// from its symbol on, by length (op0 8-13 are the 16-bit ones, the rest 24), up to the next symbol; when the function has
/// none itself, the functions it calls are searched, two calls deep (CALL0-CALL12, and CALLX0-CALLX12 or JX through a
/// register an L32R loaded: esp-clang calls through literals). The runner puts a breakpoint
/// at each stop found, and when the CPU reaches one checks that it stops there (the instruction in memory, the CPU's level).
/// </summary>
internal static class XtensaStops
{
    /// <summary>The longest a function is searched, in bytes.</summary>
    private const int Longest = 4096;

    /// <summary>The WAITIs of <paramref name="function"/> (or of what it calls): where the program ends.</summary>
    public static IReadOnlyList<XtensaStop> Halts(ElfFile elf, string function) =>
        Find(elf, function, (bytes, address, name) => IsWaiti(bytes, out var level)
            ? new XtensaStop(address, "waiti", level, name)
            : null);

    /// <summary>The BREAKs and BREAK.Ns of <paramref name="function"/> (or of what it calls): where the program fails.</summary>
    public static IReadOnlyList<XtensaStop> Failures(ElfFile elf, string function) =>
        Find(elf, function, (bytes, address, name) => IsBreak(bytes, out var s, out var t)
            ? new XtensaStop(address, "break", (s << 4) | t, name)
            : IsBreakN(bytes, out var imm) ? new XtensaStop(address, "break.n", imm, name) : null);

    /// <summary>WAITI s: op0 0, t 0, s the level, r 7, op1 0, op2 0.</summary>
    public static bool IsWaiti(ReadOnlySpan<byte> bytes, out int level)
    {
        level = bytes.Length >= 3 ? bytes[1] & 0xF : 0;
        return bytes.Length >= 3 && bytes[0] == 0x00 && (bytes[1] >> 4) == 7 && bytes[2] == 0x00;
    }

    /// <summary>BREAK s, t: op0 0, t, s, r 4, op1 0, op2 0.</summary>
    public static bool IsBreak(ReadOnlySpan<byte> bytes, out int s, out int t)
    {
        s = bytes.Length >= 3 ? bytes[1] & 0xF : 0;
        t = bytes.Length >= 3 ? bytes[0] >> 4 : 0;
        return bytes.Length >= 3 && (bytes[0] & 0xF) == 0 && (bytes[1] >> 4) == 4 && bytes[2] == 0x00;
    }

    /// <summary>BREAK.N s: op0 13, t 2, s, r 15.</summary>
    public static bool IsBreakN(ReadOnlySpan<byte> bytes, out int imm)
    {
        imm = bytes.Length >= 2 ? bytes[1] & 0xF : 0;
        return bytes.Length >= 2 && bytes[0] == 0x2D && (bytes[1] >> 4) == 0xF;
    }

    /// <summary>The length of the instruction that starts with <paramref name="first"/>: 2 or 3; 0 for op0 14 and 15.</summary>
    public static int Length(byte first) => (first & 0xF) switch
    {
        >= 8 and <= 13 => 2,
        >= 14 => 0,
        _ => 3,
    };

    private static List<XtensaStop> Find(ElfFile elf, string function, Func<byte[], uint, string, XtensaStop?> stop)
    {
        var found = new List<XtensaStop>();
        if (!elf.Symbols.TryGetValue(function, out var start))
        {
            return found;
        }

        var names = elf.Symbols.GroupBy(symbol => symbol.Value).ToDictionary(group => group.Key, group => group.First().Key);
        var starts = elf.Symbols.Values.Distinct().Order().ToList();
        var searched = new HashSet<uint>();
        Search(start, function, 0);
        return found;

        void Search(uint address, string name, int depth)
        {
            if (!searched.Add(address))
            {
                return;
            }

            var end = starts.FirstOrDefault(next => next > address, uint.MaxValue);
            var code = Bytes(elf, address, (int)Math.Min(Longest, end - (long)address));
            var calls = new List<uint>();
            var loaded = new Dictionary<int, uint>();
            var before = found.Count;
            for (var offset = 0; offset < code.Length;)
            {
                var length = Length(code[offset]);
                if (length == 0 || offset + length > code.Length)
                {
                    break;
                }

                var instruction = code[offset..(offset + length)];
                var at = address + (uint)offset;
                if (stop(instruction, at, name) is { } hit)
                {
                    found.Add(hit);
                }
                else if (Call(instruction, at) is { } target)
                {
                    calls.Add(target);
                }
                else if (length == 3 && (instruction[0] & 0xF) == 1)
                {
                    // L32R at, literal: the word at ((PC + 3) & ~3) + (0xFFFF0000 | imm16) * 4, a CALLXn's target later
                    var literal = ((at + 3) & ~3u) + ((0xFFFF0000u | (uint)(instruction[1] | (instruction[2] << 8))) << 2);
                    if (Bytes(elf, literal, 4) is { Length: 4 } word)
                    {
                        loaded[instruction[0] >> 4] = BitConverter.ToUInt32(word);
                    }
                }
                else if (length == 3 && instruction[2] == 0 && (instruction[1] >> 4) == 0 && (instruction[0] & 0xF) == 0 &&
                    (instruction[0] >> 4) is 0xA or >= 0xC && loaded.TryGetValue(instruction[1] & 0xF, out var register))
                {
                    // CALLX0-CALLX12 (t 12-15) or JX (t 10) through a register an L32R loaded
                    calls.Add(register);
                }

                offset += length;
            }

            if (found.Count == before && depth < 2)
            {
                foreach (var call in calls)
                {
                    Search(call, names.GetValueOrDefault(call, $"0x{call:x8}"), depth + 1);
                }
            }
        }
    }

    /// <summary>A direct call's target: CALL0-CALL12 (op0 5, an 18-bit word offset from (PC &amp; ~3) + 4); null for another.</summary>
    public static uint? Call(ReadOnlySpan<byte> instruction, uint at)
    {
        if (instruction.Length != 3 || (instruction[0] & 0xF) != 5)
        {
            return null;
        }

        var offset = (instruction[0] >> 6) | (instruction[1] << 2) | (instruction[2] << 10);
        offset = (offset << 14) >> 14;
        return (uint)((at & ~3u) + 4 + (offset << 2));
    }

    /// <summary>Up to <paramref name="count"/> bytes of the program at <paramref name="address"/>, from its loaded segments.</summary>
    public static byte[] Bytes(ElfFile elf, uint address, int count)
    {
        foreach (var segment in elf.Segments)
        {
            var offset = (long)address - segment.VirtualAddress;
            if (offset >= 0 && offset < segment.Data.Length)
            {
                return segment.Data.AsSpan((int)offset, (int)Math.Min(count, segment.Data.Length - offset)).ToArray();
            }
        }

        return [];
    }
}
