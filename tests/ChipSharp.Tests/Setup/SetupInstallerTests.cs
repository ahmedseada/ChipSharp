using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Setup;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// chipsharp setup's installer on downloads served from this computer (<see cref="FakeDownloads"/>): a tool goes into
/// &lt;root&gt;\&lt;id&gt;-&lt;version&gt; from its archive's root folder, with installed.json; one installed is not
/// downloaded again; a download whose SHA-256 or size is not the list's is refused and leaves nothing; each kind of
/// archive is unpacked by what the list says (.NET, 7zr, 7-Zip: a stand-in here, Windows' tar behind it), an NSIS
/// installer never run; "also" goes into the same folder, "exclude" stays out.
/// </summary>
public sealed class SetupInstallerTests : IDisposable
{
    private readonly SetupScratch _scratch = new();
    private readonly List<string> _lines = [];

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public async Task A_zip_is_installed_from_its_root_folder_with_installed_json()
    {
        var zip = _scratch.Zip("tool.zip", ("tool-1.2/bin/tool.exe", "the tool"), ("tool-1.2/README", "read me"), ("other.txt", "x"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.2", "bin/tool.exe",
            _scratch.Download(zip, "zip", "tool-1.2"))));

        var installed = await _scratch.Installer(manifest, _lines).InstallAsync(manifest["tool"]);

