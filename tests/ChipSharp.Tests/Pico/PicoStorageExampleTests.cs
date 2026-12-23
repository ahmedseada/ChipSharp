using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// examples/pico-storage, the Pico's start-ups counted with Settings in the flash after the program: it uses the portable
/// API alone; it builds as its README says, and the build's storage line (where Storage's area is) is the README's; and
/// run twice in chipsim on one flash kept in a file, as its README runs it, it prints boot 1, then boot 2, the first run
/// erasing Settings' sector before it writes, the second only adding a record.
/// </summary>
public sealed partial class PicoStorageExampleTests : IDisposable
{
    private const string Example = "pico-storage";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_program_counts_with_Settings_and_the_portable_API_alone()
    {
        var program = Text("Program.cs");
        Assert.Contains("var boots = Settings.GetInt(Boots) + 1;", program, StringComparison.Ordinal);
        Assert.Contains("if (Settings.SetInt(Boots, boots))", program, StringComparison.Ordinal);
        Assert.Contains("Console.WriteLine($\"boot {boots}\");", program, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Registers\.\w+\(", program);
        var project = File.ReadAllText(ExampleProjects.Project(Example));
        Assert.Contains(@"..\..\src\ChipSharp.Hardware\ChipSharp.Hardware.csproj", project, StringComparison.Ordinal);
        Assert.Contains(@"..\..\src\ChipSharp.Components\ChipSharp.Components.csproj", project, StringComparison.Ordinal);

        // the RP2350-Zero's twin is the same C#, but for its comments
        Assert.Equal(Code(program), Code(File.ReadAllText(Path.Combine(Repository.Examples, "rp2350zero-storage", "Program.cs"))));

        var readme = Text("README.md");
        Assert.Contains("**Not yet tried on a real board**", readme, StringComparison.Ordinal);
        Assert.Contains("`-t pico-usb`", readme, StringComparison.Ordinal);
    }

    /// <summary>
    /// The README's build: the size line and the storage line after it, as the README gives them (the area from the first
    /// 4 KB sector after the program to the end of the 2 MB); then its simulator command, twice on one flash file.
    /// </summary>
    [SimulatorFact]
    public async Task It_builds_as_its_README_says_and_counts_its_start_ups_in_the_flash_kept_from_one_run_to_the_next()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(Example), _scratch);
        var readme = Text("README.md").ReplaceLineEndings("\n");
        Assert.Contains(@"chipsharp build bin\Release\net10.0\PicoStorage.dll -t pico" + "\n", readme, StringComparison.Ordinal);
        Assert.Contains(@"chipsharp flash bin\Release\net10.0\PicoStorage.dll -t pico" + "\n", readme, StringComparison.Ordinal);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "pico", "-o", Path.Combine(_scratch, "pico"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("PicoStorage.uf2", Path.GetFileName(lines[0]));
        Assert.Matches(@"^flash \d+\.\d KB of 2048 KB \(\d+\.\d%\), RAM \d+ bytes of 264 KB \(stack 8 KB reserved\)$", lines[1]);
        Assert.Matches(@"^storage \d+ KB: flash 0x10[0-9a-f]{6}-0x101fffff, erased 4096 bytes at a time$", lines[2]);
        Assert.True(readme.Contains($"\n{lines[1]}\n{lines[2]}\n", StringComparison.Ordinal),
            $"the README does not give what the build printed:\n{lines[1]}\n{lines[2]}");

        var command = readme.Split('\n').Single(line => line.StartsWith(@"chipsim rp2040 chipsharp-output\pico\PicoStorage.uf2 ",
            StringComparison.Ordinal));
        Assert.Equal(@"chipsim rp2040 chipsharp-output\pico\PicoStorage.uf2 --ms 300 --flash-file flash.bin", command);
        var ms = int.Parse(MsOption().Match(command).Groups[1].Value, CultureInfo.InvariantCulture);
        var flash = Path.Combine(_scratch, "flash.bin");

        var first = await Rp2040Simulator.RunAsync(lines[0], ms, "--flash-file", flash);
        var second = await Rp2040Simulator.RunAsync(lines[0], ms, "--flash-file", flash);

        Assert.True(first.ExitCode == 0, first.ToString());
        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.EndsWith($"{ms} ms of simulated time have passed", first.Stopped);
        Assert.Equal("boot 1\r\n", Encoding.ASCII.GetString(first.Uart0));
        Assert.Equal("boot 2\r\n", Encoding.ASCII.GetString(second.Uart0));
        Assert.Contains("`UART0: boot 1`, then `UART0: boot 2`", readme, StringComparison.Ordinal);
        // what the README says the runs do: Settings' sector erased, then its header and the record written; one record more
        Assert.Equal(["flash: erased 4096 bytes at 0x101fe000", "flash: programmed 256 bytes at 0x101fe000",
            "flash: programmed 256 bytes at 0x101fe000"], FlashLines(first));
        Assert.Equal(["flash: programmed 256 bytes at 0x101fe000"], FlashLines(second));
        Assert.Contains("`flash: erased 4096 bytes at 0x101fe000`", readme, StringComparison.Ordinal);
        Assert.Contains("`flash: programmed 256 bytes at 0x101fe000`, twice", readme, StringComparison.Ordinal);
    }

    private static string Text(string file) => File.ReadAllText(Path.Combine(Repository.Examples, Example, file));

    /// <summary>A program's code: its lines without the comments and the blank lines.</summary>
    private static string[] Code(string program) =>
    [
        .. program.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal)),
    ];

    /// <summary>The flash's erases and writes a run printed, without their times.</summary>
    private static string[] FlashLines(SimulatorRun run) =>
    [
        .. run.Output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Contains("] flash: ", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf(']', StringComparison.Ordinal) + 2)..]),
    ];

    [GeneratedRegex(@"--ms (\d+)")]
    private static partial Regex MsOption();
}
