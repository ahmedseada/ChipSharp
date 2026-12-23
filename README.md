<p align="center"><img src="docs/assets/chipsharp-banner.svg" alt="ChipSharp: C# compiled ahead of time for microcontrollers" width="100%"></p>

<p align="center">
  <a href="LICENSE"><img alt="License: Apache-2.0" src="https://img.shields.io/badge/license-Apache--2.0-blue"></a>
  <a href="https://dot.net"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4"></a>
  <a href="https://www.nuget.org/packages/ChipSharp"><img alt="NuGet: ChipSharp" src="https://img.shields.io/nuget/vpre/ChipSharp?label=nuget"></a>
</p>

**ChipSharp lets you program microcontrollers in C#.** You write an ordinary C# program and build it with
`dotnet build` as usual; ChipSharp then compiles it ahead of time into native code for the chip, a file you flash onto
an Arduino, a Raspberry Pi Pico, an ESP32 or an STM32 board as you would a program written in C. There is no .NET
runtime, virtual machine or operating system on the chip: only your program, a small runtime written in C and, when
the program needs one, a heap with a garbage collector.

It is for C# and .NET developers who want to blink an LED, read a sensor or drive a display in the language they
already know.

- **Write normal C#.** Pins, timers, serial ports, I2C, SPI, analog inputs and PWM come from a small library,
  `ChipSharp.Hardware`; drivers for displays, sensors, motors and other parts from `ChipSharp.Components`.
- **Names, not numbers.** A part's I2C address, a colour, a Bluetooth company or service, a register's value in its
  byte order, a row of a picture (`Picture.Row(".##..##.")`, worked out as it builds): each has a name, so a program needs no hex, and `chipsharp check` points at the numbers it could name
  ([Names, not numbers](docs/hardware/names.md)).
- **Build, then flash.** `chipsharp build` makes the file for the board you name (`-t uno`); `chipsharp flash`
  builds it and writes it onto the board.
- **Native code, no VM.** Your C# becomes native code through LLVM, or through C for the chips LLVM does not know.
- **Small chips and big ones.** With 2 KB of RAM, as on the Arduino Uno, heap-free C# runs: numbers, structs, arrays,
  spans (with collection expressions and `params` spans kept on the stack), generics, text, interrupts. With more, the whole language runs: classes, strings, collections, exceptions,
  and a garbage collector.
