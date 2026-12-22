using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Targets;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// Writes the ld.lld linker script for a chip program from the target's memory regions and "link" settings.
/// In the code region (flash): the "link.head" sections, the vector table (section .vectors), code and read-only
/// data, and the initial values of .data. In the data region (RAM): .data, .bss, and the stack at the end, which the
/// script makes a memory region of its own (<see cref="StackRegion"/>, "link.stack" bytes long), so that the variables
/// cannot take its room. A target whose heap is in a RAM of its own ("link.heap": the STM32H743's AXI SRAM, its variables
/// and stack in the DTCM) has the heap at the start of that RAM, and the stack may go down to the variables. A target
/// with a heap otherwise has the heap (<see cref="HeapRegion"/>, its "heap" capability's bytes)
/// between the variables and the stack, a region of its own too.
/// </summary>
/// <remarks>
/// The script defines these symbols for the runtime's start-up code, all word-aligned (on an AVR, which has no
/// alignment, wherever they fall):
/// <list type="table">
/// <item><term>__chipsharp_data_start, __chipsharp_data_end</term><description>.data in RAM</description></item>
/// <item><term>__chipsharp_data_load</term><description>where .data's initial values are in flash</description></item>
/// <item><term>__chipsharp_bss_start, __chipsharp_bss_end</term><description>.bss, which starts at zero</description></item>
/// <item><term>__chipsharp_stack_top</term><description>the end of RAM, where the stack starts</description></item>
/// <item><term>__chipsharp_heap_start, __chipsharp_heap_end</term><description>the heap, for a target with
/// one</description></item>
/// <item><term>__chipsharp_stack_bottom</term><description>the lowest the stack may go: the start of its region
/// above the heap, or, without a heap, the end of the variables (so the stack has all the RAM they leave)</description></item>
/// <item><term>__chipsharp_stack_limit</term><description>the bottom and a margin (<see cref="StackMargin"/>): the
/// functions that check the stack stop the program with "Stack overflow." below it</description></item>
/// <item><term>__global_pointer$</term><description>on a RISC-V chip, what the start-up puts in gp: 0x800 bytes into
/// the small variables (.sdata), as RISC-V's ABI has it</description></item>
/// <item><term>__chipsharp_code_end</term><description>the end of the code in the code region, on a chip whose data
/// region is the same memory ("link.dataAfterCode")</description></item>
/// <item><term>__chipsharp_storage_start, __chipsharp_storage_end</term><description>ChipSharp.Hardware.Storage's area,
/// on a chip whose "storage" is in the code region (<see cref="StorageLayout"/>): from the first erase unit after the
/// image to the end of the flash; with PROVIDE, so only a program that uses Storage has them. On the ESP8266 (its code
/// runs from the SPI flash's map, "link.ramCode" holding what must not) the start alone: the first erase unit after the
/// code, an address in that map</description></item>
/// </list>
/// The link fails, saying why, when a head section is not exactly its size; when the program does not fit, ld.lld says
/// by how much each region overflowed (see <see cref="MemoryOverflow"/>).
/// <para>
/// An AVR (<see cref="ChipSettings.IsAvr"/>) is laid out as avr-gcc lays it out. Its flash and its RAM are two
/// address spaces that both start at 0: the .elf puts RAM's data addresses at 0x800000 and up ("link.dataOffset").
/// An ordinary pointer reads RAM, so the ordinary constants (.rodata) are in RAM like .data, their starting values in
/// flash; the constants read from flash with LPM (LLVM's address space 1, which puts them in .progmem.data) stay in
/// flash, after the vectors and before the code (section .progmem). For the runtime's start-up code:
/// <list type="bullet">
/// <item>__chipsharp_data_start, _data_end, _bss_start, _bss_end and _stack_top are .elf addresses in RAM, 0x800000
/// and more: lo8() and hi8() in assembly, or a pointer in C (16 bits), drop the 0x800000 and give the data address,
/// e.g. 0x0100.</item>
/// <item>__chipsharp_data_load is a byte address in flash, for LPM's Z.</item>
/// <item>__chipsharp_stack_top is one past the last byte of RAM (0x0900 on the ATmega328P): an AVR's push stores at
/// SP, then decrements it, so the start-up code sets SP to __chipsharp_stack_top - 1 (RAMEND).</item>
/// <item>Clang's AVR code names avr-gcc's start-up routines __do_copy_data and __do_clear_bss in every file with .data
/// or .bss, without calling them: they need not exist, as the runtime copies .data and clears .bss itself.</item>
/// </list>
/// </para>
/// <para>
/// An Xtensa chip (<see cref="ChipSettings.IsXtensa"/>) has each function's literals (.literal.*, which its L32R
/// instructions load, from up to 256 KB before them) with the code, in the order of the input files, so that each
/// function's literals come right before it. The ESP32s fetch instructions from their instruction bus alone and load
/// bytes from their data bus alone, so their constants are in the data region ("link.constants") and .data is loaded
/// where it runs, as the boot ROM loads every section there ("link.dataLoad" the data region). On the ESP32-S3 the two
/// regions are one SRAM seen at two addresses ("link.dataAfterCode"): the constants, and so everything after them in the
/// data region, start at the data-bus address of the code's end. The ESP8266 runs its code from flash through a cache that
/// its reset handler turns on, so the vectors and the code that must run before (sections .iram.text*) are in a region of
/// RAM of their own ("link.ramCode", its IRAM), which the boot ROM loads.
/// </para>
/// </remarks>
internal static class LinkerScript
{
    public const string DataStart = "__chipsharp_data_start";
    public const string DataEnd = "__chipsharp_data_end";
    public const string DataLoad = "__chipsharp_data_load";
    public const string BssStart = "__chipsharp_bss_start";
    public const string BssEnd = "__chipsharp_bss_end";
    public const string StackTop = "__chipsharp_stack_top";
    public const string HeapStart = "__chipsharp_heap_start";
    public const string HeapEnd = "__chipsharp_heap_end";
    public const string StackBottom = "__chipsharp_stack_bottom";
    public const string StackLimit = "__chipsharp_stack_limit";

