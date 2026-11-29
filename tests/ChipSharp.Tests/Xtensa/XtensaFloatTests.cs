using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// A float (32 bits) becomes an unsigned integer through UTRUNC.S on Xtensa, which the ISA reference gives 0x80000000 for a
/// negative input, while Espressif's QEMU (and chipsim) give 0 for -0.0, and which the ESP32's and the ESP32-S3's FPU
/// does is not documented: the code generator makes -0.0 +0.0 before each such conversion on Xtensa (the writer's
/// ClearsNegativeZero), so (uint)(-0.0f) is 0, as in .NET, on the hardware too. Found by the review of the Xtensa core.
/// </summary>
public sealed class XtensaFloatTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>Floats and doubles, -0.0 and others, to unsigned and signed integers of each width.</summary>
    private const string Source = """
        using System;
        class Program
        {
            static volatile float negativeZero = -0.0f, zero = 0.0f, half = 2.5f, minus = -3.5f, big = 3e9f;
            static double doubleZero = -0.0;

            static void Main()
            {
                Console.WriteLine((uint)negativeZero);
                Console.WriteLine((ulong)negativeZero);
                Console.WriteLine((ushort)negativeZero);
                Console.WriteLine((byte)negativeZero);
                Console.WriteLine((uint)zero);
                Console.WriteLine((uint)half);
                Console.WriteLine((uint)minus);
                Console.WriteLine((uint)big);
                Console.WriteLine((int)negativeZero);
                Console.WriteLine((uint)doubleZero);
            }
        }
        """;

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void Negative_zero_and_other_floats_become_unsigned_integers_as_in_dotnet(string board)
    {
        var program = XtensaBuild.Build(Source, "Floats", _scratch, XtensaBuild.WithConsole(board));

        var run = XtensaBuild.Run(program, board, 5000);

        Assert.True(run.Ended, run.ToString());
        float negativeZero = -0.0f, zero = 0.0f, half = 2.5f, minus = -3.5f, big = 3e9f;
        double doubleZero = -0.0;
        string[] expected = [((uint)negativeZero).ToString(), ((ulong)negativeZero).ToString(),
            ((ushort)negativeZero).ToString(), ((byte)negativeZero).ToString(), ((uint)zero).ToString(), ((uint)half).ToString(),
            ((uint)minus).ToString(), ((uint)big).ToString(), ((int)negativeZero).ToString(), ((uint)doubleZero).ToString()];
        Assert.Equal(string.Concat(expected.Select(line => line + "\n")), run.Text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_a_float_to_an_unsigned_integer_on_Xtensa_has_its_negative_zero_cleared()
    {
        foreach (var board in XtensaBuild.Boards)
        {
            var (cleared, conversions, ir) = Clears(XtensaBuild.Board(board));
            Assert.True(conversions > 0 && cleared == conversions,
                $"{board}: {cleared} of {conversions} float-to-unsigned conversions clear -0.0:\n{ir}");
            Assert.DoesNotMatch(@"select i1 %[\w.]+, double 0\.0", ir);
        }

        // a target whose conversion is not UTRUNC.S: nothing cleared
        foreach (var target in (TargetDescription[])[LlvmTargets.Riscv32, LlvmTargets.Pico, LlvmTargets.Host])
        {
            var (cleared, _, ir) = Clears(target);
            Assert.True(cleared == 0, $"{target.Name}: {cleared} conversions clear -0.0:\n{ir}");
        }
    }

    /// <summary>Each conversion of <see cref="Source"/>, into fields: no console, for the IR of any target.</summary>
    private const string Conversions = """
        class Program
        {
            static volatile float f = -0.0f;
            static double d = -0.0;
            static uint u;
            static ulong ul;
            static ushort us;
            static byte b;
            static int i;

            static void Main()
            {
                u = (uint)f;
                ul = (ulong)f;
                us = (ushort)f;
                b = (byte)f;
                i = (int)f;
                u += (uint)d;
            }
        }
        """;

    /// <summary>
    /// The -0.0 clears (a select of float 0.0) in the IR of <see cref="Conversions"/> for <paramref name="target"/>, and
    /// the calls converting a float (32 bits) to an unsigned integer.
    /// </summary>
    private static (int Cleared, int Conversions, string Ir) Clears(TargetDescription target)
    {
        var assembly = CSharpCompiler.Compile([Conversions], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Floats");
        var module = IlToTir.Lower(WholeProgramPass.Analyze(IlAssembly.Load(assembly, "Floats.dll"), target));
        var ir = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files
            .Where(file => file.FileName.EndsWith(".ll", StringComparison.Ordinal)).Select(file => file.Content));
        return (Regex.Count(ir, @"select i1 %[\w.]+, float 0\.0, float %"),
            Regex.Count(ir, @"= call i\d+ @llvm\.fptoui\.sat\.i\d+\.f32\("), ir);
    }
}
