using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// chipsharp setup and setup --check: which tools are found (a stand-in locator here), which are installed, what the
/// lines say and the exit code (on the Uno with --with-fallback: its own flasher is ChipSharp's, avr-serial, and avrdude
/// its fallback, the outside tool these install and find); the drivers' hints with what Windows' driver packages say (a folder of oem*.inf files
/// here); and the real command: its usage errors, an http URL refused, --check through --tools-dir and --manifest.
/// </summary>
public sealed class SetupCommandTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly SetupScratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public void Check_says_where_each_tool_is_what_is_missing_how_much_it_downloads_and_exits_1()
    {
        var (request, locator, drivers) = Uno(found: new() { ["zig"] = @"D:\Tools\zig\zig.exe" });
        var output = new StringWriter();

        var exitCode = ChipSharpSetup.Check(request, locator, drivers, output);

        Assert.Equal(1, exitCode);
        var size = request.Manifest["avrdude"].Download!.Size!.Value;
        Assert.Equal([
            $"Tools for uno (build, fallback), the tools folder {_scratch.Root}:",
            @"  zig          build    found    D:\Tools\zig\zig.exe",
            "  avrdude      fallback missing  avrdude was not found (looked on the PATH and in the Arduino IDE's folders ('C:\\x'), and in 'y').",
            "  (--with-emulators adds arduino-avr-core: what the repository's simulators and emulators run on)",
            "Drivers, which chipsharp setup does not install:",
            "  CH340 USB-serial of a clone, USB 1a86:7523: WCH's driver, which Windows Update installs",
            $"    a driver is installed ({Path.Combine(_scratch.Folder, "inf", "oem7.inf")})",
            $"1 tool is missing: chipsharp setup -t uno installs it, downloading {size} bytes (avrdude {size} bytes).",
        ], Lines(output));
    }

    [Fact]
    public void Check_without_with_fallback_leaves_the_Unos_avrdude_out_with_a_line_that_says_what_it_adds()
    {
        var (request, locator, drivers) = Uno(found: new() { ["zig"] = @"D:\Tools\zig\zig.exe" }, withFallback: false);
        var output = new StringWriter();

        Assert.Equal(0, ChipSharpSetup.Check(request, locator, drivers, output));

        var lines = Lines(output);
        Assert.Equal($"Tools for uno (build), the tools folder {_scratch.Root}:", lines[0]);
        Assert.Equal(@"  zig          build    found    D:\Tools\zig\zig.exe", lines[1]);
        Assert.Equal("  (--with-fallback adds avrdude: what chipsharp flash --flasher avrdude runs in place of the board's own " +
            "flasher)", lines[2]);
        Assert.DoesNotContain(lines, line => line.StartsWith("  avrdude ", StringComparison.Ordinal));
        Assert.Equal("Every tool uno needs is here.", lines[^1]);
    }

    [Fact]
    public void Check_with_every_tool_found_exits_0_and_names_the_tools_folders_and_the_variables()
    {
        var zig = SetupScratch.Installed(_scratch.Root, "zig", "0.17.1", "zig.exe");
        var (request, locator, drivers) = Uno(found: new() { ["zig"] = zig, ["avrdude"] = @"C:\avrdude\avrdude.exe" },
            environment: name => name == "CHIPSHARP_AVRDUDE" ? @"C:\avrdude" : null);
        var output = new StringWriter();

        Assert.Equal(0, ChipSharpSetup.Check(request, locator, new DriverCheck(Path.Combine(_scratch.Folder, "no-inf")), output));

        var lines = Lines(output);
        Assert.Contains($"  zig          build    found    {zig} (chipsharp setup's, 0.17.1)", lines);
        Assert.Contains(@"  avrdude      fallback found    C:\avrdude\avrdude.exe (CHIPSHARP_AVRDUDE)", lines);
        Assert.Equal("Every tool uno needs is here.", lines[^1]);
        Assert.DoesNotContain(lines, line => line.StartsWith("    ", StringComparison.Ordinal)); // no INF folder: no driver line
    }

    [Fact]
    public async Task Setup_installs_what_is_missing_leaves_what_is_found_and_a_second_run_finds_it_installed()
    {
        var (request, locator, drivers) = Uno(found: new() { ["zig"] = @"D:\Tools\zig\zig.exe" });
        var output = new StringWriter();

        Assert.Equal(0, await ChipSharpSetup.InstallAsync(request, locator, drivers, _scratch.Source, output));

        var avrdude = Path.Combine(_scratch.Root, "avrdude-8.3", "avrdude.exe");
        Assert.True(File.Exists(avrdude));
        var lines = Lines(output);
        Assert.Equal($"Setting up uno (build, fallback) in {_scratch.Root}", lines[0]);
        Assert.Equal(@"  zig          found: D:\Tools\zig\zig.exe", lines[1]);
        Assert.StartsWith("  to download: ", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("  avrdude 8.3: downloading https://downloads.test/avrdude.zip", lines[3], StringComparison.Ordinal);
        Assert.Contains($"  avrdude 8.3: installed in {Path.GetDirectoryName(avrdude)}", lines);
        Assert.Equal("Uno is set up: chipsharp setup -t uno --check says where each tool is.", lines[^1]);

        // a second run downloads nothing
        var again = new StringWriter();
        Assert.Equal(0, await ChipSharpSetup.InstallAsync(request, locator, drivers, _scratch.Source, again));
        Assert.Single(_scratch.Source.Opened);
        Assert.Contains($"  avrdude      installed already: {avrdude}", Lines(again));
    }

    [Fact]
    public async Task A_tool_installed_that_ChipSharp_still_does_not_find_is_a_note_and_exit_code_1()
    {
        var (request, locator, drivers) = Uno(found: new() { ["zig"] = @"D:\Tools\zig\zig.exe" }, findsInstalled: false);
        var output = new StringWriter();

        // a CHIPSHARP_AVRDUDE set to a missing file wins over the tools folder
        Assert.Equal(1, await ChipSharpSetup.InstallAsync(request, locator, drivers, _scratch.Source, output));

        Assert.Contains($"  note: avrdude is installed in {Path.Combine(_scratch.Root, "avrdude-8.3")}, but ChipSharp does not find it: " +
            "avrdude was not found (looked on the PATH and in the Arduino IDE's folders ('C:\\x'), and in 'y').", Lines(output));
        Assert.Equal("Uno is not set up: see the notes above.", Lines(output)[^1]);
    }

    [Fact]
    public void A_board_that_needs_a_tool_the_list_does_not_have_is_an_error()
    {
        var (request, locator, drivers) = Uno(found: new());
        var lacking = new SetupRequest
        {
            What = "uno", Command = "chipsharp setup -t uno", Targets = request.Targets, ToolsRoot = _scratch.Root,
            Manifest = _scratch.Manifest(("zig", SetupScratch.Tool("Zig", "0.17.1", "zig.exe", null))), WithFallback = true,
        };

        Assert.Equal($"Target 'uno' needs the tool 'avrdude' (its \"tools\"), which {lacking.Manifest.Source} does not list.",
            Assert.Throws<ChipSharpException>(() => ChipSharpSetup.Check(lacking, locator, drivers, new StringWriter())).Message);
    }

    [Fact]
    public void The_driver_check_reads_the_installed_driver_packages_for_a_hints_USB_id()
    {
        var infs = Directory.CreateDirectory(Path.Combine(_scratch.Folder, "inf")).FullName;
        File.WriteAllText(Path.Combine(infs, "oem3.inf"), "[Devices]\r\n%Name% = Install, USB\\VID_0483&PID_3748\r\n");
        var check = new DriverCheck(infs);

        Assert.Equal($"a driver is installed ({Path.Combine(infs, "oem3.inf")})", check.Check("ST-LINK V2, USB 0483:3748: ..."));
        Assert.Equal("no driver for USB 1a86:8010 is installed yet", check.Check("WCH-LinkE, USB 1a86:8010: ..."));
        Assert.Null(check.Check("a driver without a USB id"));
    }

    [Fact]
    public async Task Chipsharp_setup_needs_a_board_or_all_but_not_both()
    {
        Assert.Equal((1, "error: chipsharp setup needs the board to set up, with -t (e.g. -t uno), or --all for every board's " +
            "tools (chipsharp targets list names the boards)."), await Error("setup"));
        Assert.Equal((1, "error: chipsharp setup takes the board (-t) or --all, not both."), await Error("setup", "-t", "uno", "--all"));
        Assert.Equal((1, "error: --tools-dir needs a value."), await Error("setup", "-t", "uno", "--tools-dir"));
        var (exitCode, error) = await Error("setup", "-t", "uno", "--manifest", Path.Combine(_scratch.Folder, "none.json"), "--check");
        Assert.Equal(1, exitCode);
        Assert.StartsWith($"error: The list of the tools chipsharp setup installs, '{Path.Combine(_scratch.Folder, "none.json")}', " +
            "cannot be read", error);
    }

    [Fact]
    public async Task Chipsharp_setup_refuses_a_download_that_is_not_https()
    {
        var manifest = Path.Combine(_scratch.Folder, "http.json");
        File.WriteAllText(manifest, new JsonObject
        {
            ["tools"] = new JsonObject
            {
                ["fake-tool"] = SetupScratch.Tool("A fake tool", "1.0", "fake-tool.exe", new JsonObject
                {
                    ["url"] = "http://downloads.test/fake-tool.zip", ["sha256"] = new string('0', 64), ["archive"] = "zip",
                }, "CHIPSHARP_FAKE_TOOL"),
            },
        }.ToJsonString());

        var (exitCode, printed, error) = await Run("setup", "-t", "fake-board", "--manifest", manifest);

        Assert.Equal(1, exitCode);
        Assert.Contains("Setting up fake-board (build, flash) in ", printed);
        Assert.Equal("error: 'http://downloads.test/fake-tool.zip' is not an https URL: chipsharp setup downloads over https only.",
            error.TrimEnd());
        Assert.False(Directory.Exists(Path.Combine(_scratch.Root, "fake-tool-1.0")));
    }

    [Fact]
    public async Task Chipsharp_setup_check_says_missing_then_found_in_the_tools_folder()
    {
        var manifest = Path.Combine(_scratch.Folder, "fake.json");
        File.WriteAllText(manifest, new JsonObject
        {
            ["tools"] = new JsonObject
            {
                ["fake-tool"] = SetupScratch.Tool("A fake tool", "1.0", "fake-tool.exe", null, "CHIPSHARP_FAKE_TOOL"),
            },
        }.ToJsonString());

        var (exitCode, printed, _) = await Run("setup", "-t", "fake-board", "--check", "--manifest", manifest);

        Assert.Equal(1, exitCode);
        Assert.Contains($"Tools for fake-board (build, flash), the tools folder {_scratch.Root}:", printed);
        Assert.Contains("  fake-tool    flash    missing  A fake tool was not found (CHIPSHARP_FAKE_TOOL is not set; looked for " +
            $"fake-tool.exe on the PATH and in '{Path.Combine(_scratch.Root, "fake-tool-*")}' (chipsharp setup's)).", printed);
        Assert.Contains($"1 tool is missing: chipsharp setup -t fake-board --tools-dir {ChipSharpCli.Quoted(_scratch.Root)} installs it, " +
            "downloading them (fake-tool).", printed);

        var program = SetupScratch.Installed(_scratch.Root, "fake-tool", "1.0", "fake-tool.exe");
        (exitCode, printed, _) = await Run("setup", "-t", "fake-board", "--check", "--manifest", manifest);

        Assert.Equal(0, exitCode);
        Assert.Contains($"  fake-tool    flash    found    {program} (chipsharp setup's, 1.0)", printed);
        Assert.Contains("Every tool fake-board needs is here.", printed);
    }

    /// <summary>
    /// The shipped Uno with a list of zig and avrdude (avrdude a zip served here), the locator finding <paramref name="found"/>;
    /// with --with-fallback unless said, so that avrdude, the Uno's fallback, is one of its tools.
    /// </summary>
    private (SetupRequest Request, FakeLocator Locator, DriverCheck Drivers) Uno(Dictionary<string, string> found,
        Func<string, string?>? environment = null, bool findsInstalled = true, bool withFallback = true)
    {
        var avrdude = _scratch.Zip("avrdude.zip", ("avrdude.exe", "avrdude"), ("avrdude.conf", "conf"));
        var manifest = _scratch.Manifest(
            ("zig", SetupScratch.Tool("Zig", "0.17.1", "zig.exe", null, "CHIPSHARP_ZIG")),
            ("avrdude", SetupScratch.Tool("avrdude", "8.3", "avrdude.exe", _scratch.Download(avrdude, "zip"), "CHIPSHARP_AVRDUDE")),
            ("arduino-avr-core",
                SetupScratch.Tool("Arduino's AVR core", "1.8.8", "bootloaders/optiboot/optiboot_atmega328.hex", null)));
        var infs = Directory.CreateDirectory(Path.Combine(_scratch.Folder, "inf")).FullName;
        File.WriteAllText(Path.Combine(infs, "oem7.inf"), "USB\\VID_1A86&PID_7523");
        var request = new SetupRequest
        {
            What = "uno", Command = "chipsharp setup -t uno", Targets = [Shipped.Load("uno")], Manifest = manifest,
            ToolsRoot = _scratch.Root, Environment = environment ?? (_ => null), WithFallback = withFallback,
        };
        return (request, new FakeLocator(found, findsInstalled ? _scratch.Root : null), new DriverCheck(infs));
    }

    /// <summary>Runs chipsharp with a test board that flashes with "fake-tool", the tools in this test's folder, nothing on the PATH.</summary>
    private Task<(int ExitCode, string Output, string Error)> Run(params string[] arguments)
    {
        var targets = TargetFiles.WithShipped(Path.Combine(_scratch.Folder, "targets"),
            ("fake-board", """{ "inherits": "pico", "tools": { "build": [], "flash": ["fake-tool"], "emulate": [] } }"""));
        var empty = Directory.CreateDirectory(Path.Combine(_scratch.Folder, "empty")).FullName;
        return ChipSharpCli.RunWithAsync(_scratch.Folder, new Dictionary<string, string>
        {
            ["PATH"] = empty, ["CHIPSHARP_FAKE_TOOL"] = "", ["CHIPSHARP_TOOLS"] = "",
        }, [.. arguments, "--targets", targets, "--tools-dir", _scratch.Root]);
    }

    private static async Task<(int ExitCode, string Error)> Error(params string[] arguments)
    {
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync(arguments);
        Assert.Equal("", printed);
        return (exitCode, error.TrimEnd());
    }

    private static List<string> Lines(StringWriter output) =>
        [.. output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>
    /// A locator that finds the tools given, and those installed in <paramref name="root"/> (as the finders look there last);
    /// any other is missing, as avrdude says it is.
    /// </summary>
    private sealed class FakeLocator(Dictionary<string, string> found, string? root) : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) => found.TryGetValue(entry.Id, out var path)
            ? path
            : root is not null && InstalledTools.FindIn(root, entry.Id) is { } installed
                ? installed.Program
                : throw new ChipSharpException($"{entry.Id} was not found (looked on the PATH and in the Arduino IDE's folders " +
                "('C:\\x'), and in 'y'). And the advice, which --check leaves out.");
    }
}
