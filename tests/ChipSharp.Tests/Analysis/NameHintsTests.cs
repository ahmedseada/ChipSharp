using System.Text.RegularExpressions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// <c>chipsharp check</c>'s hints (the no-hex wave, 2026-12-22: src/ChipSharp.Frontend/Analysis/NameHints.cs): where a
/// program passes a number ChipSharp has a name for to an overload whose twin takes the name, check says the name, as
/// "hint: ..." lines on standard error after the notes and warnings. An I2C part's address (an enum's member, or the
/// address pins high), red, green and blue that Color names, a Bluetooth UUID as text that BleService or
/// BleCharacteristic names, and manufacturer data whose first two bytes the program sets as constants that BleCompany
/// names. A value equal to the overload's default, a name already given, a colour without a name, data the program does
/// not set as constants and addresses through the program's own wrapper get none. Hints change nothing: the exit code
/// stays 0, <c>--quiet-hints</c> leaves them out, <c>build</c> never prints them, and a check that fails prints none.
/// </summary>
public sealed partial class NameHintsTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A program that gives every kind of number a name exists for, and some that have none (the no-hex probe).</summary>
    private const string Numbers = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
                Lcd.Open(0, 0x27, 16, 2);                 // LcdAddress.Pcf8574, the default
                Lcd.Open(0, 0x3F, 20, 4);                 // LcdAddress.Pcf8574A
                Lcd.Open(0);                              // none: named
                Lcd.Open(0, LcdAddress.Pcf8574A, 20, 4);  // none
                var a = new Bme280(0, 0x77);              // Bme280Address.SdoHigh
                var b = new Bme280(0);                    // none: the default
                var c = new Bme280(0, 0x76);              // none: the default's value
                var d = new Pcf8574(0, 0x21);             // A0 high
                var e = new Pcf8574(0, 0x3F);             // the PCF8574A's, all high
                var f = new Pca9685(0, 0x7F);             // A0 to A5 high
                var g = new Ina219(0, 0x45);              // A0 to VS+, A1 to VS+
                var h = new Ssd1306(0, 0x3D, 32);         // Ssd1306Address.Sa0High
                var i = new I2cMux(0, 0x74);              // A2 high
                var j = new Mcp23017(0, 0x20);            // none: the default
                var k = new Rgb(255, 165, 0);             // Color.Orange
                var l = new Rgb(1, 2, 3);                 // none
                var m = Tft.Rgb565(255, 0, 0);            // Color.Red
                Span<byte> data = stackalloc byte[] { 0xFF, 0xFF, 0 };
                Ble.Advertise("ChipSharp", data);         // BleCompany.Testing
                Span<byte> stored = stackalloc byte[3];
                Ble.Advertise("ChipSharp", stored);       // none: not set as constants
                ReadOnlySpan<byte> apple = new byte[] { 0x4C, 0x00, 2, 21 };
                Ble.Advertise("ChipSharp", apple);        // BleCompany.Apple
                var count = (byte)Environment.TickCount;
                Span<byte> mixed = stackalloc byte[] { 0x59, 0x00, count };
                Ble.Advertise("ChipSharp", mixed);        // BleCompany.NordicSemiconductor, one element not a constant
                var x = Ble.Characteristic("180F", "2A19", BleAccess.Read, 1);                                   // two
                var y = Ble.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "2a6e", BleAccess.Read, 2);   // one
                var z = Ble.Characteristic("180F", "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Read, 2);   // none
                var w = Ble.Characteristic("0000180A-0000-1000-8000-00805F9B34FB", "00002A29-0000-1000-8000-00805f9b34fb",
                    BleAccess.Read, 20);                                                                       // two
                Console.WriteLine(a.CelsiusHundredths + b.CelsiusHundredths + c.CelsiusHundredths + x + y + z + w + m + k.Red + l.Red);
                d.Open(); e.Open(); f.Open(); g.Open(); h.Open(); i.Select(0); j.Open();
            }
        }
        """;

    /// <summary>The hints of <see cref="Numbers"/>, word for word, each IL offset as IL_* (the compiler's to choose).</summary>
    private static readonly string[] NumbersHints =
    [
        "0x27 is LcdAddress.Pcf8574: 1 place in Program.Main() (IL_*). Pass LcdAddress.Pcf8574 in its place, or leave it " +
            "out: Lcd.Open(bus, columns: 16, rows: 2) takes it.",
        "0x3F is LcdAddress.Pcf8574A: 1 place in Program.Main() (IL_*). Pass LcdAddress.Pcf8574A in its place.",
        "0x77 is Bme280Address.SdoHigh: 1 place in Program.Main() (IL_*). Pass Bme280Address.SdoHigh in its place.",
        "0x21 is the PCF8574's address with A0 high: 1 place in Program.Main() (IL_*). Pass AddressPins.A0 in its place.",
        "0x3F is the PCF8574A's address with A0, A1 and A2 high: 1 place in Program.Main() (IL_*). Pass AddressPins.A0 | " +
            "AddressPins.A1 | AddressPins.A2, Pcf8574Chip.Pcf8574A in its place.",
        "0x7F is the PCA9685's address with A0, A1, A2, A3, A4 and A5 high: 1 place in Program.Main() (IL_*). Pass " +
            "AddressPins.A0 | AddressPins.A1 | AddressPins.A2 | AddressPins.A3 | AddressPins.A4 | AddressPins.A5 in its place.",
        "0x45 is the INA219's address with A0 to VS+ and A1 to VS+: 1 place in Program.Main() (IL_*). Pass a0: " +
            "Ina219Pin.Vs, a1: Ina219Pin.Vs in its place.",
        "0x3D is Ssd1306Address.Sa0High: 1 place in Program.Main() (IL_*). Pass Ssd1306Address.Sa0High in its place.",
        "0x74 is the TCA9548A's address with A2 high: 1 place in Program.Main() (IL_*). Pass AddressPins.A2 in its place.",
        "255, 165, 0 is Color.Orange: 1 place in Program.Main() (IL_*). Pass Color.Orange in their place: a part that takes " +
            "a colour takes its name.",
        "255, 0, 0 is Color.Red: 1 place in Program.Main() (IL_*). Pass Color.Red in their place: a part that takes a " +
            "colour takes its name.",
        "0xFFFF, the manufacturer data's first two bytes (FF FF), is BleCompany.Testing: 1 place in Program.Main() (IL_*). " +
            "Pass BleCompany.Testing and the rest of the data: Ble.Advertise(name, BleCompany.Testing, data) puts the " +
            "company's identifier in front.",
        "0x004C, the manufacturer data's first two bytes (4C 00), is BleCompany.Apple: 1 place in Program.Main() (IL_*). " +
            "Pass BleCompany.Apple and the rest of the data: Ble.Advertise(name, BleCompany.Apple, data) puts the " +
            "company's identifier in front.",
        "0x0059, the manufacturer data's first two bytes (59 00), is BleCompany.NordicSemiconductor: 1 place in " +
            "Program.Main() (IL_*). Pass BleCompany.NordicSemiconductor and the rest of the data: Ble.Advertise(name, " +
            "BleCompany.NordicSemiconductor, data) puts the company's identifier in front.",
        "\"180F\" is BleService.Battery: 1 place in Program.Main() (IL_*). Pass BleService.Battery in its place: " +
            "Ble.Characteristic takes the Bluetooth SIG's names.",
        "\"2A19\" is BleCharacteristic.BatteryLevel: 1 place in Program.Main() (IL_*). Pass BleCharacteristic.BatteryLevel " +
            "in its place: Ble.Characteristic takes the Bluetooth SIG's names.",
        "\"2a6e\" is BleCharacteristic.Temperature: 1 place in Program.Main() (IL_*). Pass BleCharacteristic.Temperature in " +
            "its place: Ble.Characteristic takes the Bluetooth SIG's names.",
        "\"0000180A-0000-1000-8000-00805F9B34FB\" is BleService.DeviceInformation: 1 place in Program.Main() (IL_*). Pass " +
            "BleService.DeviceInformation in its place: Ble.Characteristic takes the Bluetooth SIG's names.",
        "\"00002A29-0000-1000-8000-00805f9b34fb\" is BleCharacteristic.ManufacturerName: 1 place in Program.Main() (IL_*). " +
            "Pass BleCharacteristic.ManufacturerName in its place: Ble.Characteristic takes the Bluetooth SIG's names.",
    ];

    [Fact]
    public void Check_names_each_number_a_name_exists_for_word_for_word_and_nothing_else()
    {
        var analysis = WholeProgramPass.Check(Load(Numbers, "Numbers"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Equal(NumbersHints, analysis.HintGroups.Select(group => Offsets(group.Line)));
        // the UUID pair of one call shares its place
        var battery = analysis.Hints.Where(hint => hint.Line.Contains("Battery", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, battery.Count);
        Assert.Equal(IlOffset().Match(battery[0].Line).Value, IlOffset().Match(battery[1].Line).Value);
        // hints are no problems, notes or warnings
        Assert.Empty(analysis.Problems);
        Assert.DoesNotContain(analysis.Warnings, warning => warning.Line.Contains("Color", StringComparison.Ordinal));
    }

    [Fact]
    public void A_name_given_a_default_a_colour_without_a_name_data_not_set_as_constants_and_a_custom_UUID_get_no_hint()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
            Lcd.Open(0);
            Lcd.Open(0, LcdAddress.Pcf8574A, 20, 4);
            var b = new Bme280(0);
            var c = new Bme280(0, 0x76);
            var j = new Mcp23017(0, 0x20);
            var l = new Rgb(1, 2, 3);
            Span<byte> stored = stackalloc byte[3];
            Ble.Advertise("ChipSharp", stored);
            var z = Ble.Characteristic("180F", "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Read, 2);
            Console.WriteLine(b.CelsiusHundredths + c.CelsiusHundredths + l.Red + z);
            j.Open();
            """, "NoNames"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Hints);
    }

    [Fact]
    public void An_address_passed_through_the_programs_own_wrapper_gets_no_hint()
    {
        // examples/esp32-lcd-traffic-light opens its LCD through a type of its own (Screen): the number reaches
        // Lcd.Open through the wrapper's parameter, which is no constant there
        var analysis = WholeProgramPass.Check(LoadExample("esp32-lcd-traffic-light"), Targets.Load("esp32-devkitc"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Hints);
    }

    [Fact]
    public async Task The_command_prints_the_hints_on_standard_error_and_exits_with_0()
    {
        var dll = Write(Numbers, "Numbers");

        var (exitCode, output, error) = await ChipSharpCli.RunAsync("check", dll);

        Assert.Equal(0, exitCode);
        Assert.StartsWith($"{dll}: ChipSharp compiles it.", output, StringComparison.Ordinal);
        // nothing else: no note (no float printed), no warning, no problem
        var lines = error.ReplaceLineEndings("\n").TrimEnd().Split('\n');
        Assert.Equal(NumbersHints.Select(hint => "hint: " + hint), lines.Select(Offsets));
    }

    [Fact]
    public async Task With_details_each_hint_is_its_place_first()
    {
        var dll = Write(Numbers, "Numbers");

        var (exitCode, _, error) = await ChipSharpCli.RunAsync("check", dll, "--details");

        Assert.Equal(0, exitCode);
        var hints = error.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith("hint: ", StringComparison.Ordinal))
            .Select(Offsets).ToList();
        Assert.Equal(19, hints.Count);
        Assert.Equal("hint: Program.Main() at IL_* (call): 0x27 is LcdAddress.Pcf8574. Pass LcdAddress.Pcf8574 in its place, " +
            "or leave it out: Lcd.Open(bus, columns: 16, rows: 2) takes it.", hints[0]);
        Assert.Contains("hint: Program.Main() at IL_* (call): 0x77 is Bme280Address.SdoHigh. Pass Bme280Address.SdoHigh in " +
            "its place.", hints);
    }

    [Fact]
    public async Task Quiet_hints_leaves_them_out_and_build_never_prints_them()
    {
        // a colour on the PC: check hints it, the build makes the program as before
        var dll = Write("""
            using System;
            using ChipSharp.Components;

            var orange = new Rgb(255, 165, 0);
            Console.WriteLine(orange.Green);
            """, "Orange");

        var check = await ChipSharpCli.RunAsync("check", dll, "-t", "host");
        var quiet = await ChipSharpCli.RunAsync("check", dll, "-t", "host", "--quiet-hints");
        var build = await ChipSharpCli.RunInAsync(_scratch, "build", dll, "-t", "host");

        Assert.Equal((0, 0), (check.ExitCode, quiet.ExitCode));
        Assert.Equal("hint: 255, 165, 0 is Color.Orange: 1 place in the top-level statements (IL_*). Pass Color.Orange in " +
            "their place: a part that takes a colour takes its name.", Offsets(check.Error.ReplaceLineEndings("\n").TrimEnd()));
        Assert.Equal(check.Output, quiet.Output);
        Assert.Equal("", quiet.Error);
        Assert.True(build.ExitCode == 0, build.Error);
        Assert.DoesNotContain("hint:", build.Output + build.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_that_fails_prints_its_problems_and_no_hint()
    {
        var dll = Write("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
            Lcd.Open(0, 0x3F, 20, 4);
            Console.WriteLine(int.Abs(-3));
            """, "Failing");

        var (exitCode, _, error) = await ChipSharpCli.RunAsync("check", dll);

        Assert.Equal(1, exitCode);
        Assert.Contains("int.Abs(int) is not available yet", error, StringComparison.Ordinal);
        Assert.DoesNotContain("hint:", error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The names sweep (wave 2) gave the examples their names: the Uno's LCD clock passes LcdAddress.Pcf8574 now, so its
    /// check, which said "hint: 0x27 is LcdAddress.Pcf8574: 1 place in the top-level statements" before, says no hint.
    /// </summary>
    [Fact]
    public async Task The_Unos_LCD_clock_example_gets_no_hint_since_it_names_its_LCDs_address()
    {
        var dll = Path.Combine(_scratch, "UnoLcdClock", "UnoLcdClock.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        await File.WriteAllBytesAsync(dll, CompileExample("uno-lcd-clock", "UnoLcdClock"));
        CopyLibraries(Path.GetDirectoryName(dll)!);

        var (exitCode, _, error) = await ChipSharpCli.RunAsync("check", dll, "-t", "uno");

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain(error.ReplaceLineEndings("\n").Split('\n'), line => line.StartsWith("hint: ", StringComparison.Ordinal));
        Assert.Contains("LcdAddress.Pcf8574", File.ReadAllText(Path.Combine(Repository.Examples, "uno-lcd-clock", "Program.cs")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The 20 examples main's check hinted before the names sweep (19 LCD addresses, "0x27 is LcdAddress.Pcf8574", and
    /// the Pico's WS2812, "255, 0, 0 is Color.Red"), each on its board: no hint now (the sweep left 0 hints on all 165).
    /// </summary>
    [Theory]
    [InlineData("blackpill-lcd-clock", "blackpill-f411")]
    [InlineData("bluepill-lcd-clock", "bluepill")]
    [InlineData("ch32v003-lcd", "ch32v003-evt")]
    [InlineData("ch32v003-lcd-clock", "ch32v003-evt")]
    [InlineData("esp32c3-lcd-clock", "esp32c3-supermini")]
    [InlineData("esp32c5-lcd-clock", "esp32c5-devkitc")]
    [InlineData("esp32c6-lcd-clock", "esp32c6-supermini")]
    [InlineData("esp32-lcd-clock", "esp32-devkitc")]
    [InlineData("esp32s3-lcd-clock", "esp32s3-devkitc")]
    [InlineData("nano-lcd-clock", "nano")]
    [InlineData("nano-traffic-light", "nano")]
    [InlineData("nrf52840-lcd-clock", "nrf52840-supermini")]
    [InlineData("pico-clock", "pico")]
    [InlineData("pico-i2c-lcd1602", "pico")]
    [InlineData("pico-ws2812", "pico")]
    [InlineData("rp2350zero-clock", "rp2350-zero")]
    [InlineData("rp2350zero-i2c-lcd1602", "rp2350-zero")]
    [InlineData("stm8-lcd", "stm8s103-board")]
    [InlineData("uno-lcd-clock", "uno")]
    [InlineData("uno-traffic-light", "uno")]
    public void The_examples_main_hinted_before_the_names_sweep_get_no_hint(string example, string target)
    {
        var analysis = WholeProgramPass.Check(LoadExample(example), Targets.Load(target));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Hints);
    }

    /// <summary><paramref name="text"/> with each IL offset written IL_*.</summary>
    private static string Offsets(string text) => IlOffset().Replace(text, "IL_*");

    [GeneratedRegex("IL_[0-9a-f]{4}")]
    private static partial Regex IlOffset();

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source, string name) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name),
            name + ".dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);

    /// <summary>The example in examples/<paramref name="example"/> (its .cs files), compiled and loaded.</summary>
    private static IlAssembly LoadExample(string example) =>
        IlAssembly.Load(CompileExample(example, example), example + ".dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);

    private static byte[] CompileExample(string example, string name) => CSharpCompiler.Compile(
        Directory.GetFiles(Path.Combine(Repository.Examples, example), "*.cs").Order(StringComparer.Ordinal).Select(File.ReadAllText),
        [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name);

    /// <summary><paramref name="source"/> compiled to <paramref name="name"/>.dll in a folder of its own, beside its libraries.</summary>
    private string Write(string source, string name)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name));
        CopyLibraries(folder);
        return dll;
    }

    /// <summary>ChipSharp.Hardware and ChipSharp.Components beside a program, as dotnet build puts them.</summary>
    private static void CopyLibraries(string folder)
    {
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.HardwareAssembly)), overwrite: true);
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.ComponentsAssembly)), overwrite: true);
    }
}
