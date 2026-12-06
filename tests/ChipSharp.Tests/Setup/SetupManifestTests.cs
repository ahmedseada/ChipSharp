using ChipSharp.Abstractions;
using ChipSharp.Setup;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// setup/tools.json as chipsharp setup reads it: each tool's download for this computer, its "also" downloads and
/// "exclude" paths, "optional", the kinds of archive and which 7-Zip tool unpacks each; a list that is wrong says where.
/// </summary>
public sealed class SetupManifestTests
{
    private const string Hash = "56fc0564cc23d604b27dc2d57606194159c49f951999f3e47bd2cbffcba64103";

    [Fact]
    public void A_tool_is_read_with_its_download_also_exclude_and_optional()
    {
        var manifest = Parse($$"""
            // comments before the object, as the shipped list has
            {
              "tools": {
                "7zr": { "name": "7zr", "version": "26.06", "exe": "7zr.exe",
                  "windows-x64": { "url": "https://x.test/7zr.exe", "sha256": "{{Hash}}", "hashSource": "published", "archive": "file",
                    "root": "", "size": 600064 } },
                "esp-qemu": { "name": "QEMU", "version": "9.2.2", "optional": true, "exe": "bin/qemu-system-xtensa.exe",
                  "env": "CHIPSHARP_ESP_QEMU", "envPoints": "bin",
                  "windows-x64": { "url": "https://x.test/xtensa.tar.xz", "sha256": "{{Hash}}", "hashSource": "published",
                    "archive": "tar.xz", "root": "qemu", "size": 10, "exclude": ["share\\doc"],
                    "also": [ { "url": "https://x.test/riscv.tar.xz", "sha256": "{{Hash}}", "archive": "tar.xz", "root": "qemu",
                      "size": 20, "note": "the other one" } ] } },
              }
            }
            """);

        var qemu = manifest["esp-qemu"];
        Assert.Equal(("QEMU", "9.2.2", true, "bin/qemu-system-xtensa.exe", "CHIPSHARP_ESP_QEMU", "bin"),
            (qemu.Name, qemu.Version, qemu.Optional, qemu.Exe, qemu.Variable, qemu.VariablePoints));
        var download = qemu.Download!;
        Assert.Equal((new Uri("https://x.test/xtensa.tar.xz"), Hash, "published", ArchiveKind.TarXz, "qemu", 10L),
            (download.Url, download.Sha256, download.HashSource, download.Archive, download.Root, download.Size!.Value));
        Assert.Equal(["share/doc"], download.Exclude);
        var also = Assert.Single(download.Also);
        Assert.Equal((new Uri("https://x.test/riscv.tar.xz"), "pinned", "the other one"), (also.Url, also.HashSource, also.Note));
        Assert.Equal(30L, download.TotalSize);
        Assert.Equal(["7zr"], manifest.UnpackersOf(qemu).Select(tool => tool.Id));
        Assert.False(manifest["7zr"].Optional);

        // another computer's list has no download for this one
        Assert.Null(ToolManifest.Parse(Json, "list", "linux-x64")["7zr"].Download);
    }

    [Fact]
    public void Each_kind_has_the_tool_that_unpacks_it()
    {
        Assert.Equal(
            [null, null, "7zr", "7zip", "7zr", "7zip", null],
            new[] { ArchiveKind.Zip, ArchiveKind.TarGz, ArchiveKind.TarXz, ArchiveKind.TarBz2, ArchiveKind.SevenZip, ArchiveKind.Nsis,
                ArchiveKind.File }.Select(ToolManifest.Unpacker));
    }

