using System.Text.RegularExpressions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Stm8;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Memory;

/// <summary>
/// Plain memory keeps its order around volatile reads and writes, as C# promises: what is written before a volatile write is
/// written by then, and what is read after a volatile read is read after it. In the .ll a fence (inline assembly with no
/// instruction) comes before each volatile write and after each volatile read, on the Pico, the Uno and the ESP32-C3, and
/// none at a variable a try block writes (volatile for the way back from an exception, and the function's own). With an
/// interrupt handler on the simulated Pico, Uno and ESP32-C3, data handed beside a volatile flag arrives whole both ways:
/// 11 11 11 11, where the code before printed 0 22 22 22; on the simulated STM8S103 the read side through a ref too. And SDCC's
/// cs_fence, a call that keeps its optimizer from moving accesses across, is taken out of the assembly again on both ports.
/// </summary>
public sealed class VolatileOrderTests(ITestOutputHelper output) : IDisposable
{
    private const string Fence = "call void asm sideeffect \"\", \"~{memory}\"()";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the .ll

    /// <summary>The write side: data written before the volatile flag; the handler reads it once it sees the flag.</summary>
    private const string WriteSide = """
        using System;
        using ChipSharp.Hardware;

        Timing.EveryMilliseconds(1);
        for (var i = 0; i < 4; i++)
        {
            data[0] = 11; ready = 1;            // the handler may read data[0] from here
            while (ready == 1) { }              // until it has
            data[0] = 22; ready = 3; ready = 2;
            Console.WriteLine(seen);
        }

        data[0] = 5; ready = 1; data[0] = 6; ready = 1; while (ready == 1) { }
        Console.WriteLine("end");

        partial class Program
        {
            static readonly int[] data = new int[1];
            static volatile int ready;
            static volatile int seen;

            [Interrupt(Event.Timer)]
            static void Tick()
            {
                if (ready == 1)
                {
                    seen = data[0];
                    ready = 0;
                }
            }
        }
        """;

    /// <summary>
    /// The read side: Main asks for a value with a volatile flag and reads the data once the handler has cleared it; the 5
    /// it wrote itself after its last read must not be what it reads.
    /// </summary>
    private const string ReadSide = """
        using System;
        using ChipSharp.Hardware;

        Timing.EveryMilliseconds(1);
        for (var i = 0; i < 4; i++)
        {
            want = 1;                           // ask the handler for a value
            while (want == 1) { }               // until it has handed it over
            var got = data[0];                  // read after the volatile read: the handler's 11
            Console.WriteLine(got);
            data[0] = 5;
        }

        Console.WriteLine("end");

        partial class Program
        {
            static readonly int[] data = new int[1];
            static volatile int want;

            [Interrupt(Event.Timer)]
            static void Tick()
            {
                if (want == 1)
                {
                    data[0] = 11;
                    want = 0;
                }
            }
        }
        """;

