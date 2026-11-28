using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Bytecode;

/// <summary>
/// The chipsharp command's bytecode: <c>build --emit bytecode</c> writes &lt;program&gt;.csbc (and with --keep its
/// disassembly), <c>disasm</c> writes an image as text, <c>run</c> runs a PC image in the reference VM, and a file that
/// is no image is refused, saying why.
/// </summary>
public sealed class BytecodeCliTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public async Task Build_emits_bytecode_that_disasm_shows_and_run_runs()
    {
        var dll = CSharpCompiler.CompileToFile(File.ReadAllText(Path.Combine(Samples.Folder, "Fibonacci.cs")),
            Path.Combine(_scratch, "Fibonacci.dll"));
        var output = Path.Combine(_scratch, "out");

        var (built, printed, errors) = await ChipSharpCli.RunAsync("build", dll, "--emit", "bytecode", "-o", output, "--keep");
        Assert.True(built == 0, printed + errors);
        var image = Path.Combine(output, "Fibonacci.csbc");
        Assert.Contains(image, printed);
        Assert.True(File.Exists(Path.Combine(output, "Fibonacci.csbc.txt")));
        Assert.True(File.Exists(Path.Combine(output, "Fibonacci.tir")));

        var (shown, text, _) = await ChipSharpCli.RunAsync("disasm", image);
        Assert.Equal(0, shown);
        Assert.Contains("; ChipSharp bytecode version 2", text);
        Assert.Contains("Program.Fib", text);

        var (ran, ranOutput, _) = await ChipSharpCli.RunAsync("run", image);
        Assert.Equal(0, ran);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(Samples.ExpectedOutput("Fibonacci")), ranOutput);
    }

    [Fact]
    public async Task A_file_that_is_no_image_is_refused()
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, "not.csbc");
        await File.WriteAllTextAsync(path, "hello, not bytecode");

        var (exitCode, _, errors) = await ChipSharpCli.RunAsync("disasm", path);
        Assert.NotEqual(0, exitCode);
        Assert.Contains("not a ChipSharp bytecode image", errors);
    }

    [Fact]
    public async Task Emit_takes_bytecode_or_native_only()
    {
        var dll = CSharpCompiler.CompileToFile(File.ReadAllText(Path.Combine(Samples.Folder, "Square.cs")),
            Path.Combine(_scratch, "Square.dll"));

        var (exitCode, _, errors) = await ChipSharpCli.RunAsync("build", dll, "--emit", "wasm", "-o", _scratch);
        Assert.NotEqual(0, exitCode);
        Assert.Contains("--emit bytecode", errors);
    }
}
