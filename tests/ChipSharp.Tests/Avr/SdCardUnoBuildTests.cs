using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// SdCard on the Arduino Uno (SPI on D13, D11 and D12, the card's chip select on D10): all of it built, within its budget
/// of flash over the bus's runtime and no RAM of its own (<see cref="SdCardPrograms"/>); and, in the avr8js simulator with
/// no card (no device: nothing new is modelled), Open saying false with NoCard once its bound has passed, whether DO
/// reads 0x00 (nothing on the bus) or 0xFF (the loopback, as a DO pulled up), so its waits end on the 8-bit chip too. A
/// card on the Uno needs a module with a 3.3 V regulator and a level shifter; the conversation with one is proven by
/// building it only.
/// </summary>
public sealed class SdCardUnoBuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrFact]
    public void On_the_Uno_all_of_it_takes_at_most_4_5_KB_of_flash_over_the_bus_and_no_RAM()
    {
        var (flash, ram, _) = SdCardPrograms.Cost(output, _scratch, SdCardPrograms.Uno);

        Assert.InRange(flash, 1024ul, 4608ul);
        Assert.Equal(0ul, ram);
    }

    [AvrSimulatorTheory]
    [InlineData("nothing on the bus: DO reads 0x00", "")]
    [InlineData("DO pulled up: it reads 0xFF", "0=loopback@D10")]
    public async Task On_the_Uno_with_no_card_Open_says_false_with_NoCard_once_its_bound_has_passed(string bus, string device)
    {
        var program = UnoProgram.BuildCSharp(_scratch, "SdCardUnoNoCard", """
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            var card = new SdCard(bus: 0, sck: 13, tx: 11, rx: 12, chipSelect: 10);
            var start = Stopwatch.GetTimestamp();
            Say.Bool(card.Open());
            var took = (int)((Stopwatch.GetTimestamp() - start) / 1000);
            Say.Space();
            Say.Number((int)card.Error);
            Say.Space();
            Say.Number((int)card.Type);
            Say.Space();
            Say.Number(took);
            Say.Line();
            """ + UnoSay.Source, PicoBuild.ComponentsAssembly);

        var run = device.Length == 0
            ? await AvrSimulator.RunAsync(program.Hex, 10_000)
            : await AvrSimulator.RunAsync(program.Hex, 10_000, "--spi", device);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        // false, NoCard (2), no type, and how long Open took: 1000 tries of CMD0, each 1 ms apart, at least 1 s; with
        // DO high, each try's 39 bytes at 250 kHz add 1.25 ms more
        var said = Assert.Single(run.Usart0Lines).Split(' ');
        Assert.Equal(["F", "2", "0"], said[..3]);
        output.WriteLine($"{bus}: Open took {said[3]} ms");
        Assert.InRange(int.Parse(said[3], System.Globalization.CultureInfo.InvariantCulture), 1000, 4000);
        // 16 MHz / 64, the fastest at or below 400 kHz; no fast clock: no card started
        Assert.Equal(["SPI0 mode 0, 250000 Hz"], run.After("SPI0 mode"));
    }
}
