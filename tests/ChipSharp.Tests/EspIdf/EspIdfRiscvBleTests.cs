using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Bluetooth LE step 8: ChipSharp.Hardware's Ble and BleSerial on the ESP32-C3, C6 and C5 boards, through ESP-IDF's
/// NimBLE in the ESP-IDF build (step 7's, the S3's and the ESP32's), alone or beside Wifi. Their chip files' blocks name
/// the roles ("espIdf.ble"), so <c>chipsharp check</c> lets a program use every member there and keeps a characteristic out
/// of the services NimBLE makes itself; the runtime espidf-riscv adds Bluetooth LE's core, its NimBLE layer and
/// sdkconfig.ble's lines with the coexistence's; the layer stops a program that would wait for NimBLE with its one core's
/// interrupts off. Built for each chip alone and beside Wifi with the managed heap (Espressif's QEMU has no Bluetooth:
/// its machines stop in the controller's start). The examples are EspIdfRiscvExampleTests'.
/// </summary>
public sealed class EspIdfRiscvBleTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A program that uses each of Ble's members and each of BleSerial's (BleCheckTests' Uses), with or without Wifi.</summary>
    private static string Uses(bool wifi) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;
            static volatile bool on;

            static void Main()
            {
                {{(wifi ? "on = Wifi.Connect(\"MyNetwork\", \"password\", 10_000);" : "")}}
                const string Service = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";
                Span<byte> value = stackalloc byte[4];
                Ble.Advertise("ChipSharp");
                Ble.Advertise("ChipSharp", value);
                var led = Ble.Characteristic(Service, "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, maxLength: 1);
                Ble.Start("ChipSharp LED");
                on = Ble.IsConnected;
                Ble.Write(led, value);
                got = Ble.Read(led, value);
                on = Ble.IsSubscribed(led);
                Ble.Stop();
                BleSerial.Open("ChipSharp");
                BleSerial.Write(value);
                BleSerial.WriteByte(1);
                got = BleSerial.Read(value) + BleSerial.ReadByte() + BleSerial.Available();
                BleSerial.Flush();
                on = BleSerial.Connected();
            }
        }
        """;

    public static TheoryData<string, bool> BoardsWithAndWithoutWifi()
    {
        var data = new TheoryData<string, bool>();
        foreach (var board in (string[])["esp32c3-supermini", "esp32c6-supermini", "esp32c5-devkitc", "esp32c5-mini"])
        {
            data.Add(board, false);
            data.Add(board, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(BoardsWithAndWithoutWifi))]
    public void A_RISC_V_board_lets_a_program_use_every_member_of_Ble_and_BleSerial_built_with_ESP_IDF(string board, bool wifi)
    {
        var target = Shipped.Load(board);
        Assert.False(target.HasCapability("ble"));                   // the chip's own build has no Bluetooth LE
        Assert.Equal(["beacon", "peripheral", "serial"], EspIdfBuild.BleRoles(target));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses(wifi)), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
        var copy = EspIdfBuild.On(target, wifi ? [EspIdfBuild.Wifi, EspIdfBuild.Ble] : [EspIdfBuild.Ble]);
        Assert.True(copy.HasCapability("ble"));
        Assert.Equal(wifi, copy.HasCapability("wifi"));
        Assert.Equal("espidf-riscv", copy.Runtime);
    }

    [Theory]
    [InlineData("esp32c3-supermini", "1800", "Generic Access")]
    [InlineData("esp32c6-supermini", "1801", "Generic Attribute")]
    [InlineData("esp32c5-devkitc", "1800", "Generic Access")]
    public void A_characteristic_in_a_service_NimBLE_makes_itself_is_refused(string board, string uuid, string name)
    {
        var source = $$"""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Ble.Characteristic("{{uuid}}", "2A00", BleAccess.Read, maxLength: 4);
                    Ble.Start("ChipSharp");
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), Shipped.Load(board));

        Assert.False(analysis.IsSupported);
        Assert.Contains(analysis.Groups, group => group.Line.StartsWith(
            $"the service \"{uuid}\" ({name}) is one the radio's stack makes itself on the target '{board}'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    [InlineData("esp32c5-devkitc")]
    public void The_runtime_adds_the_core_the_NimBLE_layer_and_sdkconfig_bles_lines_with_the_coexistence(string board)
    {
        var runtime = new EspIdfRiscvRuntime();
        var target = Shipped.Load(board);
        var alone = EspIdfBuild.On(target, [EspIdfBuild.Ble]);
        var both = EspIdfBuild.On(target, [EspIdfBuild.Wifi, EspIdfBuild.Ble]);
        var wifi = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        // the core among the files clang compiles with the program, last; none in a program without Ble
        Assert.Equal(EspIdfXtensaRuntime.BleFileName, runtime.Startup(alone).Files[^1].FileName);
        Assert.DoesNotContain(runtime.Startup(wifi).Files, file => file.FileName == EspIdfXtensaRuntime.BleFileName);
        // the NimBLE layer in the glue, after the features' files and before the peripherals'
        var glue = runtime.Glue(both, [EspIdfBuild.Wifi, EspIdfBuild.Ble]).Files.Select(file => file.FileName).ToList();
        Assert.Equal(glue.IndexOf(EspIdfXtensaRuntime.WifiFileName) + 1, glue.IndexOf(EspIdfXtensaRuntime.BleGlueFileName));
        Assert.Equal(glue.IndexOf(EspIdfXtensaRuntime.BleGlueFileName) + 1, glue.IndexOf("espidf_peripherals.h"));
        Assert.DoesNotContain(EspIdfXtensaRuntime.BleGlueFileName,
            runtime.Glue(wifi, [EspIdfBuild.Wifi]).Files.Select(file => file.FileName));
        Assert.DoesNotContain(EspIdfXtensaRuntime.WifiFileName,
            runtime.Glue(alone, [EspIdfBuild.Ble]).Files.Select(file => file.FileName));

        // sdkconfig.ble's lines after the rest, then the coexistence's: on beside Wi-Fi, off alone; no chip lines of its own
        var aloneLines = runtime.Sdkconfig(alone, [EspIdfBuild.Ble]).Where(line => !line.StartsWith('#')).ToList();
        var bothLines = runtime.Sdkconfig(both, [EspIdfBuild.Wifi, EspIdfBuild.Ble]).Where(line => !line.StartsWith('#')).ToList();
        Assert.Contains("CONFIG_BT_NIMBLE_ENABLED=y", aloneLines);
        Assert.Contains("CONFIG_BT_NIMBLE_MAX_CONNECTIONS=1", aloneLines);
        Assert.Equal("CONFIG_ESP_COEX_SW_COEXIST_ENABLE=n", aloneLines[^1]);
        Assert.Equal("CONFIG_ESP_COEX_SW_COEXIST_ENABLE=y", bothLines[^1]);
        Assert.DoesNotContain(aloneLines, line => line.StartsWith("CONFIG_BTDM_", StringComparison.Ordinal));
        Assert.DoesNotContain(runtime.Sdkconfig(wifi, [EspIdfBuild.Wifi]), line => line.StartsWith("CONFIG_BT_", StringComparison.Ordinal));
        // the runtime's own lines first, as in every program of the chip
        Assert.Equal(runtime.Sdkconfig(wifi, []).Where(line => !line.StartsWith('#')), aloneLines.Take(4));
    }

    [Fact]
    public void The_NimBLE_layer_stops_a_program_that_would_wait_with_its_one_cores_interrupts_off()
    {
        var layer = EspIdfXtensaRuntime.Source(EspIdfXtensaRuntime.BleGlueFileName).Content.ReplaceLineEndings("\n");

        // only on a chip of one core (CONFIG_FREERTOS_UNICORE: the three RISC-V chips), where NimBLE's tasks share the
        // program's core; on the S3 and the ESP32 the macro is nothing, and the calls wait as in step 7
        var unicore = layer.IndexOf("#if CONFIG_FREERTOS_UNICORE\n", StringComparison.Ordinal);
        Assert.True(unicore > 0);
        Assert.Contains("#define BLE_WAITS() ble_waits()\n#else\n#define BLE_WAITS() ((void)0)\n#endif", layer[unicore..],
            StringComparison.Ordinal);
        Assert.Contains("csrr %0, mstatus", layer[unicore..], StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException: Ble and BleSerial wait for ESP-IDF's Bluetooth task", layer,
            StringComparison.Ordinal);
        // the first line of each port function that waits for NimBLE: advertising, a notification, a flush, Ble.Stop
        foreach (var function in (string[])["chipsharp_ble_port_advertise(", "chipsharp_ble_port_notify(", "chipsharp_ble_port_flush(",
                     "chipsharp_ble_port_stop("])
        {
            var at = layer.LastIndexOf("\nvoid " + function, StringComparison.Ordinal);   // the definition, after the declaration
            Assert.True(at > 0, function);
            var body = layer.IndexOf("{\n", at, StringComparison.Ordinal);
            Assert.StartsWith("{\n    BLE_WAITS();\n", layer[body..], StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A program that uses Bluetooth LE and Wifi and makes objects, built for each chip with the radio's network: it links
    /// with the 64 KB heap beside Wi-Fi's and NimBLE's static memory (the ESP32's controller needed "heapWithWifi"; these
    /// chips' do not), within the 1.5 MB partition.
    /// </summary>
    [EspIdfRiscvTheory]
    [RunsLong]
    [InlineData("esp32c3")]
    [InlineData("esp32c6")]
    [InlineData("esp32c5")]
    public void Wifi_Bluetooth_LE_and_the_heap_link_together_on_each_chip(string chip)
    {
        var source = """
            using System;
            using System.Collections.Generic;
            using ChipSharp.Hardware;

            var kept = new List<int>();
            for (var i = 0; i < 100; i++) kept.Add(i * 3);
            Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 10_000) + " kept " + kept.Count);
            BleSerial.Open("ChipSharp");
            Console.WriteLine("free " + Memory.SystemFree);
            """;

        var build = EspIdfRiscv.Build(source, Path.Combine(_scratch, chip), chip, network: "wifi", name: "BleWifi");
        output.WriteLine(build.Memory.ToString());

        var sizes = Assert.IsType<ChipSharp.Toolchain.EspIdf.EspIdfSizes>(build.Memory.EspIdf);
        Assert.Equal(1536UL * 1024, sizes.Partition);
        Assert.InRange(sizes.App, 900UL * 1024, 1350UL * 1024);
        Assert.True(sizes.Ram < sizes.RamTotal, build.Memory.ToString());
        Assert.Contains("the managed heap's 64 KB", build.Memory.Text, StringComparison.Ordinal);
    }
}
