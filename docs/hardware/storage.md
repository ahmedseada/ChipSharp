# Storage

`ChipSharp.Hardware.Storage` keeps the program's data when the power goes. It uses the chip's own memory:

- every byte of flash the program leaves free, on a chip that can write its own flash;
- the data EEPROM, on a chip that has one and cannot write its flash (the AVRs, the STM8S103).

```csharp
using ChipSharp.Hardware;

Span<byte> boots = stackalloc byte[1];
var last = Storage.Size - Storage.EraseSize;   // the area's last erase unit
Storage.Read(last, boots);                     // 0xFF: never written
var count = boots[0] == 0xFF ? 1 : boots[0] + 1;
Storage.Erase(last, Storage.EraseSize);        // flash: erase before writing again
boots[0] = (byte)count;
Storage.Write(last, boots);
Console.WriteLine($"boot {count}");
```

`ChipSharp.Components` builds on it: `Settings` keeps numbered values, and `StorageBlocks` puts a FAT file system in
the area (see [Settings and StorageBlocks](#settings-and-storageblocks)).

## The class

| Member | What it does |
|---|---|
| `int Size` | The bytes in the area. A multiple of `EraseSize`. 0 when the program fills the flash. |
| `int EraseSize` | The bytes `Erase` works in: 4096 on most chips, 1 on an EEPROM. |
| `int WriteSize` | The bytes `Write` works in: 1 on most chips, 2, 4 or 32 on some (table below). |
| `bool Read(int offset, Span<byte> buffer)` | Copies bytes from the area. True; false only when the memory did not answer. |
| `bool Write(int offset, ReadOnlySpan<byte> data)` | Writes bytes, then reads them back. False when they did not read back as written. |
| `bool Erase(int offset, int length)` | Sets whole erase units to 0xFF, then reads them back. False when a byte is not 0xFF. |

Offsets count from the start of the area: 0 to `Size`.

## The area

**On a chip that writes its own flash**, the area is the flash after the program:

- it starts at the first erase unit the program leaves free (the program's last bytes are rounded up to `EraseSize`);
- it ends at the end of the chip's flash (the nRF52840: the end of its bootloader's data area; see the table).

So `Size` depends on the program. A bigger program makes the area smaller, and its start moves up.

**On a chip with a data EEPROM**, the area is the whole EEPROM. The program is never in it, so `Size` stays the same.

**Data that must survive a bigger program goes at the end of the area.** Count its offset back from `Size`:
`Storage.Size - 2 * Storage.EraseSize`. A bigger program takes the bytes at the start of the area, never those at the
end. `Settings` keeps its data in the last two erase units for this reason.

`chipsharp build` says where the area is, for a program that uses Storage:

```
flash 7.4 KB of 2048 KB (0.4%), RAM 1.1 KB of 264 KB (stack 8 KB reserved)
storage 2040 KB: flash 0x10002000-0x101fffff, erased 4096 bytes at a time
```

It also keeps those addresses beside the program (`<program>.storage` in the output folder). When the next build of
the same program for the same board takes bytes the build before gave to Storage, it warns:

```
warning: The program now takes flash up to 0x10002fff, and the build before gave 0x10002000-0x10002fff to Storage:
data a program kept there is lost when this one is flashed. Data kept at the end of the area (offsets counted back
from Storage.Size, as Settings keeps its) stays.
```

The warning needs the same output folder. Nothing on the chip can tell. Flashing a bigger program writes its bytes
over that part of the area, and the data there is gone. Flashing never touches the rest of the area:

- a UF2 copy writes only the program's blocks;
- esptool erases only the 4 KB sectors it writes;
- avrdude through a bootloader, and stm8flash, write the flash, not the EEPROM. An ISP chip erase (the ATtiny85 on a
  programmer) erases the EEPROM too, unless the EESAVE fuse is set.

## Rules

- **Erase before writing flash.** Flash can only turn bits from 1 to 0. `Erase` sets bytes to 0xFF. `Write` checks
  first that every byte it would write reads 0xFF. When one does not, it writes nothing and returns false.
- **An EEPROM needs no erase.** `EraseSize` and `WriteSize` are 1. `Write` writes any byte at any time, and skips the
  bytes that already hold their value. `Erase` writes 0xFF.
- **Whole units.** A `Write`'s offset and length are multiples of `WriteSize`. An `Erase`'s offset and length are
  multiples of `EraseSize`. `Erase` never rounds: it erases exactly the range it is given.
- **Mistakes stop the program.** A negative offset or length, a range past the end of the area, or a `Write` or
  `Erase` not in whole units stops the program with an `ArgumentOutOfRangeException`. `Dac.Write` and `Pwm.Duty` do the
  same with a value outside their range. `chipsharp check` refuses `Storage` on a target without it.
- **false means the memory failed.** A worn-out or write-protected unit, or (on flash) bytes that were not erased.
- **Empty is fine.** An empty span, or a length of 0, does nothing and returns true.
- **It waits.** `Read`, `Write` and `Erase` return when the memory has done the work. An interrupt handler never calls
  them: `chipsharp check` refuses that.
- **Wear.** A flash unit lasts about 10,000 erases (the STM32s, the nRF52840, the CH32V003) to 100,000 (the SPI flash of
  the RP2040, the RP2350 and the ESP32s). An EEPROM byte lasts about 100,000 writes. Write data in new places, not over
  the same bytes again and again: `Settings` does this.

## What runs while the memory works

An erase takes milliseconds. While the flash is busy, the chip often cannot run code from it, or the runtime holds
interrupts off. Timer events then come late, and serial bytes that arrive meanwhile can be lost. Each chip's row in
the table says what happens and for how long.

## Chips

Which targets have Storage, where the area is, and its sizes. Sizes are for the owned boards; "less the program" means
the area starts at the first erase unit after the program.

| Target | Area | Size | EraseSize | WriteSize | While it works |
|---|---|---|---|---|---|
| `pico`, `pico-w`, `pico-usb` (RP2040) | The flash after the program, to the end of the board's flash (`memory.flash.size`) | 2 MB less the program | 4096 | 1 | Interrupts off for each 4 KB sector's erase (W25Q16JV: 45 ms typical, 400 ms at most) and each 256-byte page's write (0.4 ms typical, 3 ms at most). The boot ROM's flash functions, run from RAM with XIP off |
| `rp2350-zero`, `rp2350-zero-usb` (RP2350) | The same, to the end of the 4 MB | 4 MB less the program | 4096 | 1 | As the RP2040: interrupts off for each sector's erase and each page's write. The bootrom's flash functions, then its XIP setup function from boot RAM |
| `esp32c3-supermini` (ESP32-C3), `esp32c6-supermini` (ESP32-C6) | The SPI flash after the image (at 0x0), to the end of the 4 MB | 4 MB less the image | 4096 | 1 | Nothing stops: the code runs from SRAM and the ROM waits for the flash (a sector's erase: 45 ms typical for a W25Q-class part) |
| `esp32c5-mini`, `esp32c5-devkitc` (ESP32-C5) | The same, after the image at 0x2000 | 4 MB (the Mini) or 8 MB (the DevKitC-1) less the image | 4096 | 1 | As the C3 |
| `esp32s3-devkitc` (ESP32-S3) | The same, after the image at 0x0, to `esp.flashSize` (8 MB) | 8 MB less the image | 4096 | 1 | As the C3. With the heap in the octal PSRAM (an N16R8 board): interrupts masked and the data cache suspended for each of the ROM's calls |
| `esp32-devkitc`, `esp32-cam` (ESP32) | The same, after the image at 0x1000 | 4 MB less the image | 4096 | 1 | As the C3. With the heap in the PSRAM (`esp32-cam`): interrupts masked and the PRO CPU's cache off for each of the ROM's calls |
| `ch32v003-evt` (CH32V003) | The flash after the program, to the end of the 16 KB | 16 KB less the program | 64 | 2 | The code runs from this flash and waits while it is busy, its interrupts too: 2.4 ms typical (3.1 ms at most) for each page erased and each half-word written (a whole erased page written at once: one fast page programming) |
| `uno`, `nano`, `nano-old-bootloader` (ATmega328P), `promicro` (ATmega32U4) | The data EEPROM | 1 KB | 1 | 1 | The program waits 3.4 ms for each byte written (the bytes that already hold their value are skipped); interrupts are off for two instructions a byte only |
| `attiny85`, `digispark` (ATtiny85) | The data EEPROM | 512 bytes | 1 | 1 | As the Uno |
| `stm8s103-board` (STM8S103F3) | The data EEPROM at 0x4000 | 640 bytes | 1 | 1 | Each byte, or each whole word of four from a multiple of 4, takes 6 ms, and the CPU (code in flash, no read-while-write) and its interrupts wait meanwhile |

Targets without it: the PFS154 (its program memory cannot be written by the chip) and the PC.

### The ESP32 family's flash

These chips map no flash for the program: the ROM loads the whole image into SRAM. So the runtime finds its own image
in the flash, by its header: at the ROM's boot offset (where `chipsharp flash` writes the ROM-direct image), or at
0x10000 (an ESP-IDF app behind ESP-IDF's bootloader, as Wokwi runs it). The area starts at the first 4 KB sector after
the image's last byte (its SHA-256 included) and ends at the flash size the image's header says (the board's
`esp.flashSize`). The runtime tells the ROM's flash functions that size first: after a ROM-direct boot they take 2 MB.
Behind ESP-IDF's bootloader, other partitions after the app (a partition table of your own) would be inside the area.

A board whose flash is bigger than its file says (an N16R8 module on `esp32s3-devkitc`, 8 MB) has the rest unused: give it
a board file with the real `esp.flashSize`.

## The interpreter's live loader

The interpreter firmware (`chipsharp build --engine interpreter --live-loader`) keeps uploaded programs in the same
memory:

- the RP2040: two 64 KB slots right after the firmware;
- the CH32V003: the flash after the firmware;
- the ESP32-C5: 64 KB at 1 MB into the flash;
- the AVRs and the STM8S103: the EEPROM.

A native program that uses Storage, flashed where the interpreter firmware was, sees the uploaded program's bytes in
its area. The interpreter firmware, flashed where such a program was, writes its uploads over the stored data. Erase
the area when you switch a board from one to the other.

## Settings and StorageBlocks

(Planned on this branch: `Settings`, a log of numbered values in the last two erase units, and `StorageBlocks`, an
`IBlockDevice` over the area for `Fat`.)
