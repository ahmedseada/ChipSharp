using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.CBackend;

namespace ChipSharp.Tests.Backends;

/// <summary>
/// A target the backend conformance suite builds every program for (<see cref="BackendConformanceTests"/>): the PC through
/// one of ChipSharp's code generators, or a chip through one, run in its simulator. <paramref name="Chip"/> is the
/// simulator's name for the chip (chipsim's pfs154, stm8s103, esp32c5, ch32v003, esp32, esp32s3; QEMU's qemu:esp32,
/// qemu:esp32s3), null for the PC.
/// </summary>
internal sealed record BackendTarget(string Name, string Backend, string? Chip)
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>
    /// The shipped target; a chip's with a console, which the tests' startup has (<see cref="ChipConsole"/>) and its
    /// runtime is to have. The PFS154 keeps 16 of its 128 bytes of RAM for the stack, not the 48 the target reserves for a
    /// timer event that arrives while a pin is written: the programs are shallow, and the tests' own startup and console
    /// take RAM.
    /// </summary>
    public TargetDescription Load() => Chip is null ? Shipped.Load(Target) : Chip == "pfs154"
        ? CSdcc.WithStack(CSdcc.With(Shipped.Load(Target), "console", "true"), "16")
        : CSdcc.With(Shipped.Load(Target), "console", "true");

    /// <summary>A chip built through C and SDCC (not the ESP32-C5, which the llvm code generator builds).</summary>
    public bool IsSdcc => Chip is not null && Backend == "c";

    /// <summary>The shipped target built: <see cref="Name"/>, unless the name says another engine (e.g. "esp32c5-devkitc+vm").</summary>
    public string Target { get; init; } = Name;

    /// <summary>The engine of the build (<c>chipsharp build --engine</c>): null for the target's own.</summary>
    public string? Engine { get; init; }

    public override string ToString() => Name;
}

/// <summary>
/// Every backend ChipSharp has, by the targets it builds for: each program of every corpus goes through each, on the PC
/// and on the simulated chips, and must print what .NET prints. A new code generator adds its targets here, and the
/// programs it cannot take yet to <see cref="BackendSkips"/>, with why.
/// </summary>
internal static class BackendTargets
{
    public static IReadOnlyList<BackendTarget> All { get; } =
    [
        // the PC: the llvm code generator, the C one; clang and the windows-x64 runtime
        new("host", "llvm", null),
        new("host-c", "c", null),
        // the PC again, the program in ChipSharp's bytecode run by the C VM (the engine "interpreter", M8)
        new("host-vm", "vm", null),

        // the PC through the bytecode code generator (the interpreter engine's), the image run in ChipSharp.Bytecode's
        // reference VM, which checks the emitter apart from the C VM
        new("host-bytecode", "bytecode", null),

        // the SDCC chips: the C code generator and SDCC, in chipsim, with the tests' startup and console
        new("pfs154-bare", "c", "pfs154"),
        new("stm8s103-board", "c", "stm8s103"),

        // the ESP32-C5 (M4): the llvm code generator for riscv32 and the esp32c5 runtime, built as chipsharp build builds
        // it, in chipsim's esp32c5 (the console is the USB Serial/JTAG port)
        new("esp32c5-devkitc", "llvm", "esp32c5"),
        // the ESP32-C5 again, the program in ChipSharp's bytecode run by the C VM (the engine "interpreter", M8)
        new("esp32c5-devkitc+vm", "vm", "esp32c5") { Target = "esp32c5-devkitc", Engine = "interpreter" },

        // the CH32V003 (M5): the llvm code generator for riscv32 with the ilp32e ABI, the riscv32e and ch32v003 runtimes,
        // in chipsim's ch32v003 (the console is USART1)
        new("ch32v003-evt", "llvm", "ch32v003"),

        // the VM's images of 2-byte pointers (M8), as chipsharp build --engine interpreter builds them, with the chips'
        // own runtimes and consoles: the Uno (the AVR's VM reads the image and its constants from flash, by LPM), in
        // avr8js, its console USART0; the STM8S103 (big-endian, the VM compiled by SDCC), in chipsim, its console UART1
        new("uno+vm", "vm", "atmega328p") { Target = "uno", Engine = "interpreter" },
        new("stm8s103-board+vm", "vm", "stm8s103") { Target = "stm8s103-board", Engine = "interpreter" },

        // the Arduino Nano: the Uno's chip at the Uno's clock, 30 KB of its flash the program's (the Uno's 31.5), in avr8js
        // with its console on USART0: the llvm code generator, as chipsharp build -t nano builds it (the Uno's own run of
        // the corpora through llvm is UnoProgramTests), and the VM, as on the Uno
        new("nano", "llvm", "atmega328p"),
        new("nano+vm", "vm", "atmega328p") { Target = "nano", Engine = "interpreter" },

        // the ESP32 and the ESP32-S3 (milestone Xtensa): the llvm code generator for xtensa, the xtensa runtime and the
        // chip's, in chipsim's esp32 and esp32s3, with the runtimes' own consoles (the ESP32's UART0; the S3's UART0 and
        // its USB port) and heaps (XtensaBuild.Heap for a board without one)
        new("esp32-devkitc", "llvm", "esp32"),
        new("esp32s3-devkitc", "llvm", "esp32s3"),

        // the ESP32 and the ESP32-S3 again, run in Espressif's QEMU (the console is UART0): built as chipsharp build builds
        // them once their runtimes implement the hardware contract, until then with the tests' console on UART0 and the
        // heap of XtensaBuild.Heap
        new("esp32-devkitc+qemu", "llvm", "qemu:esp32") { Target = "esp32-devkitc" },
        new("esp32s3-devkitc+qemu", "llvm", "qemu:esp32s3") { Target = "esp32s3-devkitc" },
    ];

    public static BackendTarget Get(string name) => All.Single(target => target.Name == name);
}
