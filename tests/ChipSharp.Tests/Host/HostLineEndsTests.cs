using System.Diagnostics;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Host;

/// <summary>
/// The line end of the text ChipSharp.Library makes (L1 Q1, src/ChipSharp.Frontend/LineEnds.cs): each
/// ChipSharp.Library.LineEndText getter folded into the program as a string literal with the target's line end, "\r\n"
/// ("lineEnd": "crlf", the default: Windows' host and every chip) or "\n" ("lf": host.json's "linux" part), per target and
/// with no leak between targets built one after the other in one process; a getter that is not a literal and a "lineEnd"
/// that is neither are errors that say so. The Linux build itself runs on Linux; here a target of the test's own, the
/// Windows host with "lineEnd": "lf", builds and runs on Windows, its Console.Write the runtime's own as before.
/// </summary>
public sealed class HostLineEndsTests : IDisposable
{
    /// <summary>
    /// What the library makes with a line end: Environment.NewLine, StringBuilder.AppendLine, an exception's text with its
    /// inner exception, an ObjectDisposedException's message; each control character written as &lt;n&gt;.
    /// </summary>
    private const string Texts = """
        using System;
        using System.Text;

        Show(Environment.NewLine);
        Show(new StringBuilder().AppendLine("a").Append('b').AppendLine().ToString());
        Show(new InvalidOperationException("outer", new ArgumentException("inner")).ToString());
        Show(new ObjectDisposedException("Port").Message);

        static void Show(string text)
        {
            foreach (var c in text)
            {
                if (c < ' ')
                {
                    Console.Write("<" + (int)c + ">");
                }
                else
                {
                    Console.Write(c);
                }
            }

            Console.Write('|');
        }
        """;

