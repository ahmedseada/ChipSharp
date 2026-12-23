namespace ChipSharp.Abstractions;

/// <summary>
/// A library's source tree in the tools' folder (OpenThread's, for a program that uses ThreadNetwork on the nRF52840:
/// <see cref="IThreadRuntime"/>), which a build compiles beside the program's own files
/// (<see cref="GeneratedCode.Libraries"/>): too many files, in folders of their own and partly C++, for
/// <see cref="GeneratedFile"/>s with flat names (as lwIP's are). The clang toolchain compiles each of the tree's files where
/// it is, with the target's flags and then the part's, keeps the objects in its build cache, and links them as a static
/// library: the program has only the files it uses.
/// </summary>
/// <param name="Name">What the objects and the messages call it, a plain file name, e.g. "openthread".</param>
/// <param name="Digest">
/// What the tree's headers are (a hash of them all), part of the build cache's key of every object: a changed header makes
/// every object again.
/// </param>
/// <param name="Headers">
/// ChipSharp's own headers for it, written into the build's folder, where the parts' <c>-I.</c> finds them; no file of the
/// program's has one of their names.
/// </param>
/// <param name="Parts">Its files, by the flags they need.</param>
public sealed record SourceLibrary(string Name, string Digest, IReadOnlyList<GeneratedFile> Headers,
    IReadOnlyList<SourceLibraryPart> Parts);

/// <summary>Files of a <see cref="SourceLibrary"/> that are compiled with the same flags.</summary>
/// <param name="Flags">Clang's, after the target's: the include folders, the settings (<c>-D</c>).</param>
/// <param name="Sources">Files of the tree, by their full paths: .c, or .cpp for C++.</param>
/// <param name="Files">
/// ChipSharp's own C files that need the same flags, written into the build's folder: linked as the runtime's files are,
/// whole, so that they may define what the runtime has a weak definition of (an interrupt's entry).
/// </param>
public sealed record SourceLibraryPart(IReadOnlyList<string> Flags, IReadOnlyList<string> Sources,
    IReadOnlyList<GeneratedFile> Files);
