using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// The overloads of Ble that take the Bluetooth SIG's names instead of numbers (the no-hex wave, 2026-12-22:
/// Ble.Advertise(name, BleCompany, data), Ble.Characteristic(BleService, BleCharacteristic, ...) and
/// Ble.Characteristic(string, BleCharacteristic, ...)), in the whole-program pass: the rules the number overloads have
/// hold them too. A constant maxLength outside 1 to 20 is a problem; a target without a radio refuses them at each place,
/// in the line its number overloads get (BleCheckTests); the nRF52840 SuperMini runs all three (the GATT peripheral of
/// Bluetooth LE step 4), and a target of the beacon's role alone refuses the peripheral's in its beacons-so-far line
/// (BleNrf52840CheckTests); a build for the interpreter refuses them as the native code's only (BleHostCheckTests).
/// </summary>
public sealed class BleNamesCheckTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Support.Scratch.Delete(_scratch);

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that calls the three overloads once each (three places).</summary>
    private const string Names = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;

            static void Main()
            {
                Span<byte> count = stackalloc byte[1];
                Ble.Advertise("ChipSharp", BleCompany.Testing, count);
                got = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read | BleAccess.Notify, 1);
                got = Ble.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", BleCharacteristic.Temperature, BleAccess.Read, 2);
            }
        }
        """;

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void A_constant_maxLength_outside_1_to_20_is_a_problem_on_the_overloads_that_take_names(int maxLength)
    {
        var length = maxLength.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(
            $"got = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read, {length});\n" +
            $"got = Ble.Characteristic(\"180F\", BleCharacteristic.BatteryLevel, BleAccess.Read, {length});\n" +
            "got = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read, 20);\n" +
            "got = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read);\n")));

        // the two with the constant, one line; 20 and the default (20) pass
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith($"a characteristic's maxLength is 1 to 20 bytes, not {maxLength}: 2 places in Program.Main", line,
            StringComparison.Ordinal);
        Assert.EndsWith("split a longer value over several characteristics, or send it as bytes through BleSerial.", line,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("pico")]
    public void A_target_without_a_radio_refuses_the_overloads_that_take_names_at_each_place(string target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Names), Targets.Load(target));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Ble needs Bluetooth LE, and the target '{target}' has no Bluetooth radio: " +
            "3 places in Program.Main", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Bluetooth LE step 4: the SuperMini runs the peripheral, so the characteristics' overloads pass there with the
    /// beacon's; a SuperMini of the beacon's role alone (a board of one's own, step 3's roles) still refuses the two
    /// characteristics in its beacons-so-far line and lets the beacon's overload through.
    /// </summary>
    [Fact]
    public void On_the_nRF52840_SuperMini_the_three_pass_and_with_the_beacons_role_alone_the_characteristics_are_refused_as_beacons_so_far()
    {
        var beaconOnly = BleNrf52840CheckTests.TargetsWith(_scratch, new()
        {
            ["nrf52840-beacon"] = """{ "inherits": "nrf52840-supermini", "ble": { "roles": ["beacon"] } }""",
        }).Load("nrf52840-beacon");
        var beaconSource = Program("Span<byte> count = stackalloc byte[1];\nBle.Advertise(\"ChipSharp\", BleCompany.Testing, count);\n");

        var supermini = WholeProgramPass.Check(InterruptCheckTests.Load(Names), Targets.Load("nrf52840-supermini"));
        Assert.True(supermini.IsSupported, supermini.Summary);

        var beacon = WholeProgramPass.Check(InterruptCheckTests.Load(beaconSource), beaconOnly);
        var names = WholeProgramPass.Check(InterruptCheckTests.Load(Names), beaconOnly);
        Assert.True(beacon.IsSupported, beacon.Summary);
        var line = Assert.Single(names.Groups).Line;
        Assert.StartsWith("ChipSharp runs Bluetooth LE beacons on the target 'nrf52840-beacon' so far (Ble.Advertise and " +
            "Ble.Stop), not yet a peripheral (Ble.Characteristic, Start, Write, Read, IsConnected and IsSubscribed) or " +
            "BleSerial: 2 places in Program.Main", line, StringComparison.Ordinal);
        Assert.Equal(2, names.Problems.Count);
    }

    [Theory]
    [InlineData("host-vm", null)]
    [InlineData("host", "interpreter")]
    public void A_build_for_the_interpreter_refuses_the_overloads_that_take_names_as_the_native_codes_only(string target,
        string? engine)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Names), Targets.Load(target), engine);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Ble is the native code's only, and this build of the target '{target}' is " +
            "for the interpreter: 3 places in Program.Main", line, StringComparison.Ordinal);
        Assert.Contains("--engine native", line, StringComparison.Ordinal);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Names), Targets.Load(target), "native").IsSupported);
    }

    [Fact]
    public void On_the_PC_and_without_a_target_the_overloads_that_take_names_pass()
    {
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Names)).IsSupported);
        var host = WholeProgramPass.Check(InterruptCheckTests.Load(Names), Targets.Load("host"));
        Assert.True(host.IsSupported, host.Summary);
    }

    /// <summary><paramref name="statements"/> as Main's body, with a volatile int <c>got</c>.</summary>
    private static string Program(string statements) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;

            static void Main()
            {
                {{statements}}
            }
        }
        """;
}
