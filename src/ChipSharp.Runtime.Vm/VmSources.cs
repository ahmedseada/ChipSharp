using ChipSharp.Abstractions;

namespace ChipSharp.Runtime.Vm;

/// <summary>
/// The VM's C (chipsharp_vm.c, chipsharp_vm.h) and the opcode table it is built from (chipsharp_bytecode.h, which
/// ChipSharp.Bytecode writes), as every interpreter build compiles them with the glue the "vm" code generator writes
/// for the program (chipsharp_vm_config.h, the image, the thunks).
/// </summary>
public static class VmSources
{
    /// <summary>The VM: the image's loader, the dispatch loop, the collector's roots, the entry points.</summary>
    public const string SourceFileName = "chipsharp_vm.c";

    /// <summary>What the VM and the glue share: the cells, the thunks' signature, the image's symbol.</summary>
    public const string HeaderFileName = "chipsharp_vm.h";

    /// <summary>The opcodes and the image's layout (ChipSharp.Bytecode's).</summary>
    public const string BytecodeHeaderFileName = "chipsharp_bytecode.h";

    /// <summary>The glue's settings for the VM (the stacks' sizes, the opcodes the program uses, the heap).</summary>
    public const string ConfigFileName = "chipsharp_vm_config.h";

    /// <summary>The VM's files, as a build compiles them (the config is the glue's).</summary>
    public static IReadOnlyList<GeneratedFile> Files { get; } =
    [
        new(SourceFileName, Read(SourceFileName)),
        new(HeaderFileName, Read(HeaderFileName)),
        new(BytecodeHeaderFileName, Read(BytecodeHeaderFileName)),
    ];

    /// <summary>One of the VM's files, e.g. <see cref="SourceFileName"/>.</summary>
    public static string Read(string fileName)
    {
        var assembly = typeof(VmSources).Assembly;
        using var stream = assembly.GetManifestResourceStream(fileName)
            ?? throw new ChipSharpException($"The VM's source '{fileName}' is missing from {assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
