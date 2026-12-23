using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Isa.Padauk;

namespace ChipSharp.Toolchain.Padauk;

/// <summary>
/// ChipSharp's own Padauk assembler: one .s file in, an object out (<see cref="PdkObject"/>: its areas' words and RAM,
/// the symbols it gives and takes, the operands the linker fills in). The language is the part of SDCC's assemblers'
/// (sdaspdk13, sdaspdk14, sdaspdk15, ASxxxx's) that the Padauk runtime's .s files are written in, which
/// docs/contributing/padauk-backend.md ("The assembly language") fixes:
/// <list type="bullet">
/// <item>labels: <c>name:</c> (the file's own), <c>name::</c> (global), and numeric local labels <c>12$:</c>, known
/// between two ordinary labels (ASxxxx's rule; an .area or an assignment does not end their block);</item>
/// <item><c>.module name</c>, <c>.globl a, b</c>, <c>.area NAME</c> or <c>.area NAME (CODE)</c>, <c>.ds n</c> (bytes of a
/// RAM area), <c>.include "file"</c> (a file of the build, by name), <c>.if</c>, <c>.ifdef</c>, <c>.ifgt</c> (and
/// <c>.ifndef</c>, <c>.ifeq</c>, <c>.ifne</c>, <c>.iflt</c>, <c>.ifle</c>, <c>.ifge</c>), <c>.else</c>, <c>.endif</c>,
/// <c>.even</c>;</item>
/// <item><c>SYM = expr</c> (and <c>SYM == expr</c>, which gives SYM to the other files);</item>
/// <item>expressions (<see cref="PdkExpressionParser"/>), <c>&lt;</c> and <c>&gt;</c> for a value's low and high byte;</item>
/// <item>the instructions as sdaspdk spells them (<see cref="PdkSyntax"/>), only those of the core, with <c>;</c>
/// comments.</item>
/// </list>
/// Where the language is ASxxxx's, the meaning is too, but for what sdaspdk lets through and this refuses: an operand
/// too wide for its field (sdaspdk14 assembles mov.io 0x45 as mov.io 0x05, INTRQ, and set0 m, #8 as bit 0), an I/O
/// address another file defines (sdaspdk leaves it 0), and &lt; or &gt; of a plain number, which sdaspdk doubles
/// (&lt;0x34 is 0x68 there; here it is the number's low byte). <c>.ifdef</c> sees what is defined above it (ASxxxx's
/// later passes see a symbol defined below too). A label of program memory is a word address: sdaspdk counts bytes and
/// its linker halves them for goto, call, &lt; and &gt;, the same words in the end. A bit may also be written
/// <c>m.n</c> or <c>io.n</c>, Padauk's own way. <c>sp</c> and <c>f</c> are sdaspdk's names of the I/O registers 0x02
/// and 0x00; nothing else is predefined: PDK_CORE and the chip's registers come from the include files the runtime
/// writes.
/// </summary>
public sealed partial class PdkAssembler
{
    /// <summary>The areas in RAM: SDCC's pseudo-register p, and the variables. Every other area is program memory.</summary>
    public static IReadOnlyList<string> RamAreas { get; } = ["PREG", "DATA"];

    /// <summary>How deep includes may go: a file that includes itself would never end.</summary>
    private const int IncludeDepth = 16;

    /// <summary>How many errors one file reports before it stops listing them.</summary>
    private const int MaximumErrors = 20;

    private readonly Func<string, string?> _includes;

    /// <param name="core">The core the file is for: its instructions, and how far each reaches.</param>
    /// <param name="includes">The text of a file <c>.include</c> names, or null when the build has none of that name.</param>
    public PdkAssembler(PdkCore core, Func<string, string?>? includes = null)
    {
        ArgumentNullException.ThrowIfNull(core);
        Core = core;
        _includes = includes ?? (_ => null);
    }

    public PdkCore Core { get; }

    /// <summary>The object of <paramref name="text"/>, the file <paramref name="fileName"/>.</summary>
    /// <exception cref="ChipSharpException">The file has mistakes: each with its file and line.</exception>
    public PdkObject Assemble(string fileName, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(text);
        return new Run(this, fileName).Assemble(text);
    }

