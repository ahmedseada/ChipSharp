using System.Globalization;
using System.Text;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// What a RAM byte's address is made from: a function's frame (placed by the overlay only once every frame's size is
/// known, see <see cref="PadaukFrames"/>), or a symbol: a field of the program, a cell of the runtime
/// (<c>_ChipSharp_Runtime_WriteLineUInt32_PARM_1</c>), the arithmetic helpers' <c>__cs_x</c>, or <c>p</c>.
/// </summary>
internal abstract record CellBase;

/// <summary>The frame of one function of the program in one context (see <see cref="PadaukUnit"/>).</summary>
internal sealed record FrameBase(PadaukUnit Unit) : CellBase
{
    public override string ToString() => Unit.Symbol + "$frame";
}

/// <summary>
/// RAM a symbol names. <see cref="Shared"/> is true for the runtime's cells and the helpers': two of them may be one
/// byte (the runtime's parameters of several functions share their place), so a write to one may change another.
/// </summary>
internal sealed record SymbolBase(string Name, bool Shared) : CellBase
{
    public override string ToString() => Name;
}

/// <summary>One byte of RAM: a base and an offset into it.</summary>
internal sealed record Cell(CellBase Base, int Offset)
{
    public Cell At(int offset) => new(Base, Offset + offset);

    public override string ToString() => Offset == 0 ? Base.ToString()! : $"{Base}+{Offset.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>
/// An immediate: a number (0-255), the low or high byte of a program-memory label's expression
/// (<c>#&lt;(cs_k_text+8)</c>), or the address of a RAM byte, written plain as SDCC writes one (<c>#cs_frames+12</c>,
/// <c>#_cs_counter</c>): sdaspdk's &lt; and &gt; count a label in bytes and halve it, which is right for program memory
/// (a word a byte of the table) and wrong for RAM. A RAM cell's address is placed by the overlay.
/// </summary>
internal sealed record Imm(int? Value, string? Expression = null, bool High = false, Cell? CellAddress = null,
    bool Plain = false)
{
    public static Imm Of(int value) => new(value & 0xff);

    public static Imm Low(string expression) => new(null, expression);

    public static Imm HighOf(string expression) => new(null, expression, true);

    public static Imm AddressOf(Cell cell) => new(null, null, false, cell, Plain: true);

    /// <summary>The address of the RAM a symbol names: <c>#_cs_counter</c>.</summary>
    public static Imm Ram(string symbol) => new(null, symbol, Plain: true);
}

/// <summary>The instructions the generator writes, free-pdk's mnemonics (sdaspdk's forms).</summary>
internal enum K
{
    Label, Comment, Directive,
    MovAK, MovAM, MovMA, MovAIo, MovIoA,
    AddAK, SubAK, AndAK, OrAK, XorAK, CeqsnAK, CneqsnAK, RetK,
    AddAM, SubAM, AddcAM, SubcAM, AndAM, OrAM, XorAM, CeqsnAM, CneqsnAM, XchAM,
    AddMA, SubMA, AddcMA, SubcMA, AndMA, OrMA, XorMA,
    AddcM, SubcM, IncM, DecM, ClearM, NotM, NegM, SlM, SrM, SlcM, SrcM, IzsnM, DzsnM,
    AddcA, SubcA, NotA, NegA, SlA, SrA, SlcA, SrcA, SwapA, IzsnA, DzsnA, PcaddA,
    T0snM, T1snM, Set0M, Set1M, T0snIo, T1snIo, Set0Io, Set1Io,
    IdxmAM, IdxmMA, Pushaf, Popaf,
    Goto, Call, Ret, Reti, Nop,
}

/// <summary>
/// One line of the output: an instruction, a label (<see cref="Global"/>: <c>name::</c>), a comment or a directive.
/// </summary>
internal sealed class Ins
{
    public Ins(K kind) => Kind = kind;

    public K Kind { get; set; }

