using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Rp2;

/// <summary>
/// The recorded runs of tests/scenarios/rp2040, rp2350 and two-chips (each folder's README says how they were recorded
/// from the Node simulators): a row run again in chipsim, in this process, and compared with what Node printed and wrote
/// (<see cref="Differences"/>).
/// </summary>
internal static partial class Rp2Scenarios
{
    /// <summary>tests/scenarios.</summary>
    public static string Root => Path.Combine(Repository.Root, "tests", "scenarios");

    /// <summary>The rows of a folder of <see cref="Root"/>: its scenarios.jsonl's (the tests' runs), then its docs.jsonl's (the documented commands).</summary>
    public static IEnumerable<JsonElement> Rows(string folder) =>
        new[] { "scenarios.jsonl", "docs.jsonl" }.Select(file => Path.Combine(Root, folder, file)).Where(File.Exists)
            .SelectMany(File.ReadLines).Where(line => line.Length > 0).Select(line => JsonDocument.Parse(line).RootElement);

    /// <summary>The row of <paramref name="folder"/> with this id (the tests' runs are 0001 on, the documented commands d001 on).</summary>
    public static JsonElement Row(string folder, string id) => Rows(folder).Single(row => Id(row) == id);

    public static string Id(JsonElement row) => row.GetProperty("id").GetString()!;

    /// <summary>Whether the run has an RP2350 (whose boot ROM chipsim needs): its chip, or one of a two-chips run's.</summary>
    public static bool HasRp2350(JsonElement row) =>
        (row.TryGetProperty("chip", out var chip) && chip.GetString() == "rp2350")
        || (row.TryGetProperty("chips", out var chips) && chips.EnumerateArray().Any(name => name.GetString() == "rp2350"));

    /// <summary>Whether the run has a part on the PC's own sockets ("pcSockets": an ESP-AT modem, a W5500): compared without its times.</summary>
    public static bool OnPcSockets(JsonElement row) =>
        row.TryGetProperty("pcSockets", out var sockets) && sockets.ValueKind == JsonValueKind.True;

