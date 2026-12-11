using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using static ChipSharp.Tests.Simulators.EspWs2812Chains;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// ChipSharp.Components' WS2812 on a pin (<c>Ws2812Pin</c>) and ChipSharp.Hardware's Bitstream under it on the ESP32-C6
/// SuperMini, through the RMT's 2 TX channels (espressif_bitstream.h, the C6's data in esp32c6_chip.h: its clocks in PCR,
/// 25 ns ticks of the 40 MHz crystal), in chipsim: its RMT model (EspRmt2, the C6's layout) sends each channel's RAM,
/// wrapping, with its TX_THR_EVENT, and drives the pins through the GPIO matrix, and its WS2812 chains (--pin) decode the
/// pins' edges back into colours and hold every bit to the datasheets' tables. Two chains at once, one on each TX channel
/// (a strip of 30 LEDs, 720 bits refilled as they go, and an SK6812RGBW one); the board's own RGB LED on GPIO 8; the
/// earlier WS2812B's timing and Bitstream itself; and the runtime's messages for a pin, times or a third pin it does not
/// take, and a write before Open. Not yet tried on a real board.
/// </summary>
public sealed class Esp32c6Ws2812Tests : IDisposable
{
    private const string Board = "esp32c6-supermini";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [PicoFact]
    public void Two_chains_at_once_one_on_each_TX_channel_show_their_colours_with_every_bit_within_the_tables()
    {
        (Kind, int)[] chains = [(Kind.Strip, 4), (Kind.Lamp, 5)];
        var image = BuildImage(Program(chains), "C6Chains", Board, _scratch);

        var run = Run("esp32c6", image, 50, Devices(chains));

        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.Equal(Shown(chains), Frames(run));
        Assert.Empty(OutsideTheTables(run));
        Assert.Equal("done\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        // the WS2812B-V5's 300 and 625 ns: 12 and 25 ticks of the 40 MHz crystal, on chipsim's 62.5 ns steps
        Assert.Equal(["WS2812 GPIO4 bits: 0 is 313/938 ns, 1 is 625/625 ns", "WS2812 GPIO4 bits: 0 is 313/938 ns"],
            run.After("WS2812 GPIO4 bits"));
        Assert.Equal(["SK6812RGBW GPIO5 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("SK6812RGBW GPIO5 bits"));
    }

    /// <summary>The SuperMini's own RGB LED on GPIO 8 (arduino-esp32's variant: PIN_RGB_LED 8; the board's "pins"."RGB_LED").</summary>
    [PicoFact]
    public void The_SuperMinis_own_RGB_LED_on_GPIO8_shows_the_colour_sent()
    {
        var image = BuildImage("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Span<byte> colour = stackalloc byte[Ws2812Pin.BytesPerLed];
            var led = new Ws2812Pin(8, colour);
            led.Brightness = 32;
            led.Set(0, 255, 0, 255);
            led.Show();
            led.Set(0, 0, 255, 0);
            led.Show();
            """, "C6Led", Board, _scratch);

        var run = Run("esp32c6", image, 20, [new("GPIO8", "ws2812")]);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["WS2812 GPIO8 200020", "WS2812 GPIO8 002000"], Frames(run));
        Assert.Empty(OutsideTheTables(run));
    }

    [PicoFact]
    public void The_earlier_WS2812Bs_timing_and_Bitstream_itself_two_more_at_once_are_within_their_tables()
    {
        (Kind, int)[] chains = [(Kind.Classic, 6), (Kind.Bitstream, 7)];
        var image = BuildImage(Program(chains), "C6Classic", Board, _scratch);

        var run = Run("esp32c6", image, 20, Devices(chains));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Shown(chains), Frames(run));
        Assert.Empty(OutsideTheTables(run));
        // the earlier WS2812B's 400 and 800 ns: 16 and 32 ticks, on chipsim's steps 375 and 812.5
        Assert.Equal(["WS2812 GPIO6 bits: 0 is 375/875 ns, 1 is 813/438 ns"], run.After("WS2812 GPIO6 bits"));
        Assert.Equal(["WS2812 GPIO7 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO7 bits"));
    }

    [PicoTheory]
    [InlineData("Span<byte> one = stackalloc byte[3];\nBitstream.Write(5, one);",
        "System.InvalidOperationException: GPIO 5 is not a bit stream: call Bitstream.Open(5, zeroHigh, oneHigh, period, " +
        "reset) first.")]
    [InlineData("Bitstream.Open(Wrong.Pin, 300, 625, 1250, 300_000);\nstatic class Wrong { public static int Pin = 31; }",
        "System.ArgumentException: GPIO 31 does not exist: a bit stream's pin on the ESP32-C6 is GPIO0 to GPIO30. " +
        "(Parameter 'pin')")]
    [InlineData("Bitstream.Open(2, 625, 300, 1250, 300_000);",
        "System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period <= 1000000 ns and a reset of " +
        "0 ns or more: not 625, 300, 1250 and 300000. (Parameter 'period')")]
    [InlineData("Bitstream.Open(2, 200, 1100, 2000, 300_000);",
        "System.ArgumentException: The ESP32-C6's RMT cannot make bits of 2000 ns high for 200 or 1100 ns: at 40 MHz (25 ns " +
        "a tick) each part (a 0's and a 1's high and low) must be longer than 11 cycles of the crystal, 275 ns, and a 0's " +
        "high a tick shorter than a 1's. (Parameter 'period')")]
    [InlineData("for (var pin = 1; pin <= 3; pin++)\n{\n    Bitstream.Open(pin, 300, 625, 1250, 300_000);\n}",
        "System.InvalidOperationException: GPIO 3 cannot be a bit stream: the ESP32-C6's RMT has 2 TX channels, and they " +
        "drive 2 other pins already.")]
    public void The_runtime_stops_a_program_that_uses_a_bit_stream_wrongly_saying_why(string code, string message)
    {
        var image = BuildImage("using System;\nusing ChipSharp.Hardware;\n\n" + code + "\n", "C6Wrong", Board, _scratch);

        var run = Run("esp32c6", image, 50, []);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.StartsWith("Unhandled exception. " + message + "\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")),
            StringComparison.Ordinal);
    }
}