    /// <summary>The RAM operand.</summary>
    public Cell? M { get; init; }

    /// <summary>The immediate operand.</summary>
    public Imm? Imm { get; init; }

    /// <summary>A label: the target of a goto or call, or the name a label line defines.</summary>
    public string? Target { get; set; }

    /// <summary>An I/O register's address or name (<c>sp</c>), for mov.io and the bit instructions on I/O.</summary>
    public string? Io { get; init; }

    /// <summary>The bit of a bit instruction.</summary>
    public int Bit { get; init; }

    /// <summary>A label line's: global (<c>name::</c>).</summary>
    public bool Global { get; init; }

    /// <summary>A comment's or directive's text, or a comment after an instruction.</summary>
    public string? Text { get; set; }

    /// <summary>True for an instruction that may skip the next one.</summary>
    public bool IsSkip => Kind is K.CeqsnAK or K.CneqsnAK or K.CeqsnAM or K.CneqsnAM or K.IzsnM or K.DzsnM or K.IzsnA
        or K.DzsnA or K.T0snM or K.T1snM or K.T0snIo or K.T1snIo;

    /// <summary>True for a line that is no instruction (it takes no word).</summary>
    public bool IsPseudo => Kind is K.Label or K.Comment or K.Directive;

    /// <summary>True when control never goes on to the next line: goto, ret, reti, ret k, pcadd.</summary>
    public bool EndsFlow => Kind is K.Goto or K.Ret or K.RetK or K.Reti or K.PcaddA;

    /// <summary>True for an instruction that writes A.</summary>
    public bool WritesA => Kind is K.MovAK or K.MovAM or K.MovAIo or K.AddAK or K.SubAK or K.AndAK or K.OrAK
        or K.XorAK or K.RetK or K.AddAM or K.SubAM or K.AddcAM or K.SubcAM or K.AndAM or K.OrAM or K.XorAM or K.XchAM
        or K.AddcA or K.SubcA or K.NotA or K.NegA or K.SlA or K.SrA or K.SlcA or K.SrcA or K.SwapA or K.IzsnA
        or K.DzsnA or K.IdxmAM or K.Popaf or K.Call;

    /// <summary>True for an instruction that reads its RAM operand.</summary>
    public bool ReadsM => M is not null && Kind is not (K.MovMA or K.ClearM);

    /// <summary>True for an instruction that writes its RAM operand.</summary>
    public bool WritesM => Kind is K.MovMA or K.XchAM or K.AddMA or K.SubMA or K.AddcMA or K.SubcMA or K.AndMA
        or K.OrMA or K.XorMA or K.AddcM or K.SubcM or K.IncM or K.DecM or K.ClearM or K.NotM or K.NegM or K.SlM
        or K.SrM or K.SlcM or K.SrcM or K.IzsnM or K.DzsnM or K.Set0M or K.Set1M;

