using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// chipsharp setup for a program that uses Wifi on the RISC-V chips, the ESP32-C3, C6 and C5 (Wi-Fi wave 2's piece D2):
/// their "tools.wifi", ESP-IDF's GCC for RISC-V (riscv32-esp-elf) in place of the Xtensa one, and esptool, which the ESP-IDF
/// build runs, and for the C6 Espressif's Zigbee stack; <c>--check</c> without <c>--with-wifi</c> says what the flag adds and that <c>--with-fallback</c> adds
/// esptool, and with it lists the six tools and no longer says <c>--with-fallback</c> adds esptool, which the Wi-Fi list
/// installs already. The locator and the downloads are stand-ins: nothing is downloaded or installed.
/// </summary>
public sealed class EspIdfRiscvSetupTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly string[] WifiTools = ["esp-idf", "riscv32-esp-elf", "cmake", "ninja", "esp-idf-python", "esptool"];

    private readonly SetupScratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c5-mini")]
    public void The_RISC_V_boards_list_the_Wi_Fi_build_tools_with_ESP_IDFs_GCC_for_RISC_V_and_esptool(string board)
    {
        var tools = TargetTools.Read(Shipped.Load(board));
        string[] wifi = [.. WifiTools, .. board == "esp32c6-supermini" ? ["esp-zigbee-lib"] : (string[])[]];

        Assert.Equal(wifi, tools.Wifi);
        Assert.Equal(["llvm"], tools.Build);
        Assert.Equal(["esptool"], tools.Fallback);       // their flasher is esp-rom, ChipSharp's own
        Assert.Equal(["llvm"], tools.Needed(withEmulators: false));
        Assert.Equal(["llvm", .. wifi], tools.Needed(withEmulators: false, withWifi: true));
        Assert.Equal(["llvm", .. wifi], tools.Needed(withEmulators: false, withWifi: true, withFallback: true));
        Assert.Equal(["build", "wifi", "wifi"], new[] { "llvm", "riscv32-esp-elf", "esptool" }.Select(tools.Use));
    }

    [Fact]
    public void Check_without_with_wifi_says_what_it_adds_and_that_with_fallback_adds_esptool()
    {
        var output = new StringWriter();

        Assert.Equal(0, ChipSharpSetup.Check(Request(withWifi: false), Locator(), new DriverCheck(Path.Combine(_scratch.Folder, "no-inf")),
            output));

        var lines = Lines(output);
        Assert.Equal($"Tools for esp32c3-supermini (build), the tools folder {_scratch.Root}:", lines[0]);
        Assert.Contains("  (--with-fallback adds esptool: what chipsharp flash --flasher esptool runs in place of the board's own " +
            "flasher)", lines);
        Assert.StartsWith("  (--with-wifi adds esp-idf, riscv32-esp-elf, cmake, ninja, esp-idf-python, esptool: what a program " +
            "that uses Wifi, Ble, EspNow, ThreadNetwork, Zigbee or Ethernet builds with", Assert.Single(lines, line => line.StartsWith("  (--with-wifi", StringComparison.Ordinal)),
            StringComparison.Ordinal);
        Assert.Equal("Every tool esp32c3-supermini needs is here.", lines[^1]);
    }

    [Fact]
    public void Check_with_wifi_lists_the_six_tools_and_leaves_esptool_out_of_the_fallback_line()
    {
        var output = new StringWriter();

        Assert.Equal(1, ChipSharpSetup.Check(Request(withWifi: true), Locator(), new DriverCheck(Path.Combine(_scratch.Folder, "no-inf")),
            output));

        var lines = Lines(output);
        Assert.Equal($"Tools for esp32c3-supermini (build, wifi), the tools folder {_scratch.Root}:", lines[0]);
        Assert.Equal(
            [
                @"  llvm            build    found    D:\Tools\llvm\bin\clang.exe",
                @"  esp-idf         wifi     found    D:\Tools\esp-idf\esp-idf-v6.1.1",
                @"  riscv32-esp-elf wifi     found    D:\Tools\esp-idf\tools\tools\riscv32-esp-elf\esp-15.2.0_20251204\riscv32-esp-elf\bin\riscv32-esp-elf-gcc.exe",
                "  cmake           wifi     missing  cmake was not found.",
                "  ninja           wifi     missing  ninja was not found.",
                "  esp-idf-python  wifi     missing  esp-idf-python was not found.",
                @"  esptool         wifi     found    D:\Tools\esptool\Scripts\esptool.exe",
            ],
            lines[1..8]);
        // the Wi-Fi list installs esptool: the fallback line does not offer it again
        Assert.DoesNotContain(lines, line => line.Contains("--with-fallback adds", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("--with-wifi adds", StringComparison.Ordinal));
        Assert.StartsWith("3 tools are missing: chipsharp setup -t esp32c3-supermini --with-wifi installs them, downloading ", lines[^1]);
    }

    [Fact]
    public async Task A_tool_that_is_a_folder_and_no_program_installs_without_a_note_that_another_is_taken()
    {
        // Espressif's Zigbee stack, which a build finds as its folder: headers and archives
        Directory.CreateDirectory(_scratch.Folder);
        var here = new Dictionary<string, string> { ["llvm"] = @"D:\Tools\llvm\bin\clang.exe", ["esptool"] = @"D:\Tools\esptool\esptool.exe" };
        foreach (var id in (string[])["esp-idf", "riscv32-esp-elf", "cmake", "ninja", "esp-idf-python"])
        {
            here[id] = @"D:\Tools\" + id;
        }

        var stack = SetupScratch.Tool("Zigbee", "2.1.1", "include/esp_zigbee.h",
            _scratch.Download(_scratch.Zip("stack.zip", ("include/esp_zigbee.h", "stack")), "zip"), "CHIPSHARP_ESP_ZIGBEE");
        var request = new SetupRequest
        {
            What = "esp32c6-supermini", Command = "chipsharp setup -t esp32c6-supermini --with-wifi",
            Targets = [Shipped.Load("esp32c6-supermini")], ToolsRoot = _scratch.Root, WithWifi = true, Environment = _ => null,
            Manifest = _scratch.Manifest([.. here.Keys.Select(id => (id, SetupScratch.Tool(id, "1", id + ".exe", null))),
                ("esp-qemu", SetupScratch.Tool("QEMU", "9.2.2", "qemu.exe", null)), ("esp-zigbee-lib", stack)]),
        };
        var folder = Path.Combine(_scratch.Root, "esp-zigbee-lib-2.1.1");
        var output = new StringWriter();

        Assert.Equal(0, await ChipSharpSetup.InstallAsync(request, new FolderLocator(here, folder),
            new DriverCheck(Path.Combine(_scratch.Folder, "no-inf")), _scratch.Source, output));

        Assert.Contains($"  esp-zigbee-lib 2.1.1: installed in {folder}", Lines(output));
        Assert.DoesNotContain(Lines(output), line => line.StartsWith("  note: ", StringComparison.Ordinal));
    }

    /// <summary>Finds the tools that are here, and the Zigbee stack's folder once it is installed.</summary>
    private sealed class FolderLocator(Dictionary<string, string> found, string folder) : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) =>
            found.TryGetValue(entry.Id, out var path) ? path
            : entry.Id == "esp-zigbee-lib" && Directory.Exists(folder) ? folder
            : throw new ChipSharpException($"{entry.Id} was not found.");
    }

    /// <summary>The C3 SuperMini's request, with a list whose Wi-Fi tools are small stand-ins.</summary>
    private SetupRequest Request(bool withWifi) => new()
    {
        What = "esp32c3-supermini", Command = "chipsharp setup -t esp32c3-supermini" + (withWifi ? " --with-wifi" : ""),
        Targets = [Shipped.Load("esp32c3-supermini")], Manifest = Manifest(), ToolsRoot = _scratch.Root, WithWifi = withWifi,
        Environment = _ => null,
    };

    /// <summary>A list with llvm, esptool, QEMU and the Wi-Fi build's tools, each a small zip (the Python a tar.gz).</summary>
    private ToolManifest Manifest()
    {
        Directory.CreateDirectory(_scratch.Folder);
        File.WriteAllText(Path.Combine(_scratch.Folder, "esp-idf-python.txt"), "click==8.4.2 --hash=sha256:" + new string('0', 64) + "\n");
        System.Text.Json.Nodes.JsonObject Zipped(string id, string exe) => _scratch.Download(_scratch.Zip(id + ".zip", (exe, id)), "zip");
        var python = SetupScratch.Tool("Python", "3.12.16-1", "python.exe",
            _scratch.Download(_scratch.TarGz("python.tar.gz", ("python/python.exe", "python")), "tar.gz", "python"));
        python["packages"] = "esp-idf-python.txt";
        python["packagesSize"] = 2528063;
        return _scratch.Manifest(
            ("llvm", SetupScratch.Tool("LLVM", "23.1.0", "bin/clang.exe", null, "CHIPSHARP_LLVM_BIN")),
            ("esptool", SetupScratch.Tool("esptool", "5.7.0", "esptool.exe", null, "CHIPSHARP_ESPTOOL")),
            ("esp-qemu", SetupScratch.Tool("QEMU", "9.2.2", "bin/qemu-system-riscv32.exe", null)),
            ("esp-idf", SetupScratch.Tool("ESP-IDF", "6.1.1", "tools/idf.py", Zipped("esp-idf", "tools/idf.py"), "CHIPSHARP_ESP_IDF")),
            ("riscv32-esp-elf", SetupScratch.Tool("GCC", "15.2.0_20251204", "bin/riscv32-esp-elf-gcc.exe",
                Zipped("riscv", "bin/riscv32-esp-elf-gcc.exe"))),
            ("cmake", SetupScratch.Tool("CMake", "4.0.3", "bin/cmake.exe", Zipped("cmake", "bin/cmake.exe"))),
            ("ninja", SetupScratch.Tool("Ninja", "1.12.1", "ninja.exe", Zipped("ninja", "ninja.exe"))),
            ("esp-idf-python", python));
    }

    /// <summary>A locator that finds llvm, esptool, ESP-IDF and its GCC for RISC-V, and not the rest.</summary>
    private static StandInLocator Locator() => new(new Dictionary<string, string>
    {
        ["llvm"] = @"D:\Tools\llvm\bin\clang.exe",
        ["esptool"] = @"D:\Tools\esptool\Scripts\esptool.exe",
        ["esp-idf"] = @"D:\Tools\esp-idf\esp-idf-v6.1.1",
        ["riscv32-esp-elf"] = @"D:\Tools\esp-idf\tools\tools\riscv32-esp-elf\esp-15.2.0_20251204\riscv32-esp-elf\bin\riscv32-esp-elf-gcc.exe",
    });

    private static string[] Lines(StringWriter output) => output.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

    private sealed class StandInLocator(Dictionary<string, string> found) : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) => found.TryGetValue(entry.Id, out var path)
            ? path
            : throw new ChipSharpException($"{entry.Id} was not found. And how to get it, which --check leaves out.");
    }
}
