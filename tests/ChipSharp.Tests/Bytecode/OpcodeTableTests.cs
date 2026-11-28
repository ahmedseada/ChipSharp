using ChipSharp.Abstractions;
using ChipSharp.Bytecode;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Bytecode;

/// <summary>
/// The opcode table is the single source of truth of ChipSharp bytecode: each opcode once, by byte and by name, every
/// opcode of the enum in it; chipsharp_bytecode.h, the C VM's view of it, says the same (with CHIPSHARP_REGENERATE=1 the
/// test writes the header instead); the stable list of externals has every function of the hardware contract the
/// program calls.
/// </summary>
public sealed class OpcodeTableTests
{
    private static string HeaderPath => Path.Combine(Repository.Root, "src", "ChipSharp.Bytecode", BytecodeHeader.FileName);

    [Fact]
    public void Each_opcode_has_one_byte_and_one_name_and_the_enum_has_no_other()
    {
        Assert.Equal(OpcodeTable.All.Count, OpcodeTable.All.Select(info => info.Opcode).Distinct().Count());
        Assert.Equal(OpcodeTable.All.Count, OpcodeTable.All.Select(info => info.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Enum.GetValues<Opcode>().Order(), OpcodeTable.All.Select(info => info.Opcode));
        Assert.All(OpcodeTable.All, info => Assert.Matches("^[A-Z][A-Z0-9_]*$", info.Name));
        Assert.All(OpcodeTable.All.Where(info => info.IsBranch), info =>
            Assert.Contains(info.Operands, new[] { OperandFormat.I8, OperandFormat.I16 }));
    }

    [Fact]
    public void The_header_is_what_the_table_writes()
    {
        var text = BytecodeHeader.Text();
        if (Environment.GetEnvironmentVariable(ChipFiles.RegenerateVariable) == "1")
        {
            File.WriteAllText(HeaderPath, text);
        }

        Assert.True(File.Exists(HeaderPath), $"{HeaderPath} is missing: run the tests with CHIPSHARP_REGENERATE=1.");
        Assert.Equal(text.ReplaceLineEndings("\n"), File.ReadAllText(HeaderPath).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void The_header_names_every_opcode_and_the_layout()
    {
        var text = BytecodeHeader.Text();
        Assert.All(OpcodeTable.All, info => Assert.Contains($"CHIPSHARP_OPCODE({info.Name}, 0x{(int)info.Opcode:X2}, ", text));
        Assert.Contains("#define CHIPSHARP_BC_HEADER_SIZE 20\n", text);
        Assert.Contains("#define CHIPSHARP_BC_HEADER_CRC 12\n", text);
        Assert.Contains("#define CHIPSHARP_BC_INFO_FIELDS 15\n", text);
        Assert.Contains("#define CHIPSHARP_BC_INFO_CONST_RELOCATED_START 12\n", text);
        Assert.Contains("#define CHIPSHARP_BC_FLAG_USES_HEAP 0x8\n", text);
        Assert.Contains("#define CHIPSHARP_BC_FLAG_SMALL 0x20\n", text);
        Assert.Contains("#define CHIPSHARP_BC_SMALL_METHOD_ENTRY_SIZE 6\n", text);
        Assert.Contains("#define CHIPSHARP_BC_SIG_POINTER 5\n", text);
        Assert.Contains("#define CHIPSHARP_BC_RELOCATION_METHOD 3\n", text);
        Assert.Contains("CHIPSHARP_ABI_EXTERNAL(0, ChipSharp_Runtime_PinOutput)", text);
        Assert.Contains("CHIPSHARP_ABI_EXTERNAL(307, memcpy)", text);
    }

    [Fact]
    public void The_stable_externals_have_the_hardware_contract_and_no_name_twice()
    {
        Assert.Equal(BytecodeAbi.Externals.Count, BytecodeAbi.Externals.Distinct(StringComparer.Ordinal).Count());
        Assert.All(HardwareContract.Functions.Where(f => f.Kind == HardwareFunctionKind.Runtime),
            function => Assert.NotNull(BytecodeAbi.ExternalIndex(function.Name)));
        Assert.Equal(0, BytecodeAbi.ExternalIndex("ChipSharp_Runtime_PinOutput"));
        Assert.Null(BytecodeAbi.ExternalIndex("chipsharp_new_object"));
    }
}
