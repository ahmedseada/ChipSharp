using ChipSharp.Isa.Padauk;

namespace ChipSharp.Toolchain.Padauk;

/// <summary>What an operand of an instruction's form is.</summary>
internal enum PdkSlot : byte
{
    /// <summary>The accumulator, <c>a</c>.</summary>
    A,

    /// <summary>The accumulator and the flags, <c>af</c> (push af, pop af).</summary>
    Af,

    /// <summary>A RAM address: an expression.</summary>
    Memory,

    /// <summary>An I/O address: an expression, or sdaspdk's own names of two registers, <c>sp</c> and <c>f</c>.</summary>
    Io,

    /// <summary>A constant: <c>#</c> and an expression.</summary>
    Constant,

    /// <summary>A bit, 0 to 7: <c>#</c> and an expression.</summary>
    Bit,

    /// <summary>A word address of program memory: an expression.</summary>
    Code,
}

/// <summary>An instruction's form: its operands, and the operation they make.</summary>
internal sealed record PdkForm(PdkSlot[] Slots, PdkOp Op)
{
    /// <summary>The form as written, e.g. "a, #k", "m.n", "io, #n".</summary>
    public string Text => Slots.Length == 0 ? "(no operand)" : string.Join(", ", Slots.Select(slot => slot switch
    {
        PdkSlot.A => "a",
        PdkSlot.Af => "af",
        PdkSlot.Memory => "m",
        PdkSlot.Io => "io",
        PdkSlot.Constant => "#k",
        PdkSlot.Bit => "#n",
        _ => "label",
    }));
}

/// <summary>
/// The instructions as SDCC's assemblers sdaspdk13, sdaspdk14 and sdaspdk15 spell them: free-pdk's mnemonics
/// (https://free-pdk.github.io/instruction-sets), the I/O forms with <c>.io</c> (<c>mov.io a, io</c>,
/// <c>t0sn.io io, #n</c>), a bit as <c>m, #n</c> or <c>io, #n</c>, a constant after <c>#</c>. Every form here is one
/// sdaspdk14 assembles to the word <see cref="PdkCore"/> encodes (each was run through it); a form sdaspdk takes with a
/// warning (<c>mov a, sp</c>, read as mov.io) is not here. Which core has which operation is
/// <see cref="PdkCore.Has"/>'s.
/// </summary>
internal static class PdkSyntax
{
    private static readonly PdkSlot[] None = [];
    private static readonly PdkSlot[] OnA = [PdkSlot.A];
    private static readonly PdkSlot[] OnM = [PdkSlot.Memory];
    private static readonly PdkSlot[] AM = [PdkSlot.A, PdkSlot.Memory];
    private static readonly PdkSlot[] MA = [PdkSlot.Memory, PdkSlot.A];
    private static readonly PdkSlot[] AK = [PdkSlot.A, PdkSlot.Constant];

    /// <summary>Each mnemonic (lower case) and its forms.</summary>
    public static IReadOnlyDictionary<string, PdkForm[]> Forms { get; } = MakeForms();

