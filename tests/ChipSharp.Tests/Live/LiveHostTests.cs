using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;
using ChipSharp.Live;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Live;

/// <summary>
/// The host's side of the live loader (src/ChipSharp.Live): the frames taken out of the console, the upload and its
/// retries against a board in C# (<see cref="FakeLoader"/>), the messages, the board's port, and chipsharp run.
/// </summary>
public sealed class LiveHostTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public LiveHostTests()
    {
        Directory.CreateDirectory(_scratch);
    }

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_parser_takes_frames_out_of_the_console_text_however_the_bytes_come()
    {
        var frame = LiveImages.Frame(LiveProtocol.Ack, 7, [1, 2, 3]);
        byte[] stream = [.. "héllo \xFF"u8, 0xFF, (byte)'C', (byte)'X', .. "\r\n"u8, .. frame, .. "après"u8];

        foreach (var piece in new[] { 1, 2, 5, stream.Length })
        {
            var parser = new LiveStreamParser();
            var text = new List<byte>();
            var frames = new List<LiveFrame>();
            for (var at = 0; at < stream.Length; at += piece)
            {
                parser.Feed(stream.AsSpan(at, Math.Min(piece, stream.Length - at)), bytes => text.AddRange(bytes.ToArray()), frames.Add);
            }

            Assert.Equal([.. "héllo \xFF"u8, 0xFF, (byte)'C', (byte)'X', .. "\r\n"u8, .. "après"u8], text);
            var only = Assert.Single(frames);
            Assert.Equal((LiveProtocol.Ack, (byte)7), (only.Type, only.Seq));
            Assert.Equal([1, 2, 3], only.Payload);
        }
    }

    [Fact]
    public void A_damaged_frame_is_dropped_and_counted()
    {
        var damaged = LiveImages.Frame(LiveProtocol.Ack, 1);
        damaged[^1] ^= 1;
        var parser = new LiveStreamParser();
        var frames = new List<LiveFrame>();
        var text = new StringBuilder();

        parser.Feed([.. damaged, .. "ok"u8, .. LiveImages.Frame(LiveProtocol.Ack, 2)], bytes => text.Append(Encoding.UTF8.GetString(bytes)), frames.Add);

        Assert.Equal(1, parser.Damaged);
        Assert.Equal("ok", text.ToString());
        Assert.Equal(2, Assert.Single(frames).Seq);
    }

    [Fact]
    public void An_upload_sends_begin_the_writes_in_order_verify_and_run()
    {
        var board = new FakeLoader();
        var image = LiveImage.Read(LiveImages.Text("hello", padding: 100), "hello.csbc");
        using var connection = new LiveConnection(board, _ => { });

        var info = connection.Hello()!;
        var result = LiveUploader.Upload(connection, info, image, "pico");

        Assert.True(result.Sent);
        Assert.Equal(image.Bytes, board.Program);
        Assert.Equal("HBWWWVR", string.Concat(board.Commands.Select(c => (char)c.Type)));
        Assert.Equal([0u, 64u, 128u], board.Commands.Where(c => c.Type == LiveProtocol.Write).Select(c => c.Number()));
    }

    [Fact]
    public void A_lost_answer_or_a_damaged_command_is_sent_again_and_taken_once()
    {
        var board = new FakeLoader { LoseAnswer = { (LiveProtocol.Write, 2) }, Damage = { (LiveProtocol.Verify, 1) } };
        var image = LiveImage.Read(LiveImages.Text("hello", padding: 100), "hello.csbc");
        using var connection = new LiveConnection(board, _ => { }) { AnswerTimeout = TimeSpan.FromMilliseconds(150) };

        LiveUploader.Upload(connection, connection.Hello()!, image, "pico");

        Assert.Equal(image.Bytes, board.Program);
        Assert.Equal("HBWWWWVVR", string.Concat(board.Commands.Select(c => (char)c.Type)));
        // the write sent again has the seq it had
        var writes = board.Commands.Where(c => c.Type == LiveProtocol.Write).ToList();
        Assert.Equal(writes[1].Seq, writes[2].Seq);
    }

    [Fact]
    public void A_program_the_firmware_refuses_says_to_reflash_and_the_program_before_stays()
    {
        var before = LiveImages.Text("before");
        var board = new FakeLoader();
        using var connection = new LiveConnection(board, _ => { });
        LiveUploader.Upload(connection, connection.Hello()!, LiveImage.Read(before, "before.csbc"), "uno");
        board.Refuse = LiveNak.RefusedMissing | (42u << 16);

        var e = Assert.Throws<ChipSharpException>(() =>
            LiveUploader.Upload(connection, connection.Hello()!, LiveImage.Read(LiveImages.Text("after"), "after.csbc"), "uno"));

        Assert.Equal("The firmware on the board cannot run this program: the program calls a runtime function the firmware does " +
            "not have (ABI index 42). To run it, re-flash the interpreter firmware (chipsharp flash --engine interpreter --live-loader -t uno " +
            "<program.dll>), then run chipsharp run --live again. The program before goes on running.", e.Message);
        Assert.Equal(before, board.Program);
    }

    [Fact]
    public void An_image_for_a_later_ABI_or_too_large_is_not_sent()
    {
        var board = new FakeLoader { Abi = 2, Capacity = 100 };
        using var connection = new LiveConnection(board, _ => { });
        var info = connection.Hello()!;

        var abi = Assert.Throws<ChipSharpException>(() =>
            LiveUploader.Upload(connection, info, LiveImage.Read(LiveImages.Text("x", abi: 3), "x.csbc"), "pico"));
        var big = Assert.Throws<ChipSharpException>(() =>
            LiveUploader.Upload(connection, info, LiveImage.Read(LiveImages.Text("x", padding: 100), "x.csbc"), "pico"));

        Assert.StartsWith("The program was compiled for ABI version 3, and the firmware on the board runs version 2: re-flash " +
            "the interpreter firmware (chipsharp flash --engine interpreter --live-loader -t pico", abi.Message, StringComparison.Ordinal);
        Assert.Equal("The program is 151 bytes of bytecode, and the board keeps 100 at most (in its flash): make it smaller.",
            big.Message);
        Assert.Equal("H", string.Concat(board.Commands.Select(c => (char)c.Type)));
    }

    [Fact]
    public void An_image_of_an_earlier_ABI_is_sent_to_a_later_firmware()
    {
        // the stable lists only grow at their ends: what an index of ABI 2 means, ABI 3 means too
        var board = new FakeLoader { Abi = 3 };
        using var connection = new LiveConnection(board, _ => { });
        var image = LiveImages.Text("from ABI 2", abi: 2);

        Assert.True(LiveUploader.Upload(connection, connection.Hello()!, LiveImage.Read(image, "old.csbc"), "pico").Sent);
        Assert.Equal(image, board.Program);
    }

    [Fact]
    public void The_program_the_board_runs_already_is_started_again_not_sent()
    {
        var board = new FakeLoader();
        var image = LiveImage.Read(LiveImages.Text("same"), "same.csbc");
        using var connection = new LiveConnection(board, _ => { });
        LiveUploader.Upload(connection, connection.Hello()!, image, "pico");

        var again = LiveUploader.Upload(connection, connection.Hello()!, image, "pico");
        var always = LiveUploader.Upload(connection, connection.Hello()!, image, "pico", always: true);

        Assert.False(again.Sent);
        Assert.True(always.Sent);
        Assert.Equal(3, board.Starts);
        Assert.Equal("HBWVRHRHBWVR", string.Concat(board.Commands.Select(c => (char)c.Type)));
    }

    [Fact]
    public void Firmware_without_the_loader_gets_the_message_to_flash_the_interpreter_firmware_first()
    {
        var program = Path.Combine(_scratch, "Blink.csbc");
        File.WriteAllBytes(program, LiveImages.Text("blink"));
        var silent = new FakeLoader { Answers = false };
        var talking = new FakeLoader { Answers = false };
        talking.Print("Hello from a program built ahead of time\r\n");

        var none = Assert.Throws<ChipSharpException>(() => Run(program, silent, watch: false, CancellationToken.None));
        var output = new StringWriter();
        var heard = Assert.Throws<ChipSharpException>(() => Run(program, talking, watch: false, CancellationToken.None, output));

        Assert.Equal("Nothing on COM99 answers the live loader: the firmware on the board has no loader or VM (or the board is " +
            "not on this port). Flash the interpreter firmware first: chipsharp flash --engine interpreter --live-loader -t pico " +
            "<program.dll>; then chipsharp run --live uploads programs to it without flashing again.", none.Message);
        Assert.StartsWith("The board on COM99 writes on its console, but its firmware has no live loader", heard.Message,
            StringComparison.Ordinal);
        Assert.Equal("Hello from a program built ahead of time\r\n", output.ToString());
    }

    [Fact]
    public async Task Run_live_uploads_the_program_again_each_time_its_file_changes_and_shows_its_console()
    {
        var program = Path.Combine(_scratch, "Blink.csbc");
        File.WriteAllBytes(program, LiveImages.Text("first"));
        var board = new FakeLoader();
        var output = new StringWriter();
        var status = new StringWriter();
        var statusLines = TextWriter.Synchronized(status);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var running = Task.Run(() => Run(program, board, watch: true, cancel.Token, output, statusLines));
        await Until(() => board.Program is not null, cancel.Token);
        board.Print("first runs\r\n");
        var second = LiveImages.Text("second");
        File.WriteAllBytes(program, second);
        await Until(() => board.Program is { } p && p.SequenceEqual(second), cancel.Token);
        // the board has the second program before the runner has its answer: stop only once the runner says so
        await Until(() =>
        {
            lock (statusLines)
            {
                return status.ToString().Contains("uploaded: 56 bytes", StringComparison.Ordinal);
            }
        }, cancel.Token);
        await cancel.CancelAsync();
        await running;

        Assert.Contains("first runs\r\n", output.ToString(), StringComparison.Ordinal);
        var lines = status.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("chipsharp: COM99: the interpreter firmware's live loader (protocol 1, ABI 2), programs of up to 4096 bytes " +
            "kept in its flash", lines[0]);
        Assert.StartsWith("chipsharp: Blink.csbc uploaded: 55 bytes in ", lines[1], StringComparison.Ordinal);
        Assert.Equal("chipsharp: Blink.csbc runs; its console follows. Build it again and it runs again; Ctrl+C to quit.", lines[2]);
        Assert.StartsWith("chipsharp: Blink.csbc uploaded: 56 bytes in ", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public void A_damaged_image_file_is_refused_before_anything_is_sent()
    {
        var image = LiveImages.Text("x");
        var cut = image[..^1];
        var damaged = image.ToArray();
        damaged[^1] ^= 1;

        Assert.Contains("does not start with \"CSBC\"", Assert.Throws<ChipSharpException>(() => LiveImage.Read("CSBX"u8.ToArray(), "a.csbc")).Message,
            StringComparison.Ordinal);
        Assert.Equal("'b.csbc' is 50 bytes long, but its header says 51: it is cut short or has bytes after it.",
            Assert.Throws<ChipSharpException>(() => LiveImage.Read(cut, "b.csbc")).Message);
        Assert.StartsWith("'c.csbc' is damaged: its CRC is 0x", Assert.Throws<ChipSharpException>(() => LiveImage.Read(damaged, "c.csbc")).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_port_is_the_one_the_boards_flasher_would_find()
    {
        SerialPortInfo uno = new("COM3", "Arduino Uno", 0x2341, 0x0043);
        SerialPortInfo esp = new("COM4", "USB JTAG/serial debug unit", 0x303a, 0x1001);
        SerialPortInfo wch = new("COM5", "WCH-LinkE", 0x1a86, 0x8010);
        SerialPortInfo probe = new("COM6", "Debug Probe", 0x2e8a, 0x000c);
        SerialPortInfo bluetooth = new("COM7", "Standard Serial over Bluetooth link");
        SerialPortInfo[] all = [uno, esp, wch, probe, bluetooth];

        Assert.Equal("COM3", LivePorts.Choose(Targets.Load("uno"), all));
        Assert.Equal("COM4", LivePorts.Choose(Targets.Load("esp32c5-devkitc"), all));
        Assert.Equal("COM5", LivePorts.Choose(Targets.Load("ch32v003-evt"), all));
        Assert.Equal("COM6", LivePorts.Choose(Targets.Load("pico"), all));
        var none = Assert.Throws<ChipSharpException>(() => LivePorts.Choose(Targets.Load("stm8s103-board"), [bluetooth]));
        Assert.Equal("None of the serial ports looks like the board's console (COM7 (Standard Serial over Bluetooth link)): the " +
            "STM8S103's console is UART1, PD5 (TX) and PD6 (RX): wire a USB-to-UART adapter to them (its RX to PD5, its TX to " +
            "PD6, GND to GND), or give its port with --port, e.g. --port COM7.", none.Message);
    }

    [Fact]
    public async Task Run_needs_a_board_with_the_live_loader_and_compiles_a_dll_to_bytecode_for_it()
    {
        var program = Path.Combine(_scratch, "Blink.csbc");
        File.WriteAllBytes(program, LiveImages.Text("blink"));
        var dll = CSharpCompiler.CompileToFile("""
            class Program
            {
                static void Main() => System.Console.WriteLine("hello");
            }
            """, Path.Combine(_scratch, "Hello.dll"));

        var noBoard = await ChipSharpCli.RunAsync("run", program, "--live");
        var noLoader = await ChipSharpCli.RunAsync("run", program, "-t", "pfs154-bare");
        // compiled to bytecode for the Pico, then the port given is not there
        var compiled = await ChipSharpCli.RunInAsync(_scratch, "run", dll, "-t", "pico", "--port", "COM250");

        Assert.Equal(1, noBoard.ExitCode);
        Assert.Equal("error: chipsharp run needs the board the interpreter firmware is on, with -t (e.g. -t pico): the boards " +
            "with the live loader: atmega328p-bare, atmega328p-bare-16mhz, ch32v003-core, ch32v003-evt, esp32c5-devkitc, esp32c5-mini, " +
            "nano, nano-old-bootloader, pico, pico-usb, pico-w, rp2040-w25q128, rp2040-w25q128-usb, stm8s103-board, " +
            "uno.",
            noBoard.Error.Trim());
        Assert.StartsWith("error: Target 'pfs154-bare' has no live loader (its runtime, padauk, has none)", noLoader.Error,
            StringComparison.Ordinal);
        Assert.StartsWith("error: Cannot open COM250", compiled.Error, StringComparison.Ordinal);
        var image = LiveImage.Read(File.ReadAllBytes(Path.Combine(_scratch, "chipsharp-output", "pico", "Hello.csbc")), "Hello.csbc");
        // it calls none of ABI 3's functions: an image of ABI 2, which a firmware of either version runs
        Assert.Equal(2u, image.Abi);
    }

    private static void Run(string program, FakeLoader board, bool watch, CancellationToken cancellationToken,
        TextWriter? output = null, TextWriter? status = null) =>
        LiveRunner.Run(new LiveRunOptions
        {
            ProgramPath = program, Target = Targets.Load("pico"), Port = "COM99", Watch = watch,
            WatchInterval = TimeSpan.FromMilliseconds(50),
        }, File.ReadAllBytes, _ => board, () => [], output ?? TextWriter.Null, status ?? TextWriter.Null, cancellationToken);

    private static async Task Until(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            await Task.Delay(20, cancellationToken);
        }
    }
}
