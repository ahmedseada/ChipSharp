using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// The symbols of a program's ELF file, looked up by address as Renode's monitor command <c>sysbus FindSymbolAt</c>
/// looks them up: what tests/ChipSharp.Tests/Renode/RenodeRun.cs prints after a run ("TimeUp in wait_until"), and the
/// stop line of chipsim's STM32 commands. ChipSharp's own code, not a port: it does what renode-infrastructure's
/// SymbolLookup, Symbol and SystemBus.FindSymbolAt do at commit 137582ff0564c25f0bf3ea24870018c87a66f88c (Renode
/// 1.17.1's) for one ELF file loaded with <c>sysbus LoadELF</c>:
/// <list type="bullet">
/// <item>the symbol table's entries, but those of no section (SHN_UNDEF), of type FILE, and the mapping symbols $a, $d,
/// $t and $x of type NOTYPE; on an ARM file every value with bit 0 set loses it (the Thumb bit, whatever the type), and
/// the symbol runs from there for its size; a symbol with no name is left out;</item>
/// <item>of the symbols with the same start and end, the most important one (a function over the other types, then a
/// global over a local or a weak one, Symbol.IsMoreImportantThan); kept from Renode, a symbol whose start and end hash as
/// another range's (IntervalComparer's hash) is left out;</item>
/// <item>sorted by start, the longer first; a label (a symbol of no length, local or weak, not a function) inside the
/// symbol before it dropped;</item>
/// <item>an address is in the innermost symbol that contains it (its start, or after its start and before its end), or
/// in a symbol of no length at or before it that the next symbol does not start before; none past the end of the loaded
/// segments and the symbols;</item>
/// <item>the answer is the symbol's name, "name (entry)" at its first byte, "name+0x2A (guessed)" past a symbol of no
/// length (Symbol.ToStringRelative).</item>
/// </list>
/// Not done: C++ names (_Z...) are not demangled (ChipSharp's programs have none).
/// </summary>
public sealed class Stm32Symbols
{
    private const int TypeNotSpecified = 0, TypeFunction = 2, TypeFile = 4;
    private const int BindingLocal = 0, BindingWeak = 2;

    private readonly Symbol[] _symbols;
    private readonly int[] _enclosing;
    private readonly ulong _maxLoadAddress;

    private Stm32Symbols(Symbol[] symbols, int[] enclosing, ulong maxLoadAddress, ulong? firstSection)
    {
        _symbols = symbols;
        _enclosing = enclosing;
        _maxLoadAddress = maxLoadAddress;
        FirstSectionAddress = firstSection;
    }

    /// <summary>
    /// The lowest load address of the file's allocated sections (Renode's FirstNotNullSectionAddress), which Renode's
    /// Cortex-M takes for its vector table after a reset, when nothing has set it; null for none.
    /// </summary>
    public ulong? FirstSectionAddress { get; }

    /// <summary>What <c>sysbus FindSymbolAt</c> answers for <paramref name="address"/>; empty when no symbol has it.</summary>
    public string Find(ulong address)
    {
        if (address > _maxLoadAddress || _symbols.Length == 0)
        {
            return "";
        }

        // Renode's SortedIntervals.TryGet: a binary search for a marker at the address, then the enclosing symbols
        var index = Array.BinarySearch(_symbols, new Symbol(address, ulong.MaxValue, "", 0, 0), MarkerComparer.Instance);
        if (index < 0)
        {
            index = ~index;
            if (index == 0)
            {
                return "";
            }

            index--;
        }

        var original = index;
        while (index != -1 && !_symbols[index].Contains(address))
        {
            index = _enclosing[index];
        }

        if (index == -1)
        {
            var symbol = _symbols[original];
            if (symbol.Start <= address && symbol.End == symbol.Start
                && (_symbols.Length == original + 1 || _symbols[original + 1].Start > address))
            {
                index = original;
            }
            else
            {
                return "";
            }
        }

        var found = _symbols[index];
        if (found.Start == address)
        {
            return $"{found.Name} (entry)";
        }

        return found.End == found.Start
            ? string.Create(CultureInfo.InvariantCulture, $"{found.Name}+0x{address - found.Start:X} (guessed)")
            : found.Name;
    }

