using System.Diagnostics;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// Device mode on the STM32F103 (the Blue Pill) and the STM32F411 (the Black Pill) in Renode: I2cTarget on I2C1 (PB7,
/// PB6) and SpiPeripheral on SPI1 (PA4 to PA7), each program built as chipsharp build builds it, run by
/// tools/stm32-sim/device-mode.mjs. Renode's own I2C and SPI models are controllers only, so the run replaces them with
/// tools/stm32-sim/device-mode.cs's models of the two blocks as devices (with SPI1's two DMA channels and the RCC's
/// resets), written from the same manuals as the runtime, and a script as the bus's controller, byte by byte in virtual
/// time (400 kHz I2C, giving up on a clock held 1.1 ms, as ChipSharp's I2c does; SPI at the script's clock, the select on
/// PA4): it shows that the runtime does what the manuals say, not that a chip does. As DeviceModeSimulatorTests does on
/// the Pico and the Uno: an I2C write the target keeps and the reply a read then gets, an SPI transfer echoed one
/// transfer later. Then docs/hardware/i2c-target.md's and spi-peripheral.md's finer promises, seen from the controller's
/// side: a write then a read with a repeated start held until the program answers, a reply read twice (I2C: it stands;
/// SPI: it goes out once), the filler past a reply's end, 12 bytes written into an 8-byte buffer, a late device (a read
/// before any reply, an answer that takes 500 us, one that takes longer than the controller waits; on SPI a transfer
/// kept unread and the next one dropped whole), and Close and Open again. Never on a real board.
/// </summary>
public sealed class Stm32DeviceModeRenodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- As DeviceModeSimulatorTests: the target's write and reply, the peripheral's echo ----------------------------

    private const string I2cEcho = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static readonly byte[] Message = new byte[8];

            static void Main()
            {
                I2cTarget.Open(0, sda: 23, scl: 22, address: 66, Received, Reply);
                Console.WriteLine("device ready");
                while (true)
                {
                    var length = I2cTarget.Read(0, Message);
                    if (length == 2 && Message[0] == 7)
                    {
                        I2cTarget.Reply(0, Message[1], 42);
                        Console.WriteLine($"stored {Message[1]}");
                    }
                }
            }
        }
        """;

    private static string SpiEcho(int mode) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static readonly byte[] Transfer = new byte[8];

            static void Main()
            {
                SpiPeripheral.Open(0, sck: 5, tx: 6, rx: 7, select: 4, mode: {{mode}}, Received, Reply);
                Console.WriteLine("device ready");
                while (true)
                {
                    var length = SpiPeripheral.Read(0, Transfer);
                    if (length > 0)
                    {
                        SpiPeripheral.Reply(0, Transfer.AsSpan(0, length));
                        Console.WriteLine($"echo {length}");
                    }
                }
            }
        }
        """;

    /// <summary>
    /// The target at 66 answers its address and no other (a probe of each), keeps a write and replies to it from Main,
    /// and a read then gets the reply.
    /// </summary>
    [RenodeTheory]
    [RunsLong]
    [InlineData("bluepill")]
    [InlineData("blackpill-f411")]
    public async Task An_I2C_write_reaches_the_target_and_a_read_gets_its_reply(string target)
    {
        var elf = Build(I2cEcho, "I2cEcho", target);

        var run = await DeviceModeRun.RunAsync(target, elf, Path.Combine(_scratch, "run"), 30, i2c: """
            wait 1000
            w 66
            w 67
            w 66 7 200
            wait 2000
            r 66 2
            """);
        output.WriteLine(run.ToString());

        Assert.Equal(["w 66 ->", "w 67 -> no answer", "w 66 7 200 ->", "r 66 2 -> 200 42", "end"], run.I2c);
        Assert.Equal("device ready\r\nstored 200\r\n", run.Console);
    }

    /// <summary>
    /// Each transfer comes back from the peripheral one transfer later (the first finds no reply: filler), in a mode the
    /// Pico has (3) and one it has not (0); the model takes no notice of the mode, the runtime sets it.
    /// </summary>
    [RenodeTheory]
    [RunsLong]
    [InlineData("bluepill", 0)]
    [InlineData("blackpill-f411", 3)]
    public async Task An_SPI_transfer_comes_back_from_the_peripheral_one_transfer_later(string target, int mode)
    {
        var elf = Build(SpiEcho(mode), "SpiEcho" + mode, target);

        var run = await DeviceModeRun.RunAsync(target, elf, Path.Combine(_scratch, "run"), 30, spi: """
            wait 1000
            t 1000000 1 2 3
            wait 100
            t 1000000 4 5 6
            wait 100
            t 1000000 7 8 9
            """);
        output.WriteLine(run.ToString());

        Assert.Equal(
            ["t 1000000 1 2 3 -> 255 255 255", "t 1000000 4 5 6 -> 1 2 3", "t 1000000 7 8 9 -> 4 5 6", "end"], run.Spi);
        Assert.Equal("device ready\r\necho 3\r\necho 3\r\necho 3\r\n", run.Console);
    }

    // ---- The pages' examples: both buses at once, each answered from its handler -------------------------------------

    private const string PagesExamples = """
        using System;
        using ChipSharp.Hardware;

        I2cTarget.Open(0, sda: 23, scl: 22, address: 66, I2cReceived, I2cPrepared);
        SpiPeripheral.Open(0, sck: 5, tx: 6, rx: 7, select: 4, mode: 1, SpiReceived, SpiPrepared);
        Console.WriteLine("device ready");
        while (true)
        {
        }

        partial class Program
        {
            const byte StoreLevel = 1, AskLevel = 2;
            const byte Ready = 100;

            static readonly byte[] I2cReceived = new byte[8];
            static readonly byte[] I2cPrepared = new byte[8];
            static readonly byte[] SpiReceived = new byte[8];
            static readonly byte[] SpiPrepared = new byte[8];
            static volatile byte Level;
            static volatile byte SpiLevel;

            [Interrupt(Event.I2cTarget)]
            static void OnBus()
            {
                Bytes8 message = default;
                var length = I2cTarget.Read(0, message);
                if (length == 2 && message[0] == StoreLevel)
                {
                    Level = message[1];
                }
                else if (length == 1 && message[0] == AskLevel)
                {
                    I2cTarget.Reply(0, Level);
                }
            }

            [Interrupt(Event.SpiPeripheral)]
            static void OnTransfer()
            {
                Bytes8 message = default;
                var length = SpiPeripheral.Read(0, message);
                if (length == 2 && message[0] == StoreLevel)
                {
                    SpiLevel = message[1];
                }
                else if (length > 0 && message[0] == AskLevel)
                {
                    SpiPeripheral.Reply(0, Ready, SpiLevel);
                }
            }
        }
        """;

    /// <summary>
    /// i2c-target.md's and spi-peripheral.md's first examples, the I2C target and the SPI peripheral open at once, each
    /// answering from its [Interrupt] method (the runtime's I2C2 and SPI2 interrupts calling them) while Main spins: the
    /// level stored and asked for, on I2C with a write then a read (the answer the read after the question gets, and
    /// again on a second read: a reply stands), on SPI in the transfer after the question (Ready first).
    /// </summary>
    [RenodeTheory]
    [RunsLong]
    [InlineData("bluepill")]
    [InlineData("blackpill-f411")]
    public async Task The_pages_examples_answer_from_their_handlers_on_both_buses_at_once(string target)
    {
        var elf = Build(PagesExamples, "PagesExamples", target);

        var run = await DeviceModeRun.RunAsync(target, elf, Path.Combine(_scratch, "run"), 30, i2c: """
            wait 1000
            w 66 1 200
            wr 66 2 : 1
            r 66 1
            """, spi: """
            wait 1000
            t 1000000 1 77
            wait 50
            t 1000000 2
            wait 50
            t 1000000 0 0
            """);
        output.WriteLine(run.ToString());

        Assert.Equal(["w 66 1 200 ->", "wr 66 2 : 1 -> 200", "r 66 1 -> 200", "end"], run.I2c);
        Assert.Equal(["t 1000000 1 77 -> 255 255", "t 1000000 2 -> 255", "t 1000000 0 0 -> 100 77", "end"], run.Spi);
        Assert.Equal("device ready\r\n", run.Console);
    }

    // ---- The finer cases ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A target answered from Main's loop (i2c-target.md, "In Main's loop"): 1 stores a level, 2 asks for it (and 42), 3
    /// asks for it 500 us late, 4 three milliseconds late, longer than a controller waits, and 9 closes the bus and opens
    /// it again 5 ms later; anything else is printed, as much as Read gives.
    /// </summary>
    private const string I2cFiner = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static readonly byte[] Message = new byte[16];
            static byte Level;

            static void Main()
            {
                I2cTarget.Open(0, sda: 23, scl: 22, address: 66, Received, Reply);
                Console.WriteLine("device ready");
                while (true)
                {
                    var length = I2cTarget.Read(0, Message);
                    if (length == 0)
                    {
                        continue;
                    }

                    var command = Message[0];
                    if (command == 1 && length == 2)
                    {
                        Level = Message[1];
                    }
                    else if (command == 2)
                    {
                        I2cTarget.Reply(0, Level, 42);
                    }
                    else if (command == 3)
                    {
                        Timing.DelayMicroseconds(500);
                        I2cTarget.Reply(0, Level);
                    }
                    else if (command == 4)
                    {
                        Timing.DelayMilliseconds(3);
                        Console.WriteLine($"late reply {I2cTarget.Reply(0, Level)}");
                    }
                    else if (command == 9)
                    {
                        I2cTarget.Close(0);
                        Console.WriteLine("closed");
                        Timing.DelayMilliseconds(5);
                        I2cTarget.Open(0, sda: 23, scl: 22, address: 66, Received, Reply);
                        Console.WriteLine("open again");
                    }
                    else
                    {
                        Console.Write($"got {length}:");
                        for (var i = 0; i < length; i++)
                        {
                            Console.Write($" {Message[i]}");
                        }

                        Console.WriteLine();
                    }
                }
            }
        }
        """;

    /// <summary>
    /// i2c-target.md's promises, from the controller's side (each line the controller's message, then what it saw):
    /// <list type="bullet">
    /// <item>a late device: a read before the program has set any reply gets filler (255s);</item>
    /// <item>a write then a read with a repeated start (I2c.WriteRead's way): the read held at its address until Main has
    /// taken the write and answered, then the answer to that very write;</item>
    /// <item>a reply read twice: it stands, both reads get it; read past its end, the filler;</item>
    /// <item>12 bytes written into the 8-byte received buffer: all 12 acknowledged, the first 8 kept (Read gives 8), and
    /// the reply before it gone, a read then getting filler, never the answer to an older question;</item>
    /// <item>an answer 500 us late: the clock held that long, then the answer; one 3 ms late: the controller gives up
    /// after 1.1 ms, and the message repeated is answered (the program's late Reply took, for no read);</item>
    /// <item>Close: no answer at the address until Open again, after which the target answers as before.</item>
    /// </list>
    /// </summary>
    [RenodeTheory]
    [RunsLong]
    [InlineData("bluepill")]
    [InlineData("blackpill-f411")]
    public async Task The_I2C_target_holds_the_clock_repeats_its_reply_drops_what_does_not_fit_and_closes(string target)
    {
        var elf = Build(I2cFiner, "I2cFiner", target);

        var run = await DeviceModeRun.RunAsync(target, elf, Path.Combine(_scratch, "run"), 60, i2c: """
            wait 1000
            r 66 2
            w 66 1 200
            wait 200
            wr 66 2 : 2
            r 66 2
            r 66 4
            w 66 1 2 3 4 5 6 7 8 9 10 11 12
            wait 5000
            r 66 2
            wr 66 3 : 1
            wr 66 4 : 1
            wait 5000
            wr 66 2 : 2
            w 66 9
            wait 1000
            w 66 1 7
            wait 8000
            wr 66 2 : 2
            """);
        output.WriteLine(run.ToString());

        Assert.Equal(
            [
                "r 66 2 -> 255 255",
                "w 66 1 200 ->",
                "wr 66 2 : 2 -> 200 42",
                "r 66 2 -> 200 42",
                "r 66 4 -> 200 42 255 255",
                "w 66 1 2 3 4 5 6 7 8 9 10 11 12 ->",
                "r 66 2 -> 255 255",
                "wr 66 3 : 1 -> 200",
                "wr 66 4 : 1 -> gave up",
                "wr 66 2 : 2 -> 200 42",
                "w 66 9 ->",
                "w 66 1 7 -> no answer",
                "wr 66 2 : 2 -> 200 42",
                "end",
            ],
            run.I2c);
        Assert.InRange(run.Held("wr 66 3 : 1"), 500, 600);    // Main's 500 us, the clock held meanwhile
        Assert.InRange(run.Held("wr 66 4 : 1"), 1100, 1110);  // the controller's patience, then it gave up
        Assert.Equal("device ready\r\ngot 8: 1 2 3 4 5 6 7 8\r\nlate reply True\r\nclosed\r\nopen again\r\n", run.Console);
    }

    /// <summary>
    /// A peripheral answered from Main's loop: each transfer echoed (as much as Read gives) but 5, after which Main is
    /// busy for 2 ms, 6, which gets no reply, and 9, which closes the bus and opens it again 5 ms later; a transfer longer
    /// than 4 bytes is printed.
    /// </summary>
    private const string SpiFiner = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static readonly byte[] Transfer = new byte[16];

            static void Main()
            {
                SpiPeripheral.Open(0, sck: 5, tx: 6, rx: 7, select: 4, mode: 2, Received, Reply);
                Console.WriteLine("device ready");
                while (true)
                {
                    var length = SpiPeripheral.Read(0, Transfer);
                    if (length == 0)
                    {
                        continue;
                    }

                    var command = Transfer[0];
                    if (command == 5)
                    {
                        Timing.DelayMilliseconds(2);
                    }
                    else if (command == 9)
                    {
                        SpiPeripheral.Close(0);
                        Console.WriteLine("closed");
                        Timing.DelayMilliseconds(5);
                        SpiPeripheral.Open(0, sck: 5, tx: 6, rx: 7, select: 4, mode: 2, Received, Reply);
                        Console.WriteLine("open again");
                    }
                    else if (command != 6)
                    {
                        SpiPeripheral.Reply(0, Transfer.AsSpan(0, length));
                        if (length > 4)
                        {
                            Console.Write($"got {length}:");
                            for (var i = 0; i < length; i++)
                            {
                                Console.Write($" {Transfer[i]}");
                            }

                            Console.WriteLine();
                        }
                    }
                }
            }
        }
        """;

    /// <summary>
    /// spi-peripheral.md's promises, from the controller's side (each line the controller's transfer, then what it read):
    /// <list type="bullet">
    /// <item>a late device: the first transfer finds no reply, filler;</item>
    /// <item>the reply read past its end: filler after it;</item>
    /// <item>a reply read twice: it goes out once, the transfer after it reads filler;</item>
    /// <item>12 bytes into the 8-byte received buffer: Read gives the first 8, and their echo comes back with filler for
    /// the other 4;</item>
    /// <item>a transfer the program has not read yet (Main busy) is kept, and the next one is dropped whole: the echo that
    /// follows is the kept one's;</item>
    /// <item>Close: the controller is off (no byte sent, none taken) until Open again, after which the peripheral answers
    /// as before.</item>
    /// </list>
    /// </summary>
    [RenodeTheory]
    [RunsLong]
    [InlineData("bluepill")]
    [InlineData("blackpill-f411")]
    public async Task The_SPI_peripheral_sends_a_reply_once_drops_what_does_not_fit_or_comes_too_soon_and_closes(
        string target)
    {
        var elf = Build(SpiFiner, "SpiFiner", target);

        var run = await DeviceModeRun.RunAsync(target, elf, Path.Combine(_scratch, "run"), 60, spi: """
            wait 1000
            t 1000000 1 2 3
            wait 100
            t 1000000 4 5 6 7
            wait 100
            t 1000000 6
            wait 100
            t 1000000 0 0
            wait 100
            t 1000000 1 2 3 4 5 6 7 8 9 10 11 12
            wait 5000
            t 1000000 0 0 0 0 0 0 0 0 0 0 0 0
            wait 5000
            t 1000000 5
            wait 100
            t 1000000 21 22
            wait 100
            t 1000000 31 32
            wait 3000
            t 1000000 0 0
            wait 100
            t 1000000 9
            wait 500
            t 1000000 1 2
            wait 8000
            t 1000000 41 42
            wait 100
            t 1000000 0 0
            """);
        output.WriteLine(run.ToString());

        Assert.Equal(
            [
                "t 1000000 1 2 3 -> 255 255 255",
                "t 1000000 4 5 6 7 -> 1 2 3 255",
                "t 1000000 6 -> 4",
                "t 1000000 0 0 -> 255 255",
                "t 1000000 1 2 3 4 5 6 7 8 9 10 11 12 -> 0 0 255 255 255 255 255 255 255 255 255 255",
                "t 1000000 0 0 0 0 0 0 0 0 0 0 0 0 -> 1 2 3 4 5 6 7 8 255 255 255 255",
                "t 1000000 5 -> 0",
                "t 1000000 21 22 -> 255 255",
                "t 1000000 31 32 -> 255 255",
                "t 1000000 0 0 -> 21 22",
                "t 1000000 9 -> 0",
                "t 1000000 1 2 -> off off",
                "t 1000000 41 42 -> 255 255",
                "t 1000000 0 0 -> 41 42",
                "end",
            ],
            run.Spi);
        Assert.Equal("device ready\r\ngot 8: 1 2 3 4 5 6 7 8\r\ngot 8: 0 0 0 0 0 0 0 0\r\nclosed\r\nopen again\r\n",
            run.Console);
    }

    /// <summary><paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it: the .elf.</summary>
    private string Build(string source, string name, string target)
    {
        var folder = Path.Combine(_scratch, name + "-" + target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });
        Assert.EndsWith(".elf", result.OutputPath, StringComparison.Ordinal);
        return result.OutputPath;
    }
}

