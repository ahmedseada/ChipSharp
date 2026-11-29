using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.Espressif;

/// <summary>
/// The peripheral layer Espressif's chips of one generation share, as freestanding C that each chip's runtime adds to
/// its architecture's and its own (the esp32c5 runtime to the riscv32 one, the esp32s3 runtime to the xtensa one). The
/// ESP32-C5 and the ESP32-S3 have the same GPIO block (with its GPIO matrix and IO MUX), SYSTIMER and USB Serial/JTAG
/// controller: their SVDs have the same registers and fields by name, at each chip's addresses, so the code is written
/// once with the names, and what differs is each chip's data, in its chip header (<see cref="HeaderFileName"/> lists it):
/// how many pins and banks, which IO MUX function is the GPIO matrix, the interrupt sources and the CPU interrupts they
/// are routed to, and the few helpers its core needs (interrupts off and on, routing, the wait for an interrupt). The
/// UARTs are not the same (the C5's has the _SYNC registers and REG_UPDATE, its clock in PCR; the S3's its clock in
/// UART_CLK_CONF), so each chip has its own; nor are the timer groups', the watchdogs' and the clocks' registers, which
/// stay in each chip's boot file.
/// <list type="bullet">
/// <item><see cref="HeaderFileName"/>: what the layer's files share: the GPIO block's banks, the per-pin registers, the
/// GPIO matrix's helpers for the buses (esp_pad, esp_connect_output, ...), and what the chip's header must define.</item>
/// <item><see cref="ChipGlueFileName"/>: written for the chip (<see cref="ChipHeader"/>): the include of its header.</item>
/// <item><see cref="RuntimeFileName"/>: chipsharp_chip_init, the pins, SYSTIMER's count, the delays, the clock, the registers.</item>
/// <item><see cref="EventsFileName"/>: the timer event (SYSTIMER's alarm 1) and the pin event (the GPIO edge interrupts).</item>
/// <item><see cref="UsbConsoleFileName"/>: the console on the USB Serial/JTAG port, Console.Read; and on UART0 too where
/// the chip's header says so (the ESP32-S3's).</item>
/// <item><see cref="FailuresFileName"/>: what a program does where .NET throws an exception, said on the console.</item>
/// </list>
/// The linker keeps of them only what a program uses.
/// </summary>
public static class EspressifRuntime
{
    /// <summary>The layer's header, which its files include.</summary>
    public const string HeaderFileName = "espressif.h";

    /// <summary>The header the layer includes for the chip's data, which <see cref="ChipHeader"/> writes.</summary>
    public const string ChipGlueFileName = "espressif_chip.h";

    /// <summary>The C file with the start-up, the pins, SYSTIMER's count and delays, the clock and the registers.</summary>
    public const string RuntimeFileName = "espressif_runtime.c";

    /// <summary>The C file with the timer and pin events.</summary>
    public const string EventsFileName = "espressif_events.c";

    /// <summary>The C file with the console on the USB Serial/JTAG controller, and Console.Read.</summary>
    public const string UsbConsoleFileName = "espressif_usb_console.c";

    /// <summary>The C file with what a program does where .NET throws an exception, said on the console.</summary>
    public const string FailuresFileName = "espressif_failures.c";

    /// <summary>The layer's files, in the order a build takes them.</summary>
    public static IReadOnlyList<string> FileNames { get; } =
        [HeaderFileName, RuntimeFileName, EventsFileName, UsbConsoleFileName, FailuresFileName];

    /// <summary>
    /// The layer's files for the chip whose header is <paramref name="chipHeader"/> (e.g. "esp32c5_chip.h", which the chip's
    /// runtime ships): <see cref="ChipHeader"/> and every file of <see cref="FileNames"/>.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Sources(string chipHeader) =>
        [ChipHeader(chipHeader), .. FileNames.Select(Source)];

    /// <summary>
    /// <see cref="ChipGlueFileName"/> for the chip: the include of <paramref name="chipHeader"/>, its data and helpers for
    /// the layer (espressif.h says what it defines).
    /// </summary>
    public static GeneratedFile ChipHeader(string chipHeader)
    {
        ArgumentException.ThrowIfNullOrEmpty(chipHeader);
        if (!chipHeader.EndsWith(".h", StringComparison.Ordinal) || chipHeader.IndexOfAny(['"', '\\', '/', '\n']) >= 0)
        {
            throw new ArgumentException($"'{chipHeader}' is not the name of a header file.", nameof(chipHeader));
        }

        return new GeneratedFile(ChipGlueFileName, $$"""
            // ChipSharp runtime for Espressif's chips: the chip whose data the shared layer (espressif.h) takes, written by
            // the chip's runtime (EspressifRuntime.ChipHeader).
            #ifndef ESPRESSIF_CHIP_H
            #define ESPRESSIF_CHIP_H

            #include "{{chipHeader}}"

            #endif

            """.ReplaceLineEndings("\n"));
    }

    /// <summary>One of the layer's files by name, e.g. <see cref="RuntimeFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(EspressifRuntime), fileName));
}
