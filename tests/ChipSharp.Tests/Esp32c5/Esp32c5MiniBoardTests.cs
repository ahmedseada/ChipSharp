using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Image.Esp;
using ChipSharp.Setup;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// The ESP32-C5 Mini (<c>esp32c5-mini</c>; not yet tried on a real board): the ESP32-C5HF4 on NiceMCU's small board, the
/// chip's file with 4 MB of flash, one USB-C port (the chip's own USB Serial/JTAG, so no driver), the red LED on GPIO 23
/// (lit when low) and BOOT on GPIO 28. What <c>chipsharp check</c> leaves a program there (GPIO 0-12 and 15, the
/// headers', and 23 and 28) and refuses (USB, the pins the board does not bring out), the image's flash size, esptool's
/// settings, and a program that blinks the board's LED, built for it and run in chipsim's esp32c5.
/// </summary>
public sealed class Esp32c5MiniBoardTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static TargetDescription Board => Shipped.Load("esp32c5-mini");

    [Fact]
    public void The_board_is_the_chip_with_4_MB_of_flash_one_USB_port_its_LED_on_GPIO_23_and_BOOT_on_GPIO_28()
    {
        var board = Board;
        var tools = TargetTools.Read(board);

        Assert.Equal(["esp32c5-mini", "esp32c5", "riscv32"], board.InheritanceChain);
        Assert.Equal(("esp", "esp-rom", "4MB", "48000000"),
            (board.Image, board.Flasher, board.Setting("esp.flashSize"), board.Setting("clockHz")));
        Assert.Equal(("23", "28"), (board.Pins["LED"], board.Pins["BOOT"]));
        // ChipSharp's own client of the ROM loader needs no tool; esptool is the fallback (--with-fallback, --flasher esptool)
        Assert.Empty(tools.Flash);
        Assert.Equal(["esptool"], tools.Fallback);
        Assert.Empty(tools.Drivers);
        // esptool as for every ESP32-C5: its chip, and the image at 0x2000, where the ROM looks for it
        Assert.Equal(new EsptoolSettings("esp32c5", "0x2000", 460800), EsptoolSettings.Read(board));
    }

    [Fact]
    public void The_header_pins_the_LED_and_BOOT_are_allowed()
    {
        var assembly = CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            Pin.Output(23);
            Pin.Input(28, Pull.Up);
            Pin.Input(15, Pull.Up);
            Pin.Input(0, Pull.Down);
            Pin.Output(7);
            Adc.Input(1);
            Adc.Input(6);
            Pwm.Output(10, 50);
            I2c.Open(0, 4, 5, 100_000);
            Spi.Open(0, 8, 9, 2, 1_000_000, 0);
            Uart.Open(0, 11, 12, 115200);
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Allowed");

        var check = Esp32c5Build.Check(assembly, "Allowed", Board);

        Assert.True(check.IsSupported, string.Join("\n", check.Groups.SelectMany(g => g.Problems.Select(p => p.Line))));
    }

    [Fact]
    public void USB_and_the_pins_the_board_does_not_bring_out_are_refused()
    {
        var assembly = CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            Pin.Output(13);
            Pin.Output(14);
            Pin.Output(16);
            Pin.Output(22);
            Pin.Output(24);
            Pin.Watch(27);
            Pwm.Output(25, 50);
            I2c.Open(0, 26, 5, 100_000);
            Adc.Input(7);
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");

        var check = Esp32c5Build.Check(assembly, "Refused", Board);
        var problems = string.Join("\n", check.Groups.SelectMany(g => g.Problems.Select(p => p.Line)));

        Assert.False(check.IsSupported);
        foreach (var pin in new[] { 13, 14, 16, 22, 24 })
        {
            Assert.Contains($"{pin.ToString(CultureInfo.InvariantCulture)} cannot be a pin a program uses on the target 'esp32c5-mini'",
                problems);
        }

        Assert.Contains("27 cannot be watched", problems);
        Assert.Contains("25 cannot be a PWM output", problems);
        Assert.Contains("GPIO 26 is not an SDA pin", problems);
        Assert.Contains("GPIO 7 cannot be an analog input", problems);
    }

    [Fact]
    public void The_image_says_4_MB_of_flash()
    {
        var elf = EspImageTests.Elf(0x40800000, (0x40800000, [1, 2, 3, 4]));

        var bytes = EspImageFormat.Make(elf, Board, "known.elf").Write();

        // magic, 1 segment, SPI mode dio (2), 4 MB at 40 MHz (0x20 | 0x0); the devkit's is 8 MB (0x30)
        Assert.Equal([0xE9, 1, 0x02, 0x20], bytes[..4]);
    }

    /// <summary>
    /// A blink of the board's own LED (GPIO 23, lit when low), built as <c>chipsharp build -t esp32c5-mini</c> builds it and
    /// run in chipsim's esp32c5 from the ROM-direct image: GPIO 23 changes every 500 ms.
    /// </summary>
    [PicoFact]
    public async Task A_blink_of_the_boards_LED_on_GPIO_23_runs_in_chipsim()
    {
        var dll = Path.Combine(_scratch, "MiniBlink.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            const int Led = 23;  // the ESP32-C5 Mini's red LED, lit when low
            Pin.Output(Led);
            while (true)
            {
                Pin.Toggle(Led);
                Timing.DelayMilliseconds(500);
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "MiniBlink"));

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "esp32c5-mini", "-o",
            Path.Combine(_scratch, "esp32c5-mini"));

        Assert.True(exitCode == 0, error);
        var rom = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[1];
        Assert.Equal("MiniBlink.rom.bin", Path.GetFileName(rom));
        Assert.Equal(0x20, File.ReadAllBytes(rom)[3] & 0xF0);
        var run = Simulation.Run(SimulationOptions.Parse("esp32c5", [rom, "--ms", "1600"]));
        Assert.True(run.ExitCode == 0, run.ToString());
        var led = run.Pins.Where(p => p is { Pin: "GPIO23", State: "low" or "high" }).ToList();
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.2);
        }
    }
}
