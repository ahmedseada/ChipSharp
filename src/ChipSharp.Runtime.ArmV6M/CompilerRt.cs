using System.Text;
using ChipSharp.Abstractions;

namespace ChipSharp.Runtime.ArmV6M;

/// <summary>
/// Float arithmetic in software for chips with no float hardware: LLVM's compiler-rt builtins, the functions LLVM
/// calls for float and double operations on ARM (__aeabi_fadd, __aeabi_dmul, __aeabi_f2iz, __aeabi_l2d, ...), each
/// rounded exactly as IEEE 754 says, with subnormal numbers, infinities and NaN. The files are compiler-rt's
/// (llvmorg-23.1.6, compiler-rt/lib/builtins), unchanged, in CompilerRt/ with their license (Apache-2.0 WITH
/// LLVM-exception, CompilerRt/LICENSE.TXT).
/// </summary>
/// <remarks>
/// A build compiles the 31 .c files in the six <see cref="Units"/>: each unit is one C file with the text of its .c
/// files one after the other (with <c>#line</c>, so that a message names the file it is about). Files that set up a
/// header differently (float or double, the integer a conversion makes) are in different units. That compiles in a
/// third of the time of 31 files, into the same code.
/// <para>
/// A chip with float hardware (an ARMv7-M chip's FPU, <see cref="FloatHardware"/>) needs only what its FPU does not do:
/// <see cref="Sources(FloatHardware, bool)"/> leaves out the files of the operations it has, and for the hard-float ABI
/// (floats passed in the FPU's registers) defines COMPILER_RT_ARMHF_TARGET in each unit, so that the __aeabi_ functions
/// LLVM calls keep the base calling convention the run-time ABI gives them (compiler-rt's int_lib.h, AEABI_RTABI).
/// </para>
/// </remarks>
public static class CompilerRt
{
    /// <summary>What the names of the compiler-rt files start with among the assembly's resources.</summary>
    private const string Prefix = "compiler-rt/";

    /// <summary>The name of every compiler-rt file: the .c files and the headers (.h, .inc) they include.</summary>
    public static IReadOnlyList<string> FileNames { get; } =
    [
        .. typeof(CompilerRt).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(name => name[Prefix.Length..])
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The units a build compiles, each with the compiler-rt .c files it holds, in order.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<string> Files)> Units { get; } =
    [
        ("compiler_rt_float32.c",
            ["addsf3.c", "subsf3.c", "mulsf3.c", "divsf3.c", "comparesf2.c", "fixsfsi.c", "fixunssfsi.c", "floatsisf.c",
                "floatunsisf.c", "floatdisf.c"]),
        ("compiler_rt_float64.c",
            ["adddf3.c", "subdf3.c", "muldf3.c", "divdf3.c", "comparedf2.c", "fixdfsi.c", "fixunsdfsi.c", "floatsidf.c",
                "floatunsidf.c", "floatdidf.c"]),
        ("compiler_rt_float32_int64.c", ["fixsfdi.c", "fixunssfdi.c", "floatundisf.c", "clzsi2.c", "clzdi2.c", "fp_mode.c"]),
        ("compiler_rt_float64_int64.c", ["fixdfdi.c", "fixunsdfdi.c", "floatundidf.c"]),
        ("compiler_rt_extend.c", ["extendsfdf2.c"]),
        ("compiler_rt_trunc.c", ["truncdfsf2.c"]),
    ];

    /// <summary>What a build compiles: the headers as they are, and the <see cref="Units"/>.</summary>
    public static IReadOnlyList<GeneratedFile> Sources() =>
    [
        .. FileNames.Where(name => !name.EndsWith(".c", StringComparison.Ordinal)).Select(File),
        .. Units.Select(unit => Unit(unit.Name, unit.Files)),
    ];

