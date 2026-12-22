using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// ChipSharp.Hardware's Wifi on an ESP-IDF build (src/ChipSharp.Runtime.EspIdf/espidf_wifi.c: Wi-Fi wave 1's piece C,
/// the handoff of 2026-12-20, section 4 C and 8.2), in Espressif's QEMU: C# programs built for a board that inherits
/// esp32s3-devkitc with QEMU's OpenCores Ethernet MAC as its network ("espIdf": { "network": "openeth" }: the same
/// contract and waits as the radio's, the IP and DHCP half without a board; QEMU cannot run the radio itself, whose PHY
/// calibration never ended in 150 s, the Wi-Fi study, 2.8), booted with <c>-nic user,model=open_eth</c>, whose slirp
/// gives 10.0.2.15 by DHCP in about a second; with no NIC; and on no network ("none"). Connect is true with that address,
/// IsConnected, Disconnect false and 0.0.0.0, a Connect while connected leaves first and joins again, a Connect whose
/// time runs out is false within its time and the next one joins, no NIC is false within the time, no network is false;
/// a name too long stops the program with ChipSharp.Library's message as on the PC; the Wi-Fi program at ESP-IDF's
/// defaults and the openeth one are in their budgets (the handoff, 9); and the reason codes, ESP-IDF's diagnostics, are
/// never on the program's console.
/// <para>
/// Written before pieces A and C existed. Piece A's pipeline boots these programs (<see cref="BootAsync"/>:
/// EspIdfTestBuild) with piece C's glue and piece B's runtime (espidf_xtensa.c: the clock, chipsharp_halt where a run
/// ends, nothing of its own on the console).
/// ESP-IDF's own log lines (open_eth's six "mac filter not supported" at each start and stop among them) are left out of
/// what the program printed (<see cref="Printed"/>).
/// </para>
/// </summary>
public sealed class EspIdfWifiQemuTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    /// <summary>The address slirp's DHCP server gives QEMU's guest (QEMU's user networking: 10.0.2.15; the prototype's uart0.log).</summary>
    private const string SlirpAddress = "10.0.2.15";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [EspIdfFact]
    public async Task Connect_over_open_eth_is_true_with_slirps_address_and_Disconnect_leaves_with_none()
    {
        var build = Build("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Console.WriteLine("before: " + Wifi.IsConnected + " " + Wifi.Address);
            var t = Stopwatch.GetTimestamp();
            var joined = Wifi.Connect("ChipSharpNet", "password123", 15_000);
            var took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Console.WriteLine("Connect: " + joined + ", IsConnected " + Wifi.IsConnected + ", Address " + Wifi.Address);
            Console.WriteLine("took " + took);
            Wifi.Disconnect();
            Console.WriteLine("Disconnect: IsConnected " + Wifi.IsConnected + ", Address " + Wifi.Address);
            Wifi.Disconnect();
            Console.WriteLine("again: " + Wifi.IsConnected + " " + Wifi.Address);
            """, "Joins", "openeth");

        var run = await BootAsync(build, new IdfBoot { Nic = true, Milliseconds = 30_000 });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        Assert.Equal("before: False 0.0.0.0", lines[1]);
        Assert.Equal($"Connect: True, IsConnected True, Address {SlirpAddress}", lines[2]);
        Assert.InRange(Number(lines[3], "took "), 0, 10_000);         // slirp's DHCP: about a second (the study, 2.8)
        Assert.Equal("Disconnect: IsConnected False, Address 0.0.0.0", lines[4]);
        Assert.Equal("again: False 0.0.0.0", lines[5]);                 // a Disconnect while not connected does nothing
        Assert.Equal("", lines[6]);
        NothingOfEspIdfsOwn(run);

        // the openeth test program's budget (the handoff, 9: at most 360 KB; 330,544 B measured for the prototype's)
        var size = new FileInfo(build.OutputPath).Length;
        Assert.True(size <= 360 * 1024, $"the app image is {size:N0} bytes, over 360 KB");
    }

    [EspIdfFact]
    public async Task A_Connect_while_connected_leaves_first_and_joins_again_and_a_Connect_after_Disconnect_joins()
    {
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Console.WriteLine(Wifi.Connect("ChipSharpNet", "password123", 15_000) + " " + Wifi.Address);
            Console.WriteLine(Wifi.Connect("ChipSharpNet", "password123", 15_000) + " " + Wifi.IsConnected + " " + Wifi.Address);
            Wifi.Disconnect();
            Console.WriteLine(Wifi.IsConnected + " " + Wifi.Address);
            Console.WriteLine(Wifi.Connect("OtherNet", "", 15_000) + " " + Wifi.IsConnected + " " + Wifi.Address);
            Wifi.Disconnect();
            """, "Twice", new IdfBoot { Network = "openeth", Nic = true, Milliseconds = 60_000 });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal($"start\r\nTrue {SlirpAddress}\r\nTrue True {SlirpAddress}\r\nFalse 0.0.0.0\r\n" +
            $"True True {SlirpAddress}\r\n", Printed(run, "start"));
        NothingOfEspIdfsOwn(run);
    }

    /// <summary>
    /// Connect and Disconnect four times, each time as many datagrams as the time's number to an echo on the PC and each
    /// answer back at once (so that the frames received before each Disconnect differ, and so the place in the MAC's four
    /// receive descriptors where the next Connect begins): on QEMU's
    /// MAC the glue starts the driver once and leaves and joins by the driver's own events (ETHERNET_EVENT_STOP, _START,
    /// _CONNECTED), as espidf_ethernet.c does, since QEMU's model goes back to its first receive descriptor when reception
    /// is turned on again and ESP-IDF's driver does not: stopped and started, frames came late or were dropped ("RX frame
    /// dropped" in ESP-IDF's log) until the two met again.
    /// </summary>
    [EspIdfFact]
    public async Task Connect_and_Disconnect_four_times_each_time_with_the_network_at_once()
    {
        using var udp = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var port = ((System.Net.IPEndPoint)udp.Client.LocalEndPoint!).Port;
        var build = Build($$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Span<byte> buffer = stackalloc byte[16];
            Console.WriteLine("start");
            var echo = new IpEndPoint(new IpAddress(10, 0, 2, 2), {{port}});
            for (var cycle = 1; cycle <= 4; cycle++)
            {
                var t = Stopwatch.GetTimestamp();
                var joined = Wifi.Connect("ChipSharpNet", "password123", 10_000);
                var took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                // as many datagrams as the cycle's number, so that the frames the MAC received differ from cycle to cycle
                var socket = Net.OpenUdp(0);
                var answers = 0;
                long answered = 0;
                for (var i = 0; i < cycle; i++)
                {
                    Net.Send(socket, echo, "ping"u8);
                    t = Stopwatch.GetTimestamp();
                    answers += Net.Receive(socket, buffer, out _, 3000) == 4 && buffer[1] == 'o' ? 1 : 0;
                    answered = Math.Max(answered, (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                }

                Console.WriteLine($"cycle {cycle}: {joined} {Wifi.Address} answers {answers}");
                Console.WriteLine($"took {took}");
                Console.WriteLine($"answered {answered}");
                Net.Close(socket);
                Wifi.Disconnect();
                Console.WriteLine($"left {Wifi.IsConnected} {Wifi.Address}");
            }
            """, "Reconnects", "openeth");
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var answers = Task.Run(async () =>
        {
            var count = 0;
            try
            {
                while (true)
                {
                    var received = await udp.ReceiveAsync(stop.Token);
                    count++;
                    await udp.SendAsync("pong"u8.ToArray(), received.RemoteEndPoint, stop.Token);
                }
            }
            catch (OperationCanceledException)
            {
                return count;
            }
        });

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: true, milliseconds: 90_000) with
        {
            IcountShift = null,                         // QEMU's real time: the PC's echo answers within the timeouts
            BootMilliseconds = 30_000,
            Folder = Path.Combine(_scratch, "Reconnects", "qemu"),
        });
        await stop.CancelAsync();

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        foreach (var line in lines)
        {
            output.WriteLine(line);
        }

        for (var cycle = 1; cycle <= 4; cycle++)
        {
            var at = 1 + (cycle - 1) * 4;
            Assert.Equal($"cycle {cycle}: True {SlirpAddress} answers {cycle}", lines[at]);
            Assert.InRange(Number(lines[at + 1], "took "), 0, 5_000);      // slirp's DHCP: about a second, each time
            Assert.InRange(Number(lines[at + 2], "answered "), 0, 1_000);  // the echo's answer at once, not after a resend
            Assert.Equal("left False 0.0.0.0", lines[at + 3]);
        }

        Assert.Equal(1 + 2 + 3 + 4, await answers);
        Assert.DoesNotContain("RX frame dropped", All(run), StringComparison.Ordinal);
        NothingOfEspIdfsOwn(run);
    }

    [EspIdfFact]
    public async Task A_Connect_whose_time_runs_out_before_the_address_is_false_within_its_time_and_the_next_one_joins()
    {
        // 50 ms is far less than slirp's DHCP takes (about a second): false after the program's own time, not before it
        // and not much after (the handoff, 4 C: "a timeout of the program's milliseconds")
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            var t = Stopwatch.GetTimestamp();
            var joined = Wifi.Connect("ChipSharpNet", "password123", 50);
            var took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Console.WriteLine(joined + " " + Wifi.IsConnected + " " + Wifi.Address);
            Console.WriteLine("took " + took);
            Console.WriteLine(Wifi.Connect("ChipSharpNet", "password123", 15_000) + " " + Wifi.IsConnected + " " + Wifi.Address);
            Wifi.Disconnect();
            """, "TimesOut", new IdfBoot { Network = "openeth", Nic = true, Milliseconds = 30_000 });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        Assert.Equal("False False 0.0.0.0", lines[1]);
        Assert.InRange(Number(lines[2], "took "), 50, 550);
        Assert.Equal($"True True {SlirpAddress}", lines[3]);
        NothingOfEspIdfsOwn(run);
    }

    [EspIdfFact]
    public async Task With_no_NIC_Connect_is_false_within_its_time_and_not_connected()
    {
        // the openeth build booted with -nic none: no MAC answers, no DHCP (the handoff, 4 C: "Connect timing out within
        // its timeout when there is no NIC")
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            var t = Stopwatch.GetTimestamp();
            var joined = Wifi.Connect("ChipSharpNet", "password123", 3_000);
            var took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Console.WriteLine(joined + " " + Wifi.IsConnected + " " + Wifi.Address);
            Console.WriteLine("took " + took);
            Wifi.Disconnect();
            Console.WriteLine("end");
            """, "NoNic", new IdfBoot { Network = "openeth", Nic = false, Milliseconds = 30_000 });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        Assert.Equal("False False 0.0.0.0", lines[1]);
        Assert.InRange(Number(lines[2], "took "), 0, 3_500);
        Assert.Equal("end", lines[3]);
        NothingOfEspIdfsOwn(run);
    }

    [EspIdfFact]
    public async Task On_no_network_Connect_is_false_at_once_and_a_name_too_long_stops_the_program_as_on_the_PC()
    {
        // "none": no network at all (CHIPSHARP_NET_none), the size baseline; the name's limit is ChipSharp.Library's
        // (WifiHostTests: 32 bytes of UTF-8), so its message is the PC's
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            var t = Stopwatch.GetTimestamp();
            var joined = Wifi.Connect("ChipSharpNet", "password123", 5_000);
            var took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Console.WriteLine(joined + " " + Wifi.IsConnected + " " + Wifi.Address);
            Console.WriteLine(took < 1_000);
            Wifi.Disconnect();
            Console.WriteLine("long name");
            Wifi.Connect("123456789012345678901234567890123", "", 1_000);
            Console.WriteLine("not here");
            """, "NoNetwork", new IdfBoot { Network = "none", Milliseconds = 10_000 });

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("start\r\nFalse False 0.0.0.0\r\nTrue\r\nlong name\r\nUnhandled exception. System.ArgumentException: " +
            "A Wi-Fi network's name has at most 32 bytes of UTF-8. (Parameter 'network')\r\n", Printed(run, "start"));
    }

    [EspIdfFact]
    public void A_Wifi_program_on_the_chips_radio_builds_within_its_budget_at_ESP_IDFs_defaults()
    {
        // the network a user gets, "wifi" (the radio, which QEMU cannot run: built, not booted); at most 850 KB with
        // ESP-IDF's defaults (the handoff, 9: 797,680 B measured, under the 1 MB factory partition)
        var build = Build("""
            using System;
            using ChipSharp.Hardware;

            if (Wifi.Connect("MyNetwork", "password"))
            {
                Console.WriteLine(Wifi.Address);
            }

            Wifi.Disconnect();
            """, "Radio", "wifi");

        var size = new FileInfo(build.OutputPath).Length;
        Assert.True(size <= 850 * 1024, $"the app image is {size:N0} bytes, over 850 KB");

        // an ESP-IDF app (its sizes are ESP-IDF's: piece A's EspIdfSizes) for the board as loaded, whose name stays
        Assert.IsType<EspIdfSizes>(build.Memory.EspIdf);
        Assert.Equal("esp32s3-idf-wifi", build.Target.Name);
    }

    [Fact]
    public void The_Wi_Fi_glues_sdkconfig_lines_are_ESP_IDFs_names_and_keep_the_network_out_of_the_flash()
    {
        // ESP-IDF ignores a name its Kconfig files do not have (piece C's sdkconfig.wifi and sdkconfig.openeth, as the
        // runtime gives them for each network); each is checked where ESP-IDF v6.1.1 is on this PC
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-idf-openeth", """{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "openeth" } }""")));
        var wifi = EspIdfBuild.On(targets.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);
        var openeth = EspIdfBuild.On(targets.Load("esp32s3-idf-openeth"), [EspIdfBuild.Wifi]);
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), wifi, "Test", _scratch));
        var runtime = Assert.IsAssignableFrom<IEspIdfRuntime>(registry.Get<IArchRuntime>(wifi.Runtime!));
        var lines = runtime.Sdkconfig(openeth, [EspIdfBuild.Wifi]).Where(line => line.StartsWith("CONFIG_", StringComparison.Ordinal))
            .ToList();

        Assert.Contains("CONFIG_ESP_WIFI_NVS_ENABLED=n", runtime.Sdkconfig(wifi, [EspIdfBuild.Wifi]));
        Assert.Contains("CONFIG_ETH_USE_OPENETH=y", lines);
        var idf = wifi.Setting("espIdf.idf.folder")!;
        if (!Directory.Exists(Path.Combine(idf, "components")))
        {
            return; // no ESP-IDF here: the names were checked where it is (D:\Tools\esp-idf\esp-idf-v6.1.1)
        }

        var kconfig = string.Join('\n', Directory.GetFiles(Path.Combine(idf, "components"), "Kconfig*", SearchOption.AllDirectories)
            .Select(File.ReadAllText));
        Assert.All(lines.Select(line => line["CONFIG_".Length..line.IndexOf('=', StringComparison.Ordinal)]),
            name => Assert.Matches(new Regex($@"(?m)^\s*(menu)?config {name}\s*$"), kconfig));
    }

    /// <summary>
    /// What the program printed has nothing of ESP-IDF's own: no diagnostics of the glue's ("[idf] ...", the prototype's
    /// reports), no reason code (kept for a test and a later API, never printed: the handoff, 4 C), no panic.
    /// </summary>
    private static void NothingOfEspIdfsOwn(QemuRun run)
    {
        var printed = Printed(run, "start");
        Assert.DoesNotContain("[idf]", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("reason", printed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Guru Meditation", All(run), StringComparison.Ordinal);
    }

    // ---- building and booting --------------------------------------------------------------------------------------

    /// <summary>How a test program is booted: its board's network, what UART0 receives, how long.</summary>
    private sealed record IdfBoot
    {
        /// <summary>The board's "espIdf.network": "openeth" (QEMU's MAC), "none" (no network) or "wifi" (the radio).</summary>
        public string Network { get; init; } = "openeth";

        /// <summary>QEMU's open_eth NIC (-nic user,model=open_eth) when true; no NIC (-nic none) otherwise.</summary>
        public bool Nic { get; init; }

        /// <summary>Bytes UART0 receives (QemuOptions.Sends).</summary>
        public IReadOnlyList<QemuSend> Sends { get; init; } = [];

        /// <summary>How long the program may run, in QEMU's milliseconds (QemuOptions.Milliseconds).</summary>
        public double Milliseconds { get; init; } = 10_000;
    }

    /// <summary><paramref name="source"/> built (<see cref="Build"/>) and booted (<see cref="BootAsync"/>).</summary>
    private async Task<QemuRun> RunAsync(string source, string name, IdfBoot boot) =>
        await BootAsync(Build(source, name, boot.Network), boot);

    /// <summary>
    /// <paramref name="source"/> (C# with ChipSharp.Hardware) built as chipsharp build builds it, for a board of the
    /// test's own that inherits esp32s3-devkitc and says <c>"espIdf": { "network": network }</c> (BuildOptions'
    /// TargetsFolder: the handoff, 2.6): a program that reaches Wifi is an ESP-IDF app (ChipSharpBuilder's switch).
    /// </summary>
    private BuildResult Build(string source, string name, string network)
    {
        var board = "esp32s3-idf-" + network;
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var targets = TargetFiles.WithShipped(Path.Combine(folder, "targets"),
            (board, $$"""{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "{{network}}" } }"""));
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = targets,
            OutputFolder = Path.Combine(folder, board),
            KeepIntermediates = true,
        });
    }

    /// <summary>
    /// Boots what <see cref="Build"/> made in QEMU's esp32s3 machine through piece A's EspIdfTestBuild
    /// (tests/ChipSharp.Tests/EspIdf/EspIdfTestBuild.cs, with EspQemu's NIC option: the handoff, 4 A and 8.2): the merged
    /// flash image (the bootloader at 0x0, the partition table at 0x8000, the app at 0x10000), the ELF's chipsharp_halt
    /// and chipsharp_halt_failure as the stops (<see cref="QemuStop.Finished"/>, <see cref="QemuStop.Failed"/>), UART0
    /// both ways with <paramref name="boot"/>'s Sends, the NIC (-nic user,model=open_eth, or none), its time.
    /// </summary>
    private static Task<QemuRun> BootAsync(BuildResult build, IdfBoot boot) =>
        EspQemu.RunAsync(EspIdfTestBuild.Options(build, boot.Nic, boot.Milliseconds) with { Sends = boot.Sends });

    // ---- what the program printed ----------------------------------------------------------------------------------

    /// <summary>
    /// What the program printed: UART0's bytes from the first <paramref name="first"/> on (the boot's and the program's
    /// together: where an ESP-IDF image's program starts is the QEMU helper's to say), without ESP-IDF's own log lines
    /// ("E (796) esp_eth: esp_eth_ioctl(545): add mac address to filter not supported", six at each start and stop of
    /// open_eth: the handoff, 8.2; the boot's at warnings).
    /// </summary>
    private static string Printed(QemuRun run, string first)
    {
        var all = All(run);
        var start = all.IndexOf(first, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{first}' is not on UART0:\n{run}");
        return IdfLogLine.Replace(all[start..], "");
    }

    /// <summary>Everything UART0 sent, the boot's and the program's.</summary>
    private static string All(QemuRun run) => Encoding.UTF8.GetString(run.Boot.Concat(run.Uart0).ToArray());

    /// <summary>An ESP-IDF log line (esp_log's "L (time) tag: text"), colours and all, with its line end.</summary>
    private static readonly Regex IdfLogLine = new(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) [^\n]*\n", RegexOptions.Multiline);

    /// <summary>The lines of <paramref name="printed"/>, each without its CR LF.</summary>
    private static string[] Lines(string printed) => printed.Split("\r\n");

    /// <summary>The number after <paramref name="label"/> in <paramref name="line"/>.</summary>
    private static long Number(string line, string label)
    {
        Assert.StartsWith(label, line, StringComparison.Ordinal);
        return long.Parse(line[label.Length..], CultureInfo.InvariantCulture);
    }
}
