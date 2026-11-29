using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The Xtensa cores' division instructions (QUOS, QUOU, REMS, REMU) trap on a zero divisor, and Espressif's LLVM hoists
/// one whose operands a loop does not change out of the block the divisor's check guards (see the code generator's
/// LlvmTrappingDivisions): a division by a value that can be zero, in a loop, behind the check C# code has, runs on both
/// boards in chipsim as .NET runs it, and the code generator's IR takes each such divisor through its asm.
/// </summary>
public sealed class XtensaDivisionTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// The shape of the differential fuzz test's seeds 58, 196 and 471: divisions guarded by a check of their divisor,
    /// inside loops that do not change the operands, with divisors that are zero (and -1 with int.MinValue); the ulong
    /// ones of values that fit in 32 bits, which LLVM makes 32-bit divisions (QUOU, REMU) instead of calls of __udivdi3.
    /// </summary>
    private const string Source = """
        using System;
        class Program
        {
            static volatile int input = 1;

            static int Divi(int a, int b) => b == 0 || (b == -1 && a == int.MinValue) ? a : a / b;
            static int Remi(int a, int b) => b == 0 || (b == -1 && a == int.MinValue) ? a : a % b;
            static uint Divu(uint a, uint b) => b == 0 ? a : a / b;
            static uint Remu(uint a, uint b) => b == 0 ? a : a % b;
            static ulong Divul(ulong a, ulong b) => b == 0 ? a : a / b;
            static ulong Remul(ulong a, ulong b) => b == 0 ? a : a % b;

            static void Main()
            {
                int x = input * 1000, zero = input - 1, minusOne = -input, min = int.MinValue + zero;
                for (int divisor = -2; divisor <= 2; divisor++)
                {
                    int d = divisor * input;
                    long sum = 0;
                    for (int i = 0; i < 4 * input; i++)
                    {
                        sum += Divi(x, d) + Remi(x, d) + Divu((uint)x, (uint)d) + Remu((uint)x, (uint)d);
                        sum += Divi(min, minusOne) + Remi(min, minusOne) + Divi(x, zero) + Remu((uint)x, (uint)zero);
                        sum += (long)(Divul((uint)x, (uint)d) + Remul((uint)x, (uint)d) + Divul((uint)x, (uint)zero));
                    }

                    Console.WriteLine(sum);
                }

                // seed 471's: a ulong divisor that fits in 32 bits, picked in the outer loop, the same all through the inner one
                ushort small = (ushort)zero;
                byte dividend = (byte)(x + 7);
                for (int j = 0; j < 3 * input; j++)
                {
                    ulong divisor = j * input > 100 ? 1UL : small;
                    ulong total = 0;
                    for (int k = 0; k < 2 * input; k++)
                    {
                        total += Divul(dividend, divisor) + Remul(dividend, divisor) + (ulong)k;
                    }

                    Console.WriteLine(total);
                }
            }
        }
        """;

    private static int Divi(int a, int b) => b == 0 || (b == -1 && a == int.MinValue) ? a : a / b;

    private static int Remi(int a, int b) => b == 0 || (b == -1 && a == int.MinValue) ? a : a % b;

    private static uint Divu(uint a, uint b) => b == 0 ? a : a / b;

    private static uint Remu(uint a, uint b) => b == 0 ? a : a % b;

    private static ulong Divul(ulong a, ulong b) => b == 0 ? a : a / b;

    private static ulong Remul(ulong a, ulong b) => b == 0 ? a : a % b;

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void A_division_its_check_skips_stays_behind_the_check_in_its_loop(string board)
    {
        var program = XtensaBuild.Build(Source, "Divisions", _scratch, XtensaBuild.WithConsole(board));

        var run = XtensaBuild.Run(program, board, 5000);

        Assert.True(run.Ended, run.ToString());
        // what .NET prints: the program's own lines, run here
        long Line(int d)
        {
            int x = 1000, zero = 0, minusOne = -1, min = int.MinValue;
            long sum = 0;
            for (var i = 0; i < 4; i++)
            {
                sum += Divi(x, d) + Remi(x, d) + Divu((uint)x, (uint)d) + Remu((uint)x, (uint)d);
                sum += Divi(min, minusOne) + Remi(min, minusOne) + Divi(x, zero) + Remu((uint)x, (uint)zero);
                sum += (long)(Divul((uint)x, (uint)d) + Remul((uint)x, (uint)d) + Divul((uint)x, (uint)zero));
            }

            return sum;
        }

        const ulong total = (1000 + 7) % 256 * 2 * 2 + 1;
        Assert.Equal(string.Concat(Enumerable.Range(-2, 5).Select(divisor => Line(divisor) + "\n")) +
            string.Concat(Enumerable.Repeat(total + "\n", 3)),
            run.Text.Replace("\r\n", "\n", StringComparison.Ordinal));
        var ir = File.ReadAllText(Path.ChangeExtension(program.Elf, ".ll"));
        Assert.Contains("asm sideeffect \"\", \"=r,0\"(i32", ir, StringComparison.Ordinal);
        Assert.Contains("asm sideeffect \"\", \"=r,0\"(i64", ir, StringComparison.Ordinal);
    }
}
