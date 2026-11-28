using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Tests.Host;
using ChipSharp.Toolchain.Clang;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Sdcc;

/// <summary>
/// ChipSharp's IEEE 754 float routines for SDCC (the toolchain's sdcc_float.c), built for this PC with clang into a DLL
/// (no C runtime: the file is freestanding, and Windows' long has 32 bits as SDCC's) and called directly, checked
/// against .NET itself for every pair of the special values and a million random ones: every operation SDCC calls a
/// routine for (the four arithmetic ones, the comparisons, a float made each integer type and each integer type made a
/// float) must give .NET's bits, NaN's too: a NaN operand is the result, made quiet (the first's when both are, SSE's
/// rule, which .NET's own results follow where only one is), an invalid operation the PC's default NaN, 0xFFC00000.
/// The simulated chips run the same routines (<see cref="ChipSharp.Tests.Backends.SdccFloatFuzzTests"/>).
/// </summary>
public sealed class SdccFloatRoutineTests
{
    private const int RandomPairs = 1_000_000;

    /// <summary>The DLL's entry point: applies operation op (its place in <see cref="Operations"/>) to the bits a and b.</summary>
    private const string HarnessSource = """
        typedef unsigned int u32;
        typedef unsigned long long u64;

        int _fltused = 0; /* the MSVC target asks for it when C uses floating point */

        float __fsadd(float, float);
        float __fssub(float, float);
        float __fsmul(float, float);
        float __fsdiv(float, float);
        unsigned char chipsharp_float_compare(float, float);
        _Bool __fslt(float, float);
        _Bool __fseq(float, float);
        _Bool __fsneq(float, float);
        signed long __fs2slong(float);
        unsigned long __fs2ulong(float);
        signed long long __fs2slonglong(float);
        unsigned long long __fs2ulonglong(float);
        signed int __fs2sint(float);
        unsigned int __fs2uint(float);
        signed char __fs2schar(float);
        unsigned char __fs2uchar(float);
        float __slong2fs(signed long);
        float __ulong2fs(unsigned long);
        float __slonglong2fs(signed long long);
        float __ulonglong2fs(unsigned long long);
        float __sint2fs(signed int);
        float __uint2fs(unsigned int);
        float __schar2fs(signed char);
        float __uchar2fs(unsigned char);

        static float f(u64 bits) { union { u32 b; float v; } x; x.b = (u32)bits; return x.v; }
        static u64 of(float v) { union { u32 b; float v; } x; x.v = v; return x.b; }

        __declspec(dllexport) u64 chipsharp_test_sdcc_float(int op, u64 a, u64 b)
        {
            switch (op)
            {
                case 0: return of(__fsadd(f(a), f(b)));
                case 1: return of(__fssub(f(a), f(b)));
                case 2: return of(__fsmul(f(a), f(b)));
                case 3: return of(__fsdiv(f(a), f(b)));
                case 4: return chipsharp_float_compare(f(a), f(b));
                case 5: return __fslt(f(a), f(b));
                case 6: return __fseq(f(a), f(b));
                case 7: return __fsneq(f(a), f(b));
                case 8: return (u64)(long long)__fs2slong(f(a));
                case 9: return __fs2ulong(f(a));
                case 10: return (u64)__fs2slonglong(f(a));
                case 11: return __fs2ulonglong(f(a));
                case 12: return (u64)(long long)(short)__fs2sint(f(a));
                case 13: return (unsigned short)__fs2uint(f(a));
                case 14: return (u64)(long long)__fs2schar(f(a));
                case 15: return __fs2uchar(f(a));
                case 16: return of(__slong2fs((signed long)(int)a));
                case 17: return of(__ulong2fs((u32)a));
                case 18: return of(__slonglong2fs((long long)a));
                case 19: return of(__ulonglong2fs(a));
                case 20: return of(__sint2fs((short)a));
                case 21: return of(__uint2fs((unsigned short)a));
                case 22: return of(__schar2fs((signed char)a));
                case 23: return of(__uchar2fs((unsigned char)a));
                default: return 0xDEAD;
            }
        }
        """;

