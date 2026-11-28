using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Runner;

/// <summary>
/// tools/test.ps1 -Changed maps changed files to the tests they need by tools/test-map.json (its -Explain says how, and
/// runs nothing): a chip's runtime runs that chip's tests everywhere, what every program goes through runs every test,
/// a document runs only the smoke tests; and every project, example, target, chip, sample and tool has a rule of its own.
/// </summary>
public sealed class TestMapTests
{
    private static readonly TestMap Map = TestMap.Load();

    [Fact]
    public async Task A_chips_runtime_runs_that_chips_tests_and_the_smoke_tests()
    {
        var (files, filter) = await TestScript.ExplainAsync("src/ChipSharp.Runtime.Esp32c5/esp32c5.c");

        Assert.Equal(["esp32c5"], files["src/ChipSharp.Runtime.Esp32c5/esp32c5.c"].Texts);
        Assert.Equal(string.Join('|', [.. Map.Smoke, "esp32c5"]), filter);
    }

    [Fact]
    public async Task The_C_code_generator_runs_the_C_backend_the_SDCC_chips_and_the_PC_through_C()
    {
        var (files, _) = await TestScript.ExplainAsync("src/ChipSharp.Backend.C/CCodeGenerator.cs");

        Assert.Equal(["cbackend:", "sdcc", "padauk", "pfs154", "stm8", "host-c"], files["src/ChipSharp.Backend.C/CCodeGenerator.cs"].Texts);
    }

    [Theory]
    [InlineData("src/ChipSharp.Frontend/Il/IlReader.cs")]
    [InlineData("src/ChipSharp.Ir/Tir.cs")]
    [InlineData("src/ChipSharp.Abstractions/Target.cs")]
    [InlineData("src/ChipSharp.Runtime.Shared/print.c")]
    [InlineData("tests/ChipSharp.Tests/Support/Scratch.cs")]
    [InlineData("targets/board/host.json")]
    public async Task What_every_program_goes_through_runs_every_test(string file)
    {
        var (files, filter) = await TestScript.ExplainAsync(file, "README.md");

        Assert.Equal((null, true), files[file]);
        Assert.Null(filter);
    }

    [Fact]
    public async Task A_document_runs_only_the_smoke_tests()
    {
        var (files, filter) = await TestScript.ExplainAsync("README.md", "THIRD-PARTY-NOTICES.txt");

        Assert.Equal([], files["README.md"].Texts);
        Assert.Equal(string.Join('|', Map.Smoke), filter);
    }

    [Fact]
    public async Task A_file_no_rule_knows_runs_every_test()
    {
        var (files, filter) = await TestScript.ExplainAsync("somewhere/new.txt");

        Assert.Equal((null, false), files["somewhere/new.txt"]);
        Assert.Null(filter);
    }

    [Theory]
    [InlineData("examples/pico-clock/Program.cs", "ClockExampleTests")]
    [InlineData("examples/esp32c5-blink/README.md", "Esp32c5ExampleTests")]
    [InlineData("targets/chip/esp32c5.json", "esp32c5")]
    [InlineData("targets/board/uno.json", "uno")]
    [InlineData("chips/ch32v003.json", "ch32v003")]
    [InlineData("samples/Square.cs", "\"Square\"")]
    [InlineData("tools/avr-sim/run.mjs", "avr")]
    public async Task A_file_runs_the_tests_its_rule_names(string file, string text)
    {
        var (files, _) = await TestScript.ExplainAsync(file);

        Assert.Contains(text, files[file].Texts ?? []);
    }

    // the group without its colon: "tir:" here would keep this test in a run of the tir group
    [Theory]
    [InlineData("tests/ChipSharp.Tests/Tir/TirBuilderTests.cs", "tir")]
    [InlineData("tools/test-map.json", "runner")]
    [InlineData("tests/ChipSharp.Tests/Support/Runner/RunReport.cs", "runner")]
    public async Task A_file_of_a_group_runs_that_group(string file, string group)
    {
        var (files, _) = await TestScript.ExplainAsync(file);

        Assert.Contains(group + ":", files[file].Texts ?? []);
    }

    [Fact]
    public async Task A_test_helper_runs_the_groups_that_use_it_too()
    {
        // HostRun (the PC's programs, and .NET's) is the Lowering group's and the backend suite's, among others
        var (files, _) = await TestScript.ExplainAsync("tests/ChipSharp.Tests/Lowering/HostRun.cs");

        Assert.Contains("lowering:", files["tests/ChipSharp.Tests/Lowering/HostRun.cs"].Texts!);
        Assert.Contains("backends:", files["tests/ChipSharp.Tests/Lowering/HostRun.cs"].Texts!);
    }

    [Fact]
    public async Task Every_project_example_target_chip_sample_tool_and_test_folder_has_a_rule()
    {
        var root = Repository.Root;
        string Relative(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
        string[] files =
        [
            .. Directory.GetDirectories(Path.Combine(root, "src")).Select(folder => Relative(folder) + "/File.cs"),
            .. Directory.GetDirectories(Path.Combine(root, "examples")).Select(folder => Relative(folder) + "/Program.cs"),
            .. Directory.GetFiles(Path.Combine(root, "targets"), "*.json", SearchOption.AllDirectories).Select(Relative),
            .. Directory.GetFiles(Path.Combine(root, "chips"), "*", SearchOption.AllDirectories).Select(Relative),
            .. Directory.GetFiles(Path.Combine(root, "samples")).Select(Relative),
            .. Directory.GetFiles(Path.Combine(root, "tools")).Select(Relative),
            .. Directory.GetDirectories(Path.Combine(root, "tools")).Select(folder => Relative(folder) + "/run.mjs"),
            .. Directory.GetDirectories(Path.Combine(root, "tests", "ChipSharp.Tests"))
                .Where(folder => Path.GetFileName(folder) is not ("bin" or "obj"))
                .Select(folder => Relative(folder) + "/File.cs"),
            .. Directory.GetFiles(Path.Combine(root, "tests", "ChipSharp.Tests")).Select(Relative),
            .. Directory.GetFiles(root).Where(file => Path.GetFileName(file) != ".git").Select(Relative),
        ];

        var (mapped, _) = await TestScript.ExplainAsync(files);

        var unmapped = files.Where(file => !mapped[file].Matched).ToList();
        Assert.True(unmapped.Count == 0, "no rule of tools/test-map.json for: " + string.Join(", ", unmapped));
    }
}
