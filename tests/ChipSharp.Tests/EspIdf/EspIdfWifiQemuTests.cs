using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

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
/// Written before piece C (and piece A's pipeline and QEMU helper) exist, so skipped: C removes <see cref="NotYet"/> from
/// each test and makes it pass, and <see cref="BootAsync"/> becomes a call of A's EspIdfTestBuild once that is in main.
/// ESP-IDF's own log lines (open_eth's six "mac filter not supported" at each start and stop among them) are left out of
/// what the program printed (<see cref="Printed"/>).
/// </para>
/// </summary>
public sealed class EspIdfWifiQemuTests : IDisposable
{
    /// <summary>Why every test here is skipped until piece C is done.</summary>
    private const string NotYet = "Wi-Fi wave 1, piece C (the Wifi contract on ESP-IDF): not implemented yet; and piece A's " +
        "EspIdfTestBuild, which BootAsync calls, is not in main yet.";

    /// <summary>The address slirp's DHCP server gives QEMU's guest (QEMU's user networking: 10.0.2.15; the prototype's uart0.log).</summary>
    private const string SlirpAddress = "10.0.2.15";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [QemuFact(Skip = NotYet)]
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

    [QemuFact(Skip = NotYet)]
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

    [QemuFact(Skip = NotYet)]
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

    [QemuFact(Skip = NotYet)]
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

    [QemuFact(Skip = NotYet)]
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

    [Fact(Skip = NotYet)]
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
        Assert.Equal(("esp-idf", "esp32s3-idf-wifi"), (build.Target.Toolchain, build.Target.Name));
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
    /// Boots what <see cref="Build"/> made in QEMU's esp32s3 machine, as piece A's EspIdfTestBuild does
    /// (tests/ChipSharp.Tests/EspIdf/EspIdfTestBuild.cs, with EspQemu's NIC option: the handoff, 4 A and 8.2): the merged
    /// flash image (the bootloader at 0x0, the partition table at 0x8000, the app at 0x10000), the ELF's chipsharp_halt
    /// and chipsharp_halt_failure as the stops (<see cref="QemuStop.Finished"/>, <see cref="QemuStop.Failed"/>), UART0
    /// both ways with <paramref name="boot"/>'s Sends, the NIC (-nic user,model=open_eth, or -nic none), its time. Not in
    /// main yet: this throws until then (the tests that call it are skipped), and then becomes its call.
    /// </summary>
    private static Task<QemuRun> BootAsync(BuildResult build, IdfBoot boot) =>
        throw new NotImplementedException($"Piece A's EspIdfTestBuild boots '{build.OutputPath}' (network " +
            $"{boot.Network}, NIC {boot.Nic}); it is not in main yet.");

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