    /// <summary>The operations, in the harness's order, each with what .NET computes.</summary>
    private static readonly Operation[] Operations =
    [
        new("__fsadd", Takes.Floats, (a, b) => Arithmetic(a, b, (x, y) => x + y)),
        new("__fssub", Takes.Floats, (a, b) => Arithmetic(a, b, (x, y) => x - y)),
        new("__fsmul", Takes.Floats, (a, b) => Arithmetic(a, b, (x, y) => x * y)),
        new("__fsdiv", Takes.Floats, (a, b) => Arithmetic(a, b, (x, y) => x / y)),
        new(SdccFloat.CompareFunction, Takes.Floats, (a, b) => Order(F(a), F(b))),
        new("__fslt", Takes.Floats, (a, b) => Flag(F(a) < F(b))),
        new("__fseq", Takes.Floats, (a, b) => Flag(F(a) == F(b))),
        new("__fsneq", Takes.Floats, (a, b) => Flag(F(a) != F(b))),
        new("__fs2slong", Takes.Floats, (a, _) => (ulong)(long)(int)F(a)),
        new("__fs2ulong", Takes.Floats, (a, _) => (uint)F(a)),
        new("__fs2slonglong", Takes.Floats, (a, _) => (ulong)(long)F(a)),
        new("__fs2ulonglong", Takes.Floats, (a, _) => (ulong)F(a)),
        new("__fs2sint", Takes.Floats, (a, _) => (ulong)(long)Math.Clamp((int)F(a), short.MinValue, short.MaxValue)),
        new("__fs2uint", Takes.Floats, (a, _) => Math.Min((uint)F(a), ushort.MaxValue)),
        new("__fs2schar", Takes.Floats, (a, _) => (ulong)(long)Math.Clamp((int)F(a), sbyte.MinValue, sbyte.MaxValue)),
        new("__fs2uchar", Takes.Floats, (a, _) => Math.Min((uint)F(a), byte.MaxValue)),
        new("__slong2fs", Takes.Integer, (a, _) => Of((int)a)),
        new("__ulong2fs", Takes.Integer, (a, _) => Of((uint)a)),
        new("__slonglong2fs", Takes.Integer, (a, _) => Of((long)a)),
        new("__ulonglong2fs", Takes.Integer, (a, _) => Of(a)),
        new("__sint2fs", Takes.Integer, (a, _) => Of((short)a)),
        new("__uint2fs", Takes.Integer, (a, _) => Of((ushort)a)),
        new("__schar2fs", Takes.Integer, (a, _) => Of((sbyte)a)),
        new("__uchar2fs", Takes.Integer, (a, _) => Of((byte)a)),
    ];

    /// <summary>
    /// The special values: zeros, infinities, NaNs (quiet and signaling, each sign, payloads), the smallest and largest
    /// subnormals and normals, 1 and its neighbours, powers of two where conversions saturate or round, halves.
    /// </summary>
    internal static readonly uint[] Specials =
    [
        0x00000000, 0x80000000, 0x7F800000, 0xFF800000, 0x7FC00000, 0xFFC00000, 0x7F800001, 0x7FA00000, 0xFFBFFFFF,
        0x7FC00001, 0x00000001, 0x80000001, 0x00000003, 0x007FFFFF, 0x807FFFFF, 0x00400000, 0x00800000, 0x80800000,
        0x00800001, 0x7F7FFFFF, 0xFF7FFFFF, 0x7F000000, 0x3F800000, 0xBF800000, 0x3F800001, 0x3F7FFFFF, 0x3F000000,
        0xBF000000, 0x3FC00000, 0x40000000, 0x34000000, 0x33800000, 0x4B000000, 0x4B000001, 0x4B800000, 0x4EFFFFFF,
        0x4F000000, 0xCF000000, 0xCF000001, 0x4F800000, 0x5EFFFFFF, 0x5F000000, 0xDF000000, 0xDF000001, 0x5F800000,
        0x47000000, 0xC7000000, 0x46FFFE00, 0x437F0000, 0x43000000, 0xC3010000,
    ];

    private static readonly Lazy<Harness> Built = new(Build);

    private delegate ulong Harness(int op, ulong a, ulong b);

    private enum Takes
    {
        Floats,
        Integer,
    }

    [HostFact]
    public void Every_routine_gives_dotnets_bits_for_the_special_values_and_a_million_random_ones()
    {
        var harness = Built.Value;
        var mismatches = new List<string>();
        long count = 0;
        for (var op = 0; op < Operations.Length; op++)
        {
            var operation = Operations[op];
            var wrong = 0;
            foreach (var (a, b) in Cases(operation.Takes, new Random(op + 1)))
            {
                var (expected, actual) = (operation.Dotnet(a, b), harness(op, a, b));
                count++;
                if (expected != actual && wrong++ < 3)
                {
                    mismatches.Add($"{operation.Name}(0x{a:X}, 0x{b:X}): .NET 0x{expected:X}, ChipSharp's 0x{actual:X}");
                }
            }
        }

        Assert.True(mismatches.Count == 0, string.Join('\n', mismatches));
        Assert.True(count >= (long)Operations.Length * RandomPairs, $"{count} cases");
    }

