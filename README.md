# ChipSharp

C# for microcontrollers. You write an ordinary C# program and build it with `dotnet build` as usual; ChipSharp then
compiles it ahead of time, through LLVM, into native code: a small `.exe` for your PC, a `.uf2` file for a Raspberry
Pi Pico, a `.bin` for an ESP32-C5, an ESP32, an ESP32-S3 or a WCH CH32V003, or a `.hex` file for an Arduino Uno or
Nano, a Padauk PFS154 or an STM8S103 (these two through C and SDCC). On the chip there is no operating system, no .NET
runtime and no interpreter: only your program, a small runtime written in C, and, when the program needs one, a heap
with a garbage collector. (An [interpreter mode](docs/tools/interpreter-mode.md), a VM that runs bytecode and takes
uploads without flashing, is there as an experiment.)

```
C# --Roslyn--> IL --ChipSharp--> TIR --LLVM--> .exe (PC)   or   .elf --> .uf2 (Pico), .bin (ESP32-C5, ESP32, ESP32-S3, CH32V003), .hex (Arduino Uno, Nano)
                                     \--C--SDCC--> .hex (Padauk PFS154, STM8S103)
```

Where it stands: milestones M0 to M3, M4 (the ESP32-C5), M5 (the WCH CH32V003), Xtensa (the ESP32 and the ESP32-S3;
these four chips simulated, not yet tried on a board), M6 (the Padauk PFS154 and the STM8S103, through C and SDCC) and
M7 (the Arduino Uno, and the Arduino Nano, the Uno's chip on a smaller board; the Uno tested on a real board with all
its examples, the Nano partly) are done. Numbers, structs, arrays,
spans, generics, text, interrupts, `Math`, `TimeSpan` and `DateTime` (with its text and a clock) work on every chip,
even one without a heap, such as the Uno, the Nano and the CH32V003 with their 2 KB of RAM; on a chip with a heap (the
Pico, the ESP32-C5, the ESP32, the ESP32-S3, the PC) so do classes, records, strings, interfaces, delegates and lambdas,
boxing, exceptions you throw and catch (`try`/`catch`, `when` filters, `finally`; ChipSharp's own checks caught as
.NET's exceptions) and the collections (`List<T>`, `Dictionary<TKey, TValue>`, ...). Every
sample prints exactly what .NET prints, on the PC and on a simulated Pico (and, when it makes no object, on a simulated
Uno and Nano), and the tests compare programs, and thousands of library calls, with .NET's own results.

**Contents:** [Quick start](#quick-start) · [Targets](docs/targets/index.md) · [Arduino Uno](docs/targets/uno.md) ·
[Arduino Nano](docs/targets/nano.md) · [PFS154 and STM8S103](docs/targets/pfs154-stm8s103.md) · [ESP32-C5](docs/targets/esp32c5.md) ·
[ESP32 and ESP32-S3](docs/targets/esp32-esp32s3.md) · [CH32V003](docs/targets/ch32v003.md) ·
[A new chip](docs/contributing/new-chip.md) ·
[What C# compiles today](docs/language/what-compiles.md) · [Known differences and gaps](docs/language/differences-and-gaps.md) ·
[Memory](docs/language/memory.md) · [Interrupts](docs/language/interrupts.md) · [Date and time](docs/language/date-and-time.md) · [Hardware](docs/hardware/index.md) ·
[Interpreter mode](docs/tools/interpreter-mode.md) · [The chipsharp command](docs/tools/chipsharp-command.md) ·
[Samples and examples](docs/tools/samples-and-examples.md) · [Tests](docs/contributing/tests.md) · [How it works](docs/contributing/how-it-works.md) · [Roadmap](docs/contributing/roadmap.md)

## Status by chip

| Chip | Board (target) | Backend and engine | Heap | What runs | Status | Page |
|---|---|---|---|---|---|---|
| RP2040 | Raspberry Pi Pico (`pico`, `pico-usb`), Pico W (`pico-w`) | `llvm`; the interpreter, with live upload | 224 KB | The whole language, with the heap and the garbage collector; the console on UART0, or the chip's own USB with `pico-usb` (a CDC serial port with the 1200-baud reset into BOOTSEL; not yet tried on a board), 2 serial ports, 4 analog inputs, 16 PWM outputs, 2 I2C and 2 SPI buses, bit streams on PIO (WS2812 strips on any pin) | M1 to M3 (done; M1 in the simulator) | [Pico and Pico W](docs/targets/pico.md), [Quick start](#the-same-program-on-a-pico) |
| RP2350 (Arm) | Waveshare RP2350-Zero (`rp2350-zero`, `rp2350-zero-usb`) | `llvm`; no interpreter | 480 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, UART0 as the console, or the board's USB-C port with `rp2350-zero-usb`, 2 serial ports, 2 I2C and 2 SPI buses, 4 analog inputs and the temperature sensor, 16 PWM outputs, and bit streams on PIO (the board's own WS2812 LED); on the ARMv7-M base (Cortex-M33; its time on TIMER0) | Done in code and in rp2350js (through the chip's own bootrom; all 20 conformance cases), not yet tried on a real board | [RP2350](docs/targets/rp2350.md) |
| ATmega328P | Arduino Uno (`uno`) | `llvm`, with the clang and ld.lld inside Zig; the interpreter, no live upload | none | What needs no heap: numbers, floats, structs, enums, arrays and spans, generics over values, text, `Math`, `TimeSpan`, `DateTime`, interrupts, all of `ChipSharp.Hardware` and the parts of `ChipSharp.Components` | M7 (done). Tested on a real board: all seven examples ran on a real Arduino Uno (December 2026). | [Arduino Uno](docs/targets/uno.md) |
| ATmega328P | Arduino Nano (`nano`, `nano-old-bootloader`) | As the Uno | none | What runs on the Uno; 30 KB of flash for the program, and A6 and A7 | M7 (done). Partly tested on a real board: most of its eight examples ran on a real Nano, none failed; the rest not yet run (December 2026). | [Arduino Nano](docs/targets/nano.md) |
| ATmega32U4 | Pro Micro, 5 V / 16 MHz (`promicro`) | `llvm`, with the clang and ld.lld inside Zig; no interpreter | none | What needs no heap, as on the Uno; the console on the chip's own USB (a CDC serial port, with the 1200-baud reset into Caterina), USART1 as a serial port, 9 analog inputs, 3 PWM outputs, I2C, SPI | Done in code and in the simulator (avr-sim, with a USB model); not yet tried on a real board | [ATmega32U4](docs/targets/atmega32u4.md) |
| ATtiny85 | Digispark (`digispark`) | `llvm`, with the clang and ld.lld inside Zig; no interpreter | none | What needs no heap, as on the Uno, in 6012 bytes; the console sent bit by bit on P0 (115200 baud, no input), I2C and SPI over the USI, 3 analog inputs and the temperature sensor, 2 PWM outputs (Timer1); flashed with micronucleus | Done in code and in the simulator (avr-sim); not yet tried on a real board | [ATtiny85](docs/targets/attiny85.md) |
| ATtiny85 | the chip on its own, 8 MHz (`attiny85`) | As the Digispark | none | As the Digispark, in 8 KB, the console on PB3; flashed through an Arduino Uno as ISP | Done in code and in the simulator (avr-sim); not yet tried on a real chip | [ATtiny85](docs/targets/attiny85.md) |
| Padauk PFS154 | The chip on its own (`pfs154-bare`) | `c`, through SDCC; no interpreter | none | C# without a heap and without `double`: pins, the timer and pin events, the clock, 2 PWM outputs; no console | M6 (done): in ChipSharp's simulator (chipsim), with no board planned | [PFS154](docs/targets/pfs154.md) |
| STM8S103F3 | The blue STM8S103F3P6 board (`stm8s103-board`) | `c`, through SDCC; the interpreter's loader, but a VM for any program does not fit | none | C# without a heap and without `double`: pins, events, the clock, the console on UART1, a serial port, I2C, SPI, 5 analog inputs, 3 PWM outputs | M6 (done) | [STM8S103](docs/targets/stm8s103.md) |
| ESP32-C5 | ESP32-C5-DevKitC-1 (`esp32c5-devkitc`) | `llvm`; the interpreter, with live upload (in chipsim) | 224 KB | The whole language, with the heap and the garbage collector; pins with pulls, events, timers, the clock, the console, a serial port, I2C, SPI, the ADC and PWM | M4 (done): simulated, not yet tried on a board | [ESP32-C5](docs/targets/esp32c5.md) |
| ESP32-C6 | ESP32-C6 SuperMini (`esp32c6-supermini`) | `llvm`; no interpreter | 320 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: the console on USB, a serial port, I2C, SPI, 7 analog inputs, the temperature sensor, 6 PWM outputs | ESP32-C6 (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32-C6](docs/targets/esp32c6.md) |
| ESP32-C3 | ESP32-C3 SuperMini (`esp32c3-supermini`) | `llvm`; no interpreter | 256 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: the console on USB (or UART0), a serial port, I2C, SPI, 5 analog inputs, the temperature sensor, 6 PWM outputs | ESP32-C3 (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32-C3](docs/targets/esp32c3.md) |
| CH32V003 | WCH's evaluation board CH32V003F4P6-R0-1v1 (`ch32v003-evt`) | `llvm`; the interpreter's loader, but a VM for any program does not fit | none | The language without a heap and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, a serial port, I2C1, SPI1, ADC1's eight inputs, PWM; `ChipSharp.Components`' drivers | M5 (done): simulated, not yet tried on a board | [CH32V003](docs/targets/ch32v003.md) |
| ESP32 | ESP32-DevKitC V4 (`esp32-devkitc`) | `llvm`, through Espressif's LLVM; the interpreter not tried | 128 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: 3 serial ports, 2 I2C and 2 SPI buses, 18 analog inputs, 16 PWM outputs | Xtensa (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32](docs/targets/esp32.md) |
| ESP32-S3 | ESP32-S3-DevKitC-1 (`esp32s3-devkitc`) | `llvm`, through Espressif's LLVM; the interpreter not tried | 256 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: the console on both USB ports, 3 serial ports, 2 I2C and 2 SPI buses, 20 analog inputs, the temperature sensor, 8 PWM outputs | Xtensa (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32-S3](docs/targets/esp32s3.md) |
| ESP8266 | WEMOS D1 Mini (`d1-mini`) | `llvm`, through Espressif's LLVM (`-mcpu=esp8266`, the call0 ABI); no interpreter | 56 KB | The whole language, with the heap and the garbage collector; pins, the timer, pin and uart events, the clock, the console on UART0 (both ways), a serial port, I2C, SPI and 8 PWM outputs in software; no analog input (read only through Espressif's closed PHY library), no Wi-Fi | Done in code, in QEMU's LX106 (the corpus) and in chipsim (the peripherals); not yet tried on a real board | [ESP8266](docs/targets/esp8266.md) |
| STM32F103C8 | Blue Pill, the USB-C ones too (`bluepill`) | `llvm`; the interpreter not tried | 12 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, a serial port, I2C1, SPI1, ADC1's ten inputs and the temperature sensor, 12 PWM outputs; on the ARMv7-M base (Cortex-M3/M4/M7) | ARMv7-M part A (done): in Renode, not yet tried on a real board | [Blue Pill](docs/targets/bluepill.md) |
| STM32F411CE | WeAct Black Pill, 25 MHz crystal (`blackpill-f411`) | `llvm`; the interpreter not tried | 96 KB | The whole language, with the heap and the garbage collector, floats in the FPU, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, a serial port, I2C1, SPI1, ADC1's ten inputs and the temperature sensor, 16 PWM outputs; on the ARMv7-M base (Cortex-M4F) | ARMv7-M, the STM32F411 (done): in Renode, not yet tried on a real board | [Black Pill](docs/targets/blackpill.md) |
| nRF52840 | nRF52840 SuperMini, the nice!nano v2's pinout (`nrf52840-supermini`) | `llvm`; the interpreter not tried | 224 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: pins with pulls, the pin event (GPIOTE), the delays, the clock and the timer event (TIMER1), UARTE0 as the console, a serial port, I2C (TWIM0), SPI (SPIM2), the SAADC's eight inputs and the temperature, 16 PWM outputs, all on any pins; a .uf2 for the board's UF2 bootloader; on the ARMv7-M base (Cortex-M4F) | ARMv7-M, the nRF52840 (done): in Renode, not yet tried on a real board | [nRF52840](docs/targets/nrf52840.md) |
| STM32H743VI | WeAct MiniSTM32H743, the H743-LCD (`weact-h743`) | `llvm`; the interpreter not tried | 512 KB (AXI SRAM) | The whole language, with the heap and the garbage collector, doubles in the FPU, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, a serial port, I2C1, SPI1 and SPI4, ADC1's 14 inputs (16 bits) and the temperature sensor, 16 PWM outputs; on the ARMv7-M base (Cortex-M7, fpv5-d16) | In Renode, not yet tried on a real board | [WeAct H743](docs/targets/h743.md) |
| PC | Windows x64 (`host`; `host-c`, through C; `host-vm`, in the VM) | `llvm`; `c`, compiled by clang; the interpreter | 256 MB | Every sample prints exactly what .NET prints | M0 (done) | [Targets](docs/targets/index.md) |

## Quick start

### What you need

| Tool | What for |
|---|---|
| [.NET 10 SDK](https://dot.net) | Building ChipSharp and your programs |
| [LLVM](https://github.com/llvm/llvm-project/releases) (clang and ld.lld; `winget install LLVM.LLVM`) | Turning the program into native code. ChipSharp finds it in `C:\Program Files\LLVM\bin` or on the PATH, or set `CHIPSHARP_LLVM_BIN` to its `bin` folder |
| [Node.js](https://nodejs.org) 18 or later | Only for the simulators, once each: `cd tools\rp2040-sim; npm ci` (the Pico's), `cd tools\avr-sim; npm ci` (the Uno's and the Nano's), `cd tools\rp2350-sim; npm ci` (the RP2350-Zero's; it also needs git) |
| [Zig](https://ziglang.org/download/) 0.17 or later | Only for the Arduino Uno and Nano: its clang and ld.lld have the AVR code generator LLVM's Windows builds lack (see [Arduino Uno](docs/targets/uno.md#setting-up-for-the-uno)) |
| avrdude (it comes with the [Arduino IDE](https://www.arduino.cc/en/software)) | Only for flashing a real Uno or Nano (`chipsharp flash -t uno`, `-t nano`, [below](docs/targets/uno.md#build-simulate-and-flash)) |
| [Espressif's LLVM](https://github.com/espressif/llvm-project/releases) (esp-clang, its esp-22.1.4 release) | Only for the ESP32 and the ESP32-S3: LLVM's own releases have no Xtensa (see [Setting up for the ESP32 and the ESP32-S3](docs/targets/esp32-esp32s3.md#setting-up-for-the-esp32-and-the-esp32-s3)) |
| [esptool](https://github.com/espressif/esptool) (`py -m pip install esptool`) | Only for flashing an ESP32-C5, ESP32 or ESP32-S3 board (`chipsharp flash -t esp32-devkitc`) |
| [wlink](https://github.com/ch32-rs/wlink) and a WCH-LinkE | Only for flashing a CH32V003 board (`chipsharp flash -t ch32v003-evt`, see [Flashing the CH32V003](docs/targets/ch32v003.md#flashing-the-ch32v003)) |
| A Raspberry Pi Pico, an Arduino Uno or an Arduino Nano | Optional: the simulators and [Wokwi](https://wokwi.com) run the same `.uf2` and `.hex` |

ChipSharp is developed and tested on Windows; the PC target (`host`) makes Windows x64 programs.

### Build ChipSharp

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

The script packs `src\ChipSharp.Cli` (`artifacts\nupkg\ChipSharp.<version>.nupkg`, with the target files and the
library inside) and installs it with `dotnet tool install --global`; run it again after changing ChipSharp to replace
the installed one (`dotnet tool uninstall --global ChipSharp` removes it). A new terminal may be needed the first time,
for the .NET tools folder to be on the PATH. Without installing, the command is
`src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe`.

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
([Targets](docs/targets/index.md#the-console-on-the-picos-own-usb-port)). To use the pins, a
project references `src/ChipSharp.Hardware`, as the projects in `examples` do:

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

- **In the simulator** (rp2040js, in Node.js): `node tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoBlink.uf2 --ms 3000`
  prints every pin change and every line written to UART0, with the simulated time. `--input 22=high@2500ms` drives
  an input pin from outside (a button pressed at 2.5 s), `--uart0 file.bin` saves what UART0 sent; `--send` and `--adc`
  type into a serial port and turn a knob (see [Hardware](docs/hardware/simulator.md#serial-ports-analog-inputs-and-pwm-in-the-simulator)).
- **In Wokwi** ([wokwi.com](https://wokwi.com), in the browser): start a new Raspberry Pi Pico project, replace its
  `diagram.json` with the example's (the traffic lights have one: the Pico, LEDs, displays, the button, and UART0 on the
  serial monitor), press F1 and pick "Upload Firmware and Start Simulation...", then choose the `.uf2`.
- **On a real Pico**: hold the BOOTSEL button while plugging it into USB, and copy the `.uf2` onto the `RPI-RP2` drive
  that appears; the Pico restarts and runs it. `chipsharp flash bin\Release\net10.0\PicoBlink.dll -t pico` does both
  steps: it builds the program, then copies the `.uf2` to the drive named `RPI-RP2` (or the one `--port E:\` gives). To
  see `Console` output, connect a 3.3 V USB-to-serial adapter (its RX to GPIO 0, GND to GND) at 115200 baud, or build
  for `pico-usb`, whose console is the Pico's own USB port; `chipsharp flash -t pico-usb` then reboots a running program
  into BOOTSEL through that port, so BOOTSEL is needed only the first time (not yet tried on a real Pico).

### On an Arduino Uno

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

Run it in the simulator (`node tools\avr-sim\run.mjs chipsharp-output\uno\UnoBlink.hex --ms 3000`), in
[Wokwi](https://wokwi.com) (an Arduino Uno project, F1, "Upload Firmware and Start Simulation...", the `.hex`), or put it
on a real Uno through its USB port: `chipsharp flash bin\Release\net10.0\UnoBlink.dll -t uno --port COM5`. Everything
about the Uno, its pins and what runs on it: [Arduino Uno](docs/targets/uno.md). An Arduino Nano is the same chip: the same
C# builds for it with `-t nano` (`examples\nano-blink` is this blink), and [Arduino Nano](docs/targets/nano.md) says what
differs.

## Documentation

The rest of the documentation is in [docs/index.md](docs/index.md): a page for each target, the language, the hardware and the parts, the tools, and how ChipSharp is built and tested.

## License

ChipSharp is copyright 2026 Ahmed Seada ([NOTICE](NOTICE)) and licensed under the [Apache License 2.0](LICENSE). The
parts it ships that others wrote (the runtime pieces compiled into every program among them) keep their own licenses:
see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
