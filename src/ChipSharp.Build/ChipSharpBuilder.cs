using ChipSharp.Abstractions;
using ChipSharp.Bytecode;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;

namespace ChipSharp.Build;

/// <summary>
/// The build pipeline: one call from a compiled C# assembly to a program for a target.
/// <code>
/// .dll --> IL --> whole-program pass --> TIR --code generator--> .ll --toolchain + runtime--> .exe / .elf --image--> .uf2
/// </code>
/// The target file names the part each step uses ("backend", "toolchain", "runtime", "image"); the parts come from a
/// <see cref="ComponentRegistry"/>, by default <see cref="DefaultComponents.CreateRegistry"/>. Every problem is a
/// <see cref="ChipSharpException"/> that says what is wrong and where.
/// </summary>
public static class ChipSharpBuilder
{
    /// <summary>Builds the program in <paramref name="assemblyPath"/> with ChipSharp's own plug-ins.</summary>
    public static BuildResult Build(string assemblyPath, BuildOptions options) =>
        Build(assemblyPath, options, DefaultComponents.CreateRegistry);

    /// <summary>
    /// Builds the program in <paramref name="assemblyPath"/> with the plug-ins <paramref name="createRegistry"/> makes
    /// for this build. The steps, in order:
    /// <list type="number">
    /// <item>Load the target; it must be complete.</item>
    /// <item>Read the assembly, and find the parts the target names in the registry.</item>
    /// <item>Check the program (the whole-program pass) and translate it into TIR; the notes the pass gives (see
    /// <see cref="AnalysisResult.Notes"/>) and its warnings (<see cref="AnalysisResult.Warnings"/>)
    /// come back with the result.</item>
    /// <item>Generate code, add the runtime's startup, interrupt entry and atomics files, and link it all with the
    /// toolchain; then see how much of the target's memory the program takes (<see cref="MemoryReport"/>).</item>
    /// <item>When the target names an image format, package the linked program into the output folder as
    /// &lt;program&gt;.&lt;image name&gt;, e.g. Blink.uf2; otherwise copy the linked program itself there.</item>
    /// </list>
    /// </summary>
    public static BuildResult Build(string assemblyPath, BuildOptions options,
        Func<BuildContext, ComponentRegistry> createRegistry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(createRegistry);

        var targets = new TargetLoader(TargetsFolder(options));
        var target = targets.Load(options.Target);
        if (!target.IsComplete)
        {
            throw Incomplete(target, targets);
        }

        // a Padauk target's back end (docs/contributing/padauk-backend.md): its own code generator and toolchain for
        // "own"; the target itself, unchanged, for "sdcc", so that the SDCC route builds exactly as before. Before the
        // checks, which refuse under "own" what it does not take yet
        target = PadaukBackends.Apply(target, options.Backend);

        var assembly = IlAssembly.Load(assemblyPath);
        var programName = CheckProgramName(options.ProgramName ?? assembly.Name);
        var outputFolder = Path.GetFullPath(options.OutputFolder ?? Path.Combine("chipsharp-output", target.Name));
        var workFolder = Path.Combine(Path.GetTempPath(), "chipsharp", Path.GetRandomFileName());
        var registry = createRegistry(new BuildContext(options, target, programName, workFolder))
            ?? throw new InvalidOperationException("The registry factory returned no registry.");
        var engine = Engines.Of(options, target);
        var bytecode = options.Emit == BuildEmit.Bytecode
            || string.Equals(target.Backend, "bytecode", StringComparison.OrdinalIgnoreCase);
        var parts = bytecode ? null : Parts.Find(registry, target, engine);

        // a catch compiles for the native code generators (the bytecode's stays one that arrives later)
        var analysis = WholeProgramPass.Check(assembly, target, bytecode ? Engines.Interpreter : engine);
        var module = IlToTir.Lower(analysis.ToProgram());
        var kept = new List<string>();
        if (options.KeepIntermediates)
        {
            kept.Add(WriteText(outputFolder, programName + ".tir", TirPrinter.Print(module)));
        }

        // a program that never uses the heap (no object, no string made, nothing of System.GC: the whole program,
        // the library substitutes and the runtime functions it calls) is built as for the target without one: no RAM
        // kept for a heap (the stack may use it), no memory taken from the operating system, no collector linked in
        var linked = module.UsesHeap ? target : target.WithoutHeap();
        var loader = options.LiveLoader ? LiveLoader(target, engine) : null;
        if (loader is not null)
        {
            // a firmware for live upload keeps the heap for the programs uploaded to it (of the target's "vm.liveHeap"
            // where the chip's RAM holds the VM for any program beside a smaller one only), and its VM knows it is one
            linked = target.HasHeap && target.Setting("vm.liveHeap") is { } liveHeap
                ? target.WithHeap(SizeParser.Parse(liveHeap))
                : target;
            if (linked.Settings["vm"] is not System.Text.Json.Nodes.JsonObject vm)
            {
                vm = new System.Text.Json.Nodes.JsonObject();
                linked.Settings["vm"] = vm;
            }

            vm["live"] = "true";
        }
        if (bytecode)
        {
            return WriteBytecode(module, linked, target, programName, outputFolder, kept, options, analysis);
        }

        // a program that reaches a part of ESP-IDF (Wifi) on a chip whose file has an "espIdf" block is built as an ESP-IDF
        // app, with the parts that block names (src/ChipSharp.Abstractions/EspIdfBuild.cs); every other program goes on
        // exactly as before. Before Native, so the code-in-flash retry below never sees an ESP-IDF build (it has no
        // "link.flash")
        var espIdf = loader is null ? EspIdfBuild.UsedBy(module) : [];
        if (espIdf.Count > 0 && EspIdfBuild.Available(linked))
        {
            linked = EspIdfBuild.On(linked, espIdf);
            if (espIdf.Contains(EspIdfBuild.Thread))
            {
                EspIdfThread.UsedBy(module).Mark(linked);
            }

            if (espIdf.Contains(EspIdfBuild.Zigbee))
            {
                EspIdfZigbee.UsedBy(module).Mark(linked);
            }

            parts = Parts.Find(registry, linked, engine);
        }

        // a program that calls Ble on a board that keeps the SoftDevice ChipSharp's port needs below the program (the nRF52840
        // SuperMini's S140 6.1.1) is linked for it (src/ChipSharp.Abstractions/SoftDeviceBuild.cs): the same parts, the
        // target's copy with Bluetooth LE and the RAM above the SoftDevice's; every other program goes on exactly as before
        if (loader is null && SoftDeviceBuild.UsedBy(module) && SoftDeviceBuild.Available(linked))
        {
            linked = SoftDeviceBuild.On(linked);
        }

        // a program that calls ThreadNetwork on a board whose chip's radio ChipSharp drives under OpenThread itself (the
        // nRF52840 SuperMini) is built with OpenThread's sources (src/ChipSharp.Abstractions/ThreadBuild.cs): the same parts,
        // the target's copy with Thread; every other program goes on exactly as before
        if (loader is null && ThreadBuild.UsedBy(module) && ThreadBuild.Available(linked))
        {
            linked = ThreadBuild.On(linked, EspIdfThread.UsedBy(module));
        }

        if (parts is null)
        {
            throw new InvalidOperationException("A native build has no parts.");
        }

        GeneratedCode code;
        LinkedBinary binary;
        try
        {
            (code, binary) = Native(parts, module, linked, loader);
        }
        catch (ChipSharpException e) when (e.Data.Contains(CodeInFlashRuntime.DoesNotFit) && loader is null
            && CodeInFlashRuntime.Available(linked) && !CodeInFlashRuntime.IsOn(linked))
        {
            // too big for the SRAM of a chip whose boot ROM loads the whole program there (the ESP32 family): the program's
            // code and constants in the flash, through the cache, the runtime in the SRAM as before (every program that
            // fits is built as it always was)
            linked = CodeInFlashRuntime.On(linked);
            (code, binary) = Native(parts, module, linked, loader);
        }

        if (options.KeepIntermediates)
        {
            kept.AddRange(code.Files.Select(file => WriteText(outputFolder, file.FileName, file.Content)));
        }

        // a region of the heap the board may not have (a PSRAM some of its modules carry) is reported as such
        var memory = MemoryReport.Read(binary, linked,
            parts.Runtime is IOptionalHeapRuntime optional && linked.HasHeap ? optional.OptionalHeapRegion(linked) : null);
        if (code.BytecodeBytes is { } bytecodeBytes)
        {
            memory = memory with { Interpreter = InterpreterSizes.Read(binary, bytecodeBytes) };
        }

        // a program with buffers on the stack in inline arrays: how much they take at most (every other program's report
        // is as it was)
        memory = memory with { StackBuffers = ChipSharp.Frontend.StackBuffers.Measure(module, linked.PointerSize) };

        string output;
        var variants = new List<(string Path, ImageVariant Variant)>();
        if (parts.Image is null)
        {
            output = CopyInto(outputFolder, binary.Path);
        }
        else
        {
            if (options.KeepIntermediates)
            {
                kept.Add(CopyInto(outputFolder, binary.Path));
                kept.AddRange(binary.Companions.Where(File.Exists).Select(companion => CopyInto(outputFolder, companion)));
            }

            // an ESP-IDF app's image reads the offsets of the target its build made; every other image the board's, as before
            var imaged = EspIdfBuild.IsOn(linked) ? linked : target;
            output = Package(parts.Image, binary, imaged, Path.Combine(outputFolder, $"{programName}.{parts.Image.Extension}"));
            foreach (var variant in parts.Image.VariantsFor(imaged))
            {
                variants.Add((PackageVariant(parts.Image, variant, binary, imaged,
                    Path.Combine(outputFolder, $"{programName}.{variant.Suffix}.{parts.Image.Extension}")), variant));
            }
        }

        // a program that uses Storage: where its area is, compared with the build before's (from the image flashed: the
        // ESP32s' ROM-direct variant, the ESP8266's image itself)
        var storage = StorageRuntime.UsedBy(module)
            ? StorageReport.Read(binary, linked, variants.FirstOrDefault(v => v.Variant.Flashed).Path
                ?? (parts.Image is null ? null : output), outputFolder, programName)
            : null;
        DeleteFolder(workFolder);
        return new BuildResult(output, kept, target, memory)
        {
            Storage = storage,
            Notes = analysis.Notes, NoteGroups = analysis.NoteGroups, Variants = variants, ToolNotes = binary.Notes,
            Warnings = analysis.Warnings, WarningGroups = analysis.WarningGroups,
            MainMeaning = parts.Image?.MainMeaningFor(EspIdfBuild.IsOn(linked) ? linked : target) ?? "",
            BuildLine = EspIdfBuild.Available(target) ? BuildLine(target, linked)
                : SoftDeviceBuild.IsOn(linked) ? SoftDeviceLine(target, linked)
                : ThreadBuild.IsOn(linked) ? ThreadLine(target, linked) : null,
        };
    }