    /// <summary>
    /// Runs <paramref name="row"/> of <paramref name="folder"/> in chipsim (`chipsim rp2040`, `rp2350` or `two-chips`, as
    /// the row's chip and script say), in this process, in a folder of its own, and compares it with the recording: its
    /// standard output (a run on the PC's sockets without the times at the start of its lines), its standard error but
    /// for the time of day ConsoleLogger starts a line with, its exit code, and every file: each the run wrote, byte for
    /// byte (a PNG by its IHDR and its pixels, as .NET's deflate and Node's zlib pack the same pixels otherwise), and none
    /// it did not. The differences, a line each; empty when there are none.
    /// </summary>
    public static string Differences(string folder, JsonElement row)
    {
        var work = Directory.CreateTempSubdirectory($"chipsharp-rp2-scenario-{folder}-{Id(row)}-").FullName;
        try
        {
            return Differences(Path.Combine(Root, folder), row, work);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private static string Differences(string root, JsonElement row, string work)
    {
        // the placeholders of the row's arguments: the programs, the files the test made, each {output:<name>} a device writes
        var places = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["{uart0}"] = Path.Combine(work, "uart0.bin"),
            ["{usb-file}"] = Path.Combine(work, "usb-file.bin"),
            ["{flash-file}"] = Path.Combine(work, "flash-file.bin"),
            ["{profile}"] = Path.Combine(work, "profile.json"),
        };
        if (row.TryGetProperty("program", out var program))
        {
            places["{program}"] = Path.Combine(root, program.GetString()!);
        }

        if (row.TryGetProperty("programs", out var programs))
        {
            // a two-chips run's: the controller's, then the device's
            var both = programs.EnumerateArray().Select(path => Path.Combine(root, path.GetString()!)).ToList();
            places["{program:A}"] = both[0];
            if (both.Count > 1)
            {
                places["{program:B}"] = both[1];
            }
        }

        var inputs = row.GetProperty("inputs");
        foreach (var input in inputs.EnumerateObject())
        {
            var bytes = Read(Path.Combine(root, input.Value.GetString()!));
            if (input.Name == "flash-file")
            {
                File.WriteAllBytes(places["{flash-file}"], bytes);
                continue;
            }

            // a file the run only reads ({input:<name>}), or one a device's option names that the test had made ({output:<name>})
            var path = Path.Combine(work, input.Name + ".bin");
            File.WriteAllBytes(path, bytes);
            places[$"{{input:{input.Name}}}"] = path;
            places[$"{{output:{input.Name}}}"] = path;
        }

        var arguments = row.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()!).ToList();
        foreach (var argument in arguments)
        {
            foreach (Match output in OutputPlaceholder().Matches(argument))
            {
                places.TryAdd(output.Value, Path.Combine(work, output.Groups[1].Value + ".bin"));
            }
        }

        var command = row.TryGetProperty("script", out var script) && script.GetString() == "two-chips.mjs" ? "two-chips"
            : row.GetProperty("chip").GetString()!;
        string[] commandLine =
        [
            command,
            .. arguments.Select(argument => places.Aggregate(argument, (filled, place) => filled.Replace(place.Key, place.Value, StringComparison.Ordinal))),
        ];
        using var stdout = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        using var stderr = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var exitCode = Simulation.Command(commandLine, stdout, stderr);

        // the paths put back as their placeholders, the longest first
        string Placeholders(string text) => places.OrderByDescending(place => place.Value.Length)
            .Aggregate(text, (replaced, place) => replaced.Replace(place.Value, place.Key, StringComparison.Ordinal));

        var differences = new StringBuilder();
        var expected = row.GetProperty("expected");
        if (exitCode != row.GetProperty("exit").GetInt32())
        {
            differences.AppendLine(CultureInfo.InvariantCulture, $"exit code {exitCode}, recorded {row.GetProperty("exit").GetInt32()}");
        }

        void CompareText(string what, string actual, string? recordedFile, Regex? masked, string mask)
        {
            var recorded = recordedFile is null ? "" : Encoding.UTF8.GetString(Read(Path.Combine(root, recordedFile)));
            if (masked is not null)
            {
                actual = masked.Replace(actual, mask);
                recorded = masked.Replace(recorded, mask);
            }

            if (actual != recorded)
            {
                differences.AppendLine(CultureInfo.InvariantCulture, $"{what} differs: {FirstDifference(recorded, actual)}");
            }
        }

        CompareText("standard output", Placeholders(stdout.ToString()), expected.GetProperty("stdout").GetString(),
            OnPcSockets(row) ? LineTime() : null, "[{time}]");
        CompareText("standard error", Placeholders(stderr.ToString()),
            expected.TryGetProperty("stderr", out var errors) ? errors.GetString() : null, WallClock(), "{wall-clock} [");

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["uart0"] = places["{uart0}"],
            ["usb-file"] = places["{usb-file}"],
            ["flash-file"] = places["{flash-file}"],
            ["profile"] = places["{profile}"],
        };
        foreach (var (key, path) in places.Where(place => place.Key.StartsWith("{output:", StringComparison.Ordinal)))
        {
            files[key["{output:".Length..^1]] = path;
        }

        foreach (var (name, path) in files)
        {
            if (!expected.TryGetProperty(name, out var recordedFile))
            {
                // a file the run must not write (one the test had made stays)
                if (File.Exists(path) && !inputs.TryGetProperty(name, out _))
                {
                    differences.AppendLine(CultureInfo.InvariantCulture, $"wrote the file {name}, which was not recorded");
                }

                continue;
            }

            if (!File.Exists(path))
            {
                differences.AppendLine(CultureInfo.InvariantCulture, $"did not write the file {name}");
                continue;
            }

            var written = File.ReadAllBytes(path);
            var recorded = Read(Path.Combine(root, recordedFile.GetString()!));
            var why = Png.IsPng(written) && Png.IsPng(recorded) ? Png.Compare(recorded, written)
                : written.AsSpan().SequenceEqual(recorded) ? null
                : $"differs from byte {written.AsSpan().CommonPrefixLength(recorded)} ({written.Length} bytes, recorded {recorded.Length})";
            if (why is not null)
            {
                differences.AppendLine(CultureInfo.InvariantCulture, $"the file {name} {why}");
            }
        }

