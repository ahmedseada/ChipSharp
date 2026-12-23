using ChipSharp.Abstractions;
using ChipSharp.Tests.Components;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm8;

/// <summary>
/// What the pin, PWM and serial parts, the timing-protocol parts, the radio parts and ChipSharp.Hardware's H1 calls take
/// of the STM8S103's flash and RAM, built as chipsharp build -t stm8s103-board does (<see cref="PartSizes"/>): each part's
/// whole-number members in a program, against the same program's ChipSharp.Hardware calls without it, within a budget of
/// what was measured and about a tenth more, so that a part does not grow unseen; the GPS parser's program fills the chip's
/// 8 KB to the last 200 bytes, and its budget is what is left. The DS18B20 with its bus, the RC522, the nRF24L01+ and the
/// ESP-AT modem do not fit with those calls, and the build says so.
/// </summary>
public sealed class Stm8DriverSizeTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>Each part's budget: bytes of flash, and of RAM, over its baseline.</summary>
    private static readonly Dictionary<string, (int Flash, int Ram)> Budgets = new()
    {
        ["Button"] = (768, 16),
        ["Encoder"] = (1648, 32),
        ["Relay"] = (352, 16),
        ["Buzzer"] = (880, 16),
        ["Servo"] = (928, 16),
        ["Motor"] = (1424, 16),
        ["Gps"] = (3600, 48),
        ["Ultrasonic"] = (1504, 16),
        ["Dht"] = (3520, 32),
        ["OneWire"] = (6096, 32),
        ["Hx711"] = (2384, 32),
        ["IrNec"] = (2176, 16),
        ["Keypad"] = (2640, 32),
        ["Interrupts.Off/Restore"] = (96, 16),
        ["Pin.Low/Release"] = (208, 16),
        ["Pin.PulseIn"] = (368, 16),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Parts => [.. Budgets.Keys];

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SdccTheory]
    [MemberData(nameof(Parts))]
    public void A_part_takes_no_more_than_its_budget_over_its_calls_of_ChipSharp_Hardware(string part)
    {
        var (flash, ram) = PartSizes.Cost(output, _scratch, PartWiring.Stm8, part);

        Assert.InRange(flash, 1ul, (ulong)Budgets[part].Flash);
        Assert.InRange(ram, 0ul, (ulong)Budgets[part].Ram);
    }

    [SdccTheory]
    [InlineData("OneWire+Ds18b20")]
    [InlineData("Rc522")]
    [InlineData("Nrf24")]
    [InlineData("EspAt")]
    public void A_part_that_does_not_fit_the_8_KB_is_refused_by_the_build_in_its_own_words(string part)
    {
        var error = Assert.Throws<ChipSharpException>(() => PartSizes.Cost(output, _scratch, PartWiring.Stm8, part));

        output.WriteLine(error.Message);
        Assert.Matches(@"does not fit in target 'stm8s103-board': its code, constants and the starting values of its " +
            @"variables need [0-9.]+ KB of flash, [0-9.]+ (KB|bytes) more than the target's 8 KB", error.Message);
    }
}
