using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The samples and the test corpora (<see cref="ConformancePrograms"/>) for the ESP32 and the ESP32-S3, up to the linked
/// .elf: every program that makes no object compiles with the llvm code generator for xtensa, and links with the xtensa
/// runtime and the chip's (and the tests' console, <see cref="XtensaBuild.ConsoleSink"/>) into IRAM and DRAM, with code
/// alone in IRAM (its bus takes no byte loads: a constant there would stop the program); one that makes objects is
/// refused, as the targets have no heap yet, with the whole-program pass saying so place by place, and links with the
/// heap of <see cref="XtensaBuild.Heap"/> (the shared allocator and collector, the scan that spills the register
/// windows). The backend conformance suite runs them in chipsim's esp32 and esp32s3 against .NET
/// (<see cref="BackendConformanceTests"/>), a slice of them in QEMU too (<see cref="XtensaQemuCorpusTests"/>).
/// </summary>
public sealed class XtensaProgramTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>ELF's SHF_EXECINSTR: a section of instructions.</summary>
    private const uint ExecutableFlag = 0x4;

    public static TheoryData<string> ProgramNames => [.. ConformancePrograms.All.Select(program => program.Name)];

    [XtensaTheory]
    [MemberData(nameof(ProgramNames))]
    public void Each_program_links_for_both_chips_with_code_alone_in_IRAM_those_with_objects_with_the_heap(string name)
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
                target = XtensaBuild.WithConsole(board, XtensaBuild.Heap(board));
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
            Assert.All(elf.Sections.Where(s => s.IsAllocated && s.Address >= iram.Origin && s.Address < iram.End), section =>
                Assert.True((section.Flags & ExecutableFlag) != 0, $"{board}: {section.Name} is in IRAM and is not code"));
            Assert.Contains("chipsharp_entry", elf.Symbols.Keys);
        }
    }
}
