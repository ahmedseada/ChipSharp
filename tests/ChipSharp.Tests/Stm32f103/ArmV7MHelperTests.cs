using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>
/// The ARMv7-M runtime's 64-bit division (armv7m_helpers.c: two steps of Knuth's algorithm D on UDIV, and Hacker's
/// Delight's udivdi3 for a divisor of 33 bits or more). Its C is built for this PC as a DLL and called with many values,
/// each result checked against .NET's own arithmetic; and the Cortex-M3 build is checked to divide with UDIV and call no
/// helper but its own (a helper that calls itself would hang).
/// </summary>
public sealed partial class ArmV7MHelperTests : IDisposable
{
    private static readonly Lazy<DivMod64[]> Built = new(BuildHelpers);
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    private delegate ulong DivMod64(ulong a, ulong b, out ulong remainder);

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [HostFact]
    public void Division_64_bit_matches_dotnet()
    {
        var (unsigned, signed) = (Built.Value[0], Built.Value[1]);
        foreach (var (a, b) in Pairs())
        {
            Assert.Equal(a / b, unsigned(a, b, out var remainder));
            Assert.Equal(a % b, remainder);

            var (x, y) = ((long)a, (long)b);
            if (x == long.MinValue && y == -1)
            {
                Assert.Equal(long.MinValue, (long)signed(a, b, out _));
                continue;
            }

            Assert.Equal(x / y, (long)signed(a, b, out var signedRemainder));
            Assert.Equal(x % y, (long)signedRemainder);
        }
    }

    [PicoFact]
    public void On_the_Cortex_M3_the_division_uses_UDIV_and_calls_no_helper()
    {
        Directory.CreateDirectory(_scratch);
        var board = Stm32f103Build.Board;
        var flags = board.Settings["clang"]!["flags"]!.AsArray().Select(f => f!.GetValue<string>())
            .Where(f => f != "-fuse-ld=lld" && f != "-nostdlib");
        File.WriteAllText(Path.Combine(_scratch, "helpers.c"), ArmV7MRuntime.Source(ArmV7MRuntime.HelpersFileName).Content);
        Run(new ClangToolchain().FindClang(), [$"--target={board.Triple}", $"-mcpu={board.Cpu}", "-mfloat-abi=soft", .. flags,
            "-c", "helpers.c", "-o", "helpers.o"], _scratch);

        var disassembly = Run(PicoTools.LlvmTool("llvm-objdump"), ["-dr", "helpers.o"], _scratch);

        Assert.Matches(@"\tudiv\t", disassembly);
        var calls = CallRelocation().Matches(disassembly).Select(m => m.Groups[1].Value).Distinct().Order().ToList();
        Assert.All(calls, call => Assert.Contains(call, (string[])["chipsharp_udivmod64", "chipsharp_divmod64",
            "divide_64_by_32", "__aeabi_memcpy", "__aeabi_memset"]));
        Assert.Contains("chipsharp_udivmod64", calls);
        Assert.Contains("chipsharp_divmod64", calls);
    }

    /// <summary>Edge cases and random values, never a zero divisor: divisors of 32 bits and less, and of 33 to 64.</summary>
    private static IEnumerable<(ulong, ulong)> Pairs()
    {
        ulong[] edges =
        [
            0, 1, 2, 3, 10, 0xffff, 0x10000, 0xffffffff, 0x100000000, 0x100000001, 0x7fffffffffffffff, 0x8000000000000000,
            0x8000000000000001, 0xfffffffffffffffe, 0xffffffffffffffff, 1234567890123, 0xdeadbeefcafef00d, 10_000_000,
            864_000_000_000, 0x80000000, 0x80000001, 0x1_0000_ffff,
        ];
        var random = new Random(7647);
        List<ulong> values = [.. edges, .. Enumerable.Range(0, 200).Select(_ => (ulong)random.NextInt64() << random.Next(0, 2))];
        foreach (var a in values)
        {
            foreach (var b in values.Where(v => v != 0).Take(80))
            {
                yield return (a, b);
            }
        }

        for (var i = 0; i < 20000; i++)
        {
            var a = ((ulong)random.NextInt64() * 2 + (ulong)random.Next(2)) >> random.Next(0, 40);
            var b = Math.Max(1, ((ulong)random.NextInt64() * 2 + 1) >> random.Next(0, 64));
            yield return (a, b);
        }
    }

    private static string Run(string tool, IEnumerable<string> arguments, string folder)
    {
        var start = new ProcessStartInfo(tool)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{tool} {string.Join(' ', start.ArgumentList)} failed:\n{output}\n{errors.Result}");
        return output;
    }

    /// <summary>
    /// The helpers' C built for this PC into a DLL (no C runtime), loaded, with the two divisions exported. A loaded DLL
    /// cannot be deleted, so it lives in a folder named after the source's hash, which later runs reuse.
    /// </summary>
    private static DivMod64[] BuildHelpers()
    {
        var source = ArmV7MRuntime.Source(ArmV7MRuntime.HelpersFileName).Content;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..16];
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "armv7m-helpers-" + hash);
        var dll = Path.Combine(folder, "helpers.dll");
        if (!File.Exists(dll))
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "helpers.c"), source);
            var built = $"helpers-{Guid.NewGuid():N}.dll"; // then renamed: a half-written DLL is never loaded
            Run(new ClangToolchain().FindClang(),
            [
                "--target=x86_64-pc-windows-msvc", "-O2", "-ffreestanding", "-fno-builtin", "-nostdlib", "-fuse-ld=lld",
                "-shared", "helpers.c", "-o", built, "-Wl,-noentry", "-Wl,-export:chipsharp_udivmod64",
                "-Wl,-export:chipsharp_divmod64",
            ], folder);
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
        DivMod64 Get(string name) => Marshal.GetDelegateForFunctionPointer<DivMod64>(NativeLibrary.GetExport(library, name));
        return [Get("chipsharp_udivmod64"), Get("chipsharp_divmod64")];
    }

    [GeneratedRegex(@"R_ARM_THM_(?:CALL|JUMP24)\s+(\S+)")]
    private static partial Regex CallRelocation();
}