    // "name:" and "name::" at the start of a line; a numeric local label ("12$:") too
    [GeneratedRegex(@"^(?<name>[A-Za-z_.$][A-Za-z0-9_.$]*|[0-9]+\$)[ \t]*(?<colons>::?)")]
    private static partial Regex LabelAtStart();

    // "NAME = expr" and "NAME == expr"
    [GeneratedRegex(@"^(?<name>[A-Za-z_.$][A-Za-z0-9_.$]*)[ \t]*(?<op>==?)(?!=)(?<expr>.*)$")]
    private static partial Regex Assignment();

    // a bit instruction's operand written m.n or io.n
    [GeneratedRegex(@"^(?<at>.+)\.(?<bit>[0-7])$")]
    private static partial Regex DottedBit();

    // ".area NAME" and ".area NAME (CODE)"
    [GeneratedRegex(@"^(?<name>[A-Za-z_.$][A-Za-z0-9_.$]*)[ \t]*(\((?<flags>[^)]*)\))?$")]
    private static partial Regex AreaArguments();

    /// <summary>A symbol of the file: a label in one of its sections, or an assignment's expression.</summary>
    private abstract record Symbol(PdkSource Source);

    private sealed record Label(int Section, int Offset, PdkSource Source) : Symbol(Source);

    private sealed record Equate(PdkExpression Expression, PdkSource Source) : Symbol(Source);

    /// <summary>A value: a number, or an address the linker knows (a section's, another file's symbol's) plus a number.</summary>
    private readonly record struct Value(int Constant, int Section = -1, string? Symbol = null, PdkSelect Select = PdkSelect.None)
    {
        public bool IsAbsolute => Section < 0 && Symbol is null;
    }

    /// <summary>A section being assembled.</summary>
    private sealed class SectionBuilder(string area, bool isCode)
    {
        public string Area { get; } = area;

        public bool IsCode { get; } = isCode;

        public List<ushort> Words { get; } = [];

        public int Bytes { get; set; }

        public int Alignment { get; set; } = 1;

        public List<PdkRelocation> Relocations { get; } = [];

        public int Location => IsCode ? Words.Count : Bytes;
    }

    /// <summary>An instruction whose operand is worked out once the whole file is read (a label below it, an equate).</summary>
    private sealed record Pending(int Section, int Offset, PdkOp Op, PdkExpression? Operand, PdkExpression? Bit,
        PdkSource Source, string Written);

    /// <summary>An open .if: whether the lines around it are assembled, whether its own branch was taken, past .else.</summary>
    private sealed record Conditional(bool Outer, bool Taken, bool InElse, PdkSource Source)
    {
        public bool Active => Outer && (InElse ? !Taken : Taken);
    }

    /// <summary>One assembly of one file.</summary>
    private sealed class Run(PdkAssembler assembler, string fileName)
    {
        private readonly PdkCore _core = assembler.Core;
        private readonly List<string> _errors = [];
        private readonly List<SectionBuilder> _sections = [];
        private readonly Dictionary<string, Symbol> _symbols = new(StringComparer.Ordinal);
        // the names given to the other files (.globl, ::, ==) and those taken from them, each in the order first seen
        private readonly List<string> _globals = [];
        private readonly List<string> _externals = [];
        private readonly HashSet<string> _externalSet = new(StringComparer.Ordinal);
        private readonly List<Pending> _pending = [];
        private readonly Stack<Conditional> _conditionals = new();
        private readonly HashSet<string> _evaluating = new(StringComparer.Ordinal);
        private string? _module;
        private int _current = -1;
        private int _block;
        private int _depth;

        private bool Active => _conditionals.Count == 0 || _conditionals.Peek().Active;

