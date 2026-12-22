using System.Security.Cryptography;
using System.Text.Json;
using ChipSharp.Abstractions;
using ChipSharp.Tests.Pico;
using Xunit.Sdk;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The runs of tests/scenarios/avr-boot (its README says how they were recorded): chipsim runs a board's real bootloader
/// (--boot), and a recorded TCP session (chipsharp flash's, a terminal's) is played back into it: what it prints, its exit
/// code, the serial port's bytes and the flash's SHA-256 at the end are the recording's. Caterina is in the repository;
/// Optiboot and ATmegaBOOT, GPL-2.0-or-later, are not: they come from setup's tool arduino-avr-core
/// (`chipsharp setup -t uno --with-emulators`), each checked by its SHA-256, and their runs are skipped without it.
/// </summary>
public sealed class AvrBootScenarioTests
{
    private static readonly string Folder = Path.Combine(Repository.Root, "tests", "scenarios", "avr-boot");

    /// <summary>The runs of a bootloader the repository holds (Caterina).</summary>
    public static TheoryData<string> OwnIds { get; } = [.. Ids(archived: false)];

    /// <summary>The runs of a bootloader from Arduino's AVR core (Optiboot, ATmegaBOOT).</summary>
    public static TheoryData<string> ArchivedIds { get; } = [.. Ids(archived: true)];

    [Theory]
    [MemberData(nameof(OwnIds))]
    public void A_bootloader_run_from_the_repository_does_what_was_recorded(string id) => Check(id);

    [GplBootloaderTheory]
    [MemberData(nameof(ArchivedIds))]
    public void A_bootloader_run_from_Arduinos_AVR_core_does_what_was_recorded(string id) => Check(id);

    private static void Check(string id)
    {
        var row = Rows().Single(row => row.GetProperty("id").GetString() == id);
        var bootloader = Bootloader(row.GetProperty("bootloader").GetString()!);
        var work = Directory.CreateTempSubdirectory($"chipsharp-avr-boot-{id}-").FullName;
        try
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["{bootloader}"] = bootloader,
                ["{usart0}"] = Path.Combine(work, "usart0.bin"),
                ["{usb-file}"] = Path.Combine(work, "usb-file.bin"),
                ["{flash-file}"] = Path.Combine(work, "flash.bin"),
            };
            if (row.TryGetProperty("image", out var image) && image.GetString() is { } relative)
            {
                files["{image}"] = Path.GetFullPath(Path.Combine(Folder, relative));
            }

            foreach (var input in row.GetProperty("inputs").EnumerateObject())
            {
                files[$"{{input:{input.Name}}}"] = Path.Combine(Folder, input.Value.GetString()!);
            }

            string[] arguments =
            [
                row.GetProperty("chip").GetString()!,
                .. row.GetProperty("args").EnumerateArray().Select(argument => AvrScenarioTests.Fill(argument.GetString()!, files)),
            ];
            var (exitCode, output, errors) = AvrScenarioTests.Run(arguments);
            output = AvrScenarioTests.Placeholders(output, files);

            var expected = row.GetProperty("expected");
            var printed = AvrScenarioTests.Text(Path.Combine(Folder, expected.GetProperty("stdout").GetString()!));
            Assert.True(printed == output, $"Boot scenario {id} printed other lines: {AvrScenarioTests.FirstDifference(printed, output)}");
            Assert.Equal(row.GetProperty("exit").GetInt32(), exitCode);
            Assert.Equal("", errors);
            Assert.Equal(row.GetProperty("flash_sha256").GetString(), Sha256(files["{flash-file}"]));
            foreach (var (key, placeholder) in new[] { ("usart0", "{usart0}"), ("usb-file", "{usb-file}") })
            {
                if (expected.TryGetProperty(key, out var file))
                {
                    Assert.True(File.ReadAllBytes(Path.Combine(Folder, file.GetString()!)).AsSpan()
                        .SequenceEqual(File.ReadAllBytes(files[placeholder])), $"Boot scenario {id} wrote other {key} bytes.");
                }
            }
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private static IEnumerable<JsonElement> Rows() =>
        File.ReadLines(Path.Combine(Folder, "scenarios.jsonl")).Where(line => line.Length > 0)
            .Select(line => JsonDocument.Parse(line).RootElement);

    private static JsonElement Bootloaders() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder, "bootloaders.json"))).RootElement;

    private static IEnumerable<string> Ids(bool archived) =>
        Rows().Where(row => Bootloaders().GetProperty(row.GetProperty("bootloader").GetString()!).TryGetProperty("archive", out _) == archived)
            .Select(row => row.GetProperty("id").GetString()!);

    /// <summary>The bootloader's file, checked by its SHA-256: the repository's, or in setup's arduino-avr-core.</summary>
    private static string Bootloader(string name)
    {
        var entry = Bootloaders().GetProperty(name);
        var path = entry.TryGetProperty("file", out var file)
            ? Path.Combine(Folder, file.GetString()!)
            : InstalledTools.Find(entry.GetProperty("archive").GetProperty("tool").GetString()!, Environment.GetEnvironmentVariable) is { } tool
                ? Path.Combine(tool.Folder, entry.GetProperty("archive").GetProperty("path").GetString()!)
                : throw new InvalidOperationException(entry.GetProperty("missing").GetString());
        Assert.True(File.Exists(path), entry.GetProperty("missing").GetString());
        Assert.Equal(entry.GetProperty("sha256").GetString(), Sha256(path));
        return path;
    }

    private static string Sha256(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}

/// <summary>
/// A run of Optiboot or ATmegaBOOT, which are GPL-2.0-or-later and so not in the repository: skipped, with the reason,
/// on a machine without setup's tool arduino-avr-core (Arduino's AVR core, which has them).
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class GplBootloaderTheoryAttribute : TheoryAttribute
{
    public GplBootloaderTheoryAttribute()
    {
        if (InstalledTools.Find("arduino-avr-core", Environment.GetEnvironmentVariable) is null)
        {
            Skip = "Optiboot and ATmegaBOOT (GPL-2.0-or-later) are not in the repository: chipsharp setup -t uno "
                + "--with-emulators installs Arduino's AVR core 1.8.8 (the tool arduino-avr-core), which has them.";
        }
    }
}
