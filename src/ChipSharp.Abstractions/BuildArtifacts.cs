namespace ChipSharp.Abstractions;

/// <summary>One file a code generator or runtime wrote, e.g. "program.ll" (LLVM IR) or "startup.S".</summary>
public sealed record GeneratedFile(string FileName, string Content)
{
    /// <summary>
    /// True for a runtime's file the program may use nothing of: a toolchain whose linker keeps every file it is given
    /// whole (SDCC's) puts it in a library, from which the linker takes it only for a symbol nothing else defines, so a
    /// program has only the files it uses, and a definition of another file takes the place of a library file's (as a
    /// weak symbol's elsewhere). The clang toolchain links every file and drops what nothing uses (--gc-sections).
    /// </summary>
    public bool Library { get; init; }
}

/// <summary>What a code generator produced for one program.</summary>
public sealed record GeneratedCode(IReadOnlyList<GeneratedFile> Files)
{
    /// <summary>
    /// The bytes of the program's bytecode, for a build the VM runs (engine "interpreter"), which the memory report
    /// gives apart from the VM's code; null for native code.
    /// </summary>
    public int? BytecodeBytes { get; init; }

    /// <summary>
    /// The source trees the program is built with beside its files (OpenThread's, for ThreadNetwork on the nRF52840); none
    /// for every other program.
    /// </summary>
    public IReadOnlyList<SourceLibrary> Libraries { get; init; } = [];
}

/// <summary>A linked program ready to package, e.g. an .elf file.</summary>
public sealed record LinkedBinary(string Path)
{
    /// <summary>
    /// Other files the toolchain wrote beside <see cref="Path"/> that are worth keeping with the program's intermediates
    /// (e.g. ESP-IDF's log of the build); none by default.
    /// </summary>
    public IReadOnlyList<string> Companions { get; init; } = [];

    /// <summary>
    /// Lines the build prints with its notes: a compiler that is not the version chipsharp setup pins
    /// (<see cref="ToolNotice"/>); none by default.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>Source files an architecture runtime contributes to the build.</summary>
public sealed record RuntimeSources(IReadOnlyList<GeneratedFile> Files);

/// <summary>Where and how to flash.</summary>
/// <param name="Port">
/// Where the board is, as its flasher names it: a serial port for avrdude (COM5), the drive (or folder) of a UF2 boot
/// loader for uf2-copy (E:\), the Easy PDK programmer's serial port for easypdkprog (COM7), the ST-LINK's serial number
/// for stm8flash, the USB programmer's serial number for ChipSharp's own USB flashers (wch-link, micronucleus-usb), when
/// more than one is plugged in. Null: the flasher finds it, and says which it found, or why it cannot.
/// </param>
/// <param name="Programmer">
/// The ISP programmer to write the chip through in place of the target's own (<c>chipsharp flash --programmer</c>), for
/// a board whose chip has no bootloader: "usbasp", a USBASP on USB, for avrdude's ISP targets (attiny85,
/// atmega328p-bare). Null: the target's own programmer (its "avrdude.programmer").
/// </param>
/// <param name="Flasher">
/// The flasher to use in place of the one the target names (<c>chipsharp flash --flasher</c>): another registered
/// flasher that writes the same board: the outside tool one of ChipSharp's own flashers replaced, such as "wlink" for the
/// CH32V003, whose target names ChipSharp's own "wch-link". Null: the target's own (its "flasher").
/// </param>
public sealed record FlashOptions(string? Port = null, string? Programmer = null, string? Flasher = null);

/// <summary>Progress of a flash: what it is doing and how far (0 to 1).</summary>
public sealed record FlashProgress(string Stage, double Fraction);
