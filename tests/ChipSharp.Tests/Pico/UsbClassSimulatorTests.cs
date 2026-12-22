using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The USB classes (U1) and the USB console's wait (F1 (c)) in rp2040js with tools/rp2040-sim's USB host and its class
/// driver (usb-classes.mjs, written from the specifications by the same hand as the device: it shows the two agree, not
/// that a PC's drivers do): the three examples as their READMEs run them (the keyboard typing its line, MIDI both ways,
/// the drive's SCSI commands), a mouse and a gamepad beside the keyboard in one HID function; and the console's write
/// when the PC takes nothing (--usb-pause): a line blocked 100 ms at most, then the later ones at once, and the bytes
/// waiting when the PC reads again.
/// </summary>
public sealed partial class UsbClassSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private async Task<string> ExampleAsync(string example)
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), Path.Combine(_scratch, example));
        return await ChipBuilds.CliBuildDllAsync(dll, example, "pico-usb", _scratch);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_keyboard_example_types_its_line_once_a_press_and_the_console_stays_beside_it()
    {
        var uf2 = await ExampleAsync("pico-usb-keyboard");

        var run = await Rp2040Simulator.RunAsync(uf2, 900, "--input", "15=high", "--input", "15=low@300ms",
            "--input", "15=high@700ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("USB HID: keyboard (report 1, 9 bytes)", run.Output);
        Assert.Contains("USB keyboard: e1 0b", run.Output);        // left Shift and H
        Assert.Contains("USB keyboard typed \"Hello from ChipSharp. \"", run.Output);
        Assert.Contains("typed 1, Caps Lock off", run.Output);
        Assert.DoesNotContain("USB error", run.Output);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_MIDI_example_plays_middle_C_and_lights_its_LED_for_the_PCs_note()
    {
        var uf2 = await ExampleAsync("pico-usb-midi");

        var run = await Rp2040Simulator.RunAsync(uf2, 700, "--input", "15=high", "--input", "15=low@200ms",
            "--input", "15=high@400ms", "--usb-midi", "09 90 40 64@450ms", "--usb-midi", "08 80 40 40@500ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("USB MIDI: 90 3c 64 (note on 60, velocity 100, channel 1)", run.Output);
        Assert.Contains(run.Output.Split('\n'), line => line.StartsWith("USB MIDI: 80 3c", StringComparison.Ordinal)
            || line.Contains("USB MIDI: 80 3c", StringComparison.Ordinal));
        var led = run.Pins.Where(change => change.Pin == 25 && change.Milliseconds > 440).ToList();
        Assert.Contains(led, change => change.State == "high" && change.Milliseconds < 480);
        Assert.Contains(led, change => change.State == "low" && change.Milliseconds >= 500);
        Assert.DoesNotContain("USB error", run.Output);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_drive_example_answers_the_PCs_inquiry_and_its_disk_reads_whole_with_README_TXT()
    {
        var uf2 = await ExampleAsync("pico-usb-drive");
        var disk = Path.Combine(_scratch, "disk.img");

        var run = await Rp2040Simulator.RunAsync(uf2, 800, "--input", "15=high", "--input", "15=low@300ms",
            "--input", "15=high@400ms", "--usb-scsi", "00 00 00 00 00 00@450ms", "--usb-disk-read", disk + "@500ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("USB disk interface 2, bulk IN 0x84 and OUT 0x04 of 64 bytes", run.Output);
        Assert.Contains("USB disk: \"ChipShrp\" \"USB drive       \" \"1.00\", type 0, removable", run.Output);
        Assert.Contains("USB: the PC has the disk", run.Output);
        Assert.Contains("USB disk: 64 blocks read", run.Output);
        Assert.DoesNotContain("USB error", run.Output);
        // the program's 64 blocks: a FAT12 volume with README.TXT in its root
        var bytes = File.ReadAllBytes(disk);
        Assert.Equal(64 * 512, bytes.Length);
        Assert.Equal((0x55, 0xAA), (bytes[510], bytes[511]));
        Assert.Equal("FAT12   ", System.Text.Encoding.ASCII.GetString(bytes, 54, 8));
        Assert.Contains("README  TXT", System.Text.Encoding.ASCII.GetString(bytes));
    }

    [SimulatorFact]
    public async Task A_mouse_and_a_gamepad_share_the_keyboards_HID_function()
    {
        const string Source = """
            using ChipSharp.Hardware;

            Timing.DelayMilliseconds(300);
            UsbMouse.Move(30, -30);
            UsbMouse.Click(UsbMouseButton.Left);
            UsbGamepad.Press(1);
            UsbGamepad.Release(1);
            UsbKeyboard.Tap(UsbKey.A);
            System.Console.WriteLine($"done {UsbMouse.IsConnected} {UsbGamepad.IsConnected} {UsbKeyboard.IsConnected}");
            while (true)
            {
            }
            """;
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "Hid", "pico-usb", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 600);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("USB HID: keyboard (report 1, 9 bytes), mouse (report 2, 7 bytes), gamepad", run.Output);
        Assert.Contains(run.Output.Split('\n'), line => line.Contains("USB mouse: buttons none, X 30, Y -30", StringComparison.Ordinal)
            || line.Contains("X 30, Y -30", StringComparison.Ordinal));
        Assert.Contains(run.Output.Split('\n'), line => line.Contains("USB gamepad: buttons 1", StringComparison.Ordinal));
        Assert.Contains("USB keyboard typed \"a\"", run.Output);
        Assert.Contains("USB: done True True True", run.Output);
        Assert.DoesNotContain("USB error", run.Output);
    }

    /// <summary>A line of 40 bytes every 20 ms for a second, GPIO 2 high while Console.WriteLine runs.</summary>
    private const string Lines = """
        using ChipSharp.Hardware;

        Pin.Output(2);
        for (var i = 0; i < 50; i++)
        {
            Pin.Write(2, true);
            System.Console.WriteLine($"line {i:D2} 0123456789abcdefghijklmnopqrst");
            Pin.Write(2, false);
            Timing.DelayMilliseconds(20);
        }

        while (true)
        {
        }
        """;

    /// <summary>How long each Console.WriteLine took (GPIO 2's highs), by when it started.</summary>
    private static List<(double Start, double Length)> Writes(SimulatorRun run)
    {
        var writes = new List<(double, double)>();
        double? high = null;
        foreach (var change in run.Pins.Where(change => change.Pin == 2))
        {
            if (change.State == "high")
            {
                high = change.Milliseconds;
            }
            else if (change.State == "low" && high is { } start)
            {
                writes.Add((start, change.Milliseconds - start));
                high = null;
            }
        }

        return writes;
    }

    [SimulatorTheory]
    [InlineData("pico-usb")]
    [Rp2350InlineData("rp2350-zero-usb")]
    public async Task A_line_the_PC_does_not_take_blocks_100_ms_at_most_and_the_later_ones_none(string board)
    {
        var uf2 = await ChipBuilds.CliBuildAsync(Lines, "Lines", board, _scratch);
        var run = board == "pico-usb"
            ? await Rp2040Simulator.RunAsync(uf2, 1200, "--usb-pause", "300")
            : await Rp2350Run(uf2, 1200, "--usb-pause", "300");

        var writes = Writes(run);
        Assert.True(writes.Count >= 20, run.ToString());
        // before the pause, and the first ones after it while the 256-byte buffer still has room: at once
        Assert.All(writes.Where(write => write.Start < 300), write => Assert.True(write.Length < 5, $"{write}"));
        var blocked = writes.Where(write => write.Length >= 5).ToList();
        var one = Assert.Single(blocked);
        Assert.InRange(one.Length, 95, 130);
        Assert.True(one.Start > 300);
        // and every one after it at once (the port is taken as stalled until the PC reads again)
        Assert.All(writes.Where(write => write.Start > one.Start), write => Assert.True(write.Length < 5, $"{write}"));
    }

    [SimulatorFact]
    public async Task The_bytes_waiting_while_the_PC_paused_come_when_it_reads_again()
    {
        var uf2 = await ChipBuilds.CliBuildAsync(Lines, "Lines", "pico-usb", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 2400, "--usb-pause", "300-2000");

        // the lines from the port's opening (some 120 ms in: the ones before are dropped, as with no terminal) to the
        // pause come at once; what the console held when the PC stopped reading comes at 2000 ms, not before
        Assert.NotEmpty(PicoUsbSimulatorTests.Console(run));
        var lines = run.Output.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var resumed = lines.Select(line => UsbLine().Match(line)).Where(m => m.Success)
            .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        Assert.Contains(resumed, time => time >= 2000);
        Assert.DoesNotContain(resumed, time => time > 320 && time < 2000);
    }

    private static Task<SimulatorRun> Rp2350Run(string uf2, int milliseconds, params string[] options) =>
        Rp2350.Rp2350Simulator.RunAsync(uf2, milliseconds, options);

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] USB: ")]
    private static partial Regex UsbLine();
}
