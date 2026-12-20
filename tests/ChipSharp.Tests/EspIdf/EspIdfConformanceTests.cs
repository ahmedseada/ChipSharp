using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Catch;
using ChipSharp.Tests.Collections;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Strings;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The conformance corpus on the ESP-IDF build (Wi-Fi wave 2, piece F: the handoff of 2026-12-20, section 10, "F.
/// Conformance on ESP-IDF"): every program the differential tests compare with .NET (<see cref="ConformancePrograms"/>:
/// 159 today, "&lt;corpus&gt;/&lt;name&gt;": the 38 samples of samples/ and the language, library, Uno, narrowing and
/// small-chip corpora, which BackendConformanceTests runs freestanding on esp32-devkitc+qemu and esp32s3-devkitc+qemu), the
/// conformance suite's two console cases (SerialConformanceTests' Console_writes_text_numbers_chars_bools_and_floats_... and
/// Console_Read_waits_for_each_char_of_the_input: those QemuChipSimulator runs), and on the classic ESP32 the catch
/// programs (<see cref="CatchPrograms"/>), each printing, byte for byte, what .NET prints (a sample's samples/Name.expected.txt;
/// the others', .NET's own run), built as ESP-IDF apps and booted in Espressif's QEMU: on the S3 (the esp32s3 machine), and
/// on the classic ESP32 once D1 lands (the esp32 machine, <see cref="EspIdfEsp32"/>). This is where ESP-IDF's libgcc and
/// newlib stand in for compiler-rt and the runtime's helpers (the handoff, 13: "libgcc vs compiler-rt float conversions
/// under IDF are unverified": F's corpus), and where the managed heap is the ESP-IDF build's 64 KB, not the freestanding
/// 309 KB (S3) or 256 KB (ESP32).
/// <para>
/// A program becomes an ESP-IDF build by reaching Wifi (<see cref="ReachingWifi"/>): one statement first in its Main, which
/// prints a marker line and reads Wifi.IsConnected (false on network "none", the boards'); what the program printed is
/// UART0's text from the app's entry on, ESP-IDF's own log lines and the marker's line left out (<see cref="ProgramOutput"/>:
/// a static constructor of Main's class prints before the marker, as .NET runs it before Main). Every build is for one
/// board and network ("none"), so they all share one configured ESP-IDF build folder (EspIdfToolchain's key has no board
/// name, and the same as piece B's tests'): the first build of a run is ESP-IDF's whole build (about a minute), each
/// program after it a relink (about 3-4 s, the handoff's 0 and 9) when the program before needed the same runtime files
/// (else CMake runs again: 10-30 s), one at a time (the folder's lock), those of one shape together
/// (<see cref="EspIdfCorpusBuilds"/>), the cases in a few collections (<see cref="EspIdfCorpusTheoryAttribute"/>), the
/// QEMU runs side by side. The two console cases are one program and one build.
/// </para>
/// <para>
/// Written before F: the S3's tests run now (F), the ESP32's are skipped until D1 (<see cref="NotYetOnEsp32"/>). They are
/// plain [Fact] and [Theory] while skipped, and become [EspIdfFact] and [EspIdfTheory] once not (a QemuTheory skipped as a
/// whole breaks the run when a class has two: the runner's bug piece B is fixing). The S3's catch programs are piece B's
/// (EspIdfRuntimeQemuTests: Each_catch_program_prints_what_dotnet_prints, An_exception_no_catch_takes_stops_...); its
/// ten-sample slice, in the corpus here, F dropped. A program the ESP-IDF build cannot take (its 16 KB task stack, its 64 KB
/// heap) is listed with its reason (<see cref="EspIdfConformanceSkips"/>), as BackendSkips lists the freestanding chips'.
/// </para>
/// </summary>
public sealed class EspIdfConformanceTests : IDisposable
{
    /// <summary>Why the classic ESP32's tests here are skipped: F there, and D1 (the ESP32's ESP-IDF build) under it.</summary>
    private const string NotYetOnEsp32 = "Wi-Fi wave 2 F on the classic ESP32: not implemented yet, and needs D1 (the " +
        "ESP32's ESP-IDF build) first.";

    /// <summary>The line <see cref="ReachingWifi"/>'s statement prints first in Main: the program reached Wifi.</summary>
    private const string Marker = "<F-start>";

    /// <summary>How long a corpus program may run, in QEMU's milliseconds (BackendRun's ChipMilliseconds): every one ends well before.</summary>
    private const double CorpusMilliseconds = 600_000;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>Every program of the corpora, by its name (159 today).</summary>
    public static TheoryData<string> Corpus
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var (name, _) in ConformancePrograms.All)
            {
                data.Add(name);
            }

            return data;
        }
    }

    // ---- the S3 --------------------------------------------------------------------------------------------------------

    [EspIdfCorpusTheory] // in a few collections, not one each: see the attribute
    [MemberData(nameof(Corpus))]
    public async Task Each_corpus_program_on_the_S3s_ESP_IDF_build_prints_what_dotnet_prints(string program)
    {
        var source = ConformancePrograms.Source(program);
        var file = program.Replace('/', '_');

        // EspIdfTestBuild.Build in two steps: the program's shape between them (the builds of one shape go together)
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, file)).FullName;
        var dll = Path.Combine(folder, file + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([ReachingWifi(source)], [PicoBuild.HardwareAssembly], file));
        var build = await EspIdfCorpusBuilds.BuildAsync(EspIdfTestBuild.Parent,
            EspIdfCorpusBuilds.ShapeOf(dll, EspIdfTestBuild.Target("none")), () => EspIdfTestBuild.BuildDll(dll, folder, network: "none"));
        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: CorpusMilliseconds));

        if (EspIdfConformanceSkips.For(EspIdfTestBuild.Parent, program) is { } skip)
        {
            // what the ESP-IDF build has less of stops it, as the list says, and only so
            var stop = EspIdfConformanceSkips.Stop(skip);
            Assert.True(run.Stop == QemuStop.Failed && Printed(run).EndsWith(stop, StringComparison.Ordinal),
                $"{program} should stop for its skip ({skip}), but it does not: {run}");
            return;
        }

        var expected = await ExpectedAsync(program, source);
        Assert.True(run.Stop == QemuStop.Finished, $"{program}: {run}");
        Assert.Equal(expected, ProgramOutput(run));
    }

    [EspIdfFact]
    public async Task The_console_cases_on_the_S3s_ESP_IDF_build_write_and_read_as_the_conformance_suite_says()
    {
        var build = EspIdfTestBuild.Build(ConsoleCases, Path.Combine(_scratch, "ConsoleCases"), network: "none", name: "ConsoleCases");

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: 10_000) with
        {
            Sends = [new QemuSend(0, "abc"u8.ToArray(), 1500)],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(ConsoleCasesPrint, ProgramOutput(run));
    }

    // ---- the classic ESP32 (with D1) --------------------------------------------------------------------------------

    [Theory(Skip = NotYetOnEsp32)] // [EspIdfTheory] once not skipped (see the class)
    [MemberData(nameof(Corpus))]
    public async Task Each_corpus_program_on_the_ESP32s_ESP_IDF_build_prints_what_dotnet_prints(string program)
    {
        var source = ConformancePrograms.Source(program);
        var expected = await ExpectedAsync(program, source);
        var file = program.Replace('/', '_');

        var build = EspIdfEsp32.Build(ReachingWifi(source), Path.Combine(_scratch, file), EspIdfEsp32.DevKitC, "none", file);
        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: CorpusMilliseconds));

        Assert.True(run.Stop == QemuStop.Finished, $"{program}: {run}");
        Assert.Equal(expected, ProgramOutput(run));
    }

    [Fact(Skip = NotYetOnEsp32)] // [EspIdfFact] once not skipped (see the class)
    public async Task The_console_cases_on_the_ESP32s_ESP_IDF_build_write_and_read_as_the_conformance_suite_says()
    {
        var build = EspIdfEsp32.Build(ConsoleCases, Path.Combine(_scratch, "ConsoleCases"), EspIdfEsp32.DevKitC, "none", "ConsoleCases");

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 10_000) with
        {
            Sends = [new QemuSend(0, "abc"u8.ToArray(), 1500)],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(ConsoleCasesPrint, ProgramOutput(run));
    }

    [Theory(Skip = NotYetOnEsp32)] // [EspIdfTheory] once not skipped (see the class)
    [MemberData(nameof(CatchPrograms.Names), MemberType = typeof(CatchPrograms))]
    public async Task Each_catch_program_on_the_ESP32s_ESP_IDF_build_prints_what_dotnet_prints(string name)
    {
        // try/catch on the ESP32's windowed registers under FreeRTOS: chipsharp_catch.c's guard around WINDOWSTART (piece B's,
        // under CHIPSHARP_ESP_IDF) on the LX6 as on the S3's LX7
        var source = CatchPrograms.Source(name);
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, Path.Combine(_scratch, "dotnet"));

        var build = EspIdfEsp32.Build(ReachingWifi(source), Path.Combine(_scratch, "Catch_" + name), EspIdfEsp32.DevKitC, "none",
            "Catch_" + name);
        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 60_000));

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(dotnet.Text, ProgramOutput(run));
    }

    [Theory(Skip = NotYetOnEsp32)] // [EspIdfTheory] once not skipped (see the class)
    [MemberData(nameof(CatchPrograms.UncaughtNames), MemberType = typeof(CatchPrograms))]
    public async Task An_exception_no_catch_takes_stops_the_ESP32s_ESP_IDF_program_as_without_a_catch(string name)
    {
        // "start", then .NET's words up to its stack trace, and the failure stop with no finally run (CatchSimulatorTests)
        var source = CatchPrograms.Uncaught.Single(program => program.Name == name).Source;
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, Path.Combine(_scratch, "dotnet"),
            failing: true);

        var build = EspIdfEsp32.Build(ReachingWifi(source), Path.Combine(_scratch, "Uncaught_" + name), EspIdfEsp32.DevKitC, "none",
            "Uncaught_" + name);
        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 60_000));

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("start\r\n" + CollectionProgramTests.WithoutStackTrace(dotnet.Errors), ProgramOutput(run));
    }

    // ---- the corpus reaches Wifi -------------------------------------------------------------------------------------

    [Fact]
    public void Every_corpus_program_reaches_Wifi_by_one_statement_and_still_compiles()
    {
        // ReachingWifi finds each program's Main (or its top-level statements) and adds one statement there; nothing else of
        // the program changes, and it compiles with ChipSharp.Hardware
        foreach (var (name, source) in ConformancePrograms.All)
        {
            var reaching = ReachingWifi(source);

            Assert.Equal(source.Length + Touch.Length, reaching.Length);
            Assert.Equal(source, reaching.Replace(Touch, "", StringComparison.Ordinal));
            var file = name.Replace('/', '_');
            Assert.NotEmpty(CSharpCompiler.Compile([reaching], [PicoBuild.HardwareAssembly], file));
        }
    }

    [Fact]
    public void The_skips_name_ESP_IDF_boards_and_programs_there_are_each_for_a_reason_with_its_stop()
    {
        // a program taken out of the corpora leaves the list too; a board is one with an ESP-IDF build ("espIdf")
        var programs = ConformancePrograms.All.Select(program => program.Name).ToHashSet(StringComparer.Ordinal);
        var targets = new ChipSharp.Targets.TargetLoader(EspIdfTestBuild.TargetsFolder);
        foreach (var (board, skips) in EspIdfConformanceSkips.ByBoard)
        {
            Assert.NotNull(targets.Load(board).Setting("espIdf.stack"));
            Assert.All(skips.Keys, program => Assert.Contains(program, programs));
            Assert.All(skips.Values, reason => Assert.NotEmpty(EspIdfConformanceSkips.Stop(reason)));
        }
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// SerialConformanceTests' two console cases in one program (one build): Console's text, numbers, chars, bools and
    /// floats with .NET's line endings, then three Console.Read of what UART0 receives ("abc"), each written back plus one.
    /// </summary>
    private const string ConsoleCases = """
        using System;
        using ChipSharp.Hardware;

        System.Console.WriteLine("<F-start>");
        _ = Wifi.IsConnected;
        Console.Write("Hello, ");
        Console.WriteLine("chip");
        Console.WriteLine(-42);
        Console.WriteLine(3000000000u);
        Console.Write('x');
        Console.WriteLine(true);
        Console.WriteLine(1.5f);
        Console.WriteLine();
        Console.Write("?");
        for (var i = 0; i < 3; i++)
        {
            var c = Console.Read();
            Console.Write((char)(c + 1));
        }

        Console.WriteLine();
        """;

    /// <summary>What <see cref="ConsoleCases"/> prints: the two cases' expected text, one after the other.</summary>
    private const string ConsoleCasesPrint = "Hello, chip\r\n-42\r\n3000000000\r\nxTrue\r\n1.5\r\n\r\n" + "?bcd\r\n";

    /// <summary>The statement <see cref="ReachingWifi"/> adds: the marker line, then a read of Wifi.IsConnected.</summary>
    private const string Touch = " System.Console.WriteLine(\"" + Marker + "\"); _ = ChipSharp.Hardware.Wifi.IsConnected;";

    /// <summary>
    /// What .NET prints for the corpus program: a sample's samples/Name.expected.txt; for the others, .NET's run with a UTF-8
    /// console without the byte order mark (BackendRun's, StringPrograms.Utf8Console).
    /// </summary>
    private async Task<string> ExpectedAsync(string program, string source)
    {
        const string SamplesCorpus = "samples/";
        if (program.StartsWith(SamplesCorpus, StringComparison.Ordinal))
        {
            return Encoding.UTF8.GetString(Samples.ExpectedOutput(program[SamplesCorpus.Length..]));
        }

        var file = program.Replace('/', '_');
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile([source, StringPrograms.Utf8Console], file), file,
            Path.Combine(_scratch, "dotnet", file));
        return dotnet.Text;
    }

    /// <summary>
    /// <paramref name="source"/> with <see cref="Touch"/> first in its Main (a block-bodied <c>static void Main()</c>, as
    /// every corpus program has: Every_corpus_program_reaches_Wifi_by_one_statement_and_still_compiles), else before its
    /// first top-level statement (after the using directives): a program that reaches Wifi, so an ESP-IDF app, and
    /// otherwise the program it was.
    /// </summary>
    private static string ReachingWifi(string source)
    {
        var main = MainStart.Match(source);
        if (main.Success)
        {
            return source.Insert(main.Index + main.Length, Touch);
        }

        var lines = source.Split('\n');
        var first = Array.FindIndex(lines, line => !UsingOrNothing.IsMatch(line));
        Assert.True(first >= 0 && !TypeStart.IsMatch(lines[first]), "the program has neither a static void Main() { ... } nor top-level statements");
        var at = lines.Take(first).Sum(line => line.Length + 1);
        return source.Insert(at, Touch);
    }

    private static readonly Regex MainStart = new(@"static\s+void\s+Main\(\)\s*\{");

    /// <summary>A line before a program's top-level statements: a using directive, a comment, a preprocessor line, nothing.</summary>
    private static readonly Regex UsingOrNothing = new(@"^\s*((global\s+)?using\s+(static\s+)?[\w.]+(\s*=\s*[\w.<>, ]+)?\s*;\s*|//.*|#.*)?\r?$");

    /// <summary>The start of a type or namespace declaration.</summary>
    private static readonly Regex TypeStart = new(
        @"^\s*((public|internal|static|sealed|partial|abstract|readonly|file)\s+)*(class|struct|record|interface|enum|namespace)\b");

    /// <summary>
    /// What the program printed: UART0's text from the app's entry on (<see cref="Printed"/>) without <see cref="Marker"/>'s
    /// line, which is there once (the program reached Wifi). What a static constructor of Main's class prints is before the
    /// marker, as .NET runs it before Main (StaticArrays/Initializers' "static constructor").
    /// </summary>
    private static string ProgramOutput(QemuRun run)
    {
        var printed = Printed(run);
        var start = printed.IndexOf(Marker + "\r\n", StringComparison.Ordinal);
        Assert.True(start >= 0 && printed.IndexOf(Marker, start + 1, StringComparison.Ordinal) < 0,
            $"the marker '{Marker}' is not on UART0 once:\n{run}");
        return printed.Remove(start, Marker.Length + 2);
    }

    /// <summary>UART0's text from the app's entry on (ESP-IDF's start-up's and the program's), without ESP-IDF's log lines.</summary>
    private static string Printed(QemuRun run) => IdfLogLine.Replace(run.Text, "");

    /// <summary>
    /// An ESP-IDF log line (esp_log's "L (time) tag: text"), colours and all, with its line end, and the empty line after it
    /// of a text that ends with a line end of its own: in QEMU, the S3's start-up says "W (310) rtcinit: o_code calibration
    /// fail" and an empty line (ESP_HW_LOGW(TAG, "o_code calibration fail\n"), ESP-IDF's esp_hw_support rtc_init.c).
    /// </summary>
    private static readonly Regex IdfLogLine = new(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) [^\n]*\n(\r?\n)?", RegexOptions.Multiline);
}
