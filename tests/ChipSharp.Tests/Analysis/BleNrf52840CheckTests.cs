using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// <c>chipsharp check</c> for Bluetooth LE on the nRF52840 (step 3 of the Bluetooth LE study of 2026-12-20: the beacon on
/// Nordic's SoftDevice S140 6.1.1, which the SuperMini's bootloader keeps at 0x1000-0x26000), and the target settings it
/// reads. Written before step 3 exists, every test skipped (<see cref="NotYet"/>).
/// <para>
/// THE TARGET SETTINGS (pinned here; every setting of the BLE build is in the "ble" entries, so that a program without Ble
/// builds from exactly the settings it had before):
/// <list type="bullet">
/// <item>targets/chip/nrf52840.json, <c>"ble": { "radio": "the chip's own 2.4 GHz radio, Bluetooth 5 LE", "roles":
/// ["beacon"], "softDeviceNeeded": "S140 6.1.1", "ramStart": "0x2000...." }</c>: <c>"roles"</c> is what ChipSharp
/// drives on the radio so far, "beacon" (Ble.Advertise and Ble.Stop); step 4 adds "peripheral" (Ble.Characteristic,
/// Start, Write, Read, IsConnected, IsSubscribed) and step 6 "serial" (BleSerial). <c>"softDeviceNeeded"</c> is the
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
/// THE RULES, each tested below: on nrf52840-supermini Ble.Advertise and Ble.Stop pass; every other member of Ble, and
/// BleSerial, is refused in one line that says the target runs beacons so far; a target whose file has no SoftDevice
/// (rule 2 of the study's 5.4), or another one, refuses Ble and BleSerial saying which it needs; the USB console board
/// refuses them until its console runs beside the SoftDevice (step 5), pointing at nrf52840-supermini; in a program
/// that uses Ble, Storage.Write, Storage.Erase and Adc.Temperature are refused (the SoftDevice keeps the NVMC and TEMP
/// for itself: S140 SoftDevice Specification, "Hardware peripherals", restricted), and every other part of
/// ChipSharp.Hardware passes (none of it is on RADIO, TIMER0, RTC0, CCM, AAR, ECB, RNG, EGU/SWI or PPI); the constant
/// checks (names, UUIDs, maxLength) hold there as everywhere.
/// </para>
/// <para>
/// Un-skipping: <c>[Fact(Skip = NotYet)]</c> becomes <c>[Fact]</c>, <c>[Theory(Skip = NotYet)]</c> <c>[Theory]</c>
/// (none needs LLVM or Renode). Existing assertions that change with step 3: BleCheckTests'
/// A_target_with_a_radio_refuses_them_saying_ChipSharp_does_not_drive_it_yet loses its nrf52840-supermini and
/// nrf52840-supermini-usb rows (tested here); BleCheckTests' Every_chip_says_it_has_no_Ble... only if the chip's
/// capability changes; BleInterfaceTests' On_a_target_code_over_them_is_refused_as_Ble_and_BleSerial_are loses its
/// nrf52840-supermini row (the code over the interfaces gets the beacon line instead); BleRules.Radio accepts a "ble"
/// object of more than one key.
/// </para>
/// </summary>
public sealed class BleNrf52840CheckTests : IDisposable
{
    /// <summary>Why every test of step 3 is skipped (here, in Nrf52840BleBuildTests and in Nrf52840BleRenodeTests).</summary>
    internal const string NotYet = "Bluetooth LE step 3: not implemented yet";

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

    /// <summary>What the lines of a target whose file has no SoftDevice, or another one than S140 6.1.1, end with.</summary>
    private const string SoftDeviceHint = "ChipSharp drives the nRF52840's radio through S140 6.1.1, which Adafruit's UF2 " +
        "bootloader keeps at 0x1000-0x26000 on the nRF52840 SuperMini (-t nrf52840-supermini), below the program at " +
        "0x26000. A board's file says which SoftDevice it has, \"ble\": { \"softDevice\": \"S140 6.1.1\" }, as its " +
        "bootloader's INFO_UF2.TXT does (\"SoftDevice: S140 6.1.1\"; docs/hardware/ble.md).";

    [Fact(Skip = NotYet)]
    public void The_chip_and_board_files_say_what_ChipSharp_drives_which_SoftDevice_it_needs_and_where_the_RAM_starts()
    {
        // the chip: the radio as before, what ChipSharp drives on it so far, the SoftDevice its port is written for, the
        // program's RAM in a program that uses Ble; no SoftDevice of its own (a bare chip has none)
        var chip = Targets.Load("nrf52840").Settings["ble"]!.AsObject();
        Assert.Equal("the chip's own 2.4 GHz radio, Bluetooth 5 LE", (string)chip["radio"]!);
        Assert.Equal(["beacon"], chip["roles"]!.AsArray().Select(role => (string)role!));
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
            Assert.Equal(["beacon"], ble["roles"]!.AsArray().Select(role => (string)role!));
        }

