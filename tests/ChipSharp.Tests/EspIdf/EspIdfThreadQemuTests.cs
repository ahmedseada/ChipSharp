using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// ThreadNetwork on the ESP32-C6, built with ESP-IDF's OpenThread and run on Espressif's QEMU's ESP32-C6. QEMU has no IEEE
/// 802.15.4 radio, and ESP-IDF stops where it powers the radio's analog part up (esp_phy_enable), so the runs' images have that
/// one function return at once (<see cref="WithoutPhy"/>): everything else is the program's own image, and the board is alone
/// in the air. That is enough for a board that makes its network and leads it, sends to itself, keeps the network across a
/// restart, and gets no answer to a code. Boards that hear each other are ThreadSimulationTests' (the same core and port on
/// OpenThread's simulated radio). The keys a run makes are no secret: QEMU has no random number generator of this chip either
/// (LPPERI_RNG_DATA_REG reads 0, so that a timer's low byte is all esp_random has), which the chip has, fed by its radio.
/// Thread beside Wi-Fi and Bluetooth LE is only built, as neither starts without the radio. What
/// needs no tool is <see cref="EspIdfThreadTests"/>'.
/// </summary>
public sealed class EspIdfThreadQemuTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// ESP-IDF's sample network key and sample commissioner key (ESP-IDF v6.1.1's components/openthread/Kconfig,
    /// OPENTHREAD_NETWORK_MASTERKEY and _PSKC), the same for everybody: no program of ours may start a network with them.
    /// </summary>
    private static readonly string[] SampleKeys = ["00112233445566778899aabbccddeeff", "104810e2315100afd6bc9215a6bfac53"];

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
                Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
                Span<char> again = stackalloc char[ThreadNetwork.MaxCredentials];
                Span<byte> message = stackalloc byte[8];
                Timing.EveryMilliseconds(10);
                var kept = ThreadNetwork.HasNetwork;
                Console.WriteLine("kept " + kept);
                if (kept)
                {
                    // no wait at all in the program's own loop: Thread's software runs above it
                    Console.WriteLine("join " + ThreadNetwork.Join(ThreadRole.Router, 1) + " " + ThreadNetwork.Error);
                    while (!ThreadNetwork.IsConnected)
                    {
                    }
                }
                else
                {
                    Console.WriteLine("join " + ThreadNetwork.Join() + " " + ThreadNetwork.Error);
                    Console.WriteLine("code " + ThreadNetwork.JoinWithCode("J01NME", ThreadRole.EndDevice, 3000) + " " + ThreadNetwork.Error);
                    Console.WriteLine("create " + ThreadNetwork.Create("Workshop") + " " + ThreadNetwork.Error);
                    Console.WriteLine("add " + ThreadNetwork.AddWithCode("J01NME", 3000) + " " + ThreadNetwork.Error);
                }

                Console.WriteLine("state " + ThreadNetwork.State + " " + (ThreadNetwork.Address != Ipv6Address.None));
                var count = ThreadNetwork.Export(text);
                Console.WriteLine("export " + (count > 100) + " open " + ThreadNetwork.Open(5683));
                Console.WriteLine("send " + ThreadNetwork.Send(ThreadNetwork.Address, 5683, 42));
                Timing.DelayMilliseconds(50);
                Console.WriteLine("receive " + ThreadNetwork.Receive(message, out var from) + " " + message[0] + " " + (from == ThreadNetwork.Address));
                if (kept)
                {
                    ThreadNetwork.Forget();
                    Console.WriteLine("forgot " + ThreadNetwork.HasNetwork + " " + ThreadNetwork.State);
                    Console.WriteLine("import " + ThreadNetwork.Import(text[..count]) + " " + ThreadNetwork.HasNetwork);
                    var same = ThreadNetwork.Export(again) == count;
                    for (var i = 0; same && i < count; i++)
                    {
                        same = text[i] == again[i];
                    }

                    Console.WriteLine("same " + same);
                }

                Console.WriteLine("ticks " + (ticks > 10));
                if (kept)
                {
                    Interrupts.Off();
                    Console.WriteLine(ThreadNetwork.HasNetwork);
                }
            }
        }
        """;

    [EspIdfRiscvFact]
    [RunsLong]
    public async Task A_board_makes_its_network_leads_it_and_has_it_after_a_restart()
    {
        var build = EspIdfRiscv.Build(Every, Path.Combine(_scratch, "every"), "esp32c6", network: "wifi", name: "Every");
        output.WriteLine(build.Memory.ToString());
        NoSampleKeys(build);
        Assert.Contains("otDatasetCreateNewNetwork", Symbols(build));
        Assert.Contains("otJoinerStart", Symbols(build));
        Assert.Contains("otCommissionerStart", Symbols(build));

        var options = EspIdfRiscv.Options(build, "esp32c6", nic: false, milliseconds: 60_000) with { Flash = WithoutPhy(build, _scratch) };
        var one = await EspQemu.RunAsync(options with { Folder = Path.Combine(_scratch, "run1") });
        output.WriteLine(one.ToString());
        var two = await EspQemu.RunAsync(options with
        {
            Flash = Path.Combine(_scratch, "run1", "flash.bin"), Folder = Path.Combine(_scratch, "run2"),
        });
        output.WriteLine(two.ToString());

        Assert.True(one.Stop == QemuStop.Finished, one.ToString());
        Assert.Equal(["kept False", "join False NoNetwork", "code False Timeout", "create True None", "add False Timeout", "state Leader True",
            "export True open True", "send True", "receive 1 42 True", "ticks True"], Program(one));

        // and with the interrupts held off the program stops with a message instead of waiting for ever
        Assert.True(two.Stop == QemuStop.Failed, two.ToString());
        Assert.Equal(["kept True", "join False Timeout", "state Leader True", "export True open True", "send True",
            "receive 1 42 True", "forgot False Off", "import True True", "same True", "ticks True",
            "Unhandled exception. System.InvalidOperationException: ThreadNetwork waits for Thread's software, which it cannot do " +
            "while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore."], Program(two));
    }

    [EspIdfRiscvFact]
    [RunsLong]
    public async Task An_end_devices_image_has_no_router_and_no_joiner_and_starts()
    {
        var build = EspIdfRiscv.Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("kept " + ThreadNetwork.HasNetwork);
            Console.WriteLine("join " + ThreadNetwork.Join() + " " + ThreadNetwork.Error);
            """, Path.Combine(_scratch, "end"), "esp32c6", network: "wifi", name: "EndDevice");
        output.WriteLine(build.Memory.ToString());
        NoSampleKeys(build);
        Assert.DoesNotContain("otDatasetCreateNewNetwork", Symbols(build));
        Assert.DoesNotContain("otJoinerStart", Symbols(build));
        Assert.DoesNotContain("otCommissionerStart", Symbols(build));
        Assert.DoesNotContain("esp_coex_wifi_i154_enable", Symbols(build));

        // 502 KB on 2026-12-22 with the heap this program's strings need; a router's with codes is 200 KB more
        Assert.InRange(new FileInfo(build.OutputPath).Length, 300_000, 560_000);

        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, "esp32c6", nic: false) with { Flash = WithoutPhy(build, _scratch) });
        output.WriteLine(run.ToString());

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(["kept False", "join False NoNetwork"], Program(run));
    }

    [EspIdfRiscvFact]
    [RunsLong]
    public void A_program_with_Wifi_Bluetooth_LE_and_Thread_builds_with_the_radio_shared_and_fits()
    {
        var build = EspIdfRiscv.Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(ThreadNetwork.Join());
            Console.WriteLine(Wifi.Connect("MyNetwork", "password", 10_000));
            BleSerial.Open("ChipSharp");
            """, Path.Combine(_scratch, "three"), "esp32c6", network: "wifi", name: "Three");
        output.WriteLine(build.Memory.ToString());

        NoSampleKeys(build);
        Assert.Contains("esp_coex_wifi_i154_enable", Symbols(build));
        Assert.Contains("esp_wifi_start", Symbols(build));
        Assert.Contains("ble_gap_adv_start", Symbols(build));
        Assert.Contains("esp_openthread_start", Symbols(build));

        // 1381 KB of the app's 1536 KB on 2026-12-22 without a heap; ESP-IDF's build stops when it does not fit
        Assert.InRange(new FileInfo(build.OutputPath).Length, 1_200_000, 1536 * 1024);
    }

    private static IEnumerable<string> Symbols(BuildResult build) => ElfFile.Read(EspIdfTestBuild.Elf(build)).Symbols.Keys;

    /// <summary>Neither the image nor the ELF has ESP-IDF's sample keys, as bytes or as text.</summary>
    private static void NoSampleKeys(BuildResult build)
    {
        foreach (var file in (string[])[EspIdfTestBuild.MergedImage(build), EspIdfTestBuild.Elf(build)])
        {
            var bytes = File.ReadAllBytes(file);
            foreach (var key in SampleKeys)
            {
                Assert.True(bytes.AsSpan().IndexOf(Convert.FromHexString(key)) < 0, $"{file} has the sample key {key}");
                Assert.True(bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(key)) < 0, $"{file} has the sample key {key} as text");
            }
        }
    }

    /// <summary>
    /// The build's merged image with esp_phy_enable made to return at once, its checksum and its SHA-256 made again (an ESP
    /// image: a header of 24 bytes, the segments, each its address, its length and its bytes, the checksum at the end of a
    /// block of 16, the hash).
    /// </summary>
    internal static string WithoutPhy(BuildResult build, string folder)
    {
        var image = File.ReadAllBytes(EspIdfTestBuild.MergedImage(build));
        var function = ElfFile.Read(EspIdfTestBuild.Elf(build)).Symbols["esp_phy_enable"];
        const int app = 0x10000;
        var at = app + 24;
        byte checksum = 0xEF;
        var patched = false;
        for (var segment = 0; segment < image[app + 1]; segment++)
        {
            var address = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(at));
            var length = BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(at + 4));
            var data = image.AsSpan(at + 8, length);
            if (function >= address && function < address + length)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data[(int)(function - address)..], 0x8082); // c.jr ra: return
                patched = true;
            }

            foreach (var value in data)
            {
                checksum ^= value;
            }

            at += 8 + length;
        }

        Assert.True(patched, "esp_phy_enable is in none of the image's segments");
        Assert.Equal(1, image[app + 23]);                            // the image has a hash
        at += 15 - (at - app) % 16;
        image[at++] = checksum;
        SHA256.HashData(image.AsSpan(app, at - app), image.AsSpan(at));
        var path = Path.Combine(folder, Path.GetFileName(build.OutputPath) + ".without-phy.bin");
        File.WriteAllBytes(path, image);
        return path;
    }

    /// <summary>What the program wrote on UART0, from its first line ("kept ..."), ESP-IDF's own log lines left out.</summary>
    private static List<string> Program(QemuRun run)
    {
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("kept ", StringComparison.Ordinal);
        Assert.True(start >= 0, $"the program's first line is not on UART0:\n{run}");
        return [.. all[start..].Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(line, @"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) "))];
    }
}
