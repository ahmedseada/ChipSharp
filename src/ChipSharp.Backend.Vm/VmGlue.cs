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
        if (IsLive(target))
        {
            var externals = LiveExternals(program, target);
            return
            [
                new GeneratedFile(ConfigFileName, LiveConfig(target)),
                new GeneratedFile(GlueFileName, LiveGlue(program, target, externals)),
                new GeneratedFile(ImageFileName, Image(program, image)),
                .. StandIns(program with { Externals = [.. externals.Select(e => e.External)] }, target),
            ];
        }

        return
        [
            new GeneratedFile(ConfigFileName, Config(program, image, target, used, interrupts.Count > 0)),
            new GeneratedFile(ImageFileName, Image(program, image)),
            new GeneratedFile(GlueFileName, Glue(program, image, target, interrupts)),
            .. StandIns(program, target),
        ];
    }

    /// <summary>
    /// The setting a build for live upload gives the target (the builder sets it, chipsharp build --live-loader): the
    /// firmware's VM runs any program the live loader takes (every opcode, the tables by the stable lists' indexes, the
    /// most RAM the chip can give), and the program built into it until one is uploaded.
    /// </summary>
    public const string LiveSetting = "vm.live";

    /// <summary>Whether the build is a firmware for live upload (<see cref="LiveSetting"/>).</summary>
    public static bool IsLive(TargetDescription target) =>
        string.Equals(target.Setting(LiveSetting), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The runtime functions a firmware for live upload has a thunk for, each with its index in the stable list: those
    /// the program built into it calls, every runtime function of the stable list (a program uploaded later may call
    /// any: <see cref="BytecodeAbi.SignatureOf"/>), every function of the hardware contract the target has, and the
    /// function each event of the target's interrupts table runs before the program's handler (its "clear"), so that a
    /// program uploaded later may handle any of the target's events.
    /// </summary>
    private static List<(VmExternal External, int Abi)> LiveExternals(VmProgram program, TargetDescription target)
    {
        var list = new List<(VmExternal External, int Abi)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(VmExternal external)
        {
            if (!seen.Add(external.Symbol))
            {
                return;
            }

            var abi = BytecodeAbi.ExternalIndex(external.Symbol) ?? throw new ChipSharpException(
                $"{program.Name} calls {external.Symbol}, which is not in the stable list of the runtime's functions " +
                $"(ABI {BytecodeAbi.Version}), so a firmware for live upload cannot be built with it.");
            list.Add((external, abi));
        }

        foreach (var external in program.Externals)
        {
            Add(external);
        }

        // every runtime function of the stable list whose signature it knows (each one a program calls): one its chip's
        // runtime has not is a stand-in, which stops the program saying so if it is called
        // (not those of doubles where the C has none: SDCC's double is 32 bits, and a program with one is refused)
        var double64 = !string.Equals(target.Setting("capabilities.double64"), "false", StringComparison.OrdinalIgnoreCase);
        foreach (var symbol in BytecodeAbi.Externals)
        {
            if (BytecodeAbi.SignatureOf(symbol) is { } signature
                && (double64 || (signature.Result != TirType.F64 && !signature.Parameters.Contains(TirType.F64))))
            {
                Add(new VmExternal(symbol, signature.Parameters, signature.Result));
            }
        }

        foreach (var function in HardwareContract.For(target).Where(f => f.ExternalName is not null))
        {
            if (BytecodeAbi.ExternalIndex(function.Name) is not null && function.Parameters.All(p => TirOf(p.Type) is not null))
            {
                Add(new VmExternal(function.Name, [.. function.Parameters.Select(p => TirOf(p.Type)!)],
                    TirOf(function.Returns) ?? TirType.Void));
            }
        }

        if (target.Settings["interrupts"] is System.Text.Json.Nodes.JsonObject table)
        {
            foreach (var (_, node) in table)
            {
                if (node?["clear"] is System.Text.Json.Nodes.JsonValue clear && clear.TryGetValue(out string? symbol))
                {
                    Add(new VmExternal(symbol, [], TirType.Void));
                }
            }
        }

        return list;
    }

    private static TirType? TirOf(HardwareType type) => type switch
    {
        HardwareType.Void => TirType.Void,
        HardwareType.Int32 or HardwareType.UInt32 => TirType.I32,
        HardwareType.Int64 => TirType.I64,
        HardwareType.Float64 => TirType.F64,
        HardwareType.Bytes or HardwareType.WritableBytes or HardwareType.Text or HardwareType.Message => TirType.Ptr,
        _ => null,
    };

    /// <summary>The VM's settings for a firmware for live upload: every opcode, the tables by index, the RAM the chip gives.</summary>
    private static string LiveConfig(TargetDescription target)
    {
        var stack = Size(target, "vm.stack") ?? DefaultStack(target);
        var interrupts = target.Settings["interrupts"] is System.Text.Json.Nodes.JsonObject table && table.Count > 0;
        var interruptStack = interrupts ? Size(target, "vm.interruptStack") ?? DefaultInterruptStack : 0;
        var (statics, constants, roots) = target.HasHeap ? (4096UL, 4096UL, 64UL) : (256UL, 512UL, 0UL);
        var text = new StringBuilder();
        // (the same whatever program is built in: every source includes it, so the build cache keeps the VM and the
        // runtime compiled once for the target)
        text.Append($"/* The VM's settings for a firmware for live upload on the target '{target.Name}', written by ChipSharp's\n" +
            "   \"vm\" code generator. */\n");
        text.Append("#ifndef CHIPSHARP_VM_CONFIG_H\n#define CHIPSHARP_VM_CONFIG_H\n\n");
        text.Append("/* the live loader starts the VM; every opcode; the tables by the stable lists' indexes */\n");
        text.Append("#define CHIPSHARP_VM_LIVE 1\n#define CHIPSHARP_VM_ALL_OPCODES 1\n#define CHIPSHARP_VM_ABI_TABLES 1\n");
        text.Append($"/* the firmware's stamp: a program uploaded to other firmware is not taken */\n#define CHIPSHARP_VM_LIVE_STAMP 0x{Stamp(target):X8}ul\n");
        Define(text, "CHIPSHARP_VM_STACK_CELLS", stack / 4);
        Define(text, "CHIPSHARP_VM_IRQ_STACK_CELLS", interruptStack / 4);
        text.Append("/* the most RAM a program uploaded may take: its statics, its constant data with addresses, its roots */\n");
        Define(text, "CHIPSHARP_VM_STATICS_BYTES", statics);
        Define(text, "CHIPSHARP_VM_CONST_RAM_BYTES", constants);
        Define(text, "CHIPSHARP_VM_ROOTS", roots);
        text.Append($"#define CHIPSHARP_VM_HEAP {(target.HasHeap ? 1 : 0)}\n");
        if (string.Equals(target.Setting("vm.dispatch"), "switch", StringComparison.OrdinalIgnoreCase))
        {
            text.Append("#define CHIPSHARP_VM_SWITCH 1\n");
        }

        text.Append("\n#endif\n");
        return text.ToString();
    }

    /// <summary>The stamp of a firmware for live upload: the stable lists' version, the format's and the target's name.</summary>
    private static uint Stamp(TargetDescription target)
    {
        var hash = 2166136261u;
        foreach (var c in $"{BytecodeAbi.Version}/{BytecodeFormat.Version}/{target.Name}")
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }

    /// <summary>
    /// The glue of a firmware for live upload: a thunk for each external it has, their table and their signatures by
    /// the stable list's index, the data symbols by theirs, chipsharp_entry, and an entry for every interrupt of the
    /// target, which runs what the program's interrupts' table names for it.
    /// </summary>
    private static string LiveGlue(VmProgram program, TargetDescription target, List<(VmExternal External, int Abi)> externals)
    {
        var layout = new TirLayout(target.PointerSize);
        var text = new StringBuilder();
        text.Append($"/* The glue of a firmware for live upload on '{target.Name}': the runtime's functions it has, by the stable\n" +
            "   list's index, their signatures, the runtime's data, the entry points. Written by ChipSharp's \"vm\" code generator. */\n\n");
        text.Append("#include \"chipsharp_vm.h\"\n#include \"chipsharp_bytecode.h\"\n\n");
        foreach (var (external, _) in externals.Where(e => e.External.Symbol != "chipsharp_fail"))
        {
            text.Append(Declaration(external, target)).Append(";\n");
        }

        for (var i = 0; i < externals.Count; i++)
        {
            // a delay waits in slices, the live loader polled between them (chipsharp_vm_live_delay): the host's frames
            // are read as they come, however long the program waits
            var external = externals[i].External;
            text.Append(external.Symbol switch
            {
                "ChipSharp_Runtime_DelayMilliseconds" => Thunk(external, i, target, layout, "chipsharp_vm_live_delay(a[0], 1u)"),
                "ChipSharp_Runtime_DelayMicroseconds" => Thunk(external, i, target, layout, "chipsharp_vm_live_delay(a[0], 0u)"),
                "ChipSharp_Runtime_ConsoleRead" => Thunk(external, i, target, layout, "(vm_u32)chipsharp_vm_live_console_read()"),
                _ => Thunk(external, i, target, layout),
            });
        }

        var byAbi = externals.Select((e, i) => (e.Abi, Index: i, e.External)).ToDictionary(e => e.Abi);
        text.Append("\nVM_IMAGE vm_native chipsharp_vm_natives[CHIPSHARP_ABI_EXTERNAL_COUNT] =\n{\n");
        foreach (var (abi, entry) in byAbi.OrderBy(e => e.Key))
        {
            text.Append($"    [{abi.ToString(CultureInfo.InvariantCulture)}] = chipsharp_vm_native_{entry.Index.ToString(CultureInfo.InvariantCulture)},\n");
        }

        text.Append("};\n\nVM_IMAGE vm_u32 chipsharp_vm_signatures[CHIPSHARP_ABI_EXTERNAL_COUNT] =\n{\n");
        for (var abi = 0; abi < BytecodeAbi.Externals.Count; abi++)
        {
            var signature = byAbi.TryGetValue(abi, out var entry)
                ? ExternalSignatures.Pack(Signature(entry.External.Result), [.. entry.External.Parameters.Select(Signature)])
                : 0xFFFFFFFFu;
            text.Append($"    0x{signature:X8}ul,\n");
        }

        text.Append("};\n\n/* the runtime's data, by the stable list's index */\n");
        foreach (var symbol in BytecodeAbi.DataSymbols)
        {
            text.Append($"extern const struct chipsharp_vm_data {symbol};\n");
        }

        text.Append("VM_IMAGE vm_address chipsharp_vm_symbols[] =\n{\n");
        text.Append(string.Concat(BytecodeAbi.DataSymbols.Select(symbol => $"    &{symbol},\n")));
        text.Append("};\n\n");
        text.Append("/* the firmware's entry, which the runtime's start-up calls: the live loader, then the program it gives */\n" +
            "vm_i32 chipsharp_entry(void)\n{\n    return chipsharp_vm_main();\n}\n");
        if (target.Settings["interrupts"] is System.Text.Json.Nodes.JsonObject table)
        {
            foreach (var (name, node) in table)
            {
                if (node?["irq"] is System.Text.Json.Nodes.JsonValue irq && irq.TryGetValue(out int number))
                {
                    // the program running may have no handler for it: the event the program before started then comes
                    // on, and is cleared (a timer stopped), or it would come again at once and starve the rest
                    var n = number.ToString(CultureInfo.InvariantCulture);
                    var clear = node["clear"] is System.Text.Json.Nodes.JsonValue c && c.TryGetValue(out string? symbol)
                        ? $"        {symbol}();\n"
                        : "";
                    var stop = name == "timer" ? "        ChipSharp_Runtime_TimerStop();\n" : "";
                    text.Append($"\n/* the interrupt of the event \"{name}\" (IRQ {n}): the program's handler for it; without one, the " +
                        $"event cleared */\nvoid chipsharp_isr_irq{n}(void)\n{{\n    if (!chipsharp_vm_interrupt_irq({n}u))\n    {{\n" +
                        (clear + stop is "" ? "        (void)0;\n" : clear + stop) + "    }\n}\n");
                }
            }
        }

        return text.ToString();
    }

    private static ExternalSignature Signature(TirType type) => type.Kind switch
    {
        TirTypeKind.Void => ExternalSignature.Void,
        TirTypeKind.I64 => ExternalSignature.Int64,
        TirTypeKind.F32 => ExternalSignature.Float32,
        TirTypeKind.F64 => ExternalSignature.Float64,
        TirTypeKind.Ptr or TirTypeKind.Ref => ExternalSignature.Pointer,
        TirTypeKind.NativeInt => ExternalSignature.NativeInt,
        TirTypeKind.Struct or TirTypeKind.Array => ExternalSignature.Aggregate,
        _ => ExternalSignature.Int32,
    };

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
            if (external.Symbol != "chipsharp_fail" && declared.Add(external.Symbol)) // (chipsharp_fail: chipsharp_vm.h has it)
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

    /// <summary>The thunk of <paramref name="external"/>: its arguments from the cells, the call (or <paramref name="call"/> instead), its result back.</summary>
    private static string Thunk(VmExternal external, int index, TargetDescription target, TirLayout layout, string? call = null)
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

        call ??= $"{external.Symbol}({string.Join(", ", arguments)})";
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
