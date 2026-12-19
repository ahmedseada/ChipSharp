# Known differences from .NET and gaps

## Where a program behaves differently

| What | .NET | ChipSharp | What to write |
|---|---|---|---|
| A failure | An exception, which a `catch` may handle | The same on the PC and on a chip with a heap: a `catch` takes a `throw` and the failures of ChipSharp's own checks as the exceptions .NET throws (see [Catching exceptions](what-compiles.md#catching-exceptions)). On a chip without a heap (the Uno, the Nano, the Pro Micro, the ATtiny85, the CH32V003, the PFS154, the STM8S103) `chipsharp check` refuses a `catch`, saying it needs a heap, and a `throw` or a failure stops the program as an exception nothing catches does | There: report failures through return values (`bool TryRead(out int value)`) |
| `finally` after an exception nothing catches | .NET 10 prints the exception, then runs the `finally` blocks around the throw (a `using`'s `Dispose` too) | Stops right after printing it, as before, in every program: before an exception goes anywhere ChipSharp looks for a catch that takes it, and with none it runs no `finally` (one a catch takes runs every `finally` on its way, as in .NET). So a program prints the same whether or not it has a `catch` elsewhere, and one without a `catch` stays what it was | Do not count on clean-up after an exception nothing catches |
| `when` filters | Run first, from the throw outward, before any `finally` runs; an exception thrown inside a filter counts as false | A filter runs when the exception has come to its try block, after the `finally` blocks inside it have run; an exception thrown inside a filter is thrown on, as from anywhere | Keep filters to tests of the exception and of variables (`when (e.Code == 4)`), with no side effects |
| A caught exception's text | `ToString()` and `StackTrace` have the stack trace | `ToString()` is the type, the message and the inner exception's (as .NET's first lines), `StackTrace` null. The `ActualValue` of an ArgumentOutOfRangeException from ChipSharp's own checks is the value as text | Print `e.Message` or `e.GetType().Name` |
| An exception in an `[Interrupt]` method | (no interrupts) | A `catch` inside the handler takes it; else it stops the program (a handler never goes back into the code the interrupt stopped) | Catch inside the handler, or keep it from failing |
| A failure that cannot become an exception | Out of memory and a failure with a long message are exceptions like any other | `OutOfMemoryException` is caught when the heap still has room for its object; a failure whose text is longer than 512 bytes (1 KB on the PC) is not caught; both stop as before, with the same text | |
| What a failure prints | The exception and a stack trace. A stack overflow lists the methods that were running | The exception's first lines (`Unhandled exception. System...: message`) or `Stack overflow.`, with no stack trace; exit code 1 (stack overflow: .NET's 0xC00000FD). On a chip: over the console's serial port, then the core stops at a breakpoint | |
| A stack overflow on the Uno | `Stack overflow.` | The Uno's functions do not check the stack yet (`"stackCheck"` is false for the AVR): a recursion with no end grows the stack into the static fields, and the program goes wrong without a message | Keep recursion shallow on the Uno: its stack has 512 bytes |
| Comparing text | `CompareTo`, `string.Compare`, `StartsWith(string)`, `EndsWith(string)` and `IndexOf(string)` follow the PC's culture: `"a".CompareTo("B")` is -1 | Ordinal, char by char, as .NET's invariant mode compares: 31 (`==`, `Equals` and `Contains` are ordinal in both) | `string.CompareOrdinal(a, b)`, which gives the same in both |
| Upper and lower case | Every Unicode letter, and the culture's rules (Turkish `i`) | `ToUpper`, `ToLower`, `char.IsLetter`, `IsUpper`, ... know the letters up to U+00FF (ASCII and Latin-1, `ÿ` to `Ÿ` too); from U+0100 on a char is no letter and keeps its case (`IsWhiteSpace` knows all of .NET's spaces) | Keep text that changes case ASCII or Latin-1 |
| Numbers as text | `ToString`, `$"{x}"` and `Parse` follow the PC's culture (`1,5` in German) | Always as the invariant culture: `1.5` | To compare with .NET, run it with `InvariantGlobalization` (the samples' expected files are made so) |
| Dates as text | `ToString`, `$"{now}"` and `TryFormat` follow the PC's culture: its patterns, names of months and days, AM/PM and separators (`27.11.2026 18:05:09` in German) | Always as the invariant culture: `11/27/2026 18:05:09`, `Friday`, `November`, `PM` | A custom format with numbers and quoted separators (`yyyy'-'MM'-'dd HH':'mm`) gives the same text with every culture; `chipsharp build` notes each place |
| Time zones | `DateTime.Now` is UTC moved by the time zone's rules for that moment; the `z` and `K` formats (and `o` and `U`) of a local time take the offset at the date written | A chip has no time zones: `Now` is `UtcNow` (Kind Local), the offset `+00:00`. On the PC `Now` has the time zone's offset now, and `z`, `K`, `o` and `U` take the offset now for every date; once the program calls `Clock.Start`, as on a chip | Keep times in UTC; write `z` only of UTC times |
| Hash codes | A string's, a struct's (boxed or through `ValueType`), a record's, a tuple's and a `Type`'s `GetHashCode` differ from run to run | The same in every run (a string's is FNV-1a of its chars, a tuple's its elements' combined as `HashCode.Combine` combines them from a seed of 0); object's own is its address divided by 8 | Never store hash codes or count on their order (true for .NET too) |
| `StringBuilder.Capacity` | Grows by chunks, and drops or splits them on `Clear`, a shorter `Length` or an `Insert` | The same capacity for a builder that only appends; after those three it may differ. The text never does | Do not test `Capacity` |
| Memory numbers | `GC.GetTotalMemory` counts .NET's heap | ChipSharp's heap: each object's block, its size rounded up to 8 | |
| Console | Writes in the console's code page | Always UTF-8; a Windows console shows non-ASCII text right after `chcp 65001` | |
| The last bit of `Sin`, `Exp`, `Pow`, ... | Calls the C runtime: on Windows the UCRT, whose x64 functions are AMD's math library (some in C, some in assembly that uses the fused multiply-add of processors with FMA3), on Linux glibc; not always correctly rounded, so the last bit depends on the PC | One implementation for every target, the same bits on the PC and the Pico: .NET's result for 88 to 100 % of values (above 97 % for most functions), 1 ulp away for the rest (see [Math](../contributing/how-it-works.md#math)); `Cbrt`: 70 %, up to 2 ulps | Compare transcendental results with a tolerance (as with .NET on two operating systems), or round them for display |
| `MathF.ReciprocalEstimate`, `MathF.ReciprocalSqrtEstimate` | On x64, the processor's estimate instructions (`rcpss`, `rsqrtss`: about 12 bits, different on Intel and AMD) | `1f / x` and `1f / MathF.Sqrt(x)`, what .NET computes without them (and for doubles everywhere) | |
| `nint` and `nuint` | 64 bits on a 64-bit PC | The chip's address size: 32 bits on the Pico, 16 on the Uno, where -123456 does not fit in an `nint` | `int` or `long` for numbers |
| `Pin.Input` | .NET IoT opens an input as `PinMode.Input`, `InputPullUp` or `InputPullDown`: the pull is what you ask | `Pin.Input(pin)` is no pull, `Pin.Input(pin, Pull.Up)` and `Pull.Down` are the same three modes. Every chip has the pull-up, but only the Pico, the ESP32-C5, the ESP32, the ESP32-S3 and the CH32V003 have a pull-down: `chipsharp check` refuses `Pull.Down` for the others (and the ESP32's GPIO 34-39 have neither) | A resistor to GND, for a button to the supply on a chip without a pull-down |
| An LED's polarity | The program's own | Only the board's file knows it (`LED` in `pins`), not `Pin`: `Pin.Write` takes a level. The STM8 board's LED is lit while PB5 is low | Write the level the board needs; each example says which |
| `Adc.Read` | (.NET IoT's ADC readings are the converter's own) | The chip's own range: 0 to 4095 (3.3 V) on the Pico, 0 to 1023 (5 V) on the Uno, 0 to 1023 (VDD, taken as 3.3 V) on the CH32V003, 0 to 4095 at 12 dB on the ESP32 (about 3.3 V, by its eFuses' Vref) and the ESP32-S3 (3.1 V) | `Adc.Volts`, the same on all |
| A value's bytes on the STM8 (`MemoryMarshal`, `BitConverter`) | The PC is little-endian: an `int`'s low byte first, `BitConverter.IsLittleEndian` true | The STM8 is big-endian: its high byte first, `IsLittleEndian` false, as .NET on a big-endian processor (`BinaryPrimitives` of either order give the same numbers on every chip) | `BinaryPrimitives.ReadInt32LittleEndian` and the like, or check `BitConverter.IsLittleEndian` |
| A struct's bytes (`MemoryMarshal.Read` and `Write`, `sizeof`) | Fields aligned to their size, with padding between: `struct { byte; ushort; int; }` takes 8 bytes | The same on the Pico; on the Uno nothing is aligned, so no padding: 7 bytes | Write and read the fields one by one with `BinaryPrimitives`, or order them from the largest down |

## What does not compile yet

| C# | What to write for now |
|---|---|
| `try`/`catch` on a chip without a heap; on the interpreter engine (`--engine interpreter`) | Return values: `bool TryParse(string text, out int value)` |
| `checked` arithmetic | Leave out `checked` (arithmetic wraps around, as unchecked C# does), or compare with the limits yourself |
| Multi-dimensional arrays (`int[,]`) | A one-dimensional array: `cells[row * width + column]` (or an array of arrays, `int[][]`, on a chip with a heap) |
| `async`/`await`, `Task`, `Thread`, `lock` | One core runs `Main` and the interrupt handlers: a timer interrupt and `volatile` static fields, `Timing.Delay` |
| LINQ (`Where`, `Select`, `OrderBy`, ...; but `ToList` and `ToArray`) | Loops, or `List<T>.FindAll`, `ConvertAll`, `Exists`, `Sort(Comparison<T>)` and their `Array` twins |
| Collection expressions as spans (`Span<int> s = [1, 2];`) | `stackalloc int[] { 1, 2 }` or `new int[] { 1, 2 }` |
| A `params` span of text: `string.Join(", ", a, b, c)`, `sb.AppendJoin(", ", a, b)` | Pass an array: `string.Join(", ", new[] { a, b, c })` |
| The formats `F2`, `N0`, `0.00` and the like; a format or alignment on an object or struct hole (`$"{obj:X}"`); an aligned float (`$"{x,8}"`) | Whole numbers with `D`, `D<n>`, `X<n>`, e.g. hundredths: `$"{cents / 100}.{cents % 100:D2}"`; print floats on their own |
| `string.Format` of a format known only when the program runs, or of an `object[]` | A literal format: `string.Format("{0} {1}", a, b)` |
| `decimal` | `long` counting the smallest unit (cents, millivolts) |
| `Random` | A small generator of your own, e.g. a xorshift struct |
| `Math.BigMul` into `Int128` and `UInt128`; the methods of `double` and `float` that `Math` has not (`double.Exp10`, `double.IsNaN`, `Lerp`, ...) | `Math.BigMul(a, b, out low)`; `x != x` for NaN, `Math.Pow(10, x)` |
| `double.Parse`, `float.Parse`, `Enum.Parse` | `int.Parse` and a scale; a `switch` on the text |
| `Enum.HasFlag` | `(access & Access.Read) != 0` |
| `DateTime.Parse`, `TryParse` and `ParseExact` (and DateOnly's and TimeOnly's), `ToLocalTime`, `ToUniversalTime`, `DateTimeOffset`, `TimeZoneInfo`, the overloads of dates with a `Calendar` or an `IFormatProvider` (but `TryFormat`'s, which takes the invariant culture) | Read the numbers with `int.Parse` and `new DateTime(year, month, day, ...)`; keep times in UTC |
| Reflection beyond a type's names and `Is...` flags (`GetMethods`, attributes, `BaseType`, `Activator`) | A virtual method that says it, or a `switch` on the object's type |
| `typeof(List<>)` (an open generic type) | `typeof(List<int>)` |
| Boxing a library struct (`object o = TimeSpan.Zero;`, its `GetType()`; a date boxed for a format, `Console.WriteLine(now)`, is no box), `TimeSpan.ToString()` and `Parse` | Keep it in its own type; print `span.TotalMilliseconds` |
| Type tests against `System.ValueType`, `System.Enum` or library classes | Test against your own classes and interfaces |
| Delegates that take or return arrays or spans (`Action<int[]>`), function pointers (`delegate*`), `BeginInvoke` | Keep the array in a field the method reads, or call the method directly |
| Non-generic `IList` and `ICollection`, `List<T>.AsReadOnly`, `SortedDictionary`, `SortedSet`, `LinkedList` and the other collections | `List<T>` (sorted with `Sort`), `Dictionary<TKey, TValue>`, `IReadOnlyList<T>` |
| `Array.Sort` and `BinarySearch` of enums, strings, objects and structs without `IComparable<T>`; `Array.IndexOf` of structs and of classes with their own `Equals`; `Array.Copy` between element types (`int[]` into `long[]`) | `Array.Sort(items, (a, b) => ...)` with a `Comparison`; a loop |
| An array in a field of a struct; `ref` or `out` of an array (but `Array.Resize(ref a, n)`); `span.ToArray()`; `IndexOf`, `Contains` and the other `MemoryExtensions` of a span of strings or objects | A class, or a static field; return the array; `new T[span.Length]` and `CopyTo`; a loop |
| A nullable as a type argument: a tuple of one (`(int?, int)`), `Pair<int?>` | A struct with a `bool` and a value, or `-1` for none |
| `unsafe` code (pointers, `&x`, `fixed`), `stackalloc` into a pointer or of a size known only when the program runs, `[StructLayout(LayoutKind.Explicit)]`, `ref` fields | `Span<T>`, `ref` parameters, `MemoryMarshal` and `BinaryPrimitives`; `stackalloc` of a constant size |
| Finalizers (`~Sensor()`); classes derived from library classes ChipSharp has no C# for | A `Dispose` or `Close` method you call; derive from your own classes |
| `extern` and `[DllImport]` methods; using `Main`'s `args` | C#; leave `args` unused |
| A `nint` or `nuint` in text | Convert it: `$"{(long)size}"` |
| A generic method that calls itself with an ever bigger type argument (`F<T>` calling `F<Pair<T>>`) | Stops at 8 generic types deep |

## What does not fit the small chips

The PFS154 has 2K words and 128 bytes of RAM, 48 of them the stack's; the STM8S103 8 KB and 1 KB.

| What | The PFS154 | The STM8S103 |
|---|---|---|
| `Pwm.Duty` | Takes a `double`, so it is not there where `double64` is false: `chipsharp check` says so (use `Pwm.PulseMicroseconds`) | The same |
| `Console.ReadLine` | Needs a heap, and the PFS154's console only sends (on PA7): no `Console.Read` either | Needs a heap: read char by char with `Console.Read` into a `stackalloc` span |
| `Ds1307.Read` and `Write` | | About 13 KB with `DateTime`: they do not fit 8 KB (`Open` and `Running` do) |
| `Timing.Delay(TimeSpan)` | About 360 bytes of RAM: it does not fit 128 bytes (`DelayMilliseconds` does) | Fits |
| Floats | One sum's variables take 186 bytes of RAM (144 with SDCC's own routines): they do not fit 128 bytes | Fit: the four operations and a comparison take about 2.1 KB (see [Floats on the two chips](../targets/pfs154-stm8s103.md#floats-on-the-two-chips)) |
| A table of structs | Indexing one costs over 50 bytes of RAM: it does not fit beside the stack (the traffic light passes the steps as a method's parameters) | Fits, but the code is big (see [the examples](../targets/stm8s103.md#examples-for-the-stm8s103-board)) |

- **The flashers** (`easypdkprog` for the PFS154, `stm8flash` for the STM8S103) are tested against stand-ins that record
  the command line and play back the tool's output, not against real hardware or the real tools.
- **No Wokwi parts** exist for these two chips, so their examples have no `diagram.json`: `chipsim` runs them instead
  (each example's README gives the command).
- **SDCC 4.6 makes wrong code** of some C, which the C code generator steers around (listed under [the C code
  generator](../targets/pfs154-stm8s103.md): 64-bit `&`, `|` and `^` of values it knows, the STM8's
  peephole optimizer, a struct returned or passed, a local that copies a parameter, a large STM8 frame returning 3 or 4
  bytes). One problem is not worked around: SDCC's STM8 port stops with an internal error, "Unbalanced stack", on a
  function that is long and heavy in `long` arithmetic. The build fails with SDCC's message; split the function.

## On the ESP32-C5

The full list, with the pins and ranges, is [The ESP32-C5 limits](../targets/esp32c5.md#the-esp32-c5-limits). In short:

- **Out of scope:** Wi-Fi, Bluetooth LE, Thread and Zigbee (Espressif's radio drivers are closed binaries).
- **The CPU runs at 48 MHz** (80 MHz behind ESP-IDF's bootloader) until ESP-IDF's `pmu_init`, which comes before a
  faster clock, can be tried on a board; the build refuses `"clockHz": 160000000` until then.
- **No API yet** for the LP core and deep sleep (the RGB LED, a WS2812 on GPIO 27, is `Ws2812Pin`'s: a bit stream on
  the RMT, not yet tried on a real board); the 8 MB of PSRAM and flash
  execute-in-place are unused: the program and the heap live in the SRAM (369.4 KB; the largest image is 353.4 KB without a
  heap, 129.4 KB with the 224 KB heap).
- **The ADC is uncalibrated**, and so is the temperature sensor.
- **`Console.ReadLine` does not echo**: turn on the terminal's local echo.
- **Not yet tried on a real board:** the start-up on silicon, flashing, the ADC's power-up, the I2C recovery after a NACK,
  the Wokwi diagrams.

## On the ESP32 and the ESP32-S3

The full list, with the pins and ranges, is [The ESP32 and ESP32-S3 limits](../targets/esp32-esp32s3.md#the-esp32-and-esp32-s3-limits). In short:

- **Out of scope:** Wi-Fi and Bluetooth (Espressif's radio drivers are closed binaries).
- **Only core 0 runs:** the start-up holds core 1 in reset with its clock off, as the ROM leaves it; `Main` and the
  interrupt handlers share core 0. The CPU runs at the crystal's 40 MHz, behind ESP-IDF's bootloader too.
- **UART0 is shared** between the console and `Uart` port 0 (GPIO 1 and 3 on the ESP32, 43 and 44 on the S3):
  `Uart.Open(0, ...)` sets the console's speed too, and from then on `Console.Read` reads the port's buffer, so a program
  that reads both gets each byte once.
- **The S3's ADC is not fitted to its eFuses:** the runtime writes the SAR's reference and the eFuses' initial code over
  the analog I2C bus before each reading, as ESP-IDF does, but does not fit the readings to eFuse values (nor
  self-calibrates a chip whose eFuses hold no calibration); a reading may be some percent off. The ESP32's is calibrated
  by its eFuses' Vref alone.
- **The ESP32 has no temperature sensor:** `chipsharp check` refuses `Adc.Temperature` (`"adcTemperature": false`), and a
  call it cannot see stops the program with a `PlatformNotSupportedException`. The S3's has one, read in offset 0's
  range, which the runtime sets (within a few degrees from -10 to 80 C).
- **-0.0 to an unsigned integer:** a `float` becomes an unsigned integer through the FPU's UTRUNC.S, which the Xtensa ISA
  reference gives 0x80000000 for a negative input, while Espressif's QEMU and chipsim give 0 for -0.0, and what the
  chips' FPU does is not documented. The code generator makes -0.0 +0.0 before each such conversion on Xtensa (a
  compare and a select; other targets, signed conversions and doubles are unchanged), so `(uint)(-0.0f)` is 0, .NET's
  result, whatever the FPU does (`XtensaFloatTests`).
- **What Espressif's QEMU does not model**, the GPIO, the IO MUX and the ADCs on both chips and the S3's I2C, SPI, LEDC
  and USB Serial/JTAG, is proved in chipsim alone; the CPU, the ROM's boot, the UARTs and the whole corpus run in both.
- **`Console.ReadLine` does not echo**: turn on the terminal's local echo.
- **Not yet tried on a real board:** nothing has run on an ESP32 or an ESP32-S3 yet (the start-up on silicon, the
  consoles, flashing, the peripherals), and the examples' Wokwi diagrams have not been run in Wokwi.

## On the CH32V003

The full list, with the pins and ranges, is [The CH32V003 limits](../targets/ch32v003.md#the-ch32v003-limits). In short:

- **No heap:** 2 KB of SRAM; `check` names each place that makes an object.
- **16 KB of flash:** five corpus programs do not fit (DateTime's members and formats, TimeSpan's members, a sort of
  doubles through a comparer, `samples/MathFunctions`: 18.4 to 44.0 KB), and a date written through its formats
  (`$"{now:HH:mm:ss}"`, `TryFormat`) takes some 9.5 KB: beside an LCD and a DS1307, write the digits one by one,
  as the LCD clock does. The build names the biggest functions of a program that does not fit.
- **One pin of each number watched at a time** (EXTI), **one frequency a timer** (TIM1, TIM2): `check` refuses
  constants that break either; the runtime stops a program that does it otherwise.
- **No temperature sensor** and **no I2C pull-ups** of the chip's: a sensor of its own, the bus's resistors.
- **No Wokwi part:** the examples run in `chipsim ch32v003` instead.
- **Not yet tried on a real board:** the start-up on silicon, flashing with wlink, the PFIC's and the interrupts'
  details, the timing of I2C, SPI, the ADC and PWM, the examples' parts (a DS1307 needs 5 V).