    /// <summary>RISC-V's global pointer, which the start-up puts in gp (the ABI's name for it).</summary>
    public const string GlobalPointer = "__global_pointer$";

    /// <summary>The memory region of the stack: the last "link.stack" bytes of the data region.</summary>
    public const string StackRegion = "stack";

    /// <summary>The memory region of the heap: the "heap" capability's bytes of the data region, right before the stack.</summary>
    public const string HeapRegion = "heap";

    /// <summary>
    /// The live loader's store (src/ChipSharp.Runtime.Shared/chipsharp_live.h): the flash an interpreter firmware keeps an
    /// uploaded program in (the RP2040's, the CH32V003's), last in the code region and NOLOAD, so the image does not have
    /// it; a program without the loader has none.
    /// </summary>
    public const string LiveStore = ".chipsharp_live";

    /// <summary>The section an AVR's constants in flash go in (address space 1: .progmem.data and the like).</summary>
    public const string AvrFlashConstants = ".progmem";

    /// <summary>
    /// The section of the VM's stack on a chip (src/ChipSharp.Runtime.Vm, chipsharp_vm.c): the last of .bss, right under
    /// the machine's stack where no heap is between (the Uno, the CH32V003), which grows down toward it as the VM's grows
    /// up. The runtime's deepest calls (a double written as text takes about 900 bytes of the 2 KB) reach past
    /// "link.stack" into the top of the VM's stack, which its frames seldom use, instead of into the variables.
    /// </summary>
    public const string VmStack = ".chipsharp_vm_stack";

    /// <summary>The end of the code in the code region (the vectors, the head sections and .text).</summary>
    public const string CodeEnd = "__chipsharp_code_end";

    /// <summary>
    /// What the toolchain puts before the name of every section of the program's own object in a build whose code runs from
    /// the flash (llvm-objcopy --prefix-alloc-sections): .text.f becomes .flash.text.f, .rodata.x .flash.rodata.x, so the
    /// script tells the program's code and constants (to the flash) from the runtime's (in RAM, as always).
    /// </summary>
    public const string FlashPrefix = ".flash";

