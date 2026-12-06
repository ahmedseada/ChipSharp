using System.Globalization;
using System.Text;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The RP2350-Zero's console on its own USB port (the board "rp2350-zero-usb"), run in rp2350js through the chip's own
/// bootrom with tools/rp2040-sim's USB host (rp2350js has rp2040js's USB controller model, the same block): the device
/// the PC finds, the example's prompt, the output dropped before the port opens and whole after, a flood, a line from an
/// interrupt handler, and the 1200-baud touch's reboot into BOOTSEL through the bootrom's own reboot, while the program
/// runs, after it has ended, and after it has failed (the chip answers the PC for ever then). The programs are
/// <see cref="PicoUsbSimulatorTests"/>'s. Not yet tried on a real board.
/// </summary>
public sealed class Rp2350UsbSimulatorTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Rp2350SimulatorFact]
    public async Task The_PC_enumerates_the_console_and_the_example_answers_its_commands()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Examples, "rp2350zero-usb-serial", "Program.cs"));
        var run = await RunAsync(source, "Rp2350ZeroUsbSerial", 700, "--usb-send", @"\r@300ms", "--usb-send", "on\\r@400ms",
            "--usb-send", "status\\r@500ms", "--usb-send", "hello\\r\\n@600ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            [
                "USB attached, full speed",
                "USB bus reset",
                "USB SET_ADDRESS 5",
                "USB device 1209:0001, USB 2.00, class ef/02/01, endpoint 0 of 64 bytes",
                "USB configuration: 2 interfaces, CDC ACM (interface 0, data 1, with an interface association), notification IN " +
                "0x81, bulk IN 0x83 and OUT 0x02 of 64 bytes, 500 mA",
                "USB strings: manufacturer \"ChipSharp\", product \"ChipSharp RP2350-Zero\"",
                "USB SET_CONFIGURATION 1",
                "USB port opened: 115200 baud, DTR on",
            ],
            PicoUsbSimulatorTests.UsbSteps(run));
        Assert.Equal(
            ["", "ChipSharp on an RP2350-Zero, over USB. Commands: on, off, status", "> on", "LED on", "> status",
                "LED on, 2 commands", "> hello", "you said: hello"],
            PicoUsbSimulatorTests.Console(run));
        var led = run.Pins.Where(p => p.Pin == 15 && p.State is "low" or "high").ToList();
        Assert.Equal(["low", "high"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 400, 401);
        Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
    }

    [Rp2350SimulatorFact]
    public async Task The_output_before_the_port_opens_is_dropped_and_a_flood_and_an_interrupts_lines_come_whole()
    {
        var counts = await RunAsync(PicoUsbSimulatorTests.Counts, "Counts", 700, "--usb-open", "275");
        Assert.True(counts.ExitCode == 0, counts.ToString());
        Assert.Equal(["count 6", "count 7", "count 8", "count 9", "done"], PicoUsbSimulatorTests.Console(counts));
        Assert.DoesNotContain("USB error", counts.Output, StringComparison.Ordinal);

        var file = Path.Combine(_scratch, "flood.bin");
        var flood = await RunAsync(PicoUsbSimulatorTests.Flood, "Flood", 400, "--usb-file", file);
        Assert.True(flood.ExitCode == 0, flood.ToString());
        var expected = string.Concat(Enumerable.Range(0, 60)
            .Select(i => $"line {i:D2} 0123456789abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH\r\n")) + "end\r\n";
        Assert.Equal(expected, Encoding.ASCII.GetString(File.ReadAllBytes(file)));

        var ticks = await RunAsync(PicoUsbSimulatorTests.FromInterrupt, "FromInterrupt", 450);
        Assert.True(ticks.ExitCode == 0, ticks.ToString());
        Assert.Equal(
            [.. Enumerable.Range(2, 3).Select(i => $"tick {i} from the timer's interrupt, a line long enough to fill most of a packet")],
            PicoUsbSimulatorTests.Console(ticks));
    }

    /// <summary>
    /// The touch reboots the chip through the bootrom's reboot (found with rom_table_lookup, 'RB', RT_FLAG_FUNC_ARM_SEC:
    /// the harness catches its call), with pico-sdk's arguments: BOOTSEL and no return on success, 10 ms, no activity
    /// LED, both interfaces. While the program runs, after it has ended, and after it has failed: the program's end and
    /// its failure stop leave the chip answering the PC.
    /// </summary>
    [Rp2350SimulatorFact]
    public async Task The_1200_baud_touch_reboots_the_chip_into_BOOTSEL_while_it_runs_and_after_it_has_ended_or_failed()
    {
        foreach (var (source, name, at) in new[]
                 {
                     (PicoUsbSimulatorTests.Counts, "Counts", 300), (PicoUsbSimulatorTests.Counts, "Counts", 700),
                     (PicoUsbSimulatorTests.Fails, "Fails", 400),
                 })
        {
            var run = await RunAsync(source, name, 1000, "--usb-touch", at.ToString(CultureInfo.InvariantCulture));

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.InRange(PicoUsbSimulatorTests.Time(run, "reboot:") - PicoUsbSimulatorTests.Time(run, "USB detached"), 2, 2.1);
            Assert.Contains("reboot: rom_reboot(0x00000102, 0x0000000a, 0x00000000, 0x00000000): the chip restarts in BOOTSEL " +
                "mode, as the drive RP2350", run.Output, StringComparison.Ordinal);
            Assert.EndsWith("stopped: the program rebooted the chip through the bootrom's reboot, as the 1200-baud touch asks",
                run.Stopped, StringComparison.Ordinal);
            Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
            if (name == "Fails")
            {
                Assert.Equal(["before", "Unhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the " +
                    "array."], PicoUsbSimulatorTests.Console(run));
            }
            else
            {
                Assert.Equal(at > 500, PicoUsbSimulatorTests.Console(run).Contains("done"));
            }
        }
    }

    private async Task<SimulatorRun> RunAsync(string source, string name, int milliseconds, params string[] options)
    {
        var uf2 = PicoUsbSimulatorTests.BuildUf2(source, name, Path.Combine(_scratch, name), Targets.Load("rp2350-zero-usb"),
            new Rp2350Runtime());
        return await Rp2350Simulator.RunAsync(uf2, milliseconds, options);
    }
}
