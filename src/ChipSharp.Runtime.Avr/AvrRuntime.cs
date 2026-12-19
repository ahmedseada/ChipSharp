using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.Avr;

/// <summary>
/// The runtime parts every AVR chip (ATmega328P, ATmega32U4, ATmega2560, ATtiny85, AVR Dx, ...) shares, as
/// freestanding C and assembly that the toolchain compiles with the program:
/// <list type="bullet">
/// <item><see cref="HardwareContract.HeaderFileName"/>: the hardware contract (src/ChipSharp.Runtime.Shared), the
/// functions every chip's runtime provides, which every chip runtime's C file includes.</item>
/// <item><see cref="StartupFileName"/>: the reset handler <c>chipsharp_reset</c>, which clears r1 (the zero register
/// compiled code counts on), puts the stack at the end of RAM, copies .data (with .rodata) from flash, zeroes .bss and
/// jumps to <c>chipsharp_start</c>.</item>
/// <item><see cref="RuntimeFileName"/>: <c>chipsharp_start</c>, which runs <c>chipsharp_chip_init</c> (empty unless the
/// chip's runtime defines it), turns interrupts on and runs <c>chipsharp_entry</c>; and how a program stops:
/// <c>chipsharp_halt</c> when it has ended (interrupts off, SLEEP forever) and <c>chipsharp_halt_failure</c> when it
/// failed (interrupts off, BREAK, then SLEEP forever), both after <c>chipsharp_before_halt</c>, a chip runtime's hook
/// (a console sends what it still holds).</item>
/// <item><see cref="MultiplyFileName"/> and <see cref="DivideFileName"/>: the functions LLVM calls for what AVR has no
/// instruction for, with avr-gcc's names and registers: 32- and 64-bit multiplication (8- and 16-bit too on a chip
/// without MUL), and the division and remainder of 8- to 64-bit values (__udivmodqi4 ... __moddi3).</item>
/// <item><see cref="MemoryFileName"/>: memcpy, memmove, memset and memcmp, which work on RAM, and
/// <c>chipsharp_memcpy_flash</c>, a memcpy from flash (LLVM calls memcpy for a copy from addrspace(1) too, which would
/// read RAM: such a copy must call this one).</item>
/// <item>Float math in software: <see cref="CompilerRt"/>, the very compiler-rt files the armv6m runtime ships, which on
/// AVR define the plain names LLVM calls (__addsf3, __muldf3, __ltdf2, __fixdfsi, __floatsidf, ...): float and double
/// exactly as IEEE 754 rounds them, as .NET does. AVR's clang makes double 32 bits unless told otherwise: the target's
/// clang flags must have -mdouble=64 (the runtime's C stops with an error without it). With them, fmod (C#'s % on
/// floats) and the Math methods of <see cref="FloatMathFileName"/> and <see cref="MathFileNames"/>, shared with the
/// other runtimes.</item>
/// <item><see cref="StringFileName"/> and <see cref="ExceptionsFileName"/>, shared with the other runtimes: what reads
/// strings and chars (a literal's chars in flash too), int.Parse, and the text of the exceptions a substitute stops
/// with.</item>
/// <item><see cref="FailuresFileName"/>: what an index outside an array (and the other failures .NET throws an
/// exception for) does on a chip whose runtime says nothing: the failure stop. Weak, so a chip runtime with a console
/// replaces them; and <c>chipsharp_stack_overflow</c>, for the code generator's stack checks.</item>
/// <item><see cref="VectorsFileName"/>, written for the target (<see cref="Vectors"/>): the interrupt vector table
/// (section .vectors), as many entries as the chip's <see cref="VectorsSetting"/> says, with weak handlers a chip runtime
/// or a program replaces, avr-libc's names: <c>__vector_1</c> (INT0 on the ATmega328P) to <c>__vector_25</c>.</item>
/// </list>
/// The sources use the symbols of the linker script the toolchain writes for chips (__chipsharp_data_start,
/// __chipsharp_stack_top, ...: see <see cref="StartupFileName"/>). A chip's runtime adds its own files to these; on its
/// own, this runtime runs a program that only computes. The linker keeps only the functions a program uses.
/// </summary>
public sealed class AvrRuntime : IArchRuntime
{
    public const string StartupFileName = "avr_startup.S";

