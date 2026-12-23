using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Runner;

/// <summary>
/// tools/test.ps1 -Changed maps changed files to the tests they need by tools/test-map.json (its -Explain says how, and
/// runs nothing): a chip's runtime runs that chip's tests everywhere, what every program goes through runs every test,
/// a document runs only the smoke tests; and every project, example, target, chip, sample and tool has a rule of its own.
/// The files are explained together, by one run of the script, and each test looks at its own; the class starts with
/// the tests that run long, as Windows PowerShell can take its time to start when the processors are busy.
/// </summary>
[Collection("tools/test-map.json's tests" + RunsLongAttribute.Mark)]
public sealed class TestMapTests
{
    private static readonly TestMap Map = TestMap.Load();

    /// <summary>The files the tests below look at.</summary>
    private static readonly string[] Named =
    [
        "src/ChipSharp.Runtime.Esp32c5/esp32c5.c", "src/ChipSharp.Backend.C/CCodeGenerator.cs", "src/ChipSharp.Frontend/Il/IlReader.cs",
        "src/ChipSharp.Ir/Tir.cs", "src/ChipSharp.Abstractions/Target.cs", "src/ChipSharp.Runtime.Shared/print.c",
        "tests/ChipSharp.Tests/Support/Scratch.cs", "targets/board/host.json", "README.md", "THIRD-PARTY-NOTICES.txt",
        "somewhere/new.txt", "examples/pico-clock/Program.cs", "examples/esp32c5-blink/README.md", "targets/chip/esp32c5.json",
        "targets/board/uno.json", "chips/ch32v003.json", "samples/Square.cs", "tools/avr-sim/run.mjs",
        "tests/ChipSharp.Tests/Tir/TirBuilderTests.cs", "tools/test-map.json", "tests/ChipSharp.Tests/Support/Runner/RunReport.cs",
        "tests/ChipSharp.Tests/Lowering/HostRun.cs", "src/ChipSharp.Simulators/Esp32c5/Esp32c5Ledc.cs",
        "src/ChipSharp.Simulators/Esp32c5/Esp32c5Systimer.cs", "src/ChipSharp.Simulators/Avr/AtmegaChip.cs",
        "tests/scenarios/avr/scenarios.jsonl", "docs/index.md", "docs/targets/uno.md", "docs/targets/board.png",
        "src/ChipSharp.Simulators/Rp2/Rp2040Run.cs", "src/ChipSharp.Simulators/Rp2350/RP2350.cs",
        "tests/scenarios/rp2350/scenarios.jsonl", "tests/scenarios/two-chips/scenarios.jsonl", "tools/rp2040-sim/run.mjs",
        "src/ChipSharp.Simulators/Rp2/TwoChips.cs", "src/ChipSharp.Simulators/Avr/AvrDeviceMode.cs",
    ];

    /// <summary>What test.ps1 -Explain says of those, and of one file of each kind the repository has.</summary>
    private static readonly Lazy<Task<IReadOnlyDictionary<string, (IReadOnlyList<string>? Texts, bool Matched)>>> Explained =
        new(async () => (await TestScript.ExplainAsync([.. Named, .. EveryKind()])).Files);

    private static async Task<(IReadOnlyList<string>? Texts, bool Matched)> Explain(string file) => (await Explained.Value)[file];

    [Fact]
    public async Task A_chips_runtime_runs_that_chips_tests_and_the_smoke_tests()
    {
        var (files, filter) = await TestScript.ExplainAsync("src/ChipSharp.Runtime.Esp32c5/esp32c5.c", "README.md");

        Assert.Equal(["esp32c5", "measurements:"], files["src/ChipSharp.Runtime.Esp32c5/esp32c5.c"].Texts);
        Assert.Equal(string.Join('|', [.. Map.Smoke, "esp32c5", "measurements:"]), filter);
    }

    [Fact]
    public async Task The_C_code_generator_runs_the_C_backend_the_SDCC_chips_and_the_PC_through_C()
    {
        Assert.Equal(["cbackend:", "sdcc", "padauk", "pfs154", "stm8", "host-c", "measurements:"],
            (await Explain("src/ChipSharp.Backend.C/CCodeGenerator.cs")).Texts);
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
        Assert.Equal((null, true), await Explain(file));
    }

    [Fact]
    public async Task A_document_runs_only_the_smoke_tests()
    {
        Assert.Equal([], (await Explain("README.md")).Texts);
        Assert.Equal([], (await Explain("THIRD-PARTY-NOTICES.txt")).Texts);

        // the docs/ tree, its pages and anything else in it (a board's picture)
        Assert.Equal([], (await Explain("docs/index.md")).Texts);
        Assert.Equal([], (await Explain("docs/targets/uno.md")).Texts);
        Assert.Equal([], (await Explain("docs/targets/board.png")).Texts);
    }

