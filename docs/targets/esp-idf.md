# A program that uses Wi-Fi: the ESP-IDF build

On the ESP32-S3 boards (`esp32s3-devkitc`, `esp32s3-n16r8`) and the ESP32's (`esp32-devkitc`, `esp32-cam`), a program
that calls `ChipSharp.Hardware.Wifi` is built as an **ESP-IDF app**: Espressif's own framework runs the chip, its Wi-Fi driver joins the network, and the program runs in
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
> `chipsharp check` for Wifi on the S3 boards, all proven in QEMU. The first join on a real board is the owner's step (wave 3).
> Wave 2's E1: the serial ports, I2C and SPI in a Wi-Fi program on the S3 (below). Wave 2's E2a: PWM, the ADC and the
> ESP32's DAC in a Wi-Fi program on both chips (below). Wave 2's D1, done: the classic ESP32
> ([The classic ESP32](#the-classic-esp32-esp32-devkitc-esp32-cam) below). The RISC-V chips (C3, C5, C6) come in wave 2's D2.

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

| File | Flash offset (S3) | Flash offset (ESP32) | What it is |
|---|---|---|---|
| `Name.bin` | `0x10000` | `0x10000` | The app |
| `Name.bootloader.bin` | `0x0` | `0x1000` | ESP-IDF's second-stage bootloader, where the chip's ROM looks |
| `Name.partitions.bin` | `0x8000` | `0x8000` | The partition table |
| `Name.merged.bin` | `0x0` | `0x0` | The three in one image, `0xFF` between them (and before the ESP32's bootloader), for QEMU and Wokwi |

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
words. `Uart.Close` and `Uart.DetectBaud` stay refused, as in the S3's freestanding build. PWM, the ADC and the DAC came
with E2a ([below](#pwm-the-adc-and-the-dac-in-a-wi-fi-program)); the pulse counters, bit streams and storage come in
E's next steps.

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

## The classic ESP32 (`esp32-devkitc`, `esp32-cam`)

Wave 2's piece D1: `targets/chip/esp32.json` has its own `"espIdf"` block, which both boards inherit. The build, the
images and the flash are the S3's with the ESP32's values: ESP-IDF's target `esp32`, the bootloader at `0x1000`, the
app at `0x10000` with the rest of the 4 MB flash, the CPU at 160 MHz. Setup is the same five tools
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

The ESP32 has less internal RAM than the S3, and the 64 KB heap and 16 KB stack are static: with the radio's driver
they leave 58.4 KB of ESP-IDF's static DRAM unused, which ESP-IDF's own heap takes, so the heap stays 64 KB as on the
S3. RAM free after a real join is the owner's board's to measure (wave 3).

## In QEMU, without a board

QEMU cannot run the radio, so the tests build with QEMU's Ethernet MAC instead (`"espIdf": { "network": "openeth" }` in
a test board that inherits the DevKitC-1) and run `Name.merged.bin` in Espressif's QEMU with `-nic user,model=open_eth`:
QEMU's DHCP server gives the address 10.0.2.15, and `Wifi.Connect`, `IsConnected`, `Address` and `Disconnect` work over it
(`tests/ChipSharp.Tests/EspIdf`). The ESP32's apps run in QEMU's esp32 machine the same way, their merged image's
bootloader at `0x1000` (`EspIdfEsp32D1Tests`); ESP-IDF's own `idf.py qemu` also passes revision-3 eFuses, `wdt_disable`
on the timer groups and `-m 4M` (`tools/idf_py_actions/qemu_ext.py`), none of which these runs needed.

## Sources

The Wi-Fi study (`ChipSharp-research\wifi-study-2026-11-29.md`, sections 2.1, 2.7, 2.8), the wave 1 handoff of
2026-12-20, ESP-IDF v6.1.1 (`tools/idf_py_actions/tools.py` for CMake's line, `components/esptool_py/project_include.cmake`
for `ESPTOOL_WRAPPER`, `tools/tools.json` for the tools' downloads), and the measurements above, made 2026-12-20.