    /// <summary>Where the program's code starts in the flash's code window (a build whose code runs from the flash).</summary>
    public const string FlashCodeStart = "__chipsharp_flash_code_start";

    /// <summary>Where it ends.</summary>
    public const string FlashCodeEnd = "__chipsharp_flash_code_end";

    /// <summary>Where the program's constants start in the flash's constants window.</summary>
    public const string FlashConstantsStart = "__chipsharp_flash_constants_start";

    /// <summary>Where they end.</summary>
    public const string FlashConstantsEnd = "__chipsharp_flash_constants_end";

    /// <summary>The most regions a heap can be in (src/ChipSharp.Runtime.Shared/chipsharp_heap.c).</summary>
    public const int MostHeapRegions = 8;

    /// <summary>Where the heap's region <paramref name="n"/> (1 for the one after the first) starts: __chipsharp_heap1_start.</summary>
    public static string MoreHeapStart(int n) => $"__chipsharp_heap{n}_start";

    /// <summary>Where the heap's region <paramref name="n"/> ends: __chipsharp_heap1_end.</summary>
    public static string MoreHeapEnd(int n) => $"__chipsharp_heap{n}_end";

    /// <summary>
    /// The flags a build whose heap is in several regions compiles with (the regions "link.heap" lists after the first,
    /// <see cref="ChipSettings.MoreHeap"/>): how many there are, CHIPSHARP_HEAP_REGIONS, and where the ones after the first
    /// are, CHIPSHARP_HEAP_MORE (this script's symbols). src/ChipSharp.Runtime.Shared/chipsharp_heap.c compiles the heap of
    /// several regions with them, and the one it always did without (every other build: none for a heap in one region, or
    /// none). No other file uses them.
    /// </summary>
    public static IReadOnlyList<string> HeapRegionsFlags(ChipSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var more = MoreHeap(settings).ToList();
        return more.Count == 0
            ? []
            :
            [
                $"-DCHIPSHARP_HEAP_REGIONS={more.Count + 1}",
                $"-DCHIPSHARP_HEAP_MORE={string.Join(",", more.Select(m => $"{MoreHeapStart(m.N)},{MoreHeapEnd(m.N)}"))}",
            ];
    }

    /// <summary>The heap's regions after the first, numbered from 1, for a target with a heap; none otherwise.</summary>
    private static IEnumerable<(NamedRegion Region, int N)> MoreHeap(ChipSettings settings) =>
        settings.HeapSize == 0 ? [] : settings.MoreHeapRegions.Select((region, i) => (region, i + 1));

