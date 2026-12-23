using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// Builds programs with clang and lld: writes the generated files (LLVM IR, the runtime's C and assembly) into the
/// output folder and compiles and links everything into one program with no C runtime.
/// <list type="bullet">
/// <item>A PC program (target "host"): an import library is made for each DLL in the target's "link.imports" with
/// llvm-dlltool; the flags come from "triple", "clang.flags", "link.entry", "link.subsystem", "link.machine".</item>
/// <item>A chip program (e.g. target "pico"), when the target's "link.code" names a memory region: an .elf linked
/// by ld.lld with a linker script made from the target's memory regions (<see cref="LinkerScript"/>); the flags come
/// from "triple", "cpu", "clang.flags", "link.entry", "link.code", "link.data", "link.stack", "link.vectorAlign",
/// "link.head" and "link.flags".</item>
/// </list>
/// The output folder and tool locations come from <see cref="ClangToolchainOptions"/> or the environment variables
/// <see cref="ClangVariable"/> and <see cref="LlvmBinVariable"/>.
/// <para>
/// With <see cref="ClangDriver.Zig"/> (<see cref="ClangToolchainOptions.Driver"/>) the toolchain is "zig": for the chips
/// whose processor the installed LLVM lacks (AVR), it runs the clang and ld.lld inside Zig instead, found by
/// <see cref="ClangToolchainOptions.ZigPath"/> or the environment variable <see cref="ZigVariable"/>. It compiles with
/// <c>zig cc --target=&lt;"zig.target"&gt;</c> (Zig's name of the target, e.g. avr-freestanding-none) and the same
/// flags, and links with <c>zig ld.lld</c> itself, the "link.flags" passed as they are. It builds chip programs only.
/// </para>
/// </summary>
/// <remarks>
/// The caller passes everything to compile in one <see cref="GeneratedCode"/>: the code generator's files and
/// the runtime's (<see cref="IArchRuntime.Startup"/> and friends). The .ll, .c and .S files are compiled, each into an
/// object file of its own, several at once, and the objects linked in the order of their files; other files are only
/// written. What clang and llvm-dlltool make is kept in the build cache (<see cref="ClangToolchainOptions.UseCache"/>),
/// so the runtime's C, the same in every build for a target, is compiled once.
/// </remarks>
public sealed class ClangToolchain : IToolchain
{
    /// <summary>The environment variable that points at clang itself.</summary>
    public const string ClangVariable = "CHIPSHARP_CLANG";

    /// <summary>The environment variable that points at the folder with LLVM's tools (clang, llvm-dlltool).</summary>
    public const string LlvmBinVariable = "CHIPSHARP_LLVM_BIN";

    /// <summary>The environment variable that moves the build cache (see <see cref="ClangToolchainOptions.CacheFolder"/>).</summary>
    public const string CacheVariable = ObjectCache.FolderVariable;

    /// <summary>The environment variable that points at Zig (zig.exe), for the toolchain "zig".</summary>
    public const string ZigVariable = "CHIPSHARP_ZIG";

    /// <summary>Where Zig is looked for when neither the ZigPath option nor <see cref="ZigVariable"/> says, before the PATH.</summary>
    public const string DefaultZigPath = @"D:\Tools\zig\zig.exe";

    /// <summary>LLVM's id in setup/tools.json: <c>chipsharp setup</c> installs it as &lt;tools folder&gt;\llvm-&lt;version&gt;.</summary>
    public const string LlvmTool = "llvm";

    /// <summary>Zig's id in setup/tools.json: <c>chipsharp setup</c> installs it as &lt;tools folder&gt;\zig-&lt;version&gt;.</summary>
    public const string ZigTool = "zig";

    /// <summary>
    /// Quiets clang about the target's flags a step does not use (the linker's when it compiles, the compiler's when it
    /// links): the target gives one list for both.
    /// </summary>
    private const string NoUnusedArguments = "-Wno-unused-command-line-argument";