    /// <summary>The C file with chipsharp_start and the two ways a program stops.</summary>
    public const string RuntimeFileName = "avr_runtime.c";

    public const string MultiplyFileName = "avr_multiply.S";
    public const string DivideFileName = "avr_divide.S";
    public const string MemoryFileName = "avr_memory.S";

    /// <summary>The C file with the weak failure functions (ChipSharp_Runtime_IndexOutOfRange and friends).</summary>
    public const string FailuresFileName = "avr_failures.c";

    /// <summary>The C file with fmod and the Math methods (src/ChipSharp.Runtime.Shared).</summary>
    public const string FloatMathFileName = "chipsharp_float_math.c";

    /// <summary>
    /// The C files with the transcendental functions of Math and MathF (src/ChipSharp.Runtime.Shared, shared with the
    /// other runtimes): ChipSharp's entry points, and the functions they call from musl and from AMD's math library.
    /// </summary>
    public static IReadOnlyList<string> MathFileNames { get; } =
        ["chipsharp_math.c", "chipsharp_math_musl.c", "chipsharp_math_amd.c"];

    /// <summary>Strings (src/ChipSharp.Runtime.Shared): their descriptors, and what reads them and chars.</summary>
    public const string StringFileName = "chipsharp_string.c";

    /// <summary>The text of the exceptions of the library's substitutes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ExceptionsFileName = "chipsharp_exceptions.c";

    /// <summary>The assembly file with the vector table, which <see cref="InterruptEntry"/> writes for the target.</summary>
    public const string VectorsFileName = "avr_vectors.S";

    /// <summary>
    /// The target setting with the number of entries of the chip's vector table, the reset vector included, e.g. 26 on
    /// the ATmega328P.
    /// </summary>
    public const string VectorsSetting = "vectors";

    public string Name => "avr";