        public PdkObject Assemble(string text)
        {
            Lines(fileName, text);
            foreach (var open in _conditionals)
            {
                Error(open.Source, "this .if has no .endif");
            }

            foreach (var pending in _pending)
            {
                Catch(pending.Source, () => Encode(pending));
            }

            var exports = new List<PdkSymbol>();
            var imports = new List<string>();
            foreach (var name in _globals)
            {
                if (!_symbols.TryGetValue(name, out var symbol))
                {
                    imports.Add(name);
                    continue;
                }

                Catch(symbol.Source, () =>
                {
                    var value = Evaluate(new PdkName(name, name), final: true, "a symbol given to the other files");
                    exports.Add(value switch
                    {
                        { Symbol: not null } => throw new PdkSyntaxException($"{name} cannot be given to the other files: " +
                            $"it is another file's symbol, {value.Symbol}"),
                        { Select: not PdkSelect.None } => throw new PdkSyntaxException($"{name} cannot be given to the " +
                            "other files: it is a byte of an address"),
                        _ => new PdkSymbol(name, value.Section, value.Constant, symbol.Source),
                    });
                });
            }

            imports.AddRange(_externals.Where(name => !_globals.Contains(name, StringComparer.Ordinal)));
            if (_errors.Count > 0)
            {
                throw new ChipSharpException(string.Join('\n', _errors.Take(MaximumErrors)) +
                    (_errors.Count > MaximumErrors ? $"\n... and {_errors.Count - MaximumErrors} more" : ""));
            }

            return new PdkObject(fileName, _module, _core,
                [.. _sections.Select(section => new PdkSection(section.Area, section.IsCode, [.. section.Words],
                    section.IsCode ? section.Words.Count : section.Bytes, section.Alignment, [.. section.Relocations]))],
                exports, imports);
        }

        private void Lines(string file, string text)
        {
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var source = new PdkSource(file, i + 1);
                Catch(source, () => Line(lines[i].TrimEnd('\r'), source));
            }
        }

        private void Catch(PdkSource source, Action action)
        {
            try
            {
                action();
            }
            catch (PdkSyntaxException e)
            {
                Error(source, e.Message);
            }
        }

        private void Error(PdkSource source, string message) => _errors.Add($"{source}: {message}");

        private void Line(string line, PdkSource source)
        {
            var code = WithoutComment(line).Trim();
            if (code.Length == 0)
            {
                return;
            }

            if (!Active)
            {
                // a skipped part: only its .if, .else and .endif count, to find where it ends
                if (code[0] == '.')
                {
                    var word = FirstWord(code).ToLowerInvariant();
                    if (word.StartsWith(".if", StringComparison.Ordinal))
                    {
                        _conditionals.Push(new Conditional(false, false, false, source));
                    }
                    else if (word is ".else" or ".endif")
                    {
                        Directive(word, "", source);
                    }
                }

                return;
            }

            while (LabelAtStart().Match(code) is { Success: true } label)
            {
                DefineLabel(label.Groups["name"].Value, label.Groups["colons"].Value == "::", source);
                code = code[label.Length..].Trim();
            }

            if (code.Length == 0)
            {
                return;
            }

            if (code[0] == '.')
            {
                var word = FirstWord(code);
                Directive(word.ToLowerInvariant(), code[word.Length..].Trim(), source);
            }
            else if (Assignment().Match(code) is { Success: true } assignment)
            {
                Assign(assignment.Groups["name"].Value, assignment.Groups["op"].Value == "==",
                    assignment.Groups["expr"].Value, source);
            }
            else
            {
                Instruction(code, source);
            }
        }