    [Theory]
    [InlineData("\"sha256\": \"ABC\"", "tool 'tool': \"windows-x64.sha256\" is 'ABC': it must be 64 lower-case hex digits.")]
    [InlineData("\"archive\": \"rar\"", "tool 'tool': \"windows-x64.archive\" is 'rar': it must be \"zip\", \"tar.gz\", \"tar.xz\", \"tar.bz2\", \"7z\", \"nsis\" or \"file\".")]
    [InlineData("\"root\": \"../up\"", "tool 'tool': \"windows-x64.root\" is '../up': it must be a path inside the tool's folder, without '..'.")]
    [InlineData("\"url\": \"tool.zip\"", "tool 'tool': \"windows-x64.url\" is 'tool.zip', which is not a whole URL.")]
    [InlineData("\"exclude\": [\"\"]", "tool 'tool': \"windows-x64.exclude\" has an empty path, which would leave out everything.")]
    [InlineData("\"archive\": \"nsis\"", "tool 'tool' has a nsis download, which the tool '7zip' unpacks, and the list has no such tool.")]
    public void A_wrong_download_says_which_tool_and_which_field(string field, string message)
    {
        var key = field.Split(':')[0];
        var fields = new Dictionary<string, string>
        {
            ["\"url\""] = "\"url\": \"https://x.test/tool.zip\"",
            ["\"sha256\""] = $"\"sha256\": \"{Hash}\"",
            ["\"archive\""] = "\"archive\": \"zip\"",
            ["\"root\""] = "\"root\": \"\"",
        };
        fields[key] = field;
        var json = $$"""{ "tools": { "tool": { "name": "Tool", "version": "1", "exe": "tool.exe", "windows-x64": { {{string.Join(", ", fields.Values)}} } } } }""";

        Assert.Equal($"list: {message}", Assert.Throws<ChipSharpException>(() => ToolManifest.Parse(json, "list", "windows-x64")).Message);
    }

    [Fact]
    public void A_7_Zip_tool_that_needs_itself_is_refused()
    {
        var json = $$"""
            { "tools": {
              "7zr": { "name": "7zr", "version": "1", "exe": "7zr.exe",
                "windows-x64": { "url": "https://x.test/7zr.7z", "sha256": "{{Hash}}", "archive": "7z" } } } }
            """;

        Assert.Equal("list: 7zr -> 7zr: a tool cannot need itself to be unpacked (the tool '7zr' must be a \"file\", " +
            "a \"zip\" or a \"tar.gz\").", Assert.Throws<ChipSharpException>(() => ToolManifest.Parse(json, "list", "windows-x64")).Message);
        Assert.Equal("list: tool 'x': \"exe\" is missing.", Assert.Throws<ChipSharpException>(() =>
            ToolManifest.Parse("""{ "tools": { "x": { "name": "X", "version": "1" } } }""", "list", "windows-x64")).Message);
        Assert.StartsWith("list: it must be an object with \"tools\"",
            Assert.Throws<ChipSharpException>(() => ToolManifest.Parse("[]", "list", "windows-x64")).Message);
    }

    [Fact]
    public void The_list_is_found_next_to_chipsharp_else_in_the_repository()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var bin = Path.Combine(folder, "src", "bin");
            Directory.CreateDirectory(bin);
            Assert.Equal(Path.Combine(bin, "setup", "tools.json"), ToolManifest.DefaultPath(bin)); // none: the path next to it

            File.WriteAllText(Path.Combine(folder, "ChipSharp.slnx"), "<Solution />");
            Directory.CreateDirectory(Path.Combine(folder, "setup"));
            File.WriteAllText(Path.Combine(folder, "setup", "tools.json"), "{}");
            Assert.Equal(Path.Combine(folder, "setup", "tools.json"), ToolManifest.DefaultPath(bin)); // run from the repository

            Directory.CreateDirectory(Path.Combine(bin, "setup"));
            File.WriteAllText(Path.Combine(bin, "setup", "tools.json"), "{}");
            Assert.Equal(Path.Combine(bin, "setup", "tools.json"), ToolManifest.DefaultPath(bin)); // the package's
        }
        finally
        {
            Support.Scratch.Delete(folder);
        }
    }

    private const string Json = """
        { "tools": { "7zr": { "name": "7zr", "version": "26.06", "exe": "7zr.exe",
          "windows-x64": { "url": "https://x.test/7zr.exe", "sha256": "56fc0564cc23d604b27dc2d57606194159c49f951999f3e47bd2cbffcba64103", "archive": "file" } } } }
        """;

    private static ToolManifest Parse(string json) => ToolManifest.Parse(json, "list", "windows-x64");
}
