using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// SdCard on the ESP32-DevKitC (SPI3, bus 1, on its IO MUX pins GPIO18, GPIO23 and GPIO19, the card's chip select on
/// GPIO5: not bus 0's, whose MISO GPIO12 is a strapping pin that a card's pull-up would set to 1.8 V flash) and the
/// ESP32-S3-DevKitC-1 (GP-SPI2's IO MUX pins GPIO12, GPIO11 and GPIO13, chip select on GPIO10): all of it built, within
/// its budget over the bus's runtime and no RAM of its own (<see cref="SdCardPrograms"/>). The conversation with a card
/// is proven by building it only.
/// </summary>
public sealed class SdCardXtensaBuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void All_of_it_takes_at_most_3_KB_of_IRAM_over_the_bus_and_no_RAM_beyond_it(string board)
    {
        var wiring = board == "esp32-devkitc" ? SdCardPrograms.Esp32 : SdCardPrograms.Esp32s3;

        var (flash, ram, _) = SdCardPrograms.Cost(output, _scratch, wiring);

        Assert.InRange(flash, 1024ul, 3 * 1024ul);
        // the ESP32's IRAM and DRAM are apart, so its DRAM grows by nothing; the ESP32-S3's report counts the SRAM the
        // two share, so its DRAM grows by the code the driver puts in IRAM, and by nothing more
        if (board == "esp32-devkitc")
        {
            Assert.Equal(0ul, ram);
        }
        else
        {
            Assert.InRange(ram, 0ul, flash);
        }
    }
}