    private static readonly HashSet<string> SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ll", ".c", ".s",
    };

    /// <summary>How many tools a process runs at once to compile: one per processor, however many builds there are.</summary>
    private static readonly SemaphoreSlim Compiles = new(Environment.ProcessorCount);

    private readonly LlvmTools _tools;
    private readonly Func<string, string?> _environment;
    private readonly ObjectCache? _cache;

    public ClangToolchain(ClangToolchainOptions? options = null)
        : this(options, Environment.GetEnvironmentVariable)
    {
    }

    /// <summary>For tests: reads environment variables through <paramref name="environment"/>.</summary>
    internal ClangToolchain(ClangToolchainOptions? options, Func<string, string?> environment)
    {
        Options = options ?? new ClangToolchainOptions();
        _environment = environment;
        _tools = new LlvmTools(Options, environment);
        _cache = ObjectCache.For(Options, environment);
    }

    /// <summary>The build cache's folder, or null when <see cref="ClangToolchainOptions.UseCache"/> turns it off.</summary>
    public string? CacheFolder => _cache?.Folder;

    /// <summary>"clang", or "zig" with <see cref="ClangDriver.Zig"/>.</summary>
    public string Name => Options.Driver == ClangDriver.Zig ? "zig" : "clang";

    public ClangToolchainOptions Options { get; }

    /// <summary>The clang this toolchain runs, or an error that says where it looked and how to point at one.</summary>
    public string FindClang() => _tools.Clang();

    /// <summary>
    /// The clang this toolchain runs for <paramref name="target"/>: the installed LLVM's, or the target's own when its
    /// "clang.llvm" names one (Espressif's, for an Xtensa chip); an error says where it looked and how to point at one.
    /// </summary>
    public string FindClang(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return _tools.Clang(TargetLlvm.Read(target));
    }

    /// <summary>The Zig the toolchain "zig" runs, or an error that says where it looked and how to point at one.</summary>
    public string FindZig() => _tools.Zig();

    /// <summary>The llvm-dlltool this toolchain runs, or an error that says where it looked.</summary>
    public string FindDlltool() => _tools.Dlltool(FindClang());

    /// <summary>
    /// Builds a chip program (an .elf) when the target's "link" settings name a memory region for the code
    /// ("link.code"), and a PC program otherwise.
    /// </summary>
    public LinkedBinary Build(GeneratedCode code, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(target);

        if (ChipSettings.Applies(target))
        {
            return Noted(BuildChipProgram(code, target), target, chip: true);
        }

        return Options.Driver == ClangDriver.Zig
            ? throw new ChipSharpException(
                $"Target '{target.Name}': the toolchain \"zig\" builds chip programs (a target whose 'link.code' names a " +
                "memory region), not PC programs; build those with the toolchain \"clang\".")
            : Noted(BuildPcProgram(code, target), target, chip: false);
    }

    // the compiler the build ran, when it is not the version chipsharp setup pins: one line that says so (ToolNotice)
    private LinkedBinary Noted(LinkedBinary binary, TargetDescription target, bool chip)
    {
        var llvm = chip ? ChipSettings.Read(target).Llvm : null;
        var note = Options.Driver == ClangDriver.Zig
            ? ToolNotice.For("Zig", ZigTool, FindZig(), ZigVariable, _environment, "version")
            : llvm is { Tool: { } tool }
                ? ToolNotice.For(llvm.Name, tool, _tools.Clang(llvm), llvm.Variable, _environment, "--version")
                : llvm is null
                    ? ToolNotice.For("clang", LlvmTool, _tools.Clang(), ClangVariable, _environment, "--version")
                    : null;
        return note is null ? binary : binary with { Notes = [.. binary.Notes, note] };
    }

    /// <summary>
    /// Compiles <paramref name="code"/>'s sources for the chip target <paramref name="target"/> as a chip build does (the
    /// same clang, flags and build cache), with <paramref name="extraFlags"/> after them, and links nothing: for a toolchain
    /// that links the objects itself (ESP-IDF's, src/ChipSharp.Toolchain.EspIdf). The files are written into the output
    /// folder first. Returns the objects' full paths, in the order of the sources (where the build cache has them, there).
    /// </summary>
    public IReadOnlyList<string> CompileOnly(GeneratedCode code, TargetDescription target, IReadOnlyList<string> extraFlags)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(extraFlags);
        if (Options.Driver == ClangDriver.Zig)
        {
            throw new ChipSharpException($"Target '{target.Name}': the toolchain \"zig\" does not compile for another linker.");
        }

        NoLibraries(code, target);
        var settings = ChipSettings.Read(target);
        var sources = Sources(code);
        var compiler = _tools.Clang(settings.Llvm);
        var folder = OutputFolder();
        WriteFiles(code.Files, folder);
        List<string> flags =
        [
            $"--target={settings.Triple}", .. settings.ProcessorFlags(Options.Driver), .. settings.ClangFlags, .. Options.ExtraFlags,
            .. LinkerScript.HeapRegionsFlags(settings), .. extraFlags,
        ];
        return [.. Compile(compiler, flags, code, sources, folder).Select(o => Path.GetFullPath(Path.Combine(folder, o)))];
    }

    private LinkedBinary BuildPcProgram(GeneratedCode code, TargetDescription target)
    {
        NoLibraries(code, target);
        var settings = HostSettings.Read(target);
        var sources = Sources(code);
        var clang = FindClang();
        var folder = OutputFolder();
        WriteFiles(code.Files, folder);
        var libraries = MakeImportLibraries(settings, clang, folder);

        var isWindows = settings.Triple.Contains("windows", StringComparison.OrdinalIgnoreCase);
        var program = isWindows ? ProgramName(code) + ".exe" : ProgramName(code);
        List<string> flags = [$"--target={settings.Triple}", .. settings.ClangFlags, .. Options.ExtraFlags];
        List<string> arguments =
        [
            .. flags,
            NoUnusedArguments,
            .. Compile(clang, flags, code, sources, folder),
            .. libraries,
            "-o", program,
            .. isWindows
                ? new[]
                {
                    $"-Wl,-entry:{settings.Entry}",
                    $"-Wl,-subsystem:{settings.Subsystem}",
                    // the same files make the same program: its header's timestamp is a hash of it, not the time it was linked
                    "-Wl,-Brepro",
                }
                :
                [
                    // an ELF program (Linux, the linux-x64 runtime): static, with no C library or dynamic loader, starting at
                    // the entry point; the sections no function the program runs needs are left out, as lld-link leaves them
                    // out of a Windows program by itself; no build id, so the same files make the same program
                    "-static", "-no-pie", $"-Wl,-e,{settings.Entry}", "-Wl,--gc-sections", "-Wl,--build-id=none",
                ],
        ];
        return Link(clang, arguments, folder, program);
    }

    /// <summary>
    /// A chip program: the linker script (<see cref="LinkerScript"/>) is written next to the sources as
    /// &lt;name&gt;.ld, and ld.lld also writes a map of where everything went, &lt;name&gt;.map. A program too big for
    /// the target's memory fails with how much it needs and how much the target has (<see cref="MemoryOverflow"/>).
    /// </summary>
    private LinkedBinary BuildChipProgram(GeneratedCode code, TargetDescription target)
    {
        var settings = ChipSettings.Read(target);
        var zig = Options.Driver == ClangDriver.Zig;
        if (zig)
        {
            NoLibraries(code, target);
        }

        var zigTarget = !zig || settings.ZigTarget is not null
            ? settings.ZigTarget
            : throw new ChipSharpException($"Target '{target.Name}': 'zig.target' is missing; the toolchain \"zig\" " +
                "needs Zig's name of the target for zig cc, e.g. { \"zig\": { \"target\": \"avr-freestanding-none\" } }.");
        var sources = Sources(code);
        var compiler = zig ? FindZig() : _tools.Clang(settings.Llvm);
        var folder = OutputFolder();
        var name = ProgramName(code);
        var script = new GeneratedFile(name + ".ld", LinkerScript.Write(target, settings));
        if (code.Files.Any(f => string.Equals(f.FileName, script.FileName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ChipSharpException(
                $"A generated file is named '{script.FileName}', the name of the linker script of this build.");
        }

        WriteFiles([.. code.Files, script], folder);

        var program = name + ".elf";
        List<string> flags =
        [
            .. zig ? ["cc", $"--target={zigTarget}"] : new[] { $"--target={settings.Triple}" },
            .. settings.ProcessorFlags(Options.Driver),
            .. settings.ClangFlags,
            .. Options.ExtraFlags,
            // a heap in several regions: where they are, for the heap's C (only such a build has these)
            .. LinkerScript.HeapRegionsFlags(settings),
        ];
        var products = AvrProducts.ModeOf(target, settings.IsAvr);
        var objects = Compile(compiler, flags, code, sources, folder, products);
        var productsNote = products is null ? null
            : AvrProducts.Note(sources.Zip(objects, (source, path) => (source, Path.Combine(folder, path))));
        if (settings.Flash is not null)
        {
            // the program's code and constants to the flash: its own object's sections (those of the .ll files) renamed
            // .flash..., which the linker script puts in the flash's windows; the runtime's stay in RAM
            objects = zig
                ? throw new ChipSharpException($"Target '{target.Name}': the toolchain \"zig\" does not run code from the flash ('link.flash').")
                : FlashObjects(compiler, sources, objects, folder);
        }

        if (code.Libraries.Count > 0)
        {
            objects = [.. objects, .. SourceLibraries.Compile(compiler, [.. flags, NoUnusedArguments], code, folder, name, _cache,
                Compiles, RunAsync)];
        }

        List<string> arguments = zig
            ?
            [
                "ld.lld",
                $"--script={script.FileName}",
                $"-Map={name}.map",
                .. settings.LinkFlags,
                .. objects,
                "-o", program,
            ]
            :
            [
                .. flags,
                NoUnusedArguments,
                .. objects,
                "-o", program,
                "-Xlinker", $"--script={script.FileName}",
                "-Xlinker", $"-Map={name}.map",
                .. settings.LinkFlags.SelectMany(flag => new[] { "-Xlinker", flag }),
            ];
        try
        {
            var linked = Link(compiler, arguments, folder, program);
            return productsNote is null ? linked : linked with { Notes = [.. linked.Notes, productsNote] };
        }
        catch (ChipSharpException e) when (MemoryOverflow.Message(e.Message, name, target, settings,
            LinkerMap.ReadFunctions(Path.Combine(folder, name + ".map"))) is { } message)
        {
            // marked, so that the build can try again with the code in the flash (CodeInFlashRuntime) where the chip can
            throw new ChipSharpException(message, e) { Data = { [CodeInFlashRuntime.DoesNotFit] = true } };
        }
    }

    /// <summary>
    /// The objects of a build whose program runs its code from the flash: those compiled from the program's .ll files as
    /// copies (&lt;file&gt;.flash.o in <paramref name="folder"/>) whose sections are renamed with
    /// <see cref="LinkerScript.FlashPrefix"/> by the llvm-objcopy beside <paramref name="clang"/>; the runtime's as they are.
    /// </summary>
    private static List<string> FlashObjects(string clang, IReadOnlyList<string> sources, List<string> objects, string folder)
    {
        var objcopy = Path.Combine(Path.GetDirectoryName(clang) ?? "", OperatingSystem.IsWindows() ? "llvm-objcopy.exe" : "llvm-objcopy");
        if (!File.Exists(objcopy))
        {
            throw new ChipSharpException($"A program that runs its code from the flash needs llvm-objcopy, which is not beside " +
                $"'{clang}' (it comes with LLVM).");
        }

        var result = new List<string>(objects);
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i].EndsWith(".ll", StringComparison.OrdinalIgnoreCase))
            {
                var renamed = sources[i] + ".flash.o";
                Run(objcopy, [$"--prefix-alloc-sections={LinkerScript.FlashPrefix}", Path.GetFullPath(Path.Combine(folder, objects[i])), renamed],
                    folder);
                result[i] = renamed;
            }
        }

        return result;
    }

    /// <summary>Only a chip program built with clang takes source trees (<see cref="SourceLibraries"/>).</summary>
    private static void NoLibraries(GeneratedCode code, TargetDescription target)
    {
        if (code.Libraries.Count > 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': a program with {code.Libraries[0].Name}'s sources is built by " +
                "the toolchain \"clang\" for a chip only.");
        }
    }

    /// <summary>The files clang compiles; checks the names of all of them first.</summary>
    private static List<string> Sources(GeneratedCode code)
    {
        CheckFileNames(code.Files);
        var sources = code.Files
            .Where(f => SourceExtensions.Contains(Path.GetExtension(f.FileName)))
            .Select(f => f.FileName)
            .ToList();
        return sources.Count > 0
            ? sources
            : throw new ChipSharpException(
                "There is nothing to compile: the generated code has no .ll, .c or .S file.");
    }

    private string OutputFolder() => Path.GetFullPath(
        Options.OutputFolder ?? Path.Combine(Path.GetTempPath(), "chipsharp", Path.GetRandomFileName()));

    /// <summary>E.g. Square: the program name option, else the first .ll file's name, else "program".</summary>
    private string ProgramName(GeneratedCode code)
    {
        var firstIr = code.Files.FirstOrDefault(f => f.FileName.EndsWith(".ll", StringComparison.OrdinalIgnoreCase));
        return Options.ProgramName
            ?? (firstIr is null ? "program" : Path.GetFileNameWithoutExtension(firstIr.FileName));
    }

    /// <summary>Runs clang (or zig ld.lld) to link; returns the program it wrote.</summary>
    private static LinkedBinary Link(string tool, IReadOnlyList<string> arguments, string folder, string program)
    {
        Run(tool, arguments, folder);

        var path = Path.Combine(folder, program);
        return File.Exists(path)
            ? new LinkedBinary(path)
            : throw new ChipSharpException($"{Path.GetFileNameWithoutExtension(tool)} reported success but wrote no " +
                $"'{path}':\n  {CommandLine(tool, arguments)}");
    }

    private static void CheckFileNames(IReadOnlyList<GeneratedFile> files)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file.FileName) || file.FileName.Trim('.').Length == 0
                || file.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ChipSharpException(
                    $"Generated file name '{file.FileName}' is not a plain file name (no folders allowed).");
            }

            if (!names.Add(file.FileName))
            {
                throw new ChipSharpException(
                    $"Two generated files are named '{file.FileName}'; every file of a build needs its own name.");
            }
        }
    }

    private static void WriteFiles(IReadOnlyList<GeneratedFile> files, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(folder, file.FileName), file.Content);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot write the build files to '{folder}': {e.Message}", e);
        }
    }

    /// <summary>
    /// Compiles each of <paramref name="sources"/> into an object file of its own (&lt;file&gt;.o, next to it), several
    /// at once; one the build cache has is linked from there instead. Returns the objects in the order of the sources:
    /// linked in that order, they make the program clang makes from the sources themselves in one go. For an AVR,
    /// <paramref name="products"/> says what to do about the products LLVM loses there (<see cref="AvrProducts"/>).
    /// </summary>
    private List<string> Compile(string clang, IReadOnlyList<string> flags, GeneratedCode code,
        IReadOnlyList<string> sources, string folder, AvrProducts.Mode? products = null)
    {
        var texts = code.Files.ToDictionary(file => file.FileName, file => file.Content, StringComparer.OrdinalIgnoreCase);

        // what a source may include: the files that are not compiled (compiler-rt's headers), with their text
        List<string> headers =
        [
            .. code.Files.Where(file => !SourceExtensions.Contains(Path.GetExtension(file.FileName)))
                .OrderBy(file => file.FileName, StringComparer.Ordinal)
                .SelectMany(file => new[] { file.FileName, file.Content }),
        ];
        var objects = sources.Select(source => source + ".o").ToList();

        async Task CompileOne(int i)
        {
            List<string> arguments = [.. flags, NoUnusedArguments, "-c", sources[i], "-o", objects[i]];
            async Task Make()
            {
                await Compiles.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (products is { } mode && mode != AvrProducts.Mode.Ignore
                        && !Path.GetExtension(sources[i]).Equals(".s", StringComparison.OrdinalIgnoreCase)
                        && await MakeFromAssembly(clang, [.. flags, NoUnusedArguments], sources[i], objects[i], folder, mode)
                            .ConfigureAwait(false))
                    {
                        return;
                    }

                    await RunAsync(clang, arguments, folder).ConfigureAwait(false);
                }
                finally
                {
                    Compiles.Release();
                }
            }

            if (_cache is null)
            {
                await Make().ConfigureAwait(false);
                return;
            }

            var key = ObjectCache.Key(clang, ".o",
                [.. arguments, .. products is { } mode ? [AvrProducts.CacheKey(mode)] : Array.Empty<string>(), texts[sources[i]],
                    .. headers]);
            objects[i] = await _cache.GetAsync(key, Path.Combine(folder, objects[i]), Make).ConfigureAwait(false);
        }

        // the first source that fails (in their order, as when clang compiles them in one go) is the error
        Task.WhenAll(Enumerable.Range(0, sources.Count).Select(i => Task.Run(() => CompileOne(i)))).GetAwaiter().GetResult();
        return objects;
    }

    /// <summary>
    /// Makes <paramref name="target"/> from <paramref name="source"/> when LLVM's code of it compares wrong
    /// (<see cref="AvrComparisons"/>), shifts an undefined half (<see cref="AvrRotates"/>), carries an addition wrong
    /// (<see cref="AvrCarries"/>), has an instruction the chip has not (<see cref="AvrOperands"/>) or loses a product
    /// (<see cref="AvrProducts"/>): from the assembly put right, or, where a product cannot be or <paramref name="mode"/> says
    /// so, without LLVM's register coalescer, that assembly put right too and the object marked. False when there is nothing wrong with it: then it is compiled as ever.
    /// </summary>
    private static async Task<bool> MakeFromAssembly(string clang, IReadOnlyList<string> flags, string source, string target,
        string folder, AvrProducts.Mode mode)
    {
        var assembly = target + ".s";
        string? method = null;
        (source, flags, var written, var isRewritten) = await WithComparisons(clang, flags, source, assembly, folder).ConfigureAwait(false);
        if (mode == AvrProducts.Mode.Repair)
        {
            var (text, isChanged) = await PutRight(clang, flags, source, written, assembly, folder).ConfigureAwait(false);
            isChanged |= isRewritten;
            if (!AvrProducts.Repair(text, out var repaired, out method))
            {
                if (!isChanged)
                {
                    return false;
                }

                repaired = text;
            }

            if (repaired is not null)
            {
                await Assemble(clang, flags, repaired, assembly, target, folder).ConfigureAwait(false);
                return true;
            }
        }

        IReadOnlyList<string> without = [.. flags, .. AvrProducts.WithoutCoalescer];
        written = await WriteAssembly(clang, without, source, assembly, folder).ConfigureAwait(false);
        var (other, _) = await PutRight(clang, without, source, written, assembly, folder).ConfigureAwait(false);
        if (AvrProducts.Repair(other, out var right, out _))
        {
            other = right ?? throw new ChipSharpException($"LLVM's code for the AVR loses the result of a multiplication in '{source}', a " +
                "fault of its AVR code generator that ChipSharp cannot put right here. Methods with fewer variables, or " +
                "smaller structs and arrays on the stack, avoid it.");
        }

        await Assemble(clang, without, other, assembly, target, folder).ConfigureAwait(false);
        AvrProducts.MarkObject(Path.Combine(folder, target), method);
        return true;
    }

    /// <summary>
    /// LLVM's print of the instructions of <paramref name="functions"/> of <paramref name="source"/> at the point
    /// <paramref name="when"/>. Zig keeps what it has compiled and does not run LLVM for the same command again, which would then
    /// print nothing: so each command has a name of its own, and a function that is not in the print stops the build.
    /// </summary>
    private static async Task<string> Print(string clang, IReadOnlyList<string> flags, string when, IReadOnlyCollection<string> functions,
        string source, string folder)
    {
        var listing = await RunAsync(clang,
        [
            .. flags, "-mllvm", when, "-mllvm", $"-filter-print-funcs={string.Join(',', functions)}",
            $"-DCHIPSHARP_PRINT={Guid.NewGuid():N}", "-S", source, "-o", source + ".print.s",
        ], folder).ConfigureAwait(false);
        return functions.FirstOrDefault(name => !listing.Contains($"# Machine code for function {name}:", StringComparison.Ordinal)) is { } missing
            ? throw new ChipSharpException($"clang did not print its code for {missing} ('{source}'), which ChipSharp looks through for faults " +
                "of LLVM's AVR code generator. The build cannot tell whether the program is right.")
            : listing;
    }

    /// <summary>The assembly clang makes of <paramref name="source"/>, in the file <paramref name="assembly"/> too.</summary>
    private static async Task<string> WriteAssembly(string clang, IReadOnlyList<string> flags, string source, string assembly, string folder)
    {
        await RunAsync(clang, [.. flags, "-S", source, "-o", assembly], folder).ConfigureAwait(false);
        return await File.ReadAllTextAsync(Path.Combine(folder, assembly)).ConfigureAwait(false);
    }

    /// <summary>
    /// The source and clang's flags for <paramref name="source"/> without a wrong comparison (<see cref="AvrComparisons"/>), and
    /// the assembly clang makes with them: themselves, or LLVM's optimized form of it with those comparisons written otherwise,
    /// to be compiled as it is.
    /// </summary>
    private static async Task<(string Source, IReadOnlyList<string> Flags, string Assembly, bool IsRewritten)> WithComparisons(
        string clang, IReadOnlyList<string> flags, string source, string assembly, string folder)
    {
        async Task<IReadOnlyCollection<string>> Faulty(string from, IReadOnlyList<string> arguments, string text)
        {
            var suspects = AvrComparisons.Suspects(text);
            return suspects.Count == 0 ? suspects : AvrComparisons.Faulty(await Print(clang, arguments, AvrComparisons.Selected, suspects,
                from, folder).ConfigureAwait(false));
        }

        var written = await WriteAssembly(clang, flags, source, assembly, folder).ConfigureAwait(false);
        var functions = await Faulty(source, flags, written).ConfigureAwait(false);
        if (functions.Count == 0)
        {
            return (source, flags, written, false);
        }

        var optimized = source + ".optimized.ll";
        await RunAsync(clang, [.. flags, "-S", "-emit-llvm", source, "-o", optimized], folder).ConfigureAwait(false);
        var path = Path.Combine(folder, optimized);
        var code = AvrComparisons.Rewrite(await File.ReadAllTextAsync(path).ConfigureAwait(false), functions);
        await File.WriteAllTextAsync(path, code).ConfigureAwait(false);
        IReadOnlyList<string> asItIs = [.. flags, .. AvrComparisons.AsItIs];
        written = await WriteAssembly(clang, asItIs, optimized, assembly, folder).ConfigureAwait(false);
        functions = await Faulty(optimized, asItIs, written).ConfigureAwait(false);
        return functions.Count > 0
            ? throw new ChipSharpException($"LLVM's code for the AVR compares a number wrong in {functions.First()} ('{source}'), a fault of its " +
                "AVR code generator that ChipSharp cannot put right here. An if statement around the comparison, or a comparison " +
                "of a 64-bit number's upper 32 bits, avoids it.")
            : (optimized, asItIs, written, true);
    }

    /// <summary>
    /// <paramref name="text"/>, the assembly clang makes of <paramref name="source"/>, with its shifts of an undefined half
    /// (<see cref="AvrRotates"/>) put right, and whether there were any.
    /// </summary>
    private static async Task<(string Text, bool IsChanged)> WithRotates(string clang, IReadOnlyList<string> flags, string source,
        string text, string folder)
    {
        var suspects = AvrRotates.Suspects(text);
        return suspects.Count == 0 || !AvrRotates.Repair(text, await Print(clang, flags, AvrRotates.Last, suspects, source, folder)
                .ConfigureAwait(false), out var right, out var method)
            ? (text, false)
            : (right ?? throw new ChipSharpException($"LLVM's code for the AVR shifts a number wrong in {method} ('{source}'), a fault of its AVR " +
                "code generator, and ChipSharp cannot tell where, as LLVM's print of the code is not in the order of its " +
                "assembly. Twice the lower half of a number, kept in a variable of its own, avoids it."), true);
    }

    /// <summary>
    /// <paramref name="text"/>, the assembly clang makes of <paramref name="source"/>, with its shifts of an undefined half
    /// (<see cref="AvrRotates"/>), its additions (<see cref="AvrCarries"/>) and the instructions the chip does not have
    /// (<see cref="AvrOperands"/>) put right, and whether there were any.
    /// </summary>
    private static async Task<(string Text, bool IsChanged)> PutRight(string clang, IReadOnlyList<string> flags, string source,
        string text, string assembly, string folder)
    {
        (text, var isChanged) = await WithRotates(clang, flags, source, text, folder).ConfigureAwait(false);
        var isCarriedWrong = AvrCarries.Repair(text, out var right, out var method);
        isChanged |= isCarriedWrong;
        if (isCarriedWrong && right is null)
        {
            IReadOnlyList<string> unshared = [.. flags, .. AvrCarries.WithoutTailMerging];
            text = await WriteAssembly(clang, unshared, source, assembly, folder).ConfigureAwait(false);
            (text, _) = await WithRotates(clang, unshared, source, text, folder).ConfigureAwait(false);
            right = !AvrCarries.Repair(text, out right, out method) ? text
                : right ?? throw new ChipSharpException($"LLVM's code for the AVR adds two numbers of 32 or 64 bits with the wrong " +
                    $"carry in {method} ('{source}'), a fault of its AVR code generator that ChipSharp cannot put right here. A " +
                    "method of its own for the sum, or its result in a variable of its own before a part of it is used, avoids it.");
        }

        text = right ?? text;
        if (AvrOperands.Repair(text, out right, out var line, out method))
        {
            text = right ?? throw new ChipSharpException($"LLVM's code for the AVR has an instruction in {method} ('{source}') that " +
                $"the chip does not have, '{line}', a fault of its AVR code generator that ChipSharp cannot put right here. It " +
                "happens in methods with many variables: the same work in two smaller methods avoids it.");
            isChanged = true;
        }

        return (text, isChanged);
    }

    /// <summary>Makes <paramref name="target"/> from the assembly <paramref name="text"/>, written as <paramref name="assembly"/>.</summary>
    private static async Task Assemble(string clang, IReadOnlyList<string> flags, string text, string assembly, string target,
        string folder)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, assembly), AvrProducts.ForAssembler(text)).ConfigureAwait(false);
        await RunAsync(clang, [.. flags, "-c", assembly, "-o", target], folder).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes kernel32.lib and the like from the target's "link.imports" (or takes them from the build cache); returns
    /// their file names.
    /// </summary>
    private List<string> MakeImportLibraries(HostSettings settings, string clang, string folder)
    {
        var libraries = new List<string>();
        if (settings.Imports.Count == 0)
        {
            return libraries;
        }

        var dlltool = _tools.Dlltool(clang);
        foreach (var import in settings.Imports)
        {
            var stem = Path.GetFileNameWithoutExtension(import.Dll);
            var definition = new StringBuilder()
                .Append("LIBRARY ").Append(import.Dll).Append('\n')
                .Append("EXPORTS\n");
            foreach (var function in import.Functions)
            {
                definition.Append("  ").Append(function).Append('\n');
            }

            File.WriteAllText(Path.Combine(folder, stem + ".def"), definition.ToString());
            string[] arguments = ["-d", stem + ".def", "-l", stem + ".lib", "-m", settings.Machine!];
            Task Make() => RunAsync(dlltool, arguments, folder);
            var library = Path.Combine(folder, stem + ".lib");
            if (_cache is null)
            {
                Run(dlltool, arguments, folder);
            }
            else if (Task.Run(() => _cache.GetAsync(ObjectCache.Key(dlltool, ".lib", [.. arguments, definition.ToString()]),
                library, Make)).GetAwaiter().GetResult() is var cached && cached != library)
            {
                // the import library is one of the files the program is built from, next to the others
                File.Copy(cached, library, overwrite: true);
            }

            libraries.Add(stem + ".lib");
        }

        return libraries;
    }

    /// <summary>Runs a tool in <paramref name="folder"/>; a failure reports the command and the tool's output.</summary>
    private static void Run(string tool, IReadOnlyList<string> arguments, string folder) =>
        Task.Run(() => RunAsync(tool, arguments, folder)).GetAwaiter().GetResult();

    /// <summary>Runs a tool in <paramref name="folder"/>; a failure reports the command and the tool's output.</summary>
    private static async Task<string> RunAsync(string tool, IReadOnlyList<string> arguments, string folder)
    {
        var start = new ProcessStartInfo(tool)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var toolName = Path.GetFileNameWithoutExtension(tool);
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new ChipSharpException(
                $"Could not start {toolName}: {e.Message}\n  in '{folder}':\n  {CommandLine(tool, arguments)}", e);
        }

        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        var messages = (await output.ConfigureAwait(false) + await errors.ConfigureAwait(false)).Trim();

        if (process.ExitCode != 0)
        {
            throw new ChipSharpException(
                $"{toolName} failed (exit code {process.ExitCode}) in '{folder}':\n" +
                $"  {CommandLine(tool, arguments)}\n{messages}");
        }

        return messages;
    }

    private static string CommandLine(string tool, IEnumerable<string> arguments) =>
        string.Join(' ', arguments.Prepend(tool).Select(a => a.Length == 0 || a.Contains(' ') ? $"\"{a}\"" : a));
}
