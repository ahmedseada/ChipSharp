using ChipSharp.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The size budgets of Wi-Fi wave 2's piece E3, on the radio network (what a user builds; QEMU cannot run the radio, so
/// built, not booted): Settings (Storage's runtime with it) and ConsolePort each add at most 8 KB to a Wi-Fi app of the
/// S3 and of the ESP32 (measured: Settings 5,504 and 5,440 bytes, ConsolePort about 2 KB and 5,424); a Wi-Fi app of the
/// ESP32-CAM, with ESP-IDF's PSRAM support and its cache workaround, within 900 KB (838,544 bytes measured: the 850 KB of
/// the other boards no longer holds there); every app within its 1536 KB partition.
/// </summary>
public sealed class EspIdfE3SizeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>E3's RadioPlain: a join and the address, the Wi-Fi app every board's budget starts from.</summary>
    private const string Radio = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        if (Wifi.Connect("MyNetwork", "password"))
        {
            Console.WriteLine(Wifi.Address);
        }

        Wifi.Disconnect();

        """;

    public static TheoryData<string, string> Parts => new()
    {
        { "S3Settings", "Console.WriteLine(Settings.SetInt(1, 42) + \" \" + Settings.GetInt(1));" },
        { "S3ConsolePort", "ConsolePort.Open(); ConsolePort.WriteByte(65); ConsolePort.Flush();" },
        { "Esp32Settings", "Console.WriteLine(Settings.SetInt(1, 42) + \" \" + Settings.GetInt(1));" },
        { "Esp32ConsolePort", "ConsolePort.Open(); ConsolePort.WriteByte(65); ConsolePort.Flush();" },
    };

    [EspIdfTheory]
    [MemberData(nameof(Parts))]
    public void Settings_and_ConsolePort_each_add_at_most_8_KB_to_a_Wi_Fi_app_within_its_partition(string part, string statements)
    {
        var s3 = part.StartsWith("S3", StringComparison.Ordinal);
        // a ConsolePort program prints nothing on the console: the radio's address goes out through the port instead
        var radio = part.EndsWith("ConsolePort", StringComparison.Ordinal)
            ? Radio.Replace("Console.WriteLine(Wifi.Address);", "ConsolePort.WriteByte((byte)Wifi.Address.Value);", StringComparison.Ordinal)
            : Radio;
        var without = Build(radio, "Radio" + part, s3);
        var with = Build(radio + statements, part, s3);

        var size = new FileInfo(with.OutputPath).Length;
        var more = size - new FileInfo(without.OutputPath).Length;
        output.WriteLine($"{part}: {size:N0} bytes, {more:N0} more");
        Assert.True(more is > 0 and <= 8 * 1024, $"{part} takes {more:N0} bytes more, not 1 to 8 KB");
        Assert.True(size <= 850 * 1024, $"{part}: the app image is {size:N0} bytes, over 850 KB");
        Assert.Equal((ulong)EspIdfProject.AppPartitionBytes, Assert.IsType<EspIdfSizes>(with.Memory.EspIdf).Partition);
    }

    [EspIdfFact]
    public void A_Wi_Fi_app_of_the_ESP32_CAM_with_its_heap_in_the_PSRAM_is_within_900_KB_and_its_partition()
    {
        // a program with objects, so that it has the heap (one without has none, and its report says nothing of it)
        var build = EspIdfEsp32.Build(Radio + "var names = new System.Collections.Generic.List<string> { \"chip\" };\n" +
            "Console.WriteLine(names.Count);\n", Path.Combine(_scratch, "CamRadio"), EspIdfEsp32.Cam, "wifi", "CamRadio",
            [PicoBuild.ComponentsAssembly]);

        var size = new FileInfo(build.OutputPath).Length;
        output.WriteLine($"{size:N0} bytes: {build.Memory}");
        Assert.True(size <= 900 * 1024, $"the app image is {size:N0} bytes, over 900 KB");
        var sizes = Assert.IsType<EspIdfSizes>(build.Memory.EspIdf);
        Assert.True(sizes.App <= sizes.Partition && sizes.Partition == 0x180000, sizes.Text);
        Assert.True(sizes.Ram <= sizes.RamTotal, sizes.Text);
        Assert.EndsWith("the managed heap in the PSRAM (up to 4096 KB)", build.Memory.Text, StringComparison.Ordinal);
    }

    private BuildResult Build(string source, string name, bool s3) => s3
        ? EspIdfTestBuild.Build(source, Path.Combine(_scratch, name), "wifi", name, libraries: [PicoBuild.ComponentsAssembly])
        : EspIdfEsp32.Build(source, Path.Combine(_scratch, name), EspIdfEsp32.DevKitC, "wifi", name, [PicoBuild.ComponentsAssembly]);
}
