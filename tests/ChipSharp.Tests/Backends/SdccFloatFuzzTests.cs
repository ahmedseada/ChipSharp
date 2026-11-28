using System.Globalization;
using System.Text;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Backends;

/// <summary>
/// float on the SDCC chips is .NET's, bit for bit: programs that compute every float operation C# has (+, -, *, /,
/// negation, the ten comparisons, a float made each integer type and each integer type made a float) of every pair of
/// special values (zeros, infinities, NaNs with their payloads, subnormals, the largest and smallest numbers, where
/// conversions saturate and round) and of random ones, and print the bits of each result, built through C and SDCC
/// with ChipSharp's IEEE 754 routines (the default, "c.floatRoutines": "ieee") and run on the simulated STM8S103, in
/// chipsim and in SDCC's own uCsim (<see cref="UcsimStm8"/>), print what .NET prints for them. The random values come
/// from a xorshift generator in the program itself, so .NET and the chip compute the same ones. On the PFS154 a
/// float program does not fit (<see cref="SdccFloatCostTests"/>).
/// </summary>
public sealed class SdccFloatFuzzTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>How many random pairs (or values) each program computes, after the special ones.</summary>
    private const int RandomCases = 400;

    /// <summary>What every program shares: the special values (in flash), the generator, a random float near another.</summary>
    private static readonly string Common = $$"""
        static readonly uint[] Specials = { {{string.Join(", ", SdccFloatRoutineTests.Specials.Select(bits => $"0x{bits:X8}"))}} };

        static uint state = 2463534242;

        static uint Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        // a special value, a subnormal, one of an exponent near other's, one of other's exponent, a whole number, any bits
        static uint Pick(uint other)
        {
            uint bits = Next();
            switch (Next() % 7)
            {
                case 0:
                    return Specials[Next() % (uint)Specials.Length];
                case 1:
                    return ((bits & 0x807FFFFF) >> (int)(Next() % 23)) | (bits & 0x80000000);
                case 2:
                    int exponent = (int)((other >> 23) & 0xFF) + (int)(Next() % 61) - 30;
                    exponent = exponent < 0 ? 0 : exponent > 254 ? 254 : exponent;
                    return (bits & 0x807FFFFF) | ((uint)exponent << 23);
                case 3:
                    return (other & 0xFF800000) | (bits & 0x007FFFFF);
                case 4:
                    return BitConverter.SingleToUInt32Bits((int)bits >> (int)(Next() % 31));
                default:
                    return bits;
            }
        }

        static float F(uint bits) => BitConverter.UInt32BitsToSingle(bits);
        """;

    /// <summary>The four operations and negation of every pair: the specials with each other, then random ones.</summary>
    public static readonly string Arithmetic = $$"""
        using System;

        static class Program
        {
            {{Common}}

            static void Main()
            {
                int n = Specials.Length;
                for (int i = 0; i < n * n + {{RandomCases}}; i++)
                {
                    uint a = i < n * n ? Specials[i / n] : Pick(0);
                    uint b = i < n * n ? Specials[i % n] : Pick(a);
                    float x = F(a), y = F(b);
                    Console.WriteLine(BitConverter.SingleToUInt32Bits(x + y));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits(x - y));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits(x * y));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits(x / y));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits(-x));
                }
            }
        }
        """;

    /// <summary>The comparisons of every pair, as values and as branches, ordered and unordered, one bit each.</summary>
    public static readonly string Comparisons = $$"""
        using System;

        static class Program
        {
            {{Common}}

            static void Main()
            {
                int n = Specials.Length;
                for (int i = 0; i < n * n + {{RandomCases}}; i++)
                {
                    uint a = i < n * n ? Specials[i / n] : Pick(0);
                    uint b = i < n * n ? Specials[i % n] : Pick(a);
                    float x = F(a), y = F(b);
                    bool lt = x < y, le = x <= y, gt = x > y, ge = x >= y, eq = x == y, ne = x != y;
                    int bits = (lt ? 1 : 0) | (le ? 2 : 0) | (gt ? 4 : 0) | (ge ? 8 : 0) | (eq ? 16 : 0) | (ne ? 32 : 0);
                    if (!(x < y)) bits |= 64;
                    if (!(x <= y)) bits |= 128;
                    if (!(x > y)) bits |= 256;
                    if (!(x >= y)) bits |= 512;
                    if (x != x) bits |= 1024;
                    if (x == y) bits |= 2048;
                    Console.WriteLine(bits);
                }
            }
        }
        """;

    /// <summary>
    /// Each special and random float made each integer type (saturated, NaN 0), and integers at the edges and random
    /// ones, of every width, made floats (rounded to nearest).
    /// </summary>
    public static readonly string Conversions = $$"""
        using System;

        static class Program
        {
            {{Common}}

            static void Main()
            {
                int n = Specials.Length;
                for (int i = 0; i < n + {{RandomCases}}; i++)
                {
                    float x = F(i < n ? Specials[i] : Pick(Next()));
                    Console.WriteLine((int)x);
                    Console.WriteLine((uint)x);
                    Console.WriteLine((long)x);
                    Console.WriteLine((ulong)x);
                    Console.WriteLine((short)x);
                    Console.WriteLine((ushort)x);
                    Console.WriteLine((sbyte)x);
                    Console.WriteLine((byte)x);
                }

                for (int i = 0; i < 64 * 3 + {{RandomCases}}; i++)
                {
                    ulong v = i < 64 * 3 ? (1UL << (i / 3)) + (ulong)(i % 3) - 1 : (((ulong)Next() << 32) | Next()) >> (int)(Next() % 64);
                    if (Next() % 2 == 0)
                    {
                        v = 0 - v;
                    }

                    Console.WriteLine(BitConverter.SingleToUInt32Bits((int)v));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits((uint)v));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits((long)v));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits(v));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits((short)v));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits((ushort)v));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits((sbyte)v));
                    Console.WriteLine(BitConverter.SingleToUInt32Bits((byte)v));
                }
            }
        }
        """;

    public static TheoryData<string> Programs => [nameof(Arithmetic), nameof(Comparisons), nameof(Conversions)];

    [SdccTheory]
    [RunsLong]
    [MemberData(nameof(Programs))]
    public async Task A_float_program_prints_on_the_simulated_STM8_in_chipsim_and_in_uCsim_what_dotnet_prints(string program)
    {
        var source = Source(program);
        var target = BackendTargets.Get("stm8s103-board");
        var outcome = await BackendRun.RunAsync(target, "Float" + program, source, Path.Combine(_scratch, "chipsim"));
        Assert.True(outcome.Skipped is null, $"{program} on the STM8 is skipped: {outcome.Skipped}\n{outcome.Why}");
        Assert.True(outcome.Run!.ExitCode == 0, outcome.Run.ToString());
        var dotnet = outcome.Dotnet!.Text;
        Same(dotnet, outcome.Run.Text, $"{program} in chipsim");
        var lines = dotnet.Split('\n').Length - 1;
        output.WriteLine($"{program}: {lines} results, as .NET's in chipsim");
        Assert.True(lines > 1_000, $"{lines} lines");

        if (UcsimStm8.Path is null)
        {
            return; // an SDCC without its simulator: chipsim's run is the check
        }

        var (module, binary, skip) = BackendRun.BuildForChip(target.Load(), "Float" + program, source,
            Path.Combine(_scratch, "ucsim"), UcsimStm8.ReportFile);
        Assert.True(skip is null, skip?.Why);
        var (text, failure, ended) = UcsimStm8.Run(binary!.Path, module!, TimeSpan.FromMinutes(5));
        Assert.True(failure is null && ended, failure ?? "it did not end in uCsim");
        Same(dotnet, Encoding.UTF8.GetString(text), $"{program} in uCsim");
        output.WriteLine($"{program}: {lines} results, as .NET's in uCsim");
    }

    private static string Source(string program) => program switch
    {
        nameof(Arithmetic) => Arithmetic,
        nameof(Comparisons) => Comparisons,
        _ => Conversions,
    };

    /// <summary>Checks that <paramref name="actual"/> is .NET's text, line by line, saying where it is not.</summary>
    private static void Same(string expected, string actual, string what)
    {
        var (want, got) = (expected.Split('\n'), actual.Split('\n'));
        for (var line = 0; line < Math.Max(want.Length, got.Length); line++)
        {
            var (a, b) = (line < want.Length ? want[line].TrimEnd() : "(nothing)", line < got.Length ? got[line].TrimEnd() : "(nothing)");
            Assert.True(a == b, $"{what}, line {(line + 1).ToString(CultureInfo.InvariantCulture)}: .NET prints {a}, ChipSharp {b}");
        }
    }
}
