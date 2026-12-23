# How it works

## Layout

| Folder | What it holds |
|---|---|
| `src/ChipSharp.Frontend` | Reads the IL of a compiled C# `.dll`, finds every method the program uses (the whole-program pass), checks it against what ChipSharp compiles (`chipsharp check`), and translates it into TIR |
| `src/ChipSharp.Ir` | TIR (Typed Intermediate Representation), which every code generator reads: its verifier, printer and builder, and in `Optimizations` the value-range analysis and narrowing |
| `src/ChipSharp.Library` | ChipSharp's own C# for library types (`TimeSpan`, `List<T>`, `StringBuilder`, the exceptions, ...), compiled together with the programs that use them |
| `src/ChipSharp.Backend.Llvm` | The `llvm` code generator: TIR in, LLVM IR text out |
| `src/ChipSharp.Backend.C` | The `c` code generator: TIR in, portable C99 out, for the chips that only have a C compiler (SDCC's) and the PC (`host-c`) |
| `src/ChipSharp.Bytecode` | The `bytecode` code generator: TIR in, ChipSharp bytecode out, for the interpreter engine; the opcode table and `chipsharp_bytecode.h` written from it, the image's format, the disassembler, and the reference VM that runs an image on the PC (`host-bytecode`) |
| `src/ChipSharp.Toolchain.Clang` | The `clang` toolchain: LLVM IR and runtime sources in, a linked program out; as the `zig` toolchain, the same with the clang and ld.lld inside Zig (AVR) |
| `src/ChipSharp.Toolchain.Sdcc` | The `sdcc` toolchain: C in, SDCC's Intel HEX (`.ihx`) and map out, for the Padauk and STM8 chips |
| `src/ChipSharp.Simulators` | `chipsim`: the Padauk chips (`Pdk14`: one CPU with a decode table per core, PDK13, PDK14 and PDK15, and a model per chip: the PFS154, the PMS150C, the PFS173, ...), the STM8S103, ESP32-C5 and CH32V003 (`RiscV`), ESP32 and ESP32-S3 (`Xtensa`, `Esp32`), ATmega328P, ATmega32U4 and ATtiny85 (`Avr`: avr8js's CPU and peripherals and `tools/avr-sim`'s chips, ported to C#; [The AVR simulator in chipsim](chipsim-avr.md)), and RP2040 and RP2350 (`Rp2040`, `Rp2350`: rp2040js's and rp2350js's cores and chips, and `Rp2`: `tools/rp2040-sim`'s and `tools/rp2350-sim`'s run.mjs and two-chips.mjs, ported to C#; [The RP2040 and RP2350 simulators in chipsim](chipsim-rp2.md)) simulators, their peripherals, the devices of their buses (`Devices`: every I2C and SPI part of the Pico's and the Uno's simulators, in C#: the LCDs, the DS1307, the MPU-6050, the BMP280, the 74HC595, a loopback, the displays, the W5500, ...), and the command |
| `src/ChipSharp.Chips`, `chips` | Chips as data: the model of a chip's registers, interrupts, pins and memory, its readers (ChipSharp's JSON, CMSIS-SVD, both together), the C headers it writes, and in `Generated` the SDCC chips', the ESP32-C5's, the CH32V003's, the ESP32's and the ESP32-S3's headers; `chips` holds the descriptions (see [A new chip](new-chip.md)) |
| `src/ChipSharp.Image.Esp`, `src/ChipSharp.Flasher.Esptool` | The ESP image (`.bin`: headers, segments, checksum, SHA-256; and its reader) and the flasher that runs esptool on it, with its port detection by USB ids |
| `src/ChipSharp.Runtime.*` | The runtimes, in C: `Shared` (console, text, floats, heap and collector, and `chipsharp_hardware.h`, the hardware contract every chip runtime implements), `Windows` (the PC), `ArmV6M` and `Rp2040` (start-up, UART0, timers, pins, interrupts), `Avr` (any AVR chip's start-up, multiply and divide helpers, soft float), `Atmega328p` (the Uno's pins, Timer1's clock and delays, the pin and timer events, USART0, the TWI, SPI, the ADC and PWM), `Pdk14` (any Padauk PDK14 chip's start-up, interrupt handler and stops, for SDCC), `Padauk` (the Padauk chips' pins, T16's delays and clock, the timer and pin events, PWM, one set of files for every chip, its registers from its target file; mostly assembly), `Stm8` (any STM8 chip's start-up, stops, failures and 64-bit multiply, for SDCC, and the modules a file is cut into), `Stm8s103` (its pins, TIM1's clock, delays and timer event, the pin event, UART1's console and serial port, I2C, SPI, the ADC and TIM2's PWM), `Riscv32` (any 32-bit RISC-V chip's start-up, trap entry and dispatch, 64-bit division, memory functions, soft float, stops; and its E variant, `riscv32e`, with the multiplication and division a core without M lacks), `Esp32c5` (its first steps: the watchdogs, the CLIC's trap mode), `Ch32v003` (its vector table and first steps: INTSYSCR, `mtvec`, the 48 MHz clock), `Xtensa` (any Xtensa chip's start-up, the vectors with the window handlers, the level-1 interrupt and exception entry and its dispatch, the spill of the register windows for the collector, the stops), `Esp32` (the ESP32's first steps, the clock back on the crystal, pins, TIMG0's delays, clock and timer event, the pin event, UART0's console, the three serial ports, I2C, SPI, the ADCs and the LEDC's PWM), `Espressif` (what the ESP32-C5 and the ESP32-S3 share: the start-up, pins, SYSTIMER's delays and clock, the events, the USB Serial/JTAG console, the failures' messages, I2C, SPI and the LEDC) and `Esp32s3` (the S3's first steps, UART0's half of its console, the serial ports and the ADCs) |
| `src/ChipSharp.Image.Uf2`, `src/ChipSharp.Image.Hex`, `src/ChipSharp.Image.Bin`, `src/ChipSharp.Build`, `src/ChipSharp.Cli` | The `.uf2`, `.hex` and `.bin` (the raw flash, from its origin) images, the build pipeline, and the `chipsharp` command |
| `src/ChipSharp.Flasher.*` | The flashers: `Avrdude` (the Uno), `Uf2Copy` (the Pico), `EasyPdkProg` (the PFS154), `Stm8Flash` (the STM8S103), `WchLink` (the CH32V003: wlink and minichlink, through a WCH-LinkE), and `Shared`, what those that run a programmer's tool share (finding and running it, the serial ports and USB devices plugged in, with their interfaces' drivers, asking a device on a serial port) |
| `src/ChipSharp.Hardware` | The library programs reference for pins, timing, the clock, registers, interrupts, serial ports, analog inputs, PWM and the I2C and SPI buses |
| `src/ChipSharp.Components` | Drivers of parts connected to a chip (the character LCD, the 7-segment display, the DS1307 real-time clock, the I2C sensors), plain C# that ChipSharp compiles with the program |
| `src/ChipSharp.Abstractions`, `src/ChipSharp.Targets` | The contracts (code generator, toolchain, image, runtime) and the target files' reader |
| `targets/arch`, `chip`, `board` | Target files |
| `samples`, `examples`, `tests`, `tools/rp2040-sim`, `tools/avr-sim` | See above |

See also: [Samples and examples](../tools/samples-and-examples.md) and [Tests](tests.md), for the last row's "See above".

## The whole program

ChipSharp sees the whole program at once: `Main` and every method it reaches, through calls, virtual calls (rapid type
analysis: only the classes the program makes count), delegates and interrupt handlers. Only those methods are
compiled. A virtual call that one method can answer on every object the variable can hold becomes a plain call, and LLVM
inlines across the whole program. The same pass decides, for each array, string and object, where it can live: an
array that stays in its method is on the stack, one in a static field that never changes is a table in flash, one that
escapes is on the heap; text printed straight away is never made into a string. That is why so much works without a
heap.

**Library substitutes.** Library types are compiled from C# in `src/ChipSharp.Library`: a type marked
`[Substitute(typeof(System.TimeSpan))]` stands for `System.TimeSpan`, and only the members the program reaches are
compiled. The collections, `StringBuilder`, `Array.Sort` and the exceptions are .NET 10's own code ported this way, so
they grow, order, check and fail as .NET does. A new library type is C# there, not compiler code, and its tests compare
it with .NET value by value.

## Text

A string literal is **fixed text**: one constant string object in flash (`src/ChipSharp.Frontend/FixedText.cs`), laid
out as a string on the heap is, so code never needs to know which it has. **Printed text** (`PrintedText.cs`) follows
what C# makes of `$"..."`, `+` and `ToString()` (a `DefaultInterpolatedStringHandler`, or `string.Concat`) on IL's
evaluation stack to the `Console.Write` that prints it, and writes the parts one after another: every hole is worked out
first, in order, like .NET, and no string is made. Text that is kept (stored, returned, measured, passed on) is a
**string** (`Strings.cs`): its length, then its chars, 1 byte each when every char is below U+0100 and 2 bytes (UTF-16)
otherwise, always so, so two equal strings have the same form. A
hole of a DateTime, DateOnly or TimeOnly (`$"{now:HH:mm}"`, `now.ToString("d")` printed) is a part of its own
(`FormattedValues.cs`): its format, known from the IL, becomes a constant span of UTF-16 chars in flash, as any string
literal passed as a `ReadOnlySpan<char>` does, and the struct's own `Print` writes it, a few chars at a time through a
buffer on the stack; kept text calls its `Text`, which makes the string. Reading strings (compare, search, measure, print) needs
no heap; making them is the runtime's C (`chipsharp_string.c`, `chipsharp_string_heap.c`), with .NET's results and
messages. Text is written as UTF-8 on every target.

## Arrays and spans

Every array is the same value wherever the program holds one: the address of its elements and its length, so one method
takes arrays on the stack, in flash, in RAM and on the heap alike. `ArrayEscapeAnalysis` follows each array through
the whole program to decide where it lives (an array on the heap has a header and its length in front of its
elements), and `StackArrayWarnings` warns of one too big for the target's stack; an empty array of each type is one constant object. A span is the same pair, a view of elements that live
elsewhere, so it needs no heap; `SpanEscapeAnalysis` keeps a span of a `stackalloc` or of an array on the stack from
outliving it. `Array.Copy` and the other `System.Array` methods are compiled for each element type
(`ArrayMethods.cs`); `Sort` and `BinarySearch` are .NET's own introsort and binary search, so equal elements end up
where .NET puts them. On a chip without unaligned access, whose `MemoryMarshal.Cast` checks where a span starts, an
array on the stack (`stackalloc`, a `new` of a constant length) is aligned as an object on the heap is, to 8 bytes, so
that a cast of its span to `long` or `double` works there as it does on .NET; on RV32E, whose stack is 4-byte aligned,
LLVM aligns such a frame itself (52 bytes more over the corpora's programs on the CH32V003, at `-O2`).

An inline array (`[InlineArray(N)]`: what C# makes a collection expression into a span with, the arguments of a
`params` span, ChipSharp.Hardware's `Bytes16`) is a struct whose one TIR field is `[N x T]` (`InlineArrays.cs`), a local
like any struct's. Roslyn reaches its elements only through helpers it writes into the program's
`<PrivateImplementationDetails>` (`InlineArrayAsSpan`, `InlineArrayElementRef`, ...), whose bodies use `Unsafe`; no
reference is linked to them (`LibrarySubstitutes.Link`), and `Spans.Call` takes each for what it does: the span of the
field, an element's address, element 0. .NET 10's `InlineArray2<T>` to `InlineArray16<T>` are substitutes in
ChipSharp.Library. `StackBuffers.cs` sums the buffers along the program's calls for the memory report, and
`StackBufferRules.cs` refuses them in a build for the interpreter.

## Math

`Math` and `MathF` are runtime functions in C (`src/ChipSharp.Runtime.Shared/chipsharp_float_math.c` and
`chipsharp_math*.c`) and, for what is more than one function (`Round` to digits, `Clamp`, `Sign`, `DivRem`, ...),
ChipSharp.Library's `Math` and `MathF`, .NET's own C# with its checks and messages. `double.Sin(x)` and generic math
over float types (`T.Sqrt`, `T.Sin`) are the same calls (`src/ChipSharp.Frontend/Generics/FloatMath.cs`).

**Exact functions give .NET's bits.** `Floor`, `Ceiling`, `Truncate`, `Round`, `CopySign`, `BitIncrement`,
`MinMagnitude`, `ILogB`, ... work on the bits with integer operations; `ScaleB`, `IEEERemainder` and the estimates
are .NET's arithmetic step for step; `FusedMultiplyAdd` is musl's exact one, in integers.

**Transcendental functions: one implementation, as near .NET's as measured.** .NET does not compute `Sin` or `Pow`
itself: it calls the C runtime, on Windows the UCRT, on Linux glibc, which are not correctly rounded, so their last bit
differs from each other's. Measured on this project's PC (.NET 10, Windows x64, a processor with FMA3) against musl,
CORE-MATH (correctly rounded) and AMD's library, the UCRT turns out to be AMD's: its reference C for `Asin` ...
`Tanh` gives .NET's bits, `Asinh`, `Acosh` and `Atanh` are formulas over `Log1p` and `Log`, and the rest is assembly
that uses the fused multiply-add, for which musl's functions are the nearest (CORE-MATH's correctly rounded ones are
further: .NET is 1 to 2 ulps from the exact result for a fifth of `Asinh`, `Acosh` and `Cbrt`, and they need 128-bit
integers and a fused multiply-add at every step, slow without an FPU). The share of values whose result has .NET's
bits, over 40,000 to 80,000 values each (the others are 1 ulp away; `Cbrt` and `Math.Cosh`: 2):

| Function | From | `Math` | `MathF` |
|---|---|---|---|
| `Sin`, `Cos`, `Tan` | musl (`MathF.Tan`: AMD) | 98.8, 98.8, 97.1 % | 99.9, 99.9, 99.999 % |
| `Asin`, `Acos`, `Atan`, `Atan2` | AMD | 99.6, 99.8, 99.97, 99.995 % | 99.7, 99.9, 100, 100 % |
| `Sinh`, `Cosh`, `Tanh` | AMD | 99.3, 97.9, 99.8 % | 100, 100, 99.9 % |
| `Asinh`, `Acosh`, `Atanh` | the UCRT's formulas over musl's `Log1p` | 94.4, 88.8, 93.7 % | 93.1, 87.6, 92.3 % |
| `Exp`, `Log`, `Log2`, `Log10`, `Pow` | musl | 99.6, 99.9, 99.7, 99.3, 99.9 % | 99.97, 99.6, 100, 96.9, 99.7 % |
| `Cbrt` | musl | 69.4 % | 69.3 % |

Every function computes with `+ - * /` and integers only, each step rounded as IEEE 754 says and none fused, so the PC
(SSE2) and the Pico (compiler-rt's soft float) compute the same bits: the tests run every function both ways on every
value they try, and the same program prints the same bytes on both. The `MathF` functions use float algorithms
(musl's evaluate a short polynomial in doubles, so that a float result is rounded once).

**0 / 0 stays NaN with clang 23.1.** The InstCombine of LLVM 23.1.0 to 23.1.6 makes `(0.0 / x) * y` a zero when x
is never NaN (an integer made a double), also for x = 0, where .NET prints NaN (fixed on LLVM's main by #202482, not
in release/23.x; clang 22, the Uno's, is right). So the llvm code generator writes a division that may be 0 / 0
(unless the divisor is a constant other than 0 and NaN, or the dividend a constant other than 0) as LLVM's
`llvm.experimental.constrained.fdiv` with the default rounding and exceptions, the same quotient, which that fold does
not look into: LLVM still works it out when both are constants and compiles it as it compiles a division (`divsd`,
`__aeabi_ddiv`, `__divdf3`). The samples' code is as large as with a plain division, and the PC as fast; such a
division is only no longer hoisted out of a loop. The C code generator calls a function clang does not inline for it
(with clang only: `host-c`). `ZeroByZeroTests` checks it on the PC through both code generators, on the Pico and on
the ESP32-C5; `tests/upstream/llvm-23-fdiv-zero-by-zero` has the reproducer and the text for LLVM.

A program links only the
functions it calls; on the Pico, beyond the soft-float routines, and the cycles of a call at 125 MHz:

| Family | Flash | Cycles |
|---|---|---|
| `Floor`, `Round` to digits by a `MidpointRounding` | 0.2 KB, 0.4 KB | 107 (`Floor`) |
| `Math.Sin` / `MathF.Sin` (with the reduction of huge arguments) | 8.6 KB / 8.0 KB | 11,500 / 7,000 |
| `Math.Exp` / `MathF.Exp` | 3.0 KB / 1.4 KB | 7,100 / 4,500 |
| `Math.Log`, `Math.Atan2`, `Math.Sinh`, `Math.Cbrt` | 5.5, 5.9, 3.1, 0.9 KB | 8,200 (`Log`), 11,600 (`Atan2`) |
| `Math.Pow` / `MathF.Pow` | 8.7 KB / 2.3 KB | 23,200 / 10,000 |
| `Math.Sqrt`, `Math.FusedMultiplyAdd` | in the float math, 2.0 KB | 1,700 (`Sqrt`) |

Licenses: musl's functions are MIT (with the notices of Sun's fdlibm, Arm's optimized routines and, for `fmaf`,
David Schultz's BSD license), AMD's are BSD-3-Clause; each file has its notices, and [THIRD-PARTY-NOTICES.txt](../../THIRD-PARTY-NOTICES.txt)
lists every third-party piece ChipSharp ships (compiler-rt, the Pico SDK's boot2, musl, AMD's library, .NET's code).

## Narrowing

On an 8-bit AVR an `int` operation takes four registers and four instructions, and the IL C# compiles to widens every
byte and short to an int32. ChipSharp puts the arithmetic back in 8 or 16 bits where that gives C#'s result exactly
(`src/ChipSharp.Ir/Optimizations`), once the IL is translated to TIR, for the targets whose `narrowing` capability is on
(by default those with 2-byte pointers): the code for the Pico and the PC is what it was.

**Value ranges.** `TirRangeAnalysis` proves an interval for every integer: from constants, the small types loads and
conversions make (a `byte` is 0 to 255), masks, shifts, divisions, the elements of constant tables, the length of an
array or span (no more than the target's largest memory has bytes: 32,256 on the Uno) and the branches taken (where
`i < 7` is true, i is at most 6). Loops are followed until nothing changes, a range that keeps growing jumping to the
function's next constant, and two more passes take back what the jumps gave away; a function only the program calls
gets the ranges its callers pass, and they get the range it returns. `nint`, whose width only the target knows, has no
range, so a module narrows alike for every target.

**The rules** (`TirNarrowing`). A variable whose every value fits 8 or 16 bits becomes that wide. `+ - * & | ^` and `<<`
are done in N bits when their result fits: their low bits depend only on the operands' low bits, so they wrap alike.
`>>`, division and remainder need the operands to fit too, and never the smallest value divided by -1; a signed division
of values that are never negative is the unsigned one. A comparison is done in N bits when both sides fit, read the same
way: two bytes compared as signed are compared unsigned, an sbyte compared with `200u` takes 16 bits. Where the full value
is needed (a call, memory, an index, a return) it is extended back, exactly. Where narrowing would cost more than it
saves it is not done: an operation narrows narrow operands only (but a multiplication, division or shift, which the AVR
calls helpers or loops for), and a comparison with a value cut from a wider one, such as an array's length, stays wide,
so that LLVM still sees that the check of that index against that length always passes.

**What it gives.** On the Uno the samples' code takes 5% less flash (22,300 bytes instead of 23,550), and none more:
ForLoops 310 bytes instead of 588, Primes 460 instead of 554, LookupTables 1,876 instead of 2,270. On the Pico it would
save 0.6% in all but make some programs larger (the traffic lights by 140 bytes), so it stays off there. The tests run
programs with every small type and operator, written by hand and generated, narrowed on the PC, the simulated Pico and
the Uno, and compare them with .NET; `CHIPSHARP_NARROWING=on` runs the whole suite narrowed (only the tests that compare
TIR text then differ).

## Generics

Like C++ templates (and like .NET itself for structs), ChipSharp makes a copy of a generic method or type for each list
of type arguments the program uses (`src/ChipSharp.Frontend/Generics`): `Program.Max<int>` is a method of its own, and
the generic code itself is never compiled. Through `T`, an instance does what code written for its type does, with no
boxing: a constrained call on a struct calls the struct's own method, generic math is the operation itself. Over
classes too each instance is a class of its own, with its own descriptor and .NET's name (``Box`1[Program+Lane]``):
measured on the Pico, one shared copy over `object`, as .NET shares, would be larger (each caller casts what it gets
back), and LLVM inlines the instances' methods into their callers anyway.

## Objects, virtual calls and interfaces

An object starts with its header, the address of its type's **descriptor** (in flash: size, where its references are,
its base, its .NET name, its virtual method table and interface map), then its fields, its base classes' first
(`src/ChipSharp.Ir/TirTypeDescriptor.cs`). A virtual call loads the header and calls through the table: two loads and
an indirect call. An interface call finds the interface in the object's interface map (a short scan) and calls through
its table. `is`, `as` and casts walk the class's bases or look in the interface map. Each class the program makes has
tables only for the slots that can run two methods or more.

A **delegate** is an object of 16 bytes on the Pico: header, target, method address, and the list of a multicast
delegate. Every invocation is the same four instructions: a null check, two loads, one indirect call. A **box** is an
object of the class `T (boxed)`, its header and the value, with .NET's `ToString`, `Equals` and `GetHashCode` for the
value; in generic code over values, a box whose test the type argument decides is folded away, as .NET's JIT does. A
`Nullable<T>` is a struct, so it needs no heap. A **record** is a class or struct like any other; what C# generates for
it compiles as the program's own code, with ChipSharp's `StringBuilder` for its `ToString` and **type objects**
(`typeof(X)`: one constant object per type in flash, 24 bytes on the Pico) for its `EqualityContract`.

## try/finally, throw and collections

In a program without a `catch`, before anything reads a method's IL its `finally` regions become plain branches
(`src/ChipSharp.Frontend/TryFinally.cs`), so a `finally` runs when its `try` block is left normally, and a `throw` calls
the library's `Exceptions.Thrown.Unhandled`, which prints `Unhandled exception. ` and the exception's `ToString()` and
stops the program. A program with a `catch` (or a `when` filter) on a target with a heap is compiled in catch mode
(`src/ChipSharp.Frontend/ExceptionFrames.cs`): try blocks set up handler frames with the runtime's `chipsharp_try_enter`
(`src/ChipSharp.Runtime.Shared/chipsharp_catch.c`), a `throw` calls `Exceptions.Thrown.Throw`, and the runtime's own
failures become .NET's exceptions through `Exceptions.Failures`; fault handlers run on an exception's way to its catch.
A program without a `catch` builds to the same bytes as before catch mode existed. The exceptions are library substitutes with .NET 10's messages, and so are `List<T>`,
`Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>` and `Stack<T>` (`src/ChipSharp.Library/Collections`), which
enumerate in .NET's order whatever the hash codes are. A `T[]` is an `IList<T>` and the rest through the library's
`SzArray<T>`, .NET's SZArrayHelper, with the array as `this`. `Comparer<T>.Default` of a class that is not comparable
is .NET's ObjectComparer: two such objects stop the program with its `ArgumentException`, which a sort wraps in .NET's
`InvalidOperationException`, as .NET does. In a program without a `catch`, a fault
handler (C# puts one around an iterator's body, to dispose it when an exception leaves it) never runs, as an exception
stops the program: no `leave` goes through it.

A **tuple** is a `System.ValueTuple<...>`, whose library substitute (`src/ChipSharp.Library/ValueTuple.cs`) is a generic
struct laid out as .NET's: its elements are public fields, which C# reads and writes itself, so naming, deconstructing,
`==` and `switch` need no heap, and `Equals`, `CompareTo` and `GetHashCode` compare the elements as the default comparers
do, with no comparer object and no box, so a tuple is a dictionary key at no cost of its own. A **collection
expression** into a list is C#'s `CollectionsMarshal.SetCount` and `AsSpan`, and a spread copies through spans: a span
of strings or objects is a span like any other, whose pointer into the middle of the array's elements keeps the array
alive through the conservative scan of the stack; a spread of a sequence is `Enumerable.ToList` or `ToArray`.

## Bytecode

The interpreter engine runs a program as **ChipSharp bytecode**: TIR made into a compact stack code
(`src/ChipSharp.Bytecode`), run by a small VM in C that is flashed once with the chip's runtime and calls the same
hardware contract. The **opcode table** (`OpcodeTable`, 233 opcodes) is the single source of truth, as the hardware
contract is: each opcode's byte, its operands (a fixed number of bytes each, little-endian), its stack effect, the TIR it
serves and its meaning; `chipsharp_bytecode.h`, the C VM's view of it (X-macro lists of the opcodes, the operand formats,
the stable lists of externals and data symbols, every offset of the image), is written from it, and a test keeps the two
the same. The operand stack holds untagged 32-bit cells: an i64, an f64 and an 8-byte address take two, a struct as
many as hold it; every opcode says how wide what it takes is.

**The image** (`BytecodeFormat`, a `.csbc` file) is a 20-byte header (magic `CSBC`, version, flags, length, CRC-32,
entry method), an info block of counts and sizes, then the method table, the externals (each the index of a runtime
function in a stable, append-only list, `BytecodeAbi`, and its signature), the runtime's data it names
(`chipsharp_string_type`), the interrupt handlers, the relocations of the constant data's addresses, the static roots, the
statics' initial values, a pool of 8-byte constants, the constant data and the code. An image under 64 KB takes the
small form, with 16-bit fields. The data is laid out as the native code generators lay it out (`TirLayout`, the type
descriptors), so the runtime's C reads the program's objects and strings as it reads a native program's.

**The emitter** writes each block without moving anything that reads or writes memory: a value used where the stack
has it stays there (DUP for a second or third use), constants, parameters, addresses and slots not written in between
are made again where they are used, the rest go to the frame's temporaries; a compare that only a branch uses is a
compare-and-branch, a store whose address comes after its value takes it on top. ChipSharp.Frontend's helpers become
opcodes (the checked divisions, an array's index check), a slot that copies a parameter or another slot is that one,
small straight methods are put in their callers and leave the image. **The reference VM** (`ReferenceVm`, in C#) runs an
image on the PC, with the runtime's functions ported to C#, and checks each method's stack against its entry; the backend
conformance suite runs every program of every corpus through it (`host-bytecode`), the tests every sample made bytecode
for the Pico, and they print what .NET prints.

**Density.** A program's bytecode against its own native code (its LLVM IR compiled alone with the chip's flags; the VM
and the runtime are the fixed part of each): on the CH32V003 at `-Os`, the 9 examples' code is 1.8 times smaller (the
median 2.0), their whole images 1.2 times smaller than native code and data; over the 94 corpus programs the chip takes,
1.4 and 1.1 (LLVM folds the corpora's constant inputs away). On the Pico, 1.5 and 1.0 for the examples, 1.3 and 1.0 for
the corpora.

## The heap and the collector

The collector (`chipsharp_heap.c`) marks in a bitmap of its own, so an interrupt handler that reads an object during a
collection sees it as it was, and only garbage, which no handler reaches, becomes free. The stack and the registers are
read conservatively; so that a stale word does not keep garbage alive, the collector zeroes the stack its own frames are
about to use, the code generator starts every stack slot at zero, and `GC.Collect()` clears the callee-saved registers
first. Small objects are carved one after another from a free block; one of 256 bytes or more takes the smallest free
block that holds it. On the PC the heap is 256 MB taken from Windows at the start (its pages only when touched). On a
chip, a function in a cycle of calls, or with 256 bytes of stack or more, compares the stack pointer with
`__chipsharp_stack_limit` (1 KB above the stack's bottom) when it starts, and below it says `Stack overflow.` from a stack
of its own (`src/ChipSharp.Backend.Llvm/LlvmStackChecks.cs`). One with 256 bytes of arrays or more is two functions in the
`.ll`: `Program_Fill` asks for the room of the arrays while the stack pointer is still its caller's, and then calls
`Program_Fill.frame`, which has them. So an array too big for the stack stops the program before anything below the stack
is written. The second part stays out of line, so LLVM sees the constants of a call in it only when they are constants
in the `.ll` too (it passes them on before it inlines anything): an array value of constants is written as one, for a
call of `Array.Make` with constants. The C code generator does the same split for the STM8
(`src/ChipSharp.Backend.C/CStackChecks.cs`; see [its page](../targets/pfs154-stm8s103.md)).

A struct or an array of 128 bytes or more (32 on an AVR) is no value of LLVM's in the `.ll` but bytes in memory
(`src/ChipSharp.Backend.Llvm/LlvmMemoryValues.cs`): copied with `memcpy`, passed and returned by its address, as a copy of
the caller's. As a value LLVM would have a register for each element: a struct of 128 bytes with a text in it, passed around,
took eight times the flash, and clang takes minutes over one of a few KB. A copy from or to
memory that others can reach (a static field, an array, an object, a `ref`) has a fence on both sides, inline assembly with no
instruction: LLVM drops copies it finds needless, and cannot see that an interrupt handler may write the original next.

A function that copies such structs stays one, as LLVM removes most of the copies once it has inlined the function: it checks
the stack pointer in its own frame before it writes there, and so do the functions that call it, whose frame then has the
copies LLVM left. In a program with a heap `Main` is not inlined into `chipsharp_entry` then: the heap is set up there first.