    public static string Write(TargetDescription target, ChipSettings settings)
    {
        var (code, data) = (settings.Code.Name, settings.Data.Name);
        var (stack, heap) = (settings.StackSize, settings.HeapSize);
        var heapInData = settings.HeapInData; // the heap's bytes of the data region: 0 when it is in a region of its own
        var variables = settings.Data.Region.Size - stack - heapInData; // ChipSettings checks that the stack and the heap fit
        var dataOrigin = settings.Data.Region.Origin + settings.DataOffset;
        var text = new StringBuilder();
        void Line(string line = "") => text.Append(line).Append('\n');

        Line($"/* Linker script for target '{target.Name}' ({string.Join(" -> ", target.InheritanceChain)}), written by");
        Line("   ChipSharp's clang toolchain from the target's memory regions and link settings. */");
        Line();
        Line($"ENTRY({settings.Entry})");
        Line();
        Line("MEMORY");
        Line("{");
        if (settings.DataOffset > 0)
        {
            Line($"  /* {data} is in an address space of its own: the .elf has its data addresses + " +
                $"{Hex(settings.DataOffset)} (link.dataOffset) */");
        }

        var (codeLength, codeAccess) = data == code ? (variables, "rwx") : (settings.Code.Region.Size, "rx");
        Line($"  {code} ({codeAccess}) : ORIGIN = {Hex(settings.Code.Region.Origin)}, LENGTH = {Hex(codeLength)}");
        if (data != code)
        {
            Line($"  {data} (rwx) : ORIGIN = {Hex(dataOrigin)}, LENGTH = {Hex(variables)}");
        }

        if (settings.RamCode is { } ram)
        {
            Line($"  /* RAM the vectors and the .iram.text code run from (link.ramCode) */");
            Line($"  {ram.Name} (rx) : ORIGIN = {Hex(ram.Region.Origin)}, LENGTH = {Hex(ram.Region.Size)}");
        }

        if (settings.Flash is { } flash)
        {
            Line($"  /* the flash through the cache (link.flash): the program's code, then its constants */");
            Line($"  {flash.Code.Name} (rx) : ORIGIN = {Hex(flash.Code.Region.Origin)}, LENGTH = {Hex(flash.Code.Region.Size)}");
            if (flash.Constants.Name != flash.Code.Name)
            {
                Line($"  {flash.Constants.Name} (r) : ORIGIN = {Hex(flash.Constants.Region.Origin)}, LENGTH = {Hex(flash.Constants.Region.Size)}");
            }
        }

        if (heap > 0 && settings.Heap is { } heapMemory)
        {
            Line($"  /* the heap (capabilities.heap), at the start of {heapMemory.Name} (link.heap) */");
            Line($"  {HeapRegion} (rw) : ORIGIN = {Hex(heapMemory.Region.Origin)}, LENGTH = {Hex(heap)}");
        }
        else if (heap > 0)
        {
            Line($"  /* the heap (capabilities.heap), between the variables and the stack */");
            Line($"  {HeapRegion} (rw) : ORIGIN = {Hex(dataOrigin + variables)}, LENGTH = {Hex(heap)}");
        }

        foreach (var (more, n) in MoreHeap(settings))
        {
            Line($"  /* more of the heap (link.heap): all of {more.Name} */");
            Line($"  {HeapRegion}{n} (rw) : ORIGIN = {Hex(more.Region.Origin)}, LENGTH = {Hex(more.Region.Size)}");
        }

        if (stack > 0)
        {
            Line($"  /* the end of {data}, kept for the stack (link.stack) */");
            Line($"  {StackRegion} (rw) : ORIGIN = {Hex(dataOrigin + variables + heapInData)}, LENGTH = {Hex(stack)}");
        }

        Line("}");
        Line();
        Line("SECTIONS");
        Line("{");
        foreach (var head in settings.Head.Where(head => head.Region is null || head.Region.Name == code))
        {
            Head(Line, target, head, code, address: null);
        }

        if (settings.Head.FirstOrDefault(head => head.Region is { } region && region.Name != code
            && region.Name != settings.ConstantsRegion.Name) is { } elsewhere)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'link.head' puts {elsewhere.Name} in {elsewhere.Region!.Name}; a " +
                $"head section opens the code region ({code}, link.code) or the constants' ({settings.ConstantsRegion.Name}, link.constants).");
        }

        if (settings.IsAvr)
        {
            AvrSections(Line, code, data, settings);
        }
        else
        {
            Sections(Line, target, code, data, settings);
        }

        if (heap > 0)
        {
            Line($"  /* the heap: the objects the program makes, and the garbage collector's marks */");
            Line($"  {HeapStart} = ORIGIN({HeapRegion});");
            Line($"  {HeapEnd} = ORIGIN({HeapRegion}) + LENGTH({HeapRegion});");
            foreach (var (more, n) in MoreHeap(settings))
            {
                Line($"  /* and {more.Name}, all of it (CHIPSHARP_HEAP_MORE gives the heap these) */");
                Line($"  {MoreHeapStart(n)} = ORIGIN({HeapRegion}{n});");
                Line($"  {MoreHeapEnd(n)} = ORIGIN({HeapRegion}{n}) + LENGTH({HeapRegion}{n});");
            }

            Line();
        }

        Line($"  /* the stack grows down from the end of {data} */");
        var top = stack > 0 ? StackRegion : data;
        Line($"  {StackTop} = ORIGIN({top}) + LENGTH({top});");
        Line(heapInData > 0 && stack > 0
            ? $"  /* down to its own region at most: the heap is below it */\n  {StackBottom} = ORIGIN({StackRegion});"
            : $"  /* down to the variables at most: the stack has all the RAM they leave */\n  {StackBottom} = {BssEnd};");
        Line($"  /* a function that checks the stack stops the program below this (see LlvmStackChecks) */");
        Line($"  {StackLimit} = {StackBottom} + {Hex(settings.StackMargin ?? StackMargin(stack))};");
        Line();
        // the tools' names and versions (.comment: "clang version ...", "Linker: LLD ..."), which builds of one tool write
        // differently (Espressif's esp-clang for Linux says "Espressif clang version", its Windows build "clang version"):
        // no part of the program, and left out, so that the .elf, and an image that holds its SHA-256 (an ESP app's
        // app_elf_sha256), are the same whichever build of the tools made them
        Line("  /* the tools' names and versions: not the program's, and left out */");
        Line("  /DISCARD/ : { *(.comment) }");
        Line("}");
        return text.ToString();
    }

    /// <summary>
    /// The sections of a chip with one address space (ARM, RISC-V): the constants in flash with the code. A RISC-V chip
    /// has its small constants and variables (.srodata, .sdata) with the others, and the global pointer (gp,
    /// <see cref="GlobalPointer"/>) 0x800 bytes into its small variables, as RISC-V's ABI has it. A chip whose code and
    /// variables are in one region (link.code and link.data the same: the ESP32-C5's SRAM, which the boot ROM loads the
    /// program into) has .data's starting values where .data is: the start-up's copy has nothing to do.
    /// </summary>
    private static void Sections(Action<string> line, TargetDescription target, string code, string data, ChipSettings settings)
    {
        line(settings.IsRiscV
            ? "  /* the trap entry, which mtvec points at: every exception, and every interrupt (the runtime's dispatch) */"
            : settings.IsXtensa
                ? "  /* the vectors, which VECBASE points at: the window overflow and underflow handlers, then the interrupts' and the exceptions' */"
                : "  /* the vector table: the initial stack pointer, the reset handler, then the other exception handlers */");
        var vectors = settings.RamCode?.Name ?? code;
        line($"  .vectors : ALIGN({Hex(settings.VectorAlign)})");
        line("  {");
        line("    KEEP(*(.vectors))");
        line($"  }} > {vectors}");
        line("");
        if (settings.RamCode is { } ram)
        {
            // the code that runs from RAM (link.ramCode): what runs before the code region can be read (the ESP8266's reset
            // handler, which turns its flash cache on) and the exceptions' entry; clang puts a function of section
            // .iram.text.<name> and its literals in .iram.text.literal.<name>, which come first in each file
            line($"  /* the code that runs from {ram.Name} (link.ramCode): each function's literals, then the function */");
            line("  .iram.text :");
            line("  {");
            line("    *(.iram.literal .iram.literal.* .iram.text.literal .iram.text.literal.* .iram.text .iram.text.*)");
            line("    . = ALIGN(4);");
            line($"  }} > {ram.Name}");
            line("");
        }

        var constants = settings.ConstantsRegion.Name;
        line("  .text :");
        line("  {");
        line(settings.IsXtensa
            ? "    /* each function's literals (L32R's), then the function: the order of the input files */\n" +
              "    *(.literal .literal.* .text .text.*)"
            : "    *(.text .text.*)");
        if (constants == code)
        {
            line(settings.IsRiscV ? "    *(.rodata .rodata.* .srodata .srodata.*)" : "    *(.rodata .rodata.*)");
        }

        line("    . = ALIGN(4);");
        if (settings.DataAfterCode)
        {
            line($"    {CodeEnd} = .;");
        }

        line($"  }} > {code}");
        line("");
        if (constants != code)
        {
            // the constants in a region of their own (the ESP32s' data bus): where the code region's memory is the data
            // region's too (link.dataAfterCode), from the data address of the code's end
            var after = settings.DataAfterCode ? $"ALIGN(ORIGIN({data}) + ({CodeEnd} - ORIGIN({code})), 16)" : null;
            if (settings.DataAfterCode)
            {
                line($"  /* {constants} is {code}'s memory seen at other addresses (link.dataAfterCode): what goes there comes after " +
                    "the code's bytes */");
            }

            // the head sections that open the constants' region (the ESP32s' application description), then the constants
            foreach (var head in settings.Head.Where(head => head.Region is { } region && region.Name == constants))
            {
                Head(line, target, head, constants, after);
                after = null;
            }

            line($"  /* the constants: in {constants} (link.constants) */");
            line(after is null ? "  .rodata : ALIGN(4)" : $"  .rodata {after} :");
            line("  {");
            line("    __chipsharp_constants_start = .;");
            // a RISC-V chip's small constants with the others (the ESP32-C3's, on its data bus)
            line(settings.IsRiscV ? "    *(.rodata .rodata.* .srodata .srodata.*)" : "    *(.rodata .rodata.*)");
            line("    . = ALIGN(4);");
            line($"  }} > {constants}");
            line("");
        }

        if (settings.Flash is { } flash)
        {
            FlashSections(line, settings, flash);
        }

        if (!settings.IsRiscV && !settings.IsXtensa)
        {
            line("  .ARM.exidx :");
            line("  {");
            line("    *(.ARM.exidx .ARM.exidx.*)");
            line($"  }} > {code}");
            line("");
        }

        // .data's starting values loaded where it is: in the code's region with the code, or the data region itself
        // when the target says (link.dataLoad), as a boot ROM that loads every section where it runs does
        var loadedInPlace = settings.DataLoad is { } load && load.Name == data && data != code;
        line(code == data
            ? $"  /* variables with a starting value: in {data}, loaded there with the code */"
            : loadedInPlace
                ? $"  /* variables with a starting value: in {data}, loaded there (link.dataLoad) */"
                : $"  /* variables with a starting value: in {data}, their starting values in {code}, copied at start-up */");
        line("  .data : ALIGN(4)");
        line("  {");
        line($"    {DataStart} = .;");
        // the program's variables in a build whose code runs from the flash: its object's sections have the prefix .flash
        // (FlashPrefix), and they stay in RAM
        var flashData = settings.Flash is null ? "" : $" {FlashPrefix}.data {FlashPrefix}.data.*";
        var flashSmallData = settings.Flash is null ? "" : $" {FlashPrefix}.sdata {FlashPrefix}.sdata.*";
        if (settings.IsRiscV)
        {
            line($"    *(.data .data.*{flashData})");
            line("    /* the small variables, which the global pointer (gp) is 0x800 bytes into */");
            line($"    {GlobalPointer} = . + 0x800;");
            line($"    *(.sdata .sdata.*{flashSmallData})");
        }
        else
        {
            line($"    *(.data .data.* .sdata .sdata.*{flashData}{flashSmallData})");
        }

        line("    . = ALIGN(4);");
        line($"    {DataEnd} = .;");
        line(loadedInPlace ? $"  }} > {data}" : $"  }} > {data} AT > {code}");
        line($"  {DataLoad} = LOADADDR(.data);");
        line("");
        line("  /* variables that start at zero, zeroed at start-up */");
        line("  .bss (NOLOAD) : ALIGN(4)");
        line("  {");
        line($"    {BssStart} = .;");
        line(settings.Flash is null
            ? "    *(.bss .bss.* .sbss .sbss.* COMMON)"
            : $"    *(.bss .bss.* .sbss .sbss.* COMMON {FlashPrefix}.bss {FlashPrefix}.bss.* {FlashPrefix}.sbss {FlashPrefix}.sbss.*)");
        line("    /* the VM's stack (the engine \"interpreter\") last, toward the stack's end of RAM */");
        line($"    *({VmStack})");
        line("    . = ALIGN(4);");
        line($"    {BssEnd} = .;");
        line($"  }} > {data}");
        line("");
        if (code != data && !loadedInPlace)
        {
            // the live loader's store (chipsharp_live.h): flash an interpreter firmware keeps uploaded programs in, after
            // everything the image has there; only a firmware with the loader has any, and the image leaves it out
            line($"  /* the live loader's store (an interpreter firmware's): in {code} after the rest, not in the image */");
            line($"  {LiveStore} (NOLOAD) :");
            line("  {");
            line($"    *({LiveStore} {LiveStore}.*)");
            line($"  }} > {code}");
            line($"  ASSERT(SIZEOF({LiveStore}) == 0 || ADDR({LiveStore}) >= {DataLoad} + SIZEOF(.data), \"The live " +
                "loader's store overlaps the starting values of .data.\")");
            line("");
        }

        if (code != data && !loadedInPlace && StorageLayout.Read(target) is { } storage && storage.AfterProgram(target))
        {
            // ChipSharp.Hardware.Storage's area: the flash after the image (whose last bytes are .data's starting values),
            // from the next erase unit on; PROVIDE defines a symbol only for a program that refers to it (one that uses
            // Storage), so every other program's .elf is as it was
            var end = storage.To ?? settings.Code.Region.End;
            var start = $"ALIGN(LOADADDR(.data) + SIZEOF(.data), {Hex(storage.EraseSize)})";
            line($"  /* the storage area (ChipSharp.Hardware.Storage): the rest of {code}, from the first {storage.EraseSize}-byte " +
                "erase unit after the image, defined for a program that uses Storage only */");
            line($"  PROVIDE({StorageLayout.StartSymbol} = " +
                (storage.From is { } from ? $"MAX({Hex(from)}, {start})" : start) + ");");
            line($"  PROVIDE({StorageLayout.EndSymbol} = {Hex(end)});");
            line("");
        }
        else if (settings.RamCode is not null && StorageLayout.Read(target) is { Memory: StorageLayout.EspFlash } espFlash)
        {
            // the ESP8266's (its code runs from the SPI flash through the cache; link.ramCode holds what must not): the
            // storage area starts at the first erase unit after the code, the image's last bytes, an address in the
            // cache's map of the flash; the runtime takes the end from the image's header. PROVIDE: only a program that
            // uses Storage has it
            line($"  /* the storage area's start (ChipSharp.Hardware.Storage): the first {espFlash.EraseSize}-byte erase unit " +
                $"after the code in {code}, defined for a program that uses Storage only */");
            line($"  PROVIDE({StorageLayout.StartSymbol} = ALIGN(ADDR(.text) + SIZEOF(.text), {Hex(espFlash.EraseSize)}));");
            line("");
        }
    }

    /// <summary>
    /// The program's code and constants in a build whose code runs from the flash (<see cref="ChipSettings.Flash"/>): the
    /// sections of the program's own object, which the toolchain renamed with <see cref="FlashPrefix"/>, in the windows the
    /// cache shows the flash at. The code (each function's literals, then the function, on an Xtensa chip) in the code
    /// window from its start; the constants in the constants' window, from its start, or where one MMU entry maps a page of
    /// both windows (<see cref="FlashWindows.SharedPages"/>), from the first page after the code's (at the same place in it
    /// as the code is in its first: ESP-IDF's 0x20, room for the image's headers). The runtime maps them with
    /// <see cref="FlashCodeStart"/> and the other three symbols.
    /// </summary>
    private static void FlashSections(Action<string> line, ChipSettings settings, FlashWindows flash)
    {
        var (code, constants) = (flash.Code.Name, flash.Constants.Name);
        line($"  /* the program's code, from the flash through the cache (link.flash.code){(settings.IsXtensa ? ": each function's literals, then the function" : "")} */");
        line($"  {FlashPrefix}.text :");
        line("  {");
        line($"    {FlashCodeStart} = .;");
        line(settings.IsXtensa
            ? $"    *({FlashPrefix}.literal {FlashPrefix}.literal.* {FlashPrefix}.text {FlashPrefix}.text.*)"
            : $"    *({FlashPrefix}.text {FlashPrefix}.text.*)");
        line("    . = ALIGN(4);");
        line($"    {FlashCodeEnd} = .;");
        line($"  }} > {code}");
        line("");
        var page = FlashWindows.Page;
        var inPage = flash.Code.Region.Origin % page;
        var address = flash.SharedPages
            ? $" {Hex(flash.Constants.Region.Origin)} + ALIGN({FlashCodeEnd} - {Hex(flash.Code.Region.Origin - inPage)}, {Hex(page)})"
            : "";
        line(flash.SharedPages
            ? $"  /* the program's constants, from the flash through the cache (link.flash.constants): one MMU entry maps a page of " +
              "both windows (link.flash.sharedPages), so from the first page after the code's */"
            : "  /* the program's constants, from the flash through the cache (link.flash.constants) */");
        line($"  {FlashPrefix}.rodata{address} :");
        line("  {");
        line($"    {FlashConstantsStart} = .;");
        line($"    *({FlashPrefix}.rodata {FlashPrefix}.rodata.* {FlashPrefix}.srodata {FlashPrefix}.srodata.*)");
        line("    . = ALIGN(4);");
        line($"    {FlashConstantsEnd} = .;");
        line($"  }} > {constants}");
        line("");
    }

    /// <summary>
    /// The sections of an AVR, as avr-gcc's linker script has them: the vectors at the start of flash, the constants read
    /// from flash, the code, then the starting values of .data, with the ordinary constants (.rodata) in RAM.
    /// </summary>
    private static void AvrSections(Action<string> line, string code, string data, ChipSettings settings)
    {
        line($"  /* the interrupt vectors, at the start of {code}: a jump to the reset handler, then one for each interrupt */");
        line($"  .vectors : ALIGN({Hex(settings.VectorAlign)})");
        line("  {");
        line("    KEEP(*(.vectors))");
        line($"  }} > {code}");
        line("");
        line($"  /* the constants read from {code} with LPM (address space 1: .progmem.data), low in {code} as avr-gcc has them */");
        line($"  {AvrFlashConstants} :");
        line("  {");
        line($"    *({AvrFlashConstants} {AvrFlashConstants}.* {AvrFlashConstants}?.*)");
        line($"  }} > {code}");
        line("");
        line("  .text : ALIGN(2)");
        line("  {");
        line("    *(.text .text.*)");
        line("    . = ALIGN(2);");
        line($"  }} > {code}");
        line("");
        line($"  /* variables with a starting value, and the constants an ordinary pointer reads (.rodata): in {data}, " +
            $"their starting values in {code}, copied at start-up */");
        line("  .data :");
        line("  {");
        line($"    {DataStart} = .;");
        line("    *(.data .data.*)");
        line("    *(.rodata .rodata.*)");
        line($"    {DataEnd} = .;");
        line($"  }} > {data} AT > {code}");
        line($"  {DataLoad} = LOADADDR(.data);");
        line("");
        line("  /* variables that start at zero, zeroed at start-up */");
        line("  .bss (NOLOAD) :");
        line("  {");
        line($"    {BssStart} = .;");
        line("    *(.bss .bss.* COMMON)");
        line("    /* the VM's stack (the engine \"interpreter\") last, next to the stack, which grows down toward it as it grows up */");
        line($"    *({VmStack})");
        line($"    {BssEnd} = .;");
        line($"  }} > {data}");
        line("");
    }

    /// <summary>
    /// A "link.head" section: first in <paramref name="region"/> (at <paramref name="address"/> when given), exactly its
    /// size, which the link checks.
    /// </summary>
    private static void Head(Action<string> line, TargetDescription target, HeadSection head, string region, string? address)
    {
        line($"  /* first in {region}, exactly {head.Size} bytes (link.head) */");
        line(address is null ? $"  {head.Name} :" : $"  {head.Name} {address} :");
        line("  {");
        line($"    KEEP(*({head.Name}))");
        line($"  }} > {region}");
        line($"  ASSERT(SIZEOF({head.Name}) == {Hex(head.Size)}, \"Target {target.Name}: section {head.Name} must " +
            $"be exactly {head.Size} bytes (link.head), and it is not.\")");
        line("");
    }

    /// <summary>
    /// How far above the stack's bottom the program stops with "Stack overflow.": room for what may run below the
    /// last function that checks the stack (the functions it calls that check nothing, the runtime's, an interrupt's
    /// handler): a quarter of "link.stack", at most 1 KB, unless the target's "link.stackMargin" says another.
    /// </summary>
    public static ulong StackMargin(ulong stack) => Math.Min(1024UL, stack / 4) & ~7UL;

    private static string Hex(ulong value) =>"0x" + value.ToString("x", CultureInfo.InvariantCulture);
}
