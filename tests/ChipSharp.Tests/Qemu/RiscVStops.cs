using System.Buffers.Binary;
using ChipSharp.Image.Uf2;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// Finds where a RISC-V program stops, as the hardware contract says the chips stop (<see cref="XtensaStops"/> is the
/// Xtensa one): it ended, the CPU waits for an interrupt (wfi) in the runtime's chipsharp_halt with nothing left to wake it;
/// it failed, the CPU reaches its breakpoint (ebreak or c.ebreak) in chipsharp_halt_failure. A function's instructions are
/// decoded from its symbol on, by length (the low two bits 11: 4 bytes, else a 2-byte compressed one), up to the next
/// symbol; when the function has none itself, the functions it calls are searched, two calls deep (jal, and on RV32
/// c.jal; c.j and a jal to x0, tail calls, too). The runner puts a breakpoint at each stop found. The stops' operands are
/// 0. After a wfi QEMU leaves the PC on the next instruction (<see cref="WaitLength"/> bytes on).
/// </summary>
internal static class RiscVStops
{
    /// <summary>The longest a function is searched, in bytes.</summary>
    private const int Longest = 4096;

    /// <summary>wfi, ebreak and c.ebreak's encodings.</summary>
    public const uint Wfi = 0x1050_0073, Ebreak = 0x0010_0073, CEbreak = 0x9002;

    /// <summary>The length of wfi: QEMU's PC after it, when the CPU sleeps there.</summary>
    public const int WaitLength = 4;

    /// <summary>The wfis of <paramref name="function"/> (or of what it calls): where the program ends.</summary>
    public static IReadOnlyList<CpuStop> Halts(ElfFile elf, string function) =>
        Find(elf, function, (instruction, length, address, name) => length == 4 && instruction == Wfi
            ? new CpuStop(address, "wfi", 0, name)
            : null);

    /// <summary>The ebreaks and c.ebreaks of <paramref name="function"/> (or of what it calls): where the program fails.</summary>
    public static IReadOnlyList<CpuStop> Failures(ElfFile elf, string function) =>
        Find(elf, function, (instruction, length, address, name) =>
            length == 4 && instruction == Ebreak ? new CpuStop(address, "ebreak", 0, name)
            : length == 2 && instruction == CEbreak ? new CpuStop(address, "c.ebreak", 0, name)
            : null);

    /// <summary>Whether the 4 bytes before <paramref name="bytes"/>'s end are a wfi (QEMU stops with its PC after one).</summary>
    public static bool IsWfi(ReadOnlySpan<byte> bytes) => bytes.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(bytes) == Wfi;

    /// <summary>The length of the instruction whose first halfword is <paramref name="low"/>: 4, or 2 for a compressed one.</summary>
    public static int Length(ushort low) => (low & 3) == 3 ? 4 : 2;

    /// <summary>
    /// A direct jump's target, a call's or a tail call's: jal (any rd; J-type offset), c.jal and c.j (CJ-type); null for any
    /// other instruction.
    /// </summary>
    public static uint? Jump(uint instruction, int length, uint at)
    {
        if (length == 4 && (instruction & 0x7F) == 0x6F)
        {
            var offset = ((instruction >> 31) & 1) << 20 | ((instruction >> 12) & 0xFF) << 12 | ((instruction >> 20) & 1) << 11
                | ((instruction >> 21) & 0x3FF) << 1;
            return (uint)(at + (uint)(((int)offset << 11) >> 11));
        }

        if (length == 2 && (instruction & 3) == 1 && ((instruction >> 13) & 7) is 1 or 5)
        {
            // CJ: offset[11|4|9:8|10|6|7|3:1|5] in bits 12-2
            var i = instruction;
            var offset = ((i >> 12) & 1) << 11 | ((i >> 11) & 1) << 4 | ((i >> 9) & 3) << 8 | ((i >> 8) & 1) << 10
                | ((i >> 7) & 1) << 6 | ((i >> 6) & 1) << 7 | ((i >> 3) & 7) << 1 | ((i >> 2) & 1) << 5;
            return (uint)(at + (uint)(((int)offset << 20) >> 20));
        }

        return null;
    }

    private static List<CpuStop> Find(ElfFile elf, string function, Func<uint, int, uint, string, CpuStop?> stop)
    {
        var found = new List<CpuStop>();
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
            var code = XtensaStops.Bytes(elf, address, (int)Math.Min(Longest, end - (long)address));
            var calls = new List<uint>();
            var before = found.Count;
            for (var offset = 0; offset + 2 <= code.Length;)
            {
                var length = Length(BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(offset)));
                if (offset + length > code.Length)
                {
                    break;
                }

                var instruction = length == 4
                    ? BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(offset))
                    : BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(offset));
                var at = address + (uint)offset;
                if (stop(instruction, length, at, name) is { } hit)
                {
                    found.Add(hit);
                }
                else if (Jump(instruction, length, at) is { } target && (target < address || target >= end))
                {
                    calls.Add(target);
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
}
