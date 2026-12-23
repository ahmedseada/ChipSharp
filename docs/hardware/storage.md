# Storage

`ChipSharp.Hardware.Storage` keeps the program's data when the power goes. It uses the chip's own memory:

- every byte of flash the program leaves free, on a chip that can write its own flash;
- the data EEPROM, on a chip that has one and cannot write its flash (the AVRs, the STM8S103).

```csharp
using ChipSharp.Hardware;

Span<byte> boots = stackalloc byte[32];        // 32: a multiple of every chip's WriteSize
var last = Storage.Size - Storage.EraseSize;   // the area's last erase unit
Storage.Read(last, boots);                     // 255 (every bit 1): never written
var count = boots[0] == Storage.Erased ? 1 : boots[0] + 1;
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
| `int EraseSize` | The bytes `Erase` works in: 4096 on most chips, 1 on an EEPROM. The compiler puts the number of the target's file (`"storage"`) in the program, and works out what depends on it. |
| `int WriteSize` | The bytes `Write` works in: 1 on most chips, 2, 4 or 32 on some (table below). A number in the program too. |
| `bool Read(int offset, Span<byte> buffer)` | Copies bytes from the area. True; false only when the memory did not answer. |
| `bool Write(int offset, ReadOnlySpan<byte> data)` | Writes bytes, then reads them back. False when they did not read back as written. |
| `bool Erase(int offset, int length)` | Sets whole erase units to `Storage.Erased` (255, every bit 1), then reads them back. False when a byte is not. |

Offsets count from the start of the area: 0 to `Size`.

## The area

**On a chip that writes its own flash**, the area is the flash after the program:

- it starts at the first erase unit the program leaves free (the program's last bytes are rounded up to `EraseSize`);
- it ends at the end of the chip's flash (the nRF52840: the end of its bootloader's data area; see the table).

So `Size` depends on the program. A bigger program makes the area smaller, and its start moves up.

**On a chip with a data EEPROM**, the area is the whole EEPROM. The program is never in it, so `Size` stays the same.

**Data that must survive a bigger program goes at the end of the area.** Count its offset back from `Size`:
`Storage.Size - 2 * Storage.EraseSize`. A bigger program takes the bytes at the start of the area, never those at the
end. `Settings` keeps its data in the area's last two units for this reason.

`chipsharp build` says where the area is, for a program that uses Storage:

```
flash 6.5 KB of 2048 KB (0.3%), RAM 640 bytes of 264 KB (stack 8 KB reserved)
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
- ChipSharp's own AVR flasher (avr-serial) or avrdude through a bootloader, and stm8flash, write the flash, not the
  EEPROM. An ISP chip erase (the ATtiny85 on a programmer) erases the EEPROM too, unless the EESAVE fuse is set.

## Rules

- **Erase before writing flash.** Flash can only turn bits from 1 to 0. `Erase` sets bytes to 255. `Write` checks
  first that every byte it would write reads 255. When one does not, it writes nothing and returns false.