    /// <summary>The instruction as the assembler reads it, its cells placed by <paramref name="place"/>.</summary>
    public string Render(Func<Cell, string> place)
    {
        string M_() => place(M!);
        string I() => Immediate(Imm!, place);
        var text = Kind switch
        {
            K.Label => Target + (Global ? "::" : ":"),
            K.Comment => "; " + Text,
            K.Directive => "    " + Text,
            K.MovAK => $"mov a, {I()}",
            K.MovAM => $"mov a, {M_()}",
            K.MovMA => $"mov {M_()}, a",
            K.MovAIo => $"mov.io a, {Io}",
            K.MovIoA => $"mov.io {Io}, a",
            K.AddAK => $"add a, {I()}",
            K.SubAK => $"sub a, {I()}",
            K.AndAK => $"and a, {I()}",
            K.OrAK => $"or a, {I()}",
            K.XorAK => $"xor a, {I()}",
            K.CeqsnAK => $"ceqsn a, {I()}",
            K.CneqsnAK => $"cneqsn a, {I()}",
            K.RetK => $"ret {I()}",
            K.AddAM => $"add a, {M_()}",
            K.SubAM => $"sub a, {M_()}",
            K.AddcAM => $"addc a, {M_()}",
            K.SubcAM => $"subc a, {M_()}",
            K.AndAM => $"and a, {M_()}",
            K.OrAM => $"or a, {M_()}",
            K.XorAM => $"xor a, {M_()}",
            K.CeqsnAM => $"ceqsn a, {M_()}",
            K.CneqsnAM => $"cneqsn a, {M_()}",
            K.XchAM => $"xch a, {M_()}",
            K.AddMA => $"add {M_()}, a",
            K.SubMA => $"sub {M_()}, a",
            K.AddcMA => $"addc {M_()}, a",
            K.SubcMA => $"subc {M_()}, a",
            K.AndMA => $"and {M_()}, a",
            K.OrMA => $"or {M_()}, a",
            K.XorMA => $"xor {M_()}, a",
            K.AddcM => $"addc {M_()}",
            K.SubcM => $"subc {M_()}",
            K.IncM => $"inc {M_()}",
            K.DecM => $"dec {M_()}",
            K.ClearM => $"clear {M_()}",
            K.NotM => $"not {M_()}",
            K.NegM => $"neg {M_()}",
            K.SlM => $"sl {M_()}",
            K.SrM => $"sr {M_()}",
            K.SlcM => $"slc {M_()}",
            K.SrcM => $"src {M_()}",
            K.IzsnM => $"izsn {M_()}",
            K.DzsnM => $"dzsn {M_()}",
            K.AddcA => "addc a",
            K.SubcA => "subc a",
            K.NotA => "not a",
            K.NegA => "neg a",
            K.SlA => "sl a",
            K.SrA => "sr a",
            K.SlcA => "slc a",
            K.SrcA => "src a",
            K.SwapA => "swap a",
            K.IzsnA => "izsn a",
            K.DzsnA => "dzsn a",
            K.PcaddA => "pcadd a",
            K.T0snM => $"t0sn {M_()}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.T1snM => $"t1sn {M_()}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.Set0M => $"set0 {M_()}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.Set1M => $"set1 {M_()}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.T0snIo => $"t0sn.io {Io}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.T1snIo => $"t1sn.io {Io}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.Set0Io => $"set0.io {Io}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.Set1Io => $"set1.io {Io}, #{Bit.ToString(CultureInfo.InvariantCulture)}",
            K.IdxmAM => $"idxm a, {M_()}",
            K.IdxmMA => $"idxm {M_()}, a",
            K.Pushaf => "push af",
            K.Popaf => "pop af",
            K.Goto => $"goto {Target}",
            K.Call => $"call {Target}",
            K.Ret => "ret",
            K.Reti => "reti",
            K.Nop => "nop",
            _ => throw new InvalidOperationException($"No text for {Kind}."),
        };
        if (IsPseudo)
        {
            return text;
        }

        return Text is null ? "    " + text : "    " + text.PadRight(28) + "; " + Text;
    }

    /// <summary>An immediate as the assembler reads it: <c>#0x12</c>, <c>#&lt;(sym+3)</c>, <c>#&gt;(sym+0x8000)</c>.</summary>
    internal static string Immediate(Imm imm, Func<Cell, string> place)
    {
        if (imm.Value is { } value)
        {
            return string.Create(CultureInfo.InvariantCulture, $"#0x{value:x2}");
        }

        var expression = imm.CellAddress is { } cell ? place(cell) : imm.Expression!;
        if (imm.Plain)
        {
            return "#" + expression;
        }

        return (imm.High ? "#>(" : "#<(") + expression + ")";
    }

