# Native baseline: what ChipSharp's programs take today

Measured on 2026-11-28 with the compiler, runtimes and targets of main at 627a20b (M7 and M5 done), by the measurement
command (see [Measurements](../../../docs/contributing/tests.md#measurements)):

```powershell
dotnet tests\ChipSharp.Tests\bin\Release\net10.0\ChipSharp.Tests.dll measure --engines native,interpreter,hybrid
```

Every target at its shipped flags (the CH32V003 and the Uno at -Os, the Pico and the ESP32-C5 at -O2, the STM8S103 with
SDCC's --opt-code-size). The cycles are deterministic (simulated); the PC's wall-clock times are not, and were taken with
eight measurements at a time. The full rows are the command's measurements\measurements.csv (git-ignored); run it again
to compare an engine with these.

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
| host | 159 | 159 | 0 | 0 | 0 | 9.5 KB, 58.0 KB |  |  |  |  | 77723 µs (wall), 54856 µs |  |
| pico | 172 | 172 | 0 | 0 | 0 | 6.9 KB, 45.7 KB | 865 B | 6.1 KB | 34 B, 1.2 KB | 304 B, 39.3 KB | 72.0 k, 59.5 k | 551 |
| uno | 166 | 94 | 6 | 66 | 0 | 3.7 KB, 26.0 KB | 523 B | 2.5 KB | 36 B, 662 B | 139 B, 1.2 KB | 71.2 k, 73.1 k | 280 |
| stm8 | 164 | 57 | 13 | 94 | 0 | 3.7 KB, 7.5 KB | 806 B | 2.9 KB | 19 B, 122 B | 139 B, 968 B | 68.3 k, 47.8 k | 135 |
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
| stm8 | ArrayMethods/Extremes | 21.6 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Narrowing/Random1 | 16.3 KB | 8.0 KB | 279 B | 1.0 KB |
| stm8 | Narrowing/Random2 | 15.9 KB | 8.0 KB | 279 B | 1.0 KB |
| stm8 | ArrayMethods/WithoutHeap | 15.2 KB | 8.0 KB | 299 B | 1.0 KB |
| stm8 | GenericClasses/Library | 13.8 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Uno/Text | 13.0 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Narrowing/Edges | 12.2 KB | 8.0 KB | 279 B | 1.0 KB |
| stm8 | samples/LookupTables | 10.6 KB | 8.0 KB | 303 B | 1.0 KB |
| stm8 | samples/Spans | 9.9 KB | 8.0 KB | 276 B | 1.0 KB |
| stm8 | Chips/Dates | 9.5 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Arrays/ElementTypes | 9.1 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Chips/Floats | 9.0 KB | 8.0 KB | 275 B | 1.0 KB |
| stm8 | Structs/Large | 8.6 KB | 8.0 KB | 917 B | 1.0 KB |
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
| stm8 | 5 | 0 | 2000 ms | 30.0 k | 0.1%, 0.5% |
| esp32c5 | 8 | 1 | 2000 ms | 17.2 k | 0.0%, 0.0% |
| ch32v003 | 9 | 1 | 2000 ms | 30.5 k | 0.0%, 0.1% |

### pico: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | TimeSpan/Members | 45.7 KB | 36.0 KB | 9.7 KB | | Collections/Garbage | 177.18 M | 21.63 M | 155.55 M |
| 2 | Tuples/Collections | 44.9 KB | 21.2 KB | 23.6 KB | | TimeSpan/Members | 59.29 M | 397.1 k | 58.90 M |
| 3 | samples/MathFunctions | 43.7 KB | 3.9 KB | 39.7 KB | | samples/HeapArrays | 48.53 M | 3507.2 k | 45.03 M |
| 4 | Collections/Lists | 41.9 KB | 23.1 KB | 18.7 KB | | samples/Collections | 31.13 M | 9695.9 k | 21.43 M |
| 5 | Tuples/CollectionExpressions | 39.0 KB | 19.9 KB | 19.0 KB | | Classes/Survivors | 26.16 M | 2519.0 k | 23.64 M |
| 6 | Collections/Arrays | 38.8 KB | 21.8 KB | 16.9 KB | | Delegates/Churn | 25.60 M | 3336.7 k | 22.26 M |
| 7 | Collections/Dictionaries | 36.0 KB | 17.9 KB | 18.1 KB | | GenericClasses/Garbage | 25.47 M | 3257.5 k | 22.21 M |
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
| 1 | ArrayMethods/Extremes (too big) | 21.6 KB | 17.7 KB | 3.9 KB | | samples/Fibonacci | 12.96 M | 12.93 M | 32.6 k |
| 2 | Narrowing/Random1 (too big) | 16.3 KB | 13.7 KB | 2.5 KB | | samples/Primes | 3473.9 k | 733.1 k | 2740.7 k |
| 3 | Narrowing/Random2 (too big) | 15.9 KB | 13.3 KB | 2.6 KB | | samples/Unsigned | 564.2 k | 242 | 564.0 k |
| 4 | ArrayMethods/WithoutHeap (too big) | 15.2 KB | 10.5 KB | 4.6 KB | | Chips/Longs | 535.1 k | 975 | 534.2 k |
| 5 | GenericClasses/Library (too big) | 13.8 KB | 10.8 KB | 3.1 KB | | samples/BitOps | 487.1 k | 887 | 486.2 k |
| 6 | Uno/Text (too big) | 13.0 KB | 952 B | 12.1 KB | | StaticFields/EveryType | 441.5 k | 701 | 440.8 k |
| 7 | Narrowing/Edges (too big) | 12.2 KB | 9.4 KB | 2.8 KB | | samples/FactorialLong | 436.1 k | 10.2 k | 425.9 k |
| 8 | samples/LookupTables (too big) | 10.6 KB | 2.9 KB | 7.7 KB | | Structs/PassingAndReturning | 326.6 k | 37.4 k | 289.3 k |
| 9 | samples/Spans (too big) | 9.9 KB | 6.9 KB | 3.0 KB | | samples/Arithmetic | 296.6 k | 281 | 296.4 k |
| 10 | Chips/Dates (too big) | 9.5 KB | 5.0 KB | 4.5 KB | | Structs/Layout | 295.8 k | 1011 | 294.8 k |

### esp32c5: the 10 largest and the 10 slowest

| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |
|---:|---|---:|---:|---:|---|---|---:|---:|---:|
| 1 | samples/MathFunctions | 44.3 KB | 4.2 KB | 40.0 KB | | Collections/Garbage | 54.61 M | 14.20 M | 40.42 M |
| 2 | Tuples/Collections | 44.1 KB | 22.4 KB | 21.6 KB | | Classes/Survivors | 17.05 M | 2100.7 k | 14.95 M |
| 3 | Collections/Lists | 41.1 KB | 24.3 KB | 16.6 KB | | samples/Classes | 16.43 M | 1731.8 k | 14.70 M |
| 4 | TimeSpan/Members | 40.1 KB | 28.4 KB | 11.7 KB | | Delegates/Churn | 11.78 M | 2011.8 k | 9768.4 k |
| 5 | Tuples/CollectionExpressions | 34.8 KB | 19.1 KB | 15.6 KB | | GenericClasses/Garbage | 10.78 M | 1996.4 k | 8787.0 k |
| 6 | ArrayMethods/Sorting | 34.4 KB | 24.3 KB | 10.1 KB | | samples/Collections | 9512.9 k | 5497.9 k | 4015.0 k |
| 7 | Collections/Arrays | 33.2 KB | 19.5 KB | 13.7 KB | | TimeSpan/Members | 8277.5 k | 235.7 k | 8041.8 k |
| 8 | Collections/Dictionaries | 32.8 KB | 17.9 KB | 14.8 KB | | samples/GenericClasses | 8221.5 k | 1092.7 k | 7128.8 k |
| 9 | DateTime/Text | 31.2 KB | 21.4 KB | 9.7 KB | | samples/Text | 6553.4 k | 184.5 k | 6368.8 k |
| 10 | Collections/Sets | 29.7 KB | 16.7 KB | 12.9 KB | | samples/Delegates | 6199.6 k | 562.2 k | 5637.4 k |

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
| 9 | samples/PrintedText | 8.4 KB | 1.6 KB | 6.7 KB | | Uno/Copies | 924.2 k | 561 | 923.6 k |
| 10 | Generics/Math | 8.0 KB | 2.5 KB | 5.5 KB | | samples/FloatMath | 716.6 k | 19.3 k | 697.4 k |

### The chips against the Pico

Geometric means of the ratios, over the corpus programs that ran on both (compute cycles: the compute programs).

| Chip | Programs | Flash | Program's own flash | Compute cycles | Time (cycles / clock) |
|---|---:|---:|---:|---:|---:|
| uno | 87 | 1.13× | 2.15× | 2.62× | 20.49× |
| stm8 | 52 | 1.34× | 4.88× | 5.28× | 41.27× |
| esp32c5 | 159 | 0.94× | 0.96× | 0.25× | 0.64× |
| ch32v003 | 88 | 0.91× | 0.95× | 1.54× | 4.01× |

## Interpreter against native

Not available: the interpreter engine is not built yet (M8 wave 1: chipsharp build --engine interpreter). Once its builds exist, the same command measures it and answers here (a) the program size from which its build is smaller than native's, (b) the programs too big natively that fit with it, (c) its slowdown and (d) its RAM cost, chip by chip.

## Hybrid against native

Not available: the hybrid engine is not built yet (M8 wave 1: chipsharp build --engine hybrid). Once its builds exist, the same command measures it and answers here (a) the program size from which its build is smaller than native's, (b) the programs too big natively that fit with it, (c) its slowdown and (d) its RAM cost, chip by chip.

