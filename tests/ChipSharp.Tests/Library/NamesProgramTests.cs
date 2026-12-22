using ChipSharp.Build;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// The no-hex wave's Bits (ChipSharp.Hardware) and colours (ChipSharp.Components' Color, Rgb, Hsv) in a program built for
/// the PC through each engine and code generator, as chipsharp build builds it: host (llvm), host-c (C) and host-vm (the
/// interpreter: Bits and the colours need no new bytecode, so the interpreter runs them as they are, with no refusal).
/// Each prints what .NET prints for the same program, and that is the values the names stand for (NamesTests); the Uno's
/// run is UnoNamesSimulatorTests'.
/// </summary>
public sealed class NamesProgramTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public async Task Bits_and_the_colours_print_on_the_PC_what_they_print_on_dotnet(string target)
    {
        var folder = Path.Combine(_scratch, target);
        var dll = NamesPrograms.Write(NamesPrograms.Values, "Names", folder);
        var dotnet = await NamesPrograms.RunOnDotnetAsync(NamesPrograms.Values, "Names", Path.Combine(folder, "dotnet"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });
        var run = await HostRun.RunAsync(result.OutputPath, [], folder);

        Assert.Equal(NamesPrograms.ValuesPrinted, dotnet.Text);
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet.Text, run.Text);
    }
}

/// <summary>The programs of the names' tests on the PC and the chips, and how they are compiled.</summary>
internal static class NamesPrograms
{
    /// <summary>
    /// Bits' members and the colours' conversions, one value a line (the values of the no-hex wave's report, its
    /// test-coverage list, items 3 and 4).
    /// </summary>
    public const string Values = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Console.WriteLine(Bits.IsSet(128, 7));
        Console.WriteLine(Bits.With(0, 2, true));
        Console.WriteLine(Bits.With(255, 0, false));
        Console.WriteLine(Bits.Mask(8) + " " + Bits.Mask(0) + " " + Bits.Mask(32));
        Console.WriteLine(Bits.Field(96, 5, 2));
        Console.WriteLine(Bits.WithField(0, 5, 2, 3));
        Console.WriteLine(Bits.LowByte(1500) + " " + Bits.HighByte(1500));
        Console.WriteLine(Bits.ByteAt(3232235818u, 3));
        Console.WriteLine(Bits.Word(5, 220));
        Show(Color.Orange);
        Show(new Hsv(200));
        Show(new Hsv(300));
        Console.WriteLine(new Hsv(-60).Hue + " " + new Hsv(360).Hue);
        var hsv = new Rgb(255, 0, 0).ToHsv();
        Console.WriteLine(hsv.Hue + " " + hsv.Saturation + " " + hsv.Value);
        Console.WriteLine(((Rgb)Color.Coral).ToHsv().Hue);
        Console.WriteLine(new Rgb(255, 0, 0).ToRgb565() + " " + Tft.Rgb565(255, 0, 0));
        var clamped = new Rgb(300, -5, 128);
        Show(clamped);
        Console.WriteLine(clamped.Scale(127).Red);
        Console.WriteLine(((Rgb)Color.Black).Blend(Color.White, 255) == Color.White);
        Console.WriteLine(Color.Orange);

        static void Show(Rgb rgb) => Console.WriteLine(rgb.Red + " " + rgb.Green + " " + rgb.Blue);
        """;

    /// <summary>What <see cref="Values"/> prints.</summary>
    public const string ValuesPrinted =
        "True\r\n4\r\n254\r\n255 0 -1\r\n3\r\n96\r\n220 5\r\n192\r\n1500\r\n255 165 0\r\n0 170 255\r\n255 0 255\r\n300 0\r\n" +
        "0 255 255\r\n16\r\n63488 63488\r\n255 0 128\r\n127\r\nTrue\r\nOrange\r\n";

    /// <summary><paramref name="source"/> compiled with ChipSharp.Hardware and ChipSharp.Components.</summary>
    public static byte[] Compile(string source, string name) =>
        CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name);

    /// <summary>
    /// <paramref name="source"/> run on .NET in the invariant culture, ChipSharp.Hardware and ChipSharp.Components beside it
    /// (Bits and the colours are plain C#, which runs on .NET as it is).
    /// </summary>
    public static async Task<ProgramRun> RunOnDotnetAsync(string source, string name, string folder)
    {
        var dll = Write(source, name, folder);
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.HardwareAssembly)), overwrite: true);
        var (major, minor) = (Environment.Version.Major, Environment.Version.Minor);
        await File.WriteAllTextAsync(Path.Combine(folder, name + ".runtimeconfig.json"), $$"""
            {
              "runtimeOptions": {
                "tfm": "net{{major}}.{{minor}}",
                "framework": { "name": "Microsoft.NETCore.App", "version": "{{major}}.{{minor}}.0" },
                "configProperties": { "System.Globalization.Invariant": true }
              }
            }
            """);
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var dotnet = Path.GetFullPath(Path.Combine(framework, "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        var run = await HostRun.RunAsync(File.Exists(dotnet) ? dotnet : "dotnet", [dll], folder);
        Assert.True(run.ExitCode == 0 && run.Errors.Length == 0, $"dotnet {name}.dll failed:\n{run}");
        return run;
    }

    /// <summary>
    /// <paramref name="source"/> compiled to <paramref name="name"/>.dll in <paramref name="folder"/>, ChipSharp.Components
    /// beside it, where chipsharp build finds it: the .dll's path.
    /// </summary>
    public static string Write(string source, string name, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, Compile(source, name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.ComponentsAssembly)), overwrite: true);
        return dll;
    }
}