    private const string Crlf = "<13><10>|a<13><10>b<13><10>|System.InvalidOperationException: outer<13><10> ---> " +
        "System.ArgumentException: inner<13><10>   --- End of inner exception stack trace ---|Cannot access a disposed " +
        "object.<13><10>Object name: 'Port'.|";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [HostFact]
    [RunsLong]
    public void A_target_that_says_lf_gets_lf_in_the_librarys_texts_and_the_next_target_built_gets_its_own_again()
    {
        var targets = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("host-lf", """{ "inherits": "host", "lineEnd": "lf" }"""));
        var dll = Path.Combine(_scratch, "Texts.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([Texts], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Texts"));

        // the PC's own .NET prints the Windows texts: the host's are the same
        Assert.Equal(Crlf, Run(Build(dll, "host", targets, "first")));
        Assert.Equal(Crlf.Replace("<13><10>", "<10>", StringComparison.Ordinal), Run(Build(dll, "host-lf", targets, "lf")));
        Assert.Equal(Crlf, Run(Build(dll, "host", targets, "again")));   // nothing of "lf" left behind
    }

    [Fact]
    public void Each_target_names_its_line_end_crlf_by_default_lf_on_hosts_linux_part_and_nothing_else()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("crlf-host", """{ "inherits": "host", "lineEnd": "crlf" }"""),
            ("lf-pico", """{ "inherits": "pico", "lineEnd": "lf" }"""),
            ("cr-host", """{ "inherits": "host", "lineEnd": "cr" }""")));

        Assert.Equal("\r\n", LineEnds.For(null));
        Assert.Equal("\r\n", LineEnds.For(targets.Load("host")));       // on Windows: host.json's "linux" part left out
        Assert.Equal("\r\n", LineEnds.For(targets.Load("pico")));
        Assert.Equal("\r\n", LineEnds.For(targets.Load("crlf-host")));
        Assert.Equal("\n", LineEnds.For(targets.Load("lf-pico")));
        Assert.Equal("Target 'cr-host': \"lineEnd\" is 'cr': it must be \"crlf\" (lines end with \"\\r\\n\", as .NET's on " +
            "Windows) or \"lf\" (\"\\n\", as .NET's on Linux).",
            Assert.Throws<ChipSharpException>(() => LineEnds.For(targets.Load("cr-host"))).Message);

        // host.json's "linux" part says "lf", and only there
        var host = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "targets", "board", "host.json")),
            documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                AllowTrailingCommas = true })!.AsObject();
        Assert.Equal("lf", (string)TargetLoader.ForThisComputer(host.DeepClone().AsObject(), "host.json", linux: true)["lineEnd"]!);
        Assert.Null(TargetLoader.ForThisComputer(host.DeepClone().AsObject(), "host.json", linux: false)["lineEnd"]);
        Assert.Equal(("\r\n", "\n", "lineEnd", "ChipSharp.Library.LineEndText"),
            (LineEnds.CarriageReturnLineFeed, LineEnds.LineFeed, LineEnds.Setting, LineEnds.TextsType));
    }

    [Fact]
    public async Task A_scopes_line_end_is_its_own_flows_and_goes_when_it_is_disposed()
    {
        Assert.Equal("\r\n", LineEnds.Current);
        using (LineEnds.Enter("\n"))
        {
            Assert.Equal("\n", LineEnds.Current);
            using (LineEnds.Enter("\r\n"))
            {
                Assert.Equal("\r\n", LineEnds.Current);
            }

            Assert.Equal("\n", LineEnds.Current);
        }

        Assert.Equal("\r\n", LineEnds.Current);

        // two builds at once, each in its own scope: neither sees the other's
        var both = new Barrier(2);
        string InScope(string lineEnd)
        {
            using (LineEnds.Enter(lineEnd))
            {
                both.SignalAndWait(TimeSpan.FromSeconds(10));
                var seen = LineEnds.Current;
                both.SignalAndWait(TimeSpan.FromSeconds(10));
                return seen;
            }
        }

        var results = await Task.WhenAll(Task.Run(() => InScope("\n")), Task.Run(() => InScope("\r\n")));
        Assert.Equal(["\n", "\r\n"], results);
        Assert.Equal("\r\n", LineEnds.Current);
        Assert.Throws<ArgumentNullException>(() => LineEnds.Enter(null!));
    }

    [Fact]
    public void A_LineEndText_getter_that_is_not_a_literal_is_an_error_and_a_literal_one_is_folded_per_target()
    {
        var program = Load("""
            namespace ChipSharp.Library
            {
                internal static class LineEndText
                {
                    private static int s_count;

                    public static string Folded => "x\r\ny";

                    public static string Made => s_count > 0 ? "a\r\n" : "b\r\n";
                }
            }

            class Program
            {
                static void Main()
                {
                    System.Console.Write(ChipSharp.Library.LineEndText.Folded);
                    System.Console.Write(ChipSharp.Library.LineEndText.Made);
                }
            }
            """);
        var host = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("host");

        var error = Assert.Throws<ChipSharpException>(() => WholeProgramPass.Analyze(program, host));

        Assert.Equal("ChipSharp.Library.LineEndText.Made: a text with a line end must be a property that returns a string " +
            "literal, which ChipSharp folds for the target (LineEnds).", error.Message);
    }

    [Fact]
    public void A_literal_getter_becomes_an_ldstr_of_the_targets_line_end_in_the_bodies_read_in_its_scope()
    {
        var program = Load("""
            namespace ChipSharp.Library
            {
                internal static class LineEndText
                {
                    public static string Folded => "x\r\ny\r\n";
                }
            }

            class Program
            {
                static void Main() => System.Console.Write(ChipSharp.Library.LineEndText.Folded);
            }
            """);
        var main = program.EntryPoint!;

        string? Text()
        {
            var instructions = main.Body!.Instructions;
            return instructions.FirstOrDefault(i => i.OpCode == IlOpCode.Ldstr)?.Operand is IlStringOperand { Value: var text }
                ? text
                : null;
        }

        // outside any scope, and in a "crlf" one: the literal as it is, "\r\n" (the call read is still a call)
        Assert.Equal("x\r\ny\r\n", Text());
        Assert.DoesNotContain(main.BodyAsRead!.Instructions, i => i.OpCode == IlOpCode.Ldstr);
        using (LineEnds.Enter("\n"))
        {
            Assert.Equal("x\ny\n", Text());
        }

        using (LineEnds.Enter("\r\n"))
        {
            Assert.Equal("x\r\ny\r\n", Text());
        }

        Assert.Equal("x\r\ny\r\n", Text());
        // the folded instruction keeps the call's offset and size: no offset moves
        using (LineEnds.Enter("\n"))
        {
            var folded = main.Body!.Instructions.Single(i => i.OpCode == IlOpCode.Ldstr);
            var call = main.BodyAsRead!.Instructions.Single(i => i.OpCode == IlOpCode.Call
                && i.Operand is IlMethodOperand { Method.Name: "get_Folded" });
            Assert.Equal((call.Offset, call.Size), (folded.Offset, folded.Size));
        }
    }

    private static IlAssembly Load(string source) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "LineEnds"),
            "LineEnds.dll");

    private string Build(string dll, string target, string targets, string name) =>
        ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = targets,
            OutputFolder = Path.Combine(_scratch, name),
        }).OutputPath;

    private static string Run(string exe)
    {
        using var process = Process.Start(new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        var output = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(30_000), $"{exe} still runs after 30 s");
        Assert.Equal(0, process.ExitCode);
        return output;
    }
}