/// <summary>
/// What a run of tools/stm32-sim/device-mode.mjs saw: each script's lines, the time taken off and the I2C lines' "(held N
/// us)" too (<see cref="Held"/> has it), and the console.
/// </summary>
internal sealed partial record DeviceModeResult(int ExitCode, IReadOnlyList<string> I2c, IReadOnlyList<string> Spi,
    string Console, string Output)
{
    /// <summary>
    /// How long the target held the clock in the I2C message whose line starts with <paramref name="message"/>, in
    /// microseconds.
    /// </summary>
    public int Held(string message)
    {
        var line = Output.Split('\n').Select(DeviceModeRun.Untimed)
            .Single(text => text.StartsWith(message + " ->", StringComparison.Ordinal));
        return HeldFor().Match(line) is { Success: true } held
            ? int.Parse(held.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : 0;
    }

    public override string ToString() => $"exit {ExitCode}\n{Output}";

    [GeneratedRegex(@" \(held (\d+) us\)$")]
    internal static partial Regex HeldFor();
}

/// <summary>
/// Runs tools/stm32-sim/device-mode.mjs (node) on a program's .elf with the controller's scripts: Renode is the tests'
/// (<see cref="RenodeTools"/>, passed as CHIPSHARP_RENODE), a run at a time with the other Renode runs (two at most).
/// </summary>
internal static partial class DeviceModeRun
{
    public static async Task<DeviceModeResult> RunAsync(string target, string elf, string folder, int milliseconds,
        string? i2c = null, string? spi = null)
    {
        Directory.CreateDirectory(folder);
        var board = target switch
        {
            "bluepill" => "bluepill",
            "blackpill-f411" => "blackpill",
            _ => throw new ArgumentException($"tools/stm32-sim/device-mode.mjs has no board for '{target}'.",
                nameof(target)),
        };
        var start = new ProcessStartInfo(PicoTools.Node ?? "node")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        start.Environment["CHIPSHARP_RENODE"] =
            RenodeTools.Renode ?? throw new InvalidOperationException(RenodeTools.Missing);
        start.ArgumentList.Add(Path.Combine(Repository.Root, "tools", "stm32-sim", "device-mode.mjs"));
        start.ArgumentList.Add(board);
        start.ArgumentList.Add(elf);
        foreach (var (bus, script) in new[] { ("i2c", i2c), ("spi", spi) })
        {
            if (script is not null)
            {
                var file = Path.Combine(folder, bus + "-script.txt");
                await File.WriteAllTextAsync(file, script.ReplaceLineEndings("\n") + "\n");
                start.ArgumentList.Add("--" + bus);
                start.ArgumentList.Add(file);
            }
        }

        start.ArgumentList.Add("--ms");
        start.ArgumentList.Add(milliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture));

        await RenodeRun.Runs.WaitAsync();
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("node did not start.");
            KillOnClose.Add(process);
            var said = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("tools/stm32-sim/device-mode.mjs ran for more than 6 minutes.");
            }

            var text = (await said + await errors).ReplaceLineEndings("\n");
            return new DeviceModeResult(process.ExitCode, Section(text, "i2c"), Section(text, "spi"),
                Section(text, "console", timed: false) is { Count: > 0 } console
                    ? string.Join("\r\n", console) + "\r\n"
                    : "",
                text);
        }
        finally
        {
            RenodeRun.Runs.Release();
        }
    }

    /// <summary>The lines of the run's output under "--- <paramref name="name"/>", a script's with its time taken off.</summary>
    private static List<string> Section(string text, string name, bool timed = true)
    {
        var lines = text.Split('\n');
        var at = Array.IndexOf(lines, "--- " + name);
        if (at < 0)
        {
            return [];
        }

        return
        [
            .. lines.Skip(at + 1).TakeWhile(line => !line.StartsWith("--- ", StringComparison.Ordinal))
                .Where(line => line.Length > 0 && line != "(nothing)")
                .Select(line => timed ? DeviceModeResult.HeldFor().Replace(Untimed(line), "") : line.TrimEnd('\r')),
        ];
    }

    /// <summary>A script's line without its time.</summary>
    public static string Untimed(string line) => Timed().Replace(line.TrimEnd('\r'), "");

    /// <summary>A script line's time: the virtual milliseconds device-mode.cs writes first, right-aligned.</summary>
    [GeneratedRegex(@"^\s*\d+\.\d\s")]
    private static partial Regex Timed();
}
