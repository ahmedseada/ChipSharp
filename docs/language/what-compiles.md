# What C# compiles today

The rule of thumb: what is a **value** (numbers, structs, enums, spans, fixed text, arrays that stay in their method)
works on every chip, with no heap; what **makes objects while the program runs** (classes, strings that are kept,
boxes, delegates, collections, exceptions) needs a heap, which the Pico, the ESP32-C5, the ESP32, the ESP32-S3 and the
PC have (the Uno, the CH32V003, the PFS154 and the STM8S103 have none). A program that makes no object gets no heap at all, even on the Pico. `chipsharp check` tells you for your program, place by place.

## On every chip, with no heap

| C# | What works |
|---|---|
| Program structure | Static methods, top-level statements, local functions (also ones that capture variables: those are kept in a struct), recursion; static fields (`volatile` too) with field initializers and static constructors; a program split into class libraries of its own (project references, which `dotnet build` puts next to the program's `.dll`, and theirs): ChipSharp reads them with it and compiles their C# as the program's, only what it calls, by the same rules |
| Values | `bool`, `char` (with `char.IsDigit`, `IsLetter`, `IsWhiteSpace`, `ToUpper`, ...), every whole number (`sbyte` to `ulong`, `nint`, `nuint`), `float` and `double`, computed and printed bit for bit like .NET (also on the Pico, which does float math in software); arithmetic wraps around like unchecked C# |
| Code | `if`, `switch` (patterns, and on strings), `for`, `while`, `do`, `foreach` over arrays and spans, `&&`, `\|\|`, `?:`, `goto`; `try`/`finally` (with `return`, `break` and `continue` out of it), `using` of a struct; `try`/`catch` needs a heap (see [Catching exceptions](#catching-exceptions)) |
| Structs and enums | Fields, constructors, methods, properties and operators of structs; `readonly struct`; enums (`[Flags]` too); `ref`, `out` and `in` parameters and `ref` locals; primary constructors; `record struct` and `readonly record struct` (`==`, `with`, `Deconstruct`, `Equals`, `GetHashCode`; only their `ToString` needs a heap) |
| Nullables | `int?`, `bool?`, nullable enums and structs: `HasValue`, `Value`, `GetValueOrDefault`, `??`, lifted arithmetic and comparisons, `is int n` |
| Tuples | `(1, 2.5)`, `(int Min, int Max)`: `System.ValueTuple` of any number of elements, a struct of its elements as .NET lays it out. Named elements and `Item1`..., deconstruction into new and existing variables (`var (min, max) = Range(a);`, `(a, b) = (b, a)`, nested, with `_`), tuples as locals, parameters (`ref` too), return values, fields, static fields and array elements; `==` and `!=`, `Equals`, `CompareTo` and `GetHashCode` (element by element, as the default comparers compare them), `switch` on a tuple (`(light, waiting) switch { (Light.Red, > 3) => ... }`), `ValueTuple.Create`. Only `ToString()` (`(1, a)`) needs a heap |
| Generics over values | Generic methods, structs and static classes over numbers, bools, enums and structs, with constraints; interfaces implemented by structs and called through a constraint (`static void Run<T>(ref T device) where T : struct, IDevice`, static abstract members too); generic math (`INumber<T>`: operators, `T.Zero`, `T.One`, `MinValue`, `MaxValue`). Each instance is compiled for its type, like a C++ template, so `Max<int>` costs what a hand-written `int` version costs |
| Arrays | On the stack: a constant size, made in a method and passed down to the methods it calls (`chipsharp check -t` warns of one bigger than the stack the target reserves: [Memory](memory.md)). In static fields: `static readonly byte[] Digits = { 63, 6, 91, ... };` is a constant table in flash when nothing writes it; `static int[] buffer = new int[16];` a fixed array in RAM; a table whose elements its initializer computes (`static readonly Step[] Steps = [new(Light.Green, 4), new(Light.Red, 2)];` of record structs, tuples, calls) a fixed array the program fills when it starts. `foreach`, `Length`, bounds checks |
| Spans | `Span<T>` and `ReadOnlySpan<T>` of arrays, of `stackalloc` (a constant size), of constant data (`static ReadOnlySpan<byte> Table => new byte[] { ... };`, `ReadOnlySpan<byte> table = [1, 2, 3];`, in flash), of collection expressions (`Span<byte> data = [1, 2, count];`, on the stack), of inline arrays (`Bytes16`, `[InlineArray(8)]` structs) and of variables; `params ReadOnlySpan<T>` and `params Span<T>` parameters, whose arguments are on the stack (see [Stack buffers](#stack-buffers)); indexer, `Slice`, ranges and indices (`s[2..5]`, `s[^1]`), `CopyTo`, `Fill`, `Clear`; `MemoryExtensions` (`IndexOf`, `SequenceEqual`, `StartsWith`, ...), `BinaryPrimitives`, `MemoryMarshal` (`Read`, `Write`, `Cast`, `AsBytes`) and `BitConverter` (`IsLittleEndian`, `SingleToInt32Bits` and the other bits of floats, `TryWriteBytes`, `ToInt32` and the others of a span or an array; `GetBytes` needs a heap), at any offset, also on a chip that faults on unaligned words; `BinaryPrimitives` give .NET's numbers on a big-endian chip too (the STM8), where `MemoryMarshal` and `BitConverter` have the chip's order, as .NET has on such a processor |
| Fixed text | String literals anywhere a string may be: printed, compared, measured and searched (`Length`, `s[i]`, `==`, `IndexOf`, `StartsWith`, `switch`); each is a constant object in flash (8 bytes and 1 byte per char on the Pico) |
| Printed text | Text built and printed straight away, with no string ever made (also in the body of a `foreach` over a collection or a `using`, where C# makes it otherwise): `Console.WriteLine($"road : {lane}")`, `Console.Write("lane " + lane + '!')`, `x.ToString()` printed, `Console.WriteLine("{0,4} {1:X2}", a, b)`. Holes of numbers, bools, chars, text, enums (by name, `[Flags]` combined), structs (their `ToString`) and nullables; alignments (`{x,5}`, `{x,-5}`); the formats `D`, `D<n>`, `X<n>`, `x<n>` and `G` of whole numbers, `G` and `R` of floats; dates with every format of theirs (`$"{now:HH:mm:ss}"`, `now.ToString("d")`, `Console.WriteLine(now)`, see [Date and time](date-and-time.md)) |
| Type objects | `typeof(X)`, `typeof(T)`: `Name`, `FullName`, `Namespace`, `ToString()` as .NET 10 writes them, `==`, `IsValueType`, `IsArray`, `IsEnum`, `IsClass`, `IsInterface`, `IsPrimitive`, `IsGenericType` (constant objects in flash) |
| Math | `Math` and `MathF`: trigonometry (`Sin`, `Cos`, `Tan`, `SinCos`, `Asin`, `Acos`, `Atan`, `Atan2`), hyperbolic functions and their inverses, `Exp`, `Log` (in any base), `Log2`, `Log10`, `Pow`, `Sqrt`, `Cbrt`; `Floor`, `Ceiling`, `Truncate`, `Round` (to digits, by every `MidpointRounding`), `Clamp`, `Sign`, `Abs`, `Min`, `Max`, `MinMagnitude`, `MaxMagnitude`, `CopySign`, `FusedMultiplyAdd`, `IEEERemainder`, `ScaleB`, `ILogB`, `BitIncrement`, `BitDecrement`, the reciprocal estimates, `E`, `PI`, `Tau`; for every whole-number type `Abs`, `Min`, `Max`, `Clamp`, `Sign`, `DivRem`, and `BigMul`; `double.Sin(x)` and the like, and generic math over float types (`T.Sqrt`, `T.Sin`, ...). The exact ones give .NET's bits; the transcendental ones the same bits on the PC and the Pico, and .NET's but for the last bit of a few results (see [differences](differences-and-gaps.md#where-a-program-behaves-differently)). A program links only the functions it calls (`Math.Sin`: 9 KB on the Pico) |
| Library | `Console.Write` and `WriteLine`; `TimeSpan` (factories in any unit, parts, totals, arithmetic, comparisons); `DateTime`, `DateOnly` and `TimeOnly` (parts, arithmetic, comparisons, `TryFormat` into a span), `DateTime.Now`, `Stopwatch.GetTimestamp` and `GetElapsedTime`, `Environment.TickCount` (see [Date and time](date-and-time.md)); `System.Array`: `Copy`, `ConstrainedCopy`, `CopyTo`, `Clear`, `Fill`, `IndexOf`, `LastIndexOf`, `Reverse`, and `Sort` and `BinarySearch` of numbers, bools and structs that implement `IComparable<T>` |
| Hardware | `ChipSharp.Hardware`: `Pin` (`Output`, `Input`, `Write`, `Read`, `Toggle`, `Watch`, `WatchRising`, `WatchFalling`, `Unwatch`), `Timing` (`Delay(TimeSpan)`, `DelayMilliseconds`, `DelayMicroseconds`, `EveryMilliseconds`, `EveryMicroseconds`, `AfterMilliseconds`, `AfterMicroseconds`, `Stop`), `Registers.Read` and `Write`, `Clock.Start`, and `[Interrupt]` methods (see [Interrupts](interrupts.md)); the serial ports and the console's input, the analog inputs, the PWM outputs and the I2C and SPI buses: `Uart` (and `Console.Read`), `Adc`, `Pwm`, `I2c`, `Spi`, `SdBus` and `CameraBus`; and `ChipSharp.Components`, the parts connected to the chip: `Lcd`, `SevenSegment`, `Ds1307`, `SdCard`, `SdCardSdio` and `Fat`, the I2C sensors `Bme280`, `Mpu6050`, `Aht20`, `Sht31`, `Bh1750`, `Ina219` and `Ads1115`, the bus parts `Hc595`, `Hc165`, `Mcp3008`, `Mcp4822`, `Ds3231`, `At24c`, `Pcf8574`, `Mcp23017` and `Pca9685`, the displays `Ssd1306` (with `Frame` and `Font5x7`), `Max7219`, `Tm1637` and `Tft`, and the pin, PWM and serial parts `Button`, `Encoder`, `Relay`, `Buzzer`, `Servo`, `Motor`, `TwoPinMotor`, `Stepper`, `StepDir` and `Gps`, the radio parts `Rc522`, `Nrf24` and `EspAt`, and the timing-protocol parts `Ultrasonic`, `Dht`, `OneWire` and `Ds18b20`, `Hx711`, `IrNec` (and `NecDecoder`) and `Keypad` (see [Hardware](../hardware/index.md)) |
| Failures | Where .NET throws (an index outside an array, a whole number divided by zero, `int.MinValue / -1`, a `TimeSpan` too long, a field of null, a cast that fails, ...), the program stops with the message .NET prints: on standard error with exit code 1 on the PC, over the console's serial port (the Pico's UART0, the Uno's USART0) and then at a breakpoint on a chip; on the PC and a chip with a heap a `catch` can take it instead, as the exception .NET throws there (see [Catching exceptions](#catching-exceptions)) |

## On the PFS154 and the STM8S103

The first table holds on both chips, which have no heap, with these differences. There is no `double`: SDCC's has 32
bits, so a program that uses one is refused (`chipsharp check` names each place); `float` and `MathF` work, bit for bit
as .NET computes them: ChipSharp's IEEE 754 routines take the place of SDCC's own, which are not IEEE 754's (see
[Floats on the two chips](../targets/pfs154-stm8s103.md#floats-on-the-two-chips)). A target may keep SDCC's own for their flash
(`"c": { "floatRoutines": "sdcc" }`): they drop the bits a sum or product shifts out instead of rounding to nearest,
flush subnormals to zero and do not carry NaN and infinity through (SDCC's `lib/src/_fsadd.c` and the others), so
`65535f + 2147483648f` is 2.147549E+09 (.NET: 2.1475492E+09) and a value .NET makes NaN can come out as a number;
`chipsharp check` notes each method that computes with floats there. `nint` and `nuint` have 16 bits. `Console` writes only on the STM8 (UART1). What runs is what the
suites show: every program of every corpus the differential tests compare with .NET that needs neither a heap nor a
`double` and fits the chip builds with the `c` code generator and SDCC, runs in chipsim and prints what .NET prints (the
backend suite, with a list of what each chip skips and why), and the hardware suite's cases pass on the STM8 (16) and on
the PFS154 (7, 2 skipped). The chips' limits are in [Limits of the two chips](../targets/pfs154-stm8s103.md#limits-of-the-two-chips) and
[what does not fit](differences-and-gaps.md#what-does-not-fit-the-small-chips).

## On the CH32V003

The first table holds on the CH32V003 as it stands, as on the Uno: a 64-bit `double` and `float`, both in software and
bit for bit like .NET, every whole number, `Math` and `MathF`, dates and their text, the hardware and
`ChipSharp.Components`. What runs is what the backend conformance suite shows: of the corpora's programs, the 89 that
make no object and fit print in `chipsim ch32v003` what .NET prints; 65 make objects, five need more than its 16 KB
of flash and one more stack than its 2 KB of SRAM (see [What runs on the CH32V003](../targets/ch32v003.md#what-runs-on-the-ch32v003) and
[The CH32V003 limits](../targets/ch32v003.md#the-ch32v003-limits)).

## On a chip with a heap (the Pico, the ESP32-C5, the ESP32, the ESP32-S3 and the PC)

The ESP32-C5 (no FPU: `float` and `double` in software, bit for bit like .NET; 224 KB of heap, 16 KB of stack that the stack
check guards) takes every program of every corpus the differential tests compare with .NET, this table's included: the
backend conformance suite runs them in `chipsim esp32c5` with none skipped. So do the ESP32 (a 128 KB heap) and the
ESP32-S3 (256 KB), whose FPU computes `float` (`double` is in software), in `chipsim esp32` and `chipsim esp32s3` and
in Espressif's QEMU, 159 of 159 on each (see [What runs on the ESP32 and the
ESP32-S3](../targets/esp32-esp32s3.md#what-runs-on-the-esp32-and-the-esp32-s3)).

| C# | What works |
|---|---|
| Classes | The program's classes, `sealed`, `abstract`, nested and derived from each other: `new`, fields (of objects too: lists, trees), field initializers, constructors (`this(...)`, `base(...)`), instance and static members, object initializers, `null`, `?.`, `??`, `??=`, `ReferenceEquals`; objects in locals, parameters, fields, arrays and static fields. The garbage collector frees what the program no longer reaches |
| Records | `record` / `record class` (positional, with members of their own, derived, generic, `sealed`, `abstract`): `init` properties, `required` members, `with`, `Deconstruct`, `Equals`, `==`, `GetHashCode` and `ToString` as C# makes them (`Point { X = 1, Y = 2 }`) |
| Virtual calls and interfaces | `virtual`, `override`, `abstract`, `sealed override`, `base.M()`, `new virtual`; interfaces (explicit implementations, default methods, properties, generic interfaces with `in`/`out` variance); `object`'s `Equals`, `GetHashCode` and `ToString`. A call only one method can answer is a plain call, and a method no object of the program can run is left out |
| Type tests and casts | `is`, `as`, `(T)x`, `x is Square s`, property patterns, `switch` on types, against classes, interfaces, `object` and arrays; a failed cast stops with .NET's `InvalidCastException` message; `x.GetType()` |
| Strings | Text built and kept (`string s = $"..."`, `+`, `+=`, `ToString()` with the formats printed text has, `string.Concat`, `string.Join` of an array, `string.Format` of a literal format), in fields, arrays and collections; `Substring`, `IndexOf`, `Replace`, `Trim`, `PadLeft`, `ToUpper`, `Split`, `Insert`, `Remove`, `ToCharArray`, `new string(...)`, `CompareOrdinal`, `CompareTo`, `IsNullOrEmpty`, `GetHashCode`, ...; `int.Parse` and `TryParse` (and those of the other whole numbers); spans of chars; the text of dates kept (`string s = now.ToString("D")`), and `Stopwatch` objects (`Stopwatch.StartNew()`, `Elapsed`, `Restart()`) |
| StringBuilder | Its constructors, `Append` of every kind (also `Append($"...")` part by part), `AppendLine`, `AppendFormat` of a literal format, `AppendJoin` of an array, `Insert`, `Remove`, `Replace`, `Clear`, `Length`, `Capacity`, the indexer, `ToString`, with .NET's results and messages |
| Boxing | Any value as an object or an interface (`object o = 5;`, `object[] { 1, "a", 2.5, Color.Red, point }`, `IComparable c = 4;`), named and compared as .NET does; unboxing (`(int)o`, `o is int n`, `switch` on values) with .NET's rules; objects in formatted text (`$"{shape}"`, `string.Format("{0}", o)`) |
| Generics over classes | Generic classes (`class Stack<T>`, `class Derived<T> : Base<T>`), classes, interfaces, `object` and arrays as type arguments, constraints (`class`, a base class, an interface, `new()`), `default(T)`, `new T()`, generic virtual methods; `EqualityComparer<T>.Default` and `Comparer<T>.Default` |
| Delegates, lambdas, events | `Action`, `Func<...>`, `Predicate<T>`, `Comparison<T>`, `EventHandler<T>` and your own delegate types; lambdas that capture variables, `this` and loop variables; static, instance, virtual, extension and library methods as delegates; `+=`, `-=`, multicast with .NET's order; field-like events and events with `add`/`remove`; `d?.Invoke(x)` |
| Exceptions | `throw` of .NET's exceptions (`InvalidOperationException`, `ArgumentException` with its parameter name, `KeyNotFoundException`, ...) and of your own derived ones; `ArgumentNullException.ThrowIfNull` and the like; `try`/`catch` and every way of it C# has (see [Catching exceptions](#catching-exceptions)); an exception as a value (`Message`, `GetType()`, `ToString()`, `InnerException`, `GetBaseException()`, `ParamName`, your own properties). An exception nothing catches stops the program with what .NET prints for it |
| Collections | `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>`, `KeyValuePair<TKey, TValue>`: .NET 10's own code, so the same growth, order, checks and messages; `foreach`; collection initializers (`new List<int> { 1, 2 }`, `{ ["a"] = 1 }`) and collection expressions of values, text and objects into a list, an array, `IEnumerable<T>`, `IReadOnlyList<T>`, `IList<T>`, ... (`List<string> names = ["a", b];`, `Lane[] all = [north, .. others];`, `[.. names, "c"]`, `[.. Words()]`, `[]`); tuples as elements and as dictionary keys (`foreach (var ((row, column), value) in grid)`) and their text, `(3, three)`, boxed too; `List<T>`'s methods that take a delegate (`FindAll`, `ConvertAll`, `Exists`, `RemoveAll`, `Sort(Comparison)`, ...); arrays as `IEnumerable<T>`, `IList<T>`, `IReadOnlyList<T>`, ... |
| Arrays on the heap | Arrays returned, kept in fields, of a size known only when the program runs (`new int[n]`), arrays of arrays, of strings and of objects (and spans of them: `Span<string> s = names;`), `null`; `Array.Resize`, `Clone` and the `Array` methods that take a delegate (`Find`, `FindAll`, `Exists`, `ForEach`, `ConvertAll`, `Sort` with a `Comparison`) |
| Iterators | `yield return` and `yield break`, with `foreach`, `try`/`finally` and `using` inside (a `finally` runs when the `foreach` over it ends early), in generic methods and as a collection's `GetEnumerator()` |
| Memory | `GC.Collect()`, `GC.GetTotalMemory(bool)`, `GC.KeepAlive(object)` |

## Catching exceptions

A program catches an exception and goes on, as on .NET, on the PC and on every chip with a heap:

```csharp
for (var i = 0; i < 4; i++)
{
    try
    {
        Console.WriteLine(100 / readings[i]);
    }
    catch (DivideByZeroException)
    {
        Console.WriteLine("no reading");
    }
    catch (IndexOutOfRangeException e) when (i > 0)
    {
        Console.WriteLine($"{e.GetType().Name}: {e.Message}");
    }
    finally
    {
        count++;
    }
}
```

| C# | What works |
|---|---|
| Catch clauses | `catch (T)` and `catch (T e)`, several on one `try` in their order (derived types before their bases), a catch of anything (`catch`, `catch (Exception)`), `when` filters, a catch of a type parameter (`catch (T e)` with `where T : Exception`) |
| Throwing on | `throw;` (the exception caught), `throw e;`, a new exception with the caught one as its `InnerException`, a throw in a catch or in a finally (which replaces the exception on its way, as in .NET) |
| Nesting | try blocks inside try blocks, catches and finally blocks; in loops, with `break`, `continue`, `return` and `goto` out of them; in recursion, through delegates and virtual calls |
| On the way | every `finally` between the throw and the catch runs, innermost first, and so do the `Dispose` of `using` and `foreach` and an iterator's own `finally` blocks; a variable the try block changes has its last value in the catch, the finally and after |
| ChipSharp's own checks | caught as the exception .NET throws there, of its type, with its message and `ParamName`: `IndexOutOfRangeException`, `NullReferenceException`, `DivideByZeroException`, `OverflowException` (`int.MinValue / -1`, `Parse`, `TimeSpan`), `ArithmeticException`, `InvalidCastException`, `FormatException` (`int.Parse`), `ArgumentException`, `ArgumentNullException` and `ArgumentOutOfRangeException` (spans, `Substring`, `Array`'s methods, `Math.Round`, a pin, a serial port or a bus the chip has not), `InvalidOperationException`, `OutOfMemoryException` (while the heap has room for it), `DataMisalignedException`, `PlatformNotSupportedException`; and what the library throws in C# (`KeyNotFoundException`, a list's index, ...) |
| An exception nothing catches | stops the program with what it always printed, the same as in a program without a `catch`, and runs no `finally` (.NET 10 runs them after it prints): see [the differences](differences-and-gaps.md#where-a-program-behaves-differently). A stack overflow stops the program as before: .NET does not let a program catch one either |

| Target | `try`/`catch` |
|---|---|
| The PC: `host` (llvm) and `host-c` (the C code generator) | Yes |
| The Pico (RP2040, ARMv6-M), the RP2350-Zero (ARMv8-M with its FPU), the Blue Pill (Cortex-M3), the Black Pill and the nRF52840 (Cortex-M4F) | Yes |
| The ESP32-C3, ESP32-C5 and ESP32-C6 (RV32) | Yes |
| The ESP32 and the ESP32-S3 (Xtensa, register windows), the ESP8266 (Xtensa, call0) | Yes |
| The Uno, the Nano, the Pro Micro, the ATtiny85, the CH32V003, the PFS154, the STM8S103 | No heap: `chipsharp check` refuses a catch where its `try` starts: "catching exceptions (try/catch) needs a heap, and the target 'uno' (2 KB RAM) has no heap: ... Report failures through return values instead". A `throw` was refused there already, and a failure still stops the program |
| The interpreter (`--engine interpreter`, `host-vm`, `host-bytecode`) | Not yet: `check` says a catch arrives later, as before |

**What it costs.** A program without a `catch` is built exactly as before, to the byte: its `try`/`finally`, `using`,
`foreach` and `throw` too. One with a `catch` pays for it alone:

- **Flash.** A small program that catches an index outside its array, and makes no other object: 2.4 KB without the
  `try`/`catch`, 13.3 KB with it on the Pico; 3.1 and 14.6 KB on the Blue Pill; on the ESP32-C3 1.9 and 9.4 KB of IRAM, 2.7 and
  13.2 KB of DRAM. Most of that is the heap and its collector (about 5 KB), which an exception, an object, needs, and the text
  of an exception nothing catches (about 2 KB). In a program that makes objects and throws already (a list of readings, a
  `throw`), a `catch` of a division by zero and of a list's index adds 3.1 KB on the Pico (14.6 to 17.7 KB), 3.3 KB on the
  Blue Pill, 2.0 KB of IRAM and 3.1 KB of DRAM on the ESP32-C3: the frames' code, the catch runtime and the makers of the
  runtime's exceptions that the program's catches can take, only those.
- **RAM.** A frame of 34 pointers on the stack, 136 bytes on a chip (272 on the PC), for each depth of try blocks a method
  has while it runs (try blocks one after another share one); 512 bytes (1 KB on the PC) that keep a failure's text while a
  catch may take it; and the 900 bytes any program that prints an exception's text has.
- **Time.** Entering a try block keeps the registers a function keeps for its caller (10 to 30 stores; on the ESP32 and
  the ESP32-S3 it first spills the register windows to the stack, as a collection does); leaving it is one store; a throw
  looks through the try blocks running for a catch of its type before it goes anywhere.

**How it works.** A try block with a catch sets up a handler frame where it starts, setjmp's way: the runtime keeps the
stack pointer, the return address and the registers the function keeps for its caller, and links the frame in front of
the chain of those running (`chipsharp_try_enter`, a few instructions of assembly for each processor:
src/ChipSharp.Runtime.Shared/chipsharp_catch.c). A throw, or a failure of ChipSharp's own checks made the exception .NET
throws, looks for a frame whose catches take it, then goes back into the innermost frame's `chipsharp_try_enter`, which
returns a second time: the function tests the exception's type in the order of its catches, runs a filter's code, or runs
a `finally` (a `using`'s `Dispose`, a `foreach`'s) and throws it on to the next frame. A finally that does nothing (a
`List<T>` enumerator's `Dispose`) needs no frame. The variables a try block changes are kept in memory (C's `volatile`
next to setjmp), so the catch reads what was last written; the frames live in the functions' stack frames, so a frame
left behind is never read again, and the collector, which reads the stack from where it is now, sees no stale roots, while
the exception itself stays in a local of the catching function. The frontend makes the regions plain IL and frames
(src/ChipSharp.Frontend/ExceptionFrames.cs) before anything else reads a method, and the same TIR serves both code
generators. The other ways were dearer for these chips: LLVM's zero-cost exceptions need unwind tables for every function
that an exception may pass through, an unwinder and a personality routine (tens of KB of flash, before the tables), which
LLVM does not have for the AVR or for Xtensa's windowed calls and C (SDCC) has not at all; and an error code checked after
every call costs flash and time in every function of every program, a catch or not.

## Stack buffers

A buffer of a fixed size can live on the stack of the method that uses it, with no heap and no `stackalloc`, on every
chip. Plain C# does it:

```csharp
Span<byte> command = [register, 0, level];      // a collection expression: the bytes on the stack
ReadOnlySpan<byte> digits = [63, 6, 91, 79];    // constants only: a table in flash, never copied
I2c.Write(bus, address, register, level);       // a params span: the arguments on the stack

Bytes16 reply = default;                        // a ready-made buffer of ChipSharp.Hardware
I2c.Read(bus, address, reply);                  // passed where a Span<byte> is wanted
Console.WriteLine(reply[0] + reply[^1]);

Text16 line = default;                          // 16 chars, a line of a 16x2 LCD
now.TryFormat(line, out var written, "HH:mm:ss");
Lcd.Line(0, line[..written]);
```

| C# | What it is |
|---|---|
| `Span<T> s = [a, b, c];`, `ReadOnlySpan<T> s = [a, b, c];` | C# keeps the elements in a local of the method (an inline array, .NET's `InlineArray3<T>`, or one of its own past 16 elements) and the span views it, as it would a `stackalloc`. Of numbers that are all constants, a `ReadOnlySpan<T>` is constant data instead, in flash. `[x]` views the variable C# keeps `x` in, `[]` is an empty span. A spread (`[.. head, 4]`) has a length known only when the program runs: C# makes it an array, which needs a heap |
| `params ReadOnlySpan<T>`, `params Span<T>` | A call passes its arguments the same way: `Send(1, 2, value)` for `static void Send(params ReadOnlySpan<byte> data)`. ChipSharp.Hardware's `I2c.Write(bus, address, register, value)` and `Spi.Write(bus, command, value)` take their bytes so, and so do `Uart.Write`, `Storage.Write`, `Ble.Write`, the displays' `Show`, the memories' `Write` and the others [Names, not numbers](../hardware/names.md#the-bytes-themselves-params) lists |
| `Bytes8`, `Bytes16`, `Bytes32`, `Bytes64`, `Bytes128`, `Bytes256`, `Text16`, `Text32` | ChipSharp.Hardware's buffers of bytes and of chars: index them (`reply[3]`, `reply[^1]`), slice them (`line[..written]`), run `foreach` over them, pass them where a span is wanted; `Bytes16.Length` is their size. `default` is all zeros |
| `[InlineArray(8)] struct Samples { private ushort _first; }` | The program's own: N elements of a value type (numbers, bools, chars, enums, structs; on a chip with a heap objects too) in a row, as .NET lays them out, used as the ones above |
| A struct as bytes | `MemoryMarshal.AsBytes(new Span<Reading>(ref reading))` is the struct's own memory as bytes, to send it whole or fill it from a port; `MemoryMarshal.Write(packet[1..], in reading)` and `MemoryMarshal.Read<Reading>(packet[1..])` copy it into and out of a buffer at any offset. The bytes are in the chip's order (the STM8's is big-endian) |

A picture's rows drawn as text are constants there too: `matrix.Show(Picture.Row(".##..##."), ...)` passes 8 bytes
on the stack that ChipSharp worked out while it built the program, with no string in the image
([Pictures drawn as text](../hardware/names.md#pictures-drawn-as-text)).

**What they cost.** A buffer takes its elements in the method's stack frame and nothing else: a `Bytes16` 16 bytes,
`[a, b, c]` of bytes 3; the C compiler or LLVM keeps fewer when it can (in registers, or none when the values are
known). It is zeroed where C# zeroes it. `chipsharp build` says how much a program's buffers take at most, inline arrays
and stackallocs together, along the deepest chain of calls from `Main` (with an interrupt handler's on top):

```
flash 3.8 KB of 31.5 KB (12.2%), RAM 75 bytes of 2 KB (stack 512 bytes reserved); stack buffers up to 70 bytes (70 bytes in Program.Main)
```

When that is more than the stack the target keeps, the line says so (", more than the 512 bytes of stack reserved"); a
method with buffers that calls itself again has no bound, and the line names it ("stack buffers 16 bytes in
Program.Walk each time it calls itself again: no bound"). A program with no inline array is reported as before. On a
chip with little RAM (the Uno's 2 KB, the PFS154's 128 bytes) a big buffer is better in a static field (`static Bytes256
page;`), which the build counts among the variables.

**Where they work.** In the native code of every target (the llvm and c code generators: the PC, every chip, the PFS154
and the STM8S103 through SDCC), checked against .NET's output on the PC (`host` and `host-c`) and in the simulators of
the Uno, the Pico, the RP2350, the Blue Pill (Renode), the ESP32-C3, C5, C6, ESP32, ESP32-S3, ESP8266, CH32V003 and
STM8S103, and on the PFS154 by its pins. The interpreter (`host-vm`, `--engine interpreter`) keeps the C# it had: there
`chipsharp check` says "inline arrays (a collection expression as a span, ...) are the native code's only, and this
build of the target 'host-vm' is for the interpreter", and `stackalloc` or an array does the same. As on .NET, an
inline array's built-in `Equals` and
`GetHashCode` (a boxed one's, a record struct's `==` over one) stop the program with .NET's NotSupportedException
("Calling built-in Equals() or GetHashCode() on type marked as InlineArray is invalid.").

**How it works.** Roslyn writes an inline array as a struct with one field and `[InlineArray(N)]`, and reads and writes
it only through helpers it puts in the program (`InlineArrayAsSpan`, `InlineArrayElementRef`, ...), whose bodies use
`Unsafe`. ChipSharp lays the struct out as one field of N elements and takes the helpers for what they do: the span of
the field, the address of an element (C# checks the index it gives them; any other goes through the span, whose indexer
checks it), or the field itself (src/ChipSharp.Frontend/InlineArrays.cs). The same TIR serves both code generators.

## When chipsharp check says no

`chipsharp check` (and `build`) name each C# feature the program uses that ChipSharp does not compile, where, and what
to write for now. On a chip without a heap, everything that needs one says so; here the M3 traffic light, checked for
a Pico whose target file says `"heap": false` (first lines):

```
error: PicoTrafficLightM3.dll uses 10 C# features that ChipSharp does not compile yet (60 places):
  generics over classes (a class, an interface, object or an array as a type argument) need a heap, and the target 'pico-no-heap' (264 KB RAM) has no heap: 31 places in the top-level statements (IL_0000, IL_0012 and IL_0024), ... Use numbers, bools, enums and structs as type arguments: ChipSharp makes the code once for each.
  creating objects (new ...) needs a heap, and the target 'pico-no-heap' (264 KB RAM) has no heap: 5 places in the top-level statements (IL_000d, IL_001f, IL_002a and 2 more). Use structs and static methods.
  ...
For every place, run: chipsharp check PicoTrafficLightM3.dll -t pico-no-heap --details
```

A feature that is not there yet "arrives later" (`multi-dimensional arrays (int[,]) arrive later: ... For now, use a
one-dimensional array and compute the index: row * width + column.`); a library method ChipSharp does not have "is not
available yet", followed by the list of the library methods it can call (`--details` gives each with its parameters).
The limits of the SDCC chips (`double`, `Pwm.Duty`, a console input the PFS154 has not, a pin event on the PFS154's
other pins) are found the same way, before SDCC runs: see [Limits of the two chips](../targets/pfs154-stm8s103.md#limits-of-the-two-chips). So are the
CH32V003's (its debug and reset pins, two pins of one EXTI line both watched, two frequencies on one timer,
`Adc.Temperature`), with the pins by their names:

```
error: Lights.dll uses 2 C# features that ChipSharp does not compile yet (2 places):
  pin 27 (PD3) cannot be watched while pin 19 (PC3) is, on the target 'ch32v003-evt': 1 place in the top-level statements (IL_0019). Both are on EXTI line 3, which watches one pin at a time: watch pins of different lines, or Pin.Unwatch pin 19 (PC3) before watching pin 27 (PD3).
  pin 28 (PD4) cannot run at 50 Hz (Pwm.Output's frequency) while pin 16 (PC0) runs at 1000 Hz, on the target 'ch32v003-evt': 1 place in the top-level statements (IL_002e). Both are TIM2's, whose outputs have one frequency: give both the same, use a pin of another timer, or Pwm.Stop pin 16 (PC0) first.
For every place, run: chipsharp check Lights.dll -t ch32v003-evt --details
```

See [The CH32V003 limits](../targets/ch32v003.md#the-ch32v003-limits).
