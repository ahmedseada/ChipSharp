using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The CPU interrupt lines the ESP32-S3's and the ESP32's runtimes take (P1b chose device mode's against main's claims):
/// on the S3 the SPI peripheral line 18 and the I2C target line 13, on the ESP32 the SPI peripheral line 8, and native
/// CAN's TWAI keeps 17 on both; no line of the S3's is taken twice (the delay's 1, the timer event's 2, the pin event's 3,
/// the USB console's receive 9 beside them).
/// </summary>
public sealed partial class InterruptLineTests
{
    private static string Source(string project, string file) =>
        File.ReadAllText(Path.Combine(Repository.Root, "src", project, file));

    [Fact]
    public void Device_mode_and_CAN_take_the_lines_chosen_against_the_others()
    {
        Assert.Contains("#define LINE_SPI_PERIPHERAL 18\n", Source("ChipSharp.Runtime.Esp32s3", "esp32s3_device.h").ReplaceLineEndings("\n"));
        Assert.Contains("#define LINE_I2C_TARGET 13\n", Source("ChipSharp.Runtime.Esp32s3", "esp32s3_i2c_target.c").ReplaceLineEndings("\n"));
        Assert.Contains("#define TWAI_LINE 17u\n", Source("ChipSharp.Runtime.Esp32s3", "esp32s3_twai.h").ReplaceLineEndings("\n"));
        Assert.Contains("#define LINE_SPI_PERIPHERAL 8u\n", Source("ChipSharp.Runtime.Esp32", "esp32_device.h").ReplaceLineEndings("\n"));
        Assert.Contains("#define TWAI_LINE 17u\n", Source("ChipSharp.Runtime.Esp32", "esp32_twai.h").ReplaceLineEndings("\n"));
    }

    [Fact]
    public void No_line_of_the_S3s_runtime_is_taken_twice()
    {
        var lines = new List<(string Name, int Line)>();
        foreach (var file in Directory.GetFiles(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Esp32s3"), "*.*")
                     .Where(path => path.EndsWith(".c", StringComparison.Ordinal) || path.EndsWith(".h", StringComparison.Ordinal)))
        {
            foreach (Match match in LineDefine().Matches(File.ReadAllText(file)))
            {
                lines.Add((match.Groups["name"].Value, int.Parse(match.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        Assert.Equal(
            [("ESP_LINE_DELAY", 1), ("ESP_LINE_TIMER_EVENT", 2), ("ESP_LINE_PIN_EVENT", 3), ("ESP_LINE_USB_RECEIVE", 9),
                ("LINE_I2C_TARGET", 13), ("TWAI_LINE", 17), ("LINE_SPI_PERIPHERAL", 18)],
            lines.OrderBy(line => line.Line));
        Assert.Equal(lines.Count, lines.Select(line => line.Line).Distinct().Count());
    }

    [GeneratedRegex(@"#define (?<name>(?:ESP_)?LINE_\w+|TWAI_LINE) (?<line>\d+)u?\b")]
    private static partial Regex LineDefine();
}
