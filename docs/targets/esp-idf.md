# A program that uses Wi-Fi: the ESP-IDF build

On the ESP32-S3 boards (`esp32s3-devkitc`, `esp32s3-n16r8`), the ESP32's (`esp32-devkitc`, `esp32-cam`) and the RISC-V
chips' (`esp32c3-supermini`, `esp32c6-supermini`, `esp32c5-devkitc`, `esp32c5-mini`: [below](#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5)), a program
that calls `ChipSharp.Hardware.Wifi` (or `Net`, the network's sockets: [below](#the-networks-sockets-net); or
`WifiAccessPoint` or `EspNow`: [below](#the-access-point-and-esp-now)) is built as an **ESP-IDF app**: Espressif's own framework runs the chip, its Wi-Fi driver joins the network, and the program runs in
one of its tasks. Every other program is built as before, the freestanding build that owns the whole chip. Nothing in the
program or the command changes: `chipsharp build` looks at what the program calls and picks the build itself (the owner's
decision of 2026-11-29: no board of its own for Wi-Fi), and says which:

```
> chipsharp build WifiProto.dll -t esp32s3-devkitc
...\WifiProto.bin
...\WifiProto.bootloader.bin
...\WifiProto.partitions.bin
...\WifiProto.merged.bin
esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
ESP-IDF app 770.3 KB of its 1536 KB partition (50.1%): code 565.4 KB and constants 105.9 KB in flash, internal RAM 196.7 KB of 349.8 KB (56.2%) (the managed heap's 64 KB and the program's stack of 16 KB in it)
```

A program without Wifi on the same board says `esp32s3-devkitc: the freestanding build, as the program uses no ESP-IDF
feature (the CPU at 40 MHz)` and is built byte for byte as before.

> [!NOTE]
> Wave 1 (December 2026), done: the build, its images, the flash of three files, `chipsharp setup --with-wifi`, the
> runtime under ESP-IDF (the console, the clock, the events, the heap, try/catch, failures), the Wi-Fi glue and
> `chipsharp check` for Wifi on the S3 boards, all proven in QEMU. The first join on a real board is the owner's step (wave 3).
> Wave 2's E1: the serial ports, I2C and SPI in a Wi-Fi program on the S3 (below). Wave 2's E2a: PWM, the ADC and the
> ESP32's DAC in a Wi-Fi program on both chips (below). Wave 2's D1, done: the classic ESP32
> ([The classic ESP32](#the-classic-esp32-esp32-devkitc-esp32-cam) below). Wave 2's E2b: the serial ports (with
> `Uart.Close` and `Uart.DetectBaud`), I2C and SPI on the ESP32 too, and the pulse counters and bit streams (`Ws2812Pin`)
> on both chips ([below](#pulse-counters-and-bit-streams-in-a-wi-fi-program)). Wave 2's E3: Storage (with `Settings`
> and `StorageBlocks`) on a partition of its own, `ConsolePort`, and the heap in the PSRAM of the N16R8 and the
> ESP32-CAM ([below](#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program)). Wave 2's D2: the RISC-V
> chips, the ESP32-C3, C6 and C5, with Wifi, Net, the peripherals, Storage and ConsolePort, proven in QEMU
> ([below](#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5)). Bluetooth LE step 7, done: a program that uses `Ble` or `BleSerial` is built the same way, through
> ESP-IDF's NimBLE host, alone or beside Wi-Fi ([below](#bluetooth-le-in-the-esp-idf-build)); step 8, done: on the
> ESP32-C3, C6 and C5 too, built, not run (QEMU has no Bluetooth).

## What it needs

ESP-IDF v6.1.1 and its tools, about 0.8 GB to download and 2.4 GB on disk, installed by:

```powershell
chipsharp setup -t esp32s3-devkitc --with-wifi
chipsharp setup -t esp32s3-devkitc --with-wifi --check
```

| Tool | What for | Download |
|---|---|---|
| `esp-idf` | ESP-IDF v6.1.1 itself, with its submodules | 312.7 MB |
| `xtensa-esp-elf` | Espressif's GCC 15.2: ESP-IDF's compiler and linker (the S3's and the ESP32's) | 389.4 MB |
| `riscv32-esp-elf` | The same GCC for the RISC-V chips, the C3's, C6's and C5's, in place of `xtensa-esp-elf` (3.1 GB unpacked) | 919.3 MB (375.7 MB on Linux) |
| `cmake` | ESP-IDF's build system, CMake 4.0.3 | 45.5 MB |
| `ninja` | What runs its steps, Ninja 1.12.1 | 268 KB |
| `esp-idf-python` | A portable Python 3.12 and the 12 packages ESP-IDF's build imports | 21.4 MB + 2.4 MB |

Plain `chipsharp setup -t esp32s3-devkitc` stays as it was (esp-clang and esptool): it adds one line saying what
`--with-wifi` would add. The esptool `chipsharp flash` uses is also what ESP-IDF's build runs, so it is needed too.
Nothing is installed by an installer, no PATH is changed, and ESP-IDF's own `install.ps1` and `export.ps1` are never run:
ChipSharp sets ESP-IDF's environment for its own processes only. Where the downloads come from and how each was checked:
[The tools chipsharp setup installs](../tools/setup-tools.md).

An ESP-IDF already on the PC is used as it is when it is v6.1.1, found in this order:

| What | Where ChipSharp looks |
|---|---|
| ESP-IDF | `CHIPSHARP_ESP_IDF` (its folder), the chip file's `"espIdf.idf.folder"` (`D:\Tools\esp-idf\esp-idf-v6.1.1`), the tools folder |
| Espressif's Zigbee stack, for a program that uses `Zigbee` alone | `CHIPSHARP_ESP_ZIGBEE` (its folder), the tools folder |
| GCC, CMake, Ninja | An ESP-IDF tools folder in IDF_TOOLS_PATH's layout (`tools\<name>\<version>\...`, the versions ESP-IDF's `tools/tools.json` recommends): `CHIPSHARP_ESP_IDF_TOOLS`, else the `tools` folder beside ESP-IDF's; then the tools folder |
| Python | That tools folder's `python_env\idf6.1_py*_env` (what ESP-IDF's installer makes), then the tools folder's `esp-idf-python` |

Another version of ESP-IDF is refused, saying which it found and which ChipSharp is built with (the chip file's
`"espIdf.version"`).

## What the build does

1. **esp-clang compiles** the program and the runtime's portable files (strings, the heap and its collector, the
   console's text, the failures' messages) exactly as a freestanding build does, with `-DCHIPSHARP_ESP_IDF`. Nothing is
   linked yet.
2. **An ESP-IDF project is written** around the objects: `components\chipsharp` with the objects and the runtime's
   glue (the program's FreeRTOS task, its stack and heap, the console, the Wi-Fi contract), `main.c` that starts the task,
   `sdkconfig.defaults` and `partitions.csv`.
3. **ESP-IDF builds it**: CMake configures it once, as `idf.py` would, then Ninja compiles ESP-IDF and links everything
   with GCC. A second program with the same configuration is only linked again: 2.9 s measured, the first build of a
   configuration 60 s (QEMU's network) to 103 s (the chip's radio) on the owner's PC. The component's `CMakeLists.txt`
   is the same for every program of a configuration: the objects are listed for the linker in
   `objects\objects.rsp` (read with `-Wl,@`, where the component's libraries are on the link line), and the link
   depends on `objects\objects.stamp`, their hash. So a program with other runtime files (one that makes objects after
   one that makes none, which leaves `chipsharp_heap.c` out) is only linked again too: 10-26 s measured for such
   switches on a busy PC, where CMake configured the folder again for each before, 26-55 s.
4. **The images** are written into `chipsharp-output\<board>`.

The projects are kept in `%LOCALAPPDATA%\ChipSharp\idf\<key>` (or `CHIPSHARP_ESP_IDF_BUILDS`), one folder of about
120 MB for each configuration (ESP-IDF's version and tools, the chip, the network, `sdkconfig.defaults`, the partition
table), shared by every program built with it; builds of one configuration take turns, others run at once. Deleting the
folder is always safe. `--no-cache` builds ESP-IDF whole in the build's own folder instead (about a minute).

What `sdkconfig.defaults` sets besides the runtime's and the Wi-Fi glue's lines (the names checked in ESP-IDF v6.1.1's
Kconfig files):

| Setting | Why |
|---|---|
| `CONFIG_IDF_TARGET`, `CONFIG_ESPTOOLPY_FLASHSIZE_8MB` | The chip and the board's flash (the chip file's `"espIdf.target"`, the board's `"esp.flashSize"`) |
| `CONFIG_PARTITION_TABLE_CUSTOM` at `0x8000` | ChipSharp's partition table (below) |
| `CONFIG_ESP_DEFAULT_CPU_FREQ_MHZ_160` | The CPU at 160 MHz, ESP-IDF's default (the freestanding build runs at the crystal's 40 MHz) |
| `CONFIG_LOG_DEFAULT_LEVEL_WARN`, `CONFIG_BOOTLOADER_LOG_LEVEL_WARN` | ESP-IDF's own log shows warnings and errors only: the console is the program's |
| `CONFIG_ESP_SYSTEM_PANIC_PRINT_HALT` | A failure stops the program, as in the freestanding build, instead of restarting the chip |
| `CONFIG_MBEDTLS_CERTIFICATE_BUNDLE=n` | No bundle of root certificates: they are for TLS, which ChipSharp has no API for yet, and ESP-IDF makes it with a Python package (`cryptography`) the build would otherwise need |

## The images and the flash

| File | Flash offset (S3) | Flash offset (ESP32) | Flash offset (C3, C6; C5) | What it is |
|---|---|---|---|---|
| `Name.bin` | `0x10000` | `0x10000` | `0x10000` | The app |
| `Name.bootloader.bin` | `0x0` | `0x1000` | `0x0`; `0x2000` | ESP-IDF's second-stage bootloader, where the chip's ROM looks |
| `Name.partitions.bin` | `0x8000` | `0x8000` | `0x8000` | The partition table |
| `Name.merged.bin` | `0x0` | `0x0` | `0x0` | The three in one image, `0xFF` between them (and before the ESP32's and the C5's bootloader), for QEMU and Wokwi |

With the intermediates kept (`--keep`), `Name.idf-build.log` beside them is ESP-IDF's log of that build (CMake's and
Ninja's output), to read when a build takes long; a failed build shows the log's last lines itself.

`chipsharp flash WifiProto.dll -t esp32s3-devkitc` (or `chipsharp flash WifiProto.bin -t esp32s3-devkitc`) writes the
three at the chip file's offsets, with ChipSharp's own client of the ROM loader ([esp-rom](../tools/esp-rom.md)), as this
esptool command does (`--flasher esptool` runs it):

```
esptool --chip esp32s3 -p COM6 -b 460800 write-flash 0x0 WifiProto.bootloader.bin 0x8000 WifiProto.partitions.bin 0x10000 WifiProto.bin
```

An app without its bootloader and partition table beside it is refused, saying which file is missing. The partition
table is nvs (24 KB at `0x9000`) and phy_init (4 KB at `0xF000`), as ESP-IDF's own single-app table, the app at
`0x10000` in **1.5 MB** (ESP-IDF's own size for a big app; Wi-Fi with Bluetooth LE measured 1,043,525 bytes, past
ESP-IDF's default 1 MB app partition), and Storage's partition `storage` from `0x190000` to the end of the flash, since
Wi-Fi wave 2's E3 ([below](#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program)). Before E3 the app had
the rest of the flash. A flash too small for both would keep that: the app the rest, no `storage`.

**An app bigger than its partition** stops the build with a plain message in place of ESP-IDF's log, from ESP-IDF's own
size check (`check_sizes.py`): the sizes, the target, what of ESP-IDF's the program uses that takes room (only what it
uses), and the log's path:

```
The program's ESP-IDF app is 1617.1 KB, 81.1 KB more than its 1536.0 KB partition on 'wt32-eth01'. Most of it is what the program uses of ESP-IDF: Wi-Fi's driver and its WPA supplicant (Wifi), Bluetooth LE's NimBLE and its controller (Ble, BleSerial), the Ethernet MAC's and PHY's drivers (Ethernet) and lwIP, the TCP/IP stack (Net). Leave out what the program does not need, or make its own code and constants smaller. ESP-IDF's size check: "app partition is too small for binary chipsharp.bin size 0x194440". The whole log: '...\build\chipsharp-build.log'.
```

**The same program built on Windows and on Linux** gives the same app but for 65 bytes. Every section the chip loads
(its code, constants and data) is byte for byte the same; what differs is the ELF's debug information, which the chip
never loads: Espressif's prebuilt C and C++ libraries name their include folders a little differently in it in the
Linux and the Windows package of the same toolchain (xtensa-esp-elf 15.2.0_20251204: one folder named otherwise, and one
more on Linux). ESP-IDF writes the SHA-256 of the whole ELF into the app's description (`app_elf_sha256`, 32 bytes), and
the image's checksum (1 byte) and its own SHA-256 at the end (32 bytes) follow from it. The images of a program without
Wi-Fi, which ChipSharp builds itself, are the same on both. ChipSharp keeps the ELF's debug information, which is worth
more for a debugger than a matching hash.

## Serial ports, I2C and SPI in a Wi-Fi program

Since Wi-Fi wave 2's piece E1, a program that uses `Wifi` on an S3 board has `Uart` (UART0 to UART2, and the uart event
of `[Interrupt(Event.Uart)]`), `I2c` (buses 0 and 1) and `Spi` (buses 0 and 1) as the freestanding build has them: the
same pins (UART0 on GPIO 43 and 44, shared with the console; UART1, UART2 and the buses on any of the board's pins,
through the GPIO matrix), the same speeds from the 40 MHz crystal (100 to 2,500,000 baud; I2C 200 Hz to 1 MHz; SPI
39,063 Hz to 20 MHz), the same mistakes refused by `chipsharp check`, and on the chip the same failures in the same
words. `Uart.Close` and `Uart.DetectBaud` stay refused, as in the S3's freestanding build. The ESP32 has them all since
piece E2b ([On the ESP32](#on-the-esp32) below), and both chips the pulse counters and bit streams
([below](#pulse-counters-and-bit-streams-in-a-wi-fi-program)); PWM, the ADC and the DAC came with E2a
([below](#pwm-the-adc-and-the-dac-in-a-wi-fi-program)); storage comes in E's next steps.

How: the freestanding build's own register code (`src/ChipSharp.Runtime.EspIdf/espidf_uart.c`, `espidf_i2c.c`,
`espidf_spi.c`), on ESP-IDF's LL headers and register structures rather than ESP-IDF's drivers, because a program's
`[Interrupt]` method may call `Uart`, `I2c` and `Spi` (and so may code inside `Interrupts.Off`), while ESP-IDF's
drivers wait for FreeRTOS's semaphores on every transfer (`uart_write_bytes`, `i2c_master_transmit`,
`spi_device_transmit`), which neither may do; ESP-IDF's UART driver also keeps the port's interrupt for itself, with no
way to run the uart event, and the drivers take their state from ESP-IDF's heap. What ESP-IDF owns stays its own:

- the clock and reset bits of the three, which share registers with ESP-IDF's drivers on core 0, change only under
  ESP-IDF's lock (`PERIPH_RCC_ATOMIC`);
- each interrupt (a port's receive interrupt, and the software interrupt that runs the uart event at `Uart.Watch` for
  bytes already waiting) is ESP-IDF's `esp_intr_alloc`, called from the program's task and so on core 1, the program's
  core, as the timer and pin events' are; its handler runs the program's method on the program's stack;
- I2C and SPI poll their controllers (no interrupt), with time limits: an I2C transfer is `false` within its bus's time
  when nothing answers or a device holds the clock, and an SPI transfer is given up after twice its bits' time and a
  millisecond (on the chip a transfer always ends; Espressif's QEMU has no GP-SPI2 or GP-SPI3 on its S3).

`Uart.Open(0, 43, 44, baud)` takes UART0 from the console as on the freestanding S3: the console writes at the program's
speed, and `Console.Read` reads the port's buffer.

**The build.** The three files are in every Wi-Fi program of an S3 board, used or not, and the generated component
requires `esp_hal_i2c` and `esp_hal_gpspi` (the LL headers' components) in every one: ESP-IDF's link drops what the
program does not call (`-Wl,--gc-sections`), so a program without them links none of their code, and programs with and
without them share one configured ESP-IDF build. Measured on the owner's PC with the chip's radio (the `wifi` network,
2026-12-20): a switch between a program with the three and one without only links again, 6-7 s, where a REQUIRES that
followed the program would make CMake configure again at each switch, 34-56 s; a program without them is the same app
either way, 778,064 bytes, byte for byte but for what ESP-IDF writes of the ELF itself (its SHA-256 in the app's
description, and the image's own digest); and the three take 9,664 bytes (9.4 KB): 787,728 bytes with `Uart`, `I2c` and
`Spi` against 778,064 without, within the wave's 850 KB.

**Proven in QEMU** (the esp32s3 machine, `tests/ChipSharp.Tests/EspIdf/EspIdfPeripheralsE1Tests.cs`): UART1 and UART2
both ways on QEMU's serial ports, the uart event for bytes that waited, their pins in the GPIO matrix and their
interrupts in core 1's interrupt matrix only; UART0 shared with the console; I2C's pins, and a transfer that is `false`
and never hangs (QEMU's S3 has no I2C controller); SPI's pins; 16 mistakes (a port, bus, pin, speed, clock, mode or
address the S3 does not have, a port or bus not open, a transfer's lengths that differ) stopping the program with the
freestanding build's message, word for word. **On a board only** (the owner's checklist): the real speeds and timing on
the wire, a real I2C device and a real SPI device, an I2C device that holds the clock, SPI at 20 MHz, UART1 and UART2 at
2,500,000 baud, and all three while Wi-Fi is joined and moving data.

### On the ESP32

Since piece E2b, a program that uses `Wifi` on `esp32-devkitc` or `esp32-cam` has them too, as the ESP32's freestanding
build has them (its `esp32_uart.c`, `esp32_i2c.c` and `esp32_spi.c`, the same files' ESP32 parts under
`CONFIG_IDF_TARGET_ESP32`; the S3's lines are as they were): UART0 on GPIO 1 and 3 (its IO MUX pins, shared with the
console), UART1 and UART2 on any pins (TX one that can drive), 39 to 5,000,000 baud, with the uart event; `Uart.Close`
and `Uart.DetectBaud` (the UART's autobaud hardware); I2C0 and I2C1 on any two pins that can drive; SPI2 (HSPI) and SPI3
(VSPI) to 40 MHz on their own IO MUX pins and to 13.3 MHz (20 MHz without `rx`) through the GPIO matrix; the same pins,
mistakes and messages, word for word, but two numbers. The ESP32's UARTs, I2C and SPI controllers count the APB, which
ESP-IDF runs at 80 MHz with the CPU at 160 MHz (the freestanding build has the crystal's 40 MHz), so:

- the slowest I2C clock is 2442 Hz, not 1221 (SCL's half period has 14 bits of APB cycles), and the slowest SPI clock
  153 Hz, not 77 (the APB over 8192 × 64). `chipsharp check` refuses a constant below them in a Wifi program, and the
  runtime a value it could not see, saying so:

  ```
  an I2C clock of 2000 Hz is not one 'esp32-devkitc' makes in a program that uses Wifi: such a program is built with ESP-IDF, whose I2C clock is 2442 to 1000000 Hz: 1 place in the top-level statements (IL_001f). ESP-IDF runs the chip's APB, which the bus counts, at 80 MHz, twice the freestanding build's 40 MHz, so the slowest clocks are twice as fast. Use 2442 Hz or more, or the program without Wifi, built as before.
  ```

  (the block's `"i2c"` and `"spi"` in `targets/chip/esp32.json` give the ESP-IDF build's ranges);
- below 77 baud, where the APB's divider no longer fits its 20 bits, a port counts REF_TICK's 1 MHz instead (ESP-IDF's
  `UART_SCLK_REF_TICK`), so 39 to 76 baud still work; `DetectBaud` times the pulses in cycles of the 80 MHz APB, a cycle
  a pulse: 0.15% at 115200 baud.

The rest is the ESP32's own: the FIFOs read with the program's core's interrupts off and written through their AHB
addresses (the ESP32 errata CPU-3.3, CPU-3.21, UART-3.17, as ESP-IDF's ESP32 LL headers do), an RTC pad's pulls in RTCIO
(errata GPIO-3.6), a NACK's STOP and a stuck bus cleared by hand (the ESP32's I2C has no FSM reset), and an SPI
transaction given up after twice its bits' time and a millisecond, as on the S3. The ESP32's uart event entry runs no
clear function (its table names none), so the runtime clears before it runs the method.

**Proven in QEMU** (the esp32 machine, which models UART0-2, I2C0 and I2C1 with a TMP105 at 0x48, SPI0-3 and no GPIO
matrix: Espressif's `hw/xtensa/esp32.c`): UART1 and UART2 both ways on QEMU's serial ports with the uart event,
`DetectBaud` that returns 0 at its timeout, `Close` and `Open` again at another speed, a port at 50 baud (REF_TICK),
`Uart.Open(0, 1, 3, ...)` sharing UART0 with the console and `Close(0)` giving it back; the TMP105 written and read with
a repeated start and a NACK where nothing answers; SPI3 at 40 MHz on its IO MUX pins and SPI2 at 1 MHz through the matrix,
reading zeros, with the clock, mode and pins in QEMU's trace of the registers as the freestanding build writes them; 25
mistakes run beside the freestanding build, 21 with its message word for word and the 4 about the slowest clocks with
2442 and 153 Hz where it says 1221 and 77. **On a board only**: what
the S3's list says, on the ESP32's pins.

## PWM, the ADC and the DAC in a Wi-Fi program

Since Wi-Fi wave 2's piece E2a, a program that uses `Wifi` has `Pwm`, `Adc` (with `Adc.Volts`, and the S3's
`Adc.Temperature`) and, on the classic ESP32, `Dac`, on the S3 boards and the ESP32 boards, as the freestanding build
has them: the same pins, frequencies, steps and ranges, the same mistakes refused by `chipsharp check`, and on the chip
the same failures in the same words. One thing differs, ADC2, and one detail, the ESP32's PWM clock:

- **PWM** on the LEDC: the S3's 8 outputs on any of the board's pins, 4 frequencies at once, 5 Hz to 1 MHz; the ESP32's
  16 outputs (8 high-speed, 8 low-speed) on any pin that can drive, 8 frequencies at once, 1 Hz to 1 MHz. The S3's
  timers count the 40 MHz crystal, as in the freestanding build, so every frequency and duty is the same. The ESP32's
  count the APB, which ESP-IDF runs at 80 MHz (the freestanding build's is 40 MHz): the same frequencies, each with one
  bit more of resolution where the divider allows (1 kHz at 15 bits, a servo's 50 Hz at 17, 1 MHz at 6; 14, 16 and 5
  without Wifi).
- **The ADC**, ADC1 only: the S3's GPIO 1 to 10, the ESP32's GPIO 32 to 39 (the DevKitC's 32-36 and 39), 12 bits at
  12 dB, `Adc.Volts` on the same scale; and the S3's temperature sensor. ADC2 is the Wi-Fi radio's while Wi-Fi is on
  (the ESP32-S3 datasheet, 4.2.2.1 "SAR ADC"; ESP-IDF's `adc_oneshot.rst`, "Hardware Limitations"), and every program
  built with ESP-IDF uses Wi-Fi, so `chipsharp check` refuses a constant pin of ADC2 at each `Adc.Input` and
  `Adc.Read`:

  ```
  Adc cannot read GPIO 4 in a program that uses Wifi on 'esp32-devkitc': GPIO 4 is one of ADC2's, and ADC2 is the
  Wi-Fi radio's while Wi-Fi is on: 1 place in the top-level statements (IL_000b). The chip's datasheet says ADC2's
  channels cannot be used while Wi-Fi is on, and ESP-IDF's ADC driver that "ADC2 is also used by Wi-Fi". Use one of
  ADC1's pins instead: GPIO 36, 39, 32, 33, 34, 35.
  ```

  and the runtime stops at one that is not a constant, before anything is read: `System.ArgumentException: GPIO 11 is
  one of ADC2's, which the Wi-Fi radio has while Wi-Fi is on: in a program that uses Wifi the ESP32-S3's analog inputs
  are ADC1's, GPIO1 to GPIO10. (Parameter 'pin')` (the ESP32's says "the ESP32's analog inputs are ADC1's, GPIO
  32-39").
- **The DAC** on the ESP32's GPIO 25 and 26, steps 0 to 255. The S3 has none in either build, and `chipsharp check`
  says so in the freestanding build's words; the ESP32's `Adc.Temperature` is refused as without Wifi too (the ESP32 has
  no documented temperature sensor).

When the program fails, its PWM outputs go low and its DAC outputs to 0 V and off before its last bytes go out, as in
the freestanding build.

How: the freestanding drivers' own code (`src/ChipSharp.Runtime.EspIdf/espidf_pwm.c`, `espidf_adc.c`, `espidf_dac.c`,
`espidf_analog.h`), on ESP-IDF's LL headers and register structures, not ESP-IDF's drivers, for E1's reasons: a
program's `[Interrupt]` method may call `Pwm`, `Adc` and `Dac` (and so may code inside `Interrupts.Off`), and ESP-IDF's
drivers take their state from its heap (`ledc_timer_config`, `adc_oneshot_new_unit`, `dac_oneshot_new_channel`), its
`adc_oneshot_read` a lock first. What these parts share with ESP-IDF, whose Wi-Fi runs on core 0, goes through
ESP-IDF's own sharing, each a spinlock, so callable from a handler and with interrupts off:

- the LEDC's clock and reset under `PERIPH_RCC_ATOMIC`, as E1's are;
- the SAR ADC's power is a count that the Wi-Fi PHY takes and gives back too (`sar_periph_ctrl_adc_oneshot_power_acquire`):
  the PHY giving its share back never powers the program's ADC down, as writing the power bits directly would;
- the SAR's registers (and the ESP32's DAC pads) under ESP-IDF's `rtc_spinlock`, as its ADC and DAC drivers hold it;
- the S3's analog I2C bus (the SAR's reference and calibration code, the temperature sensor's range), which the PHY's
  calibration uses from core 0, through ESP-IDF's locked `REGI2C_WRITE_MASK` and `REGI2C_READ_MASK`;
- the S3's temperature sensor, which the PHY reads too: its power ESP-IDF's count (`temperature_sensor_power_acquire`),
  and a reading uses the range the sensor is in, should the PHY have moved it from the -10 to 80 °C range both start in.

A conversion that does not end within 2 ms, a temperature reading that never says it is ready, and a duty the ESP32's
LEDC is slow to take have the freestanding build's time limits, where ESP-IDF's own LL waits for ever.

**The build.** The three files are in every Wi-Fi program of the board (the DAC's on the ESP32 alone), used or not, and
the generated component requires `esp_hal_ledc` and `esp_hal_ana_conv` (the LL headers' components) in every one, so
programs with and without them share one configured ESP-IDF build, as E1's do. Measured with the chip's radio (the
`wifi` network, ESP-IDF v6.1.1, 2026-12-22; a program that joins, prints its address and leaves: 778,416 bytes on the
S3 and 775,712 on the ESP32, 32 bytes more than before E2a, the failure stop's look for outputs to turn off), what each
part adds to the app:

| What the program calls | S3 | ESP32 |
|---|---|---|
| `Pwm.Output`, `Duty`, `PulseMicroseconds`, `Stop` | 4,112 bytes | 6,848 bytes |
| `Adc.Input`, `Read` | 2,416 bytes | 4,160 bytes |
| `Adc.Input`, `Read`, `Volts`, a double printed | 4,592 bytes | 6,464 bytes |
| `Adc.Temperature`, a double printed | 2,576 bytes | (refused) |
| `Dac.Output`, `Write`, `Volts`, `Stop` | (refused) | 4,048 bytes |

The internal RAM moves by 0.1 KB at most, and every app stays within the wave's 850 KB (783,008 bytes the largest).

**Proven in QEMU.** By hand (`Name.merged.bin` in Espressif's QEMU 9.2.2, `esp_develop_9.2.2_20261109`): its
esp32 machine models the LEDC (`hw/misc/esp32_ledc.c`: each channel a LED whose `led_set_intensity` trace gives its
duty in percent) and has SENS, RTCIO and the analog block as unimplemented devices (`hw/xtensa/esp32.c`); its esp32s3
machine has none of the LEDC, SENS or the analog I2C master (an I/O space that reads 0 and drops writes:
`hw/xtensa/esp32s3.c`). On the esp32 machine: duties of 0, 25 and 75% on high-speed channel 0, 0 on the other three
high-speed timers' channels, 0 and 50% on low-speed channel 0 (a fifth frequency), and 50% for a 100 µs pulse at 5 kHz,
as the freestanding build's QEMU test of the same program; `Adc.Read` 0 within its time limit; `Dac` writing RTCIO's
DAC pad; at a failure, the PWM pin's GPIO matrix output back to the simple output and its channel's signal off, then
the DAC pad at step 0 and off; the ADC2 refusal word for word. On the esp32s3 machine: the LEDC's timer set for 1 kHz at
13 bits from the crystal (in reset, PARA_UP, then counting) and the channel's signal (73) on the pin's GPIO matrix
output, back to the simple output at a failure; `Adc.Read` 0 and `Adc.Temperature` -20.52 (a raw 0) within their time
limits, never hanging; the ADC2 refusal word for word. QEMU's S3 GPIO block does not read a pin's matrix output back,
which `Pwm.Duty` checks, so there `Pwm.Duty` stops the program with "GPIO 4 is not a PWM output": QEMU's limit.
**On a board only** (the owner's checklist): the PWM signals on a scope or an LED (frequency, duty, a servo's pulse) on
both chips, the ESP32's at 80 MHz; ADC1 readings against a known voltage and the temperature sensor against a
thermometer, while Wi-Fi is joined and moving data; the ESP32's DAC voltages at steps 0, 128 and 255; the outputs going
off when a program fails.

## Pulse counters and bit streams in a Wi-Fi program

Since Wi-Fi wave 2's piece E2b, a program that uses `Wifi` on the ESP32 or ESP32-S3 boards has `PulseCounter` and
`Bitstream`, so `Ws2812Pin` (the boards' RGB LEDs, WS2812 strips) too, as the freestanding build has them: the PCNT's 8
or 4 units on any pin, the RMT's 8 channels (the ESP32) or 4 TX channels (the S3) on any pin that can drive, 25 ns
ticks, the same times and the same mistakes in the same words (`src/ChipSharp.Runtime.EspIdf/espidf_pulse_counter.c`,
`espidf_bitstream.c`, the freestanding `espressif_pulse_counter.h`, `esp32_pulse_counter.h`, `espressif_bitstream.h` and
`esp32_bitstream.h` on ESP-IDF's register headers, not its PCNT and RMT drivers, whose calls take locks and wait for
FreeRTOS's queues). What differs:

- `PulseCounter.Measure`'s window is ESP-IDF's microsecond timer (`esp_timer`), exact to a microsecond (the freestanding
  S3 has SYSTIMER's 1/16 µs, the ESP32 the CPU's cycles); `Gate`'s timeout is counted on it too.
- The PCNT samples its pins at ESP-IDF's 80 MHz APB, so it counts faster signals (about 20 MHz) than the freestanding
  build's 40 MHz APB allows.
- The ESP32's RMT counts that APB over twice the freestanding build's divider, so its ticks stay 25 ns; the S3's counts
  the 40 MHz crystal, as before, and keeps the freestanding build's shortest part (275 ns).
- `Gate`'s looks and the RMT's refills run from IRAM, not from the flash through the cache, so a cache miss never makes
  them late, with the program's core's interrupts off as in the freestanding build; core 0, where Wi-Fi runs, goes on.
- Every wait for the RMT has a time limit (twice the frame's time and a millisecond): on the chip the RMT always ends a
  frame, but Espressif's QEMU has no RMT and no PCNT on either machine (an unimplemented device that reads 0, or nothing:
  its `hw/xtensa/esp32.c` and `esp32s3.c`, `hw/misc/unimp.c`), and nothing may hang there. In QEMU a count reads 0,
  `Measure` gives 0 after its window, `Gate` is false after its timeout, and `Show` returns after its frame's time.

**The build.** As for the serial ports: both files are in every Wi-Fi program of the board, and the component requires
`esp_hal_pcnt` and `esp_hal_rmt` (their LL headers) in every one, so programs with and without them share one configured
ESP-IDF build. A Wi-Fi program that uses none of them is the same app as before, byte for byte but for the build's time,
the ELF's SHA-256 in the app's description and the image's digest (`Radio`, 778,096 bytes on the S3, and E1's program
with `Uart`, `I2c` and `Spi`, 787,760 bytes, the same against main 2fda028).

**Proven in QEMU** (both machines): the register writes in QEMU's trace as the freestanding builds write them (the PCNT's
units, the S3's RMT on the crystal, the ESP32's on the APB over 2, a WS2812's words of 12 and 38, 25 and 25 ticks);
nothing hangs; 13 mistakes on each chip with the freestanding build's message, word for word. **On a board only**: a
counted signal and its rate, `Gate` against a part, the LEDs' colours, and all of it while Wi-Fi moves data.

## Storage, ConsolePort and the heap in the PSRAM in a Wi-Fi program

Since Wi-Fi wave 2's piece E3, a program that uses `Wifi` on the four boards has `Storage` and the parts that keep data
there (`Settings`, `StorageBlocks`), `ConsolePort`, and on the boards with a PSRAM (`esp32s3-n16r8`, `esp32-cam`) its
managed heap in the PSRAM, as the freestanding build has them: the same answers, checks and failures
(`src/ChipSharp.Runtime.EspIdf/espidf_storage.c`, `espidf_console_port.c`, `espidf_psram.c`). `ExternalFlash` stays
refused, as it is without Wifi: no ESP32 board has an external flash for it (it is the WeAct H743's), and `chipsharp
check` says so in the target's own words.

**Storage on a partition of its own.** ChipSharp's partition table has, after nvs and phy_init, the app's partition of
1.5 MB at `0x10000` (ESP-IDF's own size for a big app, its `partitions_singleapp_large.csv`, rounded up to 64 KB pages)
and Storage's, labelled `storage` (a data partition of subtype `undefined`), from there to the end of the flash:

| Board | Flash | The app's partition | `storage` | `Storage.Size` |
|---|---|---|---|---|
| `esp32s3-devkitc` | 8 MB | `0x10000`, 1536 KB | `0x190000`-`0x7FFFFF` | 6,750,208 (6592 KB) |
| `esp32s3-n16r8` | 16 MB | `0x10000`, 1536 KB | `0x190000`-`0xFFFFFF` | 15,138,816 (14784 KB) |
| `esp32-devkitc`, `esp32-cam` | 4 MB | `0x10000`, 1536 KB | `0x190000`-`0x3FFFFF` | 2,555,904 (2496 KB) |

- The table is the same for every Wi-Fi program of the board, so programs with and without Storage share one configured
  ESP-IDF build, and the area does not move when the program grows. A Wi-Fi app measured 775 to 839 KB (the ESP32-CAM's
  with its PSRAM the biggest), with Bluetooth LE 1,043,525 bytes (the BLE study): all fit the 1.5 MB with room. (Before E3 the app's partition was the rest of the
  flash.) On a flash too small for both (none of the four boards) the app takes the rest and there is no `storage`:
  `Storage.Size` is 0.
- The partition ends at the end of the flash, where the freestanding build's area ends, so what `Settings` keeps there
  (its last two 4 KB units, `0x7FE000` and `0x7FF000` on the DevKitC-1) is in the same sectors in both builds: a program
  keeps its settings when `Wifi` comes into it or goes. Data a freestanding program kept at the start of its area is
  elsewhere (that area starts right after the program's image), and `chipsharp build` warns of it as for a program that
  grew. `chipsharp build` says where the area is: `storage 6592 KB: SPI flash 0x190000-0x7fffff, erased 4096 bytes at a
  time`.
- It is written through ESP-IDF's partition API (`esp_partition_read`, `esp_partition_write`, `esp_partition_erase_range`),
  not the ROM's flash functions the freestanding build calls: under ESP-IDF the flash is ESP-IDF's. Core 0 runs ESP-IDF
  and the Wi-Fi driver from it through the cache, and the Wi-Fi driver writes it too (its calibration data in NVS). A
  flash operation needs both cores' caches off, or no code read from the flash meanwhile, and the other users held off:
  ESP-IDF's flash layer does exactly that for every caller, under one lock (`components/spi_flash/
  spi_flash_os_func_app.c`, `cache_utils.c`; ESP-IDF's "SPI Flash API" guide, "Concurrency Constraints for Flash on
  SPI1"). Every byte goes through a 256-byte buffer in internal RAM, as in the freestanding build (an object in the PSRAM
  is readable only while the cache is on); `Write` checks its bytes are erased first and reads them back after; `Erase`
  erases one 4 KB sector at a time and reads it back.
- **The program's `[Interrupt]` handlers while the flash works.** On `esp32s3-n16r8` ESP-IDF runs the app's code and
  constants from the PSRAM (`CONFIG_SPIRAM_XIP_FROM_PSRAM`: copied there at start-up), so it keeps the cache on during
  a flash operation, and the handlers run as at any other time (ESP-IDF's external RAM guide, "Execute In Place (XiP)
  from PSRAM": "you do not need to place them in internal RAM"). On the other three the cache is off while a sector is
  erased (45 ms typical for a W25Q-class flash, 400 ms at most) or 256 bytes are written (about 1 ms): the handlers'
  interrupts wait meanwhile and run as soon as it is done, so an event comes late, not lost; bytes on a serial port wait
  in its 128-byte FIFO, and those past it are lost at more than about 28,000 baud during a sector's erase. (Their code is
  the program's, read from the flash: only code in IRAM may run with the cache off.) The freestanding build holds its
  interrupts off the same way where its heap is in the PSRAM.

**ConsolePort.** The console's port as raw bytes, as in the freestanding build: UART0 (the S3's GPIO 43 and 44, the
ESP32's GPIO 1 and 3) as `Uart`'s port 0 at 115200 baud, and on the S3 its USB Serial/JTAG port too (written and read
through ESP-IDF's LL), with the same buffers, waits and answers ([The console's port](../hardware/console-port.md)). In
such a program the runtime's own text goes nowhere from start-up on (the part of the runtime esp-clang compiles with the
program, `espidf_program.c`, sees the program's `chipsharp_console_port.h` and replaces the console's failure output
with one that writes nothing), and ESP-IDF's own log (its warnings and errors) is turned off at the port's first use.
Not silenced: the ROM's boot messages, ESP-IDF's bootloader's and start-up's warnings (none on a sound start), and the
report of a crash in ESP-IDF's or the runtime's own code.

**The heap in the PSRAM.** On `esp32s3-n16r8` (8 MB, octal) and `esp32-cam` (4 MB, quad) ESP-IDF brings the PSRAM up at
start-up (`CONFIG_SPIRAM`, the boards' blocks' `"psram"`: `src/ChipSharp.Runtime.EspIdf/sdkconfig.psram`) and keeps it for
`heap_caps_malloc(..., MALLOC_CAP_SPIRAM)` alone (`CONFIG_SPIRAM_USE_CAPS_ALLOC`: ESP-IDF, the Wi-Fi driver and lwIP stay
in the internal RAM as on a board without one). At the heap's start the runtime takes the largest block of it, up to
8 MB (4 MB), for the heap's one region: the PSRAM less what ESP-IDF keeps there (on the N16R8 the app's code and
constants) and its allocator's few bytes. Measured in QEMU with the network up: 7,864,320 bytes (7680 KB) on the N16R8 for
QEMU's Ethernet program, 7,602,176 (7424 KB) for one with the radio's bigger code in the PSRAM, and 4,128,768 (4032 KB)
on the ESP32-CAM; a program then filled it with 16 KB arrays until `OutOfMemoryException`. The 64 KB static heap is gone from
the internal RAM, which the Wi-Fi driver and lwIP then have (137.8 KB of internal RAM on the N16R8 with the radio, 196.8
KB before). A board whose PSRAM does not answer stops at start-up with ESP-IDF's `Failed to init external RAM!`. On the
ESP32-CAM every store to the PSRAM is followed by a MEMW where the ESP32's PSRAM cache bug needs one: the program's
objects as the board's flags say (`-mfix-esp32-psram-cache-issue`), ESP-IDF's code with `CONFIG_SPIRAM_CACHE_WORKAROUND`.

**The heap on the boards without PSRAM** (`esp32s3-devkitc`, `esp32-devkitc`) stays the 64 KB static block, for now.
What ESP-IDF's heap has free in the internal RAM when the program starts, measured in QEMU (`heap_caps_get_free_size`,
the program's 64 KB and 16 KB among the static data already):

| Board | The radio's build, at the program's start | QEMU's Ethernet, at the start | The same after `Wifi.Connect` |
|---|---|---|---|
| `esp32s3-devkitc` | 256,804 B (largest block 188,416) | 305,588 B | 287,820 B |
| `esp32s3-n16r8` (heap in the PSRAM) | 316,620 B | 367,340 B | 350,084 B |
| `esp32-devkitc` | 196,152 B (largest block 110,592) | 213,108 B | 194,976 B |
| `esp32-cam` (heap in the PSRAM) | 257,212 B | 278,328 B | 260,708 B |

The radio's driver takes about 44 KB more when it starts (256,200 B before `esp_wifi_init` and 212,536 after, the Wi-Fi
study, section 2.7), and a join its buffers on top, which QEMU cannot show: it has no radio. So the S3 would have room
for a heap of 128 KB, the ESP32 for 96 KB (its static data may take 176.5 KB, of which the radio's build leaves 58.4 KB
unused), but how much a real join and traffic leave is the owner's board's to measure (wave 3), and a bigger static
block changes every Wi-Fi program of the board. The heap grows when that measurement says it may.

**The build.** The three files are in every Wi-Fi program of the board, and the component requires `esp_partition` (and
on the S3 `esp_hal_usb`, the USB Serial/JTAG's LL) in every one, so a switch between programs with and without them only
links again. On the DevKitC boards a Wi-Fi program that uses none of them is the same app as before E3, byte for byte
but for the build's time, the ELF's SHA-256 and the digest (and the bootloader the same but for its build time); its
partition table is the new one. On the N16R8 and the ESP32-CAM every Wi-Fi program changes, by design: its heap moved to
the PSRAM.

**Proven in Espressif's QEMU** (`esp32s3` and `esp32` machines, Wi-Fi joined over QEMU's Ethernet): on all four boards,
Storage, `Settings` and `StorageBlocks` written, then read back after a restart on the same flash image (a counter of
runs, the boot count `Settings` keeps, a 512-byte block), a write of 300 bytes across a page, a write to bytes not erased
refused; the settings a freestanding program kept read by the Wi-Fi program on the same flash; `ConsolePort` echoing all
256 byte values and one more exactly, and a failure after them adding no byte (both chips); the heap's collector with
the network up (3,000 strings made on the 64 KB heap), and the PSRAM's heap on the N16R8 (octal, `-m 8M`) and the
ESP32-CAM (quad, `-m 4M`) filled to its end, and Storage writing 5,000 bytes from an array in it and reading them back
into another; and that the N16R8 keeps its cache on: QEMU's log of the code run (`-d exec -dfilter`) shows ESP-IDF's
`spi_flash_disable_interrupts_caches_and_other_cpu` called 420 times in the S3 DevKitC-1's run of the Storage program
(start-up and Storage) and never in the N16R8's. **On a board only**: the data surviving a power-off, the PSRAM's heap with
Wi-Fi joined on the radio, the handlers' timing while the flash works, and the USB Serial/JTAG port as ConsolePort's.

## The network's sockets: Net

Networking's N2 (2026-12-22): a program that calls `ChipSharp.Hardware.Net` is built as an ESP-IDF app too, with the
feature Net beside Wifi (`src/ChipSharp.Abstractions/EspIdfBuild.cs`: the build says `as the program uses wifi and net`).
Its glue has the Wi-Fi file, which starts the network, and two more: the core every IP stack shares
(`src/ChipSharp.Runtime.Shared/chipsharp_net.c`, the PC's too) and lwIP's port under it
(`src/ChipSharp.Runtime.EspIdf/espidf_net.c`); its component requires `lwip` besides Wifi's four; and its sdkconfig has
one line more, `CONFIG_LWIP_SO_RCVBUF=y` (`sdkconfig.net`: lwIP's receive accounting, which `Net.Available` reads). Only
a program that uses `Net` has these, so a program with `Wifi` alone is built as before, byte for byte, in its own
configured build; the first build of a program with `Net` configures ESP-IDF once more (a minute), and the next ones
only link (5 s here). `"net": true` in the chips' `"espIdf"` blocks lets `chipsharp check` pass it.

What the port does ([Networking](../hardware/net.md#on-the-esp32-s3-and-esp32) says it for programs): non-blocking lwIP
sockets with `lwip_select` for the waits; names through lwIP's own DNS client, waited for on an event group for at most
the call's timeout, since lwIP's `getaddrinfo` keeps no timeout and gives the same answer for "no such name" and "no
answer"; `NoNetwork` until the Wi-Fi glue has made ESP-IDF's network interface (the first `Wifi.Connect`, or
`WifiAccessPoint.Start`); on the network
`openeth` the gateway as the DNS server, so that tests answer names from the PC; and a stop for a call while
`Interrupts.Off` holds the interrupts off, which lwIP's locks cannot take.

| Program (2026-12-22) | App | Code + constants in flash | Internal RAM |
|---|---|---|---|
| `esp32s3-web-get` on `esp32s3-devkitc` (`Wifi` and `Net`: one GET) | 784.8 KB of 1536 KB | 580.0 + 105.9 KB | 133.2 KB of 349.8 KB |
| the same on `esp32s3-n16r8` | 793.6 KB | 582.7 + 107.1 KB | 138.1 KB |
| the same on `esp32-devkitc` | 782.0 KB | 577.2 + 101.6 KB | 140.0 KB of 304.5 KB |
| the same on `esp32-cam` (ESP-IDF's PSRAM code) | 835.4 KB | 602.2 + 117.5 KB | 152.6 KB |
| every member of `Net` on the S3's QEMU board (`openeth`) | 343.9 KB | 212.8 + 68.8 KB | 85.0 KB |
| the same on the ESP32's QEMU board | 323.3 KB | 195.2 + 66.5 KB | 78.9 KB |

## The access point and ESP-NOW

Networking's N5b (2026-12-22): a program that calls `ChipSharp.Hardware.WifiAccessPoint` or `EspNow` is built as an ESP-IDF
app too, with the features `accessPoint` and `espnow` (`src/ChipSharp.Abstractions/EspIdfBuild.cs`), alone, together, and
beside `Wifi`, `Net` and `Ble`. `"wifiAccessPoint": true` and `"espNow": true` in the chips' `"espIdf"` blocks let
`chipsharp check` pass them on `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc` and `esp32-cam`. What they do is on
their own pages: [Wi-Fi access point](../hardware/wifi-access-point.md#on-the-esp32-s3-and-esp32),
[ESP-NOW](../hardware/esp-now.md#on-the-esp32-s3-and-esp32).

The glue (`src/ChipSharp.Runtime.EspIdf`), only in a program that uses one of them:

- **`espidf_radio.c`** has the radio, which the station, the access point and ESP-NOW share: it alone starts ESP-IDF's
  Wi-Fi driver, sets its mode (station, access point or both) and stops it, and gives its memory back when nobody uses it.
  The driver's start runs in a task of its own, waited for 10 seconds at most: in QEMU, which has no radio, it never ends,
  and the driver's lock is held as long, so after that the radio is left alone until the chip restarts.
- **`espidf_access_point.c`** is ESP-IDF's SoftAP with its network interface and DHCP server. Two lines of sdkconfig
  (`sdkconfig.accesspoint`) raise ESP-IDF's limits to the 15 stations `Start` takes: `CONFIG_LWIP_DHCPS_MAX_STATION_NUM=15`
  (8 addresses by default) and `CONFIG_ESP_WIFI_ESPNOW_MAX_ENCRYPT_NUM=2` (ESP-IDF keeps 7 of the radio's 17 keys for
  ESP-NOW's encrypted peers, which ChipSharp has none of, and that would leave 10 stations).
- **`espidf_espnow.c`** copies each message that comes from the Wi-Fi task into a queue under a spinlock, and gives each
  `Send` its own answer. It needs no network interface, so a program with `EspNow` alone has no lwIP.
- **`espidf_wifi.c`**, the station, is the same file in every program. With one of these two, three calls of its start go
  through `espidf_radio.c` (`espidf_radio.h`, which the build puts before the file's text).

A program with `Wifi` alone, `Wifi` and `Net`, or `Ble` is built as before, byte for byte. Each combination of features
configures ESP-IDF once (a few minutes); after that a build only links.

Measured on 2026-12-22, small programs that use what the row says (internal RAM with the program's 16 KB stack; none
makes objects, which adds a managed heap of 64 KB on the two boards without PSRAM; `EspNow` alone is some 100 KB
smaller, as it needs no IP stack):

| The program uses | `esp32s3-devkitc`: app, RAM of 349.8 KB | `esp32s3-n16r8`: app, RAM of 349.8 KB | `esp32-devkitc`: app, RAM of 304.5 KB | `esp32-cam`: app, RAM of 304.5 KB |
|---|---|---|---|---|
| `WifiAccessPoint` | 760.0 KB, 131.8 KB | 768.8 KB, 136.8 KB | 757.2 KB, 138.6 KB | 809.4 KB, 150.5 KB |
| `WifiAccessPoint` and `Net` (a page) | 772.8 KB, 132.0 KB | 781.5 KB, 136.9 KB | 769.7 KB, 138.8 KB | 822.7 KB, 151.0 KB |
| `WifiAccessPoint`, `Wifi` and `Net` | 779.5 KB, 132.1 KB | 788.3 KB, 137.1 KB | 776.6 KB, 139.0 KB | 829.8 KB, 151.1 KB |
| `EspNow` | 658.0 KB, 131.2 KB | 666.8 KB, 136.1 KB | 655.2 KB, 138.0 KB | 703.7 KB, 149.9 KB |
| `EspNow` and `Wifi` | 774.9 KB, 134.1 KB | 783.6 KB, 139.0 KB | 772.6 KB, 140.9 KB | 824.8 KB, 152.8 KB |
| `EspNow`, `WifiAccessPoint`, `Wifi` and `Net` | 791.7 KB, 134.3 KB | 800.5 KB, 139.2 KB | 789.2 KB, 141.1 KB | 842.6 KB, 153.3 KB |

**In QEMU** these programs run up to the radio. On the S3's machine `Start` is `false` after 10 seconds with a warning that
says why, everything after it answers at once (`false`, `NoNetwork`), and the program goes on. On the ESP32's machine
ESP-IDF stops the chip itself, as it does there for `Wifi`: `assert failed: esp_phy_enable phy_init.c:294
(phy_module_has_clock_bits(PHY_INIT_MODEM_CLOCK_REQUIRED_BITS))`, clock bits QEMU does not have. The glue's own
logic (the radio's users in any order, failures at every step, ESP-NOW's queue, late and lost answers) was run on the PC
over a stand-in of ESP-IDF's calls, in thousands of random orders. **Not yet tried on a real board.**

## Sizes

Measured on the S3 with ESP-IDF v6.1.1 (the Wi-Fi prototype's program; the 64 KB managed heap and the 16 KB stack are in
the internal RAM's figure):

| Network | App | Code + constants in flash | Internal RAM |
|---|---|---|---|
| The chip's radio (`wifi`) | 770.3 KB | 565.4 + 105.9 KB | 196.7 KB of 349.8 KB |
| QEMU's Ethernet (`openeth`, tests) | 320.0 KB | 189.6 + 68.0 KB | 148.6 KB of 349.8 KB |
| The radio, a program with no heap (E1's measurement) | 759.8 KB | 558.0 + 102.9 KB | 131.8 KB of 349.8 KB |
| The same with `Uart`, `I2c` and `Spi` (wave 2 E1) | 769.3 KB | 564.9 + 105.5 KB | 132.7 KB of 349.8 KB |
| The radio, no heap, with `PulseCounter` (E2b: Open, Read, Measure, Gate, Clear, Close) | 764.5 KB (+4,784 B) | 561.2 + 104.0 KB | 132.3 KB of 349.8 KB |
| The same with `Ws2812Pin` instead (8 LEDs, one `Show`) | 763.9 KB (+4,128 B) | 560.6 + 104.1 KB | 132.3 KB of 349.8 KB |
| The same with all five (`Uart`, `I2c`, `Spi`, `PulseCounter`, `Ws2812Pin`; `esp32s3-n16r8` the same) | 774.8 KB (+15,312 B) | 568.5 + 107.1 KB | 133.2 KB of 349.8 KB |

The rows of E2b were measured on 2026-12-22 against the same program without them (`Radio`, 778,096 bytes): what each
adds is its runtime file's code and the program's own calls; a program without them is the same app as before.

What E3's parts add (measured 2026-12-22 on the radio's build of a program with a heap, 787,392 bytes on the S3 and
784,768 on the ESP32, the same apps as before E3): `Settings` (Storage underneath) +5,504 bytes on the S3 and +5,440 on
the ESP32; `ConsolePort` about +2 KB on the S3 and +5.4 KB on the ESP32 (UART0's code as port 0). The heap in the PSRAM
makes every Wi-Fi app of its board bigger and its internal RAM freer: the N16R8's 796,592 bytes (+9,200: ESP-IDF's PSRAM
code), internal RAM 137.8 KB of 349.8 KB instead of 196.8 KB; the ESP32-CAM's 838,544 bytes (+52,912: ESP-IDF's PSRAM
code and the MEMW after its stores, `CONFIG_SPIRAM_CACHE_WORKAROUND`, with the C library built that way), internal RAM
151.6 KB of 304.5 KB instead of 203.7 KB.

A freestanding program on the same board is 4-29 KB.

While it runs, `Memory.SystemFree` (ChipSharp.Hardware) gives the internal RAM ESP-IDF's own heap has left, which Wi-Fi
and lwIP take from, and `Memory.HeapFree` and `Memory.HeapSize` the program's 64 KB heap ([How much is free](../language/memory.md#how-much-is-free-memory)).

## The classic ESP32 (`esp32-devkitc`, `esp32-cam`)

Wave 2's piece D1: `targets/chip/esp32.json` has its own `"espIdf"` block, which both boards inherit. The build, the
images and the flash are the S3's with the ESP32's values: ESP-IDF's target `esp32`, the bootloader at `0x1000`, the
app at `0x10000` in 1.5 MB and Storage's partition after it to the end of the 4 MB flash, the CPU at 160 MHz. Setup is the same five tools
(`chipsharp setup -t esp32-devkitc --with-wifi`): the one `xtensa-esp-elf` archive has `xtensa-esp32-elf-gcc` beside
the S3's compiler, and `--check` lists it. The runtime is the same file, with one sdkconfig line of the ESP32's own
(`src/ChipSharp.Runtime.EspIdf/sdkconfig.esp32`: FreeRTOS's tick on core timer 1, so that core 1's timer 0 is the
timer event's); what else differs is in [ESP32](esp32.md#a-program-that-uses-wi-fi-the-esp-idf-build).

Measured on the ESP32 as on the S3 (the Wi-Fi prototype's program, the 64 KB heap and the 16 KB stack in the RAM's
figure; ESP-IDF's `esp_idf_size`):

| Network | App | Code + constants in flash | Internal RAM |
|---|---|---|---|
| The chip's radio (`wifi`) | 768.3 KB of 4032 KB (`esp32-cam`: 769.2 KB) | 563.9 + 101.2 KB | 203.6 KB of 304.5 KB: DRAM 118.1 KB of the 176.5 KB ESP-IDF keeps for static data, IRAM 85.5 KB of 128 KB |
| QEMU's Ethernet (`openeth`, tests) | 301.2 KB | 173.1 + 65.4 KB | 142.5 KB of 304.5 KB |
| The radio, a program with no heap (E2b's measurements, 2026-12-22) | 757.2 KB (775,376 B) | 555.3 + 98.6 KB | 138.6 KB of 304.5 KB |
| The same with `Uart` (UART1 opened, written, read) | 764.8 KB (+7,776 B) | 560.9 + 100.6 KB | 139.5 KB |
| The same with `Uart.DetectBaud` and `Uart.Close` too | 766.0 KB (+9,024 B) | 562.2 + 100.6 KB | 139.5 KB |
| The same with `I2c` instead (Open, Probe) | 764.0 KB (+6,912 B) | 560.1 + 100.6 KB | 138.7 KB |
| The same with `Spi` instead (Open, Write) | 762.9 KB (+5,856 B) | 559.0 + 100.6 KB | 138.6 KB |
| The same with `PulseCounter` instead | 762.7 KB (+5,664 B) | 559.0 + 100.1 KB | 139.1 KB |
| The same with `Ws2812Pin` instead (8 LEDs) | 763.1 KB (+6,000 B) | 558.6 + 100.8 KB | 139.3 KB |
| The same with `Uart`, `I2c`, `Spi`, `PulseCounter` and `Ws2812Pin` (`esp32-cam`, its pins: 782.5 KB) | 780.8 KB (+24,160 B) | 572.3 + 104.8 KB | 140.2 KB |

`Gate`'s looks and the RMT's refills are in IRAM (the internal RAM's figure has them). A program without the
peripherals is the same app as before E2b (`Radio`: 775,376 bytes both).

The ESP32 has less internal RAM than the S3, and the 64 KB heap and 16 KB stack are static: with the radio's driver
they leave 58.4 KB of ESP-IDF's static DRAM unused, which ESP-IDF's own heap takes, so the heap stays 64 KB as on the
S3 (on the ESP32-CAM, since E3, the heap is in its PSRAM instead). RAM free after a real join is the owner's board's to
measure (wave 3).

## The RISC-V chips (ESP32-C3, ESP32-C6, ESP32-C5)

Wave 2's piece D2: `targets/chip/esp32c3.json`, `esp32c6.json` and `esp32c5.json` each have an `"espIdf"` block, which
their boards inherit (`esp32c3-supermini`, `esp32c6-supermini`, `esp32c5-devkitc`, `esp32c5-mini`). The build, the
images and the flash are the S3's with each chip's values. The runtime is the RISC-V chips' own, `espidf-riscv`
(`src/ChipSharp.Runtime.EspIdf/EspIdfRiscvRuntime.cs` and `espidf_riscv.c`, ESP-IDF's GCC compiles them), for a chip of
one core that the program shares with Wi-Fi. It shares the Xtensa runtime's portable files and its Wi-Fi, Net, Storage,
ConsolePort and peripheral files, which have the RISC-V chips' branches (`CONFIG_IDF_TARGET_ARCH_RISCV`: each chip's
pins, limits and messages are the freestanding build's). clang, the freestanding build's (`llvm`), compiles the program.

```
> chipsharp build Esp32c3Wifi.dll -t esp32c3-supermini
esp32c3-supermini: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
ESP-IDF app 807.8 KB of its 1536 KB partition (52.6%): code 623.6 KB and constants 100.5 KB in flash, internal RAM 118.2 KB of 313.8 KB (37.7%) (the program's stack of 16 KB in it)
```

`chipsharp setup -t esp32c3-supermini --with-wifi` (or a C6 or C5 board) installs ESP-IDF's GCC for RISC-V,
`riscv32-esp-elf`, in place of the Xtensa one, with ESP-IDF, CMake, Ninja, the Python and esptool: about 1.4 GB to
download on Windows (0.9 GB on Linux) and 4.3 GB on disk, most of it the GCC. The examples are
[esp32c3-wifi](../../examples/esp32c3-wifi/README.md), [esp32c6-wifi](../../examples/esp32c6-wifi/README.md),
[esp32c5-wifi](../../examples/esp32c5-wifi/README.md) and their `-web-get` (`Net`).

| What | ESP32-C3 | ESP32-C6 | ESP32-C5 |
|---|---|---|---|
| ESP-IDF's target | `esp32c3` | `esp32c6` | `esp32c5` |
| The bootloader | `0x0` | `0x0` | `0x2000`, where the C5's ROM looks (ESP-IDF's `ESP_ROM_BOOTLOADER_OFFSET_FLASH`, esptool's `BOOTLOADER_FLASH_OFFSET`) |
| The app, Storage | The app at `0x10000` in 1.5 MB, Storage's partition from `0x190000` to the end of the flash: 2496 KB on the 4 MB SuperMinis and the C5 Mini, 6592 KB on the C5-DevKitC-1's 8 MB | | |
| The CPU | 160 MHz, ESP-IDF's default (the freestanding build runs on the 40 MHz crystal) | 160 MHz, ESP-IDF's default | 160 MHz, not ESP-IDF's default 240 MHz (below) |
| The radio | 802.11 b/g/n, 2.4 GHz | Wi-Fi 6, 2.4 GHz | Wi-Fi 6, 2.4 and 5 GHz: the glue turns both bands on (`WIFI_BAND_MODE_AUTO`) |
| Where `Main` runs | Core 0, the one core, at priority 5 (below ESP-IDF's tasks: Wi-Fi's 23, esp_timer's 22, the event loop's 20, lwIP's 18), with a static 16 KB stack; the managed heap a static 64 KB block | | |
| The timer event | SYSTIMER's alarm 1 on its counter 0 (below) | | |
| The console | ESP-IDF's: UART0 at 115200 baud and the USB Serial/JTAG port, its second output. From an event, or with the interrupts off, the glue writes both itself; `Console.Read` takes the bytes of both | | |
| Serial ports | UART0 (GPIO 21 and 20), up to 2.5 Mbit/s, as `Uart`'s port 0 with the uart event | UART0 (GPIO 16 and 17), up to 3 Mbit/s | UART0 (GPIO 11 and 12), up to 3 Mbit/s |
| I2C, SPI | I2C0; GP-SPI2 up to 20 MHz | I2C0; GP-SPI2 up to 20 MHz | I2C0; GP-SPI2 up to 26 MHz |
| PWM | The LEDC's 6 channels, 5 Hz to 1 MHz | 6 channels, 1 Hz to 1 MHz | 6 channels, 1 Hz to 1 MHz |
| The ADC | ADC1 on GPIO 0-4 and the temperature sensor | ADC1 on GPIO 0-6 and the temperature sensor | ADC1 on GPIO 1-6 and the temperature sensor |
| Bit streams, pulse counters | The RMT's 2 transmit channels (`Ws2812Pin`); no PCNT | The RMT's 2 channels; the PCNT's 4 units | The RMT's 2 channels; no pulse counters (none in the freestanding build either) |
| Storage, ConsolePort | Storage (with `Settings` and `StorageBlocks`) on the partition `storage`; `ConsolePort` on UART0 and the USB Serial/JTAG port, as `Uart`'s port 0 | | |
| Bluetooth LE | `Ble` and `BleSerial` through ESP-IDF's NimBLE, alone or beside Wifi (Bluetooth LE step 8: [below](#bluetooth-le-in-the-esp-idf-build)) | | |
| Not in it | `Uart`'s line control (frame formats, breaks, the RS-485 line: `"uartLine": false`, as on the S3) and `Can` (`"can": 0`), which `chipsharp check` refuses in a Wifi program; the access point and ESP-NOW, which it refuses as "not yet" | | |

None of the three has ADC2 in its freestanding build (the C3's one ADC2 channel, GPIO 5, is left out there too: ESP-IDF
refuses it on the C3), so no pin of a Wi-Fi program is the radio's and the blocks name no `"adc2"`. None has a DAC.

What the runtime chose, and why:

- **The timer event is SYSTIMER's alarm 1**, the second core's FreeRTOS tick (`SYSTIMER_ALARM_OS_TICK_CORE1`), which a
  chip of one core leaves free; alarm 0 is core 0's tick and alarm 2 esp_timer's. Its interrupt is the glue's own, as
  the freestanding build's timer event is. Not esp_timer's callbacks: from its task they would wait for the scheduler,
  and from its interrupt (`ESP_TIMER_ISR`) the handler must be in IRAM and may run while the flash's cache is off (a
  Storage write), where the program's handler, in flash, cannot. The glue's interrupt is not IRAM-safe, so ESP-IDF holds
  it off while the cache is off, and it comes after.
- **An event runs on the program's own stack**, below where its task stopped (the task's saved stack top), as in the
  freestanding build: the stack check holds for it, and the 16 KB serve both. ESP-IDF's hardware stack guard is moved to
  that stack around the call and back.
- **`Interrupts.Off` clears `mstatus.MIE`**: on a chip of one core that holds off everything, FreeRTOS's tick and Wi-Fi's
  interrupts too (on the S3 and the ESP32, Wi-Fi runs on the other core meanwhile), so keep it short. ESP-IDF's
  interrupt watchdog is off (`CONFIG_ESP_INT_WDT=n`), so a long one does not reset the chip, and the task watchdog does
  not watch the idle task (`CONFIG_ESP_TASK_WDT_CHECK_IDLE_TASK_CPU0=n`), which a busy program keeps from running
  (`src/ChipSharp.Runtime.EspIdf/sdkconfig.runtime.riscv`).
- **The console** writes through stdout, ESP-IDF's console, when the program's task can wait for it. An event or a
  program with the interrupts off cannot, so the glue then writes UART0's FIFO and the USB Serial/JTAG port's itself,
  polled: the USB port's bytes are dropped at once when no PC reads it (no start-of-frame for 3 ms), so a board on a
  charger never waits.
- **The C5 runs at 160 MHz, not at ESP-IDF's default 240 MHz.** At 240 MHz ESP-IDF turns on a workaround of the C5's
  that lowers the clock around each encrypted flash write and prints `W (116) spi_flash: CPU frequency is set to
  240MHz. ...` at every start (`SPI_FLASH_FREQ_LIMIT_C5_240MHZ`, `esp_pm/pm_c5_flash_freq_limit.c`), where the program's
  text should stand alone. 160 MHz is the C3's and the C6's too.

Measured with ESP-IDF v6.1.1 on 2026-12-22 (`esp_idf_size`; the internal RAM has the program's 16 KB stack, and the
64 KB heap where the program makes objects):

| Program | `esp32c3-supermini` | `esp32c6-supermini` | `esp32c5-devkitc` |
|---|---|---|---|
| The Wi-Fi example (`esp32c*-wifi`) | 807.8 KB; 118.2 KB of 313.8 KB | 890.1 KB; 150.5 KB of 441.5 KB | 892.9 KB; 142.4 KB of 313.4 KB |
| The networking example (`esp32c*-web-get`, Wifi and Net) | 831.2 KB; 119.6 KB | 913.4 KB; 151.8 KB | 916.3 KB; 143.7 KB |
| QEMU's Ethernet (`openeth`, tests), a program that makes objects | 314.2 KB; 133.9 KB | 325.5 KB; 131.0 KB | 326.0 KB; 137.1 KB |

`Memory.SystemFree` in QEMU, after the join over its Ethernet card: 226,668 bytes on the C3, 367,948 on the C6, 233,956 on
the C5. With the radio it is the board's to measure.

## Ethernet in the ESP-IDF build

Native Ethernet A: a program that calls `ChipSharp.Hardware.Ethernet` on an ESP32 board with an Ethernet port of its own
(`-t wt32-eth01`, `-t olimex-esp32-poe`, whose board file names the PHY and its pins in `"espIdf": { "ethernet": ... }`)
is built as an ESP-IDF app with the feature `ethernet`: the ESP32's EMAC and ESP-IDF's generic IEEE 802.3 PHY driver
(`src/ChipSharp.Runtime.EspIdf/espidf_ethernet.c`), esp_netif with lwIP's DHCP client, and `Net` over it. A program with
`Net` and `Ethernet` has no Wi-Fi station; one with `Wifi` too has both interfaces, `Net` over Wi-Fi while it is up.
`chipsharp build` says `... as the program uses net and ethernet`. Members, boards, sizes and what QEMU runs:
[Ethernet](../hardware/ethernet.md).

## Bluetooth LE in the ESP-IDF build

Bluetooth LE step 7: a program that calls `ChipSharp.Hardware.Ble` or `BleSerial` on these four boards (and since step 8
on the ESP32-C3, C6 and C5 boards: [Bluetooth LE](../hardware/ble.md#the-esp32-c3-c6-and-c5-step-8) has their sizes and
what one core changes) is built as an ESP-IDF app too, its radio through ESP-IDF's NimBLE host, and a program that calls `Wifi` as well has both radios side by
side through ESP-IDF's software coexistence. The build is the one above with the feature `ble`
(`src/ChipSharp.Abstractions/EspIdfBuild.cs`): the chip file's block names what it drives (`"ble": { "roles": [...],
"stackServices": {...} }`), the copy of the target has the capability `"ble"` for such a program alone, the generated
component requires `bt` and `nvs_flash` besides, the glue has `espidf_ble.c`, the objects have the core every radio
shares, and sdkconfig.defaults has `sdkconfig.ble`'s lines after the rest (NimBLE on, no central role, one connection, no
pairing, the ATT MTU 23, legacy advertising, NimBLE's log at warnings; on the ESP32 the controller in Bluetooth LE mode
alone with one connection; the coexistence on with Wi-Fi and off without). `chipsharp build` says `... an ESP-IDF 6.1.1
app, as the program uses ble` (or `wifi and ble`). What the program does there, and what `chipsharp check` says, is in
[Bluetooth LE](../hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble). Every other program, a Wi-Fi program too,
is the same app as before.

Measured with ESP-IDF v6.1.1 on 2026-12-22 (`esp_idf_size`; the internal RAM has the program's 16 KB stack, and the
managed heap where the program makes objects):

| Program | `esp32s3-devkitc` | `esp32-devkitc` |
|---|---|---|
| The example, `esp32s3-ble-serial` (a characteristic and `BleSerial`) | 416.4 KB; 119.1 KB of 349.8 KB | 391.7 KB; 128.6 KB of 249.7 KB |
| A beacon (`Advertise` in each form, `Stop`) | 411.6 KB; 118.3 KB | 386.3 KB; 127.8 KB |
| Every member of `Ble` (a peripheral: four characteristics, in the three forms of `Characteristic`) | 414.5 KB; 119.1 KB | 389.3 KB; 128.6 KB |
| Every member of `BleSerial` | 412.1 KB; 119.1 KB | 386.8 KB; 128.6 KB |
| `BleSerial` in a program that makes objects | 417.8 KB; 183.3 KB (the heap 64 KB) | 392.5 KB; 192.7 KB (the heap 64 KB) |
| `BleSerial` and `Wifi` | 943.2 KB; 159.6 KB | 939.2 KB; 181.4 KB |
| The same, making objects | 948.7 KB; 223.7 KB (the heap 64 KB) | 944.6 KB; 213.5 KB (the heap 32 KB: below) |
| On the PSRAM boards (`esp32s3-n16r8`, `esp32-cam`): the example; `BleSerial` and `Wifi` making objects | 422.9 KB, 122.4 KB; 957.7 KB, 164.7 KB, the heap in the PSRAM | 437.5 KB, 139.9 KB; 999.2 KB, 168.5 KB, the heap in the PSRAM |

For comparison, the Wi-Fi example (`esp32s3-wifi`) is 764.4 KB and 131.8 KB on the S3: Bluetooth LE alone is about 410
KB, beside Wi-Fi about 175 KB more, all well inside the 1.5 MB partition.

On the ESP32 the Bluetooth controller keeps 54.8 KB at the start of the static DRAM (`CONFIG_BTDM_RESERVE_DRAM`
0xdb5c), so a program that uses Wi-Fi and Bluetooth LE and makes objects has a 32 KB heap there, not 64 (the block's
`"ble.heapWithWifi"`): with 64 KB the link overflowed `dram0_0_seg` by 8,040 bytes. A program that uses Bluetooth LE
alone keeps 64 KB, and so does the ESP32-CAM, whose heap is in its PSRAM. The first configuration of each kind
(Bluetooth LE alone, with Wi-Fi) builds ESP-IDF's Bluetooth component, about two minutes here; the next programs of it
only link.

## Thread in the ESP-IDF build

On the ESP32-C6, a program that uses `ThreadNetwork` is built with ESP-IDF too, alone or beside `Wifi`, `Net` and `Ble`: the core
every Thread radio shares and its port over OpenThread, `espidf_thread.c`, which starts ESP-IDF's component `openthread` on the
chip's IEEE 802.15.4 radio, and the lines of `sdkconfig.thread`. Four more files of lines are for what the program uses: a
router's OpenThread or the smaller one of end devices, the joining codes, and whether the radio is shared. Such a build sets
`SOURCE_DATE_EPOCH`, as OpenThread writes its build's time into the image otherwise. What the program can do, the sizes and what
works beside what are in [Thread](../hardware/thread.md#on-the-esp32-c6). Every other program is the same app as before.

## Zigbee in the ESP-IDF build

On the ESP32-C6, a program that uses `Zigbee` is built with ESP-IDF too, alone or beside `Wifi`, `Net` and `Ble`, not beside
`ThreadNetwork`: the core every Zigbee radio shares, its port `espidf_zigbee.c` over Espressif's Zigbee stack, and the lines of
`sdkconfig.zigbee` with those for a shared radio or one of its own. The stack, esp-zigbee-lib 2.1.1, is not part of ESP-IDF.
`chipsharp setup` installs it with the rest, and the project gets a component of a few lines, `components/esp-zigbee-lib`, that
links its compiled archives from there: a router's or the smaller ones of end devices, as the program needs. Nothing is
downloaded during a build. The sizes, and what works beside what, are in
[Zigbee](../hardware/zigbee.md#on-the-esp32-c6). Every other program is the same app as before.

## In QEMU, without a board

QEMU cannot run the radio (what one that uses `WifiAccessPoint` or `EspNow` does there is
[above](#the-access-point-and-esp-now)), so the tests build with QEMU's Ethernet MAC instead (`"espIdf": { "network": "openeth" }` in
a test board that inherits the DevKitC-1) and run `Name.merged.bin` in Espressif's QEMU with `-nic user,model=open_eth`:
QEMU's DHCP server gives the address 10.0.2.15, and `Wifi.Connect`, `IsConnected`, `Address` and `Disconnect` work over it
(`tests/ChipSharp.Tests/EspIdf`). The ESP32's apps run in QEMU's esp32 machine the same way, their merged image's
bootloader at `0x1000` (`EspIdfEsp32D1Tests`); ESP-IDF's own `idf.py qemu` also passes revision-3 eFuses, `wdt_disable`
on the timer groups and `-m 4M` (`tools/idf_py_actions/qemu_ext.py`), none of which these runs needed.

The RISC-V chips' apps run in QEMU's `esp32c3`, `esp32c6` and `esp32c5` machines the same way, the C5's bootloader at
`0x2000` (`EspIdfRiscvQemuTests`, `EspIdfRiscvExampleTests`): Wifi with the timer event, `Interrupts.Off`, the heap and a
catch; `Net` against servers on the PC (TCP, UDP, a refused port); Storage, `Settings` and `StorageBlocks` across a
restart; `ConsolePort`; the serial port both ways. QEMU does not model I2C, SPI, the LEDC, the ADC, the RMT or the PCNT
on these chips: the programs that use them run and return in time, and say what they say with no device there. The C6's
and C5's UARTs in QEMU raise no receive timeout, so input there comes in 16 bytes at a time; the C5's bootloader prints
`W (...) MSPI Timing: tuning fail` in QEMU only.

## Sources

The Wi-Fi study (`ChipSharp-research\wifi-study-2026-11-29.md`, sections 2.1, 2.7, 2.8), the wave 1 handoff of
2026-12-20, ESP-IDF v6.1.1 (`tools/idf_py_actions/tools.py` for CMake's line, `components/esptool_py/project_include.cmake`
for `ESPTOOL_WRAPPER`, `tools/tools.json` for the tools' downloads), and the measurements above, made 2026-12-20.