    [Theory]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("esp32c3-supermini")]
    public void Every_volatile_access_has_a_fence_before_a_write_and_after_a_read(string target)
    {
        foreach (var source in new[] { WriteSide, ReadSide })
        {
            var lines = Generate(source, target).Split('\n').Select(line => line.Trim()).ToArray();
            var (reads, writes) = (0, 0);
            for (var i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"= load volatile .*, ptr (@|%t)"))
                {
                    reads++;
                    Assert.True(lines[i + 1] == Fence, $"no fence after line {i}: {lines[i]}\n{lines[i + 1]}");
                }
                else if (Regex.IsMatch(lines[i], @"^store volatile .*, ptr (@|%t)"))
                {
                    writes++;
                    Assert.True(lines[i - 1] == Fence, $"no fence before line {i}: {lines[i - 1]}\n{lines[i]}");
                }
            }

            // the flags' reads and writes: Main's and the handler's
            Assert.True(reads >= 2, $"{reads} volatile reads");
            Assert.True(writes >= 2, $"{writes} volatile writes");
        }
    }

    [Fact]
    public void A_variable_a_try_block_writes_is_volatile_with_no_fence()
    {
        var ll = Generate("""
            using System;
            using System.Runtime.CompilerServices;

            class Program
            {
                static volatile int s_ready;

                static void Main()
                {
                    s_ready = 1;
                    Console.WriteLine(Try(3) + Try(4) + s_ready);
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                static int Try(int k)
                {
                    var n = 0;
                    try
                    {
                        n = k;
                        if (k == 3) throw new InvalidOperationException();
                        n += 2;
                    }
                    catch (InvalidOperationException)
                    {
                        n += 7;
                    }

                    return n;
                }
            }
            """, "pico");

        var tried = LlvmSamples.Define(ll, "Program_Try").Split('\n').Select(line => line.Trim()).ToArray();
        var slotAccesses = Enumerable.Range(1, tried.Length - 2)
            .Where(i => Regex.IsMatch(tried[i], @"(load|store) volatile .*, ptr %s\.")).ToList();
        Assert.NotEmpty(slotAccesses);
        Assert.All(slotAccesses, i => Assert.False(tried[i - 1] == Fence || tried[i + 1] == Fence, tried[i]));
        Assert.DoesNotContain(Fence, string.Join('\n', tried));

        // and the volatile field in Main has its fence
        Assert.Contains(Fence + "\n  store volatile i32 1, ptr @Program_s_ready", LlvmSamples.Define(ll, "Program_Main"));
    }

    // ---- on the simulated chips

    public static TheoryData<string, string> ChipsAndSides() => new()
    {
        { "pico", "write" }, { "pico", "read" }, { "uno", "write" }, { "uno", "read" }, { "esp32c3", "write" }, { "esp32c3", "read" },
    };

    [SimulatorTheory]
    [MemberData(nameof(ChipsAndSides))]
    public async Task Data_handed_beside_a_volatile_flag_arrives_whole_both_ways(string chip, string side)
    {
        var image = await ChipRuns.BuildAsync(side == "write" ? WriteSide : ReadSide, side == "write" ? "WriteSide" : "ReadSide", chip,
            Path.Combine(_scratch, chip));

        var run = await ChipRuns.RunAsync(chip, image, 1_000);
        output.WriteLine(run.ToString());

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("11\r\n11\r\n11\r\n11\r\nend\r\n", run.Console);
    }

    /// <summary>
    /// The read side through a ref on the STM8S103 (SDCC kept the value read before the wait in a register there): the handler
    /// writes 9 where the ref points once Main has set the flag, and Main, reading through the ref after it sees the answer,
    /// gets the 9.
    /// </summary>
    [SdccFact]
    public void On_the_STM8S103_the_read_side_through_a_ref_reads_what_the_handler_wrote()
    {
        var program = Stm8sProgram.Build(_scratch, "ByRef", """
            using System;
            using ChipSharp.Hardware;

            Timing.EveryMilliseconds(1);
            for (var i = 0; i < 4; i++)
            {
                data[1] = 1;
                Console.WriteLine(ByRef(ref data[1]));
            }

            Console.WriteLine("end");

            partial class Program
            {
                static readonly int[] data = new int[2];
                static volatile int ready;

                static int ByRef(ref int at)
                {
                    var a = at;
                    ready = 7;
                    while (ready != 6)
                    {
                        a += at;
                    }

                    var c = at;
                    ready = 0;
                    return c + (a == -1 ? 1 : 0);
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    if (ready == 7)
                    {
                        data[1] = 9;
                        ready = 6;
                    }
                }
            }
            """);

        var run = program.Run(1_000);
        output.WriteLine(run.Output);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("9\r\n9\r\n9\r\n9\r\nend\r\n", System.Text.Encoding.ASCII.GetString(run.Serial));
    }

    // ---- SDCC's fence

    /// <summary>
    /// Volatile writes and reads around plain ones, directly and through a ref: bytes, no arrays and no console, to fit the
    /// PFS154's 128 bytes of RAM too.
    /// </summary>
    private const string Fenced = """
        class Program
        {
            static volatile byte s_ready;
            static volatile byte s_result;
            static byte s_a, s_b;

            static byte Read(ref byte at)
            {
                var a = at;
                s_ready = 7;
                while (s_ready == 7)
                {
                    a += at;
                }

                return (byte)(at + a);
            }

            static void Main()
            {
                s_a = 11;
                s_ready = 1;
                s_a = 22;
                s_result = (byte)(Read(ref s_b) + s_a);
            }
        }
        """;

    /// <summary>
    /// The C calls cs_fence at the volatile accesses, and sdcc alone leaves the calls in its assembly; the toolchain's build,
    /// with its peephole rules, has none left.
    /// </summary>
    [SdccTheory]
    [InlineData("stm8")]
    [InlineData("pdk14")]
    public async Task SDCCs_assembly_has_no_call_of_cs_fence_left_on_either_port(string port)
    {
        var target = port == "stm8" ? CSdcc.Stm8s103 : CSdcc.Pfs154;
        var c = CSdcc.Required(Fenced, "Fenced", target).C;
        var alone = Path.Combine(_scratch, port + "-alone");
        var built = Path.Combine(_scratch, port);

        await CSdcc.CompileAsync(c, "Fenced.c", target, alone);
        CSdcc.Link(Fenced, "Fenced", target, built);
        var withoutRules = Assembly(alone);
        var withRules = Assembly(built);

        Assert.True(Regex.Count(c, @"cs_fence\(\);") >= 4, c);
        Assert.Matches(@"(?m)^\s*(call|jp|goto)\s+_cs_fence\b", withoutRules);
        Assert.DoesNotMatch(@"(?m)^\s*(call|jp|goto)\s+_cs_fence\b", withRules);
    }

    /// <summary>The assembly sdcc wrote for the program's C in <paramref name="folder"/> (not the stand-in runtime's).</summary>
    private static string Assembly(string folder)
    {
        var files = Directory.GetFiles(folder, "*.asm").Where(file => !Path.GetFileName(file).StartsWith("runtime", StringComparison.Ordinal)).ToList();
        Assert.True(files.Count == 1, $"{folder}: {string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName))}");
        return File.ReadAllText(files[0]);
    }

    private static string Generate(string source, string target)
    {
        var description = Targets.Load(target);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(source), description));
        return string.Join('\n', new LlvmCodeGenerator().Generate(module, description).Files
            .Where(file => file.FileName.EndsWith(".ll", StringComparison.Ordinal)).Select(file => file.Content));
    }
}
