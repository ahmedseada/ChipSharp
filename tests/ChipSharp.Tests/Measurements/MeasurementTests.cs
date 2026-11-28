using ChipSharp.Tests.Host;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// The measurement harness (<see cref="MeasureCommand"/>) works: it measures a program on every chip, an example on its
/// own, with native and an engine not built yet, and writes what the summary and the comparison need; its readers of maps
/// and objects, its profile and its comparison give the numbers they should. The full measurement is the command's,
/// not the suite's.
/// </summary>
public sealed class MeasurementTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [HostFact]
    public async Task The_command_measures_a_program_on_every_chip_and_an_example_on_its_own()
    {
        var programs = MeasureProgram.All.Where(p => p.Name is "samples/Square" or "examples/ch32v003-blink").ToList();
        IReadOnlyList<IMeasureEngine> engines = [MeasureEngines.Get("native"), MeasureEngines.Get("interpreter")];
        var rows = await MeasureCommand.MeasureAsync(programs, MeasureChip.All, engines, Path.Combine(_scratch, "work"), jobs: 7,
            keep: false, log: null);

        Assert.Equal((MeasureChip.All.Count + 1) * 2, rows.Count);
        Assert.All(rows.Where(r => r.Engine == "interpreter"), r => Assert.Equal(Measurement.NotAvailable, r.Status));
        foreach (var chip in MeasureChip.All)
        {
            var square = rows.Single(r => r.Program == "samples/Square" && r.Chip == chip.Name && r.Engine == "native");
            if (chip.Missing is not null)
            {
                Assert.Equal(Measurement.NoTool, square.Status);
                continue;
            }

            Assert.True(square.Status == Measurement.Ok, $"{chip}: {square.Status} {square.Reason}");
            Assert.Equal("yes", square.MatchesDotnet);
            Assert.Equal(Measurement.Compute, square.RunClass);
            Assert.True(square.Flash > 0 && square.Fits, chip.Name);
            if (chip.IsHost)
            {
                Assert.True(square.WallMicroseconds > 0);
                continue;
            }

            // the parts add up to the whole; the program's own is small beside the runtime; its run printed, and computed
            Assert.Equal(square.Flash, square.FlashCode + square.FlashConstants + square.FlashData + square.FlashRuntime + square.FlashOther);
            Assert.True(square.FlashCode > 0 && square.FlashCode < square.FlashRuntime, $"{chip}: {square.FlashCode} {square.FlashRuntime}");
            Assert.InRange(square.FlashOther, 0, 64);
            Assert.True(square.StartupCycles > 0 && square.ComputeCycles > 0 && square.IoCycles > 0, chip.Name);
            Assert.Equal(square.WindowCycles, square.ComputeCycles + square.IoCycles + square.DelayCycles);
            Assert.Equal(0, square.DelayCycles);
            Assert.InRange(square.StackPeak, 8, square.RamSize / 2);
            Assert.Contains(square.TopFunctions, f => f.Program);
        }

        // every chip printed the same, and the example ran its window, timed, mostly waiting
        Assert.Single(rows.Where(r => r.Program == "samples/Square" && r.Status == Measurement.Ok).Select(r => r.OutputHash).Distinct());
        var blink = rows.Single(r => r.Program == "examples/ch32v003-blink" && r.Engine == "native");
        Assert.Equal((Measurement.Ok, Measurement.Timed, false), (blink.Status, blink.RunClass, blink.Ended));
        Assert.InRange(blink.WindowMs, MeasureProgram.ExampleMilliseconds - 10, MeasureProgram.ExampleMilliseconds);
        Assert.True(blink.SleptMs > blink.WindowMs / 2, $"slept {blink.SleptMs} of {blink.WindowMs} ms");

        var folder = Path.Combine(_scratch, "out");
        MeasureCommand.Write(rows, folder);
        var read = Measurement.ReadCsv(File.ReadAllText(Path.Combine(folder, "measurements.csv")));
        Assert.Equal(rows.Select(r => r.ToCsv()), read.Select(r => r.ToCsv()));
        var summary = File.ReadAllText(Path.Combine(folder, "summary.md"));
        Assert.Contains("## Per chip: native", summary, StringComparison.Ordinal);
        Assert.Contains("## Interpreter against native", summary, StringComparison.Ordinal);
        Assert.Contains("Not available: the interpreter engine is not built yet", summary, StringComparison.Ordinal);
        Assert.Contains("samples/Square,ch32v003,native,", File.ReadAllText(Path.Combine(folder, "methods.csv")), StringComparison.Ordinal);
    }

    [Fact]
    public void Ld_lld_s_map_splits_the_program_s_object_from_the_runtime_s()
    {
        const string map = """
                 VMA      LMA     Size Align Out     In      Symbol
             8000000  8000000       9c     4 .ch32v003_vectors
             8000000  8000000       9c     4         C:\cache\aa.o:(.ch32v003_vectors)
             80000dc  80000dc      60c     4 .text
             80000dc  80000dc       12     2         C:\cache\bb.o:(.text.chipsharp_entry)
             80000dc  80000dc       12     1                 chipsharp_entry
             80000f0  80000f0       40     2         C:\cache\bb.o:(.text.Program_Main)
             8000130  8000130       28     4         C:\cache\cc.o:(.text.chipsharp_reset)
             8000160  8000160       10     4 .rodata
             8000160  8000160        8     4         C:\cache\bb.o:(.rodata.Program_Table)
             8000168  8000168        8     4         C:\cache\cc.o:(.rodata..Lswitch.table)
            20000000  8000170        4     4 .data
            20000000  8000170        4     4         C:\cache\bb.o:(.sdata.Program_Count)
            20000004 20000004       10     4 .bss
            20000004 20000004       10     4         C:\cache\cc.o:(.bss.chipsharp_exit_code)
                   0        0       28     1 .comment
                   0        0       28     1         <internal>:(.comment)
            """;
        var pieces = LinkedProgram.LldPieces(map);

        Assert.Equal(
        [
            new LinkedPiece(".ch32v003_vectors", PieceOrigin.Runtime, PieceKind.Code, 0x9c),
            new LinkedPiece(".text.chipsharp_entry", PieceOrigin.Program, PieceKind.Code, 0x12),
            new LinkedPiece(".text.Program_Main", PieceOrigin.Program, PieceKind.Code, 0x40),
            new LinkedPiece(".text.chipsharp_reset", PieceOrigin.Runtime, PieceKind.Code, 0x28),
            new LinkedPiece(".rodata.Program_Table", PieceOrigin.Program, PieceKind.Constants, 8),
            new LinkedPiece(".rodata..Lswitch.table", PieceOrigin.Runtime, PieceKind.Constants, 8),
            new LinkedPiece(".sdata.Program_Count", PieceOrigin.Program, PieceKind.Data, 4),
            new LinkedPiece(".bss.chipsharp_exit_code", PieceOrigin.Runtime, PieceKind.Bss, 0x10),
        ], pieces);

        // native counts the program's pieces as its own; an interpreter's VM and bytecode are known by their names
        var native = new NativeEngine();
        Assert.Equal([FlashPart.Runtime, FlashPart.Code, FlashPart.Code, FlashPart.Runtime, FlashPart.Constants,
            FlashPart.Runtime, FlashPart.Data, FlashPart.Runtime], pieces.Select(native.Part));
        var interpreter = new InterpreterEngine();
        Assert.Equal(FlashPart.Vm, interpreter.Part(new LinkedPiece(".text.chipsharp_vm_run", PieceOrigin.Runtime, PieceKind.Code, 1)));
        Assert.Equal(FlashPart.Bytecode,
            interpreter.Part(new LinkedPiece(".rodata.chipsharp_bytecode", PieceOrigin.Program, PieceKind.Constants, 1)));
        Assert.Equal(["Program_Main", "chipsharp_entry", "quoted.name"],
            LinkedProgram.DefinedFunctions("""
                declare void @ChipSharp_Runtime_WriteLineInt32(i32) nounwind
                define internal void @Program_Main() nounwind {
                define i32 @chipsharp_entry() nounwind {
                define internal fastcc void @"quoted.name"(i32 %p) {
                """).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void An_SDCC_program_is_split_by_its_objects_areas_and_its_code_is_one_function()
    {
        const string map = """
            Area                                    Addr        Size        Decimal Bytes (Attributes)
            --------------------------------        ----        ----        ------- ----- ------------
            DATA                                00000001    0000000F =          15. bytes (REL,CON)

                     Value  Global                             Global Defined In Module
                     -----  --------------------------------   ------------------------
                 00000001  _chipsharp_exit_code               stm8_startup
            CONST                               0000807D    00000004 =           4. bytes (REL,CON)

            CODE                                00008081    00000279 =         633. bytes (REL,CON)

                     Value  Global                             Global Defined In Module
                     -----  --------------------------------   ------------------------
                 00008081  _main                              stm8_startup
                 000080B0  _chipsharp_entry                   Blink
                 000080B7  _chipsharp_chip_init               stm8s103f3_runtime_core
                 000081F3  _chipsharp_delay_wait              stm8s103f3_delays_wait
            CODE                                00008081    00000279 =         633. bytes (REL,CON)

            Files Linked                              [ module(s) ]

            stm8_startup.c.rel                        [ stm8_startup ]
            Blink.c.rel                               [ Blink ]


            Libraries Linked                          [ object file ]

            ./Blink.lib                               [ stm8s103f3_runtime_core.c.rel ]
            ./Blink.lib                               [ stm8s103f3_runtime_handlers.c.re ]
            C:\Program Files\SDCC\bin\..\lib\stm8/stm8.lib
                                                      [ _divulong.rel ]

            User Base Address Definitions
            """;
        var objects = new Dictionary<string, string>
        {
            ["Blink.c.rel"] = """
                XL3
                H B areas 5 global symbols
                M Blink
                A _CODE size 0 flags 0 addr 0
                A DATA size 2 flags 0 addr 0
                A CONST size 4 flags 0 addr 0
                A CODE size 25 flags 0 addr 0
                S _chipsharp_entry Def00001E
                """,
            ["stm8_startup.c.rel"] = "XL3\nM stm8_startup\nA DATA size 4 flags 0 addr 0\nA CODE size 2F flags 0 addr 0\n",
            ["stm8s103f3_runtime_core.c.rel"] = "XL3\nM stm8s103f3_runtime_core\nA DATA size 8 flags 0 addr 0\nA CODE size 21 flags 0 addr 0\n",
            ["stm8s103f3_runtime_handlers.c.rel"] = "XL3\nM stm8s103f3_runtime_handlers\nA CODE size 10 flags 0 addr 0\n",
            ["stm8_not_linked.c.rel"] = "XL3\nM stm8_not_linked\nA CODE size 99 flags 0 addr 0\n",
        };
        var linked = LinkedProgram.FromSdcc(map, objects, new HashSet<string> { "Blink.c.rel" });

        // each object the linker took, by its areas (the map lists CODE again on its next page: it counts once), and the
        // rest, SDCC's library
        Assert.Equal(
        [
            new LinkedPiece("Blink.c/DATA", PieceOrigin.Program, PieceKind.Bss, 2),
            new LinkedPiece("stm8_startup.c/DATA", PieceOrigin.Runtime, PieceKind.Bss, 4),
            new LinkedPiece("stm8s103f3_runtime_core.c/DATA", PieceOrigin.Runtime, PieceKind.Bss, 8),
            new LinkedPiece("(SDCC's library)/DATA", PieceOrigin.Runtime, PieceKind.Bss, 1),
            new LinkedPiece("Blink.c/CONST", PieceOrigin.Program, PieceKind.Constants, 4),
            new LinkedPiece("Blink.c/CODE", PieceOrigin.Program, PieceKind.Code, 0x25),
            new LinkedPiece("stm8_startup.c/CODE", PieceOrigin.Runtime, PieceKind.Code, 0x2F),
            new LinkedPiece("stm8s103f3_runtime_core.c/CODE", PieceOrigin.Runtime, PieceKind.Code, 0x21),
            new LinkedPiece("stm8s103f3_runtime_handlers.c/CODE", PieceOrigin.Runtime, PieceKind.Code, 0x10),
            new LinkedPiece("(SDCC's library)/CODE", PieceOrigin.Runtime, PieceKind.Code, 633 - 0x25 - 0x2F - 0x21 - 0x10),
        ], linked.Pieces);
        Assert.Equal(FlashPart.Vm, new InterpreterEngine().Part(new LinkedPiece("chipsharp_vm.c/CODE", PieceOrigin.Runtime, PieceKind.Code, 1)));

        // the program's code starts where its chipsharp_entry is less its place in its object: 0x80B0 - 0x1E
        Assert.Equal(new MeasuredFunction(0x8092, 0x8092 + 0x25, "(program)", true), linked.FunctionAt(0x80B0));
        Assert.Equal(new MeasuredFunction(0x8081, 0x8092, "main", false), linked.FunctionAt(0x8085));
        Assert.Equal("chipsharp_chip_init", linked.FunctionAt(0x80B7)?.Name);
        Assert.Equal(0x80B0, linked.Symbols["chipsharp_entry"]);
    }

    [Fact]
    public void The_profile_counts_a_wait_with_what_it_calls_from_its_entry_to_its_return_and_leaves_out_the_start_up()
    {
        MeasuredFunction[] waits = [new(0x200, 0x220, "chipsharp_console_write", false), new(0x300, 0x310, "wait_until", false)];
        var profile = new CycleProfile(null, from: 0x100, address => address, waits);
        profile.Executed(0x50, 7, 0x1000);   // the start-up: before the window
        profile.Executed(0x100, 2, 0x1000);  // chipsharp_entry
        profile.Executed(0x104, 3, 0xFF0);
        profile.Executed(0x200, 1, 0xFF0);   // the console's wait: its entry
        profile.Executed(0x204, 1, 0xFE0);   // it saves what it needs
        profile.Executed(0x400, 10, 0xFE0);  // a function it calls (below its entry's stack pointer)
        profile.Executed(0x208, 4, 0xFE0);   // back in it
        profile.Executed(0x108, 2, 0xFF0);   // returned: outside it, the stack pointer back
        profile.Executed(0x300, 5, 0xFF0);   // a delay
        profile.Executed(0x10C, 1, 0xFF0);

        Assert.Equal((7, 29, 16, 5), (profile.StartupCycles, profile.WindowCycles, profile.IoCycles, profile.DelayCycles));
        Assert.Equal(0xFE0, profile.MinStackPointer);
        Assert.Equal(new Dictionary<long, long> { [0x100] = 2, [0x104] = 3, [0x108] = 2, [0x10C] = 1 }, profile.Cycles);
        Assert.Equal(WaitKind.Io, CycleProfile.WaitKindOf("send"));
        Assert.Equal(WaitKind.Delay, CycleProfile.WaitKindOf("ChipSharp_Runtime_DelayMillisec")); // SDCC's map cuts names
        Assert.Equal(WaitKind.None, CycleProfile.WaitKindOf("ChipSharp_Runtime_WriteLineInt32"));
        Assert.Equal("[[512,544,1],[768,784,2]]", CycleProfile.WaitsJson(waits));
    }

    [Fact]
    public void The_comparison_answers_the_break_even_what_newly_fits_the_slowdown_and_the_RAM_cost()
    {
        // the engine's flash: 3000 bytes more than native's, less 60% of the program's own native flash: smaller from 5000
        var rows = new List<Measurement>();
        foreach (var (name, own, ratio) in new[] { ("a", 1000L, 2.0), ("b", 4000L, 8.0), ("c", 9000L, 4.0) })
        {
            var native = Row(name, "native", Measurement.Ok) with
            {
                Flash = 2000 + own, FlashCode = own, FlashRuntime = 2000, FlashSize = 16384, RamStatic = 100, StackPeak = 200,
                ComputeCycles = 1000, ProgramCycles = 900, OutputHash = "same", Fits = true,
            };
            rows.Add(native);
            rows.Add(native with
            {
                Engine = "interpreter", Flash = native.Flash + 3000 - (long)(own * 0.6), FlashCode = 0, FlashVm = 3000,
                FlashBytecode = (long)(own * 0.4), RamStatic = 164, StackPeak = 300, ComputeCycles = (long)(1000 * ratio),
                ProgramCycles = (long)(900 * ratio),
            });
        }

        // too big natively (2000 + 18000 bytes of 16 KB), on the same line with the engine: 20000 + 3000 - 10800
        rows.Add(Row("big", "native", Measurement.TooBig) with { Flash = 20000, FlashCode = 18000, FlashRuntime = 2000, FlashSize = 16384 });
        rows.Add(Row("big", "interpreter", Measurement.Ok) with
        {
            Flash = 12200, FlashVm = 3000, FlashBytecode = 7200, FlashSize = 16384, Fits = true,
        });
        var pairs = EngineComparison.Pairs(rows, "interpreter").ToList();

        var breakEven = EngineComparison.BreakEven(pairs, "ch32v003")!;
        Assert.Equal((4, 3000.0, -0.6, 5000.0), (breakEven.Programs, Math.Round(breakEven.Intercept), Math.Round(breakEven.Slope, 3),
            Math.Round(breakEven.ProgramBytes!.Value)));
        Assert.Equal((3000.0, 0.4, 2), (breakEven.MedianVm, Math.Round(breakEven.MedianBytecodeRatio, 3), breakEven.Smaller));

        Assert.Equal([new EngineComparison.Fitting("ch32v003", "big", 20000, 12200, 16384, true)], EngineComparison.NewlyFitting(pairs));

        var slowdown = EngineComparison.Slowdowns(pairs, "ch32v003", Measurement.Compute, r => r.ComputeCycles)!;
        Assert.Equal((3, 2.0, 4.0, 8.0, 4.0), (slowdown.Count, slowdown.Min, slowdown.Median, slowdown.Max, Math.Round(slowdown.Geomean, 6)));
        Assert.Equal((3.0, 6.0), (slowdown.P25, slowdown.P75));

        var ram = EngineComparison.RamCosts(pairs, "ch32v003")!;
        Assert.Equal((3, 64.0, 64L, 100.0, 100L, 0), (ram.Programs, ram.MedianStatic, ram.MaxStatic, ram.MedianStack, ram.MaxStack, ram.NoLongerFit));

        var summary = MeasurementSummary.Write(rows, "test");
        Assert.Contains("| ch32v003 | 4 | 2.9 KB | -0.60 | 4.9 KB of native program | 2.9 KB | 0.40 | 2 |", summary, StringComparison.Ordinal);
        Assert.Contains("| ch32v003 | big | 19.5 KB | 11.9 KB | 16.0 KB | yes |", summary, StringComparison.Ordinal);
        Assert.Contains("| ch32v003 | compute | 3 | 4.00× | 2.00× | 3.00× | 4.00× | 6.00× | 8.00× |", summary, StringComparison.Ordinal);
        Assert.Contains("| ch32v003 | 3 | +64 B, +64 B | +100 B, +100 B | 0 |", summary, StringComparison.Ordinal);

        static Measurement Row(string program, string engine, string status) => new()
        {
            Program = program, Kind = "corpus", Chip = "ch32v003", Engine = engine, Status = status, ClockHz = 48_000_000,
            RunClass = status == Measurement.Ok ? Measurement.Compute : "",
        };
    }

    [Fact]
    public void The_CSV_keeps_commas_quotes_and_line_ends_of_a_reason()
    {
        var row = new Measurement
        {
            Program = "Structs/Copies", Kind = "corpus", Chip = "uno", Engine = "native", Status = Measurement.Unsupported,
            Reason = "a \"heap\", which, it has not\nreally", Flash = 12, WindowMs = 1.5, Fits = true,
        };

        Assert.Equal([row], Measurement.ReadCsv(Measurement.Header + "\n" + row.ToCsv() + "\n"));

        // what a build too big for even the bigger target says it needs
        Assert.Equal(97587, Measurer.NeededFlash("X does not fit in target 'uno': ... need 95.3 KB of flash, 63.8 KB more ..."));
        Assert.Equal(900, Measurer.NeededFlash("... need 900 bytes of flash, 388 bytes more ..."));
        Assert.Equal(0, Measurer.NeededFlash("sdcc failed"));
    }
}
