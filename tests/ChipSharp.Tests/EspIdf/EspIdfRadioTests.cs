using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The Wi-Fi access point and ESP-NOW in an ESP-IDF build (networking N5b), without building: a build made for one feature
/// has the others' capabilities off; the radio's one owner (espidf_radio.c) is only in a program that uses one of the two,
/// where the station's file goes through it; each one's own file, with every function of its section, and sdkconfig lines;
/// and ADC2's pins are the radio's with them as with Wifi.
/// </summary>
public sealed class EspIdfRadioTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The features by their names, and the radio's files the glue has for them, in its order.</summary>
    public static TheoryData<string, string> Glue => new()
    {
        { "wifi", "espidf_wifi.c" },
        { "accessPoint", "espidf_radio.h espidf_radio.c espidf_access_point.c" },
        { "espNow", "espidf_radio.h espidf_radio.c espidf_espnow.c" },
        { "wifi accessPoint", "espidf_wifi.c espidf_radio.h espidf_radio.c espidf_access_point.c" },
        { "wifi accessPoint espNow", "espidf_wifi.c espidf_radio.h espidf_radio.c espidf_access_point.c espidf_espnow.c" },
    };

    [Theory]
    [MemberData(nameof(Glue))]
    public void The_glue_has_the_radios_owner_only_for_the_access_point_and_ESP_NOW(string names, string files)
    {
        foreach (var board in new[] { "esp32s3-devkitc", "esp32-devkitc" })
        {
            var features = Features(names);
            var glue = new EspIdfXtensaRuntime().Glue(EspIdfBuild.On(Shipped.Load(board), features), features).Files;

            Assert.Equal(files.Split(' ').Order(StringComparer.Ordinal), glue.Select(file => file.FileName)
                .Where(name => Regex.IsMatch(name, "_(wifi|radio|access_point|espnow)\\.")).Order(StringComparer.Ordinal));
            if (glue.FirstOrDefault(file => file.FileName == "espidf_wifi.c") is { } station)
            {
                // the same file, whose lines keep their numbers, with the radio's owner in place of the driver's three calls
                var shared = features.Count > 1;
                Assert.Equal(shared, station.Content.StartsWith("#define CHIPSHARP_RADIO_SHARED 1\n#include \"espidf_radio.h\"\n#line 1\n",
                    StringComparison.Ordinal));
                Assert.EndsWith(WifiAlone(board), station.Content);
            }
        }
    }

    [Fact]
    public void A_build_made_for_one_feature_has_the_others_off()
    {
        foreach (var board in new[] { "esp32s3-devkitc", "esp32s3-n16r8", "esp32-devkitc", "esp32-cam" })
        {
            var target = Shipped.Load(board);
            Assert.False(target.HasCapability("wifiAccessPoint") || target.HasCapability("espNow"));   // the freestanding build
            var wifi = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);
            Assert.False(wifi.HasCapability("wifiAccessPoint") || wifi.HasCapability("espNow"));
            var both = EspIdfBuild.On(target, [EspIdfBuild.AccessPoint, EspIdfBuild.EspNow]);
            Assert.True(both.HasCapability("wifiAccessPoint") && both.HasCapability("espNow"));
            Assert.False(both.HasCapability("wifi") || both.HasCapability("net") || both.HasCapability("ble"));
        }
    }

    [Fact]
    public void The_access_point_has_room_for_fifteen_stations_and_no_other_program_has_its_lines()
    {
        string[] lines = ["CONFIG_ESP_WIFI_ESPNOW_MAX_ENCRYPT_NUM=2", "CONFIG_LWIP_DHCPS_MAX_STATION_NUM=15"];
        var runtime = new EspIdfXtensaRuntime();
        IReadOnlyList<string> Lines(string names) => runtime.Sdkconfig(EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), Features(names)), Features(names));

        foreach (var names in new[] { "accessPoint", "wifi accessPoint", "accessPoint espNow" })
        {
            Assert.All(lines, line => Assert.Contains(line, Lines(names)));
        }

        foreach (var names in new[] { "wifi", "espNow", "wifi net" })
        {
            Assert.All(lines, line => Assert.DoesNotContain(line, Lines(names)));
        }
    }

    [Fact]
    public void Each_ones_own_file_and_no_other_defines_every_function_of_its_section()
    {
        var features = Features("wifi accessPoint espNow");
        var target = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), features);
        var glue = new EspIdfXtensaRuntime().Glue(target, features).Files;
        var functions = HardwareContract.For(target).Select(function => function.Name)
            .Where(name => name.StartsWith("ChipSharp_Runtime_AccessPoint", StringComparison.Ordinal)
                || name.StartsWith("ChipSharp_Runtime_EspNow", StringComparison.Ordinal)).ToList();

        Assert.InRange(functions.Count, 10, 20);
        // (twice in it: for a build with the radio and for one without, "espIdf.network")
        Assert.All(functions, name => Assert.Equal(name.Contains("AccessPoint", StringComparison.Ordinal) ? "espidf_access_point.c" : "espidf_espnow.c",
            Assert.Single(glue, file => Regex.IsMatch(file.Content, $@"(?m)^[a-z][^;=\n]*\b{name}\([^;{{]*\)\s*\{{")).FileName));
    }

    [Theory]
    [InlineData("WifiAccessPoint.Stop();", "WifiAccessPoint")]
    [InlineData("EspNow.Stop();", "EspNow")]
    [InlineData("WifiAccessPoint.Stop(); EspNow.Stop();", "WifiAccessPoint and EspNow")]
    public void ADC2s_pins_are_the_radios_in_a_program_that_uses_either(string body, string uses)
    {
        AnalysisResult Check(string pin) => WholeProgramPass.Check(InterruptCheckTests.Load(
            $"using ChipSharp.Hardware;\n\nAdc.Input({pin});\nSystem.Console.WriteLine(Adc.Read({pin}));\n{body}"), Shipped.Load("esp32s3-devkitc"));

        var line = Assert.Single(Check("12").Groups).Line;

        Assert.StartsWith($"Adc cannot read GPIO 12 in a program that uses {uses} on 'esp32s3-devkitc': GPIO 12 is one of ADC2's, and " +
            "ADC2 is the Wi-Fi radio's while Wi-Fi is on: 2 places", line);
        Assert.True(Check("4").IsSupported);
    }

    private static string WifiAlone(string board) => new EspIdfXtensaRuntime()
        .Glue(EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi]), [EspIdfBuild.Wifi]).Files.Single(file => file.FileName == "espidf_wifi.c").Content;

    private static List<EspIdfFeature> Features(string names) =>
        [.. EspIdfBuild.Features.Where(feature => names.Split(' ').Contains(feature.Name, StringComparer.OrdinalIgnoreCase))];
}
