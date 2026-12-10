using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Targets;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// What the target file says about building a program for a chip (no operating system): the triple, "cpu" and (AVR)
/// "mmcu", (RISC-V) "march" and "mabi", "clang.flags", Zig's name of the target ("zig.target", for the toolchain "zig"),
/// and the "link" settings: the entry point, which memory region holds the code ("link.code") and which the variables and
/// the stack ("link.data": the same region on a chip that runs from RAM, as the ESP32-C5 does), how much RAM the stack
/// needs ("link.stack") and the margin of its checks ("link.stackMargin"), the vector table's alignment ("link.vectorAlign"),
/// sections that must come first in the code region ("link.head"), more linker arguments ("link.flags") and what the
/// .elf adds to the data region's addresses ("link.dataOffset"); where the constants go ("link.constants") and .data's
/// starting values ("link.dataLoad"), and whether the data region is the code region's memory seen through another bus
/// ("link.dataAfterCode": the ESP32-S3's SRAM1); the LLVM a target builds with when the installed one lacks its processor
/// ("clang.llvm": Espressif's, for Xtensa); and from the capabilities, how much RAM the heap takes ("heap", 0 for none).
/// </summary>
/// <param name="Mmcu">The AVR microcontroller, as avr-gcc and clang name it (-mmcu), e.g. atmega328p; null elsewhere.</param>
/// <param name="March">
/// The instruction set, as clang's -march names it ("march"): a RISC-V chip's base and extensions, e.g.
/// rv32imac_zicsr_zifencei; null elsewhere.
/// </param>
/// <param name="Mabi">The ABI, as clang's -mabi names it ("mabi"): RISC-V's ilp32 (no float registers); null elsewhere.</param>
/// <param name="Mfpu">
/// The float hardware, as clang's -mfpu names it ("mfpu"): an ARMv7-M chip's "none" (the Cortex-M3's), "fpv4-sp-d16" (a
/// Cortex-M4F's), "fpv5-d16" (a Cortex-M7's with doubles); null where the target does not say.
/// </param>
/// <param name="MfloatAbi">
/// How floats are passed, as clang's -mfloat-abi names it ("mfloatAbi"): "soft" (in the integer registers, every
/// operation a call), "hard" (in the FPU's registers); null where the target does not say.
/// </param>
/// <param name="StackMargin">
/// How far above the stack's bottom the functions that check the stack stop the program ("link.stackMargin"); when the
/// target does not say, <see cref="LinkerScript.StackMargin"/> of "link.stack" (a quarter of it, at most 1 KB).
/// </param>
/// <param name="ZigTarget">Zig's name of the target (zig cc's --target), e.g. avr-freestanding-none; null when not given.</param>
/// <param name="DataOffset">
/// What the .elf adds to the data region's addresses ("link.dataOffset"): 0x800000 on AVR, whose RAM and flash are two
/// address spaces that both start at 0 (binutils' convention, which ld.lld follows); 0 elsewhere.
/// </param>
/// <param name="Constants">
/// The region of the constants (.rodata), "link.constants": the code region unless the target says (the ESP32's DRAM:
/// its instruction bus takes no byte loads, so the constants are on the data bus); null for the code region.
/// </param>
/// <param name="DataLoad">
/// The region .data's starting values are loaded into, "link.dataLoad": the code region, from which the start-up copies
/// them, unless the target says; the data region itself on a chip whose boot ROM loads every section where it runs (the
/// ESP32's: the start-up's copy then has nothing to do). Null for the code region.
/// </param>
/// <param name="DataAfterCode">
/// "link.dataAfterCode": the code region and the data region are the same memory at two addresses (the ESP32-S3's SRAM1,
/// through its instruction and its data bus), so the data region's sections start past the code's bytes.
/// </param>
/// <param name="Llvm">The LLVM the target builds with instead of the installed one ("clang.llvm"); null for the installed one.</param>
/// <param name="RamCode">
/// "link.ramCode": a region of RAM the CPU runs code from, apart from the code region, for the vectors and the code that
/// must not run from the code region (sections .iram.text*, with their literals): the ESP8266's IRAM, where its boot ROM
/// loads the reset handler and the vectors, while the rest of the program runs from flash through the cache that the
/// reset handler turns on. Null when the vectors and all the code are in the code region (every other chip).
/// </param>
/// <param name="Heap">
/// "link.heap": the region of RAM the heap is in, when it is not the data region: the STM32H743's AXI SRAM (512 KB),
/// while its variables and stack are in the DTCM (128 KB), the core's fastest RAM. The heap then takes the region's
/// first <see cref="HeapSize"/> bytes, and the data region has the variables and the stack alone. Null when the heap is in
/// the data region, between the variables and the stack (every other chip). With a list, its first region.
/// </param>
/// <param name="MoreHeap">
/// The regions "link.heap" lists after the first: RAM the heap takes whole, beside the first region's
/// <see cref="HeapSize"/> bytes (the STM32H743's SRAM1-SRAM3 and SRAM4 after its AXI SRAM). The linker script gives each
/// to the runtime (__chipsharp_heap1_start and _end, ...), and the build adds the header that tells the heap
/// (<see cref="LinkerScript.HeapRegionsFlags"/>). Empty for a heap in one region, and for a target without a heap.
/// </param>
/// <param name="Flash">
/// For a build whose program runs its code from the flash (<see cref="CodeInFlashRuntime.IsOn"/>: "link.flash" with "use"
/// "always"), where the cache shows the flash: "link.flash.code" and "link.flash.constants"; null for every other build.
/// </param>
internal sealed record ChipSettings(
    string Triple,
    string? Cpu,
    IReadOnlyList<string> ClangFlags,
    string Entry,
    NamedRegion Code,
    NamedRegion Data,
    ulong StackSize,
    ulong VectorAlign,
    IReadOnlyList<HeadSection> Head,
    IReadOnlyList<string> LinkFlags,
    ulong HeapSize = 0,
    string? Mmcu = null,
    string? ZigTarget = null,
    ulong DataOffset = 0,
    string? March = null,
    string? Mabi = null,
    string? Mfpu = null,
    string? MfloatAbi = null,
    ulong? StackMargin = null,
    NamedRegion? Constants = null,
    NamedRegion? DataLoad = null,
    bool DataAfterCode = false,
    TargetLlvm? Llvm = null,
    NamedRegion? RamCode = null,
    NamedRegion? Heap = null,
    IReadOnlyList<NamedRegion>? MoreHeap = null,
    FlashWindows? Flash = null)
{
    /// <summary>The heap's other regions (<see cref="MoreHeap"/>): none when it has one.</summary>
    public IReadOnlyList<NamedRegion> MoreHeapRegions => MoreHeap ?? [];

    /// <summary>The bytes of the data region the heap takes: <see cref="HeapSize"/>, or 0 when it is in a region of its own.</summary>
    public ulong HeapInData => Heap is null ? HeapSize : 0;

    /// <summary>True for an AVR chip (the triple's processor is avr): the linker script lays it out as avr-gcc's does.</summary>
    public bool IsAvr => Triple.Split('-')[0].Equals("avr", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The flags that pick the processor, after --target: -mcpu (the target's "cpu"), for an AVR -mmcu (its "mmcu"), for a
    /// RISC-V chip -march and -mabi (its "march" and "mabi": its extensions, as LLVM has no -mcpu for the ESP32-C5's core),
    /// for an ARMv7-M chip -mfpu and -mfloat-abi (its "mfpu" and "mfloatAbi": the FPU, and whether floats are passed in it).
    /// zig cc needs both for an AVR: it takes the processor from -mcpu alone (given only -mmcu, it builds for a generic
    /// avr2, without the multiply and the jmp and call instructions), and clang warns "no target microcontroller
    /// specified" without -mmcu. So with Zig an AVR's -mcpu is its "mmcu" when it gives no "cpu": LLVM names its AVR
    /// processors after the microcontrollers. The flags are part of every object's key in the build cache.
    /// </summary>
    public IReadOnlyList<string> ProcessorFlags(ClangDriver driver)
    {
        var cpu = Cpu ?? (driver == ClangDriver.Zig ? Mmcu : null);
        List<string> flags = [];
        if (cpu is not null)
        {
            flags.Add($"-mcpu={cpu}");
        }

        if (Mmcu is not null)
        {
            flags.Add($"-mmcu={Mmcu}");
        }

        if (March is not null)
        {
            flags.Add($"-march={March}");
        }

        if (Mabi is not null)
        {
            flags.Add($"-mabi={Mabi}");
        }

        if (Mfpu is not null)
        {
            flags.Add($"-mfpu={Mfpu}");
        }

        if (MfloatAbi is not null)
        {
            flags.Add($"-mfloat-abi={MfloatAbi}");
        }

        return flags;
    }

    /// <summary>True for a RISC-V chip (the triple's processor is riscv32 or riscv64).</summary>
    public bool IsRiscV => Triple.StartsWith("riscv", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for an Xtensa chip (the triple's processor is xtensa): its literals (.literal) go with its code.</summary>
    public bool IsXtensa => Triple.StartsWith("xtensa", StringComparison.OrdinalIgnoreCase);

    /// <summary>The region of the constants: <see cref="Constants"/>, else the code region.</summary>
    public NamedRegion ConstantsRegion => Constants ?? Code;

    /// <summary>The region .data's starting values are loaded into: <see cref="DataLoad"/>, else the code region.</summary>
    public NamedRegion DataLoadRegion => DataLoad ?? Code;

    /// <summary>True when the target is a chip: its "link" settings name the memory region for the code.</summary>
    public static bool Applies(TargetDescription target) =>
        target.Settings["link"] is JsonObject link && link["code"] is not null;

    public static ChipSettings Read(TargetDescription target)
    {
        ChipSharpException Error(string message) => new($"Target '{target.Name}': {message}");

        if (!target.IsComplete)
        {
            throw Error($"it is incomplete; still missing: {string.Join(", ", target.MissingValues)}.");
        }

        var link = (JsonObject)target.Settings["link"]!;

        string Text(string key) => link[key] switch
        {
            null => throw Error($"'link.{key}' is missing."),
            JsonValue v when v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) => s,
            _ => throw Error($"'link.{key}' must be text."),
        };

        IReadOnlyList<string> TextList(JsonNode? node, string path) => node switch
        {
            null => [],
            JsonArray items => [.. items.Select(item =>
                item is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s)
                    ? s
                    : throw Error($"'{path}' must be a list of text, e.g. [\"a\", \"b\"]."))],
            _ => throw Error($"'{path}' must be a list of text, e.g. [\"a\", \"b\"]."),
        };

        ulong Size(JsonNode? node, string path, ulong fallback)
        {
            switch (node)
            {
                case null:
                    return fallback;
                case JsonValue v when v.GetValueKind() == JsonValueKind.Number
                    && ulong.TryParse(v.ToJsonString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number):
                    return number;
                case JsonValue v when v.TryGetValue(out string? text):
                    try
                    {
                        return SizeParser.Parse(text);
                    }
                    catch (Exception e) when (e is FormatException or OverflowException)
                    {
                        throw Error($"'{path}' is \"{text}\"; write it like 8K, 256, 0x100.");
                    }
                default:
                    throw Error($"'{path}' must be a number or text like 8K or 0x100.");
            }
        }

        NamedRegion Region(string key)
        {
            var name = Text(key);
            if (target.Memory.Count == 0)
            {
                throw Error($"it has no memory regions, so there is nowhere to put the program ('link.{key}' is " +
                    $"\"{name}\"). Build for a chip or board that gives them, e.g. 'pico'.");
            }

            return target.Memory.TryGetValue(name, out var region)
                ? new NamedRegion(name, region)
                : throw Error($"'link.{key}' is \"{name}\", but the target has no memory region of that name " +
                    $"(it has: {string.Join(", ", target.Memory.Keys)}).");
        }

        var triple = string.IsNullOrWhiteSpace(target.Triple)
            ? throw Error("'triple' is missing; clang needs it, e.g. \"thumbv6m-none-eabi\".")
            : target.Triple;

        var clangFlags = target.Settings["clang"] switch
        {
            null => [],
            JsonObject clang => TextList(clang["flags"], "clang.flags"),
            _ => throw Error("'clang' must be an object, e.g. { \"flags\": [\"-O2\"] }."),
        };
        var llvm = TargetLlvm.Read(target);

        var head = new List<HeadSection>();
        switch (link["head"])
        {
            case null:
                break;
            case JsonArray sections:
                foreach (var section in sections)
                {
                    if (section is not JsonObject entry
                        || entry["section"] is not JsonValue nameValue || !nameValue.TryGetValue(out string? name)
                        || string.IsNullOrWhiteSpace(name) || entry["size"] is null)
                    {
                        throw Error("'link.head' must be a list of { \"section\": \".name\", \"size\": 256 }.");
                    }

                    // in the code region, unless the entry names another ("region": the ESP32s' application description
                    // opens their DRAM, the lowest addresses the image loads)
                    var region = entry["region"] switch
                    {
                        null => null,
                        JsonValue r when r.TryGetValue(out string? regionName) && target.Memory.TryGetValue(regionName, out var memory)
                            => new NamedRegion(regionName, memory),
                        var other => throw Error($"'link.head' region of {name} is {other.ToJsonString()}, which is none of " +
                            $"the target's memory regions (it has: {string.Join(", ", target.Memory.Keys)})."),
                    };
                    head.Add(new HeadSection(name, Size(entry["size"], $"link.head size of {name}", 0), region));
                }

                break;
            default:
                throw Error("'link.head' must be a list of { \"section\": \".name\", \"size\": 256 }.");
        }

        var vectorAlign = Size(link["vectorAlign"], "link.vectorAlign", 4);
        if (vectorAlign == 0 || (vectorAlign & (vectorAlign - 1)) != 0)
        {
            throw Error($"'link.vectorAlign' is {vectorAlign}; it must be a power of two, e.g. 256.");
        }

        var entryPoint = Text("entry");
        var code = Region("code");
        var data = Region("data");
        NamedRegion? OptionalRegion(string key) => link[key] is null ? null : Region(key);
        var constants = OptionalRegion("constants");
        var dataLoad = OptionalRegion("dataLoad");
        if (dataLoad is not null && dataLoad.Name != code.Name && dataLoad.Name != data.Name)
        {
            throw Error($"'link.dataLoad' is \"{dataLoad.Name}\"; .data's starting values are loaded into the code region " +
                $"(\"{code.Name}\", link.code), which the start-up copies them from, or where .data is (\"{data.Name}\", " +
                "link.data), on a chip whose boot ROM loads every section where it runs.");
        }

        var ramCode = OptionalRegion("ramCode");
        if (ramCode is not null && (ramCode.Name == code.Name || ramCode.Name == data.Name))
        {
            throw Error($"'link.ramCode' is \"{ramCode.Name}\"; it names the RAM the vectors and the .iram.text code run from, " +
                $"a region of its own, neither the code region (\"{code.Name}\", link.code) nor the data region (\"{data.Name}\", link.data).");
        }

        var dataAfterCode = link["dataAfterCode"] switch
        {
            null => false,
            JsonValue v when v.TryGetValue(out bool b) => b,
            _ => throw Error("'link.dataAfterCode' must be true or false."),
        };
        if (dataAfterCode && (code.Name == data.Name || data.Region.Size < code.Region.Size))
        {
            throw Error("'link.dataAfterCode' says the code region and the data region are the same memory seen at two " +
                $"addresses: they must be two regions (link.code \"{code.Name}\", link.data \"{data.Name}\"), the data " +
                "region at least as big as the code region.");
        }
        var stack = Size(link["stack"], "link.stack", 0);
        if (stack > data.Region.Size)
        {
            throw Error($"'link.stack' is {MemorySize.Text(stack)}, more than the {MemorySize.Text(data.Region.Size)} " +
                $"of {data.Name} ('link.data') it is kept in.");
        }

        var stackMargin = Size(link["stackMargin"], "link.stackMargin", LinkerScript.StackMargin(stack));
        if (stackMargin > data.Region.Size)
        {
            throw Error($"'link.stackMargin' is {MemorySize.Text(stackMargin)}, more than the " +
                $"{MemorySize.Text(data.Region.Size)} of {data.Name} ('link.data') the stack is in.");
        }

        var dataOffset = Size(link["dataOffset"], "link.dataOffset", 0);
        if (dataOffset > uint.MaxValue - data.Region.End)
        {
            throw Error($"'link.dataOffset' is 0x{dataOffset:x}: with it, {data.Name} ('link.data') would end past the " +
                "4 GB a 32-bit .elf can address.");
        }

        string? OptionalText(JsonNode? node, string path) => node switch
        {
            null => null,
            JsonValue v when v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) => s,
            _ => throw Error($"'{path}' must be text."),
        };

        var mmcu = OptionalText(target.Settings["mmcu"], "mmcu");
        var zigTarget = target.Settings["zig"] switch
        {
            null => null,
            JsonObject zig => OptionalText(zig["target"], "zig.target"),
            _ => throw Error("'zig' must be an object, e.g. { \"target\": \"avr-freestanding-none\" }."),
        };

        var heap = target.HeapSize ?? 0;

        // the heap's regions (link.heap): one name, or a list whose first is where the heap starts and whose others it
        // takes whole (a heap in several RAMs: the STM32H743's SRAM1-SRAM3 and SRAM4 after its AXI SRAM)
        IReadOnlyList<string> heapNames = link["heap"] switch
        {
            null => [],
            JsonValue v when v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) => [s],
            JsonArray list when list.Count > 0 => TextList(list, "link.heap"),
            _ => throw Error("'link.heap' must be the name of a memory region, or a list of them (e.g. [\"axisram\", " +
                "\"sram123\"]: the heap starts in the first and takes the others whole)."),
        };
        var heapRegions = heapNames.Select(name => target.Memory.TryGetValue(name, out var region)
            ? new NamedRegion(name, region)
            : throw Error($"'link.heap' names \"{name}\", but the target has no memory region of that name (it has: " +
                $"{string.Join(", ", target.Memory.Keys)}).")).ToList();

        // the heap in a region of its own (link.heap), not the data region: a RAM, neither the code region nor the others
        var heapRegion = heapRegions.FirstOrDefault();
        if (heapRegion is not null && heapRegion.Name == data.Name)
        {
            heapRegion = null; // the data region: where the heap is anyway
        }

        // the heap's other regions: RAM of their own, each once, none overlapping another region the program has
        if (heapRegions.Count > LinkerScript.MostHeapRegions)
        {
            throw Error($"'link.heap' lists {heapRegions.Count} regions; a heap is in {LinkerScript.MostHeapRegions} at most.");
        }

        var moreHeap = heapRegions.Skip(1).ToList();
        foreach (var (more, i) in moreHeap.Select((more, i) => (more, i)))
        {
            NamedRegion?[] taken = [code, data, constants, dataLoad, ramCode, heapRegions[0], .. moreHeap.Take(i)];
            if (taken.FirstOrDefault(other => other is not null && (other.Name == more.Name
                || (more.Region.Origin < other.Region.End && other.Region.Origin < more.Region.End))) is { } clash)
            {
                throw Error($"'link.heap' lists \"{more.Name}\" after \"{heapNames[0]}\": a region the heap takes whole, which " +
                    $"holds nothing else, but it is or overlaps \"{clash.Name}\", which the program has already.");
            }
        }

        var moreBytes = moreHeap.Aggregate(0UL, (sum, more) => sum + more.Region.Size);
        if (heap > 0 && moreHeap.Count > 0)
        {
            heap = heap > moreBytes
                ? heap - moreBytes // what the first region has of the heap
                : throw Error($"the heap ('capabilities.heap', {MemorySize.Text(heap)}) is no more than the " +
                    $"{MemorySize.Text(moreBytes)} of its regions after the first ('link.heap'): it is the heap's bytes in " +
                    "all of them.");
        }
        else
        {
            moreHeap = []; // no heap: none of its regions
        }

        if (heapRegion is not null && (heapRegion.Name == code.Name || heapRegion.Name == constants?.Name
            || heapRegion.Name == ramCode?.Name))
        {
            throw Error($"'link.heap' is \"{heapRegion.Name}\"; it names the RAM the heap is in, which holds nothing else: not " +
                $"the code region (\"{code.Name}\", link.code), the constants' or link.ramCode's.");
        }

        if (heapRegion is not null && heap > heapRegion.Region.Size)
        {
            throw Error($"the heap ('capabilities.heap', {MemorySize.Text(heap)}) needs more than the " +
                $"{MemorySize.Text(heapRegion.Region.Size)} of {heapRegion.Name} ('link.heap') it is kept in.");
        }

        if (heapRegion is null && heap > data.Region.Size - stack)
        {
            throw Error($"the heap ('capabilities.heap', {MemorySize.Text(heap)}) and the stack ('link.stack', " +
                $"{MemorySize.Text(stack)}) need more than the {MemorySize.Text(data.Region.Size)} of {data.Name} " +
                "('link.data') they are kept in.");
        }

        // a program too big for the SRAM: its code and constants where the cache shows the flash (link.flash)
        FlashWindows? flash = null;
        if (CodeInFlashRuntime.IsOn(target))
        {
            var windows = (JsonObject)link["flash"]!;
            NamedRegion Window(string key)
            {
                var name = OptionalText(windows[key], $"link.flash.{key}") ?? throw Error($"'link.flash.{key}' is missing.");
                return target.Memory.TryGetValue(name, out var region)
                    ? new NamedRegion(name, region)
                    : throw Error($"'link.flash.{key}' is \"{name}\", but the target has no memory region of that name " +
                        $"(it has: {string.Join(", ", target.Memory.Keys)}).");
            }

            var sharedPages = windows["sharedPages"] switch
            {
                null => false,
                JsonValue v when v.TryGetValue(out bool b) => b,
                _ => throw Error("'link.flash.sharedPages' must be true or false."),
            };
            flash = new FlashWindows(Window("code"), Window("constants"), sharedPages);
        }

        return new ChipSettings(
            triple,
            string.IsNullOrWhiteSpace(target.Cpu) ? null : target.Cpu,
            clangFlags,
            entryPoint,
            code,
            data,
            stack,
            vectorAlign,
            head,
            TextList(link["flags"], "link.flags"),
            heap,
            mmcu,
            zigTarget,
            dataOffset,
            OptionalText(target.Settings["march"], "march"),
            OptionalText(target.Settings["mabi"], "mabi"),
            OptionalText(target.Settings["mfpu"], "mfpu"),
            OptionalText(target.Settings["mfloatAbi"], "mfloatAbi"),
            stackMargin,
            constants,
            dataLoad,
            dataAfterCode,
            llvm,
            ramCode,
            heapRegion,
            moreHeap,
            flash);
    }
}

