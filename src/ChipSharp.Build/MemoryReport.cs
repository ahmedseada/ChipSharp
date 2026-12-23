using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Frontend;
using ChipSharp.Image.Uf2;
using ChipSharp.Targets;
using ChipSharp.Toolchain.EspIdf;
using ChipSharp.Toolchain.Padauk;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Build;

/// <summary>How much of one memory region of the target a program takes.</summary>
/// <param name="Region">The region's name in the target file, e.g. "flash".</param>
/// <param name="Used">The bytes the program takes, from the start of the region.</param>
/// <param name="Size">The region's size.</param>
public sealed record RegionUse(string Region, ulong Used, ulong Size)
{
    /// <summary>
    /// The bytes one word of the region takes, when it is counted in words: 2 for a Padauk chip's program memory, whose
    /// 14-bit words take two bytes of the .ihx each ("program 812 words of 2048 words"); 1, in bytes, elsewhere.
    /// </summary>
    public ulong WordSize { get; init; } = 1;

    /// <summary>
    /// True for a region of the heap the board may not have (a PSRAM some of its modules carry, <see cref="IOptionalHeapRuntime"/>):
    /// the heap takes it, up to <see cref="Used"/>, only when it answers at the start.
    /// </summary>
    public bool Optional { get; init; }
}

/// <summary>
/// How big a built program is, as <c>chipsharp build</c> reports it (<see cref="Text"/>). For a chip it is read from the
/// linked .elf: the flash the program takes (its code, constants and the starting values of its variables: the bytes it
/// loads into the region "link.code" names) and the RAM (its variables, in the region "link.data" names, at the .elf's
/// addresses less "link.dataOffset": an AVR's .elf has RAM at 0x800000 and up), the heap the
/// linker script keeps after them (<see cref="Heap"/>, the target's "heap" capability) and the stack "link.stack" keeps
/// at the end of the RAM. For a program SDCC linked (an .ihx) it is read from SDCC's map next to it
/// (<see cref="SdccMap"/>): a Padauk chip's program memory in words. For a PC it is the size of the program's file.
/// </summary>
/// <param name="FileName">The linked program's file name, e.g. Blink.elf or Square.exe.</param>
/// <param name="FileSize">The size of that file.</param>
/// <param name="Code">The flash the program takes; null for a PC.</param>
/// <param name="Data">The RAM its variables take; null for a PC.</param>
/// <param name="Stack">The RAM kept for the stack, after the variables.</param>
public sealed record MemoryReport(string FileName, ulong FileSize, RegionUse? Code, RegionUse? Data, ulong Stack)
{
    /// <summary>The RAM the linked program keeps for the heap, between its variables and the stack; 0 for none (and on a PC).</summary>
    public ulong Heap { get; init; }

    /// <summary>
    /// The region the heap is in when it is a RAM of its own ("link.heap": the STM32H743's AXI SRAM, its variables and stack
    /// in the DTCM), and that region's size; null when the heap is between the variables and the stack.
    /// </summary>
    public RegionUse? HeapRegion { get; init; }

    /// <summary>
    /// The heap's other regions, when "link.heap" lists several (the STM32H743's SRAM1-SRAM3 and SRAM4 after its AXI SRAM):
    /// the bytes of the heap in each (all of it) and its size; empty for a heap in one region.
    /// </summary>
    public IReadOnlyList<RegionUse> MoreHeap { get; init; } = [];

    /// <summary>
    /// For a program too big for the SRAM of an ESP32 chip, which runs its code from the flash through the cache
    /// (CodeInFlashRuntime): its code and its constants there, each with its window's size ("link.flash.code",
    /// "link.flash.constants"); empty for every other program.
    /// </summary>
    public IReadOnlyList<RegionUse> Flash { get; init; } = [];

    /// <summary>For a program the VM runs (engine "interpreter"): what of it is the VM and what the bytecode; else null.</summary>
    public InterpreterSizes? Interpreter { get; init; }

