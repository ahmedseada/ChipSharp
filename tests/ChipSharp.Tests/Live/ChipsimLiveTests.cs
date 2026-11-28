using ChipSharp.Live;
using ChipSharp.Simulators;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Live;

/// <summary>
/// The live loader on the chips chipsim simulates: the CH32V003 (its flash, fast page erase and programming), the
/// ESP32-C5 (the SPI flash through the ROM's functions, on its USB Serial/JTAG console) and the STM8S103 (its data
/// EEPROM, word programming); the host's frames sent at their times, the answers and the program's console read back.
/// </summary>
public sealed class ChipsimLiveTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Each chip's board, console port, the most a write carries, how long apart frames go, and its store's lines.</summary>
    private static readonly Dictionary<string, (string Port, int Chunk, double Gap, string Store)> Chips = new()
    {
        ["ch32v003-evt"] = ("USART1", 64, 30, "flash: programmed 64 bytes"),
        ["esp32c5-devkitc"] = ("USB", 256, 80, "flash: wrote 256 bytes"),
        ["stm8s103-board"] = ("UART1", 32, 70, "EEPROM: programmed 4 bytes"),
    };

    [Ch32v003Fact]
    public void An_upload_runs_in_place_of_the_built_in_program_on_the_CH32V003() => Uploads("ch32v003-evt");

    [Esp32c5Fact]
    public void An_upload_runs_in_place_of_the_built_in_program_on_the_Esp32c5() => Uploads("esp32c5-devkitc");

    [SdccFact]
    public void An_upload_runs_in_place_of_the_built_in_program_on_the_STM8S103() => Uploads("stm8s103-board");

    [Ch32v003Fact]
    public void A_damaged_write_is_refused_on_the_CH32V003() => RefusesDamage("ch32v003-evt");

    [Esp32c5Fact]
    public void A_damaged_write_is_refused_on_the_Esp32c5() => RefusesDamage("esp32c5-devkitc");

    [SdccFact]
    public void A_damaged_write_is_refused_on_the_STM8S103() => RefusesDamage("stm8s103-board");

    [Ch32v003Fact]
    public void The_CH32V003_starts_with_the_uploaded_program_after_a_reset() => Keeps("ch32v003-evt");

    [Esp32c5Fact]
    public void The_Esp32c5_starts_with_the_uploaded_program_after_a_reset() => Keeps("esp32c5-devkitc");

    [SdccFact]
    public void The_STM8S103_starts_with_the_uploaded_program_after_a_reset() => Keeps("stm8s103-board");

    [Ch32v003Fact]
    public void The_firmware_refuses_what_it_cannot_run_and_the_program_before_runs_on()
    {
        var firmware = LiveFirmware.ForChipsim("ch32v003-evt", _scratch, LiveImages.Text("built-in"));
        (ushort, uint) pinWrite = (3, LiveImages.VoidIntInt);
        (byte[] Image, uint Refusal)[] cases =
        [
            (LiveImages.Text("other ABI", abi: 3), LiveNak.RefusedAbi | (3u << 16)),
            (LiveImages.Text("format 3", version: 3), LiveNak.RefusedFormat | (3u << 16)),
            (LiveImages.Text("not in the ABI", externals: [pinWrite, (0xFFFF, 0)]), LiveNak.RefusedExternal | (1u << 16)),
            (LiveImages.Text("missing", externals: [(200, LiveImages.VoidInt)]), LiveNak.RefusedMissing | (200u << 16)),
            (LiveImages.Text("other parameters", externals: [(3, LiveImages.VoidInt)]), LiveNak.RefusedSignature | (3u << 16)),
            (LiveImages.Text("an opcode", flags: 0x8000 | LiveImage.SmallFlag), LiveNak.RefusedOpcode | (0xEEu << 16)),
        ];

        foreach (var (image, refusal) in cases)
        {
            var (run, frames, text) = Run("ch32v003-evt", firmware, 600, LiveImages.Upload(image, 64, run: false));

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Equal(LiveProtocol.Nak, frames[^1].Type);
            var nak = LiveNak.Parse(frames[^1].Payload)!;
            Assert.Equal((LiveNak.Refused, refusal), (nak.Reason, nak.Number));
            Assert.EndsWith("built-in\r\n", text, StringComparison.Ordinal);
        }

        // and one whose externals the firmware has, with their signatures, runs
        var good = Run("ch32v003-evt", firmware, 600,
            LiveImages.Upload(LiveImages.Text("pins", externals: [(0, LiveImages.VoidInt), pinWrite], flags: 0), 64));
        Assert.Equal(LiveProtocol.Ack, good.Frames[^1].Type);
        Assert.EndsWith("pins\r\n", good.Text, StringComparison.Ordinal);
    }

    [Ch32v003Fact]
    public void Stop_halts_the_program_run_starts_it_again_and_a_write_sent_twice_is_taken_once()
    {
        var firmware = LiveFirmware.ForChipsim("ch32v003-evt", _scratch, LiveImages.Text("built-in"));
        var image = LiveImages.Text("uploaded", padding: 40);
        var upload = LiveImages.Upload(image, 64);
        // the first write again (its answer lost), with the same seq; a write too far; then the rest
        List<byte[]> frames =
        [
            LiveImages.Frame(LiveProtocol.Stop, 1),
            LiveImages.Frame(LiveProtocol.Run, 2),
            upload[1],
            upload[2],
            upload[2],
            LiveImages.Frame(LiveProtocol.Write, 9, LiveProtocol.WritePayload(150, [1, 2, 3])),
            .. upload[3..],
            LiveImages.Frame(LiveProtocol.Hello, 20),
        ];

        var (run, answers, text) = Run("ch32v003-evt", firmware, 900, frames);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("a#1 a#2 a#2 a#3 a#3 n#9(6) a#4 a#5 a#6 i#20", LiveImages.Answers(answers));
        Assert.Equal(64u, answers[3].Number());
        Assert.Equal(64u, answers[4].Number());
        var info = LiveInfo.Parse(answers[^1].Payload)!;
        Assert.Equal((LiveState.Running, LiveProgramSource.Uploaded, (uint)image.Length), (info.State, info.Source, info.ProgramLength));
        // the built-in program, stopped at 100 ms (stop), started again at 130 ms (run), then the upload
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("uploaded", lines[^1]);
        Assert.Equal("built-in", lines[0]);
        var times = run.Times("USART1: built-in");
        Assert.DoesNotContain(times, time => time is > 101 and < 129);
    }

    [Ch32v003Fact]
    public void The_consoles_own_input_reaches_the_program_between_the_frames()
    {
        var firmware = LiveFirmware.ForChipsim("ch32v003-evt", _scratch, LiveImages.Text("built-in"));
        var upload = LiveImages.Upload(LiveImages.Text("uploaded"), 64);
        // text, then 0xFF and "CS" that do not start a frame, then an upload, then more text
        List<byte[]> sends = ["hi"u8.ToArray(), [0xFF, (byte)'C', (byte)'S', (byte)'!'], .. upload, "ok"u8.ToArray()];

        var (run, frames, text) = Run("ch32v003-evt", firmware, 700, sends);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("i#1 a#2 a#3 a#4 a#5", LiveImages.Answers(frames));
        Assert.Contains("<h><i>", text, StringComparison.Ordinal);
        // the 0xFF echoed is no UTF-8: the text has U+FFFD for it
        Assert.Contains("<�><C><S><!>", text, StringComparison.Ordinal);
        Assert.Contains("<o><k>", text, StringComparison.Ordinal);
        Assert.EndsWith("uploaded\r\n", text, StringComparison.Ordinal);
    }

    private void Uploads(string board)
    {
        var (_, chunk, _, store) = Chips[board];
        var firmware = LiveFirmware.ForChipsim(board, _scratch, LiveImages.Text("built-in program"));

        var (run, frames, text) = Run(board, firmware, 1000, LiveImages.Upload(LiveImages.Text("uploaded program"), chunk));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.All(frames, frame => Assert.NotEqual(LiveProtocol.Nak, frame.Type));
        Assert.Equal(LiveProtocol.Info, frames[0].Type);
        var info = LiveInfo.Parse(frames[0].Payload)!;
        Assert.Equal((chunk, LiveProgramSource.BuiltIn, 2u), (info.MaxWrite, info.Source, info.Abi));
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("built-in program", lines[0]);
        Assert.Equal("uploaded program", lines[^1]);
        Assert.Contains(store, run.Output, StringComparison.Ordinal);
    }

    private void RefusesDamage(string board)
    {
        var (_, chunk, _, _) = Chips[board];
        var firmware = LiveFirmware.ForChipsim(board, _scratch, LiveImages.Text("built-in program"));

        var (run, frames, text) = Run(board, firmware, 1000,
            LiveImages.Upload(LiveImages.Text("uploaded program"), chunk, damage: i => i == 2));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.StartsWith("i#1 a#2 n#3(1)", LiveImages.Answers(frames), StringComparison.Ordinal);
        Assert.DoesNotContain("uploaded program", text, StringComparison.Ordinal);
        Assert.EndsWith("built-in program\r\n", text, StringComparison.Ordinal);
    }

    private void Keeps(string board)
    {
        var (_, chunk, _, _) = Chips[board];
        var firmware = LiveFirmware.ForChipsim(board, _scratch);
        var kept = Path.Combine(_scratch, "kept.bin");

        var first = Run(board, firmware, 1000, LiveImages.Upload(LiveImages.Text("kept"), chunk), kept);
        var second = Run(board, firmware, 60, [], kept);

        Assert.StartsWith("no program\r\n", first.Text, StringComparison.Ordinal);
        Assert.StartsWith("kept\r\n", second.Text, StringComparison.Ordinal);
    }

    /// <summary>Runs <paramref name="firmware"/> with <paramref name="frames"/> sent from 100 ms on, the chip's gap apart.</summary>
    private static (SimulationResult Run, List<LiveFrame> Frames, string Text) Run(string board, string firmware,
        double milliseconds, IReadOnlyList<byte[]> frames, string? kept = null)
    {
        var (port, _, gap, _) = Chips[board];
        var run = Simulation.Run(new SimulationOptions
        {
            Chip = board switch
            {
                "ch32v003-evt" => "ch32v003",
                "esp32c5-devkitc" => "esp32c5",
                _ => "stm8s103",
            },
            Image = firmware,
            Milliseconds = milliseconds,
            Sends = [.. frames.Select((frame, i) => new SerialSend(frame, 100 + gap * i, port))],
            FlashFile = kept,
        });
        var (answers, text) = LiveImages.Split(run.SerialOf(port));
        return (run, answers, text);
    }
}
