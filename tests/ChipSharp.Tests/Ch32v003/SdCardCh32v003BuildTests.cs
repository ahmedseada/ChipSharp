using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Ch32v003;

/// <summary>
/// SdCard on WCH's CH32V003 evaluation board (SPI1 on PC5, PC6 and PC7, the card's chip select on PC4): all of it built,
/// within its budget of flash over the bus's runtime and no RAM of its own (<see cref="SdCardPrograms"/>), so that a
/// file system still fits beside it in the chip's 16 KB. The conversation with a card is proven by building it only.
/// </summary>
public sealed class SdCardCh32v003BuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void On_the_CH32V003_all_of_it_takes_at_most_2_8_KB_of_flash_over_the_bus_and_no_RAM()
    {
        var (flash, ram, _) = SdCardPrograms.Cost(output, _scratch, SdCardPrograms.Ch32v003);

        Assert.InRange(flash, 1024ul, 2867ul);
        Assert.Equal(0ul, ram);
    }
}