    /// <summary>
    /// For a program built as an ESP-IDF app (src/ChipSharp.Abstractions/EspIdfBuild.cs): the app against its partition, the
    /// flash and the internal RAM it takes, from ESP-IDF's size tool; else null.
    /// </summary>
    public EspIdfSizes? EspIdf { get; init; }

    /// <summary>
    /// For an ESP-IDF app on a board whose "espIdf" block names a PSRAM (the S3 N16R8's, the ESP32-CAM's: Wi-Fi wave 2,
    /// piece E3): the managed heap is a block of the PSRAM, up to <see cref="Heap"/> bytes, not in the internal RAM.
    /// </summary>
    public bool HeapInPsram { get; init; }

    /// <summary>
    /// For a program that keeps buffers on the stack in inline arrays (a collection expression as a span, a params span's
    /// arguments, ChipSharp.Hardware's Bytes16, a struct marked [InlineArray]): the most bytes its buffers take at one
    /// time, stackallocs included (<see cref="StackBuffers"/>); null for every other program, reported as before.
    /// </summary>
    public StackBufferUse? StackBuffers { get; init; }

    /// <summary>
    /// "ESP-IDF app 777.9 KB of its 1536 KB partition (50.6%): ..., internal RAM 137.8 KB of 349.8 KB (39.4%) (the program's
    /// stack of 16 KB in it), the managed heap in the PSRAM (up to 8192 KB)" for an ESP-IDF app whose heap is in a PSRAM;
    /// "flash 6.2 KB of 2048 KB (0.3%), RAM 1.1 KB + heap 224 KB of 264 KB (stack 8 KB reserved)" for a chip (without
    /// "+ heap" when it has none); with the heap in a RAM of its own, "flash 6.2 KB of 2048 KB (0.3%), dtcm 1.1 KB of 128 KB
    /// (stack 16 KB reserved), heap 512 KB in axisram (512 KB)"; with the heap in several regions, the first as above,
    /// then each of the others and the whole: "..., heap 512 KB in axisram (512 KB) + 288 KB in sram123 + 64 KB in sram4:
    /// 864 KB in all"; "program 89 words of 2048 words (4.3%), RAM 14 bytes of 128 bytes (stack 16 bytes reserved)" for a
    /// Padauk chip; "Square.exe: 5.5 KB" for a PC. A program with buffers on the stack in inline arrays ends with what
    /// they take: "...; stack buffers up to 52 bytes (24 in Program.Main)".
    /// </summary>
    public string Text => (EspIdf is { } espIdf
        ? espIdf.Text + (HeapInPsram && Heap > 0
            ? $" (the program's stack of {MemorySize.Text(Stack)} in it), the managed heap in the PSRAM (up to {MemorySize.Text(Heap)})"
            : (Heap > 0 ? $" (the managed heap's {MemorySize.Text(Heap)} and " : " (") +
                $"the program's stack of {MemorySize.Text(Stack)} in it)")
        : Sizes + MoreHeapText + FlashText + (Interpreter is null ? "" : $"; {Interpreter.Text}")) + StackBufferText;

    /// <summary>
    /// "; stack buffers up to 52 bytes (24 bytes in Program.Main)", and ", more than the 512 bytes of stack reserved" when
    /// they are; "; stack buffers 24 bytes in Program.Walk each time it calls itself again: no bound" when a function with
    /// buffers recurses; "" for a program without buffers in inline arrays.
    /// </summary>
    private string StackBufferText => StackBuffers switch
    {
        null => "",
        { Recursive: { } recursive, RecursiveBytes: var bytes } =>
            $"; stack buffers {MemorySize.Text((ulong)bytes)} in {recursive} each time it calls itself again: no bound",
        var buffers => $"; stack buffers up to {MemorySize.Text((ulong)buffers.Most)} " +
            $"({MemorySize.Text((ulong)buffers.LargestBytes)} in {buffers.Largest})" +
            (Stack > 0 && (ulong)buffers.Most > Stack ? $", more than the {MemorySize.Text(Stack)} of stack reserved" : ""),
    };

