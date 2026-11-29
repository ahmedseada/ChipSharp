using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Sdk;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// What the pin, PWM and serial parts, the timing-protocol parts, the radio parts and ChipSharp.Hardware's H1 calls take
/// of the Pico's flash and RAM, built as chipsharp build -t pico does (<see cref="global::ChipSharp.Tests.Components.PartSizes"/>): each part's
/// whole-number members in a program, against the same program's ChipSharp.Hardware calls without it, within a budget of
/// what was measured and about a tenth more, so that a part does not grow unseen.
/// </summary>
public sealed class PicoDriverSizeTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>Each part's budget: bytes of flash, and of RAM, over its baseline.</summary>
    private static readonly Dictionary<string, (int Flash, int Ram)> Budgets = new()
    {
        ["Button"] = (128, 16),
        ["Encoder"] = (128, 16),
        ["Relay"] = (48, 16),
        ["Buzzer"] = (88, 16),
        ["Servo"] = (64, 16),
        ["Motor"] = (160, 16),
        ["Gps"] = (1648, 16),
        ["Ultrasonic"] = (272, 16),
        ["Dht"] = (384, 16),
        ["OneWire"] = (2240, 16),
        ["OneWire+Ds18b20"] = (3952, 32),
        ["Hx711"] = (400, 16),
        ["IrNec"] = (640, 16),
        ["Keypad"] = (576, 16),
        ["Rc522"] = (4960, 16),
        ["Nrf24"] = (3824, 16),
        ["EspAt"] = (3536, 16),
        ["Interrupts.Off/Restore"] = (44, 16),
        ["Pin.Low/Release"] = (128, 16),
        ["Pin.PulseIn"] = (336, 16),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Parts => [.. Budgets.Keys];

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoTheory]
    [MemberData(nameof(Parts))]
    public void A_part_takes_no_more_than_its_budget_over_its_calls_of_ChipSharp_Hardware(string part)
    {
        var (flash, ram) = global::ChipSharp.Tests.Components.PartSizes.Cost(output, _scratch, PartWiring.Pico, part);

        Assert.InRange(flash, 1ul, (ulong)Budgets[part].Flash);
        Assert.InRange(ram, 0ul, (ulong)Budgets[part].Ram);
    }
}

/// <summary>
/// A test that builds programs for the Pico with clang and ld.lld, once per case, each case in a collection of its own
/// (they run side by side). It is skipped, with the reason, on a machine without LLVM.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class PicoTheoryAttribute : TheoryAttribute
{
    public PicoTheoryAttribute()
    {
        if (PicoTools.MissingLlvm.Value is { } reason)
        {
            Skip = reason;
        }
    }
}
