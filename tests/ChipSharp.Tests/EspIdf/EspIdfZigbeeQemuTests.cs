using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Targets;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Zigbee on the ESP32-C6, built with ESP-IDF and Espressif's Zigbee stack and run on Espressif's QEMU's ESP32-C6. QEMU has no
/// IEEE 802.15.4 radio, so the runs' images start without the radio's analog part (<see cref="EspIdfThreadQemuTests.WithoutPhy"/>,
/// as Thread's do) and the board hears nobody: what these runs show is that the stack starts, looks for a network, gives up in
/// time and stops, again and again, and that a wrong code is found before it starts. A board in a network cannot be shown here.
/// Zigbee beside Wi-Fi and Bluetooth LE is only built, as neither starts without the radio. What needs no tool is
/// <see cref="EspIdfZigbeeTests"/>'.
/// </summary>
public sealed class EspIdfZigbeeQemuTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private const string Every = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int ticks;

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;

            static void Main()
            {
                Span<char> code = stackalloc char[Zigbee.CodeLength];
                Timing.EveryMilliseconds(10);
                Console.WriteLine("kept " + Zigbee.HasNetwork + " " + Zigbee.State);
                Console.WriteLine("devices " + Zigbee.AddDevice(ZigbeeDevice.DimmableLight) + " " + Zigbee.AddDevice(ZigbeeDevice.TemperatureSensor));
                Console.WriteLine("code " + Zigbee.CreateCode(code));
                Console.WriteLine("join " + Zigbee.Join(ZigbeeRole.ROLE, 3000) + " " + Zigbee.Error + " " + Zigbee.State);
                Console.WriteLine("report " + Zigbee.Report(2, ZigbeeAttribute.Temperature, 2150) + " " + Zigbee.Error);
                var last = code[^1];
                code[^1] = last == '0' ? '1' : '0';
                Console.WriteLine("typing mistake " + Zigbee.JoinWithCode(code) + " " + Zigbee.Error);
                code[^1] = last;
                Console.WriteLine("coded " + Zigbee.JoinWithCode(code, ZigbeeRole.ROLE, 3000) + " " + Zigbee.Error + " " + Zigbee.State);
                var free = Memory.SystemFree;
                Zigbee.Join(ZigbeeRole.ROLE, 1000);
                Console.WriteLine("lost " + (free - Memory.SystemFree));
                Zigbee.Forget();
                Console.WriteLine("kept " + Zigbee.HasNetwork + " change " + Zigbee.TryReadChange(out _) + " ticks " + (ticks > 100));
                Interrupts.Off();
                Zigbee.Join(ZigbeeRole.ROLE, 1000);
                Console.WriteLine("not reached");
            }
        }
        """;

    private static readonly string[] Lines =
    [
        "kept False Off", "devices 1 2", "code 36", "join False Timeout Off", "report False NotConnected",
        "typing mistake False BadCode", "coded False Timeout Off", "lost 0", "kept False change False ticks True",
        "Unhandled exception. System.InvalidOperationException: Zigbee waits for the radio's software, which it cannot do " +
        "while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.",
    ];

    [EspIdfZigbeeFact]
    [RunsLong]
    public async Task An_end_devices_program_looks_for_a_network_and_gives_up_in_time_with_the_smaller_stack()
    {
        var build = EspIdfRiscv.Build(Every.Replace("ROLE", "EndDevice", StringComparison.Ordinal), Path.Combine(_scratch, "end"),
            "esp32c6", network: "wifi", name: "EndDevice");
        output.WriteLine(build.Memory.ToString());
        Assert.DoesNotContain("esp_coex_wifi_i154_enable", Symbols(build));

        var run = await RunAsync(build);

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal(Lines, Program(run));
    }

    [EspIdfZigbeeFact]
    [RunsLong]
    public async Task A_routers_program_gets_the_bigger_stack_and_does_the_same_with_nobody_in_reach()
    {
        var build = EspIdfRiscv.Build(Every.Replace("ROLE", "Router", StringComparison.Ordinal), Path.Combine(_scratch, "router"),
            "esp32c6", network: "wifi", name: "Router");
        output.WriteLine(build.Memory.ToString());

        var run = await RunAsync(build);

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal(Lines, Program(run));
    }

    [EspIdfZigbeeFact]
    [RunsLong]
    public void A_program_with_Wifi_Bluetooth_LE_and_Zigbee_builds_with_the_radio_shared_and_fits()
    {
        var build = EspIdfRiscv.Build("""
            using System;
            using ChipSharp.Hardware;

            Zigbee.AddDevice(ZigbeeDevice.OnOffLight);
            Console.WriteLine(Zigbee.Join());
            Console.WriteLine(Wifi.Connect("MyNetwork", "password", 10_000));
            BleSerial.Open("ChipSharp");
            """, Path.Combine(_scratch, "three"), "esp32c6", network: "wifi", name: "Three");
        output.WriteLine(build.Memory.ToString());

        Assert.Contains("esp_coex_wifi_i154_enable", Symbols(build));
        Assert.Contains("esp_wifi_start", Symbols(build));
        Assert.Contains("ble_gap_adv_start", Symbols(build));
        Assert.Contains("esp_zigbee_start", Symbols(build));

        // 1461 KB of the app's 1536 KB on 2026-12-22 with an install code; ESP-IDF's build stops when it does not fit
        Assert.InRange(new FileInfo(build.OutputPath).Length, 1_200_000, 1536 * 1024);
    }

    private async Task<QemuRun> RunAsync(BuildResult build)
    {
        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, "esp32c6", nic: false, milliseconds: 60_000) with
        {
            Flash = EspIdfThreadQemuTests.WithoutPhy(build, _scratch),
        });
        output.WriteLine(run.ToString());
        return run;
    }

    private static IEnumerable<string> Symbols(BuildResult build) => ElfFile.Read(EspIdfTestBuild.Elf(build)).Symbols.Keys;

    /// <summary>What the program wrote on UART0, from its first line ("kept ..."), ESP-IDF's own log lines left out.</summary>
    private static List<string> Program(QemuRun run)
    {
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("kept ", StringComparison.Ordinal);
        Assert.True(start >= 0, $"the program's first line is not on UART0:\n{run}");
        return [.. all[start..].Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 0 && !Regex.IsMatch(line, @"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) "))];
    }
}

/// <summary>
/// Like <see cref="EspIdfFactAttribute"/>, for a program that uses Zigbee: skipped, with the reason, without Espressif's Zigbee
/// stack too (chipsharp setup -t esp32c6-supermini --with-wifi installs it).
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class EspIdfZigbeeFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> Missing = new(() =>
    {
        try
        {
            var board = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("esp32c6-supermini");
            EspIdfTools.FindZigbee(EspIdfBuild.On(board, [EspIdfBuild.Zigbee]), Environment.GetEnvironmentVariable);
            return null;
        }
        catch (ChipSharpException e)
        {
            return e.Message;
        }
    });

    public EspIdfZigbeeFactAttribute()
    {
        if ((EspIdfTestBuild.Missing ?? Missing.Value) is { } reason)
        {
            Skip = reason;
        }
    }
}
