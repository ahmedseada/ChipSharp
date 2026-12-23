using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// The "padauk" code generator: a TIR module as one assembly file, "&lt;module name&gt;.s", for the Padauk PDK13, PDK14
/// and PDK15 cores (the target's <c>"pdk.core"</c>), in the dialect the runtime's own .s files are written in
/// (docs/contributing/padauk-backend.md, "The assembly language"). Its assembler and linker are the toolchain "padauk";
/// SDCC's sdaspdk and sdldpdk read the same file.
/// <list type="bullet">
/// <item>The program (<see cref="PadaukProgram"/>): what Main and the interrupt handlers reach, each function a unit per
/// context it runs in; parameters and results as narrow as TIR's ranges say; recursion, a function's address, float,
/// objects and a catch refused with a message that names <c>--backend sdcc</c>.</item>
/// <item>Each unit's code and frame (<see cref="PadaukFunctionWriter"/>), the frames overlaid
/// (<see cref="PadaukFrames"/>), then the peephole pass (<see cref="PadaukPeephole"/>).</item>
/// <item>The runtime is called as SDCC calls it, so the runtime's files serve both back ends unchanged.</item>
/// <item><c>_chipsharp_entry</c>, which the startup calls, is Main's code; an interrupt handler's code is under its
/// exported name with SDCC's underscore (<c>_chipsharp_isr_irq6</c>), which the runtime's interrupt entry calls with A,
/// FLAG and p saved (pdk14_interrupt.s). When both the handlers' code and Main's use the arithmetic helpers, each
/// handler saves and restores their cells (<c>__cs_x</c>, <c>__cs_y</c>, <c>__cs_t</c>) around its body.</item>
/// </list>
/// </summary>
public sealed class PadaukCodeGenerator : ICodeGenerator
{
    /// <summary>The program's entry, which the runtime's startup calls (without the underscore SDCC's names get).</summary>
    public const string EntrySymbol = "chipsharp_entry";

    /// <summary>
    /// The arithmetic helpers' cells (the helpers' ABI, docs/contributing/padauk-backend.md): the program's file defines
    /// them as wide as its widest helper, and a handler saves them when Main's code uses them too.
    /// </summary>
    internal static readonly string[] HelperCells = ["__cs_x", "__cs_y", "__cs_t"];

    public string Name => "padauk";

    public GeneratedCode Generate(TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(target);
        TirVerifier.Verify(module);
        if (target.PointerSize != 2)
        {
            throw new ChipSharpException($"Target '{target.Name}': the padauk code generator builds for 2-byte addresses " +
                $"(SDCC's generic pointer), not {target.PointerSize.ToString(CultureInfo.InvariantCulture)}-byte ones.");
        }

        var core = Core(target);
        var program = new PadaukProgram(module, new TirLayout(2, 1), core);
        var needs = new PadaukNeeds();
        var candidates = new Dictionary<PadaukUnit, HashSet<Cell>>();
        foreach (var unit in program.Units)
        {
            var writer = new PadaukFunctionWriter(program, unit, needs);
            writer.Write();
            candidates[unit] = writer.DeadStoreCandidates;
        }

        SaveHelperCells(program, needs);
        foreach (var unit in program.Units)
        {
            PadaukPeephole.Run(unit, core, candidates[unit]);
        }

        var frames = PadaukFrames.Place(program);
        return new GeneratedCode([new GeneratedFile(FileName(module.Name), Text(module, target, program, needs, frames))]);
    }

    /// <summary>The core of <paramref name="target"/>: its architecture's <c>"pdk.core"</c>, 13, 14 or 15.</summary>
    public static int Core(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return int.TryParse(target.Setting("pdk.core"), NumberStyles.None, CultureInfo.InvariantCulture, out var core)
            && core is >= 13 and <= 15
            ? core
            : throw new ChipSharpException($"Target '{target.Name}': the padauk code generator needs the Padauk core, " +
                "\"pdk\": { \"core\": 13, 14 or 15 }, which targets/arch/pdk13.json, pdk14.json and pdk15.json give.");
    }

