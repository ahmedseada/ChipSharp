using System.Buffers.Binary;
using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The RP2350-Zero's examples (examples/rp2350zero-*), built as their READMEs say and run in rp2350js
/// (tools/rp2350-sim), which boots them through Raspberry Pi's own RP2350 bootrom, with what their circuit gives them (a
/// button pressed, commands typed, a voltage on the knob, the simulators' devices on the buses): the pins, what UART0
/// (the console) sends, the PWM pulses, the buses' transfers and the LCD's rows. And the boot itself: an image without
/// the IMAGE_DEF is one the bootrom does not start.
/// </summary>
public sealed class Rp2350SimulatorTests : IDisposable
{
    private const int Led = 15, Button = 14;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The bootrom finds the IMAGE_DEF after the vector table and enters the image; without it, it does not.</summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_bootrom_starts_the_image_through_its_IMAGE_DEF_and_not_without_one()
    {
        var uf2 = await BuildAsync("rp2350zero-blink");
        var run = await Rp2350Simulator.RunAsync(uf2, 1200);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("booted: the bootrom entered the image at 0x1000", run.Output, StringComparison.Ordinal);
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low", "high"], levels.Select(level => level.State));
        Assert.InRange(levels[2].Milliseconds - levels[1].Milliseconds, 499.99, 500.01);
        Assert.InRange(levels[3].Milliseconds - levels[2].Milliseconds, 499.99, 500.01);

        // the same image with the IMAGE_DEF's start marker gone (0x10000110: the second block, 0x10 into its payload)
        var bytes = await File.ReadAllBytesAsync(uf2);
        Assert.Equal(0xffffded3u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(512 + 32 + 0x10)));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(512 + 32 + 0x10), 0);
        var broken = Path.Combine(_scratch, "NoImageDef.uf2");
        await File.WriteAllBytesAsync(broken, bytes);

        var refused = await Rp2350Simulator.RunAsync(broken, 50);

        Assert.True(refused.ExitCode == 1, refused.ToString());
        Assert.DoesNotContain("booted:", refused.Output, StringComparison.Ordinal);
        Assert.Contains("the bootrom did not start the image", refused.Stopped, StringComparison.Ordinal);
        Assert.Empty(Levels(refused, Led));
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_button_toggles_the_LED_through_the_pin_event()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-button"), 100,
            "--input", $"{Button}=low@20ms", "--input", $"{Button}=high@30ms", "--input", $"{Button}=low@50ms",
            "--input", $"{Button}=high@60ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], levels.Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds, 20, 20.01);
        Assert.InRange(levels[2].Milliseconds, 50, 50.01);
        Assert.Contains(run.Pins, change => change.Pin == Button && change.State == "input pull-up");
    }

    /// <summary>The timer event toggles the LED every 500 ms while Main spins in its empty loop.</summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_the_LED_from_the_timer_event()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-timer-blink"), 1100);

        Assert.True(run.ExitCode == 0, run.ToString());
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], levels.Select(level => level.State));
        // 500 ms from Timing.EveryMilliseconds, right after the pin is made an output, then every 500 ms
        Assert.InRange(levels[1].Milliseconds - levels[0].Milliseconds, 499.99, 500.01);
        Assert.InRange(levels[2].Milliseconds - levels[1].Milliseconds, 499.99, 500.01);
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_command_prompt_switches_the_LED_and_answers_each_line()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-uart-echo"), 400,
            "--send", @"0=led on\r@50ms", "--send", @"0=status\r\n@100ms", "--send", @"0=hello, Zero\n@150ms",
            "--send", @"0=led off\r@200ms", "--send", @"0=status\n@250ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            [
                "ChipSharp on an RP2350-Zero. Commands: led on, led off, status", "> LED on", "> LED on, 2 commands",
                "> you said: hello, Zero", "> LED off", "> LED off, 5 commands",
            ],
            Uart0Lines(run).Take(6));
        var led = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], led.Select(level => level.State));
        Assert.InRange(led[1].Milliseconds, 50, 51); // "led on\r" takes 7 bytes' time, 0.6 ms
        Assert.InRange(led[2].Milliseconds, 200, 201);
        Assert.Contains("UART0 baud 115207", run.Output, StringComparison.Ordinal); // 150 MHz / (16 * 81.375)
    }

    /// <summary>The knob's voltage sets the LED's duty (PWM at 1 kHz) and goes to the console; doubles on the way.</summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_knob_sets_the_LEDs_brightness_and_its_voltage_goes_to_the_console()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-adc-pwm"), 400,
            "--adc", "26=0V", "--adc", "26=1.65V@100ms", "--adc", "26=1.7V@200ms", "--adc", "26=3.3V@300ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["knob 0.000 V, LED 0%", "knob 1.650 V, LED 50%", "knob 3.299 V, LED 100%"], Uart0Lines(run));
        Assert.Contains("GPIO15 PWM steady low", run.Output, StringComparison.Ordinal);
        Assert.Contains("GPIO15 PWM 1000.00 Hz, duty 50.01% (500.12 us high)", run.Output, StringComparison.Ordinal);
        Assert.Contains("GPIO15 PWM 1000.00 Hz, duty 51.53% (515.27 us high)", run.Output, StringComparison.Ordinal);
        Assert.Contains("GPIO15 PWM steady high", run.Output, StringComparison.Ordinal);
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_servo_gets_50_Hz_pulses_of_1_ms_at_0_degrees_and_longer_as_it_turns()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-servo"), 120);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("servo at 0 degrees", Uart0Lines(run)[0]);
        Assert.Contains("GPIO14 PWM 50.00 Hz, duty 5.00% (999.93 us high)", run.Output, StringComparison.Ordinal);
        Assert.Contains("GPIO14 PWM 50.00 Hz, duty 5.14% (1027.12 us high)", run.Output, StringComparison.Ordinal);
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_LCD_shows_the_title_and_the_count_over_I2C1()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-i2c-lcd1602"), 1200,
            "--i2c", "1:0x27=lcd1602");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("I2C1 100000 Hz", run.Output, StringComparison.Ordinal);
        Assert.Contains("LCD 0x27: |Hello, ChipSharp|", run.Output, StringComparison.Ordinal);
        Assert.Contains("LCD 0x27: |count 1         |", run.Output, StringComparison.Ordinal);
        Assert.Contains(run.Pins, change => change.Pin == 26 && change.State == "input pull-up");
        Assert.Contains(run.Pins, change => change.Pin == 27 && change.State == "input pull-up");
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_clock_starts_from_the_DS1307_and_shows_the_time_on_the_LCD()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-clock"), 2500,
            "--i2c", "1:0x27=lcd1602", "--i2c", "1:0x68=ds1307@2026-11-27T18:00:00");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["The time from the DS1307: 2026-11-27 18:00:00"], Uart0Lines(run));
        Assert.Contains("LCD 0x27: |Fri 27 Nov 2026 |", run.Output, StringComparison.Ordinal);
        Assert.Contains("LCD 0x27: |18:00:00        |", run.Output, StringComparison.Ordinal);
        Assert.Contains("LCD 0x27: |18:00:02        |", run.Output, StringComparison.Ordinal);
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_MPU_6050_example_reads_who_it_is_then_its_measurements_twice_a_second()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-i2c-mpu6050"), 1200,
            "--i2c", "0:0x68=mpu6050");

        Assert.True(run.ExitCode == 0, run.ToString());
        const string Measured = "acceleration (mg): x 500, y -250, z 1000; rotation (degrees/s): x 10.0, y -5.0, z 0.0; " +
            "temperature 24.00 C\r\n";
        Assert.Equal("MPU-6050 at address 104, WHO_AM_I 104\r\n" + Measured + Measured + Measured,
            Encoding.UTF8.GetString(run.Uart0));
        Assert.Contains("I2C0 0x68 write 75, read 68", run.Output, StringComparison.Ordinal);
        Assert.Contains("I2C0 400000 Hz", run.Output, StringComparison.Ordinal);
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_seven_segment_display_counts_a_digit_a_second()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-seven-segment"), 2100);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["digit 0", "digit 1", "digit 2"], Uart0Lines(run));
        // A (GPIO 2) lit for 0, dark for 1, lit for 2; G (GPIO 8) dark until 2
        var a = Levels(run, 2);
        Assert.Equal(["low", "high", "low", "high"], a.Select(level => level.State));
        Assert.InRange(a[2].Milliseconds, 1000, 1001);
        var g = Levels(run, 8);
        Assert.Equal(["low", "high"], g.Select(level => level.State));
        Assert.InRange(g[1].Milliseconds, 2000, 2001);
    }

    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_shift_register_shows_each_digit_through_SPI1()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-spi-shift-register"), 1200,
            "--spi", "1=74hc595@9");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["digit 0", "digit 1", "digit 2"], Uart0Lines(run));
        Assert.Contains("SPI1 mode 0, 1000000 Hz", run.Output, StringComparison.Ordinal);
        Assert.Contains("SPI1 74HC595 Q5 high", run.Output, StringComparison.Ordinal); // 0: A-F
        Assert.Contains("SPI1 74HC595 Q0 low", run.Output, StringComparison.Ordinal);  // 1: B and C
    }

    /// <summary>With no card on SPI1, the logger says why and blinks the LED fast, for good.</summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_SD_logger_says_there_is_no_card_and_blinks_fast()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-sd-log"), 1500);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("No SD card to log on: NoCard\r\n", Encoding.ASCII.GetString(run.Uart0));
        Assert.Contains("SPI1 mode 0, 398936 Hz", run.Output, StringComparison.Ordinal);
        var led = Levels(run, Led);
        Assert.True(led.Count >= 5, run.ToString());
        Assert.InRange(led[2].Milliseconds - led[1].Milliseconds, 99.9, 100.1);
    }

    /// <summary>
    /// The boot count in Settings (pico-storage's C#), run twice on one flash kept in a file, as its README runs it: boot 1,
    /// then boot 2, each run booted by the bootrom.
    /// </summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_storage_example_counts_the_start_ups_in_the_flash_from_one_run_to_the_next()
    {
        var uf2 = await BuildAsync("rp2350zero-storage");
        var flash = Path.Combine(_scratch, "flash.bin");

        var first = await Rp2350Simulator.RunAsync(uf2, 300, "--flash-file", flash);
        var second = await Rp2350Simulator.RunAsync(uf2, 300, "--flash-file", flash);

        Assert.True(first.ExitCode == 0, first.ToString());
        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.Contains("booted: the bootrom entered the image", second.Output, StringComparison.Ordinal);
        Assert.Equal("boot 1\r\n", Encoding.ASCII.GetString(first.Uart0));
        Assert.Equal("boot 2\r\n", Encoding.ASCII.GetString(second.Uart0));
    }

    /// <summary>Both traffic lights print the same steps, and the button cuts lane 1's green short.</summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task Both_traffic_lights_print_the_same_steps_and_the_button_cuts_the_green_short()
    {
        string[] button = ["--input", "26=low@2500ms", "--input", "26=high@2700ms"];
        var plain = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-traffic-light"), 9000, button);
        var m3 = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-traffic-light-m3"), 9000, button);

        Assert.True(plain.ExitCode == 0, plain.ToString());
        Assert.True(m3.ExitCode == 0, m3.ToString());
        Assert.Equal(
            [
                "road : 1", "    green 4", "    green 3", "    green 2", "lane : 1 interrupted, move to lane 2", "    yellow 1",
                "    red 2", "    red 1", "road : 2", "    green 4", "    green 3", "    green 2",
            ],
            Uart0Lines(plain));
        Assert.Equal(Uart0Lines(plain), Uart0Lines(m3));
        Assert.Equal("high", Levels(plain, 17)[^1].State); // lane 1's red, on the pads underneath
    }

    /// <summary>
    /// The board's own LED, the WS2812 on GPIO 16, cycles its six colours through PIO: rp2350js's PIO drives the pin, and
    /// the simulator's WS2812 decodes its pulses, each within the WS2812B-V5's and the SK6812's times.
    /// </summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_boards_own_LED_cycles_its_colours_through_PIO_on_GPIO_16()
    {
        var run = await Rp2350Simulator.RunAsync(await BuildAsync("rp2350zero-rgb-led"), 3200, "--pin", "16=ws2812");

        Assert.True(run.ExitCode == 0, run.ToString());
        // red, yellow, green, cyan, blue, magenta and red again, at an eighth: 255 shows as 32, 0x20
        Assert.Equal(["200000", "202000", "002000", "002020", "000020", "200020", "200000"],
            Ws2812PinSimulatorTests.Frames(run, 16).Select(frame => frame["WS2812 GPIO16 ".Length..]));
        var times = Ws2812PinSimulatorTests.FrameTimes(run, 16);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, 500.2, 501));
        // the RP2350's 320 and 640 ns of a 1280 ns bit
        Assert.Equal("WS2812 GPIO16 bits: 0 is 320/960 ns, 1 is 640/640 ns", Ws2812PinSimulatorTests.After(run, "WS2812 GPIO16 bits")[0]);
        Assert.DoesNotContain(" wants ", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(run.Pins, pin => pin.Pin == 16 && pin.State is "low" or "high"); // the edges are the chain's
    }

    private async Task<string> BuildAsync(string example) => (await Rp2350ExampleTests.BuildAsync(example, _scratch)).Uf2;

    private static List<PinChange> Levels(SimulatorRun run, int pin)
    {
        var levels = new List<PinChange>();
        foreach (var change in run.Pins.Where(p => p.Pin == pin && p.State is "low" or "high"))
        {
            if (levels.Count == 0 || levels[^1].State != change.State)
            {
                levels.Add(change);
            }
        }

        return levels;
    }

    private static string[] Uart0Lines(SimulatorRun run) =>
        Encoding.UTF8.GetString(run.Uart0).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
}
