using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Bytecode;
using ChipSharp.Ir;
using ChipSharp.Targets;

namespace ChipSharp.Backend.Vm;

/// <summary>
/// The C that joins a program's bytecode to the VM and the chip's runtime (<see cref="GlueFileName"/>): the image as a
/// constant array in flash, a thunk for each runtime function the image calls (it takes the arguments from the operand
/// stack's cells, calls the function with its C signature and puts its result back in cells), the addresses of the
/// runtime's data the image names, the program's entry (<c>chipsharp_entry</c>, which the runtime's start-up calls) and
/// an entry for each interrupt handler (<c>chipsharp_isr_irq&lt;n&gt;</c>); and the VM's settings for the program
/// (<see cref="ConfigFileName"/>): its stacks, the RAM its statics and constants take, whether it has a heap, and the
/// opcodes its code uses, so that the VM has the handlers of those only.
/// </summary>
public static class VmGlue
{
    /// <summary>The glue's C file: the thunks, the tables, the entry points (the VM's, as its name says).</summary>
    public const string GlueFileName = "chipsharp_vm_glue.c";

    /// <summary>The image's C file: the program's bytecode, chipsharp_bytecode_image (the program's, not the VM's).</summary>
    public const string ImageFileName = "chipsharp_bytecode_image.c";

    /// <summary>The VM's settings for the program (included by chipsharp_vm.c).</summary>
    public const string ConfigFileName = "chipsharp_vm_config.h";

    /// <summary>The VM's stack when the target's "vm.stack" does not say: 4 MB on a PC, 2 KB on a chip.</summary>
    public static ulong DefaultStack(TargetDescription target) => target.PointerSize == 8 ? 4UL << 20 : 2048;

    /// <summary>The interrupts' stack when the target's "vm.interruptStack" does not say, for a program with handlers.</summary>
    public const ulong DefaultInterruptStack = 512;

    /// <summary>The glue and the settings for <paramref name="program"/> on <paramref name="target"/>.</summary>
    public static IReadOnlyList<GeneratedFile> Write(VmProgram program, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(target);
        var image = VmImage.Read(program.Image);
        if (program.Externals.Count != image.ExternalCount || program.DataSymbols.Count != image.DataSymbolCount)
        {
            throw new ChipSharpException($"The bytecode of {program.Name} lists {image.ExternalCount} externals and " +
                $"{image.DataSymbolCount} data symbols, its description {program.Externals.Count} and " +
                $"{program.DataSymbols.Count}: a bug in ChipSharp (please report it).");
        }

        var used = image.UsedOpcodes();
        CheckDouble(program, target, used);
        var interrupts = image.Interrupts();
        return
        [
            new GeneratedFile(ConfigFileName, Config(program, image, target, used, interrupts.Count > 0)),
            new GeneratedFile(ImageFileName, Image(program, image)),
            new GeneratedFile(GlueFileName, Glue(program, image, target, interrupts)),
            .. StandIns(program, target),
        ];
    }

    /// <summary>The C library's functions, which every toolchain has: no stand-in for them.</summary>
    private static readonly HashSet<string> LibrarySymbols = new(StringComparer.Ordinal) { "memcpy", "memmove", "memset" };

