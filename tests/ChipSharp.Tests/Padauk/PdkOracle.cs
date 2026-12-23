using System.Diagnostics;
using System.Globalization;
using ChipSharp.Toolchain.Padauk;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// SDCC's assemblers as the oracle of ChipSharp's own Padauk assembler: a file assembled by sdaspdk13, sdaspdk14 or
/// sdaspdk15 (SDCC 4.6.0, run as a program: its output is facts, its code is not used) and by <see cref="PdkAssembler"/>
/// must give the same words in each area, the same symbols and the same relocations, once sdaspdk's bytes of program
/// memory are counted as words.
/// </summary>
internal static class PdkOracle
{
    /// <summary>sdas&lt;port&gt; next to the sdcc the SDCC toolchain finds.</summary>
    public static string Assembler(string port)
    {
        var sdcc = new SdccToolchain().FindSdcc();
        return Path.Combine(Path.GetDirectoryName(sdcc)!, "sdas" + port + (OperatingSystem.IsWindows() ? ".exe" : ""));
    }

    /// <summary>Assembles <paramref name="file"/> in <paramref name="folder"/> with sdaspdk's flags of SDCC's toolchain.</summary>
    public static AsxxxxObject Assemble(string assembler, string folder, string file)
    {
        var rel = Path.ChangeExtension(file, ".rel");
        var start = new ProcessStartInfo(assembler)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "-plosgffw", rel, file })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(assembler)} {file}: {output.Result}{errors}");
        }

        return AsxxxxObject.Parse(File.ReadAllText(Path.Combine(folder, rel)));
    }

    /// <summary>Every difference between ChipSharp's object of a file and sdaspdk's; none when they agree.</summary>
    public static List<string> Differences(PdkObject mine, AsxxxxObject theirs)
    {
        var differences = new List<string>();
        void Differ(string what) => differences.Add($"{mine.FileName}: {what}");
        if (mine.Module != theirs.Module)
        {
            Differ($"module {mine.Module}, sdaspdk's {theirs.Module}");
        }

        var sections = mine.Sections.Where(section => section.Size > 0).ToDictionary(section => section.Area, StringComparer.Ordinal);
        var areas = theirs.Areas.Where(area => area.Size > 0).ToDictionary(area => area.Name, StringComparer.Ordinal);
        foreach (var name in sections.Keys.Union(areas.Keys))
        {
            if (!sections.TryGetValue(name, out var section) || !areas.TryGetValue(name, out var area))
            {
                Differ($"area {name} is only in {(section is null ? "sdaspdk's" : "ChipSharp's")}");
                continue;
            }

            var bytes = section.IsCode ? section.Words.Count * 2 : section.Bytes;
            if (bytes != area.Size)
            {
                Differ($"{name} has {bytes} bytes, sdaspdk's {area.Size}");
                continue;
            }

            if (!section.IsCode)
            {
                continue;
            }

            for (var word = 0; word < section.Words.Count; word++)
            {
                var theirWord = area.Words.GetValueOrDefault(word);
                if (section.Words[word] != theirWord)
                {
                    Differ(string.Create(CultureInfo.InvariantCulture,
                        $"{name} word {word}: 0x{section.Words[word]:x4}, sdaspdk's 0x{theirWord:x4}"));
                }
            }

            var ours = section.Relocations.Select(relocation => Text(relocation.Offset, relocation.Symbol is not null,
                relocation.Symbol ?? mine.Sections[relocation.Section].Area, relocation.Addend, Select(relocation.Select)));
            var theirsRelocations = area.Relocations.Select(relocation => Text(relocation.Word, relocation.OfSymbol,
                relocation.Target,
                // an area's offset into program memory: sdaspdk's in bytes, ChipSharp's in words
                !relocation.OfSymbol && sections.TryGetValue(relocation.Target, out var target) && target.IsCode
                    ? relocation.Addend / 2
                    : relocation.Addend,
                relocation.Select));
            foreach (var extra in ours.Except(theirsRelocations))
            {
                Differ($"{name}: ChipSharp's relocation {extra} is not sdaspdk's");
            }

            foreach (var missing in theirsRelocations.Except(ours))
            {
                Differ($"{name}: sdaspdk's relocation {missing} is not ChipSharp's");
            }
        }

        var exports = mine.Exports.Select(export => (export.Name,
            Area: export.Section < 0 ? null : mine.Sections[export.Section].Area, export.Value));
        var defined = theirs.Symbols.Where(symbol => symbol.Defined && symbol.Name != ".__.ABS.").Select(symbol => (symbol.Name,
            symbol.Area,
            Value: symbol.Area is { } area && sections.TryGetValue(area, out var section) && section.IsCode
                ? symbol.Value / 2
                : symbol.Value));
        foreach (var extra in exports.Except(defined))
        {
            Differ($"ChipSharp gives {extra}, sdaspdk does not");
        }

        foreach (var missing in defined.Except(exports))
        {
            Differ($"sdaspdk gives {missing}, ChipSharp does not");
        }

        var imports = theirs.Symbols.Where(symbol => !symbol.Defined).Select(symbol => symbol.Name).ToHashSet(StringComparer.Ordinal);
        if (!imports.SetEquals(mine.Imports))
        {
            Differ($"takes {string.Join(", ", mine.Imports.Order(StringComparer.Ordinal))}; sdaspdk's " +
                string.Join(", ", imports.Order(StringComparer.Ordinal)));
        }

        return differences;
    }

    private static char Select(PdkSelect select) => select switch
    {
        PdkSelect.Low => '<',
        PdkSelect.High => '>',
        _ => ' ',
    };

    private static string Text(int word, bool ofSymbol, string target, int addend, char select) =>
        string.Create(CultureInfo.InvariantCulture, $"[word {word}: {select}{(ofSymbol ? "symbol" : "area")} {target}{addend:+0;-0;+0}]");
}
