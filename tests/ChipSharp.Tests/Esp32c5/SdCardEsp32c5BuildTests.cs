using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// SdCard on the ESP32-C5-DevKitC-1 (GP-SPI2 on GPIO6, GPIO8 and GPIO9 through the GPIO matrix, the card's chip select on
/// GPIO10: none of them a strapping, JTAG or UART pin): all of it built, within its budget over the bus's runtime, and
/// no RAM of its own beyond its code, which runs from SRAM (<see cref="SdCardPrograms"/>). The conversation with a card
/// is proven by building it only.
/// </summary>
public sealed class SdCardEsp32c5BuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void On_the_ESP32_C5_all_of_it_takes_at_most_3_KB_of_SRAM_over_the_bus_all_of_it_code()
    {
        var (flash, ram, _) = SdCardPrograms.Cost(output, _scratch, SdCardPrograms.Esp32c5);

        Assert.InRange(flash, 1024ul, 3 * 1024ul);
        // the chip runs its code from the SRAM its variables are in, so the report's one figure grows by the driver's
        // code, and by nothing more: it has no variable of its own
        Assert.InRange(ram, 0ul, flash);
    }
}
