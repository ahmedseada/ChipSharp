# Changelog

## 0.3.0 (unreleased)

**The chipsharp command**

- `chipsharp flash -t pfs154-bare` works with any Easy PDK-compatible programmer, not only Free-PDK's: without
  `--port` it takes the one serial port with ST's USB ids (0483:5740), as before; when none has them, it asks each USB
  serial port that could be one (an ESP32's own USB, a CP210x, CH340, CH9102 or FTDI bridge, a Raspberry Pi board, a
  ChipSharp board's USB console) for its version, as easypdkprog does, at 115200 baud with DTR and RTS set once and
  never toggled, and takes the one that answers. Several that answer, or none, is an error that says what each port
  answered. `--port` always wins, and easypdkprog still does the writing.

**Chips and boards**

- `esp32-cam` (new): the AI-Thinker ESP32-CAM on its ESP32-CAM-MB USB board, the ESP32 of `esp32-devkitc`. Its board
  file has the MB's CH340 for `chipsharp setup` and `flash`, the red LED (GPIO 33, lit when low) and the flash LED
  (GPIO 4). `chipsharp check` leaves a program the headers' GPIO 0-4 and 12-15 and the red LED's 33; it refuses the
  flash's 6-11, the PSRAM's 16 and 17 and the camera's pins, and its messages name each pin's use (`pin 16 (PSRAM
  CS)`). No camera or microSD driver yet; the 4 MB of PSRAM are not used (the heap is the chip's own SRAM). One
  example, `esp32cam-blink`, checked in chipsim and in Espressif's QEMU. Not yet tried on a real board
  (docs/targets/esp32-cam.md).

**ChipSharp.Hardware**

- `Dac` (new): analog outputs, on the chips with a DAC: the ESP32's two 8-bit DACs (GPIO 25 and 26, `esp32-devkitc`)
  and the STM32H743's two 12-bit ones (PA4 and PA5, `weact-h743`). `Output` makes a pin a DAC output at 0 V (the step
  is set before the DAC is switched on), `Write` sets a step (0-255, 0-4095; outside stops the program), `Volts` the
  step nearest a voltage against 3.3 V (a half step up; below 0 V step 0, above the top the highest step; NaN stops
  the program), and `Stop` holds 0 V for 10 microseconds, then switches the DAC off and lets go of the pin. A new value
  is one register write: the output never dips on the way. `chipsharp check` refuses `Dac` on every other chip (the
  ESP32-CAM's DAC pins are its camera's: refused too), a constant pin that is not a DAC pin and a constant step
  outside the DAC's. Native code only (no interpreter). Checked in chipsim's ESP32, which models the DACs now, and in
  Renode's STM32H743 with a model of DAC1 in ChipSharp's overlay; Espressif's QEMU has no DAC. Not yet tried on a real
  board (docs/hardware/dac.md). A program that does not use `Dac` is byte for byte as it was.

## 0.2.0 (2026-12-06)

**The chipsharp command**

- `chipsharp setup -t <board>` (new): installs the tools a board needs to build and flash (its target file's
  `"tools"`: LLVM, Zig, Espressif's LLVM, SDCC, avrdude, esptool, probe-rs, wlink, micronucleus, stm8flash,
  easypdkprog), each one ChipSharp does not find already, into `%LOCALAPPDATA%\ChipSharp\tools` (or `CHIPSHARP_TOOLS`,
  or `--tools-dir`), each tool in `<id>-<version>`. Every download over https, its SHA-256 checked before anything is
  unpacked (one that differs is deleted, and nothing is installed); installers are unpacked by 7-Zip, never run; no
  PATH change, no administrator. It names the drivers a board needs (a USB-serial chip's, the ST-LINK's, the
  WCH-LinkE's, the Digispark's libusb), which it does not install. `--check` only says where each tool is or that it
  is missing (exit code 1), and what the missing ones would download; `--all` sets up every board; `--with-emulators`
  adds Node.js, Espressif's QEMU and Renode. The tools and their hashes are listed in `setup/tools.json`
  (docs/tools/setup-tools.md); docs/tools/setup.md says the rest.
- Every place ChipSharp looks for a tool keeps its order (the `CHIPSHARP_*` variable, the PATH, the usual folders) and
  looks in the tools folder last, so a tool you installed yourself is still taken first.

## 0.1.0 (2026-12-06)

The first release on nuget.org: the `chipsharp` tool (`dotnet tool install -g ChipSharp`), and the
libraries a program references, `ChipSharp.Hardware` and `ChipSharp.Components`. It is an early version: only the Arduino Uno
has run every example on a real board, and the Arduino Nano most of its own. Every other board has run in simulators
and emulators only, so expect a first run on a real board to find things.

**The compiler**

- A C# program built with `dotnet build` is compiled ahead of time from its IL: the whole program, only the methods
  it uses, through ChipSharp's typed IR into LLVM IR (`llvm`) or C (`c`, compiled by SDCC or clang). No .NET runtime,
  VM or operating system on the chip: the program, a small runtime in C, and a heap when the program needs one.
- On every chip, a heap or not: numbers, `float` and `double` bit for bit as .NET, structs, enums, `ref`/`out`/`in`,
  arrays on the stack, spans, generics, static fields and constructors, text printed with no string made, `Math`,
  `TimeSpan`, `DateTime`, `try`/`finally`, and interrupts (the timer, pin and serial events).
- On a chip with a heap: classes, interfaces and virtual methods, delegates, lambdas and events, iterators, boxing,
  records, strings, `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>` and `Stack<T>` (.NET 10's own
  code), and a garbage collector.
- Exceptions: `throw` on every chip, and `try`/`catch` (filters, rethrow, nesting, `finally` on the way) on every chip
  with a heap, ChipSharp's own checks caught as the exceptions .NET throws there.
- `chipsharp check` says what does not compile yet, where, and what to write instead; it refuses what a chip cannot do
  (a `catch` without a heap, `double` on the SDCC chips) before the build.

**Chips and boards** (`chipsharp targets list`)

- Tested on a real board: the Arduino Uno (`uno`), all seven examples. Partly: the Arduino Nano (`nano`,
  `nano-old-bootloader`), most of its eight.
- In simulators and emulators, not yet tried on a real board: the Raspberry Pi Pico (`pico`, `pico-w`, `pico-usb`),
  the RP2350-Zero (`rp2350-zero`, `rp2350-zero-usb`), the Pro Micro (`promicro`), the ATtiny85 and the Digispark
  (`attiny85`, `digispark`), the ESP32-C5, ESP32-C6 and ESP32-C3 (`esp32c5-devkitc`, `esp32c6-supermini`,
  `esp32c3-supermini`), the ESP32 and ESP32-S3 (`esp32-devkitc`, `esp32s3-devkitc`), the ESP8266 (`d1-mini`), the
  CH32V003 (`ch32v003-evt`), the Blue Pill, the Black Pill, the WeAct H743 (`bluepill`, `blackpill-f411`,
  `weact-h743`), the nRF52840 SuperMini (`nrf52840-supermini`) and the STM8S103 (`stm8s103-board`).
- In ChipSharp's simulator only, with no board planned: the Padauk PFS154 (`pfs154-bare`).
- The PC: `host`, a small Windows x64 program, and `host-c`, through C; both checked against .NET.

**ChipSharp.Hardware**

- Pins with pulls, open-drain lines and pulses, delays, the timer and pin events, the clock, serial ports (the console
  and more), I2C, SPI, analog inputs, PWM, bit streams timed by the chip (WS2812 LEDs on the RP2040's and the RP2350's
  PIO). The console on the chip's own USB port on the Pico, the RP2350-Zero and the Pro Micro. `Wifi` (connect, and
  the address) runs on the PC only so far; a chip joins Wi-Fi through an ESP-AT module (`EspAt`, in the components).

