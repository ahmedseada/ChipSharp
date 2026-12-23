using System.Globalization;
using System.Text;
using ChipSharp.Components;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Ethernet;
using ChipSharp.Tests.Stm32h743;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The WeAct MiniSTM32H743's examples (examples/h743-*), built as their READMEs say and run in Renode's STM32H743
/// (<see cref="RenodeMachine.H743"/>) with what their circuit gives them (the key K1 pressed, commands typed, a button on
/// PB12): the board's LED and the other pins as the GPIO's registers drive them, what USART1 (the console) sends, and the
/// bytes SPI4 sends the board's LCD, which the tests turn back into the panel's memory. The flash example runs with
/// nothing on SPI1 (Renode has no W25Q64), which answers its JEDEC ID with 0s: it says so and ends; the LCD clock with
/// nothing on I2C1, which answers its address with a NACK: it says so and ends. The knob's run gives PA0 its voltages
/// (ADC1's SetVoltage) and watches TIM3's pulses on PB0; the boot count runs across resets of the core, its count kept by
/// the H7's flash controller. And the NUCLEO-H743ZI2's blink, on the Nucleo's machine
/// (<see cref="Stm32h743EthernetTests.Nucleo"/>).
/// </summary>
public sealed class H743RenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 67, Key = 45, Button = 28;

    // the LCD: SPI4 is bus 1; its chip select PE11, D/C PE13, backlight PE10, SCK PE12, MOSI PE14
    private const int LcdBus = 1, LcdCs = 75, LcdDc = 77, Backlight = 74, LcdSck = 76, LcdMosi = 78;
    private const TftPanel Panel = TftPanel.St7735MiniPlugin;
    private const int Rotation = 1, Width = 160, Height = 80;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>PE3 made an output (low: dark), toggled at once (lit), then the other way every 500 ms.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_blink_toggles_the_LED_every_half_second()
    {
        var run = await RunAsync("h743-blink", 2600);

        var levels = Levels(run, Led);
        Assert.True(levels.Count >= 6, run.ToString());
        Assert.Equal(["low", "high"], levels.Take(2).Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds - levels[0].Milliseconds, 0, 0.01);
        for (var i = 2; i < levels.Count; i++)
        {
            Assert.InRange(levels[i].Milliseconds - levels[i - 1].Milliseconds, 499.99, 500.1);
        }
    }

    /// <summary>Each press of K1 (PC13 driven high, low in between: its pull-down) toggles the LED through the pin event.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_key_toggles_the_LED_through_the_pin_event()
    {
        var run = await RunAsync("h743-button", 100, inputs:
        [
            new(Key, true, 20), new(Key, false, 30), new(Key, true, 50), new(Key, false, 60),
        ]);

        Assert.Contains(run.Pins, pin => pin.Pin == Key && pin.State == "input pull-down");
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], levels.Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds, 20, 20.05);
        Assert.InRange(levels[2].Milliseconds, 50, 50.05);
    }

    /// <summary>The timer event toggles the LED every 500 ms; Main prints the uptime once a second.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_from_the_timer_event_while_Main_prints_the_uptime()
    {
        var run = await RunAsync("h743-timer-blink", 3100);

        var lines = Lines(run);
        Assert.Equal("ChipSharp on a WeAct H743: the LED blinks from the timer event", lines[0]);
        Assert.Equal("uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles", lines[1]);
        Assert.Equal("uptime 2 s (Stopwatch), 2 s (DateTime), 4 toggles", lines[2]);
        Assert.Equal("uptime 3 s (Stopwatch), 3 s (DateTime), 6 toggles", lines[3]);
        Assert.Contains(run.Events, e => e.Kind == "baud" && e.Number == 0 && e.Value == "115207");
        var levels = Levels(run, Led);
        Assert.True(levels.Count >= 6, run.ToString());
        for (var i = 2; i < levels.Count; i++)
        {
            Assert.InRange(levels[i].Milliseconds - levels[i - 1].Milliseconds, 499.98, 500.02);
        }
    }

    /// <summary>The prompt runs each command typed, and the timer blinks the LED meanwhile.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_serial_prompt_runs_the_commands_typed()
    {
        static RenodeSend Typed(string text, double at) => new(0, Encoding.ASCII.GetBytes(text), at);
        var run = await RunAsync("h743-serial", 1000, sends:
        [
            Typed("on\n", 100), Typed("blink 200\n", 200), Typed("status\n", 500), Typed("off\n", 600),
            Typed("hello world\n", 700), Typed("status\n", 800),
        ]);

        Assert.Equal(
            "ChipSharp on a WeAct H743. Commands: on, off, blink <ms>, status\r\n" +
            "> LED on\r\n" +
            "> LED blinking every 200 ms\r\n" +
            "> LED blinking, 3 commands\r\n" +
            "> LED off\r\n" +
            "> you said: hello world\r\n" +
            "> LED off, 6 commands\r\n" +
            "> ",
            run.Text());
        // the LED (PE3) low (dark) from the start; "on", whose last byte comes 0.26 ms after 100 ms at 115200 baud, lights
        // it; "blink 200", its last byte 0.87 ms after 200 ms, toggles it 200 ms later, while the prompt sleeps in
        // Console.ReadLine; "off" stops the timer before its next toggle and leaves it low
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], levels.Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds, 100.2, 100.35);
        Assert.InRange(levels[2].Milliseconds, 400.8, 401);
    }

    /// <summary>The classes' traffic light: its turns from records, classes, an iterator and a List on the heap, the button cutting a green short.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_classes_traffic_light_runs_its_turns_from_the_heap()
    {
        var run = await RunAsync("h743-classes", 9500, inputs: [new(Button, false, 2500), new(Button, true, 2700)]);

        Assert.Equal(
        [
            "turn 1   signal: green 4", "turn 1   signal: green 3", "turn 1   signal: green 2", "turn 1 : green cut short",
            "turn 1   signal: yellow 1", "turn 1   signal: red 2", "turn 1   signal: red 1", "turn 2   signal: green 4",
        ], Lines(run).Take(8));
        // lane 1's green (PB15) on with its turn, off when the button cut it at 2.5 s (its 10 ms polls)
        var green = Levels(run, 31);
        Assert.Equal(["low", "high", "low"], green.Take(3).Select(level => level.State));
        Assert.InRange(green[2].Milliseconds, 2500, 2511);
        Assert.Contains(run.Pins, pin => pin.Pin == Button && pin.State == "input pull-up");
    }

    /// <summary>
    /// The LCD example: the backlight on (PE10 low), SPI4 on PE12 and PE14, and its bytes, read back by D/C into commands
    /// and the panel's memory: the ST7735's set-up (SWRESET, 150 ms, SLPOUT, 500 ms, the rest), MADCTL for landscape and
    /// INVON; the screen filled black; then the text, the bar, the line and the seconds' count, redrawn once a second.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_LCD_shows_the_text_the_shapes_and_the_seconds_on_SPI4()
    {
        var run = await RunAsync("h743-lcd", 2100);

        Assert.Equal("low", run.Pins.Last(pin => pin.Pin == Backlight).State);
        Assert.Equal("alternate", run.Pins.Last(pin => pin.Pin == LcdSck).State);
        Assert.Equal("alternate", run.Pins.Last(pin => pin.Pin == LcdMosi).State);
        Assert.DoesNotContain(run.Events, e => e.Kind == "spi" && e.Number != LcdBus);

        var commands = Commands(run, LcdBus);
        var setup = SetUp();
        Assert.Equal(setup.Select(Text), commands.Take(setup.Count).Select(command => Text((command.Command, command.Data))));
        // SWRESET's 150 ms and SLPOUT's 500 ms
        Assert.InRange(commands[1].Milliseconds - commands[0].Milliseconds, 150, 150.05);
        Assert.InRange(commands[2].Milliseconds - commands[1].Milliseconds, 500, 500.05);

        // the fill: the whole screen's window, 160 x 80 pixels of black
        var window = new byte[Tft.WindowLength];
        Tft.Window(0, 0, Width - 1, Height - 1, Panel, Rotation, window);
        var fill = commands.Skip(setup.Count).Take(3).ToList();
        Assert.Equal([Text((0x2A, [.. window[1..5]])), Text((0x2B, [.. window[6..10]]))], fill.Take(2).Select(c => Text((c.Command, c.Data))));
        Assert.Equal(0x2C, fill[2].Command);
        Assert.Equal(2 * Width * Height, fill[2].Data.Count);
        Assert.All(fill[2].Data, value => Assert.Equal(0, value));

        // what the panel shows a second in (the count at 0) and at the end (at 1)
        var first = Frame(commands, 1500);
        Assert.True(ShowsText(first, 4, 4, "ChipSharp", Tft.White, Tft.Black, 2), "ChipSharp");
        Assert.True(ShowsText(first, 4, 32, "STM32H743 400 MHz", Tft.Green, Tft.Black, 1), "STM32H743 400 MHz");
        Assert.True(ShowsText(first, 4, 48, "up", Tft.White, Tft.Black, 1), "up");
        Assert.True(ShowsText(first, 22, 48, "0", Tft.White, Tft.Black, 1), "0");
        Assert.True(ShowsText(first, 70, 48, "s", Tft.White, Tft.Black, 1), "s");
        Assert.Equal((Tft.Blue, Tft.Blue, Tft.Black), (first[24, 4], first[25, 155], first[26, 4]));
        Assert.Equal((Tft.Red, Tft.Red), (first[76, 4], first[44, 155]));
        var last = Frame(commands, double.MaxValue);
        Assert.True(ShowsText(last, 22, 48, "1", Tft.White, Tft.Black, 1), "1");

        // the count's cell (x 22, y 48) drawn once a second: the loop's delay, and the 0.2 ms its drawing takes (the
        // core's work for its 400-odd bytes: Renode's SPI takes no time of its own)
        var counts = Windows(commands, 22, 48).Select(command => command.Milliseconds).ToList();
        Assert.Equal(2, counts.Count);
        Assert.InRange(counts[1] - counts[0], 1000, 1000.5);
    }

    /// <summary>The flash example with no W25Q on SPI1: its JEDEC ID reads 0 (Renode's SPI, nothing on it), it says so and ends.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_flash_example_says_when_no_W25Q_answers_on_SPI1()
    {
        var run = await RunAsync("h743-flash", 200);

        Assert.Equal("No W25Q answers on SPI1 (PB3, PD7, PB4, /CS PD6)\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
        // Release Power-down, then Read JEDEC ID and its three bytes, on SPI1 alone, each with /CS (PD6) low around it
        Assert.Equal(["ab", "9f", "00", "00", "00"], run.Events.Where(e => e.Kind == "spi").Select(e => e.Value));
        Assert.All(run.Events.Where(e => e.Kind == "spi"), e => Assert.Equal(0, e.Number));
        Assert.Equal(["low", "high", "low", "high", "low", "high"], Levels(run, 54).Select(level => level.State));
        Assert.All(new[] { 19, 55, 20 }, pin => Assert.Equal("alternate", run.Pins.Last(p => p.Pin == pin).State));
    }

    /// <summary>
    /// The knob on PA0 (ADC1's INP16) given 0 V, then 1.65 V from 100 ms and 3.3 V from 300 ms: the console says each
    /// reading and the LED's share; PB0 (TIM3's PWM) low at 0 V, 1000 pulses a second of 500 us each at 1.65 V, and held
    /// high from 300 ms on.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_knob_on_PA0_sets_PB0s_pulse_and_says_each_reading()
    {
        const int Knob = 0, Pwm = 16;
        var run = await RunAsync("h743-adc-pwm", 400, voltages: [new(Knob, 0, 0), new(Knob, 1.65, 100), new(Knob, 3.3, 300)]);

        Assert.Equal("knob 0.000 V, LED 0%\r\nknob 1.650 V, LED 50%\r\nknob 3.299 V, LED 100%\r\n", run.Text());
        Assert.Equal("input analog", run.Pins.Last(pin => pin.Pin == Knob).State);
        Assert.Equal("alternate", run.Pins.Last(pin => pin.Pin == Pwm).State);
        var edges = run.Events.Where(e => e.Kind == "edge" && e.Number == Pwm).ToList();
        Assert.True(edges.Count > 100, run.ToString());
        Assert.InRange(edges[0].Milliseconds, 100, 101); // none at 0 V
        Assert.Equal(("1", true), (edges[^1].Value, edges[^1].Milliseconds is > 300 and < 301)); // held high from 3.3 V on
        var periods = RenodeChipSimulator.Periods(run).Where(period => period.Pin == Pwm).ToList();
        Assert.True(periods.Count > 0, run.ToString());
        Assert.All(periods, period => Assert.InRange(period.Hertz, 999.9, 1000.1));
        Assert.All(periods, period => Assert.InRange(period.HighMicroseconds, 499.9, 500.1));
    }

    /// <summary>The LCD clock with nothing on I2C1: its address byte to the LCD's 39 is not acknowledged, and it says so and ends.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_LCD_clock_says_when_no_LCD_answers_on_its_bus()
    {
        var run = await RunAsync("h743-lcd-clock", 300);

        Assert.Equal("No LCD answers at address 39: check its wiring.\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
    }

    /// <summary>
    /// The boot count, the core reset at 200 and 400 ms as the board's reset button does it: each start reads the count
    /// kept in the flash's storage area (Renode's H7 flash controller erases its sectors and writes its flash words), adds
    /// one, keeps it there again and says it, then ends: boot 1, boot 2, boot 3, each start setting the console up again.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_storage_example_counts_its_starts_in_the_flash_across_resets()
    {
        var run = await RunAsync("h743-storage", 600, resets: [200, 400]);

        Assert.Equal("boot 1\r\nboot 2\r\nboot 3\r\n", run.Text());
        Assert.Equal([200.0, 400.0], run.Events.Where(e => e.Kind == "reset").Select(e => Math.Round(e.Milliseconds, 3)));
        Assert.Equal(3, run.Events.Count(e => e.Kind == "baud" && e.Value == "115207"));
        Assert.Equal(RenodeStop.Finished, run.Stop);
    }

    /// <summary>
    /// The NUCLEO-H743ZI2's blink on the Nucleo's machine (the WeAct's with the ST-LINK's 8 MHz clock): LD1 (PB0) made an
    /// output (low), toggled at once (lit), then the other way every 500 ms; LD2 (PE1) and LD3 (PB14) never driven.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_Nucleos_blink_toggles_LD1_every_half_second()
    {
        const int Ld1 = 16, Ld2 = 65, Ld3 = 30;
        var run = await RunAsync("nucleo-h743zi2-blink", 2600, machine: Stm32h743EthernetTests.Nucleo);

        var levels = Levels(run, Ld1);
        Assert.True(levels.Count >= 6, run.ToString());
        Assert.Equal(["low", "high", "low"], levels.Take(3).Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds - levels[0].Milliseconds, 0, 0.01);
        for (var i = 2; i < levels.Count; i++)
        {
            Assert.InRange(levels[i].Milliseconds - levels[i - 1].Milliseconds, 499.99, 500.1);
        }

        Assert.Empty(Levels(run, Ld2));
        Assert.Empty(Levels(run, Ld3));
    }

    private async Task<RenodeResult> RunAsync(string example, double milliseconds, IReadOnlyList<RenodeInput>? inputs = null,
        IReadOnlyList<RenodeSend>? sends = null, IReadOnlyList<RenodeVoltage>? voltages = null, IReadOnlyList<double>? resets = null,
        RenodeMachine? machine = null)
    {
        var built = await H743ExampleTests.BuildAsync(example, _scratch);
        output.WriteLine(built.ToString());
        var run = await RenodeRun.RunAsync(new RenodeOptions(machine ?? RenodeMachine.H743, built.Elf, milliseconds)
        {
            Inputs = inputs ?? [],
            Sends = sends ?? [],
            Voltages = voltages ?? [],
            Resets = resets ?? [],
        }, Path.Combine(_scratch, example, "renode"));
        output.WriteLine(run.ToString());
        return run;
    }

    /// <summary>The levels <paramref name="pin"/> was driven to, each change once.</summary>
    private static List<(double Milliseconds, string State)> Levels(RenodeResult run, int pin)
    {
        var levels = new List<(double Milliseconds, string State)>();
        foreach (var (ms, _, state) in run.Pins.Where(p => p.Pin == pin && p.State is "low" or "high"))
        {
            if (levels.Count == 0 || levels[^1].State != state)
            {
                levels.Add((ms, state));
            }
        }

        return levels;
    }

    private static List<string> Lines(RenodeResult run) =>
        [.. run.Text().Split("\r\n", StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>
    /// The bytes SPI bus <paramref name="bus"/> sent, as the LCD takes them: a byte with D/C (PE13) low starts a command,
    /// those with it high are its parameters or pixels; each command with the time it came.
    /// </summary>
    private static List<(double Milliseconds, byte Command, List<byte> Data)> Commands(RenodeResult run, int bus)
    {
        var commands = new List<(double Milliseconds, byte Command, List<byte> Data)>();
        var data = false;
        foreach (var e in run.Events)
        {
            if (e.Kind == "pin" && e.Number == LcdDc)
            {
                data = e.Value == "high";
            }
            else if (e.Kind == "spi" && e.Number == bus)
            {
                var value = byte.Parse(e.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (!data || commands.Count == 0)
                {
                    commands.Add((e.Milliseconds, value, []));
                }
                else
                {
                    commands[^1].Data.Add(value);
                }
            }
        }

        return commands;
    }

    /// <summary>What Tft.Open sends the panel: its InitTable's commands and parameters, MADCTL for the rotation, INVON.</summary>
    private static List<(byte Command, List<byte> Data)> SetUp()
    {
        var table = Tft.InitTable(Panel);
        var commands = new List<(byte Command, List<byte> Data)>();
        for (var at = 0; at + 1 < table.Length;)
        {
            var count = table[at + 1] & 0x7F;
            commands.Add((table[at], [.. table.Slice(at + 2, count)]));
            at += 2 + count + ((table[at + 1] & 0x80) != 0 ? 1 : 0);
        }

        commands.Add((0x36, [Tft.MemoryAccessFor(Panel, Rotation)]));
        commands.Add((0x21, []));
        return commands;
    }

    private static string Text((byte Command, List<byte> Data) command) =>
        $"{command.Command:x2}: {string.Join(' ', command.Data.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)))}";

    /// <summary>The panel's offsets in its memory for the rotation: where CASET's and RASET's 0 is.</summary>
    private static (int X, int Y) Offsets()
    {
        var window = new byte[Tft.WindowLength];
        Tft.Window(0, 0, 0, 0, Panel, Rotation, window);
        return ((window[1] << 8) | window[2], (window[6] << 8) | window[7]);
    }

    /// <summary>
    /// The panel's memory as the commands sent before <paramref name="before"/> left it, by the screen's rows and columns:
    /// each RAMWR's pixels (RGB565, high byte first) fill the window CASET and RASET set, row by row.
    /// </summary>
    private static ushort[,] Frame(List<(double Milliseconds, byte Command, List<byte> Data)> commands, double before)
    {
        var (dx, dy) = Offsets();
        var frame = new ushort[Height, Width];
        int x0 = 0, x1 = 0, y0 = 0, y1 = 0;
        foreach (var (ms, command, data) in commands.Where(c => c.Milliseconds < before))
        {
            if (command == 0x2A)
            {
                (x0, x1) = (((data[0] << 8) | data[1]) - dx, ((data[2] << 8) | data[3]) - dx);
            }
            else if (command == 0x2B)
            {
                (y0, y1) = (((data[0] << 8) | data[1]) - dy, ((data[2] << 8) | data[3]) - dy);
            }
            else if (command == 0x2C)
            {
                var across = x1 - x0 + 1;
                for (var i = 0; i + 1 < data.Count && i / 2 < across * (y1 - y0 + 1); i += 2)
                {
                    frame[y0 + (i / 2 / across), x0 + (i / 2 % across)] = (ushort)((data[i] << 8) | data[i + 1]);
                }
            }
        }

        return frame;
    }

    /// <summary>The RAMWRs whose window starts at <paramref name="x"/>, <paramref name="y"/> (the screen's).</summary>
    private static IEnumerable<(double Milliseconds, byte Command, List<byte> Data)> Windows(
        List<(double Milliseconds, byte Command, List<byte> Data)> commands, int x, int y)
    {
        var (dx, dy) = Offsets();
        for (var i = 2; i < commands.Count; i++)
        {
            if (commands[i].Command == 0x2C && commands[i - 2].Command == 0x2A && commands[i - 1].Command == 0x2B
                && ((commands[i - 2].Data[0] << 8) | commands[i - 2].Data[1]) - dx == x
                && ((commands[i - 1].Data[0] << 8) | commands[i - 1].Data[1]) - dy == y)
            {
                yield return commands[i];
            }
        }
    }

    /// <summary>Whether <paramref name="frame"/> shows <paramref name="text"/> at <paramref name="x"/>, <paramref name="y"/> as Tft.Write draws it.</summary>
    private static bool ShowsText(ushort[,] frame, int x, int y, string text, ushort color, ushort background, int scale)
    {
        var row = new byte[2 * Font5x7.Advance * scale];
        for (var i = 0; i < text.Length; i++)
        {
            for (var line = 0; line < 8 * scale; line++)
            {
                Tft.TextRow(text[i], line / scale, scale, color, background, row);
                for (var column = 0; column < Font5x7.Advance * scale; column++)
                {
                    if (frame[y + line, x + (i * Font5x7.Advance * scale) + column] != ((row[2 * column] << 8) | row[(2 * column) + 1]))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }
}
