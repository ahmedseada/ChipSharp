using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// PWM, the ADC with the S3's temperature sensor, and the ESP32's DAC in a program that uses Wifi, so built with ESP-IDF
/// (Wi-Fi wave 2, piece E2a: src/ChipSharp.Runtime.EspIdf/espidf_analog.h, espidf_pwm.c, espidf_adc.c, espidf_dac.c):
/// the freestanding build's pins, frequencies, checks and messages on esp32s3-devkitc, esp32s3-n16r8 and esp32-devkitc;
/// the S3's DAC and the ESP32's temperature sensor still refused, in the freestanding build's words; ADC2's pins refused
/// while Wi-Fi is on, by the check for a constant and by the runtime for any other. The runtime's files and HAL components
/// in every Wifi program of a board; no ESP-IDF analog driver linked; the sizes within the wave's budgets.
/// <para>
/// What Espressif's QEMU shows (esp_develop_9.2.2_20261109): the esp32 machine models the LEDC (hw/misc/esp32_ledc.c, its
/// channels' duty traced as led_set_intensity) with the SENS, RTCIO and analog blocks as stubs that read 0; the esp32s3
/// machine has neither LEDC nor SENS (their addresses are esp32s3.iomem: writes dropped, reads 0), so its runs show the
/// registers written and a reading of 0, and Pwm.Duty, which reads back the pin's output signal, finds no PWM there. Real
/// board only (the owner's checklist): PWM on a scope, ADC1 against a known voltage and the temperature sensor against a
/// thermometer while Wi-Fi moves data, the ESP32's DAC at 0, 128 and 255, the outputs off when a program fails.
/// </para>
/// </summary>
public sealed partial class EspIdfAnalogE2aTests : IDisposable
{
    /// <summary>The words of an ESP-IDF build's refusal of a kind it has no runtime for (EspIdfCheckTests).</summary>
    private const string NotInWifiProgram = " is not in a program that uses Wifi on ";

