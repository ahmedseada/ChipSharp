using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Bluetooth LE step 7: ChipSharp.Hardware's Ble and BleSerial on the ESP32-S3 and ESP32 boards, through ESP-IDF's NimBLE in
/// the ESP-IDF build, alone or beside Wifi. The feature "ble" (its classes, its components); the chip files' blocks
/// ("espIdf.ble": the roles, the services NimBLE makes itself, the ESP32's smaller heap beside Wi-Fi), so that
/// <c>chipsharp check</c> lets a program use every member on the four boards and keeps a characteristic out of Generic Access
/// and Generic Attribute in either form of their UUIDs, word for word; a block not shaped so; the copy of the target the
/// build makes (the capability "ble", Wi-Fi only with Wifi, the heap); the runtime espidf-xtensa's files (the core last
/// among the objects, the NimBLE layer in the glue) and sdkconfig lines (sdkconfig.ble, the ESP32's controller lines, the
/// coexistence on with Wi-Fi and off alone); and builds with ESP-IDF 6.1.1 within the numbers of docs/targets/esp-idf.md
/// (Espressif's QEMU has no Bluetooth: built, not run).
/// </summary>
public sealed class EspIdfXtensaBleTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A program that uses each of Ble's members and each of BleSerial's, with or without Wifi.</summary>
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
        foreach (var board in (string[])["esp32s3-devkitc", "esp32s3-n16r8", "esp32-devkitc", "esp32-cam"])
        {
            data.Add(board, false);
            data.Add(board, true);
        }

        return data;
    }

    [Fact]
    public void Bluetooth_LE_is_the_ESP_IDF_builds_feature_ble_reached_through_Ble_or_BleSerial()
    {
        var ble = EspIdfBuild.Ble;

        Assert.Equal(("ble", "ChipSharp.Runtime.Ble", "ChipSharp.Hardware.Ble"), (ble.Name, ble.FunctionPrefix, ble.HardwareClass));
        Assert.Equal(["ChipSharp.Hardware.Ble", "ChipSharp.Hardware.BleSerial"], ble.HardwareClasses);
        Assert.Equal(["bt", "nvs_flash"], ble.Components);
        Assert.Empty(EspIdfBuild.Wifi.OtherClasses);
        Assert.Equal(EspIdfBuild.Wifi, EspIdfBuild.Features[0]);
        Assert.Equal(ble, EspIdfBuild.Features[1]);
    }

    [Theory]
    [MemberData(nameof(BoardsWithAndWithoutWifi))]
    public void An_S3_or_ESP32_board_lets_a_program_use_every_member_of_Ble_and_BleSerial_built_with_ESP_IDF(string board, bool wifi)
    {
        var target = Shipped.Load(board);
        Assert.False(target.HasCapability("ble"));                   // the freestanding build has no Bluetooth LE
        Assert.Equal(["beacon", "peripheral", "serial"], EspIdfBuild.BleRoles(target));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses(wifi)), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
        var copy = EspIdfBuild.On(target, wifi ? [EspIdfBuild.Wifi, EspIdfBuild.Ble] : [EspIdfBuild.Ble]);
        Assert.True(copy.HasCapability("ble"));
        Assert.Equal(wifi, copy.HasCapability("wifi"));
        Assert.Equal("espidf-xtensa", copy.Runtime);
        // a Wi-Fi program alone has no Bluetooth LE
        Assert.False(EspIdfBuild.On(target, [EspIdfBuild.Wifi]).HasCapability("ble"));
    }

    [Theory]
    [InlineData("esp32s3-devkitc", "1800", "Generic Access")]
    [InlineData("esp32s3-devkitc", "1801", "Generic Attribute")]
    [InlineData("esp32-devkitc", "1801", "Generic Attribute")]
    [InlineData("esp32-cam", "1800", "Generic Access")]
    [InlineData("esp32-devkitc", "00001800-0000-1000-8000-00805F9B34FB", "Generic Access")]   // the SIG's base form
    [InlineData("esp32s3-n16r8", "00001801-0000-1000-8000-00805f9b34fb", "Generic Attribute")]
    public void A_characteristic_in_a_service_NimBLE_makes_itself_is_refused_word_for_word(string board, string uuid, string name)
    {
        var line = Assert.Single(WholeProgramPass.Check(InterruptCheckTests.Load(InService(uuid)), Shipped.Load(board)).Groups,
            group => group.Line.StartsWith("the service", StringComparison.Ordinal)).Line;

        Assert.StartsWith($"the service \"{uuid}\" ({name}) is one the radio's stack makes itself on the target '{board}', and a " +
            "characteristic of the program's cannot be in it: 1 place in Program.Main", line);
        Assert.EndsWith("ESP-IDF's NimBLE adds the Generic Access (1800) and Generic Attribute (1801) services itself, with the name " +
            "Ble.Start advertises, and a GATT server has one of each (Bluetooth Core v5.4, Vol 3, Part C, 12 and Part G, 7): give the " +
            "characteristic a service of your own (a 128-bit UUID as text, made with Guid.NewGuid() or uuidgen), or one of " +
            "BleService's.", line);

        // another service of the SIG's (the Battery Service), and one of the program's own, pass
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(InService("180F")), Shipped.Load(board)).IsSupported);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(InService("00001800-0000-1000-8000-00805F9B34FC")),
            Shipped.Load(board)).IsSupported);
        // the PC's stand-in makes no services of its own
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(InService(uuid)), Shipped.Load("host")).IsSupported);
    }

    [Fact]
    public void A_ble_block_not_shaped_so_is_an_error_that_says_how()
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("s3-roles", """{ "name": "s3-roles", "inherits": "esp32s3-devkitc", "espIdf": { "ble": { "roles": ["central"] } } }"""),
            ("s3-services", """{ "name": "s3-services", "inherits": "esp32s3-devkitc", "espIdf": { "ble": { "stackServices": { "18": "Short" } } } }"""),
            ("s3-none", """{ "name": "s3-none", "inherits": "esp32s3-devkitc", "espIdf": { "ble": { "roles": null } } }"""));
        var targets = new TargetLoader(folder);

        Assert.Equal("Target 's3-roles': 'espIdf.ble.roles' must list what the ESP-IDF build drives on the radio, of \"beacon\", " +
            "\"peripheral\", \"serial\".", Assert.Throws<ChipSharpException>(() => EspIdfBuild.BleRoles(targets.Load("s3-roles"))).Message);
        Assert.Equal("Target 's3-services': 'espIdf.ble.stackServices' must name the GATT services the radio's stack makes itself, each " +
            "16-bit UUID with its name, e.g. { \"1800\": \"Generic Access\" }.", Assert.Throws<ChipSharpException>(() =>
                WholeProgramPass.Check(InterruptCheckTests.Load(InService("1800")), targets.Load("s3-services"))).Message);
        // a block that names no roles: its build has no Bluetooth LE, and a program that uses Ble is refused as before
        Assert.Empty(EspIdfBuild.BleRoles(targets.Load("s3-none")));
        Assert.False(EspIdfBuild.On(targets.Load("s3-none"), [EspIdfBuild.Ble]).HasCapability("ble"));
    }

    [Theory]
    [InlineData("esp32-devkitc", true, true, "32K")]    // the controller keeps 54.8 KB of the static DRAM: the heap beside Wi-Fi
    [InlineData("esp32-devkitc", false, true, "64K")]
    [InlineData("esp32-devkitc", true, false, "64K")]
    [InlineData("esp32s3-devkitc", true, true, "64K")]  // no "heapWithWifi" on the S3
    public void The_ESP32s_heap_beside_Wi_Fi_and_Bluetooth_LE_is_the_blocks_heapWithWifi(string board, bool wifi, bool ble, string heap)
    {
        var target = Shipped.Load(board);
        EspIdfFeature[] features = [.. wifi ? new[] { EspIdfBuild.Wifi } : [], .. ble ? new[] { EspIdfBuild.Ble } : []];

        var copy = EspIdfBuild.On(target, features);

        Assert.Equal(heap, copy.Capabilities["heap"]);
        // the ESP32-CAM's heap is in its PSRAM: it keeps its own beside both radios
        Assert.Equal(EspIdfBuild.On(Shipped.Load("esp32-cam"), [EspIdfBuild.Wifi]).Capabilities["heap"],
            EspIdfBuild.On(Shipped.Load("esp32-cam"), [EspIdfBuild.Wifi, EspIdfBuild.Ble]).Capabilities["heap"]);
    }

    [Theory]
    [InlineData("esp32s3-devkitc", false)]
    [InlineData("esp32-devkitc", true)]
    public void The_runtime_adds_the_core_the_NimBLE_layer_and_sdkconfig_bles_lines_with_the_chips_and_the_coexistence(string board,
        bool controllerLines)
    {
        var runtime = new EspIdfXtensaRuntime();
        var target = Shipped.Load(board);
        var alone = EspIdfBuild.On(target, [EspIdfBuild.Ble]);
        var both = EspIdfBuild.On(target, [EspIdfBuild.Wifi, EspIdfBuild.Ble]);
        var wifi = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        // the core among the objects, last, so that every other program's objects stay as they were; none without Ble
        Assert.Equal(EspIdfXtensaRuntime.BleFileName, runtime.Startup(alone).Files[^1].FileName);
        Assert.Equal(EspIdfXtensaRuntime.BleFileName, runtime.Startup(both).Files[^1].FileName);
        Assert.DoesNotContain(runtime.Startup(wifi).Files, file => file.FileName == EspIdfXtensaRuntime.BleFileName);
        Assert.Equal(runtime.Startup(wifi).Files.Select(file => file.FileName), runtime.Startup(alone).Files.SkipLast(1).Select(file => file.FileName));

        // the NimBLE layer in the glue after Wi-Fi's, and alone without it
        var glue = runtime.Glue(both, [EspIdfBuild.Wifi, EspIdfBuild.Ble]).Files.Select(file => file.FileName).ToList();
        Assert.Equal(glue.IndexOf(EspIdfXtensaRuntime.WifiFileName) + 1, glue.IndexOf(EspIdfXtensaRuntime.BleGlueFileName));
        Assert.Contains(EspIdfXtensaRuntime.BleGlueFileName, runtime.Glue(alone, [EspIdfBuild.Ble]).Files.Select(file => file.FileName));
        Assert.DoesNotContain(EspIdfXtensaRuntime.WifiFileName, runtime.Glue(alone, [EspIdfBuild.Ble]).Files.Select(file => file.FileName));
        Assert.DoesNotContain(EspIdfXtensaRuntime.BleGlueFileName, runtime.Glue(wifi, [EspIdfBuild.Wifi]).Files.Select(file => file.FileName));

        // sdkconfig.ble after the rest: NimBLE on, Bluedroid off, no central or observer, one connection, no pairing, MTU 23,
        // legacy advertising, its log at warnings; the ESP32's controller in BLE mode alone; the coexistence last
        static List<string> Lines(IEnumerable<string> lines) => [.. lines.Where(line => !line.StartsWith('#') && line.Length > 0)];
        var aloneLines = Lines(runtime.Sdkconfig(alone, [EspIdfBuild.Ble]));
        var bothLines = Lines(runtime.Sdkconfig(both, [EspIdfBuild.Wifi, EspIdfBuild.Ble]));
        var wifiLines = Lines(runtime.Sdkconfig(wifi, [EspIdfBuild.Wifi]));
        string[] nimble =
        [
            "CONFIG_BT_ENABLED=y", "CONFIG_BT_BLUEDROID_ENABLED=n", "CONFIG_BT_NIMBLE_ENABLED=y", "CONFIG_BT_NIMBLE_ROLE_CENTRAL=n",
            "CONFIG_BT_NIMBLE_ROLE_OBSERVER=n", "CONFIG_BT_NIMBLE_MAX_CONNECTIONS=1", "CONFIG_BT_NIMBLE_SECURITY_ENABLE=n",
            "CONFIG_BT_NIMBLE_ATT_PREFERRED_MTU=23", "CONFIG_BT_NIMBLE_EXT_ADV=n", "CONFIG_BT_NIMBLE_LOG_LEVEL_WARNING=y",
        ];
        string[] controller = controllerLines
            ? ["CONFIG_BTDM_CTRL_MODE_BLE_ONLY=y", "CONFIG_BTDM_CTRL_MODE_BR_EDR_ONLY=n", "CONFIG_BTDM_CTRL_MODE_BTDM=n",
                "CONFIG_BTDM_CTRL_BLE_MAX_CONN=1"]
            : [];
        Assert.Equal([.. nimble, .. controller, "CONFIG_ESP_COEX_SW_COEXIST_ENABLE=n"], aloneLines[^(nimble.Length + controller.Length + 1)..]);
        Assert.Equal([.. nimble, .. controller, "CONFIG_ESP_COEX_SW_COEXIST_ENABLE=y"], bothLines[^(nimble.Length + controller.Length + 1)..]);
        Assert.DoesNotContain(wifiLines, line => line.StartsWith("CONFIG_BT_", StringComparison.Ordinal));
        Assert.Equal(wifiLines, bothLines[..wifiLines.Count]);   // Wi-Fi's lines as they were, Bluetooth LE's after them
        Assert.Equal(controllerLines ? "sdkconfig.ble.esp32" : "sdkconfig.ble.esp32s3", EspIdfXtensaRuntime.ChipBleSdkconfigFileName(target));
    }

    // ---- builds with ESP-IDF ----

    /// <summary>
    /// The example, esp32s3-ble-serial, built with ESP-IDF 6.1.1 for the S3 and the ESP32 (the radio's network): an ESP-IDF
    /// app of Bluetooth LE alone, within the 1.5 MB partition, near docs/targets/esp-idf.md's 416.4 KB and 119.1 KB of
    /// internal RAM on the S3, 391.7 KB and 128.6 KB on the ESP32.
    /// </summary>
    [EspIdfTheory]
    [RunsLong]
    [InlineData("esp32s3-devkitc", "416.4", "119.1")]
    [InlineData("esp32-devkitc", "391.7", "128.6")]
    public void The_example_builds_as_an_ESP_IDF_app_of_Bluetooth_LE_alone_at_the_docs_sizes(string board, string appKb, string ramKb)
    {
        var (app, ram) = (double.Parse(appKb, System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(ramKb, System.Globalization.CultureInfo.InvariantCulture));
        var source = File.ReadAllText(Path.Combine(Repository.Examples, "esp32s3-ble-serial", "Program.cs"));

        var build = Build(source, board, "BleSerialExample");
        output.WriteLine($"{board}: {build.Memory}");

        var sizes = Assert.IsType<ChipSharp.Toolchain.EspIdf.EspIdfSizes>(build.Memory.EspIdf);
        Assert.Equal(1536UL * 1024, sizes.Partition);
        Assert.InRange(sizes.App / 1024.0, app * 0.9, app * 1.1);
        Assert.InRange(sizes.Ram / 1024.0, ram * 0.9, ram * 1.1);
    }

    /// <summary>
    /// BleSerial and Wifi in a program that makes objects, built for the ESP32: both radios side by side with the 32 KB heap
    /// (64 KB overflowed dram0_0_seg by 8,040 bytes), near docs/targets/esp-idf.md's 944.6 KB and 213.5 KB.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public void Wifi_Bluetooth_LE_and_a_32_KB_heap_link_together_on_the_ESP32()
    {
        const string Source = """
            using System;
            using System.Collections.Generic;
            using ChipSharp.Hardware;

            var kept = new List<int>();
            for (var i = 0; i < 100; i++) kept.Add(i * 3);
            Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 10_000) + " kept " + kept.Count);
            BleSerial.Open("ChipSharp");
            Console.WriteLine("free " + Memory.SystemFree);
            """;

        var build = Build(Source, "esp32-devkitc", "BleWifi");
        output.WriteLine(build.Memory.ToString());

        var sizes = Assert.IsType<ChipSharp.Toolchain.EspIdf.EspIdfSizes>(build.Memory.EspIdf);
        Assert.Equal(1536UL * 1024, sizes.Partition);
        Assert.InRange(sizes.App / 1024.0, 944.6 * 0.9, 944.6 * 1.1);
        Assert.True(sizes.Ram < sizes.RamTotal, build.Memory.ToString());
        Assert.Contains("the managed heap's 32 KB", build.Memory.Text, StringComparison.Ordinal);
    }

    // ---- helpers ----

    private static string InService(string uuid) => $$"""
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

    /// <summary><paramref name="source"/> built for <paramref name="board"/> on the chip's radio (the network "wifi") with ESP-IDF.</summary>
    private ChipSharp.Build.BuildResult Build(string source, string board, string name) => board == "esp32-devkitc"
        ? EspIdfEsp32.Build(source, Path.Combine(_scratch, name), EspIdfEsp32.DevKitC, "wifi", name)
        : EspIdfTestBuild.Build(source, Path.Combine(_scratch, name), "wifi", name);
}
