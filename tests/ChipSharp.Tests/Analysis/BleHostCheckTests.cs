using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Library;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// <c>chipsharp check</c> once the PC has Bluetooth LE (step 2: <c>"ble": true</c> in host.json, the stand-in of
/// <see cref="BleHostTests"/>): <c>host</c> and <c>host-c</c> let a program use every member of Ble and BleSerial, and
/// their hardware contract has the 14 Bluetooth functions; the constants are still checked there. The interpreter stays
/// as it is (the contract's Bluetooth entries say <c>Interpreter = false</c>): a build for it refuses them, saying they
/// are the native code's only, as it refuses ConsolePort, for <c>host-vm</c> (which inherits host's capabilities, "ble"
/// among them) and for <c>-t host --engine interpreter</c> alike; the same program built to native code passes.
/// <para>
/// Written before step 2, so skipped (<see cref="BleHostTests.NotYet"/>); today the PC refuses Ble as having no radio
/// (BleCheckTests). Un-skipping: remove the Skip.
/// </para>
/// </summary>
public sealed class BleHostCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that uses each of Ble's members once (nine places) and each of BleSerial's (eight).</summary>
    private const string Uses = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;
            static volatile bool on;

            static void Main()
            {
                const string Service = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";
                Span<byte> value = stackalloc byte[4];
                Ble.Advertise("ChipSharp");
                Ble.Advertise("ChipSharp", value);
                var led = Ble.Characteristic(Service, "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, maxLength: 1);
                Ble.Start("ChipSharp LED");
                on = Ble.IsConnected;
                Ble.Write(led, value);
                got = Ble.Read(led, value);
                on = Ble.IsSubscribed(led);
                Ble.Stop();

                BleSerial.Open("ChipSharp");
                BleSerial.Write(value);
                BleSerial.WriteByte(1);
                got = BleSerial.Read(value) + BleSerial.ReadByte() + BleSerial.Available();
                BleSerial.Flush();
                on = BleSerial.Connected();
            }
        }
        """;

    [Theory(Skip = BleHostTests.NotYet)]
    [InlineData("host")]
    [InlineData("host-c")]
    public void The_PC_has_Bluetooth_LE_and_lets_a_program_use_every_member_of_Ble_and_BleSerial(string target)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasCapability("ble"));
        Assert.Equal("true", description.Capabilities["ble"]);
        Assert.Null(description.Settings["ble"]);                    // a stand-in: no radio to name

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Equal(["ChipSharp_Runtime_BleAdvertise", "ChipSharp_Runtime_BleCharacteristic", "ChipSharp_Runtime_BleStart",
                "ChipSharp_Runtime_BleStop", "ChipSharp_Runtime_BleConnected", "ChipSharp_Runtime_BleWrite",
                "ChipSharp_Runtime_BleRead", "ChipSharp_Runtime_BleSubscribed", "ChipSharp_Runtime_BleSerialOpen",
                "ChipSharp_Runtime_BleSerialWrite", "ChipSharp_Runtime_BleSerialRead", "ChipSharp_Runtime_BleSerialAvailable",
                "ChipSharp_Runtime_BleSerialFlush", "ChipSharp_Runtime_BleSerialConnected"],
            HardwareContract.For(description).Where(f => f.Guard == "ble").Select(f => f.Name));
    }

    [Theory(Skip = BleHostTests.NotYet)]
    [InlineData("host-vm", null)]
    [InlineData("host", "interpreter")]
    public void A_build_for_the_interpreter_refuses_Ble_and_BleSerial_as_the_native_codes_only(string target, string? engine)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load(target), engine);

        Assert.False(analysis.IsSupported);
        Assert.Equal(2, analysis.Groups.Count);                      // nothing about a radio the PC would not have
        var ble = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.Ble ", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Ble is the native code's only, and this build of the target '{target}' is " +
            "for the interpreter: 9 places in Program.Main", ble);
        var serial = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.BleSerial ", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.BleSerial is the native code's only, and this build of the target '{target}' " +
            "is for the interpreter: 8 places in Program.Main", serial);
        Assert.All((string[])[ble, serial], line => Assert.Contains("--engine native", line, StringComparison.Ordinal));

        // the same program built to native code, on the same target, passes
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load(target), "native").IsSupported);
    }

    [Fact(Skip = BleHostTests.NotYet)]
    public void On_the_PC_a_constant_name_UUID_or_maxLength_is_still_a_problem_and_the_only_one()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Ble.Characteristic("180F", "2A1G", BleAccess.Read | BleAccess.Notify, 64);
                    Ble.Start("ChipSharp temperature sensor");
                }
            }
            """), Targets.Load("host"));

        Assert.False(analysis.IsSupported);
        var lines = analysis.Groups.Select(group => group.Line).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Single(lines, line => line.StartsWith("\"2A1G\" is not a Bluetooth LE UUID: 1 place in Program.Main", StringComparison.Ordinal));
        Assert.Single(lines, line => line.StartsWith("a characteristic's maxLength is 1 to 20 bytes, not 64: 1 place in " +
            "Program.Main", StringComparison.Ordinal));
        Assert.Single(lines, line => line.StartsWith("the Bluetooth LE name \"ChipSharp temperature sensor\" has 28 bytes of " +
            "UTF-8", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("needs Bluetooth LE", StringComparison.Ordinal));
    }
}
