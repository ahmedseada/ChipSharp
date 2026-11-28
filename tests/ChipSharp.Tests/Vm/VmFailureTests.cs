using System.Buffers.Binary;
using ChipSharp.Bytecode;
using ChipSharp.Ir;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Vm;

/// <summary>
/// How a program the VM runs stops on the PC where .NET throws, with .NET's text on standard error and exit code 1 (a
/// stack overflow: .NET's 0xC00000FD), and how the VM refuses an image that is not one it can run; and the collector,
/// which reads the VM's stack.
/// </summary>
public sealed class VmFailureTests : IDisposable
{
    private const string Unhandled = "Unhandled exception. ";
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    public static TheoryData<string, string> Divisions => new()
    {
        { "DIV_I32 0", "System.DivideByZeroException: Attempted to divide by zero." },
        { "REMU_I32 0", "System.DivideByZeroException: Attempted to divide by zero." },
        { "DIV_I32 -1", "System.OverflowException: Arithmetic operation resulted in an overflow." },
        { "REM_I64 -1", "System.OverflowException: Arithmetic operation resulted in an overflow." },
        { "DIVU_I64 0", "System.DivideByZeroException: Attempted to divide by zero." },
    };

    [HostTheory]
    [MemberData(nameof(Divisions))]
    public void A_division_that_dotnet_throws_for_stops_with_its_message(string division, string message)
    {
        var parts = division.Split(' ');
        var opcode = OpcodeTable.Find(parts[0])!.Opcode;
        var wide = parts[0].EndsWith("I64", StringComparison.Ordinal);
        var divisor = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        var vm = new VmAssembler();
        var code = vm.Method(returnCells: 1);
        if (wide)
        {
            code.I64(long.MinValue).I64(divisor).Op(opcode).Op(Opcode.L2I);
        }
        else
        {
            code.I32(int.MinValue).I32(divisor).Op(opcode);
        }

        code.Op(Opcode.Ret);

        var (output, error, exitCode) = VmHost.BuildAndRun(vm.Build("Division"), _scratch);

        Assert.Equal("", output);
        Assert.Equal(Unhandled + message + "\r\n", error);
        Assert.Equal(1, exitCode);
    }

    [HostFact]
    public void A_null_check_of_null_stops_with_a_NullReferenceException()
    {
        var vm = new VmAssembler();
        vm.Method(returnCells: 1).Op(Opcode.LdNull).Op(Opcode.NullChk).Op(Opcode.Pop2).Op(Opcode.LdcI32_0).Op(Opcode.Ret);

        var (_, error, exitCode) = VmHost.BuildAndRun(vm.Build("Null"), _scratch);

        Assert.Equal(Unhandled + "System.NullReferenceException: Object reference not set to an instance of an object.\r\n", error);
        Assert.Equal(1, exitCode);
    }

    [HostFact]
    public void A_recursion_with_no_end_stops_with_Stack_overflow_as_dotnet_does()
    {
        var vm = new VmAssembler();
        var writeLine = vm.External("ChipSharp_Runtime_WriteLineInt32", TirType.Void, TirType.I32);
        vm.Method(returnCells: 1).Op(Opcode.LdcI32_1).Op8(Opcode.Call, 1).Op(Opcode.Ret);
        vm.Method(parameterCells: 1, frameCells: 4, returnCells: 1)
            .Op(Opcode.LdL0).Op8(Opcode.AddI32S8, 1).Op8(Opcode.Call, 1).Op(Opcode.Ret);
        _ = writeLine;

        var (output, error, exitCode) = VmHost.BuildAndRun(vm.Build("Recursion"), _scratch, false, ("vm.stack", "64K"));

        Assert.Equal("", output);
        Assert.Equal("Stack overflow.\r\n", error);
        Assert.Equal(unchecked((int)0xC00000FD), exitCode);
    }