    /// <summary>"; code in flash 1.2 MB of 3264 KB, constants in flash 300 KB of 4096 KB" for a program that runs its code from the flash; "" otherwise.</summary>
    private string FlashText => Flash.Count == 0
        ? ""
        : "; " + string.Join(", ", Flash.Select((use, i) => $"{(i == 0 ? "code" : "constants")} in flash {MemorySize.Text(use.Used)} of {MemorySize.Text(use.Size)}"));

    /// <summary>The heap's bytes in all its regions (a region the board may not have, <see cref="RegionUse.Optional"/>, left out).</summary>
    public ulong HeapInAll => Heap + MoreHeap.Where(more => !more.Optional).Aggregate(0UL, (sum, more) => sum + more.Used);

    /// <summary>
    /// " + 288 KB in sram123 + 64 KB in sram4: 864 KB in all" for a heap in several regions; a region the board may not have
    /// after the whole: "...: 309 KB in all, and up to 16384 KB in psram when it answers"; "" otherwise.
    /// </summary>
    private string MoreHeapText => Heap == 0 || MoreHeap.Count == 0
        ? ""
        : (HeapRegion is null ? $", heap {MemorySize.Text(Heap)} in {MemorySize.RegionName(Data!.Region)}" : "") +
            string.Concat(MoreHeap.Where(more => !more.Optional)
                .Select(more => $" + {MemorySize.Text(more.Used)} in {MemorySize.RegionName(more.Region)}")) +
            $": {MemorySize.Text(HeapInAll)} in all" +
            string.Concat(MoreHeap.Where(more => more.Optional)
                .Select(more => $", and up to {MemorySize.Text(more.Used)} in {MemorySize.RegionName(more.Region)} when it answers"));

    private string Sizes => Code is null || Data is null
        ? $"{FileName}: {MemorySize.Text(FileSize)}"
        : Code.Region == Data.Region
            ? SharedRegionText(Code, Data)
            : string.Create(CultureInfo.InvariantCulture,
            $"{Of(Code)} ({100.0 * Code.Used / Code.Size:0.0}%), {MemorySize.RegionName(Data.Region)} " +
            $"{MemorySize.Text(Data.Used)}{(Heap > 0 && HeapRegion is null ? $" + heap {MemorySize.Text(Heap)}" : "")} of " +
            $"{MemorySize.Text(Data.Size)}") +
          (Stack > 0 ? $" (stack {MemorySize.Text(Stack)} reserved)" : "") +
          (Heap > 0 && HeapRegion is { } heapRegion
            ? $", heap {MemorySize.Text(Heap)} in {MemorySize.RegionName(heapRegion.Region)} ({MemorySize.Text(heapRegion.Size)})"
            : "");

