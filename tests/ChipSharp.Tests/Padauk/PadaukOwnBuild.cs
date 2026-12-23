using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Backend.Padauk;
using ChipSharp.Build;
using ChipSharp.Ir;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Padauk;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// Programs built with ChipSharp's own Padauk code generator (src/ChipSharp.Backend.Padauk) for the tests: the own way
/// (<see cref="Link"/>: the toolchain padauk and the runtime's assembly), or with SDCC's sdaspdk and sdldpdk, which read
/// the same dialect (<see cref="LinkWithSdccTools"/>, with stand-ins for the arithmetic helpers,
/// <see cref="StandInHelpers"/>); and as today, through C and SDCC (<see cref="LinkSdcc"/>), to compare with.
/// </summary>
internal static class PadaukOwnBuild
{
    /// <summary>The program linked: its image, its assembly, its words and RAM, and the map's symbols.</summary>
    public sealed record Linked(string Ihx, string Assembly, ulong Words, ulong Ram, IReadOnlyDictionary<string, ulong> Symbols)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Words} words, {Ram} bytes of RAM\n{Assembly}");
    }

    /// <summary>C# with ChipSharp.Hardware, translated as a build does for <paramref name="target"/>.</summary>
    public static TirModule Translate(string source, string name, TargetDescription target, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Translate(dll, target);
    }

    /// <summary>
    /// <paramref name="module"/> built the own way for <paramref name="target"/> in <paramref name="folder"/>: the code
    /// generator padauk, the toolchain padauk (ChipSharp's own assembler and linker, with the stack's bound), the
    /// runtime's files for it (assembly only, the arithmetic helpers among them).
    /// </summary>
    public static Linked Link(TirModule module, TargetDescription target, string folder, string name)
    {
        var own = PadaukBackends.Apply(target, PadaukBackends.Own);
        var linked = module.UsesHeap ? own : own.WithoutHeap();
        var code = Generate(module, linked, name);
        var runtime = new PadaukRuntime();
        var binary = new PadaukToolchain(new PadaukToolchainOptions { OutputFolder = Path.Combine(folder, "own"), ProgramName = name })
            .Build(new GeneratedCode([.. code.Files, .. runtime.Startup(linked).Files, .. runtime.InterruptEntry(linked).Files]),
                linked);
        var use = PadaukMemoryUse.Read(binary);
        return new Linked(binary.Path, code.Files[0].Content, use.CodeUsed / use.CodeWordSize, use.DataUsed,
            new Dictionary<string, ulong>());
    }

    /// <summary>
    /// <see cref="Link"/>, but for a program that writes text: with SDCC's tools (<see cref="LinkWithSdccTools"/>), as
    /// the toolchain padauk's stack bound refuses the runtime's padauk_console_read for now (it reads a string's byte from
    /// program memory by pushing the word's address and returning into it, a return with the stack 2 bytes away).
    /// </summary>
    public static Linked LinkText(TirModule module, TargetDescription target, string folder, string name) =>
        LinkWithSdccTools(module, target, folder, name);

    /// <summary>
    /// <paramref name="module"/>'s .s from the code generator padauk assembled and linked by SDCC's own sdaspdk and
    /// sdldpdk instead (the runtime's C files compiled by SDCC, stand-ins for the helpers): the dialect is theirs too.
    /// </summary>
    public static Linked LinkWithSdccTools(TirModule module, TargetDescription target, string folder, string name)
    {
        var linked = module.UsesHeap ? target : target.WithoutHeap();
        var code = Generate(module, linked, name);
        var runtime = new PadaukRuntime();
        var binary = new SdccToolchain(new SdccToolchainOptions
        {
            OutputFolder = Path.Combine(folder, "sdas"),
            ProgramName = name,
            CacheFolder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "sdcc-cache"),
        }).Build(new GeneratedCode(
        [
            .. code.Files, .. runtime.Startup(linked).Files, .. runtime.InterruptEntry(linked).Files,
            .. StandInHelpers().Select(file => file with { Library = true }),
        ]), linked);
        var use = SdccMemoryUse.Read(binary, linked);
        return new Linked(binary.Path, code.Files[0].Content, use.CodeUsed / 2, use.DataUsed,
            SdccPrograms.MapSymbols(Path.ChangeExtension(binary.Path, ".map")));
    }

    private static GeneratedCode Generate(TirModule module, TargetDescription target, string name)
    {
        var code = new PadaukCodeGenerator().Generate(module, target);
        if (Environment.GetEnvironmentVariable("CHIPSHARP_PADAUK_DUMP") is { Length: > 0 } dump)
        {
            Directory.CreateDirectory(dump);
            File.WriteAllText(Path.Combine(dump, name + "." + target.Name + ".s"), code.Files[0].Content);
        }

        return code;
    }

    /// <summary><paramref name="module"/> built as today, through the C code generator and SDCC: the image and its words.</summary>
    public static (string Ihx, ulong Words, ulong Ram) LinkSdcc(TirModule module, TargetDescription target, string folder,
        string name)
    {
        var linked = module.UsesHeap ? target : target.WithoutHeap();
        var runtime = new PadaukRuntime();
        var binary = new SdccToolchain(new SdccToolchainOptions
        {
            OutputFolder = Path.Combine(folder, "sdcc"),
            ProgramName = name,
            CacheFolder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "sdcc-cache"),
        }).Build(new GeneratedCode(
        [
            .. new CCodeGenerator().Generate(module, linked).Files, .. runtime.Startup(linked).Files,
            .. runtime.InterruptEntry(linked).Files,
        ]), linked);
        var use = SdccMemoryUse.Read(binary, linked);
        return (binary.Path, use.CodeUsed / 2, use.DataUsed);
    }

    /// <summary>
    /// Stand-ins for the runtime's arithmetic helpers, for the tests only (the runtime's own are another piece's), with
    /// the helpers' ABI: <c>__cs_x</c>, <c>__cs_y</c>, <c>__cs_t</c> of 8 bytes, little-endian; mul, divu, divs, modu,
    /// mods and shl, shru, shrs (the count in A) for 8, 16, 32 and 64 bits, the result in <c>__cs_x</c>. Plain loops:
    /// shift and add, shift and subtract.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> StandInHelpers()
    {
        // the helpers' ABI: they change A, p (both bytes), the flags and __cs_t, nothing else; the program's file
        // defines __cs_x, __cs_y and __cs_t, so the count of a loop is in p and a sign in p + 1
        var files = new List<GeneratedFile>();

        foreach (var bits in new[] { 8, 16, 32, 64 })
        {
            var n = bits / 8;
            StringBuilder text = new();
            string Cells(string name, int i) => i == 0 ? name : $"{name}+{i}";
            void Line(string line) => text.Append("    ").Append(line).Append('\n');
            void Label(string label) => text.Append(label).Append(":\n");
            void Global(string label) => text.Append(label).Append("::\n");
            void Start(string module, params string[] globals)
            {
                text = new StringBuilder();
                text.Append("; a stand-in for the arithmetic helpers (tests only)\n    .module ").Append(module).Append('\n');
                foreach (var global in globals.Concat(["__cs_x", "__cs_y", "__cs_t"]))
                {
                    text.Append("    .globl ").Append(global).Append('\n');
                }

                text.Append("    .area CODE\n");
            }

            void End(string module) => files.Add(new GeneratedFile(module + ".s", text.ToString()));
            void Negate(string name)
            {
                for (var i = 0; i < n; i++)
                {
                    Line($"not {Cells(name, i)}");
                }

                Line($"inc {Cells(name, 0)}");
                for (var i = 1; i < n; i++)
                {
                    Line($"addc {Cells(name, i)}");
                }
            }

            // shifts: the count in A
            foreach (var kind in new[] { "shl", "shru", "shrs" })
            {
                var name = $"__cs_{kind}{bits}";
                Start("cs_standin_" + kind + bits, name);
                Global(name);
                Line("mov p, a");
                Label($"{name}_loop");
                Line("mov a, p");
                Line("ceqsn a, #0");
                Line($"goto {name}_step");
                Line("ret");
                Label($"{name}_step");
                Line("dec p");
                if (kind == "shl")
                {
                    Line("sl __cs_x");
                    for (var i = 1; i < n; i++)
                    {
                        Line($"slc {Cells("__cs_x", i)}");
                    }
                }
                else
                {
                    if (kind == "shrs")
                    {
                        Line($"mov a, {Cells("__cs_x", n - 1)}");
                        Line("sl a");
                        Line($"src {Cells("__cs_x", n - 1)}");
                    }
                    else
                    {
                        Line($"sr {Cells("__cs_x", n - 1)}");
                    }

                    for (var i = n - 2; i >= 0; i--)
                    {
                        Line($"src {Cells("__cs_x", i)}");
                    }
                }

                Line($"goto {name}_loop");
                End("cs_standin_" + kind + bits);
            }

            // multiply: shift and add into t
            var mul = $"__cs_mul{bits}";
            Start("cs_standin_mul" + bits, mul);
            Global(mul);
            for (var i = 0; i < n; i++)
            {
                Line($"clear {Cells("__cs_t", i)}");
            }

            Line($"mov a, #{bits}");
            Line("mov p, a");
            Label($"{mul}_loop");
            Line($"sr {Cells("__cs_y", n - 1)}");
            for (var i = n - 2; i >= 0; i--)
            {
                Line($"src {Cells("__cs_y", i)}");
            }

            Line("t1sn.io 0x00, #1");
            Line($"goto {mul}_shift");
            for (var i = 0; i < n; i++)
            {
                Line($"mov a, {Cells("__cs_x", i)}");
                Line($"{(i == 0 ? "add" : "addc")} {Cells("__cs_t", i)}, a");
            }

            Label($"{mul}_shift");
            Line("sl __cs_x");
            for (var i = 1; i < n; i++)
            {
                Line($"slc {Cells("__cs_x", i)}");
            }

            Line("dzsn p");
            Line($"goto {mul}_loop");
            for (var i = 0; i < n; i++)
            {
                Line($"mov a, {Cells("__cs_t", i)}");
                Line($"mov {Cells("__cs_x", i)}, a");
            }

            Line("ret");
            End("cs_standin_mul" + bits);

            // unsigned divide: x the quotient, t the remainder
            var core = $"sh_divide{bits}";
            Start("cs_standin_divide" + bits, core, $"sh_remainder{bits}");
            Global(core);
            for (var i = 0; i < n; i++)
            {
                Line($"clear {Cells("__cs_t", i)}");
            }

            Line($"mov a, #{bits}");
            Line("mov p, a");
            Label($"{core}_loop");
            Line("sl __cs_x");
            for (var i = 1; i < n; i++)
            {
                Line($"slc {Cells("__cs_x", i)}");
            }

            for (var i = 0; i < n; i++)
            {
                Line($"slc {Cells("__cs_t", i)}");
            }

            Line("t1sn.io 0x00, #1");
            Line($"goto {core}_compare");
            Line($"goto {core}_subtract");
            Label($"{core}_compare");
            for (var i = 0; i < n; i++)
            {
                Line($"mov a, {Cells("__cs_t", i)}");
                Line($"{(i == 0 ? "sub" : "subc")} a, {Cells("__cs_y", i)}");
            }

            Line("t0sn.io 0x00, #1");
            Line($"goto {core}_next");
            Label($"{core}_subtract");
            for (var i = 0; i < n; i++)
            {
                Line($"mov a, {Cells("__cs_y", i)}");
                Line($"{(i == 0 ? "sub" : "subc")} {Cells("__cs_t", i)}, a");
            }

            Line("inc __cs_x");
            Label($"{core}_next");
            Line("dzsn p");
            Line($"goto {core}_loop");
            Line("ret");
            Global($"sh_remainder{bits}");
            for (var i = 0; i < n; i++)
            {
                Line($"mov a, {Cells("__cs_t", i)}");
                Line($"mov {Cells("__cs_x", i)}, a");
            }

            Line("ret");
            End("cs_standin_divide" + bits);

            Start("cs_standin_divu" + bits, $"__cs_divu{bits}", core);
            Global($"__cs_divu{bits}");
            Line($"goto {core}");
            End("cs_standin_divu" + bits);
            Start("cs_standin_modu" + bits, $"__cs_modu{bits}", core, $"sh_remainder{bits}");
            Global($"__cs_modu{bits}");
            Line($"call {core}");
            Line($"goto sh_remainder{bits}");
            End("cs_standin_modu" + bits);

            // signed: the magnitudes divided, then the signs (the quotient's of both, the remainder's the dividend's)
            foreach (var quotient in new[] { true, false })
            {
                var name = quotient ? $"__cs_divs{bits}" : $"__cs_mods{bits}";
                Start("cs_standin_" + name[5..], name, core, $"sh_remainder{bits}");
                Global(name);
                Line("clear p+1");
                Line($"mov a, {Cells("__cs_x", n - 1)}");
                Line("sl a");
                Line("t1sn.io 0x00, #1");
                Line($"goto {name}_y");
                Negate("__cs_x");
                Line("inc p+1");
                Label($"{name}_y");
                Line($"mov a, {Cells("__cs_y", n - 1)}");
                Line("sl a");
                Line("t1sn.io 0x00, #1");
                Line($"goto {name}_divide");
                Negate("__cs_y");
                if (quotient)
                {
                    Line("mov a, #1");
                    Line("xor p+1, a");
                }

                Label($"{name}_divide");
                Line($"call {core}");
                if (!quotient)
                {
                    Line($"call sh_remainder{bits}");
                }

                Line("mov a, p+1");
                Line("ceqsn a, #0");
                Line($"goto {name}_negate");
                Line("ret");
                Label($"{name}_negate");
                Negate("__cs_x");
                Line("ret");
                End("cs_standin_" + name[5..]);
            }
        }

        return files;
    }
}