    private const string Connect = " Wifi.Connect(\"MyNetwork\", \"password\");";

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- chipsharp check ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("esp32s3-devkitc", "Pwm.Output(4, 1000); Pwm.Duty(4, 0.5); Adc.Input(1); Console.WriteLine(Adc.Read(1) + \" \" + Adc.Volts(1) + \" \" + Adc.Temperature());")]
    [InlineData("esp32s3-n16r8", "Pwm.Output(4, 1000); Pwm.Duty(4, 0.5); Adc.Input(1); Console.WriteLine(Adc.Read(1) + \" \" + Adc.Volts(1) + \" \" + Adc.Temperature());")]
    [InlineData("esp32-devkitc", "Pwm.Output(4, 1000); Pwm.Duty(4, 0.5); Adc.Input(36); Console.WriteLine(Adc.Read(36)); Dac.Output(25); Dac.Write(25, 128); Dac.Volts(25, 1.65); Dac.Stop(25);")]
    public void A_Wifi_program_with_PWM_the_ADC_and_the_temperature_sensor_or_the_DAC_passes_the_check(string board, string statements)
    {
        var target = Shipped.Load(board);

        var wifi = WholeProgramPass.Check(Load(Program(statements + Connect)), target);

        Assert.True(wifi.IsSupported, wifi.Summary);
    }

    [Theory]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32s3-n16r8")]
    public void On_an_S3_board_each_constant_pin_of_ADC2_is_refused_in_a_Wifi_program_naming_ADC1s_pins(string board)
    {
        // GPIO 12 twice (Input, Read): one line, both places; GPIO 2, ADC1's, passes
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Wifi.IsConnected);
            Adc.Input(12);
            Console.WriteLine(Adc.Read(12));
            Adc.Input(2);
            Console.WriteLine(Adc.Read(2));
            """), Shipped.Load(board));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.Equal($"Adc cannot read GPIO 12 in a program that uses Wifi on '{board}': GPIO 12 is one of ADC2's, and ADC2 is " +
            "the Wi-Fi radio's while Wi-Fi is on: 2 places in the top-level statements (IL_* and IL_*). The chip's datasheet " +
            "says ADC2's channels cannot be used while Wi-Fi is on, and ESP-IDF's ADC driver that \"ADC2 is also used by " +
            "Wi-Fi\". Use one of ADC1's pins instead: GPIO 1, 2, 3, 4, 5, 6, 7, 8, 9, 10.", Offsets(line));
    }

    [Fact]
    public void On_the_ESP32_each_constant_pin_of_ADC2_is_one_line_and_on_the_ESP32_CAM_the_hint_names_another_way()
    {
        var esp32 = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Wifi.IsConnected);
            Adc.Input(4);
            Console.WriteLine(Adc.Read(27));
            Adc.Input(36);
            Console.WriteLine(Adc.Read(36));
            """), Shipped.Load("esp32-devkitc"));
        var cam = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Wifi.IsConnected);
            Adc.Input(13);
            Console.WriteLine(Adc.Read(13));
            """), Shipped.Load("esp32-cam"));

        Assert.Equal(2, esp32.Groups.Count);
        Assert.All(esp32.Groups, group => Assert.EndsWith("Use one of ADC1's pins instead: GPIO 36, 39, 32, 33, 34, 35.",
            group.Line, StringComparison.Ordinal));
        Assert.Single(esp32.Groups, group => group.Line.StartsWith("Adc cannot read GPIO 4 in a program that uses Wifi on " +
            "'esp32-devkitc'", StringComparison.Ordinal));
        Assert.Single(esp32.Groups, group => group.Line.StartsWith("Adc cannot read GPIO 27 in a program that uses Wifi on " +
            "'esp32-devkitc'", StringComparison.Ordinal));
        var line = Assert.Single(cam.Groups).Line;
        Assert.StartsWith("Adc cannot read GPIO 13 in a program that uses Wifi on 'esp32-cam': GPIO 13 is one of ADC2's", line,
            StringComparison.Ordinal);
        Assert.EndsWith("The target 'esp32-cam' leaves a program no pin of ADC1, so with Wifi a voltage is read another way " +
            "there: an ADC chip on the I2C or SPI bus.", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("esp32s3-devkitc", 1)]
    [InlineData("esp32s3-devkitc", 10)]
    [InlineData("esp32s3-devkitc", 11)]
    [InlineData("esp32s3-devkitc", 18)]
    [InlineData("esp32-devkitc", 36)]
    [InlineData("esp32-devkitc", 35)]
    [InlineData("esp32-devkitc", 4)]
    [InlineData("esp32-devkitc", 26)]
    [InlineData("esp32-cam", 13)]
    [InlineData("esp32-cam", 14)]
    public void Every_analog_pin_passes_without_Wifi(string board, int pin)
    {
        var analysis = WholeProgramPass.Check(Load(Program($"Adc.Input({pin}); Console.WriteLine(Adc.Read({pin}));")),
            Shipped.Load(board));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    /// <summary>
    /// What the chip has in no build, and values out of range: a Wifi program's check says what the freestanding
    /// program's says, word for word, and nothing more (no "not in a program that uses Wifi").
    /// </summary>
    public static TheoryData<string, string> SameWords => new()
    {
        { "esp32s3-devkitc", "Dac.Output(25);" },                    // the S3 has no DAC
        { "esp32-devkitc", "Console.WriteLine(Adc.Temperature());" }, // the ESP32 has no temperature sensor
        { "esp32s3-devkitc", "Pwm.Output(4, 2_000_000);" },
        { "esp32-devkitc", "Pwm.Output(4, 2_000_000);" },
        { "esp32-devkitc", "Dac.Output(25); Dac.Write(25, 300);" },
    };

    [Theory]
    [MemberData(nameof(SameWords))]
    public void What_the_chip_lacks_and_values_out_of_range_are_refused_with_and_without_Wifi_in_the_same_words(string board,
        string statements)
    {
        var target = Shipped.Load(board);

        var wifi = WholeProgramPass.Check(Load(Program(statements + Connect)), target).Groups.Select(group => group.Line).ToList();
        var freestanding = WholeProgramPass.Check(Load(Program(statements)), target).Groups.Select(group => group.Line).ToList();

        Assert.NotEmpty(freestanding);
        Assert.Equal(freestanding, wifi);
        Assert.DoesNotContain(wifi, line => line.Contains(NotInWifiProgram, StringComparison.Ordinal));
    }

    [Fact]
    public void The_S3s_DAC_line_is_the_freestanding_builds_analog_outputs_line_and_the_ESP32s_temperature_line_its_own()
    {
        var dac = WholeProgramPass.Check(Load(Program("Dac.Output(25);" + Connect)), Shipped.Load("esp32s3-devkitc"));
        var temperature = WholeProgramPass.Check(Load(Program("Console.WriteLine(Adc.Temperature());" + Connect)),
            Shipped.Load("esp32-devkitc"));

        Assert.Contains("needs analog outputs (a DAC)", Assert.Single(dac.Groups).Line, StringComparison.Ordinal);
        Assert.Contains("(\"adcTemperature\": false)", Assert.Single(temperature.Groups).Line, StringComparison.Ordinal);
    }

    // ---- the runtime, without building ----------------------------------------------------------------------------------

    [Fact]
    public void The_glue_has_the_analog_header_and_PWM_and_the_ADC_on_the_S3_and_the_DAC_too_on_the_ESP32()
    {
        var runtime = new EspIdfXtensaRuntime();
        var s3 = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);
        var esp32 = EspIdfBuild.On(Shipped.Load("esp32-devkitc"), [EspIdfBuild.Wifi]);

        var s3Glue = runtime.Glue(s3, [EspIdfBuild.Wifi]).Files.Select(file => file.FileName).ToList();
        var esp32Glue = runtime.Glue(esp32, [EspIdfBuild.Wifi]).Files.Select(file => file.FileName).ToList();

        // E1's and E2b's files, then E2a's: the analog header, then PWM, the ADC (and the ESP32's DAC); then E3's Storage and
        // ConsolePort
        Assert.Equal(["espidf_xtensa_target.h", "espidf_xtensa.c", "espidf_wifi.c", "espidf_peripherals.h", "espidf_uart.c",
            "espidf_i2c.c", "espidf_spi.c", "espidf_pulse_counter.c", "espidf_bitstream.c", "espidf_analog.h", "espidf_pwm.c",
            "espidf_adc.c", "espidf_storage.c", "espidf_console_port.c"], s3Glue);
        Assert.Equal(["espidf_xtensa_target.h", "espidf_xtensa.c", "espidf_wifi.c", "espidf_peripherals.h",
            .. UartControlRuntime.Files.Select(file => file.FileName), "espidf_uart.c", "espidf_i2c.c", "espidf_spi.c",
            "espidf_pulse_counter.c", "espidf_bitstream.c", "espidf_analog.h", "espidf_pwm.c", "espidf_adc.c", "espidf_dac.c",
            "espidf_storage.c", "espidf_console_port.c"],
            esp32Glue);
        // their LL headers' components: esp_hal_ledc's hal/ledc_ll.h, esp_hal_ana_conv's ADC, DAC and temperature sensor; the
        // same on both chips but the S3's esp_hal_usb (E3: its ConsolePort's USB Serial/JTAG port)
        Assert.Contains("esp_hal_ledc", runtime.Components(s3, [EspIdfBuild.Wifi]));
        Assert.Contains("esp_hal_ana_conv", runtime.Components(s3, [EspIdfBuild.Wifi]));
        Assert.Equal(runtime.Components(s3, [EspIdfBuild.Wifi]).Where(component => component != "esp_hal_usb"),
            runtime.Components(esp32, [EspIdfBuild.Wifi]));
    }

    [Fact]
    public void The_ESP_IDF_targets_have_the_chips_PWM_ADC_temperature_sensor_and_DAC_as_their_freestanding_builds_do()
    {
        var s3 = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);
        var esp32 = EspIdfBuild.On(Shipped.Load("esp32-devkitc"), [EspIdfBuild.Wifi]);

        Assert.Equal(("8", "20", "true"), (s3.Capabilities["pwm"], s3.Capabilities["adc"], s3.Capabilities["adcTemperature"]));
        Assert.False(HardwareContract.Has(s3, "dac"));
        Assert.Equal(("16", "18", "2", "false"), (esp32.Capabilities["pwm"], esp32.Capabilities["adc"], esp32.Capabilities["dac"],
            esp32.Capabilities["adcTemperature"]));

        // what the runtime must define: each section once, in the contract's order
        var s3Sections = HardwareContract.For(s3).Select(function => function.Section).Distinct().ToList();
        var esp32Sections = HardwareContract.For(esp32).Select(function => function.Section).Distinct().ToList();
        Assert.Contains("Analog inputs", s3Sections);
        Assert.Contains("PWM outputs", s3Sections);
        Assert.DoesNotContain("Analog outputs", s3Sections);
        Assert.Contains("Analog outputs", esp32Sections);
        Assert.Equal(HardwareContract.For(esp32).Select(function => function.Name).Distinct().Count(),
            HardwareContract.For(esp32).Count());
    }

    // ---- the build --------------------------------------------------------------------------------------------------------

    /// <summary>The Wi-Fi app the analog parts are measured against (the wave's WifiOnly).</summary>
    private const string Radio = "using System;\nusing ChipSharp.Hardware;\n\nif (Wifi.Connect(\"MyNetwork\", \"password\"))\n{\n" +
        "    Console.WriteLine(Wifi.Address);\n}\n\nWifi.Disconnect();\n";

    /// <summary>Each analog part a Wi-Fi app adds, by chip (the wave's measured sizes: the report's table).</summary>
    public static TheoryData<string, string> Parts => new()
    {
        { "S3Pwm", "Pwm.Output(4, 1000);\nPwm.Duty(4, 0.25);\nPwm.PulseMicroseconds(4, 100);\nPwm.Stop(4);" },
        { "S3Adc", "Adc.Input(1);\nConsole.WriteLine(Adc.Read(1));\nConsole.WriteLine(Adc.Volts(1));" },
        { "S3Temperature", "Console.WriteLine(Adc.Temperature());" },
        { "Esp32Pwm", "Pwm.Output(4, 1000);\nPwm.Duty(4, 0.25);\nPwm.PulseMicroseconds(4, 100);\nPwm.Stop(4);" },
        { "Esp32Adc", "Adc.Input(36);\nConsole.WriteLine(Adc.Read(36));\nConsole.WriteLine(Adc.Volts(36));" },
        { "Esp32Dac", "Dac.Output(25);\nDac.Write(25, 128);\nDac.Volts(25, 1.0);\nDac.Stop(25);" },
    };

    [EspIdfTheory]
    [MemberData(nameof(Parts))]
    public void Each_analog_part_adds_at_most_10_KB_to_a_Wi_Fi_app_within_850_KB_and_links_no_ESP_IDF_analog_driver(string part,
        string statements)
    {
        // S3: Pwm +4,112 B, Adc with Volts +4,592, Temperature +2,576; ESP32: Pwm +6,848, Adc +6,464, Dac +4,048 (measured)
        var s3 = part.StartsWith("S3", StringComparison.Ordinal);
        var without = s3 ? EspIdfTestBuild.Build(Radio, Path.Combine(_scratch, "Radio"), network: "wifi", name: "Radio")
            : EspIdfEsp32.Build(Radio, Path.Combine(_scratch, "Radio"), EspIdfEsp32.DevKitC, "wifi", "Radio");
        var with = s3 ? EspIdfTestBuild.Build(Radio + statements, Path.Combine(_scratch, part), network: "wifi", name: part)
            : EspIdfEsp32.Build(Radio + statements, Path.Combine(_scratch, part), EspIdfEsp32.DevKitC, "wifi", part);

        var size = new FileInfo(with.OutputPath).Length;
        var more = size - new FileInfo(without.OutputPath).Length;
        Assert.True(size <= 850 * 1024, $"{part}: the app image is {size:N0} bytes, over 850 KB");
        Assert.True(more is > 0 and <= 10 * 1024, $"{part} takes {more:N0} bytes more, not 1 to 10 KB");

        // the register code on ESP-IDF's LL headers, not its drivers; the contract's functions only where called
        var symbols = ElfFile.Read(EspIdfTestBuild.Elf(with)).Symbols.Keys.ToHashSet(StringComparer.Ordinal);
        var none = ElfFile.Read(EspIdfTestBuild.Elf(without)).Symbols.Keys.ToHashSet(StringComparer.Ordinal);
        Assert.All((string[])["ledc_timer_config", "ledc_channel_config", "adc_oneshot_new_unit", "adc_oneshot_read",
                "dac_oneshot_new_channel", "temperature_sensor_install", "temperature_sensor_get_celsius"],
            driver => Assert.DoesNotContain(driver, symbols));
        var called = part[(s3 ? 2 : 5)..] switch
        {
            "Pwm" => "ChipSharp_Runtime_PwmOutput",
            "Adc" => "ChipSharp_Runtime_AdcInput",
            "Temperature" => "ChipSharp_Runtime_AdcTemperature",
            _ => "ChipSharp_Runtime_DacOutput",
        };
        Assert.Contains(called, symbols);
        Assert.DoesNotContain(called, none);
    }

    // ---- in QEMU -----------------------------------------------------------------------------------------------------------

    [EspIdfFact]
    public async Task On_the_ESP32_PWM_sets_QEMUs_LEDC_duties_the_ADC_and_DAC_run_and_a_failure_turns_the_outputs_off()
    {
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Wifi.IsConnected);
            Pwm.Output(4, 1000);    // high-speed channel 0, timer 0
            Pwm.Duty(4, 0.25);
            Pwm.Duty(4, 0.75);
            Pwm.Output(12, 2000);   // the other three high-speed timers
            Pwm.Output(13, 3000);
            Pwm.Output(14, 4000);
            Pwm.Output(15, 5000);   // a fifth frequency: low-speed channel 0, timer 4
            Pwm.Duty(15, 0.5);
            Pwm.Stop(4);
            Console.WriteLine("pwm done");
            Adc.Input(36);
            Console.WriteLine(Adc.Read(36));
            Console.WriteLine(Adc.Volts(36));
            Dac.Output(25);
            Dac.Write(25, 128);
            Dac.Volts(26 - 1, 1.65);
            Dac.Stop(25);
            Dac.Output(26);
            Dac.Write(26, 200);
            Console.WriteLine("dac done");
            Pwm.PulseMicroseconds(15, 100);
            Pwm.Duty(4, 0.5);      // stopped above: the program fails, its PWM and DAC outputs go off
            """, Path.Combine(_scratch, "AnalogEsp32"), EspIdfEsp32.DevKitC, "none", "AnalogEsp32");

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 10_000) with
        {
            Folder = folder,
            Trace = ["led_set_intensity"],
        });

        // QEMU's ADC and DAC are stubs that read 0
        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("False\r\npwm done\r\n0\r\n0\r\ndac done\r\nUnhandled exception. System.InvalidOperationException: GPIO 4 " +
            "is not a PWM output: call Pwm.Output(4, frequency) first.\r\n", Printed(run, "False"));
        var duties = File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => Intensity().Match(line))
            .Where(match => match.Success).Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        Assert.Equal([0, 25, 75, 0, 0, 0, 0, 50, 50], duties);
    }

    [EspIdfFact]
    public async Task On_the_ESP32_an_ADC2_pin_the_check_cannot_see_stops_the_program_and_its_PWM_and_DAC_go_off()
    {
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            int pin = Wifi.IsConnected ? 36 : 4;
            Pwm.Output(16, 1000);
            Pwm.Duty(16, 0.5);
            Dac.Output(26);
            Dac.Write(26, 255);
            Console.WriteLine("reading");
            Console.WriteLine(Adc.Read(pin));
            Console.WriteLine("not reached");
            """, Path.Combine(_scratch, "Adc2Esp32"), EspIdfEsp32.DevKitC, "none", "Adc2Esp32");

        // no failure stop: the harness stops at chipsharp_halt_failure's first instruction, before it turns the outputs
        // off, so the run goes on to its end and the trace has those writes too
        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 3_000) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
            FailureFunction = "chipsharp_no_failure_stop",
        });

        Assert.True(run.Stop != QemuStop.Finished, run.ToString());
        Assert.Equal("reading\r\nUnhandled exception. System.ArgumentException: GPIO 4 is one of ADC2's, which the Wi-Fi radio " +
            "has while Wi-Fi is on: in a program that uses Wifi the ESP32's analog inputs are ADC1's, GPIO 32-39. (Parameter " +
            "'pin')\r\n", Printed(run, "reading"));

        // GPIO 16's output signal (GPIO_FUNC16_OUT_SEL_CFG, 0x3FF44570) LEDC_HS_SIG_OUT0 (71) at Output, the GPIO's own
        // (0x100) at the failure; high-speed channel 0's CONF0 (0x3FF59000) 0 at the failure; GPIO 26's DAC pad
        // (RTC_IO_PAD_DAC2_REG, 0x3FF48488) with its DAC on (0x40400) at Output, and off (0) at the failure
        var writes = Writes(folder);
        Assert.Equal([0x47u, 0x100u], writes.Where(w => w.Address == 0x3FF44570).Select(w => w.Value));
        var failure = writes.FindIndex(w => w.Address == 0x3FF44570 && w.Value == 0x100);
        Assert.Contains(writes.Skip(failure), w => w.Address == 0x3FF59000 && w.Value == 0);
        var dacOn = writes.FindIndex(w => w.Address == 0x3FF48488 && w.Value == 0x40400);
        Assert.InRange(dacOn, 0, failure);
        Assert.Equal(0u, writes.Last(w => w.Address == 0x3FF48488).Value);
    }

    [EspIdfFact]
    public async Task On_the_S3_PWM_writes_the_LEDCs_registers_the_ADC_and_temperature_never_hang_and_ADC2_stops_the_program()
    {
        // QEMU's esp32s3 has no LEDC or SENS: the registers are written (traced), the readings are 0 and the temperature
        // what 0 converts to; Pwm.Duty reads back the pin's output signal, which QEMU drops, so it finds no PWM there
        var folder = Path.Combine(_scratch, "qemu");
        var analog = EspIdfTestBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Wifi.IsConnected);
            Pwm.Output(4, 1000);
            Pwm.Output(5, 50);
            Console.WriteLine("pwm on");
            Adc.Input(1);
            Console.WriteLine(Adc.Read(1));
            Console.WriteLine(Adc.Volts(1));
            double t = Adc.Temperature();
            Console.WriteLine(t);
            Console.WriteLine("adc done");
            Pwm.Duty(4, 0.25);
            """, Path.Combine(_scratch, "AnalogS3"), network: "none", name: "AnalogS3");
        var adc2 = EspIdfTestBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            int pin = Wifi.IsConnected ? 1 : 11;
            Pwm.Output(4, 1000);
            Console.WriteLine("reading");
            Adc.Input(pin);
            Console.WriteLine("not reached");
            """, Path.Combine(_scratch, "Adc2S3"), network: "none", name: "Adc2S3");

        var analogRun = await EspQemu.RunAsync(EspIdfTestBuild.Options(analog, nic: false, milliseconds: 10_000));
        var adc2Run = await EspQemu.RunAsync(EspIdfTestBuild.Options(adc2, nic: false, milliseconds: 3_000) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
            FailureFunction = "chipsharp_no_failure_stop",                 // the outputs' stop in the trace (see the ESP32's)
        });

        Assert.True(analogRun.Stop == QemuStop.Failed, analogRun.ToString());
        Assert.Equal("False\r\npwm on\r\n0\r\n0\r\n-20.52\r\nadc done\r\nUnhandled exception. System.InvalidOperationException: " +
            "GPIO 4 is not a PWM output: call Pwm.Output(4, frequency) first.\r\n", Printed(analogRun, "False"));
        Assert.True(adc2Run.Stop != QemuStop.Finished, adc2Run.ToString());
        Assert.Equal("reading\r\nUnhandled exception. System.ArgumentException: GPIO 11 is one of ADC2's, which the Wi-Fi radio " +
            "has while Wi-Fi is on: in a program that uses Wifi the ESP32-S3's analog inputs are ADC1's, GPIO1 to GPIO10. " +
            "(Parameter 'pin')\r\n", Printed(adc2Run, "reading"));

        // LEDC_CONF_REG (0x600190D0) with its clock on; timer 0's CONF (0x600190A0): 1 kHz's divider and resolution, its
        // reset, then running; GPIO 4's output signal (0x60004564) LEDC_LS_SIG_OUT0 (73) at Output, the GPIO's own (0x100)
        // at the failure
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == 0x600190D0 && w.Value == 0x80000003);
        Assert.Equal([0x804E2Du, 0x2804E2Du, 0x4E2Du], writes.Where(w => w.Address == 0x600190A0).Select(w => w.Value).Take(3));
        Assert.Equal([0x49u, 0x100u], writes.Where(w => w.Address == 0x60004564).Select(w => w.Value));
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------------

    /// <summary><paramref name="statements"/> as a program's Main, with ChipSharp.Hardware.</summary>
    private static string Program(string statements) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                {{statements}}
            }
        }
        """;

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Hardware, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], "EspIdfE2a"), "EspIdfE2a.dll");

    /// <summary><paramref name="text"/> with each IL offset written IL_*.</summary>
    private static string Offsets(string text) => IlOffset().Replace(text, "IL_*");

    [GeneratedRegex("IL_[0-9a-f]{4}")]
    private static partial Regex IlOffset();

    [GeneratedRegex(@"^led_set_intensity .*intensity: (\d+)%")]
    private static partial Regex Intensity();

    /// <summary>What the program printed on UART0 from <paramref name="first"/> on, without ESP-IDF's own log lines.</summary>
    private static string Printed(QemuRun run, string first)
    {
        var all = Encoding.UTF8.GetString(run.Boot.Concat(run.Uart0).ToArray());
        var start = all.IndexOf(first, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{first}' is not on UART0:\n{run}");
        return IdfLogLine().Replace(all[start..], "");
    }

    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) [^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex IdfLogLine();

    /// <summary>The 32-bit writes of QEMU's trace (memory_region_ops_write) in the folder's qemu.log, in order.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine().Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    [GeneratedRegex(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b")]
    private static partial Regex WriteLine();
}