- **An EEPROM needs no erase.** `EraseSize` and `WriteSize` are 1. `Write` writes any byte at any time, and skips the
  bytes that already hold their value. `Erase` writes 255.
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
  the RP2040, the RP2350, the ESP32s and the ESP8266). An EEPROM byte lasts about 100,000 writes. Write data in new places, not over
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
| `rp2040-w25q128`, `rp2040-w25q128-usb` (RP2040) | The same, to the end of the 16 MB | 16 MB less the program | 4096 | 1 | As the Pico: the W25Q128JV's sector erase and page write take the W25Q16JV's times (45 ms and 0.4 ms typical, 400 ms and 3 ms at most: the W25Q128JV datasheet, 9.6) |
| `rp2350-zero`, `rp2350-zero-usb` (RP2350) | The same, to the end of the 4 MB | 4 MB less the program | 4096 | 1 | As the RP2040: interrupts off for each sector's erase and each page's write. The bootrom's flash functions, then its XIP setup function from boot RAM |
| `pico-plus2` (RP2350B) | The same, to the end of the 16 MB | 16 MB less the program | 4096 | 1 | As the RP2350-Zero. With the heap in the PSRAM (a program that makes objects): the XIP cache cleaned first, so the bootrom's flush keeps the PSRAM's writes, and the QMI's window 1 (the PSRAM's) put back after each call, as the bootrom sets it to a slow serial read |
| `esp32c3-supermini` (ESP32-C3), `esp32c6-supermini` (ESP32-C6) | The SPI flash after the image (at 0x0), to the end of the 4 MB | 4 MB less the image | 4096 | 1 | Nothing stops: the code runs from SRAM and the ROM waits for the flash (a sector's erase: 45 ms typical for a W25Q-class part) |
| `esp32c5-mini`, `esp32c5-devkitc` (ESP32-C5) | The same, after the image at 0x2000 | 4 MB (the Mini) or 8 MB (the DevKitC-1) less the image | 4096 | 1 | As the C3 |
| `esp32s3-devkitc`, `esp32s3-n16r8` (ESP32-S3) | The same, after the image at 0x0, to `esp.flashSize` | 8 MB (the DevKitC) or 16 MB (the N16R8) less the image | 4096 | 1 | As the C3. With the heap in the octal PSRAM (`esp32s3-n16r8`, a program that makes objects; on the DevKitC when the module's PSRAM answered at start-up) or the program's code in the flash: interrupts masked and the caches suspended for each of the ROM's calls |
| `esp32-devkitc`, `esp32-cam` (ESP32) | The same, after the image at 0x1000 | 4 MB less the image | 4096 | 1 | As the C3. With a region of the heap in the PSRAM (`esp32-cam`: the PSRAM, then SRAM1; on the DevKitC a WROVER's, when it answered at start-up) or the program's code in the flash: interrupts masked and the PRO CPU's cache off for each of the ROM's calls |
| `d1-mini` (ESP8266) | The SPI flash after the program's code (at 0x10000), to the end of the 4 MB | 4 MB less the image | 4096 | 1 | The code runs from this flash through the cache, which is off while the flash works: the interrupts are held off for each 4 KB sector's erase (45 ms typical, 400 ms at most) and each 256 bytes written (about 1 ms). See [the ESP8266's flash](#the-esp8266s-flash) |
| `nrf52840-supermini` (nRF52840) | The flash after the program, to 0xF4000: past the program's region (0xEA000), the 40 KB the UF2 bootloader keeps for an application's data | 784 KB + 40 KB less the program | 4096 | 4 | The CPU halts while the NVMC works (the code is in this flash): up to 85 ms for a page's erase, 41 us for a word. In a program that uses `Ble`, through the SoftDevice (`sd_flash_write`, `sd_flash_page_erase`), which fits each operation between the radio's events ([Bluetooth LE](ble.md#beside-the-softdevice-storage-the-temperature-and-the-usb-console)). In a program that uses `ThreadNetwork` it ends 16 KB earlier, at 0xF0000, below the network's credentials ([Thread](thread.md#on-the-nrf52840)) |
| `bluepill` (STM32F103C8) | The flash after the program, to the end of the 64 KB | 64 KB less the program | 1024 | 2 | The code runs from this one bank and waits: 20 to 40 ms for each page erased, 52.5 us (70 at most) for each half-word |
| `blackpill-f411` (STM32F411CE) | The 128 KB sectors after the program (sectors 5-7: never below 0x08020000) | 384 KB (less any 128 KB sector the program reaches into) | 131072 | 1 | The code runs from this one bank and waits: 1 s (2 s at most) for a sector's erase, 16 us a byte. Serial bytes that arrive meanwhile are lost |
| `weact-h743` (STM32H743VI) | The 128 KB sectors after the program, to the end of the 2 MB: all of bank 2 while the program is under 1 MB | 2 MB less the program, in 128 KB | 131072 | 32 | In bank 2 the code goes on (read-while-write between the banks); in bank 1 it waits: 1.1 s (2.2 s at most) for a sector's erase, 130 us for a 32-byte flash word |
| `ch32v003-evt`, `ch32v003-core` (CH32V003) | The flash after the program, to the end of the 16 KB | 16 KB less the program | 64 | 2 | The code runs from this flash and waits while it is busy, its interrupts too: 2.4 ms typical (3.1 ms at most) for each page erased and each half-word written (a whole erased page written at once: one fast page programming) |
| `uno`, `nano`, `nano-old-bootloader` (ATmega328P), `promicro` (ATmega32U4) | The data EEPROM | 1 KB | 1 | 1 | The program waits 3.4 ms for each byte written (the bytes that already hold their value are skipped); interrupts are off for two instructions a byte only |
| `attiny85`, `digispark` (ATtiny85) | The data EEPROM | 512 bytes | 1 | 1 | As the Uno |
| `stm8s103-board` (STM8S103F3) | The data EEPROM at 0x4000 | 640 bytes | 1 | 1 | Each byte, or each whole word of four from a multiple of 4, takes 6 ms, and the CPU (code in flash, no read-while-write) and its interrupts wait meanwhile |

**In a program that uses Wi-Fi** on the ESP32 and ESP32-S3 boards (an ESP-IDF app: [the ESP-IDF
build](../targets/esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program); Wi-Fi wave 2, piece E3)
the area is a partition of its own, with the same erase and write sizes and the same answers:

| Target, in a program that uses Wi-Fi | Area | Size | EraseSize | WriteSize | While it works |
|---|---|---|---|---|---|
| `esp32s3-devkitc` | The partition "storage", 0x190000 to the end of the 8 MB | 6592 KB | 4096 | 1 | ESP-IDF stops the cache for each sector's erase and each 256 bytes written: interrupts that run code from the flash, the program's events among them, wait meanwhile and run as soon as it is done |
| `esp32s3-n16r8` | 0x190000 to the end of the 16 MB | 14784 KB | 4096 | 1 | Nothing stops: the program's code runs from the PSRAM there (ESP-IDF's XiP from PSRAM), so the cache stays on and the events run while the flash works |
| `esp32-devkitc`, `esp32-cam` | 0x190000 to the end of the 4 MB | 2496 KB | 4096 | 1 | As the S3 DevKitC-1 |

Its size does not change with the program: the app's partition before it is 1.5 MB, whatever the program's size. It
ends where the area of the same board's freestanding build ends, at the end of the flash, so what `Settings` keeps there
(its last two units) is in the same sectors in both builds: a program keeps its settings when `Wifi` comes into it, or
goes. What a freestanding program kept at the start of its area is not in the partition (that area starts right after
the program's image), and `chipsharp build` warns of it as for a program that grew.

Targets without it, which `chipsharp check` refuses Storage on:

- the PFS154: the chip cannot write its program memory, and has no EEPROM;
- the PC (`host`): a program for the PC keeps its data in files.

### The ESP32 family's flash

These chips map no flash for the program: the ROM loads the whole image into SRAM. So the runtime finds its own image
in the flash, by its header: at the ROM's boot offset (where `chipsharp flash` writes the ROM-direct image), or at
0x10000 (an ESP-IDF app behind ESP-IDF's bootloader, as Wokwi runs it). The area starts at the first 4 KB sector after
the image's last byte (its SHA-256 included) and ends at the flash size the image's header says (the board's
`esp.flashSize`). The runtime tells the ROM's flash functions that size first: after a ROM-direct boot they take 2 MB.
Behind ESP-IDF's bootloader, other partitions after the app (a partition table of your own) would be inside the area.
(A program that uses Wi-Fi is another build, an ESP-IDF app with ChipSharp's own partition table: its area is the
partition "storage", above.)

A board whose flash is bigger than its file says has the rest unused: build for a board file with the real
`esp.flashSize` (an N16R8 module: `esp32s3-n16r8`, 16 MB, not `esp32s3-devkitc`'s 8 MB).

On the ESP32:

- Storage writes each page itself, with two of the ROM's functions (`SPI_write_enable`, `Wait_SPI_Idle`), not with the
  ROM's `SPIWrite`. `SPIWrite` fills SPI1's buffer before it enables the write. Behind ESP-IDF's bootloader (an app at
  0x10000, a 40 or 80 MHz flash) the ROM then reads the flash's status through that buffer, and the first 4 bytes of
  every 32 would be written as the status. ESP-IDF's own copy enables the write first, and so does Storage.
- Before each of the ROM's calls, Storage sets the ROM's extra dummy cycles for SPI1's reads
  (`g_rom_spiflash_dummy_len_plus[1]`, which pad a DIO read for the data's way through the GPIO matrix) for the clock SPI1
  runs at then: 0 up to 26 MHz, 1 at 40, 2 at 80, as ESP-IDF's tables have them. ESP-IDF's bootloader sets 1 for its
  40 MHz, but ChipSharp runs the APB at the crystal's 40 MHz, which halves SPI1's clock to 20 MHz, so a read would
  have sampled the data one clock late on a real board. Espressif's QEMU does not model those cycles (it reads right
  with 0, 1 or 3 of them), so this is checked only in that the reads still work there, from the ROM and behind the
  bootloader.
- The ROM functions Storage calls (`SPIEraseSector`, `SPIRead`, those two) and everything they call read only the
  ROM's flash data in SRAM2 (`g_rom_flashchip` at 0x3FFAE270, its dummy lengths at 0x3FFAE290), never the PRO CPU's
  ROM data at 0x3FFE0000-0x3FFE0440, which the heap now takes.

### The ESP8266's flash

The D1 Mini's image is in its 4 MB flash from offset 0: the part the ROM loads into RAM, then at 0x10000 the code,
which runs from the flash through the chip's cache (the cache maps the first megabyte). The area starts at the first
4 KB sector after the code and ends at the flash size the image's header says (the board's `esp8266.flashSize`). So it
is the rest of the first megabyte and all of the 3 MB above it: 4 MB less the image, about 4020 KB for a small
program. `chipsharp build` says where it is:

```
irom 8.1 KB of 960 KB (0.8%), dram 1.5 KB of 96 KB (stack 8 KB reserved)
storage 4020 KB: SPI flash 0x13000-0x3fffff, erased 4096 bytes at a time
```

How the runtime writes it (`esp8266_storage.c`):

- It calls the ROM's own flash functions: `SPIRead`, `SPIWrite` and `SPIEraseSector` (at the addresses of the NONOS
  SDK's `eagle.rom.addr.v6.ld`, checked in the ROM's code).
- Those functions drive the same SPI controller the cache reads the flash with. So the cache is off while they work,
  and no code in the flash can run then: the code around each call is in IRAM, and the interrupts are held off (their
  handlers are in the flash).
- The ROM's functions read the flash's sizes through a pointer at 0x3FFFC714, which is in ChipSharp's RAM (the top of
  the heap). For each call the runtime keeps that word, points it at the runtime's own copy of the sizes, and puts the
  word back after. The program's bytes there come back as they were.
- Before the first write or erase it reads the flash's status register, and turns its write protection off only when
  some is on.

While it works the program waits, and so do the interrupts:

- a 4 KB sector's erase: 45 ms typical, 400 ms at most (a W25Q32-class flash, as on the ESP-12F);
- 256 bytes written: about 1 ms (the ROM programs 32 bytes per command);
- 256 bytes read: a few microseconds.

Timer events come late by that much. UART0 holds 128 bytes that arrive meanwhile, 11 ms at 115200 baud; more are lost.
`Settings` works on the D1 Mini too: checked in chipsim, which runs these ROM functions as the ROM's code does them.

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

`ChipSharp.Components` builds two things on the area. Their cores (`SettingsCore`, `StorageBlocksCore`) work on the
board's external flash the same way, through `ExternalFlashArea` ([External flash](external-flash.md)).

**`Settings`** keeps values under numbers (keys) of the program's choice:

```csharp
using ChipSharp.Components;

const int Boots = 1, Name = 2;
var boots = Settings.GetInt(Boots) + 1;      // 0 the first time
Settings.SetInt(Boots, boots);
Span<byte> name = stackalloc byte[16];
if (Settings.Get(Name, name) < 0)            // -1: never set
{
    Settings.Set(Name, "kitchen"u8);
}
```

| Member | What it does |
|---|---|
| `int Get(int key, Span<byte> value)` | Copies the key's last value (as much as fits) and gives its length; -1 when it has none |
| `bool Set(int key, ReadOnlySpan<byte> value)` | Keeps 0 to 64 bytes (`Settings.MaxLength`) for the key; false when they do not fit or the memory failed |
| `bool Remove(int key)` | True when the key had a value and has none now |
| `int GetInt(int key, int fallback = 0)` | The int `SetInt` kept; the fallback when there is none |
| `bool SetInt(int key, int value)` | Keeps an int (4 bytes, the lowest first) |

- It uses the last two units of the area: on flash the fewest whole erase units of at least 256 bytes (4 KB each on
  the RP2040, RP2350, ESP32s, ESP8266 and nRF52840; 1 KB on the Blue Pill; 256 bytes on the CH32V003; 128 KB on the STM32F411 and
  the H743), on an EEPROM its two halves. A bigger program never reaches them.
- Each `Set` adds a record after the last one; `Get` finds the key's last record. Setting a value it has already writes
  nothing. When a unit is full, the last value of each key moves to the other unit, whose header is written last.
- A power cut in the middle loses nothing that was set before: the old unit stays in use until the new one has its
  header, and a record cut short (its CRC is wrong) ends the log there.
- The keys' last values together must fit one unit: a few hundred in 4 KB.
- It runs on every chip with Storage but the STM8S103: with SDCC its code alone is more than the chip's 8 KB of flash.
  Use `Storage` there. Checked in the simulators on the Uno (EEPROM, no heap), the Pico, the CH32V003 (256-byte
  units of four pages) and the D1 Mini (chipsim: its values found again when the flash of one run boots the next, and
  on one `--flash-file`).

**`StorageBlocks`** is the area as an `IBlockDevice` of 512-byte blocks, so `Fat` works on internal flash, as
`W25qBlocks` does on a W25Q:

```csharp
var blocks = new StorageBlocks(blocks: 1024);    // 512 KB: the area's last blocks before Settings' units
Span<byte> sector = stackalloc byte[512];
var disk = new Fat<StorageBlocks>(blocks, sector);
if (disk.Mount() && disk.Append("LOG.TXT", out var log))
{
    disk.Write(ref log, "hello\r\n"u8);
    disk.Close(ref log);
    blocks.Flush();                              // the last unit held in RAM to the flash
}
```

- The volume is the last `blocks` blocks before Settings' units, so the two work together, and a bigger program leaves
  the volume where it is.
- It holds one erase unit in a 4 KB buffer in RAM. So it works where the erase unit is 4 KB or less (the RP2040, the
  RP2350, the ESP32s, the ESP8266, the nRF52840, the Blue Pill), not on the STM32F411 and the H743 (128 KB), nor on an EEPROM:
  `BlockCount` is 0 there. The AVRs and the CH32V003 have too little RAM.
- `disk.Format()` makes an empty volume there the first time (FAT12 up to 2 MB: 100 blocks on the Blue Pill, about
  4000 on a Pico); a volume made on a PC (`mkfs.fat`) and written into the area mounts too. FAT on flash has no wear
  levelling: for files written now and then.