    [HostFact]
    public void A_deep_recursion_that_fits_the_stack_runs()
    {
        // 50,000 calls deep: sum(n) = n + sum(n - 1), on the PC's 4 MB stack
        var vm = new VmAssembler();
        var writeLine = vm.External("ChipSharp_Runtime_WriteLineInt32", TirType.Void, TirType.I32);
        vm.Method(returnCells: 1).I32(50_000).Op8(Opcode.Call, 1).Op8(Opcode.CallExt, writeLine).Op(Opcode.LdcI32_0).Op(Opcode.Ret);
        vm.Method(parameterCells: 1, returnCells: 1)
            .Op(Opcode.LdL0).Branch(Opcode.BrTrueS8, "more").Op(Opcode.LdcI32_0).Op(Opcode.Ret)
            .Label("more").Op(Opcode.LdL0).Op(Opcode.LdL0).Op8(Opcode.AddI32S8, 0xFF).Op8(Opcode.Call, 1).Op(Opcode.AddI32)
            .Op(Opcode.Ret);

        var (output, error, exitCode) = VmHost.BuildAndRun(vm.Build("Deep"), _scratch);

        Assert.Equal("", error);
        Assert.Equal($"{50_000L * 50_001 / 2}\r\n", output);
        Assert.Equal(0, exitCode);
    }

    public static TheoryData<string, string> BrokenImages => new()
    {
        { "magic", "is not ChipSharp's: it does not start with CSBC." },
        { "version", "is of another version than this VM runs: build it again." },
        { "crc", "is damaged: its CRC-32 is wrong." },
        { "pointer", "is for another chip: its pointers or its byte order are not this chip's." },
        { "opcode", "has an instruction or a method this VM does not have." },
    };

    [HostTheory]
    [MemberData(nameof(BrokenImages))]
    public void The_VM_refuses_an_image_it_cannot_run_before_anything_runs(string broken, string message)
    {
        var vm = new VmAssembler();
        var writeLine = vm.External("ChipSharp_Runtime_WriteLineInt32", TirType.Void, TirType.I32);
        vm.Method(returnCells: 1).Op(Opcode.LdcI32_7).Op8(Opcode.CallExt, writeLine).Op(Opcode.Nop).Op(Opcode.LdcI32_0)
            .Op(Opcode.Ret);

        // the image is broken in the C the glue writes, past the glue's own checks
        var (output, error, exitCode) = VmHost.BuildAndRun(vm.Build("Broken"), _scratch, breakImage: image =>
        {
            switch (broken)
            {
                case "magic":
                    image[0] = (byte)'X';
                    break;
                case "version":
                    image[BytecodeFormat.VersionOffset] = 9;
                    break;
                case "crc":
                    image[^1] ^= 1;
                    break;
                case "pointer":
                    image[BytecodeFormat.FlagsOffset] = (byte)BytecodeFlagsExtensions.ForPointerSize(4);
                    break;
                default:
                    image[Array.LastIndexOf(image, (byte)Opcode.Nop)] = 0xFF; // no opcode has 0xFF
                    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(BytecodeFormat.CrcOffset),
                        Backend.Vm.VmImage.Crc32(image.AsSpan(BytecodeFormat.HeaderSize)));
                    break;
            }
        });

        // an instruction is found bad when it runs, after what came before it
        Assert.Equal(broken == "opcode" ? "7" + Environment.NewLine : "", output);
        Assert.Equal(Unhandled + "System.InvalidProgramException: The program's bytecode " + message + Environment.NewLine,
            error);
        Assert.Equal(1, exitCode);
    }

    [HostFact]
    public void A_damaged_image_is_refused_when_it_is_built()
    {
        var vm = new VmAssembler();
        vm.Method(returnCells: 1).Op(Opcode.LdcI32_0).Op(Opcode.Ret);
        var program = vm.Build("Damaged");
        program.Image[^1] ^= 1;

        var e = Assert.Throws<Abstractions.ChipSharpException>(() => VmHost.BuildAndRun(program, _scratch));
        Assert.Contains("its CRC-32 is wrong", e.Message, StringComparison.Ordinal);
    }
}
