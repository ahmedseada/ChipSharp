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
`"link.heap"` names a region of `"memory"`, and `"capabilities.heap"` says how much of it the heap takes. The H743's heap
is its 512 KB AXI SRAM; the [ESP32-CAM](../targets/esp32-cam.md)'s is its 4 MB of PSRAM (a `"psram"` region at
`0x3F800000`, the window the ESP32's cache maps it to), which the runtime brings up before the first object; the
[ESP32-S3 N16R8](../targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)'s
is its 8 MB of octal PSRAM (a `"psram"` region at `0x3C000000`, the S3's data cache's window). The RAM of
the variables then keeps them and the stack alone, and `build` says where the heap is:

```
iram 12.5 KB of 128 KB (9.8%), dram 2.3 KB of 192 KB (stack 16 KB reserved), heap 4096 KB in psram (4096 KB)
```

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
grow without end check the stack pointer when they start (four instructions); the others cost nothing.

**`chipsharp build --verify-heap`** checks the whole heap before and after every collection (block sizes, headers,
every reference, the marks, the free lists) and stops a program whose heap is corrupted, saying what is wrong and where:
`Fatal error. The heap is corrupted: a reference into the middle of a block at 0x20008a44 (found before collection 1).`
A collection then takes 2 to 3 times as long. The GC tests run with it on.

**`System.GC`:** `GC.Collect()` collects now; `GC.GetTotalMemory(bool)` gives the bytes of the objects not known to be
garbage (after a collection when asked); `GC.KeepAlive(object)` keeps an object until there.