    /// <summary>
    /// "nrf52840-supermini: linked for Nordic's SoftDevice S140 6.1.1, as the program uses Bluetooth LE (its RAM from
    /// 0x20003000, below it the SoftDevice's)" (<see cref="BuildResult.BuildLine"/>), for a build <see cref="SoftDeviceBuild.On"/>
    /// made; a program without Ble has no such line.
    /// </summary>
    private static string SoftDeviceLine(TargetDescription target, TargetDescription linked) =>
        $"{target.Name}: linked for Nordic's SoftDevice {SoftDeviceBuild.Needed(linked)}, as the program uses Bluetooth LE " +
        $"(its RAM from 0x{SoftDeviceBuild.RamStart(target):X8}, below it the SoftDevice's)";

    /// <summary>
    /// "nrf52840-supermini: built with OpenThread as a router that joins by code too, as the program uses ThreadNetwork (its
    /// heap at most 192 KB)" (<see cref="BuildResult.BuildLine"/>), for a build <see cref="ThreadBuild.On"/> made.
    /// </summary>
    private static string ThreadLine(TargetDescription target, TargetDescription linked)
    {
        var parts = ThreadBuild.Parts(linked);
        return $"{target.Name}: built with OpenThread as {(parts.Router ? "a router" : "an end device")}" +
            (parts.Codes && parts.Adds ? " that joins by code and adds boards by theirs too" : parts.Codes ? " that joins by code too"
                : parts.Adds ? " that adds boards by code too" : "") + ", as the program uses ThreadNetwork" +
            (linked.HeapSize is { } heap ? $" (its heap at most {heap / 1024} KB)" : "");
    }

