using ChipSharp.Abstractions;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// The warning for an array on the stack that is bigger than the stack: at the target's reserve and one element over it, for
/// each element's size; on the Uno, whose stack has the RAM its static fields leave; several arrays and stackallocs of one
/// method together; an ESP-IDF build, whose task has a stack of its own; what is no array on the stack (a static field's, one
/// that leaves its method, one of a length known only at run time); and the targets and engines that have no such limit. The
/// words as the check prints them, and what the command line does with them.
/// </summary>
public sealed class StackArrayWarningCheckTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // --- a target with a heap: more than its reserve

    [Theory]
    [InlineData("byte", 16_384)]
    [InlineData("short", 8_192)]
    [InlineData("int", 4_096)]
    [InlineData("long", 2_048)]
    [InlineData("double", 2_048)]
    [InlineData("Pair", 2_048)]               // a struct of two ints
    public void An_array_as_big_as_the_reserved_stack_is_fine_and_one_element_more_is_warned_of(string element, int count)
    {
        Assert.Empty(Warnings(Filled(element, count), "esp32-cam"));

        var line = Assert.Single(Warnings(Filled(element, count + 1), "esp32-cam"));

        Assert.StartsWith($"an array of {16_384 + 16_384 / count} bytes ({element}[{count + 1}]) on the stack, more than the 16 KB of " +
            "stack the target 'esp32-cam' reserves: 1 place in Program.Fill() (IL_", line);
        Assert.EndsWith("). It works only in a program that leaves the stack more RAM. Keep it in a static readonly field, or make it smaller.",
            line);
    }

    [Fact]
    public void A_stackalloc_is_warned_of_as_an_array_is()
    {
        var line = Assert.Single(Warnings(Program("Span<byte> a = stackalloc byte[32_768]; a.Fill(1); Console.WriteLine(a[^1]);"), "esp32-cam"));

        Assert.StartsWith("a stackalloc of 32 KB (byte[32768]) on the stack, more than the 16 KB of stack the target 'esp32-cam' " +
            "reserves: 1 place in Program.Fill() (IL_", line);
        Assert.EndsWith("). It works only in a program that leaves the stack more RAM. Use an array in a static readonly field instead, " +
            "or make it smaller.", line);
    }

    [Theory]
    [InlineData("var a = new byte[9_000]; var b = new byte[9_000]; Console.WriteLine(a.Length + b.Length + a[1] + b[1]);",
        "arrays of 17.6 KB together", "Keep the biggest in a static readonly field, or make them smaller.")]
    [InlineData("Span<byte> a = stackalloc byte[9_000]; Span<byte> b = stackalloc byte[9_000]; Console.WriteLine(a[1] + b[1]);",
        "stackallocs of 17.6 KB together", "Keep the biggest in a static readonly field, or make them smaller.")]
    [InlineData("var a = new byte[9_000]; Span<byte> b = stackalloc byte[9_000]; Console.WriteLine(a[1] + b[1]);",
        "arrays and stackallocs of 17.6 KB together", "Keep the biggest in a static readonly field, or make them smaller.")]
    public void Several_that_fit_alone_and_not_together_are_one_warning_with_each_place(string body, string heading, string advice)
    {
        var line = Assert.Single(Warnings(Program(body), "esp32-cam"));

        Assert.StartsWith($"{heading} on the stack of one method, more than the 16 KB of stack the target 'esp32-cam' reserves: " +
            "2 places in Program.Fill() (IL_", line);
        Assert.EndsWith($"They work only in a program that leaves the stack more RAM. {advice}", line);
    }

    [Fact]
    public void An_array_made_in_a_loop_counts_once_and_one_of_arrays_by_its_references()
    {
        Assert.Empty(Warnings(Program(
            "for (var i = 0; i < 9; i++) { var a = new byte[10_000]; a[i] = 1; Console.WriteLine(a[i]); }"), "esp32-cam"));

        var line = Assert.Single(Warnings(Program("var a = new int[5_000][]; Console.WriteLine(a.Length); Console.WriteLine(a[3] == null);"),
            "esp32-cam"));
        Assert.Contains("(int[5000][])", line);
    }

    [Fact]
    public void A_constant_the_compiler_works_out_is_a_constant_size()
    {
        Assert.Contains("(byte[9217])", Assert.Single(Warnings("""
            using System;

            class Program
            {
                const int Kilo = 1_024;

                static void Main() => Fill();

                static void Fill()
                {
                    var a = new byte[Kilo * 9 + 1];
                    a[2] = 1;
                    Console.WriteLine(a[2]);
                }
            }
            """, "pico")));                                                     // the Pico reserves 8 KB
    }

    [Theory]
    [InlineData("static readonly byte[] Big = new byte[100_000];", "Big[3] = 1; Console.WriteLine(Big[3]);")]
    [InlineData("static readonly int[] Table = [1, 2, 3];", "Console.WriteLine(Table[1]);")]
    [InlineData("static byte[] s_kept;", "s_kept = new byte[20_000]; Console.WriteLine(s_kept.Length);")]
    [InlineData("static byte[] Make() { var a = new byte[20_000]; return a; }", "Console.WriteLine(Make().Length);")]
    [InlineData("static int s_length = 20_000;", "var a = new byte[s_length]; Console.WriteLine(a.Length);")]
    public void An_array_that_is_not_on_the_stack_is_not_warned_of(string member, string body)
    {
        Assert.Empty(Warnings(Program(body, member), "esp32-cam"));
    }

    // --- a target without a heap: more than the static fields and the reserve leave

    [Fact]
    public void On_the_Uno_the_stack_has_what_the_RAM_has_left()
    {
        Assert.Empty(Warnings(Program("var a = new byte[1_536]; a[1] = 2; Console.WriteLine(a[1]);"), "uno"));

        var line = Assert.Single(Warnings(Program("var a = new byte[1_700]; a[1] = 2; Console.WriteLine(a[1]);"), "uno"));

        Assert.StartsWith("an array of 1.7 KB (byte[1700]) on the stack, more than the 1.5 KB of RAM the target 'uno' has left for it: " +
            "1 place in Program.Fill() (IL_", line);
        Assert.EndsWith("). Of its 2 KB, 512 bytes are for the rest of the stack. Make it smaller.", line);
        Assert.Contains("an array of 1537 bytes (byte[1537])",
            Assert.Single(Warnings(Program("var a = new byte[1_537]; a[1] = 2; Console.WriteLine(a[1]);"), "uno")));
    }

    [Theory]
    [InlineData(600, 1_000, "an array of 1000 bytes (byte[1000]) on the stack, more than the 936 bytes of RAM the target 'uno' has left for it",
        "Of its 2 KB, the static fields take 600 bytes and 512 bytes are for the rest of the stack. Make it smaller.")]
    [InlineData(1_200, 600, "an array of 600 bytes (byte[600]) on the stack, more than the 512 bytes of stack the target 'uno' reserves",
        "The static fields take 1.2 KB of its 2 KB of RAM. Make it smaller.")]
    public void On_the_Uno_the_static_fields_take_from_it_down_to_the_reserve(int fields, int size, string heading, string hint)
    {
        var line = Assert.Single(Warnings(Program($"var a = new byte[{size}]; a[1] = Fields[2]; Fields[3] = a[1]; Console.WriteLine(a[1]);",
            $"static readonly byte[] Fields = new byte[{fields}];"), "uno"));

        Assert.StartsWith(heading + ": 1 place in Program.Fill() (IL_", line);
        Assert.EndsWith("). " + hint, line);
    }

    // --- a program built with ESP-IDF

    [Theory]
    [InlineData("esp32-cam")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void A_program_that_uses_Wifi_has_its_tasks_stack_and_never_more(string target)
    {
        var line = Assert.Single(Warnings(Program(
            "var a = new byte[20_000]; a[1] = 2; Console.WriteLine(a[1]); Console.WriteLine(ChipSharp.Hardware.Wifi.IsConnected);"), target));

        Assert.StartsWith($"an array of 19.5 KB (byte[20000]) on the stack, more than the 16 KB of stack the target '{target}' gives a " +
            "program that uses Wifi: 1 place in Program.Fill() (IL_", line);
        Assert.EndsWith("). Keep it in a static readonly field, or make it smaller.", line);
    }

    // --- where there is no such limit, and a file that says it wrong

    [Theory]
    [InlineData(null)]
    [InlineData("host")]
    [InlineData("pfs154-bare")]               // SDCC keeps its locals at fixed addresses, which the link counts
    [InlineData("pms150c-bare")]
    public void A_target_without_a_stack_of_its_own_gives_no_warning(string? target)
    {
        var program = Load(Program("var a = new byte[60_000]; a[1] = 2; Console.WriteLine(a[1]);"));

        Assert.Empty(WholeProgramPass.Check(program, target is null ? null : Targets.Load(target)).Warnings);
    }

    [Fact]
    public void The_interpreter_has_its_own_stack_and_gives_no_warning()
    {
        var program = Load(Program("var a = new byte[60_000]; a[1] = 2; Console.WriteLine(a[1]);"));

        Assert.Single(WholeProgramPass.Check(program, Targets.Load("pico"), "native").WarningGroups);
        Assert.Empty(WholeProgramPass.Check(program, Targets.Load("pico"), "interpreter").Warnings);
    }

    [Fact]
    public void A_stack_that_is_no_size_stops_as_the_target_loads()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("badstack", """{ "inherits": "uno", "link": { "stack": "lots" } }""")));

        var error = Assert.Throws<ChipSharpException>(() => targets.Load("badstack"));

        Assert.EndsWith("'link.stack' is \"lots\"; write it like 2M, 264K, 0x10000000 or 4096.", error.Message);
    }

    // --- the command

    [Fact]
    public async Task Check_and_build_print_the_warning_details_name_the_instruction_and_quiet_leaves_it_out()
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, "Big.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Program("var a = new byte[10_000]; a[1] = 2; Console.WriteLine(a[1]);"), "Big"));
        const string Warning = "warning: an array of 9.8 KB (byte[10000]) on the stack, more than the 8 KB of stack the target 'pico' reserves";

        var check = await ChipSharpCli.RunAsync("check", dll, "-t", "pico");
        Assert.True(check.ExitCode == 0, check.Error);
        Assert.Contains(Warning + ": 1 place in Program.Fill() (IL_", check.Output + check.Error);

        var details = await ChipSharpCli.RunAsync("check", dll, "-t", "pico", "--details");
        Assert.Matches(@"Program\.Fill\(\) at IL_[0-9a-f]{4} \(newarr\): an array of 9\.8 KB", details.Output + details.Error);

        var quiet = await ChipSharpCli.RunAsync("check", dll, "-t", "pico", "--quiet-warnings");
        Assert.True(quiet.ExitCode == 0, quiet.Error);
        Assert.DoesNotContain("on the stack", quiet.Output + quiet.Error);

        var build = await ChipSharpCli.RunAsync("build", dll, "-t", "pico", "-o", Path.Combine(_scratch, "out"), "--no-cache");
        Assert.True(build.ExitCode == 0, build.Error);
        Assert.Contains(Warning, build.Output + build.Error);
    }

    // --- helpers

    private static string Program(string body, string member = "") => $$"""
        using System;

        struct Pair
        {
            public int First, Second;
        }

        class Program
        {
            {{member}}

            static void Main() => Fill();

            static void Fill()
            {
                {{body}}
            }
        }
        """;

    /// <summary>A method that makes the array, writes an element and reads its length.</summary>
    private static string Filled(string element, int count) =>
        Program($"var a = new {element}[{count}]; a[1] = default; Console.WriteLine(a.Length);");

    private static IlAssembly Load(string source) => InterruptCheckTests.Load(source);

    private static List<string> Warnings(string source, string target)
    {
        var analysis = WholeProgramPass.Check(Load(source), Targets.Load(target));
        Assert.True(analysis.IsSupported, analysis.Summary);
        return [.. analysis.WarningGroups.Select(group => group.Line)];
    }
}
