using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// ThreadNetwork on the nRF52840 in Renode: the images <c>chipsharp build</c> makes, with OpenThread and Nordic's radio driver
/// as they are, on emulated boards that share one air (Renode's IEEE 802.15.4 medium).
/// <para>
/// Renode's own nRF52840 cannot send an IEEE 802.15.4 frame to its end, so three of its models are changed ones here
/// (Models/, each with Renode's MIT header and what was changed): the radio, the timers and the PPI. What this shows is the
/// software: the driver, OpenThread, ChipSharp's port and the settings in the flash work together. It does not show the
/// chip's own times: the emulated core takes one cycle for an instruction, the crystal starts at once, a page is erased in
/// no time and the air loses nothing. A board that lets others in by a code is not here either, as ThreadNetwork has no call
/// for it: JoinWithCode is run where nobody answers.
/// </para>
/// </summary>
public sealed partial class Nrf52840ThreadRenodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>Makes a network, prints its credentials, and sends each message back to whoever sent it.</summary>
    private const string First = """
        using System;
        using ChipSharp.Hardware;

        ThreadNetwork.Open(5683);
        Console.WriteLine($"create {ThreadNetwork.Create("ChipSharp")} {ThreadNetwork.Error} {ThreadNetwork.State}");
        Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
        var count = ThreadNetwork.Export(text);
        for (var i = 0; i < count; i++)
        {
            Console.Write(text[i]);
        }

        Console.WriteLine();

        """ + Echo;

    /// <summary>The first board's rest: each message back to whoever sent it.</summary>
    private const string Echo = """
        Span<byte> data = stackalloc byte[64];
        while (true)
        {
            var n = ThreadNetwork.Receive(data, out var from, out var port);
            if (n > 0)
            {
                ThreadNetwork.Send(from, port, data[..n]);
            }

            Timing.DelayMilliseconds(5);
        }
        """;

    /// <summary>Takes the first line that is a network's credentials, joins in ROLE, and sends ten messages to everyone.</summary>
    private const string Second = """
        using System;
        using ChipSharp.Hardware;

        ThreadNetwork.Open(5683);
        Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
        int count;
        do
        {
            count = 0;
            for (var key = Console.Read(); key is not ('\r' or '\n'); key = Console.Read())
            {
                if (count < text.Length)
                {
                    text[count++] = (char)key;
                }
            }
        }
        while (count <= 40 || !ThreadNetwork.Import(text[..count]));

        Console.WriteLine($"join {ThreadNetwork.Join(ThreadRole.ROLE)} {ThreadNetwork.Error}");

        """ + Ask;

    /// <summary>The second board's rest: ten messages to everyone, and how many came back.</summary>
    private const string Ask = """
        Span<byte> data = stackalloc byte[20];
        var sent = 0;
        var back = 0;
        for (var round = 0; round < 15; round++)
        {
            data[0] = (byte)sent;
            if (sent < 10 && ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, data))
            {
                sent++;
            }

            for (var i = 0; i < 40; i++)
            {
                if (ThreadNetwork.Receive(data, out _) == 20)
                {
                    back++;
                }

                Timing.DelayMilliseconds(5);
            }
        }

        Console.WriteLine($"sent {sent}, answers {back}, connected {ThreadNetwork.IsConnected}");
        """;

    /// <summary>Makes a network and lets one board in by its code; then as <see cref="First"/>.</summary>
    private const string Adds = """
        using System;
        using ChipSharp.Hardware;

        ThreadNetwork.Open(5683);
        Console.WriteLine($"create {ThreadNetwork.Create("ChipSharp")} {ThreadNetwork.Error} {ThreadNetwork.State}");
        Console.WriteLine($"add {ThreadNetwork.AddWithCode("J01NME", 60_000)} {ThreadNetwork.Error}");

        """ + Echo;

    /// <summary>Joins by that code, and nothing else of the network's is given to it; then as <see cref="Second"/>.</summary>
    private const string Joins = """
        using System;
        using ChipSharp.Hardware;

        ThreadNetwork.Open(5683);
        Console.WriteLine($"join {ThreadNetwork.JoinWithCode("J01NME", ThreadRole.EndDevice, 60_000)} {ThreadNetwork.Error}");

        """ + Ask;

    [ThreadRenodeFact]
    public Task Two_boards_talk_the_second_a_router_that_joined_with_the_firsts_credentials() => JoinedAsync("Router", "a router");

    [ThreadRenodeFact]
    public Task Two_boards_talk_the_second_an_end_device() => JoinedAsync("EndDevice", "an end device");

    private async Task JoinedAsync(string role, string built)
    {
        var (one, two) = await TwoBoardsAsync(Build(First, "First", "a router"),
            Build(Second.Replace("ROLE", role, StringComparison.Ordinal), "Second", built), 20_000);

        Assert.StartsWith("create True None Leader\r\n", one, StringComparison.Ordinal);
        Assert.Equal("join True None\r\nsent 10, answers 10, connected True\r\n", two);
    }

    /// <summary>One code on both boards and nothing else: AddWithCode on the first, JoinWithCode on the second, and they talk.</summary>
    [ThreadRenodeFact]
    public async Task One_board_adds_another_by_its_code_and_they_talk()
    {
        var (one, two) = await TwoBoardsAsync(Build(Adds, "Adds", "a router that adds boards by code too"),
            Build(Joins, "Joins", "an end device that joins by code too"), 40_000);

        Assert.Equal("create True None Leader\r\nadd True None\r\n", one);
        Assert.Equal("join True None\r\nsent 10, answers 10, connected True\r\n", two);
    }

    /// <summary>
    /// Runs two boards on one air for <paramref name="milliseconds"/> of their time: what each said. Joining takes a second,
    /// and 7 in about one run of 50, when OpenThread finds no router at its first look and looks again: the time has room for it.
    /// </summary>
    private async Task<(string First, string Second)> TwoBoardsAsync(string first, string second, int milliseconds)
    {
        var said = Path.Combine(_scratch, "second.txt");
        var folder = Path.Combine(_scratch, "renode");

        // the second board on the same air, its console's input the first one's output (a wire from TX to RX)
        var run = await RenodeRun.RunAsync(new RenodeOptions(Machine(folder), first, milliseconds)
        {
            Commands =
            [
                "emulation CreateIEEE802_15_4Medium \"air\"", "emulation CreateUARTHub \"wire\"",
                "connector Connect sysbus.radio air", "connector Connect sysbus.uart0 wire", "cpu PerformanceInMips 64",
                "mach create \"second\"",
                $"machine LoadPlatformDescription @{Slashes(Path.Combine(folder, "nrf52840-supermini.repl"))}",
                $"sysbus LoadELF @{Slashes(second)}", "cpu VectorTableOffset 0x26000",
                "connector Connect sysbus.radio air", "connector Connect sysbus.uart0 wire", "cpu PerformanceInMips 64",
                $"uart0 CreateFileBackend @{Slashes(said)} true",
                "mach set \"nrf52840-supermini\"", "emulation SetGlobalQuantum \"0.0001\"",
            ],
        }, folder);
        var answers = await File.ReadAllTextAsync(said);
        output.WriteLine(Credentials().Replace(run.Text(), "(credentials)"));
        output.WriteLine(answers);
        return (run.Text(), answers);
    }

    /// <summary>
    /// The network is in the flash (OpenThread's settings through ot-nrf528xx's flash_nosd.c), and what the program stores
    /// there itself leaves it alone: the board is reset, and joins with nothing given to it.
    /// </summary>
    [ThreadRenodeFact]
    public async Task After_a_restart_a_board_has_its_network_and_its_stored_bytes()
    {
        var program = Build("""
            using System;
            using ChipSharp.Hardware;

            Span<byte> stored = stackalloc byte[4];
            Storage.Read(Storage.Size - Storage.EraseSize, stored);
            Console.WriteLine($"network {ThreadNetwork.HasNetwork}, stored {stored[0]}");
            if (ThreadNetwork.HasNetwork)
            {
                Console.WriteLine($"join {ThreadNetwork.Join(ThreadRole.Router)} {ThreadNetwork.Error} {ThreadNetwork.State}");
            }
            else
            {
                Console.WriteLine($"create {ThreadNetwork.Create("ChipSharp")} {ThreadNetwork.Error} {ThreadNetwork.State}");
            }

            stored[0] = 7;
            Console.WriteLine($"{Storage.Erase(Storage.Size - Storage.EraseSize, Storage.EraseSize)} {Storage.Write(Storage.Size - Storage.EraseSize, stored)}");
            while (true)
            {
                Timing.DelayMilliseconds(100);
            }
            """, "Keeps", "a router");
        var said = Path.Combine(_scratch, "said.txt");
        var folder = Path.Combine(_scratch, "renode");

        await RenodeRun.RunAsync(new RenodeOptions(Machine(folder), program, 60_000)
        {
            Commands =
            [
                "emulation CreateIEEE802_15_4Medium \"air\"", "connector Connect sysbus.radio air", "cpu PerformanceInMips 64",
                $"uart0 CreateFileBackend @{Slashes(said)} true", "emulation SetAdvanceImmediately true",
                "emulation RunFor \"14\"", "machine Reset", "cpu VectorTableOffset 0x26000",
            ],
        }, folder);
        var text = await File.ReadAllTextAsync(said);
        output.WriteLine(text);

        Assert.Equal("network False, stored 0\r\ncreate True None Leader\r\nTrue True\r\n" +
            "network True, stored 7\r\njoin True None Leader\r\nTrue True\r\n", text);
    }

    /// <summary>
    /// A code where no board lets one in ends at its time, and a call that would wait for OpenThread's loop while the program
    /// holds the interrupts off stops it with a message, as on the ESP32-C6, not for ever.
    /// </summary>
    [ThreadRenodeFact]
    public async Task A_code_nobody_answers_ends_in_time_and_a_call_with_the_interrupts_off_says_why_it_stops()
    {
        var program = Build("""
            using System;
            using ChipSharp.Hardware;

            Span<char> code = stackalloc char[6];
            "J01NME".AsSpan().CopyTo(code);
            Console.WriteLine($"code {ThreadNetwork.JoinWithCode(code, ThreadRole.EndDevice, 3000)} {ThreadNetwork.Error} {ThreadNetwork.State}");
            Interrupts.Off();
            ThreadNetwork.Create("ChipSharp");
            Console.WriteLine("not reached");
            """, "Stops", "a router that joins by code too");
        var folder = Path.Combine(_scratch, "renode");

        var run = await RenodeRun.RunAsync(new RenodeOptions(Machine(folder), program, 8_000)
        {
            Commands = ["emulation CreateIEEE802_15_4Medium \"air\"", "connector Connect sysbus.radio air", "cpu PerformanceInMips 64"],
        }, folder);
        output.WriteLine(run.ToString());

        Assert.Equal("code False Timeout Off\r\nUnhandled exception. System.InvalidOperationException: ThreadNetwork waits for " +
            "Thread's software, which it cannot do while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.\r\n",
            run.Text());
        Assert.Equal(RenodeStop.Failed, run.Stop);
    }

    /// <summary>
    /// The SuperMini with the changed models: Renode's platform file as it is installed, with their names in place of
    /// Renode's, written into <paramref name="folder"/>.
    /// </summary>
    internal static RenodeMachine Machine(string folder)
    {
        var platform = File.ReadAllText(Path.Combine(RenodeTools.Folder!, "platforms", "cpus", "nrf52840.repl"));
        foreach (var (own, changed) in new[]
        {
            ("Wireless.NRF52840_Radio", "Wireless.ThreadRadio"), ("Timers.NRF52840_Timer", "Timers.ThreadTimer"),
            ("Miscellaneous.NRF52840_PPI", "Miscellaneous.ThreadPpi"),
        })
        {
            Assert.Contains(own, platform, StringComparison.Ordinal);
            platform = platform.Replace(own, changed, StringComparison.Ordinal);
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "nrf52840-thread-chip.repl");
        File.WriteAllText(path, platform);
        var models = Path.Combine(Repository.Root, "tests", "ChipSharp.Tests", "Renode", "Models");
        return RenodeMachine.Nrf52840SuperMini with
        {
            Platform = Slashes(path),
            Models = [.. new[] { "ThreadPpi.cs", "ThreadTimer.cs", "ThreadRadio.cs" }.Select(name => Path.Combine(models, name))],
        };
    }

    /// <summary>Builds <paramref name="source"/> as chipsharp build does; the .elf. <paramref name="kind"/>: what of OpenThread the build says it took.</summary>
    private string Build(string source, string name, string kind)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var build = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nrf52840-supermini", TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"), KeepIntermediates = true,
        });
        Assert.Equal(string.Create(CultureInfo.InvariantCulture,
            $"nrf52840-supermini: built with OpenThread as {kind}, as the program uses ThreadNetwork"), build.BuildLine);
        return Path.ChangeExtension(build.OutputPath, ".elf");
    }

    private static string Slashes(string path) => path.Replace('\\', '/');

    /// <summary>A network's credentials, which no test's output repeats, though this network is gone with the run.</summary>
    [GeneratedRegex("[0-9A-Fa-f]{40,}")]
    private static partial Regex Credentials();
}
