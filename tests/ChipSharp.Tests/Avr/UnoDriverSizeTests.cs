using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// What the pin, PWM and serial parts, the timing-protocol parts, the radio parts and ChipSharp.Hardware's H1 calls take
/// of the Uno's flash and RAM, built as chipsharp build -t uno does (<see cref="PartSizes"/>): each part's
/// whole-number members in a program, against the same program's ChipSharp.Hardware calls without it, within a budget of
/// what was measured and about a tenth more, so that a part does not grow unseen.
/// </summary>
public sealed class UnoDriverSizeTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>Each part's budget: bytes of flash, and of RAM, over its baseline.</summary>
    private static readonly Dictionary<string, (int Flash, int Ram)> Budgets = new()
    {
        ["Button"] = (256, 16),
        ["Encoder"] = (256, 16),
        ["Relay"] = (64, 16),
        ["Buzzer"] = (464, 16),
        ["Servo"] = (416, 16),
        ["Motor"] = (528, 16),
        ["Gps"] = (2576, 48),
        ["Ultrasonic"] = (832, 16),
        ["Dht"] = (944, 16),
        ["OneWire"] = (3360, 32),
        ["OneWire+Ds18b20"] = (5024, 32),
        ["Hx711"] = (1056, 16),
        ["IrNec"] = (1360, 16),
        ["Keypad"] = (768, 16),
        ["Rc522"] = (6592, 16),
        ["Nrf24"] = (3696, 16),
        ["EspAt"] = (7968, 128),
        ["Interrupts.Off/Restore"] = (64, 16),
        ["Pin.Low/Release"] = (176, 16),
        ["Pin.PulseIn"] = (576, 16),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Parts => [.. Budgets.Keys];

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrTheory]
    [MemberData(nameof(Parts))]
    public void A_part_takes_no_more_than_its_budget_over_its_calls_of_ChipSharp_Hardware(string part)
    {
        var (flash, ram) = PartSizes.Cost(output, _scratch, PartWiring.Uno, part);

        Assert.InRange(flash, 1ul, (ulong)Budgets[part].Flash);
        Assert.InRange(ram, 0ul, (ulong)Budgets[part].Ram);
    }
}
