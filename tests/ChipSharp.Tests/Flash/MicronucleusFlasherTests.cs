using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Micronucleus;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "micronucleus", for the Digispark: the command line it runs (Digistump's: --run, and a --timeout for the
/// board to be plugged in), where it finds micronucleus (CHIPSHARP_MICRONUCLEUS, the PATH, D:\Tools\micronucleus) and
/// what it says when there is none, that it takes a .hex alone, and a flash with a stand-in for micronucleus
/// (<see cref="FakeTool"/>), which works and which fails: no board came (on Windows, the driver), a program too big, the
/// USB transfer. No test runs a real micronucleus: it would write whatever Digispark is plugged in.
/// </summary>
public sealed class MicronucleusFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>The tools folder the flasher looks in instead of D:\Tools\micronucleus, which holds nothing.</summary>
    private string Tools => Path.Combine(_scratch, "tools");

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_Digispark_is_flashed_by_micronucleus_which_waits_60_s_for_it_and_runs_the_program()
    {
        var digispark = Shipped.Load("digispark");

        // the board's own flasher is ChipSharp's micronucleus client (micronucleus-usb); the micronucleus tool, its fallback,
        // waits and runs as here
        Assert.Equal("micronucleus-usb", digispark.Flasher);
        Assert.Equal(60, MicronucleusFlasher.Timeout(digispark));
        Assert.Equal(["--run", "--timeout", "60", @"C:\Blink\Blink.hex"], MicronucleusFlasher.Arguments(@"C:\Blink\Blink.hex"));
        Assert.Equal(["--run", "--timeout", "20", @"C:\Blink\Blink.hex"], MicronucleusFlasher.Arguments(@"C:\Blink\Blink.hex", 20));
        Assert.Equal("16d0:0753", MicronucleusFlasher.UsbIds);

        var registry = DefaultComponents.CreateFlasherRegistry();
        Assert.IsType<MicronucleusFlasher>(registry.Get<IFlasher>("micronucleus"));

        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("quick", """{ "inherits": "digispark", "micronucleus": { "timeout": 15 } }"""),
            ("bad", """{ "inherits": "digispark", "micronucleus": { "timeout": "soon" } }""")));
        Assert.Equal(15, MicronucleusFlasher.Timeout(targets.Load("quick")));
        Assert.Equal("Target 'bad': \"micronucleus.timeout\" must be the seconds micronucleus waits for the board, 1 to " +
            "3600, not 'soon'.", Assert.Throws<ChipSharpException>(() => MicronucleusFlasher.Timeout(targets.Load("bad"))).Message);
    }

    [Fact]
    public void Micronucleus_is_found_by_CHIPSHARP_MICRONUCLEUS_then_on_the_PATH_then_in_the_tools_folder()
    {
        var onPath = File(Path.Combine(_scratch, "path", "micronucleus.exe"));
        var own = File(Path.Combine(_scratch, "own", "micronucleus.exe"));
        var tools = File(Path.Combine(Tools, "micronucleus.exe"));
        string Find(string? toolsFolder, params (string Name, string Value)[] variables) =>
            new MicronucleusFlasher(name => variables.FirstOrDefault(v => v.Name == name).Value, toolsFolder).FindMicronucleus();

        Assert.Equal(own, Find(Tools, ("CHIPSHARP_MICRONUCLEUS", own), ("PATH", Path.GetDirectoryName(onPath)!)));
        Assert.Equal(own, Find(Tools, ("CHIPSHARP_MICRONUCLEUS", Path.GetDirectoryName(own)!)));
        Assert.Equal(onPath, Find(Tools, ("PATH", Path.GetDirectoryName(onPath)!)));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(tools, Find(Tools, ("PATH", Path.Combine(_scratch, "empty"))));
        }

        var missing = Path.Combine(_scratch, "nowhere", "micronucleus.exe");
        Assert.StartsWith($"micronucleus was not found at '{missing}' (set by the environment variable CHIPSHARP_MICRONUCLEUS).",
            Assert.Throws<ChipSharpException>(() => Find(Tools, ("CHIPSHARP_MICRONUCLEUS", missing))).Message);
    }

    [Fact]
    public async Task Without_micronucleus_the_error_says_where_it_looked_how_to_get_it_and_the_driver()
    {
        var flasher = new MicronucleusFlasher(name => name == "PATH" ? Path.Combine(_scratch, "empty") : null,
            Path.Combine(_scratch, "no-tools"));

        var error = Assert.Throws<ChipSharpException>(flasher.FindMicronucleus);

        var looked = OperatingSystem.IsWindows() ? $" and in '{Path.Combine(_scratch, "no-tools")}'" : "";
        Assert.StartsWith($"micronucleus was not found (looked on the PATH{looked}). micronucleus writes a program into a " +
            "Digispark (an ATtiny85 with the micronucleus bootloader) through its USB plug. Get it from " +
            "https://github.com/micronucleus/micronucleus/releases", error.Message);
        Assert.Contains(@"put it in D:\Tools\micronucleus, where ChipSharp finds it, set CHIPSHARP_MICRONUCLEUS", error.Message);
        Assert.EndsWith("On Windows the bootloader needs the libusb driver: Digistump's driver package " +
            "(https://github.com/digistump/DigistumpArduino/releases, Digistump.Drivers.zip: Install Drivers), or Zadig " +
            "(https://zadig.akeo.ie: plug the board in, and within its 6 s pick \"Unknown Device\" or \"Digispark Bootloader\", " +
            "USB 16d0:0753, then libusb-win32, Install Driver).", error.Message);
        Assert.Equal(error.Message, (await Assert.ThrowsAsync<ChipSharpException>(() => flasher.FlashAsync(Image("Blink.hex"),
            Shipped.Load("digispark"), new FlashOptions(), null, CancellationToken.None))).Message);
    }

    [Fact]
    public async Task Micronucleus_takes_a_hex_alone()
    {
        var flasher = new MicronucleusFlasher(_ => null, Tools);

        var error = await Assert.ThrowsAsync<ChipSharpException>(() => flasher.FlashAsync(Image("Blink.bin"),
            Shipped.Load("digispark"), new FlashOptions(), null, CancellationToken.None));

        Assert.Equal("micronucleus writes Intel HEX files here, and 'Blink.bin' is not a .hex: give it the .hex chipsharp " +
            "build wrote for target 'digispark'.", error.Message);
    }

    [Fact]
    public async Task A_flash_runs_micronucleus_asks_for_the_board_and_reports_each_stage()
    {
        var micronucleus = new FakeTool(Path.Combine(_scratch, "micronucleus"), "micronucleus", 0,
            "Please plug in the device ... ", "Device is found!", "Erasing the memory ...", "Starting to upload ...",
            "Starting the user app ...", "Micronucleus done. Thank you!");
        var hex = Image("Blink.hex");
        var stages = new List<string>();

        await new MicronucleusFlasher(name => name == "CHIPSHARP_MICRONUCLEUS" ? micronucleus.Path : null, Tools)
            .FlashAsync(hex, Shipped.Load("digispark"), new FlashOptions("COM9"), new Stages(stages), CancellationToken.None);

        Assert.Equal($"--run --timeout 60 {hex}", micronucleus.CommandLine);
        Assert.Equal(
            [
                $"micronucleus --run --timeout 60 {ChipSharpCli.Quoted(hex)}",
                "plug the digispark in now: micronucleus waits 60 s for its bootloader (a board plugged in already runs its " +
                "program: unplug it and plug it in again)",
                "written; the digispark runs it",
            ],
            stages);
    }

    [Fact]
    public async Task A_failed_flash_says_what_is_likely_wrong_and_what_micronucleus_said()
    {
        var hex = Image("Blink.hex");
        async Task<string> Failure(params string[] said)
        {
            var micronucleus = new FakeTool(Path.Combine(_scratch, Guid.NewGuid().ToString("N")), "micronucleus", 1, said);
            var flasher = new MicronucleusFlasher(name => name == "CHIPSHARP_MICRONUCLEUS" ? micronucleus.Path : null, Tools);
            return (await Assert.ThrowsAsync<ChipSharpException>(() => flasher.FlashAsync(hex, Shipped.Load("digispark"),
                new FlashOptions(), null, CancellationToken.None))).Message;
        }

        // as micronucleus prints them, less the "> " each starts with (cmd's echo would take it for a redirection)
        var timedOut = await Failure("Please plug in the device (will time out in 60 seconds) ... ",
            "Device search timed out!");
        Assert.StartsWith("micronucleus could not write 'Blink.hex' to the digispark (exit code 1). No Digispark bootloader " +
            "came within 60 s. Plug the board in after chipsharp flash starts", timedOut);
        Assert.Equal(OperatingSystem.IsWindows(), timedOut.Contains("needs the libusb driver", StringComparison.Ordinal));
        Assert.Contains("try a USB 2 port or a hub.", timedOut, StringComparison.Ordinal);
        Assert.EndsWith("micronucleus said:\n  Please plug in the device (will time out in 60 seconds) ...\n" +
            "  Device search timed out!", timedOut);

        Assert.Contains("The program does not fit below the bootloader (6012 bytes on the digispark): make it smaller.",
            await Failure("Device is found!", "Program file is 312 bytes too big for the bootloader!"));
        Assert.Contains("micronucleus could not read the file: give it the .hex chipsharp build wrote.",
            await Failure("Error loading or parsing hex file."));
        Assert.Contains("The USB transfer to the bootloader failed",
            await Failure("Flash write error: Input/output error has occured ..."));
        Assert.Equal("micronucleus could not write 'Blink.hex' to the digispark (exit code 1). micronucleus printed nothing.",
            await Failure());
    }

    /// <summary>An image to flash: its contents do not matter to a stand-in micronucleus.</summary>
    private string Image(string name) => File(Path.Combine(_scratch, "program", name), ":00000001FF\r\n");

    private static string File(string path, string content = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    private sealed class Stages(List<string> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value.Stage);
    }
}
