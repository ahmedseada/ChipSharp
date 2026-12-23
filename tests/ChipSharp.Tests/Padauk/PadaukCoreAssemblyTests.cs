using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Runtime.Pdk14;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Sdcc;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk runtime's assembly on its three cores, through SDCC 4.6.0's assemblers (sdaspdk13, sdaspdk14,
/// sdaspdk15): every file of it assembles for every Padauk board with its core's assembler and the includes written for
/// the board, with only its core's instructions (the PDK13 has no cneqsn and no swapc; the PDK15's PFS173 may not have
/// xor io, a); each instruction one core lacks sits in that core's .if (a grep of the sources); an empty program builds
/// for every shipped board and its image decodes on the board's core; and the PDK14 boards' images are those of before
/// the cores (the padauk-cores handoff's reference hashes, section 9). The PMS150C's and PFS173's own runs are
/// <see cref="PadaukCoreRunTests"/>'s.
/// </summary>
public sealed partial class PadaukCoreAssemblyTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Each assembly file a build of the board gets (the PDK14 runtime's and the Padauk runtime's, its library and its
    /// console), assembled alone with sdas&lt;port&gt; and the includes the runtime writes for the board (padauk_io.inc,
    /// padauk_clock.inc, padauk_console.inc): no error, and no instruction assembled that the board's core lacks. Today a
    /// PDK13 failure would show only when a program links that file (the handoff, 8.7).
    /// </summary>
    [SdccTheory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void Every_runtime_assembly_file_assembles_for_every_board_with_its_cores_assembler_and_instructions(string board)
    {
        var target = PadaukBoards.Targets.Load(board);
        var core = int.Parse(target.Setting("pdk.core")!, CultureInfo.InvariantCulture);
        var assembler = "sdas" + target.Setting("sdcc.port");
        var pdk14 = new Pdk14Runtime();
        GeneratedFile[] files =
        [
            .. pdk14.Startup(target).Files, .. pdk14.InterruptEntry(target).Files,
            new(PadaukRuntime.IoIncludeFileName, PadaukRuntime.IoInclude(target)),
            new(PadaukRuntime.ClockIncludeFileName, PadaukRuntime.ClockInclude(target)),
            new(PadaukRuntime.ConsoleIncludeFileName, PadaukRuntime.ConsoleInclude(target)),
            .. PadaukRuntime.LibraryFileNames.Concat(PadaukRuntime.ConsoleFileNames).Select(PadaukRuntime.Source),
        ];
        var folder = Path.Combine(_scratch, board);
        Directory.CreateDirectory(folder);
        foreach (var file in files)
        {
            File.WriteAllText(Path.Combine(folder, file.FileName), file.Content);
        }

        // the instructions the core lacks (free-pdk's PDK13 table; xor io, a, which ChipSharp does not use on the PDK15)
        string[] lacking = core switch
        {
            13 => ["cneqsn", "swapc"],
            15 => ["xor.io"],
            _ => [],
        };
        var sources = files.Where(file => file.FileName.EndsWith(".s", StringComparison.Ordinal)).ToList();
        Assert.True(sources.Count > 25, $"{sources.Count} assembly files");
        foreach (var source in sources)
        {
            var (exitCode, printed) = Assemble(assembler, folder, source.FileName);
            Assert.True(exitCode == 0, $"{board}: {assembler} {source.FileName}:\n{printed}");
            var assembled = File.ReadAllLines(Path.Combine(folder, Path.ChangeExtension(source.FileName, ".lst")))
                .Select(line => AssembledLine().Match(line)).Where(match => match.Success)
                .Select(match => match.Groups["text"].Value.Trim()).ToList();
            var wrong = assembled.Where(text => lacking.Any(name => Regex.IsMatch(text, $@"^(\w+\$?:\s*)?{Regex.Escape(name)}\b"))).ToList();
            Assert.True(wrong.Count == 0, $"{board} (PDK{core}): {source.FileName} assembles {string.Join("; ", wrong)}");
        }
    }

    /// <summary>
    /// The sources themselves, whatever board: an instruction a core lacks sits in the .if that leaves that core out
    /// (cneqsn and swapc in <c>.if PDK_CORE - 13</c>, xor.io in <c>.if PDK_CORE - 15</c>, before its .else), and port B's
    /// registers and interrupt bit in the .ifdef of their own (IO_PB*, INT_PB0), so a chip without port B assembles none.
    /// </summary>
    [Fact]
    public void Each_instruction_a_core_lacks_and_each_port_B_name_sits_inside_the_if_that_leaves_it_out()
    {
        (Regex Use, string Guard)[] rules =
        [
            (new Regex(@"^(\w+\$?:\s*)?(cneqsn|swapc)\b"), ".if PDK_CORE - 13"),
            (new Regex(@"^(\w+\$?:\s*)?xor\.io\b"), ".if PDK_CORE - 15"),
            (new Regex(@"\bIO_PB\w*\b"), ".ifdef IO_PB"),
            (new Regex(@"\bINT_PB0\b"), ".ifdef INT_PB0"),
        ];
        var used = rules.ToDictionary(rule => rule.Guard, _ => 0);

        foreach (var name in PadaukRuntime.LibraryFileNames.Concat(PadaukRuntime.ConsoleFileNames))
        {
            var lines = PadaukRuntime.Source(name).Content.Split('\n');
            var open = new List<(string Condition, bool Else)>();
            for (var i = 0; i < lines.Length; i++)
            {
                var code = lines[i].Split(';')[0].Trim();
                if (Conditional().Match(code) is { Success: true } directive)
                {
                    switch (directive.Groups[1].Value)
                    {
                        case "else":
                            Assert.True(open.Count > 0, $"{name}:{i + 1}: .else outside an .if");
                            open[^1] = (open[^1].Condition, true);
                            break;
                        case "endif":
                            Assert.True(open.Count > 0, $"{name}:{i + 1}: .endif outside an .if");
                            open.RemoveAt(open.Count - 1);
                            break;
                        default:
                            open.Add((Regex.Replace(code, @"\s+", " "), false));
                            break;
                    }

                    continue;
                }

                foreach (var (use, guard) in rules)
                {
                    if (code.Length > 0 && !code.StartsWith(".globl", StringComparison.Ordinal) && use.IsMatch(code))
                    {
                        used[guard]++;
                        Assert.True(open.Any(frame => frame.Condition == guard && !frame.Else),
                            $"{name}:{i + 1}: '{code}' outside '{guard}' (inside: {string.Join(", ", open)})");
                    }
                }
            }

            Assert.True(open.Count == 0, $"{name}: an .if without its .endif");
        }

        // each rule found something to hold: the sources still have the forms these guard
        Assert.All(used, pair => Assert.True(pair.Value > 0, $"nothing under {pair.Key}"));
    }

    /// <summary>
    /// An empty program (SDCC's start-up, the runtime's, a Main that returns) builds for every shipped Padauk board with its
    /// core's SDCC port; every word of its image decodes on the board's core (no instruction the core lacks); and in
    /// chipsim it reaches stopsys, the program finished, in about 0.2 ms.
    /// </summary>
    [SdccTheory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void An_empty_program_builds_for_every_Padauk_board_its_image_decodes_on_its_core_and_it_ends_in_stopsys(string board)
    {
        var target = PadaukBoards.Targets.Load(board);
        var core = PdkCore.All.Single(core => core.Number.ToString(CultureInfo.InvariantCulture) == target.Setting("pdk.core"));

        var (ihx, words) = PadaukCoreBuild.Build("class Program { static void Main() { } }", "Empty", target, _scratch);

        Assert.All(words, word => Assert.True(core.Decode(word.Value).Op != PdkOp.Unknown,
            $"{board}: word 0x{word.Key:x3} is 0x{word.Value:x4}, no {core.Name} instruction"));
        var run = Simulation.Run(new SimulationOptions { Chip = PadaukBoards.Chip(board), Image = ihx, Milliseconds = 10 });
        output.WriteLine(run.Output);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
        Assert.InRange(double.Parse(Regex.Match(run.Lines[^1], @"[0-9.]+").Value, CultureInfo.InvariantCulture), 0.1, 0.4);
    }

    /// <summary>
    /// The PDK14 boards' images are the ones before the PDK13 and PDK15 cores came (main 8eb5ad9b, unchanged on 0bc4e040
    /// and since: the padauk-cores handoff's reference hashes, padauk-cores-programs.md): the five examples that run on
    /// every board and an empty program, each built for the six chips' 2 MHz boards as chipsharp build does, the .hex's
    /// SHA-256 and the memory report the same, or the same refusal where it does not fit. A change that moves a PDK14
    /// image on purpose updates the table, saying why. padauk-traffic-light, the one with a volatile field, has a word more
    /// since the c code generator keeps ordinary accesses on their side of a volatile one: the ret of its cs_fence.
    /// </summary>
    [SdccTheory]
    [RunsLong]
    [MemberData(nameof(References))]
    public async Task The_PDK14_boards_images_are_byte_for_byte_those_before_the_cores(string board, string program,
        string expected)
    {
        var dll = program == "Empty"
            ? PadaukCoreBuild.Compile("class Program { static void Main() { } }", "Empty", Path.Combine(_scratch, "compiled"))
            : await PadaukCoreBuild.ExampleDll(program);

        // SDCC's route, which these images record: the flash chips build with ChipSharp's own back end by default now
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", Path.Combine(_scratch, board),
            "--no-cache", "--backend", "sdcc");

        if (expected.StartsWith("error: ", StringComparison.Ordinal))
        {
            Assert.True(exitCode != 0, printed);
            Assert.Contains(expected["error: ".Length..], error, StringComparison.Ordinal);
            return;
        }

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(lines[0])));
        Assert.Equal(expected, $"{hash} {lines[1]}");
    }

    /// <summary>The handoff's table: board, program, and "SHA-256 report" (or "error: " and the refusal's start).</summary>
    public static TheoryData<string, string, string> References => new()
    {
        { "pfs154-bare", "padauk-blink", "50db931f2535f400d12e5e046d1c39d5b8009319306041ce8953fc0b9f1f6011 program 266 words of 2016 words (13.2%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs154-bare", "padauk-button", "c5cce91b7b542fbfc70c7b9c442303e6696c512a83ee6ac4f66692a9e4af7659 program 425 words of 2016 words (21.1%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs154-bare", "padauk-timer-blink", "dc49a792e8a3b6acc644246d0582bd63db9d7c3c98976250cfcc8df373848b3c program 602 words of 2016 words (29.9%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs154-bare", "padauk-pwm-fade", "f9711abb25b4e5bae8a568f2ef4d8fc9b6224f613c06b1948d22a164f7916b33 program 868 words of 2016 words (43.1%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs154-bare", "padauk-traffic-light", "9f157a9ab5d66efb49a2aecae7fd30e03f286fbfb04c6d29ab29646d32704932 program 1423 words of 2016 words (70.6%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs154-bare", "Empty", "2a83bcd004e59994a3f2c9fed0a5409f2e8d56f8308d6369b61baffd0f800949 program 112 words of 2016 words (5.6%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs172-bare", "padauk-blink", "4cb41431c68102fcf900f477384633b5f05233cbab76bf0f37f44571d5e53ae1 program 268 words of 2016 words (13.3%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs172-bare", "padauk-button", "3887e717a574ee113a1f5a59e3fc3cf508d2b1bb8afc3b06a9e7d6603c1e0a62 program 427 words of 2016 words (21.2%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs172-bare", "padauk-timer-blink", "e3465ec6d40268c3d665c99a97ffe5037eebe2c465bc62241f90d96c52546268 program 604 words of 2016 words (30.0%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs172-bare", "padauk-pwm-fade", "940074e5e96652f9b4f45b8929f6451200965759efefdc0c8708d16e86e4049b program 870 words of 2016 words (43.2%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs172-bare", "padauk-traffic-light", "d0703314c1d0a636e80597cf6bd21fbf954499a83ec3f9758d28fd6a6327ac40 program 1425 words of 2016 words (70.7%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs172-bare", "Empty", "630bf6da7bb120ca60683022097968fa15598f9a718b1df5c4c12c177780002d program 114 words of 2016 words (5.7%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs122-bare", "padauk-blink", "4cb41431c68102fcf900f477384633b5f05233cbab76bf0f37f44571d5e53ae1 program 268 words of 2016 words (13.3%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs122-bare", "padauk-button", "3887e717a574ee113a1f5a59e3fc3cf508d2b1bb8afc3b06a9e7d6603c1e0a62 program 427 words of 2016 words (21.2%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs122-bare", "padauk-timer-blink", "e3465ec6d40268c3d665c99a97ffe5037eebe2c465bc62241f90d96c52546268 program 604 words of 2016 words (30.0%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs122-bare", "padauk-pwm-fade", "940074e5e96652f9b4f45b8929f6451200965759efefdc0c8708d16e86e4049b program 870 words of 2016 words (43.2%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs122-bare", "padauk-traffic-light", "d0703314c1d0a636e80597cf6bd21fbf954499a83ec3f9758d28fd6a6327ac40 program 1425 words of 2016 words (70.7%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pfs122-bare", "Empty", "630bf6da7bb120ca60683022097968fa15598f9a718b1df5c4c12c177780002d program 114 words of 2016 words (5.7%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pms154c-bare", "padauk-blink", "3128147e7623588f5d6efc8cd5eed72e8b711cdaaeca27d99c8538e6ef2c1aad program 264 words of 2024 words (13.0%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pms154c-bare", "padauk-button", "6fdb3d0d5fff8cee074d8e18525362b702e9695d578e3adf70ed45bac0322d3c program 423 words of 2024 words (20.9%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pms154c-bare", "padauk-timer-blink", "4e1af90a39df48a986aaed43f23045da85191ebaca064f07f627bd58a0da0d2f program 600 words of 2024 words (29.6%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pms154c-bare", "padauk-pwm-fade", "d2d0699c9fcd52c1f07764b7aa42f9bcd4360ac9da1a21e3cb8bb1ef7db4bcf2 program 866 words of 2024 words (42.8%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pms154c-bare", "padauk-traffic-light", "1a121bb8115a597796033e4cf48933fd7561fee967c4a3fea4111b65f6ce4c5b program 1421 words of 2024 words (70.2%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pms154c-bare", "Empty", "2bfe2cf31d812e4a13d6acb7c2a16542ab577e26bbef7eb88d19bd2473f2d54f program 110 words of 2024 words (5.4%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved)" },
        { "pms171b-bare", "padauk-blink", "476b843858330078709df27af56b0ec94085286a9dbea5a2f3b719bed3f7496d program 266 words of 1512 words (17.6%), RAM 9 bytes of 96 bytes (stack 48 bytes reserved)" },
        { "pms171b-bare", "padauk-button", "352bbab9de1527973e23d30a58b48a6ef2ea359aad33fc7be729a91479a64670 program 425 words of 1512 words (28.1%), RAM 12 bytes of 96 bytes (stack 48 bytes reserved)" },
        { "pms171b-bare", "padauk-timer-blink", "66ca7a46d7173de832f86d493a682af6e227b6770a7ac849aa816cc12695359c program 602 words of 1512 words (39.8%), RAM 23 bytes of 96 bytes (stack 48 bytes reserved)" },
        { "pms171b-bare", "padauk-pwm-fade", "2f1bb4e340f30260b0f0842d218a455822e145fce10938c4c8b7b48abce4b1b7 program 868 words of 1512 words (57.4%), RAM 47 bytes of 96 bytes (stack 48 bytes reserved)" },
        { "pms171b-bare", "padauk-traffic-light", "error: PadaukTrafficLight does not fit in target 'pms171b-bare': its variables (72 bytes) and the" },
        { "pms171b-bare", "Empty", "3cc4ba800e7787d7e45e11ad20887d4b406b6a5c7dcd9672b9380a1208404879 program 112 words of 1512 words (7.4%), RAM 3 bytes of 96 bytes (stack 48 bytes reserved)" },
        { "pms152-bare", "padauk-blink", "476b843858330078709df27af56b0ec94085286a9dbea5a2f3b719bed3f7496d program 266 words of 1254 words (21.2%), RAM 9 bytes of 80 bytes (stack 48 bytes reserved)" },
        { "pms152-bare", "padauk-button", "352bbab9de1527973e23d30a58b48a6ef2ea359aad33fc7be729a91479a64670 program 425 words of 1254 words (33.9%), RAM 12 bytes of 80 bytes (stack 48 bytes reserved)" },
        { "pms152-bare", "padauk-timer-blink", "349a1271da860dbcc9e2671afbb86cc2b3be0939bbc7e4047b090add57e87c9d program 602 words of 1254 words (48.0%), RAM 23 bytes of 80 bytes (stack 48 bytes reserved)" },
        { "pms152-bare", "padauk-pwm-fade", "error: PadaukPwmFade does not fit in target 'pms152-bare': its variables (45 bytes) and the stack (48" },
        { "pms152-bare", "padauk-traffic-light", "error: PadaukTrafficLight does not fit in target 'pms152-bare': its code, constants and the starting" },
        { "pms152-bare", "Empty", "3cc4ba800e7787d7e45e11ad20887d4b406b6a5c7dcd9672b9380a1208404879 program 112 words of 1254 words (8.9%), RAM 3 bytes of 80 bytes (stack 48 bytes reserved)" },
    };

    /// <summary>Runs <paramref name="assembler"/> (-plosgffw, as a build does) on <paramref name="file"/> in <paramref name="folder"/>.</summary>
    private static (int ExitCode, string Output) Assemble(string assembler, string folder, string file)
    {
        var bin = Path.GetDirectoryName(new SdccToolchain().FindSdcc())!;
        var start = new ProcessStartInfo(Path.Combine(bin, assembler + ".exe"))
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // as SdccToolchain assembles them (undefined symbols global: SDCC's p, the other files' functions)
        foreach (var argument in new[] { "-plosgffw", Path.ChangeExtension(file, ".rel"), file })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var printed = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, printed);
    }

    /// <summary>A listing's line the assembler emitted code for: "      000000 00 12    7 	ceqsn a, #0", "      000004r00r70   10 	call _x".</summary>
    [GeneratedRegex(@"^\s+[0-9A-F]{6}(?:[ a-z][0-9A-F]{2})+\s+\d+\s(?<text>.*)$")]
    private static partial Regex AssembledLine();

    /// <summary>An assembler conditional: .if, .ifdef, .ifndef, .ifgt, ..., .else, .endif.</summary>
    [GeneratedRegex(@"^\.(if\w*|else|endif)\b")]
    private static partial Regex Conditional();
}