        var folder = Path.Combine(_scratch.Root, "tool-1.2");
        Assert.Equal(new InstalledTool("tool", "1.2", folder, Path.Combine(folder, "bin", "tool.exe"), SetupScratch.Sha256(zip)), installed);
        Assert.Equal(["README", "bin/tool.exe", "installed.json"], SetupScratch.Files(folder));
        Assert.Equal("the tool", File.ReadAllText(installed.Program));
        var info = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "installed.json")))!.AsObject();
        Assert.Equal(("tool", "1.2", SetupScratch.Sha256(zip), "bin/tool.exe", "https://downloads.test/tool.zip"),
            ((string)info["id"]!, (string)info["version"]!, (string)info["sha256"]!, (string)info["exe"]!, (string)info["url"]!));
        Assert.True(DateTimeOffset.TryParse((string)info["installed"]!, out _));
        Assert.Equal([$"tool 1.2: downloading https://downloads.test/tool.zip ({new FileInfo(zip).Length} bytes)",
            "tool 1.2: SHA-256 checked (published); unpacking the zip (.NET)", $"tool 1.2: installed in {folder}"], _lines);

        // the finders read it there; the work folder is gone
        Assert.Equal(installed, InstalledTools.FindIn(_scratch.Root, "tool"));
        Assert.Equal(["tool-1.2"], Directory.GetFileSystemEntries(_scratch.Root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_tool_installed_already_is_not_downloaded_again()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var installer = _scratch.Installer(manifest, _lines);

        var first = await installer.InstallAsync(manifest["tool"]);
        var second = await installer.InstallAsync(manifest["tool"]);

        Assert.Equal(first, second);
        Assert.Single(_scratch.Source.Opened);
        Assert.Equal(first, installer.Installed(manifest["tool"]));
        Assert.Equal(0, installer.DownloadSize(manifest["tool"]));
    }

    [Fact]
    public async Task A_download_whose_SHA_256_is_not_the_lists_is_refused_and_leaves_nothing()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var wrong = new string('a', 64);
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe",
            _scratch.Download(zip, "zip", sha256: wrong))));

        var error = await Assert.ThrowsAsync<ChipSharpException>(() => _scratch.Installer(manifest, _lines).InstallAsync(manifest["tool"]));

        Assert.StartsWith($"The download of A tool 1.0 (tool, https://downloads.test/tool.zip) is not the file {manifest.Source} " +
            $"names: its SHA-256 is {SetupScratch.Sha256(zip)}, and the list's is {wrong}. It was deleted, nothing was unpacked " +
            "and nothing was installed.", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_scratch.Root));
        Assert.DoesNotContain(_lines, line => line.Contains("unpacking", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_download_of_another_size_is_refused_too()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var size = new FileInfo(zip).Length;
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe",
            _scratch.Download(zip, "zip", size: size + 1))));

        var error = await Assert.ThrowsAsync<ChipSharpException>(() => _scratch.Installer(manifest, _lines).InstallAsync(manifest["tool"]));

        Assert.Contains($"It is {size} bytes, not the {size + 1} the list says.", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_scratch.Root));
    }

    [Fact]
    public async Task A_tar_gz_is_read_by_dotnet_and_a_file_is_saved_under_its_exe_name()
    {
        var tar = _scratch.TarGz("tool.tar.gz", ("tool/bin/tool.exe", "from the tar.gz"), ("tool/lib/a.txt", "a"));
        var program = _scratch.Program("download-name.exe", "the program");
        var manifest = _scratch.Manifest(
            ("tool", SetupScratch.Tool("A tool", "1.0", "bin/tool.exe", _scratch.Download(tar, "tar.gz", "tool"))),
            ("single", SetupScratch.Tool("A program", "2.0", "single.exe", _scratch.Download(program, "file"))));
        var installer = _scratch.Installer(manifest, _lines);

        var tool = await installer.InstallAsync(manifest["tool"]);
        var single = await installer.InstallAsync(manifest["single"]);

        Assert.Equal(["bin/tool.exe", "installed.json", "lib/a.txt"], SetupScratch.Files(tool.Folder));
        Assert.Equal("from the tar.gz", File.ReadAllText(tool.Program));
        Assert.Equal(Path.Combine(_scratch.Root, "single-2.0", "single.exe"), single.Program);
        Assert.Equal("the program", File.ReadAllText(single.Program));
    }

    [Fact]
    public async Task A_tar_xz_goes_through_7zr_and_a_tar_bz2_through_7_Zip_which_are_installed_first()
    {
        var xz = _scratch.TarBy("tool.tar.xz", "-J", ("clang+llvm/bin/clang.exe", "clang"), ("clang+llvm/lib/x.a", "lib"));
        var bz2 = _scratch.TarBy("sduino.tar.bz2", "-j", ("tools/win/stm8flash.exe", "stm8flash"), ("tools/linux/x", "x"));
        var manifest = _scratch.Manifest([.. _scratch.SevenZipTools(),
            ("llvm", SetupScratch.Tool("LLVM", "23.1.6", "bin/clang.exe", _scratch.Download(xz, "tar.xz", "clang+llvm"))),
            ("stm8flash", SetupScratch.Tool("stm8flash", "2019.02.05", "stm8flash.exe", _scratch.Download(bz2, "tar.bz2", "tools/win")))]);
        var installer = _scratch.Installer(manifest, _lines);
        Assert.Equal(new FileInfo(xz).Length + new FileInfo(_scratch.Downloads + "/7zr.cmd").Length, installer.DownloadSize(manifest["llvm"]));

        var llvm = await installer.InstallAsync(manifest["llvm"]);
        var stm8flash = await installer.InstallAsync(manifest["stm8flash"]);

        Assert.Equal("clang", File.ReadAllText(llvm.Program));
        Assert.Equal(["bin/clang.exe", "installed.json", "lib/x.a"], SetupScratch.Files(llvm.Folder));
        Assert.Equal(["installed.json", "stm8flash.exe"], SetupScratch.Files(stm8flash.Folder));

        // 7zr first (a file), then the archives: the xz through 7zr, 7-Zip (a 7z) by 7zr, the bzip2 through 7-Zip
        Assert.Equal(["7zr.cmd", "tool.tar.xz", "7z-setup.exe", "sduino.tar.bz2"],
            _scratch.Source.Opened.Select(url => url.Segments[^1]));
        // without the quotes a path with a space gets (a user folder like C:\Users\Ahmed Seada)
        var sevenZr = File.ReadAllLines(Path.Combine(_scratch.Root, "7zr-1.0", "calls.txt"))
            .Select(line => line.Replace("\"", "", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, sevenZr.Length);
        Assert.StartsWith("x -so ", sevenZr[0], StringComparison.Ordinal);
        Assert.StartsWith("x -y -o", sevenZr[1], StringComparison.Ordinal);
        // 7-Zip's installer, a self-extracting 7z, keeps its .exe: 7zr finds the archive inside only in a file named so
        Assert.EndsWith(".exe", sevenZr[1], StringComparison.Ordinal);
        Assert.StartsWith("x -so ", Assert.Single(File.ReadAllLines(Path.Combine(_scratch.Root, "7zip-1.0", "calls.txt"))),
            StringComparison.Ordinal);
        Assert.Contains("llvm 23.1.6: SHA-256 checked (published); unpacking the tar.xz (7zr, then .NET)", _lines);
        Assert.Contains("stm8flash 2019.02.05: SHA-256 checked (published); unpacking the tar.bz2 (7-Zip, then .NET)", _lines);
    }

    [Fact]
    public async Task A_7z_is_unpacked_by_7zr_and_an_NSIS_installer_by_7_Zip_never_run_without_what_it_excludes()
    {
        // the "installer" would write ran.txt if it were run; it is a zip that only the stand-in 7-Zip reads
        var sevenZip = _scratch.Zip("tool.7z", ("tool/tool.exe", "from the 7z"));
        var installer = _scratch.Zip("sdcc-setup.exe", ("bin/sdcc.exe", "sdcc"), ("bin/sdasstm8.exe", "as"), ("$PLUGINSDIR/nsis.dll", "x"),
            ("uninstall.exe", "u"), ("non-free/pic/pic.lib", "not ours"), ("include/stm8.h", "h"));
        var manifest = _scratch.Manifest([.. _scratch.SevenZipTools(),
            ("tool", SetupScratch.Tool("A 7z tool", "1.0", "tool.exe", _scratch.Download(sevenZip, "7z", "tool"))),
            ("sdcc", SetupScratch.Tool("SDCC", "4.6.0", "bin/sdcc.exe",
                _scratch.Download(installer, "nsis", exclude: ["$PLUGINSDIR", "uninstall.exe", "non-free"])))]);
        var setup = _scratch.Installer(manifest, _lines);

        var tool = await setup.InstallAsync(manifest["tool"]);
        var sdcc = await setup.InstallAsync(manifest["sdcc"]);

        Assert.Equal("from the 7z", File.ReadAllText(tool.Program));
        Assert.Equal(["bin/sdasstm8.exe", "bin/sdcc.exe", "include/stm8.h", "installed.json"], SetupScratch.Files(sdcc.Folder));
        // without the quotes a path with a space gets (a user folder like C:\Users\Ahmed Seada)
        var call = File.ReadAllLines(Path.Combine(_scratch.Root, "7zip-1.0", "calls.txt"))[^1].Replace("\"", "", StringComparison.Ordinal);
        Assert.Matches(@"^x -y -o.+ -x!\$PLUGINSDIR -x!uninstall\.exe -x!non-free .+\.exe$", call);
        Assert.Contains("sdcc 4.6.0: SHA-256 checked (published); unpacking the NSIS installer (7-Zip; it is not run), without " +
            "$PLUGINSDIR, uninstall.exe, non-free", _lines);
    }

    [Fact]
    public async Task The_also_downloads_go_into_the_same_folder_in_order_and_exclusions_stay_out_of_a_zip_and_a_tar()
    {
        var xtensa = _scratch.TarGz("qemu-xtensa.tar.gz", ("qemu/bin/qemu-system-xtensa.exe", "xtensa"), ("qemu/share/qemu/rom.bin", "rom"),
            ("qemu/share/doc/big.txt", "doc"));
        var riscv = _scratch.Zip("qemu-riscv32.zip", ("qemu/bin/qemu-system-riscv32.exe", "riscv"), ("qemu/share/qemu/rom.bin", "rom 2"),
            ("qemu/share/doc/big.txt", "doc"));
        var also = _scratch.Download(riscv, "zip", "qemu", exclude: ["share/doc"]);
        var manifest = _scratch.Manifest(("esp-qemu", SetupScratch.Tool("Espressif's QEMU", "9.2.2", "bin/qemu-system-xtensa.exe",
            _scratch.Download(xtensa, "tar.gz", "qemu", exclude: ["share/doc"]), "CHIPSHARP_ESP_QEMU", also)));
        Assert.Equal(new FileInfo(xtensa).Length + new FileInfo(riscv).Length, manifest["esp-qemu"].Download!.TotalSize);

        var qemu = await _scratch.Installer(manifest, _lines).InstallAsync(manifest["esp-qemu"]);

        Assert.Equal(["bin/qemu-system-riscv32.exe", "bin/qemu-system-xtensa.exe", "installed.json", "share/qemu/rom.bin"],
            SetupScratch.Files(qemu.Folder));
        Assert.Equal("rom 2", File.ReadAllText(Path.Combine(qemu.Folder, "share", "qemu", "rom.bin"))); // the later one's
        Assert.Equal(2, _lines.Count(line => line.Contains("downloading", StringComparison.Ordinal)));
        Assert.Equal(Path.Combine(qemu.Folder, "bin", "qemu-system-riscv32.exe"),
            InstalledTools.Program("esp-qemu", "qemu-system-riscv32.exe", name => name == InstalledTools.RootVariable ? _scratch.Root : null));
    }

    [Fact]
    public async Task A_second_download_with_a_wrong_hash_stops_the_install_before_anything_is_unpacked()
    {
        var first = _scratch.Zip("a.zip", ("bin/a.exe", "a"));
        var second = _scratch.Zip("b.zip", ("bin/b.exe", "b"));
        var manifest = _scratch.Manifest(("two", SetupScratch.Tool("Two", "1.0", "bin/a.exe", _scratch.Download(first, "zip"), null,
            _scratch.Download(second, "zip", sha256: new string('b', 64)))));

        await Assert.ThrowsAsync<ChipSharpException>(() => _scratch.Installer(manifest, _lines).InstallAsync(manifest["two"]));

        Assert.Empty(Directory.GetFileSystemEntries(_scratch.Root));
        Assert.DoesNotContain(_lines, line => line.Contains("unpacking", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_root_or_exe_the_download_does_not_have_fails_and_leaves_nothing()
    {
        var zip = _scratch.Zip("tool.zip", ("tool-1.0/bin/tool.exe", "the tool"));
        var manifest = _scratch.Manifest(
            ("no-root", SetupScratch.Tool("No root", "1.0", "bin/tool.exe", _scratch.Download(zip, "zip", "tool-2.0"))),
            ("no-exe", SetupScratch.Tool("No exe", "1.0", "bin/other.exe", _scratch.Download(zip, "zip", "tool-1.0"))));
        var installer = _scratch.Installer(manifest, _lines);

        var root = await Assert.ThrowsAsync<ChipSharpException>(() => installer.InstallAsync(manifest["no-root"]));
        var exe = await Assert.ThrowsAsync<ChipSharpException>(() => installer.InstallAsync(manifest["no-exe"]));

        Assert.Equal($"No root (no-root 1.0): the download https://downloads.test/tool.zip has no folder 'tool-2.0' (its \"root\" " +
            $"in {manifest.Source}); it has 'tool-1.0'.", root.Message);
        Assert.Equal($"No exe (no-exe 1.0): 'bin/other.exe' (its \"exe\" in {manifest.Source}) is not in what was unpacked; the " +
            "tool's folder has 'bin'.", exe.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_scratch.Root));
    }

    [Fact]
    public async Task An_archive_entry_that_would_land_outside_the_tools_folder_is_refused()
    {
        var zip = _scratch.Zip("evil.zip", ("tool.exe", "the tool"), ("../../outside.txt", "no"));
        var manifest = _scratch.Manifest(("evil", SetupScratch.Tool("Evil", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));

        var error = await Assert.ThrowsAsync<ChipSharpException>(() => _scratch.Installer(manifest, _lines).InstallAsync(manifest["evil"]));

        Assert.Contains("'../../outside.txt' would be outside the folder it is unpacked into", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_scratch.Root));
        Assert.False(File.Exists(Path.Combine(_scratch.Root, "..", "outside.txt")));
    }

    [Fact]
    public async Task The_real_source_refuses_anything_but_https()
    {
        using var source = new HttpsDownloadSource();
        foreach (var url in new[] { "http://example.com/tool.zip", "file:///C:/tool.zip", "ftp://example.com/tool.zip" })
        {
            var error = await Assert.ThrowsAsync<ChipSharpException>(() => source.OpenAsync(new Uri(url), CancellationToken.None));
            Assert.Equal($"'{url}' is not an https URL: chipsharp setup downloads over https only.", error.Message);
        }
    }
}
