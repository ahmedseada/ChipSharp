using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// What the pin, PWM and serial parts, the timing-protocol parts, the radio parts and ChipSharp.Hardware's H1 calls take
/// of the ESP32-C5's flash and RAM, built as chipsharp build -t esp32c5-devkitc does (<see cref="PartSizes"/>): each part's
/// whole-number members in a program, against the same program's ChipSharp.Hardware calls without it, within a budget of
/// what was measured and about a tenth more, so that a part does not grow unseen.
/// </summary>
public sealed class Esp32c5DriverSizeTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>Each part's budget: bytes of flash, and of RAM, over its baseline.</summary>
    private static readonly Dictionary<string, (int Flash, int Ram)> Budgets = new()
    {
        ["Button"] = (112, 112),
        ["Encoder"] = (128, 128),
        ["Relay"] = (40, 40),
        ["Buzzer"] = (84, 88),
        ["Servo"] = (64, 64),
        ["Motor"] = (112, 112),
        ["Gps"] = (1808, 1808),
        ["Ultrasonic"] = (256, 240),
        ["Dht"] = (448, 432),
        ["OneWire"] = (2384, 2368),
        ["OneWire+Ds18b20"] = (4528, 4544),
        ["Hx711"] = (416, 416),
        ["IrNec"] = (656, 656),
        ["Keypad"] = (448, 432),
        ["Rc522"] = (4544, 4544),
        ["Nrf24"] = (3664, 3664),
        ["EspAt"] = (4640, 4688),
        ["Interrupts.Off/Restore"] = (56, 56),
        ["Pin.Low/Release"] = (160, 160),
        ["Pin.PulseIn"] = (592, 592),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Parts => [.. Budgets.Keys];

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Esp32c5Theory]
    [MemberData(nameof(Parts))]
    public void A_part_takes_no_more_than_its_budget_over_its_calls_of_ChipSharp_Hardware(string part)
    {
        var (flash, ram) = PartSizes.Cost(output, _scratch, PartWiring.Esp32c5, part);

        Assert.InRange(flash, 1ul, (ulong)Budgets[part].Flash);
        Assert.InRange(ram, 0ul, (ulong)Budgets[part].Ram);
    }
}