**ChipSharp.Components**

- Displays: character LCDs, 7-segment displays, SSD1306 and SH1106, MAX7219, TM1637, ST7735, ST7789 and ILI9341,
  WS2812B and SK6812 LEDs.
- Sensors: BMP280 and BME280, MPU-6050, AHT20, SHT31, BH1750, INA219, ADS1115, AS5600, HC-SR04, DHT22 and DHT11,
  DS18B20 on 1-Wire, HX711.
- Clocks, memory and buses: DS1307 and DS3231, AT24C, W25Q flash, SD cards with a FAT file system, 74HC595 and
  74HC165, MCP3008, PCF8574, MCP23017, PCA9685.
- Input, motion and radio: a debounced button, a rotary encoder, a keypad, NEC infrared remotes, relays, a buzzer,
  servos, DC and stepper motors, step/direction drivers, GPS receivers, the RC522 RFID reader, the nRF24L01+ radio and
  ESP-AT Wi-Fi modems.

**The chipsharp command**

- `build` (an `.exe`, `.uf2`, `.bin`, `.hex` or `.elf`, and how much of the chip's flash and RAM it takes), `flash`
  (avrdude, a copy to the UF2 drive, esptool, wlink and minichlink, probe-rs, stm8flash, easypdkprog, micronucleus),
  `check`, `il`, `tir`, `targets list` and `targets show`; a build cache shared by parallel builds.
- `chipsharp --version` (new): the version, and the commit it was built from.
- An interpreter mode (`--engine interpreter`, `chipsharp run --live`) is experimental and frozen.

**Packages** (new)

- `ChipSharp` (the tool, with the target files, the runtimes' C and the library substitutes inside: no checkout of the
  repository is needed), `ChipSharp.Hardware` and `ChipSharp.Components`, one version for all three, with symbols
  and Source Link for the libraries. `tools\pack.ps1` packs and checks them; `tools\publish.ps1` and the Release
  workflow publish them (see docs/contributing/releasing.md).