    /// <summary>
    /// A stand-in for each runtime function the image calls, which the chip's runtime's own definition takes the place of
    /// (a weak definition; none with SDCC). Native code calls a runtime function only where the
    /// optimizer left the call, but a thunk is in the table whether the call ever runs or not, so a program may name a
    /// function its chip's runtime does not have (a failure's text that needs the heap, on a chip without one) where it can
    /// never call it; should it, the stand-in stops the program saying so.
    /// </summary>
    private static IEnumerable<GeneratedFile> StandIns(VmProgram program, TargetDescription target)
    {
        // SDCC's linker takes a symbol from the first library that has it, and the runtime's are libraries too: a
        // stand-in there would take the runtime's place, so with SDCC there are none (and a program that names a
        // function its chip's runtime has not fails to link, saying which)
        if (string.Equals(target.Toolchain, "sdcc", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var sdcc = false;
        var text = new StringBuilder();
        text.Append("/* Stand-ins for the runtime's functions the program names, which the runtime's own take the place of: one\n" +
            "   the program reaches though the runtime has none stops it, saying so. Written by ChipSharp's \"vm\" code generator. */\n\n" +
            "#include \"chipsharp_vm.h\"\n");
        var files = new List<GeneratedFile>();
        foreach (var external in program.Externals.DistinctBy(e => e.Symbol).Where(e => !LibrarySymbols.Contains(e.Symbol)
            && e.Symbol != "chipsharp_fail"))
        {
            var standIn = $"{(sdcc ? "" : "__attribute__((weak)) ")}{Declaration(external, target)}\n{{\n" +
                string.Concat(external.Parameters.Select((_, i) => $"    (void)p{i.ToString(CultureInfo.InvariantCulture)};\n")) +
                $"    VM_FAIL(\"System.InvalidProgramException: The program calls {external.Symbol}, which this " +
                "chip's runtime does not have.\");\n}\n";
            if (sdcc)
            {
                files.Add(new GeneratedFile($"chipsharp_vm_stand_in_{files.Count.ToString(CultureInfo.InvariantCulture)}.c",
                    text + "\n" + standIn) { Library = true });
            }
            else
            {
                text.Append('\n').Append(standIn);
            }
        }

        return sdcc ? files : [new GeneratedFile("chipsharp_vm_stand_ins.c", text.ToString())];
    }

    /// <summary>A program that computes with doubles on a target whose C has no 64-bit double (SDCC's) is refused.</summary>
    private static void CheckDouble(VmProgram program, TargetDescription target, IReadOnlySet<Opcode> used)
    {
        if (target.Setting("capabilities.double64") is not { } double64
            || !string.Equals(double64, "false", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var doubles = used.Where(op => OpcodeTable.Of(op).Name.Contains("F64", StringComparison.Ordinal)
            || OpcodeTable.Of(op).Name is "I2D" or "U2D" or "L2D" or "UL2D" or "D2I" or "D2U" or "D2L" or "D2UL" or "F2D" or "D2F")
            .Select(op => OpcodeTable.Of(op).Name).Order(StringComparer.Ordinal).ToList();
        if (doubles.Count > 0)
        {
            throw new ChipSharpException($"{program.Name} computes with doubles ({string.Join(", ", doubles)}), and the " +
                $"target '{target.Name}' has no 64-bit double (\"double64\": false): use float.");
        }
    }

    private static string Config(VmProgram program, VmImage image, TargetDescription target, IReadOnlySet<Opcode> used,
        bool hasInterrupts)
    {
        var stack = Size(target, "vm.stack") ?? DefaultStack(target);
        var interruptStack = hasInterrupts ? Size(target, "vm.interruptStack") ?? DefaultInterruptStack : 0;
        var text = new StringBuilder();
        text.Append($"/* The VM's settings for {program.Name} on the target '{target.Name}', written by ChipSharp's \"vm\" code generator. */\n");
        text.Append("#ifndef CHIPSHARP_VM_CONFIG_H\n#define CHIPSHARP_VM_CONFIG_H\n\n");
        text.Append("/* the stacks, in cells of 4 bytes: Main's (the target's \"vm.stack\") and the interrupts' */\n");
        Define(text, "CHIPSHARP_VM_STACK_CELLS", stack / 4);
        Define(text, "CHIPSHARP_VM_IRQ_STACK_CELLS", interruptStack / 4);
        text.Append("/* the RAM the image needs: its statics, its constant data with addresses, the runs of references in its statics */\n");
        Define(text, "CHIPSHARP_VM_STATICS_BYTES", (ulong)image.StaticsSize);
        Define(text, "CHIPSHARP_VM_CONST_RAM_BYTES", (ulong)image.RelocatedConstSize);
        Define(text, "CHIPSHARP_VM_ROOTS", (ulong)image.RootCount);
        text.Append($"#define CHIPSHARP_VM_HEAP {(image.UsesHeap && target.HasHeap ? 1 : 0)}\n");
        text.Append("/* the image's tables are the small ones (CHIPSHARP_BC_FLAG_SMALL), or not: the VM reads only those */\n");
        text.Append($"#define CHIPSHARP_VM_IMAGE_SMALL {(image.Small ? 1 : 0)}\n");
        if (string.Equals(target.Setting("vm.dispatch"), "switch", StringComparison.OrdinalIgnoreCase))
        {
            text.Append("/* the target's \"vm.dispatch\": a switch, not a table of labels */\n#define CHIPSHARP_VM_SWITCH 1\n");
        }

        text.Append("\n/* the opcodes the program's code uses: the VM has the handlers of these only */\n");
        var names = used.Select(op => OpcodeTable.Of(op).Name).Order(StringComparer.Ordinal).ToList();
        foreach (var name in names)
        {
            text.Append($"#define CHIPSHARP_VM_USES_{name} 1\n");
        }

        text.Append("#define CHIPSHARP_VM_LABELS");
        foreach (var name in names)
        {
            text.Append($" VM_LABEL({name})");
        }

        text.Append("\n\n#endif\n");
        return text.ToString();
    }

    private static string Glue(VmProgram program, VmImage image, TargetDescription target, IReadOnlyList<VmInterrupt> interrupts)
    {
        var text = new StringBuilder();
        text.Append($"/* {program.Name}, as ChipSharp's VM runs it: its bytecode, the thunks of the runtime's functions it calls,\n" +
            "   the addresses of the runtime's data it names, and its entry points. Written by ChipSharp's \"vm\" code generator. */\n\n");
        text.Append("#include \"chipsharp_vm.h\"\n\n");
        WriteTables(text, program, target);
        WriteEntries(text, interrupts);
        return text.ToString();
    }

    /// <summary>The image as a constant array, 8-byte aligned: the VM reads its constant data and pool in place.</summary>
    private static string Image(VmProgram program, VmImage image)
    {
        var text = new StringBuilder();
        text.Append($"/* {program.Name}'s bytecode, which ChipSharp's VM runs. Written by ChipSharp's \"vm\" code generator. */\n\n");
        text.Append("#include \"chipsharp_vm.h\"\n\n");

        text.Append($"/* the bytecode: {image.Bytes.Length.ToString(CultureInfo.InvariantCulture)} bytes */\n");
        text.Append("#if defined(__SDCC)\nVM_IMAGE vm_u8 chipsharp_bytecode_image[] =\n#else\n" +
            "VM_IMAGE vm_u8 chipsharp_bytecode_image[] __attribute__((aligned(8))) =\n#endif\n{\n");
        var bytes = image.Bytes;
        for (var i = 0; i < bytes.Length; i += 16)
        {
            text.Append("   ");
            for (var j = i; j < Math.Min(i + 16, bytes.Length); j++)
            {
                text.Append(" 0x").Append(bytes[j].ToString("X2", CultureInfo.InvariantCulture)).Append(',');
            }

            text.Append('\n');
        }

        text.Append("};\n");
        text.Append($"const vm_u32 chipsharp_bytecode_image_length = {bytes.Length.ToString(CultureInfo.InvariantCulture)}ul;\n");
        return text.ToString();
    }

    /// <summary>The thunks of the runtime's functions and their table, and the table of the runtime's data.</summary>
    private static void WriteTables(StringBuilder text, VmProgram program, TargetDescription target)
    {
        // the runtime's functions, each with its thunk
        var layout = new TirLayout(target.PointerSize);
        if (program.Externals.Count > 0)
        {
            text.Append("/* the runtime's functions the program calls, and their thunks: the arguments from the operand stack's\n" +
                "   cells (the first deepest), the result back in them */\n");
        }

        var declared = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < program.Externals.Count; i++)
        {
            var external = program.Externals[i];
            if (declared.Add(external.Symbol))
            {
                text.Append(Declaration(external, target)).Append(";\n");
            }
        }

        for (var i = 0; i < program.Externals.Count; i++)
        {
            text.Append(Thunk(program.Externals[i], i, target, layout));
        }

        text.Append("\nVM_IMAGE vm_native chipsharp_vm_natives[] =\n{\n");
        text.Append(program.Externals.Count == 0
            ? "    0,\n"
            : string.Concat(Enumerable.Range(0, program.Externals.Count).Select(i =>
                $"    chipsharp_vm_native_{i.ToString(CultureInfo.InvariantCulture)},\n")));
        text.Append("};\n\n");

        // the runtime's data
        text.Append("/* the runtime's data the program names (its descriptors of strings) */\n");
        foreach (var symbol in program.DataSymbols.Distinct(StringComparer.Ordinal))
        {
            text.Append($"extern const struct chipsharp_vm_data {symbol};\n");
        }

        text.Append("VM_IMAGE vm_address chipsharp_vm_symbols[] =\n{\n");
        text.Append(program.DataSymbols.Count == 0
            ? "    0,\n"
            : string.Concat(program.DataSymbols.Select(symbol => $"    &{symbol},\n")));
        text.Append("};\n\n");
    }

    /// <summary>chipsharp_entry and the interrupt handlers' entries.</summary>
    private static void WriteEntries(StringBuilder text, IReadOnlyList<VmInterrupt> interrupts)
    {
        // the entry points
        text.Append("/* the program's entry, which the runtime's start-up calls: Main's result */\n" +
            "vm_i32 chipsharp_entry(void)\n{\n    return chipsharp_vm_main();\n}\n");
        foreach (var interrupt in interrupts)
        {
            text.Append($"\n/* the [Interrupt] handler the runtime calls as {interrupt.Symbol}: method {interrupt.Method.ToString(CultureInfo.InvariantCulture)} */\n" +
                $"void {interrupt.Symbol}(void)\n{{\n    chipsharp_vm_interrupt({interrupt.Method.ToString(CultureInfo.InvariantCulture)}u);\n}}\n");
        }

    }

    /// <summary>The C type an external takes or gives a TIR value as, the same as the c code generator declares it with.</summary>
    private static string CType(TirType type, TargetDescription target, string symbol) => type.Kind switch
    {
        TirTypeKind.Void => "void",
        TirTypeKind.Bool or TirTypeKind.I8 => "vm_u8",
        TirTypeKind.I16 => "vm_u16",
        TirTypeKind.I32 => "vm_u32",
        TirTypeKind.I64 => "vm_u64",
        TirTypeKind.F32 => "float",
        TirTypeKind.F64 => "double",
        TirTypeKind.NativeInt => target.PointerSize switch { 2 => "vm_u16", 4 => "vm_u32", _ => "vm_u64" },
        TirTypeKind.Ptr or TirTypeKind.Ref => "void *",
        _ => throw new ChipSharpException($"The runtime function {symbol} takes or gives a {type}, which the VM's thunks " +
            "do not pass yet (a struct or an array by value)."),
    };

    private static string Declaration(VmExternal external, TargetDescription target)
    {
        // the C library's, as C declares them (a compiler knows them, and refuses another signature)
        switch (external.Symbol)
        {
            case "memcpy" or "memmove":
                return $"void *{external.Symbol}(void *p0, const void *p1, vm_size p2)";
            case "memset":
                return "void *memset(void *p0, int p1, vm_size p2)";
        }

        var parameters = external.Parameters.Count == 0
            ? "void"
            : string.Join(", ", external.Parameters.Select((p, i) =>
                $"{CType(p, target, external.Symbol)}{(CType(p, target, external.Symbol).EndsWith('*') ? "" : " ")}p{i.ToString(CultureInfo.InvariantCulture)}"));
        var result = CType(external.Result, target, external.Symbol);
        return $"{result}{(result.EndsWith('*') ? "" : " ")}{external.Symbol}({parameters})";
    }

    /// <summary>The cells a value of <paramref name="type"/> takes on the operand stack (ChipSharp.Bytecode's Opcode).</summary>
    public static int Cells(TirType type, TargetDescription target, TirLayout layout)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(layout);
        return type.Kind switch
        {
            TirTypeKind.Void => 0,
            TirTypeKind.I64 or TirTypeKind.F64 => 2,
            TirTypeKind.NativeInt or TirTypeKind.Ptr or TirTypeKind.Ref => target.PointerSize == 8 ? 2 : 1,
            TirTypeKind.Struct or TirTypeKind.Array => (int)((layout.SizeOf(type) + 3) / 4),
            _ => 1,
        };
    }

    private static string Thunk(VmExternal external, int index, TargetDescription target, TirLayout layout)
    {
        var arguments = new List<string>();
        var cell = 0;
        foreach (var parameter in external.Parameters)
        {
            var at = cell.ToString(CultureInfo.InvariantCulture);
            arguments.Add(parameter.Kind switch
            {
                TirTypeKind.Bool or TirTypeKind.I8 => $"(vm_u8)a[{at}]",
                TirTypeKind.I16 => $"(vm_u16)a[{at}]",
                TirTypeKind.I32 => $"a[{at}]",
                TirTypeKind.I64 => $"vm_get64(a + {at})",
                TirTypeKind.F32 => $"vm_f32(a[{at}])",
                TirTypeKind.F64 => $"vm_f64(a + {at})",
                TirTypeKind.NativeInt => target.PointerSize switch
                {
                    2 => $"(vm_u16)a[{at}]",
                    4 => $"a[{at}]",
                    _ => $"vm_get64(a + {at})",
                },
                TirTypeKind.Ptr or TirTypeKind.Ref => $"vm_pointer(a + {at})",
                _ => throw new ChipSharpException($"The runtime function {external.Symbol} takes a {parameter}, which the " +
                    "VM's thunks do not pass yet (a struct or an array by value)."),
            });
            cell += Cells(parameter, target, layout);
        }

        var call = $"{external.Symbol}({string.Join(", ", arguments)})";
        var body = external.Result.Kind switch
        {
            TirTypeKind.Void => $"    {call};\n    (void)r;\n",
            TirTypeKind.Bool => $"    a[0] = (vm_u32){call};\n",
            TirTypeKind.I8 => $"    a[0] = (vm_u32)(vm_i32)(vm_i8){call};\n",
            TirTypeKind.I16 => $"    a[0] = (vm_u32)(vm_i32)(vm_i16){call};\n",
            TirTypeKind.I32 => $"    a[0] = {call};\n",
            TirTypeKind.I64 => $"    vm_set64(a, {call});\n",
            TirTypeKind.F32 => $"    a[0] = vm_f32_cell({call});\n",
            TirTypeKind.F64 => $"    vm_set_f64(a, {call});\n",
            TirTypeKind.NativeInt => target.PointerSize switch
            {
                2 => $"    a[0] = (vm_u32)(vm_i32)(vm_i16){call};\n",
                4 => $"    a[0] = {call};\n",
                _ => $"    vm_set64(a, {call});\n",
            },
            TirTypeKind.Ptr or TirTypeKind.Ref => $"    vm_set_pointer(a, {call});\n",
            _ => throw new ChipSharpException($"The runtime function {external.Symbol} gives a {external.Result}, which the " +
                "VM's thunks do not pass yet (a struct or an array by value)."),
        };
        // the arguments are the cells under the top; the result goes where they were, and the top is after it
        var cells = cell.ToString(CultureInfo.InvariantCulture);
        var results = Cells(external.Result, target, layout).ToString(CultureInfo.InvariantCulture);
        return $"static vm_cell *chipsharp_vm_native_{index.ToString(CultureInfo.InvariantCulture)}(vm_cell *a)\n{{\n" +
            $"    a -= {cells};\n{body.Replace("    (void)r;\n", "", StringComparison.Ordinal)}    return a + {results};\n}}\n";
    }

    private static void Define(StringBuilder text, string name, ulong value) =>
        text.Append($"#define {name} {value.ToString(CultureInfo.InvariantCulture)}ul\n");

    /// <summary>A size the target's settings give (e.g. "vm.stack": "16K"), or null.</summary>
    private static ulong? Size(TargetDescription target, string setting)
    {
        var text = target.Setting(setting);
        try
        {
            return text is null ? null : SizeParser.Parse(text);
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            throw new ChipSharpException($"Target '{target.Name}': '{setting}' is \"{text}\"; write it like 16K or 2048.", e);
        }
    }
}