    /// <summary>
    /// When the interrupt handlers' code and Main's both call the arithmetic helpers, each handler whose code does saves
    /// the helpers' cells into its frame first and puts them back before it returns: the interrupt may come in the middle
    /// of one of Main's helpers. (A, FLAG and p the runtime's interrupt entry saves already.)
    /// </summary>
    private static void SaveHelperCells(PadaukProgram program, PadaukNeeds needs)
    {
        if (!program.Units.Any(unit => unit.Context == PadaukContext.Main && unit.UsesHelpers))
        {
            return;
        }

        foreach (var handler in program.Units.Where(unit => unit is { Context: PadaukContext.Interrupt, Export: not null }))
        {
            var reached = new HashSet<PadaukUnit>();
            var work = new Stack<PadaukUnit>([handler]);
            while (work.TryPop(out var unit))
            {
                if (reached.Add(unit))
                {
                    foreach (var callee in unit.Callees)
                    {
                        work.Push(callee);
                    }
                }
            }

            // a helper of W bits touches only the low W / 8 bytes of each cell
            var bytes = reached.Max(unit => unit.HelperBytes);
            if (bytes == 0)
            {
                continue;
            }

            var save = handler.FrameSize;
            handler.FrameSize += bytes * HelperCells.Length;
            var prologue = new List<Ins> { new(K.Comment) { Text = "the helpers' cells, which Main may be using" } };
            var epilogue = new List<Ins> { new(K.Label) { Target = handler.Symbol + "_restore" } };
            for (var c = 0; c < HelperCells.Length; c++)
            {
                for (var i = 0; i < bytes; i++)
                {
                    var helper = new Cell(new SymbolBase(HelperCells[c], true), i);
                    var cell = new Cell(handler.Frame, save + bytes * c + i);
                    prologue.Add(new Ins(K.MovAM) { M = helper });
                    prologue.Add(new Ins(K.MovMA) { M = cell });
                    epilogue.Add(new Ins(K.MovAM) { M = cell });
                    epilogue.Add(new Ins(K.MovMA) { M = helper });
                }
            }

            epilogue.Add(new Ins(K.Ret));
            var code = handler.Code;
            for (var i = 0; i < code.Count; i++)
            {
                if (code[i].Kind == K.Ret)
                {
                    code[i] = new Ins(K.Goto) { Target = handler.Symbol + "_restore" };
                }
            }

            var start = code.FindIndex(ins => ins.Kind == K.Label && ins.Target == handler.Symbol) + 1;
            code.InsertRange(start, prologue);
            code.AddRange(epilogue);
        }
    }