    [Fact]
    public async Task A_file_no_rule_knows_runs_every_test()
    {
        Assert.Equal((null, false), await Explain("somewhere/new.txt"));
    }

    [Theory]
    [InlineData("examples/pico-clock/Program.cs", "ClockExampleTests")]
    [InlineData("examples/esp32c5-blink/README.md", "Esp32c5ExampleTests")]
    [InlineData("targets/chip/esp32c5.json", "esp32c5")]
    [InlineData("targets/board/uno.json", "uno")]
    [InlineData("chips/ch32v003.json", "ch32v003")]
    [InlineData("samples/Square.cs", "\"Square\"")]
    [InlineData("src/ChipSharp.Simulators/Avr/AtmegaChip.cs", "AvrScenarioTests")]
    [InlineData("tests/scenarios/avr/scenarios.jsonl", "AvrScenarioTests")]
    [InlineData("src/ChipSharp.Simulators/Rp2/Rp2040Run.cs", "Rp2ScenarioTests")]
    [InlineData("src/ChipSharp.Simulators/Rp2350/RP2350.cs", "rp2350")]
    [InlineData("tests/scenarios/rp2350/scenarios.jsonl", "Rp2ScenarioTests")]
    [InlineData("tests/scenarios/two-chips/scenarios.jsonl", "Rp2ScenarioTests")]
    [InlineData("src/ChipSharp.Simulators/Rp2/TwoChips.cs", "Rp2350DeviceModeTests")]
    [InlineData("src/ChipSharp.Simulators/Avr/AvrDeviceMode.cs", "DeviceModeSimulatorTests")]
    [InlineData("src/ChipSharp.Simulators/Esp32c5/Esp32c5Ledc.cs", "esp32s3-devkitc")]
    [InlineData("src/ChipSharp.Simulators/Esp32c5/Esp32c5Systimer.cs", "Esp32s3StrictPeripheralTests")]
    // wave 7's examples: each folder's own rule, before its board's (the first rule that matches maps a file)
    [InlineData("examples/pico-storage/Program.cs", "PicoStorageExampleTests")]
    [InlineData("examples/pico-servo/Program.cs", "PicoReadmeTests")]
    [InlineData("examples/stm8-storage/Program.cs", "BytecodeEmitterTests")]
    [InlineData("examples/ch32v003-storage/Program.cs", "Ch32v003CoreBoardTests")]
    [InlineData("examples/esp32c5-storage/Program.cs", "LiveExampleTests")]
    [InlineData("examples/esp32c5mini-blink/Program.cs", "Esp32c5MiniBoardTests")]
    [InlineData("examples/esp32-wifi/Program.cs", "EspIdfEsp32ExampleTests")]
    [InlineData("examples/uno-storage/Program.cs", "BytecodeEmitterTests")]
    [InlineData("examples/atmega328p-blink/Program.cs", "Atmega328pBareBoardTests")]
    [InlineData("examples/nucleo-h743zi2-blink/Program.cs", "H743ExampleTests")]
    [InlineData("examples/d1mini-storage/Program.cs", "Esp8266ChipsimTests")]
    public async Task A_file_runs_the_tests_its_rule_names(string file, string text)
    {
        Assert.Contains(text, (await Explain(file)).Texts ?? []);
    }

    // the group without its colon: "tir:" here would keep this test in a run of the tir group
    [Theory]
    [InlineData("tests/ChipSharp.Tests/Tir/TirBuilderTests.cs", "tir")]
    [InlineData("tools/test-map.json", "runner")]
    [InlineData("tests/ChipSharp.Tests/Support/Runner/RunReport.cs", "runner")]
    [InlineData("tools/avr-sim/run.mjs", "measurements")]
    [InlineData("tools/rp2040-sim/run.mjs", "measurements")]
    public async Task A_file_of_a_group_runs_that_group(string file, string group)
    {
        Assert.Contains(group + ":", (await Explain(file)).Texts ?? []);
    }

    [Fact]
    public async Task A_test_helper_runs_the_groups_that_use_it_too()
    {
        // HostRun (the PC's programs, and .NET's) is the Lowering group's and the backend suite's, among others
        var texts = (await Explain("tests/ChipSharp.Tests/Lowering/HostRun.cs")).Texts!;

        Assert.Contains("lowering:", texts);
        Assert.Contains("backends:", texts);
    }

    [Fact]
    public async Task Every_project_example_target_chip_sample_tool_and_test_folder_has_a_rule()
    {
        var files = EveryKind();
        var explained = await Explained.Value;

        var unmapped = files.Where(file => !explained[file].Matched).ToList();
        Assert.True(unmapped.Count == 0, "no rule of tools/test-map.json for: " + string.Join(", ", unmapped));
    }

    /// <summary>A file of each project, example, tool and test folder, and every target, chip, sample and top file.</summary>
    private static string[] EveryKind()
    {
        var root = Repository.Root;
        string Relative(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
        return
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
    }
}
