using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.ProbeRs;
using ChipSharp.Flasher.Shared;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "probe-rs", for the Blue Pill (an STM32F103C8) through a debug probe on its SWD header: the command lines
/// it runs (the download with the chip, the probe, the reset pin and the read-back, then the reset), where it finds
/// probe-rs (CHIPSHARP_PROBE_RS, the PATH, D:\Tools\probe-rs) and what it says when there is none, the probes plugged in
/// told apart by their USB ids, and a flash with a stand-in for probe-rs (<see cref="FakeTool"/>), which works and which
/// fails: no probe, an ST-LINK without a driver or with old firmware, a WCH-LinkE in its RISC-V mode, two probes, a clone
/// chip, the wires. No test runs the real probe-rs: it would write whatever board is plugged in.
/// </summary>
public sealed class ProbeRsFlasherTests : IDisposable
{
    private static readonly UsbDeviceInfo StLink = new(0x0483, 0x3748, "STM32 STLink", "WinUSB");
    private static readonly UsbDeviceInfo WchDap = new(0x1a86, 0x8012, "WCH-LinkDAP", "usbccgp");
    private static readonly UsbDeviceInfo WchRiscv = new(0x1a86, 0x8010, "WCH-Link", "usbccgp");
    private static readonly UsbDeviceInfo Ch340 = new(0x1a86, 0x7523, "USB-SERIAL CH340", "CH341SER_A64");

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>The tools folder the flasher looks in instead of D:\Tools\probe-rs, which holds nothing.</summary>
    private string Tools => Path.Combine(_scratch, "tools");

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Probe_rs_downloads_the_elf_with_a_read_back_then_resets_the_chip_the_board_names()
    {
        var board = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("bluepill");
        var settings = ProbeRsSettings.Read(board);

        // the board's own flasher is ChipSharp's ST-LINK client (stlink); probe-rs, its fallback, with these arguments
        Assert.Equal((null, "stlink"), (board.Image, board.Flasher));
        Assert.Equal("[\"probe-rs\"]", board.Settings["tools"]!["fallback"]!.ToJsonString());
        Assert.Equal(new ProbeRsSettings("STM32F103C8"), settings);
        Assert.Equal(["download", "--chip", "STM32F103C8", "--verify", "--non-interactive", "--disable-progressbars",
            @"C:\Blink\Blink.elf"], ProbeRsFlasher.DownloadArguments(settings, @"C:\Blink\Blink.elf"));
        Assert.Equal(["reset", "--chip", "STM32F103C8", "--non-interactive"], ProbeRsFlasher.ResetArguments(settings));

        // a probe given (--port: VID:PID or VID:PID:serial), the reset pin held, a GD32's name
        var held = new ProbeRsSettings("GD32F103C8", ConnectUnderReset: true);
        Assert.Equal(["download", "--chip", "GD32F103C8", "--probe", "0483:3748", "--connect-under-reset", "--verify",
            "--non-interactive", "--disable-progressbars", @"C:\Blink\Blink.elf"],
            ProbeRsFlasher.DownloadArguments(held, @"C:\Blink\Blink.elf", "0483:3748"));
        Assert.Equal(["reset", "--chip", "GD32F103C8", "--probe", "0483:3748:F0E1", "--connect-under-reset", "--non-interactive"],
            ProbeRsFlasher.ResetArguments(held, " 0483:3748:F0E1 "));

        // a .hex says its addresses too; a .bin is written at the flash's origin
        Assert.Equal(["download", "--chip", "STM32F103C8", "--verify", "--non-interactive", "--disable-progressbars",
            "--binary-format", "hex", "Blink.hex"], ProbeRsFlasher.DownloadArguments(settings, "Blink.hex"));
        Assert.Equal(["download", "--chip", "STM32F103C8", "--verify", "--non-interactive", "--disable-progressbars",
            "--binary-format", "bin", "--base-address", "0x08000000", "Blink.bin"],
            ProbeRsFlasher.DownloadArguments(settings, "Blink.bin", binAddress: ProbeRsFlasher.FlashOrigin(board)));

        Assert.IsType<ProbeRsFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("probe-rs"));
    }

    [Fact]
    public void The_WeAct_H743_is_flashed_as_probe_rs_names_its_chip_at_its_flashs_origin()
    {
        // probe-rs 0.32.0's STM32H7 targets: STM32H743VITx, a package of its STM32H743VI (flash algorithm stm32h7x_2048,
        // the two 1 MB banks from 0x08000000)
        var board = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("weact-h743");
        var settings = ProbeRsSettings.Read(board);

        // the board's own flasher is ChipSharp's ST-LINK client (stlink); probe-rs, its fallback, with these arguments
        Assert.Equal((null, "stlink"), (board.Image, board.Flasher));
        Assert.Equal("[\"probe-rs\"]", board.Settings["tools"]!["fallback"]!.ToJsonString());
        Assert.Equal(new ProbeRsSettings("STM32H743VITx"), settings);
        Assert.Equal(["download", "--chip", "STM32H743VITx", "--verify", "--non-interactive", "--disable-progressbars",
            @"C:\Blink\Blink.elf"], ProbeRsFlasher.DownloadArguments(settings, @"C:\Blink\Blink.elf"));
        Assert.Equal(["reset", "--chip", "STM32H743VITx", "--non-interactive"], ProbeRsFlasher.ResetArguments(settings));
        Assert.Equal(["download", "--chip", "STM32H743VITx", "--verify", "--non-interactive", "--disable-progressbars",
            "--binary-format", "bin", "--base-address", "0x08000000", "Blink.bin"],
            ProbeRsFlasher.DownloadArguments(settings, "Blink.bin", binAddress: ProbeRsFlasher.FlashOrigin(board)));
    }

    [Fact]
    public void A_board_names_the_chip_as_probe_rs_does_and_may_hold_the_reset_pin()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("held-pill", """{ "inherits": "bluepill", "probeRs": { "connectUnderReset": true } }"""),
            ("no-chip", """{ "inherits": "bluepill", "probeRs": { "chip": null } }"""),
            ("bad-reset", """{ "inherits": "bluepill", "probeRs": { "connectUnderReset": "sometimes" } }""")));

        Assert.Equal(new ProbeRsSettings("STM32F103C8", true), ProbeRsSettings.Read(targets.Load("held-pill")));
        Assert.Equal("Target 'no-chip' is flashed with probe-rs but does not say which chip it is, as probe-rs names it " +
            "(\"probeRs\": { \"chip\": \"STM32F103C8\" }; probe-rs chip list names them).",
            Assert.Throws<ChipSharpException>(() => ProbeRsSettings.Read(targets.Load("no-chip"))).Message);
        Assert.Equal("Target 'bad-reset': \"probeRs.connectUnderReset\" must be true or false, not 'sometimes'.",
            Assert.Throws<ChipSharpException>(() => ProbeRsSettings.Read(targets.Load("bad-reset"))).Message);
    }

    [Fact]
    public void Probe_rs_is_found_by_CHIPSHARP_PROBE_RS_then_on_the_PATH_then_in_D_Tools()
    {
        var onPath = File(Path.Combine(_scratch, "path", "probe-rs.exe"));
        var own = File(Path.Combine(_scratch, "own", "probe-rs.exe"));
        var inTools = File(Path.Combine(Tools, "probe-rs.exe"));
        string Find(params (string Name, string Value)[] variables) =>
            new ProbeRsFlasher(name => variables.FirstOrDefault(v => v.Name == name).Value, () => [], Tools).FindProbeRs();

        Assert.Equal(own, Find(("CHIPSHARP_PROBE_RS", own), ("PATH", Path.GetDirectoryName(onPath)!)));
        Assert.Equal(own, Find(("CHIPSHARP_PROBE_RS", $"\"{Path.GetDirectoryName(own)!}\"")));
        Assert.Equal(onPath, Find(("PATH", Path.GetDirectoryName(onPath)!)));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(inTools, Find(("PATH", Path.Combine(_scratch, "empty"))));
        }

        var missing = Path.Combine(_scratch, "nowhere", "probe-rs.exe");
        Assert.StartsWith(
            $"probe-rs was not found at '{missing}' (set by the environment variable CHIPSHARP_PROBE_RS). probe-rs writes a program",
            Assert.Throws<ChipSharpException>(() => Find(("CHIPSHARP_PROBE_RS", missing))).Message);
    }

    [Fact]
    public async Task Without_probe_rs_the_error_says_where_it_looked_and_how_to_get_it()
    {
        var flasher = new ProbeRsFlasher(name => name == "PATH" ? Path.Combine(_scratch, "empty") : null,
            () => throw new InvalidOperationException("The USB devices are not listed before probe-rs is found."),
            Path.Combine(_scratch, "no-tools"));

        var error = Assert.Throws<ChipSharpException>(flasher.FindProbeRs);

        var looked = OperatingSystem.IsWindows() ? $" and in '{Path.Combine(_scratch, "no-tools")}'" : "";
        Assert.StartsWith($"probe-rs was not found (looked on the PATH{looked}). probe-rs writes a program into an Arm chip " +
            "(the Blue Pill's STM32F103C8) through a debug probe on its SWD pins", error.Message);
        Assert.Contains("https://github.com/probe-rs/probe-rs/releases (for Windows probe-rs-tools-x86_64-pc-windows-msvc.zip)",
            error.Message);
        Assert.Contains(@"(e.g. to D:\Tools\probe-rs, where ChipSharp finds it)", error.Message);
        Assert.EndsWith("On Windows an ST-LINK V2 needs ST's ST-LINK driver (STSW-LINK009, " +
            "https://www.st.com/en/development-tools/stsw-link009.html) or WinUSB (with Zadig, https://zadig.akeo.ie: Options > " +
            "List All Devices, the ST-LINK, WinUSB).", error.Message);
        Assert.Equal(error.Message, (await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(Image("Blink.elf"), Board(), new FlashOptions(), null, CancellationToken.None))).Message);
    }

    [Fact]
    public void The_probes_plugged_in_are_told_apart_by_their_USB_ids()
    {
        Assert.Equal([(StLink, "ST-LINK/V2"), (WchDap, "WCH-LinkE (CMSIS-DAP mode)"), (WchRiscv, Probes.WchLinkRiscv)],
            Probes.Among([Ch340, StLink, WchDap, WchRiscv]));
        Assert.Empty(Probes.Among([Ch340, new UsbDeviceInfo(0x0483, 0x5740)]));
    }

    [Fact]
    public async Task A_flash_runs_probe_rs_twice_and_says_each_step()
    {
        var elf = Image("Blink.elf");
        var probeRs = new FakeTool(Path.Combine(_scratch, "probe-rs"), "probe-rs");
        var flasher = new ProbeRsFlasher(name => name == "CHIPSHARP_PROBE_RS" ? probeRs.Path : null, () => [StLink], Tools);
        var stages = new List<FlashProgress>();

        await flasher.FlashAsync(elf, Board(), new FlashOptions(), new Stages(stages), CancellationToken.None);

        // the reset ran last; the download's command line is in the first stage
        Assert.Equal("reset --chip STM32F103C8 --non-interactive", probeRs.CommandLine);
        Assert.Equal(
            [
                $"the probe: probe-rs {ProgrammerTool.CommandLine(ProbeRsFlasher.DownloadArguments(new ProbeRsSettings("STM32F103C8"), elf))}",
                "the probe: written and checked; resetting the STM32F103C8",
                "the probe: written, and the STM32F103C8 restarted; the bluepill runs it",
            ],
            stages.Select(stage => stage.Stage));

        // --port is the probe (--probe)
        stages.Clear();
        await flasher.FlashAsync(elf, Board(), new FlashOptions("0483:3748"), new Stages(stages), CancellationToken.None);
        Assert.Equal("reset --chip STM32F103C8 --probe 0483:3748 --non-interactive", probeRs.CommandLine);
        Assert.StartsWith("the probe 0483:3748: probe-rs download --chip STM32F103C8 --probe 0483:3748 --verify", stages[0].Stage);
    }

    [Fact]
    public async Task A_failed_flash_says_what_is_likely_wrong_and_what_probe_rs_said()
    {
        var elf = Image("Blink.elf");
        async Task<string> Failure(UsbDeviceInfo[]? plugged, string? probe, params string[] said)
        {
            var probeRs = new FakeTool(Path.Combine(_scratch, Guid.NewGuid().ToString("N")), "probe-rs", 1, said);
            var flasher = new ProbeRsFlasher(name => name == "CHIPSHARP_PROBE_RS" ? probeRs.Path : null, () => plugged, Tools);
            var message = (await Assert.ThrowsAsync<ChipSharpException>(() =>
                flasher.FlashAsync(elf, Board(), new FlashOptions(probe), null, CancellationToken.None))).Message;
            Assert.StartsWith("download --chip STM32F103C8", probeRs.CommandLine);
            return message;
        }

        const string NoProbe = "Error: No connected probes were found.";

        Assert.Equal(
            "probe-rs could not write 'Blink.elf' into the STM32F103C8 through the probe (exit code 1). No debug probe is " +
            "plugged in (no USB device has an ST-LINK's or a WCH-LinkE's ids): plug the ST-LINK in by USB; on Windows it needs " +
            "ST's ST-LINK driver (STSW-LINK009, https://www.st.com/en/development-tools/stsw-link009.html) or WinUSB (with " +
            "Zadig, https://zadig.akeo.ie: Options > List All Devices, the ST-LINK, WinUSB).\n" +
            "probe-rs said:\n" +
            "  Error: No connected probes were found.",
            await Failure([Ch340], null, NoProbe));
        Assert.Contains("The ST-LINK/V2 (STM32 STLink (USB 0483:3748)) is plugged in, but probe-rs could not open it: on Windows " +
            "it needs ST's ST-LINK driver (STSW-LINK009", await Failure([StLink], null, NoProbe));
        Assert.Contains("The WCH-LinkE (WCH-Link (USB 1a86:8010)) is in its RISC-V mode, in which probe-rs cannot reach an Arm " +
            "chip: switch it to its Arm mode, CMSIS-DAP (wlink mode-switch --dap, or WCH-LinkUtility's mode setting)",
            await Failure([WchRiscv], null, NoProbe));
        Assert.Contains("probe-rs found no probe it could open", await Failure(null, null, NoProbe));
        Assert.Contains("The ST-LINK's firmware is too old for probe-rs: an ST-LINK V2 needs firmware V2J26 or later",
            await Failure([StLink], null, "Error: The firmware on the probe is outdated, and not supported by probe-rs. The " +
                "minimum supported firmware version is V2J26."));
        Assert.Contains("More than one probe is plugged in: say which with --port",
            await Failure([StLink, WchDap], null, "Error: More than one probe was found; use --probe to select one."));

        // the probe is there: the wires, the reset pin, a clone, a protected chip
        var wires = await Failure([StLink], "0483:3748", "Error: Connecting to the chip was unsuccessful.",
            "Caused by: An ARM specific error occurred. Timeout occurred during operation.");
        Assert.StartsWith("probe-rs could not write 'Blink.elf' into the STM32F103C8 through the probe 0483:3748 (exit code " +
            "1). The probe did not reach the STM32F103C8: wire its SWDIO to the board's DIO (PA13), SWCLK to CLK (PA14)", wires);
        Assert.Contains("set \"probeRs.connectUnderReset\": true", wires);
        Assert.Contains("CKS32F103 clone", await Failure([StLink], null, "Error: Unexpected IDCODE 0x2ba01477"));
        Assert.Contains("read-protected", await Failure([StLink], null, "Error: The flash is locked (read-out protection)."));
        Assert.Contains("a GD32F103C8 sold as an STM32F103C8 is written as GD32F103C8",
            await Failure([StLink], null, "Error: Verification failed at 0x08000000."));
        Assert.Equal("probe-rs could not write 'Blink.elf' into the STM32F103C8 through the probe (exit code 1). probe-rs " +
            "printed nothing.", await Failure([StLink], null));
    }

    private TargetDescription Board() => new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("bluepill");

    /// <summary>A program to flash: its contents do not matter to a stand-in probe-rs.</summary>
    private string Image(string name) => File(Path.Combine(_scratch, "program", name), "image");

    private static string File(string path, string content = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Keeps every stage reported, in order, as it comes.</summary>
    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