    /// <summary>
    /// "SRAM 5.2 KB of 369.4 KB (1.4%) (stack 16 KB reserved)": a chip whose code and variables share one region (the
    /// ESP32-C5's SRAM, loaded as the image and run in place), the code first, then the variables.
    /// </summary>
    private string SharedRegionText(RegionUse code, RegionUse data) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{MemorySize.RegionName(code.Region).ToUpperInvariant()} {MemorySize.Text(Math.Max(code.Used, data.Used))}" +
            $"{(Heap > 0 ? $" + heap {MemorySize.Text(Heap)}" : "")} of {MemorySize.Text(code.Size)} " +
            $"({100.0 * Math.Max(code.Used, data.Used) / code.Size:0.0}%)") +
        (Stack > 0 ? $" (stack {MemorySize.Text(Stack)} reserved)" : "");

    public override string ToString() => Text;

    /// <summary>
    /// The report for <paramref name="binary"/>, linked for <paramref name="target"/>: from SDCC's map when SDCC linked
    /// it (an .ihx with a .map), from its .elf when the target's "link.code" and "link.data" name memory regions of it (a
    /// chip), else from the size of its file.
    /// </summary>
    /// <param name="binary">The linked program.</param>
    /// <param name="target">The target it was linked for.</param>
    /// <param name="optionalRegion">
    /// The place in "link.heap" (1 or more) of a region of the heap the board may not have (<see cref="IOptionalHeapRuntime"/>);
    /// null for none.
    /// </param>
    /// <exception cref="ChipSharpException">The program cannot be read, or the target's "link.stack" is not a size.</exception>
    public static MemoryReport Read(LinkedBinary binary, TargetDescription target, int? optionalRegion = null)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);

        var fileName = Path.GetFileName(binary.Path);
        ulong fileSize;
        try
        {
            fileSize = (ulong)new FileInfo(binary.Path).Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot read the program '{binary.Path}': {e.Message}", e);
        }

        if (EspIdfBuild.IsOn(target))
        {
            // an ESP-IDF app: ESP-IDF's layout, read by its size tool (the glue's heap and stack are static blocks)
            return new MemoryReport(fileName, fileSize, null, null, Size(target, "espIdf.stack"))
            {
                Heap = target.HeapSize ?? 0,
                HeapInPsram = target.Setting("espIdf.psram") is not null,
                EspIdf = EspIdfSizes.Read(binary.Path, target),
            };
        }

        if (PadaukMemoryUse.MapOf(binary) is not null)
        {
            // ChipSharp's own Padauk toolchain: its map beside the .ihx (the stack: the build's bound)
            var own = PadaukMemoryUse.Read(binary);
            return new MemoryReport(fileName, fileSize,
                new RegionUse(own.CodeRegion, own.CodeUsed, own.CodeSize) { WordSize = own.CodeWordSize },
                new RegionUse(own.DataRegion, own.DataUsed, own.DataSize), own.Stack);
        }

        if (SdccMemoryUse.MapOf(binary) is not null)
        {
            var use = SdccMemoryUse.Read(binary, target);
            return new MemoryReport(fileName, fileSize,
                new RegionUse(use.Code.Name, use.CodeUsed, use.Code.Region.Size) { WordSize = use.CodeWordSize },
                new RegionUse(use.Data.Name, use.DataUsed, use.Data.Region.Size), use.Stack);
        }

        if (Region(target, "link.code") is not { } code || Region(target, "link.data") is not { } data)
        {
            return new MemoryReport(fileName, fileSize, null, null, 0);
        }

        var elf = ElfFile.Read(binary.Path);
        var offset = Size(target, "link.dataOffset");
        var loaded = elf.Segments.Where(segment => segment.Data.Length > 0 && Contains(code.Region, segment.PhysicalAddress))
            .Select(segment => (ulong)segment.PhysicalAddress + (ulong)segment.Data.Length);
        // the variables' segments, at their data addresses: an AVR's .elf has them at 0x800000 and up (link.dataOffset)
        var variables = elf.Segments
            .Where(segment => segment.MemorySize > 0 && segment.VirtualAddress >= offset
                && Contains(data.Region, segment.VirtualAddress - offset))
            .Select(segment => segment.VirtualAddress - offset + segment.MemorySize);
        return new MemoryReport(fileName, fileSize,
            new RegionUse(code.Name, Used(loaded, code.Region), code.Region.Size),
            new RegionUse(data.Name, Used(variables, data.Region), data.Region.Size),
            Size(target, "link.stack"))
        {
            Heap = elf.Symbols.TryGetValue("__chipsharp_heap_start", out var heapStart)
                && elf.Symbols.TryGetValue("__chipsharp_heap_end", out var heapEnd) && heapEnd > heapStart
                    ? heapEnd - heapStart
                    : 0,
            // the heap in a RAM of its own (link.heap, or its list's first), not the data region
            HeapRegion = HeapRegions(target).Take(1).Select(heap => ((string Name, MemoryRegion Region)?)heap).FirstOrDefault() is { } heap
                && heap.Name != data.Name
                ? new RegionUse(heap.Name, 0, heap.Region.Size)
                : null,
            // and its other regions, whole: as the linker script gives them to the runtime (__chipsharp_heap1_start, ...)
            MoreHeap = [.. HeapRegions(target).Skip(1).Select((more, i) =>
                elf.Symbols.TryGetValue($"__chipsharp_heap{i + 1}_start", out var start)
                    && elf.Symbols.TryGetValue($"__chipsharp_heap{i + 1}_end", out var end) && end > start
                    ? new RegionUse(more.Name, end - start, more.Region.Size) { Optional = optionalRegion == i + 1 }
                    : null)
                .OfType<RegionUse>()],
            Flash = CodeInFlashRuntime.IsOn(target) ? [.. FlashUse(target, elf.Symbols)] : [],
        };
    }

    /// <summary>
    /// The program's code and constants in the flash (a program that runs its code from there): their bytes, from the
    /// linker script's symbols (__chipsharp_flash_code_start and _end, ..._constants_...), and the windows' sizes.
    /// </summary>
    private static IEnumerable<RegionUse> FlashUse(TargetDescription target, IReadOnlyDictionary<string, uint> symbols)
    {
        foreach (var (key, what) in new[] { ("link.flash.code", "code"), ("link.flash.constants", "constants") })
        {
            var size = Region(target, key) is { } window ? window.Region.Size : 0;
            var used = symbols.TryGetValue($"__chipsharp_flash_{what}_start", out var start)
                && symbols.TryGetValue($"__chipsharp_flash_{what}_end", out var end) && end > start
                    ? end - start
                    : 0u;
            yield return new RegionUse(Region(target, key)?.Name ?? what, used, size);
        }
    }

    /// <summary>The memory regions "link.heap" names, in its order (see <see cref="TargetDescription.HeapRegions"/>).</summary>
    private static IEnumerable<(string Name, MemoryRegion Region)> HeapRegions(TargetDescription target) =>
        target.HeapRegions.Where(target.Memory.ContainsKey).Select(name => (name, target.Memory[name]));

    /// <summary>"flash 6.2 KB of 2048 KB", "RAM 8 bytes of 264 KB", "program 812 words of 2048 words".</summary>
    private static string Of(RegionUse use) =>
        $"{MemorySize.RegionName(use.Region)} {MemorySize.Text(use.Used, use.WordSize)} of {MemorySize.Text(use.Size, use.WordSize)}";

    /// <summary>The memory region the target's setting (e.g. "link.code") names, or null.</summary>
    private static (string Name, MemoryRegion Region)? Region(TargetDescription target, string setting) =>
        target.Setting(setting) is { } name && target.Memory.TryGetValue(name, out var region) ? (name, region) : null;

    private static bool Contains(MemoryRegion region, ulong address) => address >= region.Origin && address < region.End;

    /// <summary>How far into <paramref name="region"/> the furthest of the <paramref name="ends"/> reaches; 0 for none.</summary>
    private static ulong Used(IEnumerable<ulong> ends, MemoryRegion region) =>
        ends.Select(end => end - region.Origin).DefaultIfEmpty(0UL).Max();

    /// <summary>A size or address the target's "link" settings give, e.g. "link.stack"; 0 when not given.</summary>
    private static ulong Size(TargetDescription target, string setting)
    {
        var text = target.Setting(setting);
        try
        {
            return text is null ? 0 : SizeParser.Parse(text);
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            throw new ChipSharpException($"Target '{target.Name}': '{setting}' is \"{text}\"; write it like 8K, 256 or 0x800000.", e);
        }
    }
}

