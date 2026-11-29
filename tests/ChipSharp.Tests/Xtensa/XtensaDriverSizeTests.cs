using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// What the pin, PWM and serial parts, the timing-protocol parts, the radio parts and ChipSharp.Hardware's H1 calls take
/// of the ESP32's and the ESP32-S3's IRAM and DRAM, built as chipsharp build -t esp32-devkitc and -t esp32s3-devkitc do
/// (<see cref="PartSizes"/>): each part's whole-number members in a program, against the same program's
/// ChipSharp.Hardware calls without it, within a budget of what was measured and about a tenth more. The ESP32's IRAM and
/// DRAM are apart; the ESP32-S3's report counts the SRAM the two share, so its DRAM grows by the part's code too, and its
/// RAM budget is over that.
/// </summary>
public sealed class XtensaDriverSizeTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>Each part's budget on the ESP32: bytes of IRAM, and of DRAM, over its baseline.</summary>
    private static readonly Dictionary<string, (int Flash, int Ram)> Esp32 = new()
    {
        ["Button"] = (176, 16),
        ["Encoder"] = (144, 48),
        ["Relay"] = (72, 16),
        ["Buzzer"] = (176, 16),
        ["Servo"] = (96, 16),
        ["Motor"] = (272, 16),
        ["Gps"] = (1696, 160),
        ["Ultrasonic"] = (352, 16),
        ["Dht"] = (608, 16),
        ["OneWire"] = (3792, 48),
        ["OneWire+Ds18b20"] = (6736, 48),
        ["Hx711"] = (512, 16),
        ["IrNec"] = (800, 16),
        ["Keypad"] = (880, 16),
        ["Rc522"] = (5936, 368),
        ["Nrf24"] = (4768, 176),
        ["EspAt"] = (4736, 560),
        ["Interrupts.Off/Restore"] = (72, 16),
        ["Pin.Low/Release"] = (528, 16),
        ["Pin.PulseIn"] = (688, 16),
    };

    /// <summary>The same on the ESP32-S3; its RAM over the part's code.</summary>
    private static readonly Dictionary<string, (int Flash, int Ram)> Esp32s3 = new()
    {
        ["Button"] = (176, 40),
        ["Encoder"] = (144, 56),
        ["Relay"] = (72, 40),
        ["Buzzer"] = (176, 40),
        ["Servo"] = (96, 36),
        ["Motor"] = (272, 44),
        ["Gps"] = (1696, 148),
        ["Ultrasonic"] = (352, 32),
        ["Dht"] = (608, 44),
        ["OneWire"] = (3808, 52),
        ["OneWire+Ds18b20"] = (6736, 64),
        ["Hx711"] = (512, 32),
        ["IrNec"] = (800, 44),
        ["Keypad"] = (896, 44),
        ["Rc522"] = (5872, 344),
        ["Nrf24"] = (4784, 168),
        ["EspAt"] = (4736, 516),
        ["Interrupts.Off/Restore"] = (80, 36),
        ["Pin.Low/Release"] = (336, 44),
        ["Pin.PulseIn"] = (864, 32),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public static TheoryData<string, string> Parts
    {
        get
        {
            var parts = new TheoryData<string, string>();
            foreach (var part in Esp32.Keys)
            {
                parts.Add("esp32-devkitc", part);
            }

            foreach (var part in Esp32s3.Keys)
            {
                parts.Add("esp32s3-devkitc", part);
            }

            return parts;
        }
    }

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaTheory]
    [MemberData(nameof(Parts))]
    public void A_part_takes_no_more_than_its_budget_over_its_calls_of_ChipSharp_Hardware(string board, string part)
    {
        var s3 = board == "esp32s3-devkitc";
        var (flash, ram) = PartSizes.Cost(output, _scratch, s3 ? PartWiring.Esp32s3 : PartWiring.Esp32, part);

        var budget = (s3 ? Esp32s3 : Esp32)[part];
        Assert.InRange(flash, 1ul, (ulong)budget.Flash);
        Assert.InRange(ram, 0ul, (s3 ? flash : 0) + (ulong)budget.Ram);
    }
}
