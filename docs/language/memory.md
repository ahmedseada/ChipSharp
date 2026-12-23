# Memory

**A heap only when the program uses one.** A program that makes no object, keeps no string and calls nothing of
`System.GC` (the whole program: the library code it calls too) is built as for a chip without a heap: on the Pico no
heap region and none of the collector's code, on the PC no memory taken from Windows. `chipsharp build` says which:

```
flash 5.1 KB of 2048 KB (0.2%), RAM 20 bytes of 264 KB (stack 8 KB reserved)                    examples/pico-traffic-light
flash 16.9 KB of 2048 KB (0.8%), RAM 1.1 KB + heap 224 KB of 264 KB (stack 8 KB reserved)        examples/pico-traffic-light-m3
```

Flash holds the code, the constants (string literals, constant tables, type descriptors and type objects) and the
starting values of the variables; RAM the static fields, then the heap (the target's `"heap"`, when the program uses
one), and the stack (`"link.stack"`) at its end. For the PC, `build` gives the size of the `.exe`. A program that does
not fit says so with both sizes: `PicoBlink does not fit in target 'tiny-flash': its code, constants and the starting
values of its variables need 1.1 KB of flash, 664 bytes more than the target's 512 bytes.`

**A heap in a RAM of its own.** A board file can put the heap in another memory than the static fields and the stack:
`"link.heap"` names a region of `"memory"`, and `"capabilities.heap"` says how much of it the heap takes. The
[ESP32-S3 N16R8](../targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)'s
heap is its 8 MB of octal PSRAM (a `"psram"` region at `0x3C000000`, the S3's data cache's window), which the runtime
brings up before the first object. The RAM of the variables then keeps them and the stack alone, and `build` says where
the heap is.

**A heap in several RAMs.** `"link.heap"` can also list several regions of `"memory"`:

- the heap starts in the first: a RAM of its own, or the data region (between the variables and the stack, as without
  `"link.heap"`);
- it takes each of the others whole;
- `"capabilities.heap"` is its bytes in all of them, so the first has what the others leave of it.

The collector keeps its marks in the first region. A block never spans two regions, so an object is never bigger than
the biggest one; a new object goes into the smallest free block that holds it, whichever region that is. Finding the
region of an address is a compare or two, so collections take no longer: on the ESP32-S3 in chipsim, a collection of
8000 live objects took 28.7 ms in its three regions (309 KB), 30.4 ms in its one region of 256 KB before. A target
whose heap is in one region builds exactly as before. The chips that use it:

- STM32H743 (`weact-h743`): the AXI SRAM's 512 KB, then SRAM1-SRAM3 (288 KB, whose clocks the runtime turns on) and
  SRAM4 (64 KB): 864 KB.
