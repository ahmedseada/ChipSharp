# The interpreter against native: what the VM costs

Measured on 2026-11-29 with the compiler, runtimes and targets of m8/cleanup (the VM's 2-byte-pointer images fixed, the
VM's stack last in RAM on the Uno and the CH32V003), by the measurement command (see the README's
[Measurements](../../../README.md#measurements) and [Interpreter mode](../../../README.md#interpreter-mode-experimental)):

```powershell
dotnet tests\ChipSharp.Tests\bin\Release\net10.0\ChipSharp.Tests.dll measure --engines native,interpreter --chips pico,uno,stm8,esp32c5,ch32v003
```

Every target at its shipped flags, the interpreter built as `chipsharp build --engine interpreter` builds it (the VM with
the handlers of the program's own opcodes, the bytecode in flash; not a firmware for live upload). The verdict, from the
tables below: a fixed cost of 5 to 10 KB of flash, a build never the smaller on the Pico, the ESP32-C5 and the CH32V003
(on the Uno and the STM8S103 only from programs that do not fit them natively either), 6.8 to 15 times slower, and 63
programs that fit natively that no longer fit; none too big natively fits with it. (examples/pico-clock's interpreted
run was stopped after 20 minutes of rp2040js: it runs, slowly, in the live upload tests.) The full rows are the
command's measurements\measurements.csv (git-ignored); run it again to compare an engine with these.

Sizes in bytes as the build reports them (flash: code, constants and the starting values of the variables; the ESP32-C5's
image in its SRAM; the PC's .exe), split by ld.lld's map (SDCC's map and objects on the STM8S103) into the program's own
code, constants and data, the runtime's, and an engine's VM and bytecode. Cycles are CPU cycles of the chip's simulated
clock (Pico 125 MHz in rp2040js, Uno 16 MHz in avr8js, STM8S103 16 MHz, ESP32-C5 and CH32V003 48 MHz in chipsim), counted
from the first instruction of `chipsharp_entry` (the start-up before it, the warm-up, is left out) to the end;
**compute** cycles leave out the runtime's waits for the console, the serial ports and buses (the same bytes for every
engine) and its delays. A *compute* program ends without waiting for time; a *timed* one waits (or is an example, run
for a 2 s window with its circuit's devices). The PC has no simulated clock: its time is the fastest of three runs on
the wall clock. Stack: the deepest the stack pointer went in the run. A program too big for a chip is linked with
more memory to measure what it needs, and not run.

## Per chip: native

| Chip | Programs | Ran | Too big | Unsupported | Failed | Flash: median, max | Program's own (median) | Runtime (median) | Static RAM: median, max | Stack: median, max | Compute cycles: geomean, median (compute programs) | Start-up cycles (median) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| pico | 172 | 172 | 0 | 0 | 0 | 6.9 KB, 45.7 KB | 865 B | 6.1 KB | 34 B, 1.2 KB | 304 B, 39.3 KB | 72.0 k, 59.5 k | 551 |
| uno | 166 | 94 | 6 | 66 | 0 | 3.7 KB, 26.0 KB | 523 B | 2.5 KB | 36 B, 662 B | 139 B, 1.2 KB | 71.2 k, 73.1 k | 280 |
| stm8 | 164 | 57 | 13 | 94 | 0 | 3.8 KB, 7.8 KB | 876 B | 3.0 KB | 19 B, 122 B | 139 B, 964 B | 69.5 k, 48.3 k | 135 |
| esp32c5 | 167 | 167 | 0 | 0 | 0 | 7.1 KB, 44.3 KB | 905 B | 6.1 KB | 340 B, 1.5 KB | 224 B, 39.2 KB | 17.7 k, 15.5 k | 1181 |
| ch32v003 | 168 | 97 | 5 | 65 | 1 | 3.3 KB, 15.6 KB | 254 B | 2.6 KB | 48 B, 704 B | 120 B, 1.1 KB | 42.0 k, 31.8 k | 282 |

### What does not fit (24)

| Chip | Program | Flash needed | Of | Static RAM + stack kept | Of |
|---|---|---:|---:|---:|---:|
| uno | TimeSpan/Members | 113.7 KB | 31.5 KB | 533 B | 2.0 KB |
| uno | samples/MathFunctions | 95.3 KB | 31.5 KB | 578 B | 2.0 KB |
| uno | ArrayMethods/Sorting | 73.8 KB | 31.5 KB | 582 B | 2.0 KB |
| uno | DateTime/Text | 57.4 KB | 31.5 KB | 578 B | 2.0 KB |
| uno | Chips/MathFunctions | 49.3 KB | 31.5 KB | 578 B | 2.0 KB |
| uno | DateTime/Members | 39.5 KB | 31.5 KB | 578 B | 2.0 KB |
| stm8 | ArrayMethods/Extremes | 22.1 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Narrowing/Random1 | 17.7 KB | 8.0 KB | 279 B | 1.0 KB |
| stm8 | Narrowing/Random2 | 16.1 KB | 8.0 KB | 279 B | 1.0 KB |
| stm8 | ArrayMethods/WithoutHeap | 15.5 KB | 8.0 KB | 299 B | 1.0 KB |
| stm8 | GenericClasses/Library | 14.0 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Uno/Text | 13.2 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Narrowing/Edges | 12.5 KB | 8.0 KB | 279 B | 1.0 KB |
| stm8 | samples/LookupTables | 10.9 KB | 8.0 KB | 303 B | 1.0 KB |
| stm8 | samples/Spans | 10.1 KB | 8.0 KB | 276 B | 1.0 KB |
| stm8 | Chips/Dates | 9.7 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Arrays/ElementTypes | 9.3 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Chips/Floats | 9.2 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Structs/Large | 8.8 KB | 8.0 KB | 917 B | 1.0 KB |
| ch32v003 | samples/MathFunctions | 44.0 KB | 16.0 KB | 560 B | 2.0 KB |
| ch32v003 | TimeSpan/Members | 41.5 KB | 16.0 KB | 576 B | 2.0 KB |
| ch32v003 | ArrayMethods/Sorting | 36.0 KB | 16.0 KB | 568 B | 2.0 KB |
| ch32v003 | DateTime/Text | 30.6 KB | 16.0 KB | 560 B | 2.0 KB |
| ch32v003 | DateTime/Members | 18.4 KB | 16.0 KB | 560 B | 2.0 KB |

### Failed, or printed otherwise than .NET (7)

| Chip | Program | Status | Why |
|---|---|---|---|
| pico | ArrayMethods/Extremes | ok, prints otherwise |  |
| uno | Spans/Bytes | ok, prints otherwise |  |
| uno | StaticFields/EveryType | ok, prints otherwise |  |
| uno | StaticFields/Initializers | ok, prints otherwise |  |
| stm8 | StaticFields/EveryType | ok, prints otherwise |  |
| stm8 | StaticFields/Initializers | ok, prints otherwise |  |
| ch32v003 | Arrays/BigArrays | run-failed, prints otherwise | stopped: the program hit a breakpoint (ebreak) at pc 0x08000558, as a runtime does on a fatal error |

### Timed programs and examples: the CPU's load

Measured apart from the compute programs: the compute cycles of their window, as a share of the cycles the window had. Saturated: busy all the window (a Main that spins while interrupts do the work), whatever the engine; the load is of the others.

| Chip | Programs | Saturated | Window (median) | Compute cycles (median) | Load: median, max |
|---|---:|---:|---:|---:|---:|
| pico | 13 | 2 | 2000 ms | 16.9 k | 0.0%, 0.1% |
| uno | 7 | 2 | 2000 ms | 39.7 k | 0.1%, 1.2% |
| stm8 | 5 | 0 | 2000 ms | 30.9 k | 0.1%, 0.5% |
| esp32c5 | 8 | 1 | 2000 ms | 17.2 k | 0.0%, 0.0% |
| ch32v003 | 9 | 1 | 2000 ms | 30.5 k | 0.0%, 0.1% |

### pico: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | TimeSpan/Members | 45.7 KB | 36.0 KB | 9.7 KB | | Collections/Garbage | 177.18 M | 21.63 M | 155.55 M |
| 2 | Tuples/Collections | 44.9 KB | 21.2 KB | 23.6 KB | | TimeSpan/Members | 59.29 M | 397.1 k | 58.90 M |
| 3 | samples/MathFunctions | 43.7 KB | 3.9 KB | 39.7 KB | | samples/HeapArrays | 48.53 M | 3507.2 k | 45.03 M |
| 4 | Collections/Lists | 41.9 KB | 23.1 KB | 18.7 KB | | samples/Collections | 31.13 M | 9695.9 k | 21.43 M |
| 5 | Tuples/CollectionExpressions | 39.1 KB | 19.9 KB | 19.0 KB | | Classes/Survivors | 26.16 M | 2519.0 k | 23.64 M |
| 6 | Collections/Arrays | 38.8 KB | 21.8 KB | 16.9 KB | | Delegates/Churn | 25.60 M | 3336.7 k | 22.26 M |
| 7 | Collections/Dictionaries | 36.1 KB | 17.9 KB | 18.1 KB | | GenericClasses/Garbage | 25.47 M | 3257.5 k | 22.21 M |
| 8 | Collections/Sets | 34.8 KB | 18.5 KB | 16.2 KB | | samples/Classes | 25.37 M | 2197.5 k | 23.17 M |
| 9 | ArrayMethods/Sorting | 32.0 KB | 23.0 KB | 9.0 KB | | samples/Text | 22.09 M | 290.3 k | 21.80 M |
| 10 | Records/Builders | 31.3 KB | 10.1 KB | 21.1 KB | | samples/GenericClasses | 20.46 M | 1682.4 k | 18.78 M |

### uno: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | TimeSpan/Members (too big) | 113.7 KB | 92.3 KB | 21.4 KB | | samples/Fibonacci | 13.23 M | 13.20 M | 20.7 k |
| 2 | samples/MathFunctions (too big) | 95.3 KB | 7.7 KB | 87.7 KB | | samples/Primes | 3973.1 k | 472.7 k | 3500.5 k |
| 3 | ArrayMethods/Sorting (too big) | 73.8 KB | 55.4 KB | 18.4 KB | | samples/FloatMath | 3537.6 k | 61.4 k | 3476.2 k |
| 4 | DateTime/Text (too big) | 57.4 KB | 41.3 KB | 16.1 KB | | Generics/Math | 2124.4 k | 3016 | 2121.3 k |
| 5 | Chips/MathFunctions (too big) | 49.3 KB | 361 B | 48.9 KB | | Spans/Bytes | 1577.0 k | 2931 | 1574.1 k |
| 6 | DateTime/Members (too big) | 39.5 KB | 23.7 KB | 15.9 KB | | Narrowing/Edges | 1271.2 k | 94.8 k | 1176.4 k |
| 7 | examples/uno-lcd-clock | 26.0 KB | 16.7 KB | 9.3 KB | | Narrowing/Random1 | 1059.6 k | 225.0 k | 834.6 k |
| 8 | samples/TimeSpans | 22.4 KB | 1.9 KB | 20.5 KB | | Text/WriteAndWriteLine | 969.6 k | 431 | 969.2 k |
| 9 | samples/FloatMath | 17.3 KB | 682 B | 16.7 KB | | Uno/Copies | 894.3 k | 1863 | 892.4 k |
| 10 | Tuples/Basics | 13.9 KB | 5.6 KB | 8.3 KB | | Narrowing/Random2 | 804.9 k | 136.3 k | 668.6 k |

### stm8: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | ArrayMethods/Extremes (too big) | 22.1 KB | 18.0 KB | 4.0 KB | | samples/Fibonacci | 12.96 M | 12.93 M | 32.8 k |
| 2 | Narrowing/Random1 (too big) | 17.7 KB | 15.1 KB | 2.6 KB | | samples/Primes | 3474.1 k | 733.1 k | 2741.0 k |
| 3 | Narrowing/Random2 (too big) | 16.1 KB | 13.5 KB | 2.6 KB | | samples/Unsigned | 564.8 k | 261 | 564.6 k |
| 4 | ArrayMethods/WithoutHeap (too big) | 15.5 KB | 10.8 KB | 4.7 KB | | Chips/Longs | 537.7 k | 975 | 536.7 k |
| 5 | GenericClasses/Library (too big) | 14.0 KB | 10.9 KB | 3.1 KB | | samples/FactorialLong | 495.2 k | 10.2 k | 485.0 k |
| 6 | Uno/Text (too big) | 13.2 KB | 981 B | 12.3 KB | | samples/BitOps | 488.1 k | 1111 | 487.0 k |
| 7 | Narrowing/Edges (too big) | 12.5 KB | 9.6 KB | 2.8 KB | | StaticFields/EveryType | 442.2 k | 706 | 441.5 k |
| 8 | samples/LookupTables (too big) | 10.9 KB | 2.9 KB | 8.1 KB | | Structs/PassingAndReturning | 346.7 k | 37.4 k | 309.3 k |
| 9 | samples/Spans (too big) | 10.1 KB | 7.0 KB | 3.1 KB | | Structs/Layout | 297.9 k | 1007 | 296.8 k |
| 10 | Chips/Dates (too big) | 9.7 KB | 5.1 KB | 4.5 KB | | samples/Arithmetic | 297.2 k | 281 | 297.0 k |

### esp32c5: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | samples/MathFunctions | 44.3 KB | 4.2 KB | 40.0 KB | | Collections/Garbage | 54.61 M | 14.20 M | 40.42 M |
| 2 | Tuples/Collections | 44.1 KB | 22.4 KB | 21.6 KB | | Classes/Survivors | 17.05 M | 2100.7 k | 14.95 M |
| 3 | Collections/Lists | 41.1 KB | 24.3 KB | 16.7 KB | | samples/Classes | 16.43 M | 1731.8 k | 14.70 M |
| 4 | TimeSpan/Members | 40.1 KB | 28.4 KB | 11.7 KB | | Delegates/Churn | 11.78 M | 2011.8 k | 9768.4 k |
| 5 | Tuples/CollectionExpressions | 34.8 KB | 19.1 KB | 15.6 KB | | GenericClasses/Garbage | 10.78 M | 1996.4 k | 8787.0 k |
| 6 | ArrayMethods/Sorting | 34.4 KB | 24.3 KB | 10.1 KB | | samples/Collections | 9512.9 k | 5497.9 k | 4015.0 k |
| 7 | Collections/Arrays | 33.2 KB | 19.5 KB | 13.7 KB | | TimeSpan/Members | 8277.5 k | 235.7 k | 8041.8 k |
| 8 | Collections/Dictionaries | 32.8 KB | 17.9 KB | 14.8 KB | | samples/GenericClasses | 8221.5 k | 1092.7 k | 7128.8 k |
| 9 | DateTime/Text | 31.2 KB | 21.4 KB | 9.7 KB | | samples/Text | 6553.4 k | 184.5 k | 6368.9 k |
| 10 | Collections/Sets | 29.7 KB | 16.7 KB | 13.0 KB | | samples/Delegates | 6199.6 k | 562.2 k | 5637.4 k |

### ch32v003: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | samples/MathFunctions (too big) | 44.0 KB | 4.2 KB | 39.8 KB | | samples/Fibonacci | 6736.5 k | 6727.7 k | 8805 |
| 2 | TimeSpan/Members (too big) | 41.5 KB | 30.3 KB | 11.2 KB | | samples/Primes | 3765.5 k | 113.2 k | 3652.3 k |
| 3 | ArrayMethods/Sorting (too big) | 36.0 KB | 26.6 KB | 9.4 KB | | Spans/Bytes | 2045.0 k | 1324 | 2043.7 k |
| 4 | DateTime/Text (too big) | 30.6 KB | 22.0 KB | 8.6 KB | | Generics/Math | 2002.9 k | 2442 | 2000.5 k |
| 5 | DateTime/Members (too big) | 18.4 KB | 9.9 KB | 8.4 KB | | Text/WriteAndWriteLine | 1689.7 k | 389 | 1689.3 k |
| 6 | Chips/MathFunctions | 15.6 KB | 235 B | 15.3 KB | | Narrowing/Random1 | 1467.6 k | 76.2 k | 1391.3 k |
| 7 | examples/ch32v003-lcd-clock | 11.1 KB | 4.4 KB | 6.7 KB | | PrintedText/Interpolations | 1166.9 k | 482 | 1166.4 k |
| 8 | samples/FloatMath | 8.6 KB | 394 B | 8.2 KB | | Narrowing/Random2 | 1073.0 k | 45.7 k | 1027.4 k |
| 9 | samples/PrintedText | 8.4 KB | 1.7 KB | 6.7 KB | | Uno/Copies | 924.2 k | 561 | 923.6 k |
| 10 | Generics/Math | 8.0 KB | 2.5 KB | 5.5 KB | | samples/FloatMath | 716.6 k | 19.3 k | 697.4 k |

### The chips against the Pico

Geometric means of the ratios, over the corpus programs that ran on both (compute cycles: the compute programs).

| Chip | Programs | Flash | Program's own flash | Compute cycles | Time (cycles / clock) |
|---|---:|---:|---:|---:|---:|
| uno | 87 | 1.13× | 2.15× | 2.62× | 20.49× |
| stm8 | 52 | 1.37× | 4.94× | 5.37× | 41.99× |
| esp32c5 | 159 | 0.94× | 0.96× | 0.25× | 0.64× |
| ch32v003 | 88 | 0.91× | 0.95× | 1.54× | 4.01× |

## Per chip: interpreter

| Chip | Programs | Ran | Too big | Unsupported | Failed | Flash: median, max | Program's own (median) | Runtime (median) | Static RAM: median, max | Stack: median, max | Compute cycles: geomean, median (compute programs) | Start-up cycles (median) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| pico | 172 | 170 | 0 | 0 | 2 | 16.0 KB, 68.3 KB | 1.8 KB | 9.0 KB | 16.2 KB, 22.8 KB | 392 B, 1.1 KB | 479.3 k, 331.8 k | 18.2 k |
| uno | 166 | 84 | 15 | 65 | 2 | 9.8 KB, 31.3 KB | 20 B | 5.2 KB | 1.1 KB, 1.5 KB | 120 B, 1021 B | 494.4 k, 434.3 k | 6562 |
| stm8 | 164 | 20 | 51 | 93 | 0 | 6.8 KB, 8.0 KB | 419 B | 2.3 KB | 553 B, 761 B | 99 B, 160 B | 449.2 k, 251.7 k | 2805 |
| esp32c5 | 167 | 166 | 0 | 0 | 1 | 15.3 KB, 66.0 KB | 1.9 KB | 8.1 KB | 48.6 KB, 55.1 KB | 272 B, 1.0 KB | 264.1 k, 176.6 k | 50.6 k |
| ch32v003 | 168 | 80 | 22 | 65 | 1 | 8.4 KB, 15.5 KB | 672 B | 3.9 KB | 1.1 KB, 1.5 KB | 200 B, 968 B | 242.6 k, 204.0 k | 2425 |

### What does not fit (88)

| Chip | Program | Flash needed | Of | Static RAM + stack kept | Of |
|---|---|---:|---:|---:|---:|
| uno | samples/MathFunctions | 109.6 KB | 31.5 KB | 2.3 KB | 2.0 KB |
| uno | Chips/MathFunctions | 60.9 KB | 31.5 KB | 1.6 KB | 2.0 KB |
| uno | ArrayMethods/Sorting | 60.1 KB | 31.5 KB | 1.6 KB | 2.0 KB |
| uno | TimeSpan/Members | 52.9 KB | 31.5 KB | 1.6 KB | 2.0 KB |
| uno | DateTime/Text | 49.9 KB | 31.5 KB | 3.9 KB | 2.0 KB |
| uno | Generics/Math | 48.6 KB | 31.5 KB | 1.6 KB | 2.0 KB |
| uno | DateTime/Members | 41.6 KB | 31.5 KB | 2.6 KB | 2.0 KB |
| uno | samples/FloatMath | 37.4 KB | 31.5 KB | 1.5 KB | 2.0 KB |
| uno | Generics/Methods | 37.0 KB | 31.5 KB | 1.6 KB | 2.0 KB |
| uno | Structs/Floats | 37.0 KB | 31.5 KB | 1.6 KB | 2.0 KB |
| uno | Generics/Types | 36.7 KB | 31.5 KB | 1.8 KB | 2.0 KB |
| uno | examples/uno-lcd-clock | 36.0 KB | 31.5 KB | 3.0 KB | 2.0 KB |
| uno | samples/TimeSpans | 35.1 KB | 31.5 KB | 1.6 KB | 2.0 KB |
| uno | samples/PrintedText | 28.0 KB | 31.5 KB | 2.1 KB | 2.0 KB |
| uno | Structs/Large | 8.6 KB | 31.5 KB | 2.2 KB | 2.0 KB |
| stm8 | Uno/Text | 19.8 KB | 8.0 KB | 1.0 KB | 1.0 KB |
| stm8 | ArrayMethods/Extremes | 18.5 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | ArrayMethods/WithoutHeap | 18.4 KB | 8.0 KB | 889 B | 1.0 KB |
| stm8 | samples/LookupTables | 17.5 KB | 8.0 KB | 969 B | 1.0 KB |
| stm8 | Chips/Floats | 16.4 KB | 8.0 KB | 825 B | 1.0 KB |
| stm8 | Narrowing/Random1 | 15.7 KB | 8.0 KB | 817 B | 1.0 KB |
| stm8 | Chips/Dates | 15.4 KB | 8.0 KB | 1.1 KB | 1.0 KB |
| stm8 | samples/Spans | 15.0 KB | 8.0 KB | 1.1 KB | 1.0 KB |
| stm8 | Narrowing/Random2 | 14.8 KB | 8.0 KB | 817 B | 1.0 KB |
| stm8 | GenericClasses/Library | 14.7 KB | 8.0 KB | 833 B | 1.0 KB |
| stm8 | examples/stm8-lcd | 13.7 KB | 8.0 KB | 887 B | 1.0 KB |
| stm8 | examples/stm8-traffic-light | 13.5 KB | 8.0 KB | 1.0 KB | 1.0 KB |
| stm8 | samples/TrafficLights | 12.9 KB | 8.0 KB | 1.1 KB | 1.0 KB |
| stm8 | examples/stm8-serial | 12.7 KB | 8.0 KB | 1.0 KB | 1.0 KB |
| stm8 | Chips/Text | 12.5 KB | 8.0 KB | 1.0 KB | 1.0 KB |
| stm8 | Narrowing/Edges | 12.0 KB | 8.0 KB | 817 B | 1.0 KB |
| stm8 | Chips/Values | 11.9 KB | 8.0 KB | 857 B | 1.0 KB |
| stm8 | StaticArrays/ComputedElements | 11.8 KB | 8.0 KB | 1001 B | 1.0 KB |
| stm8 | Chips/Generics | 11.5 KB | 8.0 KB | 825 B | 1.0 KB |
| stm8 | samples/Logit | 11.5 KB | 8.0 KB | 833 B | 1.0 KB |
| stm8 | Chips/Spans | 11.3 KB | 8.0 KB | 825 B | 1.0 KB |
| stm8 | PrintedText/SideEffects | 11.2 KB | 8.0 KB | 969 B | 1.0 KB |
| stm8 | samples/Arrays | 11.1 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | StaticArrays/Buffer | 10.8 KB | 8.0 KB | 905 B | 1.0 KB |
| stm8 | Structs/References | 10.8 KB | 8.0 KB | 817 B | 1.0 KB |
| stm8 | Arrays/ElementTypes | 10.8 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | StaticArrays/Tables | 10.6 KB | 8.0 KB | 841 B | 1.0 KB |
| stm8 | samples/Structs | 10.4 KB | 8.0 KB | 825 B | 1.0 KB |
| stm8 | Arrays/Loops | 10.0 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | samples/VendingMachine | 9.7 KB | 8.0 KB | 833 B | 1.0 KB |
| stm8 | Structs/PassingAndReturning | 9.6 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | Structs/Large | 9.4 KB | 8.0 KB | 1.4 KB | 1.0 KB |
| stm8 | Arrays/StructsAndReferences | 9.3 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | Structs/Layout | 9.2 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | Arrays/Indexes | 9.1 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | samples/BitOps | 9.1 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | samples/Gcd | 9.1 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | Chips/Tables | 9.0 KB | 8.0 KB | 833 B | 1.0 KB |
| stm8 | samples/Arithmetic | 9.0 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | Structs/Enums | 8.9 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | samples/StaticFields | 8.9 KB | 8.0 KB | 849 B | 1.0 KB |
| stm8 | Structs/Members | 8.6 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | StaticFields/StaticReadonly | 8.6 KB | 8.0 KB | 825 B | 1.0 KB |
| stm8 | Chips/Longs | 8.6 KB | 8.0 KB | 825 B | 1.0 KB |
| stm8 | Structs/StaticFields | 8.6 KB | 8.0 KB | 857 B | 1.0 KB |
| stm8 | Arrays/Callees | 8.5 KB | 8.0 KB | 849 B | 1.0 KB |
| stm8 | samples/ForLoops | 8.4 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | Arrays/BigArrays | 8.4 KB | 8.0 KB | 809 B | 1.0 KB |
| stm8 | StaticFields/EveryType | 8.4 KB | 8.0 KB | 849 B | 1.0 KB |
| stm8 | StaticArrays/WrittenByCallees | 8.4 KB | 8.0 KB | 833 B | 1.0 KB |
| stm8 | StaticFields/Initializers | 8.0 KB | 8.0 KB | 841 B | 1.0 KB |
| ch32v003 | samples/MathFunctions | 53.7 KB | 16.0 KB | 2.4 KB | 2.0 KB |
| ch32v003 | ArrayMethods/Sorting | 44.8 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | TimeSpan/Members | 39.0 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | DateTime/Text | 35.9 KB | 16.0 KB | 4.1 KB | 2.0 KB |
| ch32v003 | DateTime/Members | 28.4 KB | 16.0 KB | 2.6 KB | 2.0 KB |
| ch32v003 | Generics/Math | 27.4 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | Tuples/Basics | 24.0 KB | 16.0 KB | 1.7 KB | 2.0 KB |
| ch32v003 | Chips/MathFunctions | 24.0 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | Generics/Methods | 22.6 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | Generics/Types | 21.8 KB | 16.0 KB | 1.8 KB | 2.0 KB |
| ch32v003 | samples/TimeSpans | 21.2 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | examples/ch32v003-lcd-clock | 20.5 KB | 16.0 KB | 2.2 KB | 2.0 KB |
| ch32v003 | Structs/Floats | 19.6 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | samples/FloatMath | 19.6 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | Spans/Bytes | 18.1 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | samples/PrintedText | 18.0 KB | 16.0 KB | 2.1 KB | 2.0 KB |
| ch32v003 | Uno/Copies | 17.7 KB | 16.0 KB | 1.7 KB | 2.0 KB |
| ch32v003 | ArrayMethods/WithoutHeap | 17.1 KB | 16.0 KB | 1.7 KB | 2.0 KB |
| ch32v003 | Chips/Floats | 17.1 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | StaticArrays/ElementTypes | 16.3 KB | 16.0 KB | 1.6 KB | 2.0 KB |
| ch32v003 | samples/Generics | 16.2 KB | 16.0 KB | 1.7 KB | 2.0 KB |
| ch32v003 | Structs/Large | 8.2 KB | 16.0 KB | 2.2 KB | 2.0 KB |

### Failed, or printed otherwise than .NET (10)

| Chip | Program | Status | Why |
|---|---|---|---|
| pico | ArrayMethods/Extremes | ok, prints otherwise |  |
| pico | Arrays/BigArrays | run-failed, prints otherwise | stopped: the program hit a breakpoint (bkpt #0) at pc 0x10001600, e.g. a division by zero |
| pico | examples/pico-clock | run-failed | the simulator ran for more than 20 minutes |
| uno | Arrays/BigArrays | run-failed, prints otherwise | stopped: the program hit a breakpoint (break) at pc 0x17b2, e.g. a division by zero |
| uno | Spans/Bytes | ok, prints otherwise |  |
| uno | StaticFields/EveryType | ok, prints otherwise |  |
| uno | StaticFields/Initializers | ok, prints otherwise |  |
| uno | Tuples/Basics | run-failed, prints otherwise | stopped: the program hit a breakpoint (break) at pc 0x58c2, e.g. a division by zero |
| esp32c5 | Arrays/BigArrays | run-failed, prints otherwise | stopped: the program hit a breakpoint (ebreak) at pc 0x40800c84, as a runtime does on a fatal error |
| ch32v003 | Arrays/BigArrays | run-failed, prints otherwise | stopped: the program hit a breakpoint (ebreak) at pc 0x08000e8c, as a runtime does on a fatal error |

### Timed programs and examples: the CPU's load

Measured apart from the compute programs: the compute cycles of their window, as a share of the cycles the window had. Saturated: busy all the window (a Main that spins while interrupts do the work), whatever the engine; the load is of the others.

| Chip | Programs | Saturated | Window (median) | Compute cycles (median) | Load: median, max |
|---|---:|---:|---:|---:|---:|
| pico | 12 | 2 | 2000 ms | 203.9 k | 0.1%, 0.8% |
| uno | 6 | 2 | 2000 ms | 513.6 k | 1.6%, 9.9% |
| stm8 | 2 | 0 | 1999 ms | 176.4 k | 0.6%, 0.8% |
| esp32c5 | 8 | 1 | 1999 ms | 362.2 k | 0.4%, 1.4% |
| ch32v003 | 8 | 1 | 2000 ms | 307.7 k | 0.3%, 0.7% |

### pico: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | Tuples/Collections | 68.3 KB | 37.4 KB | 22.8 KB | | Collections/Garbage | 879.63 M | 723.89 M | 155.74 M |
| 2 | Collections/Lists | 59.6 KB | 32.5 KB | 19.3 KB | | samples/Collections | 506.92 M | 476.71 M | 30.21 M |
| 3 | samples/MathFunctions | 53.9 KB | 4.9 KB | 42.7 KB | | samples/HeapArrays | 183.95 M | 135.79 M | 48.15 M |
| 4 | Tuples/CollectionExpressions | 53.4 KB | 29.1 KB | 17.8 KB | | samples/Classes | 123.39 M | 100.21 M | 23.18 M |
| 5 | Collections/Dictionaries | 53.1 KB | 28.1 KB | 17.3 KB | | Classes/Survivors | 121.41 M | 96.86 M | 24.56 M |
| 6 | Collections/Arrays | 49.9 KB | 26.1 KB | 16.3 KB | | GenericClasses/Garbage | 120.07 M | 95.19 M | 24.88 M |
| 7 | Collections/Garbage | 47.5 KB | 23.8 KB | 16.3 KB | | Delegates/Churn | 119.92 M | 72.85 M | 47.07 M |
| 8 | samples/Collections | 46.5 KB | 22.1 KB | 17.1 KB | | Virtual/Zoo | 104.54 M | 80.10 M | 24.44 M |
| 9 | samples/Tuples | 45.7 KB | 20.4 KB | 17.4 KB | | samples/GenericClasses | 96.20 M | 71.21 M | 24.99 M |
| 10 | Collections/Sets | 45.2 KB | 21.3 KB | 16.3 KB | | Tuples/Iterators | 88.03 M | 74.18 M | 13.84 M |

### uno: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | samples/MathFunctions (too big) | 109.6 KB | 76 B | 99.0 KB | | samples/Fibonacci | 171.30 M | 171.26 M | 36.6 k |
| 2 | Chips/MathFunctions (too big) | 60.9 KB | 50 B | 55.1 KB | | Narrowing/Random2 | 16.70 M | 13.78 M | 2922.8 k |
| 3 | ArrayMethods/Sorting (too big) | 60.1 KB | 52 B | 48.9 KB | | Narrowing/Random1 | 16.18 M | 13.68 M | 2501.3 k |
| 4 | TimeSpan/Members (too big) | 52.9 KB | 36 B | 44.5 KB | | samples/Primes | 9253.1 k | 5690.9 k | 3562.2 k |
| 5 | DateTime/Text (too big) | 49.9 KB | 46 B | 38.0 KB | | Narrowing/Edges | 7854.8 k | 6558.3 k | 1296.4 k |
| 6 | Generics/Math (too big) | 48.6 KB | 44 B | 38.5 KB | | Spans/Bytes | 3397.5 k | 1802.8 k | 1594.7 k |
| 7 | DateTime/Members (too big) | 41.6 KB | 36 B | 30.6 KB | | samples/LookupTables | 2875.1 k | 2397.3 k | 477.7 k |
| 8 | samples/FloatMath (too big) | 37.4 KB | 38 B | 31.4 KB | | GenericClasses/Library | 2255.3 k | 2171.7 k | 83.6 k |
| 9 | Generics/Methods (too big) | 37.0 KB | 34 B | 28.4 KB | | ArrayMethods/Extremes | 2185.6 k | 2040.1 k | 145.5 k |
| 10 | Structs/Floats (too big) | 37.0 KB | 22 B | 30.9 KB | | StaticFields/Counters | 2116.9 k | 2099.6 k | 17.2 k |

### stm8: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | Uno/Text (too big) | 19.8 KB | 1.9 KB | 12.3 KB | | samples/Fibonacci | 203.19 M | 203.15 M | 37.0 k |
| 2 | ArrayMethods/Extremes (too big) | 18.5 KB | 7.0 KB | 4.1 KB | | samples/Primes | 11.25 M | 8508.9 k | 2746.0 k |
| 3 | ArrayMethods/WithoutHeap (too big) | 18.4 KB | 5.3 KB | 4.8 KB | | StaticFields/Counters | 2780.3 k | 2744.7 k | 35.5 k |
| 4 | samples/LookupTables (too big) | 17.5 KB | 1.8 KB | 8.0 KB | | samples/Unsigned | 737.8 k | 156.2 k | 581.6 k |
| 5 | Chips/Floats (too big) | 16.4 KB | 1.0 KB | 8.7 KB | | samples/FactorialLong | 699.9 k | 224.1 k | 475.8 k |
| 6 | Narrowing/Random1 (too big) | 15.7 KB | 6.0 KB | 2.5 KB | | samples/WhileSum | 624.3 k | 465.3 k | 159.0 k |
| 7 | Chips/Dates (too big) | 15.4 KB | 2.6 KB | 4.5 KB | | Text/Literals | 435.2 k | 405.1 k | 30.1 k |
| 8 | samples/Spans (too big) | 15.0 KB | 3.6 KB | 3.3 KB | | StaticArrays/Initializers | 293.4 k | 287.2 k | 6151 |
| 9 | Narrowing/Random2 (too big) | 14.8 KB | 5.2 KB | 2.5 KB | | Structs/Nested | 265.5 k | 247.2 k | 18.4 k |
| 10 | GenericClasses/Library (too big) | 14.7 KB | 4.0 KB | 3.2 KB | | samples/IfElse | 237.8 k | 221.8 k | 16.0 k |

### esp32c5: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | Tuples/Collections | 66.0 KB | 37.4 KB | 20.8 KB | | Collections/Garbage | 497.15 M | 456.71 M | 40.44 M |
| 2 | Collections/Lists | 57.8 KB | 32.5 KB | 17.4 KB | | samples/Collections | 291.02 M | 286.99 M | 4032.0 k |
| 3 | samples/MathFunctions | 54.6 KB | 4.9 KB | 42.9 KB | | samples/HeapArrays | 106.61 M | 105.25 M | 1351.5 k |
| 4 | Tuples/CollectionExpressions | 50.0 KB | 29.1 KB | 14.4 KB | | samples/Classes | 83.71 M | 69.00 M | 14.71 M |
| 5 | Collections/Dictionaries | 49.3 KB | 28.1 KB | 14.1 KB | | Classes/Survivors | 81.75 M | 66.80 M | 14.95 M |
| 6 | Collections/Arrays | 46.1 KB | 26.1 KB | 13.1 KB | | GenericClasses/Garbage | 70.17 M | 61.38 M | 8788.4 k |
| 7 | ArrayMethods/Sorting | 45.6 KB | 25.4 KB | 12.3 KB | | Delegates/Churn | 58.10 M | 48.33 M | 9775.4 k |
| 8 | Collections/Garbage | 43.6 KB | 23.8 KB | 13.1 KB | | Virtual/Zoo | 54.54 M | 51.75 M | 2789.0 k |
| 9 | samples/Collections | 42.8 KB | 22.1 KB | 13.8 KB | | samples/GenericClasses | 53.38 M | 46.25 M | 7137.9 k |
| 10 | samples/Tuples | 41.5 KB | 20.4 KB | 13.8 KB | | Tuples/Iterators | 50.66 M | 46.64 M | 4014.8 k |

### ch32v003: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | samples/MathFunctions (too big) | 53.7 KB | 4.9 KB | 42.1 KB | | samples/Fibonacci | 94.45 M | 94.45 M | 8808 |
| 2 | ArrayMethods/Sorting (too big) | 44.8 KB | 25.4 KB | 11.2 KB | | Narrowing/Random2 | 6512.0 k | 4411.5 k | 2100.6 k |
| 3 | TimeSpan/Members (too big) | 39.0 KB | 20.5 KB | 12.3 KB | | Narrowing/Random1 | 6316.7 k | 4632.2 k | 1684.5 k |
| 4 | DateTime/Text (too big) | 35.9 KB | 17.9 KB | 9.9 KB | | samples/Primes | 6312.8 k | 2599.4 k | 3713.4 k |
| 5 | DateTime/Members (too big) | 28.4 KB | 11.2 KB | 9.9 KB | | Narrowing/Edges | 2191.6 k | 1427.9 k | 763.7 k |
| 6 | Generics/Math (too big) | 27.4 KB | 5.6 KB | 14.6 KB | | Text/WriteAndWriteLine | 1859.4 k | 170.2 k | 1689.1 k |
| 7 | Tuples/Basics (too big) | 24.0 KB | 9.8 KB | 6.7 KB | | PrintedText/Interpolations | 1376.4 k | 186.0 k | 1190.4 k |
| 8 | Chips/MathFunctions (too big) | 24.0 KB | 1.3 KB | 18.1 KB | | StaticFields/Counters | 1186.5 k | 1175.4 k | 11.1 k |
| 9 | Generics/Methods (too big) | 22.6 KB | 4.5 KB | 11.6 KB | | ArrayMethods/Extremes | 1051.6 k | 861.3 k | 190.3 k |
| 10 | Generics/Types (too big) | 21.8 KB | 3.3 KB | 12.3 KB | | samples/LookupTables | 939.0 k | 701.3 k | 237.7 k |

## Interpreter against native

### (a) The break-even: from which size of the program its build is the smaller

Fitted over the programs measured both ways: (its flash − native's) = fixed cost + slope × the program's own native flash.

| Chip | Programs | Fixed cost | Slope | Smaller from | VM (median) | Bytecode / native code (median) | Smaller now |
|---|---:|---:|---:|---:|---:|---:|---:|
| pico | 172 | 7.6 KB | 0.24 | never | 4.9 KB | 2.49 | 1 |
| uno | 100 | 9.7 KB | -0.60 | 16.2 KB of native program | 4.8 KB | 0.01 | 4 |
| stm8 | 70 | 5.2 KB | -0.41 | 12.8 KB of native program | 5.1 KB | 0.77 | 4 |
| esp32c5 | 167 | 7.4 KB | 0.30 | never | 4.9 KB | 2.45 | 1 |
| ch32v003 | 103 | 7.2 KB | -0.08 | 84.9 KB of native program | 4.1 KB | 3.30 | 1 |

### (b) Too big natively: does it fit with this engine?

| Chip | Program | Native | This engine | Flash | Fits |
|---|---|---:|---:|---:|---|
| ch32v003 | ArrayMethods/Sorting | 36.0 KB | 44.8 KB | 16.0 KB | no |
| ch32v003 | DateTime/Members | 18.4 KB | 28.4 KB | 16.0 KB | no |
| ch32v003 | DateTime/Text | 30.6 KB | 35.9 KB | 16.0 KB | no |
| ch32v003 | TimeSpan/Members | 41.5 KB | 39.0 KB | 16.0 KB | no |
| ch32v003 | samples/MathFunctions | 44.0 KB | 53.7 KB | 16.0 KB | no |
| stm8 | ArrayMethods/Extremes | 22.1 KB | 18.5 KB | 8.0 KB | no |
| stm8 | ArrayMethods/WithoutHeap | 15.5 KB | 18.4 KB | 8.0 KB | no |
| stm8 | Arrays/ElementTypes | 9.3 KB | 10.8 KB | 8.0 KB | no |
| stm8 | Chips/Dates | 9.7 KB | 15.4 KB | 8.0 KB | no |
| stm8 | Chips/Floats | 9.2 KB | 16.4 KB | 8.0 KB | no |
| stm8 | GenericClasses/Library | 14.0 KB | 14.7 KB | 8.0 KB | no |
| stm8 | Narrowing/Edges | 12.5 KB | 12.0 KB | 8.0 KB | no |
| stm8 | Narrowing/Random1 | 17.7 KB | 15.7 KB | 8.0 KB | no |
| stm8 | Narrowing/Random2 | 16.1 KB | 14.8 KB | 8.0 KB | no |
| stm8 | Structs/Large | 8.8 KB | 9.4 KB | 8.0 KB | no |
| stm8 | Uno/Text | 13.2 KB | 19.8 KB | 8.0 KB | no |
| stm8 | samples/LookupTables | 10.9 KB | 17.5 KB | 8.0 KB | no |
| stm8 | samples/Spans | 10.1 KB | 15.0 KB | 8.0 KB | no |
| uno | ArrayMethods/Sorting | 73.8 KB | 60.1 KB | 31.5 KB | no |
| uno | Chips/MathFunctions | 49.3 KB | 60.9 KB | 31.5 KB | no |
| uno | DateTime/Members | 39.5 KB | 41.6 KB | 31.5 KB | no |
| uno | DateTime/Text | 57.4 KB | 49.9 KB | 31.5 KB | no |
| uno | TimeSpan/Members | 113.7 KB | 52.9 KB | 31.5 KB | no |
| uno | samples/MathFunctions | 95.3 KB | 109.6 KB | 31.5 KB | no |

### (c) The slowdown: its cycles over native's

Programs that ran to the end both ways, printing the same. Compute: all the computing (the program's and the runtime's); program: the program's own cycles (natively the C#, here the VM); timed: the compute cycles of a timed program's window.

| Chip | Kind | Programs | Geomean | Min | 25% | Median | 75% | Max |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| pico | compute | 157 | 6.78× | 1.10× | 3.09× | 7.98× | 13.18× | 78.53× |
| pico | program | 157 | 175.16× | 16.97× | 67.73× | 190.33× | 408.73× | 5526.80× |
| pico | timed | 10 | 18.84× | 1.58× | 11.14× | 27.59× | 61.47× | 83.42× |
| uno | compute | 78 | 8.40× | 1.29× | 4.00× | 8.82× | 18.15× | 78.02× |
| uno | program | 78 | 446.30× | 12.04× | 226.84× | 600.30× | 997.83× | 8272.39× |
| uno | timed | 4 | 21.19× | 1.80× | 12.15× | 47.68× | 82.33× | 90.05× |
| stm8 | compute | 18 | 9.49× | 1.31× | 4.97× | 11.37× | 16.64× | 69.44× |
| stm8 | program | 18 | 168.64× | 11.61× | 61.74× | 251.57× | 469.56× | 1092.35× |
| stm8 | timed | 2 | 28.97× | 8.44× | 31.19× | 53.94× | 76.69× | 99.44× |
| esp32c5 | compute | 158 | 15.21× | 1.49× | 8.81× | 15.24× | 30.43× | 277.95× |
| esp32c5 | program | 158 | 175.50× | 10.29× | 62.97× | 195.35× | 415.11× | 4655.86× |
| esp32c5 | timed | 7 | 20.47× | 2.53× | 19.01× | 31.87× | 38.28× | 49.42× |
| ch32v003 | compute | 72 | 7.62× | 1.10× | 3.27× | 9.09× | 15.65× | 87.95× |
| ch32v003 | program | 72 | 400.19× | 14.04× | 195.99× | 488.51× | 972.52× | 8146.84× |
| ch32v003 | timed | 6 | 17.89× | 2.48× | 12.74× | 19.63× | 35.85× | 76.34× |

### (d) The RAM cost: what more it takes than native

| Chip | Programs | Static RAM: median, most | Stack's deepest: median, most | No longer fit |
|---|---:|---:|---:|---:|
| pico | 172 | +16.2 KB, +22.6 KB | +140 B, +280 B | 0 |
| uno | 94 | +1.0 KB, +2.4 KB | +26 B, +274 B | 9 |
| stm8 | 57 | +534 B, +860 B | +28 B, +44 B | 37 |
| esp32c5 | 167 | +48.2 KB, +54.6 KB | +80 B, +224 B | 0 |
| ch32v003 | 97 | +1.0 KB, +1.6 KB | +96 B, +196 B | 17 |