/// <summary>
/// The part of a program the VM runs (engine "interpreter") that is the VM (src/ChipSharp.Runtime.Vm and its glue: its
/// functions and tables, all named chipsharp_vm_...) and the part that is the program's bytecode (chipsharp_bytecode_...),
/// as <c>chipsharp build</c> reports them after the program's size: "VM 6.1 KB (RAM 2.1 KB), bytecode 412 bytes".
/// </summary>
/// <param name="Vm">The VM's bytes in flash (code and constants), from the linker's map (ld.lld's or SDCC's); null when the toolchain writes none (a PC).</param>
/// <param name="Bytecode">The bytes of the bytecode image.</param>
public sealed record InterpreterSizes(ulong? Vm, ulong Bytecode)
{
    /// <summary>The prefix of every symbol of the VM (functions and tables); the bytecode's are chipsharp_bytecode_...</summary>
    public const string VmPrefix = "chipsharp_vm_";

    /// <summary>The VM's RAM (its stacks, the statics and constants it keeps for the program), from ld.lld's map; null when not known.</summary>
    public ulong? VmRam { get; init; }

    /// <summary>"VM 6.1 KB (RAM 2.1 KB), bytecode 412 bytes"; "bytecode 412 bytes" when the VM's size is not known.</summary>
    public string Text => (Vm is { } vm ? $"VM {MemorySize.Text(vm)}{(VmRam is { } ram ? $" (RAM {MemorySize.Text(ram)})" : "")}, " : "") +
        $"bytecode {MemorySize.Text(Bytecode)}";