- ESP32-S3 (`esp32s3-devkitc`): 256 KB between the variables and the stack, then the ROM's boot stacks (21 KB, free
  once the program runs) and the first half of SRAM2 (32 KB; the other half is the data cache's): 309 KB. Then the
  module's PSRAM, when it has one (below).
- ESP32-CAM (`esp32-cam`): the 4 MB of PSRAM, then SRAM1 (128 KB of internal RAM, faster than the PSRAM): 4224 KB.
- ESP32 (`esp32-devkitc`): 256 KB of DRAM, then the module's PSRAM, when it has one (below).
- Pimoroni Pico Plus 2 (`pico-plus2`): the 8 MB of PSRAM on the RP2350's QMI chip select 1, then 480 KB of SRAM:
  8672 KB ([The heap in the PSRAM](../targets/pico-plus2.md#the-heap-in-the-psram)).

`build` gives each region:

```
flash 16.8 KB of 2048 KB (0.8%), dtcm 1.2 KB of 128 KB (stack 16 KB reserved), heap 512 KB in axisram (512 KB) + 288 KB in sram123 + 64 KB in sram4: 864 KB in all
iram 13.4 KB of 389.8 KB (3.4%), dram 15.8 KB + heap 256 KB of 389.8 KB (stack 16 KB reserved), heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram when it answers
```

**A PSRAM the module may not have.** Some boards come with different modules: the ESP32-S3-DevKitC-1 with an N8 (no
PSRAM), N8R2, N8R8, N16R8, N32R8 or N32R16V; the ESP32-DevKitC with a WROOM-32 (no PSRAM) or a WROVER (4 or 8 MB). Their board
files list the PSRAM in `"link.heap"` after the SRAM's regions. No new key: a region in the chip's PSRAM window listed
after the first is the PSRAM the board may not have.

- A program that makes objects brings the PSRAM up when its heap starts.
- When the PSRAM answers, it joins the heap: as much of it as it has, up to the region's size. It becomes the heap's
  first region, so it keeps the collector's marks (1/32 of it).
- When it does not answer, the heap is the SRAM's regions, as without it. There is no error.
- A PSRAM listed first (the ESP32-CAM's, the S3 N16R8's) is still required: the program stops with a fatal error when
  it does not answer.

The S3 DevKitC's region is the first 16 MB of the data cache's window (the MMU's entries 0-255), so an 8 MB or a
16 MB octal PSRAM is used whole, and a program whose code runs from the flash (below) maps it from entry 256. The N8R2's
quad PSRAM does not answer the octal commands: it is not used. The ESP32 DevKitC's region is the cache's 4 MB
window (an 8 MB PSRAM's upper half is out of reach), and the PSRAM joins only on an ESP32 of revision 3 (the ESP32-D0WD-V3
of a WROVER-E): older revisions have a PSRAM cache bug that needs code built with `-mfix-esp32-psram-cache-issue`, which
would change every image of the board. On a WROVER, GPIO16 and 17 are then the PSRAM's: leave them alone in a program
that makes objects. `build` says the PSRAM is optional:

```
iram 16.1 KB of 389.8 KB (4.1%), dram 20.1 KB + heap 256 KB of 389.8 KB (stack 16 KB reserved), heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram when it answers
iram 16.6 KB of 128 KB (13.0%), dram 4.5 KB + heap 256 KB of 320 KB (stack 16 KB reserved), heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers
```

A program that makes no object builds as before, byte for byte. Checked in Espressif's QEMU with and without PSRAM
(and, for the ESP32, with revision 3's eFuses and without).

**The ESP chips' heaps take the RAM their ROMs leave.** The ROM of an ESP chip uses some of the SRAM while it boots (its
stack and data). Once it has jumped to the program, ChipSharp's heap takes what nothing needs any more:

- the ESP32: all of SRAM1 (128 KB): its DRAM is now 320 KB, the heap 256 KB (it was 128 KB);
- the ESP32-S3: the ROM's boot stacks (21 KB) and half of SRAM2 (32 KB), as regions of their own;
- the ESP32-C3 and C6: the ROM's stack and start-up memory (10 KB and 11 KB) after their SRAM: 266 KB and 331 KB of
  heap (256 KB and 320 KB before).

What the image loads stays where it was, clear of the ROM's memory while it boots. The ROM's data that its functions use
while a program runs stays out of the heap on the S3, C3 and C6, and so does the ESP32's for its SPI flash functions
(in SRAM2), for a runtime that calls them. The ESP32's UART, delay and interrupt functions keep theirs at the start of
SRAM1 (0x3FFE0000-0x3FFE0440), which is now heap: ChipSharp calls none of them. The ESP32-C5 keeps its heap: its
interpreter firmware is built from the same chip file and stays as it is.

**Code in the flash on the ESP chips.** On the Pico, the STM32s and the other chips that run their code from flash, the
flash is the limit. The ESP32 family's ROM, though, loads the whole program into SRAM, so there the SRAM is the limit
(the ESP32's IRAM has 128 KB for the code and its DRAM 48 KB for the constants and variables; the S3's SRAM1 about
118 KB for all three, the C3's 98 KB, the C5's 129 KB, the C6's 161 KB), while the boards have 4 to 16 MB of flash. A
program too big for the SRAM now runs its code from the flash instead, through the chip's cache (XIP):

- The build links every program as before first. Only when it does not fit does it build it again with the program's
  own code (every function ChipSharp compiles from C#: the program, the library, the components) and its constants
  (string literals, tables, type descriptors) in the flash. So a program that fits is built exactly as before, byte for
  byte.
- The runtime stays in SRAM: the start-up, the interrupt entry and the runtime's interrupt handlers, the heap and the
  collector, Storage, the PSRAM's bring-up, the delays and the timing loops (`PulseCounter.Gate`, `Bitstream`). What
  must run while the cache is off, or at an exact time, is all there.
- `chipsharp build` says how much is in the flash:

```
iram 5.5 KB of 128 KB (4.3%), dram 636 bytes of 320 KB (stack 16 KB reserved); code in flash 132.1 KB of 3264.0 KB, constants in flash 62.5 KB of 4096.0 KB
```

How much a program can have then (the windows the cache shows the flash in, and the board's flash, which also holds
the image's RAM part and Storage's area):

| Chip | Code and constants in the SRAM | In the flash |
|---|---|---|
| ESP32 | code 128 KB (IRAM), constants and variables 48 KB (DRAM) | code up to 3.2 MB (IROM, `0x400D0020`), constants up to 4 MB (DROM, `0x3F400020`), within the 4 MB flash |
| ESP32-S3 | about 118 KB for code, constants and variables (373.75 KB on the N16R8, whose heap is in the PSRAM) | 16 MB of windows on the DevKitC (after its optional PSRAM's 256 pages), 24 MB on the N16R8 (after its PSRAM's 128), within the 8 or 16 MB flash |
| ESP32-C3 | about 98 KB | 8 MB of windows, within the 4 MB flash |
| ESP32-C5 | about 129 KB | 32 MB, within the 4 or 8 MB flash |
| ESP32-C6 | about 161 KB | 16 MB, within the 4 MB flash |

The variables, the heap and the stack stay in SRAM, so a program whose static fields do not fit still does not fit.

What it changes for a program that runs from the flash:

- Code from the flash runs as fast as from SRAM while it is in the cache; a miss waits while the cache reads a line
  from the flash: a 32-byte line in DIO at a 20 MHz flash clock takes about 8 µs, some 300 cycles of a CPU at 40 MHz
  (an estimate from the read's clocks, not measured). The runtime's own timing does not depend on it.
- While Storage erases or writes the flash, the cache is off: the interrupts wait until the ROM's call is done (an
  [Interrupt] method is in the flash too), up to 400 ms for a 4 KB sector's erase on a slow flash. A byte that comes
  to a UART meanwhile waits in its FIFO (128 bytes). Storage's area starts after the image's code and constants.
- The image: the app (`Name.bin`, behind ESP-IDF's bootloader) carries the code and the constants as segments the
  bootloader maps; the ROM-direct image (`Name.rom.bin`) has them after its RAM segments, which the ROM loads, as
  esptool's `elf2image --ram-only-header` writes them, and the program's start-up maps them itself, as ESP-IDF's
  bootloader would. Its RAM part ends with its SHA-256, which the C6's ROM checks (esptool's leaves it out).

A board file can ask for it whatever the size (a test's board does): `"link": { "flash": { "use": "always" } }`.
Checked in Espressif's QEMU (the ESP32, the S3, the C3 and the C6, the ESP32-CAM and the S3 N16R8 with their heaps in
the PSRAM; the C5's images by their layout); not yet tried on a real board.

**What things take on the Pico:** a string literal 8 bytes and 1 byte per char (in flash); an object its header (4
bytes) and its fields, rounded up to 8 (a list node with an `int` and a reference: 16 bytes); a boxed `int` 8 bytes, a
boxed `double` 16; a delegate 16; a string on the heap 8 bytes and its chars (1 byte each when all are below U+0100,
else 2), rounded up to 8; a type object 24 bytes in flash.

**The garbage collector** is a mark and sweep collector (`src/ChipSharp.Runtime.Shared/chipsharp_heap.c`). `new` takes
zeroed memory from the heap; when there is none left, the collector keeps every object the static fields, the stack,
the registers and other kept objects reach, and frees the rest, joining neighbouring free blocks. It never moves an
object. When there is still no room, the program stops with .NET's `OutOfMemoryException` message. A workload that
keeps text, arrays and chains of objects of many sizes, half the heap alive, runs in a 32 KB heap; with more and more
alive it runs out at around 60% of the heap.

**Interrupts wait for no collection.** The collector runs with interrupts on: on the simulated Pico a timer interrupt
every 200 µs came at most 201 µs after the one before while a heap 188 KB full was collected again and again. That is
safe because of two rules for interrupt handlers (see [Interrupts](interrupts.md)): they make no object and store none.

**Stack overflow.** A recursion with no end stops with `Stack overflow.`, as .NET does, on the PC and on a chip. A
Cortex-M0+ cannot catch it by itself, so on a chip (`"stackCheck": true`) the functions through which the stack can
grow without end check the stack pointer when they start (four instructions); the others cost nothing. A method with a big
array on the stack checks before it has the array, so one too big for the stack stops the program with the static fields
and the heap as they were. A method that copies big structs checks too, and so does every method that calls it.

What the check does not catch, on a chip:

- **The first instructions of a method with big structs**: one that copies, takes or returns structs of 128 bytes or more, from
  256 bytes of them on (32 and 64 bytes on the AVR boards). How much stack such a method needs is known only once the compiler
  has left out the copies the program can do without, so it checks when its variables have their room already. When that
  room is not there, an interrupt in the few instructions before the check still writes below the stack, over static fields
  or the end of the heap; so may the method, which can put an argument or two away first (4 to 20 bytes where it was seen).
  The program stops with `Stack overflow.` all the same. Arrays have no such gap.
- **Methods that do not check**: those that do not call themselves and have less than 256 bytes of arrays and structs (64 on
  the AVR boards). The check keeps 1 KB of the stack free for them, for the runtime and for an interrupt (128 bytes on the Uno and the CH32V003, 2 KB
  in an ESP-IDF app). Calls that go deeper than that after the last check write below the stack unseen.

**Big structs by value.** A struct of 128 bytes or more (32 on the AVR boards) that a program copies, passes or returns stays
in memory: a copy is one block of bytes, and a method gets the address of its caller's copy. Smaller ones go field by field.
That saves flash and stack: a program that passes a line of text of 128 bytes around takes 4.2 KB of flash and 0.9 KB of stack
on the Pico, where field by field it took 34 KB and 3.4 KB. It can cost time. Of ten programs tried on the Pico, the ESP32-C3 and
the ESP32 (simulated, the time of the whole program), five that mostly copy arrays in structs took about as long as field by
field, 1.2 times at worst and at 512 bytes no longer. The other five took:

| Struct | Time against field by field, mean of the 15 runs | Longest |
| --- | --- | --- |
| 128 bytes | 1.15 times | 1.8 times |
| 192 bytes | 1.21 times | 2.5 times |
| 256 bytes | 1.37 times | 3.9 times |
| 512 bytes | 1.67 times (14 runs) | 7 times |

Two kinds of program lose most:

- **A struct of nearly all zeros** (`new State { Mode = 3 }`, with 30 more fields). Field by field, the compiler worked most of
  such a program out while it built it. The longest times are all this program's, on the Pico. It takes more flash and stack
  too: 0.7 KB and 136 bytes there, with 128 bytes.
- **Loops that work on single fields of a struct they copy**, up to 1.7 times at 128 bytes and 2.2 times at 512.

What helps:

- **Pass a big struct by `in`, or by `ref` to a method that changes it**: then nothing is copied. The four programs tried so
  took 8 to 48 % less time at 128 bytes on the Pico and the ESP32-C3, two of them 13 and 18 % less on the Uno. The one of nearly
  all zeros takes 0.06 ms at 256 bytes on the Pico, not 0.14.
- **Make the methods and properties of a big struct `readonly`** when they change nothing. When one without
  `readonly` is called on an `in` parameter, C# copies the struct first, at each call: a program with a loop over 32 elements
  that reads each through `int At(int i)` takes 0.45 ms on the Pico, and 0.10 with `readonly int At(int i)`.

**Stack buffers.** A collection expression as a span (`Span<byte> data = [1, 2, count];`), the arguments of a `params`
span and ChipSharp.Hardware's `Bytes16` and the other buffers keep their elements on the stack of the method, like a
`stackalloc` (see [Stack buffers](what-compiles.md#stack-buffers)). A program that has one gets a last part in its
build's line, the most its buffers take at one time: `...; stack buffers up to 70 bytes (70 bytes in Program.Main)`,
with ", more than the 512 bytes of stack reserved" when they do not fit the stack the target keeps.

**Arrays on the stack.** An array of a constant size that stays in its method (`var buffer = new byte[2_000];`) goes on
the stack, and is zeroed each time it is made; so does a `stackalloc`. `chipsharp check -t <target>` and `chipsharp build`
warn when it is too big for the stack the target reserves: `"link.stack"`, or in a program that uses `Wifi`, `Ble` or `Net`
on an ESP32 or ESP32-S3 board (an ESP-IDF app) its task's stack, `"espIdf.stack"`.

```
warning: an array of 32 KB (byte[32768]) on the stack, more than the 16 KB of stack the target 'esp32-cam' reserves: 1 place in local function Fill (IL_0005). It works only in a program that leaves the stack more RAM. Keep it in a static readonly field, or make it smaller.
```

- It looks at each array alone, and at all of one method's together. It does not add up the arrays of methods that call
  each other.
- The reserve is what every program has. A program that makes no object has more on a chip with a heap: all the RAM its
  variables leave, on the Pico about 260 KB in place of 8. So has any program whose heap is in a RAM of its own (the
  ESP32-CAM, the ESP32-S3 N16R8, the STM32H743), but not as an ESP-IDF app. A bigger array works there; the warning comes
  all the same, because the first object, or `Wifi`, can take that room away, and the program then stops with `Stack
  overflow.`
- On a chip without a heap the stack always has all the RAM the static fields leave. There the warning comes only when the
  array and the reserve do not both fit in that: an array of 1 KB on the Uno gets none.

```
warning: an array of 1000 bytes (byte[1000]) on the stack, more than the 936 bytes of RAM the target 'uno' has left for it: 1 place in local function Fill (IL_0005). Of its 2 KB, the static fields take 600 bytes and 512 bytes are for the rest of the stack. Make it smaller.
```

- An array in a static field (`static readonly byte[] Buffer = new byte[32_768];`) is in RAM for good, not on the stack, and
  a program whose variables do not fit does not build. On a target with a heap, an array that a method returns
  (`static byte[] Buffer(int size) => new byte[size];`) is on the heap.
- There is no warning on the PC, for the interpreter (its VM has a stack of its own), nor on the Padauk chips, whose compiler
  keeps a method's arrays with the variables: the build says when those do not fit.
- `--quiet-warnings` leaves the warnings out.

**`chipsharp build --verify-heap`** checks the whole heap before and after every collection (block sizes, headers,
every reference, the marks, the free lists) and stops a program whose heap is corrupted, saying what is wrong and where:
`Fatal error. The heap is corrupted: a reference into the middle of a block at 0x20008a44 (found before collection 1).`
A collection then takes 2 to 3 times as long. The GC tests run with it on.

**`System.GC`:** `GC.Collect()` collects now; `GC.GetTotalMemory(bool)` gives the bytes of the objects not known to be
garbage (after a collection when asked); `GC.KeepAlive(object)` keeps an object until there.

## How much is free: `Memory`

`ChipSharp.Hardware.Memory` says how much memory a running program has left, as numbers read at once (no object made,
so an interrupt handler may read them too):

```csharp
using ChipSharp.Hardware;

Console.WriteLine($"heap: {Memory.HeapFree} of {Memory.HeapSize} bytes free");
Console.WriteLine($"ESP-IDF: {Memory.SystemFree} bytes free");   // 0 but in an ESP-IDF build
```

| Member | What it is |
|---|---|
| `Memory.HeapSize` | The bytes the heap has for objects: the target's `"heap"` less the collector's own bitmaps (1/32 of it) and mark stack, all its RAMs for a heap in several, a PSRAM that answered included; the same throughout a run. The Pico's is 221,952 bytes, the ESP32-S3's freestanding 306,432, an ESP-IDF build's 63,232 (its 64 KB block), the PC's 260,292,864 |
| `Memory.HeapFree` | The bytes of the heap's free blocks, which new objects take: `HeapSize` less what `GC.GetTotalMemory(false)` counts, so garbage not collected yet counts as taken (after `GC.Collect()` it is what the live objects leave). Free memory can be in pieces: an object as big as `HeapFree` may still not fit |
| `Memory.SystemFree` | In an ESP-IDF build (a program that uses `Wifi`), the internal RAM ESP-IDF's own heap has free for data (`heap_caps_get_free_size(MALLOC_CAP_INTERNAL \| MALLOC_CAP_8BIT)`): what Wi-Fi, lwIP and FreeRTOS have left beside the program's heap and stack (288,660 bytes on the S3 in QEMU, joined over its Ethernet). 0 where nothing but ChipSharp takes RAM: a freestanding chip, the PC |

They are the heap's, as `System.GC`'s methods are: a program that reads one has a heap (on the Pico, its 224 KB region
and the collector), and on a target without a heap (the Uno, the ATtiny85, the PFS154, the STM8S103, ...) `chipsharp
check` refuses them: `ChipSharp.Hardware.Memory (HeapFree, HeapSize, SystemFree) needs a heap, and the target 'uno' (2 KB
RAM) has no heap`. They are native code's (the `llvm` and `c` code generators); the interpreter's list of functions
(its ABI 3) does not have them. Checked on the PC (`host`, `host-c`), the Pico in rp2040js, and the ESP32-S3 in
Espressif's QEMU, freestanding and as an ESP-IDF app.