    /// <summary>
    /// The reset handler, the start and the stops, the compiler's helper functions and float math, strings, the
    /// failures.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            Source(HardwareContract.HeaderFileName),
            Source(StartupFileName), Source(RuntimeFileName), Source(MultiplyFileName), Source(DivideFileName),
            Source(MemoryFileName), .. CompilerRt.Sources(), Source(FloatMathFileName), .. MathFileNames.Select(Source),
            Source(StringFileName), Source(ExceptionsFileName), Source(FailuresFileName),
        ]);
    }

    /// <summary>The vector table, as many entries as the target's <see cref="VectorsSetting"/> says.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([new GeneratedFile(VectorsFileName, Vectors(target.Name, VectorCount(target)))]);
    }

    /// <summary>Nothing: an AVR program makes a step atomic by turning interrupts off around it.</summary>
    public RuntimeSources Atomics(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([]);
    }

    /// <summary>The number of entries of the target's vector table, from its <see cref="VectorsSetting"/>.</summary>
    public static int VectorCount(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var setting = target.Setting(VectorsSetting) ?? throw new ChipSharpException(
            $"Target '{target.Name}': '{VectorsSetting}' is missing: the number of entries of the chip's interrupt vector " +
            "table, the reset vector included (26 on the ATmega328P), from its datasheet.");
        return int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count is >= 1 and <= 128
            ? count
            : throw new ChipSharpException(
                $"Target '{target.Name}': '{VectorsSetting}' is \"{setting}\"; it must be the number of entries of the " +
                "chip's interrupt vector table, from 1 to 128 (26 on the ATmega328P).");
    }

    /// <summary>
    /// The assembly of a vector table of <paramref name="count"/> entries: entry 0 jumps to <c>chipsharp_reset</c>,
    /// entry n to <c>__vector_&lt;n&gt;</c> (avr-libc's name: a <c>signal</c> handler by that name needs no other), weak,
    /// which is <c>chipsharp_unhandled_interrupt</c> (the failure stop) unless something defines it.
    /// </summary>
    public static string Vectors(string target, int count)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var text = new StringBuilder()
            .Append("// ChipSharp runtime for AVR chips: the interrupt vector table of target '").Append(target).Append("', ")
            .Append(count.ToString(CultureInfo.InvariantCulture)).Append(" entries (its \"").Append(VectorsSetting)
            .Append("\"), written by the avr runtime.\n")
            .Append("""
                //
                // The table is at the start of flash (section .vectors, which the linker script puts first). Entry 0 is the
                // reset vector; entry n is the chip's interrupt n, as the datasheet numbers them less one (1 is INT0 on the
                // ATmega328P, 13 TIMER1_OVF, 16 TIMER0_OVF, 18 USART_RX). Each entry jumps to chipsharp_reset or to
                // __vector_<n>, avr-libc's name: with JMP, two words, on a chip with more than 8 KB of flash, with RJMP, one
                // word, on a smaller one, as the chip's table is laid out. A chip runtime, or a program's [Interrupt] method,
                // handles interrupt n by defining __vector_<n> (an AVR interrupt handler, __attribute__((signal)) in C: it
                // saves what it changes, SREG too, and returns with RETI). Every one nobody defines is
                // chipsharp_unhandled_interrupt, which stops the program as a failure does: an interrupt was turned on with
                // nothing to handle it, and the chip would come back to it again and again.

                #if defined(__AVR_HAVE_JMP_CALL__)
                #define VECTOR jmp
                #else
                #define VECTOR rjmp
                #endif

                    .section .vectors, "ax", @progbits
                    .global chipsharp_vectors
                chipsharp_vectors:
                    VECTOR chipsharp_reset

                """);
        for (var n = 1; n < count; n++)
        {
            text.Append("    VECTOR ").Append(Handler(n)).Append('\n');
        }

        text.Append("    .size chipsharp_vectors, . - chipsharp_vectors\n\n");
        for (var n = 1; n < count; n++)
        {
            var handler = Handler(n);
            text.Append("    .weak ").Append(handler).Append('\n')
                .Append("    .set ").Append(handler).Append(", chipsharp_unhandled_interrupt\n");
        }

        return text.Append("""

                    .section .text.chipsharp_unhandled_interrupt, "ax", @progbits
                    .global chipsharp_unhandled_interrupt
                    .type chipsharp_unhandled_interrupt, @function
                chipsharp_unhandled_interrupt:
                    VECTOR chipsharp_halt_failure
                    .size chipsharp_unhandled_interrupt, . - chipsharp_unhandled_interrupt

                """).ToString().ReplaceLineEndings("\n");
    }

    /// <summary>The handler of interrupt <paramref name="number"/> (entry <paramref name="number"/> of the table): avr-libc's name.</summary>
    public static string Handler(int number) => "__vector_" + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="DivideFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(AvrRuntime), fileName));

    /// <summary>The C file of the storage area in the data EEPROM (Storage), for a program that uses it.</summary>
    public const string StorageFileName = "avr_storage.c";

    /// <summary>The header <see cref="StorageFileName"/> takes the chip's EEPROM from, which <see cref="Storage"/> writes.</summary>
    public const string StorageChipFileName = "avr_storage_chip.h";

    /// <summary>
    /// The storage area's files for an AVR chip (a program that uses ChipSharp.Hardware.Storage has them, through the chip
    /// runtime's IStorageRuntime): <see cref="StorageChipFileName"/>, with EECR's data address <paramref name="eecr"/>
    /// (EEDR, EEARL and EEARH follow it) and the EEPROM's <paramref name="size"/> in bytes, and <see cref="StorageFileName"/>.
    /// </summary>
    public static RuntimeSources Storage(string chip, int eecr, int size)
    {
        ArgumentException.ThrowIfNullOrEmpty(chip);
        var text = string.Create(CultureInfo.InvariantCulture, $$"""
            // ChipSharp runtime for the AVRs: the {{chip}}'s data EEPROM for avr_storage.c, written by the chip's runtime
            // (AvrRuntime.Storage).
            #ifndef AVR_STORAGE_CHIP_H
            #define AVR_STORAGE_CHIP_H

            #define AVR_EECR 0x{{eecr:x2}}         // EECR's data address; EEDR, EEARL and EEARH follow it
            #define AVR_EEPROM_SIZE {{size}}    // the EEPROM's bytes

            #endif

            """).ReplaceLineEndings("\n");
        return new RuntimeSources([new GeneratedFile(StorageChipFileName, text), Source(StorageFileName)]);
    }

    /// <summary>The C file of the bit streams (ChipSharp.Hardware.Bitstream): Open and Write, which pick a loop.</summary>
    public const string BitstreamFileName = "avr_bitstream.c";

    /// <summary>The assembly file of the bit streams' loops, counted in the clock's cycles.</summary>
    public const string BitstreamLoopsFileName = "avr_bitstream.S";

    /// <summary>The header both take the chip's and the board's facts from, which <see cref="Bitstream"/> writes.</summary>
    public const string BitstreamChipFileName = "avr_bitstream_chip.h";

    /// <summary>
    /// The furthest each of a loop's four times (a 0's high and low, a 1's high and low) may be from the times
    /// Bitstream.Open asks for, in nanoseconds: 150, the tolerance of the earlier WS2812B's table and the SK6812's (each
    /// time ± 150 ns; Ws2812.cs cites both).
    /// </summary>
    public const int BitstreamToleranceNanoseconds = 150;

    /// <summary>A loop that writes the port with OUT (1 cycle: AVR Instruction Set Manual, DS40002198C, Table 6-84).</summary>
    public const int StoreOut = 1;

    /// <summary>A loop that writes the port with ST through Z (2 cycles on AVRe and AVRe+: Table 6-116).</summary>
    public const int StoreSt = 2;

    /// <summary>
    /// The times each loop is made nearest to, in nanoseconds (a 0's high, a 1's high, a bit): ChipSharp.Components'
    /// Ws2812Pin's two timings, the WS2812B-V5's and the SK6812's (300, 625, 1250) and the earlier WS2812B's (400, 800,
    /// 1250).
    /// </summary>
    public static IReadOnlyList<(string Name, int ZeroHigh, int OneHigh, int Period)> BitstreamTimings { get; } =
        [("V5", 300, 625, 1250), ("CLASSIC", 400, 800, 1250)];

    /// <summary>
    /// The bit streams' files for an AVR chip's runtime (its <see cref="IArchRuntime.Startup"/> has them; the linker leaves
    /// them out of a program that does not call Bitstream): <see cref="BitstreamChipFileName"/>, written from the chip
    /// (<paramref name="chip"/>, as the messages name it: "ATmega328P"), the board's clock
    /// (<paramref name="clockHz"/>), its ports (<paramref name="ports"/>: each port's PINx data address, DDRx and
    /// PORTx after it), the pin numbers its runtime knows (0 to <paramref name="pinCount"/> - 1, which the chip runtime's
    /// <c>chipsharp_pin_port</c> maps to a port and a bit; on a chip with one port, <paramref name="pinMask"/> instead, a C
    /// function that gives a pin's mask, 0 for none: the ATtiny85's chipsharp_pin_mask), and from the target's "boardName",
    /// "pinFunctions.bitstream" (or "pin") and "pinNames"; <see cref="BitstreamFileName"/> and
    /// <see cref="BitstreamLoopsFileName"/>. At a clock no loop is counted for (<see cref="BitstreamLoopsFor"/>), the
    /// header says so and Bitstream.Open stops the program, saying why; chipsharp check refuses Bitstream at such a clock
    /// before (the chip's "bitstream.clockHz").
    /// </summary>
    public static RuntimeSources Bitstream(TargetDescription target, string chip, long clockHz, IReadOnlyList<int> ports,
        int pinCount, string? pinMask = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrEmpty(chip);
        ArgumentNullException.ThrowIfNull(ports);
        return new RuntimeSources(
        [
            new GeneratedFile(BitstreamChipFileName, BitstreamHeader(target, chip, clockHz, ports, pinCount, pinMask)),
            Source(BitstreamFileName),
            Source(BitstreamLoopsFileName),
        ]);
    }

    /// <summary>
    /// The times of one of the bit streams' loops, in cycles of the clock: a 0 high for <paramref name="ZeroHigh"/>, a 1
    /// for <paramref name="OneHigh"/>, a bit (its high and its low) <paramref name="Bit"/>.
    /// </summary>
    public sealed record BitstreamShape(int ZeroHigh, int OneHigh, int Bit)
    {
        /// <summary>The four times in nanoseconds at <paramref name="clockHz"/>: a 0's high and low, a 1's high and low.</summary>
        public (double ZeroHigh, double ZeroLow, double OneHigh, double OneLow) Nanoseconds(long clockHz)
        {
            var cycle = 1e9 / clockHz;
            return (ZeroHigh * cycle, (Bit - ZeroHigh) * cycle, OneHigh * cycle, (Bit - OneHigh) * cycle);
        }

        /// <summary>
        /// The largest distance of the four times from those of <paramref name="zeroHigh"/>, <paramref name="oneHigh"/>
        /// and <paramref name="period"/> nanoseconds, at <paramref name="clockHz"/>.
        /// </summary>
        public double Error(long clockHz, int zeroHigh, int oneHigh, int period)
        {
            var (zh, zl, oh, ol) = Nanoseconds(clockHz);
            return new[]
            {
                Math.Abs(zh - zeroHigh), Math.Abs(zl - (period - zeroHigh)), Math.Abs(oh - oneHigh), Math.Abs(ol - (period - oneHigh)),
            }.Max();
        }
    }

    /// <summary>
    /// A clock's loops: how they write the port (<see cref="StoreOut"/>, a loop for each port; <see cref="StoreSt"/>,
    /// one for every port) and the shape of each of <see cref="BitstreamTimings"/>, in order.
    /// </summary>
    public sealed record BitstreamLoops(int Store, IReadOnlyList<BitstreamShape> Shapes);

    /// <summary>
    /// The loop's shape nearest <paramref name="zeroHigh"/>, <paramref name="oneHigh"/> and <paramref name="period"/>
    /// nanoseconds at <paramref name="clockHz"/>, for a loop whose writes take <paramref name="store"/> cycles: the one
    /// whose largest distance of its four times is the least (the first such in order of the bit, the 0's high, the 1's
    /// high), and within <see cref="BitstreamToleranceNanoseconds"/>; null when none is. The shape fits avr_bitstream.S's
    /// unrolled loop, which does, between the write of a bit's high and that of its level, one MOV, so a 0's high is at
    /// least store + 1 cycles; between the level and the low an SBRC and a MOV (store + 2 more); and between the low and
    /// the next bit's high, at the byte's last bit, a BREQ not taken and an RJMP (store + 3 more): a bit is at least 3 *
    /// store + 6 cycles. (The assembler makes the smaller loop of a bit at a time instead where the shape leaves it room:
    /// at 16 and 16.5 MHz.)
    /// </summary>
    public static BitstreamShape? NearestShape(long clockHz, int store, int zeroHigh, int oneHigh, int period)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(clockHz, 1);
        var cycle = 1e9 / clockHz;
        var longest = (int)Math.Ceiling((period + BitstreamToleranceNanoseconds) / cycle);
        BitstreamShape? best = null;
        var least = double.MaxValue;
        for (var bit = 3 * store + 6; bit <= longest; bit++)
        {
            for (var zero = store + 1; zero <= bit - 2 * store - 5; zero++)
            {
                for (var one = zero + store + 2; one <= bit - store - 3; one++)
                {
                    var shape = new BitstreamShape(zero, one, bit);
                    var error = shape.Error(clockHz, zeroHigh, oneHigh, period);
                    if (error < least - 1e-9)
                    {
                        least = error;
                        best = shape;
                    }
                }
            }
        }

        return least <= BitstreamToleranceNanoseconds ? best : null;
    }

    /// <summary>
    /// The loops for a clock of <paramref name="clockHz"/> on a chip with one port (<paramref name="onePort"/>: OUT, one
    /// loop of each timing) or more: ST through Z, one loop of each timing for every port, when that makes the same
    /// times as OUT would (ST takes a cycle more: at 16 MHz it does), else OUT, a loop of each timing for each port (at 8
    /// MHz: a bit of 10 cycles leaves no room for ST's). Null when no loop makes a timing within
    /// <see cref="BitstreamToleranceNanoseconds"/> (below some 7 MHz).
    /// </summary>
    public static BitstreamLoops? BitstreamLoopsFor(long clockHz, bool onePort)
    {
        IReadOnlyList<BitstreamShape>? Shapes(int store)
        {
            var shapes = BitstreamTimings.Select(t => NearestShape(clockHz, store, t.ZeroHigh, t.OneHigh, t.Period)).ToList();
            return shapes.All(shape => shape is not null) ? [.. shapes.Select(shape => shape!)] : null;
        }

        var outShapes = Shapes(StoreOut);
        if (outShapes is null)
        {
            return null;
        }

        var stShapes = onePort ? null : Shapes(StoreSt);
        return stShapes is not null && stShapes.SequenceEqual(outShapes)
            ? new BitstreamLoops(StoreSt, stShapes)
            : new BitstreamLoops(StoreOut, outShapes);
    }

    /// <summary>
    /// <see cref="BitstreamChipFileName"/> for <paramref name="target"/> (see <see cref="Bitstream"/>): the chip, the board
    /// and its pins as the messages name them, the pin numbers, the clock, the loops' store, ports and shapes (in cycles
    /// for the loops, in nanoseconds for Open's choice), or AVR_BITSTREAM_NONE.
    /// </summary>
    public static string BitstreamHeader(TargetDescription target, string chip, long clockHz, IReadOnlyList<int> ports,
        int pinCount, string? pinMask = null)
    {
        if (pinMask is not null && ports.Count != 1)
        {
            throw new ArgumentException("A pin's mask alone finds its port on a chip with one port.", nameof(pinMask));
        }

        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ports);
        string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
        static string CString(string text) =>
            "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        var board = target.Setting("boardName") is { Length: > 0 } boardName ? "the " + boardName : $"the target '{target.Name}'";
        var pins = PinList(target, "bitstream") ?? PinList(target, "pin") ?? [.. Enumerable.Range(0, pinCount)];
        var clock = Megahertz(clockHz);
        var text = new StringBuilder()
            .Append("// avr bit streams: written by the ").Append(chip).Append(" runtime for target '").Append(target.Name)
            .Append("' (AvrRuntime.Bitstream), from its \"clockHz\", \"boardName\", \"pinFunctions.bitstream\" and \"pinNames\".\n\n")
            .Append("#ifndef AVR_BITSTREAM_CHIP_H\n#define AVR_BITSTREAM_CHIP_H\n\n")
            .Append("// the chip, the board and its bit streams' pins, the clock, as the messages name them\n")
            .Append("#define AVR_BITSTREAM_CHIP ").Append(CString(chip)).Append('\n')
            .Append("#define AVR_BITSTREAM_BOARD ").Append(CString(board)).Append('\n')
            .Append("#define AVR_BITSTREAM_PINS ").Append(CString(PinsText(target, pins))).Append('\n')
            .Append("#define AVR_BITSTREAM_CLOCK ").Append(CString(clock)).Append("\n\n")
            .Append("// the pin numbers the runtime knows, 0 to PIN_COUNT - 1 (chipsharp_pin_port says which are pins)\n")
            .Append("#define AVR_BITSTREAM_PIN_COUNT ").Append(Number(pinCount)).Append('\n');
        if (pinMask is not null)
        {
            text.Append("// a pin's mask in the chip's one port (AVR_BITSTREAM_PORT0), 0 for none\n")
                .Append("#define AVR_BITSTREAM_PIN_MASK ").Append(pinMask).Append('\n');
        }

        text.Append("// the ports, each its PINx's data address (PORTx is 2 after it, at I/O address PINx + 2 - 0x20)\n")
            .Append("#define AVR_BITSTREAM_PORTS ").Append(Number(ports.Count)).Append('\n');
        for (var i = 0; i < ports.Count; i++)
        {
            text.Append("#define AVR_BITSTREAM_PORT").Append(Number(i)).Append(" 0x")
                .Append(ports[i].ToString("x2", CultureInfo.InvariantCulture)).Append('\n');
        }

        var loops = BitstreamLoopsFor(clockHz, ports.Count == 1);
        if (loops is null)
        {
            return text.Append("\n// no loop makes a WS2812's bits at this clock: Bitstream.Open stops the program\n")
                .Append("#define AVR_BITSTREAM_NONE 1\n\n#endif\n").ToString();
        }

        text.Append("\n// how the loops write the port: 2, ST through Z, one loop of each timing for every port; 1, OUT, one for each\n")
            .Append("// port above\n")
            .Append("#define AVR_BITSTREAM_STORE ").Append(Number(loops.Store)).Append('\n');
        text.Append("\n// the loops' shapes, each a 0's high, a 1's high and a bit in cycles of the clock, and in nanoseconds; the ")
            .Append("first nearest\n// the WS2812B-V5's and SK6812's times (300, 625, 1250 ns), the other the earlier WS2812B's (400, 800, 1250)\n");
        var described = new List<string>();
        for (var i = 0; i < BitstreamTimings.Count; i++)
        {
            var (name, _, _, _) = BitstreamTimings[i];
            var shape = loops.Shapes[i];
            var (zh, _, oh, _) = shape.Nanoseconds(clockHz);
            var bitNs = shape.Bit * 1e9 / clockHz;
            long Ns(double value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
            text.Append("#define AVR_BITSTREAM_").Append(name).Append(' ').Append(Number(shape.ZeroHigh)).Append(", ")
                .Append(Number(shape.OneHigh)).Append(", ").Append(Number(shape.Bit)).Append('\n')
                .Append("#define AVR_BITSTREAM_").Append(name).Append("_ZERO_NS ").Append(Number(Ns(zh))).Append('\n')
                .Append("#define AVR_BITSTREAM_").Append(name).Append("_ONE_NS ").Append(Number(Ns(oh))).Append('\n')
                .Append("#define AVR_BITSTREAM_").Append(name).Append("_BIT_NS ").Append(Number(Ns(bitNs))).Append('\n');
            described.Add($"{Number(Ns(zh))}, {Number(Ns(oh))} and {Number(Ns(bitNs))} ns");
        }

        return text.Append("// as the messages give them: zeroHigh, oneHigh and period\n")
            .Append("#define AVR_BITSTREAM_TIMES ").Append(CString(string.Join(" or ", described)))
            .Append("\n\n#endif\n").ToString();
    }

    /// <summary>A clock in MHz as the messages give it: "16 MHz", "16.5 MHz", "8 MHz".</summary>
    public static string Megahertz(long hertz) =>
        (hertz / 1e6).ToString("0.###", CultureInfo.InvariantCulture) + " MHz";

    /// <summary>The target's "pinFunctions.<paramref name="key"/>", a list of pin numbers; null when it has none.</summary>
    private static List<int>? PinList(TargetDescription target, string key) =>
        target.Settings["pinFunctions"]?[key] is JsonArray list
            && list.All(pin => pin is JsonValue value && value.TryGetValue(out int _))
            ? [.. list.Select(pin => pin!.GetValue<int>())]
            : null;

    /// <summary>
    /// The pins as the messages name them, by the target's "pinNames", a run of three or more as one, "and" before the
    /// last: "pins 0 to 19 (D0 to A5)", "pins 0 to 4 (PB0 to PB4)".
    /// </summary>
    public static string PinsText(TargetDescription target, IReadOnlyList<int> pins)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(pins);
        var names = target.Settings["pinNames"] as JsonArray;
        string Number(int pin) => pin.ToString(CultureInfo.InvariantCulture);
        string? Name(int pin) =>
            names is not null && pin < names.Count && names[pin] is JsonValue value
                && value.TryGetValue(out string? name) && name.Length > 0 ? name : null;
        string One(int pin) => Name(pin) is { } name ? $"{Number(pin)} ({name})" : Number(pin);
        var parts = new List<string>();
        for (var i = 0; i < pins.Count;)
        {
            var end = i;
            while (end + 1 < pins.Count && pins[end + 1] == pins[end] + 1)
            {
                end++;
            }

            parts.AddRange(end - i >= 2
                ? [Name(pins[i]) is { } first && Name(pins[end]) is { } last
                    ? $"{Number(pins[i])} to {Number(pins[end])} ({first} to {last})"
                    : $"{Number(pins[i])} to {Number(pins[end])}"]
                : pins.Skip(i).Take(end - i + 1).Select(One));
            i = end + 1;
        }

        return parts.Count switch
        {
            0 => "none",
            1 when pins.Count == 1 => "pin " + parts[0],
            1 => "pins " + parts[0],
            _ => $"pins {string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
        };
    }
}