- **Many boards.** Arduino Uno, Nano and Pro Micro, Raspberry Pi Pico and RP2350, ESP32s and the ESP8266, STM32s, the
  nRF52840, the CH32V003, the ATtiny85 and more: [the list](#chips-and-boards).
- **No board needed to start.** Every chip runs in a simulator or emulator, and your PC is a target too: the same
  program as a small Windows `.exe`.

> [!NOTE]
> **Where it stands.** The Arduino Uno has run its first seven examples on a real board, and the Arduino Nano most of
> its first eight; wave 7's new examples have run in simulators only so far. Every other board has so far run in simulators and emulators only.

A blink, for the Uno (`examples\uno-blink`):

```csharp
using ChipSharp.Hardware;

Pin.Output(13);                 // the Uno's LED "L", on D13
while (true)
{
    Pin.Toggle(13);
    Timing.DelayMilliseconds(500);
}
```

```powershell
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoBlink.dll -t uno               # makes UnoBlink.hex
chipsharp flash bin\Release\net10.0\UnoBlink.dll -t uno --port COM5   # builds, then flashes
```

The [quick start](#quick-start) sets up the tools and runs a program on the PC, on a Pico and in the simulators.

## Contents

- [Chips and boards](#chips-and-boards): every board, its backend and how far it has been tried
- [Quick start](#quick-start)
  - [What you need](#what-you-need) · [Install ChipSharp](#install-chipsharp) ·
    [Or build it from source](#or-build-it-from-source)
  - [Your first program, on the PC](#your-first-program-on-the-pc) · [The same program, on a Pico](#the-same-program-on-a-pico) ·
    [Run it](#run-it) · [On an Arduino Uno or Nano](#on-an-arduino-uno-or-nano)
- [How it works](#how-it-works)
- [Documentation](docs/index.md)
  - **Targets:** [Targets: what a chip has](docs/targets/index.md) · [Status by chip](docs/targets/index.md#status-by-chip) ·
    a page for each chip, linked from [the chip tree](#chips-and-boards)
  - **Language:** [What C# compiles today](docs/language/what-compiles.md) ·
    [Differences from .NET and gaps](docs/language/differences-and-gaps.md) · [Memory](docs/language/memory.md) ·
    [Interrupts](docs/language/interrupts.md) · [Date and time](docs/language/date-and-time.md)
  - **Hardware** ([`ChipSharp.Hardware`](docs/hardware/index.md)): [Pins](docs/hardware/pins.md) ·
    [Serial ports](docs/hardware/uart.md) (frame formats, breaks, RS485 driver-enable) · [The console's port](docs/hardware/console-port.md) ·
    [Analog inputs](docs/hardware/adc.md) · [PWM](docs/hardware/pwm.md) · [Analog outputs](docs/hardware/dac.md) ·
    [I2C](docs/hardware/i2c.md) · [SPI](docs/hardware/spi.md) · [I2C target](docs/hardware/i2c-target.md) · [SPI peripheral](docs/hardware/spi-peripheral.md) · [SD bus](docs/hardware/sd-bus.md) · [CAN bus](docs/hardware/can.md) · [Camera bus](docs/hardware/camera-bus.md) · [Bit streams](docs/hardware/bitstream.md) · [I2S audio](docs/hardware/i2s.md) ·
    [Wi-Fi](docs/hardware/wifi.md) · [Bluetooth LE](docs/hardware/ble.md) · [USB devices](docs/hardware/usb-devices.md) · [Networking](docs/hardware/net.md) · [Wi-Fi access point](docs/hardware/wifi-access-point.md) · [ESP-NOW](docs/hardware/esp-now.md) · [Thread](docs/hardware/thread.md) · [Zigbee](docs/hardware/zigbee.md) · [In the simulators](docs/hardware/simulator.md)
  - **Components** ([`ChipSharp.Components`](docs/index.md#components)): [Displays](docs/components/displays.md) ·
    [LCD](docs/components/lcd.md) · [7-segment](docs/components/seven-segment.md) ·
    [I2C sensors](docs/components/i2c-sensors.md) · [I2C and SPI parts](docs/components/i2c-spi-parts.md) · [Multiplexers](docs/components/multiplexers.md) ·
    [Clocks (DS1307, PCF8563)](docs/components/ds1307.md) · [Clock (DS1302)](docs/components/ds1302.md) · [Audio parts](docs/components/audio.md) · [SD card (SPI or SD bus), FAT and exFAT](docs/components/sd-card-fat.md) · [Camera](docs/components/camera.md) · [Serial and bus parts](docs/components/serial-bus-parts.md) · [HTTP, MQTT and SNTP](docs/components/network-protocols.md) · [Wi-Fi on any board (ESP-AT modem)](docs/components/radio-parts.md#networking-over-the-modem) · [Ethernet (W5500)](docs/components/ethernet.md) · [DMX512 and LIN](docs/components/dmx-lin.md) ·
    [Pin, PWM and serial parts](docs/components/pin-pwm-serial-parts.md) · [Radio parts](docs/components/radio-parts.md) · [Bluetooth modules](docs/components/bluetooth-modules.md) ·
    [Timing-protocol parts](docs/components/timing-protocol-parts.md)
  - **Tools:** [The chipsharp command](docs/tools/chipsharp-command.md) · [Setting up the tools](docs/tools/setup.md) ·
    [Samples and examples](docs/tools/samples-and-examples.md) · [Interpreter mode](docs/tools/interpreter-mode.md)
  - **Contributing:** [How it works](docs/contributing/how-it-works.md) · [Tests](docs/contributing/tests.md) ·
    [A new chip](docs/contributing/new-chip.md) · [Roadmap](docs/contributing/roadmap.md) ·
    [Releasing](docs/contributing/releasing.md) · [Changes](CHANGELOG.md)
- [License](#license)

## Chips and boards

Each leaf is a board target, the name you give `-t`. The tree goes from the backend to the architecture, the chip and
the board; each chip links to its page, and [Status by chip](docs/targets/index.md#status-by-chip) says what runs on
each.

**Status:** ✅ tested on a real board · 🟡 partly tested on a real board · 🧪 runs in simulators and emulators, not yet
tried on a real board · 🏠 the PC itself

- **`llvm`**: native code through LLVM
  - **Arm: ARMv6-M**
    - [RP2040](docs/targets/pico.md): two Cortex-M0+ cores at 125 MHz, 264 KB of RAM, a 224 KB heap
      - 🧪 `pico` Raspberry Pi Pico: the console on UART0; WS2812 LEDs through PIO
      - 🧪 `pico-w` Raspberry Pi Pico W: its LED is on the Wi-Fi chip, not a GPIO
      - 🧪 `pico-usb` Raspberry Pi Pico, its console on its own USB port
      - 🧪 `rp2040-w25q128` a bare RP2040 board on Raspberry Pi's reference design: 16 MB of flash (W25Q128), no LED; `rp2040-w25q128-usb` its console on the USB port
  - **Arm: ARMv7-M and ARMv8-M**, one runtime base for these five chips
    - 🧪 `bluepill` Blue Pill ([STM32F103C8](docs/targets/bluepill.md)): Cortex-M3 at 72 MHz, a 12 KB heap
      - 🧪 `bluepill-usb` Blue Pill, its console on its own USB port (R10 must be 1.5 kohm)
    - 🧪 `blackpill-f411` WeAct Black Pill ([STM32F411CE](docs/targets/blackpill.md)): Cortex-M4F at 96 MHz, floats in the FPU
      - 🧪 `blackpill-f411-usb` the Black Pill with its console on its own USB-C port (a CDC serial port, no adapter)
    - 🧪 `weact-h743` WeAct MiniSTM32H743 ([STM32H743VI](docs/targets/h743.md)): Cortex-M7 at 400 MHz, an LCD on board
      - 🧪 `weact-h743-usb` the MiniSTM32H743 with its console on its own USB-C port (a CDC serial port, no adapter)
      - 🧪 `weact-h743-lan8720` the MiniSTM32H743 with a LAN8720 Ethernet module wired to it: `Ethernet` and `Net` under lwIP ([Ethernet](docs/hardware/ethernet.md#the-stm32h743-boards); built, run in Renode, not yet tried on a board)
    - 🧪 `nucleo-h743zi2` ST's NUCLEO-H743ZI2 ([STM32H743ZI](docs/targets/h743.md)): the H743 in its LQFP144, an ST-LINK and an Ethernet port on board: `Ethernet` and `Net` under lwIP ([Ethernet](docs/hardware/ethernet.md#the-stm32h743-boards); built, two boards talk in Renode, not yet tried on a board)
    - 🧪 `nrf52840-supermini` nRF52840 SuperMini ([nRF52840](docs/targets/nrf52840.md)): the nice!nano v2's pinout; Bluetooth LE beacons, a GATT peripheral and BleSerial (the Nordic UART Service) through the board's SoftDevice S140 6.1.1, with Storage, the temperature and the USB console beside them ([Bluetooth LE](docs/hardware/ble.md#the-nrf52840-beacon)); Thread (`ThreadNetwork`) on the chip's own 802.15.4 radio with OpenThread, not beside Bluetooth LE, where one board can add another by a typed code (`AddWithCode`) ([Thread](docs/hardware/thread.md#on-the-nrf52840))
      - 🧪 `nrf52840-supermini-usb` the SuperMini with its console on its own USB port (a CDC serial port, no adapter; a 1200-baud touch for uploads)
    - [RP2350](docs/targets/rp2350.md), its Arm cores: Cortex-M33 at 150 MHz, a 480 KB heap
      - 🧪 `rp2350-zero` Waveshare RP2350-Zero: its only LED is a WS2812, lit through PIO
      - 🧪 `rp2350-zero-usb` Waveshare RP2350-Zero, its console on its own USB-C port
      - 🧪 `pico-plus2` Pimoroni Pico Plus 2 (RP2350B): 16 MB of flash, its 8 MB of PSRAM as the heap
  - **AVR**, through the clang and ld.lld inside Zig; no heap; WS2812 LEDs on any pin (`Ws2812Pin`, a loop counted in cycles at 8, 16 and 16.5 MHz: `uno-ws2812-ring`, in the simulator so far)
    - [ATmega328P](docs/targets/uno.md): 16 MHz, 32 KB of flash, 2 KB of RAM
      - ✅ `uno` Arduino Uno: its first seven examples ran on a real Uno; uno-pwm-fade and uno-storage not yet tried
      - 🟡 `nano` [Arduino Nano](docs/targets/nano.md): the Uno's chip, plus A6 and A7; most examples ran on a real Nano
      - 🟡 `nano-old-bootloader` Arduino Nano with the old bootloader, as many clones have
      - 🧪 `atmega328p-bare` [the chip on its own](docs/targets/atmega328p.md) at 8 MHz (internal oscillator), flashed through a USBASP or an Uno as ISP
      - 🧪 `atmega328p-bare-16mhz` the chip on its own with a 16 MHz crystal (its fuses written once by `chipsharp fuses`)
    - 🧪 `promicro` Pro Micro 5 V / 16 MHz ([ATmega32U4](docs/targets/atmega32u4.md)): the console on the chip's own USB
    - [ATtiny85](docs/targets/attiny85.md): 8 KB of flash, 512 bytes of RAM, the console sent bit by bit on a pin
      - 🧪 `attiny85` the chip on its own at 8 MHz, flashed through an Arduino Uno as ISP or a USBASP
      - 🧪 `digispark` Digispark: 16.5 MHz, a USB plug and the micronucleus bootloader
  - **RISC-V**
    - 🧪 `esp32c5-devkitc` ESP32-C5-DevKitC-1 ([ESP32-C5](docs/targets/esp32c5.md)): up to 240 MHz, a 224 KB heap; a program that uses `Wifi` or `Net` is built as an ESP-IDF app by itself, 2.4 and 5 GHz ([ESP-IDF build](docs/targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5); `chipsharp setup -t esp32c5-devkitc --with-wifi`; wave 2 D2, proven in QEMU so far, with `Uart`, `I2c`, `Spi`, `Pwm`, `Adc`, `Bitstream`, `Ws2812Pin`, `Storage` and `ConsolePort`); since Bluetooth LE step 8 `Ble` and `BleSerial` through ESP-IDF's NimBLE, alone or beside `Wifi` ([Bluetooth LE](docs/hardware/ble.md#the-esp32-c3-c6-and-c5-step-8); built, not yet tried on a board)
    - 🧪 `esp32c5-mini` ESP32-C5 Mini ([ESP32-C5](docs/targets/esp32c5.md)): 4 MB of flash, one USB-C port, a red LED on GPIO 23; `Wifi` and `Net` as on the DevKitC-1 (an ESP-IDF app); since Bluetooth LE step 8 `Ble` and `BleSerial` through ESP-IDF's NimBLE, alone or beside `Wifi` ([Bluetooth LE](docs/hardware/ble.md#the-esp32-c3-c6-and-c5-step-8); built, not yet tried on a board)
    - 🧪 `esp32c6-supermini` ESP32-C6 SuperMini ([ESP32-C6](docs/targets/esp32c6.md)): a 331 KB heap, the console on USB; its WS2812 RGB LED (GPIO 8) lit through the RMT (esp32c6-rgb-led); a program that uses `Wifi` or `Net` is built as an ESP-IDF app by itself ([ESP-IDF build](docs/targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5); wave 2 D2, proven in QEMU so far, with the peripherals above and `PulseCounter`); since Bluetooth LE step 8 `Ble` and `BleSerial` through ESP-IDF's NimBLE, alone or beside `Wifi` ([Bluetooth LE](docs/hardware/ble.md#the-esp32-c3-c6-and-c5-step-8); built, not yet tried on a board); `ThreadNetwork` through ESP-IDF's OpenThread, alone or beside `Wifi` and `Ble`, where one board can add another by a typed code (`AddWithCode`) ([Thread](docs/hardware/thread.md#on-the-esp32-c6); run in QEMU without the radio, not yet tried on a board); `Zigbee` through Espressif's Zigbee stack, alone or beside `Wifi` and `Ble`, not beside `ThreadNetwork` ([Zigbee](docs/hardware/zigbee.md#on-the-esp32-c6); run in QEMU without the radio, not yet tried on a board)
    - 🧪 `esp32c3-supermini` ESP32-C3 SuperMini ([ESP32-C3](docs/targets/esp32c3.md)): a 266 KB heap, the console on USB; a program that uses `Wifi` or `Net` is built as an ESP-IDF app by itself ([ESP-IDF build](docs/targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5); wave 2 D2, proven in QEMU so far); since Bluetooth LE step 8 `Ble` and `BleSerial` through ESP-IDF's NimBLE, alone or beside `Wifi` ([Bluetooth LE](docs/hardware/ble.md#the-esp32-c3-c6-and-c5-step-8); built, not yet tried on a board)
    - 🧪 `ch32v003-evt` WCH's evaluation board ([CH32V003](docs/targets/ch32v003.md)): 16 KB of flash, 2 KB of RAM
    - 🧪 `ch32v003-core` The black CH32V003F4P6 core board with USB-C ([CH32V003](docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core)): all 18 pins, no crystal, no LED a program can switch
  - **Xtensa**, through [Espressif's LLVM](docs/targets/esp32-esp32s3.md#setting-up-for-the-esp32-and-the-esp32-s3)
    - 🧪 `esp32-devkitc` ESP32-DevKitC V4 ([ESP32](docs/targets/esp32.md)): two LX6 cores; no LED a program can switch; a program that uses `Wifi`, `WifiAccessPoint` or `EspNow` is built as an ESP-IDF app by itself, as on the S3 ([ESP-IDF build](docs/targets/esp-idf.md#the-classic-esp32-esp32-devkitc-esp32-cam); `chipsharp setup -t esp32-devkitc --with-wifi`; wave 2 D1, proven in QEMU so far; since E2a `Pwm`, `Adc` (ADC1) and `Dac`; since E2b `Uart` (with `Close` and `DetectBaud`), `I2c`, `Spi`, `PulseCounter`, `Bitstream` and `Ws2812Pin`; since E3 `Storage` (Settings, StorageBlocks) and `ConsolePort`); since Bluetooth LE step 7 `Ble` and `BleSerial` through ESP-IDF's NimBLE, alone or beside `Wifi` ([Bluetooth LE](docs/hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble); built, not yet tried on a board; a Wi-Fi + BLE program has a 32 KB heap)
    - 🧪 `esp32-cam` AI-Thinker ESP32-CAM ([ESP32](docs/targets/esp32-cam.md)): a red LED on GPIO 33; the heap is its 4 MB of PSRAM and SRAM1; its OV2640 camera takes JPEG pictures (`Ov2640`), not yet tried on a real board; a card in its slot works on the chip's 4-bit SD bus (`SdCardSdio`) or an SPI bus (`SdCard`), not yet tried on a real board; `Wifi` as on the DevKitC (an ESP-IDF app; its PSRAM is not the heap then)
    - 🧪 `wt32-eth01` Wireless-Tag WT32-ETH01 (ESP32 + LAN8720A Ethernet): `Ethernet` and `Net` over the cable through ESP-IDF ([Ethernet](docs/hardware/ethernet.md); built, its code run in QEMU, not yet tried on a board)
    - 🧪 `olimex-esp32-poe` Olimex ESP32-POE (ESP32 + LAN8720A, Power over Ethernet): `Ethernet` and `Net` over the cable through ESP-IDF, Ethernet alone, not beside the radio ([Ethernet](docs/hardware/ethernet.md); built, its code run in QEMU, not yet tried on a board)
    - 🧪 `esp32s3-devkitc` ESP32-S3-DevKitC-1 ([ESP32-S3](docs/targets/esp32s3.md)): two LX7 cores, the console on both USB ports; a program that uses `Wifi`, `WifiAccessPoint` or `EspNow` is built as an ESP-IDF app by itself ([ESP-IDF build](docs/targets/esp-idf.md); install it once with `chipsharp setup -t esp32s3-devkitc --with-wifi`, about 0.8 GB; wave 1, proven in QEMU so far: Main in a task on core 1, with the console, clock, events, heap and try/catch as in the freestanding build; since wave 2 E1 also `Uart` (UART0–2 and the uart event), `I2c` and `Spi`; since E2a `Pwm`, `Adc` (ADC1) and `Adc.Temperature`; since E2b `PulseCounter`, `Bitstream` and `Ws2812Pin`; since E3 `Storage` (Settings, StorageBlocks), `ConsolePort`, and on the N16R8 the PSRAM as the heap); since Bluetooth LE step 7 `Ble` and `BleSerial` through ESP-IDF's NimBLE, alone or beside `Wifi` ([Bluetooth LE](docs/hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble); built, not yet tried on a board)
    - 🧪 `esp32s3-n16r8` USB-C ESP32-S3 N16R8 board ([ESP32-S3](docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)): 16 MB of flash; the heap is its 8 MB of octal PSRAM; its WS2812 on GPIO 48 lit through the RMT (esp32s3n16r8-rgb-led)
    - 🧪 `d1-mini` WEMOS D1 Mini ([ESP8266](docs/targets/esp8266.md)): a 56 KB heap; no analog input; its Wi-Fi radio is not driven
  - **x86-64**
    - 🏠 `host` your PC: a small Windows x64 program, checked against .NET
- **`padauk`**: ChipSharp's own Padauk code generator, assembler and linker, no SDCC: the flash chips' default (PFS154,
  PFS172, PFS122, PFS173), opt-in on the one-time programmable ones (`--backend own`); recursion and floats through C and
  SDCC for now ([Two back ends](docs/targets/pfs154.md#two-back-ends))
- **`c`**: C, compiled by [SDCC](docs/targets/pfs154-stm8s103.md) or by clang
  - **Padauk** (PDK13, PDK14, PDK15), one runtime and one set of examples (`examples/padauk-*`) for eight chips; the
    PMS chips' default, the flash chips' with `--backend sdcc`
    - 🧪 `pfs154-bare` the [PFS154](docs/targets/pfs154.md) on its own: 2K words of flash, 128 bytes of RAM, a console sent bit by bit on PA7
    - 🧪 `pfs172-bare` the [PFS172](docs/targets/pfs172.md) on its own: the PFS154's peer with its own pinout; discontinued
    - 🧪 `pfs122-bare` the [PFS122](docs/targets/pfs122.md) on its own: the PFS172's replacement
    - 🧪 `pms154c-bare` the [PMS154C](docs/targets/pms154c.md) on its own: the PFS154, one-time programmable
    - 🧪 `pms171b-bare` the [PMS171B](docs/targets/pms171b.md) on its own: one-time programmable, 96 bytes of RAM
    - 🧪 `pms152-bare` the [PMS152](docs/targets/pms152.md) on its own: one-time programmable, 80 bytes of RAM, one PWM output
    - 🧪 `pms150c-bare` the [PMS150C](docs/targets/pms150c.md) on its own: the PDK13 core, one-time programmable, 1K words and 64 bytes of RAM, no port B
    - 🧪 `pms150g-bare` the [PMS150G](docs/targets/pms150g.md) on its own: the PMS150C's successor (PDK13, one-time programmable, 1K words, 64 bytes of RAM, pull-lows), written by ChipSharp's own Easy PDK client, not easypdkprog
    - 🧪 `pfs173-bare` the [PFS173](docs/targets/pfs173.md) on its own: the PDK15 core, 3K words of flash and 256 bytes of RAM; discontinued
    - 🧪 `pfs154-bare-8mhz`, `pfs172-bare-8mhz`, `pfs122-bare-8mhz`, `pms154c-bare-8mhz`, `pms171b-bare-8mhz`, `pms152-bare-8mhz`, `pms150c-bare-8mhz`, `pms150g-bare-8mhz`, `pfs173-bare-8mhz` each chip at [8 MHz](docs/targets/pfs154.md#at-8-mhz), its console at 115200 baud for easypdkprog's run mode (`examples/padauk-hello`)
  - **STM8**
    - 🧪 `stm8s103-board` the blue STM8S103F3P6 board ([STM8S103](docs/targets/stm8s103.md)): 1 KB of RAM, no `double`
  - **x86-64**
    - 🏠 `host-c` your PC, through C and clang: the C backend checked against .NET

An [interpreter mode](docs/tools/interpreter-mode.md) (`--engine interpreter`; on the PC, `host-vm` and
`host-bytecode`) is experimental and frozen.

## Quick start

### What you need

The [.NET 10 SDK](https://dot.net), ChipSharp itself ([below](#install-chipsharp)), and the compilers and flashers of
the board you build for, which ChipSharp runs but does not carry. **`chipsharp setup -t <board>` installs those**, the
recommended way:

```powershell
chipsharp setup -t uno            # Zig, for the Arduino Uno (ChipSharp flashes it itself)
chipsharp setup -t pico --check   # only says which of the Pico's tools are there, and what the rest would download
```

It downloads each tool the board needs from its publisher, checks its SHA-256 before unpacking it, and unpacks it into
`%LOCALAPPDATA%\ChipSharp\tools`, where `chipsharp build` and `chipsharp flash` find it. A tool ChipSharp already finds
is left alone, no installer runs and the PATH is not changed. It names the USB drivers a board needs, which it does not
install. [Setting up the tools](docs/tools/setup.md) says what each board needs, how much it downloads (LLVM, which the
Arm and RISC-V boards and the PC share, is the big one: 859.5 MB) and how to use your own copies instead.

> [!NOTE]
> `chipsharp setup` comes with ChipSharp **0.2.0**, not yet released. 0.1.0, the version on nuget.org now, does not
> have it: with 0.1.0, install the tools by hand, from the table below. A build from source
> ([below](#or-build-it-from-source)) has it.

**By hand**, or with 0.1.0:

| Tool | What for |
|---|---|
| [.NET 10 SDK](https://dot.net) | Building ChipSharp and your programs |
| [LLVM](https://github.com/llvm/llvm-project/releases) (clang and ld.lld; `winget install LLVM.LLVM`) | Turning the program into native code. ChipSharp finds it in `C:\Program Files\LLVM\bin` or on the PATH, or set `CHIPSHARP_LLVM_BIN` to its `bin` folder |
| [Node.js](https://nodejs.org) 18 or later (optional) | Not to build, simulate or test: chipsim, built with ChipSharp, runs the Pico's, the RP2350 boards' and the AVR boards' programs, the tests' too. Only for the Node.js simulators chipsim is checked against, which stay as the reference new scenarios are recorded from, run by hand, once each: `cd tools\rp2040-sim; npm ci` (the Pico's), `cd tools\rp2350-sim; npm ci` (the RP2350-Zero's; it also needs git), `cd tools\avr-sim; npm ci` (the AVR boards') |
| [Zig](https://ziglang.org/download/) 0.17 or later | Only for the AVR boards (the Uno, the Nano, the Pro Micro, the ATtiny85): its clang and ld.lld have the AVR code generator LLVM's Windows builds lack (see [Arduino Uno](docs/targets/uno.md#setting-up-for-the-uno)) |
| avrdude (it comes with the [Arduino IDE](https://www.arduino.cc/en/software)) | With 0.1.0, to flash a real Uno or Nano (`chipsharp flash -t uno`, `-t nano`); a build from source flashes the AVR boards with its own flasher, [avr-serial](docs/tools/avr-serial.md), and runs avrdude only with `--flasher avrdude` ([Build, simulate and flash](docs/targets/uno.md#build-simulate-and-flash)) |
| [Espressif's LLVM](https://github.com/espressif/llvm-project/releases) (esp-clang, its esp-22.1.4 release) | Only for the Xtensa chips (the ESP32, the ESP32-S3, the ESP8266): LLVM's own releases have no Xtensa (see [Setting up for the ESP32 and the ESP32-S3](docs/targets/esp32-esp32s3.md#setting-up-for-the-esp32-and-the-esp32-s3)) |
| [esptool](https://github.com/espressif/esptool) (`py -m pip install esptool`) | Only for `chipsharp flash --flasher esptool`, the fallback to ChipSharp's own esp-rom on the Espressif boards (`chipsharp setup -t <board> --with-fallback`) |
| [wlink](https://github.com/ch32-rs/wlink) and a WCH-LinkE | Only with `--flasher wlink`: ChipSharp's own wch-link flashes the CH32V003 boards (`chipsharp flash -t ch32v003-evt` or `-t ch32v003-core`, see [Flashing the CH32V003](docs/targets/ch32v003.md#flashing-the-ch32v003)) |
| Other boards' tools | SDCC for the Padauk chips and the STM8S103, and nothing more to flash the STM32 boards, the STM8S103, the CH32V003, the Digispark, the AVR boards (USBASP too), the Padauk chips and the ESP boards: ChipSharp's own flashers (the outside tools with `--flasher <tool>` after `chipsharp setup -t <board> --with-fallback`); each board's page, linked from [the chip tree](#chips-and-boards), says what it needs |
| A Raspberry Pi Pico, an Arduino Uno or an Arduino Nano | Optional: the simulators and [Wokwi](https://wokwi.com) run the same `.uf2` and `.hex` |

ChipSharp is developed and tested on Windows; the PC target (`host`) makes Windows x64 programs.

### Install ChipSharp

ChipSharp is on nuget.org as three packages: [`ChipSharp`](https://www.nuget.org/packages/ChipSharp), the `chipsharp`
command, a .NET tool; [`ChipSharp.Hardware`](https://www.nuget.org/packages/ChipSharp.Hardware), which a program
references for the pins, timers and buses; and [`ChipSharp.Components`](https://www.nuget.org/packages/ChipSharp.Components),
the drivers of the parts:

```powershell
dotnet tool install -g ChipSharp
chipsharp --version
```

The tool has everything `chipsharp build` needs of its own inside (the target files, the chips' runtimes, the library
substitutes); the compilers and flashers of [What you need](#what-you-need) are installed apart. A new terminal may be
needed the first time, for the .NET tools folder to be on the PATH. `dotnet tool update -g ChipSharp`
takes a newer version; `dotnet tool uninstall -g ChipSharp` removes it.

A program that uses the chip's pins, timers or buses references the `ChipSharp.Hardware` package, and one that drives
parts (an LCD, a sensor, a servo) `ChipSharp.Components`, which brings `ChipSharp.Hardware` with it:

```powershell
dotnet add package ChipSharp.Hardware       # or ChipSharp.Components
```

```xml
<PackageReference Include="ChipSharp.Hardware" Version="0.2.0" />
```

### Or build it from source

```powershell
git clone https://github.com/ahmedseada/ChipSharp
cd ChipSharp
dotnet build -c Release
```

Then install the command as a .NET tool, so `chipsharp` works in any folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\install-tool.ps1
chipsharp targets list
```

The script packs `src\ChipSharp.Cli` into `artifacts\nupkg\ChipSharp.<version>.nupkg` (a local version,
`0.2.0-dev.<time>`), with the target files and the library inside, and installs that version with
`dotnet tool install --global`.

- Run it again after changing ChipSharp, to replace the installed one; `dotnet tool uninstall --global ChipSharp`
  removes it.
- Without installing, the command is `src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe`.
- The projects in `examples` reference `src\ChipSharp.Hardware` (and `src\ChipSharp.Components`) as project
  references, so they build with the libraries of the checkout; [Releasing](docs/contributing/releasing.md) says how
  the packages are made and published.

### Your first program, on the PC

```powershell
dotnet new console -n Hello
cd Hello
dotnet build -c Release
chipsharp build bin\Release\net10.0\Hello.dll
.\chipsharp-output\host\Hello.exe
```

It prints `Hello, World!`. `Hello.exe` is 4.5 KB and needs no .NET on the PC that runs it.

### The same program, on a Pico

```powershell
chipsharp build bin\Release\net10.0\Hello.dll -t pico
```

```
...\chipsharp-output\pico\Hello.uf2
flash 2.0 KB of 2048 KB (0.1%), RAM 16 bytes of 264 KB (stack 8 KB reserved)
```

On the Pico, `Console.Write` and `Console.WriteLine` go to UART0: GPIO 0 (TX), 115200 baud. With `-t pico-usb` they go
to the Pico's own USB port instead, a serial port Windows 10 and 11 need no driver for
([Targets](docs/targets/index.md#the-console-on-the-picos-own-usb-port)).

To use the pins, a project references the `ChipSharp.Hardware` package (`dotnet add package ChipSharp.Hardware`), or, in this repository, `src/ChipSharp.Hardware`, as the projects in `examples` do:

```csharp
using ChipSharp.Hardware;

Pin.Output(25);                 // the Pico's LED
while (true)
{
    Pin.Toggle(25);
    Timing.DelayMilliseconds(500);
}
```

```powershell
cd examples\pico-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoBlink.dll -t pico      # chipsharp-output\pico\PicoBlink.uf2
```

### Run it

- **In the simulator** (chipsim, ChipSharp's own simulator, in .NET, which a build from source has:
  `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), which prints every pin change and every line written to
  UART0, with the simulated time:

  ```powershell
  chipsim rp2040 chipsharp-output\pico\PicoBlink.uf2 --ms 3000
  ```

  - `--input 22=high@2500ms` drives an input pin from outside (a button pressed at 2.5 s).
  - `--uart0 file.bin` saves what UART0 sent.
  - `--send` and `--adc` type into a serial port and turn a knob (see
    [Hardware](docs/hardware/simulator.md#serial-ports-analog-inputs-and-pwm-in-the-simulator)).
  - `node tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoBlink.uf2 --ms 3000` prints the same, in rp2040js, the
    Node.js simulator chipsim's RP2040 is ported from and checked against ([The RP2040 and RP2350 in
    chipsim](docs/hardware/simulator.md#the-rp2040-and-rp2350-in-chipsim)).
- **In Wokwi** ([wokwi.com](https://wokwi.com), in the browser): start a new Raspberry Pi Pico project, replace its
  `diagram.json` with the example's (the traffic lights have one: the Pico, LEDs, displays, the button, and UART0 on the
  serial monitor), press F1 and pick "Upload Firmware and Start Simulation...", then choose the `.uf2`.
- **On a real Pico**: hold the BOOTSEL button while plugging it into USB, and copy the `.uf2` onto the `RPI-RP2` drive
  that appears; the Pico restarts and runs it.
  - `chipsharp flash bin\Release\net10.0\PicoBlink.dll -t pico` does both steps: it builds the program, then copies the
    `.uf2` to the drive named `RPI-RP2` (or the one `--port E:\` gives).
  - To see `Console` output, connect a 3.3 V USB-to-serial adapter (its RX to GPIO 0, GND to GND) at 115200 baud, or
    build for `pico-usb`, whose console is the Pico's own USB port; `chipsharp flash -t pico-usb` then reboots a running
    program into BOOTSEL through that port, so BOOTSEL is needed only the first time (not yet tried on a real Pico).

### On an Arduino Uno or Nano

With [Zig](docs/targets/uno.md#setting-up-for-the-uno) installed, the same `build` makes a `.hex` for the Uno:

```powershell
cd examples\uno-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoBlink.dll -t uno
```

```
...\chipsharp-output\uno\UnoBlink.hex
flash 1.2 KB of 31.5 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)
```

- **In the simulator:** `chipsim atmega328p chipsharp-output\uno\UnoBlink.hex --ms 3000`: chipsim is ChipSharp's own
  simulator, in .NET, which a build from source has (`src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`).
  `node tools\avr-sim\run.mjs chipsharp-output\uno\UnoBlink.hex --ms 3000` prints the same
  ([The AVR chips in chipsim](docs/hardware/simulator.md#the-avr-chips-in-chipsim)).
- **In [Wokwi](https://wokwi.com):** an Arduino Uno project, F1, "Upload Firmware and Start Simulation...", the `.hex`.
- **On a real Uno**, through its USB port: `chipsharp flash bin\Release\net10.0\UnoBlink.dll -t uno --port COM5`.

Everything about the Uno, its pins and what runs on it: [Arduino Uno](docs/targets/uno.md). An Arduino Nano is the same
chip: the same C# builds for it with `-t nano` (`examples\nano-blink` is this blink), and
[Arduino Nano](docs/targets/nano.md) says what differs.

## How it works

```
C# --Roslyn--> IL --ChipSharp--> TIR
                                  |
                                  +--LLVM--> .exe (the PC)
                                  |     \--> .elf --> .uf2 (RP2040, RP2350, nRF52840)
                                  |              +--> .bin (ESP32s, ESP8266, CH32V003)
                                  |              +--> .hex (AVR boards)
                                  |              +--> the .elf itself (STM32 boards)
                                  |
                                  +--padauk--> .hex (Padauk PFS154, PFS173: ChipSharp's own, no SDCC)
                                  |
                                  +--C--SDCC--> .hex (Padauk PMS150C and the OTP chips, STM8S103)
                                     \--clang--> .exe (the PC, host-c)
```

`dotnet build` turns your C# into IL, as for any .NET program. ChipSharp reads that IL, finds every method the program
uses, checks it against what the chip can do (`chipsharp check` names each place it cannot) and translates it into
TIR, its typed intermediate representation. A code generator writes TIR out as LLVM IR (`llvm`) or as C (`c`); clang
and ld.lld (or SDCC) compile it with the chip's runtime, written in C, into one program, and ChipSharp writes the image
the board takes: a `.uf2`, `.bin`, `.hex` or `.elf`, or an `.exe` on the PC. Every sample prints exactly what .NET
prints, and the tests compare programs, and thousands of library calls, with .NET's own results.

More: [How it works](docs/contributing/how-it-works.md), in the contributors' documentation.

## Documentation

The rest of the documentation is in [docs/index.md](docs/index.md): a page for each target, the language, the hardware and the parts, the tools, and how ChipSharp is built and tested.

## License

ChipSharp is copyright 2026 Ahmed Seada ([NOTICE](NOTICE)) and licensed under the [Apache License 2.0](LICENSE). The
parts it ships that others wrote (the runtime pieces compiled into every program among them) keep their own licenses:
see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
