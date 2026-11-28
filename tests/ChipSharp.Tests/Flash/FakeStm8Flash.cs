using System.Globalization;
using ChipSharp.Tests.Support;
using Microsoft.CodeAnalysis;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// A stand-in for stm8flash that keeps a flash, as stm8flash's main.c (vdudouyt/stm8flash, master) treats it: <c>-w</c>
/// writes the Intel HEX file into it (from 0x8000, the bytes up to the file's last one, zeros where the file has none),
/// <c>-r</c> with <c>-b</c> reads that many bytes back into a raw file. It takes a file's name into a buffer of 256
/// chars (<c>char filename[256]</c>, strcpy): a longer one fails here (stm8flash itself would overrun the buffer), and
/// a file it cannot open (one that is not in the folder it runs in, say) fails as stm8flash does ("Failed to open
/// file"). <see cref="Corrupt"/> makes every read give one byte wrong. Each run is kept in <see cref="Calls"/>: the
/// folder it ran in and its arguments. It is a batch file that records the run and a small C# program that does the
/// rest.
/// </summary>
internal sealed class FakeStm8Flash
{
    private const string Program = """
        using System;
        using System.Globalization;
        using System.IO;

        static class Program
        {
            static int Main(string[] args)
            {
                var here = AppContext.BaseDirectory;
                string written = null, read = null;
                var bytes = 0;
                for (var i = 0; i + 1 < args.Length; i++)
                {
                    switch (args[i])
                    {
                        case "-w": written = args[i + 1]; break;
                        case "-r": read = args[i + 1]; break;
                        case "-b": bytes = int.Parse(args[i + 1], CultureInfo.InvariantCulture); break;
                    }
                }

                var flash = Path.Combine(here, "flash.hex");
                if (written != null)
                {
                    if (written.Length > 255)
                    {
                        Console.Error.WriteLine("the file name overruns stm8flash's 256 chars");
                        return 3;
                    }

                    if (!File.Exists(written))
                    {
                        Console.Error.WriteLine("Failed to open file");
                        return 3;
                    }

                    File.Copy(written, flash, true);
                    Console.Error.WriteLine("Bytes written");
                }

                if (read != null)
                {
                    var content = new byte[bytes];
                    var upper = 0;
                    foreach (var line in File.ReadAllLines(flash))
                    {
                        if (!line.StartsWith(":")) continue;
                        int Hex(int at, int digits) => int.Parse(line.Substring(at, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        var (length, address, type) = (Hex(1, 2), Hex(3, 4), Hex(7, 2));
                        if (type == 4) upper = Hex(9, 4) << 16;
                        if (type != 0) continue;
                        for (var i = 0; i < length; i++)
                        {
                            var at = upper + address + i - 0x8000;
                            if (at >= 0 && at < bytes) content[at] = (byte)Hex(9 + 2 * i, 2);
                        }
                    }

                    var corrupt = Path.Combine(here, "corrupt.txt");
                    if (File.Exists(corrupt))
                    {
                        var at = int.Parse(File.ReadAllText(corrupt), CultureInfo.InvariantCulture);
                        content[at] ^= 0xFF;
                    }

                    File.WriteAllBytes(read, content);
                    Console.Error.WriteLine("Bytes received: " + bytes);
                }

                return 0;
            }
        }
        """;

    public FakeStm8Flash(string folder)
    {
        Directory.CreateDirectory(folder);
        Folder = folder;
        Path = System.IO.Path.Combine(folder, "stm8flash.cmd");
        File.WriteAllBytes(System.IO.Path.Combine(folder, "fake.dll"), CSharpCompiler.Compile(Program, "fake", OutputKind.ConsoleApplication));
        var (major, minor) = (Environment.Version.Major, Environment.Version.Minor);
        File.WriteAllText(System.IO.Path.Combine(folder, "fake.runtimeconfig.json"), $$"""
            { "runtimeOptions": { "tfm": "net{{major}}.{{minor}}", "framework": { "name": "Microsoft.NETCore.App", "version": "{{major}}.{{minor}}.0" } } }
            """);
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
        File.WriteAllText(Path, string.Join("\r\n",
            "@echo off",
            ">>\"%~dp0calls.txt\" echo %CD%#%*",
            $"\"{dotnet}\" \"%~dp0fake.dll\" %*",
            "exit /b %errorlevel%") + "\r\n");
    }

    /// <summary>The folder the stand-in is in.</summary>
    public string Folder { get; }

    /// <summary>The batch file, to run as stm8flash.</summary>
    public string Path { get; }

    /// <summary>Each run: the folder it ran in, and its arguments as cmd's %* has them (quoted where they were).</summary>
    public IReadOnlyList<(string Folder, string Arguments)> Calls
    {
        get
        {
            var calls = System.IO.Path.Combine(Folder, "calls.txt");
            return File.Exists(calls)
                ? [.. File.ReadAllLines(calls).Select(line => line.Split('#', 2)).Select(parts => (parts[0], parts[1].TrimEnd()))]
                : [];
        }
    }

    /// <summary>The flash as the last write left it: the Intel HEX file stm8flash was given.</summary>
    public string? Written => File.Exists(System.IO.Path.Combine(Folder, "flash.hex"))
        ? File.ReadAllText(System.IO.Path.Combine(Folder, "flash.hex"))
        : null;

    /// <summary>Makes every read give the byte at <paramref name="offset"/> from the flash's start inverted.</summary>
    public void Corrupt(int offset) =>
        File.WriteAllText(System.IO.Path.Combine(Folder, "corrupt.txt"), offset.ToString(CultureInfo.InvariantCulture));
}
