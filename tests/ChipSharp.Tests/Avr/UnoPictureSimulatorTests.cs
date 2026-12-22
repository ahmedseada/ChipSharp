using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The names sweep's pictures on the simulated Uno (wave 2): an LCD's characters of the program's own
/// (Lcd.Character, params rows drawn with Picture.Row, into the HD44780's CGRAM) and Lcd.WriteCharacter showing them,
/// each byte in the bus's log and the display as the simulated LCD shows it; nothing sent before Open, for a code past
/// 7, or at a column or code the display does not have; and a table of pictures in flash read through a span of its
/// rows into an LedMatrix.
/// </summary>
public sealed class UnoPictureSimulatorTests : IDisposable
{
    private const string Finished = "the program has finished";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [AvrSimulatorFact]
    public async Task An_LCDs_characters_of_its_own_go_into_its_CGRAM_and_WriteCharacter_shows_them()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "LcdCharacters", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Lcd.Character(2, Picture.Row("#####"));          // before Open: nothing
            I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
            if (!Lcd.Open(0))
            {
                Console.WriteLine("No LCD answers: check its wiring and its address.");
            }

            Lcd.Character(0,
                Picture.Row(".#.#."),
                Picture.Row("#####"),
                Picture.Row("#####"),
                Picture.Row(".###."),
                Picture.Row("..#.."),
                Picture.Row("....."),
                Picture.Row("....."),
                Picture.Row("....."));
            Lcd.Character(1, Picture.Row("#####"));          // one row given: the other 7 blank
            Lcd.Character(8, Picture.Row("#####"));          // no such character: nothing
            Lcd.Write(0, 0, "I");
            Lcd.WriteCharacter(2, 0, 0);
            Lcd.Write(4, 0, "C#");
            Lcd.WriteCharacter(15, 1, 1);
            Lcd.WriteCharacter(16, 1, 1);                    // outside: nothing
            Lcd.WriteCharacter(3, 1, 9);                     // no such code: nothing
            Console.WriteLine("done");
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 800, "--i2c", "0:0x27=lcd1602");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(Finished, run.Stopped);
        Assert.Equal("done\r\n", Encoding.ASCII.GetString(run.Usart0));
        var transfers = run.After("I2C0 0x27 write").Where(line => line.StartsWith("I2C0 0x27 write", StringComparison.Ordinal)).ToList();
        // the first transfer is Open's (the backlight's byte): nothing before it
        Assert.Equal("I2C0 0x27 write 08", transfers[0]);
        Assert.Equal(
            [
                // Character(0, ...): CGRAM address 0 (0x40), then its 8 rows 10, 31, 31, 14, 4, 0, 0, 0 as data
                "I2C0 0x27 write 48 4c 48 0c 08", "I2C0 0x27 write 09 0d 09 ad a9", "I2C0 0x27 write 19 1d 19 fd f9",
                "I2C0 0x27 write 19 1d 19 fd f9", "I2C0 0x27 write 09 0d 09 ed e9", "I2C0 0x27 write 09 0d 09 4d 49",
                "I2C0 0x27 write 09 0d 09 0d 09", "I2C0 0x27 write 09 0d 09 0d 09", "I2C0 0x27 write 09 0d 09 0d 09",
                // Character(1, 31): CGRAM address 8 (0x48), 31, then seven blank rows; Character(8, ...) nothing
                "I2C0 0x27 write 48 4c 48 8c 88", "I2C0 0x27 write 19 1d 19 fd f9", "I2C0 0x27 write 09 0d 09 0d 09",
                "I2C0 0x27 write 09 0d 09 0d 09", "I2C0 0x27 write 09 0d 09 0d 09", "I2C0 0x27 write 09 0d 09 0d 09",
                "I2C0 0x27 write 09 0d 09 0d 09", "I2C0 0x27 write 09 0d 09 0d 09", "I2C0 0x27 write 09 0d 09 0d 09",
                // "I" at 0, 0; character 0 at 2, 0; "C#" at 4, 0; character 1 at 15, 1; nothing at 16, 1 or for code 9
                "I2C0 0x27 write 88 8c 88 0c 08", "I2C0 0x27 write 49 4d 49 9d 99",
                "I2C0 0x27 write 88 8c 88 2c 28", "I2C0 0x27 write 09 0d 09 0d 09",
                "I2C0 0x27 write 88 8c 88 4c 48", "I2C0 0x27 write 49 4d 49 3d 39", "I2C0 0x27 write 29 2d 29 3d 39",
                "I2C0 0x27 write c8 cc c8 fc f8", "I2C0 0x27 write 09 0d 09 1d 19",
            ],
            transfers.SkipWhile(line => line != "I2C0 0x27 write 48 4c 48 0c 08"));
        // the simulated LCD shows a character of the program's own as one glyph (U+25AF, as the simulator writes it in
        // UTF-8; the run's text is read in the console's code page, so the glyph is compared as what is around it)
        var display = run.After("LCD 0x27: |").Where(line => line.StartsWith("LCD 0x27: |", StringComparison.Ordinal)).TakeLast(2).ToList();
        Assert.Equal(2, display.Count);
        var glyph = display[0]["LCD 0x27: |I ".Length..^" C#          |".Length];
        Assert.False(string.IsNullOrWhiteSpace(glyph));
        Assert.Equal("LCD 0x27: |I " + glyph + " C#          |", display[0]);
        Assert.Equal("LCD 0x27: |               " + glyph + "|", display[1]);
    }

    /// <summary>
    /// A static table of arrows drawn with Picture.Row (constant data in flash), its second picture taken as a span of
    /// four rows into an LedMatrix scanned on the pins: the matrix's rows add up to the down arrow's, 16 + 124 + 56 + 16.
    /// </summary>
    [AvrSimulatorFact]
    public async Task A_table_of_pictures_in_flash_goes_into_an_LED_matrix_a_span_of_its_rows_at_a_time()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "Arrows", """
            using System;
            using ChipSharp.Components;

            var which = Probe.Which;
            var matrix = new LedMatrix(firstRow: 2, firstColumn: 10);
            matrix.Show(Probe.Arrows.AsSpan(4 * which, 4));
            var sum = 0;
            for (var row = 0; row < 8; row++) sum += matrix.Row(row);
            Console.WriteLine(sum);

            static class Probe
            {
                public static int Which = 1;
                public static readonly byte[] Arrows =
                {
                    Picture.Row("...#...."), Picture.Row("..###..."), Picture.Row(".#####.."), Picture.Row("...#...."),   // up
                    Picture.Row("...#...."), Picture.Row(".#####.."), Picture.Row("..###..."), Picture.Row("...#...."),   // down
                };
            }
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 500);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("212\r\n", Encoding.ASCII.GetString(run.Usart0));
    }
}
