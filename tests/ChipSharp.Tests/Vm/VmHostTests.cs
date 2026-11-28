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
}
