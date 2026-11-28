using ChipSharp.Bytecode;
using ChipSharp.Ir;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Vm;

/// <summary>
/// The C VM on the PC (host-vm), running hand-assembled bytecode with the real windows-x64 runtime: calls and returns,
/// the runtime's functions through the thunks, the image's checks, a stack overflow, failures with .NET's messages.
/// </summary>
public sealed class VmHostTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [HostFact]
    public void Main_calls_a_method_and_the_runtime_and_its_result_is_the_exit_code()
    {
        var vm = new VmAssembler();
        var writeLine = vm.External("ChipSharp_Runtime_WriteLineInt32", TirType.Void, TirType.I32);
        vm.Method(returnCells: 1)
            .I32(42).Op8(Opcode.Call, 1).Op8(Opcode.CallExt, writeLine)
            .Op8(Opcode.LdcI32S8, 42).Op(Opcode.Ret);
        vm.Method(parameterCells: 1, returnCells: 1)
            .Op(Opcode.LdL0).Op(Opcode.LdL0).Op(Opcode.MulI32).Op(Opcode.Ret);

        var (output, _, exitCode) = VmHost.BuildAndRun(vm.Build("Square"), _scratch);

        Assert.Equal("1764\r\n", output);
        Assert.Equal(42, exitCode);
    }

    [HostFact]
    public void Every_opcode_that_computes_gives_what_dotnet_gives()
    {
        var vm = new VmAssembler();
        var main = vm.Method(returnCells: 1, maxStack: 32);
        var checks = new VmOpcodeChecks(vm, main);
        checks.AddArithmetic();
        main.Op(Opcode.LdcI32_0).Op(Opcode.Ret);

        var (output, error, exitCode) = VmHost.BuildAndRun(vm.Build("Arithmetic"), _scratch);

        Assert.Equal("", error);
        AssertLines(checks.Expected, output);
        Assert.Equal(0, exitCode);
    }

    [HostFact]
    public void Locals_memory_statics_constants_and_calls_work_as_the_format_says()
    {
        var vm = new VmAssembler();
        var main = vm.Method(frameCells: 24, returnCells: 1, maxStack: 32);
        var square = 1;
        vm.Method(parameterCells: 1, returnCells: 1).Op(Opcode.LdL0).Op(Opcode.LdL0).Op(Opcode.MulI32).Op(Opcode.Ret);
        var factorial = 2;
        vm.Method(parameterCells: 1, returnCells: 1)
            .Op(Opcode.LdL0).Op(Opcode.LdcI32_1).Branch(Opcode.BgtS8, "recurse").Op(Opcode.LdcI32_1).Op(Opcode.Ret)
            .Label("recurse").Op(Opcode.LdL0).Op(Opcode.LdL0).Op8(Opcode.AddI32S8, 0xFF).Op16(Opcode.CallW, factorial)
            .Op(Opcode.MulI32).Op(Opcode.Ret);
        var checks = new VmOpcodeChecks(vm, main);
        checks.AddMemory(square, factorial);
        main.Op(Opcode.LdcI32_0).Op(Opcode.Ret);

        var (output, error, exitCode) = VmHost.BuildAndRun(vm.Build("Memory"), _scratch);

        Assert.Equal("", error);
        AssertLines(checks.Expected, output);
        Assert.Equal(0, exitCode);
    }

    /// <summary>The lines one by one, so that a failure names the first line that differs.</summary>
    private static void AssertLines(string expected, string actual)
    {
        var want = expected.Split(Environment.NewLine);
        var got = actual.Split(Environment.NewLine);
        for (var i = 0; i < Math.Min(want.Length, got.Length); i++)
        {
            Assert.True(want[i] == got[i], $"line {i + 1}: expected '{want[i]}', got '{got[i]}'");
        }

        Assert.Equal(want.Length, got.Length);
    }
}
