using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Ch32v003;

/// <summary>
/// What the pin, PWM and serial parts, the timing-protocol parts, the radio parts and ChipSharp.Hardware's H1 calls take
/// of the CH32V003's flash and RAM, built as chipsharp build -t ch32v003-evt does (<see cref="PartSizes"/>): each part's
/// whole-number members in a program, against the same program's ChipSharp.Hardware calls without it, within a budget of
/// what was measured and about a tenth more, so that a part does not grow unseen.
/// </summary>
public sealed class Ch32v003DriverSizeTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>Each part's budget: bytes of flash, and of RAM, over its baseline.</summary>
    private static readonly Dictionary<string, (int Flash, int Ram)> Budgets = new()
    {
        ["Button"] = (112, 16),
        ["Encoder"] = (144, 16),
        ["Relay"] = (48, 16),
        ["Buzzer"] = (96, 16),
        ["Servo"] = (64, 16),
        ["Motor"] = (132, 16),
        ["Gps"] = (1920, 16),
        ["Ultrasonic"] = (336, 16),
        ["Dht"] = (496, 16),
        ["OneWire"] = (2576, 16),
        ["OneWire+Ds18b20"] = (4640, 32),
        ["Hx711"] = (496, 16),
        ["IrNec"] = (672, 16),
        ["Keypad"] = (512, 16),
        ["Rc522"] = (4672, 16),
        ["Nrf24"] = (3808, 16),
        ["EspAt"] = (4272, 80),
        ["Interrupts.Off/Restore"] = (52, 16),
        ["Pin.Low/Release"] = (240, 16),
        ["Pin.PulseIn"] = (336, 16),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Parts => [.. Budgets.Keys];

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Ch32v003Theory]
    [MemberData(nameof(Parts))]
    public void A_part_takes_no_more_than_its_budget_over_its_calls_of_ChipSharp_Hardware(string part)
    {
        var (flash, ram) = PartSizes.Cost(output, _scratch, PartWiring.Ch32v003, part);

        Assert.InRange(flash, 1ul, (ulong)Budgets[part].Flash);
        Assert.InRange(ram, 0ul, (ulong)Budgets[part].Ram);
    }
}
