using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;

namespace ChipSharp.Build;

/// <summary>What a build wrote.</summary>
/// <param name="OutputPath">
/// The file to run or flash, in the output folder: the linked program (e.g. Square.exe), or the image when the target
/// packages one (e.g. Blink.uf2).
/// </param>
/// <param name="IntermediatePaths">
/// The files kept with <see cref="BuildOptions.KeepIntermediates"/>, in the order they were written; empty without it.
/// </param>
/// <param name="Target">The target the program was built for, with everything it inherits merged in.</param>
/// <param name="Memory">How much of the target's flash and RAM the program takes (for a PC, how big it is).</param>
public sealed record BuildResult(string OutputPath, IReadOnlyList<string> IntermediatePaths, TargetDescription Target,
    MemoryReport Memory)
{
    /// <summary>
    /// The places whose result in .NET depends on the PC's language settings, where the program's is the same
    /// everywhere (see <see cref="AnalysisResult.Notes"/>): they do not stop a build. Empty when there are none.
    /// </summary>
    public IReadOnlyList<Note> Notes { get; init; } = [];

    /// <summary>The target's extra images (<see cref="IImageFormat.Variants"/>) written beside <see cref="OutputPath"/>, with what each is for.</summary>
    public IReadOnlyList<(string Path, ImageVariant Variant)> Variants { get; init; } = [];

    /// <summary>The file <c>chipsharp flash</c> writes: the extra image that says so, else <see cref="OutputPath"/>.</summary>
    public string FlashPath => Variants.FirstOrDefault(v => v.Variant.Flashed).Path ?? OutputPath;

    /// <summary>One line that says which file is for what, when there is more than one image; else null.</summary>
    public string? ImagesLine => Variants.Count == 0
        ? null
        : string.Join("; ", Variants.Select(v => $"{System.IO.Path.GetFileName(v.Path)}: {v.Variant.Meaning}")
            .Prepend($"{System.IO.Path.GetFileName(OutputPath)}: {MainMeaning}"));

    /// <summary>What the main image is for, when there are extra ones.</summary>
    public string MainMeaning { get; init; } = "";

    /// <summary>
    /// Which build a board that has two made, and the CPU's clock it runs at: on a board whose chip file has an "espIdf"
    /// block (src/ChipSharp.Abstractions/EspIdfBuild.cs), "esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi
    /// (the CPU at 160 MHz)" or "esp32s3-devkitc: the freestanding build, as the program uses no ESP-IDF feature (the CPU
    /// at 40 MHz)" (the owner's decision of 2026-11-29: the build says which, with the clock and the size); null on every
    /// other board.
    /// </summary>
    public string? BuildLine { get; init; }

    /// <summary>For a program that uses ChipSharp.Hardware.Storage: where its area is; else null.</summary>
    public StorageReport? Storage { get; init; }

    /// <summary>The <see cref="Notes"/> by difference, as <c>chipsharp build</c> prints them.</summary>
    public IReadOnlyList<NoteGroup> NoteGroups { get; init; } = [];

    /// <summary>The toolchain's lines, printed with the notes: a compiler that is not setup's pinned version (<see cref="ToolNotice"/>).</summary>
    public IReadOnlyList<string> ToolNotes { get; init; } = [];

    /// <summary>
    /// The places that give a pin the target allows with a caveat, and the arrays too big for the stack it reserves (see
    /// <see cref="AnalysisResult.Warnings"/>): they do not stop a build. Empty when there are none.
    /// </summary>
    public IReadOnlyList<Note> Warnings { get; init; } = [];

    /// <summary>The <see cref="Warnings"/> by pin and by array's size, as <c>chipsharp build</c> prints them.</summary>
    public IReadOnlyList<NoteGroup> WarningGroups { get; init; } = [];
}