    private static string Text(TirModule module, TargetDescription target, PadaukProgram program, PadaukNeeds needs,
        int frames)
    {
        var text = new StringBuilder();
        text.Append("; ").Append(module.Name).Append(": written by ChipSharp's padauk code generator for target '")
            .Append(target.Name).Append("', the PDK").Append(program.Core.ToString(CultureInfo.InvariantCulture))
            .Append(" core.\n")
            .Append("; Each function's parameters, locals and temporaries are in its frame (cs_frames), overlaid with the\n")
            .Append("; frames of the functions it never runs at the same time as; the runtime is called as SDCC calls it.\n\n")
            .Append("    .module ").Append(PadaukProgram.Symbol(module.Name)).Append('\n');
        foreach (var unit in program.Units.Where(unit => unit.Export is not null))
        {
            text.Append("    .globl ").Append(unit.Export).Append('\n');
        }

        foreach (var global in program.Module.Globals.Where(g => program.Globals.Contains(g) && !g.IsConstant))
        {
            text.Append("    .globl ").Append(program.GlobalSymbols[global]).Append('\n');
        }

        if (needs.HelperBytes > 0)
        {
            foreach (var cell in HelperCells)
            {
                text.Append("    .globl ").Append(cell).Append('\n');
            }
        }

        foreach (var external in needs.Externals)
        {
            text.Append("    .globl ").Append(external).Append('\n');
        }

        PadaukData.WriteRam(text, program, frames, needs.HelperBytes);
        PadaukData.WriteStart(text, program);
        text.Append("\n    .area CODE\n");
        foreach (var unit in program.Units)
        {
            text.Append('\n');
            if (unit.FrameSize > 0)
            {
                text.Append("; frame: ").Append(unit.FrameSize.ToString(CultureInfo.InvariantCulture)).Append(" bytes at ")
                    .Append(PadaukFrames.Symbol).Append('+').Append(unit.FrameOffset.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            Emitter.Write(text, unit.Code, PadaukFrames.Place);
        }

        if (program.Units.FirstOrDefault(unit => unit.Function == module.EntryPoint && unit.Export is null
            && unit.Context == PadaukContext.Main) is { Result.Kind: ResultKind.Cells } entry)
        {
            // Main returns a number: the startup pushed where to put it (a C# int, 4 bytes, through a RAM address below
            // the return address, as SDCC returns more than 2 bytes)
            text.Append("\n; the program's entry: Main, its result through the address the startup pushed\n")
                .Append("_").Append(EntrySymbol).Append("::\n    call ").Append(entry.Symbol).Append('\n')
                .Append("    mov.io a, sp\n    add a, #0xfc\n    mov p, a\n    idxm a, p\n    mov p, a\n");
            for (var i = 0; i < entry.Result.Stored; i++)
            {
                text.Append(i > 0 ? "    inc p\n" : "").Append("    mov a, ")
                    .Append(PadaukFrames.Place(new Cell(entry.Frame, entry.Result.Offset + i))).Append("\n    idxm p, a\n");
            }

            text.Append("    ret\n");
        }

        if (needs.UsesGenericRead)
        {
            text.Append(program.Core == 15 ? GenericReadPdk15 : GenericRead);
        }

        text.Append('\n');
        PadaukData.WriteRom(text, program, needs);
        return text.ToString();
    }

    /// <summary>
    /// The byte at a generic pointer, p its low byte and A its high one (SDCC's generic pointer: bit 15 set for program
    /// memory): RAM through idxm; program memory by returning into the word, whose ret k comes back to the caller with the
    /// byte (the address pushed as a return address: its low byte with push af, its high byte written over FLAG's).
    /// </summary>
    private const string GenericRead = """

        ; A: the byte at the generic pointer p (low byte), A (high byte)
        cs_gread:
            sl a
            t1sn.io 0x00, #1
            goto cs_gread_ram
            sr a
            xch a, p
            push af
            mov.io a, sp
            add a, #0xff
            xch a, p
            idxm p, a
            ret
        cs_gread_ram:
            idxm a, p
            ret

        """;

    /// <summary>
    /// <see cref="GenericRead"/> on the PDK15, which reads a program word itself: ldtabl gives the low byte of the word whose
    /// address the RAM word p holds, and a <c>ret k</c> word's low byte is k (free-pdk's PDK15 instruction set: ret k is
    /// 0x0200 | k). p's high byte goes back to 0 after it: idxm takes the RAM word p as its address, the high byte with it
    /// (the start-up clears it for that), and every idxm after this read writes p's low byte alone.
    /// </summary>
    private const string GenericReadPdk15 = """

        ; A: the byte at the generic pointer p (low byte), A (high byte)
        cs_gread:
            sl a
            t1sn.io 0x00, #1
            goto cs_gread_ram
            sr a
            mov p+1, a
            ldtabl p
            clear p+1
            ret
        cs_gread_ram:
            idxm a, p
            ret

        """;

    /// <summary>The module name plus ".s", with characters that cannot be in a file name replaced by '_'.</summary>
    private static string FileName(string moduleName) =>
        new string([.. moduleName.Select(c => char.IsControl(c) || "<>:\"/\\|?* ".Contains(c) ? '_' : c)]) + ".s";
}
