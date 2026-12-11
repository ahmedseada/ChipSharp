using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using static ChipSharp.Tests.Simulators.EspWs2812Chains;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// ChipSharp.Components' WS2812 on a pin (<c>Ws2812Pin</c>) and ChipSharp.Hardware's Bitstream under it on the ESP32-C5,
/// through the RMT's 2 TX channels (espressif_bitstream.h, the C5's data in esp32c5_chip.h: its clocks in PCR, 20.8 ns
/// ticks of the 48 MHz crystal), in chipsim: its RMT model (EspRmt2, the C5's layout) sends each channel's RAM, wrapping,
/// with its TX_THR_EVENT, and drives the pins through the GPIO matrix, and its WS2812 chains (--pin) decode the pins'
/// edges back into colours and hold every bit to the datasheets' tables. On the ESP32-C5-DevKitC-1: two chains at once,
/// one on each TX channel (a strip of 30 LEDs, 720 bits refilled as they go, and an SK6812RGBW one), and the board's own
/// RGB LED on GPIO 27; the earlier WS2812B's timing and Bitstream itself on the ESP32-C5 Mini; and the runtime's messages
/// for a pin, times or a third pin it does not take, and a write before Open. Not yet tried on a real board.
/// </summary>
public sealed class Esp32c5Ws2812Tests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [PicoFact]
    public void Two_chains_at_once_one_on_each_TX_channel_show_their_colours_with_every_bit_within_the_tables()
    {
        (Kind, int)[] chains = [(Kind.Strip, 4), (Kind.Lamp, 5)];
        var image = BuildImage(Program(chains), "C5Chains", "esp32c5-devkitc", _scratch);

        var run = Run("esp32c5", image, 50, Devices(chains));

        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.Equal(Shown(chains), Frames(run));
        Assert.Empty(OutsideTheTables(run));
        Assert.Equal("done\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        // the WS2812B-V5's 300 and 625 ns: 14 and 30 ticks of the 48 MHz crystal (292 and 625 ns), a 1250 ns bit of 60; on
        // chipsim's 62.5 ns steps the 292 ns high shows as 312.5
        Assert.Equal(["WS2812 GPIO4 bits: 0 is 313/938 ns, 1 is 625/625 ns", "WS2812 GPIO4 bits: 0 is 313/938 ns"],
            run.After("WS2812 GPIO4 bits"));
        Assert.Equal(["SK6812RGBW GPIO5 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("SK6812RGBW GPIO5 bits"));
    }

    /// <summary>The DevKitC-1's own LED, "driven by GPIO27" (its user guide; the board's "pins"."RGB_LED").</summary>
    [PicoFact]
    public void The_DevKitCs_own_RGB_LED_on_GPIO27_shows_the_colour_sent()
    {
        var image = BuildImage("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Span<byte> colour = stackalloc byte[Ws2812Pin.BytesPerLed];
            var led = new Ws2812Pin(27, colour);
            led.Brightness = 32;
            led.Set(0, 255, 255, 0);
            led.Show();
            led.Set(0, 0, 0, 255);
            led.Show();
            """, "C5Led", "esp32c5-devkitc", _scratch);

        var run = Run("esp32c5", image, 20, [new("GPIO27", "ws2812")]);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["WS2812 GPIO27 202000", "WS2812 GPIO27 000020"], Frames(run));
        Assert.Empty(OutsideTheTables(run));
    }

    [PicoFact]
    public void On_the_C5_Mini_the_earlier_WS2812Bs_timing_and_Bitstream_itself_are_within_their_tables()
    {
        (Kind, int)[] chains = [(Kind.Classic, 6), (Kind.Bitstream, 7)];
        var image = BuildImage(Program(chains), "C5Classic", "esp32c5-mini", _scratch);

        var run = Run("esp32c5", image, 20, Devices(chains));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Shown(chains), Frames(run));
        Assert.Empty(OutsideTheTables(run));
        // the earlier WS2812B's 400 and 800 ns: 19 and 38 ticks (396 and 792 ns), on chipsim's steps 375 and 812.5
        Assert.Equal(["WS2812 GPIO6 bits: 0 is 375/875 ns, 1 is 813/438 ns"], run.After("WS2812 GPIO6 bits"));
        Assert.Equal(["WS2812 GPIO7 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO7 bits"));
    }

    [PicoTheory]
    [InlineData("Span<byte> one = stackalloc byte[3];\nBitstream.Write(5, one);",
        "System.InvalidOperationException: GPIO 5 is not a bit stream: call Bitstream.Open(5, zeroHigh, oneHigh, period, " +
        "reset) first.")]
    [InlineData("Bitstream.Open(Wrong.Pin, 300, 625, 1250, 300_000);\nstatic class Wrong { public static int Pin = 29; }",
        "System.ArgumentException: GPIO 29 does not exist: a bit stream's pin on the ESP32-C5 is GPIO0 to GPIO28. " +
        "(Parameter 'pin')")]
    [InlineData("Bitstream.Open(2, 625, 300, 1250, 300_000);",
        "System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period <= 1000000 ns and a reset of " +
        "0 ns or more: not 625, 300, 1250 and 300000. (Parameter 'period')")]
    [InlineData("Bitstream.Open(2, 250, 1100, 2000, 300_000);",
        "System.ArgumentException: The ESP32-C5's RMT cannot make bits of 2000 ns high for 250 or 1100 ns: at 48 MHz (20.8 " +
        "ns a tick) each part (a 0's and a 1's high and low) must be longer than 12 cycles of the crystal, 250 ns, and a " +
        "0's high a tick shorter than a 1's. (Parameter 'period')")]
    [InlineData("for (var pin = 1; pin <= 3; pin++)\n{\n    Bitstream.Open(pin, 300, 625, 1250, 300_000);\n}",
        "System.InvalidOperationException: GPIO 3 cannot be a bit stream: the ESP32-C5's RMT has 2 TX channels, and they " +
        "drive 2 other pins already.")]
    public void The_runtime_stops_a_program_that_uses_a_bit_stream_wrongly_saying_why(string code, string message)
    {
        var image = BuildImage("using System;\nusing ChipSharp.Hardware;\n\n" + code + "\n", "C5Wrong", "esp32c5-devkitc", _scratch);

        var run = Run("esp32c5", image, 50, []);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.StartsWith("Unhandled exception. " + message + "\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")),
            StringComparison.Ordinal);
    }
}