    /// <summary>
    /// The compiler-rt files whose operations an FPU of single precision does itself (VADD.F32, VCMP.F32, VCVT between a
    /// float and a 32-bit integer): a Cortex-M4F's fpv4-sp-d16.
    /// </summary>
    public static IReadOnlyList<string> SingleInHardware { get; } =
        ["addsf3.c", "subsf3.c", "mulsf3.c", "divsf3.c", "comparesf2.c", "fixsfsi.c", "fixunssfsi.c", "floatsisf.c", "floatunsisf.c"];

    /// <summary>
    /// The files an FPU of double precision does too (a Cortex-M7's fpv5-d16): the double operations, the conversions
    /// between a double and a 32-bit integer, and between float and double. What converts to and from 64-bit integers
    /// stays compiler-rt's on every FPU.
    /// </summary>
    public static IReadOnlyList<string> DoubleInHardware { get; } =
    [
        "adddf3.c", "subdf3.c", "muldf3.c", "divdf3.c", "comparedf2.c", "fixdfsi.c", "fixunsdfsi.c", "floatsidf.c",
        "floatunsidf.c", "extendsfdf2.c", "truncdfsf2.c",
    ];

    /// <summary>
    /// What a build compiles for a chip with <paramref name="hardware"/>: the headers, and the <see cref="Units"/> without
    /// the files of what the FPU does (a unit left with none is left out); with <paramref name="hardFloatAbi"/>, each unit
    /// starts with <c>#define COMPILER_RT_ARMHF_TARGET 1</c>. <see cref="FloatHardware.None"/> without the hard ABI is
    /// <see cref="Sources()"/>.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Sources(FloatHardware hardware, bool hardFloatAbi)
    {
        var done = new HashSet<string>(StringComparer.Ordinal);
        if (hardware != FloatHardware.None)
        {
            done.UnionWith(SingleInHardware);
        }

        if (hardware == FloatHardware.Double)
        {
            done.UnionWith(DoubleInHardware);
        }

        var prefix = hardFloatAbi ? "#define COMPILER_RT_ARMHF_TARGET 1\n" : "";
        return
        [
            .. FileNames.Where(name => !name.EndsWith(".c", StringComparison.Ordinal)).Select(File),
            .. Units.Select(unit => (unit.Name, Files: unit.Files.Where(file => !done.Contains(file)).ToList()))
                .Where(unit => unit.Files.Count > 0)
                .Select(unit => Unit(unit.Name, unit.Files, prefix)),
        ];
    }

    /// <summary>One compiler-rt file, unchanged, e.g. "adddf3.c" or "fp_lib.h".</summary>
    public static GeneratedFile File(string fileName) =>
        new(fileName, EmbeddedText.Read(typeof(CompilerRt), Prefix + fileName));

    private static GeneratedFile Unit(string name, IEnumerable<string> files, string prefix = "")
    {
        var text = new StringBuilder("// compiler-rt's ")
            .Append(string.Join(", ", files))
            .Append(" (ChipSharp.Runtime.ArmV6M/CompilerRt), compiled as one file\n")
            .Append(prefix);
        foreach (var file in files)
        {
            text.Append("#line 1 \"").Append(file).Append("\"\n").Append(File(file).Content).Append('\n');
        }

        return new GeneratedFile(name, text.ToString());
    }
}

/// <summary>What a chip's FPU does of float arithmetic: compiler-rt does the rest (<see cref="CompilerRt.Sources(FloatHardware, bool)"/>).</summary>
public enum FloatHardware
{
    /// <summary>No FPU: every float and double operation is compiler-rt's (ARMv6-M, the Cortex-M3, RISC-V without F).</summary>
    None,

    /// <summary>Floats in hardware, doubles not (fpv4-sp-d16, fpv5-sp-d16: Cortex-M4F, M33, a single-precision M7).</summary>
    Single,

    /// <summary>Floats and doubles in hardware (fpv5-d16: a Cortex-M7 with the double-precision FPU).</summary>
    Double,
}