    /// <summary>
    /// Where only one operand is NaN, .NET's own result is that NaN made quiet, and an invalid operation gives
    /// 0xFFC00000: the rule <see cref="Arithmetic"/> takes for two NaNs, where the JIT may swap the operands of + and *.
    /// </summary>
    [Fact]
    public void Dotnet_gives_the_NaN_operand_made_quiet_and_0xFFC00000_for_an_invalid_operation()
    {
        foreach (var nan in Specials.Where(IsNaN))
        {
            foreach (var other in Specials.Where(bits => !IsNaN(bits)))
            {
                var quiet = nan | 0x00400000u;
                Assert.Equal(quiet, BitConverter.SingleToUInt32Bits(F(nan) + F(other)));
                Assert.Equal(quiet, BitConverter.SingleToUInt32Bits(F(other) - F(nan)));
                Assert.Equal(quiet, BitConverter.SingleToUInt32Bits(F(nan) * F(other)));
                Assert.Equal(quiet, BitConverter.SingleToUInt32Bits(F(other) / F(nan)));
            }
        }

        Assert.Equal(0xFFC00000u, BitConverter.SingleToUInt32Bits(F(0x7F800000) - F(0x7F800000)));
        Assert.Equal(0xFFC00000u, BitConverter.SingleToUInt32Bits(F(0) * F(0xFF800000)));
        Assert.Equal(0xFFC00000u, BitConverter.SingleToUInt32Bits(F(0x80000000) / F(0)));
    }

    /// <summary>The source the toolchain cuts into modules: one for each function, each defining it.</summary>
    [Fact]
    public void Each_module_defines_its_function_and_the_routines_have_SDCCs_names()
    {
        foreach (var (function, module) in SdccFloat.Modules)
        {
            Assert.Equal(SdccFloat.ModuleFileName(function), module.FileName);
            Assert.True(module.Library);
            Assert.Matches($@"(?m)^[a-z_][\w ]*\b{function}\(", module.Content);
        }

        string[] sdccs =
        [
            "__fsadd", "__fssub", "__fsmul", "__fsdiv", "__fslt", "__fseq", "__fsneq", "__fs2schar", "__fs2uchar",
            "__fs2sint", "__fs2uint", "__fs2slong", "__fs2ulong", "__fs2slonglong", "__fs2ulonglong", "__schar2fs",
            "__uchar2fs", "__sint2fs", "__uint2fs", "__slong2fs", "__ulong2fs", "__slonglong2fs", "__ulonglong2fs",
        ];
        Assert.All(sdccs, name => Assert.Contains(name, SdccFloat.Modules.Keys));
        Assert.Contains(SdccFloat.CompareFunction, SdccFloat.Modules.Keys);
        Assert.Equal(["__fsadd", "chipsharp_float_compare"],
            SdccFloat.Referenced("S ___fsadd Ref000000\nS _main Def000000\nS _chipsharp_float_compare Ref000000\nS _other Ref000000\n"));
    }

    private static IEnumerable<(ulong A, ulong B)> Cases(Takes takes, Random random)
    {
        if (takes == Takes.Integer)
        {
            foreach (var value in IntegerEdges())
            {
                yield return (value, 0);
            }

            for (var i = 0; i < RandomPairs; i++)
            {
                yield return (RandomInteger(random), 0);
            }

            yield break;
        }

        foreach (var a in Specials)
        {
            foreach (var b in Specials)
            {
                yield return (a, b);
            }
        }

        for (var i = 0; i < RandomPairs; i++)
        {
            var a = RandomFloat(random, 0);
            yield return (a, RandomFloat(random, a));
        }
    }

    private static IEnumerable<ulong> IntegerEdges()
    {
        for (var bit = 0; bit < 64; bit++)
        {
            yield return 1UL << bit;
            yield return (1UL << bit) - 1;
            yield return (1UL << bit) + 1;
            yield return ~(1UL << bit);
            yield return 0UL - (1UL << bit);
            yield return (3UL << bit) | 1;
        }

        yield return 0;
        yield return ulong.MaxValue;
        yield return 0x7FFFFFC0;
        yield return 0x7FFFFF80;
        yield return 0xFFFFFF7F;
        yield return 0x7FFFFF8000000000;
        yield return 0x7FFFFFC000000000;
    }

