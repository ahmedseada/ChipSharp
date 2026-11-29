using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The samples and the test corpora (<see cref="ConformancePrograms"/>) for the ESP32 and the ESP32-S3, up to the linked
/// .elf: every program that makes no object compiles with the llvm code generator for xtensa, and links with the xtensa
/// runtime and the chip's (and the tests' console, <see cref="XtensaBuild.ConsoleSink"/>) into IRAM and DRAM; one that
/// makes objects is refused, as the chips have no heap yet, with the whole-program pass saying so place by place, and
/// links with a heap of 96 KB given (the shared allocator and collector, the scan that spills the register windows):
/// what the runtime of wave 1 builds on. They run once the chips' simulators and runtimes come (the milestone's wave 1).
/// </summary>
public sealed class XtensaProgramTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    public static TheoryData<string> ProgramNames => [.. ConformancePrograms.All.Select(program => program.Name)];

    [XtensaTheory]
    [MemberData(nameof(ProgramNames))]
    public void Each_program_links_for_both_chips_those_with_objects_with_a_heap_given(string name)
    {
        var file = name.Replace('/', '_');
        var assembly = CSharpCompiler.Compile(ConformancePrograms.Source(name), file);
        foreach (var board in XtensaBuild.Boards)
        {
            var target = XtensaBuild.WithConsole(board);
            var check = XtensaBuild.Check(assembly, file, target);
            if (!check.IsSupported)
            {
                Assert.All(check.Groups, group => Assert.Matches($"needs? a heap, and the target '{board}' " +
                    @"\([0-9.]+ KB RAM\) has no heap", group.Line));
                target = XtensaBuild.WithConsole(board, "96K");
            }

            var program = XtensaBuild.Build(assembly, file, Path.Combine(_scratch, board), target);

            var elf = program.File;
            Assert.Equal(elf.Symbols["chipsharp_reset"], elf.Entry);
            var (iram, dram) = (target.Memory["iram"], target.Memory["dram"]);
            Assert.All(elf.Segments.Where(s => s.Data.Length > 0), segment =>
            {
                var (start, end) = (segment.PhysicalAddress, segment.PhysicalAddress + (ulong)segment.Data.Length);
                Assert.True(start >= iram.Origin && end <= iram.End || start >= dram.Origin && end <= dram.End,
                    $"{board}: a segment at 0x{start:x} to 0x{end:x}");
            });
            Assert.Contains("chipsharp_entry", elf.Symbols.Keys);
        }
    }
}