        // only the nRF52840 says what ChipSharp drives: the ESP32s' radios are named, not driven yet
        foreach (var name in (string[])["esp32", "esp32s3", "esp32c3", "esp32c5", "esp32c6"])
        {
            var ble = Targets.Load(name).Settings["ble"]!.AsObject();
            Assert.Equal(["radio"], ble.Select(entry => entry.Key));
        }
    }

    [Fact(Skip = NotYet)]
    public void On_the_SuperMini_a_beacon_passes_check()
    {
        foreach (var analysis in (AnalysisResult[])[WholeProgramPass.Check(InterruptCheckTests.Load(Beacon), Targets.Load("nrf52840-supermini")),
            WholeProgramPass.Check(InterruptCheckTests.Load(Beacon), Targets.Load("nrf52840-supermini"), "native")])
        {
            Assert.True(analysis.IsSupported, analysis.Summary);
            Assert.Empty(analysis.Problems);
        }
    }

    [Fact(Skip = NotYet)]
    public void On_the_SuperMini_the_peripheral_and_BleSerial_are_refused_in_one_line_saying_it_runs_beacons_so_far()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load("nrf52840-supermini"));

        Assert.False(analysis.IsSupported);
        // one line for Characteristic, Start, IsConnected, Write, Read, IsSubscribed (6) and BleSerial's 8; the two
        // Advertise calls and Stop are not in it
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith(BeaconsSoFar("nrf52840-supermini") + ": 14 places in Program.Main", line);
        Assert.EndsWith(BeaconsSoFarHint, line);
        Assert.Equal(14, analysis.Problems.Count);
        Assert.DoesNotContain("UUID", line, StringComparison.Ordinal); // BleCheckTests' UUID test finds its own line alone
    }

    [Fact(Skip = NotYet)]
    public void On_the_SuperMini_each_member_but_Advertise_and_Stop_is_refused_alone_too()
    {
        // one member at a time: Advertise and Stop pass, each of the others is the beacon line with 1 place
        string[] passing = ["Ble.Advertise(\"ChipSharp\");", "Ble.Advertise(\"ChipSharp\", value);", "Ble.Stop();"];
        string[] refused =
        [
            "got = Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read);", "Ble.Start(\"ChipSharp\");",
            "on = Ble.IsConnected;", "Ble.Write(0, value);", "got = Ble.Read(0, value);", "on = Ble.IsSubscribed(0);",
            "BleSerial.Open(\"ChipSharp\");", "BleSerial.Write(value);", "BleSerial.WriteByte(1);", "got = BleSerial.Read(value);",
            "got = BleSerial.ReadByte();", "got = BleSerial.Available();", "BleSerial.Flush();", "on = BleSerial.Connected();",
        ];

        foreach (var statement in passing)
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(statement)), Targets.Load("nrf52840-supermini"));
            Assert.True(analysis.IsSupported, $"{statement}\n{analysis.Summary}");
        }

        foreach (var statement in refused)
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(statement)), Targets.Load("nrf52840-supermini"));
            var line = Assert.Single(analysis.Groups).Line;
            Assert.StartsWith(BeaconsSoFar("nrf52840-supermini") + ": 1 place in Program.Main", line);
        }
    }

    /// <summary>Rule 2 of the study's 5.4: an nRF52840 whose target file has no SoftDevice.</summary>
    [Fact(Skip = NotYet)]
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

    [Fact(Skip = NotYet)]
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

    /// <summary>Decision 3 of step 3: the USB console (POWER's USB events, IRQ 0, the SoftDevice's) comes beside it in step 5.</summary>
    [Fact(Skip = NotYet)]
    public void The_USB_console_board_refuses_Ble_and_points_at_the_UART_board()
    {
        foreach (var (source, ble, serial) in (ValueTuple<string, int, int>[])[(Beacon, 3, 0), (Uses, 9, 8)])
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load("nrf52840-supermini-usb"));

            Assert.False(analysis.IsSupported);
            Assert.Equal(serial == 0 ? 1 : 2, analysis.Groups.Count);
            foreach (var (type, places) in (ValueTuple<string, int>[])[("Ble", ble), ("BleSerial", serial)])
            {
                if (places == 0)
                {
                    continue;
                }

                var line = Assert.Single(analysis.Groups, group => group.Line.StartsWith($"ChipSharp.Hardware.{type} ", StringComparison.Ordinal)).Line;
                Assert.StartsWith($"ChipSharp.Hardware.{type} needs Bluetooth LE, and the target 'nrf52840-supermini-usb' has its " +
                    $"console on the chip's USB port, which ChipSharp does not run beside the SoftDevice yet: {places} places in " +
                    "Program.Main", line);
                Assert.EndsWith("Build for -t nrf52840-supermini, the same board with its console on UARTE0 (P0.06 TX, P0.08 RX, " +
                    "through a USB-UART adapter), where Bluetooth LE beacons run; the USB console beside the SoftDevice comes in " +
                    "a later step (docs/hardware/ble.md).", line);
            }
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
    [Fact(Skip = NotYet)]
    public void Beside_Ble_Storage_writes_and_the_temperature_are_refused_and_every_other_part_passes()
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

        // the NVMC's and TEMP's three, beside a beacon: one line
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(WithHandlers(EveryPart + Restricted + Beacon)),
            Targets.Load("nrf52840-supermini"));
        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("the SoftDevice keeps the nRF52840's flash controller (NVMC) and temperature sensor (TEMP) for itself in a " +
            "program that uses Bluetooth LE, so Storage.Write, Storage.Erase and Adc.Temperature cannot use them on the target " +
            "'nrf52840-supermini': 3 places in Program.Main", line);
        Assert.EndsWith("Through the SoftDevice's own calls they come in a later step (docs/hardware/ble.md); Storage.Read and the " +
            "analog inputs (Adc.Read, Adc.Volts) work beside Ble, and a program without Ble has all of them.", line);

        // and without Ble all of them pass, as before step 3
        var without = WholeProgramPass.Check(InterruptCheckTests.Load(WithHandlers(EveryPart + Restricted)), Targets.Load("nrf52840-supermini"));
        Assert.True(without.IsSupported, without.Summary);
    }

    [Fact(Skip = NotYet)]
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
    private TargetLoader TargetsWith(Dictionary<string, string> boards)
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        var targets = Path.Combine(_scratch, "targets");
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