    /// <summary>
    /// A random float's bits: a special value, a subnormal, one of an exponent near <paramref name="other"/>'s (where a
    /// sum cancels and rounds), one of <paramref name="other"/>'s exponent, a whole number, or any bits.
    /// </summary>
    internal static uint RandomFloat(Random random, uint other)
    {
        var bits = (uint)random.NextInt64();
        return random.Next(8) switch
        {
            0 => Specials[random.Next(Specials.Length)],
            1 => (bits & 0x807FFFFF) >> random.Next(23) | (bits & 0x80000000),
            2 => (bits & 0x807FFFFF) | (uint)Math.Clamp((int)((other >> 23) & 0xFF) + random.Next(-30, 31), 0, 254) << 23,
            3 => (other & 0xFF800000) | (bits & 0x007FFFFF),
            4 => BitConverter.SingleToUInt32Bits(random.NextInt64() >> random.Next(63)),
            _ => bits,
        };
    }

    internal static ulong RandomInteger(Random random) =>
        ((ulong)random.NextInt64() >> random.Next(0, 64)) ^ (random.Next(2) == 0 ? 0 : ulong.MaxValue);

    /// <summary>
    /// What .NET's operation gives: its own result, but for two NaN operands, where the result is the first made quiet
    /// (SSE's rule: the JIT may swap the operands of + and *, so the test does not ask .NET there).
    /// </summary>
    private static ulong Arithmetic(ulong a, ulong b, Func<float, float, float> operation) =>
        IsNaN((uint)a) && IsNaN((uint)b) ? (uint)a | 0x00400000u : BitConverter.SingleToUInt32Bits(operation(F(a), F(b)));

    /// <summary>The order chipsharp_float_compare gives: 1 less, 2 equal, 4 greater, 8 unordered.</summary>
    private static ulong Order(float x, float y) => x < y ? 1UL : x == y ? 2UL : x > y ? 4UL : 8UL;

    private static bool IsNaN(uint bits) => (bits & 0x7FFFFFFF) > 0x7F800000;

    private static float F(ulong bits) => BitConverter.UInt32BitsToSingle((uint)bits);

    private static ulong Of(float value) => BitConverter.SingleToUInt32Bits(value);

    private static ulong Flag(bool value) => value ? 1UL : 0UL;

    /// <summary>
    /// sdcc_float.c and the harness, built for this PC into a DLL with no C runtime, in a folder named after the
    /// sources' hash (a loaded DLL cannot be deleted), which later runs reuse.
    /// </summary>
    private static Harness Build()
    {
        (string Name, string Text)[] files = [(SdccFloat.FileName, SdccFloat.Source), ("harness.c", HarnessSource)];
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Concat(files.Select(file => file.Name + "\n" + file.Text)))))[..16];
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "sdcc-float-" + hash);
        var dll = Path.Combine(folder, "sdcc_float.dll");
        if (!File.Exists(dll))
        {
            Directory.CreateDirectory(folder);
            foreach (var (name, text) in files)
            {
                File.WriteAllText(Path.Combine(folder, name), text);
            }

            var built = $"sdcc_float-{Guid.NewGuid():N}.dll"; // then renamed: a half-written DLL is never loaded
            var clang = Llvm.LlvmTools.RunAsync(new ClangToolchain().FindClang(),
            [
                "--target=x86_64-pc-windows-msvc", "-O2", "-fno-strict-aliasing", "-ffreestanding", "-nostdlib",
                "-fuse-ld=lld", "-shared", SdccFloat.FileName, "harness.c", "-o", built, "-Wl,-noentry",
            ], folder).GetAwaiter().GetResult();
            Assert.True(clang.ExitCode == 0, $"clang failed:\n{clang}");
            try
            {
                File.Move(Path.Combine(folder, built), dll);
            }
            catch (IOException) when (File.Exists(dll))
            {
                // another test run built it first
            }
        }

        var library = NativeLibrary.Load(dll);
        return Marshal.GetDelegateForFunctionPointer<Harness>(NativeLibrary.GetExport(library, "chipsharp_test_sdcc_float"));
    }

    private sealed record Operation(string Name, Takes Takes, Func<ulong, ulong, ulong> Dotnet);
}