    private static Dictionary<string, PdkForm[]> MakeForms()
    {
        var forms = new Dictionary<string, PdkForm[]>(StringComparer.Ordinal);
        void Add(string mnemonic, params (PdkSlot[] Slots, PdkOp Op)[] list) =>
            forms[mnemonic] = [.. list.Select(form => new PdkForm(form.Slots, form.Op))];

        Add("nop", (None, PdkOp.Nop));
        Add("ldsptl", (None, PdkOp.Ldsptl));
        Add("ldspth", (None, PdkOp.Ldspth));
        Add("wdreset", (None, PdkOp.Wdreset));
        Add("pushaf", (None, PdkOp.Pushaf));
        Add("popaf", (None, PdkOp.Popaf));
        Add("push", ([PdkSlot.Af], PdkOp.Pushaf));
        Add("pop", ([PdkSlot.Af], PdkOp.Popaf));
        Add("reset", (None, PdkOp.Reset));
        Add("stopsys", (None, PdkOp.Stopsys));
        Add("stopexe", (None, PdkOp.Stopexe));
        Add("engint", (None, PdkOp.Engint));
        Add("disgint", (None, PdkOp.Disgint));
        Add("reti", (None, PdkOp.Reti));
        Add("ret", (None, PdkOp.Ret), ([PdkSlot.Constant], PdkOp.RetK));
        Add("goto", ([PdkSlot.Code], PdkOp.Goto));
        Add("call", ([PdkSlot.Code], PdkOp.Call));

        // on A and on RAM: addc and subc add the carry, alone or with the other operand
        Add("addc", (OnA, PdkOp.AddcA), (OnM, PdkOp.AddcM), (AM, PdkOp.AddcAM), (MA, PdkOp.AddcMA));
        Add("subc", (OnA, PdkOp.SubcA), (OnM, PdkOp.SubcM), (AM, PdkOp.SubcAM), (MA, PdkOp.SubcMA));
        Add("izsn", (OnA, PdkOp.IzsnA), (OnM, PdkOp.IzsnM));
        Add("dzsn", (OnA, PdkOp.DzsnA), (OnM, PdkOp.DzsnM));
        Add("pcadd", (OnA, PdkOp.PcaddA));
        Add("not", (OnA, PdkOp.NotA), (OnM, PdkOp.NotM));
        Add("neg", (OnA, PdkOp.NegA), (OnM, PdkOp.NegM));
        Add("sr", (OnA, PdkOp.SrA), (OnM, PdkOp.SrM));
        Add("sl", (OnA, PdkOp.SlA), (OnM, PdkOp.SlM));
        Add("src", (OnA, PdkOp.SrcA), (OnM, PdkOp.SrcM));
        Add("slc", (OnA, PdkOp.SlcA), (OnM, PdkOp.SlcM));
        Add("swap", (OnA, PdkOp.SwapA), (OnM, PdkOp.SwapM));
        Add("inc", (OnM, PdkOp.IncM));
        Add("dec", (OnM, PdkOp.DecM));
        Add("clear", (OnM, PdkOp.ClearM));
        // sdaspdk14 takes both "xch m" and "xch a, m" for the one exchange
        Add("xch", (OnM, PdkOp.XchM), (AM, PdkOp.XchM));

        // A with RAM either way, and A with a constant (addc and subc have no constant form)
        Add("add", (AM, PdkOp.AddAM), (MA, PdkOp.AddMA), (AK, PdkOp.AddAK));
        Add("sub", (AM, PdkOp.SubAM), (MA, PdkOp.SubMA), (AK, PdkOp.SubAK));
        Add("and", (AM, PdkOp.AndAM), (MA, PdkOp.AndMA), (AK, PdkOp.AndAK));
        Add("or", (AM, PdkOp.OrAM), (MA, PdkOp.OrMA), (AK, PdkOp.OrAK));
        Add("xor", (AM, PdkOp.XorAM), (MA, PdkOp.XorMA), (AK, PdkOp.XorAK));
        Add("mov", (AM, PdkOp.MovAM), (MA, PdkOp.MovMA), (AK, PdkOp.MovAK));
        Add("ceqsn", (AM, PdkOp.CeqsnAM), (AK, PdkOp.CeqsnAK));
        Add("cneqsn", (AM, PdkOp.CneqsnAM), (AK, PdkOp.CneqsnAK));
        Add("comp", (AM, PdkOp.CompAM), (MA, PdkOp.CompMA));
        Add("nadd", (AM, PdkOp.NaddAM), (MA, PdkOp.NaddMA));
        Add("nmov", (AM, PdkOp.NmovAM), (MA, PdkOp.NmovMA));
        Add("idxm", (AM, PdkOp.IdxmAM), (MA, PdkOp.IdxmMA));
        Add("ldt16", (OnM, PdkOp.Ldt16));
        Add("stt16", (OnM, PdkOp.Stt16));
        Add("ldtabl", (OnM, PdkOp.Ldtabl));
        Add("ldtabh", (OnM, PdkOp.Ldtabh));

        // the bit instructions, on RAM and on the I/O space
        Add("t0sn", ([PdkSlot.Memory, PdkSlot.Bit], PdkOp.T0snM));
        Add("t1sn", ([PdkSlot.Memory, PdkSlot.Bit], PdkOp.T1snM));
        Add("set0", ([PdkSlot.Memory, PdkSlot.Bit], PdkOp.Set0M));
        Add("set1", ([PdkSlot.Memory, PdkSlot.Bit], PdkOp.Set1M));
        Add("t0sn.io", ([PdkSlot.Io, PdkSlot.Bit], PdkOp.T0snIo));
        Add("t1sn.io", ([PdkSlot.Io, PdkSlot.Bit], PdkOp.T1snIo));
        Add("set0.io", ([PdkSlot.Io, PdkSlot.Bit], PdkOp.Set0Io));
        Add("set1.io", ([PdkSlot.Io, PdkSlot.Bit], PdkOp.Set1Io));
        Add("swapc.io", ([PdkSlot.Io, PdkSlot.Bit], PdkOp.SwapcIo));

        // the I/O space with A
        Add("mov.io", ([PdkSlot.A, PdkSlot.Io], PdkOp.MovAIo), ([PdkSlot.Io, PdkSlot.A], PdkOp.MovIoA));
        Add("xor.io", ([PdkSlot.Io, PdkSlot.A], PdkOp.XorIoA));
        return forms;
    }
}