        return differences.ToString();
    }

    /// <summary>A recorded file's bytes: a <c>.gz</c> one (a file of more than 1 MB) inflated.</summary>
    private static byte[] Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (!path.EndsWith(".gz", StringComparison.Ordinal))
        {
            return bytes;
        }

        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        gzip.CopyTo(inflated);
        return inflated.ToArray();
    }

    /// <summary>The first line where the two differ, with both lines.</summary>
    private static string FirstDifference(string recorded, string actual)
    {
        var a = recorded.Split('\n');
        var b = actual.Split('\n');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var left = i < a.Length ? a[i] : "(none)";
            var right = i < b.Length ? b[i] : "(none)";
            if (left != right)
            {
                return $"line {i + 1} of {b.Length} (recorded {a.Length}): recorded '{left}', chipsim '{right}'";
            }
        }

        return "none";
    }

    [GeneratedRegex(@"\{output:([a-z0-9-]+)\}")]
    private static partial Regex OutputPlaceholder();

    // "[  123.456 ms]" at the start of a line
    [GeneratedRegex(@"(?m)^\[ *-?[0-9]+\.[0-9]{3} ms\]")]
    private static partial Regex LineTime();

    // ConsoleLogger's time of day, "12:34:56.789 [", at the start of a line
    [GeneratedRegex(@"(?m)^\d\d:\d\d:\d\d\.[0-9 ]{3} \[")]
    private static partial Regex WallClock();

    /// <summary>PNG pictures compared by their IHDR and their pixels: the inflated scanlines, their filters undone.</summary>
    private static class Png
    {
        private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

        public static bool IsPng(byte[] bytes) => bytes.Length > 8 && bytes.AsSpan(0, 8).SequenceEqual(Signature);

        /// <summary>Null when the two hold the same picture; otherwise how they differ.</summary>
        public static string? Compare(byte[] recorded, byte[] written)
        {
            var (recordedHeader, recordedPixels) = Decode(recorded);
            var (header, pixels) = Decode(written);
            if (!header.AsSpan().SequenceEqual(recordedHeader))
            {
                return $"(PNG) has another IHDR ({Convert.ToHexString(header)}, recorded {Convert.ToHexString(recordedHeader)})";
            }

            return pixels.AsSpan().SequenceEqual(recordedPixels) ? null
                : $"(PNG) has other pixels from byte {pixels.AsSpan().CommonPrefixLength(recordedPixels)} of {recordedPixels.Length}";
        }

        private static (byte[] Header, byte[] Pixels) Decode(byte[] png)
        {
            var at = 8;
            byte[] header = [];
            var data = new MemoryStream();
            while (at + 8 <= png.Length)
            {
                var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
                var type = Encoding.ASCII.GetString(png, at + 4, 4);
                if (type == "IHDR")
                {
                    header = png.AsSpan(at + 8, length).ToArray();
                }
                else if (type == "IDAT")
                {
                    data.Write(png.AsSpan(at + 8, length));
                }

                at += 12 + length;
            }

            data.Position = 0;
            using var zlib = new ZLibStream(data, CompressionMode.Decompress);
            using var raw = new MemoryStream();
            zlib.CopyTo(raw);
            var bytes = raw.ToArray();
            var width = (int)BinaryPrimitives.ReadUInt32BigEndian(header);
            var height = (int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
            int depth = header[8], colour = header[9], interlace = header[12];
            if (interlace != 0)
            {
                return (header, bytes); // no simulator writes an interlaced one: compared inflated
            }

            var channels = colour switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
            var bitsPerPixel = channels * depth;
            var stride = (width * bitsPerPixel + 7) / 8;
            var step = Math.Max(1, bitsPerPixel / 8);
            var pixels = new byte[stride * height];
            var previous = new byte[stride];
            for (var y = 0; y < height; y++)
            {
                var filter = bytes[y * (stride + 1)];
                var line = bytes.AsSpan(y * (stride + 1) + 1, stride);
                var output = pixels.AsSpan(y * stride, stride);
                for (var i = 0; i < stride; i++)
                {
                    int left = i >= step ? output[i - step] : 0, up = previous[i], upLeft = i >= step ? previous[i - step] : 0;
                    var predicted = filter switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => Paeth(left, up, upLeft),
                        _ => throw new InvalidDataException($"PNG filter {filter}"),
                    };
                    output[i] = (byte)(line[i] + predicted);
                }

                output.CopyTo(previous);
            }

            return (header, pixels);
        }

        private static int Paeth(int left, int up, int upLeft)
        {
            int p = left + up - upLeft, toLeft = Math.Abs(p - left), toUp = Math.Abs(p - up), toUpLeft = Math.Abs(p - upLeft);
            return toLeft <= toUp && toLeft <= toUpLeft ? left : toUp <= toUpLeft ? up : upLeft;
        }
    }
}
