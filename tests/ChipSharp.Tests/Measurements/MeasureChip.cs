using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Sdcc;

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// How a chip's programs run: on the PC itself, in chipsim (in process), in rp2040js (chipsim's port of it, in process,
/// with tools/rp2040-sim/run.mjs's options) or in avr8js (Node.js).
/// </summary>
internal enum MeasureSimulator
{
    None,
    Chipsim,
    Rp2040js,
    Avr8js,
}

/// <summary>
/// A chip the measurements are taken on: its target (as shipped, its clang or SDCC flags as they are: the CH32V003 at -Os,
/// the Pico and the ESP32-C5 at -O2, the Uno at -Os, the STM8S103 with SDCC's --opt-code-size), the simulator that runs
/// it and its CPU's clock there (every engine runs on the same simulated clock), where its console's bytes come out, the
/// examples that are its own (examples/&lt;prefix&gt;*), and the memory a build may take when the program does not fit
/// (<paramref name="Unbounded"/>: the regions of the target file made bigger, so that a program too big for the chip is
/// still linked and measured, never run).
/// </summary>
internal sealed record MeasureChip(string Name, string Target, MeasureSimulator Simulator, string? ChipsimName, long ClockHz,
    string? Console, string? ExamplePrefix, string Unbounded)
{
    /// <summary>The chips, in the order the summary lists them. The PFS154 is left out: it has no engine to compare.</summary>
    public static IReadOnlyList<MeasureChip> All { get; } =
    [
        new("host", "host", MeasureSimulator.None, null, 0, null, null, ""),
        new("pico", "pico", MeasureSimulator.Rp2040js, null, 125_000_000, "UART0", "pico-", ""),
        new("uno", "uno", MeasureSimulator.Avr8js, null, 16_000_000, "USART0", "uno-",
            """{ "flash": { "size": "256K" }, "ram": { "size": "30K" } }"""),
        new("stm8", "stm8s103-board", MeasureSimulator.Chipsim, "stm8s103", 16_000_000, "UART1", "stm8-",
            """{ "flash": { "size": "32K" }, "ram": { "size": "6K" } }"""),
        new("esp32c5", "esp32c5-devkitc", MeasureSimulator.Chipsim, "esp32c5", 48_000_000, "USB", "esp32c5-",
            """{ "sram": { "size": "4M" } }"""),
        new("ch32v003", "ch32v003-evt", MeasureSimulator.Chipsim, "ch32v003", 48_000_000, "USART1", "ch32v003-",
            """{ "flash": { "size": "1M" }, "sram": { "size": "64K" } }"""),
    ];

    public static MeasureChip Get(string name) =>
        All.SingleOrDefault(chip => string.Equals(chip.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"There is no chip '{name}' to measure on: {string.Join(", ", All.Select(c => c.Name))}.");

    /// <summary>The target a program too big for the chip is linked for: its own, with <see cref="Unbounded"/>'s memory.</summary>
    public string UnboundedTarget => Target + "-unbounded";

    /// <summary>True for the PC: its program's size is the .exe's, its speed the wall clock's (not simulated cycles).</summary>
    public bool IsHost => Simulator == MeasureSimulator.None;

    /// <summary>The SDCC chip: its program's parts are read from SDCC's map and objects, not ld.lld's map.</summary>
    public bool IsSdcc => Name == "stm8";

    /// <summary>
    /// Whether the address a stack pointer starts at is the stack's top (ARM, RISC-V: a push stores below it) or one below it
    /// (AVR, STM8: a push stores at it, then decrements it).
    /// </summary>
    public bool PushStoresAtStackPointer => Name is "uno" or "stm8";

    /// <summary>Why this chip cannot be measured on this PC (a toolchain or simulator missing); null when it can.</summary>
    public string? Missing => Name switch
    {
        "host" or "esp32c5" or "ch32v003" => PicoTools.MissingLlvm.Value,
        "pico" => PicoTools.MissingSimulator.Value,
        "uno" => AvrTools.MissingSimulator.Value,
        "stm8" => SdccInstall.Missing.Value,
        _ => null,
    };

    public override string ToString() => Name;
}
