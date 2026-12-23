# ESP32-C5

Milestone M4 (done) is Espressif's ESP32-C5 (`esp32c5-devkitc`, the ESP32-C5-DevKitC-1): one RISC-V core, RV32IMAC with
Zicsr and Zifencei (no float hardware), up to 240 MHz, 384 KB of SRAM, flash and PSRAM in the module. It is built the
way the Pico is, through the `llvm` code generator, whose `riscv32` output (triple `riscv32-unknown-elf`, the ilp32 ABI,
4-byte pointers) clang compiles with the chip's `"march"` and `"mabi"` (`-march=rv32imac_zicsr_zifencei -mabi=ilp32`,
ESP-IDF's own: the core's Zcmp is faulty and not used), and ld.lld links. It builds to a linked `.elf`, which
`chipsim esp32c5` runs, and to the ESP image (`.bin`), which ChipSharp's own flasher (`esp-rom`) writes. On it run the whole language, the heap and
the garbage collector, and `ChipSharp.Hardware`'s pins with pulls, events, timers, the clock, the console, a serial
port, I2C, SPI, the ADC and PWM; every program of the backend conformance suite prints what .NET prints on the simulated
chip. What is not there, and what has not been tried on a real board, is listed in [The ESP32-C5 limits](#the-esp32-c5-limits).
A second board, the small ESP32-C5 Mini (`esp32c5-mini`), has [its own section](#the-esp32-c5-mini-esp32c5-mini).

```powershell
cd examples\esp32c5-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5Blink.dll -t esp32c5-devkitc      # chipsharp-output\esp32c5-devkitc\Esp32c5Blink.bin
chipsharp flash bin\Release\net10.0\Esp32c5Blink.dll -t esp32c5-devkitc      # builds, then ChipSharp's own flasher (esp-rom) writes it
chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5Blink.bin --ms 1600  # or run it in the simulator
```

- **The board's ports.** Two USB-C ports. The one marked **USB** is the chip's own USB Serial/JTAG (`303A:1001`) and
  is the **console**: `Console.Write` goes to it, `Console.Read` and `Console.ReadLine` read it (USB has no baud rate, so
  any terminal setting works). Each write ends its USB transfer: with a packet shorter than 64 bytes, or, when its last
  packet was a full one, with a zero-length packet once the PC has taken it (as ESP-IDF does: the PC keeps a full
  packet's bytes from the terminal until a shorter packet ends the transfer). The one marked **UART** is a bridge (CP2102N) on UART0, GPIO 11 (TX) and GPIO 12 (RX),
  which is `Uart.Open(0, 11, 12, baud)` (the only port, 100 to 3,000,000 baud, from the crystal). Either port flashes the
  board; plug in **USB** to see the program's text and **UART** for a serial device on `Uart`. The program has both. If
  it cannot connect, hold **BOOT**, press and release **RESET**, release **BOOT**.
- **The clock.** The CPU runs at the crystal's **48 MHz**, as the ROM leaves it (`"clockHz": 48000000` in the board
  file); the runtime does not change the CPU's clock. Behind ESP-IDF's bootloader (`Name.bin` at `0x10000`, Wokwi) it
  stays at that bootloader's **80 MHz** (`CONFIG_BOOTLOADER_CPU_CLK_FREQ_MHZ`: PLL_F160M over 2). The build refuses
  any other `clockHz`; `160000000` with a message that it is not supported until it is tried on a board: ESP-IDF raises
  the CPU above 80 MHz only after `pmu_init` (the PMU's states and the regulators' voltages from the eFuses), which
  ChipSharp does not do. Delays, `DateTime.Now` and `Stopwatch` follow SYSTIMER (16 MHz), so they are the same at
  either clock.
- **The pins.** `Pin`, `Pwm` and the buses take **GPIO 0-12 and 23-28** (the board file's `"pin"`); GPIO 13 and 14 are
  the USB port's D- and D+, and GPIO 15-22 the module's flash and PSRAM, so `chipsharp check` refuses them. It refuses
  too an analog input outside **GPIO 1-6** (ADC1) and UART0 pins other than 11 and 12. Caveats, all in the file: GPIO
  2, 3, 7 and 25-28 are strapping pins, read at reset, so what is wired to them must not hold a level that picks another
  boot mode (GPIO 28 low is the download mode, and the Boot button is on it); GPIO 2-5 are the JTAG pins (JTAG is on the
  USB port by default, so they are free); GPIO 0 and 1 are the 32 kHz crystal's pins, free on the devkit; GPIO 7 has no
  internal pull resistors; GPIO 11 and 12 are UART0's, which the bridge uses; GPIO 27 is also the RGB LED's data pin (see
  the limits). `chipsharp check` and `build` warn of a use of a strapping pin, and say what to mind, but not of the uses
  the board means: Boot (28) read, the RGB LED (27) as a bit stream (the board file's `"pinWarnings"`). Inputs have `Pull.Up` and `Pull.Down` (the chip has both, so `check` allows both), and every allowed pin
  has pin events (`Pin.Watch`, `[Interrupt(Event.Pin)]`).
- **The heap.** 224 KB (`"heap": "224K"`) and a stack of 16 KB, in the one SRAM region of 369.4 KB (`0x40800000` to
  `0x4085c5a0`) that holds the program too. A program that makes no object gets no heap: its code, constants and
  variables may take up to 353.4 KB; with the heap, up to 129.4 KB. A larger program stops the build and says by how
  much: `Big does not fit in target 'esp32c5-devkitc': its code, constants and variables (431.7 KB) and the stack (16 KB,
  link.stack) need 447.7 KB of SRAM, 78.3 KB more than the target's 369.4 KB.`
- **Facts as data.** `targets/chip/esp32c5.json` says what the chip is, each fact with its source (the datasheet and
  TRM, ESP-IDF's sources, esptool's): the memory map, the CLIC (48 interrupt ids, 16-47 the CPU's 32 lines, to which
  the interrupt matrix routes the 84 peripheral sources), the watchdogs the ROM leaves running, the boot flow. Its
  registers come from Espressif's SVD through `src/ChipSharp.Chips` (`chips/esp32c5.json`), into
  `esp32c5_registers.h`, `esp32c5_interrupts.h` and `esp32c5_pins.h`.
- **The boot.** `chipsharp build` writes two images that differ only in segments: `Name.rom.bin` boots **directly**:
  the ROM reads it at flash offset `0x2000`, checks its header (chip id 23), loads its segments into SRAM and jumps to
  its entry; ESP-IDF's second-stage bootloader is not used (`chipsharp flash` writes this one there). `Name.bin` is an
  **app behind ESP-IDF's bootloader**, at `0x10000` (what Wokwi always does with an uploaded `.bin`, and what a devkit
  that still has its factory bootloader and partition table does): the bootloader checks the image (below), copies its
  SRAM segment and calls the entry. The build prints both paths, the memory report and a line saying which is which. Either way every byte loaded is in
  SRAM (no flash cache or MMU to set up), up to `0x4085c5a0`, where the ROM keeps its stack and data while it boots
  (`0x4084bba0` when ESP-IDF's bootloader runs: its own code is there until it jumps). The linker script has code and
  variables in one region (`"link.code"` and `"link.data"` both `sram`), so `.data` is loaded where it runs, then `.bss`
  and the stack (16 KB) up to `0x4085c5a0`.
- **The application description.** The first 256 bytes of the program, at `0x40800000`, are ESP-IDF's `esp_app_desc_t`
  (`esp32c5_app_desc.c`, the target's `"link.head"`): magic `0xABCD5432`, secure version 0, version `1.0`, the project
  name (the program's name, filled in by the image writer), the compile time and date (fixed text, `00:00:00` and
  `Jan  1 1970`, so a build is reproducible), `ChipSharp` as the IDF version, the SHA-256 of the `.elf`, eFuse block
  revisions 0 to 65535 (both mean "any"), MMU page size 2^16. ESP-IDF's bootloader reads it from the image's first
  segment (`esp_image_format.c`) and refused an image that had program code there ("Image requires efuse blk rev >=
  v176.67"); the ROM ignores it, so both images have it. After the SRAM segment `Name.bin` has two zero-length
  segments at flash-mapped addresses (`0x42...`), because the C5's bootloader asserts that an app has exactly two
  (`unpack_load_app`); `Name.rom.bin` has none, only the program's segments, as esptool's `elf2image` writes them (the
  ROM, whose handling of mapped addresses is not known, never sees them). `EspIdfBootloaderRules` checks every rule of the
  bootloader (header, chip and eFuse revisions, the segments' addresses against the bootloader's own SRAM,
  checksum, SHA-256, the mapped segments); a program that loads past `0x4084bba0` is a build error.
- **The image `esp`** (`src/ChipSharp.Image.Esp`): `chipsharp build -t esp32c5-devkitc` writes `Name.bin`, the ESP
  application image the ROM loads, as esptool's `elf2image` writes it: the 8-byte header (`0xE9`, the segment count,
  SPI flash mode `dio`, the flash size (8 MB, the module's) and frequency (40 MHz) in byte 3, the entry point,
  `chipsharp_reset`); the 16-byte extended header (WP pin `0xEE`, drive strengths 0, **chip id 23**, minimum revision 0,
  maximum 65535, hash appended); each segment (load address, length, bytes, padded to 4); zeros up to byte 15 of a
  16-byte block, the checksum (`0xEF` xor every segment byte); the SHA-256 of all before it. A segment outside
  `0x40800000-0x4085c59f` is a build error. The values are the target's `"esp"` settings; `EspImage.Read` parses and
  verifies an image. `esptool image-info` shows it valid, with its three segments (the two mapped ones empty); it prints
  an "Application information" only for a flash-mapped segment with data, which this image does not have. The memory report reads `SRAM 5.2 KB of 369.4 KB (1.4%) (stack 16 KB reserved)`.
- **Flashing.** `chipsharp flash Name.dll -t esp32c5-devkitc` (or the `Name.rom.bin`) writes `Name.rom.bin` at `0x2000` with
  ChipSharp's own flasher, `esp-rom` ([esp-rom](../tools/esp-rom.md)), which needs no tool; `--flasher esptool` runs
  `esptool --chip esp32c5 -p <port> -b 460800 write-flash 0x2000 Name.rom.bin` instead (`write_flash` for esptool 4:
  `esptool version` says which). esptool is found through `CHIPSHARP_ESPTOOL` (the file or its folder), the PATH (`esptool`,
  `esptool.py`), `D:\Tools\esptool\Scripts`, then Python's module (`py -m esptool`); install it with `py -m pip install esptool`. Plug in either
  USB-C port of the board: the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`, which `chipsharp
  flash` takes first) or the one marked **UART** (the CP2102N bridge, `10C4:EA60`; CH343 `1A86:55D3` and CH340
  `1A86:7523` too); say which with `--port COM6` when both are plugged in. The flasher puts the chip into the ROM's
  download mode itself; if it cannot connect, hold **BOOT**, press and release **RESET**, release **BOOT**, and flash
  again. The chip then runs the program from reset. Flashing at `0x2000` replaces ESP-IDF's bootloader; to keep one,
  write `Name.bin` at `0x10000` of a flash that has the bootloader and the partition table. `chipsharp flash Name.bin`
  is refused before anything is written (the app's flash-mapped segments say which image it is), with an error that names
  `Name.rom.bin`; so is a file that is not an ESP image.
- **Wokwi.** Upload `Name.bin`, not the `.rom.bin` ("Upload Firmware and Start Simulation..."): Wokwi's C5 board always runs it as
  an app at `0x10000` behind ESP-IDF's own bootloader, so a merged whole-flash image gains nothing. The bootloader's log
  (`load:0x408556c0`, `entry 0x4084bba0`) is its own. `chipsim esp32c5 Name.bin --idf-bootloader` runs the app as that
  bootloader leaves the chip (the PLL on and the CPU at 80 MHz, the RTC watchdog running for 9 s, the bootloader's
  registers) after checking the image against the bootloader's rules.
- **The same images on the ESP32 and the ESP32-S3.** The image format and the flasher are shared; what differs is
  data, each chip's `EspChip`: see [The two images and the boot](esp32-esp32s3.md#the-two-images-and-the-boot), which compares the three.
- **The runtime `riscv32`** (`src/ChipSharp.Runtime.Riscv32`), every RV32 chip's: `chipsharp_reset` (gp, the stack,
  interrupts off, mtvec at the trap entry, the chip's first steps, `chipsharp_chip_boot`, then .data, .bss,
  `chipsharp_chip_init` and the program); the trap entry (`.vectors`, 64-byte aligned) and its dispatch by interrupt id
  to `chipsharp_isr_irq<n>`, as many as the chip's `"vectors"` (48); the 64-bit division and memcpy and friends (its
  own: with M, they are all RV32IMAC lacks) and compiler-rt's soft float (the armv6m runtime's files); the failure stop,
  `ebreak`, and the end, `wfi`; the heap's needs (the callee-saved registers and the stack to `__chipsharp_stack_top`)
  for a chip that gets a heap. The runtime `esp32c5` adds the chip's first steps: the RTC watchdog, both timer groups'
  and the super watchdog stopped (ESP-IDF's sequence, with their write keys), mtvec in CLIC mode.
- **Tests.** The image of a known `.elf` byte by byte (headers, chip id, segment table, checksum, SHA-256 worked out
  again), the reader, the SRAM-range error; esptool's command lines (4 and 5), its discovery order, the port by USB
  ids, a flash with a stand-in esptool; the target files, the flags and the linker script; the `.elf` of a program (every loaded segment in SRAM
  below the ROM's data, the trap entry at `0x40800000`, the entry point `chipsharp_reset`; `llvm-objdump` and
  `llvm-readobj` find RV32IMAC code, the start-up's gp, sp and mtvec, no float or Zcmp instruction); every program of
  the corpora without objects compiles and links for the board, each with objects is refused for the heap; the C5's
  headers compile with clang. The conformance suite has the chip's slot (`Esp32c5ChipSimulator`, which runs the image
  in chipsim). The whole language runs on it: all 159 programs of the backend conformance suite, heap and `double`
  included, print what .NET prints (`unalignedAccess` stays false: code that is right on a core that traps is right on
  one that splits the access, and the manual is not read here to say which the C5 is).
- **The simulator** (`chipsim esp32c5 program.elf`, in `src/ChipSharp.Simulators`: `RiscV` and `Esp32c5`) runs an ELF
  file or an ESP image as the ROM leaves the chip. The core: RV32IMAC, Zicsr, Zifencei, Zcb, Zcmp and Zcmt (Zcmp per
  its spec, not the C5's faulty one; no Xhwlp), machine and user mode, the CLIC's traps (mtvec in CLIC mode, the
  vector table at mtvt, mcause's previous level, mintstatus, mintthresh, mnxti), 1 cycle an instruction and the TRM's
  extras (a taken branch 1, jalr 2, mul 1, a division 1-18 by its quotient, a peripheral access 3). The chip, from the
  TRM, ESP-IDF's headers and the SVD (`Esp32c5Map`): HP and LP SRAM, the CLIC and CLINT, the interrupt matrix (a
  source's map register holds the CLIC id, 16 + the line), GPIO and IO MUX (outputs, the pads' pull-ups and pull-downs, open drain, edge and
  level interrupts on `--input GPIO9=low@5ms`), SYSTIMER (16 MHz, three alarms), UART0 (FIFOs, the baud from PCR and
  CLKDIV, its interrupts; `--send`), the USB Serial/JTAG port (`USB: ...` lines, `--send USB=...`; its host is a
  CDC-ACM driver, which passes a full 64-byte packet on only when a shorter one, or a zero-length one, ends the
  transfer), MWDT0/1, the RTC
  watchdog and the super watchdog (the ROM leaves MWDT0's and RWDT's flash boot protection and the super watchdog on:
  each stops the run unless the program turns it off or feeds it), PCR's clocks (XTAL 48 MHz after reset, the PLL's
  160 and 240 MHz at `BUS_CLOCK_UPDATE`, `CPU clock 240 MHz`; the PLL running as the ROM leaves it, and powered down
  and up through `PMU_IMM_HP_CK_POWER`, which stops and starts the USB port too), and a few ROM functions in C# (`ets_printf`,
  `ets_delay_us`, ...; another ROM call stops the run). It stops as a failure at `ebreak`, an exception without a trap
  handler or a watchdog's reset; it has finished at `wfi` with interrupts off (or with none that can come). About 70
  million instructions a second. Its tests run every instruction form clang assembles, every compressed one against
  its expansion, 2,688 results of C's arithmetic, and C programs for each peripheral.

- **I2C, SPI, ADC and PWM**, the same `ChipSharp.Hardware` API and contract functions as on the other chips,
  all clocked from the crystal (read at run time, 48 MHz on the devkit) and reaching any pin through the GPIO matrix
  (the Espressif layer's `espressif_i2c.c`, `espressif_spi.c` and `espressif_pwm.c`, shared with the ESP32-S3, and the
  C5's own `esp32c5_adc.c`; they poll, no interrupt id is used):
  - **I2C**: bus 0, the one HP controller (`I2C0`), as a controller, 200 Hz to 1 MHz (the divider of ESP-IDF's
    `i2c_ll_master_cal_bus_clk`, so 100 and 400 kHz are exact), SDA and SCL any of the board's pins, open-drain with
    their pull-ups on, up to 32 bytes a command list (longer transfers are several lists joined by END), a refused
    address or byte or a held clock gives `false` after the controller is reset and a STOP sent.
  - **SPI**: bus 0, GP-SPI2, modes 0-3, 46875 Hz to 26 MHz (the highest at or below the one asked for), SCK, TX and RX
    (or -1) any of the board's pins, 64 bytes a transaction.
  - **ADC**: ADC1 one-shot on GPIO1-GPIO6 (12 bits, 0 to 4095, 12 dB attenuation, uncalibrated), and
    `Adc.Temperature` from the chip's sensor; the board leaves GPIO1-GPIO6 (GPIO2 and GPIO3 are strapping pins).
    `Adc.Reference` is the TRM's nominal scale (46.5.6: V = Vref / k * reading / 4095, Vref 1.1 V by design, k 25% at
    12 dB), so 4095 is 4.4 V and the pins' 3.3 V reads about 3071; `Adc.Volts` uses it.
  - **PWM**: the LEDC's 6 channels on up to 4 frequencies (1 Hz to 1 MHz, the finest duty resolution that fits), on any
    pin the board leaves; `Pwm.Duty`, `Pwm.PulseMicroseconds`, `Pwm.Stop` gives the pin back as an input.
  - **Bit streams** (`Bitstream`, `Ws2812Pin`): the RMT's 2 TX channels, 2 pins at once, on any pin the board leaves,
    the RGB LED's GPIO 27 among them; 20.8 ns ticks of the 48 MHz crystal, each part longer than 250 ns
    ([Bit streams](../hardware/bitstream.md#the-esp32-s3-c3-c5-and-c6)). Not yet tried on a real board: chipsim's RMT
    model runs it.
  `chipsim esp32c5` models them with the shared devices: `--i2c 0:0x27=lcd1602`, `--spi 0=74hc595@GPIO23`,
  `--adc GPIO5=1.65V@10ms`, and a PWM output is measured on its pin (`GPIO4 PWM 1000.00 Hz, duty 25.00% ...`); the
  conformance suite's I2C, SPI, ADC and PWM cases run on `esp32c5-devkitc` (SDA GPIO4, SCL GPIO5; SCK GPIO0, MOSI GPIO1,
  MISO GPIO24; ADC GPIO3; PWM GPIO7), and `Lcd`, `Ds1307` and `SevenSegment` run unchanged. `chipsharp check` refuses
  a constant frequency outside these ranges (PWM 1 to 1,000,000 Hz, I2C 200 to 1,000,000, SPI 46,875 to 26,000,000).

## The ESP32-C5 Mini (`esp32c5-mini`)

`esp32c5-mini` is the small "ESP32-C5 Mini" board: NiceMCU's design, sold by MakerGO and other shops as "Mini ESP32-C5
Development Board". It is not Espressif's ESP32-C5-MINI-1 module, nor Waveshare's ESP32-C5-MINI-KIT. The chip and the
runtime are the DevKitC's; the board file (`targets/board/esp32c5-mini.json`) comes from the board's schematic and
pinout, as [CNX Software](https://www.cnx-software.com/2026/04/28/esp32-c5-mini-usb-c-board-offers-dual-band-wifi-6-and-up-to-14x-gpio-pins-for-iot-projects/)
and the [ICBbuy wiki](https://wiki.icbbuy.com/doku.php?id=developmentboard:esp32-c5mini) publish them. **Not yet tried
on a real board.**

| | ESP32-C5-DevKitC-1 (`esp32c5-devkitc`) | ESP32-C5 Mini (`esp32c5-mini`) |
|---|---|---|
| The chip | In an ESP32-C5-WROOM-1 module (N8R8: 8 MB of flash, 8 MB of PSRAM) | An ESP32-C5HF4 on the board: 4 MB of flash in the chip, no PSRAM |
| USB | Two USB-C ports: **USB** (the chip's USB Serial/JTAG) and **UART** (a CP2102N on UART0) | One USB-C port: the chip's USB Serial/JTAG (`303A:1001`), the console and the way to flash; no driver |
| The LED | An RGB LED (a WS2812) on GPIO 27 | A red LED on GPIO 23, lit when the pin is **low**; a power LED |
| Buttons | BOOT (GPIO 28) and RESET | BOOT (GPIO 28, with 10K to 3V3) and RST |
| Pins a program has | GPIO 0-12 and 23-28 | GPIO 0-12 and 15 (the headers), 23 (the LED) and 28 (BOOT) |
| The image's flash size | 8 MB | 4 MB |

- **The headers.** Two rows of 9: `IO0`-`IO4`, `RST`, `3v3`, `GND`, `vin` (5 V) on one side; `IO5`-`IO10`, `RX`
  (GPIO 12), `TX` (GPIO 11) and `IO15` on the other. The seller's pinout picture labels TX "IO14": it is GPIO 11
  (U0TXD), as the schematic and the wiki's table say. GPIO 14 is USB's D+.
- **The pins.** `chipsharp check -t esp32c5-mini` refuses GPIO 13 and 14 (USB), 16-22 (not connected in the C5HF4,
  whose flash is inside) and 24-27 (not brought out). GPIO 15 is a plain pin: it is a PSRAM's chip select only on a
  module with PSRAM. The strapping pins are the DevKitC's: GPIO 2, 3 and 7 on the headers, and BOOT's GPIO 28; `chipsharp
  check` warns of a use of each, but BOOT read (the board file's `"pinWarnings"`). GPIO 11
  and 12 are UART0's, free when no adapter is on them: `Uart.Open(0, 11, 12, baud)`.
- **The LED.** It is wired from 3V3 to GPIO 23: `Pin.Write(23, false)` lights it, `true` puts it out. `Pin.Toggle`
  blinks it either way.
- **Flashing.** `chipsharp flash Name.dll -t esp32c5-mini` writes `Name.rom.bin` at `0x2000` through the USB-C port,
  with ChipSharp's own flasher. If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and
  flash again. The messages
  name the Mini's own buttons and its one USB-C port, and only the chip's USB Serial/JTAG is taken as the board's port
  (a USB-to-UART bridge is another board's).
- **The examples.** The ESP32-C5 examples below build for `-t esp32c5-mini` as they are, and run in chipsim as on the
  DevKitC. In `esp32c5-lcd-traffic-light` the heartbeat on GPIO 23 is the Mini's own LED (lit when low). To blink the
  Mini's own LED, with nothing to wire, flash `esp32c5mini-blink` (or set `Led` to 23 in `esp32c5-blink`). Each
  example that runs on the Mini as it is has a section "On the ESP32-C5 Mini" in its README, with its build line
  and the Mini's header pins: all but `esp32c5-classes` and `esp32c5-lcd-traffic-light`. `esp32c5-classes` has lane 2's green on
  GPIO 24, which the Mini does not bring out: on a real Mini, change it to 15. (`check` does not refuse it, because
  that pin comes from a list, not a constant.)

## A program that uses Wi-Fi: the ESP-IDF build

On `esp32c5-devkitc` and `esp32c5-mini`, a program that calls `ChipSharp.Hardware.Wifi` or `Net` is built as an ESP-IDF app (Wi-Fi wave 2, piece
D2): [the ESP-IDF build](esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5) says how and what the program has
there. Every other program is the freestanding build on this page, byte for byte as before. The chip file's `"espIdf"`
block (`targets/chip/esp32c5.json`) has the ESP32-C5's values, and the runtime is `espidf-riscv`; ESP-IDF's
GCC for RISC-V comes with `chipsharp setup -t esp32c5-devkitc --with-wifi`.

```
> chipsharp build Esp32c5Wifi.dll -t esp32c5-devkitc
esp32c5-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
```

The CPU runs at 160 MHz there (not ESP-IDF's default 240 MHz: [why](esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5)),
the program's task on the HP core beside Wi-Fi; ESP-IDF's bootloader is at `0x2000`, where the C5's ROM looks; the
console is ESP-IDF's (UART0 and the USB Serial/JTAG port); the serial port, I2C, SPI, PWM, the ADC with the temperature
sensor, the bit streams, Storage and ConsolePort are the freestanding build's, with its pins, limits and messages. Not
there: `Uart`'s line control and `Can`, which `chipsharp check` refuses in a Wifi program. The radio joins 2.4 and 5 GHz
networks (Wi-Fi 6). The example: [esp32c5-wifi](../../examples/esp32c5-wifi/README.md), the first real join's checklist;
proven in QEMU, not yet on a board.

## Examples for the ESP32-C5

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32c5-devkitc` in their folders, or flashed with
`chipsharp flash ... -t esp32c5-devkitc` (through the USB-C port marked **USB** or **UART**, BOOT and RESET if it
cannot connect); each has a README with its wiring and a `chipsim esp32c5` command. They use the portable API alone
(`Pin`, `Timing`, `[Interrupt]`, `Console`), so the same C# builds for the Pico by changing the pin numbers and `-t`, on
pins the board leaves a program (the board's own LED is a WS2812, not a pin to switch; the LCD traffic light also uses pins 0, 1, 2, 3, 11 and 12 for its 7-segment display, as its README explains).

| Example | What it does | Image, SRAM |
|---|---|---|
| `esp32c5-blink` | Blinks an external LED on GPIO 4 with a delay loop | 2.1 KB, 2.3 KB |
| `esp32c5-button` | A button between GPIO 5 and GND (`Pull.Up`) toggles the LED on GPIO 4 through the pin event | 2.0 KB, 2.3 KB |
| `esp32c5-serial` | A command prompt on the USB console (`on`, `off`, `blink 200`, `status`) with `Console.ReadLine` and a `Dictionary<string, Action<string>>` | 21.6 KB, 22.9 KB + heap |
| `esp32c5-timer-blink` | Blinks the LED from the timer event while `Main` prints the uptime from a `Stopwatch` and `DateTime.Now` | 13.3 KB, 13.7 KB + heap |
| `esp32c5-classes` | A two-lane traffic light (6 LEDs, a button on GPIO 9 that cuts a green): `readonly record struct Lane`, a `Signal` class, an iterator over the steps, `List<Lane>`, status lines on the console | 14.0 KB, 15.3 KB + heap |
| `esp32c5-lcd-traffic-light` | The `PicoTrafficLightLcd` traffic light as it is (only pins and the I2C bus differ): `List<Lane>`, `record struct`s, an iterator, a 16x2 LCD (I2C 0x27), a 7-segment turn countdown, a heartbeat on the timer event and a button on the pin event; same console and LCD text as on the Pico | 20.8 KB, 22.2 KB + heap |
| `esp32c5-servo` | A servo on GPIO 6 sweeping 0 to 180 degrees with `Pwm.PulseMicroseconds` at 50 Hz | 7.3 KB, 7.6 KB |
| `esp32c5-lcd-clock` | A DS1307 and a 16x2 LCD on I2C bus 0 (SDA 4, SCL 5) show the date and the time, with `DateTime` | 25.2 KB, 25.6 KB + heap |
| `esp32c5-adc-pwm` | A potentiometer on GPIO 1 (ADC1) sets an LED's brightness on GPIO 4 (PWM at 1 kHz); each 0.1 V on the console | 13.6 KB, 13.9 KB |
| `esp32c5-spi-shift-register` | A 74HC595 on SPI (SCK 8, data 9, latch 10) counts 0-9 on a 7-segment digit | 5.7 KB, 6.0 KB |
| `esp32c5-storage` | A boot count kept in the flash with `Settings`, printed every 2 s | 10.2 KB, 10.7 KB |
| `esp32c5mini-blink` | The ESP32-C5 Mini's own red LED (GPIO 23, lit when low) every half second: `-t esp32c5-mini` | 2.1 KB, 2.3 KB |

Wokwi has a part for the board (`board-esp32-c5-devkitc-1`, beta), so each example has a `diagram.json`, wired directly;
their circuits have not been tried in Wokwi (upload the example's `.bin`, see the Wokwi line of the ESP32-C5 chapter).

## The ESP32-C5 limits

What the ESP32-C5 does not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| Wi-Fi 6, Bluetooth LE, Thread and Zigbee | Wi-Fi and `Net` through ESP-IDF, whose drivers run the radio ([above](#a-program-that-uses-wi-fi-the-esp-idf-build)), not yet tried on a real board; Bluetooth LE through ESP-IDF's NimBLE (step 8: [Bluetooth LE](../hardware/ble.md#the-esp32-c3-c6-and-c5-step-8)), built, not yet tried on a real board; Thread and Zigbee not yet |
| The CPU's speed | 48 MHz (the crystal, as the ROM leaves it; 80 MHz behind ESP-IDF's bootloader, which leaves the CPU there): the runtime does not change the clock. 160 or 240 MHz need ESP-IDF's `pmu_init` first (the PMU's states, the regulators' voltages from the eFuses), which ChipSharp does not do; the build refuses `"clockHz": 160000000` until that is tried on a board, and any other value but 48000000. A program that uses Wi-Fi runs at 160 MHz, ESP-IDF's start-up having done that ([above](#a-program-that-uses-wi-fi-the-esp-idf-build)) |
| The RGB LED (a WS2812 on GPIO 27) | Through `Ws2812Pin` on the RMT (a bit stream), not yet tried on a real board: it is not a pin to switch, and the examples use an external LED on GPIO 4. GPIO 27 is a strapping pin too: `chipsharp check` warns of any use of it but a bit stream (the board file's `"pinWarnings"`) |
| The 8 MB of PSRAM | Unused: the heap lives in the SRAM |
| Flash execute-in-place | A program too big for the SRAM (369.4 KB usable; the largest image is 353.4 KB without a heap, 129.4 KB with the 224 KB heap) runs its own code from the flash and keeps its constants there (one 32 MB window from `0x42000020`, read through the cache, within the board's 4 or 8 MB of flash); the runtime stays in the SRAM ([Memory](../language/memory.md)). Espressif's QEMU has no C5: its images are checked by their layout and ESP-IDF's bootloader's rules only |
| The LP core and deep sleep | Not used |
| The ADC | Uncalibrated: neither of ESP-IDF's calibrations is done (the SAR's offset code from the eFuses, written through the analog I2C; the line and curve fitting of readings against eFuse values, `adc_cali_curve_fitting.c`), which together give +-15 mV over 0 to 3.3 V (datasheet Table 5-6). Readings are on the TRM's nominal scale (4095 is 4.4 V at 12 dB, `Adc.Reference`), and a chip's reference is 1000 to 1200 mV where the design's is 1100 (ESP-IDF's ADC calibration guide for the C5): `Adc.Volts` can be up to about 9% off, plus an offset at 0 V that no source gives. The temperature sensor's accuracy (`Adc.Temperature`) is the sensor's own, uncalibrated |
| `Console.ReadLine` | Does not echo what is typed: turn on the terminal's local echo |
| `PulseCounter` | Not yet: the C5 has a PCNT (4 units, up to 24 MHz at its 48 MHz APB, step thresholds, a clear input from a pin), its registers laid out unlike the S3's and the C6's; `chipsharp check` refuses it |
| `float` and `double` | In software, bit for bit like .NET, and slower than on a chip with an FPU |
| Pins | GPIO 13-22 are not available (USB and the module's flash and PSRAM); the strapping pins are read at reset (see above); UART0 only on GPIO 11 and 12 |
| Frequencies | PWM 1 Hz to 1 MHz (6 outputs on up to 4 different frequencies), I2C 200 Hz to 1 MHz, SPI 46,875 Hz to 26 MHz, UART0 100 to 3,000,000 baud. A constant outside is refused by `check`; one that only the running program knows stops it with a message |
| Memory | A program that does not fit the SRAM stops the build, saying how much it needs, and, when its code is most of what it needs, naming its three biggest functions (from ld.lld's map), as the SDCC chips' message does |
| Storage | The SPI flash after the program's image (at 0x2000, or at 0x10000 behind ESP-IDF's bootloader), from its first free 4 KB sector to the end of the flash: 4 MB (the Mini) or 8 MB (the DevKitC-1) less the image. Erased 4 KB, written a byte at a time, through the ROM's flash functions; the code and the interrupts run on meanwhile ([Storage](../hardware/storage.md)) |
| The USB console's PHY clock | The USB Serial/JTAG PHY runs on a 48 MHz clock from the BBPLL, and stops when the PLL does (TRM v1.1, 37.2 and 37.5; ESP-IDF's `USB_SERIAL_JTAG_LL_PHY_DEPENDS_ON_BBPLL` for the C5). From the sources: the ROM prints its boot messages on that port by default (TRM 10.2.4), so the PLL runs while it boots, and the TRM has the port work after boot-up with no setup; behind ESP-IDF's bootloader the CPU itself runs on the PLL. The runtime never powers the PLL down (ESP-IDF keeps it on for the port: `rtc_clk_bbpll_add_consumer`). Not from the sources, so for a board to show: that the ROM leaves the PLL running when it jumps to `Name.rom.bin` (an eFuse can turn its USB messages off). If the USB port stays silent after a ROM-direct flash, write `Name.bin` at `0x10000` behind ESP-IDF's bootloader instead, which runs the CPU on the PLL |
| The ESP32-C5 Mini | Its board file is from the seller's schematic and pinout only: nothing of it has run on a real board |
| **Not yet tried on a real board** | The start-up on silicon (the ROM loading the image, the watchdog stops, the CLIC), the USB console after a ROM-direct boot (see the USB PHY row), flashing (tested against a stand-in esptool; `write-flash` never run), the ADC's power-up (the modem front end and PWDET registers, as ESP-IDF's sources say), the I2C recovery after a NACK, and the Wokwi diagrams |
