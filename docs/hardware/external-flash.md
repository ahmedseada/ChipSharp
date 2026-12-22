# External flash

```csharp
if (ExternalFlash.Size == 0) { /* no flash answered */ }
ExternalFlash.Erase(0, ExternalFlash.EraseSize);     // the first 4096 bytes to 255 (every bit 1)
ExternalFlash.Write(0, "hello"u8);                   // only where the bytes read 255
Span<byte> back = stackalloc byte[5];
ExternalFlash.Read(0, back);                         // "hello"
var word = Registers.Read(ExternalFlash.Address);    // the same bytes, where the flash is mapped: "hell", 1819043176
```

Some boards carry a flash chip of their own beside the microcontroller, and the chip maps it into its memory. A program
keeps data there that is too big for the chip's own flash, or that must stay when a new program is flashed: tables,
pictures, logs. `ChipSharp.Hardware.ExternalFlash` reads, writes and erases it.

| Member | What it does |
|---|---|
| `ExternalFlash.Size` | The flash's bytes, as its ID says: 8388608 on the WeAct board. 0 when no flash answers |
| `ExternalFlash.EraseSize` | 4096: a sector, what `Erase` works in |
| `ExternalFlash.WriteSize` | 1: `Write` takes any byte that reads 255 |
| `ExternalFlash.Address` | Where the flash reads like memory between calls: 0x90000000 on the STM32H743. 0 when no flash answers |
| `ExternalFlash.Read(offset, buffer)` | Copies bytes from the flash into the buffer. True; false only when no flash answers |
| `ExternalFlash.Write(offset, data)` | Writes the bytes, then reads them back. Every byte there must read 255 first: otherwise nothing is written and the result is false |
| `ExternalFlash.Erase(offset, length)` | Sets whole sectors to 255, then reads them back |

The rules are `Storage`'s ([Storage](storage.md)):

- Flash is erased before it is written. `Erase` takes whole sectors; `Write` writes only to erased bytes.
- A negative offset or length, a range past the end, or an `Erase` that is not in whole sectors stops the program with an
  `ArgumentOutOfRangeException`.
- The methods return false only when the memory did not do what was asked.
- They wait until the flash has done its work, with interrupts on:
  - a sector's erase takes about 45 ms (400 ms at most);
  - 64 KB takes about 150 ms (2 s at most; `Erase` takes 64 KB at a time where it can);
  - a write of 256 bytes takes under a millisecond (3 ms at most).
- An interrupt handler never calls them: `chipsharp check` refuses it.

**The memory-mapped window.** The first call of any member brings the flash up. From then on the flash reads at
`Address` like memory, between the calls. `Registers.Read(ExternalFlash.Address + 4 * n)` reads its n-th 32-bit word
directly, with no copy. A `Write` or an `Erase` takes the window away while it runs, and gives it back.

**Code.** Code could run from the window on the STM32H743, but ChipSharp puts none there. A program's code is all in the
chip's own flash, which is what `chipsharp flash` writes (probe-rs has no way to write this board's QUADSPI flash).

**A file system and settings.** ChipSharp.Components' `ExternalFlashArea` gives the flash to the same code as
`Storage`'s area: a FAT volume through `StorageBlocksCore`, and numbered values through `SettingsCore`.

```csharp
var blocks = new StorageBlocksCore<ExternalFlashArea>(default, blocks: 16000);   // about 8 MB of 512-byte blocks
var disk = new Fat<StorageBlocksCore<ExternalFlashArea>>(blocks, stackalloc byte[512]);
var settings = new SettingsCore<ExternalFlashArea>(default);                     // in the flash's last two sectors
```

## Which boards have it

A target whose file says `"externalFlash": true` among its capabilities. On every other target `chipsharp check`
refuses the class:

```
ChipSharp.Hardware.ExternalFlash needs a flash chip the board's microcontroller maps into memory, and the target 'pico' has none (no "externalFlash": true in its file): 1 place in the top-level statements (IL_0001). Build the program for a board that has one (the WeAct MiniSTM32H743, weact-h743). On any board, the chip's own flash keeps data through ChipSharp.Hardware.Storage, and a flash on an SPI bus through ChipSharp.Components' W25q.
```

| Board | Flash | Bus and pins | Window | Clock |
|---|---|---|---|---|
| WeAct MiniSTM32H743 (`weact-h743`) | W25Q64, 8 MB | QUADSPI bank 1: CLK PB2, NCS PB6, IO0-IO3 PD11, PD12, PE2, PD13 | 0x90000000 | 50 MHz |

A program that never uses `ExternalFlash` is built from exactly the files it was before, byte for byte.

## The WeAct MiniSTM32H743

The board has two W25Q64 chips. The one on SPI1 is ChipSharp.Components' `W25q` ([h743-flash](../../examples/h743-flash)).
The one on QUADSPI is `ExternalFlash` (`src/ChipSharp.Runtime.Stm32h743/stm32h743_external_flash.c`).

- **The pins** are the flash's while a program uses it: pins 18, 22, 59, 60, 61 and 66 (PB2, PB6, PD11-PD13, PE2).
  - So not I2C bus 0, whose SCL is PB6, and not PWM on PD12 and PD13.
  - Every call checks that the pins are still the flash's. A pin put to another use stops the program with a message.
- **The bring-up**, on the first call:
  1. the pins to QUADSPI, pull-ups on NCS, IO2 and IO3;
  2. the QUADSPI's clock, and ST's sequence for erratum ES0392 2.7.4;
  3. the flash back to plain SPI, whatever a program before left it in: a reset on four lines and on one, and FFh to leave
     the continuous read mode;
  4. the flash's ID (9Fh), which gives its size;
  5. QE set in the flash's second status register, if it is not, so that reads use four lines;
  6. the memory-mapped mode: Fast Read Quad I/O (EBh), or Fast Read (0Bh) on one line where QE is not set.
- **The clock**: the AHB's 200 MHz divided by 4, so 50 MHz. WeAct's own example runs the flash at 60 MHz. An even
  divider gives the 50% duty cycle ES0392 2.7.6 asks for.
- **The errata** (ES0392 2.7) the file handles:
  - the last byte of the mapped region: the region is made twice the flash's size, so that byte is never the flash's;
  - the "internal timing criticality": ST's sequence after reset and each time the mapped mode ends;
  - the others (dummy cycles in writes, data-only reads, a CCR of 0) never arise with these commands.
- **What it costs**: only a program that uses `ExternalFlash` has the file.

## How it is tested

Not yet on a real board. In Renode (`tests/ChipSharp.Tests/Renode/H743ExternalFlashRenodeTests.cs`), whose STM32H743
has the QUADSPI and, from ChipSharp's description of the board, a W25Q64 model behind it:

- the size from the ID, the window's address, a word read through `Registers.Read`;
- a write, its refusal over bytes that are not erased, a write across a page's end, an erase of a sector and of a 64 KB
  block, a write and read at the flash's last bytes;
- a FAT12 volume and a setting in the flash (`ExternalFlashArea`);
- the example `h743-external-flash`.

What Renode does not show:

- the four data lines: its model moves bytes, not lines;
- the QE bit: its flash has no second status register, so the runtime finds QE clear and maps the flash with one-line
  reads;
- the reset and mode commands: it ignores 66h, 99h and FFh;
- the timing: its erases and writes take no time, and the errata do not happen there.

`chipsharp check`'s refusals are in `tests/ChipSharp.Tests/Analysis/ExternalFlashCheckTests.cs`.
