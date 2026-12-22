using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// <c>chipsharp check</c> for Bluetooth LE on the nRF52840 (step 3 of the Bluetooth LE study of 2026-12-20: the beacon on
/// Nordic's SoftDevice S140 6.1.1, which the SuperMini's bootloader keeps at 0x1000-0x26000), and the target settings it
/// reads. Written before step 3 existed (its test shells), and un-skipped with it.
/// <para>
/// THE TARGET SETTINGS (pinned here; every setting of the BLE build is in the "ble" entries, so that a program without Ble
/// builds from exactly the settings it had before):
/// <list type="bullet">
/// <item>targets/chip/nrf52840.json, <c>"ble": { "radio": "the chip's own 2.4 GHz radio, Bluetooth 5 LE", "roles":
/// ["beacon", "peripheral", "serial"], "softDeviceNeeded": "S140 6.1.1", "ramStart": "0x2000...." }</c>: <c>"roles"</c>
/// is what ChipSharp drives on the radio, "beacon" (Ble.Advertise and Ble.Stop: step 3), "peripheral"
/// (Ble.Characteristic, Start, Write, Read, IsConnected, IsSubscribed: step 4) and "serial" (BleSerial: step 6). <c>"softDeviceNeeded"</c> is the
/// SoftDevice ChipSharp's nRF52840 port is written for, as Adafruit's bootloader writes it in INFO_UF2.TXT
/// ("SoftDevice: S140 6.1.1": src/usb/uf2/ghostfat.c, "S" + SD_ID_GET + " " + SD_VERSION_GET as major.minor.bugfix).
/// <c>"ramStart"</c> is where the program's RAM starts in a program that uses Ble: below it is the SoftDevice's
/// (APP_RAM_BASE, which sd_ble_enable checks for ChipSharp's settings; S140's minimum is 0x1678 bytes for 7.x, TinyGo
/// gives it 0x4180 on the nice!nano); the owner's first board run says how much it needs.</item>
/// <item>targets/board/nrf52840-supermini.json, <c>"ble": { "softDevice": "S140 6.1.1" }</c>: the SoftDevice the board
/// has in its flash (the TargetLoader merges it key by key into the chip's "ble"); nrf52840-supermini-usb inherits it.
/// A board without one (a bare nRF52840 written through SWD, whose flash a chip erase emptied) has no "softDevice".</item>
/// <item>Not pinned: the capability. The study's way (as Wi-Fi's ESP-IDF build) is that the board's own capabilities
/// stay <c>"ble": false</c> and the BLE build (the target as a program that uses Ble is linked for it) has
/// <c>"ble": true</c>; then BleCheckTests' and HardwareContractTests' "no chip has Ble" stay as they are.</item>
/// </list>
/// </para>
/// <para>
/// THE RULES, each tested below: on nrf52840-supermini every member of Ble and BleSerial passes (since step 6; the
/// nRF52840 SuperMini's USB console board too, since step 5); a target whose roles are fewer refuses the members of the
/// others in one line that says what it runs so far: with ["beacon", "peripheral"] (step 4's) BleSerial, with
/// ["beacon"] (step 3's) every member but Ble.Advertise and Ble.Stop; a target whose file has no SoftDevice (rule 2 of
/// the study's 5.4), or another one, refuses Ble and BleSerial saying which it needs; in a program that uses Ble every
/// part of ChipSharp.Hardware passes (none of it is on RADIO, TIMER0, RTC0, CCM, AAR, ECB, RNG, EGU/SWI or PPI; since
/// step 5 Storage's writes and Adc.Temperature go through the SoftDevice's calls); the constant checks (names, UUIDs,
/// maxLength) hold there as everywhere.
/// </para>
/// <para>
/// None needs LLVM or Renode. The assertions that changed with step 3: BleCheckTests'
/// A_target_with_a_radio_refuses_them_saying_ChipSharp_does_not_drive_it_yet lost its nrf52840-supermini and
/// nrf52840-supermini-usb rows (tested here); BleCheckTests' Every_chip_says_it_has_no_Ble... stays, as the chip's
/// capability stays false (the BLE build's copy of the target has it: src/ChipSharp.Abstractions/SoftDeviceBuild.cs);
/// BleInterfaceTests' On_a_target_code_over_them_is_refused_as_Ble_and_BleSerial_are lost its nrf52840-supermini row
/// (the code over the interfaces gets the beacon line instead); BleRules.Radio accepts a "ble" object of more than one
/// key. With step 4 (wave 2's tests): the SuperMini's lines of the peripheral and BleSerial became the tests of the
/// targets of fewer roles (nrf52840-gatt, nrf52840-beacon), as main has run every member there since step 6; the USB
/// console board's refusal became its pass (step 5).
/// </para>
/// </summary>
public sealed class BleNrf52840CheckTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>BleCheckTests' program: each of Ble's members once (nine places), each of BleSerial's (eight).</summary>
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

    /// <summary>A beacon: both of Advertise's forms and Stop, what the nRF52840 runs in step 3.</summary>
    internal const string Beacon = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Span<byte> data = stackalloc byte[] { 0xFF, 0xFF, 0x2A };
                Ble.Advertise("ChipSharp");
                Ble.Advertise("ChipSharp", data);
                Timing.DelayMilliseconds(1000);
                Ble.Stop();
            }
        }
        """;

    /// <summary>
    /// The beacon's refusal of the rest, one line for every member of Ble but Advertise and Stop and every member of
    /// BleSerial, after the heading's "N places in ...".
    /// </summary>
    private static string BeaconsSoFar(string target) =>
        $"ChipSharp runs Bluetooth LE beacons on the target '{target}' so far (Ble.Advertise and Ble.Stop), not yet a " +
        "peripheral (Ble.Characteristic, Start, Write, Read, IsConnected and IsSubscribed) or BleSerial";

    private const string BeaconsSoFarHint = "The nRF52840's peripheral comes in the next step, then BleSerial " +
        "(docs/hardware/ble.md); meanwhile a beacon's Ble.Advertise(name, manufacturerData) carries a few bytes to every " +
        "phone in reach.";

    /// <summary>
    /// The peripheral's refusal of BleSerial (Bluetooth LE step 4, on a target whose roles are "beacon" and "peripheral"),
    /// one line for every member of BleSerial, after the heading's "N places in ...".
    /// </summary>
    private static string SerialNotYet(string target) =>
        $"ChipSharp runs Bluetooth LE beacons and the GATT peripheral on the target '{target}' so far (every member of " +
        "Ble), not yet BleSerial";

    private const string SerialNotYetHint = "BleSerial, the Nordic UART Service, comes in a later step " +
        "(docs/hardware/ble.md); meanwhile a characteristic of your own with BleAccess.Write | BleAccess.Notify carries " +
        "bytes both ways, up to 20 at a time (Ble.Read and Ble.Write).";

    /// <summary>
    /// A SuperMini whose file drives fewer roles of the radio than the chip's: "nrf52840-gatt" those of step 4 (beacon and
    /// peripheral), "nrf52840-beacon" step 3's (beacon), as a board of one's own may say.
    /// </summary>
    private static readonly Dictionary<string, string> FewerRoles = new()
    {
        ["nrf52840-gatt"] = """{ "inherits": "nrf52840-supermini", "ble": { "roles": ["beacon", "peripheral"] } }""",
        ["nrf52840-beacon"] = """{ "inherits": "nrf52840-supermini", "ble": { "roles": ["beacon"] } }""",
    };

    /// <summary>Each member of Ble, alone, as a statement of <see cref="Program"/>'s Main: its three forms of Advertise and of Characteristic.</summary>
    private static readonly string[] BleMembers =
    [
        "Ble.Advertise(\"ChipSharp\");", "Ble.Advertise(\"ChipSharp\", value);",
        "Ble.Advertise(\"ChipSharp\", BleCompany.Testing, value);",
        "got = Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read);",
        "got = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read | BleAccess.Notify, 1);",
        "got = Ble.Characteristic(\"6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001\", BleCharacteristic.Temperature, BleAccess.Read, 2);",
        "Ble.Start(\"ChipSharp\");", "Ble.Stop();", "on = Ble.IsConnected;", "Ble.Write(0, value);", "got = Ble.Read(0, value);",
        "on = Ble.IsSubscribed(0);",
    ];

    /// <summary>Each member of BleSerial, alone, as a statement of <see cref="Program"/>'s Main.</summary>
    private static readonly string[] BleSerialMembers =
    [
        "BleSerial.Open(\"ChipSharp\");", "BleSerial.Write(value);", "BleSerial.WriteByte(1);", "got = BleSerial.Read(value);",
        "got = BleSerial.ReadByte();", "got = BleSerial.Available();", "BleSerial.Flush();", "on = BleSerial.Connected();",
    ];

    /// <summary>What the lines of a target whose file has no SoftDevice, or another one than S140 6.1.1, end with.</summary>
    private const string SoftDeviceHint = "ChipSharp drives the nRF52840's radio through S140 6.1.1, which Adafruit's UF2 " +
        "bootloader keeps at 0x1000-0x26000 on the nRF52840 SuperMini (-t nrf52840-supermini), below the program at " +
        "0x26000. A board's file says which SoftDevice it has, \"ble\": { \"softDevice\": \"S140 6.1.1\" }, as its " +
        "bootloader's INFO_UF2.TXT does (\"SoftDevice: S140 6.1.1\"; docs/hardware/ble.md).";

    [Fact]
    public void The_chip_and_board_files_say_what_ChipSharp_drives_which_SoftDevice_it_needs_and_where_the_RAM_starts()
    {
        // the chip: the radio as before, what ChipSharp drives on it so far, the SoftDevice its port is written for, the
        // program's RAM in a program that uses Ble; no SoftDevice of its own (a bare chip has none)
        var chip = Targets.Load("nrf52840").Settings["ble"]!.AsObject();
        Assert.Equal("the chip's own 2.4 GHz radio, Bluetooth 5 LE", (string)chip["radio"]!);
        Assert.Equal(["beacon", "peripheral", "serial"], chip["roles"]!.AsArray().Select(role => (string)role!));
        Assert.Equal("S140 6.1.1", (string)chip["softDeviceNeeded"]!);
        Assert.Null(chip["softDevice"]);
        var ramStart = (string)chip["ramStart"]!;
        Assert.StartsWith("0x", ramStart, StringComparison.Ordinal);
        var origin = uint.Parse(ramStart.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        Assert.InRange(origin, 0x20001000u, 0x20010000u); // above S140's minimum, below 64 KB (its dynamic part's limit)
        Assert.Equal(0u, origin % 4);

        // the boards with the bootloader: the SoftDevice they carry, with the chip's entries merged in
        foreach (var board in (string[])["nrf52840-supermini", "nrf52840-supermini-usb"])
        {
            var ble = Targets.Load(board).Settings["ble"]!.AsObject();
            Assert.Equal("S140 6.1.1", (string)ble["softDevice"]!);
            Assert.Equal(("the chip's own 2.4 GHz radio, Bluetooth 5 LE", "S140 6.1.1", ramStart),
                ((string)ble["radio"]!, (string)ble["softDeviceNeeded"]!, (string)ble["ramStart"]!));
            Assert.Equal(["beacon", "peripheral", "serial"], ble["roles"]!.AsArray().Select(role => (string)role!));
        }

        // only the nRF52840 says what ChipSharp drives: the ESP32s' radios are named, not driven yet
        foreach (var name in (string[])["esp32", "esp32s3", "esp32c3", "esp32c5", "esp32c6"])
        {
            var ble = Targets.Load(name).Settings["ble"]!.AsObject();
            Assert.Equal(["radio"], ble.Select(entry => entry.Key));
        }
    }

    [Fact]
    public void On_the_SuperMini_a_beacon_passes_check()
    {
        foreach (var analysis in (AnalysisResult[])[WholeProgramPass.Check(InterruptCheckTests.Load(Beacon), Targets.Load("nrf52840-supermini")),
            WholeProgramPass.Check(InterruptCheckTests.Load(Beacon), Targets.Load("nrf52840-supermini"), "native")])
        {
            Assert.True(analysis.IsSupported, analysis.Summary);
            Assert.Empty(analysis.Problems);
        }
    }

    /// <summary>
    /// Bluetooth LE steps 4 and 6: the GATT peripheral (every member of Ble) and BleSerial run on the SuperMini, so a
    /// program of all of them passes, with the default engine and the native one.
    /// </summary>
    [Fact]
    public void On_the_SuperMini_every_member_of_Ble_and_BleSerial_passes_with_both_engines()
    {
        foreach (var engine in (string?[])[null, "native"])
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load("nrf52840-supermini"), engine);

            Assert.True(analysis.IsSupported, analysis.Summary);
            Assert.Empty(analysis.Problems);
        }
    }

    /// <summary>
    /// Step 4's line, on a target whose roles are "beacon" and "peripheral": BleSerial's eight places in one line that
    /// says the target runs beacons and the GATT peripheral so far; every member of Ble passes.
    /// </summary>
    [Fact]
    public void With_the_peripherals_roles_BleSerial_is_refused_in_one_line_saying_it_runs_beacons_and_the_GATT_peripheral_so_far()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), TargetsWith(FewerRoles).Load("nrf52840-gatt"));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith(SerialNotYet("nrf52840-gatt") + ": 8 places in Program.Main", line);
        Assert.EndsWith(SerialNotYetHint, line);
        Assert.Equal(8, analysis.Problems.Count);
    }

    /// <summary>
    /// Step 3's line, on a target whose role is "beacon" alone: every member of Ble but Advertise and Stop (6) and
    /// BleSerial's 8 in one line that says the target runs beacons so far.
    /// </summary>
    [Fact]
    public void With_the_beacons_role_alone_the_peripheral_and_BleSerial_are_refused_in_one_line_saying_it_runs_beacons_so_far()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), TargetsWith(FewerRoles).Load("nrf52840-beacon"));

        Assert.False(analysis.IsSupported);
        // one line for Characteristic, Start, IsConnected, Write, Read, IsSubscribed (6) and BleSerial's 8; the two
        // Advertise calls and Stop are not in it
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith(BeaconsSoFar("nrf52840-beacon") + ": 14 places in Program.Main", line);
        Assert.EndsWith(BeaconsSoFarHint, line);
        Assert.Equal(14, analysis.Problems.Count);
        Assert.DoesNotContain("UUID", line, StringComparison.Ordinal); // BleCheckTests' UUID test finds its own line alone
    }

    [Fact]
    public void Each_member_alone_passes_on_the_SuperMini_and_is_refused_where_its_role_is_not_driven()
    {
        // one member at a time: on the SuperMini every one; with the peripheral's roles every member of Ble, and each of
        // BleSerial's is its line with 1 place; with the beacon's alone Advertise and Stop, and each other its line
        var targets = TargetsWith(FewerRoles);
        string[] beacon = [BleMembers[0], BleMembers[1], BleMembers[2], "Ble.Stop();"];
        foreach (var statement in BleMembers.Concat(BleSerialMembers))
        {
            var program = InterruptCheckTests.Load(Program(statement));
            var supermini = WholeProgramPass.Check(program, Targets.Load("nrf52840-supermini"));
            Assert.True(supermini.IsSupported, $"{statement}\n{supermini.Summary}");

            var gatt = WholeProgramPass.Check(program, targets.Load("nrf52840-gatt"));
            if (BleMembers.Contains(statement))
            {
                Assert.True(gatt.IsSupported, $"{statement}\n{gatt.Summary}");
            }
            else
            {
                Assert.StartsWith(SerialNotYet("nrf52840-gatt") + ": 1 place in Program.Main", Assert.Single(gatt.Groups).Line);
            }

            var beacons = WholeProgramPass.Check(program, targets.Load("nrf52840-beacon"));
            if (beacon.Contains(statement))
            {
                Assert.True(beacons.IsSupported, $"{statement}\n{beacons.Summary}");
            }
            else
            {
                Assert.StartsWith(BeaconsSoFar("nrf52840-beacon") + ": 1 place in Program.Main", Assert.Single(beacons.Groups).Line);
            }
        }
    }

    /// <summary>
    /// Code over ChipSharp.Components' IBlePeripheral, given the chip's own radio (BleRadio), passes on the SuperMini as
    /// Ble does (step 4: the radio runs the peripheral); the handler rule is as before.
    /// </summary>
    [Fact]
    public void On_the_SuperMini_code_over_IBlePeripheral_given_BleRadio_passes()
    {
        const string OverRadio = """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main() => Serve(new BleRadio());

                static void Serve<TRadio>(TRadio radio) where TRadio : struct, IBlePeripheral
                {
                    var led = radio.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001",
                        BleAccess.Write, maxLength: 1);
                    var count = radio.Characteristic("180F", "2A19", BleAccess.Read | BleAccess.Notify);
                    radio.Start("ChipSharp LED");
                    Span<byte> value = stackalloc byte[1];
                    if (radio.Read(led, value) == 1 && radio.IsConnected && radio.IsSubscribed(count))
                    {
                        radio.Write(count, value);
                    }

                    radio.Stop();
                    radio.Advertise("ChipSharp", value);
                }
            }
            """;
        var assembly = IlAssembly.Load(CSharpCompiler.Compile([OverRadio], [Pico.PicoBuild.HardwareAssembly,
            Pico.PicoBuild.ComponentsAssembly], "OverRadio"), "OverRadio.dll", [IlAssembly.Load(Pico.PicoBuild.ComponentsAssembly)]);

        var analysis = WholeProgramPass.Check(assembly, Targets.Load("nrf52840-supermini"));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    /// <summary>Rule 2 of the study's 5.4: an nRF52840 whose target file has no SoftDevice.</summary>
    [Fact]
    public void A_target_without_a_SoftDevice_in_its_file_refuses_Ble_and_BleSerial_saying_which_it_needs()
    {
        var targets = TargetsWith(new()
        {
            // a bare nRF52840 programmed through SWD: the chip's settings and nothing of the bootloader's
            ["nrf52840-swd"] = """{ "inherits": "nrf52840", "boardName": "nRF52840 on SWD", "clockHz": 64000000 }""",
            // the SuperMini after a chip erase: its file says it has no SoftDevice any more
            ["nrf52840-erased"] = """{ "inherits": "nrf52840-supermini", "ble": { "softDevice": null } }""",
        });

        foreach (var target in (TargetDescription[])[targets.Load("nrf52840-swd"), targets.Load("nrf52840-erased"), Targets.Load("nrf52840")])
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), target);

            Assert.False(analysis.IsSupported);
            var ble = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.Ble ", StringComparison.Ordinal)).Line;
            Assert.StartsWith($"ChipSharp.Hardware.Ble needs Nordic's SoftDevice S140 6.1.1 in the nRF52840's flash, and the " +
                $"target '{target.Name}' does not have one: 9 places in Program.Main", ble);
            Assert.EndsWith(SoftDeviceHint, ble);
            var serial = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.BleSerial ", StringComparison.Ordinal)).Line;
            Assert.StartsWith($"ChipSharp.Hardware.BleSerial needs Nordic's SoftDevice S140 6.1.1 in the nRF52840's flash, and " +
                $"the target '{target.Name}' does not have one: 8 places in Program.Main", serial);
            Assert.EndsWith(SoftDeviceHint, serial);
            // the SoftDevice's line says it all: no beacon line beside it
            Assert.Equal(2, analysis.Groups.Count);

            // a beacon alone is refused there too, Advertise and Stop included
            var beacon = WholeProgramPass.Check(InterruptCheckTests.Load(Beacon), target);
            Assert.StartsWith($"ChipSharp.Hardware.Ble needs Nordic's SoftDevice S140 6.1.1 in the nRF52840's flash, and the " +
                $"target '{target.Name}' does not have one: 3 places in Program.Main", Assert.Single(beacon.Groups).Line);
        }
    }

    [Fact]
    public void A_target_with_another_SoftDevice_in_its_file_refuses_Ble_naming_both()
    {
        var targets = TargetsWith(new()
        {
            // Adafruit's newer builds carry S140 7.3.0, which ends at 0x27000: a program linked at 0x26000 would overwrite it
            ["nrf52840-s140v7"] = """{ "inherits": "nrf52840-supermini", "ble": { "softDevice": "S140 7.3.0" } }""",
        });

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Beacon), targets.Load("nrf52840-s140v7"));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("ChipSharp.Hardware.Ble needs Nordic's SoftDevice S140 6.1.1 in the nRF52840's flash, and the target " +
            "'nrf52840-s140v7' has S140 7.3.0: 3 places in Program.Main", line);
        Assert.EndsWith(SoftDeviceHint, line);
    }

    /// <summary>
    /// Bluetooth LE step 5 (on main since the merge of steps 5 and 6): the USB console runs beside the SoftDevice (POWER's
    /// USB events through its calls), so the USB console board runs a beacon, and every member of Ble and BleSerial, as
    /// the UARTE0 board does. Step 4's refusal there ("... where Bluetooth LE runs; the USB console beside the SoftDevice
    /// comes in a later step") is gone with it.
    /// </summary>
    [Fact]
    public void The_USB_console_board_runs_Ble_and_BleSerial_as_the_UART_board_does()
    {
        foreach (var source in (string[])[Beacon, Uses])
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load("nrf52840-supermini-usb"));

            Assert.True(analysis.IsSupported, analysis.Summary);
            Assert.Empty(analysis.Problems);
        }
    }

    /// <summary>
    /// Decision 5 of step 3: no use of what the SoftDevice keeps. Of ChipSharp.Hardware, only Storage's writing and
    /// erasing (the NVMC) and Adc.Temperature (TEMP) are on peripherals the S140 SoftDevice Specification restricts to its
    /// own calls (sd_flash_write and sd_flash_page_erase, sd_temp_get: step 5); nothing is on those it blocks (RADIO,
    /// TIMER0, RTC0, CCM, AAR, EGU5/SWI5) or on the others it uses (RNG, ECB, PPI's channels 17 and up, EGU1/SWI1): the
    /// runtime's time and alarm are TIMER1, its pin event GPIOTE, its console UARTE0, its buses TWIM0 and SPIM2, its PWM
    /// PWM0-PWM3, its analog inputs the SAADC.
    /// </summary>
    [Fact]
    public void Beside_Ble_every_part_passes_Storage_writes_and_the_temperature_through_the_SoftDevice_since_step_5()
    {
        const string EveryPart = """
                    Pin.Output(15);
                    Pin.Input(22, Pull.Up);
                    Pin.WatchFalling(22);
                    Timing.EveryMilliseconds(100);
                    Timing.DelayMicroseconds(50);
                    Uart.Open(0, 6, 8, 115200);
                    Uart.Watch(0);
                    Uart.WriteByte(0, (byte)'A');
                    Console.WriteLine("every part");
                    I2c.Open(0, 17, 20, 400000);
                    Span<byte> read = stackalloc byte[2];
                    I2c.WriteRead(0, 0x68, "\u0075"u8, read);
                    Spi.Open(0, 45, 47, 43, 8000000, 0);
                    Spi.Write(0, "spi"u8);
                    Adc.Input(2);
                    got = Adc.Read(2) + (int)Adc.Volts(2);
                    Pwm.Output(38, 1000);
                    Pwm.Duty(38, 0.25);
                    Pwm.Stop(38);
                    got += Pin.PulseIn(22, true, 1000) + Console.Read() + Uart.ReadByte(0);
                    Span<byte> stored = stackalloc byte[4];
                    on = Storage.Read(0, stored) && Storage.Size > 0 && Storage.EraseSize > 0 && Storage.WriteSize > 0;
            """;
        const string Restricted = """
                    on = Storage.Erase(0, Storage.EraseSize);
                    on = Storage.Write(0, stored);
                    got += (int)Adc.Temperature();
            """;
        const string Beacon = """
                    Ble.Advertise("ChipSharp");
                    Ble.Stop();
            """;

        // every other part beside a beacon: no problem
        var beside = WholeProgramPass.Check(InterruptCheckTests.Load(WithHandlers(EveryPart + Beacon)), Targets.Load("nrf52840-supermini"));
        Assert.True(beside.IsSupported, beside.Summary);

        // the NVMC's and TEMP's three, beside a beacon, the peripheral and BleSerial: no problem since step 5 (Storage's
        // writes through sd_flash_write and sd_flash_page_erase, the temperature through sd_temp_get)
        foreach (var ble in new[] { Beacon, "        Ble.Start(\"ChipSharp\");\n", "        BleSerial.Open(\"ChipSharp\");\n" })
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(WithHandlers(EveryPart + Restricted + ble)),
                Targets.Load("nrf52840-supermini"));
            Assert.True(analysis.IsSupported, analysis.Summary);
            Assert.DoesNotContain("the SoftDevice keeps", analysis.Summary, StringComparison.Ordinal);
        }

        // and on the board with the USB console, which runs beside the SoftDevice since step 5 too (POWER handed to it)
        var usb = WholeProgramPass.Check(InterruptCheckTests.Load(WithHandlers(EveryPart + Restricted + Beacon)),
            Targets.Load("nrf52840-supermini-usb"));
        Assert.True(usb.IsSupported, usb.Summary);

        // and without Ble all of them pass, as before step 3
        var without = WholeProgramPass.Check(InterruptCheckTests.Load(WithHandlers(EveryPart + Restricted)), Targets.Load("nrf52840-supermini"));
        Assert.True(without.IsSupported, without.Summary);
    }

    [Fact]
    public void On_the_SuperMini_the_constants_are_checked_as_everywhere_and_a_handler_still_cannot_advertise()
    {
        var name = new string('x', 27);
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program($"Ble.Advertise(\"{name}\");")),
            Targets.Load("nrf52840-supermini"));

        Assert.StartsWith($"the Bluetooth LE name \"{name}\" has 27 bytes of UTF-8, and an advertisement has room for 26: 1 place " +
            "in Program.Main", Assert.Single(analysis.Groups).Line);

        const string InHandler = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Timing.EveryMilliseconds(10);
                    while (true)
                    {
                    }
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    Ble.Advertise("ChipSharp");
                    Ble.Stop();
                }
            }
            """;
        var handler = WholeProgramPass.Check(InterruptCheckTests.Load(InHandler), Targets.Load("nrf52840-supermini"));
        Assert.StartsWith("an interrupt handler cannot wait for the Bluetooth LE radio (Ble.Advertise, Ble.Start, Ble.Stop, " +
            "Ble.Write, BleSerial.Open, BleSerial.Write, BleSerial.WriteByte, BleSerial.Flush): 2 places in Program.Tick",
            Assert.Single(handler.Groups).Line);
    }

    /// <summary>A program whose Main has the locals value, and the fields got and on, then <paramref name="statement"/>.</summary>
    private static string Program(string statement) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;
            static volatile bool on;

            static void Main()
            {
                Span<byte> value = stackalloc byte[4];
                {{statement}}
            }
        }
        """;

    /// <summary>A program whose Main is <paramref name="body"/>, with the fields got and on, and a handler of each event.</summary>
    private static string WithHandlers(string body) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;
            static volatile bool on;
            static volatile int events;

            static void Main()
            {
        {{body}}
            }

            [Interrupt(Event.Pin)]
            static void Pressed() => events++;

            [Interrupt(Event.Timer)]
            static void Ticked() => events++;

            [Interrupt(Event.Uart)]
            static void Received() => events++;
        }
        """;

    /// <summary>
    /// The shipped target files with the boards of <paramref name="boards"/> added (name: the board file's JSON, without
    /// its "name"), in a folder of the test's own.
    /// </summary>
    private TargetLoader TargetsWith(Dictionary<string, string> boards) => TargetsWith(_scratch, boards);

    /// <summary>
    /// The shipped target files with the boards of <paramref name="boards"/> added (name: the board file's JSON, without
    /// its "name"), in <paramref name="scratch"/>\targets.
    /// </summary>
    internal static TargetLoader TargetsWith(string scratch, Dictionary<string, string> boards)
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        var targets = Path.Combine(scratch, "targets");
        foreach (var file in Directory.GetFiles(shipped, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        foreach (var (name, json) in boards)
        {
            var board = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!
                .AsObject();
            board["name"] = name;
            File.WriteAllText(Path.Combine(targets, "board", name + ".json"), board.ToJsonString());
        }

        return new TargetLoader(targets);
    }
}
