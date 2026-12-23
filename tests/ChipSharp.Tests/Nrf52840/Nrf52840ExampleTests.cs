using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>
/// The example projects for the nRF52840 SuperMini (examples/nrf52840-*), built the way their READMEs say (dotnet build
/// of the project, then <c>chipsharp build -t nrf52840-supermini</c> of its .dll, which writes the .uf2), and what each
/// takes of the 784 KB of flash and 256 KB of RAM the bootloader leaves it, in the test's output. They are the Blue
/// Pill's eight with the board's pins, the portable API alone (Pin, Timing, [Interrupt], Console, Pwm, I2c, Clock,
/// Stopwatch and ChipSharp.Components' Lcd and Ds1307): no Registers, nothing of the nRF52840's own; the command
/// prompt on the board's own USB port, nrf52840-usb-serial, built for "nrf52840-supermini-usb" as its README says; and the
/// Bluetooth LE beacon, nrf52840-ble-beacon, which calls Ble, so its build is linked for the SoftDevice S140 6.1.1: its
/// RAM from the chip's "ble.ramStart", 244 KB of it (step 3 of Bluetooth LE).
/// </summary>
public sealed partial class Nrf52840ExampleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void There_are_examples_for_the_SuperMini_each_with_a_README_and_the_portable_API_alone()
    {
        Assert.Equal(
            [
                // the GATT peripheral's LED (Bluetooth LE step 4) and BleSerial's echo (step 6) beside step 3's beacon
                "nrf52840-adc-pwm", "nrf52840-ble-beacon", "nrf52840-ble-led", "nrf52840-ble-serial", "nrf52840-blink",
                "nrf52840-button", "nrf52840-classes", "nrf52840-lcd-clock", "nrf52840-serial", "nrf52840-servo",
                "nrf52840-spi-shift-register", "nrf52840-storage",
                // and Thread's, with OpenThread in it: Nrf52840ThreadExampleTests builds and runs it
                "nrf52840-thread-button", "nrf52840-timer-blink", "nrf52840-traffic-light", "nrf52840-usb-serial",
            ],
            Examples());
        foreach (var example in Examples())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.Contains("chipsharp build", readme, StringComparison.Ordinal);
            Assert.Contains("-t nrf52840-supermini", readme, StringComparison.Ordinal);
            Assert.Contains("chipsharp flash", readme, StringComparison.Ordinal);
            Assert.Contains("not yet tried on a real board", readme, StringComparison.OrdinalIgnoreCase);

            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.DoesNotMatch(@"Registers\.\w+\(", program);
            Assert.Contains(@"..\..\src\ChipSharp.Hardware\ChipSharp.Hardware.csproj",
                File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Every example builds for the board, in the memory it has; the heap only for those that make objects; the storage
    /// area (the 4 KB pages between the program and the bootloader) only for the one that keeps values, as its README
    /// says.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task Every_example_builds_for_the_SuperMini_in_the_memory_the_bootloader_leaves()
    {
        // one after another: each is a dotnet build, and the PC is shared
        var built = new List<BuiltExample>();
        foreach (var example in Examples().Except([Nrf52840ThreadExampleTests.Example]))
        {
            built.Add(await BuildAsync(example));
        }

        foreach (var example in built)
        {
            output.WriteLine(example.ToString());
            Assert.InRange(example.Flash, 1024, 40 * 1024);
        }

        // the programs with objects (strings, lists, records) have the heap; the others none, and the smallest
        string[] withHeap = ["nrf52840-classes", "nrf52840-lcd-clock", "nrf52840-serial", "nrf52840-timer-blink"];
        Assert.All(built, example => Assert.Equal(withHeap.Contains(example.Name), example.Size.Contains("+ heap 224 KB",
            StringComparison.Ordinal)));
        Assert.InRange(built.Single(e => e.Name == "nrf52840-blink").Flash, 1024, 4 * 1024);

        // the Bluetooth LE examples are linked for the SoftDevice: their RAM is the 244 KB above it (the chip's
        // "ble.ramStart", 0x20003000), every other example's the 256 KB less the MBR's 8 bytes, as before
        string[] ble = ["nrf52840-ble-beacon", "nrf52840-ble-led", "nrf52840-ble-serial"];
        Assert.All(built, example => Assert.EndsWith(ble.Contains(example.Name)
            ? " of 244 KB (stack 8 KB reserved)"
            : " of 256.0 KB (stack 8 KB reserved)", example.Size, StringComparison.Ordinal));
        // the beacon 12.0 KB since step 4 (the SWI2 handler and advertising's connectable path: 11.0 KB before); the LED's
        // GATT peripheral 20.3 KB with 1.9 KB of RAM (step 4's measures)
        Assert.InRange(built.Single(e => e.Name == "nrf52840-ble-beacon").Flash, 6 * 1024, 16 * 1024);
        Assert.InRange(built.Single(e => e.Name == "nrf52840-ble-led").Flash, 16 * 1024, 24 * 1024);

        // (BleSerial's echo keeps its count with Settings too, through the SoftDevice's flash calls)
        string[] withStorage = ["nrf52840-ble-serial", "nrf52840-storage"];
        Assert.All(built, example => Assert.Equal(withStorage.Contains(example.Name), example.Storage is not null));
        var storage = built.Single(e => e.Name == "nrf52840-storage").Storage!;
        Assert.Matches(@"^storage \d+ KB: flash 0x[0-9a-f]{5}-0xf3fff, erased 4096 bytes at a time$", storage);
        Assert.Contains(storage, File.ReadAllText(Path.Combine(Repository.Examples, "nrf52840-storage", "README.md")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The USB prompt for the board whose console is its USB port, as its README says: the USB console (the CDC
    /// function, USBD's driver, the descriptors) in place of UARTE0's, no heap.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_USB_prompt_builds_for_the_SuperMinis_USB_console()
    {
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, "nrf52840-usb-serial", "README.md"));
        Assert.Contains("-t nrf52840-supermini-usb", readme, StringComparison.Ordinal);

        var usb = await BuildAsync("nrf52840-usb-serial", _scratch, target: "nrf52840-supermini-usb");
        output.WriteLine(usb.ToString());
        Assert.DoesNotContain("heap", usb.Size, StringComparison.Ordinal);
        Assert.InRange(usb.Flash, 6 * 1024, 14 * 1024);
        Assert.EndsWith(Path.Combine("nrf52840-supermini-usb", "Nrf52840UsbSerial.uf2"), usb.Image, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a build of an example printed: the .uf2, what it takes of the chip; the .elf when it was kept; its storage
    /// area if it has one.
    /// </summary>
    internal sealed record BuiltExample(string Name, string Image, string Size, double Flash, string? Elf = null, string? Storage = null)
    {
        public override string ToString() => $"{Name}: {Size}";
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t <paramref name="target"/> (the
    /// SuperMini, or "nrf52840-supermini-usb") into <paramref name="scratch"/>; returns its .uf2 and the memory report.
    /// With <paramref name="keepElf"/>, chipsharp build's --keep, which writes the linked program, the .elf, next to the
    /// .uf2: Renode loads it.
    /// </summary>
    internal static async Task<BuiltExample> BuildAsync(string example, string scratch, bool keepElf = false,
        string target = "nrf52840-supermini")
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(scratch, example));
        var folder = Path.Combine(scratch, example, target);

        string[] arguments = ["build", dll, "-t", target, "-o", folder, .. keepElf ? ["--keep"] : Array.Empty<string>()];
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync(arguments);

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith("note:", StringComparison.Ordinal)).ToList();
        var name = Path.GetFileNameWithoutExtension(project);
        var image = Assert.Single(lines, line => line.EndsWith(".uf2", StringComparison.Ordinal));
        Assert.Equal(name + ".uf2", Path.GetFileName(image));
        var report = Assert.Single(lines, line => line.StartsWith("flash ", StringComparison.Ordinal));
        var size = MemoryReport().Match(report);
        Assert.True(size.Success, report);
        var flash = double.Parse(size.Groups["flash"].Value, CultureInfo.InvariantCulture)
            * (size.Groups["unit"].Value == "KB" ? 1024 : 1);
        var elf = keepElf ? Path.Combine(folder, name + ".elf") : null;
        Assert.True(elf is null || File.Exists(elf), $"{elf} was not kept: {printed}");
        var storage = lines.SingleOrDefault(line => line.StartsWith("storage ", StringComparison.Ordinal));
        return new BuiltExample(example, image, report, flash, elf, storage);
    }

    private Task<BuiltExample> BuildAsync(string example) => BuildAsync(example, _scratch);

    internal static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "nrf52840-*").Select(folder => Path.GetFileName(folder)).Order(),
    ];

    [GeneratedRegex(@"^flash (?<flash>\d+(\.\d)?) (?<unit>bytes|KB) of 784 KB \(\d+\.\d%\), RAM \d+(\.\d)? (bytes|KB)( \+ heap 224 KB)? of (256\.0|244) KB \(stack 8 KB reserved\)$")]
    private static partial Regex MemoryReport();
}
