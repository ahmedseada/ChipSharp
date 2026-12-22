using ChipSharp.Build;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// SdBus in Renode, on the WeAct STM32H743's microSD slot (SDMMC1, PC8-PC12 and PD2): Renode's STM32H743 platform has the
/// controller (stm32h7.repl's sdmmc, SD.STM32HSDMMC at 0x52007000) and Renode's SD card model behind it (machine
/// SdCardFromFile, an image file of the test's, written back as the card is). The bus as sd-bus.md describes it, driven
/// command by command as a driver would: the card identified, its CSD read (a long answer) and its size worked out from
/// it, selected (an answer with busy), switched to four lines and 25 MHz, a block read that the image holds, a block
/// written and read back, the write in the image file after the run.
/// <para>
/// What Renode cannot run: ChipSharp.Components' SdCardSdio. Renode 1.17.1's SD card (SDCard.cs) answers CMD8 in SD mode
/// with its card status, an R1 (0x100, READY_FOR_DATA), not the R7 that echoes the voltage and the check pattern (its
/// GenerateR7Response is for SPI mode only); SdCardSdio takes an answer without the echo as a card it cannot use, as the SD
/// specification has the host do, so Open says false with SdError.Unusable. The model's card is also of standard capacity
/// below 2 GB (CCS from the image's size), so the block's first byte is the address here. SdCardSdio runs in Espressif's
/// QEMU instead, on the ESP32-S3 (Esp32s3SdCardSdioQemuTests), whose SD card model answers CMD8 as the specification says.
/// </para>
/// <para>
/// The Black Pill's SD bus (blackpill-f411-usb) has no run: Renode's STM32F412 platform has no SDIO at 0x40012C00. Renode
/// has the STM32F7's model of the same block (SD.STM32FSDMMC, in stm32f746.repl), but it asks a DMA for data only as it
/// receives, a pulse for every 4 bytes, never for a block to send, and the F411's runtime moves every block both ways
/// through DMA2 stream 6 with SDIO as the flow controller, so blocks would need a DMA model of the tests' own. A trial with
/// the model added at SDIO's address (IRQ 49, its receive requests on DMA2 stream 6) printed nothing on the board's USB
/// console in 6 s of virtual time, not even CMD0's result, which needs no DMA; it was not followed further.
/// </para>
/// Not what the model shows either: the CRCs, the time limits, the clock and the pins (docs/hardware/sd-bus.md).
/// </summary>
public sealed class H743SdBusRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const long CardBytes = 16 * 1024 * 1024;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// The start-up of a card of standard capacity, as SdCardSdio's is but for CMD8 (left out: see the class), then the
    /// blocks: CMD16 for 512-byte blocks, CMD17 and CMD24 at the block's first byte.
    /// </summary>
    private const string Bus = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        const uint Ready = 2147483648;                 // OCR bit 31: the card has finished starting
        const uint Voltages = 16744448;                // OCR bits 15 to 23: 2.7 to 3.6 V
        Span<byte> csd = stackalloc byte[16];
        Span<byte> block = stackalloc byte[512];

        SdBus.Open(clock: 44, command: 50, data0: 40, data1: 41, data2: 42, data3: 43);
        Console.WriteLine($"idle {SdBus.Command(0, 0, SdResponse.None)}");
        var started = false;
        for (var i = 0; i < 100 && !started; i++)
        {
            SdBus.Command(55, 0, SdResponse.Short);
            started = SdBus.Command(41, Voltages, SdResponse.ShortNoCrc) == SdBusResult.Done && (SdBus.Response(0) & Ready) != 0;
        }

        Console.WriteLine($"started {started}");
        Console.WriteLine($"identity {SdBus.Command(2, 0, SdResponse.Long)}");
        Console.WriteLine($"address {SdBus.Command(3, 0, SdResponse.Short)}");
        var card = SdBus.Response(0) >> 16 << 16;
        Console.WriteLine($"csd {SdBus.Command(9, card, SdResponse.Long)}");
        for (var i = 0; i < 16; i++)
        {
            csd[i] = (byte)(SdBus.Response(3 - (i >> 2)) >> (24 - 8 * (i & 3)));
        }

        Console.WriteLine($"blocks {SdCard.Blocks(csd)}");
        Console.WriteLine($"select {SdBus.Command(7, card, SdResponse.ShortBusy)}");
        SdBus.Command(55, card, SdResponse.Short);
        Console.WriteLine($"four lines {SdBus.Command(6, 2, SdResponse.Short)}");
        SdBus.Width(4);
        Console.WriteLine($"clock {SdBus.Clock(25_000_000)}");
        Console.WriteLine($"block length {SdBus.Command(16, 512, SdResponse.Short)}");
        Console.WriteLine($"read {SdBus.Read(17, 3 * 512, block)} {block[0]} {block[1]} {block[511]}");
        for (var i = 0; i < 512; i++)
        {
            block[i] = (byte)(i * 7);
        }

        Console.WriteLine($"write {SdBus.Write(24, 9 * 512, block)}");
        block.Clear();
        Console.WriteLine($"read back {SdBus.Read(17, 9 * 512, block)} {block[1]} {block[511]}");
        Console.WriteLine($"status {SdBus.Command(13, card, SdResponse.Short)} {SdBus.Response(0) >> 9 & 15}");
        SdBus.Close();
        """;

    /// <summary>
    /// The card started (ACMD41 until OCR's bit 31), identified (CMD2, CMD3), its CSD read as a long answer and its 32768
    /// blocks worked out from it, selected with busy, four lines and 25 MHz; block 3 read as the image has it, block 9
    /// written and read back, the card in its transfer state after; the image file has block 9's bytes after the run.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_H743s_SD_bus_identifies_the_card_and_reads_and_writes_its_blocks()
    {
        var image = Path.Combine(_scratch, "card.img");
        Directory.CreateDirectory(_scratch);
        var bytes = new byte[CardBytes];
        bytes[3 * 512] = 11;
        bytes[3 * 512 + 1] = 22;
        bytes[3 * 512 + 511] = 33;
        await File.WriteAllBytesAsync(image, bytes);

        var run = await RunAsync(Bus, "Bus", RenodeMachine.H743, "weact-h743", image, 3000);

        Assert.True(run.Stop == RenodeStop.Finished, run.ToString());
        Assert.Equal(
            [
                "idle Done",
                "started True",
                "identity Done",
                "address Done",
                "csd Done",
                "blocks 32768",
                "select Done",
                "four lines Done",
                "clock 25000000",
                "block length Done",
                "read Done 11 22 33",
                "write Done",
                "read back Done 7 249",
                "status Done 4",
            ],
            run.Text().Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        var after = await File.ReadAllBytesAsync(image);
        Assert.Equal(Enumerable.Range(0, 512).Select(i => (byte)(i * 7)), after.Skip(9 * 512).Take(512));
    }

    private async Task<RenodeResult> RunAsync(string source, string name, RenodeMachine machine, string target, string image,
        double milliseconds)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        var components = typeof(ChipSharp.Components.SdCard).Assembly.Location;
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location, components], name));
        File.Copy(components, Path.Combine(folder, Path.GetFileName(components)));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });

        var run = await RenodeRun.RunAsync(new RenodeOptions(machine, result.OutputPath, milliseconds)
        {
            Commands = [$"machine SdCardFromFile @{RenodeRun.Slashes(image)} sysbus.sdmmc {CardBytes} true"],
        }, Path.Combine(folder, "renode"));
        output.WriteLine(run.ToString());
        return run;
    }
}
