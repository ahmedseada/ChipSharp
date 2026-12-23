# Registers

`Registers.Read(address)` and `Registers.Write(address, value)` reach any register of the chip, 32 bits at a time, for
what the other classes do not cover. The address is a multiple of 4 and comes from the chip's manual, as the bits do; to
change some bits of a register, read it, change them and write it back. (On an 8-bit chip a register has 8 bits, the
value's low ones, at any address.) Both can be called from an interrupt handler. A PC has no registers: `chipsharp check
-t host` refuses them.

They read and write memory by address too. That is what a DMA's buffer is for ChipSharp today: C# has no way here to get
an array's address, so the buffer is RAM the program leaves free.

## A buffer for a DMA

```csharp
// a program that makes no object leaves the STM32H743's AXI SRAM free: Source and Target are addresses in it
for (uint i = 0; i < Words; i++)
{
    Registers.Write(Source + 4 * i, i * 3);                   // memory
}

Registers.Write(StreamCount, Words);
Registers.Write(StreamFrom, Source);
Registers.Write(StreamTo, Target);
Registers.Write(StreamControl, MemoryToMemory | WholeWords | Enable);   // a register: the DMA reads Source from here on

while ((Registers.Read(Status) & Complete) == 0)              // a register: the DMA sets it when it is done
{
}

var last = Registers.Read(Target + 4 * (Words - 1));          // memory: what the DMA wrote
```

(The names are DMA2's stream 0 in ST's RM0433, its clock turned on before; DMA1 and DMA2 do not reach the DTCM, where the
variables and the stack are.)

**The order.** The compiler keeps `Registers` in the order you write, on every chip:

- what the program wrote to memory before a `Registers.Write`, an array's elements and fields too, is written when the
  register is;
- what it reads from memory after a `Registers.Read` is read after the register.

That is enough on a Cortex-M0+, M3 or M4 (the RP2040, the STM32F103 and F411, the nRF52840), which do not reorder what the
program does. The STM32H743's Cortex-M7 may: a write to memory can wait in the core's store buffer while a later one to a
register, on another bus, goes ahead, and the DMA would start on the old buffer. There `Write` has a `dmb` instruction
before the write and `Read` one after the read. [The STM32H743's page](../targets/h743.md#registers-memory-and-a-dma) has
Arm's and ST's documents for all of this.

**What it does not order.** Memory you write *after* a `Registers.Write` may be written before the register is. To use a
buffer again after you stop a DMA, read the register that says it has stopped, which you must wait for anyway.

**The data cache is another matter.** A `dmb` orders accesses; it does not move data between a cache and the RAM, and a
DMA reads and writes the RAM. So where a data cache is on, a buffer must be cleaned (written back to the RAM) before a DMA
reads it, and invalidated before the CPU reads what a DMA wrote. The STM32H743's is off, so its programs need neither. The
pages of the boards whose heap is in a PSRAM behind a cache say what a DMA may use there.

**`volatile` fields** need no such instruction and have none: `Main` and the interrupt handlers run on one core, which sees
its own reads and writes of memory in order. For memory that a DMA reads or writes, `volatile` is not enough.
