using System.Diagnostics;
using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Bytecode;
using ChipSharp.Ir;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Bytecode;

/// <summary>
/// How big a program is as native code and as bytecode, for one chip: the native one is the program's own code and
/// constants (its LLVM IR compiled alone with the chip's clang flags, the runtime left out, as the VM and the runtime are
/// left out of the bytecode), the bytecode the image's code, constant data and tables, without the names.
/// </summary>
internal sealed record ProgramSizes(string Program, long NativeCode, long NativeData, long BytecodeCode, long BytecodeConst,
    long BytecodeTables)
{
    public long Native => NativeCode + NativeData;

    public long Bytecode => BytecodeCode + BytecodeConst + BytecodeTables;
}

internal static class BytecodeDensity
{
    /// <summary>The sizes of <paramref name="module"/> on <paramref name="target"/>, compiled in <paramref name="folder"/>.</summary>
    public static ProgramSizes Measure(string name, TirModule module, TargetDescription target, string folder)
    {
        var linked = module.UsesHeap ? target : target.WithoutHeap();
        var program = BytecodeEmitter.Emit(module, linked, new BytecodeOptions { IncludeNames = false });
        var (code, data) = NativeSizes(new LlvmCodeGenerator().Generate(module, linked).Files[0], linked, folder,
            name.Replace('/', '_'));
        return new ProgramSizes(name, code, data, program.Sizes.Code, program.Sizes.Const,
            program.Sizes.Tables + program.Sizes.StaticsInit);
    }

    /// <summary>The bytes of the code (.text) and of the constants and starting values (.rodata, .data, .sdata) of the .ll alone.</summary>
    private static (long Code, long Data) NativeSizes(GeneratedFile ll, TargetDescription target, string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, name + ".ll");
        var objectFile = Path.Combine(folder, name + ".o");
        File.WriteAllText(source, ll.Content);
        var settings = ChipSettings.Read(target);
        var clang = new ClangToolchain().FindClang();
        Run(clang, [$"--target={settings.Triple}", .. settings.ProcessorFlags(ClangDriver.Clang), .. settings.ClangFlags,
            "-c", source, "-o", objectFile]);
        var size = Path.Combine(Path.GetDirectoryName(clang)!, "llvm-size.exe");
        var (code, data) = (0L, 0L);
        foreach (var line in Run(size, ["-A", objectFile]).Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var bytes))
            {
                continue;
            }

            if (parts[0].StartsWith(".text", StringComparison.Ordinal))
            {
                code += bytes;
            }
            else if (parts[0].StartsWith(".rodata", StringComparison.Ordinal) || parts[0].StartsWith(".data", StringComparison.Ordinal)
                     || parts[0].StartsWith(".sdata", StringComparison.Ordinal) || parts[0].StartsWith(".srodata", StringComparison.Ordinal))
            {
                data += bytes;
            }
        }

        return (code, data);
    }

    private static string Run(string program, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(program)} failed: {errors}");
        }

        return output.Result;
    }
}
