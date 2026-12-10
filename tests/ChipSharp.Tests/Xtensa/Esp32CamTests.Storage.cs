using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-CAM's storage area with the heap in its PSRAM (the heap's first region, then SRAM1): every one of the ROM's
/// flash calls with the PRO CPU's cache off and the interrupts masked, the program's bytes in objects in the PSRAM
/// through the runtime's buffer in SRAM. In Espressif's QEMU with 4 MB of PSRAM, the ROM-direct image, and the app behind
/// ESP-IDF's bootloader (the area found after the image at 0x10000).
/// </summary>
public sealed partial class Esp32CamTests
{
    [QemuTheory]
    [RunsLong]
    [InlineData("rom")]
    [InlineData("espflash-4.7.0")]
    public async Task Storage_writes_from_and_reads_into_arrays_in_the_PSRAM_in_QEMU(string route)
    {
        if (route != "rom" && XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        var program = Build(StoragePsramProgram.Source, "StoragePsram", Target);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = route == "rom" ? program.Rom : AppFlash(program.App, IdfBootloader.Named(route)),
            Symbols = program.Elf,
            PsramMegabytes = 4,
            Milliseconds = 20_000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(StoragePsramProgram.Expected, run.Text.ReplaceLineEndings("\n").TrimEnd('\n'));
    }
}
