using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// An ESP-IDF build whose app is bigger than its partition stops with a plain message (EspIdfAppTooBig): the sizes in KB,
/// the target, what of ESP-IDF's the program uses that takes room (only what it uses), and the log's path. The output is
/// ESP-IDF v6.1.1's own: its components/partition_table/check_sizes.py run on a 1617 KB file against a build's partition
/// table (the 1536 KB factory app), as the build's app_check_size step runs it, inside Ninja's lines.
/// </summary>
public sealed class EspIdfAppTooBigTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private const string Log = "/builds/abc/build/chipsharp-build.log";

    /// <summary>What Ninja printed when the size check stopped it (the check's two lines are ESP-IDF v6.1.1's, verbatim).</summary>
    private const string Output = """
        [1302/1304] Generating binary image from built executable
        Generated /builds/abc/build/chipsharp.bin
        [1303/1304] cd /builds/abc/build/esp-idf/esptool_py && python check_sizes.py --offset 0x8000 partition --type app /builds/abc/build/partition_table/partition-table.bin /builds/abc/build/chipsharp.bin
        FAILED: esp-idf/esptool_py/CMakeFiles/app_check_size
        Error: app partition is too small for binary chipsharp.bin size 0x194440:
          - Part 'factory' 0/0 @ 0x10000 size 0x180000 (overflow 0x14440)
        ninja: build stopped: subcommand failed.

        """;

    [Fact]
    public void The_message_says_the_sizes_the_target_and_only_what_the_program_uses()
    {
        var target = EspIdfBuild.On(Shipped.Load("wt32-eth01"), [EspIdfBuild.Wifi, EspIdfBuild.Ble, EspIdfBuild.Net, EspIdfBuild.Ethernet]);

        Assert.Equal("The program's ESP-IDF app is 1617.1 KB, 81.1 KB more than its 1536.0 KB partition on 'wt32-eth01'. " +
            "Most of it is what the program uses of ESP-IDF: Wi-Fi's driver and its WPA supplicant (Wifi), Bluetooth LE's " +
            "NimBLE and its controller (Ble, BleSerial), the Ethernet MAC's and PHY's drivers (Ethernet) and lwIP, the TCP/IP " +
            "stack (Net). Leave out what the program does not need, or make its own code and constants smaller. ESP-IDF's size " +
            "check: \"app partition is too small for binary chipsharp.bin size 0x194440\". The whole log: " +
            "'/builds/abc/build/chipsharp-build.log'.", EspIdfAppTooBig.Explain(Output, target, Log));
    }

    [Theory]
    [InlineData("thread", "OpenThread and the 802.15.4 radio's driver (ThreadNetwork)")]
    [InlineData("zigbee", "Espressif's Zigbee stack and the 802.15.4 radio's driver (Zigbee)")]
    public void A_program_with_one_feature_is_told_of_that_one_and_Windows_line_ends_are_read_too(string feature, string told)
    {
        var target = EspIdfBuild.On(Shipped.Load("esp32c6-supermini"), [EspIdfBuild.Features.Single(one => one.Name == feature)]);

        var message = EspIdfAppTooBig.Explain(Output.ReplaceLineEndings("\r\n"), target, Log);      // \r\n even where the file has them

        Assert.NotNull(message);
        Assert.Contains("on 'esp32c6-supermini'. Most of it is what the program uses of ESP-IDF: " +
            told + ". Leave out", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Wi-Fi", message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The one combination docs/hardware/thread.md says does not fit the ESP32-C6: Wifi, Net and BleSerial beside a
    /// ThreadNetwork that joins by a code and adds boards by theirs. The two sizes are that build's own (ESP-IDF v6.1.1).
    /// </summary>
    [Fact]
    public void Thread_with_its_codes_beside_Wifi_Net_and_Bluetooth_LE_is_told_all_four_and_how_much_too_big()
    {
        var target = EspIdfBuild.On(Shipped.Load("esp32c6-supermini"),
            [EspIdfBuild.Wifi, EspIdfBuild.Ble, EspIdfBuild.Net, EspIdfBuild.Thread]);

        Assert.StartsWith("The program's ESP-IDF app is 1584.5 KB, 48.5 KB more than its 1536.0 KB partition on 'esp32c6-supermini'. " +
            "Most of it is what the program uses of ESP-IDF: Wi-Fi's driver and its WPA supplicant (Wifi), Bluetooth LE's NimBLE " +
            "and its controller (Ble, BleSerial), OpenThread and the 802.15.4 radio's driver (ThreadNetwork) and lwIP, the TCP/IP " +
            "stack (Net). Leave out what the program does not need", EspIdfAppTooBig.Explain(Output
                .Replace("size 0x194440", "size 0x18c1d0", StringComparison.Ordinal)
                .Replace("overflow 0x14440", "overflow 0xc1d0", StringComparison.Ordinal), target, Log), StringComparison.Ordinal);
    }

    [Fact]
    public void Any_other_failure_is_left_to_the_logs_end()
    {
        var target = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);

        Assert.Null(EspIdfAppTooBig.Explain("FAILED: esp-idf/main/CMakeFiles/__idf_main.dir/glue.c.obj\nerror: expected ';'\n",
            target, Log));
        // the size check's line when the app fits (and its warning when nearly full) is no failure
        Assert.Null(EspIdfAppTooBig.Explain("chipsharp.bin binary size 0x16e360 bytes. Smallest app partition is 0x180000 bytes. " +
            "0x11ca0 bytes (5%) free.\nWarning: The smallest app partition is nearly full (5% free space left)!\n", target, Log));
    }
}
