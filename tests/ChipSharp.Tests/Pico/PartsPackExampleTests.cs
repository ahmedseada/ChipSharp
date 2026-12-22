using System.Text;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Wave 3's parts examples on the Pico, each built as its Program.cs says (dotnet build of the project, then
/// <c>chipsharp build -t pico</c>, the music box <c>-t pico-usb</c>) and run in rp2040js with the simulated parts its
/// README's "Without a board" line gives, printing what that README says: pack A's I2C parts (pico-battery-clock,
/// pico-compass, pico-distance-light, pico-environment, pico-pulse, pico-touch-pads), pack B's SPI parts
/// (pico-thermocouple, pico-touch-paint, pico-displays), pack C's serial and bus parts (pico-music-box,
/// pico-modbus-can, pico-lora-button), pack D's sensors and NFC reader (pico-air-quality, pico-light-heat, pico-nfc-reader,
/// pico-orientation) and pack E2's large TFT (pico-large-tft; pico-lora-sx1262's messages are PackE2PartsProgramTests'). And
/// a part that is not there: left out, or said so.
/// </summary>
public sealed class PartsPackExampleTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    // ---- pack A: I2C ----

    [SimulatorFact]
    [RunsLong]
    public async Task The_battery_clock_sets_a_halted_PCF8563_and_prints_the_time_the_battery_and_the_load_each_second()
    {
        var (_, run) = await BuildAndRunAsync("pico-battery-clock", "pico", 3500,
            "--i2c", "0:81=pcf8563@halted", "--i2c", "0:54=max17048", "--i2c", "0:64=ina226");

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = Uart(run);
        Assert.Contains("2026-12-22 18:00:01  battery 87.5 % 3.850 V  load 200 mA 2395 mW", lines);
        Assert.Contains(lines, line => line.StartsWith("2026-12-22 18:00:02  ", StringComparison.Ordinal));
        Assert.InRange(lines.Count, 3, 4);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_compass_prints_the_heading_of_an_HMC5883L_and_of_a_QMC5883L()
    {
        var (_, hmc) = await BuildAndRunAsync("pico-compass", "pico", 1300, "--i2c", "0:30=hmc5883l");
        Assert.True(hmc.ExitCode == 0, hmc.ToString());
        Assert.Contains("323.3 degrees, NW", Encoding.UTF8.GetString(hmc.Uart0), StringComparison.Ordinal);

        var (_, qmc) = await BuildAndRunAsync("pico-compass", "pico", 1300, "--i2c", "0:13=qmc5883l");
        Assert.True(qmc.ExitCode == 0, qmc.ToString());
        Assert.Contains(" degrees, ", Encoding.UTF8.GetString(qmc.Uart0), StringComparison.Ordinal);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_distance_light_prints_the_distance_and_colour_a_swipe_and_lights_the_LED_near()
    {
        var (_, run) = await BuildAndRunAsync("pico-distance-light", "pico", 3500,
            "--i2c", "0:41=vl53l0x@150", "--i2c", "0:57=apds9960@left", "--i2c", "1:41=tcs34725");

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = Uart(run);
        Assert.Contains("150 mm, red 1200 green 600 blue 300", lines);
        Assert.Contains("swipe left", lines);
        Assert.Contains(run.Pins, change => change.Pin == 25 && change.State == "high");
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_environment_prints_its_four_sensors_and_leaves_out_one_that_is_not_there()
    {
        const string All = "SHT4x 25.00 C 45.00 %  BMP180 15.00 C 699.62 hPa  MCP9808 25.25 C  LM75 23.12 C";
        var (_, run) = await BuildAndRunAsync("pico-environment", "pico", 3500,
            "--i2c", "0:68=sht4x", "--i2c", "0:119=bmp180", "--i2c", "0:24=mcp9808", "--i2c", "0:72=lm75");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal([All, All], Uart(run).Select(line => line.TrimEnd()));

        var (_, three) = await BuildAndRunAsync("pico-environment", "pico", 3500,
            "--i2c", "0:68=sht4x", "--i2c", "0:119=bmp180", "--i2c", "0:72=lm75");
        Assert.All(Uart(three), line => Assert.DoesNotContain("MCP9808", line, StringComparison.Ordinal));
        Assert.Contains(Uart(three), line => line.Contains("LM75 23.12 C", StringComparison.Ordinal));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_pulse_finds_72_a_minute_and_flashes_the_LED_with_each_beat()
    {
        var (_, run) = await BuildAndRunAsync("pico-pulse", "pico", 4500, "--i2c", "0:87=max30102@72");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("72 a minute", Uart(run));
        Assert.True(run.Pins.Count(change => change.Pin == 25 && change.State == "high") >= 3, run.Output);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_touch_pads_print_the_pads_touched_and_set_the_DACs_output()
    {
        var (_, run) = await BuildAndRunAsync("pico-touch-pads", "pico", 1500,
            "--i2c", "0:90=mpr121@9", "--i2c", "0:32=pcf8575", "--i2c", "0:96=mcp4725");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("pads: 0 3, 1000 mV", Uart(run));
        Assert.Contains("MCP4725 0x60 output 1241 of 4096", run.Output, StringComparison.Ordinal);
    }

    // ---- pack B: SPI ----

    [SimulatorFact]
    [RunsLong]
    public async Task The_thermocouple_prints_both_converters_and_lights_the_LED_when_hot()
    {
        var (_, run) = await BuildAndRunAsync("pico-thermocouple", "pico", 4500,
            "--spi", "0=max31855@17=21.75/24.0625,-0.25/-3@1100ms,75.5/25@2100ms,open@3100ms",
            "--spi", "0=max6675@20=22,22.25@1100ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("MAX31855: -0.25 C (the chip -3.00 C), MAX6675: 22.00 C", Uart(run));
        Assert.Contains(run.Pins, change => change.Pin == 25 && change.State == "high");
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_touch_paint_asks_for_three_taps_and_prints_the_map_it_worked_out()
    {
        var (_, run) = await BuildAndRunAsync("pico-touch-paint", "pico", 2700,
            "--spi", "1=xpt2046@13,14=up,500/3600/400@650ms,up@850ms,3500/3610/400@1250ms,up@1450ms,3490/400/400@1850ms,up@2050ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("map: left 285, right 3715, top 3932, bottom 78, swapped False", Uart(run));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_displays_draw_on_the_Nokia_LCD_the_round_TFT_and_the_e_paper()
    {
        var pictures = Directory.CreateDirectory(Path.Combine(_scratch, "pictures")).FullName;
        string Picture(string name) => Path.Combine(pictures, name);

        var (_, run) = await BuildAndRunAsync("pico-displays", "pico", 8500, "--adc", "temp=27C",
            "--spi", $"0=pcd8544@17,20,21={Picture("lcd.png")}", "--spi", $"0=gc9a01@13,14,15={Picture("dial.png")}",
            "--spi", $"0=ssd1680-213@9,10,11,12={Picture("paper.png")}");

        Assert.True(run.ExitCode == 0, run.ToString());
        foreach (var name in new[] { "lcd.png", "dial.png", "paper.png" })
        {
            var png = File.ReadAllBytes(Picture(name));
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        }
    }

    // ---- pack C: serial and bus parts ----

    [SimulatorFact]
    [RunsLong]
    public async Task The_music_box_sets_the_TMC2209_plays_the_DFPlayers_track_and_steps_with_the_tune()
    {
        var (_, run) = await BuildAndRunAsync("pico-music-box", "pico-usb", 1700,
            "--serial", "1=dfplayer@boot", "--serial", "0=tmc2209", "--input", "15=high", "--input", "15=low@1200ms",
            "--input", "15=high@1260ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("run 398 mA, hold 184 mA, 16 microsteps", run.Output, StringComparison.Ordinal);
        Assert.Contains("USB: Ready: press the button", run.Output, StringComparison.Ordinal);
        Assert.Contains("plays track 1 (folder MP3) at volume 15", run.Output, StringComparison.Ordinal);
        Assert.Contains("USB: Done", run.Output, StringComparison.Ordinal);
        Assert.Contains(run.Pins, change => change.Pin == 2);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_Modbus_to_CAN_gateway_reads_the_meter_sends_its_frame_and_switches_the_relay()
    {
        var (_, run) = await BuildAndRunAsync("pico-modbus-can", "pico", 1000, "--uart-timing", "--serial", "1=modbus",
            "--spi", "0=mcp2515@17=8,500000", "--input", "15=high", "--input", "15=low@200ms", "--input", "15=high@260ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = Uart(run);
        Assert.Contains("555 0 100 sent", lines);
        Assert.Contains("Relay on", lines);
        Assert.Contains("std 291", run.Output, StringComparison.Ordinal);
        Assert.Contains(run.Pins, change => change.Pin == 6 && change.State == "low");
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_LoRa_button_asks_for_a_frequency_and_with_one_sends_a_packet_and_hears_it_back()
    {
        string[] options = ["--spi", "0=sx1276@17=868100000", "--input", "15=high", "--input", "15=low@200ms", "--input",
            "15=high@300ms"];

        // as it ships: no frequency, so it sends nothing until the reader gives it one
        var (_, shipped) = await BuildAndRunAsync("pico-lora-button", "pico", 700, options);
        Assert.True(shipped.ExitCode == 0, shipped.ToString());
        Assert.Equal(["Set the frequency in Program.cs to one you may use in your country (see README.md)"], Uart(shipped));
        Assert.DoesNotContain("sent ", shipped.Output, StringComparison.Ordinal);

        // with 868.1 MHz in Program.cs, as its README runs it
        var source = File.ReadAllText(Path.Combine(Repository.Examples, "pico-lora-button", "Program.cs"));
        Assert.Contains("var frequency = 0;", source, StringComparison.Ordinal);
        // (the project's implicit usings: System)
        var program = PicoBuild.Build("using System;\n" + source.Replace("var frequency = 0;", "var frequency = 868_100_000;", StringComparison.Ordinal),
            "PicoLoraButton", Path.Combine(_scratch, "lora-868"), PicoBuild.Pico, [PicoBuild.ComponentsAssembly]);
        var run = await Rp2040Simulator.RunAsync(program.Uf2, 700, options);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("sent 11 bytes in 41.216 ms", run.Output, StringComparison.Ordinal);
        var lines = Uart(run);
        Assert.Contains("Sent 1", lines);
        Assert.Contains("Packet 1, 11 bytes, -57 dBm, SNR 9 dB", lines);
    }

    // ---- pack D: sensors and an NFC reader ----

    [SimulatorFact]
    [RunsLong]
    public async Task The_air_quality_prints_its_four_sensors_warming_up_and_then_their_readings()
    {
        var (_, run) = await BuildAndRunAsync("pico-air-quality", "pico", 32000,
            "--i2c", "0:98=scd4x", "--i2c", "0:83=ens160@warm", "--i2c", "0:88=sgp30", "--serial", "1=pms5003");

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = Uart(run).Select(line => line.TrimEnd()).ToList();
        Assert.Equal("CO2 500 ppm 25.0 C 37 %  ENS160 2 120 ppb  SGP30 warms up  PMS5003 warms up", lines[0]);
        Assert.Equal("CO2 500 ppm 25.0 C 37 %  ENS160 2 120 ppb  SGP30 125 ppb  PM2.5 23 PM10 30 ug/m3", lines[^1]);

        // the CO2 sensor not there: left out
        var (_, three) = await BuildAndRunAsync("pico-air-quality", "pico", 12000,
            "--i2c", "0:83=ens160@warm", "--i2c", "0:88=sgp30", "--serial", "1=pms5003");
        Assert.True(three.ExitCode == 0, three.ToString());
        Assert.All(Uart(three), line => Assert.DoesNotContain("CO2 ", line, StringComparison.Ordinal));
        Assert.Contains(Uart(three), line => line.Contains("ENS160 2 120 ppb", StringComparison.Ordinal));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_light_and_heat_prints_the_light_the_UV_index_and_both_temperatures()
    {
        var (_, run) = await BuildAndRunAsync("pico-light-heat", "pico", 4500,
            "--i2c", "0:16=veml7700", "--i2c", "0:83=ltr390", "--i2c", "0:90=mlx90614");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["1659 lx  UV index 5.5  28.75 C, the sensor 24.37 C", "1659 lx  UV index 5.5  28.75 C, the sensor 24.37 C"],
            Uart(run).Select(line => line.TrimEnd()));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_NFC_reader_prints_the_tags_id_and_its_link_and_text()
    {
        var (_, run) = await BuildAndRunAsync("pico-nfc-reader", "pico", 1000, "--i2c", "0:36=pn532");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["04A1B2C3D4E5F6", "  link https://chipsharp.dev/a", "  text Hello"], Uart(run));
        Assert.Contains(run.Pins, change => change.Pin == 25 && change.State == "high");

        // no card: nothing printed
        var (_, none) = await BuildAndRunAsync("pico-nfc-reader", "pico", 1000, "--i2c", "0:36=pn532@none");
        Assert.True(none.ExitCode == 0, none.ToString());
        Assert.Empty(Uart(none));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_orientation_prints_the_heading_roll_and_pitch_and_the_calibration()
    {
        var (_, run) = await BuildAndRunAsync("pico-orientation", "pico", 2200, "--i2c", "0:40=bno055");

        Assert.True(run.ExitCode == 0, run.ToString());
        // a line each time round, the calibration growing to 3333 as the BNO055 calibrates itself; the LED lit then
        var lines = Uart(run).Select(line => line.TrimEnd()).ToList();
        Assert.Equal("heading 123.3 roll 1.5 pitch -2.0  calibrated 0300", lines[0]);
        Assert.Equal("heading 123.3 roll 1.5 pitch -2.0  calibrated 3333", lines[^1]);
        Assert.All(lines, line => Assert.StartsWith("heading 123.3 roll 1.5 pitch -2.0  calibrated ", line, StringComparison.Ordinal));
        Assert.Contains(run.Pins, change => change.Pin == 25 && change.State == "high");
    }

    // ---- pack E2: a TFT of 320x480 ----

    [SimulatorFact]
    [RunsLong]
    public async Task The_large_TFT_draws_the_chips_temperature_on_an_ST7796()
    {
        var screen = Path.Combine(Directory.CreateDirectory(Path.Combine(_scratch, "large-tft")).FullName, "screen.png");
        var (_, run) = await BuildAndRunAsync("pico-large-tft", "pico", 90000, "--adc", "temp=20C", "--adc", "temp=24C@20000ms",
            "--adc", "temp=31C@50000ms", "--spi", $"0=st7796@17,20,21={screen}");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("SPI0 ST7796 set up: MADCTL ", run.Output, StringComparison.Ordinal);
        Assert.Contains("SPI0 ST7796 on", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(": lost", run.Output, StringComparison.Ordinal);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], File.ReadAllBytes(screen)[..4]);
    }

    // ---- helpers ----

    private static List<string> Uart(SimulatorRun run) =>
        [.. Encoding.UTF8.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];

    /// <summary>Builds the example as its Program.cs says and runs it; returns what chipsharp build said it takes, and the run.</summary>
    private async Task<(string Report, SimulatorRun Run)> BuildAndRunAsync(string example, string target, int milliseconds,
        params string[] options)
    {
        var scratch = Path.Combine(_scratch, example + "-" + Guid.NewGuid().ToString("N")[..6]);
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, scratch);
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", Path.Combine(scratch, target));
        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".uf2", Path.GetFileName(lines[0]));

        return (lines[1], await Rp2040Simulator.RunAsync(lines[0], milliseconds, options));
    }
}
