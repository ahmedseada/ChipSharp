using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Xtensa;

namespace ChipSharp.Runtime.Esp32;

/// <summary>
/// The runtime of Espressif ESP32 programs (target "esp32" and its boards, e.g. "esp32-devkitc"): the Xtensa runtime
/// (<see cref="XtensaRuntime"/>: the vectors with the window handlers, the level-1 interrupt and exception entry and its
/// dispatch, the reset handler, the helpers, float math, the failure stop) plus what this chip needs, which implements
/// the hardware contract (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="BootFileName"/>: <c>chipsharp_chip_boot</c>, the chip's first steps (before .data and .bss): the
/// watchdogs the ROM leaves running stopped, and core 1 kept in reset.</item>
/// <item><see cref="AppDescFileName"/>: the 256-byte <c>esp_app_desc_t</c> that opens the image's lowest-addressed segment
/// (the target's "link.head", first in DRAM), which makes the image an app ESP-IDF's bootloader starts; the ROM ignores it.</item>
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupt sources and pins, as ChipSharp.Chips writes them from Espressif's SVD and chips/esp32.json
/// (src/ChipSharp.Chips/Generated).</item>
/// </list>
/// The program runs from IRAM and DRAM, where the ROM loads it: the image at flash offset 0x1000, every segment loaded where it runs, its entry <c>chipsharp_reset</c>
/// (targets/chip/esp32.json says how and why). The pins, the clock, the console and the rest of the contract come with
/// the runtime of the milestone's wave 1.
/// </summary>
public sealed class Esp32Runtime : IArchRuntime
{
    /// <summary>The C file with the chip's first steps, chipsharp_chip_boot.</summary>
    public const string BootFileName = "esp32_boot.c";

    /// <summary>The C file with the application description (ESP-IDF's esp_app_desc_t), shared by the ESP32 and the ESP32-S3.</summary>
    public const string AppDescFileName = "esp32_app_desc.c";

    /// <summary>The chip's registers (ChipSharp.Chips, from Espressif's SVD and chips/esp32.json).</summary>
    public const string RegistersFileName = "esp32_registers.h";

    /// <summary>The chip's interrupt sources, which the interrupt matrix routes to the CPU's interrupts.</summary>
    public const string InterruptsFileName = "esp32_interrupts.h";

    /// <summary>The chip's pins, their IO MUX functions, the GPIO ports' registers.</summary>
    public const string PinsFileName = "esp32_pins.h";

    private readonly XtensaRuntime _xtensa = new();

    public string Name => "esp32";

    /// <summary>The Xtensa start-up and helpers (with the heap, for a target with one), the chip's first steps and its headers.</summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            .. _xtensa.Startup(target).Files,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), Source(BootFileName), Source(AppDescFileName),
        ]);
    }

    /// <summary>The Xtensa runtime's level-1 interrupt dispatch (the core's 32 interrupts, the target's "vectors").</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _xtensa.InterruptEntry(target);

    /// <summary>The Xtensa runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _xtensa.Atomics(target);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="BootFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Esp32Runtime), fileName));
}