    /// <summary>
    /// "esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)", or "esp32s3-devkitc: the
    /// freestanding build, as the program uses no ESP-IDF feature (the CPU at 40 MHz)" (<see cref="BuildResult.BuildLine"/>).
    /// </summary>
    private static string BuildLine(TargetDescription target, TargetDescription linked)
    {
        var clock = long.TryParse(linked.Setting("clockHz"), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var hertz)
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" (the CPU at {hertz / 1_000_000.0:0.###} MHz)")
            : "";
        return EspIdfBuild.IsOn(linked)
            ? $"{target.Name}: an ESP-IDF {linked.Setting("espIdf.version")} app, as the program uses " +
              $"{string.Join(" and ", EspIdfBuild.FeaturesOf(linked).Select(feature => feature.Name))}{clock}"
            : $"{target.Name}: the freestanding build, as the program uses no ESP-IDF feature{clock}";
    }

    /// <summary>
    /// The program in the assembly at <paramref name="assemblyPath"/> as TIR: read, checked by the whole-program pass
    /// and translated, as a build for <paramref name="target"/> does before it generates code. (Generating code also
    /// verifies the TIR; this does not, so even TIR that is not well formed can be looked at.) Without a target, the
    /// interrupt handlers are not put in any interrupt. <paramref name="engine"/> is the build's ("native" or
    /// "interpreter"; null for the target's own), which decides whether a catch compiles (the interpreter's does not).
    /// </summary>
    public static TirModule Translate(string assemblyPath, TargetDescription? target = null, string? engine = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        var assembly = IlAssembly.Load(assemblyPath);
        return IlToTir.Lower(WholeProgramPass.Check(assembly, target, engine).ToProgram());
    }

    /// <summary>
    /// The program's code generated for <paramref name="linked"/> and linked with the runtime's files for it: its start-up,
    /// interrupt entry and atomics, a firmware's live loader, and (for a program that uses Storage) the chip's storage files.
    /// </summary>
    private static (GeneratedCode Code, LinkedBinary Binary) Native(Parts parts, TirModule module, TargetDescription linked,
        ILiveLoaderRuntime? loader)
    {
        var code = Generate(parts.CodeGenerator, module, linked);
        var binary = parts.Toolchain.Build(new GeneratedCode(
        [
            .. code.Files,
            .. loader?.LiveLoader(linked).Files ?? [],
            .. parts.Runtime.Startup(linked).Files,
            .. parts.Runtime.InterruptEntry(linked).Files,
            .. parts.Runtime.Atomics(linked).Files,
            // a program that uses Storage: the chip's storage files (only then: every other program is as before)
            .. StorageRuntime.Files(parts.Runtime, module, linked),
            // a program that uses ExternalFlash: the chip's external flash files (only then, as Storage's)
            .. ExternalFlashRuntime.Files(parts.Runtime, module, linked),
            // a program that uses UsbKeyboard, UsbMidi or another USB class: its files (only then, as Storage's)
            .. UsbClassRuntime.Files(parts.Runtime, module, linked),
            // a program that uses I2cTarget or SpiPeripheral: the chip's device mode files (only then, as Storage's)
            .. DeviceModeRuntime.Files(parts.Runtime, module, linked),
            // a program that uses SdBus: the chip's SD host controller's files (only then, as Storage's)
            .. SdBusRuntime.Files(parts.Runtime, module, linked),
            // a program that uses Can: the chip's CAN files and the header they share (only then, as Storage's)
            .. CanRuntime.Files(parts.Runtime, module, linked),
            // a program that uses CameraBus: the chip's camera bus's files (only then, as Storage's)
            .. CameraBusRuntime.Files(parts.Runtime, module, linked),
            // a program that uses Ethernet or Net on a board whose own MAC runs under lwIP: the Net core, the lwIP port,
            // lwIP's files and the chip's driver (only then, as Storage's: native Ethernet B)
            .. EthernetRuntime.Files(parts.Runtime, module, linked),
        ])
        {
            // a program that uses ThreadNetwork on a chip whose radio ChipSharp drives itself: OpenThread's sources and the
            // chip's files under them (only then: every other program has none)
            Libraries = ThreadRuntime.Libraries(parts.Runtime, module, linked),
        }, linked);
        return (code, binary);
    }

    /// <summary>The live loader of the target's runtime, for a firmware for live upload (the engine "interpreter").</summary>
    private static ILiveLoaderRuntime LiveLoader(TargetDescription target, string engine)
    {
        if (engine != Engines.Interpreter)
        {
            throw new ChipSharpException("--live-loader builds a firmware the VM runs uploaded programs in: build it with " +
                "--engine interpreter.");
        }

        return DefaultComponents.LiveLoader(target.Runtime) is { } loader
               && !string.Equals(target.Toolchain, "zig", StringComparison.OrdinalIgnoreCase)
            ? loader
            : throw new ChipSharpException($"Target '{target.Name}' has no live loader the VM runs with yet (its runtime, " +
                $"{target.Runtime}{(string.Equals(target.Toolchain, "zig", StringComparison.OrdinalIgnoreCase) ? ", keeps an uploaded program in RAM, and the AVR's VM reads its image from flash" : ", has none")}).");
    }

    /// <summary>The option, else the environment variable CHIPSHARP_TARGETS, else "targets" next to the running program.</summary>
    private static string TargetsFolder(BuildOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.TargetsFolder))
        {
            return options.TargetsFolder;
        }

        var variable = Environment.GetEnvironmentVariable(TargetLoader.EnvironmentVariable);
        return string.IsNullOrWhiteSpace(variable)
            ? Path.Combine(AppContext.BaseDirectory, "targets")
            : variable.Trim().Trim('"');
    }

    /// <summary>
    /// "Target 'rp2040' is incomplete (memory.flash.size); build a board that inherits it, such as pico or pico-w."
    /// The boards named are the complete targets in the same folder that inherit it.
    /// </summary>
    private static ChipSharpException Incomplete(TargetDescription target, TargetLoader targets)
    {
        var heirs = new List<string>();
        foreach (var name in targets.Names)
        {
            TargetDescription candidate;
            try
            {
                candidate = targets.Load(name);
            }
            catch (ChipSharpException)
            {
                continue; // a broken target file elsewhere is not this build's problem
            }

            if (candidate.IsComplete
                && candidate.InheritanceChain.Skip(1).Contains(target.Name, StringComparer.OrdinalIgnoreCase))
            {
                heirs.Add(candidate.Name);
            }
        }

        var advice = heirs.Count == 0
            ? $"a target that inherits it must set {(target.MissingValues.Count == 1 ? "that" : "those")}: " +
              $"write a board file with \"inherits\": \"{target.Name}\" and build that"
            : $"build a board that inherits it, such as {Alternatives(heirs.Take(3).ToList())}";
        return new ChipSharpException(
            $"Target '{target.Name}' is incomplete ({string.Join(", ", target.MissingValues)}); {advice}.");
    }

    /// <summary>"a", "a or b", "a, b or c".</summary>
    private static string Alternatives(IReadOnlyList<string> names) =>
        names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} or {names[^1]}";

    private static string CheckProgramName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim('.').Length == 0
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ChipSharpException(
                $"The program name '{name}' cannot be a file name: give a plain name, without folders or any of " +
                "\\ / : * ? \" < > |.");
        }

        return name;
    }

    /// <summary>Generates code; TIR the code generator finds broken is ChipSharp's own fault, and the message says so.</summary>
    private static GeneratedCode Generate(ICodeGenerator generator, TirModule module, TargetDescription target)
    {
        try
        {
            return generator.Generate(module, target);
        }
        catch (TirException e)
        {
            throw new ChipSharpException(
                $"The TIR of {module.Name} is not well formed, which is a bug in ChipSharp (please report it, " +
                $"with the output of chipsharp tir):\n{e.Message}", e);
        }
    }

    /// <summary>
    /// The program as ChipSharp bytecode for the target (see ChipSharp.Bytecode's BytecodeFormat): &lt;program&gt;.csbc in
    /// the output folder, with <see cref="BuildOptions.KeepIntermediates"/> its disassembly too (&lt;program&gt;.csbc.txt).
    /// </summary>
    private static BuildResult WriteBytecode(TirModule module, TargetDescription linked, TargetDescription target,
        string programName, string outputFolder, List<string> kept, BuildOptions options, AnalysisResult analysis)
    {
        BytecodeProgram program;
        try
        {
            program = BytecodeEmitter.Emit(module, linked);
        }
        catch (TirException e)
        {
            throw new ChipSharpException(
                $"The TIR of {module.Name} is not well formed, which is a bug in ChipSharp (please report it, " +
                $"with the output of chipsharp tir):\n{e.Message}", e);
        }

        var path = Path.Combine(outputFolder, programName + ".csbc");
        try
        {
            Directory.CreateDirectory(outputFolder);
            File.WriteAllBytes(path, program.Image);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot write '{path}': {e.Message}", e);
        }

        if (options.KeepIntermediates)
        {
            kept.Add(WriteText(outputFolder, programName + ".csbc.txt", Disassembler.Text(BytecodeImage.Read(program.Image))));
        }

        return new BuildResult(path, kept, target, new MemoryReport(Path.GetFileName(path), (ulong)program.Image.Length, null,
            null, 0))
        {
            Notes = analysis.Notes, NoteGroups = analysis.NoteGroups, Warnings = analysis.Warnings,
            WarningGroups = analysis.WarningGroups,
        };
    }

    private static string WriteText(string folder, string fileName, string content)
    {
        var path = Path.Combine(folder, fileName);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, content);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot write '{path}': {e.Message}", e);
        }
    }

    /// <summary>Copies a file the toolchain wrote into <paramref name="folder"/>, under the same name.</summary>
    private static string CopyInto(string folder, string file)
    {
        var source = Path.GetFullPath(file);
        var path = Path.Combine(folder, Path.GetFileName(source));
        try
        {
            Directory.CreateDirectory(folder);
            if (!string.Equals(source, path, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(source, path, overwrite: true);
            }

            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot copy the linked program '{source}' to '{path}': {e.Message}", e);
        }
    }

    private static string PackageVariant(IImageFormat image, ImageVariant variant, LinkedBinary binary, TargetDescription target, string path)
    {
        try
        {
            using (var stream = File.Create(path))
            {
                image.PackageVariant(variant.Suffix, binary, target, stream);
            }

            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DeleteFile(path);
            throw new ChipSharpException($"Cannot write the {image.Name} image '{path}': {e.Message}", e);
        }
        catch
        {
            DeleteFile(path);
            throw;
        }
    }

    /// <summary>Writes the image to <paramref name="path"/>; when packaging fails, no half-written image is left.</summary>
    private static string Package(IImageFormat image, LinkedBinary binary, TargetDescription target, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(path))
            {
                image.Package(binary, target, stream);
            }

            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DeleteFile(path);
            throw new ChipSharpException($"Cannot write the {image.Name} image '{path}': {e.Message}", e);
        }
        catch
        {
            DeleteFile(path);
            throw;
        }
    }

    private static void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the error being reported matters more than a leftover file
        }
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // it is under the system temp folder; leaving it does no harm
        }
    }

    /// <summary>The parts a target names, found in the registry before any work is done.</summary>
    private sealed record Parts(ICodeGenerator CodeGenerator, IArchRuntime Runtime, IToolchain Toolchain, IImageFormat? Image)
    {
        public static Parts Find(ComponentRegistry registry, TargetDescription target, string engine) => new(
            engine == Engines.Interpreter
                ? Part<ICodeGenerator>(registry, target, Engines.InterpreterBackend, "backend")
                : Part<ICodeGenerator>(registry, target, target.Backend, "backend"),
            Part<IArchRuntime>(registry, target, target.Runtime, "runtime"),
            Part<IToolchain>(registry, target, target.Toolchain, "toolchain"),
            string.IsNullOrWhiteSpace(target.Image) ? null : Part<IImageFormat>(registry, target, target.Image, "image"));

        private static T Part<T>(ComponentRegistry registry, TargetDescription target, string? name, string key)
            where T : class, INamedComponent
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ChipSharpException(
                    $"Target '{target.Name}' cannot be built: it does not say which {key} to use (\"{key}\" is missing).");
            }

            try
            {
                return registry.Get<T>(name);
            }
            catch (ChipSharpException e)
            {
                throw new ChipSharpException($"Target '{target.Name}' cannot be built: {e.Message}", e);
            }
        }
    }
}
