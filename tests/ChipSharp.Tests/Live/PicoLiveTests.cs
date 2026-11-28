using System.Globalization;
using ChipSharp.Live;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Live;

/// <summary>
/// The live loader on the Pico, in rp2040js (tools/rp2040-sim, its stand-in boot ROM's flash functions): the host's
/// frames come on UART0 at their times, the answers and the program's console go out on it, and the program is kept in
/// the flash after the firmware (<see cref="LiveFirmware"/>).
/// </summary>
public sealed class PicoLiveTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task An_upload_runs_in_place_of_the_built_in_program_without_reflashing()
    {
        var firmware = LiveFirmware.Pico(_scratch, LiveImages.Text("built-in program"));

        var run = await Run(firmware, 900, LiveImages.Upload(LiveImages.Text("uploaded program"), 128));

        var (frames, text) = LiveImages.Split(run.Uart0);
        Assert.True(run.ExitCode == 0, run.ToString());
        // hello, begin, two writes (132 bytes), verify, run
        Assert.Equal("i#1 a#2 a#3 a#4 a#5 a#6", LiveImages.Answers(frames));
        var info = LiveInfo.Parse(frames[0].Payload)!;
        Assert.Equal((LiveProtocol.Version, LiveStoreKind.Flash, 256, 65536u - 12, 1u, LiveState.Running, LiveProgramSource.BuiltIn),
            (info.Protocol, info.Store, info.MaxWrite, info.Capacity, info.Abi, info.State, info.Source));
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("built-in program", lines[0]);
        Assert.Equal("uploaded program", lines[^1]);
        var first = Array.IndexOf(lines, "uploaded program");
        Assert.True(first > 3, text);
        Assert.All(lines[first..], line => Assert.Equal("uploaded program", line));
        Assert.Contains("flash: erased 4096 bytes", run.Output);
        Assert.Contains("flash: programmed 256 bytes", run.Output);
    }

    [SimulatorFact]
    public async Task A_damaged_write_is_refused_and_the_program_before_runs_on()
    {
        var firmware = LiveFirmware.Pico(_scratch, LiveImages.Text("built-in program"));

        // the first write's CRC damaged (and not sent again): a nak for it, the next writes are not the next one, verify
        // finds bytes missing, and run starts the program there is again
        var run = await Run(firmware, 700, LiveImages.Upload(LiveImages.Text("uploaded program", padding: 200), 128,
            damage: i => i == 2));

        var (frames, text) = LiveImages.Split(run.Uart0);
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("i#1 a#2 n#3(1) n#4(6) n#5(6) n#6(4) a#7", LiveImages.Answers(frames));
        Assert.DoesNotContain("uploaded program", text, StringComparison.Ordinal);
        Assert.EndsWith("built-in program\r\n", text, StringComparison.Ordinal);
    }

    [SimulatorFact]
    public async Task The_uploaded_program_is_what_the_board_starts_with_after_a_reset()
    {
        var builtIn = LiveImages.Text("built-in program");
        var firmware = LiveFirmware.Pico(_scratch, builtIn);
        var flash = Path.Combine(_scratch, "flash.bin");

        var first = await Run(firmware, 600, LiveImages.Upload(LiveImages.Text("kept in flash"), 256), flash);
        var second = await Run(firmware, 100, [], flash);

        Assert.True(first.ExitCode == 0, first.ToString());
        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.StartsWith("kept in flash\r\n", LiveImages.Split(second.Uart0).Text, StringComparison.Ordinal);
    }

    /// <summary>Runs the firmware with <paramref name="frames"/> sent on UART0 from 100 ms on, one every 60 ms.</summary>
    private async Task<SimulatorRun> Run(PicoProgram firmware, int milliseconds, IReadOnlyList<byte[]> frames, string? flash = null)
    {
        var options = new List<string>();
        for (var i = 0; i < frames.Count; i++)
        {
            var file = Path.Combine(_scratch, string.Create(CultureInfo.InvariantCulture, $"frame{i}.bin"));
            await File.WriteAllBytesAsync(file, frames[i]);
            options.AddRange(["--send-file", string.Create(CultureInfo.InvariantCulture, $"0={file}@{100 + 60 * i}ms")]);
        }

        if (flash is not null)
        {
            options.AddRange(["--flash-file", flash]);
        }

        return await Rp2040Simulator.RunAsync(firmware.Uf2, milliseconds, [.. options]);
    }
}