    /// <summary>The symbols of the ELF file <paramref name="bytes"/>, as <c>sysbus LoadELF</c> loads them.</summary>
    public static Stm32Symbols Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 52)
        {
            return new Stm32Symbols([], [], 0, null);
        }

        uint U32(int at) => at >= 0 && at + 4 <= bytes.Length ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) : 0;
        ushort U16(int at) => at >= 0 && at + 2 <= bytes.Length ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at)) : (ushort)0;
        var thumb = U16(18) == 40; // EM_ARM
        var (programHeaders, programHeaderSize, programHeaderCount) = ((int)U32(28), U16(42), U16(44));
        var (sectionHeaders, sectionHeaderSize, sectionHeaderCount) = ((int)U32(32), U16(46), U16(48));

        // the loaded segments (PT_LOAD) at their physical addresses, as LoadELF loads them
        var maxLoadAddress = 0UL;
        for (var i = 0; i < programHeaderCount; i++)
        {
            var ph = programHeaders + i * programHeaderSize;
            if (U32(ph) == 1)
            {
                maxLoadAddress = Math.Max(maxLoadAddress, (ulong)U32(ph + 12) + U32(ph + 20));
            }
        }

        var sections = new List<(uint Type, uint Flags, uint Address, uint Offset, uint Size, uint Link)>();
        for (var i = 0; i < sectionHeaderCount; i++)
        {
            var sh = sectionHeaders + i * sectionHeaderSize;
            sections.Add((U32(sh + 4), U32(sh + 8), U32(sh + 12), U32(sh + 16), U32(sh + 20), U32(sh + 24)));
        }

        // the lowest physical address of an allocated section (SHF_ALLOC), as the segment that holds its bytes places it
        ulong? firstSection = null;
        foreach (var section in sections.Where(s => s.Type != 0 && (s.Flags & 2) != 0))
        {
            var address = (ulong)section.Address;
            for (var i = 0; i < programHeaderCount; i++)
            {
                var ph = programHeaders + i * programHeaderSize;
                var (offset, fileSize, physical) = (U32(ph + 4), U32(ph + 16), U32(ph + 12));
                if (U32(ph) == 1 && section.Type != 8 && section.Offset >= offset && (ulong)section.Offset + section.Size <= (ulong)offset + fileSize)
                {
                    address = physical + (ulong)(section.Offset - offset);
                    break;
                }
            }

            firstSection = firstSection is { } lowest ? Math.Min(lowest, address) : address;
        }

        string Text(int table, uint at)
        {
            if (table <= 0 || table >= sections.Count)
            {
                return "";
            }

            var (offset, size) = ((int)sections[table].Offset, (int)sections[table].Size);
            if (at >= size || offset < 0 || offset + size > bytes.Length)
            {
                return "";
            }

            var span = bytes.AsSpan(offset + (int)at, size - (int)at);
            var end = span.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end < 0 ? span : span[..end]);
        }

        var entries = new List<Symbol>();
        var symtab = sections.FindIndex(s => s.Type == 2); // SHT_SYMTAB (.symtab)
        if (symtab >= 0)
        {
            var (offset, size, link) = ((int)sections[symtab].Offset, (int)sections[symtab].Size, (int)sections[symtab].Link);
            for (var at = offset; at + 16 <= offset + size && at + 16 <= bytes.Length; at += 16)
            {
                var name = Text(link, U32(at));
                var (value, length, info, index) = (U32(at + 4), U32(at + 8), bytes[at + 12], U16(at + 14));
                var (type, binding) = (info & 0xF, info >> 4);
                if ((type == TypeNotSpecified && name is "$a" or "$d" or "$t" or "$x") || type == TypeFile || index == 0)
                {
                    continue;
                }

                var start = (ulong)value;
                if (thumb && (start & 1) != 0)
                {
                    start--;
                }

                if (name.Length > 0)
                {
                    entries.Add(new Symbol(start, start + length, name, type, binding));
                    maxLoadAddress = Math.Max(maxLoadAddress, start + length);
                }
            }
        }

        var symbols = DropUnusedLabels(Distinct(entries)).ToArray();
        return new Stm32Symbols(symbols, Enclosing(symbols), maxLoadAddress, firstSection);
    }

    // SelectDistinctViaImportance: one symbol for each range, the most important; the first of a hash only
    private static Symbol[] Distinct(List<Symbol> entries)
    {
        var byHash = new Dictionary<int, Symbol>();
        foreach (var symbol in entries)
        {
            var hash = symbol.Hash;
            if (!byHash.TryGetValue(hash, out var existing))
            {
                byHash[hash] = symbol;
            }
            else if (existing.Start == symbol.Start && existing.End == symbol.End && symbol.IsMoreImportantThan(existing))
            {
                byHash[hash] = symbol;
            }
        }

        var sorted = byHash.Values.ToArray();
        Array.Sort(sorted, IntervalComparer.Instance);
        return sorted;
    }

    private static IEnumerable<Symbol> DropUnusedLabels(IEnumerable<Symbol> symbols)
    {
        Symbol? current = null;
        foreach (var symbol in symbols)
        {
            if (!symbol.IsLabel)
            {
                if (current is null || !current.Contains(symbol))
                {
                    current = symbol;
                }

                yield return symbol;
            }
            else if (current is null || !current.Contains(symbol))
            {
                yield return symbol;
            }
        }
    }

    // RebuildEnclosingIntervals: each symbol's innermost enclosing symbol, or -1
    private static int[] Enclosing(Symbol[] symbols)
    {
        var enclosing = new int[symbols.Length];
        if (symbols.Length == 0)
        {
            return enclosing;
        }

        var parents = new Stack<int>();
        parents.Push(-1);
        enclosing[0] = -1;
        for (var i = 1; i < symbols.Length; i++)
        {
            if (symbols[i - 1].Contains(symbols[i]))
            {
                parents.Push(i - 1);
            }
            else
            {
                while (parents.Peek() != -1 && !symbols[parents.Peek()].Contains(symbols[i]))
                {
                    parents.Pop();
                }
            }

            enclosing[i] = parents.Peek();
        }

        return enclosing;
    }

    private sealed record Symbol(ulong Start, ulong End, string Name, int Type, int Binding)
    {
        // Renode's SymbolType and SymbolBinding (ELFSharp's): the defined values, and their importance
        private static readonly Dictionary<int, int> TypeImportance = new() { [4] = 0, [1] = 1, [3] = 2, [13] = 3, [0] = 4, [2] = 5 };
        private static readonly Dictionary<int, int> BindingImportance = new() { [2] = 0, [13] = 1, [0] = 2, [1] = 3 };

        public bool IsLabel => Type != TypeFunction && Binding is BindingLocal or BindingWeak && End == Start;

        // IntervalComparer.GetHashCode, with SymbolAddress's hash (a ulong's)
        public int Hash => unchecked((Start.GetHashCode() * 9901) ^ (End.GetHashCode() * 99990001));

        public bool Contains(ulong address) => Start == address || (Start < address && End > address);

        public bool Contains(Symbol other) => Start <= other.Start && End >= other.End && End > other.Start;

        public bool IsMoreImportantThan(Symbol second)
        {
            if (string.IsNullOrWhiteSpace(Name) || !TypeImportance.ContainsKey(Type))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(second.Name) || !TypeImportance.ContainsKey(second.Type))
            {
                return true;
            }

            return (Type == second.Type && BindingImportance.GetValueOrDefault(Binding) - BindingImportance.GetValueOrDefault(second.Binding) > 0)
                || TypeImportance[Type] - TypeImportance[second.Type] > 0;
        }
    }

    // IntervalComparer: by start, the one that ends later first
    private class IntervalComparer : IComparer<Symbol>
    {
        public static readonly IntervalComparer Instance = new();

        public virtual int Compare(Symbol? lhs, Symbol? rhs) =>
            lhs!.Start != rhs!.Start ? lhs.Start.CompareTo(rhs.Start) : rhs.End.CompareTo(lhs.End);
    }

    // MarkerComparer: a marker (its end the largest address) against a symbol: a symbol that starts at the marker is
    // before it unless it ends there too
    private sealed class MarkerComparer : IntervalComparer
    {
        public static new readonly MarkerComparer Instance = new();

        public override int Compare(Symbol? lhs, Symbol? rhs)
        {
            if (lhs!.End != ulong.MaxValue && rhs!.End != ulong.MaxValue)
            {
                return base.Compare(lhs, rhs);
            }

            var markerIsLhs = lhs.End == ulong.MaxValue;
            var (marker, symbol) = markerIsLhs ? (lhs, rhs!) : (rhs!, lhs);
            var cmp = symbol.Start == marker.Start ? marker.Start.CompareTo(symbol.End) : symbol.Start.CompareTo(marker.Start);
            return markerIsLhs ? -cmp : cmp;
        }
    }
}
