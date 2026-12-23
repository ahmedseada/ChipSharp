using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// chipsharp setup and what a program that uses Wifi builds with (ESP-IDF and its tools: src/ChipSharp.Abstractions/
/// EspIdfBuild.cs), behind <c>--with-wifi</c> (the coordinator's decision of 2026-12-20): the S3 boards' "tools.wifi";
/// <c>--check</c> without the flag as before with one line that says what it would add, and with it the five tools'
/// lines; the portable Python installed with its packages (pip a stand-in) or not at all; the shipped list's entries
/// (the hashes and sizes ESP-IDF's own tools.json publishes, the package list pinned by SHA-256). The locator, the
/// downloads and pip are stand-ins: nothing is downloaded or installed.
/// </summary>
public sealed class EspIdfSetupTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    // (esptool too: the ESP-IDF build runs it, elf2image, so --with-wifi installs it though the boards flash with esp-rom)
    private static readonly string[] WifiTools = ["esp-idf", "xtensa-esp-elf", "cmake", "ninja", "esp-idf-python", "esptool"];

    private readonly SetupScratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public void The_S3_boards_list_the_Wi_Fi_build_tools_which_only_with_wifi_installs()
    {
        var tools = TargetTools.Read(Shipped.Load("esp32s3-devkitc"));

        Assert.Equal(WifiTools, tools.Wifi);
        // esptool is the S3's fallback (its flasher is esp-rom, ChipSharp's own) and one of the Wi-Fi build's tools: with
        // --with-fallback or --with-wifi
        Assert.Equal(["esp-clang"], tools.Needed(withEmulators: false));
        Assert.Equal(["esp-clang", "esptool"], tools.Needed(withEmulators: false, withWifi: false, withFallback: true));
        Assert.Equal(["esp-clang", .. WifiTools], tools.Needed(withEmulators: false, withWifi: true));
        Assert.Equal(["esp-clang", .. WifiTools], tools.Needed(withEmulators: false, withWifi: true, withFallback: true));
        Assert.Equal(["wifi", "build", "wifi"], new[] { "cmake", "esp-clang", "esptool" }.Select(tools.Use));
        Assert.Equal(WifiTools, TargetTools.Read(Shipped.Load("esp32s3-n16r8")).Wifi);
        Assert.Equal(WifiTools, TargetTools.Read(Shipped.Load("esp32-devkitc")).Wifi);
        Assert.Equal(WifiTools, TargetTools.Read(Shipped.Load("esp32-cam")).Wifi);
        // the RISC-V chips' list since Wi-Fi wave 2's D2, with their GCC: EspIdfRiscvSetupTests
        Assert.Contains("riscv32-esp-elf", TargetTools.Read(Shipped.Load("esp32c3-supermini")).Wifi);
    }

    [Fact]
    public void Check_without_with_wifi_is_as_before_with_a_line_that_says_what_it_adds_and_how_much()
    {
        var request = Request(withWifi: false);
        var output = new StringWriter();

        Assert.Equal(0, ChipSharpSetup.Check(request, Locator(), new DriverCheck(Path.Combine(_scratch.Folder, "no-inf")), output));

        var lines = Lines(output);
        Assert.Equal($"Tools for esp32s3-devkitc (build), the tools folder {_scratch.Root}:", lines[0]);
        Assert.Equal(@"  esp-clang    build    found    D:\Tools\esp-clang\esp-clang\bin\clang.exe", lines[1]);
        Assert.Equal("  (--with-fallback adds esptool: what chipsharp flash --flasher esptool runs in place of the board's own " +
            "flasher)", lines[2]);
        var size = WifiTools.Sum(id => request.Manifest[id].Download!.TotalSize!.Value) + request.Manifest["esp-idf-python"].PackagesSize!.Value;
        Assert.Contains($"  (--with-wifi adds esp-idf, xtensa-esp-elf, cmake, ninja, esp-idf-python, esptool: what a program that " +
            $"uses Wifi, Ble, EspNow, ThreadNetwork, Zigbee or Ethernet builds with, {Sizes.Text(size)} to download)", lines);
        Assert.Equal("Every tool esp32s3-devkitc needs is here.", lines[^1]);
    }

    [Fact]
    public void Check_with_wifi_lists_the_five_tools_where_the_build_finds_them_and_what_the_missing_ones_download()
    {
        var request = Request(withWifi: true);
        var output = new StringWriter();

        Assert.Equal(1, ChipSharpSetup.Check(request, Locator(), new DriverCheck(Path.Combine(_scratch.Folder, "no-inf")), output));

        var lines = Lines(output);
        Assert.Equal($"Tools for esp32s3-devkitc (build, wifi), the tools folder {_scratch.Root}:", lines[0]);
        Assert.Equal(
            [
                @"  esp-clang      build    found    D:\Tools\esp-clang\esp-clang\bin\clang.exe",
                @"  esp-idf        wifi     found    D:\Tools\esp-idf\esp-idf-v6.1.1",
                @"  xtensa-esp-elf wifi     found    D:\Tools\esp-idf\tools\tools\xtensa-esp-elf\esp-15.2.0_20251204\xtensa-esp-elf\bin\xtensa-esp32s3-elf-gcc.exe",
                "  cmake          wifi     missing  cmake was not found.",
                "  ninja          wifi     missing  ninja was not found.",
                "  esp-idf-python wifi     missing  esp-idf-python was not found.",
            ],
            lines[1..7]);
        // esptool, which the ESP-IDF build runs, with the Wi-Fi build's tools; not offered again as the fallback
        Assert.Equal(@"  esptool        wifi     found    D:\Tools\esptool\Scripts\esptool.exe", lines[7]);
        Assert.DoesNotContain(lines, line => line.Contains("--with-fallback adds", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("--with-wifi adds", StringComparison.Ordinal));
        var python = request.Manifest["esp-idf-python"].Download!.TotalSize!.Value + request.Manifest["esp-idf-python"].PackagesSize!.Value;
        Assert.StartsWith("3 tools are missing: chipsharp setup -t esp32s3-devkitc --with-wifi installs them, downloading ", lines[^1]);
        Assert.EndsWith($"esp-idf-python {Sizes.Text(python)}).", lines[^1]);
    }

    [Fact]
    public async Task The_Python_is_installed_with_its_packages_and_not_at_all_when_they_fail()
    {
        var manifest = Manifest();
        var packages = new FakePackages();
        var lines = new List<string>();
        var installer = new ToolInstaller(_scratch.Root, manifest, _scratch.Source) { Line = lines.Add, Packages = packages };

        var python = await installer.InstallAsync(manifest["esp-idf-python"]);

        var folder = Path.Combine(_scratch.Root, "esp-idf-python-3.12.16-1");
        Assert.Equal((Path.Combine(folder, "python.exe"), folder), (python.Program, python.Folder));
        Assert.Equal([(Path.Combine(folder, "python.exe"), Path.Combine(_scratch.Folder, "esp-idf-python.txt"))], packages.Calls);
        Assert.Contains("esp-idf-python 3.12.16-1: installing the packages esp-idf-python.txt pins, each by its SHA-256", lines);
        Assert.NotNull(installer.Installed(manifest["esp-idf-python"]));

        // pip fails: nothing is left installed, and the error is pip's
        var other = Path.Combine(_scratch.Folder, "other");
        var failing = new ToolInstaller(other, manifest, _scratch.Source) { Packages = new FakePackages { Fails = true } };
        Assert.Equal("pip says no", (await Assert.ThrowsAsync<ChipSharpException>(() => failing.InstallAsync(manifest["esp-idf-python"]))).Message);
        Assert.Null(failing.Installed(manifest["esp-idf-python"]));
        Assert.False(Directory.Exists(Path.Combine(other, "esp-idf-python-3.12.16-1")));
    }

    [Fact]
    public void Pip_installs_the_list_by_its_hashes_alone_isolated()
    {
        Assert.Equal(["-I", "-m", "pip", "install", "--require-hashes", "--no-deps", "--only-binary=:all:", "--disable-pip-version-check",
            "--no-warn-script-location", "--no-input", "-r", @"C:\setup\esp-idf-python.txt"], PipPackages.Arguments(@"C:\setup\esp-idf-python.txt"));
    }

    /// <summary>
    /// The shipped list: the five tools; ESP-IDF's release zip and the three downloads ESP-IDF v6.1.1's own tools/tools.json
    /// publishes for win64 (checked against that file where ESP-IDF is on this PC); the portable Python with its package list,
    /// every line of which pins a version and a SHA-256, their wheels' bytes "packagesSize".
    /// </summary>
    [Fact]
    public void The_shipped_list_has_the_five_tools_with_ESP_IDFs_published_downloads_and_a_pinned_package_list()
    {
        var manifest = ToolManifest.Load(ToolManifest.DefaultPath(AppContext.BaseDirectory));

        var idf = manifest["esp-idf"];
        Assert.Equal(("6.1.1", "tools/idf.py", "CHIPSHARP_ESP_IDF"), (idf.Version, idf.Exe, idf.Variable));
        Assert.Equal(("https://github.com/espressif/esp-idf/releases/download/v6.1.1/esp-idf-v6.1.1.zip",
            "07572e75dd4ea96aea493af1614f3314ea90c5e205259b485d2c809e8d45986d", (long?)327907855L, "esp-idf-v6.1.1"),
            (idf.Download!.Url.ToString(), idf.Download.Sha256, idf.Download.Size, idf.Download.Root));
        var idfTools = Path.Combine(Shipped.Load("esp32s3-devkitc").Setting("espIdf.idf.folder")!, "tools", "tools.json");
        if (File.Exists(idfTools))
        {
            var published = JsonNode.Parse(File.ReadAllText(idfTools))!["tools"]!.AsArray().OfType<JsonObject>().ToList();
            foreach (var id in new[] { "xtensa-esp-elf", "cmake", "ninja" })
            {
                var win64 = published.Single(tool => (string?)tool["name"] == id)["versions"]!.AsArray().OfType<JsonObject>()
                    .Single(version => (string?)version["status"] == "recommended")["win64"]!;
                var entry = manifest[id];
                Assert.Equal(((string?)win64["url"], (string?)win64["sha256"], (long?)win64["size"]),
                    (entry.Download!.Url.OriginalString, entry.Download.Sha256, entry.Download.Size));
            }
        }

        var python = manifest["esp-idf-python"];
        Assert.Equal(("python.exe", "python"), (python.Exe, python.Download!.Root));
        Assert.True(File.Exists(python.Packages), $"{python.Packages} is not there");
        var pins = File.ReadAllLines(python.Packages!).Where(line => line.Length > 0 && !line.StartsWith('#')).ToList();
        Assert.Equal(12, pins.Count);
        // each pinned by its hash; PyYAML, with compiled code, by two: its wheel for Windows and for Linux (L1)
        Assert.All(pins, line => Assert.Matches(new Regex(@"^[A-Za-z0-9_.-]+==[0-9][0-9A-Za-z.]*( --hash=sha256:[0-9a-f]{64})+$"), line));
        Assert.Single(pins, line => line.Split(" --hash=").Length > 2);
        Assert.Contains($"Their wheels are {python.PackagesSize:N0} bytes", File.ReadAllText(python.Packages!), StringComparison.Ordinal);
        Assert.All(WifiTools, id => Assert.False(manifest[id].Optional));
    }

    /// <summary>The DevKitC-1's request, with a list whose five Wi-Fi tools are small stand-ins.</summary>
    private SetupRequest Request(bool withWifi) => new()
    {
        What = "esp32s3-devkitc", Command = "chipsharp setup -t esp32s3-devkitc" + (withWifi ? " --with-wifi" : ""),
        Targets = [Shipped.Load("esp32s3-devkitc")], Manifest = Manifest(), ToolsRoot = _scratch.Root, WithWifi = withWifi,
        Environment = _ => null,
    };

    /// <summary>A list with esp-clang, esptool and the five, each a small zip (the Python a tar.gz) with its program.</summary>
    private ToolManifest Manifest()
    {
        Directory.CreateDirectory(_scratch.Folder);
        File.WriteAllText(Path.Combine(_scratch.Folder, "esp-idf-python.txt"), "click==8.4.2 --hash=sha256:" + new string('0', 64) + "\n");
        JsonObject Zipped(string id, string exe) => _scratch.Download(_scratch.Zip(id + ".zip", (exe, id)), "zip");
        var python = SetupScratch.Tool("Python", "3.12.16-1", "python.exe",
            _scratch.Download(_scratch.TarGz("python.tar.gz", ("python/python.exe", "python")), "tar.gz", "python"));
        python["packages"] = "esp-idf-python.txt";
        python["packagesSize"] = 2528063;
        return _scratch.Manifest(
            ("esp-clang", SetupScratch.Tool("esp-clang", "22.1.4", "bin/clang.exe", null, "CHIPSHARP_ESP_CLANG")),
            ("esptool", SetupScratch.Tool("esptool", "5.7.0", "esptool.exe", Zipped("esptool", "esptool.exe"), "CHIPSHARP_ESPTOOL")),
            ("esp-qemu", SetupScratch.Tool("QEMU", "9.2.2", "bin/qemu-system-xtensa.exe", null)),
            ("esp-idf", SetupScratch.Tool("ESP-IDF", "6.1.1", "tools/idf.py", Zipped("esp-idf", "tools/idf.py"), "CHIPSHARP_ESP_IDF")),
            ("xtensa-esp-elf", SetupScratch.Tool("GCC", "15.2.0_20251204", "bin/xtensa-esp32s3-elf-gcc.exe",
                Zipped("xtensa", "bin/xtensa-esp32s3-elf-gcc.exe"))),
            ("cmake", SetupScratch.Tool("CMake", "4.0.3", "bin/cmake.exe", Zipped("cmake", "bin/cmake.exe"))),
            ("ninja", SetupScratch.Tool("Ninja", "1.12.1", "ninja.exe", Zipped("ninja", "ninja.exe"))),
            ("esp-idf-python", python));
    }

    /// <summary>A locator that finds esp-clang, esptool, ESP-IDF and its GCC where this PC has them, and not the rest.</summary>
    private static StandInLocator Locator() => new(new Dictionary<string, string>
    {
        ["esp-clang"] = @"D:\Tools\esp-clang\esp-clang\bin\clang.exe",
        ["esptool"] = @"D:\Tools\esptool\Scripts\esptool.exe",
        ["esp-idf"] = @"D:\Tools\esp-idf\esp-idf-v6.1.1",
        ["xtensa-esp-elf"] = @"D:\Tools\esp-idf\tools\tools\xtensa-esp-elf\esp-15.2.0_20251204\xtensa-esp-elf\bin\xtensa-esp32s3-elf-gcc.exe",
    });

    private static string[] Lines(StringWriter output) => output.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

    private sealed class StandInLocator(Dictionary<string, string> found) : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) => found.TryGetValue(entry.Id, out var path)
            ? path
            : throw new ChipSharpException($"{entry.Id} was not found. And how to get it, which --check leaves out.");
    }

    private sealed class FakePackages : IPackageInstaller
    {
        public bool Fails { get; init; }

        public List<(string Python, string List)> Calls { get; } = [];

        public Task InstallAsync(string python, string list, CancellationToken cancellationToken)
        {
            Calls.Add((python, list));
            return Fails ? throw new ChipSharpException("pip says no") : Task.CompletedTask;
        }
    }
}
