using System.Text;
using ChipSharp.Build;
using ChipSharp.Hardware;
using ChipSharp.Simulators;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Interpreter;

/// <summary>
/// C# built with the engine "interpreter" for the chips of 2 KB and 1 KB of RAM, each through its own toolchain: the
/// CH32V003 (clang, RV32EC), the Uno (the clang in Zig, AVR: the VM reads its image from flash with LPM) and the
/// STM8S103 (SDCC: the VM's dispatch is a switch), each run in its simulator, printing what .NET prints.
/// </summary>
public sealed class VmSmallChipTests : IDisposable
{
    /// <summary>A program for the small chips: calls, recursion, loops, a constant table, statics, long and uint arithmetic.</summary>
    public const string Program = """
        using System;

        class Program
        {
            static readonly byte[] Table = { 3, 1, 4, 1, 5, 9, 2, 6 };
            static int calls;

            static int Fib(int n)
            {
                calls++;
                return n < 2 ? n : Fib(n - 1) + Fib(n - 2);
            }

            static long Factorial(int n) => n <= 1 ? 1 : n * Factorial(n - 1);

            static void Main()
            {
                Console.WriteLine(Fib(15));
                Console.WriteLine(calls);
                Console.WriteLine(Factorial(20)); // LONG
                int sum = 0;
                foreach (var b in Table)
                {
                    sum = sum * 3 + b;
                }

                Console.WriteLine(sum);
                uint x = 2463534242;
                for (int i = 0; i < 5; i++)
                {
                    x ^= x << 13;
                    x ^= x >> 17;
                    x ^= x << 5;
                }

                Console.WriteLine(x);
                Console.WriteLine(-7 / 2 + "," + (-7 % 2));
            }
        }
        """;

    /// <summary>
    /// <see cref="Program"/>'s calls only, for the STM8S103's 8 KB of flash, which holds the VM with the handlers of
    /// the few opcodes this takes, the runtime and the bytecode.
    /// </summary>
    public static string ShortProgram => """
        using System;

        class Program
        {
            static int calls;

            static int Fib(int n)
            {
                calls++;
                return n < 2 ? n : Fib(n - 1) + Fib(n - 2);
            }

            static void Main()
            {
                Console.WriteLine(Fib(15));
                Console.WriteLine(calls);
            }
        }
        """;

    /// <summary>What .NET prints for <see cref="ShortProgram"/>.</summary>
    public static string ShortExpected => string.Join("\r\n", Expected.Split("\r\n").Take(2)) + "\r\n";

    /// <summary>What .NET prints for <see cref="Program"/>.</summary>
    public static string Expected
    {
        get
        {
            var fibCalls = 0;
            int Fib(int n)
            {
                fibCalls++;
                return n < 2 ? n : Fib(n - 1) + Fib(n - 2);
            }

            long Factorial(int n) => n <= 1 ? 1 : n * Factorial(n - 1);
            var text = new StringBuilder();
            text.Append(Fib(15)).Append("\r\n").Append(fibCalls).Append("\r\n").Append(Factorial(20)).Append("\r\n");
            var sum = 0;
            foreach (var b in new byte[] { 3, 1, 4, 1, 5, 9, 2, 6 })
            {
                sum = sum * 3 + b;
            }

            text.Append(sum).Append("\r\n");
            var x = 2463534242u;
            for (var i = 0; i < 5; i++)
            {
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
            }

            text.Append(x).Append("\r\n").Append("-3,-1\r\n");
            return text.ToString();
        }
    }

    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Ch32v003Fact]
    public void The_program_runs_on_the_simulated_CH32V003()
    {
        var result = Build("ch32v003-evt");

        var run = Simulation.Run(new SimulationOptions { Chip = "ch32v003", Image = result.OutputPath, Milliseconds = 60_000 });

        Assert.Equal(Expected, Encoding.ASCII.GetString(run.SerialOf("USART1")));
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
    }

    [AvrSimulatorFact]
    public async Task The_program_runs_on_the_simulated_Uno()
    {
        var result = Build("uno");

        var run = await AvrSimulator.RunAsync(result.OutputPath, 60_000);

        Assert.Equal(Expected, Encoding.ASCII.GetString(run.Usart0));
    }

    [SdccFact]
    public void The_program_runs_on_the_simulated_STM8S103()
    {
        var result = Build("stm8s103-board", ShortProgram);

        var run = Simulation.Run(SimulationOptions.Parse("stm8s103", [result.OutputPath, "--ms", "60000"]));

        Assert.Equal(ShortExpected, Encoding.ASCII.GetString(run.SerialOf("UART1")));
    }

    private BuildResult Build(string target, string source = Program)
    {
        var dll = Path.Combine(_scratch, "dll", "Small.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], "Small"));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            Engine = Engines.Interpreter,
            TargetsFolder = ShippedTargets,
            OutputFolder = Path.Combine(_scratch, target),
        });
        Assert.NotNull(result.Memory.Interpreter);
        return result;
    }
}