    public override string ToString() => Render(cell => cell.ToString());
}

/// <summary>
/// A function's lines as they are written, with what A holds at the end of them (so that a load of what A already
/// holds is left out): the cells whose value it is, a constant, or an immediate. Every instruction that changes A or
/// one of those cells, a label, a call and the instruction after a skip forget it.
/// </summary>
internal sealed class Emitter
{
    private readonly HashSet<Cell> _aCells = [];
    private Imm? _aImm;
    private readonly FrameBase? _own;

    public Emitter(FrameBase? own) => _own = own;

    public List<Ins> Lines { get; } = [];

    /// <summary>The number of words written so far.</summary>
    public int Words => Lines.Count(line => !line.IsPseudo);

    /// <summary>True when A holds <paramref name="cell"/>'s value.</summary>
    public bool AHolds(Cell cell) => _aCells.Contains(cell);

    /// <summary>True when A holds the immediate <paramref name="imm"/>.</summary>
    public bool AHolds(Imm imm) => _aImm is not null && _aImm == imm;

    /// <summary>Forgets what A holds.</summary>
    public void Forget()
    {
        _aCells.Clear();
        _aImm = null;
    }

    public void Comment(string text) => Lines.Add(new Ins(K.Comment) { Text = text });

    public void Label(string name, bool keepA = false, bool global = false)
    {
        Lines.Add(new Ins(K.Label) { Target = name, Global = global });
        if (!keepA)
        {
            Forget();
        }
    }

    public void Emit(Ins ins)
    {
        var afterSkip = Lines.Count > 0 && Lines[^1].IsSkip;
        Lines.Add(ins);
        if (ins.IsPseudo)
        {
            return;
        }

        if (afterSkip && ins.Kind is not (K.Goto or K.Ret or K.RetK or K.Reti))
        {
            // done or not: what both ways have in common is not worth working out
            if (ins.WritesA || ins.WritesM || ins.Kind is K.IdxmMA or K.Call)
            {
                Forget();
            }

            return;
        }

        switch (ins.Kind)
        {
            case K.MovAK:
                Forget();
                _aImm = ins.Imm;
                return;
            case K.MovAM:
                Forget();
                _aCells.Add(ins.M!);
                return;
            case K.MovMA:
                Written(ins.M!);
                _aCells.Add(ins.M!);
                return;
            case K.IdxmMA:
                // a write through p: any cell whose address was taken, which this does not know
                _aCells.Clear();
                return;
            case K.Call or K.Goto or K.Ret or K.RetK or K.Reti or K.PcaddA:
                Forget();
                return;
        }

        if (ins.WritesA)
        {
            Forget();
        }
        else if (ins.WritesM)
        {
            Written(ins.M!);
        }
    }

    /// <summary>A write to <paramref name="cell"/>: A no longer holds it, nor any cell that may be the same byte.</summary>
    private void Written(Cell cell)
    {
        _aCells.Remove(cell);
        switch (cell.Base)
        {
            case SymbolBase { Shared: true }:
                _aCells.RemoveWhere(other => other.Base is SymbolBase { Shared: true });
                break;
            case FrameBase frame when frame != _own:
                // the frames of the functions this one calls may overlay one another
                _aCells.RemoveWhere(other => other.Base is FrameBase f && f != _own);
                break;
        }
    }

    public void Op(K kind, Cell? m = null, Imm? imm = null, string? comment = null) =>
        Emit(new Ins(kind) { M = m, Imm = imm, Text = comment });

    public void Goto(string label) => Emit(new Ins(K.Goto) { Target = label });

    public void Call(string label) => Emit(new Ins(K.Call) { Target = label });

    public void Io(K kind, string io, int bit = 0) => Emit(new Ins(kind) { Io = io, Bit = bit });

    /// <summary>Renders <paramref name="lines"/>, a line each.</summary>
    public static void Write(StringBuilder text, IEnumerable<Ins> lines, Func<Cell, string> place)
    {
        foreach (var line in lines)
        {
            text.Append(line.Render(place)).Append('\n');
        }
    }
}
