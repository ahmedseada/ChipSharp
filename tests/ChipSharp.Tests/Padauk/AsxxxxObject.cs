using System.Globalization;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// An object file of SDCC's assemblers (sdaspdk13, sdaspdk14, sdaspdk15: ASxxxx V5's .rel, written with -o), read for the
/// tests that hold ChipSharp's own Padauk assembler to them. The format is ASxxxx's documented one (asxdoc, "Object
/// Module Format"): "XL3" (hex, little end first, 3-byte addresses), "H", "M name", "S name Def|Ref value" (after an "A"
/// line, a symbol of that area), "A name size n flags f addr a", then "T" lines (an address, 3 bytes, and the bytes
/// there) each followed by its "R" line (0 0, the area's index, then a relocation each: its mode, its offset in the T
/// line, the index of its area or symbol, 2 bytes). sdaspdk writes a relocated instruction as 5 bytes of its T line: the
/// value to add (2 bytes; an area's is its offset in bytes), the instruction's word with its operand 0 (2 bytes), and the
/// bits of a word (13, 14 or 15); a mode with 0x02 names a symbol (else an area), with 0x01 a byte of the value (&lt;),
/// with 0x80 its high byte (&gt;). Addresses of program memory are in bytes, two a word.
/// </summary>
internal sealed class AsxxxxObject
{
    /// <summary>A relocation of an instruction word: at word <paramref name="Word"/> of its area.</summary>
    public sealed record Relocation(int Word, bool OfSymbol, string Target, int Addend, char Select);

    /// <summary>An area: its size in bytes, its words (program memory), its relocations.</summary>
    public sealed class Area(string name, int size)
    {
        public string Name { get; } = name;

        public int Size { get; } = size;

        public SortedDictionary<int, ushort> Words { get; } = [];

        public List<Relocation> Relocations { get; } = [];
    }

    /// <summary>A symbol: its area (null for none) and value; or another module's (<see cref="Defined"/> false).</summary>
    public sealed record Symbol(string Name, bool Defined, string? Area, int Value);

    public string? Module { get; private set; }

    public List<Area> Areas { get; } = [];

    public List<Symbol> Symbols { get; } = [];

    public static AsxxxxObject Parse(string text)
    {
        var result = new AsxxxxObject();
        string[]? pendingT = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (line.Length == 0)
            {
                continue;
            }

            switch (line[0])
            {
                case "M":
                    result.Module = line[1];
                    break;
                case "A":
                    result.Areas.Add(new Area(line[1], Hex(line[3])));
                    break;
                case "S":
                    var defined = line[2].StartsWith("Def", StringComparison.Ordinal);
                    result.Symbols.Add(new Symbol(line[1], defined, result.Areas.Count == 0 ? null : result.Areas[^1].Name,
                        Hex(line[2][3..])));
                    break;
                case "T":
                    pendingT = line;
                    break;
                case "R" when pendingT is not null:
                    result.Apply(pendingT, line);
                    pendingT = null;
                    break;
            }
        }

        return result;
    }

    private void Apply(string[] t, string[] r)
    {
        var bytes = t.Skip(1).Select(Hex).ToArray();
        var area = Areas[Hex(r[3]) | (Hex(r[4]) << 8)];
        var relocations = new Dictionary<int, (int Mode, int Index)>();
        for (var i = 5; i + 3 < r.Length; i += 4)
        {
            relocations[Hex(r[i + 1])] = (Hex(r[i]), Hex(r[i + 2]) | (Hex(r[i + 3]) << 8));
        }

        var address = bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);
        var word = address / 2;
        for (var i = 3; i < bytes.Length; word++)
        {
            if (relocations.TryGetValue(i, out var relocation))
            {
                var addend = (short)(bytes[i] | (bytes[i + 1] << 8));
                area.Words[word] = (ushort)(bytes[i + 2] | (bytes[i + 3] << 8));
                var ofSymbol = (relocation.Mode & 0x02) != 0;
                var select = (relocation.Mode & 0x80) != 0 ? '>' : (relocation.Mode & 0x01) != 0 ? '<' : ' ';
                area.Relocations.Add(new Relocation(word, ofSymbol,
                    ofSymbol ? Symbols[relocation.Index].Name : Areas[relocation.Index].Name, addend, select));
                i += 5;
            }
            else
            {
                area.Words[word] = (ushort)(bytes[i] | (bytes[i + 1] << 8));
                i += 2;
            }
        }
    }

    private static int Hex(string text) => int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
