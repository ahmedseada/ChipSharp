using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Llvm;

/// <summary>
/// A program built with a source tree beside its files (<see cref="SourceLibrary"/>: OpenThread's, for ThreadNetwork on the
/// nRF52840), here a tree of three small files: ChipSharp's own file is linked whole, of the tree only what the program
/// needs; C and C++ are compiled each its way; a changed header of the build compiles them again; and what cannot take a
/// tree says so.
/// </summary>
public sealed class SourceLibraryTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A tree in a folder with a space and an accent in its name, as a user's may have; its header names the function used.c has.</summary>
    private SourceLibrary Tree(string name)
    {
        var folder = Path.Combine(_scratch, "Jörg's tree");
        Directory.CreateDirectory(folder);
        string Write(string file, string text)
        {
            File.WriteAllText(Path.Combine(folder, file), text);
            return Path.Combine(folder, file);
        }

        string[] sources =
        [
            Write("used.c", "#include \"names.h\"\nextern int tree_from_cxx(void);\nint NAME(void) { return FROM_FLAGS + tree_from_cxx(); }\n"),
            Write("cxx.cpp", "template <typename T> static T Twice(T value) { return value + value; }\n" +
                "static_assert(__cplusplus == 201703L);\nextern \"C\" int tree_from_cxx(void) { return Twice(21); }\n"),
            Write("unused.c", "extern int nothing_has_this(void);\nint tree_unused(void) { return nothing_has_this(); }\n"),
        ];
        return new SourceLibrary("tree", "digest", [new GeneratedFile("names.h", $"#define NAME {name}\n")],
            [
                new SourceLibraryPart(["-DFROM_FLAGS=3", "-I."], sources, []),
                new SourceLibraryPart([], [], [new GeneratedFile("tree_own.c",
                    $"extern int {name}(void);\n__attribute__((used, retain)) int tree_own(void) {{ return {name}(); }}\n")]),
            ]);
    }

    [PicoFact]
    public void A_program_links_of_a_tree_what_it_needs_and_a_changed_header_compiles_it_again()
    {
        var assembly = CSharpCompiler.Compile(["ChipSharp.Hardware.Pin.Output(15);"], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Tree");
        IReadOnlyDictionary<string, uint> Symbols(string folder, params SourceLibrary[] trees) =>
            Nrf52840Build.Build(assembly, "Tree", Path.Combine(_scratch, folder), Nrf52840Build.Board, true, trees).File.Symbols;

        var first = Symbols("first", Tree("tree_first"));
        Assert.All((string[])["tree_own", "tree_first", "tree_from_cxx"], name => Assert.Contains(name, first.Keys));
        Assert.DoesNotContain("tree_unused", first.Keys);         // nor is what it calls missing

        var second = Symbols("second", Tree("tree_second"));
        Assert.Contains("tree_second", second.Keys);
        Assert.DoesNotContain("tree_first", second.Keys);

        Assert.DoesNotContain(Symbols("without").Keys, name => name.StartsWith("tree_", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(Path.Combine(_scratch, "without"), "*.rsp"));
        Assert.Single(Directory.GetFiles(Path.Combine(_scratch, "first"), "*.rsp"));
    }

    /// <summary>
    /// The list of a tree's objects is lld's own to read, in UTF-8 with paths in quotes and forward slashes: clang would put it on
    /// lld's command line, which is too long on Windows, and then write one in the PC's code page.
    /// </summary>
    [PicoFact]
    public void The_linker_reads_the_list_of_a_trees_objects_itself()
    {
        var assembly = CSharpCompiler.Compile(["ChipSharp.Hardware.Pin.Output(15);"], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Tree");
        var folder = Path.Combine(_scratch, "Jörg's build");
        var symbols = Nrf52840Build.Build(assembly, "Tree, one", folder, Nrf52840Build.Board, true, [Tree("tree_used")]).File.Symbols;
        Assert.Contains("tree_used", symbols.Keys);

        var list = Path.Combine(folder, "Tree_ one.tree.rsp");       // clang splits what it hands on at a comma
        Assert.NotEqual(0xEF, File.ReadAllBytes(list)[0]);           // no mark at the start
        var lines = File.ReadAllLines(list);
        Assert.Equal(["\"", "--start-lib", "\"", "\"", "\"", "--end-lib"], lines.Select(line => line[0] == '"' ? "\"" : line));
        Assert.All(lines.Where(line => line[0] == '"'), line =>
        {
            Assert.EndsWith(".o\"", line, StringComparison.Ordinal);
            Assert.DoesNotContain('\\', line);
        });
    }

    [Theory]
    [InlineData("host")]
    [InlineData("uno")]
    public void The_PC_and_a_build_with_zig_take_no_tree(string target)
    {
        var code = new GeneratedCode([new GeneratedFile("Tree.ll", "")]) { Libraries = [Tree("tree_used")] };

        var error = Assert.Throws<ChipSharpException>(() =>
            new ClangToolchain(new ClangToolchainOptions
            {
                OutputFolder = Path.Combine(_scratch, "out"), ProgramName = "Tree",
                Driver = target == "uno" ? ClangDriver.Zig : ClangDriver.Clang,
            }).Build(code, Targets.Load(target)));

        Assert.StartsWith($"Target '{target}': a program with tree's sources is built by the toolchain \"clang\" for a chip only.",
            error.Message, StringComparison.Ordinal);
    }
}
