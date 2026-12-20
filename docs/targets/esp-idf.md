# A program that uses Wi-Fi: the ESP-IDF build

On the ESP32-S3 boards (`esp32s3-devkitc`, `esp32s3-n16r8`), a program that calls `ChipSharp.Hardware.Wifi` is built as
an **ESP-IDF app**: Espressif's own framework runs the chip, its Wi-Fi driver joins the network, and the program runs in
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
ESP-IDF app 770.3 KB of its 8128 KB partition (9.5%): code 565.4 KB and constants 105.9 KB in flash, internal RAM 196.7 KB of 349.8 KB (56.2%) (the managed heap's 64 KB and the program's stack of 16 KB in it)
```

A program without Wifi on the same board says `esp32s3-devkitc: the freestanding build, as the program uses no ESP-IDF
feature (the CPU at 40 MHz)` and is built byte for byte as before.

> [!NOTE]
> Wave 1 (December 2026), done: the build, its images, the flash of three files, `chipsharp setup --with-wifi`, the
> runtime under ESP-IDF (the console, the clock, the events, the heap, try/catch, failures), the Wi-Fi glue and
> `chipsharp check` for Wifi on the S3 boards, all proven in QEMU. The first join on a real board is the owner's step (wave 3). The classic ESP32 and the RISC-V
> chips (C3, C5, C6) come in wave 2. Wave 2's E1: the serial ports, I2C and SPI in a Wi-Fi program on the S3 (below).

## What it needs

ESP-IDF v6.1.1 and its tools, about 0.8 GB to download and 2.4 GB on disk, installed by:

```powershell
chipsharp setup -t esp32s3-devkitc --with-wifi
chipsharp setup -t esp32s3-devkitc --with-wifi --check
```

| Tool | What for | Download |
|---|---|---|
| `esp-idf` | ESP-IDF v6.1.1 itself, with its submodules | 312.7 MB |
| `xtensa-esp-elf` | Espressif's GCC 15.2: ESP-IDF's compiler and linker | 389.4 MB |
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
   configuration 60 s (QEMU's network) to 103 s (the chip's radio) on the owner's PC.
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

| File | Flash offset (S3) | What it is |
|---|---|---|
| `Name.bin` | `0x10000` | The app |
| `Name.bootloader.bin` | `0x0` | ESP-IDF's second-stage bootloader |
| `Name.partitions.bin` | `0x8000` | The partition table |
| `Name.merged.bin` | `0x0` | The three in one image, `0xFF` between them, for QEMU and Wokwi |

With the intermediates kept (`--keep`), `Name.idf-build.log` beside them is ESP-IDF's log of that build (CMake's and
Ninja's output), to read when a build takes long; a failed build shows the log's last lines itself.

`chipsharp flash WifiProto.dll -t esp32s3-devkitc` (or `chipsharp flash WifiProto.bin -t esp32s3-devkitc`) writes the
three in one esptool command, at the chip file's offsets:

```
esptool --chip esp32s3 -p COM6 -b 460800 write-flash 0x0 WifiProto.bootloader.bin 0x8000 WifiProto.partitions.bin 0x10000 WifiProto.bin
```

An app without its bootloader and partition table beside it is refused, saying which file is missing. The partition
table is nvs (24 KB at `0x9000`) and phy_init (4 KB at `0xF000`), as ESP-IDF's own single-app table, and the app at
`0x10000` with **the rest of the flash** (8128 KB on the DevKitC-1's 8 MB): no image ever outgrows it (Wi-Fi with
Bluetooth LE measured 1,043,525 bytes, past ESP-IDF's default 1 MB app partition).

## Serial ports, I2C and SPI in a Wi-Fi program

Since Wi-Fi wave 2's piece E1, a program that uses `Wifi` on an S3 board has `Uart` (UART0 to UART2, and the uart event
of `[Interrupt(Event.Uart)]`), `I2c` (buses 0 and 1) and `Spi` (buses 0 and 1) as the freestanding build has them: the
same pins (UART0 on GPIO 43 and 44, shared with the console; UART1, UART2 and the buses on any of the board's pins,
through the GPIO matrix), the same speeds from the 40 MHz crystal (100 to 2,500,000 baud; I2C 200 Hz to 1 MHz; SPI
39,063 Hz to 20 MHz), the same mistakes refused by `chipsharp check`, and on the chip the same failures in the same
words. `Uart.Close` and `Uart.DetectBaud` stay refused, as in the S3's freestanding build. The other peripherals (PWM,
the ADC, the DAC, the pulse counters, bit streams, storage) come in E's next steps.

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

## Sizes

Measured on the S3 with ESP-IDF v6.1.1 (the Wi-Fi prototype's program; the 64 KB managed heap and the 16 KB stack are in
the internal RAM's figure):

| Network | App | Code + constants in flash | Internal RAM |
|---|---|---|---|
| The chip's radio (`wifi`) | 770.3 KB | 565.4 + 105.9 KB | 196.7 KB of 349.8 KB |
| QEMU's Ethernet (`openeth`, tests) | 320.0 KB | 189.6 + 68.0 KB | 148.6 KB of 349.8 KB |
| The radio, a program with no heap (E1's measurement) | 759.8 KB | 558.0 + 102.9 KB | 131.8 KB of 349.8 KB |
| The same with `Uart`, `I2c` and `Spi` (wave 2 E1) | 769.3 KB | 564.9 + 105.5 KB | 132.7 KB of 349.8 KB |

A freestanding program on the same board is 4-29 KB.

## In QEMU, without a board

QEMU cannot run the radio, so the tests build with QEMU's Ethernet MAC instead (`"espIdf": { "network": "openeth" }` in
a test board that inherits the DevKitC-1) and run `Name.merged.bin` in Espressif's QEMU with `-nic user,model=open_eth`:
QEMU's DHCP server gives the address 10.0.2.15, and `Wifi.Connect`, `IsConnected`, `Address` and `Disconnect` work over it
(`tests/ChipSharp.Tests/EspIdf`).

## Sources

The Wi-Fi study (`ChipSharp-research\wifi-study-2026-11-29.md`, sections 2.1, 2.7, 2.8), the wave 1 handoff of
2026-12-20, ESP-IDF v6.1.1 (`tools/idf_py_actions/tools.py` for CMake's line, `components/esptool_py/project_include.cmake`
for `ESPTOOL_WRAPPER`, `tools/tools.json` for the tools' downloads), and the measurements above, made 2026-12-20.