        /// <summary>The line up to its ';', which a character in single quotes or a name in double quotes does not end.</summary>
        private static string WithoutComment(string line)
        {
            char? quote = null;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quote is { } open)
                {
                    quote = c == open ? null : quote;
                }
                else if (c is '"' or '\'')
                {
                    quote = c;
                }
                else if (c == ';')
                {
                    return line[..i];
                }
            }

            return line;
        }

        private static string FirstWord(string code)
        {
            var end = 0;
            while (end < code.Length && !char.IsWhiteSpace(code[end]))
            {
                end++;
            }

            return code[..end];
        }

        /// <summary>The name a numeric local label has in the block it is written in.</summary>
        private string LocalName(string written) => written + "@" + _block.ToString(CultureInfo.InvariantCulture);

        private static void CheckName(string name)
        {
            if (name is "a" or "af" or "sp" or "f")
            {
                throw new PdkSyntaxException($"'{name}' is the name of a register, not of a symbol");
            }
        }

        private void Global(string name)
        {
            if (!_globals.Contains(name, StringComparer.Ordinal))
            {
                _globals.Add(name);
            }
        }

        private SectionBuilder Section()
        {
            if (_current < 0)
            {
                // before any .area: the area CODE (ASxxxx's default area is _CODE; there is no such area to place here)
                OpenArea("CODE", isCode: true);
            }

            return _sections[_current];
        }

        private void OpenArea(string area, bool isCode)
        {
            _current = _sections.FindIndex(section => section.Area == area);
            if (_current < 0)
            {
                _sections.Add(new SectionBuilder(area, isCode));
                _current = _sections.Count - 1;
            }
        }

        private void DefineLabel(string written, bool global, PdkSource source)
        {
            var local = PdkExpressionParser.IsLocalLabel(written);
            if (local && global)
            {
                throw new PdkSyntaxException($"{written} is a local label: it cannot be global (::)");
            }

            if (!local)
            {
                CheckName(written);
                _block++; // an ordinary label starts a block of numeric local labels
            }

            var name = local ? LocalName(written) : written;
            var section = Section();
            Define(name, written, new Label(_current, section.Location, source));
            if (global)
            {
                Global(name);
            }
        }

        private void Define(string name, string written, Symbol symbol)
        {
            if (_symbols.TryGetValue(name, out var earlier))
            {
                throw new PdkSyntaxException($"{written} is defined twice: first at {earlier.Source}");
            }

            _symbols[name] = symbol;
        }

        private void Assign(string name, bool global, string text, PdkSource source)
        {
            CheckName(name);
            if (PdkExpressionParser.IsLocalLabel(name))
            {
                throw new PdkSyntaxException($"{name} is a local label's name: an assignment needs a symbol");
            }

            Define(name, name, new Equate(Parse(text), source));
            if (global)
            {
                Global(name);
            }
        }

        private PdkExpression Parse(string text) => PdkExpressionParser.Parse(text, LocalName);

        private void Directive(string directive, string arguments, PdkSource source)
        {
            switch (directive)
            {
                case ".module":
                    _module = SymbolName(arguments, ".module");
                    break;
                case ".globl":
                    foreach (var name in arguments.Split(','))
                    {
                        var symbol = SymbolName(name.Trim(), ".globl");
                        CheckName(symbol);
                        if (PdkExpressionParser.IsLocalLabel(symbol))
                        {
                            throw new PdkSyntaxException($"{symbol} is a local label: it cannot be global");
                        }

                        Global(symbol);
                    }

                    break;
                case ".area":
                    Area(arguments);
                    break;
                case ".ds":
                    var section = Section();
                    var bytes = Absolute(arguments, ".ds");
                    if (section.IsCode)
                    {
                        throw new PdkSyntaxException($".ds reserves RAM, in a RAM area ({string.Join(" or ", RamAreas)}), " +
                            $"not in {section.Area}");
                    }

                    section.Bytes += bytes is >= 0 and <= 0x10000
                        ? bytes
                        : throw new PdkSyntaxException($".ds {bytes}: the bytes must be 0 to 65536");
                    break;
                case ".even":
                    var even = Section();
                    if (!even.IsCode)
                    {
                        // a RAM area: the next byte even, and the section where an even address keeps it even
                        even.Bytes += even.Bytes & 1;
                        even.Alignment = 2;
                    }

                    // in program memory every instruction is a word: in ASxxxx's bytes, every address is even already
                    break;
                case ".include":
                    Include(arguments, source);
                    break;
                case ".if" or ".ifne" or ".ifeq" or ".ifgt" or ".iflt" or ".ifge" or ".ifle":
                    var value = Absolute(arguments, directive);
                    _conditionals.Push(new Conditional(Active, directive switch
                    {
                        ".if" or ".ifne" => value != 0,
                        ".ifeq" => value == 0,
                        ".ifgt" => value > 0,
                        ".iflt" => value < 0,
                        ".ifge" => value >= 0,
                        _ => value <= 0,
                    }, false, source));
                    break;
                case ".ifdef" or ".ifndef":
                    var defined = IsDefined(SymbolName(arguments, directive));
                    _conditionals.Push(new Conditional(Active, defined == (directive == ".ifdef"), false, source));
                    break;
                case ".else":
                    if (_conditionals.Count == 0 || _conditionals.Peek().InElse)
                    {
                        throw new PdkSyntaxException(_conditionals.Count == 0 ? ".else without an .if" : "a second .else in one .if");
                    }

                    _conditionals.Push(_conditionals.Pop() with { InElse = true });
                    break;
                case ".endif":
                    if (_conditionals.Count == 0)
                    {
                        throw new PdkSyntaxException(".endif without an .if");
                    }

                    _conditionals.Pop();
                    break;
                default:
                    throw new PdkSyntaxException($"{directive} is not a directive of this assembler (it has .module, .globl, " +
                        ".area, .ds, .include, .if, .ifdef, .ifgt, .else, .endif and .even)");
            }
        }

        private bool IsDefined(string name) =>
            _symbols.ContainsKey(PdkExpressionParser.IsLocalLabel(name) ? LocalName(name) : name);

        private static string SymbolName(string text, string directive)
        {
            var name = text.Trim();
            return name.Length > 0 && (PdkExpressionParser.IsSymbolStart(name[0]) || PdkExpressionParser.IsLocalLabel(name))
                && name.All(PdkExpressionParser.IsSymbolPart)
                    ? name
                    : throw new PdkSyntaxException($"{directive} takes a name, not '{name}'");
        }

        private void Area(string arguments)
        {
            if (AreaArguments().Match(arguments) is not { Success: true } match)
            {
                throw new PdkSyntaxException($".area takes a name and maybe (CODE), not '{arguments}'");
            }

            var name = match.Groups["name"].Value;
            var flags = match.Groups["flags"].Value.Trim();
            var isCode = !RamAreas.Contains(name, StringComparer.Ordinal);
            if (flags.Length > 0 && !(flags == "CODE" && isCode) && !(flags == "DATA" && !isCode))
            {
                throw new PdkSyntaxException(flags is "CODE" or "DATA"
                    ? $"{name} is {(isCode ? "program memory" : "RAM")}, not ({flags}): the RAM areas are " +
                      $"{string.Join(" and ", RamAreas)}, every other area is program memory"
                    : $".area {name} ({flags}): the only option is (CODE)");
            }

            var existing = _sections.Find(section => section.Area == name);
            OpenArea(name, existing?.IsCode ?? isCode);
        }

        private void Include(string arguments, PdkSource source)
        {
            if (arguments.Length < 2 || arguments[0] != '"' || arguments[^1] != '"')
            {
                throw new PdkSyntaxException($".include takes a file's name in double quotes, not '{arguments}'");
            }

            var name = arguments[1..^1];
            var text = assembler._includes(name)
                ?? throw new PdkSyntaxException($"the build has no file '{name}' to include");
            if (_depth >= IncludeDepth)
            {
                throw new PdkSyntaxException($"includes go {IncludeDepth} deep at '{name}': does a file include itself?");
            }

            _depth++;
            try
            {
                Lines(name, text);
            }
            finally
            {
                _depth--;
            }
        }

        /// <summary>The number <paramref name="text"/> is, which must be known where it stands (a directive's).</summary>
        private int Absolute(string text, string what)
        {
            var value = Evaluate(Parse(text), final: false, what);
            return value.IsAbsolute
                ? value.Constant
                : throw new PdkSyntaxException($"{what} needs a number, not an address the linker knows ('{text.Trim()}')");
        }

        private void Instruction(string code, PdkSource source)
        {
            var mnemonicText = FirstWord(code);
            var mnemonic = mnemonicText.ToLowerInvariant();
            var operands = Operands(code[mnemonicText.Length..]);
            if (!PdkSyntax.Forms.TryGetValue(mnemonic, out var forms))
            {
                throw new PdkSyntaxException(PdkSyntax.Forms.ContainsKey(mnemonic + ".io")
                    ? $"'{mnemonicText}' needs .io for an I/O register ({mnemonic}.io), or another form"
                    : $"'{mnemonicText}' is not an instruction");
            }

            // a bit written m.n or io.n (Padauk's own way), as m, #n
            if (operands.Count == 1 && forms.All(form => form.Slots is [_, PdkSlot.Bit])
                && DottedBit().Match(operands[0]) is { Success: true } dotted)
            {
                operands = [dotted.Groups["at"].Value.Trim(), "#" + dotted.Groups["bit"].Value];
            }

            var form = forms.FirstOrDefault(form => Fits(form, operands))
                ?? throw new PdkSyntaxException($"{mnemonic} takes {string.Join("; ", forms.Select(f => f.Text))}, " +
                    $"not '{string.Join(", ", operands)}'");
            CheckCore(form.Op);

            var section = Section();
            if (!section.IsCode)
            {
                throw new PdkSyntaxException($"an instruction in the RAM area {section.Area}: instructions go in program " +
                    "memory (.area CODE)");
            }

            PdkExpression? operand = null;
            PdkExpression? bit = null;
            var written = "";
            for (var i = 0; i < operands.Count; i++)
            {
                var text = operands[i];
                switch (form.Slots[i])
                {
                    case PdkSlot.Constant:
                        written = text[1..].Trim();
                        operand = Parse(written);
                        break;
                    case PdkSlot.Bit:
                        bit = Parse(text[1..]);
                        break;
                    case PdkSlot.Io:
                        // sdaspdk's names of two registers: the stack pointer (0x02) and the flags (0x00)
                        written = text;
                        operand = text switch
                        {
                            "sp" => new PdkNumber(0x02),
                            "f" => new PdkNumber(0x00),
                            _ => Parse(text),
                        };
                        break;
                    case PdkSlot.Memory or PdkSlot.Code:
                        if (text is "sp" or "f")
                        {
                            throw new PdkSyntaxException($"{text} is an I/O register: write {mnemonic}.io, as sdaspdk only " +
                                "warns when it reads it as one");
                        }

                        written = text;
                        operand = Parse(text);
                        break;
                }
            }

            _pending.Add(new Pending(_current, section.Words.Count, form.Op, operand, bit, source, written));
            section.Words.Add(0);
        }

        /// <summary>The operands after the mnemonic: split at the commas outside parentheses and quotes.</summary>
        private static List<string> Operands(string text)
        {
            var operands = new List<string>();
            if (text.Trim().Length == 0)
            {
                return operands;
            }

            var depth = 0;
            var start = 0;
            char? quote = null;
            for (var i = 0; i <= text.Length; i++)
            {
                var c = i < text.Length ? text[i] : ',';
                if (quote is { } open)
                {
                    quote = c == open && i < text.Length ? null : quote;
                    continue;
                }

                if (c == '\'' && i < text.Length)
                {
                    quote = c;
                }
                else if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth = depth > 0 ? depth - 1 : throw new PdkSyntaxException("a '(' is missing");
                }
                else if (c == ',' && depth == 0)
                {
                    var operand = text[start..i].Trim();
                    operands.Add(operand.Length > 0 ? operand : throw new PdkSyntaxException("an operand is missing"));
                    start = i + 1;
                }
            }

            return depth == 0 ? operands : throw new PdkSyntaxException("a ')' is missing");
        }

        private static bool Fits(PdkForm form, List<string> operands) =>
            form.Slots.Length == operands.Count && form.Slots.Zip(operands).All(pair => pair.First switch
            {
                PdkSlot.A => pair.Second == "a",
                PdkSlot.Af => pair.Second == "af",
                PdkSlot.Constant or PdkSlot.Bit => pair.Second.StartsWith('#'),
                _ => pair.Second is not ("a" or "af") && !pair.Second.StartsWith('#'),
            });

        /// <summary>
        /// Holds an operation to the core: its tables' (<see cref="PdkCore.Has"/>), and on the PDK15 no xor io, a, which
        /// free-pdk's PDK15 table marks as not there on the PFS173 and the PFS123 (docs/contributing/padauk-backend.md).
        /// </summary>
        private void CheckCore(PdkOp op)
        {
            if (!_core.Has(op) || (op == PdkOp.XorIoA && _core.Number == 15))
            {
                throw new PdkSyntaxException($"the {_core.Name} core has no {PdkCore.Mnemonic(op)} (free-pdk's {_core.Name} " +
                    "instruction set)");
            }
        }

        /// <summary>The word of an instruction, once its operand is known, or with a relocation for the linker.</summary>
        private void Encode(Pending pending)
        {
            var section = _sections[pending.Section];
            var mnemonic = PdkCore.Mnemonic(pending.Op);
            var bit = 0;
            if (pending.Bit is { } bitExpression)
            {
                var value = Evaluate(bitExpression, final: true, "a bit");
                bit = value.IsAbsolute && value.Constant is >= 0 and <= 7
                    ? value.Constant
                    : throw new PdkSyntaxException(value.IsAbsolute
                        ? $"bit {value.Constant}: a bit is 0 to 7"
                        : "a bit must be a number 0 to 7, not an address");
            }

            if (pending.Operand is not { } operandExpression)
            {
                section.Words[pending.Offset] = _core.Encode(pending.Op, 0, bit);
                return;
            }

            var operand = Evaluate(operandExpression, final: true, mnemonic);
            var kind = _core.OperandOf(pending.Op);
            if (operand.IsAbsolute)
            {
                section.Words[pending.Offset] = _core.Encode(pending.Op, Field(kind, operand.Constant, pending.Op), bit);
                return;
            }

            if (kind is PdkOperand.Io or PdkOperand.BitIo)
            {
                throw new PdkSyntaxException($"{mnemonic}: an I/O address must be a number known in the file (an " +
                    "assignment), not an address the linker knows");
            }

            if (operand.Select != PdkSelect.None && kind != PdkOperand.Constant)
            {
                throw new PdkSyntaxException($"{mnemonic}: < and > pick a byte of a constant (#<x), not of this operand");
            }

            section.Words[pending.Offset] = _core.Encode(pending.Op, 0, bit);
            section.Relocations.Add(new PdkRelocation(pending.Offset, pending.Op, bit, operand.Symbol, operand.Section,
                operand.Constant, operand.Select, pending.Source, pending.Written));
        }

        /// <summary>A number in an operand's field, which must reach it on the core (sdaspdk would cut it to the field).</summary>
        private int Field(PdkOperand kind, int value, PdkOp op)
        {
            var limit = _core.OperandLimit(op);
            var mnemonic = PdkCore.Mnemonic(op);
            string Hex(int number) => "0x" + number.ToString(number < 0x100 ? "x2" : "x3", CultureInfo.InvariantCulture);
            return kind switch
            {
                PdkOperand.Constant => value is >= -128 and <= 255
                    ? value & 0xff
                    : throw new PdkSyntaxException($"{mnemonic}: {value} does not fit in a byte (-128 to 255)"),
                PdkOperand.WordMemory when (value & 1) != 0 => throw new PdkSyntaxException(
                    $"{mnemonic} takes an even RAM address (a 16-bit cell), not {Hex(value)}"),
                _ when value >= 0 && value < limit => value,
                PdkOperand.Io or PdkOperand.BitIo => throw new PdkSyntaxException(
                    $"{mnemonic}: I/O address {Hex(value)} is past the {_core.Name}'s I/O space, 0x00-{Hex(limit - 1)}"),
                PdkOperand.Address => throw new PdkSyntaxException(
                    $"{mnemonic}: word {Hex(value)} is past the {limit} words the {_core.Name}'s goto and call reach"),
                _ => throw new PdkSyntaxException(
                    $"{mnemonic}: RAM address {Hex(value)} is past what it reaches on the {_core.Name}, 0x00-{Hex(limit - 1)}"),
            };
        }

        /// <summary>
        /// The value of <paramref name="expression"/>. While the file is read (<paramref name="final"/> false: a
        /// directive's, an .if's) every symbol must be defined above; once it is all read, a symbol the file does not
        /// define is another file's, which the linker finds.
        /// </summary>
        private Value Evaluate(PdkExpression expression, bool final, string what)
        {
            switch (expression)
            {
                case PdkNumber number:
                    return new Value(number.Value);
                case PdkName name:
                    return Name(name, final, what);
                case PdkUnary unary:
                    var operand = Evaluate(unary.Operand, final, what);
                    return unary.Operator switch
                    {
                        '+' => operand,
                        '-' => new Value(unchecked(-Number(operand, "-"))),
                        '~' => new Value(~Number(operand, "~")),
                        _ when operand.IsAbsolute => new Value(unary.Operator == '<'
                            ? operand.Constant & 0xff
                            : (int)((uint)operand.Constant >> 8) & 0xff),
                        _ when operand.Select != PdkSelect.None => throw new PdkSyntaxException("a byte of a byte"),
                        _ => operand with { Select = unary.Operator == '<' ? PdkSelect.Low : PdkSelect.High },
                    };
                case PdkBinary binary:
                    var left = Evaluate(binary.Left, final, what);
                    var right = Evaluate(binary.Right, final, what);
                    return Binary(binary.Operator, left, right);
                default:
                    throw new InvalidOperationException(expression.ToString());
            }
        }

        private Value Name(PdkName name, bool final, string what)
        {
            CheckName(name.Written);
            if (_symbols.TryGetValue(name.Name, out var symbol))
            {
                if (symbol is Label label)
                {
                    return new Value(label.Offset, label.Section);
                }

                var equate = (Equate)symbol;
                if (!_evaluating.Add(name.Name))
                {
                    throw new PdkSyntaxException($"{name.Written} is defined by itself");
                }

                try
                {
                    return Evaluate(equate.Expression, final, what);
                }
                finally
                {
                    _evaluating.Remove(name.Name);
                }
            }

            if (PdkExpressionParser.IsLocalLabel(name.Written))
            {
                throw new PdkSyntaxException(final
                    ? $"{name.Written} is not defined: a local label is known between two ordinary labels"
                    : $"{name.Written} is not defined above: {what} needs a value known where it stands");
            }

            if (!final)
            {
                throw new PdkSyntaxException($"{name.Written} is not defined above: {what} needs a value known where it stands");
            }

            if (_externalSet.Add(name.Name))
            {
                _externals.Add(name.Name);
            }
            return new Value(0, Symbol: name.Name);
        }

        private static int Number(Value value, string op) => value.IsAbsolute
            ? value.Constant
            : throw new PdkSyntaxException($"'{op}' takes a number, not an address the linker knows ({Base(value)}): " +
                "only + and - a number go with an address");

        private static string Base(Value value) => value.Symbol ?? "a label";

        private static Value Binary(string op, Value left, Value right)
        {
            if (left.IsAbsolute && right.IsAbsolute)
            {
                var (a, b) = (left.Constant, right.Constant);
                return new Value(unchecked(op switch
                {
                    "+" => a + b,
                    "-" => a - b,
                    "*" => a * b,
                    // sdaspdk divides, takes the remainder and shifts right as on 32 bits without a sign (-7 / 2 is
                    // 0x7ffffffc, -1 >> 28 is 15)
                    "/" => b == 0 ? throw new PdkSyntaxException("a division by 0") : (int)((uint)a / (uint)b),
                    "%" => b == 0 ? throw new PdkSyntaxException("a remainder of a division by 0") : (int)((uint)a % (uint)b),
                    "<<" => (uint)b < 32 ? a << b : 0,
                    ">>" => (uint)b < 32 ? (int)((uint)a >> b) : 0,
                    "&" => a & b,
                    "|" => a | b,
                    _ => a ^ b,
                }));
            }

            switch (op)
            {
                case "+" when left.IsAbsolute || right.IsAbsolute:
                    var (address, number) = left.IsAbsolute ? (right, left.Constant) : (left, right.Constant);
                    return address.Select == PdkSelect.None
                        ? address with { Constant = unchecked(address.Constant + number) }
                        : throw new PdkSyntaxException("a byte of an address (< or >) takes nothing added after it: write " +
                            "<(x + 1)");
                case "-" when right.IsAbsolute:
                    return left.Select == PdkSelect.None
                        ? left with { Constant = unchecked(left.Constant - right.Constant) }
                        : throw new PdkSyntaxException("a byte of an address (< or >) takes nothing taken from it after it: " +
                            "write <(x - 1)");
                case "-" when left.Section == right.Section && left.Symbol == right.Symbol
                    && left.Select == PdkSelect.None && right.Select == PdkSelect.None:
                    // two labels of one section, or one symbol: how far apart they are
                    return new Value(unchecked(left.Constant - right.Constant));
                default:
                    throw new PdkSyntaxException($"'{op}' takes numbers, not addresses the linker knows " +
                        $"({Base(left.IsAbsolute ? right : left)}): only + and - a number go with an address");
            }
        }
    }
}
