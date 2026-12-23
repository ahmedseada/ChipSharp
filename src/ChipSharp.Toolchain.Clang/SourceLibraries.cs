using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// Compiles the source trees a program is built with (<see cref="SourceLibrary"/>: OpenThread's, for ThreadNetwork on the
/// nRF52840) and says how the linker takes their objects. Each file is compiled where it is, in the build's folder, several
/// at once; the build cache keeps the objects, so only a tree's first build takes long (about 430 files for OpenThread).
/// </summary>
internal static class SourceLibraries
{
    /// <summary>
    /// What a C++ file has besides the part's flags: C++17, and nothing that needs a C++ runtime (exceptions, type
    /// information, a lock around a static variable's start value).
    /// </summary>
    private static readonly string[] Cxx = ["-std=c++17", "-fno-exceptions", "-fno-rtti", "-fno-threadsafe-statics"];

    private static readonly string[] C = ["-std=gnu11"];

    /// <summary>
    /// The linker's inputs for <paramref name="code"/>'s trees, after the program's own objects: a response file each,
    /// <c>&lt;program&gt;.&lt;tree&gt;.rsp</c> in <paramref name="folder"/>, as hundreds of paths are longer than a Windows
    /// command line may be. In it ChipSharp's own files' objects come first, linked whole, then the tree's between lld's
    /// <c>--start-lib</c> and <c>--end-lib</c>: taken like a static library's members, only for what is still missing.
    /// <para>
    /// lld reads it, not clang (<c>-Wl,@file</c>, which clang hands on): clang would put its lines on lld's command line, and
    /// that is too long on Windows, so clang would write a response file of its own for lld, in the PC's ANSI code page
    /// (ResponseFileSupport::AtFileCurCP in its BareMetal.cpp), which lld reads as UTF-8: a user's folder with an accent in its
    /// name would not be found.
    /// </para>
    /// </summary>
    /// <param name="flags">Clang's for the target, which come before each part's.</param>
    /// <param name="run">Runs clang in the build's folder.</param>
    public static IReadOnlyList<string> Compile(string clang, IReadOnlyList<string> flags, GeneratedCode code, string folder,
        string program, ObjectCache? cache, SemaphoreSlim compiles, Func<string, IReadOnlyList<string>, string, Task> run)
    {
        var names = code.Files.Select(file => file.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inputs = new List<string>();
        foreach (var library in code.Libraries)
        {
            var own = library.Headers.Concat(library.Parts.SelectMany(part => part.Files)).ToList();
            if (own.Find(file => !names.Add(file.FileName)) is { } twice)
            {
                throw new ChipSharpException($"Two files of a build are named '{twice.FileName}', one of them for {library.Name}.");
            }

            foreach (var file in own)
            {
                File.WriteAllText(Path.Combine(folder, file.FileName), file.Content);
            }

            var headers = library.Headers.OrderBy(file => file.FileName, StringComparer.Ordinal)
                .SelectMany(file => new[] { file.FileName, file.Content }).Prepend(library.Digest).ToList();
            var jobs = library.Parts.SelectMany(part => part.Files.Select(file => (part.Flags, Source: file.FileName, Text: file.Content, Whole: true))
                .Concat(part.Sources.Select(path => (part.Flags, Source: path.Replace('\\', '/'), Text: File.ReadAllText(path), Whole: false)))).ToList();
            var objects = new string[jobs.Count];

            async Task CompileOne(int i)
            {
                var (own, source, text, _) = jobs[i];
                var file = string.Create(CultureInfo.InvariantCulture, $"{library.Name}-{i:000}-{Path.GetFileName(source)}.o");
                var isCxx = source.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase);
                List<string> arguments = [.. flags, .. isCxx ? Cxx : C, .. own, "-c", source, "-o", file];
                async Task Make()
                {
                    await compiles.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        await run(clang, arguments, folder).ConfigureAwait(false);
                    }
                    finally
                    {
                        compiles.Release();
                    }
                }

                objects[i] = Path.Combine(folder, file);
                if (cache is null)
                {
                    await Make().ConfigureAwait(false);
                }
                else
                {
                    objects[i] = await cache.GetAsync(ObjectCache.Key(clang, ".o", [.. arguments, text, .. headers]), objects[i], Make)
                        .ConfigureAwait(false);
                }
            }

            // the first file that fails is the error, as for the program's own
            Task.WhenAll(Enumerable.Range(0, jobs.Count).Select(i => Task.Run(() => CompileOne(i)))).GetAwaiter().GetResult();

            var list = new StringBuilder();
            foreach (var i in Enumerable.Range(0, jobs.Count).Where(i => jobs[i].Whole))
            {
                list.Append(Quoted(objects[i])).Append('\n');
            }

            list.Append("--start-lib\n");
            foreach (var i in Enumerable.Range(0, jobs.Count).Where(i => !jobs[i].Whole))
            {
                list.Append(Quoted(objects[i])).Append('\n');
            }

            list.Append("--end-lib\n");
            var response = $"{program.Replace(',', '_')}.{library.Name}.rsp";      // -Wl, splits its arguments at a comma
            File.WriteAllText(Path.Combine(folder, response), list.ToString());
            inputs.Add("-Wl,@" + response);
        }

        return inputs;
    }

    /// <summary>
    /// A path as lld reads it from a response file, by Windows' rules or by a Unix shell's: in quotes, with forward slashes
    /// (which Windows takes too), so that nothing in it needs an escape.
    /// </summary>
    private static string Quoted(string path) => $"\"{(OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path)}\"";
}
