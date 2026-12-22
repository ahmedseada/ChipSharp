using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// chipsharp check --engine (small fix F1 (b)): the engine reaches the check, so every rule of the interpreter's applies
/// there (Ble on both nRF52840 SuperMini boards, ConsolePort, the USB classes, stack buffers, a catch), the native code and
/// the target's own engine passing what they did; the command at the end of an error names the engine when it is not the
/// target's own (not for host-vm, whose own engine is the interpreter); and an engine that is not one is an error.
/// Since small fixes 2 (f21532a3): check --emit bytecode and tir --engine find the engine as build does (--emit bytecode, or
/// a target whose backend is the bytecode, host-bytecode, is the interpreter's); without -t either option is an error that
/// asks for the target; and the command a refused catch ends with names -t and --engine, and refuses it again when run.
/// </summary>
public sealed class EngineCheckTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private string Dll(string name, string source)
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        return dll;
    }

    [Theory]
    [InlineData("nrf52840-supermini")]
    [InlineData("nrf52840-supermini-usb")]
    public async Task Check_with_the_interpreter_refuses_Ble_on_both_SuperMini_boards_and_names_the_engine(string board)
    {
        var dll = Dll("Beacon", "using ChipSharp.Hardware;\n\nBle.Advertise(\"ChipSharp\");\nBle.Stop();\n");

        var interpreted = await ChipSharpCli.RunAsync("check", dll, "-t", board, "--engine", "interpreter");
        var native = await ChipSharpCli.RunAsync("check", dll, "-t", board, "--engine", "native");
        var own = await ChipSharpCli.RunAsync("check", dll, "-t", board);

        Assert.Equal(1, interpreted.ExitCode);
        Assert.Contains($"ChipSharp.Hardware.Ble is the native code's only, and this build of the target '{board}' is for the " +
            "interpreter", interpreted.Error, StringComparison.Ordinal);
        Assert.Contains($"For every place, run: chipsharp check {ChipSharpCli.Quoted(dll)} -t {board} --engine interpreter " +
            "--details", interpreted.Error, StringComparison.Ordinal);
        Assert.Equal((0, ""), (native.ExitCode, native.Error));
        Assert.Equal((0, ""), (own.ExitCode, own.Error));
    }

    [Fact]
    public async Task On_host_vm_the_interpreter_is_the_targets_own_and_the_command_does_not_name_it()
    {
        var dll = Dll("Port", "using ChipSharp.Hardware;\n\nConsolePort.Open();\nConsolePort.Write(1, 2);\n");

        var check = await ChipSharpCli.RunAsync("check", dll, "-t", "host-vm");

        Assert.Equal(1, check.ExitCode);
        Assert.Contains("ChipSharp.Hardware.ConsolePort is the native code's only, and this build of the target 'host-vm' is for " +
            "the interpreter", check.Error, StringComparison.Ordinal);
        Assert.Contains($"For every place, run: chipsharp check {ChipSharpCli.Quoted(dll)} -t host-vm --details", check.Error,
            StringComparison.Ordinal);
        Assert.DoesNotContain("--engine interpreter", check.Error, StringComparison.Ordinal);
        Assert.Equal(0, (await ChipSharpCli.RunAsync("check", dll, "-t", "host")).ExitCode);
    }

    [Theory]
    [InlineData("ConsolePort", "pico", "using ChipSharp.Hardware;\n\nConsolePort.Open();\nConsolePort.Write(1, 2);\n",
        "ChipSharp.Hardware.ConsolePort is the native code's only")]
    [InlineData("Keyboard", "pico-usb", "using ChipSharp.Hardware;\n\nUsbKeyboard.Tap(UsbKey.A);\n",
        "ChipSharp.Hardware.UsbKeyboard is the native code's only")]
    [InlineData("Buffer", "pico", "using ChipSharp.Hardware;\n\nBytes16 buffer = default;\nbuffer[0] = 7;\nSystem.Console.WriteLine(buffer[0]);\n",
        "are the native code's only")]
    [InlineData("Catch", "pico", "try\n{\n    System.Console.WriteLine(1);\n    throw new System.InvalidOperationException();\n}\n" +
        "catch (System.InvalidOperationException)\n{\n    System.Console.WriteLine(0);\n}\n", "")]
    public async Task Check_with_the_interpreter_applies_each_of_its_rules_and_native_passes(string name, string board,
        string source, string words)
    {
        var dll = Dll(name, source);

        var interpreted = await ChipSharpCli.RunAsync("check", dll, "-t", board, "--engine", "interpreter");
        var native = await ChipSharpCli.RunAsync("check", dll, "-t", board, "--engine", "native");

        Assert.Equal(1, interpreted.ExitCode);
        Assert.Contains(words, interpreted.Error, StringComparison.Ordinal);
        Assert.Contains($"-t {board} --engine interpreter --details", interpreted.Error, StringComparison.Ordinal);
        Assert.Equal((0, ""), (native.ExitCode, native.Error));
    }

    /// <summary>A program with a catch: the native code compiles it, the interpreter does not.</summary>
    private const string CatchSource = "try\n{\n    System.Console.WriteLine(1);\n    throw new System.InvalidOperationException();\n}\n" +
        "catch (System.InvalidOperationException)\n{\n    System.Console.WriteLine(0);\n}\n";

    [Theory]
    [InlineData("check", "--emit", "bytecode")]
    [InlineData("check", "--engine", "interpreter")]
    [InlineData("check", "--engine", "native")]
    [InlineData("tir", "--emit", "bytecode")]
    [InlineData("tir", "--engine", "interpreter")]
    [InlineData("tir", "--engine", "native")]
    public async Task Without_a_target_the_engine_options_of_check_and_tir_are_an_error_that_asks_for_one(string command,
        string option, string value)
    {
        var dll = Dll("Catch", CatchSource);

        var run = await ChipSharpCli.RunAsync(command, dll, option, value);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.Output);
        Assert.Equal($"error: chipsharp {command} {option} {value} looks at the program for a target's build: give the target " +
            "too, with -t (e.g. -t pico).", run.Error.TrimEnd());
    }

    [Theory]
    [InlineData("check", "pico", "--emit", "bytecode", "-t pico --engine interpreter")]
    [InlineData("check", "host-bytecode", null, null, "-t host-bytecode")]
    [InlineData("check", "host-vm", null, null, "-t host-vm")]
    [InlineData("tir", "pico", "--engine", "interpreter", "-t pico --engine interpreter")]
    [InlineData("tir", "pico", "--emit", "bytecode", "-t pico --engine interpreter")]
    [InlineData("tir", "host-bytecode", null, null, "-t host-bytecode")]
    public async Task Check_and_tir_refuse_a_catch_for_the_interpreter_as_build_does_and_the_command_they_name_refuses_it_too(
        string command, string target, string? option, string? value, string named)
    {
        var dll = Dll("Catch", CatchSource);

        var run = await ChipSharpCli.RunAsync([command, dll, "-t", target, .. option is null ? [] : new[] { option, value! }]);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("catching exceptions (try/catch) arrives later: 1 place in the top-level statements (IL_0000).", run.Error,
            StringComparison.Ordinal);
        var details = $"For every place, run: chipsharp check {ChipSharpCli.Quoted(dll)} {named} --details";
        Assert.EndsWith(details, run.Error.TrimEnd(), StringComparison.Ordinal);

        // the command the summary ends with finds the same refusal (before small fixes 2 it left -t and --engine out, and
        // found that the program compiles)
        var again = await ChipSharpCli.RunAsync(["check", dll, .. named.Split(' '), "--details"]);
        Assert.Equal(1, again.ExitCode);
        Assert.Contains("catching exceptions (try/catch) arrives later", again.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("check", "pico")]
    [InlineData("check", "host")]
    [InlineData("tir", "pico")]
    [InlineData("tir", "host")]
    public async Task Check_and_tir_for_the_native_code_compile_the_catch(string command, string target)
    {
        var dll = Dll("Catch", CatchSource);

        var native = await ChipSharpCli.RunAsync(command, dll, "-t", target, "--engine", "native");
        var own = await ChipSharpCli.RunAsync(command, dll, "-t", target);

        Assert.Equal((0, ""), (native.ExitCode, native.Error));
        Assert.Equal((0, ""), (own.ExitCode, own.Error));
        Assert.Equal(native.Output, own.Output);
    }

    [Fact]
    public async Task An_engine_that_is_not_one_is_an_error()
    {
        var dll = Dll("Blink", PicoBuild.BlinkSource);

        var check = await ChipSharpCli.RunAsync("check", dll, "-t", "pico", "--engine", "fast");

        Assert.Equal(1, check.ExitCode);
        Assert.Equal("", check.Output);
        Assert.Equal("error: --engine is 'fast'; write \"native\" (the chip's own code) or \"interpreter\" (bytecode run by the VM).",
            check.Error.TrimEnd());
    }
}