    /// <summary>The sizes for <paramref name="binary"/>: the VM's from the map beside it (&lt;name&gt;.map), when there is one.</summary>
    public static InterpreterSizes Read(LinkedBinary binary, int bytecode)
    {
        ArgumentNullException.ThrowIfNull(binary);
        var map = Path.ChangeExtension(binary.Path, ".map");
        ulong? vm = null;
        ulong? ram = null;
        try
        {
            if (SdccMemoryUse.MapOf(binary) is { } sdcc)
            {
                vm = (ulong)SdccMap.Read(sdcc).Functions
                    .Where(f => f.Name.TrimStart('_').StartsWith(VmPrefix, StringComparison.Ordinal))
                    .Sum(f => (long)f.Size);
            }
            else if (File.Exists(map))
            {
                (vm, ram) = VmSections(File.ReadAllText(map));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ChipSharpException)
        {
            vm = null; // the sizes are a report: a map that cannot be read leaves the VM's out
        }

        return new InterpreterSizes(vm, (ulong)bytecode) { VmRam = ram };
    }

    /// <summary>
    /// The bytes of the VM's input sections in an ld.lld map (each function and table has its own, as the chips' clang
    /// flags have -ffunction-sections and -fdata-sections: .text.chipsharp_vm_run, .rodata.chipsharp_vm_...): those in
    /// flash (code and constants), and those in RAM (.data, .bss, and an AVR's .chipsharp_vm_stack, the VM's stack, which
    /// its linker script puts last).
    /// </summary>
    public static (ulong Flash, ulong Ram) VmSections(string mapText)
    {
        ArgumentNullException.ThrowIfNull(mapText);
        ulong flash = 0;
        ulong ram = 0;
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(mapText,
            @"^ *[0-9a-f]+ +[0-9a-f]+ +(?<size>[0-9a-f]+) +\d+ +\S.*:\(\.(?:(?<kind>text|rodata|srodata|progmem\.data|data|bss|sdata|sbss)\.(?<name>[^)\s]+)|(?<name>chipsharp_vm_stack))\)\r?$",
            System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            if (!match.Groups["name"].Value.StartsWith(VmPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var size = ulong.Parse(match.Groups["size"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (match.Groups["kind"].Value is "text" or "rodata" or "srodata" or "progmem.data")
            {
                flash += size;
            }
            else
            {
                ram += size;
            }
        }

        return (flash, ram);
    }
}
