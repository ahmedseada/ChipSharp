using System.Text;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>Ble</c> and <c>BleSerial</c> in the whole-program pass (step 1 of Bluetooth LE: the API and
/// its check): every chip's file says <c>"ble": false</c> (the PC's stand-in of step 2 is BleHostCheckTests'; the nRF52840
/// SuperMini's beacon, peripheral and serial link of steps 3 to 6, linked for its SoftDevice, BleNrf52840CheckTests'), so
/// <c>chipsharp check</c> refuses them on the others, saying the target has no Bluetooth radio, or that it has one (the
/// ESP32s', the Pico W's) that ChipSharp does not drive yet, and where Bluetooth LE runs (<see cref="Plan"/>: since step 4
/// the PC and the SuperMini, no longer "No chip runs it yet."). A constant UUID in
/// neither of its forms, a constant name of no bytes or more than 26, a constant maxLength outside 1 to 20 are problems
/// on every target and without one; an interrupt handler cannot call the members that wait for the radio.
/// </summary>
public sealed class BleCheckTests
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

    /// <summary>
    /// The chips (and boards) whose files name a Bluetooth radio ChipSharp does not drive yet, and the radio as each names
    /// it; the nRF52840 SuperMini's runs beacons since step 3 (BleNrf52840CheckTests), the ESP32-S3's and the ESP32's in
    /// the ESP-IDF build since step 7 (NimBLE).
    /// </summary>
    public static TheoryData<string, string> Radios => new()
    {
        { "esp32c3-supermini", "the chip's own 2.4 GHz radio, Bluetooth 5 LE" },
        { "esp32c5-devkitc", "the chip's own 2.4 GHz radio, Bluetooth 5 LE" },
        { "esp32c6-supermini", "the chip's own 2.4 GHz radio, Bluetooth 5 LE" },
        { "pico-w", "the board's CYW43439, Bluetooth 5.2" },
    };

    /// <summary>
    /// What the lines of a target that runs no Bluetooth LE end with (since step 4: where it runs, without "No chip runs it
    /// yet."): the PC's stand-in, the nRF52840 SuperMini, and since step 7 the ESP32-S3 and the ESP32 through ESP-IDF's
    /// NimBLE; then the rest of the ESP32 family.
    /// </summary>
    internal const string Plan = "ChipSharp's Bluetooth LE runs on the PC, a stand-in with a scripted phone (-t host), on the " +
        "nRF52840 SuperMini through Nordic's SoftDevice S140 in its flash (-t nrf52840-supermini), and on the ESP32-S3 and " +
        "the ESP32 through ESP-IDF's NimBLE, in the ESP-IDF build a program that uses Ble is built with (-t esp32s3-devkitc, " +
        "-t esp32-devkitc); the ESP32-C3, C5 and C6 come next (docs/hardware/ble.md).";

    [Theory]
    [InlineData("uno")]
    [InlineData("nano")]
    [InlineData("pico")]
    [InlineData("rp2350-zero")]
    [InlineData("bluepill")]
    [InlineData("weact-h743")]
    [InlineData("pfs154-bare")]
    [InlineData("stm8s103-board")]
    [InlineData("ch32v003-evt")]
    [InlineData("d1-mini")]
    public void A_target_without_a_radio_refuses_Ble_and_BleSerial_at_each_place_that_calls_them(string target)
    {
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("ble"));
        Assert.Null(description.Settings["ble"]);

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.False(analysis.IsSupported);
        var ble = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.Ble ", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Ble needs Bluetooth LE, and the target '{target}' has no Bluetooth radio: " +
            "9 places in Program.Main", ble);
        Assert.EndsWith(Plan, ble);
        var serial = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.BleSerial ", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.BleSerial needs Bluetooth LE, and the target '{target}' has no Bluetooth " +
            "radio: 8 places in Program.Main", serial);
        Assert.EndsWith(Plan, serial);
        Assert.Contains($"the target '{target}'", analysis.Details);
    }

    [Theory]
    [MemberData(nameof(Radios))]
    public void A_target_with_a_radio_refuses_them_saying_ChipSharp_does_not_drive_it_yet(string target, string radio)
    {
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("ble"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.False(analysis.IsSupported);
        var ble = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.Ble ", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Ble needs Bluetooth LE, and the target '{target}' has a radio ({radio}), but " +
            "ChipSharp does not drive it yet: 9 places in Program.Main", ble);
        Assert.EndsWith(Plan, ble);
        Assert.Single(analysis.Groups, group => group.Line.StartsWith($"ChipSharp.Hardware.BleSerial needs Bluetooth LE, and " +
            $"the target '{target}' has a radio ({radio}), but ChipSharp does not drive it yet: 8 places in Program.Main",
            StringComparison.Ordinal));
    }

    [Fact]
    public void A_check_without_a_target_lets_a_program_use_them()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Fact]
    public void Every_chip_says_it_has_no_Ble_and_the_six_radio_chips_name_their_radio()
    {
        var radios = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets", "chip"), "*.json"))
        {
            var chip = Targets.Load(Path.GetFileNameWithoutExtension(file));
            Assert.Equal("false", chip.Capabilities["ble"]);
            if (chip.Settings["ble"] is not null)
            {
                radios.Add(chip.Name);
            }
        }

        Assert.Equal(["esp32", "esp32c3", "esp32c5", "esp32c6", "esp32s3", "nrf52840"], radios.Order(StringComparer.Ordinal));
        Assert.Equal("true", Targets.Load("host").Capabilities["ble"]);
    }

    [Theory]
    [InlineData("180")]
    [InlineData("180G")]
    [InlineData("0x180F")]
    [InlineData("0000180F")]
    [InlineData("")]
    [InlineData("6E400001B5A3F393E0A9E50E24DCCA9E")]
    [InlineData("6E400001-B5A3-F393-E0A9-E50E24DCCA9")]
    [InlineData("{6E400001-B5A3-F393-E0A9-E50E24DCCA9E}")]
    [InlineData("6E400001-B5A3-F393-E0A9_E50E24DCCA9E")]
    public void A_constant_UUID_in_neither_form_is_a_problem_on_every_target_and_without_one(string uuid)
    {
        var source = Characteristic($"\"{uuid}\"", "\"2A19\"", "20") + Characteristic("\"180F\"", $"\"{uuid}\"", "20");

        foreach (var analysis in (AnalysisResult[])[WholeProgramPass.Check(InterruptCheckTests.Load(Program(source))),
            WholeProgramPass.Check(InterruptCheckTests.Load(Program(source)), Targets.Load("nrf52840-supermini"))])
        {
            var line = Assert.Single(analysis.Groups, group => group.Line.Contains("UUID", StringComparison.Ordinal)).Line;
            Assert.StartsWith($"\"{uuid}\" is not a Bluetooth LE UUID: 2 places in Program.Main", line);
            Assert.EndsWith("Write a UUID as 4 hex digits for one the Bluetooth SIG assigns (\"180F\", the Battery " +
                "Service), or as 32 in the form 8-4-4-4-12 for your own (\"6E400001-B5A3-F393-E0A9-E50E24DCCA9E\"; a new " +
                "one from Guid.NewGuid() or uuidgen).", line);
        }
    }

    [Fact]
    public void Both_forms_of_UUID_pass_in_any_case_and_a_UUID_that_is_not_a_constant_is_the_runtimes_to_check()
    {
        var source = Characteristic("\"180F\"", "\"2a19\"", "1") +
            Characteristic("\"6E400001-B5A3-F393-E0A9-E50E24DCCA9E\"", "\"6e400002-b5a3-f393-e0a9-e50e24dcca9e\"", "20") +
            Characteristic("Environment.TickCount > 0 ? \"zz\" : \"yy\"", "Environment.TickCount > 0 ? \"1\" : \"2\"", "20");

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(source)));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.True(BleRules.IsUuid("6e400001-B5A3-f393-E0A9-e50e24dcca9e"));
    }

    [Theory]
    [InlineData("Ble.Advertise")]
    [InlineData("Ble.Start")]
    [InlineData("BleSerial.Open")]
    public void A_constant_name_of_no_bytes_or_more_than_26_is_a_problem(string member)
    {
        var long27 = new string('x', 27);
        var wide = "\u00E9t\u00E9 " + new string('\u00E9', 11); // 2 bytes each but the t and the space: 28 bytes
        var source = $"""
                {member}("{new string('x', 26)}");
                {member}("{"\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9"}");
                {member}("{long27}");
                {member}("{wide}");
                {member}("");
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(source)));

        Assert.False(analysis.IsSupported);
        var lines = analysis.Groups.Select(group => group.Line).ToList();
        Assert.Equal(3, lines.Count);
        Assert.StartsWith($"the Bluetooth LE name \"{long27}\" has 27 bytes of UTF-8, and an advertisement has room for 26: " +
            "1 place in Program.Main", lines.Single(line => line.Contains(long27, StringComparison.Ordinal)));
        Assert.StartsWith($"the Bluetooth LE name \"{wide}\" has {Encoding.UTF8.GetByteCount(wide)} bytes of UTF-8",
            lines.Single(line => line.Contains(wide, StringComparison.Ordinal)));
        Assert.Equal(28, Encoding.UTF8.GetByteCount(wide));
        Assert.StartsWith("a Bluetooth LE name cannot be empty: 1 place in Program.Main",
            lines.Single(line => line.Contains("empty", StringComparison.Ordinal)));
        Assert.All(lines, line => Assert.EndsWith("A name has 1 to 26 bytes of UTF-8: an advertisement holds 31, less 3 " +
            "for its flags and 2 for the name's own header. A phone shows it in its scan; keep it short.", line));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(-1)]
    [InlineData(244)]
    public void A_constant_maxLength_outside_1_to_20_is_a_problem(int maxLength)
    {
        var source = Characteristic("\"180F\"", "\"2A19\"", maxLength.ToString(System.Globalization.CultureInfo.InvariantCulture)) +
            Characteristic("\"180F\"", "\"2A1A\"", "1") + Characteristic("\"180F\"", "\"2A1B\"", "20") +
            "        Ble.Characteristic(\"180F\", \"2A1C\", BleAccess.Read);\n";

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(source)));

        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith($"a characteristic's maxLength is 1 to 20 bytes, not {maxLength}: 1 place in Program.Main", line);
        Assert.EndsWith("A value goes in one packet of the default MTU, 23 bytes, less the 3 of its header (a larger MTU " +
            "comes later): split a longer value over several characteristics, or send it as bytes through BleSerial.", line);
    }

    [Fact]
    public void An_interrupt_handler_cannot_call_the_members_that_wait_for_the_radio_and_may_call_the_others()
    {
        const string InHandler = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int got;
                static volatile bool on;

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
                    Span<byte> value = stackalloc byte[4];
                    Ble.Advertise("ChipSharp");
                    Ble.Advertise("ChipSharp", value);
                    Ble.Start("ChipSharp");
                    Ble.Stop();
                    Ble.Write(0, value);
                    BleSerial.Open("ChipSharp");
                    BleSerial.Write(value);
                    BleSerial.WriteByte(1);
                    BleSerial.Flush();

                    // these do not wait
                    got = Ble.Read(0, value) + BleSerial.Read(value) + BleSerial.ReadByte() + BleSerial.Available();
                    on = Ble.IsConnected || Ble.IsSubscribed(0) || BleSerial.Connected();
                    got = Ble.Characteristic("180F", "2A19", BleAccess.Read | BleAccess.Notify, 1);
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(InHandler));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("an interrupt handler cannot wait for the Bluetooth LE radio (Ble.Advertise, Ble.Start, Ble.Stop, " +
            "Ble.Write, BleSerial.Open, BleSerial.Write, BleSerial.WriteByte, BleSerial.Flush): 9 places in Program.Tick", line);
        Assert.EndsWith("They wait for the radio's stack, which cannot answer while a handler runs: set a static volatile " +
            "field in the handler and call them in Main. Ble.Read, IsConnected and IsSubscribed, and BleSerial's Read, " +
            "ReadByte, Available and Connected do not wait, and a handler may call them.", line);
        Assert.Equal(9, analysis.Problems.Count);
    }

    /// <summary>A line of Main that adds a characteristic with these arguments, as C# text.</summary>
    private static string Characteristic(string service, string uuid, string maxLength) =>
        $"        Ble.Characteristic({service}, {uuid}, BleAccess.Read, {maxLength});\n";

    /// <summary>A program whose Main is <paramref name="body"/>.</summary>
    private static string Program(string body) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
        {{body}}
            }
        }
        """;
}
