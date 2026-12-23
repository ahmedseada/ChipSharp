# ESP32 and ESP32-S3 (Xtensa)

See also: [ESP32](esp32.md) and [ESP32-S3](esp32s3.md), each chip's runtime, peripherals and examples.

The Xtensa milestone (done) is Espressif's **ESP32** (`esp32-devkitc`, the ESP32-DevKitC V4 with an ESP32-WROOM-32: two
Xtensa LX6 cores, 520 KB of SRAM, 4 MB of flash) and **ESP32-S3** (`esp32s3-devkitc`, the ESP32-S3-DevKitC-1 with an
ESP32-S3-WROOM-1 N8R8: two LX7 cores, 512 KB of SRAM, 8 MB of flash and 8 MB of octal PSRAM), built the way M4 built
the ESP32-C5: the `llvm` code generator, through Espressif's LLVM (LLVM's own releases have no Xtensa); a runtime for
the architecture (`xtensa`) and one for each chip (`esp32`, and `esp32s3` on a peripheral layer it shares with the
ESP32-C5); the facts as data, each with its source; the registers from Espressif's SVDs; and the ESP images and the
esptool flasher of the C5. On both run the whole language, with the heap and the garbage collector, and the whole
hardware contract: pins with pull-ups and pull-downs, the pin, timer and uart events, the delays and the clock, the
console both ways, three serial ports, two I2C and two SPI buses, the analog inputs (and the S3's temperature sensor)
and PWM; `ChipSharp.Components`' drivers run unchanged. Every program of the corpora, 159, prints what .NET prints on
each chip, in chipsim and in Espressif's QEMU, and each board has nine examples. Nothing has run on a real board yet;
what the chips do not do is in [The ESP32 and ESP32-S3 limits](#the-esp32-and-esp32-s3-limits).

```powershell
cd examples\esp32-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Blink.dll -t esp32-devkitc      # Esp32Blink.rom.bin (ROM-direct) and Esp32Blink.bin (the ESP-IDF app)
chipsharp flash bin\Release\net10.0\Esp32Blink.dll -t esp32-devkitc      # builds, then writes Esp32Blink.rom.bin at 0x1000 (esp-rom)
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Blink.rom.bin --ms 1600  # or run it in the simulator
```

```
...\chipsharp-output\esp32-devkitc\Esp32Blink.rom.bin
iram 3.7 KB of 128 KB (2.9%), dram 568 bytes of 192 KB (stack 16 KB reserved)
Esp32Blink.bin: the ESP-IDF app: upload it to Wokwi, or flash it at 0x10000 behind ESP-IDF's bootloader; Esp32Blink.rom.bin: the ROM-direct image: chipsharp flash writes it at 0x1000, no bootloader
```

The S3 is the same with `-t esp32s3-devkitc` and `chipsim esp32s3` (`examples\esp32s3-blink`: `iram 3.9 KB of 389.8 KB
(1.0%), dram 4.3 KB of 389.8 KB (stack 16 KB reserved)`; its code and data share SRAM1, so the second figure counts the
code's bytes too). The two boards, from their target files (`targets/chip/esp32.json`, `esp32s3.json` and the boards'):

| | ESP32 (`esp32-devkitc`) | ESP32-S3 (`esp32s3-devkitc`) |
|---|---|---|
| The program's core | Core 0 (the PRO CPU) of the two LX6, with its single-precision FPU; core 1 held in reset | Core 0 of the two LX7, with the same FPU; core 1 held in reset |
| CPU clock | 40 MHz, the crystal, as the ROM leaves it (`"clockHz": 40000000`, the one value the build takes) | The same |
| Memory for the program | IRAM, 128 KB at `0x40080000`, for the code; DRAM, 192 KB at `0x3ffb0000`, for the constants, the variables, the heap and the stack | SRAM1, 389.75 KB, one memory on both buses: the code at `0x40378000`, the rest after it at `0x3fc88000` and up |
| Heap, stack | 128 KB, 16 KB: 48 KB of DRAM stay for the constants and variables | 256 KB, 16 KB: 117.75 KB of SRAM1 stay for the code, the constants and the variables |
| A program too big for them | Its code runs from the flash and its constants are read from there, through the cache: IROM (from `0x400D0020`, up to 3.2 MB) and DROM (from `0x3F400020`, up to 4 MB), within the 4 MB flash; the runtime stays in IRAM and DRAM ([Memory](../language/memory.md)) | The same through the two caches: code from `0x42000020`, constants from the 64 KB page after the code's on the data bus (`0x3C000020` on), within the 8 MB flash, after the PSRAM's pages: on the DevKitC after the 16 MB its PSRAM may take (`0x43000020`, `0x3D000020`, 16 MB of windows), on the N16R8 after its 8 MB (`0x42800020`, `0x3C800020`, 24 MB); the runtime stays in SRAM1 |
| Flash, the images | 4 MB; `Name.rom.bin` at `0x1000` (chip id 0), `Name.bin` at `0x10000` | 8 MB; `Name.rom.bin` at `0x0` (chip id 9), `Name.bin` at `0x10000` |
| USB, the console | One port, a USB-to-UART bridge on UART0 (GPIO 1 TX, GPIO 3 RX): the console, at 115200 baud | Two Micro-USB ports, **USB** (the chip's own USB Serial/JTAG, GPIO 19 and 20) and **UART** (a CP2102N on UART0, GPIO 43 TX, GPIO 44 RX): the console writes to both (UART0 at 115200 baud) and reads either |
| Time | TIMG0's timer 0, 8 ticks a microsecond | SYSTIMER, 16 ticks a microsecond |
| Pins a program has | GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 (34-39 inputs only, without pulls) | GPIO 0-18, 21, 38-42 and 45-48 |
| Serial ports | UART0 (the console's) on GPIO 1 and 3, UART1 and UART2 on any pins; 39 to 5,000,000 baud | UART0 (the console's) on GPIO 43 and 44, UART1 and UART2 on any pins; 100 to 2,500,000 baud |
| I2C | Buses 0 and 1 on any pins that can drive, 1221 Hz to 1 MHz | Buses 0 and 1 on any pins, 200 Hz to 1 MHz |
| SPI | Bus 0 (SPI2) and bus 1 (SPI3): 77 Hz to 40 MHz on their own IO MUX pins, to 13.3 MHz on any others (20 MHz with no rx pin) | Bus 0 (GP-SPI2) and bus 1 (GP-SPI3) on any pins, 39,063 Hz to 20 MHz |
| Analog inputs | 18 (ADC1's 8 and ADC2's 10; the board leaves 12), 12 bits; no temperature sensor | 20 (ADC1's 10 and ADC2's 10; the board leaves 18), 12 bits; the temperature sensor |
| PWM | 16 outputs (the LEDC's 8 high-speed and 8 low-speed channels) on up to 8 frequencies, 1 Hz to 1 MHz | 8 outputs on up to 4 frequencies, 5 Hz to 1 MHz |
| The board's LED | None a program can switch (its one LED is the power LED) | An RGB LED (a WS2812), which `Ws2812Pin` lights on the RMT ([Bit streams](../hardware/bitstream.md#the-esp32-s3-c3-c5-and-c6)): GPIO 38 on a v1.1 board (`RGB_LED`), 48 on a v1.0 board and on the USB-C N16R8 clones (`esp32s3-n16r8`'s `RGB_LED`; `esp32s3n16r8-rgb-led`) |
| Wokwi's part | `board-esp32-devkit-c-v4` | `board-esp32-s3-devkitc-1` |

## Setting up for the ESP32 and the ESP32-S3

From ChipSharp 0.2.0, `chipsharp setup -t esp32-devkitc` (or `-t esp32s3-devkitc`) installs Espressif's LLVM, with
`--with-fallback` esptool (`chipsharp flash` writes the boards with ChipSharp's own [esp-rom](../tools/esp-rom.md), and
`--flasher esptool` with esptool), and with `--with-emulators` Espressif's QEMU: [Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| Espressif's LLVM (esp-clang, its esp-22.1.4 release or later) | LLVM's own releases have no Xtensa, so these targets build with Espressif's (the target's `"clang.llvm"`). Download `clang-esp-22.1.4_...-x86_64-w64-mingw32.tar.xz` from [its releases](https://github.com/espressif/llvm-project/releases) and unpack it so that its clang is `D:\Tools\esp-clang\esp-clang\bin\clang.exe`, or anywhere with `CHIPSHARP_ESP_CLANG` set to its clang or its `bin` folder. The build takes clang from the build's ClangPath option, else `CHIPSHARP_ESP_CLANG`, else that folder, never from `CHIPSHARP_CLANG` or the PATH, which are the installed LLVM's; its ld.lld is next to it. The tests that need it are skipped, saying why, without it |
| [esptool](https://github.com/espressif/esptool) | Only for `chipsharp flash --flasher esptool`, the fallback to ChipSharp's own [esp-rom](../tools/esp-rom.md): `chipsharp setup -t <board> --with-fallback`, or `py -m pip install esptool`. ChipSharp finds it through `CHIPSHARP_ESPTOOL` (the file or its folder), the PATH (`esptool`, `esptool.py`), `D:\Tools\esptool\Scripts`, then Python's module (`py -m esptool`); esptool 4 and 5 both work (`write_flash` for 4, `write-flash` for 5: `esptool version` says which) |
| The USB-to-UART bridge's driver | The DevKitC's bridge is a CP2102N (Silicon Labs' CP210x driver); other ESP32 boards have a CH340 or CH9102 (WCH's). The S3's port marked **UART** is a CP2102N too (on the USB-C clones, the port marked **COM** is a CH343P: [Other boards with these chips](#other-boards-with-these-chips)) |
| [Espressif's QEMU](https://github.com/espressif/qemu/releases) | Only for the tests that run in it (`qemu-system-xtensa`, with the chips' ROMs): `CHIPSHARP_ESP_QEMU`, the PATH or `D:\Tools\esp-qemu\qemu\bin` (see [Espressif's QEMU](../contributing/tests.md#espressifs-qemu-the-esp32-and-the-esp32-s3)) |

## Build, simulate and flash on the two boards

- **Build.** `chipsharp build -t esp32-devkitc` (or `esp32s3-devkitc`) links an `.elf` (kept with `--keep`) and writes
  two ESP images of the same program, `Name.rom.bin`, which the chip's ROM boots, and `Name.bin`, an app behind ESP-IDF's
  bootloader (see [The two images and the boot](#the-two-images-and-the-boot)); it prints the ROM-direct image's path,
  the memory report and a line saying which image is which. A pin the board does not leave a program, such as one of the ESP32's flash
  pins, is refused by `chipsharp check` and the build, place by place (here `esp32c5-servo`, built for the ESP32):

  ```
  GPIO 6 cannot be a PWM output on the target 'esp32-devkitc': 2 places in the top-level statements (IL_0003 and IL_0022). A PWM output can be GPIO 0 to 5, 12 to 19, 21 to 23, 25 to 27, 32 or 33.
  ```

- **In the simulator.** `chipsim esp32 Name.rom.bin --ms 2000` (or `chipsim esp32s3`; an `.elf` or either image) runs
  the program as the ROM's loader leaves the chip, with its pins, its peripherals and the simulators' shared devices:
  `--input GPIO19=low@2500ms`, `--send "on\n@100ms"` (on the S3 `--send "USB=on\n@100ms"` or `"UART0=..."`),
  `--i2c 0:0x27=lcd1602`, `--i2c 0:0x68=ds1307@2026-11-27T18:00:00`, `--spi`, `--adc` (see
  [The ESP32 and the ESP32-S3 in chipsim](#the-esp32-and-the-esp32-s3-in-chipsim)). Each example's README gives its
  command, which its test runs as written. chipsim has no `--idf-bootloader` for these two chips (the C5's has): it
  starts either image as the ROM's loader leaves the chip.
- **In Espressif's QEMU**, the tests run the same images with the chips' own ROMs, as an independent check; QEMU models
  no GPIO, so it shows the console and the CPU, not the pins (see
  [Espressif's QEMU](../contributing/tests.md#espressifs-qemu-the-esp32-and-the-esp32-s3)).
- **On a board.** `chipsharp flash Name.dll -t esp32-devkitc` (or the `Name.rom.bin`) builds, then writes
  `Name.rom.bin` at 0x1000 with ChipSharp's own client of the chip's ROM loader ([esp-rom](../tools/esp-rom.md): no
  esptool, no Python) through the DevKitC's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a
  CP2102N (`10C4:EA60`) on Espressif's board, a CH340 (`1A86:7523`), a CH9102 (`1A86:55D4`) or a CH343 (`1A86:55D3`) on
  others. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, checks each write with
  the ROM's MD5 and resets the chip, which runs the program then; if it cannot connect, hold **Boot**, press and release
  **EN**, release **Boot**, and flash again. On the S3 it writes at 0x0, through the port marked **USB** (the chip's own
  USB Serial/JTAG, `303A:1001`, which `flash` takes first), else the one marked **UART**; **BOOT** and **RST** if it
  cannot connect (esp-rom has not yet written an S3: Espressif's QEMU cannot run the S3's ROM loader). `--port COM6` says
  which port when there is more than one, and `--flasher esptool` writes the same image with esptool. Writing
  `Name.rom.bin` replaces ESP-IDF's bootloader; to keep it, write `Name.bin` at `0x10000` instead. `chipsharp flash`
  refuses `Name.bin`, an image for another chip and a board file whose `"esptool"` chip or offset disagrees with its chip
  id, before it writes anything.
- **In Wokwi.** Upload `Name.bin`, not the `.rom.bin` (F1, "Upload Firmware and Start Simulation..."; nothing to
  merge): Wokwi runs a `.bin` as an app at `0x10000` behind ESP-IDF's own bootloader, as Espressif's QEMU does in the
  tests. Wokwi has a part for each board, and every example has a `diagram.json`; they have **not been tried in Wokwi**
  (it needs an account).

## Other boards with these chips

Many ESP32 and ESP32-S3 boards are clones of Espressif's two devkits: the same module, so the same pins, with another
USB-UART bridge or LED. They build and flash with the devkit's target. Neither kind has been tried on a real board.

- **A DevKit V1-type ESP32 board** (DOIT's ESP32 DevKit V1 and its clones, often in starter kits): use
  `-t esp32-devkitc`. Its ESP32-WROOM-32 and 4 MB of flash are the DevKitC's, and so are its pins. What differs:
  - A blue LED on GPIO 2, lit when the pin is high: `Pin.Output(2)` and `Pin.Toggle(2)` blink it. GPIO 2 is a strapping
    pin (see the board file's caveats).
  - The bridge is a CP2102 (`10C4:EA60`) or a CH340 (`1A86:7523`). `chipsharp flash` finds either, and
    `chipsharp setup -t esp32-devkitc` names both drivers.
  - The 30-pin board has no header pin for GPIO 0 (its BOOT button) nor for GPIO 6-11. A 38-pin board brings out GPIO
    6-11: they are the module's flash, refused as on the DevKitC.
- **A USB-C ESP32-S3 N16R8 board** (the DevKitC-1 clones with 2 x 22 pins, such as VCC-GND's YD-ESP32-S3): use
  `-t esp32s3-n16r8`, a board of its own (it inherits `esp32s3-devkitc`). Its ESP32-S3-WROOM-1 N16R8 has 16 MB of flash
  and 8 MB of octal PSRAM. The PSRAM takes GPIO 33-37, as on the N8R8, so `chipsharp check` refuses them (and GPIO
  26-32, the flash's), giving each pin's use as the reason (`GPIO 26 is the octal PSRAM's CS.`, from the board file's
  `"pinUses"`). What differs from the DevKitC-1:
  - The heap is the 8 MB of PSRAM, and the images say 16 MB of flash: see
    [The ESP32-S3 N16R8](#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram).
  - The USB-C ports are **USB** (the chip's own USB Serial/JTAG) and **COM** (a CH343P bridge, `1A86:55D3`, on
    UART0). `chipsharp flash` finds either and takes USB first. `chipsharp setup -t esp32s3-n16r8` names the CH343P's
    driver.
  - The RGB LED (a WS2812) is on GPIO 48, as on the DevKitC-1 v1.0, not 38 (the board file's `RGB_LED`). On some
    boards it lights only once the pads marked RGB are bridged.
  - Leave the pads marked IN-OUT and USB-OTG as they come.

  `-t esp32s3-devkitc` builds for it too, as before: then the heap stays in SRAM (256 KB) and the images say 8 MB.

## The ESP32 boards with an Ethernet port (`wt32-eth01`, `olimex-esp32-poe`)

The Wireless-Tag WT32-ETH01 and the Olimex ESP32-POE are ESP32 boards with a LAN8720A Ethernet PHY on the chip's own MAC.
Every program builds for them as for the DevKitC, on the pins the PHY leaves; one that uses `ChipSharp.Hardware.Ethernet`
is built with ESP-IDF ([Ethernet](../hardware/ethernet.md): native Ethernet A), with the examples `wt32-eth01-web-get`,
`wt32-eth01-fixed-address`, `olimex-esp32-poe-web-get` and `olimex-esp32-poe-fixed-address`. The WT32-ETH01 has no USB
port: it is flashed through a 3.3 V USB-to-UART adapter on its debug header, GPIO 0 wired to GND at reset. The Olimex
board has a CH340 on micro-USB and is not isolated: never USB and Power over Ethernet at once.

## The ESP32-S3 N16R8 (`esp32s3-n16r8`): 16 MB of flash and the heap in the PSRAM

The `esp32s3-n16r8` board is the DevKitC-1's pins and runtime with the module's whole memory: its 16 MB of flash in the
images, and its 8 MB of octal PSRAM as the program's heap. Every object, array and string a program makes is in the
PSRAM. SRAM1 keeps the code, the constants, the static fields and the stack.

- **How much.** An 8 MB heap. The garbage collector's marks take 1/32 of it (256 KB), so about 7.75 MB is for objects
  (the DevKitC's heap is 256 KB). SRAM1's 389.75 KB less the 16 KB stack, 373.75 KB, are for the code, the constants
  and the variables (117.75 KB on the DevKitC, whose heap takes 256 KB of SRAM1). `chipsharp build` says where the heap
  is (here `esp32s3-classes`, whose DevKitC build says `iram 17.9 KB of 389.8 KB (4.6%), dram 22.4 KB + heap 256 KB of
  389.8 KB`, with the same bring-up as a probe of the PSRAM an R8 module may have; without it, 2.5 KB less):
  ```
  iram 17.6 KB of 389.8 KB (4.5%), dram 22.5 KB of 389.8 KB (stack 16 KB reserved), heap 8192 KB in psram (8192 KB)
  ```
- **The board file.** No key of its own, the same keys as the ESP32-CAM's PSRAM heap and the H743's AXI SRAM heap:
  - `memory.psram`: the start of the window the data cache maps external memory to, `0x3C000000`, 8 MB (the window is
    32 MB, in 64 KB pages).
  - `link.heap`: `"psram"`, the heap in that region, not in SRAM1.
  - `capabilities.heap`: `"8M"`, all of it.
  - `esp.flashSize`: `"16MB"`, the size in both images' header.

  The build stops when a board's heap is in a region the S3 cannot map: anywhere but the window's start, more than 32
  MB, or not whole 64 KB pages.
- **At start.** A program that makes objects brings the PSRAM up before its first object (`esp32s3_psram.c`), the way
  ESP-IDF's octal driver does it:
  - the data cache suspended;
  - the pins: the ROM's `esp_rom_opiflash_pin_config` puts the PSRAM's data lines 4-7 and DQS on GPIO 33-37, CS1 is
    GPIO 26, drive strength 3 on the MSPI's pads;
  - SPI1 talks to the PSRAM in octal DDR through the ROM's `esp_rom_opiflash_exec_cmd`: mode register 0 gets a fixed
    read latency of 10 clocks (`0xC0C0` writes it), a word is written to the PSRAM (`0x8080`) and read back (`0x0000`),
    and mode register 2 says the size (`0x4040` reads it);
  - SPI1's registers are put back as the ROM left them;
  - SPI0, the cache's controller, reads with `0x0000` and writes with `0x8080`: 16-bit commands, 32-bit addresses, 18
    and 8 dummy half-clocks, eight lines, both clock edges;
  - the data cache is set to 32 KB, 8 ways, 32-byte lines (in SRAM2, which the program does not use), the MMU maps
    the heap's 128 pages of 64 KB to the PSRAM's, core 0's data bus is turned on, and the cache is resumed and emptied;
  - sixteen words are written and read back through the cache and the PSRAM.

  A program with no object never touches the PSRAM.
- **The clock.** 20 MHz, octal, both edges: 40 MB/s. The MSPI's clock follows the CPU's source, which is the 40 MHz
  crystal on every ChipSharp S3 (`"clockHz": 40000000`), and octal DDR divides it by 2 at least. No timing tuning is
  needed: ESP-IDF tunes only above 40 MHz.
- **When the PSRAM does not answer**, the program stops before it runs, with a fatal error on the console:
  ```
  Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: a word written to it read back 0x00000000. Is there an octal PSRAM on CS1 (GPIO26), as in an ESP32-S3R8 or a module whose name ends in R8?
  ```
  It stops the same way, saying why, with a PSRAM whose size the runtime does not know, one smaller than the heap
  (`the PSRAM has 4 MB.`), or one that does not keep what is written to it. A board with quad PSRAM (an N8R2) or none
  (an N8) builds with `-t esp32s3-devkitc`.
- **Speed.** The PSRAM is read and written through the 32 KB data cache. A miss reads 32 bytes, so code that walks a
  big array is slower than in SRAM. A collection reads the whole heap: it takes longer with 8 MB than with 256 KB.
- **DMA.** ChipSharp's S3 runtime uses no DMA (SPI, the UARTs and I2C move their bytes with the CPU). A program that
  sets up DMA itself through `Registers` must not give it an array: on this board arrays are in the PSRAM.
- **The 16 MB of flash.** Both images' header says 16 MB (byte 3, `0x4F`: 16 MB at 80 MHz). The program runs from
  SRAM, so a program does not use the flash beyond its image today. The ROM's flash driver does not read the header's
  size: after it boots the program, its `chip_size` is 2 MB (seen in Espressif's QEMU, which runs the chip's own ROM).
  Code that writes the flash with the ROM's functions sets `chip_size` to the board's size first, as ESP-IDF's
  bootloader does, and on this board suspends the data cache around each write, with its buffers in SRAM.
- **Not done.** 40 and 80 MHz (the CPU would have to run on the PLL; 80 MHz needs ESP-IDF's timing tuning too); ECC;
  more heap from SRAM besides the PSRAM. Checked in Espressif's QEMU with 8 MB of octal PSRAM; not yet tried on a real
  board.
- **In a program that uses Wi-Fi** (an ESP-IDF app, Wi-Fi wave 2's E3) the heap is in the PSRAM too, but ESP-IDF brings
  the PSRAM up at start-up, as an octal PSRAM at 40 MHz (`CONFIG_SPIRAM`, `CONFIG_SPIRAM_MODE_OCT`: the board's
  `"espIdf": { "heap": "8M", "psram": "octal" }`), and runs the app's code and constants from it
  (`CONFIG_SPIRAM_XIP_FROM_PSRAM`), so the cache stays on, and the program's `[Interrupt]` handlers run, while Storage
  writes the flash. The heap is the largest block of the PSRAM ESP-IDF has free, up to 8 MB: 7,864,320 bytes (7680
  KB) measured in QEMU for a program on QEMU's Ethernet, 7,602,176 (7424 KB) for one with the radio, whose bigger code
  ESP-IDF keeps in the PSRAM too. A module without the PSRAM stops at start-up with ESP-IDF's `Failed to init external
  RAM!`
  ([ESP-IDF builds](esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program)).

## The two images and the boot

Both images are loaded whole into SRAM (no flash cache or MMU to set up), and differ only in segments:

| | `Name.rom.bin`, ROM-direct | `Name.bin`, the ESP-IDF app |
|---|---|---|
| Where it goes | Flash offset `0x1000` on the ESP32, `0x0` on the S3, where the chip's ROM looks for it; what `chipsharp flash` writes | `0x10000`, behind ESP-IDF's second-stage bootloader and its partition table: a devkit with its factory bootloader, and Wokwi |
| Who loads it | The ROM: it checks the header (chip id 0 or 9) and checksum, copies the two segments (DRAM, then IRAM) and jumps to `chipsharp_reset` | ESP-IDF's bootloader: it checks the image against its rules (below), loads it and calls the entry |
| Its segments | The program's alone, as esptool's `elf2image --use-segments` writes them | The same, and the two empty segments at flash-mapped addresses (DROM, IROM) the bootloader asks of an app |
| The CPU it starts on | The 40 MHz crystal, after a power-on reset (ESP-IDF's `bootloader_clock_configure`) | The PLL at 80 MHz, which the start-up puts back on the crystal |

The ROM, as it jumps to the program, leaves the RTC watchdog's and timer group 0's flash boot protection on (and on the
S3 the super watchdog), core 1 in reset with its clock off, and its own vectors at `0x40000000`. The image format and
the flasher are the ESP32-C5's; what differs is data, `EspChip` (`src/ChipSharp.Image.Esp/EspChip.cs`), found by the
board's `"esp.chipId"`, each value with its source (esptool's `targets/<chip>.py` and `bin_image.py`, ESP-IDF
release/v5.5's `soc.h`, `bootloader.ld`, `esp_image_format.c`, `bootloader_utility.c`):

| | ESP32-C5 | ESP32 | ESP32-S3 |
|---|---|---|---|
| Chip id, ROM boot offset (`write-flash`) | 23, `0x2000` | 0, `0x1000` | 9, `0x0` |
| Flash frequencies | 80m, 40m, 20m | 80m, 40m, 26m, 20m | the ESP32's |
| Where the ROM loads `Name.rom.bin` | SRAM below `0x4085c5a0` | IRAM `0x40078000-0x4009ffff`, DRAM `0x3ffae6e0-0x3ffdffff` and `0x3ffe4350-0x3fffffff` | D/IRAM up to `0x3fce9700` (IRAM `0x403d9700`) |
| The app's two mapped segments | both in `0x42000000-0x43ffffff`, pages 0 and 1 (`rom_index == 2`) | DROM `0x3f40xxxx`, IROM `0x400dxxxx` | DROM `0x3c00xxxx`, IROM `0x4201xxxx` |
| The bootloader's own RAM, which `Name.bin` may not load over | `0x4084bba0-0x4085e59f` | its stack (`0x3ffd8440-0x3ffe3f1f`), data (`0x3fff0000`), loader (`0x40078000`) | loader `0x403cb700` (`0x3fcdb700`) up to its stack's end `0x3fceb710` |
| Description magic read, eFuse block revisions checked | yes, yes | no, no | no, yes |

`Name.rom.bin` is esptool's `elf2image --use-segments` of the `.elf` byte for byte, but for the project name in the
description (the segments padded to 4 bytes, those that follow each other in the `.elf` and touch merged when esptool's
memory map gives them the same types, then in address order); `Name.bin` adds the mapped segments. Two segments that
are the same memory seen from the data and the instruction bus (the S3's D/IRAM, the ESP32's SRAM1) are a build error.
A tiny program for each chip (esp-clang) is checked against the real esptool (`elf2image`, `image-info`) and booted from
a whole flash image (`merge-bin`) by the chip's own ROM in Espressif's QEMU, which ships the ROMs and no ESP-IDF
bootloader. `Name.bin` is verified booting in that QEMU through ESP-IDF's own second-stage bootloader (prebuilt:
espflash 4.7.0's, ESP-IDF v6.1, and the arduino-esp32 3.3.13 core's, v5.5.6): it checks the app at `0x10000`, loads it
and starts the program, and refuses one built for a later chip or eFuse block revision. Wokwi itself was not run.

## How it works on Xtensa

- **The code.** The triple is `xtensa-esp-unknown-elf`, and `-mcpu=esp32` or `-mcpu=esp32s3` picks the core (the chip's
  `"cpu"`, which the runtime requires: without it clang would use the CALL0 ABI). The code is the **windowed ABI**'s
  (`entry`, `call8`, `retw`: a function sees 16 of the core's 64 registers, and the window overflow and underflow
  exceptions spill a caller's registers to its stack and back); floats and doubles are passed in the address
  registers, so the program's LLVM code and the runtime's C agree. `float` is the FPU's (both chips have the
  single-precision FPU, coprocessor 0; division and square root are compiler-rt's `__divsf3` and the math functions),
  `double` and 64-bit division are in software (compiler-rt's files and the RISC-V runtime's `riscv32_helpers.c`,
  shared). `.S` files go through Espressif's GNU assembler, which esp-clang runs for them. Before a float (32 bits)
  becomes an unsigned integer, the code generator makes -0.0 +0.0 (`ClearsNegativeZero`, a compare and a select on
  those conversions only; see [differences](../language/differences-and-gaps.md#on-the-esp32-and-the-esp32-s3)).
- **The memory.** The ESP32 fetches instructions from its instruction bus only, and that bus takes 32-bit loads and
  stores only; bytes are loaded from the data bus. So the code (and each function's literals, `.literal.*`, right
  before it) is in `iram` (SRAM0, `0x40080000`, 128 KB) and the constants, variables and stack are in `dram` (SRAM2 from
  `0x3ffb0000` up to `0x3ffe0000`, 192 KB, clear of the ROM's data and stack while it boots); the image loads `.data`
  where it runs (`"link.constants"` and `"link.dataLoad"` say so). The ESP32-S3's SRAM1 is one memory on both buses,
  `0x40378000` as instructions and `0x3fc88000` as data: the code is at its instruction addresses and everything else
  at the data addresses past the code's bytes (`"link.dataAfterCode"`), up to `0x3fce9700`, where the ROM's stacks
  start (389.75 KB in all). Both have a 16 KB stack; ESP-IDF's application description (`esp32_app_desc.c`, the
  `"link.head"` with `"region": "dram"`) opens DRAM, the image's lowest-addressed segment. ld.lld's pages are 4 bytes
  (`-z max-page-size=4`), so that it never loads the ELF's own headers over the S3's code.
- **The runtime `xtensa`** (`src/ChipSharp.Runtime.Xtensa`): `chipsharp_reset` masks the interrupts, turns them all
  off (`INTENABLE` 0), points `VECBASE` at the runtime's vectors, drops the ROM's register windows (one window left),
  sets the stack, turns the FPU on (`CPENABLE` bit 0) and PS (user vector mode, window exceptions on), calls the chip's
  `chipsharp_chip_boot` and `chipsharp_start` (.data, .bss, `chipsharp_chip_init`, the program, the end). The vectors
  (`.vectors`, 1 KB aligned at IRAM's start) have the window overflow and underflow handlers of call4, call8 and call12
  frames; the user vector takes every level-1 interrupt and exception: it saves the registers (a0-a15, PS, EPC1, SAR,
  the loop registers, the booleans, SCOMPARE1, the FPU's f0-f15, FCR and FSR), spills every register window as ESP-IDF
  does (`SPILL_ALL_WINDOWS`), then calls the dispatch in C, which runs `chipsharp_isr_irq<n>` for each pending, enabled
  level-1 interrupt (the target's `"vectors"`, 32, and `"xtensa.level1Interrupts"`, `0x000637ff`), or, for an
  exception, `chipsharp_exception` (the failure stop); MOVSP's alloca exception is handled as ESP-IDF does. The failure
  stop is `break 1, 15` (the debug vector sleeps for good when no debugger takes it), the end `waiti 0`.
  `chipsharp_spill_registers` puts every register window on the stack, and the heap's `chipsharp_scan_stack` calls it
  before it scans from its stack pointer less 16 (the caller's base save area); before `GC.Collect` the code clears
  a2-a7, the registers a frame keeps across a call. The runtimes `esp32` and `esp32s3` add the chip's first steps:
  the RTC watchdog and both timer groups' stopped with ESP-IDF's key (`0x50d83aa1`), the S3's super watchdog set to
  feed itself (`0x8f1d312a`), core 1 held in reset with its clock off.
- **Chips as data.** `targets/chip/esp32.json` and `esp32s3.json` give each fact with its source (ESP-IDF release/v5.5's
  `core-isa.h` of each core, `soc.h`, `soc_caps.h`, `memory_layout.c`, `bootloader.ld`, `bootloader_init.c`,
  `cpu_start.c` and the watchdogs' HAL; esptool's targets). The registers are Espressif's SVDs (`chips/svd/esp32.svd`,
  `esp32s3.svd`, from github.com/espressif/svd) with `chips/esp32.json` and `esp32s3.json` adding the memory, the pins
  (GPIO 0-39 and 0-48 with their IO MUX functions), the two GPIO ports each and the constants, into `esp32_registers.h`
  (2.3 MB) and `esp32s3_registers.h` (3.5 MB) and their interrupt and pin headers. The ESP32's SVD gives a few DPORT,
  RMT and RTC registers a field and its parts at once (`DPORT_WIFI_CLK_EN`'s `WIFI_CLK_EN` and its bits): fields from a
  vendor's SVD may overlap, those of ChipSharp's own descriptions may not.
- **Divisions that trap, found and fixed.** The cores' division instructions (QUOS, QUOU, REMS, REMU) trap on a zero
  divisor, and Espressif's LLVM takes them for ones that may run whether their block does or not: its MachineLICM
  hoisted a division whose operands a loop does not change out of the block the program's check of the divisor guards,
  to before the loop, where it divided by the zero the check was there for (fuzz seeds 58 and 196 stopped at QUOS on
  both chips, and 471 at QUOU: a `ulong` division of values that fit in 32 bits, which LLVM had made a 32-bit one
  instead of a call of `__udivdi3`). The code generator now takes each 32- and 64-bit divisor that is not a constant
  through an empty inline asm with side effects in the guarded block (`LlvmTrappingDivisions`), which keeps the
  division there and its 64-bit ones calls of the runtime's (`XtensaDivisionTests`).

## What runs on the ESP32 and the ESP32-S3

Every program of the test corpora (the samples and the language and library corpora, 159 programs) is built for both
boards and run in chipsim, each printing byte for byte what .NET prints: **159 of 159 on the ESP32 and 159 of 159 on the
ESP32-S3**, those that make objects (65) with the target's heap, the rest without (the backend conformance suite's
`esp32-devkitc` and `esp32s3-devkitc`, 318 cases). Nothing is skipped: doubles, 64-bit division, the transcendental
functions, text of every kind, try/finally and throw's text, recursion through the register windows, a 40 KB array on
the stack, the collector after the windows' spill, all run. The independent check is Espressif's QEMU: the backend
suite's `esp32-devkitc+qemu` and `esp32s3-devkitc+qemu` run the same corpus there, each program built as `chipsharp
build` builds it, with its runtime's console on UART0 (QEMU's runner, see [Espressif's
QEMU](../contributing/tests.md#espressifs-qemu-the-esp32-and-the-esp32-s3)): **159 of 159 on each chip in QEMU too**, chipsim and QEMU never
disagreeing. An index out of range, a stack that runs out (with and without objects on the heap below it) and an
exception nothing catches stop at the failure stop in both, after the same text (.NET's message), the same `.elf`
(`XtensaFailureTests`). The differential fuzz test's random programs of every type run on both boards too
(`DifferentialFuzzTests`, seeds 1-24, and 58, 196 and 471); seeds 1-700 were run once. Every case of the hardware
conformance suite, 20 on each board, passes in chipsim, and its console's cases in QEMU too.

The sizes, measured on the corpus: on the ESP32, with its runtime, code in IRAM from 2.8 KB (`samples/Square`, 1 KB of
it the vectors) to 69.2 KB (`TimeSpan/Members`), 8.0 KB the median, and DRAM (with ESP-IDF's 256-byte application
description) from 412 bytes to 14.0 KB (`samples/MathFunctions`, Math's tables), 740 bytes the median;
`samples/Collections` is 26.3 KB of code and 7.4 KB of DRAM beside the heap. On the S3, measured with the tests' own
console before its runtime had one (4.1 KB of DRAM): code from 2.4 KB to 68.6 KB, 7.5 KB the median; the largest
program of the corpora needs 73 KB of SRAM1, of the 117.75 KB its heap leaves.

The Xtensa code is larger than the C5's RISC-V code: the vectors take 1 KB, the level-1 entry (which saves the FPU's
registers and spills the register windows) half a kilobyte more, and the windowed ABI's calls and literal pools add to
every function. The ESP32-C5's examples build for both boards unchanged where their pins are free there
(`esp32c5-lcd-traffic-light`'s are not, on either board):

| The ESP32-C5's example | On the ESP32-C5: image, SRAM | On the ESP32: IRAM (code), DRAM | On the ESP32-S3: image, SRAM1 |
|---|---|---|---|
| `esp32c5-blink` | 2.1 KB, 2.3 KB | 3.7 KB, 568 bytes | 4.3 KB, 4.2 KB |
| `esp32c5-button` | 2.0 KB, 2.3 KB | 4.1 KB, 588 bytes | 4.3 KB, 4.2 KB |
| `esp32c5-timer-blink` | 13.3 KB, 13.7 KB + heap | 19.9 KB, 2.0 KB + heap | 20.4 KB, 20.6 KB + heap |
| `esp32c5-serial` | 21.6 KB, 22.9 KB + heap | 25.5 KB, 7.0 KB + heap | 30.9 KB, 32.0 KB + heap |
| `esp32c5-classes` | 14.0 KB, 15.3 KB + heap | refused: its button is GPIO 9, the ESP32's flash | 21.3 KB, 22.4 KB + heap |
| `esp32c5-servo` | 7.3 KB, 7.6 KB | refused: GPIO 6, the ESP32's flash | 10.6 KB, 10.6 KB |
| `esp32c5-lcd-clock` | 25.2 KB, 25.6 KB + heap | 32.5 KB, 4.5 KB + heap | 34.8 KB, 35.1 KB + heap |

**Tests** (`tests/ChipSharp.Tests/Xtensa`, `EspImages`, `Qemu`): the target files and what they inherit; esp-clang's
discovery; the linker scripts; the `.elf` of a program on both boards (the vectors at IRAM's start, the description the
lowest segment's first bytes, every loaded segment clear of the ROM's memory, the S3's data after its code, no segment
with the ELF's headers); the windowed code and the start-up as esp-clang's `llvm-objdump` reads them; the dispatch;
`chipsharp build`'s `.elf`, `Name.bin` and `Name.rom.bin`; a program with the heap and the spill; every program of the
corpora linked for both chips, with nothing but code in IRAM (its bus takes no byte loads); the failure stops in QEMU
and chipsim; the divisions the core traps on; -0.0 and other floats to unsigned integers; the headers made from the
SVDs; the images against the real esptool and the flasher against a stand-in. The start-up was first proved in QEMU
with a C# program built for each board with the tests' harness (the console on UART0 as the ROM left it, a `CCOMPARE0`
timer interrupt whose handler computes with float), packed with esptool (`elf2image --use-segments`, `merge-bin` at
the chip's boot offset) and run with `qemu-system-xtensa -machine esp32` (and `esp32s3`) `-drive
file=flash.bin,if=mtd,format=raw`: the chip's own ROM loads it and the program prints its text and numbers, five timer
interrupts land in the middle of float code and deep calls, the window exceptions spill and reload thousands of frames,
and an index out of range ends at `break 1, 15`. They are skipped, saying why, without esp-clang (and the QEMU ones
without QEMU); `-Area xtensa,espimages,qemu` runs them.

## A program that uses Wi-Fi: the ESP-IDF build's runtime

A program that uses `Wifi` on the ESP32-S3 or the ESP32 is built as an ESP-IDF app ([the ESP-IDF build](esp-idf.md)),
and its runtime is `espidf-xtensa` (`src/ChipSharp.Runtime.EspIdf`) instead of the freestanding one above, the same file
for both chips (the ESP32's differences: [ESP32](esp32.md#a-program-that-uses-wi-fi-the-esp-idf-build)). esp-clang compiles the
program and the runtime's portable files as for any S3 program (strings, the heap and its collector, the console's text,
.NET's failure messages); ESP-IDF's GCC builds the rest, `espidf_xtensa.c`, which gives the program what the
freestanding runtime gives it, on top of ESP-IDF:

| What | How, in an ESP-IDF build |
|---|---|
| Where `Main` runs | A FreeRTOS task of its own on **core 1** (ESP-IDF's Wi-Fi task is on core 0), priority 5, a static 16 KB stack (the chip file's `"espIdf"` block: `"core"`, `"priority"`, `"stack"`) |
| The heap | A static block of 64 KB (`"espIdf.heap"`), one region; ESP-IDF keeps the rest of the RAM. On a board whose block names a PSRAM (`esp32s3-n16r8`, `esp32-cam`: `"psram"`), a block of the PSRAM instead, the largest ESP-IDF has free, up to 8 MB or 4 MB (`espidf_psram.c`, Wi-Fi wave 2 E3). The collector scans the task's stack after ESP-IDF's `xthal_window_spill` has put every register window on it |
| A stack that runs out | Caught by the same stack checks as the freestanding build (2 KB above the task stack's bottom), with .NET's `Stack overflow.`; FreeRTOS's own check never sees it |
| The console | UART0 at 115200 baud, ESP-IDF's console (the DevKitC-1's port marked UART); its USB port gets the same text as ESP-IDF's secondary output. One `\r\n` a line, never `\r\r\n` (ESP-IDF's stdout writes `\n` as it is: `CONFIG_LIBC_STDOUT_LINE_ENDING_LF`). `Console.Read` and `ReadLine` read UART0 (not the USB port yet), byte for byte |
| Delays, the clock, `Stopwatch` | ESP-IDF's microsecond timer (`esp_timer`); a delay sleeps in FreeRTOS for its whole milliseconds (FreeRTOS's tick at 1 kHz, not ESP-IDF's 100 Hz) and waits out the rest, so it is never shorter than asked. `Stopwatch.Frequency` is 1,000,000, as on every ESP32 |
| The timer event | Core 1's own timer (CCOMPARE0 of the Xtensa core), so the handler runs on the program's core and `Interrupts.Off` holds it off. Every period down to 100 µs runs in QEMU |
| The pin event | The GPIO interrupt, routed to core 1 alone |
| Handlers | Run on the program's own stack, as on the freestanding chips (not on ESP-IDF's interrupt stack), so they may call recursive methods and compute with floats |
| `Interrupts.Off` | Holds off core 1's interrupts (the program's events and FreeRTOS's tick there); core 0, where Wi-Fi runs, goes on |
| A failure | .NET's message, then the program stops: its events off, its task suspended. No panic, no backtrace, no reboot |
| The end of `Main` | The task is suspended; the program's events run on, as on the freestanding chips |
| Watchdogs | ESP-IDF's task watchdog no longer watches core 1's idle task, nor its interrupt watchdog core 1's interrupts, so a C# loop that never waits and a long `Interrupts.Off` are left alone; both still watch core 0 |

What a program that uses Wi-Fi does not have: `ExternalFlash`, which no ESP32 board has in either build; `chipsharp check`
says so. Storage (with `Settings` and `StorageBlocks`, on the partition table's `storage` partition) and `ConsolePort`
(UART0, and the S3's USB Serial/JTAG port too) came with wave 2's E3 (`espidf_storage.c`, `espidf_console_port.c`,
[ESP-IDF builds](esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program)). The pins, open drain, `Pin.PulseIn`, `Registers`, the events, the clock, the console both ways, the heap and
try/catch are all there, the serial ports with the uart event, I2C and SPI (wave 2's E1 on the S3, E2b on the ESP32 with
`Uart.Close` and `DetectBaud`: `espidf_uart.c`, `espidf_i2c.c`, `espidf_spi.c`,
[ESP-IDF builds](esp-idf.md#serial-ports-i2c-and-spi-in-a-wi-fi-program)), on both chips the pulse counters and bit
streams, the RGB LED among them (E2b: `espidf_pulse_counter.c`, `espidf_bitstream.c`,
[ESP-IDF builds](esp-idf.md#pulse-counters-and-bit-streams-in-a-wi-fi-program)), PWM and the ADC (ADC1 alone while Wi-Fi
is on) on both chips, the S3's temperature sensor and the ESP32's DAC (wave 2's E2a: `espidf_pwm.c`, `espidf_adc.c`,
`espidf_dac.c`, [ESP-IDF builds](esp-idf.md#pwm-the-adc-and-the-dac-in-a-wi-fi-program)). A failure inside an event's handler stops core 1 for good (it cannot be suspended there).

A program that uses `Ble` or `BleSerial` is built with this runtime too (Bluetooth LE step 7), alone or beside `Wifi`:
the core every radio shares (`chipsharp_ble.c`) among the files esp-clang compiles, its radio layer on ESP-IDF's NimBLE
host (`espidf_ble.c`) in the glue, NimBLE's own task on core 0 beside Wi-Fi's, the program's still on core 1, the two
radios sharing the antenna through ESP-IDF's coexistence. Everything in the table above is the same in such a program
([Bluetooth LE](../hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble)).

Proven in Espressif's QEMU (the esp32s3 machine, the app booted from its flash image behind ESP-IDF's bootloader, the
tests' `EspIdfRuntimeQemuTests`): the console both ways, the delays, the clock, the timer event (and `Interrupts.Off`),
the pin event's routing, a six-second busy loop, the failures (index, null, divide, throw, stack overflow), every catch
program of the catch tests, thousands of catches with the timer event every 100 µs, the collector while ESP-IDF's tasks
run, and ten samples, each printing what .NET prints. Not yet tried on a real board: the first is the owner's (wave 3).

## The ESP32 and the ESP32-S3 in chipsim

`chipsim esp32 Name.elf --ms 1000` (or `esp32s3`; an `.elf`, or an ESP image such as `Name.rom.bin`, checked as the ROM
checks it) loads the image's segments where they go and starts the program as the ROM's loader leaves the chip when it
calls the entry point, as measured on Espressif's QEMU with the chips' own ROMs: through `CALLX8` from a ROM frame (PS
`WOE`, `CALLINC` 2, `UM`, level 0; WINDOWSTART holding only that frame; a1 the ROM's stack), VECBASE the ROM's vectors,
INTENABLE 0, CPENABLE 0xFF; both on XTAL's 40 MHz, APB too, as the ROM leaves them after a power-on reset (on the S3:
SYSCLK_CONF resets to the crystal, and the ROM runs at ESP-IDF's `CPU_CLK_FREQ_ROM`, 40 MHz; Espressif's QEMU reads the
PLL at 80 MHz instead, the reset value of its model of the SYSTEM block, which ignores writes to it); UART0 at 115200
baud; MWDT0 and the RTC watchdog in flash boot mode and the S3's super watchdog running (the program feeds or stops
them, as ESP-IDF's start-up does). `src/ChipSharp.Simulators/Xtensa` is the core, `src/ChipSharp.Simulators/Esp32` the
chips:

- **The core** (`XtensaCpu`; `XtensaCore.Esp32`, the LX6, and `XtensaCore.Esp32s3`, the LX7) decodes with the
  configurations' own tables (Tensilica's `xtensa-modules` for the `esp32` and `esp32s3` cores, as Espressif's QEMU has
  them, flattened into field patterns: `XtensaIsa`) and runs the core ISA with every option both chips have: the narrow
  forms, zero-overhead loops, MUL16, MUL32, MUL32_HIGH, DIV32, MAC16, NSA, MIN/MAX, SEXT, CLAMPS, the Boolean registers,
  the conditional moves, S32C1I, THREADPTR, the S3's SALT and SALTU, and the single-precision FPU (an exact softfloat:
  the four rounding modes, FSR's flags, subnormals, NaNs as QEMU propagates them; DIV0.S and the other division and
  square-root steps as QEMU models them). The 64 windowed registers: CALL4/8/12, ENTRY, RETW, MOVSP, ROTW, every
  register an instruction names checked against WINDOWSTART, the overflow and underflow exceptions through VECBASE to the
  program's handlers, RFWO and RFWU. XEA2 exceptions (EPC1, EXCCAUSE, EXCVADDR, DEPC, the kernel, user and double
  vectors), interrupts at levels 1-5 and the NMI (the interrupt matrix's lines, INTSET, INTCLEAR, CCOMPARE0-2), RFE,
  RFI, region protection. `BREAK` is the failure stop, `WAITI` with no interrupt enabled above its level the halt; a
  vector still in the ROM, or a call of the ROM, stops the run saying so. Cycles: one an instruction, two more for a
  taken branch, a jump, a call or a return, one more for MULL, MULUH and MULSH, the divider's 2 to 18, an exception's 3,
  a peripheral access 4; it runs some 75 million cycles a second. Not modelled: the S3's PIE (EE.*: decoded, illegal),
  the ESP32's double-precision accelerator, the debug option, the caches.
- **The peripherals**: GPIO and IO MUX (`GPIOn`: outputs through the matrix's simple GPIO output, inputs, pulls, INT_TYPE
  to the GPIO and GPIO_NMI sources; the ESP32's RTC pads take their pulls from RTCIO's RUE and RDE, as on the chip, and
  a pad whose MUX_SEL is set is the RTC's), UART0, TIMG0 and TIMG1 (their timers, alarms and MWDT), RTC_CNTL's watchdog
  (and the S3's super watchdog), the interrupt matrix, FROM_CPU, the CPU's clock (`CPU clock 240 MHz`), and on the S3
  SYSTIMER and the USB Serial/JTAG console (the ESP32-C5's models, the same IP: `USB: ...` lines, `--send USB=...`).
  The ESP32's UART1 and UART2, LEDC, I2C0 and I2C1, SPI2 and SPI3, SAR ADCs and the GPIO matrix's peripheral signals
  have models of their own. The S3's are `EspS3Peripherals`: UART1 and UART2 (the S3's UART model), the LEDC, I2C0 and
  I2C1 and GP-SPI2 and GP-SPI3 (the ESP32-C5's models, the same generation, with the S3's layout and clocks), the SAR
  ADCs and the temperature sensor (`EspS3Adc`), and the peripheral clocks and resets. The buses take the simulators'
  shared devices (`--i2c 0:0x27=lcd1602`, `--spi 0=loopback`: see [Buses in the simulator](../hardware/simulator.md#buses-in-the-simulator)),
  an analog input a voltage (`--adc`), and a PWM output is measured on its pin. The conformance suite's 20 cases run on
  both boards (the S3's console the USB port).
- **Checked against Espressif's QEMU**, the independent reference (`tests/ChipSharp.Tests/Simulators`, Xtensa*): the
  decoder against LLVM's disassembler for every opcode and 12 000 random words; some 1 870 cases a chip of every
  instruction form, each on a random state (edge values, NaNs, subnormals, the rounding modes), printing what it changed,
  its branch, its exception and a hash of memory, the same on both; esp-clang programs: every integer width's arithmetic
  (2 688 results a chip, also against C's rules), the FPU's results and flags under each rounding mode, windowed calls
  overflowing and underflowing through CALL4, CALL8 and CALL12, and the interrupts. Where chipsim follows the chips
  rather than QEMU: S32C1I on internal RAM whatever ATOMCTL says (QEMU needs ATOMCTL's bypass field), a byte access of
  the instruction bus (IRAM, the flash's instruction range) is a load/store error, WRMSK_EXPSTATE writes the masked bits.

## The ESP32 and ESP32-S3 limits

What the two chips do not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| Wi-Fi, Bluetooth (and the S3's USB OTG controller) | Wi-Fi: on the ESP32-S3, a program that uses `Wifi` is built as an ESP-IDF app, with ESP-IDF's closed radio driver ([A program that uses Wi-Fi](#a-program-that-uses-wi-fi-the-esp-idf-builds-runtime), [Wi-Fi](../hardware/wifi.md)); on the ESP32 the same since wave 2's D1 ([ESP32](esp32.md#a-program-that-uses-wi-fi-the-esp-idf-build)). Bluetooth and USB OTG: not yet. In the freestanding build no radio runs, so both ADCs are the program's |
| Core 1 | Not used: the start-up holds it in reset with its clock off (as the ROM leaves it), and `Main` and the interrupt handlers run on core 0 |
| The CPU's speed | 40 MHz, the crystal (where the ROM leaves it, and where the start-up puts it behind ESP-IDF's bootloader too): the runtime raises it to no PLL frequency (ESP-IDF's sequence for the ESP32's 240 MHz takes the voltage from the eFuses; the S3's needs its PLL and voltage sequence, untried), and the build refuses another `"clockHz"` |
| The PSRAM | The [ESP32-CAM](esp32-cam.md)'s 4 MB is its heap, all of it, with SRAM1's 128 KB (40 MHz, quad, through the PRO CPU's cache; the code built with the cache-bug fix of revisions 0-2; the program stops with a fatal error when the PSRAM does not answer). On `esp32-devkitc` a WROVER's PSRAM joins the heap when it answers and the chip is of revision 3; a WROOM-32 has none, and the heap is DRAM. The [S3 N16R8](#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)'s 8 MB of octal PSRAM is its heap (`esp32s3-n16r8`: 20 MHz, octal DDR, through the data cache; a fatal error when the PSRAM does not answer); on `esp32s3-devkitc` an R8 module's octal PSRAM joins the heap after SRAM1, the ROM's boot stacks and half of SRAM2 when it answers, and the heap is those three without it (an N8, or an N8R2's quad PSRAM, not covered). See [Memory](../language/memory.md) |
| Flash execute-in-place | Not used: the program lives in SRAM (the ESP32's 128 KB of IRAM and 320 KB of DRAM, the S3's 389.75 KB of SRAM1) |
| The RGB LED (the S3's WS2812: GPIO 38 on a v1.1 board, 48 on a v1.0 board and the N16R8 clones) | `Ws2812Pin` (ChipSharp.Components) lights it through the RMT, not yet tried on a real board: chipsim's RMT model runs it (`esp32s3n16r8-rgb-led`). The ESP32-DevKitC has no LED a program can switch |
| Pins | The ESP32: GPIO 6-11 (the module's flash) and 37-38 (not brought out) are not a program's; 34-39 are inputs without pulls (`Pin.Output` and a pull do nothing there); UART0 only on GPIO 1 and 3. The S3: GPIO 19-20 (USB), 26-37 (the flash and the octal PSRAM) and 43-44 (UART0) are not a program's as plain pins; UART0 only on 43 and 44. Strapping pins are read at reset (the runtime sections above) |
| Storage | The SPI flash after the program's image (the ESP32's at 0x1000, the S3's at 0x0, or at 0x10000 behind ESP-IDF's bootloader), from its first free 4 KB sector to the end of the flash (`esp.flashSize`): 4 MB or 8 MB less the image. Erased 4 KB, written a byte at a time, through the ROM's flash functions. With the heap in PSRAM (the ESP32-CAM, an S3 board with PSRAM) the interrupts are masked and the cache stopped for each of the ROM's calls (a sector's erase: 45 ms typical); otherwise the code and the interrupts run on ([Storage](../hardware/storage.md)) |
| The SD bus | The S3: `SdCardSdio` on the SD/MMC host's first slot, at up to 20 MHz from the crystal, on any pins but the strapping ones ([SD card on the SD bus](../components/sd-card-fat.md#sd-card-on-the-sd-bus)). The ESP32: the host's second slot, at up to 20 MHz from the chip's PLL, on GPIO 14, 15, 2, 4, 12 and 13 alone, three of them strapping pins ([The ESP32's pins](../hardware/sd-bus.md#the-esp32s-pins)). On neither in a program that uses `Wifi` |
| UART0 and `Uart` port 0 | The same UART0 as the console on both chips: `Uart.Open(0, ...)` sets the console's speed too, and from then on `Console.Read` reads the port's buffer, so a program that reads both gets each byte once |
| `Console.ReadLine` | Does not echo what is typed: turn on the terminal's local echo. On the ESP32, until `Uart.Open(0, 1, 3, 115_200)` gives UART0 its 256-byte buffer, UART0's 128-byte receive FIFO is all the input a busy program keeps (no flow control) |
| UART0's input with the S3's UART port unplugged | The CP2102N bridge is then unpowered, and what its TX pin does to GPIO 44 is for a board to show (noise would reach `Console.Read`) |
| The S3's USB console's PHY clock | As on the C5: the USB Serial/JTAG PHY runs from the PLL (ESP-IDF's `USB_SERIAL_JTAG_LL_PHY_DEPENDS_ON_BBPLL` for the S3); the ROM uses the port and the runtime never powers the PLL down, but that the ROM leaves it running for a ROM-direct image is for a board to show (UART0 has the console either way) |
| The analog inputs | 12 bits at 12 dB on both. The ESP32's are calibrated by the eFuses' Vref alone (ESP-IDF's line without its offset, above), the datasheet's accurate range 150 to 2450 mV, and the first `Adc.Read` pulls GPIO 36 and 39 low for about 80 ns (errata GPIO-3.11). The S3's SAR gets ESP-IDF's reference and the eFuses' initial code before each reading, over the analog I2C bus (by registers, as the ROM's `rom_i2c_writeReg_Mask`), but no eFuse curve fitting: a reading may be some percent off |
| The temperature sensor | The ESP32 has none (the TRM documents none; ESP-IDF's driver does not support it): `check` refuses `Adc.Temperature`, and a call it cannot see stops the program with a `PlatformNotSupportedException`. The S3's range is set to offset 0's (`TSENS_DAC` 15 over the analog I2C bus, as ESP-IDF) and read with ESP-IDF's formula for it: within a few degrees from -10 to 80 C, without the eFuse's correction |
| Frequencies | The ESP32: PWM 1 Hz to 1 MHz (16 outputs on up to 8 frequencies), I2C 1221 Hz to 1 MHz, SPI 77 Hz to 40 MHz on its IO MUX pins and 13.3 MHz on others (20 MHz with no rx pin), UART 39 to 5,000,000 baud. The S3: PWM 5 Hz to 1 MHz (8 outputs on up to 4 frequencies), I2C 200 Hz to 1 MHz, SPI 39,063 Hz to 20 MHz (the crystal over 2 is the top: the PLL's 80 MHz, CLK_GATE's MST_CLK_SEL 1, is not used), UART 100 to 2,500,000 baud. A constant outside is refused by `check`; one that only the running program knows, and a PWM frequency past the timers there are (the ESP32's ninth, the S3's fifth), stops the program with a message |
| The buses | No DMA: the CPU moves SPI's bytes, 64 a transaction, and the bus pauses between them; no hardware chip select; I2C as a controller only, 7-bit addresses (I2C slave, 10-bit addresses and SPI as a device are not in the contract); UART 8N1 without flow control; PWM without fades. The ESP32's I2C pull-ups are weak: a bus wants its own resistors |
| Espressif's QEMU | Models no GPIO, IO MUX or ADC on either chip, nor the S3's I2C, SPI, LEDC or USB Serial/JTAG: what needs them is proved in chipsim alone (see [What QEMU does not model](../contributing/tests.md#espressifs-qemu-the-esp32-and-the-esp32-s3)) |
| Wokwi | Each example has a `diagram.json`, written from the parts' pin names (wokwi-boards' `board.json`) alone and never run there (Wokwi needs an account) |
| **Not yet tried on a real board** | Everything above runs in chipsim, which follows Espressif's manuals, and in Espressif's QEMU, and no ESP32 or ESP32-S3 has run a ChipSharp program yet: the start-up on silicon (the watchdogs, the interrupt matrix, the register windows, the clock's switch back from the PLL), the consoles (the S3's both ports), the boot behind a factory bootloader, flashing (tested against a stand-in esptool; `write-flash` never run), every peripheral, and the examples' parts |
