using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The AVRs' bit streams in tools/avr-sim, whose WS2812 chains (<c>--pin D6=ws2812</c>, tools/rp2040-sim/devices/
/// ws2812-pin.mjs) watch a pin's edges at the simulated cycle they come and decode them as the LEDs would, holding each
/// bit to the datasheets' tables: on the Uno and the ATmega328P at 8 MHz (three ports), the Pro Micro, the ATtiny85 and
/// the Digispark, a <c>Ws2812Pin</c> chain at <c>Ws2812Timing.V5</c> and one at <c>Classic</c>, each frame's colours as
/// set and every bit as the runtime's loop makes it (one width for every 0 and every 1, a byte's last bit too), inside
/// the tables; and what <c>Bitstream</c> refuses while the program runs, each with its message.
/// </summary>
public sealed class AvrBitstreamSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A V5 chain of 3 LEDs, a Classic chain of 2 and (on a chip of three ports or more) a third chain on another port,
    /// shown once each, then the first again: each frame's colours, the bits' one shape each (no range: every bit alike),
    /// and no line of a bit outside a table. On the Digispark, whose 6012 bytes two <c>Ws2812Pin</c> chains overflow,
    /// the same bytes through <c>Bitstream</c> itself at the two timings' times.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData("uno", "6,9,14", "D6,D9,A0", "", "313/938 ns, 1 is 625/625", "375/875 ns, 1 is 813/438")]
    [InlineData("atmega328p-bare", "6,9,14", "D6,D9,A0", "--clock 8000000", "250/1000 ns, 1 is 625/625",
        "375/875 ns, 1 is 750/500")]
    [InlineData("promicro", "6,9,18", "D6,D9,A0", "--chip atmega32u4 --no-usb-host", "313/938 ns, 1 is 625/625",
        "375/875 ns, 1 is 813/438")]
    [InlineData("attiny85", "1,2,4", "PB1,PB2,PB4", "--chip attiny85", "250/1000 ns, 1 is 625/625",
        "375/875 ns, 1 is 750/500")]
    [InlineData("digispark", "1,2", "PB1,PB2", "--chip attiny85 --board digispark", "303/909 ns, 1 is 606/606",
        "424/848 ns, 1 is 788/485")]
    public async Task Both_timings_decode_to_the_colours_set_with_every_bit_inside_the_tables(string board, string pins,
        string names, string options, string v5, string classic)
    {
        var pin = pins.Split(',');
        var name = names.Split(',');
        var source = board == "digispark" ? new StringBuilder($$"""
            using System;
            using ChipSharp.Hardware;

            Span<byte> a = stackalloc byte[9];
            a[1] = 255;
            a[3] = 255;
            a[8] = 255;
            Bitstream.Open({{pin[0]}}, 300, 625, 1250, 300_000);
            Bitstream.Write({{pin[0]}}, a);
            Span<byte> b = stackalloc byte[6];
            b[0] = 2;
            b[1] = 1;
            b[2] = 3;
            b[3] = 0x55;
            b[4] = 0xaa;
            b[5] = 0x0f;
            Bitstream.Open({{pin[1]}}, 400, 800, 1250, 300_000);
            Bitstream.Write({{pin[1]}}, b);
            Bitstream.Write({{pin[0]}}, a);

            """) : new StringBuilder($$"""
            using System;
            using ChipSharp.Components;

            Span<byte> a = stackalloc byte[3 * Ws2812Pin.BytesPerLed];
            var first = new Ws2812Pin({{pin[0]}}, a);
            first.Set(0, 255, 0, 0);
            first.Set(1, 0, 255, 0);
            first.Set(2, 0, 0, 255);
            first.Show();
            Span<byte> b = stackalloc byte[2 * Ws2812Pin.BytesPerLed];
            var older = new Ws2812Pin({{pin[1]}}, b, Ws2812Order.Grb, Ws2812Timing.Classic);
            older.Set(0, 1, 2, 3);
            older.Set(1, 0xaa, 0x55, 0x0f);
            older.Show();

            """);
        if (pin.Length > 2)
        {
            source.Append($$"""
                var third = new Ws2812Pin({{pin[2]}}, a);
                third.Set(2, 0x80, 0x01, 0xfe);
                third.Show();

                """);
        }

        if (board != "digispark")
        {
            source.Append("first.Show();\n");
        }

        var hex = Build("Chains", board, source.ToString());
        string[] chains = [$"--pin", $"{name[0]}=ws2812", "--pin", $"{name[1]}=ws2812-classic",
            .. pin.Length > 2 ? new[] { "--pin", $"{name[2]}=ws2812" } : []];

        var run = await AvrSimulator.RunAsync(hex, 30, [.. chains, .. options.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);

        Assert.True(run.ExitCode == 0, run.ToString());
        var third = pin.Length > 2 ? "000000 000000 8001fe" : "ff0000 00ff00 0000ff";
        Assert.Equal(
            [
                $"WS2812 {name[0]} bits: 0 is {v5} ns", $"WS2812 {name[0]} ff0000 00ff00 0000ff",
                $"WS2812 {name[1]} bits: 0 is {classic} ns", $"WS2812 {name[1]} 010203 aa550f",
                .. pin.Length > 2 ? new[] { $"WS2812 {name[2]} bits: 0 is {v5} ns", $"WS2812 {name[2]} {third}" } : [],
                $"WS2812 {name[0]} {third}",
            ],
            run.After("WS2812 "));
    }

    /// <summary>
    /// What stops a program on the Uno, each with .NET's exception and the runtime's message on the console: times no
    /// loop makes (a WS2811's slow 400 kHz bits), a pin the runtime does not drive (one only the running program knows),
    /// a Write before Open, and bytes in flash (a u8 literal).
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData("Bitstream.Open(6, 500, 1200, 2500, 300_000);",
        "System.ArgumentException: The ATmega328P at 16 MHz makes a bit stream's zeroHigh, oneHigh and period 313, 625 " +
        "and 1250 ns or 375, 813 and 1250 ns, within 150 ns, and a reset of 0 to 65535000 ns: not 500, 1200, 2500 and " +
        "300000. (Parameter 'period')")]
    [InlineData("Bitstream.Open(6, 300, 625, 1250, 70_000_000);",
        "System.ArgumentException: The ATmega328P at 16 MHz makes a bit stream's zeroHigh, oneHigh and period 313, 625 " +
        "and 1250 ns or 375, 813 and 1250 ns, within 150 ns, and a reset of 0 to 65535000 ns: not 300, 625, 1250 and " +
        "70000000. (Parameter 'period')")]
    [InlineData("var pin = 20 + Environment.TickCount % 1; Bitstream.Open(pin, 300, 625, 1250, 300_000);",
        "System.ArgumentException: Pin 20 cannot be a bit stream: on the Arduino Uno it is one of pins 0 to 19 (D0 to A5). " +
        "(Parameter 'pin')")]
    [InlineData("Span<byte> grb = stackalloc byte[3]; Bitstream.Write(7, grb);",
        "System.InvalidOperationException: Pin 7 is not a bit stream: call Bitstream.Open first.")]
    [InlineData("Bitstream.Open(6, 300, 625, 1250, 300_000); Bitstream.Write(6, \"abc\"u8);",
        "System.ArgumentException: Bitstream.Write sends bytes from RAM, not flash: copy constant ones into a " +
        "stackalloc'd span first. (Parameter 'data')")]
    public async Task What_the_loop_cannot_send_stops_the_program_saying_why(string statements, string message)
    {
        var hex = Build("Refused", "uno", $"using System;\nusing ChipSharp.Hardware;\n\n{statements}\n");

        var run = await AvrSimulator.RunAsync(hex, 100, "--pin", "D6=ws2812");

        Assert.Equal(3, run.ExitCode);
        Assert.Equal($"Unhandled exception. {message}\r\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Empty(run.After("WS2812 "));
    }

    /// <summary>The C# program <paramref name="source"/>, with ChipSharp.Components, built for <paramref name="target"/>: the .hex.</summary>
    private string Build(string name, string target, string source)
    {
        var folder = Path.Combine(_scratch, target, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source],
            [typeof(ChipSharp.Hardware.Pin).Assembly.Location, PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.ComponentsAssembly)), true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }
}