/// <summary>
/// Where the cache shows the flash, for a program that runs its code from there ("link.flash"): <paramref name="Code"/>,
/// the instruction bus' window (the ESP32's IROM from 0x400D0020; the others' from 0x42000020), and
/// <paramref name="Constants"/>, the data bus' (the ESP32's DROM from 0x3F400020; the S3's and the C3's from 0x3C000020;
/// on the C5 and the C6 the code's window itself). <paramref name="SharedPages"/>: one MMU entry maps a 64 KB page of both
/// windows (the S3, C3, C5, C6), so the constants start in the first page after the code's.
/// </summary>
internal sealed record FlashWindows(NamedRegion Code, NamedRegion Constants, bool SharedPages)
{
    /// <summary>The MMU's page: 64 KB on every ESP32 chip (ESP-IDF's SPI_FLASH_MMU_PAGE_SIZE).</summary>
    public const ulong Page = 0x10000;
}

/// <summary>
/// The LLVM a target builds with when the installed one lacks its processor, the target's "clang.llvm": its name, the
/// environment variable that points at its clang (or at the folder with it), the folder it is looked for in when the
/// variable is not set, and its tool's id for <c>chipsharp setup</c>; e.g. Espressif's (esp-clang) for Xtensa, which
/// LLVM's own releases do not have.
/// </summary>
/// <param name="Name">What it is, for the messages: "Espressif's LLVM (esp-clang)".</param>
/// <param name="Variable">The environment variable that points at its clang or at its bin folder, e.g. CHIPSHARP_ESP_CLANG.</param>
/// <param name="Folder">The folder its clang is looked for in when the variable is not set; null for none.</param>
/// <param name="Download">Where to get it, for the message when it is missing; null when the target does not say.</param>
/// <param name="Tool">
/// Its id in setup/tools.json ("esp-clang"): the clang <c>chipsharp setup</c> installed as that tool is looked for last;
/// null when the target does not say.
/// </param>
public sealed record TargetLlvm(string Name, string Variable, string? Folder, string? Download, string? Tool = null)
{
    /// <summary>The target's "clang.llvm", or null when it builds with the installed LLVM.</summary>
    public static TargetLlvm? Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        ChipSharpException Error(string message) => new($"Target '{target.Name}': {message}");
        if (target.Settings["clang"] is not JsonObject clang || clang["llvm"] is not { } node)
        {
            return null;
        }

        if (node is not JsonObject llvm)
        {
            throw Error("'clang.llvm' must be an object: { \"name\": ..., \"variable\": ..., \"folder\": ... }.");
        }

        string? Text(string key) => llvm[key] switch
        {
            null => null,
            JsonValue v when v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) => s,
            _ => throw Error($"'clang.llvm.{key}' must be text."),
        };

        return new TargetLlvm(
            Text("name") ?? throw Error("'clang.llvm.name' is missing: what the LLVM is, for the messages."),
            Text("variable") ?? throw Error("'clang.llvm.variable' is missing: the environment variable that points at its clang."),
            Text("folder"),
            Text("download"),
            Text("tool"));
    }
}

/// <summary>A memory region with the name the target gives it, e.g. flash.</summary>
internal sealed record NamedRegion(string Name, MemoryRegion Region);

/// <summary>
/// A section placed at the start of the code region (or of <paramref name="Region"/>, when given: the region of the
/// constants), which must be exactly <paramref name="Size"/> bytes.
/// </summary>
internal sealed record HeadSection(string Name, ulong Size, NamedRegion? Region = null);
