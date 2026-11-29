# ChipSharp

C# for microcontrollers. You write an ordinary C# program and build it with `dotnet build` as usual; ChipSharp then
compiles it ahead of time, through LLVM, into native code: a small `.exe` for your PC, a `.uf2` file for a Raspberry
Pi Pico, a `.bin` for an ESP32-C5, an ESP32, an ESP32-S3 or a WCH CH32V003, or a `.hex` file for an Arduino Uno or
Nano, a Padauk PFS154 or an STM8S103 (these two through C and SDCC). On the chip there is no operating system, no .NET
runtime and no interpreter: only your program, a small runtime written in C, and, when the program needs one, a heap
with a garbage collector. (An [interpreter mode](#interpreter-mode-experimental), a VM that runs bytecode and takes
uploads without flashing, is there as an experiment.)

```
C# --Roslyn--> IL --ChipSharp--> TIR --LLVM--> .exe (PC)   or   .elf --> .uf2 (Pico), .bin (ESP32-C5, ESP32, ESP32-S3, CH32V003), .hex (Arduino Uno, Nano)
                                     \--C--SDCC--> .hex (Padauk PFS154, STM8S103)
```

Where it stands: milestones M0 to M3, M4 (the ESP32-C5), M5 (the WCH CH32V003), Xtensa (the ESP32 and the ESP32-S3;
these four chips simulated, not yet tried on a board), M6 (the Padauk PFS154 and the STM8S103, through C and SDCC) and
M7 (the Arduino Uno, and the Arduino Nano, the Uno's chip on a smaller board) are done. Numbers, structs, arrays,
spans, generics, text, interrupts, `Math`, `TimeSpan` and `DateTime` (with its text and a clock) work on every chip,
even one without a heap, such as the Uno, the Nano and the CH32V003 with their 2 KB of RAM; on a chip with a heap (the
Pico, the ESP32-C5, the ESP32, the ESP32-S3, the PC) so do classes, records, strings, interfaces, delegates and lambdas,
boxing, exceptions you throw (not yet catch) and the collections (`List<T>`, `Dictionary<TKey, TValue>`, ...). Every
sample prints exactly what .NET prints, on the PC and on a simulated Pico (and, when it makes no object, on a simulated
Uno and Nano), and the tests compare programs, and thousands of library calls, with .NET's own results.

**Contents:** [Quick start](#quick-start) · [Targets](#targets-what-a-chip-has) · [Arduino Uno](#arduino-uno) ·
[Arduino Nano](#arduino-nano) · [PFS154 and STM8S103](#pfs154-and-stm8s103-through-c-and-sdcc) · [ESP32-C5](#esp32-c5) ·
[ESP32 and ESP32-S3](#esp32-and-esp32-s3-xtensa) · [CH32V003](#ch32v003) ·
[A new chip](#a-new-chip-one-contract-one-suite-chips-as-data) ·
[What C# compiles today](#what-c-compiles-today) · [Known differences and gaps](#known-differences-from-net-and-gaps) ·
[Memory](#memory) · [Interrupts](#interrupts) · [Date and time](#date-and-time) · [Hardware](#hardware) ·
[Interpreter mode](#interpreter-mode-experimental) · [The chipsharp command](#the-chipsharp-command) ·
[Samples and examples](#samples-and-examples) · [Tests](#tests) · [How it works](#how-it-works) · [Roadmap](#roadmap)

## Quick start

### What you need

| Tool | What for |
|---|---|
| [.NET 10 SDK](https://dot.net) | Building ChipSharp and your programs |
| [LLVM](https://github.com/llvm/llvm-project/releases) (clang and ld.lld; `winget install LLVM.LLVM`) | Turning the program into native code. ChipSharp finds it in `C:\Program Files\LLVM\bin` or on the PATH, or set `CHIPSHARP_LLVM_BIN` to its `bin` folder |
| [Node.js](https://nodejs.org) 18 or later | Only for the simulators, once each: `cd tools\rp2040-sim; npm ci` (the Pico's), `cd tools\avr-sim; npm ci` (the Uno's and the Nano's) |
| [Zig](https://ziglang.org/download/) 0.17 or later | Only for the Arduino Uno and Nano: its clang and ld.lld have the AVR code generator LLVM's Windows builds lack (see [Arduino Uno](#setting-up-for-the-uno)) |
| avrdude (it comes with the [Arduino IDE](https://www.arduino.cc/en/software)) | Only for flashing a real Uno or Nano (`chipsharp flash -t uno`, `-t nano`, [below](#build-simulate-and-flash)) |
| [Espressif's LLVM](https://github.com/espressif/llvm-project/releases) (esp-clang, its esp-22.1.4 release) | Only for the ESP32 and the ESP32-S3: LLVM's own releases have no Xtensa (see [Setting up for the ESP32 and the ESP32-S3](#setting-up-for-the-esp32-and-the-esp32-s3)) |
| [esptool](https://github.com/espressif/esptool) (`py -m pip install esptool`) | Only for flashing an ESP32-C5, ESP32 or ESP32-S3 board (`chipsharp flash -t esp32-devkitc`) |
| [wlink](https://github.com/ch32-rs/wlink) and a WCH-LinkE | Only for flashing a CH32V003 board (`chipsharp flash -t ch32v003-evt`, see [Flashing the CH32V003](#flashing-the-ch32v003)) |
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

On the Pico, `Console.Write` and `Console.WriteLine` go to UART0: GPIO 0 (TX), 115200 baud. To use the pins, a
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
  type into a serial port and turn a knob (see [Hardware](#serial-ports-analog-inputs-and-pwm-in-the-simulator)).
- **In Wokwi** ([wokwi.com](https://wokwi.com), in the browser): start a new Raspberry Pi Pico project, replace its
  `diagram.json` with the example's (the traffic lights have one: the Pico, LEDs, displays, the button, and UART0 on the
  serial monitor), press F1 and pick "Upload Firmware and Start Simulation...", then choose the `.uf2`.
- **On a real Pico**: hold the BOOTSEL button while plugging it into USB, and copy the `.uf2` onto the `RPI-RP2` drive
  that appears; the Pico restarts and runs it. `chipsharp flash bin\Release\net10.0\PicoBlink.dll -t pico` does both
  steps: it builds the program, then copies the `.uf2` to the drive named `RPI-RP2` (or the one `--port E:\` gives). To
  see `Console` output, connect a 3.3 V USB-to-serial adapter (its RX to GPIO 0, GND to GND) at 115200 baud: the Pico's
  own USB port does not carry it.

### On an Arduino Uno

With [Zig](#setting-up-for-the-uno) installed, the same `build` makes a `.hex` for the Uno:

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
about the Uno, its pins and what runs on it: [Arduino Uno](#arduino-uno). An Arduino Nano is the same chip: the same
C# builds for it with `-t nano` (`examples\nano-blink` is this blink), and [Arduino Nano](#arduino-nano) says what
differs.

## Targets: what a chip has

A target file says what a chip or board is and has. Files inherit from each other, board → chip → architecture, so a
new board is a few lines of JSON:

| Target | What it is |
|---|---|
| `host` | Your PC: a Windows x64 console program, with no C runtime (inherits `x86_64`) |
| `host-c` | Your PC again, its programs written in C by the `c` code generator and compiled by clang: the C backend checked against .NET (inherits `host`) |
| `host-vm` | Your PC again, its programs run by ChipSharp's VM (the engine `interpreter`: the bytecode and the VM in C, `src/ChipSharp.Runtime.Vm`, linked with the windows-x64 runtime): the interpreter checked against .NET (inherits `host`) |
| `pico` | Raspberry Pi Pico: RP2040, 2 MB flash, LED on GPIO 25 (inherits `rp2040`, which inherits `armv6m`) |
| `pico-w` | Pico W: like the Pico, but its LED is wired to the Wi-Fi chip |
| `uno` | Arduino Uno: ATmega328P at 16 MHz, 32 KB flash, 2 KB RAM, LED on D13 (see [Arduino Uno](#arduino-uno); inherits `atmega328p`, which inherits `avr`) |
| `nano` | Arduino Nano: the Uno's ATmega328P (in its TQFP) at 16 MHz, 30 KB of flash for the program, 2 KB RAM, LED on D13, and two more analog inputs, A6 and A7; avrdude uploads at 115200 baud, to optiboot (see [Arduino Nano](#arduino-nano); inherits `atmega328p`) |
| `nano-old-bootloader` | A Nano with the old bootloader (ATmegaBOOT), as many clones have: the same, but avrdude uploads at 57600 baud (inherits `nano`) |
| `stm8s103-board` | The blue STM8S103F3P6 board: STM8 at 16 MHz, 8 KB flash, 1 KB RAM, LED on PB5, through C and SDCC (see [The STM8S103 board](#the-stm8s103-board); inherits `stm8s103f3`, which inherits `stm8`) |
| `pfs154-bare` | A Padauk PFS154 on its own at 2 MHz (IHRC / 8), through C and SDCC: 2K words of program memory, 128 bytes of RAM, LED on PA4 (see [The PFS154's runtime](#the-pfs154s-runtime); inherits `pfs154`, which inherits `pdk14`) |
| `esp32c5-devkitc` | Espressif ESP32-C5-DevKitC-1: ESP32-C5 (RISC-V, RV32IMAC, up to 240 MHz), 384 KB of SRAM, an RGB LED on GPIO 27; builds to a flashable `.bin` (see [ESP32-C5](#esp32-c5); inherits `esp32c5`, which inherits `riscv32`) |
| `ch32v003-evt` | WCH's CH32V003 evaluation board (CH32V003F4P6-R0-1v1): CH32V003 (RISC-V, RV32EC, 48 MHz), 16 KB flash, 2 KB SRAM, no heap; builds to a `.bin` of its flash, which wlink writes through a WCH-LinkE (see [CH32V003](#ch32v003); inherits `ch32v003`, which inherits `riscv32e`, which inherits `riscv32`) |
| `esp32-devkitc` | Espressif ESP32-DevKitC V4: ESP32 (two Xtensa LX6 cores, the program on core 0, 40 MHz as the ROM leaves it), 128 KB of IRAM and 192 KB of DRAM for the program (a 128 KB heap), 4 MB flash, no LED a program can switch; pins, events, timers, the clock, the console on UART0, three serial ports, two I2C and two SPI buses, 18 analog inputs and 16 PWM outputs; builds to two ESP images, which esptool flashes (see [ESP32 and ESP32-S3](#esp32-and-esp32-s3-xtensa); inherits `esp32`, which inherits `xtensa`) |
| `esp32s3-devkitc` | Espressif ESP32-S3-DevKitC-1: ESP32-S3 (two Xtensa LX7 cores, the program on core 0, 40 MHz as the ROM leaves it), 389.75 KB of SRAM for the program (a 256 KB heap), 8 MB flash, an RGB LED on GPIO 38; pins, events, timers, the clock, the console on both Micro-USB ports, three serial ports, two I2C and two SPI buses, 20 analog inputs, the temperature sensor and 8 PWM outputs; builds to two ESP images, which esptool flashes (see [ESP32 and ESP32-S3](#esp32-and-esp32-s3-xtensa); inherits `esp32s3`, which inherits `xtensa`) |
| `rp2040`, `atmega328p`, `pfs154`, `stm8s103f3`, `esp32c5`, `ch32v003`, `esp32`, `esp32s3`, `armv6m`, `avr`, `pdk14`, `stm8`, `riscv32`, `riscv32e`, `xtensa`, `x86_64` | Chips and architectures, for target files to inherit; not built for directly |

```
> chipsharp targets show pico
Target pico   (pico -> rp2040 -> armv6m)
  backend      llvm
  toolchain    clang
  runtime      rp2040
  triple       thumbv6m-none-eabi
  cpu          cortex-m0plus
  pointer size 4 bytes, little endian
  image        uf2
  flasher      uf2-copy
  memory
    flash      0x10000000  2 MB
    ram        0x20000000  264 KB
  capabilities hwMultiply=true, hwDivide=false, fpu=false, atomics=none, unalignedAccess=false, stackCheck=true, heap=224K, console=true, clock=true, romFloat=true, pullDown=true, consoleInput=true, uart=2, adc=4, pwm=16, i2c=true, spi=true
  pins         LED=25
  interrupts   timer=IRQ 1, pin=IRQ 13, uart=IRQ 26
```

The `"capabilities"` decide what a program may use on the chip:

| Capability | Meaning | `pico` | `esp32c5-devkitc` | `uno` | `nano` | `pfs154-bare` | `stm8s103-board` | `ch32v003-evt` | `esp32-devkitc` | `esp32s3-devkitc` | `host` | `armv6m` (a new chip, until its file says) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `heap` | The most RAM the heap may take, or `false` for none. Objects, kept strings, boxes, delegates and collections need one (see [Memory](#memory)) | 224 KB | 224 KB | none | none | none | none | none | 128 KB | 256 KB | 256 MB | none |
| `console` | Whether `Console.Write` has somewhere to go | UART0 | USB Serial/JTAG | USART0 | USART0 | none | UART1 | USART1 | UART0 | USB Serial/JTAG and UART0 | standard output | none |
| `consoleInput` | Whether `Console.Read` and `Console.ReadLine` have something to read | UART0 | USB Serial/JTAG | USART0 | USART0 | none | UART1 | USART1 | UART0 | USB Serial/JTAG and UART0 | not yet | none |
| `clock` | Whether a timer counts time for `DateTime.Now`, `Stopwatch`, `Environment.TickCount` and `Clock.Start` (see [Date and time](#date-and-time)) | the timer's microseconds | SYSTIMER's microseconds | Timer1's half microseconds | Timer1's half microseconds | T16's microseconds | TIM1's microseconds | SysTick's sixths of a microsecond | TIMG0's microseconds | SYSTIMER's microseconds | Windows' clock | none |
| `uart`, `adc`, `pwm` | How many serial ports, analog inputs and PWM outputs `ChipSharp.Hardware` can use (see [Hardware](#hardware)); `"pinFunctions"` lists their pins (and `"pinNames"`, the names check's messages give them: the Uno's D13, the STM8's and the CH32V003's PD1) | 2, 4, 16 | 1, 6, 6 | 1, 6, 5 | 1, 8, 5 (A6 and A7: analog inputs only) | 0, 0, 2 | 1, 5, 3 | 1, 8, 7 (the board's pins: 6 and 6) | 3, 18, 16 (the board's analog inputs: 12) | 3, 20, 8 (the board's analog inputs: 18) | none | none |
| `unalignedAccess` | Whether a word may be read at any address; without it `MemoryMarshal.Read` reads byte by byte and `MemoryMarshal.Cast` checks alignment | no | no | yes | yes | yes | yes | no | yes | yes | yes | no |
| `stackCheck` | The functions that can recurse check the stack, so a stack overflow says `Stack overflow.` instead of locking the core up | yes | yes | not yet | not yet | yes | yes | yes | yes | yes | (Windows' guard page) | yes |
| `narrowing` | Arithmetic in 8 or 16 bits where the values provably fit and the result is C#'s (see [Narrowing](#narrowing)); when not given, on for a chip with 2-byte pointers (the AVR) only | no | no | yes | yes | yes | yes | no | no | no | no | no |
| `i2c`, `spi` | Whether `I2c` and `Spi` have buses (see [Hardware](#hardware)); the file's `"i2c"` and `"spi"` give each bus's pins and clocks | 2 each | 1 each | 1 each | 1 each | none | 1 each | 1 each | 2 each | 2 each | none | none |
| `adcTemperature` | `false` where the chip has no temperature sensor: `chipsharp check` refuses `Adc.Temperature`. Not given: it has one (with `"adc"`) | yes | yes | yes | yes |  |  | no | no | yes |  |  |
| `pullDown` | Whether the chip has pull-down resistors: `Pin.Input(pin, Pull.Down)` (see [Pins](#pins)); every chip has pull-ups, and `chipsharp check` refuses a constant `Pull.Down` where this is false | yes | yes | no | no | no | no | yes | yes (not GPIO 34-39) | yes | no | no |
| `double64` | Whether the C a code generator writes has a 64-bit `double`; `false` where it is SDCC's (see [Limits of the two chips](#limits-of-the-two-chips)). Not given: true | yes | yes | yes | yes | no | no | yes | yes | yes | yes | yes |
| `vm` (not a capability: the engine `interpreter`'s settings) | The VM's stack (`"stack"`) for the program's frames, of the [interpreter mode](#interpreter-mode-experimental) (`--engine interpreter`, experimental); whether `--live-loader` builds a firmware for live upload (`chipsharp run --live`), and its heap (`"liveHeap"`) | 16 KB; live upload | 48 KB; live upload (in chipsim), a 96 KB heap | 1 KB; no live upload | 1 KB; no live upload | no interpreter | 512 bytes; the loader, but a VM for any program does not fit | 1 KB; the loader, but a VM for any program does not fit | not tried | not tried | 4 MB (`host-vm`) | none |
| `hwMultiply`, `hwDivide`, `fpu`, `atomics`, `romFloat` | Describe the chip; the code itself follows the file's `triple`, `cpu` and `clang` flags (soft float on `armv6m` and `avr`; the AVR's `mul` is 8 x 8 bits, so `hwMultiply` is false) |  |  |  |  |  |  |  |  |  |  |  |

The file also gives the memory regions, the link layout (`"link.stack"`: 8 KB on the Pico), the interrupts each
event uses (`"interrupts"` in `rp2040.json`), the clocks and speeds the chip makes (`"pwm.frequency"`, `"uart.baud"`,
the buses' `"frequency"`) and the pins that share a line of the pin event or a PWM timer (`"pinEvent.lines"`,
`"pwm.timers"`: the CH32V003's), which `check` holds the program's constants to. `chipsharp check -t <target>` and
`chipsharp build -t <target>` judge the program for that chip: on one without a heap or without a console, they name
each place that needs it (see [below](#when-chipsharp-check-says-no)). A new chip of a known architecture is a JSON
file plus its runtime; a CPU no code generator supported yet also needed a runtime for its architecture, as RISC-V did
(`riscv32`, for the ESP32-C5, and its E variant `riscv32e`, for the CH32V003) and Xtensa did (`xtensa`, for the ESP32
and the ESP32-S3, built with Espressif's LLVM, which the target's `"clang.llvm"` names).

## Arduino Uno

Milestone M7: the Arduino Uno's ATmega328P, an 8-bit AVR at 16 MHz with 32 KB of flash and 2 KB of RAM, is the target
`uno`. `chipsharp build -t uno` makes a `.hex` that runs on a real Uno (`chipsharp flash`), in Wokwi and in the
simulator in `tools\avr-sim`. 2 KB of RAM leaves no room for a heap, so the Uno runs what needs none (see
[On every chip, with no heap](#on-every-chip-with-no-heap)): numbers, floats, structs, enums, arrays and spans, static
tables, generics over values, record structs, tuples, nullables, fixed and printed text, `Math`, `TimeSpan`,
`DateTime` with its text and a clock, interrupts, all of `ChipSharp.Hardware` and the parts of `ChipSharp.Components`.
A program that makes objects is refused, place by place (see [What runs on the Uno](#what-runs-on-the-uno)).

### Setting up for the Uno

| What | Why, and where |
|---|---|
| [Zig](https://ziglang.org/download/) 0.17 or later | LLVM's release builds for Windows have no AVR code generator, so the target's toolchain, `zig`, runs the clang and ld.lld inside Zig (its LLVM 22 has one). Download the Windows zip and unpack it anywhere, e.g. `D:\Tools\zig`. ChipSharp finds `zig.exe` through `CHIPSHARP_ZIG` (the file or its folder), then `D:\Tools\zig\zig.exe`, then the PATH. The tests that need it are skipped, saying why, without it |
| The simulator | Node.js 18 or later, and once: `cd tools\avr-sim; npm ci` (avr8js 0.21.1, the simulator Wokwi is built on) |
| avrdude | Only to flash a real Uno. It comes with the [Arduino IDE](https://www.arduino.cc/en/software), whose copy ChipSharp finds (`%LOCALAPPDATA%\Arduino15\packages\arduino\tools\avrdude`), or [on its own](https://github.com/avrdudes/avrdude/releases): put its folder on the PATH, or set `CHIPSHARP_AVRDUDE` to `avrdude.exe` |

### Build, simulate and flash

```powershell
cd examples\uno-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoBlink.dll -t uno
```

```
...\chipsharp-output\uno\UnoBlink.hex
flash 1.2 KB of 31.5 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)
```

The program has 31.5 KB of flash: the Uno's bootloader (optiboot), through which a program is uploaded over USB,
keeps the last 512 bytes of the chip's 32 KB. The `.hex` is Intel HEX, what `llvm-objcopy -O ihex` writes: the
flash's contents, the starting values of the variables included.

- **In the simulator** (avr8js, in Node.js): `node tools\avr-sim\run.mjs chipsharp-output\uno\UnoBlink.hex --ms 3000`
  prints every pin change by its Uno name (`[   20.822 ms] D13 high`), every line written to USART0
  (`USART0: Hello`), and each PWM output as it is measured (`D9 PWM 50.00 Hz, duty 7.50% (1500.00 us high)`). It plays
  the rest of the circuit too: `--input D2=low@500ms` drives a pin from outside (a button between D2 and GND pressed at
  0.5 s); `--send "text\n@50ms"` types into USART0 and `--usart0 file.bin` saves what it sent; `--adc A0=2.5V` sets
  an analog input (`A1=512`, a reading; `temp=30C`, the chip's temperature; `@100ms`, from a time on); the Pico
  simulator's devices go on the Uno's buses ([below](#buses-in-the-simulator)): `--i2c 0:0x27=lcd1602`,
  `--i2c 0:0x68=ds1307` (`ds1307@2026-11-27T18:00:00`, `ds1307@halted`), `--spi 0=74hc595@D10` (its latch on D10). A
  run stops when the program has finished (it sleeps with interrupts off) or reaches a `break` (a fatal error, exit
  code 3).
- **In Wokwi** ([wokwi.com](https://wokwi.com), in the browser): start a new Arduino Uno project, replace its
  `diagram.json` with the example's, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and
  choose the `.hex`. Wokwi's serial monitor, under the circuit, is USART0. The examples' circuits name the Uno's pins
  as Wokwi's `wokwi-arduino-uno` does: `uno:13`, `uno:2`, `uno:A0`, `uno:5V`, `uno:GND.1` (the GND beside 13; `GND.2`
  and `GND.3` are beside `5V`).
- **On a real Uno**: plug it in by USB and run `chipsharp flash`, with the `.dll` (it builds the program first) or the
  `.hex`. It uploads the program through the Uno's USB port to its bootloader with avrdude, as the Arduino IDE does:

  ```
  > chipsharp flash bin\Release\net10.0\UnoBlink.dll -t uno --port COM5
  ...\chipsharp-output\uno\UnoBlink.hex
  flash 1.2 KB of 31.5 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)
  COM5: avrdude -c arduino -p atmega328p -P COM5 -b 115200 -D -U flash:w:...\chipsharp-output\uno\UnoBlink.hex:i
  COM5: written and verified; the uno runs it
  ```

  Without `--port` it takes the one serial port that looks like an Arduino's (Arduino's USB ids, or a clone's CH340,
  FT232R or CP210x chip), and otherwise lists the ports there are; Windows' Device Manager shows the Uno's under "Ports
  (COM & LPT)". Close the serial monitor first: avrdude needs the port. The flasher is the target's (`uno.json`:
  `"flasher": "avrdude"`, and `"avrdude"`: the programmer `arduino`, optiboot's STK500 protocol, at 115200 baud; the
  chip is the `"mmcu"`); a board with another bootloader sets its own (the old Nano's, `nano-old-bootloader.json`: `"baud": 57600`). When avrdude
  fails, the error says what is likely wrong (the port would not open, the bootloader did not answer, the chip is
  another) and shows avrdude's last lines.

### The Uno's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take the Uno's (Arduino's) numbers: 0 to 13 are D0 to D13, 14 to 19 are
A0 to A5. `chipsharp check -t uno` names them as the headers do, and refuses a pin, a second port or bus, or a clock
the Uno does not have: `pin 4 (D4) cannot be UART0's TX on the target 'uno' ... UART0's TX can be pin 1 (D1).`

| Pin | Header | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0, 1 | D0, D1 | The serial port, USART0: RX and TX, the console's while the program runs |
| 2, 3 | D2, D3 | Edge interrupts of their own for `Pin.Watch...` (INT0, INT1); D3 is a PWM output (Timer2) |
| 4, 7, 8 | D4, D7, D8 | |
| 5, 6 | D5, D6 | PWM outputs (Timer0) |
| 9 | D9 | A PWM output timed to the half microsecond (Timer1): the pin for a servo |
| 10 | D10 | SPI's usual chip select (an output, high, once `Spi.Open` runs); no PWM output: its timer output is the timer event's |
| 11, 12, 13 | D11, D12, D13 | SPI's TX (MOSI), RX (MISO) and SCK; D11 is a PWM output (Timer2), D13 the LED "L" |
| 14 to 17 | A0 to A3 | Analog inputs (`Adc`) |
| 18, 19 | A4, A5 | Analog inputs; the I2C bus, SDA and SCL (bus 0) |

`Pin.Input(pin)` leaves a pin high impedance, with no pull-up, as on every chip. A button between a pin and GND, the
usual Arduino wiring (`INPUT_PULLUP`), asks for the pull-up: `Pin.Input(pin, Pull.Up)` sets the pin's bit of its port's
PORT register (PORTB for D8 to D13, PORTC for A0 to A5, PORTD for D0 to D7), as `examples/uno-button` does. A button to
5 V needs a resistor to GND instead: the ATmega328P's pins have no pull-down, so `Pull.Down` is refused (`"pullDown":
false`).

```csharp
Pin.Input(2, Pull.Up);     // D2's pull-up on: high until the button takes it to GND
Pin.WatchFalling(2);       // the [Interrupt(Event.Pin)] method runs at each press
```

### The chip's timers, clock and buses

The runtime is two, as the Pico's: `avr` for any AVR chip (start-up, the vector table, the 8-bit math helpers, float in
software, the failure stop) and `atmega328p` for the chip at 16 MHz (pins, the clock, the events, USART0, the TWI,
SPI, the ADC, PWM).

- **Interrupts**: `Pin.Watch...` on D2 and D3 uses INT0 and INT1, whose edges the chip keeps; on every other pin the
  pin change interrupt of its port, whose handler compares the levels and runs the `[Interrupt(Event.Pin)]` method for
  the edges watched (a pulse shorter than a few microseconds may pass unseen). Each event's interrupt comes through the
  runtime, which checks that the event happened and then calls the method, within some 50 microseconds
  (`"interrupts"` in `atmega328p.json`: numbers past the chip's vectors, as the Pico's uart event).
- **Timers and the clock**: Timer1 counts half microseconds (16 MHz / 8) for the clock, the delays and the timer event
  (its compare B), so the three keep the same time: `Timing.EveryMilliseconds(40)` comes every 40 ms to the
  microsecond, and a delay takes what it is given and a few microseconds more for the call. With the count of its
  rounds it makes 48 bits of half microseconds since start-up (they go round after 4.4 years): `Stopwatch` (1 MHz, as
  on the Pico), `Environment.TickCount` and `DateTime.Now` (from 1 January 2000, or the date `Clock.Start` gives) read
  it. Timer0 and Timer2 make the other PWM outputs.
- **The console** is USART0 on D1 (TX) and D0 (RX) at 115200 baud: 117647 really, 2.1% fast, with U2X as the Arduino
  core's `Serial.begin(115200)` has it, which the Arduino IDE's serial monitor and the USB chip take. A byte goes out
  when the one before has (no send buffer, no RAM taken); `Console.Read` and `Uart.Open(0, 1, 0, baud)` (489 to
  2000000 baud) receive into a buffer of 64 bytes, filled by the receive interrupt, as the Arduino core's. A failure
  prints .NET's message there, then stops.
- **I2C** (`I2c`) is the TWI, bus 0, SDA on A4 and SCL on A5, with their pull-ups on: 490 Hz to 400 kHz, the nearest
  at or below the frequency (100 and 400 kHz exactly), the same `true` and `false` as on the Pico (no answer, a refused
  byte, a bus held for longer than a byte's limit), a repeated start for `WriteRead`.
- **SPI** (`Spi`) is bus 0, SCK on D13, TX (MOSI) on D11, RX (MISO) on D12, modes 0 to 3, at 16 MHz / 2, 4, 8, ...,
  128 (8 MHz to 125 kHz), the fastest at or below the frequency. D10 (SS) becomes an output, high, as the Arduino
  core's `SPI.begin` makes it: as an input that goes low it would make the chip a device; it is the usual chip select.
- **Analog inputs** (`Adc`) are A0 to A5, read in the chip's own 10 bits, 0 to 1023 against the 5 V supply (AVcc), as
  Arduino's `analogRead` reads them: `Adc.Read` is the chip's range (the Pico's is 0 to 4095), and `Adc.Volts` the
  volts on both (reading * 5 / 1024 here). A reading takes 104 microseconds, with interrupts on (a handler that reads
  one meanwhile gets its own); `Adc.Temperature` is the chip's sensor against its 1.1 V, by the datasheet's typical
  readings (352 at 25 °C, 1.28 a degree), up to 10 degrees off. A4 and A5 are the I2C bus's while it is open.
- **PWM** (`Pwm`) is on D3, D5, D6, D9 and D11. D5 and D6 are Timer0's, D3 and D11 Timer2's: 8-bit timers, so a few
  frequencies, the nearest to the one asked for, from 30.6 Hz to 62.5 kHz (Timer0: 62500, 31373, 7813, 3922, 977,
  490, 244, 123, 61 and 31 Hz; Timer2 also 1953, 980, 488 and 245), a timer's two pins at its one frequency, the duty
  cycle in 256 steps (255 phase correct). Timer1 is the clock's, counting half microseconds for ever, so D9 is made by
  its compare A, which sets and clears the pin at the very count of each edge while its interrupt sets the next: any
  frequency from 1 Hz to 10 kHz, the duty cycle to the half microsecond, the pin for a servo (`Pwm.Output(9, 50)` and
  `Pwm.PulseMicroseconds(9, 1500)` are 20 ms and 1.5 ms exactly; on Timer0 and Timer2, 50 Hz would be 61 Hz in 64 us
  steps). A pulse or a gap shorter than 20 us is not made on D9 (the pin stays low, or high), and a long interrupt
  handler of the program's delays the edge after it. A new frequency (`Pwm.Output` again while it runs), pulse or duty
  cycle on D9 takes effect when the period that runs ends, so a tune changes note with no short pulse and no stop
  first; `Pwm.Output` again on D3, D5, D6 or D11 waits for the pin's pulse to end. D10, Timer1's compare B, is the
  timer event's, and no PWM output.
- **ChipSharp.Components** runs as it is: `Lcd` on A4 and A5 (a 5 V LCD needs no level shifter on the Uno),
  `SevenSegment` on any pins, `Ds1307`, and a 74HC595's patterns over SPI.

### What runs on the Uno

On the simulated Uno, every sample and every program of the test corpora that makes no object prints exactly what
.NET prints (numbers, floats and their text, structs, enums, `ref`, arrays on the stack and in static fields,
constant tables, spans, generics over values, tuples, record structs, nullables, fixed and printed text, `TimeSpan`,
`DateTime`, `Math`), and where .NET throws it says .NET's message. Those that make objects are refused, place by place,
as the Uno has no heap; here the Pico traffic light written with classes (`examples/pico-traffic-light-m3`), first
lines:

```
error: PicoTrafficLightM3.dll uses 9 C# features that ChipSharp does not compile yet (54 places):
  generics over classes (a class, an interface, object or an array as a type argument) need a heap, and the target 'uno' (2 KB RAM) has no heap: 31 places in the top-level statements (IL_0000, IL_0012 and IL_0024), ... Use numbers, bools, enums and structs as type arguments: ChipSharp makes the code once for each.
  creating objects (new ...) needs a heap, and the target 'uno' (2 KB RAM) has no heap: 5 places in the top-level statements (IL_000d, IL_001f, IL_002a and 2 more). Use structs and static methods.
  ...
```

`examples/uno-traffic-light` is the same traffic light written with no heap (record structs in static tables, a
struct, static classes, a method for the event, literals and numbers on the LCD), and prints the same.

What things take of the 31.5 KB of flash and the 2 KB of RAM:

| Program | Flash | RAM |
|---|---|---|
| A blink (`Pin.Output`, `Pin.Toggle`, `Timing.DelayMilliseconds`) | 1.2 KB | 17 bytes |
| A few chars to the console | 1.4 KB | 30 bytes |
| A serial echo (`Uart.Open`, `Console.Read`, `Uart.WriteByte`), the receive buffer's 64 bytes among its RAM | 2.9 KB | 90 bytes |
| A 74HC595 over SPI | 3.8 KB | 20 bytes |
| `Lcd` showing a line and a number | 5.8 KB | 76 bytes |
| A servo sweep on D9; with a potentiometer on A0 and the angle on the console (`examples/uno-servo`) | 5.9 KB; 9.2 KB | 48; 98 bytes |
| The time from a `Ds1307` into `Clock.Start` | 5.5 KB | 42 bytes |
| The traffic light with an LCD, a 7-segment display and a button (`examples/uno-traffic-light`) | 13.0 KB | 136 bytes |
| The date and the time on an LCD, `TryFormat` with names of days and months (`examples/uno-lcd-clock`) | 23.9 KB | 96 bytes |
| The samples `Square`, `Structs`, `Spans` and `TrafficLights` | 1.7, 2.4, 5.5 and 8.2 KB | 20, 32, 66 and 68 bytes |
| The samples `PrintedText`, `FloatMath` and `TimeSpans` | 13.4, 17.1 and 22.1 KB | 70, 20 and 23 bytes |

### Limits on the Uno

- **No heap**: 2 KB of RAM, 512 bytes of it the stack's. Classes, strings that are kept, boxes, delegates and lambdas,
  collections, `throw` and `Console.ReadLine` (which makes a string; read char by char with `Console.Read`) are
  refused by `chipsharp check -t uno` and `build`, place by place, each with what to write instead.
- **31.5 KB of flash**: doubles are in software, and compiler-rt's add, multiply and divide take 3 to 4 KB each on an
  AVR, so `MathFunctions`, a program of every member of `DateTime`, and `Math.Sin`, `Cos`, `Tan`, `Atan2`, `Asinh`,
  `Acosh`, `Log`, `Log2` and `Pow` with the text of doubles do not fit (each gives the PC's bits all the same, on an AVR
  core of 64 KB); a program too large is refused by the memory report, with both sizes. Floats and doubles cost time
  too: every operation of theirs is a call into that software arithmetic.
- **`nint` and `nuint` are 16 bits**, the AVR's addresses (-123456 does not fit), and **a struct has no padding**:
  nothing is aligned on an AVR, so `struct { byte; ushort; int; }` takes 7 bytes, where the Pico and .NET take 8
  (see [differences](#where-a-program-behaves-differently)).
- **PWM** on five pins only: D5 and D6 share Timer0's frequency, D3 and D11 Timer2's, both a few frequencies only; D9
  is exact, 1 Hz to 10 kHz; D10 is no PWM output. `Pin 6 shares Timer0 with pin 5, which runs at 1000 Hz, ...`
- **The ADC** reads 0 to 1023 against 5 V (`Adc.Volts` gives the volts as on the Pico).
- **One** serial port, one I2C bus and one SPI bus; the console's port is D0 and D1.
- **No stack check yet**: a recursion with no end grows the stack into the static fields and the program goes wrong,
  where the Pico says `Stack overflow.` and stops.

### How it works on an AVR

- **The code**: the `llvm` code generator writes the AVR's data layout (2-byte pointers, nothing aligned; C#'s `int`
  stays 32 bits, `long` and `double` 64), and keeps every constant in flash, none of it copied to the 2 KB of RAM: the
  literals, tables, spans of constant data, enum and date names. The AVR reads flash only with its own instruction
  (LPM), so an address of flash data has bit 15 set (0x8000 plus its flash address: RAM's addresses never have it); a
  read whose address the compiler cannot place tests the bit, the others read flash or RAM straight away. The runtime
  reads what the program hands it so too. The capability `"separateFlash": false` keeps constants as ordinary data
  instead, which start-up copies to RAM, as avr-gcc does without `PROGMEM`. The runtime's C takes C#'s `int`, `char`
  and `bool` as 32 bits (C's `int` has 16 on an AVR) and keeps its own text and tables in flash, `Math`'s tables
  (22 KB) too.
- **8-bit arithmetic**: an `int` takes four of the AVR's registers and four instructions for every addition, and C#
  makes nearly everything an `int`, loop counters and bytes on IL's stack included; so on the AVR ChipSharp does the
  arithmetic in 8 or 16 bits wherever it proves the values fit and the result is C#'s ([narrowing](#narrowing)). The
  samples' code takes 5% less flash, loops of counters and small numbers up to half less (ForLoops: 310 bytes instead
  of 588).
- **What LLVM 22 gets wrong on an AVR**, and is kept from: a copy of LLVM's own from flash (a loop over a table made
  into `memcpy`, which would read RAM), so `memcpy` and `memmove` are no builtins in the program; a call that passes
  arguments on the stack from a function without a frame pointer, which sets the stack up through r31:r30 while it may
  hold a value, so such a function gets one (a byte of stack); and, in a function of thousands of instructions with
  hundreds of bytes spilled, its register allocation may spill a stale byte of a register pair (the machine verifier
  says "Using an undefined physical register"): so a function with a loop and more than 100 instructions is never
  inlined on an AVR (LLVM would merge every function called once into its caller), and the target turns LLVM's
  machine-sink pass off (`-mllvm -disable-machine-sink` in `avr.json`), where it showed in one such function too. LLVM
  itself is not changed. Each of these has a test on the Uno.
- **Zig**: the clang inside Zig compiles the runtime's C and the program's LLVM IR with `-mcpu=atmega328p
  -mmcu=atmega328p` (both: `-mmcu` alone would be the generic avr2, without `mul`, `jmp` and `movw`), and its ld.lld
  links them with the target's linker script.

### Examples for the Uno

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t uno` in their folders, or flashed with
`chipsharp flash ... -t uno`; each has a `diagram.json` for Wokwi.

| Example | What it does | Uno |
|---|---|---|
| `uno-blink` | Blinks the LED "L" (D13) with a delay loop; in Wokwi, an LED on D13 and the GND beside it blinks with it | 1.2 KB, 17 bytes of RAM |
| `uno-timer-blink` | Blinks the LED "L" from the timer event (Timer1), while `Main` does nothing; the same circuit | 1.6 KB, 26 bytes of RAM |
| `uno-button` | A button between D2 and GND toggles the LED "L" through the pin event (INT0, falling edges); `Pin.Input(2, Pull.Up)` turns D2's pull-up on, so the button needs no resistor | 1.6 KB, 26 bytes of RAM |
| `uno-serial` | A count on the console (USART0, 115200 baud) every second, and what is typed into it sent straight back (`Uart.Available`, `ReadByte`, `WriteByte`); in Wokwi, the serial monitor under the Uno | 5.0 KB, 134 bytes of RAM |
| `uno-traffic-light` | The Pico traffic light with an LCD brought to the Uno, with no heap: one signal (A0, A1, A2) for two lanes, the turn's countdown on a 7-segment display (D3, D4, D7 to D11, `SevenSegment`), a 16x2 LCD on I2C (`Road 1   turn 8s`, `green         4s`), a button on D2 that cuts a green short, the LED "L" blinking from the timer event; over the serial port exactly what the Pico's traffic lights print, line for line | 13.0 KB, 136 bytes of RAM |
| `uno-lcd-clock` | The date and the time on a 16x2 LCD, once a second, from a DS1307 read at start-up (`Clock.Start(Ds1307.Read())`) or a date it sets a halted one to; `TryFormat` into a span for `Lcd.Line`; both on I2C (A4, A5) | 23.9 KB, 96 bytes of RAM |
| `uno-servo` | A servo on D9 follows a potentiometer on A0 (`Adc.Read`, then `Pwm.PulseMicroseconds` of 1 to 2 ms at 50 Hz), and each change of 5 degrees goes to the console | 9.2 KB, 98 bytes of RAM |

The circuits are wired directly (Wokwi needs no resistors; a real LED or segment needs one of 220 ohm), with no wire
across a part: the LEDs' and the display's commons on GND, the button between D2 and GND, the LCD in I2C mode and the
DS1307 on 5V, the servo and the knob on 5V. Where two parts' pins come in another order than the Uno's (an LCD's SDA
above its SCL, A4 to the left of A5), two wires cross each other. In the simulator they all run as the tests run them
(`node tools\avr-sim\run.mjs ...`, as each `Program.cs` says): the traffic light with
`--input D2=low@2500ms --input D2=high@2700ms --i2c 0:0x27=lcd1602`, the clock with `--i2c 0:0x27=lcd1602
--i2c 0:0x68=ds1307`, the servo with `--adc A0=2.5V`.

## Arduino Nano

The classic Arduino Nano (v3) is the Uno's chip at the Uno's clock: an ATmega328P, in its 32-pin TQFP
(ATmega328P-AU), at 16 MHz. What [Arduino Uno](#arduino-uno) says holds for it (the runtime, the pins and their
numbers, the timers, the console, the buses, the simulator), and the Uno's tests run on it too: the conformance suite
and the corpora, through llvm and in the VM. What differs is in its two board files, `nano.json` and
`nano-old-bootloader.json`, both from Arduino's AVR core (`boards.txt`, the variant `eightanaloginputs`):

| | `nano` | `nano-old-bootloader` | `uno`, beside them |
|---|---|---|---|
| Arduino's menu | Arduino Nano, ATmega328P | Arduino Nano, ATmega328P (Old Bootloader) | Arduino Uno |
| Bootloader, and avrdude's speed | optiboot, 115200 baud | ATmegaBOOT, 57600 baud | optiboot, 115200 baud |
| Flash for the program | 30 KB (30720 bytes) | 30 KB (30720 bytes) | 31.5 KB (32256 bytes) |
| Analog inputs | A0 to A7: 14 to 21 | A0 to A7: 14 to 21 | A0 to A5: 14 to 19 |
| USB serial chip | FTDI FT232RL (Arduino's), WCH CH340G (most clones) | the same | ATmega16U2 |

- **The same pins as the Uno**: D0 to D13 are 0 to 13 and A0 to A5 14 to 19 on both, with the same jobs (the console
  on D0 and D1, INT0 and INT1 on D2 and D3, PWM on D3, D5, D6, D9 and D11, SPI on D10 to D13, I2C on A4 and A5, the LED
  "L" on D13), so a program for the Uno is a program for the Nano: the Uno's examples are the Nano's as they are
  ([below](#examples-for-the-nano)).
- **30 KB with either bootloader**: optiboot takes 512 bytes, but the Nano's fuses keep a 2 KB boot section (high
  fuse 0xDA) that the bootloader cannot write, so Arduino gives a Nano's program 30720 bytes with both
  (ArduinoCore-avr's pull request 546 says why it stays so). `chipsharp build -t nano` checks against that:
  `flash 1.2 KB of 30 KB (3.9%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)` for `uno-blink`. Of the corpora,
  every program the Uno runs through llvm runs on the Nano too; in the VM ([interpreter mode](#interpreter-mode-experimental))
  two that fit the Uno's 31.5 KB do not fit the Nano's 30 (`Chips/Floats` needs 31.3 KB with the VM, `Tuples/Basics`
  30.7 KB).
- **A6 and A7** are the TQFP's ADC6 and ADC7, numbered after A5 as Arduino numbers them: 20 and 21. They are analog
  inputs and nothing else: in no port, so no digital input or output, no pull-up, no pin change interrupt.
  `Adc.Input(20)` and `Adc.Read(21)` read them, 0 to 1023 against 5 V as A0 to A5; `chipsharp check -t nano` refuses
  them for `Pin`, `Pin.Watch` and `Pwm` (`pin 20 (A6) cannot be a pin a program uses on the target 'nano'` ... `A pin a
  program uses can be pins 0 to 19 (D0 to A5).`), and `-t uno`, whose DIP has neither, refuses 20 and 21 for all four
  (`GPIO 20 cannot be an analog input on the target 'uno'`). The simulator sets them as the others: `--adc A6=1V`
  (which `Adc.Read(20)` reads as 204). `examples/nano-analog` reads both.
- **Flashing**: `chipsharp flash ... -t nano` runs avrdude as for the Uno, at the bootloader's speed
  (`avrdude -c arduino -p atmega328p -P COM7 -b 115200 -D -U flash:w:...:i`; `-b 57600` for `-t nano-old-bootloader`).
  Without `--port` it finds the board by its USB serial chip, the FT232RL (USB 0403:6001) or the CH340G (1a86:7523),
  as it finds an Uno; that chip's DTR line resets the ATmega328P into its bootloader, as on the Uno. On Windows a
  CH340G needs WCH's driver first.
- **Wokwi** has the board as `wokwi-arduino-nano`, and loads the `.hex` as it does the Uno's. Each of the Nano's
  examples has a circuit on it (`diagram.json`), wired directly; none has been tried in Wokwi yet. (Wokwi's Nano part
  names D0 TX and D1 RX in its metadata, the other way round from the board: a circuit wires its pins by their names,
  `nano:0` and `nano:1`, and these wire neither.)

### The two bootloaders

A Nano's bootloader is what avrdude talks to through the USB serial chip, and the two speak at different speeds: the
Nanos Arduino has made since it moved them to optiboot have optiboot (`-t nano`, 115200 baud); older ones, and many
clones, ATmegaBOOT (`-t nano-old-bootloader`, 57600 baud). Nothing on the board says which; to tell, flash with
`-t nano` first:

```
> chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano
```

When the bootloader does not answer at 115200 baud, `flash` says so (`did not answer as its bootloader should`) and
shows avrdude's last lines; the Nano then likely has the old bootloader, and `-t nano-old-bootloader` uploads the same
`.hex` at 57600 baud. A Nano that the Arduino IDE uploads to only with "Processor: ATmega328P (Old Bootloader)" has it
too. The program is the same either way: the bootloader decides only avrdude's speed, and both leave it 30 KB. The
console is the program's own, 115200 baud with either.

### Examples for the Nano

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t nano` in their folders, or flashed with
`chipsharp flash ... -t nano` (`-t nano-old-bootloader` for the old bootloader); each has a README (what it does, its
wiring on the Nano's headers, the commands, the simulator's run) and a `diagram.json` for Wokwi, not tried in Wokwi yet.
The sizes are `chipsharp build -t nano`'s, of the Nano's 30 KB of flash and 2 KB of RAM.

| Example | What it does | Nano |
|---|---|---|
| `nano-blink` | Blinks the LED "L" (D13) with a delay loop | 1.2 KB, 17 bytes of RAM |
| `nano-timer-blink` | Blinks the LED "L" from the timer event (Timer1), while `Main` does nothing | 1.6 KB, 26 bytes of RAM |
| `nano-button` | A button between D2 and GND toggles the LED "L" through the pin event (INT0, falling edges), D2's pull-up on | 1.6 KB, 26 bytes of RAM |
| `nano-serial` | A count on the console (USART0, 115200 baud) every second, and what is typed into it sent straight back | 5.0 KB, 134 bytes of RAM |
| `nano-traffic-light` | The Uno's traffic light: one signal (A0, A1, A2) for two lanes, the turn's countdown on a 7-segment display (D3, D4, D7 to D11), a 16x2 LCD on I2C, a button on D2 that cuts a green short, the LED "L" blinking from the timer event; over the serial port exactly what the Pico's traffic lights print, line for line | 13.0 KB, 136 bytes of RAM |
| `nano-lcd-clock` | The date and the time on a 16x2 LCD, once a second, from a DS1307 read at start-up (`Clock.Start(Ds1307.Read())`) or a date it sets a halted one to; both on I2C (A4, A5), 5 V parts wired straight to the 5 V Nano | 23.9 KB, 96 bytes of RAM |
| `nano-servo` | A servo on D9 follows a potentiometer on A0 (`Pwm.PulseMicroseconds` of 1 to 2 ms at 50 Hz), each change of 5 degrees on the console | 9.6 KB, 98 bytes of RAM |
| `nano-analog` | The Nano's own: two potentiometers on A6 and A7, the analog inputs the Uno does not have, their readings and millivolts on the console each time one is turned; `-t uno` refuses it | 5.3 KB, 68 bytes of RAM |

The first seven are the Uno's examples (`examples/uno-*`), their C# the Uno's line for line but for the board's name in
the serial example's first line: a test compares them, and checks that each README's wiring table, its circuit's wires
and its program name the same pins. The tests build each as its README says, check the size it gives, and run it in
avr8js with its README's command (`node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\<Name>.hex ...`): the
pins and their times, the button, the console, the servo's pulses, the LCD's text, A6 and A7 set with `--adc A6=...`.
The circuits are wired directly (Wokwi needs no resistors); a real LED or segment needs a resistor of 220 ohm in series.

The owner's two-lane traffic light with an LCD as it is (`PicoTrafficLightLcd`, which the ESP32-C5, the ESP32 and the
ESP32-S3 run unchanged as their `-lcd-traffic-light`) has no Nano example, as it has no Uno one: its `List<Lane>`, its
classes and its iterator make objects, which need a heap, and the ATmega328P has none. `nano-traffic-light` is that
traffic light written with no heap, the Uno's.

### Limits on the Nano

- **No heap**: 2 KB of RAM, 512 bytes of it the stack's, as on the Uno: classes, strings that are kept, boxes,
  delegates and lambdas, collections, `throw` and `Console.ReadLine` are refused by `chipsharp check -t nano` and
  `build`, place by place (see [Limits on the Uno](#limits-on-the-uno)).
- **30 KB of flash**, 1.5 KB less than the Uno's 31.5, whichever bootloader the Nano has: a program too large is
  refused by the memory report, with both sizes.
- **A6 and A7 are analog inputs only**: `Adc` reads them; `Pin`, `Pin.Watch` and `Pwm` cannot use them.
- The rest is the Uno's: no stack check yet, `nint` of 16 bits, structs with no padding, PWM on five pins, one serial
  port (the console's, D0 and D1), one I2C bus and one SPI bus.

## PFS154 and STM8S103 (through C and SDCC)

Milestone M6 builds for chips no LLVM supports through C: a code generator writes C, and the toolchain `sdcc` compiles
it with [SDCC](https://sdcc.sourceforge.net/) 4.6, the Small Device C Compiler, into an Intel HEX file. The two chips
are the Padauk PFS154 (`pfs154-bare`: PDK14, 2K words of 14-bit program memory, 128 bytes of RAM) and the STM8S103F3
(`stm8s103-board`, the blue board: 8 KB of flash, 1 KB of RAM, the LED on PB5). Their target files give the chips as
data: memory, pins, ports, registers or peripherals, interrupts, the sizes of SDCC's C types (`"c"`), and what SDCC
lacks (`"double64": false`: its `double` is 32 bits; on the PDK14, `"recursion": "reentrant"`). Both have their
runtimes: see [The PFS154's runtime](#the-pfs154s-runtime) and [The STM8S103 board](#the-stm8s103-board).

The C code generator (`"backend": "c"`, `src/ChipSharp.Backend.C`) is the `llvm` one's twin behind the same contract:
one `.c` file of C99 per program, with the same symbols for the runtime's functions, the same layout of structs,
objects and type descriptors, and the same `chipsharp_entry`. The C means what the C# means whatever the compiler's
`int` (16 bits with SDCC):

- Only fixed-width types: every integer is the unsigned type of its width, so `+`, `-` and `*` wrap around as in C#;
  8- and 16-bit products and left shifts are done as `unsigned` (C would make them a signed `int`, which may overflow);
  a signed division, remainder, shift right or comparison casts its operands to the signed type. Shift amounts are
  masked below the width, as C# masks them. A float becomes an integer through a helper that saturates as .NET does
  (C leaves a value out of range undefined); `%` on floats is `fmod`. With SDCC every float operation is a call, by
  name, of the IEEE 754 routine SDCC would call for the operator (`__fsadd(a, b)`, `__fs2slong(x)`, which saturates
  itself), and a comparison tests a bit of `chipsharp_float_compare(a, b)`: SDCC simplifies float expressions as IEEE
  754 does not (`x * 0.0f` is 0, `x != x` false, `a <= b` is `!(b < a)`, which a NaN makes true). See
  [Floats on the two chips](#floats-on-the-two-chips).
- A struct is a C struct, an array a struct around a C array (so it is a value in C too). The file checks, when it is
  compiled, that the compiler lays each out as TIR does, and that it has two's complement, an arithmetic shift right and
  an `int` of at most 32 bits (and the C type sizes the target file gives): a compiler that differs stops with the
  check's name rather than running a program that reads the wrong bytes.
- Constant data (string literals, tables, type descriptors) is `static const`: SDCC keeps it in code memory on the
  PDK14 and reads it through its generic pointers (bit 15 set), so an address of it is an ordinary `uint8_t *`. A target
  may name a qualifier more for it (`"c": { "constQualifier": "__code" }`).
- On the PDK14 the functions that may run again while they run (recursion, a function an interrupt handler and `Main`
  both call) or that are called through an address are `__reentrant`. A program that uses `double` is refused where
  `double` has 32 bits (`samples/MathFunctions ... uses double (C#'s 64-bit floating point), and target
  'stm8s103-board' compiles C whose double has 32 bits`): write `float` and `MathF`. On the big-endian STM8 a constant
  string's 2-byte chars are written high byte first.
- On the STM8 (`"c": { "structReturn": "pointer" }`) a function that returns a struct (or an array value) gives it
  through a pointer, its first parameter `cs_result`, which the caller points at the slot it stores the result in, or
  at its own `cs_result` for `return F(...)`; elsewhere it returns it as C does (on the PDK14 that keeps the copy in
  SDCC's own code: a function that copies a struct calls `memcpy`, and SDCC overlays the locals only of the functions
  that call nothing).
- `chipsharp_entry` returns an `int32_t`, a C# int, as the hardware contract has it. On the PDK14 a function an
  interrupt runs and Main does not keeps locals of its own (`#pragma nooverlay`): SDCC overlays the locals of the
  functions that call nothing, and one an interrupt runs would write over Main's.
- Only what the program can reach is written: a function, a global, a block; and a branch on a constant goes one way
  only, so the code of `if (typeof(T) == typeof(double))` in an instance of generic code for `int` (which the frontend
  makes `false`, in ChipSharp.Library's own generic code too) is not written, nor the double it uses: `Array.Sort` of
  ints needs no double on a chip that has none.
- SDCC 4.6 makes wrong code of some C, which the C steers around, each found by the conformance suite below and kept
  by it: `&`, `|` and `^` of two 64-bit values it knows while compiling are worked out in 32 bits
  (`(uint64_t)-1099511627776 | 255` is 255), so with SDCC they go through a function; on the STM8 its peephole
  optimizer drops the test after `ld a, xl`, which sets no flags (`(byte)(n % 7) == 0` held for every n), which the
  toolchain mends with a rule of its own (`--peep-file`); on the STM8 a function that returns a struct or a 64-bit
  value gets the address of its struct parameter wrong (hence `cs_result`); a local that copies a parameter is put where the parameter is, so its
  starting zero overwrote the parameter (a slot the function stores to first gets no zero); a struct passed as
  `*(struct S *)p` is passed wrong (only a slot is passed as it is, anything else through a copy); and on the STM8 a
  function whose frame its 8-bit offsets do not reach cannot return 3 or 4 bytes (`"c": { "largeFrame": 255 }`: such
  a function returns them through a pointer too). A loop entered by a jump down to its test, as C# lays loops out,
  made SDCC give a value the loop still needs (the counter of the loop around it, a local read after it) the stack
  place of one the loop sets, on the STM8 (nested loops counted forever): there the C writes a function's blocks in
  reverse postorder (`"c": { "loops": "testFirst" }`), so each loop starts with its test, the shape of a C `for`. A file SDCC's generalized constant
  propagation crashes on (`FATAL Compiler Internal Error in file '.../SDCCgenconstprop.cc'`) is compiled again with
  `--nogenconstprop`. SDCC's libraries have no `fmodf` (C#'s `%` on floats did not link): the runtimes have one, exact.
  The differential fuzz test (`DifferentialFuzzTests`: random programs run in chipsim and in SDCC's own uCsim, of
  the integers up to 32 bits for the seeds below, `FuzzPrograms.Stm8Integers`, and of integers and floats for its seeds
  of `FuzzPrograms.Stm8`) found SDCC 4.6 getting 12 of its integer seeds 1-220 wrong on the STM8 with `--opt-code-size` alone,
  in both simulators alike: seed 51 lost a store in a loop to its global common subexpression elimination; three met
  its working out of `x - x`, `x ^ x` and a comparison of x with itself as an int constant, which it then pushed for a
  4-byte argument as 2 bytes (a program that ran off, or SDCC stopping with "Unbalanced stack" or "Invalid stack
  offset" in `stm8/gen.c`); the others went right with GCSE or generalized constant propagation off. The C now writes
  such an operation as its constant, of the right type; with that, `--nogcse` alone still left one seed wrong and
  `--nogenconstprop` alone four, so the STM8 compiles with both (`stm8.json`'s `"sdcc": { "flags" }`). Without GCSE a
  64-bit value returned by a function with a struct parameter went to the wrong place (the corpus' `Chips/ByteOrder`),
  as a struct did: it goes through a pointer too. Seeds 1-500 now print what .NET prints in both simulators and none
  stops SDCC; the suite keeps seeds 1-60 and the twelve. The cost on the STM8: the examples' flash 2.2% more (25,248
  bytes to 25,815; `stm8-lcd` 7,699 to 7,993, 97.6% of the 8 KB), the 30 corpus programs that fit 0.7% more code and
  0.2% more cycles, and the conformance suite's clock case (`Stopwatch`, `DateTime`, `Clock.Start`) no longer fits
  (8,233 bytes). `--max-allocs-per-node 20000` won most of the flash back but made seed 210 wrong. Not mended: seed
  155's C with its branch on a constant written as a `goto` is wrong with both flags too (a value's stack place across
  `goto`s, the kind of the loops above); the fuzz test has not met that shape. `tests/upstream` has a reproducer and the text for SDCC's tracker of each (not filed). On the PDK14
  even the smallest fuzz programs (one function of three statements) need 289 to 686 bytes of RAM, more than the
  PFS154's 128 (298 of seeds 1-300), so the PDK14 is checked by its conformance corpus; of the other two, one made
  SDCC write an instruction its own assembler refuses (`addressing mode error`) and one stopped its constant
  propagation, and the compile again without it did not end in its 2 minutes.
- `"stackCheck": true` on both chips: the functions that may call themselves (and on the STM8, every frame on its
  stack, those whose locals and parameters take 256 bytes or more) check, when they start, that one more call of
  them has room, with the address of a byte of their frame (4 instructions on the STM8, 5 on the PDK14), and past the
  limit call the runtime's `chipsharp_stack_overflow` ("Stack overflow.", then the failure stop). The PDK14's stack
  grows up to the end of RAM (`"c": { "stack": "up" }`), the limit a quarter of `link.stack` (at least 4 bytes: 12 on the PFS154) before it; the STM8's grows down toward
  the variables, the limit their end: the program's own, as much again as a quarter of `link.stack` for the runtime's,
  and that quarter.
- `"narrowing": true` on both chips: arithmetic in 8 and 16 bits where that gives C#'s result (see
  [Narrowing](#narrowing)), which SDCC's 8-bit code needs: on the STM8, 4% less flash for the 59 programs of the corpora
  that fit both ways (137,824 bytes instead of 143,947; ForLoops 652 instead of 1,196, IfElse 812 instead of 1,008), on
  the PFS154 5% less program memory for its 10 (5,073 words instead of 5,360; Square 309 instead of 463). The suite's
  `SdccNarrowingTests` measures it.
- Target `host-c` builds the C for the PC with clang (and `-fno-strict-aliasing`: C# may read memory as another type
  than it wrote, as the LLVM IR allows). Every sample built for it, with narrowing and without, prints what .NET prints;
  every sample that needs neither a heap nor `double` compiles with sdcc for both chips without a warning.

**The backend conformance suite** (`tests/ChipSharp.Tests/Backends`) shows the backends interchangeable: every program of
every corpus the differential tests compare with .NET (the samples, the language corpora, the library tests, the Uno's,
the narrowing's edges, and the small chips' own, `Chips/...`, of the features without a heap written without a double)
goes through every backend of `BackendTargets` (`host`: llvm; `host-c`: C and clang; `pfs154-bare` and
`stm8s103-board`: C and SDCC, in `chipsim`; `esp32c5-devkitc`: llvm for riscv32, built as `chipsharp build` builds it
and run in `chipsim esp32c5`, the console the USB Serial/JTAG port, with no skips; `ch32v003-evt`: llvm for riscv32 with
the ilp32e ABI, built as `chipsharp build` builds it and run in `chipsim ch32v003`, the console USART1, see
[What runs on the CH32V003](#what-runs-on-the-ch32v003)) and must print what .NET prints, byte for byte. A program a target cannot
take is skipped, and the suite checks each skip's reason against its list (`BackendSkips`), so that the list can
neither grow nor keep a program that runs: on the PC none; on the chips those that need a heap (65), use `double` (25),
call the runtime's float math (2) or fixed text's searches (1), or do not fit (the PFS154: 18 in its 128 bytes of RAM,
31 in its 2K words; the STM8: 6 in its 8 KB), or whose recursion outgrows the stack (2 and 1). Three run to the end and
print otherwise, by what the chip is: `nuint` and `nint` have 16 bits (2), and the STM8's `MemoryMarshal` is big-endian
(`samples/Spans`). On the chips the program runs with a startup and a console of the tests' own (the PFS154 has no
console): each `Console.Write` reports its value to the test
(through two variables and a hook in the simulator), which writes its text as .NET does. The PFS154's programs link with
16 bytes of RAM for the stack, not the 48 its target reserves: they are shallow, and the test's console takes RAM. A new backend adds its targets to the list, and its skips.

The toolchain `sdcc`:

- SDCC is found by the environment variable `CHIPSHARP_SDCC` (`sdcc.exe` or its folder), then its install folder
  `C:\Program Files\SDCC\bin`, then the PATH. It runs with its own folder first on the PATH, where its preprocessor
  finds `cc1`.
- Each `.c` file is compiled on its own (`sdcc -mstm8 --opt-code-size --nogcse --nogenconstprop -c`; for the PDK14
  `sdcc -mpdk14 --opt-code-size -c`), each `.s` assembled (`sdasstm8`), into a
  `.rel` kept in the build cache; the file with `main()` is linked first (SDCC puts the start-up code there).
- SDCC's linker keeps every file it is given whole, and has no weak symbols: the runtime's files a program may use
  nothing of (a `GeneratedFile` the runtime marks `Library`) go into a library (`<name>.lib`, made with `sdar`), from
  which the linker takes a file only for a symbol nothing else defines. So a program has only the runtime it uses, as
  `--gc-sections` gives the other chips, and a file linked whole takes the place of a library file that defines the
  same symbol (a chip's `chipsharp_chip_init`, the architecture's empty one).
- SDCC's float helpers the objects call (`__fsadd`, `__fs2slong`, ...) are ChipSharp's IEEE 754 ones, a module each,
  compiled only for the symbols the objects refer to and put in that library, which the linker searches before SDCC's
  own (`"c": { "floatRoutines": "sdcc" }` keeps SDCC's; see [Floats on the two chips](#floats-on-the-two-chips)).
- The memory report comes from SDCC's map: `flash 238 bytes of 8 KB (2.9%), RAM 12 bytes of 1 KB (stack 256 bytes
  reserved)` for the tests' blink in C, and on a Padauk chip in words, two bytes of the `.ihx` each: `program 174 words
  of 2048 words (8.5%), RAM 27 bytes of 128 bytes (stack 48 bytes reserved)`. A program too big for the target's memory
  fails with how much it needs, as on the other chips. The `.hex` is SDCC's `.ihx` in address order (byte addresses:
  a Padauk chip's word n at bytes 2n and 2n + 1, as the Easy PDK programmer reads it).
- **The simulator, `chipsim`** (`src/ChipSharp.Simulators`, ChipSharp's own instruction-set simulators, in C#): `chipsim
  pfs154 Blink.ihx --ms 1000` (or `stm8s103`; `esp32c5` runs an `.elf` or an image, see [ESP32-C5](#esp32-c5);
  `ch32v003` a `.bin`, `.hex` or `.elf`, see [The CH32V003 in chipsim](#the-ch32v003-in-chipsim); `esp32` and `esp32s3`
  an `.elf` or an image, see [The ESP32 and the ESP32-S3 in chipsim](#the-esp32-and-the-esp32-s3-in-chipsim); without installing,
  `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`)
  runs a `.ihx` and prints what the Uno's simulator prints: every pin change (`[   12.000 ms] PA4 high`), UART1's lines
  (`UART1: Hello`) and baud rate, a timer's pin as PWM periods, what the buses do, and `stopped: <why>`.
  `--input PA3=low@100ms` drives a pin, `--send "on\n@100ms"` sends to UART1's RX (the STM8S103's PD6), `--uart1 file`
  keeps what it sent; the Pico's and the Uno's devices, in C# (`src/ChipSharp.Simulators/Devices`, from
  `tools/rp2040-sim/devices`, for any chip of chipsim's), go on the STM8S103's buses as they go on theirs:
  `--i2c 0:0x27=lcd1602`, `--i2c 0:0x68=ds1307@2026-11-27T18:00:00`, `--i2c 0:0x68=mpu6050`, `--spi 0=74hc595@PC4`,
  `--spi 0=loopback`; and `--adc PD3=1.65V@10ms` sets an analog input (or a reading, `PD3=512`). A run ends after
  `--ms`, or when the program has finished (it sleeps with nothing left to wake it: `stopsys`, `stopexe`; `halt`, `wfi`),
  or as a failure, exit code 3: the PFS154's `reset` instruction (the PDK14 has no breakpoint: a runtime's fatal error)
  or its watchdog (on after reset), the STM8's `break`, an instruction or address the chip does not have, memory the
  image does not fill, an interrupt with no handler. The PFS154: the whole PDK14 instruction set but `mul`, Timer16,
  Timer2 and Timer3 (PWM), the PA0 and PB0 interrupts, the system clocks of CLKMD (the IHRC at 16 MHz, the ILRC at about
  55 kHz), the ports with their pull-ups. The STM8S103: every instruction and addressing mode, the interrupt controller
  and its priorities, EXTI, TIM1, TIM2 (PWM), TIM4, UART1, the I2C controller (RM0016's events: SB, ADDR, AF, TXE, BTF,
  RXNE with ACK and POS, STOP, SWRST, each step at the bus's clock), the SPI controller, ADC1 (AIN2-AIN6 against
  3.3 V), the clock's dividers (2 MHz after reset) and the LSI, the IWDG. Cycles are the datasheets'; the tests run it
  in process (`Simulation.Run`).

### Floats on the two chips

SDCC's own float routines (`lib/src/_fsadd.c` and the others, which its compiler calls for C's float operators) are
not IEEE 754's: they do not round to nearest, flush subnormal numbers to zero and lose NaN and infinity. So the
toolchain links ChipSharp's in their place (`src/ChipSharp.Toolchain.Sdcc/sdcc_float.c`), under SDCC's names, the
same on the STM8 and the PDK14: `__fsadd`, `__fssub`, `__fsmul`, `__fsdiv`; the comparisons `__fslt`, `__fseq`,
`__fsneq` and `chipsharp_float_compare`, which the C code generator calls for every comparison; a float made each
integer type (`__fs2schar` to `__fs2ulonglong`) and each integer type made a float (`__schar2fs` to
`__ulonglong2fs`). They give .NET's bits:

- rounded to nearest, ties to even, with subnormal numbers, signed zeros and infinities;
- a NaN operand is the result, made quiet (the first one's when both are), and an invalid operation (`0 * inf`,
  `inf - inf`, `0 / 0`, `inf / inf`) the PC's default NaN, 0xFFC00000: what SSE gives .NET on the PC; a NaN constant
  keeps its bits;
- a float made an integer is rounded toward zero and saturated, NaN 0, as .NET 9 and later do it.

Their addition, comparison and conversions follow LLVM's compiler-rt (see `THIRD-PARTY-NOTICES.txt`), made for an
8-bit processor: 32-bit integers (64 only in the 64-bit conversions), a product made by shifts and adds, a quotient one
bit a step, and one routine that rounds and packs every result. The file is cut into a module per function; the
toolchain compiles those the program's objects refer to (and those they refer to) and puts them in the program's
library, which the linker searches before SDCC's: a program without floats compiles none, and one with floats links
only the operations it uses. `SdccFloatRoutineTests` builds the file for the PC and checks each routine against .NET
for every pair of 51 special values (zeros, infinities, NaNs and their payloads, subnormals, the largest numbers, where
conversions saturate and round) and a million random ones; `SdccFloatFuzzTests` runs programs of every float operation
C# has over the special values and random ones on the simulated STM8S103, in chipsim and in uCsim: all 15,005 results
of arithmetic, 3,001 of comparisons and 8,344 of conversions have .NET's bits; and the random programs of
`DifferentialFuzzTests` have floats on the STM8 too.

What they cost on the STM8S103, against SDCC's own (`SdccFloatCostTests`: a program that does the operation once, less
one that does none, built as the backend suite builds them):

| Operation | IEEE 754 (the default) | SDCC's own |
|---|---|---|
| `x + y` | 991 bytes | 569 bytes |
| `x - y` | 1,058 | 608 |
| `x * y` | 854 | 541 |
| `x / y` | 898 | 664 |
| `x < y` | 299 | 185 |
| `x == y` | 299 | 119 |
| `(int)x` | 197 | 500 |
| `(float)i` | 418 | 214 |
| `(long)x` | 304 | 738 |
| `(float)l` (a `long`) | 658 | 379 |
| `+`, `-`, `*`, `/` and `<` | 2,138 | 1,841 |
| All of these | 3,145 | 3,476 |

The first operation costs the most, as it brings the rounding and unpacking the others share: of the corpora's programs
that use floats on the STM8, Chips/Floats takes 3,795 bytes (3,083 with SDCC's routines), samples/LookupTables 4,740
(4,318), samples/Logit 2,769 (2,469), samples/TrafficLights 2,072 (1,927). For the flash, a target keeps SDCC's own
with `"c": { "floatRoutines": "sdcc" }`, e.g. a board file `{ "name": "my-board", "inherits": "stm8s103-board", "c":
{ "floatRoutines": "sdcc" } }`; `chipsharp check` and `build` then note each method that computes with floats (`floats
on target 'my-board' are computed by SDCC's own routines ..., which are not IEEE 754's as .NET's are ...`). On the PFS154
a float sum fits neither way: its variables take 186 bytes of RAM with ChipSharp's routines and 144 with SDCC's (SDCC's
pdk14 port keeps the variables of a function that calls another at fixed addresses), and the chip has 128.

### The PFS154's runtime

`chipsharp build -t pfs154-bare` builds C# for a PFS154 at 2 MHz: the runtimes `pdk14` (`src/ChipSharp.Runtime.Pdk14`:
the start-up, the one interrupt handler, the stops and failures) and `pfs154` (`src/ChipSharp.Runtime.Pfs154`: the
hardware contract's functions of the chip, from the headers `chips/pfs154.json` makes), registered as `avr` and
`atmega328p` are. A blink (`Pin.Toggle` and `Timing.DelayMilliseconds(500)` in a loop) takes 276 words of program memory
and 9 bytes of RAM; the runtime's own RAM is a few bytes for each part a program uses.

| What | On the PFS154 |
|---|---|
| Pins | PA0, PA3-PA7, PB0-PB7 as numbers 0, 3-7, 8-15 (port * 8 + bit); a number no pin has is ignored. `Pin.Input` has no pull; `Pin.Input(pin, Pull.Up)` turns the pin's pull-high on (PAPH, PBPH), in a file of its own that a program without it does not link; the chip has no pull-low (`"pullDown": false`) |
| Delays, clock | T16 counts microseconds (the IHRC / 16, whatever the system clock), and its interrupt its rounds: 48 bits of microseconds for the delays, `Stopwatch`, `Environment.TickCount64`, `DateTime.UtcNow` and `Clock.Start` (`"clock": true`) |
| Timer event | `Timing.Every...` and `After...` on the clock's time; TM2 wakes the handler up when it has come, to the microsecond (`interrupts.timer`: TM2's request bit 6) |
| Pin event | PA0 and PB0, the two pins with an interrupt (`interrupts.pin`); `chipsharp check` refuses another pin given as a constant (`"pinFunctions": { "pinEvent": [0, 8] }`), the runtime stops at one that is not |
| PWM | Two outputs at once (`"pwm": 2`): TM3 on PB5, PB6 or PB7, TM2 on PA3, PB2 or PB4 while the timer event is off; the nearest frequency the timer makes (1008 Hz for 1000), 4 Hz to 250 kHz. `Pwm.Duty` takes a double, which SDCC has not: `chipsharp check` says so |
| Registers | The I/O space, 0x00 to 0x3f |
| No console | No UART, no software one: a failure, and a mistake (a pin that cannot do what it is asked), stops at the `reset` instruction, the message .NET would give in a comment of the runtime |

- **The start-up**, before `main()` and with interrupts off, is easypdkprog's: the factory's trim of the IHRC (`call
  0x7ed; mov ihrcr, a`), the system clock (`CLKMD` 0x3c: IHRC / 8, the watchdog off), then the ten words of its
  calibration marker for the board's `clockHz` at 5.0 V, which easypdkprog finds and trims; in chipsim they are ANDs
  that change nothing. Then `chipsharp_chip_init` starts T16, `main()` turns interrupts on, runs the program and stops
  for good: `stopsys`, with no pin left to wake the chip.
- **The interrupt.** The PDK14 has one vector. Its handler (`pdk14_interrupt.s`) saves A, FLAG and SDCC's `p`, then
  runs what each file that handles an interrupt adds to its area `INTSRC` (the clock's round, the timer, the pins), so a
  program has the handlers of what it uses and no others; each calls the program's `[Interrupt]` method's entry,
  `chipsharp_isr_irq<n>`.
- **Assembly.** The functions a handler may call while `Main` is in them have their parameters on the stack
  (`__reentrant`), which SDCC's C reaches with several instructions a byte, and SDCC keeps every value its C works out
  in RAM of its own: so the runtime is mostly assembly. Its entries copy their parameters with interrupts off and work
  in 8 shared bytes; a pin changes with one `xor` or with interrupts off around a read and a write, so a handler that
  changes another pin of the port loses nothing.
- **The conformance suite** runs on `pfs154-bare` in chipsim: 7 cases pass (the pins, the pin event, the timer event
  (Every, After), PWM and the failure stop) and 2 are skipped, saying why: the delays' and the clock's. The cases link
  with 16 bytes of RAM for the stack, not the target's 48, as the backend suite's programs do. Their C# (`Timing.Delay` of a
  `TimeSpan`, `DateTime`) does not fit 2K words and 128 bytes as the `c` code generator writes it for SDCC, which keeps
  each function's values at addresses of their own; the runtime's delays and clock pass tests of their own.

### The STM8S103 board

`chipsharp build -t stm8s103-board` builds C# for the blue STM8S103F3P6 board at 16 MHz (the HSI, undivided from
start-up on): the runtimes `stm8` (`src/ChipSharp.Runtime.Stm8`: `main()` and so SDCC's start-up and vector table, the
stops, the failures' messages, the interrupts' helpers, a 64-bit multiply nine times faster than SDCC's) and
`stm8s103f3` (`src/ChipSharp.Runtime.Stm8s103`: the hardware contract's functions of the chip, from the headers
`chips/stm8s103f3.json` makes), registered as `avr` and `atmega328p` are. Every file of theirs but the start-up is a
library file, and a file whose parts a program may use one without the other is cut into modules at its `//@module`
lines (the failures one each, the pins, the delays, the clock, the buses, and the shared console, strings and
exceptions, which compile with SDCC too): a program has only what it uses.

| What | On the STM8S103 board |
|---|---|
| Pins | Port * 8 + bit: PA1-PA3 are 1-3, PB4 and PB5 12 and 13 (the LED, on when low: PB4 and PB5 are true open-drain), PC3-PC7 19-23, PD1-PD6 25-30 (PD1 is SWIM); a number no pin has is ignored. `Pin.Input` has no pull (CR1 clear, PD1 too); `Pin.Input(pin, Pull.Up)` sets the port's CR1 bit, in a module of its own that a program without it does not link; the chip has no pull-down (`"pullDown": false`) |
| Delays, clock | TIM1 counts microseconds (16 MHz / 16), its update interrupt its rounds: 48 bits for the delays, `Stopwatch`, `Environment.TickCount64`, `DateTime.UtcNow` and `Clock.Start`. TIM4 is the program's |
| Timer event | `Timing.Every...` and `After...` on TIM1's compare 1, at the clock's microsecond (`interrupts.timer`: 31) |
| Pin event | Every pin: EXTI of its port, both edges, the handler running the method for the edges watched (`interrupts.pin`: 30) |
| Console, Uart | UART1, TX on PD5, RX on PD6: the console at 115200 baud (115108 really, 0.08% slow) and serial port 0 at 245 to 1000000 baud; `Console.Read` and the port receive into a buffer of 32 bytes, filled by the receive interrupt (`interrupts.uart`: 32) |
| I2C | Bus 0, SDA on PB5 (the LED's pin) and SCL on PB4, which need the bus's pull-ups: 1954 Hz to 100 kHz in standard mode (100 kHz exactly), 381 kHz at 400; RM0016's sequences, a refusal or a device holding the clock longer than two bytes gives up |
| SPI | Bus 0, SCK on PC5, TX on PC6, RX on PC7 (either -1 for none), modes 0 to 3, 16 MHz / 2 to 256 |
| ADC | AIN2-AIN6 on PC4, PD2, PD3, PD5, PD6, in 10 bits against VDD (3.3 V) |
| PWM | TIM2's channels on PD4, PD3 and PA3, at one frequency (1 Hz to 8 MHz, the nearest), each pulse to a microsecond at up to 1 kHz. `Pwm.Duty` takes a double, which SDCC has not: `chipsharp check` says so |
| RAM | 1 KB, 256 bytes of it the stack's: a blink takes 16 bytes, the serial echo below 70 |

- **Sizes.** 8 KB of flash: a blink (`Pin.Toggle`, `Timing.DelayMilliseconds(500)`) takes 760 bytes and 16 bytes of
  RAM; a serial echo (`Uart.Open`, `Console.Read`, `Uart.WriteByte`) 2.8 KB and 58 bytes, the receive buffer's 32 among
  them; `Lcd` showing text and a number 7.7 KB; the conformance suite's clock case (`Stopwatch`, `DateTime` and
  `Clock.Start`) 8,233 bytes, 41 more than the 8 KB (7.9 KB with SDCC's GCSE and generalized constant propagation on,
  which the STM8 does without for their wrong code, see above): the suite skips it here. C#'s 64-bit arithmetic is
  SDCC's helpers (a division some 0.2 ms), and `DateTime`'s code is large: `Ds1307.Read` and `Write` do not fit with it
  (13 KB), its `Open` and `Running` do.
- **Interrupts.** Every interrupt keeps the priority it has after reset, so a handler is never interrupted; the
  runtime's handlers of TIM1, EXTI and UART1 are in every program's vector table, and go to the code of the event a
  program uses through a hook it sets (6 bytes of RAM). `halt` (the program ended) turns interrupts on again by itself,
  so before it the runtime turns off every pin's interrupt: nothing is left to wake the chip.
- **chipsim** runs it all: the conformance suite's 16 cases pass on `stm8s103-board`, I2C, SPI and the ADC with the
  devices and voltages of `--i2c`, `--spi` and `--adc`.

### Limits of the two chips

`chipsharp check -t pfs154-bare` (or `-t stm8s103-board`) names each of these places before SDCC runs, with the call
and what to write instead, as it names a heap or a console a target lacks (see
[below](#when-chipsharp-check-says-no)); `build` says the same:

| What the program does | What `check` says |
|---|---|
| Uses `double` (a literal, a local, a parameter, a result, a field, a call that takes or returns one) | `double (C#'s 64-bit floating point) is not available, and the target ... compiles C whose double has 32 bits`: use `float` and `MathF`. A `double` in ChipSharp's own library code, which only the C code generator sees, stops the build with the same words |
| Calls `Pwm.Duty` (it takes a `double`) | `Pwm.Duty takes a double, and the target ... has no 64-bit double`: use `Pwm.PulseMicroseconds` |
| Makes an object, keeps a string, boxes a value, builds a collection, calls `Console.ReadLine` | Needs a heap, which neither chip has (`Console.ReadLine`: read char by char with `Console.Read` into a `stackalloc` span) |
| Calls `Console.Write` or `Console.Read` on the PFS154 | The PFS154 has no console: it has no UART, and no software one |
| Watches a pin other than PA0 (0) or PB0 (8) on the PFS154 | `pin 3 (PA3) cannot be watched (the pin event) ...`: the two pins with an interrupt |
| Gives a pin, a port or a bus the chip does not have as a constant | The pins `"pinFunctions"` lists for it (a PWM output, an analog input, UART1's TX) |

What only the build knows is the size. A program that does not fit stops the build with how much of each region it needs
and the three biggest functions, e.g. `Big does not fit in target 'pfs154-bare': its code, constants and the starting
values of its variables need 3057 words of program memory, 1009 words more than the target's 2048 words. The biggest
functions: Program_Draw (1500 words), ... Make the program smaller, or build it for a chip with more memory.` A RAM
overflow counts the target's stack reserve too (48 bytes on the PFS154, 256 on the STM8S103). The PFS154's 2K words and
128 bytes are small enough that the library decides what fits (see [the gaps](#what-does-not-fit-the-small-chips)).

### Flashing the PFS154 and the STM8S103

`chipsharp flash <program.dll | Blink.hex> -t pfs154-bare` (or `-t stm8s103-board`) runs the board's programmer tool,
as `-t uno` runs avrdude; neither tool comes with ChipSharp:

| Board | Hardware | Tool, and where to get it | What runs |
|---|---|---|---|
| `pfs154-bare` | The [Easy PDK programmer](https://github.com/free-pdk/easy-pdk-programmer-hardware) (Free-PDK's open hardware; the chip in its socket), on USB as a serial port (USB 0483:5740) | `easypdkprog`, [its releases](https://github.com/free-pdk/easy-pdk-programmer-software/releases) (`EASYPDKPROG_WIN_<date>_1.3.zip`): found by `CHIPSHARP_EASYPDKPROG`, the PATH, `D:\Tools\easypdkprog`, `%LOCALAPPDATA%\Programs\easypdkprog`, `Program Files\easypdkprog` | `easypdkprog -n PFS154 -p COM7 write Blink.hex`: erase, write, verify, then the program's calibrations |
| `stm8s103-board` | An ST-LINK V2 (a clone will do), wired to the board's SWIM header: 3.3V, SWIM (PD1), GND, NRST | `stm8flash`, [built from source](https://github.com/vdudouyt/stm8flash) (libusb-1.0), or the `stm8flash.exe` the [sduino](https://github.com/tenbaht/sduino) core installs in Arduino15: found by `CHIPSHARP_STM8FLASH`, the PATH, `D:\Tools\stm8flash`, sduino's | `stm8flash -c stlinkv2 -p stm8s103f3 -s flash -w Blink.hex`, then the chip restarts and runs it; then `stm8flash ... -s flash -b <bytes> -r readback.bin`, which ChipSharp compares with the image |

- **The port.** Without `--port` the PFS154's flash takes the one serial port with the programmer's USB ids (or, where
  no port's ids are known, lets easypdkprog ask each port). The ST-LINK is a USB device, not a port: stm8flash finds it
  itself, `--port` is its serial number when several are plugged in (`stm8flash -c stlinkv2 -L` lists them), and the
  flasher checks which ST-LINKs are plugged in: a Nucleo's ST-LINK/V2-1 or an STLINK-V3 alone is taken instead
  (`-c stlinkv21`, `stlinkv3`), and a failure says whether there is none, or one Windows has no driver for (it needs
  WinUSB: ST's STSW-LINK009, or Zadig).
- **A locked STM8.** Many blue boards come read-out protected: stm8flash then fails, and the error gives the command
  that unlocks the chip, which erases it: `stm8flash -c stlinkv2 -p stm8s103f3 -u`. Every other failure says what is
  likely wrong (no programmer, another IC in the socket, the SWIM wires) and shows the tool's last lines.
- **The STM8's flash is read back.** stm8flash's `-w` does not check what it wrote (its `main.c`: the write, then
  the reset), so the flasher reads the flash back from 0x8000 to the image's last byte (`-r`, raw bytes) and compares
  every byte of the image; one that differs fails the flash with its address and both values. stm8flash also copies a
  file's path into a buffer of 256 chars and opens it in the code page's chars: an image whose path is longer, or not
  ASCII, is copied into the temp folder stm8flash runs in and given to it as `program.hex`. Both are tested against a
  stand-in that does what stm8flash's source does, not against a board.
- **The PFS154's clock.** easypdkprog trims the internal oscillator (IHRC) after writing when the program asks with
  Free-PDK's calibration marker (`EASY_PDK_CALIBRATE_IHRC`: ten `and a, #k` words in the start-up, for the board's
  `clockHz` at 5.0 V): it runs the chip, tunes IHRCR, and writes `mov a, #trim; mov ihrcr, a` in their place. ChipSharp
  never turns that off (`--nocalibrate`) and prints each result (`IHRC calibrated: 1998750 Hz for 2000000 Hz at 5.00 V
  (IHRCR 0x84)`). Without it (in chipsim) the chip keeps the factory's trim, the `ret k` at word 0x7ed, which
  easypdkprog never erases. The PFS154 runtime's start-up holds both (`EasyPdkProgFlasher` documents the words). After
  writing, the chip runs once it is out of the socket (or in it: `easypdkprog start`).

### Examples for the PFS154

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t pfs154-bare` in their folders, or written into the chip
with `chipsharp flash ... -t pfs154-bare`; each has a `README.md` with its wiring and a `chipsim` command to run it
without a chip. They use the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Pwm`; no `Registers`), so the same
C# builds for the Pico or the Uno with other pin numbers.

| Example | What it does | PFS154 |
|---|---|---|
| `pfs154-blink` | Blinks an LED on PA4 with a delay loop | 276 words, 9 bytes of RAM |
| `pfs154-timer-blink` | Blinks the LED on PA4 from the timer event (TM2), while `Main` does nothing | 612 words, 23 bytes of RAM |
| `pfs154-button` | A button between PA0 and GND toggles the LED on PA4 through the pin event (falling edges); `Pin.Input(PA0, Pull.Up)` holds it high, so the button needs no resistor | 435 words, 12 bytes of RAM |
| `pfs154-pwm-fade` | Fades an LED on PB5 (TM3's PWM, 1008 Hz) up and down with `Pwm.PulseMicroseconds`, 20 us more or less every 20 ms | 872 words, 53 bytes of RAM |
| `pfs154-traffic-light` | The Uno's traffic light with what the chip has: red PA3, yellow PA6, green PA7, the turn's countdown on a 7-segment display (PB1 to PB7), a pedestrian button on PA0 that cuts a green short, a heartbeat LED on PA4 from the timer event; no console, no LCD, the steps a method's parameters (a table of record structs does not fit beside the stack) | 1432 words, 72 bytes of RAM |

The stack grows from the end of the variables to the end of the 128 bytes, and the target reserves 48 bytes for it
(`link.stack`): the traffic light's goes about 48 bytes deep when TM2's interrupt comes while `Main` writes a pin (the
calls of `Main`, the pin write's, then the interrupt, its handler and the calls of that), and its test checks the room it
leaves. A program whose variables take more than 80 bytes does not link for the target: the memory report and the
error say so (see [Limits of the two chips](#limits-of-the-two-chips)). chipsim stops a run whose stack
grows past the end of RAM. The tests (`Pfs154ExampleTests`) build each example as above and run it in chipsim: the
button with presses (`--input PA0=low@200ms`; the pull-up holds PA0 high) and the traffic light with
`--input PA0=low@2500ms --input PA0=high@2700ms`, as each `Program.cs` says.

### Examples for the STM8S103 board

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t stm8s103-board` in their folders, or written into the
chip through an ST-LINK V2 with `chipsharp flash ... -t stm8s103-board`; each has a `README.md` with its wiring, by the
labels on the board, and a `chipsim` command to run it without a board. They use the portable API alone (`Pin`,
`Timing`, `[Interrupt]`, `Console`, `Adc`, `I2c`, `Pwm`, and `SevenSegment` and `Lcd` from ChipSharp.Components; no
`Registers`), so the same C# builds for the Pico or the Uno with other pin numbers.

| Example | What it does | STM8S103 |
|---|---|---|
| `stm8-blink` | Blinks the board's LED (PB5, lit while low) with a delay loop | 772 bytes, 16 bytes of RAM |
| `stm8-serial` | `pico-uart-echo` with no heap: a prompt on UART1 (PD5, PD6; 115200 baud) whose `on`, `off` and `status` switch the LED and say what it is; the line read char by char into a `stackalloc` span, each char sent back as it comes, a `switch` on the span | 6.8 KB, 64 bytes of RAM |
| `stm8-traffic-light` | The Uno's traffic light without its LCD: red PA1, yellow PA2, green PA3, the turn's countdown on a 7-segment display (PC3 to PC7, PD2, PD3), a pedestrian button on PD4 (to GND, with `Pull.Up`) that cuts a green short, the board's LED blinking from the timer event; over UART1 exactly what the Pico's and the Uno's traffic lights print, line for line | 6.5 KB, 54 bytes of RAM |
| `stm8-lcd` | A potentiometer on PD3 (AIN4) as its reading and voltage on a 16x2 LCD at 0x27 on I2C (SDA PB5, SCL PB4): `0512 = 1.650 V`, the digits written as chars | 7.8 KB, 45 bytes of RAM |
| `stm8-pwm-fade` | `pfs154-pwm-fade` on PD4: TIM2's PWM at 1000 Hz, its pulse 20 us longer or shorter every 20 ms (`Pwm.PulseMicroseconds`) | 3.3 KB, 23 bytes of RAM |

What 8 KB holds decides how they are written. The Uno's traffic light, with its table of record structs, its signal
and display passed from call to call and `Timing.Delay` of a `TimeSpan`, takes 10.8 KB as C for SDCC (9.0 KB without
the `TimeSpan`, whose code is 64-bit arithmetic): the STM8's is written as the heap-free Pico one is, the steps a
method's parameters and the parts static, so that no table is built and no struct copied from call to call. `Lcd` and the I2C bus take some 7 KB, and `Lcd.Write` of a
number beside the ADC goes just past the 8 KB: `stm8-lcd` writes its digits a char at a time, in fixed places. The
board's LED is PB5, which is also I2C's SDA: with the LCD on the bus it shows the bus's traffic. The traffic light's
button is to GND with `Pull.Up` (the STM8 has no pull-down). The tests (`Stm8ExampleTests`) build each example as above
and run it in chipsim as each README says: the prompt with commands sent to PD6, the traffic light with
`--input PD4=low@2500ms --input PD4=high@2700ms`, the LCD
with `--i2c 0:0x27=lcd1602 --adc PD3=...`.

## ESP32-C5

Milestone M4 (done) is Espressif's ESP32-C5 (`esp32c5-devkitc`, the ESP32-C5-DevKitC-1): one RISC-V core, RV32IMAC with
Zicsr and Zifencei (no float hardware), up to 240 MHz, 384 KB of SRAM, flash and PSRAM in the module. It is built the
way the Pico is, through the `llvm` code generator, whose `riscv32` output (triple `riscv32-unknown-elf`, the ilp32 ABI,
4-byte pointers) clang compiles with the chip's `"march"` and `"mabi"` (`-march=rv32imac_zicsr_zifencei -mabi=ilp32`,
ESP-IDF's own: the core's Zcmp is faulty and not used), and ld.lld links. It builds to a linked `.elf`, which
`chipsim esp32c5` runs, and to the ESP image (`.bin`), which esptool flashes. On it run the whole language, the heap and
the garbage collector, and `ChipSharp.Hardware`'s pins with pulls, events, timers, the clock, the console, a serial
port, I2C, SPI, the ADC and PWM; every program of the backend conformance suite prints what .NET prints on the simulated
chip. What is not there, and what has not been tried on a real board, is listed in [The ESP32-C5 limits](#the-esp32-c5-limits).

```powershell
cd examples\esp32c5-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5Blink.dll -t esp32c5-devkitc      # chipsharp-output\esp32c5-devkitc\Esp32c5Blink.bin
chipsharp flash bin\Release\net10.0\Esp32c5Blink.dll -t esp32c5-devkitc      # builds, then esptool writes it
chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5Blink.bin --ms 1600  # or run it in the simulator
```

- **The board's ports.** Two USB-C ports. The one marked **USB** is the chip's own USB Serial/JTAG (`303A:1001`) and
  is the **console**: `Console.Write` goes to it, `Console.Read` and `Console.ReadLine` read it (USB has no baud rate, so
  any terminal setting works). Each write ends its USB transfer: with a packet shorter than 64 bytes, or, when its last
  packet was a full one, with a zero-length packet once the PC has taken it (as ESP-IDF does: the PC keeps a full
  packet's bytes from the terminal until a shorter packet ends the transfer). The one marked **UART** is a bridge (CP2102N) on UART0, GPIO 11 (TX) and GPIO 12 (RX),
  which is `Uart.Open(0, 11, 12, baud)` (the only port, 100 to 3,000,000 baud, from the crystal). Either port flashes the
  board; plug in **USB** to see the program's text and **UART** for a serial device on `Uart`. The program has both. If
  esptool cannot connect, hold **BOOT**, press and release **RESET**, release **BOOT**.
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
  the limits). Inputs have `Pull.Up` and `Pull.Down` (the chip has both, so `check` allows both), and every allowed pin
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
- **Flashing.** `chipsharp flash Name.dll -t esp32c5-devkitc` (or the `Name.rom.bin`) runs
  `esptool --chip esp32c5 -p <port> -b 460800 write-flash 0x2000 Name.rom.bin` (`write_flash` for esptool 4: `esptool
  version` says which). esptool is found through `CHIPSHARP_ESPTOOL` (the file or its folder), the PATH (`esptool`,
  `esptool.py`), `D:\Tools\esptool\Scripts`, then Python's module (`py -m esptool`); install it with `py -m pip install esptool`. Plug in either
  USB-C port of the board: the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`, which `chipsharp
  flash` takes first) or the one marked **UART** (the CP2102N bridge, `10C4:EA60`; CH343 `1A86:55D3` and CH340
  `1A86:7523` too); say which with `--port COM6` when both are plugged in. esptool puts the chip into the ROM's
  download mode itself; if it cannot connect, hold **BOOT**, press and release **RESET**, release **BOOT**, and flash
  again. The chip then runs the program from reset. Flashing at `0x2000` replaces ESP-IDF's bootloader; to keep one,
  write `Name.bin` at `0x10000` of a flash that has the bootloader and the partition table. `chipsharp flash Name.bin`
  is refused before esptool runs (the app's flash-mapped segments say which image it is), with an error that names
  `Name.rom.bin`; so is a file that is not an ESP image.
- **Wokwi.** Upload `Name.bin`, not the `.rom.bin` ("Upload Firmware and Start Simulation..."): Wokwi's C5 board always runs it as
  an app at `0x10000` behind ESP-IDF's own bootloader, so a merged whole-flash image gains nothing. The bootloader's log
  (`load:0x408556c0`, `entry 0x4084bba0`) is its own. `chipsim esp32c5 Name.bin --idf-bootloader` runs the app as that
  bootloader leaves the chip (the PLL on and the CPU at 80 MHz, the RTC watchdog running for 9 s, the bootloader's
  registers) after checking the image against the bootloader's rules.
- **The same images on the ESP32 and the ESP32-S3.** The image format and the flasher are shared; what differs is
  data, each chip's `EspChip`: see [The two images and the boot](#the-two-images-and-the-boot), which compares the three.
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
  `chipsim esp32c5` models them with the shared devices: `--i2c 0:0x27=lcd1602`, `--spi 0=74hc595@GPIO23`,
  `--adc GPIO5=1.65V@10ms`, and a PWM output is measured on its pin (`GPIO4 PWM 1000.00 Hz, duty 25.00% ...`); the
  conformance suite's I2C, SPI, ADC and PWM cases run on `esp32c5-devkitc` (SDA GPIO4, SCL GPIO5; SCK GPIO0, MOSI GPIO1,
  MISO GPIO24; ADC GPIO3; PWM GPIO7), and `Lcd`, `Ds1307` and `SevenSegment` run unchanged. `chipsharp check` refuses
  a constant frequency outside these ranges (PWM 1 to 1,000,000 Hz, I2C 200 to 1,000,000, SPI 46,875 to 26,000,000).

### Examples for the ESP32-C5

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32c5-devkitc` in their folders, or flashed with
`chipsharp flash ... -t esp32c5-devkitc` (through the USB-C port marked **USB** or **UART**, BOOT and RESET if esptool
cannot connect); each has a README with its wiring and a `chipsim esp32c5` command. They use the portable API alone
(`Pin`, `Timing`, `[Interrupt]`, `Console`), so the same C# builds for the Pico by changing the pin numbers and `-t`, on
pins the board leaves a program (the board's own LED is a WS2812, not a pin to switch; the LCD traffic light also uses pins 0, 1, 2, 3, 11 and 12 for its 7-segment display, as its README explains).

| Example | What it does | Image, SRAM |
|---|---|---|
| `esp32c5-blink` | Blinks an external LED on GPIO 4 with a delay loop | 2.1 KB, 2.3 KB |
| `esp32c5-button` | A button between GPIO 5 and GND (`Pull.Up`) toggles the LED on GPIO 4 through the pin event | 2.0 KB, 2.3 KB |
| `esp32c5-serial` | A command prompt on the USB console (`on`, `off`, `blink 200`, `status`) with `Console.ReadLine` and a `Dictionary<string, Action<string>>` | 21.4 KB, 22.8 KB + heap |
| `esp32c5-timer-blink` | Blinks the LED from the timer event while `Main` prints the uptime from a `Stopwatch` and `DateTime.Now` | 13.3 KB, 13.7 KB + heap |
| `esp32c5-classes` | A two-lane traffic light (6 LEDs, a button on GPIO 9 that cuts a green): `readonly record struct Lane`, a `Signal` class, an iterator over the steps, `List<Lane>`, status lines on the console | 13.9 KB, 15.2 KB + heap |
| `esp32c5-lcd-traffic-light` | The `PicoTrafficLightLcd` traffic light as it is (only pins and the I2C bus differ): `List<Lane>`, `record struct`s, an iterator, a 16x2 LCD (I2C 0x27), a 7-segment turn countdown, a heartbeat on the timer event and a button on the pin event; same console and LCD text as on the Pico | 20.5 KB, 21.9 KB + heap |
| `esp32c5-servo` | A servo on GPIO 6 sweeping 0 to 180 degrees with `Pwm.PulseMicroseconds` at 50 Hz | 7.1 KB, 7.4 KB |
| `esp32c5-lcd-clock` | A DS1307 and a 16x2 LCD on I2C bus 0 (SDA 4, SCL 5) show the date and the time, with `DateTime` | 25.8 KB, 26.2 KB + heap |

Wokwi has a part for the board (`board-esp32-c5-devkitc-1`, beta), so each example has a `diagram.json`, wired directly;
their circuits have not been tried in Wokwi (upload the example's `.bin`, see the Wokwi line of the ESP32-C5 chapter).

### The ESP32-C5 limits

What the ESP32-C5 does not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| Wi-Fi 6, Bluetooth LE, Thread and Zigbee | Out of scope: Espressif's radio drivers are closed binaries, and there is no API for them |
| The CPU's speed | 48 MHz (the crystal, as the ROM leaves it; 80 MHz behind ESP-IDF's bootloader, which leaves the CPU there): the runtime does not change the clock. 160 or 240 MHz need ESP-IDF's `pmu_init` first (the PMU's states, the regulators' voltages from the eFuses), which ChipSharp does not do; the build refuses `"clockHz": 160000000` until that is tried on a board, and any other value but 48000000 |
| The RGB LED (a WS2812 on GPIO 27) | No API yet: it is not a pin to switch, and the examples use an external LED on GPIO 4 |
| The 8 MB of PSRAM, and flash execute-in-place | Unused: the program and the heap live in the SRAM (369.4 KB usable; the largest image is 353.4 KB without a heap, 129.4 KB with the 224 KB heap) |
| The LP core and deep sleep | Not used |
| The ADC | Uncalibrated: neither of ESP-IDF's calibrations is done (the SAR's offset code from the eFuses, written through the analog I2C; the line and curve fitting of readings against eFuse values, `adc_cali_curve_fitting.c`), which together give +-15 mV over 0 to 3.3 V (datasheet Table 5-6). Readings are on the TRM's nominal scale (4095 is 4.4 V at 12 dB, `Adc.Reference`), and a chip's reference is 1000 to 1200 mV where the design's is 1100 (ESP-IDF's ADC calibration guide for the C5): `Adc.Volts` can be up to about 9% off, plus an offset at 0 V that no source gives. The temperature sensor's accuracy (`Adc.Temperature`) is the sensor's own, uncalibrated |
| `Console.ReadLine` | Does not echo what is typed: turn on the terminal's local echo |
| `float` and `double` | In software, bit for bit like .NET, and slower than on a chip with an FPU |
| Pins | GPIO 13-22 are not available (USB and the module's flash and PSRAM); the strapping pins are read at reset (see above); UART0 only on GPIO 11 and 12 |
| Frequencies | PWM 1 Hz to 1 MHz (6 outputs on up to 4 different frequencies), I2C 200 Hz to 1 MHz, SPI 46,875 Hz to 26 MHz, UART0 100 to 3,000,000 baud. A constant outside is refused by `check`; one that only the running program knows stops it with a message |
| Memory | A program that does not fit the SRAM stops the build, saying how much it needs, and, when its code is most of what it needs, naming its three biggest functions (from ld.lld's map), as the SDCC chips' message does |
| The USB console's PHY clock | The USB Serial/JTAG PHY runs on a 48 MHz clock from the BBPLL, and stops when the PLL does (TRM v1.1, 37.2 and 37.5; ESP-IDF's `USB_SERIAL_JTAG_LL_PHY_DEPENDS_ON_BBPLL` for the C5). From the sources: the ROM prints its boot messages on that port by default (TRM 10.2.4), so the PLL runs while it boots, and the TRM has the port work after boot-up with no setup; behind ESP-IDF's bootloader the CPU itself runs on the PLL. The runtime never powers the PLL down (ESP-IDF keeps it on for the port: `rtc_clk_bbpll_add_consumer`). Not from the sources, so for a board to show: that the ROM leaves the PLL running when it jumps to `Name.rom.bin` (an eFuse can turn its USB messages off). If the USB port stays silent after a ROM-direct flash, write `Name.bin` at `0x10000` behind ESP-IDF's bootloader instead, which runs the CPU on the PLL |
| **Not yet tried on a real board** | The start-up on silicon (the ROM loading the image, the watchdog stops, the CLIC), the USB console after a ROM-direct boot (see the USB PHY row), flashing (tested against a stand-in esptool; `write-flash` never run), the ADC's power-up (the modem front end and PWDET registers, as ESP-IDF's sources say), the I2C recovery after a NACK, and the Wokwi diagrams |

## ESP32 and ESP32-S3 (Xtensa)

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
chipsharp flash bin\Release\net10.0\Esp32Blink.dll -t esp32-devkitc      # builds, then esptool writes Esp32Blink.rom.bin at 0x1000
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
| Flash, the images | 4 MB; `Name.rom.bin` at `0x1000` (chip id 0), `Name.bin` at `0x10000` | 8 MB; `Name.rom.bin` at `0x0` (chip id 9), `Name.bin` at `0x10000` |
| USB, the console | One port, a USB-to-UART bridge on UART0 (GPIO 1 TX, GPIO 3 RX): the console, at 115200 baud | Two Micro-USB ports, **USB** (the chip's own USB Serial/JTAG, GPIO 19 and 20) and **UART** (a CP2102N on UART0, GPIO 43 TX, GPIO 44 RX): the console writes to both (UART0 at 115200 baud) and reads either |
| Time | TIMG0's timer 0, 8 ticks a microsecond | SYSTIMER, 16 ticks a microsecond |
| Pins a program has | GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 (34-39 inputs only, without pulls) | GPIO 0-18, 21, 38-42 and 45-48 |
| Serial ports | UART0 (the console's) on GPIO 1 and 3, UART1 and UART2 on any pins; 39 to 5,000,000 baud | UART0 (the console's) on GPIO 43 and 44, UART1 and UART2 on any pins; 100 to 2,500,000 baud |
| I2C | Buses 0 and 1 on any pins that can drive, 1221 Hz to 1 MHz | Buses 0 and 1 on any pins, 200 Hz to 1 MHz |
| SPI | Bus 0 (SPI2) and bus 1 (SPI3): 77 Hz to 40 MHz on their own IO MUX pins, to 13.3 MHz on any others (20 MHz with no rx pin) | Bus 0 (GP-SPI2) and bus 1 (GP-SPI3) on any pins, 39,063 Hz to 20 MHz |
| Analog inputs | 18 (ADC1's 8 and ADC2's 10; the board leaves 12), 12 bits; no temperature sensor | 20 (ADC1's 10 and ADC2's 10; the board leaves 18), 12 bits; the temperature sensor |
| PWM | 16 outputs (the LEDC's 8 high-speed and 8 low-speed channels) on up to 8 frequencies, 1 Hz to 1 MHz | 8 outputs on up to 4 frequencies, 5 Hz to 1 MHz |
| The board's LED | None a program can switch (its one LED is the power LED) | An RGB LED (a WS2812) on GPIO 38 (48 on a v1.0 board), no API yet |
| Wokwi's part | `board-esp32-devkit-c-v4` | `board-esp32-s3-devkitc-1` |

### Setting up for the ESP32 and the ESP32-S3

| What | Why, and where |
|---|---|
| Espressif's LLVM (esp-clang, its esp-22.1.4 release or later) | LLVM's own releases have no Xtensa, so these targets build with Espressif's (the target's `"clang.llvm"`). Download `clang-esp-22.1.4_...-x86_64-w64-mingw32.tar.xz` from [its releases](https://github.com/espressif/llvm-project/releases) and unpack it so that its clang is `D:\Tools\esp-clang\esp-clang\bin\clang.exe`, or anywhere with `CHIPSHARP_ESP_CLANG` set to its clang or its `bin` folder. The build takes clang from the build's ClangPath option, else `CHIPSHARP_ESP_CLANG`, else that folder, never from `CHIPSHARP_CLANG` or the PATH, which are the installed LLVM's; its ld.lld is next to it. The tests that need it are skipped, saying why, without it |
| [esptool](https://github.com/espressif/esptool) | Only to flash a board: `py -m pip install esptool`. ChipSharp finds it through `CHIPSHARP_ESPTOOL` (the file or its folder), the PATH (`esptool`, `esptool.py`), `D:\Tools\esptool\Scripts`, then Python's module (`py -m esptool`); esptool 4 and 5 both work (`write_flash` for 4, `write-flash` for 5: `esptool version` says which) |
| The USB-to-UART bridge's driver | The DevKitC's bridge is a CP2102N (Silicon Labs' CP210x driver); other ESP32 boards have a CH340 or CH9102 (WCH's). The S3's port marked **UART** is a CP2102N too |
| [Espressif's QEMU](https://github.com/espressif/qemu/releases) | Only for the tests that run in it (`qemu-system-xtensa`, with the chips' ROMs): `CHIPSHARP_ESP_QEMU`, the PATH or `D:\Tools\esp-qemu\qemu\bin` (see [Espressif's QEMU](#espressifs-qemu-the-esp32-and-the-esp32-s3)) |

### Build, simulate and flash on the two boards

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
  [Espressif's QEMU](#espressifs-qemu-the-esp32-and-the-esp32-s3)).
- **On a board.** `chipsharp flash Name.dll -t esp32-devkitc` (or the `Name.rom.bin`) builds, then runs `esptool --chip
  esp32 -p <port> -b 460800 write-flash 0x1000 Name.rom.bin` through the DevKitC's one USB port, its USB-to-UART bridge
  (the ESP32 has no USB of its own): a CP2102N (`10C4:EA60`) on Espressif's board, a CH340 (`1A86:7523`), a CH9102
  (`1A86:55D4`) or a CH343 (`1A86:55D3`) on others. esptool puts the chip into the ROM's download mode through the
  bridge's DTR and RTS lines; if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash
  again. On the S3 it is `esptool --chip esp32s3 ... write-flash 0x0 Name.rom.bin`, through the port marked **USB** (the
  chip's own USB Serial/JTAG, `303A:1001`, which `flash` takes first), else the one marked **UART**; **BOOT** and **RST**
  if esptool cannot connect. `--port COM6` says which port when there is more than one. The program starts at the next
  reset (esptool resets the chip when it is done). Writing `Name.rom.bin` replaces ESP-IDF's bootloader; to keep it,
  write `Name.bin` at `0x10000` instead. `chipsharp flash` refuses `Name.bin`, an image for another chip and a board
  file whose `"esptool"` chip or offset disagrees with its chip id, before esptool runs.
- **In Wokwi.** Upload `Name.bin`, not the `.rom.bin` (F1, "Upload Firmware and Start Simulation..."; nothing to
  merge): Wokwi runs a `.bin` as an app at `0x10000` behind ESP-IDF's own bootloader, as Espressif's QEMU does in the
  tests. Wokwi has a part for each board, and every example has a `diagram.json`; they have **not been tried in Wokwi**
  (it needs an account).

### The two images and the boot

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

### How it works on Xtensa

- **The code.** The triple is `xtensa-esp-unknown-elf`, and `-mcpu=esp32` or `-mcpu=esp32s3` picks the core (the chip's
  `"cpu"`, which the runtime requires: without it clang would use the CALL0 ABI). The code is the **windowed ABI**'s
  (`entry`, `call8`, `retw`: a function sees 16 of the core's 64 registers, and the window overflow and underflow
  exceptions spill a caller's registers to its stack and back); floats and doubles are passed in the address
  registers, so the program's LLVM code and the runtime's C agree. `float` is the FPU's (both chips have the
  single-precision FPU, coprocessor 0; division and square root are compiler-rt's `__divsf3` and the math functions),
  `double` and 64-bit division are in software (compiler-rt's files and the RISC-V runtime's `riscv32_helpers.c`,
  shared). `.S` files go through Espressif's GNU assembler, which esp-clang runs for them. Before a float (32 bits)
  becomes an unsigned integer, the code generator makes -0.0 +0.0 (`ClearsNegativeZero`, a compare and a select on
  those conversions only; see [differences](#on-the-esp32-and-the-esp32-s3)).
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

### What runs on the ESP32 and the ESP32-S3

Every program of the test corpora (the samples and the language and library corpora, 159 programs) is built for both
boards and run in chipsim, each printing byte for byte what .NET prints: **159 of 159 on the ESP32 and 159 of 159 on the
ESP32-S3**, those that make objects (65) with the target's heap, the rest without (the backend conformance suite's
`esp32-devkitc` and `esp32s3-devkitc`, 318 cases). Nothing is skipped: doubles, 64-bit division, the transcendental
functions, text of every kind, try/finally and throw's text, recursion through the register windows, a 40 KB array on
the stack, the collector after the windows' spill, all run. The independent check is Espressif's QEMU: the backend
suite's `esp32-devkitc+qemu` and `esp32s3-devkitc+qemu` run the same corpus there, each program built as `chipsharp
build` builds it, with its runtime's console on UART0 (QEMU's runner, see [Espressif's
QEMU](#espressifs-qemu-the-esp32-and-the-esp32-s3)): **159 of 159 on each chip in QEMU too**, chipsim and QEMU never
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
| `esp32c5-blink` | 2.1 KB, 2.3 KB | 3.7 KB, 568 bytes | 4.3 KB, 4.3 KB |
| `esp32c5-button` | 2.0 KB, 2.3 KB | 4.1 KB, 588 bytes | 4.3 KB, 4.3 KB |
| `esp32c5-timer-blink` | 13.3 KB, 13.7 KB + heap | 15.3 KB, 1.5 KB + heap | 17.6 KB, 17.7 KB + heap |
| `esp32c5-serial` | 21.4 KB, 22.8 KB + heap | 20.8 KB, 6.5 KB + heap | 27.9 KB, 29.0 KB + heap |
| `esp32c5-classes` | 13.9 KB, 15.2 KB + heap | refused: its button is GPIO 9, the ESP32's flash | 18.3 KB, 19.4 KB + heap |
| `esp32c5-servo` | 7.1 KB, 7.4 KB | refused: GPIO 6, the ESP32's flash | 10.3 KB, 10.4 KB |
| `esp32c5-lcd-clock` | 25.8 KB, 26.2 KB + heap | 28.1 KB, 4.4 KB + heap | 32.6 KB, 32.8 KB + heap |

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

### The ESP32's runtime

`src/ChipSharp.Runtime.Esp32` gives the ESP32-DevKitC the hardware contract's chip half: an ordinary ChipSharp program
blinks, reads buttons, runs timer and pin events, prints and reads on the console, and makes objects, on the board as it
comes (freestanding C on the registers of Espressif's SVD, every fact with its source).

- **The clock.** The ROM leaves the CPU on the 40 MHz crystal after a power-on reset; ESP-IDF's bootloader (what
  `Name.bin` runs behind: Wokwi, a devkit with its factory bootloader) leaves it on the PLL at 80 MHz, and APB, which
  the timers and UART0 count, follows the CPU's source. So the start-up puts the CPU and APB on the crystal itself,
  ESP-IDF's `rtc_clk_cpu_freq_to_xtal(40, 1)` (the divider 1, REF_TICK's 39, `SOC_CLK_SEL` the crystal, the digital
  core's voltage 1.10 V), after UART0 has sent what it holds, and sets UART0 back to 115200 baud at 40 MHz. Proved in
  QEMU, which models the clock source and the timers' clock: the same program, booted by the ROM and behind both
  bootloaders (espflash's ESP-IDF v6.1 and arduino-esp32's v5.5), times 200 ms delays at 200 ms by both its own clock and
  RTC_CNTL's slow clock, which the switch does not move; without the switch, behind a bootloader, they took 100 ms.
  `"clockHz"` is 40000000; the build takes no other.
- **Pins**: GPIO 0-19, 21-23, 25-27 and 32-39 (20 is the ESP32-PICO-V3's alone; 24 and 28-31 do not exist), through the
  GPIO matrix's simple output and the IO MUX (whose registers are not in GPIO order: a table). GPIO 34-39 are inputs only
  without pulls: `Pin.Output` and a pull on them do nothing. The RTC pads (0, 2, 4, 12-15, 25-27, 32-39) take their
  pulls in RTCIO (`RUE`, `RDE`): IO MUX's `FUN_WPU` and `FUN_WPD` do nothing there (ESP32 errata GPIO-3.6), the classic
  ESP32 bug; an RTC pad is given back to the IO MUX (`MUX_SEL` cleared) when a pin is set up. `chipsharp check` refuses
  GPIO 6-11 (the module's flash), 37 and 38 (the chip's, but neither the WROOM-32 nor the DevKitC's headers bring them
  out) and the numbers the chip does not have.
- **Time**: the delays, `Stopwatch`, `Environment.TickCount64` and `DateTime.Now` on TIMG0's timer 0 (APB over 5, 8 ticks
  a microsecond, from 0 at start-up), the timer event on timer 1; an alarm whose time has passed is set again a few
  microseconds ahead (the ESP32's comparator may miss it, as ESP-IDF's `esp_timer` knows). The waits sleep (`WAITI 0`,
  which unmasks and waits in one instruction, so no interrupt is slept through).
- **The pin event** on the GPIO's level interrupts, not its edge ones: an edge can be lost when the status registers of
  its group are written (ESP32 errata GPIO-3.14, every revision); as the errata says, the level the pin is not at
  interrupts, and the handler turns it the other way and tells a rising change from a falling one.
- **Interrupts** through the interrupt matrix to level-1, level-triggered CPU interrupts that are not the core's own nor
  ESP-IDF's Wi-Fi's: 2 the delays, 3 the timer event, 9 the GPIO, 12 UART0's input for the console, 13 the serial ports
  a program opens and `Uart.Watch`'s software interrupt (`esp32_chip.h`); every other source routed to 6 (none).
- **The console** on UART0 (GPIO 1 TX, GPIO 3 RX), the DevKitC's USB port, at 115200 baud, both ways: writes through the
  FIFO's AHB address (errata CPU-3.3), reads with the interrupts masked (CPU-3.21, UART-3.17), `Console.Read` asleep
  until UART0's interrupt (RXFIFO_FULL or the line's timeout); .NET's messages for a failure, then the failure stop.
- **The heap**: 128 KB of DRAM's 192 KB (16 KB of stack, 48 KB for the constants and variables, of which the corpus
  needs 14 KB at most; the code is in IRAM's 128 KB), the shared allocator and collector.

Each part is only in a program that uses it (the GPIO's interrupt handler, too, through a pointer the first `Pin.Watch`
sets, and the serial ports' through one the first `Uart.Open` sets: a program that uses no peripheral carries that
pointer and the 15-byte stub that calls it, and nothing else of them).

**How it was proved.** In chipsim's `esp32` (the conformance suite's `esp32-devkitc` cases: pins and pulls, inputs,
the pin event, the delays, the timer event, `After`, the clock, the console both ways, a failure, the pull's link) and
in Espressif's QEMU (`tests/ChipSharp.Tests/Qemu/Esp32RuntimeQemuTests.cs`, on the tests' QEMU runner: the timing
under the three boot routes, `Console.ReadLine` with UTF-8, the timer event and a failure's message; the conformance
suite's console cases, and the backend suite's corpora on `esp32-devkitc+qemu`: all 159 programs, objects, strings,
collections and the collector among them, print what .NET prints). QEMU's esp32 machine does not model the GPIO (its
registers read 0, no input, no interrupt), the IO MUX, RTCIO or APB_CTRL (unimplemented devices): there the register
writes are what QEMU's memory trace (`-d trace:memory_region_ops_write`) logs, checked against the TRM; and chipsim,
which models the pins, takes an RTC pad's pulls from RTCIO as the chip does.

### The ESP32's peripherals

`Uart`, `I2c`, `Spi`, `Adc` and `Pwm` are in `src/ChipSharp.Runtime.Esp32` too (`esp32_uart.c`, `esp32_i2c.c`,
`esp32_spi.c`, `esp32_adc.c`, `esp32_pwm.c`, their shared helpers in `esp32_bus.h`), freestanding C on the registers,
each fact with its source in the TRM (v5), the errata or ESP-IDF (v5.5). ChipSharp.Components' drivers run on the
DevKitC as they are, only the pins changed: the I2C LCD, the DS1307, `SevenSegment` to a 74HC595 over SPI. Most of the
peripherals reach their pins through the GPIO matrix, so they go on nearly any pin; the board's `pinFunctions` are the
ones `chipsharp check` takes (never the flash's GPIO 6-11; 34-39 only as inputs).

```csharp
Uart.Open(1, tx: 27, rx: 26, baud: 115_200);                           // UART1, through the GPIO matrix
I2c.Open(0, sda: 21, scl: 22, frequency: 400_000);                     // I2C0 on the DevKitC's usual pins
Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 40_000_000, mode: 0);  // SPI3 (VSPI) on its own IO MUX pins
Adc.Input(36);                                                         // ADC1's channel 0: 0 to 4095
Pwm.Output(4, 50);                                                     // the LEDC: a servo's 50 Hz
```

- **Serial ports**: UART0 on GPIO 1 and 3 alone (the console's: `Uart.Open(0, 1, 3, baud)` sets the console's speed
  too, and `Console.Read` reads the port's buffer from then on), UART1 and UART2 on any pins (TX one that can drive, RX
  any); arduino-esp32's 27 and 26 for UART1 and 25 and 4 for UART2 are free on the DevKitC (UART1's own IO MUX pins are
  the flash, UART2's the WROVER's PSRAM). 39 to 5,000,000 baud from the APB's 40 MHz (115200 is 115212, 0.01% fast).
  From `Open` on, CPU interrupt 13 moves the bytes from a port's 128-byte FIFO into its 256-byte buffer, on
  RXFIFO_FULL (16 bytes) or the line's timeout (RX_TOUT counts 8 bit times on the ESP32); the uart event runs in it,
  and `Uart.Watch` runs it at once for bytes that already wait, through the interrupt matrix's software interrupt, its
  reason kept in memory as ESP-IDF's crosscore code keeps it. The FIFOs as the errata want: written through their AHB
  address (CPU-3.3), read with the interrupts masked (CPU-3.21, UART-3.17), the receive FIFO emptied by reading it
  (ESP-IDF: its RXFIFO_RST does not work; UART2 has none).
- **I2C**: bus 0 (I2C0) and 1 (I2C1) on any two pins that can drive, open-drain with the chip's pull-ups (weak: a bus
  wants its own resistors), 1221 Hz to 1 MHz (100 and 400 kHz exactly). The ESP32's command-list controller, the ESP32's
  own op codes (RSTART 0, WRITE 1, READ 2, STOP 3, END 4), a longer transfer several lists of up to 32 bytes; its quirks as
  ESP-IDF works round them: the TX FIFO written through AHB and the RX FIFO read through DPORT (the TRM says it has no
  FIFO mode; ESP-IDF uses it with these two rules); a NACK stops the list without a STOP, so the runtime sends one; the
  ESP32 has no FSM reset and no hardware bus clear, so after a time-out, ten NACKs in a row or a bus left busy, the
  controller is reset and the bus cleared by hand (up to nine SCL clocks while SDA is low, then a STOP); the SCL stretch
  time-out ten bus clocks of APB cycles (its 20-bit TO); SCL high for HIGH_PERIOD + 6 + the filter's 7 cycles.
- **SPI**: bus 0 is SPI2 (HSPI) and bus 1 SPI3 (VSPI) (SPI0 and SPI1 are the flash's). On the bus's own IO MUX pins
  (SPI2: SCK 14, TX 13, RX 12; SPI3: 18, 23, 19) up to the APB's 40 MHz; on others, through the GPIO matrix, up to
  13.3 MHz with an rx pin (the matrix delays an input two APB cycles, 50 ns at 40 MHz: TRM v5.9, 20.4.2; a full-duplex
  read at APB / 2 would need dummy cycles, so the top is the APB over 3, as ESP-IDF's `spi_hal_get_freq_limit` works it
  out) and 20 MHz without one (outputs are not delayed); 77 Hz up, the nearest at or below; modes 0 to 3, MISO sampled
  late where ESP-IDF's timing says (`MISO_DELAY_MODE`, with `CK_I_EDGE` as the reset and ESP-IDF leave it). The CPU moves the bytes, 64 a transaction (SPI_W0-W15), no DMA. On the DevKitC
  SPI3's pins are free; SPI2's are JTAG's, and GPIO12 a strapping pin (a device that drives it high at reset makes the
  flash 1.8 V).
- **Analog inputs**: ADC1's GPIO 32-39 and ADC2's 0, 2, 4, 12-15 and 25-27 (on the DevKitC's headers 36, 39, 32-35, 4, 13,
  14 and 25-27: no strapping pin), 12 bits (0 to 4095), every one at 12 dB, one conversion at a time on the RTC
  controllers as ESP-IDF's `adc_oneshot` does it. ADC2 belongs to Wi-Fi while Wi-Fi runs; ChipSharp runs no Wi-Fi, so
  both are the program's. `Adc.Volts` is the reading over 4096 times 3.0 times the chip's Vref, from its eFuses (1100 mV
  without one: 3.3 V), ESP-IDF's line for 12 dB without its offset (about 142 mV), its curve above a reading of about
  2880 or the two-point calibration; the datasheet's accurate range 150 to 2450 mV. Errata GPIO-3.11: powering the ADC
  pulls GPIO 36 and 39 low for about 80 ns, once, at the first `Adc.Read`. **No temperature sensor**: the TRM documents
  none and ESP-IDF's driver does not support the ESP32, so `adcTemperature` is false and `chipsharp check` refuses
  `Adc.Temperature` (a program that reaches it all the same stops with a `PlatformNotSupportedException`).
- **PWM**: the LEDC's 16 channels on any pin that can drive: 8 high-speed on 4 timers, used first, then 8 low-speed on
  4 more; outputs at one frequency share a timer, so 8 frequencies at once (a ninth stops the program, saying so), 1 Hz to
  1 MHz from the APB. The finest resolution that fits, up to 19 bits (at 20, ESP-IDF says, 100% is not reachable), and of
  it and the four below the one whose divider comes nearest: 1 kHz exactly at 14 bits, a servo's 50 Hz at 16 (a step of
  0.305 µs: 1500 µs is 1499.94). A low-speed timer and channel take new settings on their PARA_UP; on the ESP32 a duty must
  be taken before the next is set (DUTY_START clears), so a second within a period waits for it. No fades (so errata
  LEDC-3.12's decremental fade cannot happen).

Sizes, from `chipsharp build -t esp32-devkitc` of short programs that use one peripheral each:

| Program | IRAM (code) | DRAM (constants, variables) |
|---|---|---|
| A blink (no peripheral) | 3.7 KB | 568 bytes |
| UART1's echo (`ReadByte`, `WriteByte`) | 5.6 KB | 2.3 KB (the three ports' state and buffers, 828 bytes) |
| An analog input printed every 500 ms | 5.4 KB | 952 bytes |
| A 74HC595 over SPI3 (`Spi.Write`, a latch pin) | 5.7 KB | 1.6 KB |
| A servo (`Pwm.Output` at 50 Hz, `PulseMicroseconds`) | 8.0 KB | 1.7 KB |
| The I2C LCD (`Lcd.Line`, `Lcd.Write` of a number) | 8.3 KB | 1.7 KB |
| The DS1307 read, its seconds printed | 9.3 KB | 2.0 KB |
| `esp32c5-lcd-clock`, built for the DevKitC unchanged | 28.1 KB | 4.4 KB + 128 KB heap |

**How it was proved.** In chipsim's `esp32`, which models the ESP32's UART1 and UART2, LEDC, I2C, SPI2 and SPI3 and SAR
ADC and the GPIO matrix's peripheral signals (`src/ChipSharp.Simulators/Esp32`): the conformance suite's peripheral and
serial cases on `esp32-devkitc`, the drivers end to end (`tests/ChipSharp.Tests/Xtensa/Esp32ComponentsTests.cs`: the
LCD's text, the DS1307 running and halted, the 74HC595), and `Esp32PeripheralTests.cs`: both serial ports both ways and
the uart event, PWM in both groups and a servo's pulse, a ninth frequency's message, SPI's clocks on the IO MUX and
through the matrix and a 100-byte transfer, an I2C device that holds the clock and the bus's recovery, 41-byte
transfers, the analog readings, `chipsharp check`'s refusals, and that a program links only the peripherals it uses. In
Espressif's QEMU (`tests/ChipSharp.Tests/Qemu/Esp32PeripheralQemuTests.cs`): UART1 and UART2 both ways on its serial
ports and the uart event for bytes that waited; I2C against its TMP105 at 0x48 (a write, a repeated start, NACKs, I2C1
with nothing on it); the LEDC's duties in both groups through its LED brightness trace; SPI2's and SPI3's transactions
and settings in its memory trace. QEMU showed two register read-backs the runtime had relied on (the software
interrupt's and GPIO's OUT_SEL, which QEMU reads as 0): it no longer does. QEMU models no GPIO matrix, IO MUX or ADC,
and its I2C and SPI take no time: the pins, the analog inputs and the timing are chipsim's alone.

### Examples for the ESP32

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32-devkitc` in their folders, or flashed with
`chipsharp flash ... -t esp32-devkitc` (see [Build, simulate and flash on the two
boards](#build-simulate-and-flash-on-the-two-boards)); each has a README with its wiring, why those pins, and a
`chipsim esp32` command, which its test runs as written. They use the portable API alone (`Pin`, `Timing`,
`[Interrupt]`, `Console`, `Pwm`, `I2c`, and ChipSharp.Components' `Lcd`, `Ds1307` and `SevenSegment`), so the same C#
builds for the Pico or the ESP32-C5 by changing the pin numbers and `-t`. The DevKitC has no LED a program can switch (its one LED is the power
LED), so the LEDs are external ones, and the pins are those nothing else on the board needs: no strapping pin (0, 2, 5,
12, 15), no flash pin (6-11, which `chipsharp check` refuses), not UART0's 1 and 3 (the console), JTAG's 13 and 14, the
WROVER modules' PSRAM pins 16 and 17 or the input-only 34-39; the button's GPIO 19 is a digital pad, whose pull-up is
the IO MUX's; I2C is on 21 and 22, the DevKitC's usual pins, and the servo on 18. The LCD traffic light needs 14 pins,
so three of its segments go on 2 and 12 (strapping pins pulled down at reset, which a segment to GND keeps low) and 13
(JTAG's), as its README says. The console is UART0 at 115200 baud.

| Example | What it does | IRAM (code), DRAM |
|---|---|---|
| `esp32-blink` | Blinks an external LED on GPIO 23 with a delay loop | 3.7 KB, 568 bytes |
| `esp32-button` | A button between GPIO 19 and GND (`Pull.Up`) toggles the LED on GPIO 23 through the pin event | 4.1 KB, 588 bytes |
| `esp32-serial` | A command prompt on the console (`on`, `off`, `blink 200`, `status`) with `Console.ReadLine` and a `Dictionary<string, Action<string>>` | 20.8 KB, 6.5 KB + heap |
| `esp32-timer-blink` | Blinks the LED from the timer event while `Main` prints the uptime from a `Stopwatch` and `DateTime.Now` | 15.3 KB, 1.5 KB + heap |
| `esp32-classes` | A two-lane traffic light (6 LEDs on GPIO 25-27 and 21-23, a button on GPIO 19 that cuts a green): `readonly record struct Lane`, a `Signal` class, an iterator over the steps, `List<Lane>`, status lines on the console | 14.8 KB, 4.5 KB + heap |
| `esp32-traffic-light` | The CH32V003's traffic light with LEDs only (red, yellow, green on GPIO 25-27, a heartbeat on GPIO 23 from the timer event, a pedestrian button on GPIO 19), no heap; the same console lines as the Pico's, the Uno's, the CH32V003's and the ESP32-C5's LCD traffic lights | 7.4 KB, 816 bytes |
| `esp32-servo` | A servo on GPIO 18 sweeping 0 to 180 degrees with `Pwm.PulseMicroseconds` at 50 Hz (the LEDC); a step takes two PWM periods, as a duty waits until the one before is taken | 9.1 KB, 1.9 KB |
| `esp32-lcd-clock` | A DS1307 and a 16x2 LCD on I2C bus 0 (SDA 21, SCL 22) show the date and the time, with `DateTime` | 28.1 KB, 4.4 KB + heap |
| `esp32-lcd-traffic-light` | The owner's `PicoTrafficLightLcd` as it is (only the pins and the I2C bus differ): `List<Lane>`, `record struct`s, an iterator, a 16x2 LCD (I2C 0x27 on 21 and 22), a 7-segment turn countdown, a heartbeat on the timer event and a button on the pin event; the same console and LCD text as on the Pico | 22.6 KB, 6.2 KB + heap |

The heap is 128 KB of DRAM beside what the table says. Each is proved in chipsim's `esp32` by its test
(`tests/ChipSharp.Tests/Xtensa/Esp32ExampleTests.cs`): the pins' times, the button's presses, the console's lines and
what is typed on it, the servo's pulse widths as measured on its pin, the LCD's text (the clock's from a running and a
halted DS1307, and without an LCD; the traffic light's screens and lines those of the Pico's), and that the README's
wiring table, the circuit and the pins the program sets up are the same; the LCD traffic light's C# is checked to be
the C5's line for line but for the pin numbers. Each example's `diagram.json` is wired directly for Wokwi's
`board-esp32-devkit-c-v4` (the LCD a `wokwi-lcd1602` in I2C mode, the clock a `wokwi-ds1307`, the servo a
`wokwi-servo`), UART0 on the serial monitor; they have not been tried in Wokwi.

### The ESP32-S3's runtime

`src/ChipSharp.Runtime.Esp32s3`, on the `xtensa` runtime and the Espressif layer it shares with the ESP32-C5 (below),
gives an ESP32-S3-DevKitC-1 program the hardware contract's chip half: `Pin` (with pulls both ways), the pin and timer
events, the delays, the clock (`Stopwatch`, `DateTime.Now`, `Environment.TickCount64`, `Clock.Start`), `Registers`, the
console (`Console.Write`, `WriteLine`, `Read`, `ReadLine`, and the failures' messages), and the heap and garbage
collector; its peripherals are [below](#the-esp32-s3s-peripherals).

- **The console is on both Micro-USB ports.** What a program writes goes to the chip's own USB Serial/JTAG port (the port
  marked **USB**, GPIO 19 and 20) and to UART0 at 115200 baud (the port marked **UART**, a CP2102N on GPIO 43 TX and
  44 RX); `Console.Read` takes the next byte of whichever has one. Whichever port the PC is on, its terminal shows the
  program. That is ESP-IDF's own default on the S3 (UART0 the console, the USB Serial/JTAG port its secondary output:
  esp_system's Kconfig) and what the ROM does with its messages. The ESP32-C5's console is its USB port alone, because
  the C5 has one UART for programs and keeps it for `Uart`; the S3 has three, UART1 and UART2 on any pin through the
  GPIO matrix, so the console keeps UART0, which a program's `Uart` port 0 shares with it (below). The USB half is the
  C5's: packets, a zero-length packet after a full one, and a port with no PC dropped after 50 ms instead of waiting for
  ever. UART0 is set up on its first use the same whoever started the program: its clock the crystal (`SCLK_SEL` 3, as
  the ROM leaves it: `ESP_ROM_UART_CLK_IS_XTAL`), CLKDIV 347 3/16 (ESP-IDF's rounding, 115,212 baud), 8N1, the FIFOs
  emptied once the ROM's last bytes are out. A long text waits for UART0's line (87 us a byte); input on UART0 waits in
  its 128-byte FIFO until `Read` takes it.
- **Pins**: GPIO 0-21 and 26-48 (ESP-IDF's `SOC_GPIO_VALID_GPIO_MASK`, in two banks: GPIO_OUT and GPIO_OUT1); another
  number is ignored, as the contract says. Every pad has a pull-up and a pull-down. The board leaves a program GPIO 0-18,
  21, 38-42 and 45-48 (its `"pinFunctions"`), the same rule for every DevKitC-1: 26-37 are never a program's (26-32 the
  module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them), 19-20 are the USB port and
  43-44 UART0, the console's. GPIO 0, 3, 45 and 46 are strapping pins (0 is the Boot button; 45 high at reset makes the
  flash's supply 1.8 V), 39-42 are JTAG's only when the eFuses say so, and 38 (48 on a v1.0 board) is the RGB LED's.
- **Time** is SYSTIMER's (16 ticks a microsecond from the crystal), so it does not depend on the CPU's clock and is the
  same however the program was started: by the ROM, which leaves the CPU on the 40 MHz crystal (SYSCLK_CONF's reset,
  ESP-IDF's `CPU_CLK_FREQ_ROM`), or behind ESP-IDF's second-stage bootloader (`Name.bin`, Wokwi, a board's factory
  bootloader), which leaves it on the PLL at 80 MHz (`CPU_CLK_FREQ_MHZ_BTLD`). The start-up puts the CPU on the
  crystal, undivided, either way, as ESP-IDF's `rtc_clk_cpu_freq_to_xtal` does (`PRE_DIV_CNT` 0, then `SOC_CLK_SEL` 0),
  so APB is 40 MHz too; raising it needs ESP-IDF's PLL and voltage sequence, untried, and the build takes
  `"clockHz": 40000000` only. (The ROM never writes `SYSCLK_CONF`: its reset `PRE_DIV_CNT` of 1 is not applied while
  `CLK_DIV_EN` is clear, which a write of the register sets; chipsim models that.) In chipsim, which models the CPU's
  clock, the same program's delays, clock and timer event are the same at 40, 80 and 240 MHz while its busy loop runs 2
  and 6 times as fast; in QEMU, which does not model it (below), the same program prints the same times booted by the
  ROM and behind both prebuilt ESP-IDF bootloaders, and a second of the program's is a second on the PC's clock.
- **Interrupts** go through the interrupt matrix (`INTERRUPT_CORE0`, a source's map register holding the core's
  interrupt) to level-1, external, level-triggered interrupts of core 0, none that ESP-IDF keeps for the radio: 1 the
  delays' alarm (SYSTIMER's alarm 0), 2 the timer event (alarm 1), 3 the pin event (the GPIO source), 8 UART0's input
  and 9 the USB port's (each wakes `Console.Read`), 5 the uart event and 12 the serial ports' receive buffers; 13, 17
  and 18 are left free. Every other source is mapped to interrupt 6, one of the core's own (its timer 0), which takes
  nothing from the matrix, as ESP-IDF does (`INT_MUX_DISABLED_INTNO`) and the ESP32's runtime. The waits sleep in
  `WAITI 0`, which lowers the level and waits in one instruction, so an interrupt that comes between the check and the
  sleep is never lost.
- **The heap** is 256 KB, between the variables and the 16 KB stack at the top of SRAM1: 117.75 KB stay for the code,
  the constants and the variables (the largest program of the corpora needs 73 KB). A program that makes no object has
  the heap's bytes for them too.

**The Espressif layer** (`src/ChipSharp.Runtime.Espressif`, the class `EspressifRuntime`) is what the ESP32-C5 and the
ESP32-S3 share, written once: `espressif_runtime.c` (the start-up, the pins, SYSTIMER's count, the delays, the clock,
the registers), `espressif_events.c` (the timer and pin events), `espressif_usb_console.c` (the console on the USB
Serial/JTAG port, `Console.Read`, and a second port where the chip has one), `espressif_failures.c` (.NET's messages),
and `espressif_i2c.c`, `espressif_spi.c` and `espressif_pwm.c` (the buses and the LEDC,
[below](#the-esp32-s3s-peripherals)). The blocks were compared register by register in the two SVDs: SYSTIMER is the same (the C5 adds an ETM bit), the USB
Serial/JTAG controller is the same (the C5 adds line-coding interrupts), and the GPIO block and the IO MUX have the
same registers and fields by name at other offsets (the S3 has a second bank, its CPU's interrupt status is
`GPIO_PCPU_INT` where the C5's is `GPIO_PROCPU_INT`, and its matrix-input bit is bit 7 where the C5's is bit 8); the
UARTs (the C5's has the `_SYNC` registers and `REG_UPDATE`, its clock in PCR) and the clock and reset registers are not
the same, and stay each chip's. The code uses the registers' names; each chip's header (`esp32c5_chip.h`,
`esp32s3_chip.h`) has its data (its pins and banks, the interrupt sources and the lines they go to, which IO MUX
function is the GPIO matrix) and the few helpers its core needs (interrupts off and on, routing, enabling, the wait for
an interrupt), and the chip's runtime writes `espressif_chip.h`, which includes it. The layer also has the GPIO
matrix's helpers for the buses (`esp_pad`, `esp_connect_output`, `esp_connect_input`, `esp_open_drain`). The C5's
programs are what they were, a little smaller: when the layer came, every program of the corpora and every example was
28 to 72 bytes smaller (44 for most: the delay alarm's handler calls the wake instead of having it inlined), with the
same output and the same cycles, its static RAM 4 bytes either way (the `.bss` alignment after the smaller code). When
the buses moved into the layer, the C5's runtime listed them where its own were, so its objects kept their order, and
its programs stayed what they were: every program of the corpora and every example the same size and the same cycles,
`esp32c5-servo` 8 bytes smaller (7,264 to 7,256 bytes of program), the LCD clock and the LCD traffic light the same
(26,184 and 20,792).

**How it was proved.** In chipsim's esp32s3: the conformance suite's cases on `esp32s3-devkitc` (outputs, inputs,
pulls, the pin and timer events, the delays, the clock, the console out and in, a failure, no pull code for a program
that asks for none), the samples, the second bank's pins with pulls and edges, the times at three CPU clocks, and
`Console.Read` from UART0 and from USB. In Espressif's QEMU (`qemu-system-xtensa -machine esp32s3`, through the tests'
QEMU runner, [Espressif's QEMU](#espressifs-qemu-the-esp32-and-the-esp32-s3)): every program of the corpora, 159,
printing on UART0 what .NET prints (the backend suite's `esp32s3-devkitc+qemu`: the heap and the collector, classes,
strings, collections, exceptions, generics, delegates, dates, floats, ...), the conformance suite's console cases, the
same timing program loaded by QEMU, booted by the chip's ROM and behind espflash's and the arduino-esp32 core's ESP-IDF
bootloaders, printing the same times under `-icount` (and, without it, SYSTIMER's seconds those of the PC's clock),
`Console.ReadLine` and `Read` of UTF-8 sent to UART0, and an index out of range said as .NET says it. What QEMU's
esp32s3 does not model, so what chipsim checks instead: the GPIO block (its model answers `GPIO_STRAP` alone:
`GPIO_OUT`, `GPIO_ENABLE` and `GPIO_IN` read 0 whatever is written), the IO MUX (a stub), the USB Serial/JTAG controller
(a stub that reads 0: the console's USB half finds no PC and drops its bytes after 50 ms), and the CPU's clock
(`SYSCLK_CONF` reads the PLL at 80 MHz whoever boots, and ignores writes).

### The ESP32-S3's peripherals

`Uart`, `I2c`, `Spi`, `Adc` (with `Adc.Temperature`) and `Pwm` make ChipSharp.Components' drivers (the I2C character
LCD, the DS1307, the sensors, SevenSegment over SPI) run on the S3 as on the other boards. The S3's I2C controllers, its
general-purpose SPI controllers and its LEDC are the ESP32-C5's generation, register for register (the two SVDs compared
field by field, as for the GPIO block): their code is the Espressif layer's (`espressif_i2c.c`, `espressif_spi.c`,
`espressif_pwm.c`) and serves both chips, each chip's differences its data in its chip header. The ADCs are not the
C5's (the S3 reads them through SENS, the RTC controllers; the C5 through APB_SARADC), and the UARTs stay each chip's:
`esp32s3_adc.c` and `esp32s3_serial.c` are the S3's own. Every clock is the 40 MHz crystal, so no speed or frequency
depends on APB or the CPU's clock. None of it uses the PLL, the radio or a ROM function.

- **Uart**: ports 0, 1 and 2 are the chip's UART0, UART1 and UART2 (`"uart": 3`). Port 0 is UART0 on GPIO 43 and 44,
  its IO MUX pins, the board's UART port: the console's second port, which the program then shares with the console,
  as the Pico's UART0 is shared (the console writes there at the program's speed, and `Console.Read` takes the port's
  buffer too). Ports 1 and 2 go through the GPIO matrix to any of the board's pins (TX push-pull, RX with its pull-up).
  100 to 2,500,000 baud from the crystal (ESP-IDF's `uart_ll_set_baudrate`: an integer divider, then 12 bits and
  sixteenths; 115200 is 115,212 baud). Received bytes go to a 256-byte buffer a port from core interrupt 12; the uart
  event is core interrupt 5 (a watched port's source, and FROM_CPU_INTR0 for bytes that were already there).
- **I2c**: buses 0 and 1 (I2C0, I2C1) on any two of the board's pins, open-drain with their pull-ups, 200 Hz to 1 MHz
  (100 and 400 kHz exact: the crystal undivided, 200 and 50 cycles a half period). Where the S3 differs from the C5:
  CTR's `SDA_FORCE_OUT` and `SCL_FORCE_OUT` are 1 for open-drain (0 on the C5: each SVD, and ESP-IDF's
  `i2c_ll_enable_pins_open_drain`), and the clock is the controller's own `I2C_CLK_CONF` (the C5's is PCR's). On both, a
  refused address or byte ends with the STOP the controller sends itself (the TRM: "the master will generate an
  I2C_NACK_INT interrupt and a STOP condition"), which the runtime waits for (`BUS_BUSY`), as ESP-IDF does: nothing is
  reset for it (ESP-IDF resets the controller only after a time-out or on a busy bus; the S3's `FSM_RST` would not do it
  anyway, soc_caps.h: "FSM_RST only resets the FSM, not using it"). A held clock, or a bus that stays busy, resets the
  controller and on the S3 clears the bus with nine SCL pulses (`SCL_SP_CONF`, `SOC_I2C_SUPPORT_HW_CLR_BUS`). The state
  machines' own time-outs stay as the reset leaves them.
- **Spi**: bus 0 is GP-SPI2 (FSPI), bus 1 GP-SPI3, on any of the board's pins through the GPIO matrix, modes 0-3,
  39063 Hz to 20 MHz (the crystal over 1024 to over 2, the highest at or below the one asked for), 64 bytes a
  transaction. SPI2's IO MUX pins (SCK 12, MOSI 11, MISO 13) are used through the matrix like any others: on the S3
  the matrix behaves as the IO MUX pins do at 40 MHz or lower (ESP-IDF's SPI master guide for the S3), so the direct
  pins would add nothing at 20 MHz.
- **Adc**: ADC1's channels on GPIO 1-10 and ADC2's on 11-20 (the board leaves 1-18), one at a time through their RTC
  controllers as ESP-IDF's `adc_oneshot_read` does, 12 bits at 12 dB: 0 to 4095, and 4095 is 3.1 V (ESP-IDF's ADC guide
  for the S3: Vmax at 12 dB). ADC2 is the radio's too, which never runs here. Before each reading, as ESP-IDF's
  `adc_oneshot_read`, the SAR's reference (`ADC_SAR1_DREF` 4) and its initial code from the eFuses (ESP-IDF's
  `esp_efuse_rtc_calib_get_init_code`, "ADC calib V1") are written over the chip's internal analog I2C bus, by the bus
  master's registers as the S3's ROM writes them (its `rom_i2c_writeReg_Mask`, read from Espressif's ROM image: no ROM
  call). Not done: a chip whose eFuses hold no calibration keeps its initial code (ESP-IDF self-calibrates it), and the
  readings are not fitted to eFuse values (`adc_cali_curve_fitting.c`), so a reading may be some percent off the nominal.
  `Adc.Temperature` sets the sensor's range over the same bus (`TSENS_DAC` 15, -10 to 80 C, offset 0, as ESP-IDF's
  `temperature_sensor_ll_set_range`) and reads it with ESP-IDF's formula for that range (0.4386 * raw - 20.52), without
  the eFuse's correction (`TEMP_CALIB`).
- **Pwm**: the LEDC's 8 low-speed channels (the S3 has no high-speed ones) on any of the board's pins, on its 4 timers:
  4 frequencies at once, 5 Hz to 1 MHz from the crystal (`LEDC_CONF.APB_CLK_SEL` 3, XTAL; APB would be 40 MHz only while
  the CPU runs on the crystal, RC_FAST is about 17.5 MHz and not exact). A timer's resolution is the finest the
  frequency leaves, up to 13 bits: the counter has 14 (`SOC_LEDC_TIMER_BIT_WIDTH`; 20 on the C5), but a duty of 100% is
  broken at the widest resolution on the S3 (ESP-IDF's `ledc.c`: "due to a hardware bug, 100% duty cycle ... is not
  reachable when the binded timer selects the maximum duty resolution"; the ESP32 keeps to 19 of its 20 for the same
  bug). 13 bits at 50 Hz (a servo's pulse to 2.44 us), 5 at 1 MHz; 5 Hz is the lowest, as the divider's most (1024)
  and 2^13 make 4.8 Hz. A timer is set up as ESP-IDF's `ledc_timer_config` does: its divider and resolution and
  `PARA_UP` written while it is held in reset, then let go (a timer takes them at its next overflow otherwise, and one
  that never ran never overflows). A new duty takes effect at the next period (`DUTY_START` and `PARA_UP`, after a fade
  of one step in `CONF1`, as ESP-IDF's `ledc_set_duty`). `Pwm.Stop` turns the channel's signal off at its next period and
  leaves the timer running, as `ledc_stop` does.
- **What is not linked**: a program links a peripheral's code only when it uses it. One thing every S3 program has: the
  core's interrupt 12 is named by the dispatch, so its handler is a stub that calls through a pointer `Uart.Open` sets
  (as the ESP32's interrupt 13), 16 bytes of image; with `Console.Read`, the console's look at whether `Uart` has port 0
  adds 32 more. The first six examples are 16 to 48 bytes larger for it than they were before the peripherals came
  (`esp32s3-blink` 4,400 to 4,432 bytes, `esp32s3-serial` 28,544 to 28,592).

**How it was proved.** In chipsim's esp32s3 only: Espressif's QEMU models none of the S3's I2C, SPI, LEDC, ADC or GPIO
(`QemuModelTests`). The conformance suite's cases on `esp32s3-devkitc`: I2C to an MPU-6050 and to an address nothing
answers, SPI through a loopback, an analog input's readings, a PWM output's frequency and pulses until `Stop`, a serial
port both ways at 9600 baud, and the uart event. `Esp32s3PeripheralTests`: UART1 and UART2 through the matrix and the
uart event of bytes that waited, port 0 shared with the console, 8 outputs on 4 frequencies with a servo's pulse, the
ninth output and the fifth frequency refused, 5 Hz, 100% at 13 bits, SPI3 at 20 MHz and a 100-byte transfer, a device that holds the
clock and the bus's recovery, I2C1 with transfers longer than the FIFO, ADC1 and ADC2 and the temperature sensor, what
`chipsharp check` refuses, and what each program links. `Esp32s3ComponentsTests`: the `Lcd` driver writing on a 1602
on I2C0, the `Ds1307` read, set and started on I2C1, and `SevenSegment` to a 74HC595 over SPI3. chipsim runs the S3's
LEDC, I2C and SPI on the C5's models with the S3's layout and clocks (the same IP), and the ADCs on a model of SENS
(`EspS3Adc`) with the analog I2C bus's SAR block and the eFuses' calibration (`EspS3AnalogI2c`). Those models are as
strict as the TRMs where a lenient one would hide a board's failure (`Esp32s3StrictPeripheralTests`): the LEDC takes
a timer's and a channel's fields only with `PARA_UP`, at the next overflow (or at once while a timer is held in
reset), and 100% at 14 bits is not clean; the I2C controller takes its timing only with `CONF_UPGATE`, finishes no
list with a command it does not have, and sends its own STOP after a NACK; GP-SPI takes its settings only with
`CMD.UPDATE`; SYSTIMER stops while core 1, which never runs, is a core it is told to stall with; a conversion without
the SAR's reference and initial code, or a sensor read outside ESP-IDF's ranges, is said.

### Examples for the ESP32-S3

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32s3-devkitc` in their folders, or flashed with
`chipsharp flash ... -t esp32s3-devkitc` (see [Build, simulate and flash on the two
boards](#build-simulate-and-flash-on-the-two-boards)); each has a README with its wiring, why those pins, and a
`chipsim esp32s3` command, which its test runs as written. The first six are the ESP32's six on the S3's pins, the
same portable C# (`Pin`, `Timing`, `[Interrupt]`, `Console`); the servo, the LCD clock and the LCD traffic light are the
ESP32-C5's (`Pwm`, `I2c`, ChipSharp.Components' `Lcd`, `Ds1307` and `SevenSegment`): the servo's and the clock's C#
unchanged, pins and all, the traffic light's with only some pin numbers changed. The board's own LED is an RGB LED (a
WS2812 on GPIO 38, 48 on a v1.0 board), not a pin to switch, so the LEDs are external ones, on pins nothing else on the
board needs: no strapping pin (0, 3, 45, 46), not USB's 19 and 20, UART0's 43 and 44 (the console's), the module's flash
and PSRAM (26-37, which `chipsharp check` refuses), JTAG's 39-42 or the RGB LED. The LED and the button are the
ESP32-C5's examples' GPIO 4 and 5, lane 1 and the button of the classes example the C5's 4, 5, 6 and 9, the servo the
C5's 6, the LCD's I2C bus the C5's 4 and 5, all on the header with `RST`; the LCD traffic light's 14 pins are all plain
ones there too (its lights, button and LCD on the C5's pins, the heartbeat on 7 and the segments on 15-18 and 11-13).
The console is on both Micro-USB ports ([The ESP32-S3's runtime](#the-esp32-s3s-runtime)).

| Example | What it does | Code, SRAM1 in all |
|---|---|---|
| `esp32s3-blink` | Blinks an external LED on GPIO 4 with a delay loop | 3.9 KB, 4.3 KB |
| `esp32s3-button` | A button between GPIO 5 and GND (`Pull.Up`) toggles the LED on GPIO 4 through the pin event | 3.8 KB, 4.3 KB |
| `esp32s3-serial` | A command prompt on the console (`on`, `off`, `blink 200`, `status`) with `Console.ReadLine` and a `Dictionary<string, Action<string>>`, typed on either port, answered on both | 22.6 KB, 29.0 KB + heap |
| `esp32s3-timer-blink` | Blinks the LED from the timer event while `Main` prints the uptime from a `Stopwatch` and `DateTime.Now` (SYSTIMER) | 16.4 KB, 17.7 KB + heap |
| `esp32s3-classes` | A two-lane traffic light (6 LEDs on GPIO 4-6 and 10-12, a button on GPIO 9 that cuts a green): `readonly record struct Lane`, a `Signal` class, an iterator over the steps, `List<Lane>`, status lines on the console | 15.0 KB, 19.4 KB + heap |
| `esp32s3-traffic-light` | The CH32V003's traffic light with LEDs only (red, yellow, green on GPIO 4-6, a heartbeat on GPIO 7 from the timer event, a pedestrian button on GPIO 9), no heap; the same console lines as the Pico's, the Uno's, the CH32V003's and the ESP32-C5's LCD traffic lights | 7.6 KB, 8.3 KB |
| `esp32s3-servo` | `esp32c5-servo` as it is: a servo on GPIO 6 sweeping 0 to 180 degrees with `Pwm.PulseMicroseconds` at 50 Hz (the LEDC, 13 bits from the crystal) | 8.8 KB, 10.4 KB |
| `esp32s3-lcd-clock` | `esp32c5-lcd-clock` as it is: a DS1307 and a 16x2 LCD on I2C bus 0 (SDA 4, SCL 5) show the date and the time, with `DateTime` | 28.5 KB, 32.8 KB + heap |
| `esp32s3-lcd-traffic-light` | The owner's `PicoTrafficLightLcd` as it is (only the pins and the I2C bus differ): `List<Lane>`, `record struct`s, an iterator, a 16x2 LCD (I2C 0x27 on 4 and 5), a 7-segment turn countdown, a heartbeat on the timer event and a button on the pin event; the same console and LCD text as on the Pico | 22.1 KB, 28.2 KB + heap |

SRAM1 counts the code's bytes too; the heap is 256 KB beside it. Each is proved in chipsim's `esp32s3` by its test
(`tests/ChipSharp.Tests/Xtensa/Esp32s3ExampleTests.cs`): the pins' times, the button's presses, the console's lines on
USB and the same on UART0, commands typed on each, the servo's pulse widths as measured on its pin, the LCD's text (the
clock's from a running and a halted DS1307, and without an LCD; the traffic light's screens and lines those of the
Pico's), and that the README's wiring table, the circuit and the pins the program sets up are the same; the servo's and
the clock's C# are checked to be the C5's, and the LCD traffic light's the C5's line for line but for the pin numbers.
Each example's `diagram.json` is wired directly for Wokwi's `board-esp32-s3-devkitc-1` (the LCD a `wokwi-lcd1602` in I2C
mode, the clock a `wokwi-ds1307`, the servo a `wokwi-servo`), UART0 on the serial monitor; they have not been tried in
Wokwi.

### The ESP32 and the ESP32-S3 in chipsim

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
  shared devices (`--i2c 0:0x27=lcd1602`, `--spi 0=loopback`: see [Buses in the simulator](#buses-in-the-simulator)),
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

### The ESP32 and ESP32-S3 limits

What the two chips do not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| Wi-Fi and Bluetooth (and the S3's USB OTG controller) | Out of scope: Espressif's radio drivers are closed binaries, and there is no API for them. ADC2 is the radio's while it runs; as none runs, both ADCs are the program's |
| Core 1 | Not used: the start-up holds it in reset with its clock off (as the ROM leaves it), and `Main` and the interrupt handlers run on core 0 |
| The CPU's speed | 40 MHz, the crystal (where the ROM leaves it, and where the start-up puts it behind ESP-IDF's bootloader too): the runtime raises it to no PLL frequency (ESP-IDF's sequence for the ESP32's 240 MHz takes the voltage from the eFuses; the S3's needs its PLL and voltage sequence, untried), and the build refuses another `"clockHz"` |
| The PSRAM (the S3's 8 MB) and flash execute-in-place | Unused: the program and the heap live in SRAM (the ESP32's 128 KB of IRAM and 192 KB of DRAM, the S3's 389.75 KB of SRAM1) |
| The RGB LED (the S3's WS2812 on GPIO 38) | No API yet. The ESP32-DevKitC has no LED a program can switch |
| Pins | The ESP32: GPIO 6-11 (the module's flash) and 37-38 (not brought out) are not a program's; 34-39 are inputs without pulls (`Pin.Output` and a pull do nothing there); UART0 only on GPIO 1 and 3. The S3: GPIO 19-20 (USB), 26-37 (the flash and the octal PSRAM) and 43-44 (UART0) are not a program's as plain pins; UART0 only on 43 and 44. Strapping pins are read at reset (the runtime sections above) |
| UART0 and `Uart` port 0 | The same UART0 as the console on both chips: `Uart.Open(0, ...)` sets the console's speed too, and from then on `Console.Read` reads the port's buffer, so a program that reads both gets each byte once |
| `Console.ReadLine` | Does not echo what is typed: turn on the terminal's local echo. On the ESP32, until `Uart.Open(0, 1, 3, 115_200)` gives UART0 its 256-byte buffer, UART0's 128-byte receive FIFO is all the input a busy program keeps (no flow control) |
| UART0's input with the S3's UART port unplugged | The CP2102N bridge is then unpowered, and what its TX pin does to GPIO 44 is for a board to show (noise would reach `Console.Read`) |
| The S3's USB console's PHY clock | As on the C5: the USB Serial/JTAG PHY runs from the PLL (ESP-IDF's `USB_SERIAL_JTAG_LL_PHY_DEPENDS_ON_BBPLL` for the S3); the ROM uses the port and the runtime never powers the PLL down, but that the ROM leaves it running for a ROM-direct image is for a board to show (UART0 has the console either way) |
| The analog inputs | 12 bits at 12 dB on both. The ESP32's are calibrated by the eFuses' Vref alone (ESP-IDF's line without its offset, above), the datasheet's accurate range 150 to 2450 mV, and the first `Adc.Read` pulls GPIO 36 and 39 low for about 80 ns (errata GPIO-3.11). The S3's SAR gets ESP-IDF's reference and the eFuses' initial code before each reading, over the analog I2C bus (by registers, as the ROM's `rom_i2c_writeReg_Mask`), but no eFuse curve fitting: a reading may be some percent off |
| The temperature sensor | The ESP32 has none (the TRM documents none; ESP-IDF's driver does not support it): `check` refuses `Adc.Temperature`, and a call it cannot see stops the program with a `PlatformNotSupportedException`. The S3's range is set to offset 0's (`TSENS_DAC` 15 over the analog I2C bus, as ESP-IDF) and read with ESP-IDF's formula for it: within a few degrees from -10 to 80 C, without the eFuse's correction |
| Frequencies | The ESP32: PWM 1 Hz to 1 MHz (16 outputs on up to 8 frequencies), I2C 1221 Hz to 1 MHz, SPI 77 Hz to 40 MHz on its IO MUX pins and 13.3 MHz on others (20 MHz with no rx pin), UART 39 to 5,000,000 baud. The S3: PWM 5 Hz to 1 MHz (8 outputs on up to 4 frequencies), I2C 200 Hz to 1 MHz, SPI 39,063 Hz to 20 MHz (the crystal over 2 is the top: the PLL's 80 MHz, CLK_GATE's MST_CLK_SEL 1, is not used), UART 100 to 2,500,000 baud. A constant outside is refused by `check`; one that only the running program knows, and a PWM frequency past the timers there are (the ESP32's ninth, the S3's fifth), stops the program with a message |
| The buses | No DMA: the CPU moves SPI's bytes, 64 a transaction, and the bus pauses between them; no hardware chip select; I2C as a controller only, 7-bit addresses (I2C slave, 10-bit addresses and SPI as a device are not in the contract); UART 8N1 without flow control; PWM without fades. The ESP32's I2C pull-ups are weak: a bus wants its own resistors |
| Espressif's QEMU | Models no GPIO, IO MUX or ADC on either chip, nor the S3's I2C, SPI, LEDC or USB Serial/JTAG: what needs them is proved in chipsim alone (see [What QEMU does not model](#espressifs-qemu-the-esp32-and-the-esp32-s3)) |
| Wokwi | Each example has a `diagram.json`, written from the parts' pin names (wokwi-boards' `board.json`) alone and never run there (Wokwi needs an account) |
| **Not yet tried on a real board** | Everything above runs in chipsim, which follows Espressif's manuals, and in Espressif's QEMU, and no ESP32 or ESP32-S3 has run a ChipSharp program yet: the start-up on silicon (the watchdogs, the interrupt matrix, the register windows, the clock's switch back from the PLL), the consoles (the S3's both ports), the boot behind a factory bootloader, flashing (tested against a stand-in esptool; `write-flash` never run), every peripheral, and the examples' parts |

## CH32V003

Milestone M5 (done) is WCH's CH32V003 (`ch32v003-evt`, WCH's own evaluation board CH32V003F4P6-R0-1v1): one QingKe
V2A core, RV32EC (16 registers, compressed instructions, Zicsr; no multiply or divide instruction, no float), 48 MHz,
16 KB of flash and 2 KB of SRAM, so no heap. It is built the ESP32-C5's way, through the `llvm` code generator (triple
`riscv32-unknown-elf`, `-march=rv32ec_zicsr -mabi=ilp32e`: the ilp32e ABI, whose stack is 4-byte aligned) and
ld.lld, with the chip's facts as data (`targets/chip/ch32v003.json`, each with its source: WCH's reference manual
V1.5, datasheet V1.8, QingKe V2 processor manual V1.1 and its own start-up files) and its registers from WCH's SVD
(`chips/ch32v003.json` over `chips/svd/CH32V003xx.svd`, as ch32fun keeps it under the MIT license, through the shared
generator into `ch32v003_registers.h`, `ch32v003_interrupts.h` and `ch32v003_pins.h`). On it run the language without
a heap ([What runs on the CH32V003](#what-runs-on-the-ch32v003)) and the whole hardware contract: the pins with
pull-ups and pull-downs, the pin event on EXTI, the delays, the clock and the timer event on SysTick, USART1 as the
console both ways, serial port 0 and the uart event, I2C1, SPI1, ADC1's eight inputs and PWM on TIM1 and TIM2; and
`ChipSharp.Components`' drivers, unchanged. The build writes the flash's bytes, `Name.bin`, which `chipsharp flash`
writes through a WCH-LinkE ([Flashing the CH32V003](#flashing-the-ch32v003)) and `chipsim ch32v003` runs
([The CH32V003 in chipsim](#the-ch32v003-in-chipsim)), where all 20 cases of the hardware conformance suite pass.
What the chip does not do, and what has not been tried on a real board, is in
[The CH32V003 limits](#the-ch32v003-limits).

```powershell
cd examples\ch32v003-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003Blink.dll -t ch32v003-evt      # chipsharp-output\ch32v003-evt\Ch32v003Blink.bin
chipsharp flash bin\Release\net10.0\Ch32v003Blink.dll -t ch32v003-evt      # builds, then wlink writes it through a WCH-LinkE
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Blink.bin --ms 2000  # or run it in the simulator
```

```
...\chipsharp-output\ch32v003-evt\Ch32v003Blink.bin
flash 1.7 KB of 16 KB (10.6%), SRAM 44 bytes of 2 KB (stack 512 bytes reserved)
```

- **The board and its wiring.** The evaluation board has the CH32V003F4P6 (TSSOP20), a USB-C port for power only, a
  power switch, a reset button (on PD7, NRST), two LEDs on its header P4 (each from VCC through 1K, wired to no pin
  until a wire does: a wire from LED1 to PD0 lights it while PD0 is low), a 24 MHz crystal on PA1 and PA2 (not used:
  the chip runs on its HSI), and the debug header. A **WCH-LinkE** programs it through that header with three wires:
  its **SWDIO** to **SWIO (PD1)**, **GND** to GND, and **3V3** (or **5V**) to VCC, which also powers the board; its
  **RX** to **PD5**, USART1's TX, brings the console to the LinkE's own USB serial port. The LinkE's driver, wlink and
  minichlink: [Flashing the CH32V003](#flashing-the-ch32v003).
- **The clock.** Reset leaves the core at 8 MHz (the HSI's 24 MHz divided by 3); the start-up raises it to 48 MHz, the
  most the chip runs at: one flash wait state, then the PLL (the HSI times 2) as the system clock (`"clockHz":
  48000000`). HCLK, PCLK1 and PCLK2 are all 48 MHz.
- **Memory.** The program is linked at the flash, `0x08000000`, where a programmer writes it: the vector table, the trap
  entry, the code and constants, then `.data`'s starting values. The core starts at the flash's alias, `0x00000000`, and
  the table's first instructions jump to the reset handler at its flash address, where the program then runs. The SRAM,
  `0x20000000`, has `.data`, `.bss` and, in its last 512 bytes (`"link.stack"`), the stack. A program that does not fit
  stops the build and says by how much (for the flash, naming its three biggest functions from ld.lld's map, when the
  code is most of it). The stack has all the SRAM the variables leave; the functions that check it (the recursive
  ones, those with frames of 256 bytes or more) say `Stack overflow.` 896 bytes above the variables
  (`"link.stackMargin"`, not a quarter of `"link.stack"` as on the other chips): the text of a double, the deepest the
  runtime goes below such a function, takes some 790 bytes of stack on RV32E (its big numbers), and an interrupt may
  come on top of it.
- **The start-up.** The first 156 bytes of flash are the vector table (`ch32v003_vector_table.S`, the target's
  `"link.head"`): entries 0 and 1, where the core starts, are an absolute jump to `chipsharp_reset` (`lui`, `jalr`);
  entries 2 to 38 hold the address of the riscv32 runtime's trap entry, so every interrupt and exception reaches its
  dispatch by `mcause` (`chipsharp_isr_irq<n>`, the PFIC's 39 numbers: `"vectors": 39`). The chip's first steps
  (`ch32v003_boot.c`) clear INTSYSCR (no hardware prologue/epilogue, which clang cannot compile handlers for, and no
  nesting: the trap entry saves the registers), put `mtvec` at the table in vectored mode with the handlers' addresses
  (`| 3`, WCH's own), and raise the clock to 48 MHz (above: one flash wait state, the AHB prescaler off, the PLL from
  the HSI, then the PLL as the system clock). Neither watchdog runs at reset (the IWDG only if the option bytes say so;
  ChipSharp leaves them alone).
- **The runtime `riscv32e`** is the riscv32 runtime's E variant (`src/ChipSharp.Runtime.Riscv32`): the same start-up,
  dispatch, failures and compiler-rt float; its trap entry saves RV32E's ten caller-saved registers (40 bytes), and
  `riscv32e_arithmetic.c` has what LLVM calls without M: `__mulsi3`, `__divsi3`, `__udivsi3`, `__modsi3`, `__umodsi3`
  and `__muldi3` (a division by zero gives what M's would: the code generator checks first). WCH's XW instructions
  (compressed byte and half-word loads and stores, clang's `xwchc`) would take 1.2% off the corpora's code and are not
  used.
- **The runtime `ch32v003`** (`src/ChipSharp.Runtime.Ch32v003`) is the hardware contract on the chip, from the
  generated headers, and keeps the 2 KB small: every function in a section of its own, so a program links only what
  it uses, and the handlers of the interrupts the runtime takes (SysTick's, USART1's), which the trap's dispatch names
  in every program, reach the timer event's and the receiving's code and variables through hooks their modules put in.
  A blink takes 44 bytes of SRAM (the runtime's count of time, its deadlines and hooks), the serial prompt 80.
  - **Pins** by port * 8 + bit, as the STM8's: PA1 and PA2 are 1 and 2, PC0-PC7 16-23, PD0-PD7 24-31. PD1 is SWIO, the
    one debug wire a WCH-LinkE programs the chip through, and PD7 NRST: the runtime leaves both alone (as a pin the
    chip does not have, so no program cuts the chip off from its programmer), and `chipsharp check` refuses them as
    constants (`"pinFunctions"`; its messages name the pins, `pin 25 (PD1)`, from `"pinNames"`); on the evaluation
    board PA1 and PA2 too, which it wires to its crystal. `Pin.Output`,
    `Input`, `Write`, `Toggle` and `Read` through CFGLR, BSHR, BCR, OUTDR and INDR. Plain `Pin.Input` is floating;
    `Pull.Up` and `Pull.Down` are CFGLR's input with a pull, OUTDR's bit choosing which (`"pullDown": true`).
  - **The pin event** on EXTI's lines 0-7 (EXTI7_0, vector 20, the target's `"interrupts.pin"`): line n watches pin n
    of the port AFIO_EXTICR names, for the edges RTENR and FTENR give, so the chip watches **one pin of each number at
    a time** (PC3 or PD3, not both). `chipsharp check` refuses two pins of one line both watched, given as constants,
    in a program that never calls `Pin.Unwatch` (`"pinEvent.lines"`); otherwise watching the second while the first
    is watched stops the program, saying which to unwatch.
  - **Time** is SysTick's: it counts at HCLK / 8 (6 MHz, six counts a microsecond) from 0 at start-up, in 32 bits the
    runtime makes 64 by counting its rounds whenever it reads it. Its one compare is armed for the nearest of a delay's
    end, the timer event's time and a guard 2^31 counts ahead (so the count is read, and its rounds counted, at least
    every 358 s even when nothing else reads it). The delays sleep (`wfi`) until it; `Stopwatch`, `Environment.TickCount64`
    and `DateTime` (from `Clock.Start`) read the count; the timer event (`Timing.Every...`, `After...`) runs on its
    interrupt, numbered past the PFIC's (`"interrupts.timer"`: 39) as the Uno's and the STM8's are, since the runtime's
    SysTick handler decides when the event has come. TIM1 and TIM2 are left to PWM (below).
  - **USART1** on PD5 (TX) and PD6 (RX), its default pins, 8N1 at 48 MHz / BRR (733 to 3000000 baud; 115200 is BRR
    417, 0.08% slow; 9600 exact; `check` refuses a constant speed outside, `"uart.baud"`): the console
    (`Console.Write` and `WriteLine`, `Console.Read`, the failures' messages, .NET's words), at 115200 baud, `Uart`
    port 0 with a receive buffer of 16 bytes its interrupt fills, and the uart event (40, past the PFIC's: USART1's
    handler fills the buffer, then runs the event on a watched port). A WCH-LinkE's RX on PD5 brings the console to the
    LinkE's own USB serial port (and its TX on PD6 brings what the PC types to `Console.Read`).
  - **I2C1** is `I2c`'s bus 0, the controller, on **PC1 (SDA, 17)** and **PC2 (SCL, 18)**, its default pins (its remaps
    put it on PD0 and PD1, SWIO, or on PC6 and PC5, SPI1's): ST's STM32F1 and STM8 controller under WCH's names, so the
    transfers are the STM8's (SB, ADDR or AF, TxE and BTF, the last bytes of a read not acknowledged). 5861 Hz to 100
    kHz in standard mode, 48 MHz / (2 * CCR); above, fast mode to 400 kHz, 48 MHz / (3 * CCR); both 100 and 400 kHz are
    exact. The pins are open-drain with no pull-up of the chip's (it pulls up an input only): the bus needs its
    resistors. No answer, a refused byte or a bus that does not move for 1 ms and 50 periods returns `false`, the
    controller reset.
  - **SPI1** is `Spi`'s bus 0 on **PC5 (SCK, 21)**, **PC6 (MOSI, 22)** and **PC7 (MISO, 23)**, `tx` or `rx` -1 for
    none, modes 0 to 3, at 48 MHz / 2 to 256 (24 MHz to 187.5 kHz), the fastest at or below the frequency asked for (1
    MHz gives 750 kHz); NSS in software, so PC1 stays I2C's.
  - **ADC1**'s eight inputs **A0-A7**: PA2 (2), PA1 (1), PC4 (20), PD2 (26), PD3 (27), PD5 (29), PD6 (30), PD4 (28), in
    10 bits (0 to 1023) against VDD; `Adc.Volts` takes VDD as 3.3 V, as the WCH-LinkE powers the board (5 V from its
    USB-C port makes the volts 3.3/5 of the truth). As WCH's examples: HCLK / 8, 241 cycles a sample, calibrated on the
    first `Adc.Input`; a reading takes 42 microseconds, interrupts off. PA1 and PA2 are the board's crystal (its check
    refuses them), PD5 and PD6 USART1's, the console's. The chip has **no temperature sensor** (ADC1's two inner
    channels are its 1.2 V reference and its calibration voltage): `chipsharp check` refuses `Adc.Temperature`
    (`"adcTemperature": false`), and a call it cannot see stops the program saying so.
  - **PWM** on **TIM1**'s channels 1-4, PD2 (26), PA1 (1), PC3 (19), PC4 (20), and **TIM2**'s 1-3, PD4 (28), PD3 (27),
    PC0 (16), the pins of their default mapping (TIM2's channel 4 is PD7, NRST). SysTick keeps the time, so both timers
    are PWM's: each runs at one frequency, its channels'. `chipsharp check` refuses two of a timer's pins at different
    frequencies, both constants, in a program that never calls `Pwm.Stop` (`"pwm.timers"`); otherwise the second
    stops the program (`Pin 16 shares TIM2 with pin 28, which runs at 1000 Hz ...`). A timer makes 1 Hz to 24 MHz,
    HCLK / (PSC + 1) / (ATRLR + 1) with the most counts a period (1 kHz: 48000 counts; a servo's 50 Hz: 64000 counts of
    0.3125 us), in PWM mode 1 with the compare values preloaded, so a new duty or pulse starts with the next period.
    TIM1, the advanced timer, drives nothing until BDTR's MOE is set, which `Pwm.Output` does. `Pwm.Duty` takes its
    double apart in whole numbers: RV32EC has no float, and the compiler's soft multiplication and addition alone would
    take 3 KB.
  - **The program's end** sends what USART1 still holds, then turns interrupts off (mstatus.MIE and the PFIC's), so the
    `wfi` of the stop sleeps for good: a program's events end with it, as on the Uno (a program whose events should go
    on keeps `Main` in a loop); PWM outputs go on. A failure says why on the console, then stops at `ebreak`.
- **ChipSharp.Components** runs unchanged, as on the other chips but for the pins: `Lcd` on I2C1 to a PCF8574
  backpack at 0x27 (6.6 KB of flash, 80 bytes of SRAM, with the numbers' text), `Ds1307` with `DateTime` both ways,
  `Read` and `Write` (10.2 KB, 76 bytes: what did not fit the STM8's 8 KB fits here), `SevenSegment` on seven pins and
  its patterns to a 74HC595 over SPI1 (3.3 KB, 56 bytes); an analog input with `Adc.Volts` and two PWM outputs take
  9.7 KB, with the soft double of the volts and the console's numbers.
- **Tests.** The target files and the flags, the linker script; the `.elf` of a program (the vector table's words at
  `0x08000000`, the code in flash and the variables in SRAM, RV32EC code with no M instruction and no register above x15
  as `llvm-objdump` reads it, the ilp32e stack alignment in its attributes, the start-up, the 40-byte trap frame, the
  chip's first steps, helpers that call nothing); every corpus program, linked, and run against .NET in the backend
  conformance suite ([What runs on the CH32V003](#what-runs-on-the-ch32v003)); the helpers built for the PC against .NET's
  arithmetic; WCH's SVD and the headers, compiled with clang for RV32EC; the runtime linked with every function its
  target has (on a 32 KB board of the chip: all of them at once, with the console's every type, do not fit in 16 KB);
  `chipsharp check`'s pins, clocks, frequencies and speeds, and the pins that share an EXTI line or a timer. The
  conformance suite runs every case in `chipsim ch32v003`, I2C to an MPU-6050, SPI through a loopback, an analog input
  (PD4) and a PWM output (PC4, TIM1's channel 4) among them, and passes them; the components and the examples run
  there too ([Examples for the CH32V003](#examples-for-the-ch32v003)).

### What runs on the CH32V003

The language without a heap, as on the Uno: in the backend conformance suite each program of the corpora is built for
`ch32v003-evt` as `chipsharp build` builds it and run in `chipsim ch32v003`, and the 89 that make no object and fit
print on USART1 exactly what .NET prints (numbers of every width, floats and doubles in software, structs, spans,
static tables, generics over values, tuples, printed text, `Math` and `MathF`, `TimeSpan`, dates). The rest are skipped
for a named reason, which the suite checks: 65 make objects; five do not fit the 16 KB of flash (DateTime's members
18.4 KB, its formats 30.6 KB, a sort of doubles through a comparer 36.0 KB, TimeSpan's members 41.5 KB,
`samples/MathFunctions` 44.0 KB); and `Arrays/BigArrays`, a frame of 40 KB, is stopped by the stack check. The others
take 1.6 to 15.6 KB of flash (half of them 3.0 KB or less; the largest `Chips/MathFunctions`, MathF's functions, then
`samples/FloatMath` and `samples/PrintedText`, 8.6 and 8.4 KB) and 48 bytes of SRAM, up to 704 (`Structs/Large`).

What RV32EC and the ilp32e ABI make different has tests of its own on the simulated chip, against .NET
(`Ch32v003LanguageTests`): calls past the six argument registers (a `long` split between a5 and the stack, ten
arguments of every kind, structs passed and returned, a recursion that passes them on); every product, quotient and
remainder of edge values in 32 and 64 bits, signed and unsigned, through the runtime's helpers (and `int.MinValue / -1`
or a division by zero saying .NET's message); doubles and floats at their edges (zeros, subnormals, infinities, NaN,
ties to even) and every conversion; endless recursions saying `Stack overflow.`, also one that prints a double at each
level (see the stack's margin under Memory above); and the helpers giving the same results while the timer event runs
them too.

The chip's code is built for size: `ch32v003.json`'s `"clang.flags"` are riscv32's with `-Os` for `-O2`. Measured on
the 88 programs that fit either way, it is 6.2% smaller than at `-O2` (the median program 4.6%, at most 19%, a few up
to 5% larger), and `Chips/MathFunctions` fits, where `-O2` was 544 bytes over. Not taken, for now: LLVM's machine
outliner (`-mllvm -enable-machine-outliner`) would take 0.4% more off, WCH's XW instructions (`rv32ec_zicsr_xwchc`) 1.0%
(at `-O2`); `-Oz` calls 64-bit shift helpers (`__ashldi3`) the runtime does not have.

### Examples for the CH32V003

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t ch32v003-evt` in their folders, or flashed with
`chipsharp flash ... -t ch32v003-evt` through a WCH-LinkE; each has a README with its wiring and a `chipsim ch32v003`
command. They use the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`, `Clock`, `Adc`, `I2c`, `Pwm`, and
`SevenSegment`, `Lcd` and `Ds1307` from ChipSharp.Components; no `Registers`), so the same C# builds for the Pico by
changing the pin numbers and `-t`. The board's LEDs are on its header P4, from VCC through 1K: a wire from LED1 to PD0
lights it while PD0 is low. I2C's pins have no pull-up of the chip's: the LCD backpack's resistors pull the bus up,
the backpack on the board's VCC. Wokwi has no CH32V003 part, so they have no `diagram.json`.

| Example | What it does | Flash, SRAM |
|---|---|---|
| `ch32v003-blink` | Blinks the LED on PD0 with a delay loop | 1.7 KB, 44 bytes |
| `ch32v003-button` | A button between PD3 and GND (`Pull.Up`) toggles the LED through the pin event | 2.8 KB, 44 bytes |
| `ch32v003-timer-blink` | Blinks the LED from the timer event while `Main` prints the uptime (`Stopwatch`) on USART1 | 4.6 KB, 64 bytes |
| `ch32v003-serial` | The STM8's command prompt on USART1 (`on`, `off`, `status`), each char echoed as it is typed; no heap | 4.3 KB, 80 bytes |
| `ch32v003-clock` | The time once a second on USART1 from `Clock.Start` and `DateTime.Now`, with `Environment.TickCount64` | 4.6 KB, 64 bytes |
| `ch32v003-traffic-light` | The STM8's traffic light, the same C# but for four pin numbers: red PC0, yellow PC1, green PC2, the turn's countdown on a 7-segment display (PC3 to PC7, PD2, PD3, the STM8's pins, as the two chips share a pinout), a pedestrian button on PD4 (to GND, with `Pull.Up`) that cuts a green short, LED1 on PD0 blinking from the timer event; over USART1 exactly what the Pico's, the Uno's and the STM8's traffic lights print, line for line | 5.4 KB, 72 bytes |
| `ch32v003-lcd` | `stm8-lcd` on the CH32V003: a potentiometer on PD4 (A7) as its reading and voltage on a 16x2 LCD at 0x27 on I2C1 (SDA PC1, SCL PC2), `0512 = 1.650 V`, the digits written as chars in fixed places | 6.0 KB, 76 bytes |
| `ch32v003-servo` | `pico-servo` on PC4 (TIM1's channel 4): a sweep from 0 to 180 degrees and back with 50 Hz pulses of 1 to 2 ms (`Pwm.PulseMicroseconds`), each 45 degrees on USART1 | 5.1 KB, 68 bytes |
| `ch32v003-lcd-clock` | `uno-lcd-clock` on I2C1: the date and the time on the LCD once a second (`Fri 27 Nov 2026`, `18:00:05`), from a DS1307 read at start-up (`Clock.Start(Ds1307.Read())`) or a date it sets a halted one to; the text written digit by digit into a span, as `TryFormat` takes the program to 18.6 KB | 11.1 KB, 100 bytes |

### Flashing the CH32V003

`chipsharp build ... -t ch32v003-evt` writes `Name.bin`, the image format `bin`: the raw bytes of the chip's 16 KB
of flash from 0x08000000, the sections at their load addresses (`.data`'s starting values in flash) and the gaps 0xFF,
as erased flash reads (what `llvm-objcopy -O binary --gap-fill 0xff` writes). A program bigger than the flash is
refused, saying by how much; so is one that loads a byte outside it. `chipsharp flash <Name.dll | Name.bin> -t
ch32v003-evt` then writes it through a **WCH-LinkE**, WCH's own debug probe (about $5), with
[wlink](https://github.com/ch32-rs/wlink):

```
wlink --chip CH32V003 flash --address 0x08000000 Name.bin
```

wlink checks that the chip on the wire is a CH32V003, unprotects a read-protected chip by itself (which erases it),
writes the flash and resets the chip, which runs the program.

- **The hardware.** A WCH-LinkE in its RISC-V mode (USB `1a86:8010`; its ARM mode, `1a86:8012`, cannot program a
  RISC-V chip: `wlink mode-switch --rv`, or WCH-LinkUtility, switches it). Three wires: its **SWDIO** to the chip's
  **SWIO, PD1** (the CH32V003 has one debug wire), **GND** to GND, and **3V3** (or **5V**: the chip runs on 2.7-5.5 V)
  to the board's VCC unless the board has power of its own. The LinkE's **RX** to the chip's USART1 TX (**PD5**) brings
  the console to the LinkE's own USB serial port, which `chipsharp flash` names after writing a board with a console.
- **wlink on Windows.** Download `wlink-<version>-win-x64.zip` from [its releases](https://github.com/ch32-rs/wlink/releases)
  and unpack it into `D:\Tools\wlink` (or put it on the PATH, or set `CHIPSHARP_WLINK` to `wlink.exe` or its folder;
  `cargo install --git https://github.com/ch32-rs/wlink` puts it in Cargo's bin, where ChipSharp looks too). The LinkE's
  interface 0 (the probe) needs a driver: WCH's own, which
  [WCH-LinkUtility](https://www.wch-ic.com/downloads/WCH-LinkUtility_ZIP.html) and MounRiver Studio install, or WinUSB,
  with [Zadig](https://zadig.akeo.ie) (Options > List All Devices, the WCH-Link's Interface 0, WinUSB). Its serial port
  is a standard USB serial device, which Windows 10 and 11 drive themselves (`usbser`).
- **Why wlink.** A prebuilt Windows program; it works with WCH's driver as well as WinUSB (so WCH-LinkUtility
  keeps working next to it); it reads the `.bin` (and a `.hex` or `.elf`), checks the chip, and unprotects it.
  ch32v003fun's [minichlink](https://github.com/cnlohr/ch32v003fun/tree/master/minichlink) (`minichlink -w Name.bin
  flash -b`) is supported too, for a board file that names it (`{ "inherits": "ch32v003-evt", "flasher":
  "minichlink" }`; `CHIPSHARP_MINICHLINK`, the PATH, `D:\Tools\minichlink`), but it reads raw `.bin` files alone, needs
  the Visual C++ runtime and, on Windows, WinUSB on the LinkE's interface 0 in place of WCH's driver (Zadig, or the
  `.inf` in ch32v003fun's `misc\drivers_for_WCH-LinkE`), and it writes no read-protected chip until `minichlink -u`
  clears it.
- **The port.** The WCH-LinkE is a USB device, not a serial port: wlink finds it itself; `--port` names one when more
  than one is plugged in (`-d`: its index or serial number, as `wlink list` shows them; minichlink's `-l`, its serial).
- **When it fails**, the error says what is likely wrong, from what wlink printed and the WCH-Links plugged in: none
  (with their USB ids), one in its ARM mode, one Windows has no driver for, another chip on the wire, the chip not
  answering (the wires, its power; a program that turns the debug pin off or sleeps at once is reached by
  `wlink --chip CH32V003 erase --method power-off`, with the board powered from the LinkE), or a protected chip wlink
  could not unprotect (`wlink --chip CH32V003 unprotect`); then the tool's last lines.
- **Not yet tried on a real board.** wlink and minichlink are tested against stand-ins that print what the real ones
  print; neither has written a chip from ChipSharp yet.

### The CH32V003 in chipsim

`chipsim ch32v003 Name.bin --ms 1000` (or a `.hex`, at 0x08000000 or at the alias 0, or an `.elf`) loads the flash and
starts at 0, as reset leaves the chip: the core at 8 MHz (HSI / 3), the option bytes as WCH ships them (IWDG off,
PD7 NRST), mtvec 0. `src/ChipSharp.Simulators/Ch32v003` has what WCH's reference manual (V1.6), datasheet and QingKe V2
manual give:

- **The core**: the C5's RISC-V core configured as the QingKe V2A (`RiscVCore.QingKeV2A`): RV32EC, Zicsr, Zifencei and
  WCH's XW (`-march=rv32ec_zicsr_xwchc`: clang compresses byte and halfword accesses into them); x16-x31, M (clang calls
  `__mulsi3`, `__divsi3` and their kin: the runtime has them), A and the counters are illegal, a misaligned access
  traps. The PFIC (enables, pending, IPRIOR's preemption bit, the threshold, 2 levels of nesting, the 2 VTF channels,
  SYSRESET), mtvec's modes (WCH's start-up: a table of addresses at 0, MODE 3; exceptions through entry 3), the HPE
  (INTSYSCR's HWSTKEN: x1, x5-x7, x10-x15 pushed 48 bytes down, popped by mret, 2 levels), SysTick (32 bits up, HCLK or
  HCLK / 8, STRE, SWIE). Its cycles are the C5 core's (WCH does not publish the V2A's), a load or store one more, and
  with a flash wait state one more for each flash word fetched; it runs some 15 million instructions a second.
- **The peripherals**: RCC (HSI, the PLL × 2 to 48 MHz, HPRE, the clock enables: a register used with its clock off
  stops the run, as the chip would ignore it), FLASH_ACTLR (48 MHz without its wait state stops the run), GPIOA/C/D
  (`PA1`, `PA2`, `PC0`-`PC7`, `PD0`-`PD7`: CFGLR's modes, the pulls by OUTDR, BSHR, BCR, LCKR; PD7 as NRST and PD1 as
  SWIO refuse to be outputs), AFIO (USART1's remap, EXTICR), EXTI, USART1 (`USART1: Hello`, `--send`, `--usart1 file`;
  what it sends leaves the chip only through an alternate-function TX pin), IWDG and WWDG; I2C1 (the STM32F1's
  controller, step by step at its clock) and SPI1 with the shared devices (`--i2c 0:0x27=lcd1602`, `--spi
  0=74hc595@PC4`, `--spi 0=loopback`: see [Buses in the simulator](#buses-in-the-simulator)), which see the bus only
  through alternate-function pins, as on the chip; ADC1 (`--adc PD4=1.65V@10ms`, 0 to 3.3 V against VDD, its
  calibration, sample times and ADCPRE's clock); TIM1 and TIM2 counting up with their output compare modes, preloads,
  TIM1's MOE and repetition counter, their channels' edges worked out between events and measured as PWM (`PC4 PWM
  1000.00 Hz, duty 25.00% (250.00 us high)`). DMA1 is not modeled, nor the remaps of I2C1, TIM1 and TIM2, nor input
  capture: a program that uses them stops, saying so.
- **The stops**: `ebreak` (the failure stop), a trap with no handler, a watchdog or a software reset fail (exit code
  3); `wfi` with interrupts off ends the run once USART1 has sent what it holds, and with interrupts on once nothing
  can come.

### The CH32V003 limits

What the CH32V003 does not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| The heap | None: 2 KB of SRAM. What makes objects (classes, records, strings that are kept, boxes, delegates, collections, `Console.ReadLine`) is refused by `check`, place by place, as on the Uno |
| The flash | 16 KB. A program that does not fit stops the build, saying by how much and, when its code is most of it, naming its three biggest functions. Five corpus programs do not fit: DateTime's members (18.4 KB), its formats (30.6 KB), a sort of doubles through a comparer (36.0 KB), TimeSpan's members (41.5 KB) and `samples/MathFunctions` (44.0 KB). A date written through its formats (`$"{now:HH:mm:ss}"`, `TryFormat`) takes some 9.5 KB on its own, which leaves little beside it: with the LCD and the DS1307 it does not fit (the LCD clock with `TryFormat`: 18.6 KB), so the LCD clock writes its digits one by one (11.1 KB) |
| The SRAM and the stack | The variables, and at least 512 bytes for the stack (`"link.stack"`), which has all the SRAM they leave: variables that leave less stop the build, saying by how much. A stack that outgrows the SRAM (deep recursion, a big array on the stack: `Arrays/BigArrays`' frame of 40 KB) is not found before the program runs: the stack check stops it with `Stack overflow.` |
| The pin event | One pin of each number at a time (EXTI line n watches PAn, PCn or PDn). Two pins of one line both watched, given as constants in a program that never calls `Pin.Unwatch`, are refused by `check`; otherwise watching the second stops the program, naming the first |
| PWM | Two timers, one frequency each: TIM1 on PD2, PC3 and PC4 (its channel 2, PA1, is the board's crystal) and TIM2 on PD4, PD3 and PC0 (its channel 4 is PD7, NRST). Two frequencies on one timer, constants in a program that never calls `Pwm.Stop`, are refused by `check`; otherwise the second stops the program. No complementary outputs, no remaps |
| Pins | PD1 (SWIO, the debug wire) and PD7 (NRST) are not a program's, nor, on the evaluation board, PA1 and PA2 (its crystal): `check` refuses them as constants, and the runtime leaves PD1 and PD7 alone whatever the number. USART1 on PD5 and PD6 only, I2C1 on PC1 and PC2, SPI1 on PC5, PC6 and PC7: no remaps |
| Frequencies | PWM 1 Hz to 24 MHz, I2C 5861 Hz to 400 kHz, SPI 187.5 kHz to 24 MHz (48 MHz over a power of two: the fastest at or below the one asked for), USART1 733 to 3,000,000 baud. A constant outside is refused by `check`; one that only the running program knows stops it with a message |
| I2C | The controller only, and no pull-ups of the chip's on SDA and SCL: the bus needs its resistors (an LCD backpack has them). A DS1307 needs 4.5 to 5.5 V: the board on 5 V, from the LinkE's 5V or its USB-C port |
| The ADC | 10 bits against VDD; `Adc.Volts` takes VDD as 3.3 V (on 5 V, its volts are 3.3/5 of the truth). No temperature sensor: `check` refuses `Adc.Temperature`, and a call it cannot see stops the program |
| `float` and `double` | In software (RV32EC has no float), bit for bit like .NET, and slower than on a chip with an FPU; a program that computes and prints doubles takes several KB of the 16 (`samples/FloatMath`: 8.6 KB) |
| Not used | The 24 MHz crystal (the HSI and the PLL make 48 MHz), DMA, the watchdogs, standby (the delays and the end sleep with `wfi`), the op-amp, the option bytes, the system bootloader, WCH's XW instructions |
| A Wokwi part | There is none for the CH32V003: the examples have no `diagram.json`, and `chipsim ch32v003` runs them instead (each example's README gives the command) |
| **Not yet tried on a real board** | Everything above runs in `chipsim ch32v003`, which follows WCH's manuals, and no CH32V003 has run a ChipSharp program yet: the start-up on silicon (the jump from the alias to the flash, mtvec's vectored mode, the clock's switch to the PLL), the PFIC and the interrupts' details (INTSYSCR cleared, no nesting, the trap entry's frame, `wfi` with SysTick's compare), flashing with wlink and minichlink (tested against stand-ins that print what the real tools print), the timing of I2C, SPI, the ADC and PWM (chipsim's cycles are the ESP32-C5 core's: WCH does not publish the V2A's), and the parts of the examples, among them the DS1307's 5 V |

## A new chip: one contract, one suite, chips as data

Every chip is built the same way, so that a new one is data and one runtime, not changes all over ChipSharp:

- **The hardware contract.** `src/ChipSharp.Runtime.Shared/chipsharp_hardware.h` declares every function a chip's
  runtime provides (57): the pins, the delays, `Registers`, the timer and pin events, the clock, the console both ways,
  `Uart`, `I2c`, `Spi`, `Adc`, `Pwm`, the start-up, the failure output and the stops; each with fixed-width types
  (`chipsharp_i32` is a C# int, 32 bits, whatever C's `int`), what it must do, and its section's guard: every chip, a
  capability (`"clock"`, `"uart"`, ...) or an event of the target's `"interrupts"`. It also says how a program stops on
  every chip, which the simulators tell apart: it ended, the chip sleeps with nothing left to wake it (WFI, SLEEP, HALT,
  STOPSYS); it failed, it stops at its breakpoint (BKPT, BREAK), on the Padauk, which has none, at its `reset`
  instruction. The functions a handler may call while `Main` is inside them are `CHIPSHARP_REENTRANT`: `__reentrant` on
  SDCC's Padauk ports, as the C code generator declares them there too. `ChipSharp.Abstractions`' `HardwareContract` is
  the same list in C#, which the frontend maps `ChipSharp.Hardware` with; `HardwareContract.For(target)` is what a
  target's runtime must define. Each chip runtime's C includes the header, so the compiler checks every definition, and
  the tests check that the header, the C# list, the frontend and ChipSharp.Library say the same, and link each runtime
  with a program that references everything its target has.
- **The conformance suite** (`tests/ChipSharp.Tests/Conformance`): small C# programs, built by the build pipeline for
  each target and run in its simulator through one adapter (`ChipSimulator`: the pins its programs use there, its
  tolerances, and a run with a stimulus, pin levels, serial input, analog inputs and the simulators' shared devices,
  which comes back in the same words for every chip). A test runs on every chip whose target has what it needs
  (`[ChipTheory("uart")]`): the pins, the pin event, the delays' accuracy, the timer event (Every, After, Stop), the
  clock (Stopwatch, `Environment.TickCount64`, `DateTime.UtcNow` from `Clock.Start`), `Console.Write` and
  `Console.Read`, a serial port both ways and its event, I2C with an MPU-6050 and an address nothing answers, SPI through
  a loopback, an analog input, PWM, and a failure's stop. A program reports by toggling a pass or a fail pin, so it
  runs on a 128-byte Padauk too. The Pico and the Uno pass all 16; the PFS154 runs in `chipsim` the 9 its target has the
  guards of and passes 7, two skipped as too big for it (see [The PFS154's runtime](#the-pfs154s-runtime)); the STM8S103
  runs all 16 in `chipsim`, which has its I2C, SPI and ADC with devices and voltages, and passes them; the CH32V003
  runs every case in `chipsim`, its I2C, SPI, ADC and PWM with the same devices and voltages, and passes them; so do the
  ESP32 and the ESP32-S3 (all 20 cases in `chipsim`, the console's also in Espressif's QEMU).
- **Chips as data** (`src/ChipSharp.Chips`): a chip's registers (address, size, access, reset value, fields and their
  named values), interrupts, ports, pins and their functions, and memory, read from ChipSharp's own JSON description
  (`chips/pfs154.json`, `chips/stm8s103f3.json`, written from the datasheets) or from a vendor's CMSIS-SVD file (the
  RP2040's official one, `chips/svd/RP2040.svd`, from pico-sdk), or both: `chips/esp32c5.json` says `"svd":
  "svd/esp32c5.svd"` (Espressif's, as esp-pacs keeps it) and adds what SVD never says (memory, pins, ports, constants),
  the peripherals the SVD leaves out (the core's CLIC, an array of 48 registers with `"dim"`) and, with `"replace":
  true`, one it has wrong (the interrupt matrix, whose map registers it puts at the wrong addresses); the reader also
  turns Espressif's `\\` line breaks into `; `, so that no line of C ends in a backslash. `ChipHeaders` writes the C a
  runtime uses: `<chip>_registers.h` (SDCC's `__sfr __at` for the Padauk's I/O space, volatile pointers elsewhere;
  `UART1_SR`, `UART1_SR_ADDRESS`, `UART1_SR_TXE_POS`, `UART1_SR_TXE_MASK`, `CLK_CKDIVR_HSIDIV_DIV8`),
  `<chip>_interrupts.h` (`STM8S103F3_IRQ_UART1_RX`, SDCC's handler heads `STM8S103F3_HANDLER(TIM4_UPD_OVF)`, the
  Padauk's request bits), `<chip>_pins.h` (each pin's number, port, bit and mask, the ports' registers by role and their
  addresses, the pin of each function) and, for clang and GCC, `<chip>_vectors.c` (the handlers' table, each weak). The
  headers of the SDCC chips, the ESP32-C5, the CH32V003, the ESP32 and the ESP32-S3 are kept in
  `src/ChipSharp.Chips/Generated`, for their runtimes to embed (the ESP32-C5's registers header is 3.7 MB, the ESP32's
  2.3 MB and the ESP32-S3's 3.5 MB: every register and field of the chip); a test makes them
  again from `chips/` and fails when they differ: after changing a description, run the tests once with
  `$env:CHIPSHARP_REGENERATE = "1"` to write them. The tests also check the descriptions against the target files'
  facts, and the addresses the RP2040's runtime defines by hand against its SVD.

## What C# compiles today

The rule of thumb: what is a **value** (numbers, structs, enums, spans, fixed text, arrays that stay in their method)
works on every chip, with no heap; what **makes objects while the program runs** (classes, strings that are kept,
boxes, delegates, collections, exceptions) needs a heap, which the Pico, the ESP32-C5, the ESP32, the ESP32-S3 and the
PC have (the Uno, the CH32V003, the PFS154 and the STM8S103 have none). A program that makes no object gets no heap at all, even on the Pico. `chipsharp check` tells you for your program, place by place.

### On every chip, with no heap

| C# | What works |
|---|---|
| Program structure | Static methods, top-level statements, local functions (also ones that capture variables: those are kept in a struct), recursion; static fields (`volatile` too) with field initializers and static constructors; a program split into class libraries of its own (project references, which `dotnet build` puts next to the program's `.dll`, and theirs): ChipSharp reads them with it and compiles their C# as the program's, only what it calls, by the same rules |
| Values | `bool`, `char` (with `char.IsDigit`, `IsLetter`, `IsWhiteSpace`, `ToUpper`, ...), every whole number (`sbyte` to `ulong`, `nint`, `nuint`), `float` and `double`, computed and printed bit for bit like .NET (also on the Pico, which does float math in software); arithmetic wraps around like unchecked C# |
| Code | `if`, `switch` (patterns, and on strings), `for`, `while`, `do`, `foreach` over arrays and spans, `&&`, `\|\|`, `?:`, `goto`; `try`/`finally` (with `return`, `break` and `continue` out of it), `using` of a struct |
| Structs and enums | Fields, constructors, methods, properties and operators of structs; `readonly struct`; enums (`[Flags]` too); `ref`, `out` and `in` parameters and `ref` locals; primary constructors; `record struct` and `readonly record struct` (`==`, `with`, `Deconstruct`, `Equals`, `GetHashCode`; only their `ToString` needs a heap) |
| Nullables | `int?`, `bool?`, nullable enums and structs: `HasValue`, `Value`, `GetValueOrDefault`, `??`, lifted arithmetic and comparisons, `is int n` |
| Tuples | `(1, 2.5)`, `(int Min, int Max)`: `System.ValueTuple` of any number of elements, a struct of its elements as .NET lays it out. Named elements and `Item1`..., deconstruction into new and existing variables (`var (min, max) = Range(a);`, `(a, b) = (b, a)`, nested, with `_`), tuples as locals, parameters (`ref` too), return values, fields, static fields and array elements; `==` and `!=`, `Equals`, `CompareTo` and `GetHashCode` (element by element, as the default comparers compare them), `switch` on a tuple (`(light, waiting) switch { (Light.Red, > 3) => ... }`), `ValueTuple.Create`. Only `ToString()` (`(1, a)`) needs a heap |
| Generics over values | Generic methods, structs and static classes over numbers, bools, enums and structs, with constraints; interfaces implemented by structs and called through a constraint (`static void Run<T>(ref T device) where T : struct, IDevice`, static abstract members too); generic math (`INumber<T>`: operators, `T.Zero`, `T.One`, `MinValue`, `MaxValue`). Each instance is compiled for its type, like a C++ template, so `Max<int>` costs what a hand-written `int` version costs |
| Arrays | On the stack: a constant size, made in a method and passed down to the methods it calls. In static fields: `static readonly byte[] Digits = { 0x3F, ... };` is a constant table in flash when nothing writes it; `static int[] buffer = new int[16];` a fixed array in RAM; a table whose elements its initializer computes (`static readonly Step[] Steps = [new(Light.Green, 4), new(Light.Red, 2)];` of record structs, tuples, calls) a fixed array the program fills when it starts. `foreach`, `Length`, bounds checks |
| Spans | `Span<T>` and `ReadOnlySpan<T>` of arrays, of `stackalloc` (a constant size), of constant data (`static ReadOnlySpan<byte> Table => new byte[] { ... };`, in flash) and of variables; indexer, `Slice`, ranges and indices (`s[2..5]`, `s[^1]`), `CopyTo`, `Fill`, `Clear`; `MemoryExtensions` (`IndexOf`, `SequenceEqual`, `StartsWith`, ...), `BinaryPrimitives`, `MemoryMarshal` (`Read`, `Write`, `Cast`, `AsBytes`) and `BitConverter` (`IsLittleEndian`, `SingleToInt32Bits` and the other bits of floats, `TryWriteBytes`, `ToInt32` and the others of a span or an array; `GetBytes` needs a heap), at any offset, also on a chip that faults on unaligned words; `BinaryPrimitives` give .NET's numbers on a big-endian chip too (the STM8), where `MemoryMarshal` and `BitConverter` have the chip's order, as .NET has on such a processor |
| Fixed text | String literals anywhere a string may be: printed, compared, measured and searched (`Length`, `s[i]`, `==`, `IndexOf`, `StartsWith`, `switch`); each is a constant object in flash (8 bytes and 1 byte per char on the Pico) |
| Printed text | Text built and printed straight away, with no string ever made (also in the body of a `foreach` over a collection or a `using`, where C# makes it otherwise): `Console.WriteLine($"road : {lane}")`, `Console.Write("lane " + lane + '!')`, `x.ToString()` printed, `Console.WriteLine("{0,4} {1:X2}", a, b)`. Holes of numbers, bools, chars, text, enums (by name, `[Flags]` combined), structs (their `ToString`) and nullables; alignments (`{x,5}`, `{x,-5}`); the formats `D`, `D<n>`, `X<n>`, `x<n>` and `G` of whole numbers, `G` and `R` of floats; dates with every format of theirs (`$"{now:HH:mm:ss}"`, `now.ToString("d")`, `Console.WriteLine(now)`, see [Date and time](#date-and-time)) |
| Type objects | `typeof(X)`, `typeof(T)`: `Name`, `FullName`, `Namespace`, `ToString()` as .NET 10 writes them, `==`, `IsValueType`, `IsArray`, `IsEnum`, `IsClass`, `IsInterface`, `IsPrimitive`, `IsGenericType` (constant objects in flash) |
| Math | `Math` and `MathF`: trigonometry (`Sin`, `Cos`, `Tan`, `SinCos`, `Asin`, `Acos`, `Atan`, `Atan2`), hyperbolic functions and their inverses, `Exp`, `Log` (in any base), `Log2`, `Log10`, `Pow`, `Sqrt`, `Cbrt`; `Floor`, `Ceiling`, `Truncate`, `Round` (to digits, by every `MidpointRounding`), `Clamp`, `Sign`, `Abs`, `Min`, `Max`, `MinMagnitude`, `MaxMagnitude`, `CopySign`, `FusedMultiplyAdd`, `IEEERemainder`, `ScaleB`, `ILogB`, `BitIncrement`, `BitDecrement`, the reciprocal estimates, `E`, `PI`, `Tau`; for every whole-number type `Abs`, `Min`, `Max`, `Clamp`, `Sign`, `DivRem`, and `BigMul`; `double.Sin(x)` and the like, and generic math over float types (`T.Sqrt`, `T.Sin`, ...). The exact ones give .NET's bits; the transcendental ones the same bits on the PC and the Pico, and .NET's but for the last bit of a few results (see [differences](#where-a-program-behaves-differently)). A program links only the functions it calls (`Math.Sin`: 9 KB on the Pico) |
| Library | `Console.Write` and `WriteLine`; `TimeSpan` (factories in any unit, parts, totals, arithmetic, comparisons); `DateTime`, `DateOnly` and `TimeOnly` (parts, arithmetic, comparisons, `TryFormat` into a span), `DateTime.Now`, `Stopwatch.GetTimestamp` and `GetElapsedTime`, `Environment.TickCount` (see [Date and time](#date-and-time)); `System.Array`: `Copy`, `ConstrainedCopy`, `CopyTo`, `Clear`, `Fill`, `IndexOf`, `LastIndexOf`, `Reverse`, and `Sort` and `BinarySearch` of numbers, bools and structs that implement `IComparable<T>` |
| Hardware | `ChipSharp.Hardware`: `Pin` (`Output`, `Input`, `Write`, `Read`, `Toggle`, `Watch`, `WatchRising`, `WatchFalling`, `Unwatch`), `Timing` (`Delay(TimeSpan)`, `DelayMilliseconds`, `DelayMicroseconds`, `EveryMilliseconds`, `EveryMicroseconds`, `AfterMilliseconds`, `AfterMicroseconds`, `Stop`), `Registers.Read` and `Write`, `Clock.Start`, and `[Interrupt]` methods (see [Interrupts](#interrupts)); the serial ports and the console's input, the analog inputs, the PWM outputs and the I2C and SPI buses: `Uart` (and `Console.Read`), `Adc`, `Pwm`, `I2c` and `Spi`; and `ChipSharp.Components`, the parts connected to the chip: `Lcd`, `SevenSegment`, `Ds1307`, `SdCard` and `Fat`, the I2C sensors `Bme280`, `Mpu6050`, `Aht20`, `Sht31`, `Bh1750`, `Ina219` and `Ads1115`, the bus parts `Hc595`, `Hc165`, `Mcp3008`, `Ds3231`, `At24c`, `Pcf8574`, `Mcp23017` and `Pca9685`, the displays `Ssd1306` (with `Frame` and `Font5x7`), `Max7219`, `Tm1637` and `Tft`, and the pin, PWM and serial parts `Button`, `Encoder`, `Relay`, `Buzzer`, `Servo`, `Motor`, `Stepper`, `StepDir` and `Gps`, the radio parts `Rc522`, `Nrf24` and `EspAt`, and the timing-protocol parts `Ultrasonic`, `Dht`, `OneWire` and `Ds18b20`, `Hx711`, `IrNec` (and `NecDecoder`) and `Keypad` (see [Hardware](#hardware)) |
| Failures | Where .NET throws (an index outside an array, a whole number divided by zero, `int.MinValue / -1`, a `TimeSpan` too long, a field of null, a cast that fails, ...), the program stops with the message .NET prints: on standard error with exit code 1 on the PC, over the console's serial port (the Pico's UART0, the Uno's USART0) and then at a breakpoint on a chip |

### On the PFS154 and the STM8S103

The first table holds on both chips, which have no heap, with these differences. There is no `double`: SDCC's has 32
bits, so a program that uses one is refused (`chipsharp check` names each place); `float` and `MathF` work, bit for bit
as .NET computes them: ChipSharp's IEEE 754 routines take the place of SDCC's own, which are not IEEE 754's (see
[Floats on the two chips](#floats-on-the-two-chips)). A target may keep SDCC's own for their flash
(`"c": { "floatRoutines": "sdcc" }`): they drop the bits a sum or product shifts out instead of rounding to nearest,
flush subnormals to zero and do not carry NaN and infinity through (SDCC's `lib/src/_fsadd.c` and the others), so
`65535f + 2147483648f` is 2.147549E+09 (.NET: 2.1475492E+09) and a value .NET makes NaN can come out as a number;
`chipsharp check` notes each method that computes with floats there. `nint` and `nuint` have 16 bits. `Console` writes only on the STM8 (UART1). What runs is what the
suites show: every program of every corpus the differential tests compare with .NET that needs neither a heap nor a
`double` and fits the chip builds with the `c` code generator and SDCC, runs in chipsim and prints what .NET prints (the
backend suite, with a list of what each chip skips and why), and the hardware suite's cases pass on the STM8 (16) and on
the PFS154 (7, 2 skipped). The chips' limits are in [Limits of the two chips](#limits-of-the-two-chips) and
[what does not fit](#what-does-not-fit-the-small-chips).

### On the CH32V003

The first table holds on the CH32V003 as it stands, as on the Uno: a 64-bit `double` and `float`, both in software and
bit for bit like .NET, every whole number, `Math` and `MathF`, dates and their text, the hardware and
`ChipSharp.Components`. What runs is what the backend conformance suite shows: of the corpora's programs, the 89 that
make no object and fit print in `chipsim ch32v003` what .NET prints; 65 make objects, five need more than its 16 KB
of flash and one more stack than its 2 KB of SRAM (see [What runs on the CH32V003](#what-runs-on-the-ch32v003) and
[The CH32V003 limits](#the-ch32v003-limits)).

### On a chip with a heap (the Pico, the ESP32-C5, the ESP32, the ESP32-S3 and the PC)

The ESP32-C5 (no FPU: `float` and `double` in software, bit for bit like .NET; 224 KB of heap, 16 KB of stack that the stack
check guards) takes every program of every corpus the differential tests compare with .NET, this table's included: the
backend conformance suite runs them in `chipsim esp32c5` with none skipped. So do the ESP32 (a 128 KB heap) and the
ESP32-S3 (256 KB), whose FPU computes `float` (`double` is in software), in `chipsim esp32` and `chipsim esp32s3` and
in Espressif's QEMU, 159 of 159 on each (see [What runs on the ESP32 and the
ESP32-S3](#what-runs-on-the-esp32-and-the-esp32-s3)).

| C# | What works |
|---|---|
| Classes | The program's classes, `sealed`, `abstract`, nested and derived from each other: `new`, fields (of objects too: lists, trees), field initializers, constructors (`this(...)`, `base(...)`), instance and static members, object initializers, `null`, `?.`, `??`, `??=`, `ReferenceEquals`; objects in locals, parameters, fields, arrays and static fields. The garbage collector frees what the program no longer reaches |
| Records | `record` / `record class` (positional, with members of their own, derived, generic, `sealed`, `abstract`): `init` properties, `required` members, `with`, `Deconstruct`, `Equals`, `==`, `GetHashCode` and `ToString` as C# makes them (`Point { X = 1, Y = 2 }`) |
| Virtual calls and interfaces | `virtual`, `override`, `abstract`, `sealed override`, `base.M()`, `new virtual`; interfaces (explicit implementations, default methods, properties, generic interfaces with `in`/`out` variance); `object`'s `Equals`, `GetHashCode` and `ToString`. A call only one method can answer is a plain call, and a method no object of the program can run is left out |
| Type tests and casts | `is`, `as`, `(T)x`, `x is Square s`, property patterns, `switch` on types, against classes, interfaces, `object` and arrays; a failed cast stops with .NET's `InvalidCastException` message; `x.GetType()` |
| Strings | Text built and kept (`string s = $"..."`, `+`, `+=`, `ToString()` with the formats printed text has, `string.Concat`, `string.Join` of an array, `string.Format` of a literal format), in fields, arrays and collections; `Substring`, `IndexOf`, `Replace`, `Trim`, `PadLeft`, `ToUpper`, `Split`, `Insert`, `Remove`, `ToCharArray`, `new string(...)`, `CompareOrdinal`, `CompareTo`, `IsNullOrEmpty`, `GetHashCode`, ...; `int.Parse` and `TryParse` (and those of the other whole numbers); spans of chars; the text of dates kept (`string s = now.ToString("D")`), and `Stopwatch` objects (`Stopwatch.StartNew()`, `Elapsed`, `Restart()`) |
| StringBuilder | Its constructors, `Append` of every kind (also `Append($"...")` part by part), `AppendLine`, `AppendFormat` of a literal format, `AppendJoin` of an array, `Insert`, `Remove`, `Replace`, `Clear`, `Length`, `Capacity`, the indexer, `ToString`, with .NET's results and messages |
| Boxing | Any value as an object or an interface (`object o = 5;`, `object[] { 1, "a", 2.5, Color.Red, point }`, `IComparable c = 4;`), named and compared as .NET does; unboxing (`(int)o`, `o is int n`, `switch` on values) with .NET's rules; objects in formatted text (`$"{shape}"`, `string.Format("{0}", o)`) |
| Generics over classes | Generic classes (`class Stack<T>`, `class Derived<T> : Base<T>`), classes, interfaces, `object` and arrays as type arguments, constraints (`class`, a base class, an interface, `new()`), `default(T)`, `new T()`, generic virtual methods; `EqualityComparer<T>.Default` and `Comparer<T>.Default` |
| Delegates, lambdas, events | `Action`, `Func<...>`, `Predicate<T>`, `Comparison<T>`, `EventHandler<T>` and your own delegate types; lambdas that capture variables, `this` and loop variables; static, instance, virtual, extension and library methods as delegates; `+=`, `-=`, multicast with .NET's order; field-like events and events with `add`/`remove`; `d?.Invoke(x)` |
| Exceptions | `throw` of .NET's exceptions (`InvalidOperationException`, `ArgumentException` with its parameter name, `KeyNotFoundException`, ...) and of your own derived ones; `ArgumentNullException.ThrowIfNull` and the like. The program stops with what .NET prints for an exception nothing catches (catching comes later, see [gaps](#known-differences-from-net-and-gaps)); an exception as a value (`Message`, `ToString()`, `InnerException`) |
| Collections | `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>`, `KeyValuePair<TKey, TValue>`: .NET 10's own code, so the same growth, order, checks and messages; `foreach`; collection initializers (`new List<int> { 1, 2 }`, `{ ["a"] = 1 }`) and collection expressions of values, text and objects into a list, an array, `IEnumerable<T>`, `IReadOnlyList<T>`, `IList<T>`, ... (`List<string> names = ["a", b];`, `Lane[] all = [north, .. others];`, `[.. names, "c"]`, `[.. Words()]`, `[]`); tuples as elements and as dictionary keys (`foreach (var ((row, column), value) in grid)`) and their text, `(3, three)`, boxed too; `List<T>`'s methods that take a delegate (`FindAll`, `ConvertAll`, `Exists`, `RemoveAll`, `Sort(Comparison)`, ...); arrays as `IEnumerable<T>`, `IList<T>`, `IReadOnlyList<T>`, ... |
| Arrays on the heap | Arrays returned, kept in fields, of a size known only when the program runs (`new int[n]`), arrays of arrays, of strings and of objects (and spans of them: `Span<string> s = names;`), `null`; `Array.Resize`, `Clone` and the `Array` methods that take a delegate (`Find`, `FindAll`, `Exists`, `ForEach`, `ConvertAll`, `Sort` with a `Comparison`) |
| Iterators | `yield return` and `yield break`, with `foreach`, `try`/`finally` and `using` inside (a `finally` runs when the `foreach` over it ends early), in generic methods and as a collection's `GetEnumerator()` |
| Memory | `GC.Collect()`, `GC.GetTotalMemory(bool)`, `GC.KeepAlive(object)` |

### When chipsharp check says no

`chipsharp check` (and `build`) name each C# feature the program uses that ChipSharp does not compile, where, and what
to write for now. On a chip without a heap, everything that needs one says so; here the M3 traffic light, checked for
a Pico whose target file says `"heap": false` (first lines):

```
error: PicoTrafficLightM3.dll uses 10 C# features that ChipSharp does not compile yet (60 places):
  generics over classes (a class, an interface, object or an array as a type argument) need a heap, and the target 'pico-no-heap' (264 KB RAM) has no heap: 31 places in the top-level statements (IL_0000, IL_0012 and IL_0024), ... Use numbers, bools, enums and structs as type arguments: ChipSharp makes the code once for each.
  creating objects (new ...) needs a heap, and the target 'pico-no-heap' (264 KB RAM) has no heap: 5 places in the top-level statements (IL_000d, IL_001f, IL_002a and 2 more). Use structs and static methods.
  ...
For every place, run: chipsharp check PicoTrafficLightM3.dll -t pico-no-heap --details
```

A feature that is not there yet "arrives later" (`multi-dimensional arrays (int[,]) arrive later: ... For now, use a
one-dimensional array and compute the index: row * width + column.`); a library method ChipSharp does not have "is not
available yet", followed by the list of the library methods it can call (`--details` gives each with its parameters).
The limits of the SDCC chips (`double`, `Pwm.Duty`, a console the PFS154 has not, a pin event on the PFS154's other
pins) are found the same way, before SDCC runs: see [Limits of the two chips](#limits-of-the-two-chips). So are the
CH32V003's (its debug and reset pins, two pins of one EXTI line both watched, two frequencies on one timer,
`Adc.Temperature`), with the pins by their names:

```
error: Lights.dll uses 2 C# features that ChipSharp does not compile yet (2 places):
  pin 27 (PD3) cannot be watched while pin 19 (PC3) is, on the target 'ch32v003-evt': 1 place in the top-level statements (IL_0019). Both are on EXTI line 3, which watches one pin at a time: watch pins of different lines, or Pin.Unwatch pin 19 (PC3) before watching pin 27 (PD3).
  pin 28 (PD4) cannot run at 50 Hz (Pwm.Output's frequency) while pin 16 (PC0) runs at 1000 Hz, on the target 'ch32v003-evt': 1 place in the top-level statements (IL_002e). Both are TIM2's, whose outputs have one frequency: give both the same, use a pin of another timer, or Pwm.Stop pin 16 (PC0) first.
For every place, run: chipsharp check Lights.dll -t ch32v003-evt --details
```

See [The CH32V003 limits](#the-ch32v003-limits).

## Known differences from .NET and gaps

### Where a program behaves differently

| What | .NET | ChipSharp | What to write |
|---|---|---|---|
| A failure | An exception, which a `catch` may handle | `try`/`catch` does not compile yet; a `throw`, or anything .NET would throw for, stops the program as an exception nothing catches does | Report failures through return values (`bool TryRead(out int value)`) |
| `finally` after a failure | .NET 10 prints the unhandled exception, then runs the `finally` blocks around the throw (a `using`'s `Dispose` too) | Stops right after printing it; a `finally` runs only when its `try` block is left normally (its end, `return`, `break`, `continue`) | Do not count on clean-up after a failure |
| What a failure prints | The exception and a stack trace. A stack overflow lists the methods that were running | The exception's first lines (`Unhandled exception. System...: message`) or `Stack overflow.`, with no stack trace; exit code 1 (stack overflow: .NET's 0xC00000FD). On a chip: over the console's serial port, then the core stops at a breakpoint | |
| A stack overflow on the Uno | `Stack overflow.` | The Uno's functions do not check the stack yet (`"stackCheck"` is false for the AVR): a recursion with no end grows the stack into the static fields, and the program goes wrong without a message | Keep recursion shallow on the Uno: its stack has 512 bytes |
| Comparing text | `CompareTo`, `string.Compare`, `StartsWith(string)`, `EndsWith(string)` and `IndexOf(string)` follow the PC's culture: `"a".CompareTo("B")` is -1 | Ordinal, char by char, as .NET's invariant mode compares: 31 (`==`, `Equals` and `Contains` are ordinal in both) | `string.CompareOrdinal(a, b)`, which gives the same in both |
| Upper and lower case | Every Unicode letter, and the culture's rules (Turkish `i`) | `ToUpper`, `ToLower`, `char.IsLetter`, `IsUpper`, ... know the letters up to U+00FF (ASCII and Latin-1, `ÿ` to `Ÿ` too); from U+0100 on a char is no letter and keeps its case (`IsWhiteSpace` knows all of .NET's spaces) | Keep text that changes case ASCII or Latin-1 |
| Numbers as text | `ToString`, `$"{x}"` and `Parse` follow the PC's culture (`1,5` in German) | Always as the invariant culture: `1.5` | To compare with .NET, run it with `InvariantGlobalization` (the samples' expected files are made so) |
| Dates as text | `ToString`, `$"{now}"` and `TryFormat` follow the PC's culture: its patterns, names of months and days, AM/PM and separators (`27.11.2026 18:05:09` in German) | Always as the invariant culture: `11/27/2026 18:05:09`, `Friday`, `November`, `PM` | A custom format with numbers and quoted separators (`yyyy'-'MM'-'dd HH':'mm`) gives the same text with every culture; `chipsharp build` notes each place |
| Time zones | `DateTime.Now` is UTC moved by the time zone's rules for that moment; the `z` and `K` formats (and `o` and `U`) of a local time take the offset at the date written | A chip has no time zones: `Now` is `UtcNow` (Kind Local), the offset `+00:00`. On the PC `Now` has the time zone's offset now, and `z`, `K`, `o` and `U` take the offset now for every date; once the program calls `Clock.Start`, as on a chip | Keep times in UTC; write `z` only of UTC times |
| Hash codes | A string's, a struct's (boxed or through `ValueType`), a record's, a tuple's and a `Type`'s `GetHashCode` differ from run to run | The same in every run (a string's is FNV-1a of its chars, a tuple's its elements' combined as `HashCode.Combine` combines them from a seed of 0); object's own is its address divided by 8 | Never store hash codes or count on their order (true for .NET too) |
| `StringBuilder.Capacity` | Grows by chunks, and drops or splits them on `Clear`, a shorter `Length` or an `Insert` | The same capacity for a builder that only appends; after those three it may differ. The text never does | Do not test `Capacity` |
| Memory numbers | `GC.GetTotalMemory` counts .NET's heap | ChipSharp's heap: each object's block, its size rounded up to 8 | |
| Console | Writes in the console's code page | Always UTF-8; a Windows console shows non-ASCII text right after `chcp 65001` | |
| The last bit of `Sin`, `Exp`, `Pow`, ... | Calls the C runtime: on Windows the UCRT, whose x64 functions are AMD's math library (some in C, some in assembly that uses the fused multiply-add of processors with FMA3), on Linux glibc; not always correctly rounded, so the last bit depends on the PC | One implementation for every target, the same bits on the PC and the Pico: .NET's result for 88 to 100 % of values (above 97 % for most functions), 1 ulp away for the rest (see [Math](#math)); `Cbrt`: 70 %, up to 2 ulps | Compare transcendental results with a tolerance (as with .NET on two operating systems), or round them for display |
| `MathF.ReciprocalEstimate`, `MathF.ReciprocalSqrtEstimate` | On x64, the processor's estimate instructions (`rcpss`, `rsqrtss`: about 12 bits, different on Intel and AMD) | `1f / x` and `1f / MathF.Sqrt(x)`, what .NET computes without them (and for doubles everywhere) | |
| `nint` and `nuint` | 64 bits on a 64-bit PC | The chip's address size: 32 bits on the Pico, 16 on the Uno, where -123456 does not fit in an `nint` | `int` or `long` for numbers |
| `Pin.Input` | .NET IoT opens an input as `PinMode.Input`, `InputPullUp` or `InputPullDown`: the pull is what you ask | `Pin.Input(pin)` is no pull, `Pin.Input(pin, Pull.Up)` and `Pull.Down` are the same three modes. Every chip has the pull-up, but only the Pico, the ESP32-C5, the ESP32, the ESP32-S3 and the CH32V003 have a pull-down: `chipsharp check` refuses `Pull.Down` for the others (and the ESP32's GPIO 34-39 have neither) | A resistor to GND, for a button to the supply on a chip without a pull-down |
| An LED's polarity | The program's own | Only the board's file knows it (`LED` in `pins`), not `Pin`: `Pin.Write` takes a level. The STM8 board's LED is lit while PB5 is low | Write the level the board needs; each example says which |
| `Adc.Read` | (.NET IoT's ADC readings are the converter's own) | The chip's own range: 0 to 4095 (3.3 V) on the Pico, 0 to 1023 (5 V) on the Uno, 0 to 1023 (VDD, taken as 3.3 V) on the CH32V003, 0 to 4095 at 12 dB on the ESP32 (about 3.3 V, by its eFuses' Vref) and the ESP32-S3 (3.1 V) | `Adc.Volts`, the same on all |
| A value's bytes on the STM8 (`MemoryMarshal`, `BitConverter`) | The PC is little-endian: an `int`'s low byte first, `BitConverter.IsLittleEndian` true | The STM8 is big-endian: its high byte first, `IsLittleEndian` false, as .NET on a big-endian processor (`BinaryPrimitives` of either order give the same numbers on every chip) | `BinaryPrimitives.ReadInt32LittleEndian` and the like, or check `BitConverter.IsLittleEndian` |
| A struct's bytes (`MemoryMarshal.Read` and `Write`, `sizeof`) | Fields aligned to their size, with padding between: `struct { byte; ushort; int; }` takes 8 bytes | The same on the Pico; on the Uno nothing is aligned, so no padding: 7 bytes | Write and read the fields one by one with `BinaryPrimitives`, or order them from the largest down |

### What does not compile yet

| C# | What to write for now |
|---|---|
| `try`/`catch`, exception filters | Return values: `bool TryParse(string text, out int value)` |
| `checked` arithmetic | Leave out `checked` (arithmetic wraps around, as unchecked C# does), or compare with the limits yourself |
| Multi-dimensional arrays (`int[,]`) | A one-dimensional array: `cells[row * width + column]` (or an array of arrays, `int[][]`, on a chip with a heap) |
| `async`/`await`, `Task`, `Thread`, `lock` | One core runs `Main` and the interrupt handlers: a timer interrupt and `volatile` static fields, `Timing.Delay` |
| LINQ (`Where`, `Select`, `OrderBy`, ...; but `ToList` and `ToArray`) | Loops, or `List<T>.FindAll`, `ConvertAll`, `Exists`, `Sort(Comparison<T>)` and their `Array` twins |
| Collection expressions as spans (`Span<int> s = [1, 2];`) | `stackalloc int[] { 1, 2 }` or `new int[] { 1, 2 }` |
| A `params` span of text: `string.Join(", ", a, b, c)`, `sb.AppendJoin(", ", a, b)` | Pass an array: `string.Join(", ", new[] { a, b, c })` |
| The formats `F2`, `N0`, `0.00` and the like; a format or alignment on an object or struct hole (`$"{obj:X}"`); an aligned float (`$"{x,8}"`) | Whole numbers with `D`, `D<n>`, `X<n>`, e.g. hundredths: `$"{cents / 100}.{cents % 100:D2}"`; print floats on their own |
| `string.Format` of a format known only when the program runs, or of an `object[]` | A literal format: `string.Format("{0} {1}", a, b)` |
| `decimal` | `long` counting the smallest unit (cents, millivolts) |
| `Random` | A small generator of your own, e.g. a xorshift struct |
| `Math.BigMul` into `Int128` and `UInt128`; the methods of `double` and `float` that `Math` has not (`double.Exp10`, `double.IsNaN`, `Lerp`, ...) | `Math.BigMul(a, b, out low)`; `x != x` for NaN, `Math.Pow(10, x)` |
| `double.Parse`, `float.Parse`, `Enum.Parse` | `int.Parse` and a scale; a `switch` on the text |
| `Enum.HasFlag` | `(access & Access.Read) != 0` |
| `DateTime.Parse`, `TryParse` and `ParseExact` (and DateOnly's and TimeOnly's), `ToLocalTime`, `ToUniversalTime`, `DateTimeOffset`, `TimeZoneInfo`, the overloads of dates with a `Calendar` or an `IFormatProvider` (but `TryFormat`'s, which takes the invariant culture) | Read the numbers with `int.Parse` and `new DateTime(year, month, day, ...)`; keep times in UTC |
| Reflection beyond a type's names and `Is...` flags (`GetMethods`, attributes, `BaseType`, `Activator`) | A virtual method that says it, or a `switch` on the object's type |
| `typeof(List<>)` (an open generic type) | `typeof(List<int>)` |
| Boxing a library struct (`object o = TimeSpan.Zero;`, its `GetType()`; a date boxed for a format, `Console.WriteLine(now)`, is no box), `TimeSpan.ToString()` and `Parse` | Keep it in its own type; print `span.TotalMilliseconds` |
| Type tests against `System.ValueType`, `System.Enum` or library classes | Test against your own classes and interfaces |
| Delegates that take or return arrays or spans (`Action<int[]>`), function pointers (`delegate*`), `BeginInvoke` | Keep the array in a field the method reads, or call the method directly |
| Non-generic `IList` and `ICollection`, `List<T>.AsReadOnly`, `SortedDictionary`, `SortedSet`, `LinkedList` and the other collections | `List<T>` (sorted with `Sort`), `Dictionary<TKey, TValue>`, `IReadOnlyList<T>` |
| `Array.Sort` and `BinarySearch` of enums, strings, objects and structs without `IComparable<T>`; `Array.IndexOf` of structs and of classes with their own `Equals`; `Array.Copy` between element types (`int[]` into `long[]`) | `Array.Sort(items, (a, b) => ...)` with a `Comparison`; a loop |
| An array in a field of a struct; `ref` or `out` of an array (but `Array.Resize(ref a, n)`); `span.ToArray()`; `IndexOf`, `Contains` and the other `MemoryExtensions` of a span of strings or objects | A class, or a static field; return the array; `new T[span.Length]` and `CopyTo`; a loop |
| A nullable as a type argument: a tuple of one (`(int?, int)`), `Pair<int?>` | A struct with a `bool` and a value, or `-1` for none |
| `unsafe` code (pointers, `&x`, `fixed`), `stackalloc` into a pointer or of a size known only when the program runs, `[StructLayout(LayoutKind.Explicit)]`, `ref` fields | `Span<T>`, `ref` parameters, `MemoryMarshal` and `BinaryPrimitives`; `stackalloc` of a constant size |
| Finalizers (`~Sensor()`); classes derived from library classes ChipSharp has no C# for | A `Dispose` or `Close` method you call; derive from your own classes |
| `extern` and `[DllImport]` methods; using `Main`'s `args` | C#; leave `args` unused |
| A `nint` or `nuint` in text | Convert it: `$"{(long)size}"` |
| A generic method that calls itself with an ever bigger type argument (`F<T>` calling `F<Pair<T>>`) | Stops at 8 generic types deep |

### What does not fit the small chips

The PFS154 has 2K words and 128 bytes of RAM, 48 of them the stack's; the STM8S103 8 KB and 1 KB.

| What | The PFS154 | The STM8S103 |
|---|---|---|
| `Pwm.Duty` | Takes a `double`, so it is not there where `double64` is false: `chipsharp check` says so (use `Pwm.PulseMicroseconds`) | The same |
| `Console.ReadLine` | Needs a heap, and the PFS154 has no console input: read char by char with `Console.Read` into a `stackalloc` span | Needs a heap: the same |
| `Ds1307.Read` and `Write` | | About 13 KB with `DateTime`: they do not fit 8 KB (`Open` and `Running` do) |
| `Timing.Delay(TimeSpan)` | About 360 bytes of RAM: it does not fit 128 bytes (`DelayMilliseconds` does) | Fits |
| Floats | One sum's variables take 186 bytes of RAM (144 with SDCC's own routines): they do not fit 128 bytes | Fit: the four operations and a comparison take about 2.1 KB (see [Floats on the two chips](#floats-on-the-two-chips)) |
| A table of structs | Indexing one costs over 50 bytes of RAM: it does not fit beside the stack (the traffic light passes the steps as a method's parameters) | Fits, but the code is big (see [the examples](#examples-for-the-stm8s103-board)) |

- **The flashers** (`easypdkprog` for the PFS154, `stm8flash` for the STM8S103) are tested against stand-ins that record
  the command line and play back the tool's output, not against real hardware or the real tools.
- **No Wokwi parts** exist for these two chips, so their examples have no `diagram.json`: `chipsim` runs them instead
  (each example's README gives the command).
- **SDCC 4.6 makes wrong code** of some C, which the C code generator steers around (listed under [the C code
  generator](#pfs154-and-stm8s103-through-c-and-sdcc): 64-bit `&`, `|` and `^` of values it knows, the STM8's
  peephole optimizer, a struct returned or passed, a local that copies a parameter, a large STM8 frame returning 3 or 4
  bytes). One problem is not worked around: SDCC's STM8 port stops with an internal error, "Unbalanced stack", on a
  function that is long and heavy in `long` arithmetic. The build fails with SDCC's message; split the function.

### On the ESP32-C5

The full list, with the pins and ranges, is [The ESP32-C5 limits](#the-esp32-c5-limits). In short:

- **Out of scope:** Wi-Fi, Bluetooth LE, Thread and Zigbee (Espressif's radio drivers are closed binaries).
- **The CPU runs at 48 MHz** (80 MHz behind ESP-IDF's bootloader) until ESP-IDF's `pmu_init`, which comes before a
  faster clock, can be tried on a board; the build refuses `"clockHz": 160000000` until then.
- **No API yet** for the RGB LED (a WS2812 on GPIO 27), the LP core, deep sleep; the 8 MB of PSRAM and flash
  execute-in-place are unused: the program and the heap live in the SRAM (369.4 KB; the largest image is 353.4 KB without a
  heap, 129.4 KB with the 224 KB heap).
- **The ADC is uncalibrated**, and so is the temperature sensor.
- **`Console.ReadLine` does not echo**: turn on the terminal's local echo.
- **Not yet tried on a real board:** the start-up on silicon, flashing, the ADC's power-up, the I2C recovery after a NACK,
  the Wokwi diagrams.

### On the ESP32 and the ESP32-S3

The full list, with the pins and ranges, is [The ESP32 and ESP32-S3 limits](#the-esp32-and-esp32-s3-limits). In short:

- **Out of scope:** Wi-Fi and Bluetooth (Espressif's radio drivers are closed binaries).
- **Only core 0 runs:** the start-up holds core 1 in reset with its clock off, as the ROM leaves it; `Main` and the
  interrupt handlers share core 0. The CPU runs at the crystal's 40 MHz, behind ESP-IDF's bootloader too.
- **UART0 is shared** between the console and `Uart` port 0 (GPIO 1 and 3 on the ESP32, 43 and 44 on the S3):
  `Uart.Open(0, ...)` sets the console's speed too, and from then on `Console.Read` reads the port's buffer, so a program
  that reads both gets each byte once.
- **The S3's ADC is not fitted to its eFuses:** the runtime writes the SAR's reference and the eFuses' initial code over
  the analog I2C bus before each reading, as ESP-IDF does, but does not fit the readings to eFuse values (nor
  self-calibrates a chip whose eFuses hold no calibration); a reading may be some percent off. The ESP32's is calibrated
  by its eFuses' Vref alone.
- **The ESP32 has no temperature sensor:** `chipsharp check` refuses `Adc.Temperature` (`"adcTemperature": false`), and a
  call it cannot see stops the program with a `PlatformNotSupportedException`. The S3's has one, read in offset 0's
  range, which the runtime sets (within a few degrees from -10 to 80 C).
- **-0.0 to an unsigned integer:** a `float` becomes an unsigned integer through the FPU's UTRUNC.S, which the Xtensa ISA
  reference gives 0x80000000 for a negative input, while Espressif's QEMU and chipsim give 0 for -0.0, and what the
  chips' FPU does is not documented. The code generator makes -0.0 +0.0 before each such conversion on Xtensa (a
  compare and a select; other targets, signed conversions and doubles are unchanged), so `(uint)(-0.0f)` is 0, .NET's
  result, whatever the FPU does (`XtensaFloatTests`).
- **What Espressif's QEMU does not model**, the GPIO, the IO MUX and the ADCs on both chips and the S3's I2C, SPI, LEDC
  and USB Serial/JTAG, is proved in chipsim alone; the CPU, the ROM's boot, the UARTs and the whole corpus run in both.
- **`Console.ReadLine` does not echo**: turn on the terminal's local echo.
- **Not yet tried on a real board:** nothing has run on an ESP32 or an ESP32-S3 yet (the start-up on silicon, the
  consoles, flashing, the peripherals), and the examples' Wokwi diagrams have not been run in Wokwi.

### On the CH32V003

The full list, with the pins and ranges, is [The CH32V003 limits](#the-ch32v003-limits). In short:

- **No heap:** 2 KB of SRAM; `check` names each place that makes an object.
- **16 KB of flash:** five corpus programs do not fit (DateTime's members and formats, TimeSpan's members, a sort of
  doubles through a comparer, `samples/MathFunctions`: 18.4 to 44.0 KB), and a date written through its formats
  (`$"{now:HH:mm:ss}"`, `TryFormat`) takes some 9.5 KB: beside an LCD and a DS1307, write the digits one by one,
  as the LCD clock does. The build names the biggest functions of a program that does not fit.
- **One pin of each number watched at a time** (EXTI), **one frequency a timer** (TIM1, TIM2): `check` refuses
  constants that break either; the runtime stops a program that does it otherwise.
- **No temperature sensor** and **no I2C pull-ups** of the chip's: a sensor of its own, the bus's resistors.
- **No Wokwi part:** the examples run in `chipsim ch32v003` instead.
- **Not yet tried on a real board:** the start-up on silicon, flashing with wlink, the PFIC's and the interrupts'
  details, the timing of I2C, SPI, the ADC and PWM, the examples' parts (a DS1307 needs 5 V).

## Memory

**A heap only when the program uses one.** A program that makes no object, keeps no string and calls nothing of
`System.GC` (the whole program: the library code it calls too) is built as for a chip without a heap: on the Pico no
heap region and none of the collector's code, on the PC no memory taken from Windows. `chipsharp build` says which:

```
flash 5.1 KB of 2048 KB (0.2%), RAM 20 bytes of 264 KB (stack 8 KB reserved)                    examples/pico-traffic-light
flash 16.9 KB of 2048 KB (0.8%), RAM 1.1 KB + heap 224 KB of 264 KB (stack 8 KB reserved)        examples/pico-traffic-light-m3
```

Flash holds the code, the constants (string literals, constant tables, type descriptors and type objects) and the
starting values of the variables; RAM the static fields, then the heap (the target's `"heap"`, when the program uses
one), and the stack (`"link.stack"`) at its end. For the PC, `build` gives the size of the `.exe`. A program that does
not fit says so with both sizes: `PicoBlink does not fit in target 'tiny-flash': its code, constants and the starting
values of its variables need 1.1 KB of flash, 664 bytes more than the target's 512 bytes.`

**What things take on the Pico:** a string literal 8 bytes and 1 byte per char (in flash); an object its header (4
bytes) and its fields, rounded up to 8 (a list node with an `int` and a reference: 16 bytes); a boxed `int` 8 bytes, a
boxed `double` 16; a delegate 16; a string on the heap 8 bytes and its chars (1 byte each when all are below U+0100,
else 2), rounded up to 8; a type object 24 bytes in flash.

**The garbage collector** is a mark and sweep collector (`src/ChipSharp.Runtime.Shared/chipsharp_heap.c`). `new` takes
zeroed memory from the heap; when there is none left, the collector keeps every object the static fields, the stack,
the registers and other kept objects reach, and frees the rest, joining neighbouring free blocks. It never moves an
object. When there is still no room, the program stops with .NET's `OutOfMemoryException` message. A workload that
keeps text, arrays and chains of objects of many sizes, half the heap alive, runs in a 32 KB heap; with more and more
alive it runs out at around 60% of the heap.

**Interrupts wait for no collection.** The collector runs with interrupts on: on the simulated Pico a timer interrupt
every 200 µs came at most 201 µs after the one before while a heap 188 KB full was collected again and again. That is
safe because of two rules for interrupt handlers (see [Interrupts](#interrupts)): they make no object and store none.

**Stack overflow.** A recursion with no end stops with `Stack overflow.`, as .NET does, on the PC and on a chip. A
Cortex-M0+ cannot catch it by itself, so on a chip (`"stackCheck": true`) the functions through which the stack can
grow without end check the stack pointer when they start (four instructions); the others cost nothing.

**`chipsharp build --verify-heap`** checks the whole heap before and after every collection (block sizes, headers,
every reference, the marks, the free lists) and stops a program whose heap is corrupted, saying what is wrong and where:
`Fatal error. The heap is corrupted: a reference into the middle of a block at 0x20008a44 (found before collection 1).`
A collection then takes 2 to 3 times as long. The GC tests run with it on.

**`System.GC`:** `GC.Collect()` collects now; `GC.GetTotalMemory(bool)` gives the bytes of the objects not known to be
garbage (after a collection when asked); `GC.KeepAlive(object)` keeps an object until there.

## Interrupts

A `static void` method with no parameters marked `[Interrupt(...)]` runs when its event happens, whatever `Main` is
doing; nothing in the program calls it. Plain calls start the events:

```csharp
using ChipSharp.Hardware;

Pin.Output(25);
Timing.EveryMilliseconds(500);   // or EveryMicroseconds, AfterMilliseconds (once), AfterMicroseconds; Stop
while (true)
{
}

partial class Program
{
    [Interrupt(Event.Timer)]
    static void Toggle() => Pin.Toggle(25);
}
```

`Pin.Watch`, `WatchRising` and `WatchFalling` run the `[Interrupt(Event.Pin)]` method when a pin changes (`Pin.Unwatch`
stops it), `Uart.Watch` the `[Interrupt(Event.Uart)]` method when bytes arrive on a serial port. The target file says which interrupt each event uses; a PC has none, so such a program builds for a chip
only. `chipsharp check` enforces the rules, naming the place that breaks one:

| Rule | Why |
|---|---|
| One `static void` method without parameters per event, and one for every event the program starts | The chip calls it with nothing to pass, and an event without a handler would stop the chip |
| A static field shared with `Main` is `volatile`, and an `int`, `uint`, `bool`, ... (not a `long`, a `double` or a struct) | Otherwise `Main` may keep a copy and never see the change, or see half of it |
| A handler does not wait (`Timing.Delay...`, `Console.Read`, `Console.ReadLine`, `Pin.PulseIn`) | The interrupt that ends the wait cannot come while a handler runs; a pulse's wait holds every other event back |
| A handler makes no object (`new`, a box, text, a lambda, `+=` on an event) | The heap may be in the middle of an allocation or a collection |
| A handler stores no object: no reference but `null` into a static field, an object, an array or through a `ref` | The collector may be half way through: an object moved to where it has already looked would be freed while in use. Read objects, store numbers and bools, keep references in locals |

The rules hold for everything a handler runs: the methods it calls, virtual calls and the delegates it invokes. A chip
may watch fewer pins than it has: the PFS154 only PA0 and PB0, and the CH32V003 one pin of each number at a time (PC3
or PD3, its EXTI lines); `check` refuses the others given as constants (see [CH32V003](#ch32v003)).
`examples/pico-traffic-light-m3` shows the usual shape: the handler sets a `volatile bool`, and `Main` does the rest.

## Date and time

`DateTime`, `DateOnly`, `TimeOnly`, `DayOfWeek` and `DateTimeKind` are .NET 10's own code, ported to
ChipSharp.Library: structs of 8 and 4 bytes, with no heap on any chip, and .NET's results bit for bit (its date
arithmetic, its text, its exceptions' messages). A clock that `DateTime.Now` reads, and a counter of uptime for
measuring, come from the chip's timer:

```csharp
Clock.Start(new DateTime(2026, 11, 27, 18, 0, 0));      // ChipSharp.Hardware: DateTime.Now counts from this date
Console.WriteLine($"{DateTime.Now:HH:mm:ss}");            // 18:00:00, printed straight away: no string made
Span<char> text = stackalloc char[16];
if (DateTime.Now.TryFormat(text, out int n, "ddd dd MMM")) Lcd.Line(0, text[..n]);   // "Fri 27 Nov" on an LCD
long start = Stopwatch.GetTimestamp();                    // the timer: microseconds on a chip
TimeSpan took = Stopwatch.GetElapsedTime(start);          // since then
```

**The types.** The constructors (to the microsecond, with a Kind; of a DateOnly and a TimeOnly), `Year`, `Month`,
`Day`, `Hour`, `Minute`, `Second`, `Millisecond`, `Microsecond`, `Nanosecond`, `DayOfWeek`, `DayOfYear`, `Date`,
`TimeOfDay`, `Ticks`, `Kind`; `Add`, `AddYears`, `AddMonths`, `AddDays` ... `AddMicroseconds`, `AddTicks`, `Subtract`,
`-` of two dates (a `TimeSpan`), `+` and `-` of a `TimeSpan`, `==`, `<`, ..., `Compare`, `CompareTo`, `Equals`,
`GetHashCode` (.NET's, the same in every run), `DaysInMonth`, `IsLeapYear`, `SpecifyKind`, `Deconstruct`, `MinValue`,
`MaxValue`, `UnixEpoch`; DateOnly's and TimeOnly's own (`FromDateTime`, `FromDayNumber`, `DayNumber`, `ToDateTime`,
`AddDays`, `Add(span, out wrappedDays)`, `IsBetween`, `-`, ...). 31 February, a date past 9999, a bad format: the
program stops with .NET's message, `Unhandled exception. System.ArgumentOutOfRangeException: Year, Month, and Day
parameters describe an un-representable DateTime.`, also on a chip without a heap.

**Text.** As .NET's invariant culture writes it (ChipSharp has no other: see [differences](#where-a-program-behaves-differently)),
every standard and custom format; three ways, of which only the last needs a heap:

| Way | Example | Heap |
|---|---|---|
| Printed straight away | `$"{now:HH:mm:ss}"`, `$"{today,12:d}"`, `Console.WriteLine(now.ToString("yyyy-MM-dd"))`, `Console.WriteLine(now)`, `Console.WriteLine("{0:t}", now)`, `"at " + now.ToShortTimeString()` | none: the text goes to the console 32 chars at a time |
| Into a span | `now.TryFormat(buffer, out int written, "HH:mm")`, `date.TryFormat(...)`: false (and 0) when it does not fit | none |
| Kept | `string s = now.ToString("D");`, `string t = $"{now:t}";` | a string |

| Format | 2026-11-27 18:05:09.123 (UTC) | Format | |
|---|---|---|---|
| (none), `G` | `11/27/2026 18:05:09` | `o` | `2026-11-27T18:05:09.1230000Z` |
| `d`, `D` | `11/27/2026`, `Friday, 27 November 2026` | `r` | `Fri, 27 Nov 2026 18:05:09 GMT` |
| `f`, `F` | `Friday, 27 November 2026 18:05`, `... 18:05:09` | `s`, `u` | `2026-11-27T18:05:09`, `2026-11-27 18:05:09Z` |
| `g` | `11/27/2026 18:05` | `t`, `T` | `18:05`, `18:05:09` |
| `m`, `y` | `November 27`, `2026 November` | `U` | `Friday, 27 November 2026 18:05:09` |

Custom formats: `yyyy`, `yy`, `y`, `MMMM`, `MMM`, `MM`, `M`, `dddd`, `ddd`, `dd`, `d`, `HH`, `H`, `hh`, `h`, `mm`, `ss`,
`f` to `fffffff`, `F` to `FFFFFFF` (which take a `.` before them back when they write nothing), `tt`, `t`, `z`, `zz`,
`zzz`, `K`, `g`, `:` and `/`, text in quotes, `\` before a char, `%` before a lone one. A DateOnly takes `d D m o r y`
and custom formats without a time, a TimeOnly `t T o r` and ones without a date. The formatter costs about 6.7 KB of
flash on the Pico (a program that prints `$"{now:HH:mm:ss}"` is 9.1 KB, one that prints a number 2.4 KB), and nothing
in a program that writes no date as text; dates themselves, their parts and arithmetic, add next to nothing.

**The clock.** `DateTime.Now`, `UtcNow` and `Today` read the target's clock (`"clock": true` in its file):

- On a chip, a software clock: a date, and the microseconds the timer has counted since (on the RP2040 its 64-bit
  timer, which counts from start-up and will not wrap for 584,000 years). `Clock.Start(date)` sets it, at any time,
  with interrupts off for the moment it takes; until then it starts at 1 January 2000 0:00. A chip has no time zones:
  `Now` is the same time as `UtcNow` (Kind Local and Kind Utc), its offset `+00:00`. It is as exact as the chip's
  crystal (the Pico's: some 30 ppm, 2.6 s a day); a real-time clock chip keeps the time while the power is off: read
  it at start-up, `Clock.Start(Ds1307.Read())` (see [below](#real-time-clock-ds1307)), and again now and then.
- On the PC, Windows' clock (`GetSystemTimePreciseAsFileTime`, as .NET reads it), `Now` with the time zone's offset
  now (`GetTimeZoneInformation`); after `Clock.Start`, a software clock as on a chip, so the same program shows the
  same time on both.

An interrupt handler may read the clock (it does not wait). On a target without a clock, `chipsharp check` names each
place: `System.DateTime.get_Now() needs a clock, and the target 'tiny' has none: ...`.

**Measuring.** `Stopwatch.GetTimestamp()`, `Stopwatch.Frequency` (1,000,000 on a chip; the performance counter's on
a PC, 10 MHz), `Stopwatch.IsHighResolution`, `Stopwatch.GetElapsedTime(start)` and `GetElapsedTime(start, end)` (a
`TimeSpan`), `Environment.TickCount` and `TickCount64` (milliseconds since start-up; on a PC since Windows started, as
in .NET) need no heap; a `Stopwatch` object (`Stopwatch.StartNew()`, `Elapsed`, `ElapsedMilliseconds`, `Restart()`)
is a class, which needs one. Timing a pulse on a pin, such as an HC-SR04's echo:

```csharp
while (!Pin.Read(15)) { }                                 // the echo starts
long rise = Stopwatch.GetTimestamp();
while (Pin.Read(15)) { }                                  // and ends
double centimetres = Stopwatch.GetElapsedTime(rise).TotalMicroseconds / 58;
```

## Hardware

Two libraries, as .NET IoT has System.Device.Gpio and Iot.Device.Bindings: **`ChipSharp.Hardware`** is what the chip
has (pins, timing, the clock, registers, interrupts, serial ports, analog inputs, PWM, the I2C and SPI buses), which
the chip's runtime does; **`ChipSharp.Components`** is the parts you connect to it (a character LCD, a 7-segment
display, a real-time clock, I2C sensors, shift registers, an ADC, I/O expanders, an EEPROM, a servo board, an OLED,
LED matrices, a 4-digit display, colour TFTs, an SD card and its FAT file system, a button, a rotary encoder, a relay,
a buzzer, a servo, a DC motor, two kinds of stepper driver, a GPS receiver, an RFID reader, a 2.4 GHz radio, a Wi-Fi modem, an ultrasonic distance
sensor, DHT temperature and humidity sensors, a 1-Wire bus and its DS18B20 thermometers, a load-cell amplifier, an
IR remote's receiver and a keypad, below),
drivers in plain C# over `ChipSharp.Hardware`, which ChipSharp compiles with the program like any class library it
references (only what the program calls). A program references either or both.

`ChipSharp.Hardware` is what a program references to use the chip: `Pin`, `Timing`, `Registers` and `[Interrupt]`
(above), `Clock` (see [Date and time](#date-and-time)), `Interrupts` and the open-drain pins and pulses (see
[below](#interrupts-off-open-drain-lines-and-pulses)), and the serial ports, analog inputs, PWM outputs and buses below. Every method is static and takes numbers and
spans, so nothing allocates and a chip without a heap has them all; those that do not wait can be called from an
interrupt handler. Each is set up before it is used, as a pin is with `Pin.Output`: `Uart.Open`, `Adc.Input`,
`Pwm.Output`, a bus's `Open`. A port, pin, clock or mode the chip does not have is a mistake in the program:
`chipsharp check -t <target>` names it where the value is a constant (the target file's `"pinFunctions"`, `"i2c"` and
`"spi"` list the pins and clocks), and on the chip the program stops with a message that says what is wrong
(`GPIO 6 is not an SDA pin of I2C0: its SDA pins are GPIO 0, 4, 8, 12, 16, 20, 24 and 28.`):

```
GPIO 6 cannot be UART1's TX on the target 'pico': 1 place in the top-level statements (IL_0009). UART1's TX can be GPIO 4, 8, 20 or 24.
```

A target without the capability (`"uart"`, `"adc"`, `"pwm"`, `"consoleInput"`, `"i2c"`, `"spi"`; the PC has none of
them) refuses the class altogether: `ChipSharp.Hardware.Adc needs analog inputs (an ADC), and the target 'host' has
none`.

### Pins

`Pin.Output(pin)` drives the pin (`Write`, `Toggle`), `Pin.Read(pin)` reads it. An output starts at the level last
written to the pin, low from start-up, so a `Write` before `Output` sets the level it starts at, and calling `Output`
again on an output keeps its level:

```csharp
Pin.Write(7, true);         // an active-low relay's input: off (high) before the pin drives at all,
Pin.Output(7);              // so it never twitches on at start-up
```

On the Uno, the Nano and the CH32V003 the level written is also an input's pull, so a pin with its pull-up on
(`Pull.Up`, `Pin.Release`) becomes an output driving high, as Arduino's `pinMode` has it: `Pin.Low` (or a `Write`
low first) pulls it low. On the PFS154 a write to another pin of the same port sets a non-output pin's level to the one
it reads, so write the pin just before `Output` there.

`Pin.Input` takes a pull, the chip's own resistor, the same on every chip:

```csharp
Pin.Input(15);              // no pull: the pin floats until something drives it, the same on every chip
Pin.Input(15, Pull.Up);     // pull-up: reads high until something (a button to GND) pulls it low; every chip has one
Pin.Input(15, Pull.Down);   // pull-down: reads low until a button to the supply pulls it high; only some chips have one
```

`Pull.None` is the one-argument form. The pull-downs are the Raspberry Pi Pico's, the ESP32-C5's, the ESP32's (but on
GPIO 34-39, inputs with no pull at all), the ESP32-S3's and the CH32V003's; the ATmega328P, the PFS154 and the
STM8S103F3 have pull-ups only, and `chipsharp check` refuses a constant `Pull.Down` for them (the capability
`"pullDown"`: `Pin.Input(pin, Pull.Down) needs a pull-down, and the target 'uno' has none`). A program that never asks
for a pull links no code for one. The pins a program may use are the board file's `"pinFunctions"`: on the
ESP32-DevKitC GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39, on the ESP32-S3-DevKitC-1 GPIO 0-18, 21, 38-42 and 45-48
(see [ESP32 and ESP32-S3](#esp32-and-esp32-s3-xtensa)), on the Uno and the Nano 0 to 19, D0 to A5 (the Nano's A6 and
A7, 20 and 21, are analog inputs only: see [Arduino Nano](#arduino-nano)).


### Interrupts off, open-drain lines and pulses

Some parts answer in slots of a few microseconds: a 1-Wire bus (a DS18B20) samples a bit within 15 µs of the fall
that starts it, a DHT sensor's bits differ by 40 µs, an HC-SR04's echo is a pulse to time. Three things in
`ChipSharp.Hardware` are for them, each a few instructions in the chip's runtime:

```csharp
int state = Interrupts.Off();              // every interrupt held back: no handler can stretch the slot
Pin.Low(4);                                // a 1-Wire read slot: the line pulled low,
Pin.Release(4);                            // let go (the bus's 4.7 kOhm pulls it up unless the device holds it low),
bool bit = Pin.Read(4);                    // and sampled
Interrupts.Restore(state);                 // back as they were

int echo = Pin.PulseIn(15, true, 30_000);  // an HC-SR04's echo: microseconds high, 0 after 30 ms with none
```

| Call | What it does |
|---|---|
| `Interrupts.Off()` | Turns every interrupt of the chip off and returns how they were: a number to give `Restore` as it is |
| `Interrupts.Restore(state)` | Puts them back as `state` says: on only when they were on, so an `Off` inside another, or in a handler, leaves them off |
| `Pin.Low(pin)` | The pin drives low: `Pin.Output` then `Pin.Write(pin, false)`, never high on the way, in a few instructions |
| `Pin.Release(pin)` | The pin lets go: `Pin.Input(pin, Pull.Up)`, in a few instructions; the line's own resistor does the work (the chip's pull-up is weak) |
| `Pin.PulseIn(pin, high, timeoutMicroseconds)` | Arduino's `pulseIn`: waits for a pulse at that level to start (first for one already going on to end), times it until the pin leaves the level, and returns its microseconds; 0 when the timeout, counted from the call, passes first (or is 0 or less) |

While interrupts are off no `[Interrupt]` method runs, nor the runtime's own handlers: an event that comes meanwhile
runs once they are back, several of one event as one. The delays, the clock and the console's output go on working
(each polls its timer or its port while interrupts are off; the RP2040's delays stop sleeping then), not what waits for
an interrupt (`Console.Read`); a handler may call `Off` and `Restore` too. Keep them off for microseconds, a
millisecond at most: a serial port loses the bytes past its hardware FIFO (one every 87 µs at 115200 baud), the timer
event comes late, and on the Uno the clock counts one missed round of Timer1 (32.768 ms) at most, on the STM8S103 one
of TIM1 (65.536 ms). `Pin.PulseIn` waits, so a
handler cannot call it (`chipsharp check`: `an interrupt handler cannot time a pulse (Pin.PulseIn)`); it runs with
interrupts on unless the program turns them off around it, and a handler that runs during the pulse makes it longer.
The pins are the board's, as `Pin`'s: `check` holds a constant pin to the target's `"pinFunctions.pin"`, and the
runtime ignores a number no pin has.

How each chip does them (a program that never calls one links none of it: each is a function in a section of its own,
or, on the STM8S103 and the PFS154, whose linker takes a module whole, a module or a file of its own):

| Chip | `Interrupts.Off` / `Restore` | `Pin.Low` / `Release` | `Pin.PulseIn` |
|---|---|---|---|
| RP2040 (Pico) | PRIMASK (`cpsid i`), and back | SIO's latch and output enable; the pad written whole, with the pull-up | SIO's input and the timer's microseconds, read each turn |
| ATmega328P (Uno, Nano) | SREG's I bit (`cli`), and back | PORTx and DDRx, the pin's port and bit from a table in flash (so is `Pin.Read`'s now) | PINx and Timer1's count, read each turn |
| CH32V003 | mstatus.MIE, and back | as `Pin.Output`; `Release` a floating input first, then OUTDR high and the pull | INDR and SysTick's count, read each turn |
| ESP32-C5, ESP32-S3 | the chip's mstatus.MIE or PS.INTLEVEL 3 (the Espressif layer's own pair), and back | the GPIO block's latch and enable, the IO MUX with the pull-up | GPIO_IN read 16 times between looks at SYSTIMER, which is read again at each edge |
| ESP32 | PS.INTLEVEL 3, and back | as `Pin.Output`; `Release` with the IO MUX's or RTCIO's pull-up | GPIO_IN read 16 times between looks at TIMG0's timer 0, read again at each edge |
| STM8S103F3 | CC's I1:I0 (`sim`), and back | ODR, DDR and CR1, the pin's mask from a table (so is `Pin.Read`'s now) | IDR and TIM1's count, read each turn |
| PFS154 | `disgint`, and the runtime's byte that keeps its other functions from turning them back on; `engint` when they were on | `Low` is `Pin.Output`; `Release` PAC/PBC then PAPH/PBPH | none: `check` refuses it (`"pulseIn": false`) |
| PC (host) | nothing to do: a PC program has no interrupts of its own (`Off` returns 0) | none: the PC has no pins (as for `Pin`'s other calls, the build stops at the link) | none: `check` refuses it |

`Pin.PulseIn` is refused where the runtime does not time pulses, the target file's `"pulseIn"` (true on every chip
but the PFS154): `Pin.PulseIn needs the runtime's timing of a pulse, and the target 'pfs154-bare' has none`. The
PFS154's runtime is PDK14 assembly at the board's 2 MHz, half a microsecond an instruction, where a loop of the pin,
T16 and a 32-bit count would take microseconds a turn; there, time a pulse in C# with `Pin.Read` and
`Stopwatch.GetTimestamp()`.

The calls exist for the 8-bit chips first: there `Pin.Output` and `Pin.Input` work out the pin's port and bit with
shifts (a loop on those chips) and change each register apart, which a 1-Wire slot cannot afford.

**Timing, measured in the simulators** (`TimingSimulatorTests`, `UnoTimingTests`, `Esp32c5TimingTests`,
`Ch32v003TimingTests`, `XtensaTimingTests`, `Stm8sTimingTests`, with nothing but each simulator's own pin log and
`--input`): a 1-Wire read slot of the three calls back to back with interrupts off (`Off`, `Low`, `Release`, `Read`,
`Restore`), its low from the pin log and its read's time from 64 slots, each with the line driven low half a
microsecond later after its fall than the one before (a read that still sees the line high came first); `Pin.PulseIn`
timing pulses of known lengths driven on the pin; and 100 pairs of `Off` and `Restore` between two edges of a pin.
rp2040js and avr8js print their pin log to the microsecond (so a time there is known to half of one); chipsim's lines
are taken at its 62.5 ns ticks.

| Chip (simulator) | Slot's low (fall to release) | Read after the fall | `Pin.PulseIn` of 10, 50, 100, 1000 and 5800 µs high, 80 µs low | An `Off` and `Restore` pair |
|---|---|---|---|---|
| Pico (rp2040js) | under 1 µs | under 1 µs | 11, 50, 101, 1001, 5801; 80 | 0.17 µs |
| Uno (avr8js) | 2 to 3 µs | 5 to 6.5 µs | 9, 49, 100, 998, 5801; 80 | 1.7 µs |
| CH32V003 (chipsim) | 1.3 µs | 2 to 2.5 µs | 10, 49, 100, 1000, 5799; 80 | 0.54 µs |
| ESP32-C5 (chipsim) | 0.31 µs | 1 to 1.5 µs | 9, 49, 100, 999, 5799; 80 | 0.35 µs |
| ESP32 (chipsim) | 0.88 µs | 2.4 to 3 µs | 10, 49, 100, 1000, 5800; 78 | 0.58 µs |
| ESP32-S3 (chipsim) | 0.7 µs | 1.9 to 2.5 µs | 10, 50, 100, 999, 5800; 79 | 0.58 µs |
| STM8S103 (chipsim) | 5.25 µs | 8.8 to 9.7 µs | 7, 47, 99, 1001, 5801; 82 | 3.3 µs |

So the three calls read a slot well within the DS18B20's 15 µs on every chip, the Uno's under the 12 µs aimed at and the
STM8S103's too; but on the fast chips their low is shorter than the 1 µs a device needs, so a driver stretches it there
(`OneWire` does, with counted `Pin.Read` calls: its own slots are in [1-Wire bus](#1-wire-bus)). `Pin.PulseIn` comes
within a microsecond of a pulse on the Pico and the 32-bit chips, within 2 on the Uno and 3 on the STM8S103 (a turn of
its loop there), says 0 when no pulse starts within its timeout, and waits out a pulse already going on at the call.
With interrupts off for 500 µs, a timer event (`Timing.AfterMicroseconds`) and a pin event due meanwhile ran their
handlers once each, only after `Restore`: 1 to 2 µs after it on the Pico, 2 to 13 µs on the 32-bit chips, 16 to 39 µs on
the Uno, 18 to 43 µs on the STM8S103. The PFS154's calls are not measured (it times no pulses), nor any chip on a board,
where flash caches and wait states the simulators do not model can make them slower; rp2040js also fires a timer's alarm
up to a microsecond early, so the Pico's delays there are that much short.

What the calls take of each chip, over a program's other `Pin` calls (bytes of flash, and in parentheses of RAM where
they add any; the `*DriverSizeTests` hold each within about a tenth more):

| Calls | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Interrupts.Off` and `Restore` | 28 | 46 | 36 | 40 | 56 | 60 (4) | 74 |
| `Pin.Low` and `Pin.Release` | 104 | 156 | 208 | 136 | 468 | 292 (12) | 183 |
| `Pin.PulseIn` | 300 | 512 | 304 | 536 | 616 | 784 | 330 |

### Serial ports (UART)

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600);    // UART1 on GPIO 4 and 5, 8N1
Uart.Write(1, "hello\r\n"u8);
Span<byte> buffer = stackalloc byte[32];
var count = Uart.Read(1, buffer);           // the bytes that have arrived, at most 32; 0 when none
var next = Uart.ReadByte(1);                // the next byte, or -1 when none has arrived
```

| Method | What it does |
|---|---|
| `Uart.Open(port, tx, rx, baud)` | Sets up UART0 or UART1. On the Pico UART0's TX is GPIO 0, 12, 16 or 28 and its RX GPIO 1, 13, 17 or 29; UART1's TX is GPIO 4, 8, 20 or 24 and its RX 5, 9, 21 or 25; 120 to 7,812,500 baud. The CH32V003's one port 0 is USART1 on PD5 (29) and PD6 (30), 733 to 3,000,000 baud, the ESP32-C5's UART0 on GPIO 11 and 12, 100 to 3,000,000 baud; the ESP32's UART0 on GPIO 1 and 3 and its UART1 and UART2 on any pins, 39 to 5,000,000 baud (see [The ESP32's peripherals](#the-esp32s-peripherals)); the ESP32-S3's UART0 on GPIO 43 and 44 (shared with the console) and its UART1 and UART2 on any of the board's pins, 100 to 2,500,000 baud (see [The ESP32-S3's peripherals](#the-esp32-s3s-peripherals)); `chipsharp check` refuses a constant speed outside them |
| `Uart.Write(port, ReadOnlySpan<byte>)`, `Uart.WriteByte(port, byte)` | Sends, waiting while the 32-byte send FIFO is full |
| `Uart.Read(port, Span<byte>)`, `Uart.ReadByte(port)`, `Uart.Available(port)` | Take what has arrived; they never wait |
| `Uart.Watch(port)`, `Uart.Unwatch(port)` | Run the `[Interrupt(Event.Uart)]` method each time bytes arrive on the port |
| `Console.Read()`, `Console.ReadLine()` | The console's input: UART0, GPIO 1 at 115200 baud (or where `Uart.Open(0, ...)` put it) |

From `Open` on, the chip receives on its own: the UART's interrupt moves each byte into a buffer of 256 bytes per
port, so nothing is lost while the program is busy; once the buffer is full, the bytes that come after are dropped.
The runtime puts its receive handlers in a copy of the vector table in RAM, so a program that never opens a port has
neither them nor their buffers (one that does takes about 1 KB of RAM). `Console.ReadLine` waits for a line and returns
it without its end, which is `"\r"`, `"\n"` or `"\r\n"` as for .NET; `Console.Read` returns each char, `'\r'` and `'\n'`
too. The input is UTF-8, decoded as .NET decodes it (U+FFFD for a byte that is not part of a character). Nothing is
echoed: the other end shows what it sends itself (a terminal's local echo). A serial line has no end, so `ReadLine`
never returns `null` and `Read` never `-1`. `ReadLine` makes a string, so it needs a heap; on a chip without one, read
the line char by char with `Console.Read`. Both wait, so an interrupt handler cannot call them; it reads with
`Uart.Read`:

```csharp
Uart.Open(1, 4, 5, 9600);
Uart.Watch(1);

partial class Program
{
    static volatile int received;

    [Interrupt(Event.Uart)]
    static void Received()
    {
        while (Uart.ReadByte(1) >= 0)
        {
            received++;
        }
    }
}
```

### Analog inputs (ADC)

```csharp
Adc.Input(26);                      // GPIO 26, the Pico's ADC0
var reading = Adc.Read(26);         // 0 (0 V) to 4095 (3.3 V)
var volts = Adc.Volts(26);          // reading * 3.3 / 4096
var celsius = Adc.Temperature();    // the chip's own sensor: 27 - (volts - 0.706) / 0.001721
```

The Pico's analog inputs are GPIO 26, 27 and 28, and 29, which measures a third of VSYS. A reading takes 2
microseconds, with interrupts off; the temperature sensor needs no `Input` and is not calibrated (a few degrees off).
The CH32V003's are A0-A7 (PA2, PA1, PC4, PD2, PD3, PD5, PD6, PD4), 10 bits against VDD (3.3 V), and it has no
temperature sensor: `chipsharp check` refuses `Adc.Temperature` there (see [CH32V003](#ch32v003)).
The ESP32's are ADC1's GPIO 32-39 and ADC2's 0, 2, 4, 12-15 and 25-27, 12 bits at 12 dB (about 3.3 V), and it has no
documented temperature sensor: `chipsharp check` refuses `Adc.Temperature` there too (see [The ESP32's
peripherals](#the-esp32s-peripherals)). The ESP32-S3's are ADC1's GPIO 1-10 and ADC2's 11-20 (the DevKitC-1 leaves 1-18),
12 bits at 12 dB (3.1 V is 4095), and `Adc.Temperature` reads its sensor (see [The ESP32-S3's
peripherals](#the-esp32-s3s-peripherals)).
The Uno's are A0 to A5 (pins 14 to 19), read in its 10 bits: `Adc.Read(14)` is 0 to 1023 (5 V), `Adc.Volts` reading *
5 / 1024, so the volts are the same on both chips and the readings each chip's own (see [Arduino Uno](#the-chips-timers-clock-and-buses)).
The Nano's are A0 to A7 (pins 14 to 21), read as the Uno's: A6 and A7, which its TQFP has and the Uno's DIP has not,
are analog inputs and nothing else (see [Arduino Nano](#arduino-nano), and `examples/nano-analog`).

### PWM outputs

```csharp
Pwm.Output(15, 1000);               // GPIO 15 at 1 kHz, low
Pwm.Duty(15, 0.25);                 // high a quarter of each period, as .NET IoT's PwmChannel.DutyCycle (0 to 1)
Pwm.Output(16, 50);                 // a servo's 50 Hz
Pwm.PulseMicroseconds(16, 1500);    // high 1.5 ms each period: the servo's middle (1 ms and 2 ms: its ends)
Pwm.Stop(15);                       // the pin no longer driven
```

Every GPIO of the Pico can be a PWM output, from 8 Hz to 62.5 MHz, with the duty cycle in up to 65,535 steps (fewer
above 1.9 kHz) and changing at the end of a period. Its 8 slices have two outputs each, which share the slice's
frequency: GPIO 2n and 2n + 1 are slice n's (GPIO 0 and 1 slice 0, ..., GPIO 14 and 15 slice 7), and from GPIO 16 on the
slices come round again, so GPIO n and n + 16 are the very same output. A second frequency on a slice whose other
output is in use, or a pin whose twin is a PWM output already, stops the program saying so:

```
Unhandled exception. System.InvalidOperationException: GPIO 17 shares PWM slice 0 with GPIO 0, which runs at 1000 Hz, and a slice runs at one frequency. Give both the same frequency, stop GPIO 0 first, or use a pin of another slice.
```

The Uno's PWM pins, and the Nano's, are D3, D5, D6 and D11, on two 8-bit timers at a few frequencies (the nearest is
taken), and D9, whose edges Timer1's compare times to the half microsecond, the servo's pin: the same code runs there
with `Pwm.Output(9, 50)` (see [Arduino Uno](#the-chips-timers-clock-and-buses)). Its timers are shared as the Pico's
slices: `Pin 6 shares Timer0 with pin 5, which runs at 1000 Hz, ...`. The CH32V003's are TIM1's channels on PD2, PA1, PC3 and PC4 and TIM2's on PD4,
PD3 and PC0, one frequency a timer, 1 Hz to 24 MHz; `chipsharp check` refuses two constant frequencies on one timer
(see [CH32V003](#ch32v003)). The ESP32's are any 16 pins that can drive, on the LEDC's 8 timers: 8 frequencies at
once, 1 Hz to 1 MHz (see [The ESP32's peripherals](#the-esp32s-peripherals)). The ESP32-S3's are any 8 of the board's
pins, on the LEDC's 4 timers: 4 frequencies at once, 5 Hz to 1 MHz (see [The ESP32-S3's
peripherals](#the-esp32-s3s-peripherals)).

### I2C

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);    // bus 0 (I2C0) on GPIO 4 and 5, 400 kHz
Span<byte> register = stackalloc byte[1];
Span<byte> id = stackalloc byte[1];
register[0] = 0x75;                                  // the MPU-6050's WHO_AM_I
if (I2c.WriteRead(0, 0x68, register, id)) Console.WriteLine($"0x{id[0]:X2}");   // 0x68
```

| Method | What it does |
|---|---|
| `I2c.Open(bus, sda, scl, frequency)` | Sets the bus up on its pins, with the chip's pull-ups on, its clock from 2 kHz to 1 MHz (100 kHz standard mode, 400 kHz fast mode, 1 MHz fast mode plus). The Pico's bus 0 (I2C0) has SDA on GPIO 0, 4, 8, ..., 28 and SCL on the pin after each; bus 1 (I2C1) SDA on GPIO 2, 6, 10, ..., 26 and SCL on the pin after. The Uno's one bus 0, and the Nano's, has SDA on A4 (18) and SCL on A5 (19), 490 Hz to 400 kHz; the CH32V003's SDA on PC1 (17) and SCL on PC2 (18), 5861 Hz to 400 kHz, with no pull-ups of the chip's (the bus needs its resistors); the ESP32's two buses on any two pins that can drive, 1221 Hz to 1 MHz; the ESP32-S3's two buses (I2C0, I2C1) on any two of the board's pins, 200 Hz to 1 MHz |
| `I2c.Write(bus, address, data)` | Sends the bytes of a `ReadOnlySpan<byte>` to the device at a 7-bit address (0 to 127) |
| `I2c.Read(bus, address, data)` | Fills a `Span<byte>` from the device |
| `I2c.WriteRead(bus, address, write, read)` | Both in one transfer, a repeated start between and no stop: how a device's register is read (its number, then its value) |
| `I2c.Probe(bus, address)` | Whether a device answers at the address (it reads one byte) |
| `I2c.Scan(bus, addresses)` | Probes 0x08 to 0x77 and puts each address that answers into the span; returns how many |

Write, Read and WriteRead say whether it worked: `true` when the device answered its address and took every byte,
`false` when nothing answered, when the device refused a byte, or when the bus did not move for a byte's time limit (1 ms
and 50 clock periods), as when a device holds the clock low: a missing or stuck device never hangs the program.

### SPI

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);   // bus 0 (SPI0), 1 MHz, mode 0
Pin.Output(17);                      // the device's chip select, a pin of the program's: high when idle
Pin.Write(17, true);
Pin.Write(17, false);                // select the device, then send a command and read the answer at once
Spi.Transfer(0, command, answer);    // command and answer: spans as long as each other
Pin.Write(17, true);
```

| Method | What it does |
|---|---|
| `Spi.Open(bus, sck, tx, rx, frequency, mode)` | Sets the bus up as its controller: 8 bits, most significant first, the clock the nearest the chip makes at or below `frequency` (2 kHz to 62.5 MHz), SPI `mode` 0 to 3; -1 for no `rx` (a device that only listens) or no `tx`. The Pico's bus 0 (SPI0) has SCK on GPIO 2, 6, 18 or 22, TX on 3, 7, 19 or 23, RX on 0, 4, 16 or 20; bus 1 (SPI1) SCK on 10, 14 or 26, TX on 11, 15 or 27, RX on 8, 12, 24 or 28. The Uno's one bus 0, and the Nano's, has SCK on D13, TX on D11, RX on D12, 125 kHz to 8 MHz (16 MHz / 2 to 128); the CH32V003's SCK on PC5 (21), TX on PC6 (22), RX on PC7 (23), 187.5 kHz to 24 MHz (48 MHz / 2 to 256); the ESP32's bus 0 (SPI2) and bus 1 (SPI3) to 40 MHz on their own pins (SPI2: SCK 14, TX 13, RX 12; SPI3: 18, 23, 19), to 13.3 MHz on any others (20 MHz with no `rx`); the ESP32-S3's bus 0 (GP-SPI2) and bus 1 (GP-SPI3) on any of the board's pins, 39063 Hz to 20 MHz (the crystal over 1024 to over 2) |
| `Spi.Write(bus, data)` | Sends the bytes, and drops what comes back |
| `Spi.Read(bus, data)` | Fills the span with what the device sends, sending zeros |
| `Spi.Transfer(bus, write, read)` | Both at once, a byte back for each byte sent (the two spans may be one) |

SPI has no answer to wait for, so these return nothing. Chip select is a `Pin` the program drives, so one bus serves
several devices: low before the transfer, high after it; the methods return once the last bit has left. A 74HC595
shift register takes its latch the same way (`examples/pico-spi-shift-register`).

### Wi-Fi

```csharp
if (Wifi.Connect("MyNetwork", "password"))   // joins, and waits for an address: at most 30 seconds
{
    Console.WriteLine(Wifi.Address);          // 192.168.1.42
}
```

| Member | What it does |
|---|---|
| `Wifi.Connect(network, password, timeoutMilliseconds = 30_000)` | Joins the network (`""` for an open one's password) and waits until it has an address from it, at most the timeout: `true` then; `false` when the time ran out first (no such network in reach, a wrong password, no address given), and then it is not connected and does not go on trying. A name of more than 32 bytes of UTF-8, a password of more than 64, null, or a timeout of 0 or less stops the program with an `ArgumentException`'s message |
| `Wifi.IsConnected` | `true` from a `Connect` that returned `true` until `Disconnect`, or until the connection is lost (it is not joined again on its own) |
| `Wifi.Address` | The address the network gave, an `IpAddress`; `0.0.0.0` (`IpAddress.None`) while not connected |
| `Wifi.Disconnect()` | Leaves the network |

Connect and address only: nothing sends or receives data over Wi-Fi yet. `IpAddress` is a struct of 4 bytes
(`new IpAddress(192, 168, 1, 42)`, whose `Value` is `0xC0A8012A`): `Console.WriteLine(address)` and `$"{address}"`
print its dotted form with no heap, `ToString()` makes it a string, `TryFormat` writes it into a span (an LCD's line).
A program that never uses `Wifi` links none of it.

**Where it runs: the PC only, today** (`"wifi": true` in `host.json`). There `Wifi` is the PC's own network
connection, so a program that uses it runs and is tested on the PC. `Connect` joins nothing and ignores the name and
password (it checks them as a chip would): it is `true` as soon as the PC has a working connection, a network adapter
that is up with an IPv4 address and a default gateway, looked for every quarter of a second until the timeout.
`Address` is the PC's primary IPv4 address, that of such an adapter with the lowest metric (the one Windows routes
through), from Windows' `GetAdaptersAddresses` (iphlpapi.dll, which only a program that uses `Wifi` imports).
`IsConnected` and `Address` look at the PC's connection again each time; `Disconnect` makes the program forget it and
leaves the PC's network as it is.

**Nothing joins a real Wi-Fi network from a chip yet.** Every chip's target file says `"wifi": false`, and
`chipsharp check` refuses `Wifi` there: `ChipSharp.Hardware.Wifi needs Wi-Fi, and the target 'uno' has none`. The
ESP32, the ESP32-S3, the ESP32-C5 and the Pico W have a radio (their files' `"wifi": { "radio": ... }`), which ChipSharp
does not drive yet, and check says so: `ChipSharp.Hardware.Wifi needs Wi-Fi, and the target 'esp32-devkitc' has a radio
(the chip's own 2.4 GHz radio, 802.11 b/g/n), but its radio is not supported yet`. Planned, behind the same four members:
the ESP32, the ESP32-S3 and the ESP32-C5 through ESP-IDF's Wi-Fi driver, the Pico W through the CYW43 driver of the
Pico SDK (its CYW43439 sits beside the RP2040, on SPI). Today a chip joins Wi-Fi through an ESP-AT module on a serial
port instead: [`EspAt`](#wi-fi-modem-esp-at) in `ChipSharp.Components` has the same `Connect`, `IsConnected`, `Address`
and `Disconnect`, so a program moves between a chip's own radio and the module with `using Wifi =
ChipSharp.Components.EspAt;`, the rest of it as it is.

### LCD

A character LCD, an HD44780 (a 16x2 "1602", a 20x4 "2004") behind a PCF8574 I2C backpack, usually at address 0x27
(0x3F for a PCF8574A), as Wokwi's `wokwi-lcd1602` with `"pins": "i2c"` is too: `Lcd` in `ChipSharp.Components`
(`using ChipSharp.Components;`, and a reference to `src/ChipSharp.Components`, as `examples/pico-i2c-lcd1602` has):

```csharp
I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);   // the backpack's bus first
if (Lcd.Open(1, 0x27, columns: 16, rows: 2))         // false when nothing answers at 0x27
{
    Lcd.Line(0, "Hello, ChipSharp");                 // the whole row: what was there after the text goes
    Lcd.Write(0, 1, "count");                        // from column 0 of row 1 on; the rest of the row stays
    Lcd.Write(6, 1, 42);                             // a number, digit by digit: no string made
}
```

| Method | What it does |
|---|---|
| `Lcd.Open(bus, address, columns, rows)` | Waits for the display to power up (40 ms), sets it up in 4-bit mode as the HD44780's datasheet does, clears it, turns it and the backlight on (no cursor). `true` when the backpack answered; `false` at once when nothing answers or the size is not one an HD44780 has (1 to 4 rows, at most 40 columns, 20 on more than two rows) |
| `Lcd.Clear()` | Every character a space (it waits the 2 ms that takes) |
| `Lcd.Write(column, row, text)` | Writes a string, a `ReadOnlySpan<char>`, a `char` or an `int` from the column on, columns and rows counting from 0 at the top left |
| `Lcd.Line(row, text)` | Writes a string or a span as the whole row: from column 0, then spaces to its end, so nothing of what was there is left (a status line) |
| `Lcd.Backlight(on)` | The backlight on or off; the text stays |

Text that does not fit is cut off at the end of its row (it never runs on into another row), and a row or column
outside the display shows nothing of it. The display shows ASCII from `' '` to `'~'` as its ROM (A00, the usual one)
has it, but for `'\'` as `¥` and `'~'` as `→`; any other char (`é`, `°`, a line end) shows as `?`. The driver is
plain C# over `I2c.Write` and `Timing` (`src/ChipSharp.Components/Lcd.cs`): the backpack's outputs are P0 RS, P1 RW,
P2 E, P3 the backlight, P4 to P7 D4 to D7 (the common modules' and Wokwi's layout), each character is one transfer of
five bytes followed by the HD44780's 50 us, so any bus clock works (a row of 16 takes about 10 ms at 100 kHz, 3 ms at
400 kHz). Nothing allocates and nothing stops the program: before `Open` (or after one that said `false`) the other
methods do nothing; on a target without I2C, `chipsharp check` names its `I2c` calls. It costs about 1.6 KB of flash
and 20 bytes of RAM, and nothing in a program that does not call it; `Open` and `Clear` wait, so an interrupt handler
cannot call them. A real 1602 is a 5 V part: on VBUS its text has more contrast, but the backpack's pull-ups then take SDA and SCL
to 5 V, more than the RP2040's pins stand (take them off, or use a 3.3 V display); `examples/pico-i2c-lcd1602` runs it
on 3V3. The Uno and the Nano are 5 V boards: there it wires straight to 5V, A4 and A5.

### 7-segment display

A 7-segment display with a pin for each segment (A to G, and the decimal point, DP, when it has a pin of its own),
common cathode or common anode: `SevenSegment` in `ChipSharp.Components`, a struct, so a program has as many as it has
displays, with no heap (`examples/pico-seven-segment`):

```csharp
var count = new SevenSegment(firstPin: 2);           // A to G on GPIO 2 to 8, common cathode: the pins outputs, blank
var other = new SevenSegment(a: 10, b: 11, c: 12, d: 13, e: 14, f: 15, g: 16, dp: 17, commonAnode: true);
count.Show(7);                                       // a digit, 0 to 9
other.Show('F');                                     // '0' to '9', A b C d E F, '-', '_', ' '
other.Point(true);                                   // the decimal point
byte bits = SevenSegment.Pattern(7);                 // 0x07, A, B and C: e.g. for a 74HC595 over SPI
```

| Member | What it does |
|---|---|
| `new SevenSegment(firstPin, commonAnode = false)` | A display with A to G on `firstPin` to `firstPin + 6` and no DP: makes those pins outputs and the display blank |
| `new SevenSegment(a, b, c, d, e, f, g, dp = -1, commonAnode = false)` | The same on any pins, with DP on `dp` (-1: none) |
| `Show(digit)`, `Show(character)` | A digit, 0 to 9, or a char: `'0'` to `'9'`, `'A'` to `'F'` (as A b C d E F; `'a'` to `'f'` too), `'-'`, `'_'`, `' '`; on A to G, DP stays as it is |
| `Write(segments)` | Lights the segments whose bits are set, bit 0 for A to bit 6 for G and bit 7 for DP (`0b0111111`, 0x3F, is a 0), the others off |
| `Point(on)` | The decimal point on or off; nothing without a DP |
| `Blank()` | Every segment off, DP too |
| `SevenSegment.Pattern(digit)`, `Pattern(character)` | The bits alone: 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F for 0 to 9, the byte a 74HC595 takes when its Q0 to Q7 drive A to DP |

A digit outside 0 to 9, or a char it has no shape for, shows as `-`: as with the LCD's `?`, nothing stops the program.
A common-anode display (its COM on 3V3) lights a segment whose pin is low, and the struct turns the levels round. A
display made with `default` rather than `new` has no pins and drives nothing, nor does a pin number outside 0 to 254.
The driver is plain C# over `Pin.Output` and `Pin.Write` (`src/ChipSharp.Components/SevenSegment.cs`), a struct of 9
bytes; the shapes are a table of 16 bytes in flash. Nothing waits, so an interrupt handler can call it. It costs about
150 bytes of flash with its table where a program only shows digits (the example), about 420 with every method, and
nothing in a program that does not use it. A real display needs a resistor for each segment (220 ohm on 3.3 V);
Wokwi's needs none.

### Real-time clock (DS1307)

A DS1307, a clock chip at I2C address 0x68 with a battery of its own (a CR2032 on the common modules), so the date and
time it keeps go on while the board has no power: `Ds1307` in `ChipSharp.Components`. Read it once at start-up and give
the time to the chip's clock (see [Date and time](#date-and-time)), which keeps it from then on
(`examples/pico-clock`):

```csharp
I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
if (Ds1307.Open(1) && Ds1307.Running)               // it answers at 0x68, and its clock runs
{
    Clock.Start(Ds1307.Read());                       // DateTime.Now counts from its time
}
else
{
    Ds1307.Write(new DateTime(2026, 11, 27, 18, 0, 0));   // set it, and start it
}
```

| Member | What it does |
|---|---|
| `Ds1307.Open(bus, address = 0x68)` | Chooses the clock on a bus `I2c.Open` has set up: `true` when it answers |
| `Ds1307.Read()` | The date and time it keeps, to the second, Kind Unspecified: its seven registers (BCD, 24- or 12-hour form) in one transfer, which the DS1307 copies when the transfer starts, so a read never mixes two seconds |
| `Ds1307.Write(time)` | Sets it (24-hour form; the years it keeps are 2000 to 2099) and starts it: `true` when it took the bytes |
| `Ds1307.Running` | Whether its clock runs: a new DS1307, or one whose battery ran out, is halted at 1 January 2000 |

Nothing allocates and nothing stops the program: before `Open` (or after one that said `false`), or when it does not
answer, `Read` gives `default(DateTime)` (1 January 0001), as it does for registers that hold no date, and `Write`
`false`. The driver is plain C# over `I2c.WriteRead` and `I2c.Write` (`src/ChipSharp.Components/Ds1307.cs`), with
the DS3231's date arithmetic (no `DateTime` checks of a date or their messages): `Open`, `Read` and `Running` add 1,648
bytes of flash on the Uno and 616 on the Pico, every member 2,484 and 1,632 (as [measured](#what-the-parts-take-of-the-flash)
for the parts), and 8 bytes of RAM; a transfer takes about 1 ms at 100 kHz. A real
DS1307 is a 5 V part: it keeps time from its supply only at 4.5 V or more (VBUS), and its module's pull-ups then take
SDA and SCL to 5 V: take them off, use a level shifter, or a DS3231, which runs on 3.3 V and has the same registers.
On the 5 V Uno and Nano it wires straight on (`examples/uno-lcd-clock`, `examples/nano-lcd-clock`).

### I2C sensors

Seven sensors in `ChipSharp.Components`, each a struct: make one with its bus (and its address, where the part has a
choice), `Open` it once, then each `Read` measures (or takes the latest measurement) and keeps the results, which its
properties give as integers in fixed point (hundredths of a degree, pascals, millivolts) and as `double`s worked out
only when read, so a program that reads only the integers needs no floating point. The bus is the program's:
`I2c.Open` it first.

```csharp
I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
var weather = new Bme280(bus: 1);                    // 0x76; nothing is sent yet
if (weather.Open() && weather.Read())                // false when nothing answers: nothing stops the program
{
    Console.WriteLine($"{weather.CelsiusHundredths} {weather.Pascals}");   // 2508 100656
}
```

What they share: no heap, so several at once, on a chip without a heap too (two MPU-6050s at 0x68 and 0x69, four
ADS1115s); keep each in a local or a static field that is not `readonly` (`Open` and `Read` change it, and a copy of a
`readonly` field forgets what they read). `Open` and `Read` say `false` (an ADS1115's reading is `int.MinValue`) before
`Open`, when nothing answers, when a CRC is wrong or a measurement was skipped, and a failed `Read` leaves the results
as they were; no wait is without a bound. The waits are the datasheets' (an AHT20's measurement 80 ms, a BME280's
about 10 ms), so an interrupt handler cannot call the parts that wait. Each part's logic (its commands, CRCs and
decoding, the datasheets' formulas, the setup arithmetic) is public static methods that run on .NET too
(`Bme280.CompensatePressure`, `Crc8.Sensirion`, `Ina219.Calibration`, ...).

**How far they are proven:** their logic on .NET (`tests/ChipSharp.Tests/Components/SensorLogicTests.cs`), against
the datasheets' worked examples (the BMP280's 25.08 °C and 100656 Pa, the SHT3x's CRC, the BH1750's 28067 lx) and their
floating-point formulas, with the edges; built for each chip below (`SensorLibraryTests`, held to the sizes in the
table); and run end to end in the simulators on the models they have. `Bme280` reads the simulated BMP280 (the
datasheet's worked example: 25.08 °C and 100656 Pa by the 32-bit formulas, the same numbers on every chip) on the Pico,
the Uno, the ESP32-C5 and the ESP32, and `Mpu6050` the simulated MPU-6050 in two or three ranges on the Pico, the Uno
and the ESP32-C5, each with its bus log, transfer by transfer; the INA219's and the ADS1115's transfers run on the
simulated Pico against the BMP280 model as a plain register device (their 16-bit words as the datasheets have them; the
numbers read back are not a real one's); and every part says false at once on an empty bus and against a device that
holds the clock low. No simulator has an AHT20, an SHT31 or a BH1750 (nor a BME280's humidity): those have run only on
.NET and in builds, and a board will be their first real run. The parts are 3.3 V chips: on the Uno use a module with a
regulator and a level shifter; on the 3.3 V boards, a module whose pull-ups go to 5 V needs them to 3.3 V instead.

| Part | What it measures | Address |
|---|---|---|
| `Bme280` | Temperature and pressure (BMP280), and humidity (BME280) | 0x76, 0x77 |
| `Mpu6050` | Acceleration, rotation and its own temperature | 0x68, 0x69 |
| `Aht20` | Temperature and humidity | 0x38 |
| `Sht31` | Temperature and humidity (SHT30, SHT35 too) | 0x44, 0x45 |
| `Bh1750` | Light, in lux | 0x23, 0x5C |
| `Ina219` | A load's current and power, and its bus voltage | 0x40 to 0x4F |
| `Ads1115` | Four analog inputs, 16 bits (an ADS1015 too) | 0x48 to 0x4B |

What each adds to a program's flash, in bytes (IRAM on the ESP32 and the ESP32-S3, SRAM on the ESP32-C5), over the same
program's own calls of `I2c` and `Timing` with no part, for a program that opens it, reads once and uses every integer
it gives:

| Part | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| `Bme280` | 1248 | 3762 | 1632 | 1440 | 1696 | 1696 | not a goal |
| `Mpu6050` | 268 | 1234 | 484 | 364 | 356 | 356 | not a goal |
| `Aht20` | 496 | 1192 | 616 | 588 | 660 | 660 | not a goal |
| `Sht31` | 440 | 1062 | 532 | 508 | 572 | 572 | not a goal |
| `Bh1750` | 40 | 122 | 48 | 52 | 48 | 48 | 498 |
| `Ina219` | 288 | 834 | 400 | 352 | 456 | 456 | not a goal |
| `Ads1115` | 368 | 482 | 384 | 384 | 464 | 464 | not a goal |

None of them has RAM of its own: the structs live where the program keeps them (on the stack in these programs), and
only on the ESP32 does the CRC's 16-byte table of the AHT20 and the SHT31 sit in DRAM. The integers need no floating
point; reading the BME280's doubles (`Celsius`, `Hectopascals`, `Humidity`) adds the floating-point library: the part
and its doubles take 4472 bytes on the Pico, 16734 on the Uno, 6732 on the CH32V003, 6524 on the ESP32-C5 and about
6650 on the ESP32 and the ESP32-S3.

### BMP280 and BME280 (pressure, temperature, humidity)

Bosch's BMP280 (temperature and pressure) and BME280 (and humidity), at 0x76 (SDO to GND, the purple GY-BMP280
modules) or 0x77 (SDO high, Adafruit's): `Open` tells them apart by the chip id (0x58, 0x60: many boards sold as a
"BME280" carry a BMP280), resets the chip and reads its trimming; each `Read` is one forced measurement (x1
oversampling, about 9 ms, 12 ms on a BME280) read in one transfer and worked out by the datasheets' 32-bit integer code
on every chip: no 64-bit arithmetic, and C#'s 32-bit integers give the same numbers on an Uno as on a Pico.

```csharp
new Bme280(bus, address = 0x76); Open(); Read(); HasHumidity;
CelsiusHundredths (2508), Pascals (100656), HumidityHundredths (5499); Celsius, Hectopascals, Humidity (NaN on a BMP280)
```

### MPU-6050 (acceleration, rotation)

InvenSense's MPU-6050 (the GY-521 modules), at 0x68 (AD0 low) or 0x69 (AD0 high: beside a DS1307, at 0x68 too):
`Open` reads WHO_AM_I (any answer will do: clones answer 0x70, 0x71, 0x73 or 0x98, and `Id` keeps it), wakes the chip
on its gyroscope's PLL and sets both ranges in one transfer; each `Read` takes the 14 bytes of one sample in one.

```csharp
new Mpu6050(bus, address = 0x68); Open(accelG = 2, gyroDegrees = 250); Read(); Id; AccelRange; GyroRange;
AccelX..Z, GyroX..Z, Temperature (raw); MilliG(raw), MilliDegreesPerSecond(raw), CelsiusHundredths; G(raw), DegreesPerSecond(raw), Celsius
```

### AHT20 (temperature, humidity)

Aosong's AHT20, at 0x38, which it cannot change (also on the "AHT20 + BMP280" boards, whose BMP280 is at 0x77): `Open`
waits its 40 ms after power-up and initializes it when its status says it is not calibrated; each `Read` sends
0xAC 0x33 0x00, waits 80 ms and reads the seven bytes (again while it is busy, up to five times), their CRC checked.

```csharp
new Aht20(bus); Open(); Read();
CelsiusHundredths, HumidityHundredths; Celsius, Humidity
```

### SHT31 (temperature, humidity)

Sensirion's SHT31 (an SHT30 or SHT35 too), at 0x44 (ADDR low) or 0x45: `Open` resets it and reads its status, its CRC
checked; each `Read` is one measurement of high repeatability without clock stretching (0x24 0x00, 15 ms), six bytes,
a CRC for each pair; `Heater` turns its heater on or off.

```csharp
new Sht31(bus, address = 0x44); Open(); Read(); Heater(on);
CelsiusHundredths, HumidityHundredths; Celsius, Humidity
```

### BH1750 (light)

ROHM's BH1750 (the GY-302 modules), at 0x23 (ADDR low or not wired) or 0x5C: `Open` powers it on and starts it
measuring continuously at 1 lx, and waits the 180 ms of its first measurement; each `Read` takes the latest, in one
transfer and with no wait.

```csharp
new Bh1750(bus, address = 0x23); Open(); Read();
Lux (the count / 1.2, rounded: 0x8390 is 28067 lx, the datasheet's example), Count
```

### INA219 (current, power)

TI's INA219, at 0x40 (A0 and A1 to GND; up to 0x4F; 0x40 is a PCA9685's address too), with a shunt resistor in the
load's supply (100 mΩ on the common modules): `Open` writes the configuration (a 32 V bus, the smallest shunt range that
holds the largest current, 12-bit conversions, continuous: 0x399F for 100 mΩ and 3.2 A) and the calibration (4096 for
steps of 100 µA, as Adafruit's 32 V / 2 A setting); each `Read` writes the calibration again (a reset clears it) and
reads the bus and shunt voltages, the current and the power.

```csharp
new Ina219(bus, address = 0x40, shuntMilliohms = 100, maxMilliamps = 3200); Open(); Read();
BusMillivolts, ShuntMicrovolts, Milliamps, Milliwatts; Volts, Amps, Watts
```

### ADS1115 (analog inputs over I2C)

TI's ADS1115 (16 bits, four inputs; an ADS1015 reads the same numbers, in steps of 16), at 0x48 (ADDR to GND), 0x49
(VDD), 0x4A (SDA) or 0x4B (SCL): each reading is one single-shot conversion at 128 samples a second (about 10 ms), in
the range the constructor chose (±6.144, 4.096, 2.048, 1.024, 0.512 or 0.256 V; an input must still stay between GND
and VDD).

```csharp
new Ads1115(bus, address = 0x48, range = 4096); Open(); Range;
Read(channel) (8000 for 1 V at ±4.096 V), ReadDifferential(positive, negative), Millivolts(channel); Volts(channel)
```

### What the parts take of the flash

The tables in the sections below give what a part adds to a program's flash, in bytes, as `chipsharp build` prints it
(Release builds, each target's own optimization): the program that calls the part's members, less one that makes the
same `ChipSharp.Hardware` calls itself (the same bus opened, the same pin, bus and wait members called); both take their
values from a `volatile` field, so that nothing is worked out at compile time, and neither writes to the console. So a
number includes what the part brings of the runtime and the library with it (a 64-bit division, the messages of a
span's bounds checks, the code of `string`), which a program that has them already pays once; a negative number is a
part that makes the bus calls in fewer places than the bare program did. The Arduino Uno is `-t uno`, the Pico
`-t pico`, the STM8S103 `-t stm8s103-board`, the CH32V003 `-t ch32v003-evt`; a dash: not measured, or not for that
chip. On the 8-bit chips every `int` operation is four bytes wide, a division by a number worked out brings the
runtime's check of the divisor and its message (about 900 bytes on the Uno), and SDCC passes a span to each of its
helpers by value: the drivers keep their arithmetic in bytes and 16 bits where the values allow, divide by constants
or with a long division of their own, and pack a few bytes in a `uint` rather than a span on their own paths.

### 74HC595 shift register

`Hc595` in `ChipSharp.Components`, a struct of 8 bytes: eight outputs (Q0 to Q7) over SPI (mode 0, up to 8 MHz) with a
latch pin of the program's, or on any three pins with no SPI; up to four in a chain, the first byte sent ending in the
farthest chip. It keeps what it sent, so one output changes alone; `SevenSegment.Pattern` is the byte for a display on
Q0 to Q7.

```csharp
var leds = new Hc595(bus: 0, latch: 17, count: 1);  // or Hc595.Pins(data: 2, clock: 3, latch: 4, count: 1)
leds.Write(0x81); leds.Write(3, true); leds.Write(bytes); uint q = leds.Outputs;   // bytes[0]: the nearest chip
```

Chips: every board with SPI, or any three pins. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `new Hc595(bus, latch)`, `Write(byte)`, over SPI | -16 | -4 | 550 |
| Every member, a chain of 2, over SPI | 582 | 132 | 1,363 |
| `Hc595.Pins(...)`, `Write(byte)`, `Write(output, high)`, `Outputs` | 2,014 | 152 | 4,471 |

On pins, the Uno and the STM8S103 link the SPI runtime too (the bus's checks and messages): `Write` has both ways in
it, and only the Pico's compiler sees that a program made its register on pins. Proven on .NET
(`tests/ChipSharp.Tests/Components/BusPartsLogicTests.cs`): a chain's bits and bytes against a model of the datasheet's
function table, bit by bit; `chipsharp check` passes it with no heap in a program for the Uno; and end to end on the
simulated Pico (`tests/ChipSharp.Tests/Pico/BusPartsSimulatorTests.cs`, no heap): over SPI on the simulators' 74HC595,
whose outputs after each latch show a byte, one output changed alone, a 7-segment pattern and a chain's nearest chip
(sent last), and on three pins, its bytes read back from the pins' log (SER at each rise of SRCLK). A board will be its first real run.

### 74HC165 shift register

`Hc165`, a readonly struct of 4 bytes: eight inputs (A to H) over SPI (mode 0; a bus of its own, as its QH always
drives) or on any three pins; up to four in a chain, the nearest chip's byte first. The load waits 1 us, so an interrupt
handler cannot read it.

```csharp
var keys = new Hc165(bus: 1, load: 13, count: 1);   // or Hc165.Pins(data: 5, clock: 6, load: 7, count: 1)
byte inputs = keys.Read(); keys.Read(bytes); uint all = keys.ReadAll(); bool h2 = Hc165.Bit(all, 15);
```

Chips: every board with SPI, or any three pins, the STM8S103 too. Proven on .NET: a chain's bits (H first, the nearest
chip first) against a model of the datasheet's function table, bit by bit; `chipsharp check` passes it with no heap for
the Uno; built for each chip below (`tests/ChipSharp.Tests/Pico/BusPartSizeTests.cs`, held to these sizes); and run on
the simulated Pico over SPI and on pins, where the pins' log shows SH/LD going low and high before the first clock, then
the 16 clocks of a chain of two. No simulator has a 74HC165, so what it reads there is its data pin's level (all ones,
held high): the order of the bits is proven on .NET only. What it adds to a program's flash, in bytes, over the same
program's own calls of `Spi` (or `Pin`), `Pin` and `Timing`:

| `Hc165` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| over SPI | 288 | 684 | 340 | 308 | 404 | 400 | 1691 |
| on pins | 1836 | 2044 | 1328 | 1692 | 1232 | 2144 | 5076 |

On pins it takes SPI's runtime too (and its few bytes of RAM), as `Read` has both ways in it: most of those figures are
that runtime's, and on the STM8S103 it leaves little of the 8 KB. No RAM of its own otherwise.

### MCP3008 analog inputs

`Mcp3008`, a readonly struct of 3 bytes: an MCP3008 (eight inputs, 10 bits) or an MCP3208 (12 bits) on SPI (mode 0, 1 MHz
at 3.3 V, up to 3.6 MHz at 5 V) with a chip select of its own; single-ended inputs or differential pairs; -1 for an input
it does not have.

```csharp
var adc = new Mcp3008(bus: 0, cs: 17, twelveBits: false);
int raw = adc.Read(0); int pair = adc.ReadDifferential(1); int mv = adc.Millivolts(2, 3300);
```

Chips: every board with SPI, the STM8S103 too. Proven on .NET: the frame for every input of both chips and the bits of
the answer, against a model of the datasheets' figure 6-1, bit by bit; `chipsharp check` passes it with no heap for the
Uno; built for each chip below (`BusPartSizeTests`); and run on the simulated Pico against the simulators' SPI loopback,
whose chip select is the converter's: the pins' log shows it low and high around each of the four frames. The loopback
sends each frame back, so the readings there are 0 (and -1 for an input it does not have): the numbers are proven on
.NET only. What it adds to a program's flash, in bytes, over the same program's own calls of `Spi` and `Pin`, and no
RAM:

| `Mcp3008` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| flash | 148 | 440 | 148 | 140 | 200 | 200 | 1187 |

### Real-time clock (DS3231)

`Ds3231`, a static class as `Ds1307` (one clock at a time): the DS1307's more exact sibling at 0x68, on 3.3 V or 5 V,
with the same seven time registers, the Century bit (2100 to 2199), OSF (`LostPower`: the time is not to be trusted;
`Write` clears it), a daily alarm on INT/SQW and a thermometer in quarters of a degree.

```csharp
if (Ds3231.Open(1) && !Ds3231.LostPower) Clock.Start(Ds3231.Read()); else Ds3231.Write(new DateTime(2026, 11, 29, 12, 0, 0));
Ds3231.Alarm(6, 30, 0); bool fired = Ds3231.AlarmFired(); int quarters = Ds3231.CelsiusQuarters; double c = Ds3231.Celsius;
```

Chips: every board with I2C but the STM8S103 (its `DateTime` code, as the DS1307's, does not fit 8 KB). Flash (see
[above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico |
|---|---|---|
| `Open`, `Read()` (into a `DateTime`), `LostPower` | 1,678 | 652 |
| Every member but `Celsius` (a `double`) | 3,654 | 2,360 |
| `Open`, `LostPower`, `CelsiusQuarters`, `Alarm`, `AlarmFired`: no `DateTime` | 1,066 | 628 |

The driver goes between the registers and the ticks with whole-number date arithmetic of its own, so a program has none
of `DateTime`'s checks of a date and their messages (some 2 KB on the Uno, and 46 bytes of its RAM); `Write` takes two
64-bit divisions where `DateTime`'s seven members take one each. Proven on .NET: the registers both ways (BCD, the
12-hour form, the Century bit) and against `DateTime`'s own members and checks for every day of 2000 to 2199, the
alarm's mask bits and the temperature's two's complement, against the datasheet; `chipsharp check` passes it with no
heap for the Uno; and its
time end to end on the simulated Pico against the simulators' DS1307 (the same seven time registers at 0x00): `Read`
gives the time the model keeps, `Write` sets it; that model's RAM from 0x08 stands for the DS3231's alarm, control,
status and temperature registers, so the bus log shows `LostPower`, `AlarmFired`, `Alarm` and the temperature byte for
byte. A board will be its first real run.

### EEPROM (AT24C)

`At24c`, a readonly struct of 4 bytes: the AT24C01 to AT24C512 at 0x50 to 0x57, given their size in bytes; one address
byte up to 2 KB (the block in the device address), two from 4 KB. Writes split at the pages and wait for each to be
stored (5 ms at most), so an interrupt handler cannot call them; each byte takes about a million writes.

```csharp
var memory = new At24c(bus: 0, address: 0x57, size: 4096);   // the AT24C32 on a DS3231 module
memory.Open(); memory.Write(0x0100, bytes); memory.Read(0x0100, bytes); memory.Write(0x10, 42); int b = memory.Read(0x10);
```

Chips: every board with I2C. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico |
|---|---|---|
| `Open`, `Write(address, byte)`, `Read(address)` | 120 | 52 |
| Every member (spans too) | 2,722 | 464 |

A byte read or written alone takes a path of its own, with no loop over pages. Proven on .NET: the page splits for
every page size and start, the 24C04 to 24C16's device addresses and the address bytes, against the datasheets;
`chipsharp check` passes it with no heap for the Uno; and end to end on the simulated Pico with the simulators' BMP280 model at 0x50 standing in for a
24C02 (256 registers behind a pointer that goes up by one each byte): 20 bytes written at 0x10 go as three pages (8, 8
and 4), each followed by the probe that waits for it to be stored, and read back as written; and the bus log of a 4 KB
part's two address bytes. A board will be its first real run.

### I/O expander (PCF8574)

`Pcf8574`, a struct of 3 bytes: eight quasi-bidirectional pins at 0x20 to 0x27 (the PCF8574A at 0x38 to 0x3F), a 1 an
input or a weak high, a 0 driven low; it keeps the byte it wrote, so one pin changes alone. `Lcd` keeps its own code
for the PCF8574 of an LCD's backpack.

```csharp
var port = new Pcf8574(bus: 0, address: 0x20);
port.Open(); port.Write(0xF0); port.Write(0, false); int levels = port.Read(); bool p7 = port.Read(7);
```

Chips: every board with I2C, the STM8S103 too. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `Open`, `Write(byte)`, `Read()` | 84 | 20 | 208 |
| Every member | 470 | 140 | 571 |

Proven on .NET: each pin's bit in the byte, against the datasheet; `chipsharp check` passes it with no heap for the Uno; and on the simulated Pico against the simulators'
LCD backpack at 0x27 (a PCF8574 that takes every byte and reads back what it holds), where the bus log shows each byte
written and read, and against an empty address, which says false. A board will be its first real run.

### I/O expander (MCP23017)

`Mcp23017`, a struct of 8 bytes: sixteen pins (GPA0 to GPB7 as 0 to 15) at 0x20 to 0x27, each an input with or without
its pull-up or a push-pull output, all sixteen at once (`WritePorts`, `ReadPorts`), and a change interrupt
(`WatchChanges`, `Changed`); GPA7 and GPB7 are outputs only on today's chips, so `Input` refuses them.

```csharp
var pins = new Mcp23017(bus: 0, address: 0x20);
pins.Open(); pins.Output(0); pins.Write(0, true); pins.Input(8, pullUp: true); bool level = pins.Read(8);
```

Chips: every board with I2C. Flash (see [above](#what-the-parts-take-of-the-flash)), every member: 1,496 bytes on the
Uno, 524 on the Pico. Proven on .NET: each of the 16 pins' registers and bits, against the datasheet's table 3-3;
`chipsharp check` passes it with no heap for the Uno; and on the simulated Pico with the BMP280
model at 0x20 as its register file: the bus log shows the bytes each method writes (`write 00 fe`, IODIRA, for
`Output(0)`; `write 14 01`, OLATA, for `Write(0, true)`), and `ReadPorts` reads back what was written to GPIOA and GPIOB
(a model's register is not a pin's level: the inputs are proven on .NET). A board will be its first real run.

### PWM board (PCA9685)

`Pca9685`, a struct of 6 bytes: sixteen 12-bit PWM outputs at one frequency (24 to 1526 Hz) at 0x40, the chip of the
16-channel servo boards. `Open` waits 500 us for its oscillator, which can be given as measured (boards run at 23 to
27 MHz), so an interrupt handler cannot call it.

```csharp
var servos = new Pca9685(bus: 0, address: 0x40);
servos.Open(50); servos.Pulse(0, 1500); servos.Duty(15, 1024); servos.Off(0);   // Duty in 4096ths; 4096 always on
```

Chips: every board with I2C, the STM8S103 too. Proven on .NET: the prescale (equation 1, for every frequency), a
pulse's ticks and a channel's counts with the always-on and always-off bits, against the datasheet; `chipsharp check`
passes it with no heap for the Uno; built for each chip below (`BusPartSizeTests`); and on the simulated Pico with the
BMP280 model at 0x40 as its register file: the bus log shows `Open`'s sequence (asleep, the prescale 121 for 50 Hz,
awake, then RESTART at least 500 us later) and `write 06 00 00 33 01` for channel 0 at 1500 us (307 is 0x133). No model
makes the pulses: their timing is the datasheet's. What it adds to a program's flash, in bytes, over the same program's
own calls of `I2c` and `Timing`, and no RAM:

| `Pca9685` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| flash | 180 | 580 | 184 | 196 | 376 | 376 | 2496 |

### SD card

An SD card (SD, SDHC or SDXC; a microSD is the same) on an SPI bus, in the cards' SPI mode: `SdCard` in
`ChipSharp.Components`, a struct that reads and writes the card's blocks of 512 bytes by their number. It is an
`IBlockDevice`, the blocks a file system wants:

```csharp
var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);   // the Pico's SPI0: CS made an output, high
Span<byte> block = stackalloc byte[512];                                    // the program's own 512 bytes
if (card.Open())                                       // wakes it at 400 kHz, then runs the bus at 4 MHz
{
    card.ReadBlock(0, block);                          // block 0: the partition table, on most cards
    card.WriteBlock(card.BlockCount - 1, block);       // the last block
}
else
{
    var why = card.Error;                              // NoCard, Unusable, Timeout, ...
}
```

| Member | What it does |
|---|---|
| `new SdCard(bus, sck, tx, rx, chipSelect, frequency = 4_000_000, crc = false)` | A card on an SPI bus's pins (`tx` to the card's DI, `rx` from its DO), with its chip select on `chipSelect`, which it makes an output and high; nothing on the bus yet. `frequency` is the bus's clock once the card is open (at most 25 MHz, the cards' default speed); `crc: true` has the card and the driver check every CRC |
| `Open()` | Wakes the card up and finds what it is: `true` when it is ready; `false`, with `Error` saying why, when there is none (after 1 to 3 s), it does not start, or it is not one the driver takes. Opening it again starts it again |
| `ReadBlock(block, data)` | Reads a block into 512 bytes: `true` when it did |
| `WriteBlock(block, data)` | Writes 512 bytes to a block and waits until the card has written them: `true` once it has, and said so |
| `Type`, `HighCapacity` | What `Open` found: `Sd1` (version 1, up to 2 GB), `Sdsc` (version 2, up to 2 GB) or `Sdhc` (SDHC or SDXC, up to 2 TB: `HighCapacity`); `None` before |
| `BlockCount` | How many blocks the card has, from its CSD (a "16 GB" card about 30 million); 0 before `Open` |
| `Error` | Why the last `Open`, `ReadBlock` or `WriteBlock` failed: `NotOpen`, `NoCard`, `Unusable` (a card that does not take 3.3 V, an MMC card, ...), `Timeout`, `Crc`, `Rejected`, `WriteError`, `OutOfRange` (past `BlockCount`), `BadLength` (not 512 bytes); `None` after one that did not |
| `SdCard.Frame`, `Crc7`, `Crc16`, `Blocks`, `Response`, `Accepted`, `Kind`, `DataResponse`, `ErrorToken`, `Address` | The protocol's pieces, which run on .NET too: a command's 6 bytes and their CRC7, a block's CRC16, the size a CSD gives, what an R1, R7 or R3 answer, a data response or a read's token says, and a block's address |

How it talks to the card, as the SD Association's Physical Layer Simplified Specification (version 9.10, chapter 7,
"SPI Mode") has it, with what SdFat, Arduino's SD and ChaN's FatFs do where the specification leaves things open:
`Open` runs the bus at 400 kHz in mode 0 (the chip makes the nearest at or below: 398 kHz on the Pico, 250 kHz on the
Uno, 375 kHz on the CH32V003), sends 80 clocks with chip select high, then CMD0 until the card is idle (it now talks
SPI), CMD8 (2.7-3.6 V and a pattern the card echoes; a version 1 card does not know it), ACMD41 until the card has
started, CMD58 for its capacity, CMD16 for blocks of 512 bytes on a standard capacity card, and CMD9 for its size; then
the bus runs at `frequency`. A read is CMD17; a write is CMD24, the card's data response, a wait while it writes, and
CMD13 for how that went; one block at a time. Every command goes with its right CRC7; with `crc: true` the card checks
them all, and the blocks carry a CRC16 both ways. Each wait is bounded, counted in `Timing` delays so that it lasts at
least the specification's time: 1 s of CMD0, 2 s of ACMD41, 300 ms for the card to be ready and for a block to come,
600 ms for a block to be written. Nothing allocates and nothing stops the program for a card that fails: the methods
say `false` and `Error` why; a card made with `default` has no pins and touches nothing. Every method waits, so an
interrupt handler cannot call them. A struct of 16 bytes: several cards, each with a chip select of its own, can share
a bus. `Open` sets the bus up and the reads and writes do not again, so a program that runs another device on the bus at
another clock or mode sets it back before the card's next read. The pins are checked when `Open` runs: a pin the bus
cannot use, or a clock the chip does not make (the Uno makes up to 8 MHz, the ESP32-S3 up to 20 MHz), stops the
program with `Spi.Open`'s message; `chipsharp check` sees only the constants given to `Spi.Open` itself.

The wiring the tests build, each board's SPI pins as its pinout names them (the card's pins are CS, DI, DO, SCLK, VDD
and VSS; a module's CS, MOSI, MISO, SCK, VCC and GND):

| Board | Bus | SCK | MOSI (`tx`), to DI | MISO (`rx`), from DO | CS | Power |
|---|---|---|---|---|---|---|
| `pico` | 0 (SPI0) | GPIO18 | GPIO19 | GPIO16 | GPIO17 | 3V3 |
| `uno`, `nano` | 0 | D13 | D11 | D12 | D10 | **a level-shifting module** (below), on 5V |
| `ch32v003-evt` | 0 (SPI1) | PC5 (21) | PC6 (22) | PC7 (23) | PC4 (20) | 3V3; a level-shifting module when the board runs on 5 V |
| `esp32c5-devkitc` | 0 (GP-SPI2) | GPIO6 | GPIO8 | GPIO9 | GPIO10 | 3V3 (none of the four is a strapping, JTAG or UART pin) |
| `esp32-devkitc` | **1** (SPI3) | GPIO18 | GPIO23 | GPIO19 | GPIO5 | 3V3. Not bus 0, whose MISO GPIO12 is a strapping pin: a card's pull-up there at reset selects 1.8 V flash, and the board does not start |
| `esp32s3-devkitc` | 0 (GP-SPI2) | GPIO12 | GPIO11 | GPIO13 | GPIO10 | 3V3 |

**An SD card is a 3.3 V part** (2.7 to 3.6 V), and takes up to 100 mA while it writes. On a 3.3 V board (the Pico, the
ESP32s, the CH32V003 on 3V3) a bare socket goes on 3V3 with its pins straight on the bus's; DO needs a pull-up (10 to
100 kOhm to 3V3), which modules have. **On the Uno or the Nano, whose pins are 5 V, it needs a module with a 3.3 V
regulator and a level shifter**, on 5V (Adafruit's MicroSD card breakout board+, Pololu's microSD breakout with 3.3 V
regulator and level shifters, SparkFun's level shifting microSD breakout, or the common 6-pin "Micro SD Card Adapter"):
the Uno's pins straight on a card drive it past what it stands. The 6-pin module's buffer (a 74LVC125A) keeps driving
MISO while its CS is high, so no other device on the same bus can answer: with the card alone on the bus it works.

It costs, over the bus's own runtime (which any SPI device takes): 1.9 KB of flash on the CH32V003, 1.9 KB of SRAM on
the ESP32-C5, 2.2 KB of flash on the Pico, 2.5 KB of IRAM on the ESP32 and the ESP32-S3, and 4.1 KB of flash on the
Uno; no RAM of its own but the struct and the program's 512 bytes, and nothing in a program that does not use it. It
does not fit the STM8S103's 8 KB, and the build says so. The driver is plain C# over `Spi`, `Pin` and `Timing`
(`src/ChipSharp.Components/SdCard.cs`). **How far it is proven:** the protocol's pieces are tested on .NET against the
specification's own values (its CRC7s of CMD0, CMD8 and CMD17, its CRC16 of 512 bytes of 0xFF, CSDs of both versions).
The SPI conversation itself is proven only by building it for each board above (it compiles, links and fits) and, in
the Pico's and the Uno's simulators with no card, by `Open` saying `false` once its bound has passed: no simulator here
has an SD card, and the owner's board will be its first real run.

### FAT file system

The files on an SD card, as a PC, a camera or a phone formats it (FAT16, or FAT32 as cards up to 32 GB come): `Fat` in
`ChipSharp.Components`, over any `IBlockDevice` (an `SdCard`) and a buffer of 512 bytes the program gives it. It opens,
reads, writes, appends to, lists and deletes files and directories by their path, so a log the chip writes opens on the
PC as it is, and a file the PC puts on the card the chip reads:

```csharp
var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);   // the Pico's SPI0
Span<byte> sector = stackalloc byte[512];                                   // the volume's one buffer
if (card.Open())
{
    var disk = new Fat<SdCard>(card, sector);
    disk.Time = Fat.Stamp(2026, 11, 29, 12, 0, 0);       // the files' time; 1 January 2000 when the program sets none
    if (disk.Mount() && disk.Append("DATA/LOG.TXT", out var log))   // at its end; made, empty, when it is not there
    {
        disk.Write(ref log, "hello\r\n"u8);
        disk.Close(ref log);                              // the line, the file's size and the FAT on the card
    }
}
```

| Member | What it does |
|---|---|
| `new Fat<TDevice>(device, sector)` | A volume on a device the program has opened, with 512 bytes of the program's as its buffer (`stackalloc byte[512]`, or a `static byte[]`); it reads nothing yet |
| `Mount()` | Finds the volume: on block 0, for a card with no partition table, or in the first of the MBR's four partitions that holds a FAT boot sector, whatever its type byte says; checks its boot sector. `false` with `Error` `NoFileSystem` (a blank card), `Unsupported` (FAT12, which `Type` then says, exFAT, sectors of other than 512 bytes, a damaged boot sector) or `Device` |
| `Open(path, out file)` | A file that is there, at its start, to read and write (a READ_ONLY one to read) |
| `Create(path, out file)` | A file made empty: a new one, or one that is there cut to nothing, its clusters freed |
| `Append(path, out file)` | A file at its end, to add to; made, empty, when it is not there |
| `Read(ref file, data)`, `Write(ref file, data)` | From and to the file's `Position`, which moves on: the bytes read (0 at its end) or written; fewer than asked on a failure, with `Error` set (`Full`, `Device`, ...) |
| `Seek(ref file, position)` | The file's `Position`, anywhere from 0 to its `Size` |
| `Flush(ref file)`, `Close(ref file)` | Put the buffer's block, the file's size, first cluster and time, and FAT32's free count on the device; `Close` then closes the file (and leaves it open when that failed, to try again) |
| `Find(path, out entry)` | A file's or a directory's entry: its `Name` (into a span of chars), `Size`, `Attributes`, `IsDirectory`, `FirstCluster` and `Modified` |
| `OpenDirectory(path, out directory)`, `Next(ref directory, out entry)` | A directory ("" or "/" for the root), then its files and directories one at a time, in the order of their entries; `Next` says `false` at its end, with `Error` `None` |
| `CreateDirectory(path)` | A directory: a zeroed cluster with its "." and ".." entries |
| `Delete(path)` | A file, or a directory with nothing in it, deleted with its long name, its clusters freed |
| `FreeClusters()` | The clusters free (times `ClusterBytes`: the bytes free): FAT32's count when it is in range, else counted in the FAT once, which reads all of it (seconds on a big card) |
| `Flush()` | The buffer's block and FAT32's free count on the device |
| `Type`, `Clusters`, `ClusterBytes`, `Error`, `Device` | `Fat16` or `Fat32` (`None` before `Mount`); the volume's size in clusters, and a cluster's in bytes; why the last call failed, `None` when it did not; the device as the volume holds it, a copy (an `SdCard`'s own `Error`) |
| `Time`, `Fat.Stamp(year, month, day, hour, minute, second)` | The time a file or directory created or written gets, as FAT keeps one: the date in the top 16 bits, the time to 2 seconds in the low 16, the years 1980 to 2107 |
| `Fat.ShortName(name, into)` | Whether a name is an 8.3 name, and its 11 bytes as an entry has them |

A path is 8.3 names with '/' or '\' between them, in any case (`"data/logs/log1.txt"`, a '/' in front or none): a name
of 1 to 8 chars, then a dot and up to 3 more for an extension, each an ASCII letter, a digit, a backtick or one of
`$ % ' - _ @ ~ ! ( ) { } ^ # &`. Any other name, two separators in a row, or one at the end is `BadName`; a name that
is not there is `NotFound`.

What it does, as Microsoft's FAT specification (fatgen103, version 1.03) and ChaN's FatFs (R0.16) do it: the kind comes
from the number of clusters alone (fewer than 4085 is FAT12, fewer than 65525 FAT16, else FAT32), never from the text
in the boot sector or the partition's type; the boot sector is checked as FatFs checks it; clusters are taken as FatFs
takes them (the one after a growing file's last when it is free, else the first free one after the last taken, which
FAT32's FSInfo keeps); each change of the FAT goes to both FATs (to the one in use, when FAT32's mirroring is off), with
the top four bits of a FAT32 entry kept; FAT32's free count is used when it is in range and kept right as clusters are
taken and freed, so fsck.fat finds the volume clean (one that was wrong it writes as not known); a new directory's
cluster is zeroed; a file is created with the ARCHIVE attribute, and a READ_ONLY one is read but not written, cut or
deleted (`ReadOnly`).

What it leaves out: **long names**: it writes 8.3 names only, in upper case, and reads directories that have long names
without them, so a file with one is found by its 8.3 alias (`"LONGFI~1.TXT"`); a name the card keeps in lower case
(Windows' `lower.txt`) `Name` shows so. **FAT12 and exFAT**: a card of 64 GB or more comes exFAT; format it FAT32.
Sectors other than 512 bytes, GPT and the MBR's extended partitions; renaming and moving; cutting a file to any size
but 0; a `Seek` past the end (`OutOfRange`); reading or writing several blocks in one command; FAT32's backup boot
sector and the "clean" bits of the FAT, which it leaves as they are; the time of day, which is the program's to set in
`Time`. A chain that ends before its file does, or points outside the volume, is `Damaged`: fsck.fat repairs that.

**One buffer.** The 512 bytes the program gives it are the volume's only buffer: it holds one block of the device at a
time, which it writes back (when it changed) before it reads another, and in `Flush` and `Close`. So:

- A `FatFile` is 24 bytes of numbers and no buffer: a program has as many files open as it likes at no cost in RAM,
  but reading or writing two of them by turns sends the buffer back and forth between their blocks, a read (and a
  write, when it changed) at each turn. Writing a whole block, or past the file's end, writes it without reading it
  first.
- What a file wrote reaches the card when its block leaves the buffer, but its size and first cluster reach its
  directory entry only in `Flush` or `Close`: if the power goes before, the clusters written are in no file (fsck.fat
  finds them). A log that closes the file after each line, or flushes it, loses nothing.
- A `FatFile` goes by `ref`: a copy is a second view of the file, which does not see what the first one writes. Open a
  file once to write it.
- The volume is a `ref struct` over the buffer: it lives in a method (`Main`), not in a field, and an interrupt handler
  cannot use it. Two volumes, or two cards, need two buffers.

Nothing allocates and nothing stops the program: each method says `false` (or -1, or fewer bytes than asked) and
`Error` why. Nothing waits but the device. It costs no RAM of its own but the struct and
the program's 512 bytes, and nothing in a program that does not use it; a program that only reads has none of the code
that writes. The driver is plain C# over `IBlockDevice`, with no call of `ChipSharp.Hardware`
(`src/ChipSharp.Components/Fat.cs`). What it takes of each chip, as `chipsharp build` measures it, over the same program
without it (a RAM disk of the program's own, its two methods and the printing: `tests/ChipSharp.Tests/Pico/FatPrograms.cs`):

| Board | Reading (`Mount`, `Open`, `Read`, `OpenDirectory`, `Next`) | Appending to a log (`Mount`, `Append`, `Write`, `Close`) | Every member |
|---|---|---|---|
| `pico` | 6.1 KB of flash | 8.8 KB | 12.6 KB |
| `uno` (and the Nano, the same chip) | 12.6 KB of flash: 32-bit numbers on an 8-bit chip | 17.7 KB | 25.2 KB (the whole program 26.8 KB, of the Uno's 31.5 and the Nano's 30) |
| `ch32v003-evt` | 6.7 KB of flash | 9.6 KB | does not fit: the whole program needs 16.3 KB of the chip's 16, and the build says so |
| `esp32c5-devkitc` | 6.4 KB of SRAM (code and constants, which the chip runs from its SRAM) | 9.2 KB | 13.9 KB |
| `esp32-devkitc`, `esp32s3-devkitc` | 6.9 KB of IRAM | 10.1 KB | 15.4 KB |

Of RAM it takes no variable of its own: one byte of the library's (`BitConverter.IsLittleEndian`, which `BinaryPrimitives`'
reads use), 4 or 8 with its alignment but on the Uno; on the ESP32 and the ESP32-S3, whose images load everything into
RAM, 0.8 to 0.9 KB of DRAM more, of constants (the runtime's messages for a span used wrongly, which it never is) that
the other chips keep in flash. The buffer, a `FatFile` and the volume are on the stack. A logger with a card
(`SdCard` and `Fat`, as `examples/pico-sd-log`) takes 20.2 KB on the Pico; the same program does not fit the Uno
(32.2 KB of 31.5; 28.0 KB without its console lines) nor the CH32V003 (19.8 KB of 16).

**How far it is proven:** on .NET, against 16 disk images that mkfs.fat 4.2, mformat and mtools 4.0.50 made
(`tests/ChipSharp.Tests/Pico/FatImages`, whose `make-images.sh` makes them again): FAT16 and FAT32, with no partition
table and in an MBR, fragmented, nearly full, with a wrong or an unknown FSInfo, and four that hold no volume. It
mounts each with the layout fsck.fat, 7-Zip and pyfatfs read in it, reads each file to the byte, lists each directory,
and refuses the others, FAT12 and exFAT with the reason. What it writes (new files in pieces, appends past clusters,
cuts, deletes with long names, directories in directories, a full volume, a full FAT16 root, a growing FAT32 root)
passes the tests' own reading of the FAT (chains, FAT copies, FSInfo, "." and "..", long names) and, where the tools
are installed, `check-image.sh`: fsck.fat 4.2 `-n` finds it clean, and mtools, 7-Zip and pyfatfs read back the tree it
should hold. ChipSharp compiles it with no heap for a chip without one, and on each board in the table it runs in the simulators
(rp2040js, avr8js, chipsim's ch32v003, esp32c5, esp32 and esp32s3) over that RAM disk, a FAT16 volume the program makes
up block by block: it reads `HELLO.TXT` to the byte and lists the root, appends a line to `LOG.TXT`, and calls every
member (but on the CH32V003, where that does not fit), printing exactly what the same program prints on .NET. It has
not run on a card yet: no simulator here has an SD card, so `examples/pico-sd-log` is proven by building it and by its
wiring, and the owner's card will be its first real run.

### 5x7 font

`Font5x7` in `ChipSharp.Components` is the font the displays below write text in: ASCII `' '` to `'~'`, each a glyph
of 5 by 7 dots drawn from the HD44780's character ROM A00 (Hitachi ADE-207-272, table 4: the font `Lcd` shows), with
`'\'` and `'~'` drawn in its style where A00 has `¥` and `→`; any other char is `?`. A glyph is 5 column bytes, bit 0
the top dot: the layout of an SSD1306's memory.

```csharp
ReadOnlySpan<byte> h = Font5x7.Glyph('H');   // 0x7F, 0x08, 0x08, 0x08, 0x7F
byte bar = Font5x7.Column('H', 2);           // 0x08; 0 for columns 5 and up (the gap)
```

The table is 475 bytes of constant data (in flash, on an AVR too; in DRAM on the ESP32), and a program that writes no
text has none of it. Proven by the PC tests, which compare every glyph with a drawing of it and check that each lands in
the table as constant data, and by the OLED's runs in the simulators below, whose bus log has each glyph's columns as
the table has them; its 475 bytes are in the OLED's and the TFT's sizes below.

### OLED (SSD1306, SH1106)

A monochrome OLED of 128x64 or 128x32 pixels on I2C at 0x3C (0x3D): an SSD1306, or the SH1106 of most 1.3-inch modules
(`sh1106: true`): `Ssd1306` in `ChipSharp.Components`, a struct of 4 bytes, one for each panel. Text needs no buffer
(21 chars on each of 8 rows, glyphs straight from flash to the panel); a picture is drawn with `Frame` on a buffer of
the program's and sent with `Show`:

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var oled = new Ssd1306(bus: 0);                      // 128x64 at 0x3C; new Ssd1306(0, height: 32, sh1106: true)
if (oled.Open())                                     // set up, cleared, on; false when nothing answers
{
    oled.Line(0, "Hello, OLED");                     // the whole row
    oled.Write(0, 2, 42);                            // a string, a span or an int from a column of a row
}

Span<byte> frame = stackalloc byte[1024];            // 128 bytes a page: 1024 for 128x64, 512 for 128x32
Frame.Line(frame, 128, 0, 0, 127, 63, on: true);
Frame.Text(frame, 128, 10, 28, "Hello");             // at any pixel
oled.Show(frame);
```

| Member | What it does |
|---|---|
| `new Ssd1306(bus, address = 0x3C, height = 64, sh1106 = false)` | The panel; sends nothing yet. Any height but 64 or 32 is no panel |
| `Open()` | Sends Adafruit's set-up (`Ssd1306.Init`), clears the panel, then turns it on: `true` when it answered |
| `Write(column, row, text)`, `Line(row, text)`, `Clear()` | Text as `Lcd` writes it: columns 0 to 20, rows 0 to 7 (0 to 3), cut off at the edge |
| `Show(frame)`, `Contrast(value)`, `Invert(on)`, `On(on)` | A whole picture; the brightness (0 to 255); inverse; the panel on or off |
| `Frame.Pixel`, `Get`, `Line`, `Rect`, `Text`, `Clear` | Drawing on a buffer, the page layout: bit y % 8 of byte (y / 8) × width + x; off-edge pixels are left alone |
| `Ssd1306.Init(height, commands)`, `Ssd1306.Window(x0, x1, page0, page1, sh1106, commands)` | The bytes it sends, for the tests and for drivers of their own |

Each I2C write is the address, 0x00 (commands) or 0x40 (data), then at most 32 bytes. The SH1106 has 132 columns
(shown from column 2) and no horizontal addressing, so it is written a page at a time after B0 + page, 02, 10; the
same set-up works on it, as U8g2's SH1106 driver relies on. On an Uno a 128x64 picture is half the RAM: use a 128x32
panel there (512 bytes), or text. The modules have a 3.3 V regulator, so they run on 3.3 V and 5 V boards. Chips: any
with I2C (not a goal on the STM8S103). Proven by the PC tests of its byte streams (both set-ups byte for byte, the
windows of both chips, the glyphs) and of `Frame`'s pixels; built for each chip below
(`tests/ChipSharp.Tests/Pico/DisplaySizeTests.cs`, held to these sizes); and end to end on the simulated Pico and Uno
(`DisplaySimulatorTests`, `UnoDisplayTests`) with the simulators' BMP280 model at 0x3C standing in for the panel (it takes
every byte written to it), so the bus log shows the drivers' writes byte for byte: the set-up in one write, the clear
(one window, 32 writes of 32 zeros), the panel turned on, each text's window from its column, a write of 6 bytes for
each glyph, a row cut off at its end; and on the Pico the SH1106 at 0x3D, 128x32, a page at a time, with the picture
`Frame` drew. No simulator shows the pixels: a board will be its first real run. What it adds to a program's flash, in
bytes, over the same program's own `I2c` calls, the font's 475 bytes in it:

| `Ssd1306` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` |
|---|---|---|---|---|---|---|
| text (`Open`, `Line`, `Write` of a string and a number, `Contrast`, `Invert`, `On`, `Clear`) | 1652 | 3272 | 1840 | 1820 | 1796 | 1796 |
| a picture (`Open`, `Frame`'s `Line`, `Rect`, `Pixel` and `Text` on a 128x32 buffer, `Show`) | 2300 | 4218 | 2292 | 2244 | 2016 | 2016 |

No RAM of its own (the picture's 512 bytes are the program's); on the Uno a program with text has `string`'s type
information in RAM (46 bytes), and on the ESP32 the font and the set-up are in DRAM (660 bytes).

### LED matrix and 8-digit display (MAX7219)

A MAX7219 (or MAX7221) on SPI, or a chain of up to 8: the 8x8 matrix modules (the blue 4-in-1 "FC-16" boards; Parola
ones, as Wokwi's `wokwi-max7219-matrix` is by default) and the 8-digit 7-segment modules: `Max7219` in
`ChipSharp.Components`, a struct of 4 bytes:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 1_000_000, mode: 0);
var matrix = new Max7219(bus: 0, cs: 17, count: 4);  // LOAD on GPIO 17; layout: Max7219Layout.Fc16 (or Parola)
matrix.Open();                                       // test off, all digits, no decoding, brightness 7, blank, on
matrix.Text("Hi!");                                  // a char on each 8x8, from the left
var digits = new Max7219(bus: 0, cs: 16);
digits.Open();
digits.Number(-1234);                                // right-aligned on the 8 digits
```

| Member | What it does |
|---|---|
| `Open()`, `Clear()`, `Brightness(level)`, `On(on)` | Set up and on; every LED off; 0 to 15; shut down or on |
| `Row(device, row, bits)`, `Char(device, c)`, `Text(text)`, `Show(rows)` | Matrices: a row (bit 7 on the left), a char, a char a device, a picture of 8 bytes a device from the left |
| `Digit(position, value, point)`, `Write(position, segments)`, `Number(value)` | 7-segment (device 0, position 0 the rightmost): 0 to 15, raw `SevenSegment` bits, a number |
| `Max7219.Frame`, `Bits`, `Dots`, `Segments` | The bytes it sends: a chain's transfer, a row for the layout, a char's row, the 7-segment bits |

Each transfer is a 16-bit word for each chip, the first for the far end of the chain, no-ops (0x0000) for the chips
not written, LOAD high after it (datasheet 19-4452). Device 0 is the first of the chain: the rightmost on a 4-in-1
board, whose input is on its right. Digits use no decoding, so they show what `SevenSegment.Pattern` draws, hex letters
too. The MAX7219 is a 5 V part: at 5 V its inputs want 3.5 V, so a 3.3 V board is out of its specification (it mostly
works). Chips: any with SPI. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| A 4-in-1 matrix: `Open`, `Text("Hi!")` | 2,162 | 1,400 | 2,403 |
| An 8-digit module: `Open`, `Number(value)` | 1,742 | 864 | 1,563 |
| Both: `Open`, `Text`, `Number` | 3,138 | 1,972 | 3,477 |

`Text` has the font's 475 bytes in it, and the code of `string` (some 290 bytes of the Uno's flash and 42 of its RAM,
which `Text(ReadOnlySpan<char>)` alone does not bring). A chain's words go one at a time while LOAD is low, so no
buffer of 16 bytes is filled and checked. Proven by the PC tests of its byte streams (transfers with their
no-ops, the 7-segment bits of the datasheet's table 6, a char's rows on both layouts, a module made with `default`
touching no pin); and end to
end on the simulated Pico and Uno with the simulators' 74HC595 model's latch on LOAD, so that its outputs show the last
byte of each transfer, the data of the word for device 0, the chip nearest the board: `Open`'s set-up, a row of device 0
and of device 1 (whose transfer ends in a no-op), text, a number on the digits, the brightness, each as `Max7219.Frame`
works it out; and the pins' log shows LOAD low and high around each transfer. A board will be its first real run.

### 4-digit display (TM1637)

The TM1637 4-digit clock module, on two pins of its own, CLK and DIO (its own two-wire protocol, not I2C): `Tm1637` in
`ChipSharp.Components`, a struct of 3 bytes (the pins and the brightness):

```csharp
var display = new Tm1637(clk: 2, dio: 3);
display.Number(42);                                  // "  42"; Number(7, leadingZeros: true) is "0007"
display.Time(12, 34);                                // "12:34", the colon on (colon: false to blink it)
display.Brightness(2);                               // 0 to 7, or on: false
```

| Member | What it does |
|---|---|
| `Show(segments)`, `Number(value, leadingZeros)`, `Time(hours, minutes, colon)`, `Clear()` | Raw segments (bit 0 A to bit 6 G, bit 7 the colon on digit 1), a number, a time, blank: `true` when the chip answered |
| `Brightness(level, on = true)` | Sent now and with each update after |
| `Tm1637.Commands`, `Control`, `Digits` | The bytes it sends and the digits it works out |

An update is three frames, 0x40, then 0xC0 and the digits, then 0x88 + brightness (TM1637Display's), each byte least
significant bit first with an ACK clock. The lines are open drain: pulled low with `Pin.Low`, let go with
`Pin.Release`, never driven high. With 50 us waits an update takes about 10 ms, so an interrupt handler cannot
call it. With no chip answering, each method says `false` and the frames go out all the same. A 6-digit module wires
its digits 2, 1, 0, 5, 4, 3: give `Show` six bytes in that order. 3.3 V and 5 V both work. Chips: any with two free
pins, the STM8S103 too. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `Number(value)` | 1,122 | 1,004 | 1,773 |
| `Number`, `Time`, `Brightness` | 1,592 | 1,260 | 2,177 |
| Every member | 1,924 | 1,496 | 2,790 |

`Number` and `Time` pack their 4 digits in a `uint` and work a number out in 16 bits (one that fits 4 digits does),
with no span and no 32-bit division. Proven by the PC tests of its bytes (the commands, brightness, numbers
with blanks, zeros, minus and dashes, times with the colon, the packed digits against `Digits`); and end to end on the simulated Pico and
Uno, where its frames are decoded from the pins' log (a start where DIO falls while CLK is high, a stop where it rises,
a bit at each rise of CLK, least significant first, the ACK clock after each byte): a number, a time with its colon, the
brightness alone and a negative number are the frames `Tm1637.Commands` gives, every ACK unanswered (no chip there, so
each method says false), and neither line is ever driven high. A board will be its first real run.

### Colour TFT (ST7735, ST7789, ILI9341)

A colour TFT on SPI with chip select, DC and maybe reset: an ILI9341 (240x320), an ST7789 (240x320, 240x240, 135x240)
or an ST7735 (128x160 red, black and green tabs, 128x128, 80x160): `Tft` in `ChipSharp.Components`, a struct of 12
bytes that draws straight on the panel, with no picture in RAM:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
var tft = new Tft(bus: 0, cs: 17, dc: 20, reset: 21, panel: TftPanel.Ili9341, rotation: 1);   // 320x240
tft.Open();                                          // reset, Adafruit's set-up table, the rotation
tft.Fill(Tft.Black);
tft.Rect(10, 10, 100, 50, Tft.Rgb565(255, 128, 0));
tft.Write(10, 80, "Hello", Tft.White, Tft.Black, scale: 2);   // 6x8 cells times the scale (1 to 8)
```

| Member | What it does |
|---|---|
| `Open()`, `Width`, `Height` | Reset, set-up and rotation; the screen's size as the rotation turns it |
| `Fill(color)`, `Rect(x, y, w, h, color)`, `Pixel(x, y, color)`, `Line(x0, y0, x1, y1, color)` | RGB565 colours; what is off the screen is not drawn |
| `Write(x, y, text, color, background, scale = 1)` | A string, a span or an int, each char a cell of 6x8 pixels times the scale |
| `Tft.Rgb565`, `InitTable`, `Window`, `MemoryAccessFor`, `TextRow`, `WidthOf`, `HeightOf` | The colour and the bytes it sends |

`TftPanel` names the panels and carries their size, their offsets in the chip's memory (which change with the
rotation), BGR and inversion, as Adafruit's drivers have them. Each command goes with DC low and its parameters with
DC high; a drawing sets a window (CASET, RASET, RAMWR) and streams its pixels, 32 at a time from the stack. `Open`
waits 0.2 to 0.8 s (the tables' waits). Filling 240x320 is 153,600 bytes: 0.15 s at 10 MHz, more than 0.2 s at an
Uno's 8 MHz, where text and small rectangles suit. Most modules are 3.3 V logic with no level shifter: on an Uno put one
in, or series resistors. A module with no CS pin (some 240x240 ST7789s) takes `cs: -1` and SPI mode 3. Chips: any with
SPI and two or three free pins (not the STM8S103). Proven by the PC tests of its byte streams (each chip's table parsed
back to Adafruit's commands and waits, the windows with each panel's offsets in each rotation, MADCTL, RGB565, a text
row's pixels); built for each chip below (`DisplaySizeTests`); and end to end on the simulated Pico and Uno with an
ST7789: the pins' log shows the reset pulse, then chip select low around each command of the set-up table and MADCTL,
and around each drawing, with DC low for each command byte only (one for a command, three for a drawing's window), and
the simulators' 74HC595 model's latch on chip select shows the last byte of each transfer: each command's last
parameter (or the command), MADCTL's value, a rectangle's and a pixel's colour, a char's background; a drawing off the
screen sends nothing. No simulator shows the pixels: a board will be its first real run. What it adds to a program's
flash, in bytes, over the same program's own calls of `Spi`, `Pin` and `Timing` (an ILI9341 opened, filled, a
rectangle, a line, text at two scales, a number; the font's 475 bytes and the three set-up tables in it):

| `Tft` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` |
|---|---|---|---|---|---|---|
| flash | 2400 | 6860 | 2808 | 2644 | 1980 | 1984 |

No RAM of its own; on the Uno a program with text has `string`'s type information in RAM (46 bytes) and the compiler's
table of the rotations' MADCTL is there too (4 bytes), and on the ESP32 the font and the tables are in DRAM (872
bytes).

### Pin, PWM and serial parts: what they share

Nine parts in `ChipSharp.Components` below are each a struct, so a program has as many of each as it has pins, with
no heap (the Uno and the CH32V003 too): `new` sets the pins up, a part made with `default` has no pins and does
nothing, nothing allocates and nothing stops the program (a value out of range is the nearest end). Each is plain C#
over `ChipSharp.Hardware` and whole numbers only, so none of them links floating-point code unless a program asks
for a member that gives a `double` (`Gps.LatitudeDegrees`); every decision is in a `public static` method that runs on
.NET too. Times come from `Stopwatch.GetTimestamp()` (microseconds on every chip, kept as its low 32 bits). None
declares an `[Interrupt]` method: a program that wants one to run a part keeps the part in a static field its handler
alone uses, made in the field's initializer, and shares what it finds in a `static volatile int` (a struct field cannot
be volatile, and `chipsharp check` refuses one that a handler and `Main` share):

```csharp
static Encoder knob = new Encoder(a: 2, b: 3);   // made before Main, used by the handler alone
static volatile int position;

[Interrupt(Event.Pin)]
static void Turned() => position += knob.Update();   // Main: Pin.Watch(2); Pin.Watch(3); then reads position
```

**How they are proven:** by PC unit tests of their logic (`tests/ChipSharp.Tests/Components`: the debouncing, the
quadrature table, the notes, the servo's angles, the motor drivers' truth tables, the stepper sequences, the ramp, the
NMEA parser with u-blox's own example sentences) and by a PC test that checks and lowers all nine in one program as
`chipsharp check` and `chipsharp build` do for the Uno and the CH32V003 (no heap, no floating-point code, their tables
constant data); by builds for each chip, their sizes below (`*DriverSizeTests`); and end to end on the simulated Pico
(rp2040js), Uno (avr8js) and ESP32-C5 (chipsim) with only the simulators' own pin schedules (`--input`), serial input
(`--send`), pin log and PWM measuring (`PinPartsSimulatorTests`, `UnoPinPartsTests`, `Esp32c5PinPartsTests`): a button
bouncing on a schedule is pressed once, 10 ms after its last bounce, and released once; an encoder's quadrature
schedule turns it three detents clockwise and one back (polled, and on the Pico from the program's pin event); a relay
is off from the start and switches at the program's times; a buzzer's 440 and 523 Hz, servos' 50 Hz pulses of their
angles and a motor's 1000 Hz at 60 % are measured on their pins (on the Uno pin 9, and Timer0's 977 Hz on pin 5), the
motor's IN1 and IN2 in the pin log at each move; a 28BYJ-48's half-steps come 2 ms apart, back and forth, its coils off
after; an A4988's DIR comes before its STEP pulses, 1 ms apart, with a ramp on the Pico; and the GPS parser reads an RMC
and a GGA sent to the UART at 9600 baud. A real part on a board will be each one's first run there.

What each takes, over the program's own calls of `Pin`, `Pwm` or `Uart`:

| Part | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Button` | 104 | 224 | 96 | 96 | 152 | 152 (8) | 694 |
| `Encoder` | 104 | 220 | 120 | 112 | 128 (28) | 128 (24) | 1484 (1) |
| `Relay` | 32 | 48 | 32 | 24 | 56 | 56 (8) | 315 |
| `Buzzer` | 72 | 414 | 76 | 68 | 152 | 152 (8) | 790 |
| `Servo` | 48 | 368 | 48 | 44 | 76 | 76 (4) | 841 |
| `Motor` | 132 | 480 | 116 | 92 | 244 | 244 (12) | 1290 |
| `Gps` | 1496 | 2328 (20) | 1732 | 1640 | 1532 (120) | 1540 (116) | does not fit |

Bytes of flash (of IRAM on the ESP32 and the ESP32-S3, of the SRAM the ESP32-C5 runs its code from), and in parentheses
of RAM where the part adds any (on the ESP32 its constants, which sit in DRAM; on the ESP32-S3 what its DRAM grows by
beyond the code), built as `chipsharp build -t` does on the board's own pins, over the same program's calls without the
part; the tests hold each within about a tenth more. The GPS parser does not fit the STM8S103 beside a program's other
calls (8.1 KB with them). Stepper and StepDir are sized apart.

### Button

A push button (or any switch) on a pin, debounced as Bounce2 does: a change counts once the pin has stayed at its
new level for 10 ms (a contact bounces for a few ms; Ganssle measured most under 6). Active low by default: the
button between the pin and GND, with the pin's own pull-up.

```csharp
var button = new Button(pin: 2);                 // (pin, activeLow = true, debounceMilliseconds = 10)
button.Update();                                 // call it often: true when the debounced state changed
if (button.Pressed) { ... }                      // Pressed, Released: at that Update; Down: the state
```

`Button.Step(state, down, now, ref since, debounce)` is the debouncing over whole numbers, for a program that keeps
the state itself. `Update` does not wait. A struct of 12 bytes (11 on the Uno). Written for every chip with a pin; its size on each in
the table above.

### Rotary encoder (KY-040)

A knob with two contacts, A (CLK) and B (DT), to GND: `Position` counts its detents, up clockwise (A falls before
B), decoded with Ben Buxton's full-step table, which counts a detent only after a whole valid cycle, so bounces, a jump
of both at once and half a cycle and back count nothing. The knob's push switch (SW) is a `Button`.

```csharp
var knob = new Encoder(a: 2, b: 3);              // both inputs with their pull-ups
var moved = knob.Update();                       // -1, 0 or +1; knob.Position moves by as much (settable)
```

`Encoder.Step(state, a, b, out delta)` is the table's step, for a program that keeps the state itself. `Update`
must see every change: call it every millisecond or less, or from the pin event (above). On the CH32V003 A and B need
pins of different numbers (PC3 and PD4, not PC3 and PD3): it watches one pin of each number. A struct of 8 bytes (7 on
the Uno), its table 28 bytes of flash. Written for every chip with two pins; its size on each in the table above.

### Relay

A relay module (or any load through a transistor, an active buzzer too) on a pin: off at `new`, then `On`, `Off`,
`Set(on)`, `Toggle`, `IsOn`. Most modules are "low level trigger" (IN low is on), the default.

```csharp
var pump = new Relay(pin: 7);                    // (pin, activeLow = true): an output, off
pump.On(); pump.Off(); pump.Toggle();            // Relay.Level(on, activeLow) is the pin's level
```

`Pin.Output` starts a pin low on every chip, so an active-low relay's IN is low for one `Pin.Write` at `new` (0.15 us
on the Pico, 7.6 us on the Uno), far shorter than the 5 to 10 ms a relay takes to pull in. The coil's 5 V and 70 mA
come from the module's supply; a 5 V module may not quite switch off at a 3.3 V board's high. A struct of 3 bytes. Written
for every chip with a pin; its size on each in the table above.

### Buzzer

A passive buzzer on a PWM pin: a square wave at the pitch, high half of each period, and `Note`'s pitches (C4 262 Hz to
C6 1047 Hz, sharps as `Cs4`, `Rest` 0: equal temperament from A4 = 440 Hz, rounded as Arduino's pitches.h).

```csharp
var buzzer = new Buzzer(pin: 15);                // on the Uno: pin 9, the one that makes any frequency
buzzer.Play(Note.A4, 200); buzzer.Tone(2000); buzzer.Off();   // Play waits; Tone and Off do not
```

The pulse is half the period to the microsecond (`Buzzer.HalfPeriod`: 1136 us at 440 Hz). On the Pico any GPIO plays,
the two pins of a PWM slice at one frequency; on the Uno pins 3, 5, 6 and 11 make a few fixed frequencies only. `Off`
leaves the pin a plain output, low. An active buzzer is a `Relay`. A struct of 8 bytes (5 on the Uno). Written for every
chip with a PWM pin; its size on each in the table above.

### Servo

A hobby servo on a PWM pin: a pulse every 20 ms, 1000 us at 0 degrees and 2000 at 180 by default (this repository's
examples' range), or the servo's own (`minMicroseconds: 544, maxMicroseconds: 2400`, Arduino's Servo library's).

```csharp
var arm = new Servo(pin: 22);                    // (pin, minMicroseconds = 1000, maxMicroseconds = 2000): the middle
arm.Angle(45); arm.Pulse(1500); arm.Stop();      // Servo.Microseconds(degrees, min, max) is the arithmetic
```

An angle outside 0 to 180, or a pulse outside the range, is the nearest end; a minimum above the maximum turns it the
other way. `Angle` and `Pulse` do not restart the period; `Stop` ends the pulses (the servo stops holding), the next
`Angle` starts them again. On the Uno use pin 9 (Timer1's exact pulses). A struct of 6 bytes. Written for every chip with a
50 Hz PWM pin; its size on each in the table above.

### DC motor (L298N, TB6612FNG)

One channel of an H-bridge: a PWM pin for the speed, IN1 and IN2 for the direction, and a TB6612FNG's STBY (set high).

```csharp
var motor = new Motor(pwm: 2, in1: 3, in2: 4);   // (pwm, in1, in2, standby = -1, frequency = 1000): free
motor.Speed(60); motor.Speed(-100); motor.Brake(); motor.Coast();
```

`Motor.Drive(percent, brake, out in1, out in2)` is the truth table, the same for both chips: forward IN1 high, back
IN2 high, 0 both low and the PWM low (free on the L298, outputs off on the TB6612FNG), a brake both high and the PWM
high (a fast stop on the L298, a short brake on the TB6612FNG). The duty cycle is a pulse of whole microseconds of the
period of the frequency asked for; on the Uno pin 9 makes 1000 Hz exactly, pins 5 and 6 977 Hz (ask 977 for exact
shares). A struct of 8 bytes. Written for every chip with a PWM pin and two more; its size on each in the table above.

### Stepper motor (28BYJ-48 on a ULN2003)

Four coils on IN1 to IN4, in half-steps (4096 a turn, as the datasheet counts them; 4076 by the gears' true ratio) or
full steps, 500 half-steps a second by default.

```csharp
var motor = new Stepper(in1: 2, in2: 3, in3: 4, in4: 5);   // (in1, in2, in3, in4, halfStep = true): coils off
motor.Step(Stepper.HalfStepsPerTurn / 4); motor.Release();  // or Move(steps, stepsPerSecond) + Update() + Moving
```

The half-step sequence is 1000, 1100, 0100, 0110, 0010, 0011, 0001, 1001 over IN1 to IN4 (`Stepper.Coils`); a
positive count goes forward through it (which way the shaft turns depends on the wiring). `Step` waits; `Move` and
`Update` do not. The steps are timed from the clock, each an interval after the one before. `Release` turns the coils
off between moves (each draws about 250 mA). A struct of 24 bytes (21 on the Uno). Written for every chip with four pins.
Flash (see [What the parts take of the flash](#what-the-parts-take-of-the-flash)), every member: 932 bytes on the Uno,
608 on the Pico, 332 on the CH32V003.

### Step/direction driver (A4988, DRV8825)

A pulse on STEP for each (micro)step, DIR for the way, ENABLE (active low) maybe; DIR set and each pulse at least 2 us
(both chips' timing), and a ramp at an acceleration: David Austin's intervals, as AccelStepper has them
(`StepDir.FirstInterval`, `NextInterval`, `Ramp`), in whole numbers.

```csharp
var axis = new StepDir(step: 2, dir: 3, enable: 4);        // (step, dir, enable = -1): enabled
axis.Step(3200, stepsPerSecond: 2000, acceleration: 4000);  // or Move(...) + Update() + Moving; Enable(false)
```

A ramped move speeds up evenly, holds its speed and slows down to end as it began; a move too short to reach its
speed turns round half way. `StepDir.A4988Mode(divisor)` and `Drv8825Mode(divisor)` give the microstep pins' levels,
`StepDir.Microsteps(pin0, pin1, pin2, mode)` sets them. Each step costs the calls and the clock reads (on the Uno some
tens of microseconds), so the slow chips stay at a few thousand steps a second. A struct of 28 bytes. Written for every
chip with two or three pins. Flash (see [What the parts take of the flash](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | CH32V003 |
|---|---|---|---|
| `Step(steps, speed)`, `Enable`: no ramp | 1,406 | 580 | 464 |
| Every member, a ramped `Step` too | 2,496 | 1,356 | 1,272 |

The ramp's intervals take a division a step, a long division of the driver's own (C#'s `/` by a number worked out
brings the runtime's check of the divisor and its message: about 900 bytes on the Uno); a move without a ramp links
the ramp's code all the same, as `Update` decides at run time.

### GPS receiver (NMEA, u-blox NEO-6M)

The RMC and GGA sentences a GPS module sends on a serial port (9600 baud), parsed char by char with no line buffer:
each field into whole numbers held aside, taken when the checksum is right (as TinyGPS++ does).

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600); var gps = new Gps();   // new Gps() and default are an empty parser
if (gps.Update(1) > 0 && gps.Fix) Console.WriteLine(gps.Latitude);   // degrees x 10^7, negative south
```

| Member | What it gives |
|---|---|
| `Fix`, `Latitude`, `Longitude` | A fix (RMC A, GGA quality above 0); degrees x 10^7, negative south and west (`LatitudeDegrees`, `LongitudeDegrees`: doubles) |
| `Satellites`, `Hdop100`, `AltitudeCentimeters` | From the GGA: 8, 101 for 1.01, 49960 for 499.6 m |
| `SpeedKnots100`, `Course100` | From the RMC: hundredths of a knot, of a degree |
| `Time`, `Date`, `When` | hhmmss and ddmmyy (UTC), and a `DateTime` of both (default until a date) |
| `Sentences`, `BadChecksums`, `Feed(byte)`, `Gps.ChecksumOf(text)`, `Gps.Degrees(ddmm)` | The counts; one byte in; the arithmetic |

A wrong checksum changes nothing (and counts), as does a sentence cut by a `$`, one longer than 82 chars or one with
no checksum; empty fields (before a fix) leave the values as they were; the position counts only with a fix. On the
Uno the module's TX goes to pin 0 and the console shares the port at 9600. A struct of about 100 bytes. Written for every
chip with a UART; its size on each in the table above.

### Radio parts: what they share

The RFID reader, the 2.4 GHz radio and the Wi-Fi modem below are each written in two layers. The protocol is a generic
struct, its **core** (`Rc522Core<TDevice>`, `Nrf24Core<TDevice>`, `EspAtCore<TPort>`), over the chip reached through an
interface: `ISpiDevice` (a transfer with chip select low around it, the chip's one pin of its own, a wait) or
`ISerialPort` (a byte in, a byte out). The part the program uses is a thin layer over the core with the board's
device: `SpiDevice` (`Spi.Transfer`, `Pin.Write`, `Timing.DelayMicroseconds`) or `UartPort` (`Uart.ReadByte`,
`Uart.WriteByte`). ChipSharp compiles the core for that device as a template (`where TDevice : struct`), with no
heap and no boxing, so all three run on the Uno and the CH32V003 too.

**How they are proven:** on .NET the same cores run over models of the chips in the test project
(`tests/ChipSharp.Tests/Components`: `Rc522Model`, an MFRC522 that decodes each SPI frame as its data sheet has it, with
cards of 4-, 7- and 10-byte UIDs and MIFARE Classic blocks; `Nrf24Model`, the nRF24L01+'s commands, registers and FIFOs,
with a radio on the other side that acknowledges or does not; `EspAtModem`, an ESP-AT modem answering each command
line), and a PC test checks and lowers all three in one program as `chipsharp check` and `chipsharp build` do for the
Uno and the CH32V003 (no heap, no floating-point code). Each is built for every chip with its bus, its sizes below
(`*DriverSizeTests`). The ESP-AT modem runs end to end on the simulated Pico (rp2040js, `EspAtSimulatorTests`), its
replies sent to UART1 on a schedule (`--send`), each a little after the command it answers, and the commands read from
the simulator's UART1 lines: a first `AT` with no answer (the modem starting), `ready`, then the `OK` to the second 200
ms later; `ATE0`, `AT+CWMODE=1`, `AT+CWQAP`; `AT+CWJAP="lab","se\"cret"` (the quote escaped), `WIFI CONNECTED`, `WIFI
GOT IP`, `OK`, then `AT+CIFSR` and its `+CIFSR:STAIP`: connected, 192.168.1.42; a `WIFI DISCONNECT` from the modem ends
it (and `Disconnect` then sends nothing); a join of a network that is not there says `+CWJAP:3` and `FAIL`: false,
`Reason` 3. With no modem, `Open` says false after its timeout, having sent `AT` every 200 ms. The RC522 and the
nRF24L01+ have no simulator model (no simulated SPI device answers as they do), so they are proven by their PC models
only; a real module on a board will be their first run, and the ESP-AT modem's.

What each takes, over the program's own calls of `Spi` or `Uart`:

| Part | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Rc522` | 4508 | 5986 | 4244 | 4128 | 5392 (316) | 5336 (312) | does not fit |
| `Nrf24` | 3464 | 3346 | 3452 | 3320 | 4332 (132) | 4336 (136) | does not fit |
| `EspAt` | 3212 | 7240 (91) | 3880 (48) | 4204 | 4300 (484) | 4300 (484) | does not fit |

Bytes of flash (of IRAM on the ESP32 and the ESP32-S3, of the SRAM the ESP32-C5 runs its code from), and in parentheses
of RAM where the part adds any (on the ESP32 its constants, which sit in DRAM; on the ESP32-S3 what its DRAM grows by
beyond the code), built as `chipsharp build -t` does on the board's own pins, over the same program's calls without the
part; the tests hold each within about a tenth more. None of the three fits the STM8S103 (12.6 to 17.5 KB with the
program's other calls), which the build says in its own words.

### RFID reader (RC522)

`Rc522`, a struct of 5 bytes: an RC522 module (NXP's MFRC522) on SPI (mode 0, up to 10 MHz), its SDA pin the chip
select; ISO/IEC 14443 A cards and tags at 13.56 MHz, their UID (4, 7 or 10 bytes), and the blocks of MIFARE Classic
cards (1K, 4K, Mini).

```csharp
var reader = new Rc522(bus: 0, cs: 17, reset: 20);   // reset: -1 when RST is tied high
Span<byte> uid = stackalloc byte[10];
if (reader.Open() && reader.Present() && reader.ReadUid(uid, out var length))
{
    Span<byte> key = stackalloc byte[6]; key.Fill(0xFF);           // a new card's key A
    Span<byte> block = stackalloc byte[16];
    if (reader.Authenticate(4, key, uid[..length]) && reader.Read(4, block)) { /* block 4's 16 bytes */ }
    reader.Halt(); reader.StopCrypto();
}
```

| Member | What it does |
|---|---|
| `Open()`, `Version` | Resets the chip and sets it up as the Arduino MFRC522 library's `PCD_Init` (25 ms timer, 100 % ASK, CRC preset 0x6363, the antenna on); `false` when nothing answered. `Version`: 0x91 or 0x92 for NXP's chips, 0x88, 0x12, 0xB2 for clones |
| `Present(wake = false)` | A card answered REQA (WUPA with `wake`, which a halted card answers too) |
| `ReadUid(uid, out length)`, `Sak` | The cascade levels (ANTICOLLISION and SELECT, 0x93, 0x95, 0x97) for a 4-, 7- or 10-byte UID; `false` for two cards at once or a wrong BCC or CRC_A. `Sak`: 0x08 a MIFARE Classic 1K, 0x18 a 4K, 0x00 an Ultralight |
| `Authenticate(block, key, uid, keyB = false)` | MIFARE Classic's MFAuthent with key A or B; then `Read` and `Write` reach that sector |
| `Read(block, data)`, `Write(block, data, trailer = false)` | 16 bytes, with their CRC_A; a sector trailer (3, 7, ...) is written only with `trailer: true` (wrong access bits lock it for good) |
| `Halt()`, `StopCrypto()` | HLTA; MFCrypto1On off, for the next card |
| `Rc522.CrcA(data)`, `Rc522.Bcc(bytes)`, `Rc522.IsTrailer(block)` | ISO/IEC 14443-3 annex B's CRC (a byte at a time, no table); the XOR of four UID bytes; a sector's last block |

Every frame's CRC_A is computed in C# and every answer's checked. A card that does not answer costs the chip's 25 ms
timer; `Open` waits about 100 ms. A 3.3 V chip: on the Uno the module needs a level shifter on SCK, MOSI, SDA and RST.
Chips: every board with SPI; its size on each in the table above.

### 2.4 GHz radio (nRF24L01+)

`Nrf24`, a struct of 5 bytes: an nRF24L01+ (or the older nRF24L01) on SPI with its CSN and CE pins; packets of 1 to 32
bytes, acknowledged and sent again by the radios themselves (Enhanced ShockBurst), with the Arduino RF24 library's
defaults, so a node running RF24's `begin()` hears it.

```csharp
var radio = new Nrf24(bus: 0, cs: 17, ce: 20);
radio.Open();                               // channel 76, 1 Mbps, 32-byte payloads, CRC16, 15 retries of 1500 us
radio.Address("1Node"u8);                   // TX_ADDR and pipe 0 (for the acknowledgements), as openWritingPipe
var acked = radio.Send("hello"u8);          // true: the other radio acknowledged it
radio.Listen(1, "2Node"u8); radio.StartListening();
Span<byte> packet = stackalloc byte[32];
if (radio.Available(out var pipe)) { var n = radio.Receive(packet); }
```

| Member | What it does |
|---|---|
| `Open(channel = 76, rate = 1000, dynamic = false)`, `Plus` | RF24's settings, register by register; 2400 + channel MHz; 250, 1000 or 2000 kbps (250 on the + only); dynamic payloads (ACTIVATE on an nRF24L01); `false` when no radio answered. `Plus`: an nRF24L01+ |
| `Address(five)`, `Listen(pipe, five)` | Where it sends (TX_ADDR and RX_ADDR_P0); pipes 1 to 5 to receive on (2 to 5 take the first byte, sharing pipe 1's other four) |
| `Send(payload)` | W_TX_PAYLOAD (a static payload padded to 32), a 15 us pulse of CE, then TX_DS (`true`) or MAX_RT (`false`, the packet flushed); listening stops for it and starts again |
| `StartListening()`, `StopListening()` | Receive mode with CE high (pipe 0 closed, as RF24 does); standby |
| `Available(out pipe)`, `Receive(payload)`, `Status` | A packet waits, and on which pipe; takes it (its bytes; 0 for none, or a width over 32: the FIFO flushed); STATUS |

1.9 to 3.6 V (the 3.3 V pin), its inputs 5 V tolerant, so the Uno drives it directly; most modules want a 10 uF
capacitor across VCC and GND. Chips: every board with SPI; its size on each in the table above.

### Wi-Fi modem (ESP-AT)

`EspAt`: an ESP-01, or any ESP8266 or ESP32 with Espressif's AT firmware, on a serial port, with
[Wi-Fi](#wi-fi)'s four members, signature for signature (`Connect`, `IsConnected`, `Address` as an `IpAddress`,
`Disconnect`), so a program moves between a chip's own radio and the modem with one line, and the module's serial
setup. Connect and address only, as `Wifi`: nothing sends or receives data over it yet.

```csharp
using Wifi = ChipSharp.Components.EspAt;   // the line that chooses the modem

Uart.Open(1, tx: 4, rx: 5, baud: 115200);  // the Pico's UART1: the module's RX on GPIO 4, its TX on 5
EspAt.Open(1);                             // AT until it answers, ATE0, AT+CWMODE=1, AT+CWQAP
if (Wifi.Connect("MyNetwork", "password")) Console.WriteLine(Wifi.Address);   // AT+CWJAP, then AT+CIFSR
```

| Member | What it does |
|---|---|
| `EspAt.Open(port, timeoutMilliseconds = 3_000)` | Finds the modem on that UART (open at 115200 unless it was set otherwise); echo off, a station, on no network |
| `Connect(network, password, timeoutMilliseconds = 30_000)` | `AT+CWJAP="<network>","<password>"` (UTF-8; `"`, `,` and `\` escaped), then `AT+CIFSR` until it has an address: as `Wifi.Connect`. Where `Wifi` stops the program (a name over 32 bytes, a password over 64, null, a timeout of 0 or less), `false` at once: a throw needs a heap |
| `IsConnected`, `Address`, `Disconnect()` | As `Wifi`'s: a `WIFI DISCONNECT` from the modem ends the connection; `AT+CWQAP` |
| `EspAt.Reason` | Why the last join failed (`+CWJAP:<n>`): 1 a timeout, 2 a wrong password, 3 no such network, 4 another |

The replies are parsed byte by byte as they come, with no line buffer (`EspAtParser`, a table of the reply words that
a data connection's `SEND OK` or `+IPD` will join); each command waits for its own `OK`, `ERROR` or `FAIL` with a
`Stopwatch` deadline, and one the modem drops as `busy p...` is sent again when the command before has ended. A join
whose time ran out is not connected; the modem goes on with it (it takes no command until then, about 15 s), and the
next `Connect` or `Disconnect` leaves the network first. The module: 3.3 V with peaks of about 300 mA (a regulator of
its own), CH_PD high. On the Pico UART1; on the CH32V003 and the Uno the one UART, which the console shares. Its size
on each chip is in the table above.

### Timing-protocol parts: what they share

Seven parts in `ChipSharp.Components` below talk to their pins in pulses of microseconds rather than over a bus: an
HC-SR04's echo, a DHT sensor's 40 bits, a 1-Wire bus's slots (and the DS18B20 on it), an HX711's clock, an IR remote's
bursts and a keypad's matrix. Each is a struct with no heap, so several at once, the Uno and the CH32V003 too: `new`
sets its pins up, a part made with `default` has no pins and touches nothing, and nothing stops the program (a part
that does not answer says `false` or 0, after a bound). Their timing is ChipSharp.Hardware's (see
[Interrupts off, open-drain lines and pulses](#interrupts-off-open-drain-lines-and-pulses)): `Pin.PulseIn` times the
HC-SR04's echo and the DHT's bits, `Pin.Low` and `Pin.Release` drive the open-drain lines (1-Wire, DHT), and
`Interrupts.Off` holds the handlers back for a 1-Wire slot (60 µs at most), an HX711's pulses (under a millisecond) and a DHT's
answer (4 to 5 ms, during which a serial port loses the bytes past its hardware FIFO). Every answer that can be checked
is: a 1-Wire ROM's and a scratchpad's CRC (`Crc8.Maxim`, 16 bytes of table in flash), the DHT's checksum, an NEC
frame's inverted bytes; the DS18B20 and the DHT try once more after a bad one. Their logic is public static methods
(and the NEC decoder a struct) that run on .NET too. None declares an `[Interrupt]` method: the IR receiver's pin event
is the program's handler calling `IrNec.OnPinChanged()`. The parts that wait cannot be called from a handler, and
`chipsharp check` refuses `Pin.PulseIn` in one, and on the PFS154, which times no pulses.

**How they are proven:** by PC unit tests of their logic (`tests/ChipSharp.Tests/Components/TimingLogicTests.cs`: the
DS18B20 datasheet's Table 1, Maxim's Application Note 27 CRC, the AM2302 datasheet's examples, the NEC frames of Wokwi's
remote, times off by a fifth and by two fifths, the keypad's ghosts and debounce), the 1-Wire search and the DS18B20's
exchanges over a bus of simulated devices in the test project (`FakeOneWire.cs`: several devices, two that differ in one
bit, one that comes loose, a spoiled CRC), and by a PC test that checks and lowers them all in one program as `chipsharp
check` and `chipsharp build` do for the Uno and the CH32V003 (`TimingPartsProgramTests`: no heap, no floating-point
code); by builds for each chip, their sizes below (`*DriverSizeTests`); and end to end in the simulators, the sensor's
answer driven on the pin on a schedule (`--input`): a simulated program is deterministic, so a first run gives the times
of what it drives (a start pulse's release, a keypad row's turn, a clock's edges) and a second answers at times after
them (`TimingScenarios`; `TimingSimulatorTests`, `UnoTimingTests`, `Esp32c5TimingTests`, `Ch32v003TimingTests`). On the
Pico (rp2040js), the Uno (avr8js), the ESP32-C5 and the CH32V003 (chipsim): an HC-SR04's echo of 5827 µs, after a TRIG
high 10 µs or more (9 in rp2040js, whose alarms fire up to a microsecond early), is 100 cm and 1000 mm, and no echo 0; a
DHT22's 40 bits, 30 µs after its start's release (1.1 ms low), are 23.5 °C and 45.0 %, and a wrong checksum is false
after a second try; an NEC frame of Wokwi's remote's Power key and its repeat code are received, polled and from the
program's pin event; a keypad's rows go low in turn and a column held low is no key; an HX711 held ready reads 0 in 25
clock pulses, each under 50 µs high, and one never ready says false; and the 1-Wire bus's reset, write and read slots
are timed (below, on all seven chips) and a presence pulse driven after its reset is seen, none without it. On the Uno,
the ESP32-C5 and the CH32V003, where a keypad row's turn and the clock's low phases are long enough for the pin log, a
key held for 20 ms (its column driven low only during its row's turn) is said once after the debounce, and a value is
served to the HX711 a bit in each low phase and read back. What no simulator can do with a schedule is a device that
answers as it goes: a DS18B20 (its read slots after CONVERT T, its scratchpad) and a 1-Wire search, which answer each
read slot within microseconds of its fall; there is no model of one, so the DS18B20's exchanges and the search are
proven on the PC over `FakeOneWire`, and a real bus on a board will be their first run. The DHT11 (a 20 ms start, the
same code) is not run. A real part on a board will be each one's first run there.

What each takes, over the program's own calls of `Pin`, `Interrupts`, `Stopwatch` and `Timing`:

| Part | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Ultrasonic` | 240 | 742 | 292 | 220 | 316 | 320 | 1360 |
| `Dht` | 344 | 846 | 440 | 396 | 552 | 548 (12) | 3191 (1) |
| `OneWire` (with its search) | 2032 | 3048 (1) | 2332 | 2156 | 3444 (16) | 3452 (20) | 5536 (2) |
| `Ds18b20` with its `OneWire` | 3580 (4) | 4562 (1) | 4216 (8) | 4116 | 6112 (20) | 6120 (32) | does not fit |
| `Hx711` | 356 | 952 | 440 | 372 | 460 | 464 | 2160 (1) |
| `IrNec` (polled) | 580 | 1230 | 600 | 592 | 720 | 724 (12) | 1978 |
| `Keypad` | 520 | 688 | 460 | 396 | 792 | 804 (12) | 2391 (1) |

Bytes of flash (of IRAM on the ESP32 and the ESP32-S3, of the SRAM the ESP32-C5 runs its code from), and in parentheses
of RAM where the part adds any (on the ESP32 its constants, which sit in DRAM; on the ESP32-S3 what its DRAM grows by
beyond the code), built as `chipsharp build -t` does on the board's own pins, over the same program's calls without the
part; the tests hold each within about a tenth more. The DS18B20 with its bus does not fit the STM8S103 (10.1 KB with
the program's other calls); the bus alone does.

| Part | What it is | Pins |
|---|---|---|
| `Ultrasonic` | HC-SR04 distance sensor | TRIG, ECHO |
| `Dht` | DHT22 (AM2302) or DHT11 temperature and humidity sensor | DATA, open drain |
| `OneWire` | A 1-Wire bus, with the search for its devices' ROMs | DQ, open drain, 4.7 kΩ to the supply |
| `Ds18b20` | DS18B20 thermometer (a DS1822 too), on a `OneWire` | the bus's |
| `Hx711` | HX711 load-cell (scale) amplifier | PD_SCK, DOUT |
| `IrNec` | 38 kHz IR receiver module, NEC remotes (`NecDecoder`: the protocol alone) | OUT |
| `Keypad` | 4x4 membrane keypad | R1 to R4, C1 to C4 |

### Ultrasonic distance (HC-SR04)

TRIG high 10 µs; the module sends 40 kHz and holds ECHO high for the sound's way there and back, which `Pin.PulseIn`
times: microseconds / 58 is centimetres (the datasheet's), or millimetres by the speed of sound at a temperature
(331.3 + 0.606 × T m/s, halved), in 32-bit integers.

```csharp
var sonar = new Ultrasonic(trigger: 14, echo: 15);
var cm = sonar.Centimeters();                    // 0: no echo within reach (30 ms, about 5 m), or no sensor
var mm = sonar.Millimeters(celsius: 25);         // Microseconds(timeout = 30_000); Ultrasonic.Millimeters(us, celsius)
```

ECHO already high before the trigger (the last echo still running) is 0 at once; leave 60 ms between measurements.
Interrupts stay on (an echo lasts up to 30 ms), so a handler that runs during it adds its time. The HC-SR04's ECHO is
5 V: on a 3.3 V board give it a divider (1 kΩ and 2 kΩ) or use a 3.3 V module (HC-SR04P, RCWL-1601). A struct of 2
bytes. Its size on each chip is in the table above.

### Temperature and humidity (DHT22, DHT11)

One open-drain data line with the module's pull-up. `Read` pulls it low (1.1 ms; a DHT11's 20 ms), lets go, and with
interrupts off times the sensor's answer with `Pin.PulseIn`: 40 bits, each a 1 when its high outlasts the 50 µs low
before it; the five bytes' checksum is checked, and a bad one read once more.

```csharp
var air = new Dht(pin: 15);                      // a DHT22; new Dht(15, dht11: true)
if (air.Read()) Console.WriteLine(air.CelsiusTenths);   // 235: 23.5 °C; HumidityTenths 450; Celsius, Humidity doubles
```

`Dht.Decode(five, dht11, out celsiusTenths, out humidityTenths)` and `Dht.Bit(highMicroseconds)` are the decoding: a
DHT22's tenths in 16 bits, the temperature's top bit its sign; a DHT11's whole units and tenths, bit 7 of the tenths
the sign (the newer ones go below 0 °C). A DHT22 measures every 2 s, a DHT11 every second: a sooner `Read` says what the
last said. The answer's 4 to 5 ms run with interrupts off. The sensors take 3.3 to 5.5 V: power the module from the
board's logic voltage, so its pull-up goes there. A struct of 12 bytes. Its size on each chip is in the table above.

### 1-Wire bus

Maxim's 1-Wire on one pin with a 4.7 kΩ pull-up, for devices with VDD wired (no parasite power): `Reset` and its
presence pulse, write and read slots with `Pin.Low` and `Pin.Release`, each slot with interrupts off; bytes least
significant bit first; the ROM commands; and the search of Maxim's Application Note 187.

```csharp
var bus = new OneWire(pin: 15);
var search = default(OneWireSearch);
while (bus.Search(ref search, out var rom)) { ... }     // each ROM once; its byte 0 the family (0x28: a DS18B20)
bus.Reset(); bus.Select(rom); bus.Write(0x44);          // Skip(), Read(), WriteBit(bit), ReadBit()
```

A slot's short times (a low of at least 1 µs, the read before 15 µs from its start) are made of `Pin.Read` calls, as
many as `Reset` counts in its 480 µs low (a low of about 3 µs, the read about 6 µs after the release but no later than
about 12 µs after the fall, the slot's own three calls counted), so the same code fits a fast chip (a Pico's call is a
tenth of a microsecond) and a slow one. Measured in the simulators (the pin log; each read's time from 64 slots with
the line driven low at known times after their falls; see
[Interrupts off, open-drain lines and pulses](#interrupts-off-open-drain-lines-and-pulses)):

| Chip | Reset's low | Write slot of a 1: low | Of a 0: low | Read slot: low | Read after the fall |
|---|---|---|---|---|---|
| Pico (rp2040js) | 481 µs | 2 to 3 µs | 60 µs | 2 µs | 7 to 8.5 µs |
| Uno (avr8js) | 582 µs | 5 to 6 µs | 69 µs | 4 µs | 6.5 to 7.5 µs |
| CH32V003 (chipsim) | 533 µs | 2.3 µs | 63 µs | 2.25 µs | 4.7 to 6.2 µs |
| ESP32-C5 (chipsim) | 486 µs | 2.9 µs | 61 µs | 2.75 µs | 7.6 to 9.1 µs |
| ESP32 (chipsim) | 492 µs | 3.1 µs | 64 µs | 2.85 µs | 9.5 to 9.8 µs |
| ESP32-S3 (chipsim) | 496 µs | 3.6 µs | 63 µs | 3.3 µs | 9.1 to 11.2 µs |
| STM8S103 (chipsim) | 588 µs | 7.1 µs | 74 µs | 6.6 µs | 10.7 to 11.4 µs |

Every slot lasts 60 µs or more with 6 µs or more high between slots, and a presence pulse driven 30 µs after the
reset's release is seen on all seven.

Two things these runs found, and fixed: the reset worked out its counts after letting go of the line, which took the
STM8S103 (SDCC's 32-bit division) past a device's presence pulse, and the read slot's stretching call came on top of
the slot's own, so the STM8S103 read 19 to 22 µs after the fall, past the 15 µs. Now the counts are worked out while
the line is low, with one division, and the read comes no later than about 12 µs after the fall.

`OneWire.Next<TBus>(ref bus, ref state, out rom)` is the search over any `IOneWireBus` (the PC tests run it over
simulated devices); `OneWire.Valid(rom)` checks a ROM's CRC; a ROM is a `ulong` of its 8 bytes as they come. A struct
of 3 bytes (the search's state 16); its size on each chip, with and without a DS18B20, is in the table above.

### Thermometer (DS18B20)

On a `OneWire`, by its ROM or (with 0) the only device: CONVERT T, then read slots until the sensor says it has done
(750 ms at 12 bits), then READ SCRATCHPAD, its CRC checked and read once more after a bad one.

```csharp
var water = new Ds18b20(bus);                    // new Ds18b20(bus, rom) for one of several
if (water.ConvertAndWait() && water.Read()) Console.WriteLine(water.CelsiusHundredths);   // 2506: 25.06 °C
water.Resolution(10);                            // 9 to 12 bits: 94, 188, 375 or 750 ms a measurement
```

`CelsiusSixteenths` is the datasheet's own number (Table 1: 0x0191 is +25.0625 °C, 0xFC90 -55 °C), its undefined low
bits cleared at 9 to 11 bits; `Celsius` is a double. +85 °C right after power-up is the sensor's value before its first
conversion. Only the CRC is checked, not the reserved bytes, which clones send otherwise. Several at once:
`Ds18b20.Start(ref bus, 0)` starts them all, `Ds18b20.Wait(ref bus, 750)` waits, then each `Read`s its own. A struct of
16 bytes. Its size on each chip, with the bus, is in the table above.

### Load cell (HX711)

The 24-bit converter of scale modules: DOUT goes low when a reading is ready (10 a second), then 25 to 27 pulses on
PD_SCK shift it out and choose the next channel and gain (128, 32 on channel B, or 64), with interrupts off, so that
no high reaches the 60 µs that powers the chip down.

```csharp
var scale = new Hx711(clock: 14, data: 15);      // gain 128; new Hx711(14, 15, gain: 64)
scale.CountsPerUnit = 420;                       // your load cell's counts a gram, from a known weight
if (scale.Tare() && scale.Units(out var grams)) Console.WriteLine(grams);
```

`Read(out raw, timeoutMilliseconds = 200)`, `Average(times, out raw)`, `Offset`, `PowerDown()` and `PowerUp()`;
`Hx711.SignExtend`, `Hx711.Pulses(gain)` and `Hx711.ToUnits` are the arithmetic. A new gain counts from the reading
after. Power the module from the board's logic voltage. A struct of 12 bytes. Its size on each chip is in the table
above.

### Infrared remote (NEC)

A 38 kHz receiver module (VS1838B, TSOP382xx) and the NEC protocol of most small remotes: a 9 ms burst, a 4.5 ms
space, 32 bits (the address, its inverse, the command, its inverse), and repeat codes while a key is held; each time
taken within a quarter. Polled, or from the program's pin event:

```csharp
var ir = new IrNec(pin: 15);
if (ir.Receive(out var address, out var command, out var repeat)) { ... }   // 162: Power, on Wokwi's remote

IrNec.Watch(15);                                                  // or the pin event, the program's own handler:
[Interrupt(Event.Pin)] static void Changed() => IrNec.OnPinChanged();
if (IrNec.TryRead(out address, out command, out repeat)) { ... }
```

`NecDecoder` is the protocol alone, fed bursts and spaces with their lengths (`Feed(burst, microseconds)` says `Frame`
or `Repeat`), touching no pin. A command whose inverse is wrong is no frame; an address without its inverse is extended
NEC (16 bits). The pin-event receiver is one, in static fields. A struct of 16 bytes. Its size on each chip (polled) is
in the table above.

### Keypad (4x4)

Sixteen keys, "123A" "456B" "789C" "*0#D", on eight pins: each row in turn driven low and its four columns read
(inputs with the pull-up), one key at a time (several, or the ghost a rectangle of three makes, are no key), debounced
for 10 ms.

```csharp
var keys = new Keypad(firstRow: 2, firstColumn: 6);   // or its eight pins: (r1, r2, r3, r4, c1, c2, c3, c4)
var key = keys.Read();                                 // a key once, as it is pressed; '\0' otherwise
```

`Update()` and `Pressed` give the key held; `Scan()` the 16 keys as bits; `Keypad.Decode(scan, out row, out column)`
and `Keypad.Key(row, column)` the decoding, and `Update(scan, milliseconds)` the debounce over numbers. Call it every
10 to 20 ms. A struct of 16 bytes. Its size on each chip is in the table above.

### Buses in the simulator

`tools/rp2040-sim/run.mjs` puts simulated devices on the buses (`tools/rp2040-sim/devices`; `devices/catalog.mjs` is
what `tools/avr-sim/run.mjs` shares of them, for the Uno's and the Nano's bus 0: `--i2c 0:0x27=lcd1602`, `--spi 0=74hc595@D10`; chipsim
has them in C#, for the STM8S103, the ESP32-C5, the CH32V003, the ESP32 and the ESP32-S3: `chipsim ch32v003 Name.bin
--i2c 0:0x27=lcd1602 --spi 0=74hc595@PC4`), and prints what the buses do with the pin changes:

| Option | Device |
|---|---|
| `--i2c 0:0x68=mpu6050` | An MPU-6050 at 0x68 on I2C0: `WHO_AM_I` 0x68, asleep until woken, a still board's measurements |
| `--i2c 0:0x76=bmp280` | A BMP280 with the datasheet's example calibration and readings (25.08 °C) |
| `--i2c 1:0x50=stuck` | A device that holds the clock low once addressed: the transfer gives up |
| `--spi 0=74hc595@17` | A 74HC595 on SPI0, its latch on GPIO 17: its outputs reported like pins (`SPI0 74HC595 Q3 high`) |
| `--spi 0=loopback`, `--spi 1=loopback@13` | RX wired to TX: every byte comes back (with a pin: only while it is low) |
| `--i2c 1:0x27=lcd1602`, `--i2c 0:0x3f=lcd2004` | A 16x2 (20x4) character LCD on a PCF8574 backpack: an HD44780 in 4- and 8-bit mode with its instructions, its DDRAM and its busy times, printing what it shows (below) |
| `--i2c 1:0x68=ds1307`, `ds1307@2026-11-27T18:00:00`, `ds1307@halted` | A DS1307 real-time clock: its registers, RAM and clock-halt bit, counting with the simulated time from the PC's local time, from a date, or halted as a new one is; a write of the time prints `DS1307 0x68 set to 2026-11-27 18:00:00 (Friday, day 6), running` |

An address without a device does not answer. Each I2C transfer is a line, `I2C0 0x68 write 3b, read 20 00 f0 ...`
(a comma for a repeated start) or `I2C0 0x50 write: no answer`; each new clock a line too, `I2C0 100000 Hz`,
`SPI0 mode 0, 992063 Hz`.

A simulated LCD prints its screen once it settles (5 ms after the last write to it, at most 50 ms after the first)
and only when it changed: a line per row, between bars, with the backlight and the display's on or off when they
change (the example, `--i2c 1:0x27=lcd1602`):

```
[    5.034 ms] LCD 0x27 backlight on
[    5.034 ms] LCD 0x27 display off
[   64.050 ms] LCD 0x27: |Hello, ChipSharp|
[   64.050 ms] LCD 0x27: |count 0         |
[ 1064.160 ms] LCD 0x27: |Hello, ChipSharp|
[ 1064.160 ms] LCD 0x27: |count 1         |
```

A write that comes while the HD44780 is busy (the datasheet's 37 us, 1.52 ms for a clear, 40 ms after power-up) is
lost, as on a real one, and is a line too: `LCD 0x27 busy: lost a write 0.912 ms into power-up (40.000 ms)`.

### Serial ports, analog inputs and PWM in the simulator

`tools/rp2040-sim/run.mjs` plays the other end. `--send "0=led on\r@100ms"` sends text to UART0's RX (or UART1's, with
`1=`), byte after byte at the port's speed, with `\r`, `\n`, `\t`, `\\` and `\xHH` for those bytes, and prints UART1's
output as it does UART0's. `--adc 26=1.65V` sets an analog input (or `27=2048`, a reading; `temp=30C`, the temperature,
27 C unless given), from the start or `@` a time. A PWM output is printed as it is measured from its edges, when a
period differs from the one before, rather than edge by edge:

```
[    2.033 ms] GPIO15 PWM 1000.00 Hz, duty 25.00% (250.00 us high)
[  302.532 ms] GPIO15 PWM steady low
```

## Interpreter mode (experimental)

`--engine interpreter` builds a program as **ChipSharp bytecode** run by a small VM in C (`src/ChipSharp.Runtime.Vm`,
see [Bytecode](#bytecode)), linked with the chip's own runtime: the same hardware contract, the same runtime functions,
the same layout of every object, so the program prints what its native build prints. The backend conformance suite
runs every corpus program through it on the PC (`host-vm`, and the reference VM: `host-bytecode`), the ESP32-C5
(`esp32c5-devkitc+vm`), the Uno (`uno+vm`) and the STM8S103 (`stm8s103-board+vm`), each with a list of what the chip
does not take and why; the Pico runs every sample through it.

**The verdict, measured: it does not make bigger programs fit, so it stays an experiment.** The measurement command
(see [Measurements](#measurements); its summary is
[tests/ChipSharp.Tests/Measurements/baseline-interpreter.md](tests/ChipSharp.Tests/Measurements/baseline-interpreter.md))
built and ran every corpus program and example both ways on every chip:

| Chip | The VM's fixed cost (flash) | An interpreter build is the smaller | Slower (compute cycles, geometric mean) | Programs that fit natively and not with it |
|---|---:|---|---:|---:|
| Pico | 7.6 KB | never | 6.8× | 0 |
| ESP32-C5 | 7.4 KB | never | 15.2× | 0 |
| CH32V003 | 7.2 KB | never (from 85 KB of native program, five times its flash) | 7.6× | 17 |
| Uno | 9.7 KB | from 16 KB of native program (none such fits it natively) | 8.4× | 9 |
| STM8S103 | 5.2 KB | from 13 KB of native program (none such fits it natively) | 9.5× | 37 |

- **A fixed cost of 5 to 10 KB of flash**: the VM and its glue, with the handlers of the program's own opcodes only.
  The bytecode never pays it back on the Pico, the ESP32-C5 or the CH32V003: with the image's tables and constants it
  takes no less flash than the program's native code (on those chips the difference grows with the program, the
  summary's slope), so an interpreter build is never the smaller. On the Uno and the STM8S103 it would be, from
  programs of 16 and 13 KB of native code on, which do not fit those chips natively either.
- **6.8 to 15 times slower** (compute cycles, geometric means per chip), and more RAM: the VM's stack and the statics
  it keeps for the program. 63 programs that fit natively no longer fit with it; none that is too big natively fits.

**What it is for: live upload on the big chips.** A firmware for live upload (`--live-loader`) is flashed once: the
chip's live loader (`chipsharp_live.c`), a VM with every opcode, a thunk for every runtime function of the stable list
(`BytecodeAbi`, ABI 3) and the program built into it. From then on `chipsharp run --live` uploads each build of the
program over the console's serial line, a few seconds for a program of some KB, without flashing again: the loader
keeps it in flash (two slots, the one before kept until the new one is whole), checks it and runs it; the program
built in runs until the first upload. That is the Pico (2 MB of flash: the firmware takes some 140 KB of it), in
rp2040js, and the ESP32-C5, in chipsim (its firmware's heap is 96 KB, `"vm": { "liveHeap" }` in `esp32c5.json`, as
the whole runtime is in its SRAM): the tests build every example of both as such a firmware and upload the next one
into it while it runs. The CH32V003 and the STM8S103 have the loader, but a VM for any program does not fit their 16
and 8 KB of flash (108 and 69 KB); the Uno keeps an upload in RAM, where the AVR's VM cannot read its image, so it
has none.

```powershell
chipsharp flash --engine interpreter --live-loader -t pico Blink.dll   # once: the firmware, with Blink built in
chipsharp run --live -t pico Blink.dll                                 # then: upload, run, and again at each build
chipsharp build --emit bytecode -t pico Blink.dll                      # the bytecode alone (Blink.csbc), which run takes too
```

`chipsharp run` finds the board's port (or `--port COM5`), says hello to the loader (a clear message when the firmware
has none), uploads the program (not again when it is the one the board runs, unless `--always`) and shows its console;
with `--live` it uploads again each time the `.dll` or `.csbc` changes. A program that uses pin, timer or uart events
runs its handlers in the firmware too (the functions their interrupts' entries call first are ABI 3's); the program's
delays and `Console.Read` poll the loader, so an upload comes through whatever the program before is doing.

Limits:

- Slower and bigger than native code, above; on the Uno and the STM8S103 most programs that fit natively do not with
  the VM (`BackendSkips` lists each), and the STM8S103's VM refuses a program that computes with `double` (SDCC's is
  32-bit) where native code would too.
- An upload is refused, and the program before runs on, when the firmware cannot run it: a later ABI (re-flash the
  firmware), a runtime function its runtime has not, more statics (4 KB), constant data with addresses (4 KB) or static
  references (64) than it keeps room for. The stable list's 316 functions are append-only: an image says the lowest ABI
  whose list has all it calls, and a firmware runs that ABI and every earlier one; 226 have a signature
  (`BytecodeAbiSignatures`, from the corpora's and the examples' calls) and so a thunk in the firmware.
- The console is shared: the loader takes the frames out of it (they start with a byte UTF-8 text never has), the
  program reads the rest. A program that opens the console's UART as a `Uart` port itself takes the loader's line away.
- An event the program before started and the one now running does not handle is cleared when it comes (a timer is
  stopped); the pins it set stay as they are.
- A program that fails stops the chip, as natively (`try`/`catch` is not there yet): the loader is not heard until a
  reset, which starts the upload it keeps again, so one that fails at once needs the firmware flashed again.

## The chipsharp command

| Command | What it does |
|---|---|
| `chipsharp build <program.dll> [-t <target>] [-o <folder>] [--keep] [--verify-heap] [--no-cache] [--quiet-notes] [--emit bytecode] [--engine native\|interpreter] [--live-loader]` | Compiles the program for a target (default `host`) into `chipsharp-output\<target>\` (or `-o`): prints the file (`.exe`, `.uf2`) and what it takes of the chip. `--keep` also writes the TIR (`.tir`) and LLVM IR (`.ll`) there, and for a chip the `.elf`. `--emit bytecode` writes the program as ChipSharp bytecode for the target instead, `<program>.csbc` (with `--keep` its disassembly too), see [Bytecode](#bytecode). `--engine interpreter` (or a target's `"engine"`) builds the firmware the VM runs: the chip's runtime, the VM with the handlers of the program's opcodes only and the bytecode in flash; the report gives the VM's and the bytecode's bytes apart (`VM 2.1 KB, bytecode 126 bytes`). `--live-loader` with it: a firmware for live upload (`chipsharp run`): the chip's live loader and a VM for any program (every opcode, the runtime's functions by the stable lists' indexes); see [Interpreter mode](#interpreter-mode-experimental) |
| `chipsharp flash <program.dll \| image> -t <board> [--port <port>]` | Puts the program onto a board with its target's flasher: a `.dll` is built first (as `build` does, with its options), an image (`.hex`, `.uf2`) is flashed as it is. The Uno: avrdude through its USB port (`--port COM5`, or the one serial port that looks like an Arduino's); the Nano: the same, at its bootloader's speed (`-t nano` 115200 baud, `-t nano-old-bootloader` 57600); the Pico: a copy to its `RPI-RP2` drive (or `--port E:\`); the PFS154: easypdkprog, in the Easy PDK programmer (`--port COM7`, or the one port with its USB ids); the STM8S103: stm8flash, through an ST-LINK (`--port` its serial number); the CH32V003: wlink, through a WCH-LinkE (`--port` its index or serial number); the ESP32-C5, the ESP32 and the ESP32-S3: esptool, the ROM-direct `Name.rom.bin` at the chip's boot offset (`0x2000`, `0x1000`, `0x0`), through the board's USB port (`--port COM6`, or the one with the chip's own USB Serial/JTAG or a USB-to-UART bridge's USB ids) |
| `chipsharp run <program.dll \| program.csbc> -t <board> [--port <port>] [--live] [--always]` | Uploads the program's bytecode (a `.dll` is built to it first, as `build --emit bytecode` builds it) to a board with the interpreter firmware for live upload on it (`flash --engine interpreter --live-loader`), runs it and shows its console until Ctrl+C; `--live` uploads it again each time its file changes, `--always` even when the board runs it already. See [Interpreter mode](#interpreter-mode-experimental) |
| `chipsharp check <program.dll> [-t <target>] [--details] [--quiet-notes]` | Whether ChipSharp compiles the program (for that target), and the methods it uses; if not, each feature it does not compile yet, where, and what to write instead. `--details`: every place on a line of its own, and every library method it can call |
| `chipsharp tir <program.dll> [--method Type.Method] [-t <target>]` | The program in TIR, after the whole-program pass |
| `chipsharp il <program.dll> [--method Type.Method]` | The IL of each method, ildasm style |
| `chipsharp disasm <program.csbc>` / `chipsharp run <program.csbc>` | A bytecode image as text: its tables, then each method's instructions; and an image for the PC run in the reference VM |
| `chipsharp targets list` / `chipsharp targets show <name>` | The targets, and one target with everything it inherits merged in |

| Environment variable | Meaning |
|---|---|
| `CHIPSHARP_LLVM_BIN` | The folder with clang, ld.lld and llvm-dlltool (default: `C:\Program Files\LLVM\bin`, then the PATH) |
| `CHIPSHARP_CLANG` | clang itself |
| `CHIPSHARP_TARGETS` | Another folder of target files (or `--targets <folder>`) |
| `CHIPSHARP_CACHE` | Where the build cache lives (default: `%LOCALAPPDATA%\ChipSharp\cache`) |
| `CHIPSHARP_NARROWING` | `on` or `off`: [narrowing](#narrowing) for every target, whatever its file says (to compare a program's results with and without it) |
| `CHIPSHARP_ZIG` | Zig (`zig.exe` or its folder), for the Uno and the Nano (default: `D:\Tools\zig\zig.exe`, then the PATH) |
| `CHIPSHARP_AVRDUDE` | avrdude (`avrdude.exe` or its folder), for `flash -t uno` and `-t nano` (default: the PATH, then the Arduino IDE's copy) |
| `CHIPSHARP_SDCC` | SDCC (`sdcc.exe` or its folder), for the Padauk and STM8 chips (default: `C:\Program Files\SDCC\bin`, then the PATH) |
| `CHIPSHARP_EASYPDKPROG` | easypdkprog (`easypdkprog.exe` or its folder), for `flash -t pfs154-bare` (default: the PATH, then `D:\Tools\easypdkprog` and the usual install folders) |
| `CHIPSHARP_STM8FLASH` | stm8flash (`stm8flash.exe` or its folder), for `flash -t stm8s103-board` (default: the PATH, then `D:\Tools\stm8flash`, then sduino's copy) |
| `CHIPSHARP_WLINK` | wlink (`wlink.exe` or its folder), for flashing a CH32V003 board (default: the PATH, then `D:\Tools\wlink`, then Cargo's bin) |
| `CHIPSHARP_MINICHLINK` | minichlink (`minichlink.exe` or its folder), for a board file that names it (default: the PATH, then `D:\Tools\minichlink`) |
| `CHIPSHARP_ESPTOOL` | esptool (the program or its folder), for flashing the ESP32-C5, the ESP32 and the ESP32-S3 (default: the PATH, then `D:\Tools\esptool\Scripts`, then `py -m esptool`) |
| `CHIPSHARP_ESP_CLANG` | Espressif's clang (or its `bin` folder), for the ESP32 and the ESP32-S3, whose Xtensa the installed LLVM lacks (default: `D:\Tools\esp-clang\esp-clang\bin`) |

**Notes.** `build` and `check` write a note on standard error (`note: ...`) where a program uses one of .NET's
culture-sensitive text methods (`CompareTo`, `string.Compare(a, b)`, `StartsWith(string)`, `ToUpper()`, `Parse`,
floats as text, ...), whose result in .NET depends on the PC's language settings while ChipSharp's does not (see
Known differences); each note says what to write to get the same result everywhere. `--quiet-notes` leaves them out.

**Build cache.** `build` compiles each source file (the runtime's C, the program's `.ll`) once for a given clang, its
flags and its text, and keeps the object in `%LOCALAPPDATA%\ChipSharp\cache` (or `CHIPSHARP_CACHE`): the runtime is
compiled once, and later builds only link it (a Pico blink: about 1.5 s before, 0.5 s with a warm cache). Parallel
builds share it safely, and it trims itself past 512 MB. `--no-cache` compiles everything; deleting the folder is
always safe.

## Samples and examples

**`samples/`** holds small programs, one per feature, each with the output .NET gives (`<Name>.expected.txt`, made by
`samples\update-expected.ps1`). The tests run each one on the PC and on the simulated Pico and compare. Flash and RAM on
the Pico:

| Sample | Shows | Pico |
|---|---|---|
| `Square`, `Arithmetic`, `BitOps`, `Comparisons`, `Unsigned`, `IfElse`, `ForLoops`, `WhileSum`, `ShortCircuit`, `Primes`, `Gcd`, `Fibonacci`, `FactorialLong` | The basics: arithmetic, loops, recursion | 1.6 to 3.6 KB, 16 bytes of RAM |
| `FloatMath`, `Logit`, `Projectile` | `float` and `double` bit for bit like .NET; structs of floats with operators | 3.5 to 8.7 KB |
| `MathFunctions` | `Math` and `MathF`: a projectile (trigonometry, `Pow`), a pendulum (`Sqrt`, `Exp`, `Log`), a thermistor (`Log`, `Pow`, `Clamp`), decibels (`Log10`) and a compass (`MathF.Atan2`), rounded for a display by every `MidpointRounding` | 43.6 KB, no heap |
| `Structs`, `VendingMachine`, `StaticFields` | Structs, enums, `ref` and `out`; a state machine; static fields and constructors | 2.9 to 3.2 KB |
| `Arrays`, `LookupTables`, `Spans` | Arrays on the stack; a 7-segment table in flash and a buffer in RAM; a sensor's packet read with spans, `BinaryPrimitives` and `MemoryMarshal` | 3.5 to 7.7 KB |
| `TrafficLights`, `PrintedText`, `TimeSpans`, `Generics` | Fixed text; text built and printed with no string made; `TimeSpan`; generics over values and generic math | 4.6 to 8.5 KB, no heap |
| `Classes`, `HeapArrays`, `Shapes` | Objects, a list and a tree; arrays on the heap; virtual methods, interfaces and type tests | 11.6 to 13.4 KB + heap |
| `Text`, `Records`, `Boxing` | Commands read as text from a serial line; records and a `StringBuilder` report; values as objects | 17.5 to 23.4 KB + heap |
| `Tuples` | A crossroads' readings as tuples: the busiest lane and a summary returned together, a light switched on `(light, waiting)`, a grid keyed by `(row, column)`, collection expressions of lanes and of their names | 28.1 KB + heap |
| `GenericClasses`, `Delegates`, `ArrayMethods`, `Collections` | Generic classes; callbacks, closures and events; `Array.Copy`, `Sort`, `Resize`; `List`, `Dictionary`, `Queue`, `Stack` | 13.8 to 36.6 KB + heap |

**`examples/`** holds projects for the Pico (`pico-*`), the Arduino Uno (`uno-*`), the Arduino Nano (`nano-*`), the
Padauk PFS154 (`pfs154-*`), the STM8S103 board (`stm8-*`), the ESP32-C5 (`esp32c5-*`), the CH32V003 (`ch32v003-*`), the
ESP32 (`esp32-*`) and the ESP32-S3 (`esp32s3-*`), each a `.csproj` that references `ChipSharp.Hardware`, built with
`dotnet build -c Release` and then `chipsharp build bin\Release\net10.0\<Name>.dll -t pico` (or `-t uno`, `-t nano`,
`-t pfs154-bare`, `-t stm8s103-board`, `-t esp32c5-devkitc`, `-t ch32v003-evt`, `-t esp32-devkitc`,
`-t esp32s3-devkitc`) in its folder. The Pico's:

| Example | What it does | Pico |
|---|---|---|
| `pico-blink` | Blinks the LED with a delay loop | 1.1 KB, 8 bytes of RAM |
| `pico-timer-blink` | Blinks the LED from a timer interrupt, while `Main` does nothing | 1.3 KB, 16 bytes of RAM |
| `pico-button` | A button on GPIO 15 toggles the LED through a pin interrupt | 1.3 KB, 8 bytes of RAM |
| `pico-traffic-light` | Two lanes of traffic lights (GPIO 16 to 21), a step countdown on a 7-segment display (GPIO 2 to 8), the lane's turn on another (GPIO 9 to 15), and a button on GPIO 22 that cuts a green short; the countdown over UART0. No heap: static methods, arrays passed down, a `ref` parameter, a `volatile` flag set by the interrupt | 5.7 KB, 20 bytes of RAM |
| `pico-traffic-light-m3` | The same lights, displays, button and output, written with classes (`Lane`, `SevenSegment`, `Crossing`), a `List<Lane>`, an enum, a table of steps and an event | 17.3 KB, 1.1 KB of RAM + heap |
| `pico-i2c-mpu6050` | Reads an MPU-6050 accelerometer and gyroscope over I2C (GPIO 4 and 5): its `WHO_AM_I`, then its acceleration, rotation and temperature twice a second, taken apart with `BinaryPrimitives`, over UART0. No heap | 8.8 KB, 40 bytes of RAM |
| `pico-spi-shift-register` | Counts on a 7-segment digit through a 74HC595 shift register over SPI: three pins (GPIO 17, 18, 19) for eight segments. No heap | 6.0 KB, 24 bytes of RAM |
| `pico-i2c-lcd1602` | A title and a count, once a second, on a 16x2 character LCD on an I2C backpack (I2C1, GPIO 26 and 27) with `ChipSharp.Components`' `Lcd`. No heap | 7.6 KB, 60 bytes of RAM |
| `pico-seven-segment` | Counts from 0 to 9, once a second, on a 7-segment display on GPIO 2 to 8 with `ChipSharp.Components`' `SevenSegment`, and over UART0. No heap | 3.4 KB, 16 bytes of RAM |
| `pico-clock` | The date and the time on a 16x2 LCD, once a second, set from a DS1307 real-time clock at start-up (or from a date when there is none) and kept by the Pico's clock: `Clock.Start`, `DateTime.Now`, `TryFormat` into a span for `Lcd.Line`; both on I2C1 (GPIO 26 and 27). No heap | 18.7 KB, 88 bytes of RAM |
| `pico-uart-echo` | A command prompt on the console: `led on`, `led off` and `status` read with `Console.ReadLine` and a `switch` on the line, anything else answered with what was typed | 16.3 KB, 1.2 KB of RAM + heap |
| `pico-adc-pwm` | A potentiometer on GPIO 26 sets the brightness of an LED on GPIO 15 through 1 kHz PWM, and each change of 0.1 V goes to the console. No heap | 10.5 KB, 128 bytes of RAM |
| `pico-servo` | A servo on GPIO 22 sweeps from 0 to 180 degrees and back with 50 Hz pulses of 1 to 2 ms. No heap | 6.1 KB, 116 bytes of RAM |
| `pico-sd-log` | A data logger: once a second a potentiometer's reading on GPIO 26 appended to `LOG.TXT` on an SD card on SPI0 (GPIO 16 to 19) with `ChipSharp.Components`' `SdCard` and `Fat`, the file closed after each line; its README has the wiring, and its `diagram.json` a `wokwi-microsd-card`, not tried in Wokwi. No heap | 20.2 KB, 40 bytes of RAM |

The Arduino Uno's examples (the blink, the button, the serial port, a traffic light with an LCD, a clock, a servo) are
in [Examples for the Uno](#examples-for-the-uno), the Arduino Nano's eight (the Uno's seven, the same C#, and
`nano-analog`, which reads A6 and A7) in
[Examples for the Nano](#examples-for-the-nano), the Padauk PFS154's (`pfs154-*`: the blinks, the button, a PWM
fade, a traffic light) in [Examples for the PFS154](#examples-for-the-pfs154), the STM8S103 board's (`stm8-*`: the
blink, a serial prompt, a traffic light, an LCD, a PWM fade) in
[Examples for the STM8S103 board](#examples-for-the-stm8s103-board). The ESP32-C5's eight (`esp32c5-*`: the blink, a button on the
pin event, a serial prompt, a timer blink, a traffic light with classes, the Pico's LCD traffic light unchanged, a
servo and a DS1307 and LCD clock) are in [Examples for the ESP32-C5](#examples-for-the-esp32-c5), the CH32V003's nine
(`ch32v003-blink`, `-button` on the pin event, `-timer-blink`, `-serial`, a prompt, `-clock`, `-traffic-light`,
`-lcd` with a knob, `-servo` and `-lcd-clock` with a DS1307; 1.7 to 11.1 KB of flash, 44 to 100 bytes of SRAM) in
[Examples for the CH32V003](#examples-for-the-ch32v003), the ESP32's nine (`esp32-blink`, `-button` on the pin event,
`-serial`, a prompt, `-timer-blink`, `-classes`, a traffic light with classes, `-traffic-light`, LEDs only and no heap,
`-servo`, `-lcd-clock` with a DS1307 and `-lcd-traffic-light`, the Pico's LCD traffic light unchanged; 3.7 to 28.1 KB of
IRAM) in [Examples for the ESP32](#examples-for-the-esp32), and the same nine for the ESP32-S3
(`esp32s3-*`, on its pins and both its console ports; 3.8 to 28.5 KB of code) in
[Examples for the ESP32-S3](#examples-for-the-esp32-s3).

The samples that need neither a heap nor a `double` also build for the PFS154 and the STM8S103 when they fit, and
`chipsim` runs them (the backend conformance suite checks each against .NET's output); those that need no heap build
for the CH32V003 too, but `samples/MathFunctions` (44.0 KB of its 16), and run in `chipsim ch32v003` the same way.

The traffic lights, the bus examples, the 7-segment counter, the clock, the command prompt, the knob and the servo have a
`diagram.json` for Wokwi with the whole circuit, wired directly (Wokwi needs no resistors): common-cathode displays,
the button between GPIO 22 and 3V3, the potentiometer between 3V3 and GND, the servo on VBUS, the LCD in I2C mode and the DS1307 on
3V3, UART0 on the serial monitor (where the prompt's commands are typed); so do the Uno's. With the button pressed at
2.5 s, both traffic lights print, and so does the Uno's (`examples/uno-traffic-light`, line for line):

```
road : 1
    green 4
    green 3
    green 2
lane : 1 interrupted, move to lane 2
    yellow 1
    red 2
    red 1
road : 2
    green 4
    ...
```

## Tests

While working, run the tests the change needs; before merging into a `main` that has moved since the branch left it,
run them all:

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\test.ps1          # the tests the changes need, and the smoke tests
powershell -ExecutionPolicy Bypass -File .\tools\test.ps1 -Full    # every test
```

`tools\test.ps1` builds ChipSharp (Release), picks the tests and runs them with `dotnet test`, showing a line for each as
it ends (`PASS` with its time, `FAIL` with the message, `SKIP`, `HANG`) and the counts at the end; its exit code is the
tests' (0, 1 when a test failed, 3 when one hung) or the build's. It prints what it picked and the `dotnet test` it runs.

- **`-Changed`** (the default): the files changed since the branch left `main` (committed or not; `-Base origin/main`
  for another base), each mapped to the tests it needs by the table in `tools\test-map.json`, and the smoke tests (the
  hardware contract, the targets and chips, the parts' registry, a few PC programs and the map's own checks: under a
  minute). A chip's runtime runs that chip's tests everywhere, an example its tests, a target file its chip's, a test
  file its group and the groups that use what it declares; what every program goes through (the frontend, the IR, the
  library, the hardware API, the build, the targets, the llvm code generator, the PC's toolchain and runtime, the
  tests' shared helpers) runs every test, and so does a file no rule names; a document runs the smoke tests only.
  `-Explain` shows how each file maps, and the commands, without running anything.
- **`-Area esp32c5,sdcc`**: the tests whose group or name contains one of the texts (the same as
  `$env:CHIPSHARP_FILTER = "esp32c5|sdcc"`).
- **`-Full`**: every test.
- `--list`: the tests it would run, one a line, and how many (nothing built or run).
- `--progress`: a live line with a bar, the share done, tests a second, the time left, the counts so far and the test
  running longest (in place on a terminal, a line a minute when redirected).
- `--failures-only`: only the `FAIL`, `HANG` and `SKIP` lines and the summary.
- `--failures-file test-output/fails.txt`: the header, the `FAIL` and `HANG` lines and the summary also go to the file as
  they happen (`test-output\` is where the runs write, `dotnet test`'s own output too; git ignores it).
- `$env:CHIPSHARP_TIMEOUT = 300`: a test still running after that many seconds (900 by default here) is a `HANG` line,
  and the run stops.

Every test has a group: the folder of `tests\ChipSharp.Tests` it is in (`Esp32c5`, `Conformance`, `Backends`, `Sdcc`,
`Lowering`, ...; `Targets` and `Components` for the few at its top), which the lines write first in lower case, then
what the test checks and a theory case's values: `esp32c5: Each program prints over UART0 what dotnet prints
("Square")`. `CHIPSHARP_FILTER` keeps a test whose name or class contains one of its texts, ignoring case: `esp32c5`
keeps the esp32c5 group and every test on the ESP32-C5 elsewhere (the conformance and backend cases on
`esp32c5-devkitc`, chipsim's ESP32-C5), `sdcc` the SDCC group and every test that names SDCC, `il:` the il group alone.
Plain `dotnet test` honours the same variables (`$env:CHIPSHARP_FILTER = "esp32c5"; dotnet test -c Release
--no-build`), and each test has its group as the trait `Group` (`dotnet test --filter Group=avr`). A test in a new
folder, a new project, example, target, chip or sample, or a test class the table names taken away, fails the runner's
tests until `tools\test-map.json` knows it.

Every test, without the script:

```powershell
dotnet build -c Release
dotnet test -c Release --no-build
```

The 7,059 tests (the runner's count; all of them took about 8 minutes on 16 processors, the build cache warm, when they
were 4,962; the smoke tests about 20 seconds, one chip's, `-Area esp32c5`, about 2 minutes) check each stage on its own (reading IL, the
whole-program pass, TIR, the LLVM code, linking, the `.uf2` and the `.hex`), then compile C# programs and run them: on
the PC, on the simulated Pico and on the simulated Uno, comparing what they print, byte for byte, with what .NET prints
for the same program; the library code (collections, `StringBuilder`, sorting, `TimeSpan`, `DateTime` and its formats)
runs next to .NET's own on thousands of random operations, and the math functions on hundreds of thousands of values,
computed both with the PC's float hardware and in software as the Pico computes them. The PC tests need LLVM; the Pico
tests also need Node.js and `npm ci` in `tools\rp2040-sim` (the Uno's, Zig and `npm ci` in `tools\avr-sim`; the ESP32's
and the ESP32-S3's, Espressif's LLVM, and Espressif's QEMU for those that run in it), and are skipped, saying why,
without them. The example projects are built with `dotnet build` and `chipsharp build` and run in the simulators, with
what their circuits would give them: the traffic lights with the button pressed, the clocks with a simulated LCD and
DS1307, the servo with a knob turned; and their Wokwi circuits are checked, wire by wire.
`chipsharp flash` runs no real tool in the tests: avrdude, easypdkprog, stm8flash, esptool, wlink and minichlink are
batch files that keep the command line they were given and print what the real ones print (their failures included),
the serial ports, ST-LINKs and WCH-LinkEs are records as the registry would give them, and the Pico's drive a folder.
The SDCC chips' tests build hand-written C and assembly for the PFS154 and the STM8S103 with SDCC (skipped without it)
and compare the `.hex` and the memory report with SDCC's own map; the PFS154's runtime tests build C# for it and run it
in `chipsim` (a blink, a button, the timer event, PWM, the clock). The hardware contract's tests keep its header, its
C# list, the frontend and every chip runtime in step; the conformance suite runs the same C# programs on every chip's
simulator (the Pico's, the Uno's, the ESP32-C5's, the CH32V003's, the ESP32's, the ESP32-S3's, the PFS154's and the
STM8S103's, and its console's cases on the ESP32 and the ESP32-S3 in Espressif's QEMU too); the chip
descriptions' tests read them and the RP2040's SVD, compile the headers made from them with SDCC and clang, and fail
when the kept ones are out of date (`CHIPSHARP_REGENERATE=1` writes them). On `chipsim`, every form of every
instruction SDCC's assemblers encode is decoded to its length (and the STM8's to its listed cycles), the flags of each
core's ALU are checked an instruction at a time, and C programs run: the arithmetic of every width through SDCC's
helpers (each result compared with C's), the timers' interrupts and PWM to the microsecond, inputs on a timeline, UART1
both ways, and the ways a run stops. The C code generator's tests run every sample, and programs of every operation on
the values where C and C# part ways, through `host-c` and `host` against C#, and compile and link the C for both chips
with SDCC. The backend conformance suite runs every program of every corpus through every backend, on the PC, on
both simulated SDCC chips (see [PFS154 and STM8S103](#pfs154-and-stm8s103-through-c-and-sdcc)), on the simulated
ESP32-C5, on the simulated CH32V003 (see [What runs on the CH32V003](#what-runs-on-the-ch32v003)) and on the ESP32 and
the ESP32-S3, simulated and in Espressif's QEMU (see [What runs on the ESP32 and the
ESP32-S3](#what-runs-on-the-esp32-and-the-esp32-s3)), and measures what narrowing saves on the SDCC chips.
The SDCC chips' float routines are checked against .NET on the PC, a million random values for each, and on the
simulated STM8 in chipsim and in uCsim (see [Floats on the two chips](#floats-on-the-two-chips)).

The simulator, rp2040js 1.4.1, has one known fault: it sets the overflow flag of `SBCS` wrong when the borrow takes the
subtrahend to 0x80000000, so a comparison of extreme `long` values, such as `long.MaxValue` with `long.MinValue`, gives
the wrong answer on the simulated Pico only (a real RP2040 and the PC are right). The Pico tests leave those values to
the PC tests.

The Uno's, avr8js 0.21.1, ends a fast PWM pulse one count of its timer early (at OCR, where the ATmega328P ends it at
OCR + 1), and moves a timer's edge by a clock cycle when the program reads the timer at its count; the Uno's PWM tests
allow for both. Its TWI takes no time on the bus: the I2C transfers' timing is the program's own.

### Espressif's QEMU: the ESP32 and the ESP32-S3

The Xtensa chips' CPU, ROM, boot and UARTs are checked in a simulator ChipSharp did not write: Espressif's QEMU
(`qemu-system-xtensa`, machines `esp32` and `esp32s3`, with the chips' ROM images; `CHIPSHARP_ESP_QEMU`, the PATH or
`D:\Tools\esp-qemu\qemu\bin`), run by `tests/ChipSharp.Tests/Qemu/XtensaQemu.cs` (`-Area qemu` runs its tests and every
test that runs in it). The tests' own programs are C built with esp-clang (`CHIPSHARP_ESP_CLANG` or
`D:\Tools\esp-clang\esp-clang\bin`); without QEMU or esp-clang they are skipped, saying why.

- **Loading.** An ELF whose segments are all in the chip's RAM QEMU loads itself (`-kernel`: no ROM, the CPU starts at
  the entry with the reset state, a1 not set), which is quick; anything else is a flash image the chip's ROM boots: a
  full one (2, 4, 8 or 16 MB, as `esptool merge-bin` makes it) or an ESP image, which the runner puts at the ROM's boot
  offset (0x1000, 0x0). QEMU ships no ESP-IDF bootloader, so `Name.rom.bin` is what boots there on its own; `Name.bin`
  boots behind the prebuilt ESP-IDF bootloaders the image tests bring (see [The two images and the
  boot](#the-two-images-and-the-boot)).
- **The console.** The three UARTs are sockets both ways (bytes sent reach the receiver at their simulated time); a
  breakpoint at the ELF's entry marks where the program's output starts, what UART0 said before being the ROM's
  (`rst:0x1 (POWERON_RESET),boot:0x12 ...`, `entry 0x...`). QEMU sends a byte at once, whatever the baud rate. The S3's
  USB Serial/JTAG is a stub that reads 0 there: the S3's console writes UART0 too, and its USB half, finding no host,
  drops its bytes after 50 ms.
- **The stops**, as the hardware contract has them, through QEMU's gdbstub: breakpoints at the WAITIs of
  `chipsharp_halt` (found by decoding it, and what it calls, CALLn or L32R and CALLXn) end the run as finished when
  nothing can wake the CPU there: the WAITI masks the interrupts (level 5 or more), INTENABLE is 0, or, events running
  on, the CPUs sleep there with no timer set; at the BREAKs of `chipsharp_halt_failure` as failed when PS.INTLEVEL is
  below the debug level 6 (a BREAK at level 15 is passed over, on the chip as in QEMU, and the runner says so); a reset
  (a watchdog, `RTC_CNTL` SW_SYS_RST) ends QEMU (`-no-reboot`).
- **Time.** `-icount shift=2,align=off,sleep=off`: 4 ns of QEMU's time an instruction, the same instructions every
  run; a CPU in WAITI skips to its next timer, and with none the run ends at once (asleep for good). The limit is
  simulated time from the entry (QMP's instruction count, read every 20 ms), and a wall clock limit (3 minutes) stands
  behind it. The S3's QEMU runs its APP CPU from reset, which would count in that time: the runner parks it in a WAITI.
  Loops that read registers are slow under `-icount` (the ESP32's ROM spends about 300 ms of QEMU's time on its way to
  the program, 75 million instructions at shift 2, some 10 s): its flash boots are run at shift 6.
- **What QEMU does not model** (the cases that need it run in chipsim's Xtensa core): GPIO (only the strapping
  register: a pin driven reads 0 and its level is seen nowhere), the IO MUX, the ADCs and touch, RMT, PCNT, I2S, the RTC
  watchdog; on the S3 also I2C, SPI2/3, LEDC, MCPWM, USB (reads 0, writes dropped). It models the CPUs, the ROMs, the
  flash and its cache, eFuses, the interrupt matrix, the timer groups and their watchdogs, RTC_CNTL, the UARTs, the
  crypto blocks, TWAI and SD/MMC; on the ESP32 the FRC timers, I2C (a TMP105 at 0x48), SPI and LEDC's registers, on the
  S3 SYSTIMER and GDMA. Neither chip's SRAM buses alias in QEMU as they do on the chips. `QemuModelTests` checks the list.
- **In the suites**: the conformance adapters `esp32-devkitc` and `esp32s3-devkitc` run the console's cases in QEMU
  (the pin cases are chipsim's), and the backend conformance suite runs the corpus on both boards in QEMU, the console
  on UART0, each built as `chipsharp build` builds it with its runtime's own console (the S3's writes UART0 too: [The
  ESP32-S3's runtime](#the-esp32-s3s-runtime)), keeping the `.elf` next to the images for the runner's entry and stops
  (`XtensaBuild.QemuSink`, the tests' own console on UART0, is for a runtime without one). Samples built from C# with
  the xtensa runtime and the chip's run there from reset to the runtime's halt, and print what .NET prints. The image
  tests boot ESP-IDF's bootloader and app through the same runner, without
  an ELF, until UART0 says what they wait for.

### Measurements

The test project is also a command that measures every program of the corpora, and every example on its own chip, on
the PC, the Pico, the Uno, the STM8S103, the ESP32-C5 and the CH32V003, as `chipsharp build` builds them (each target's
flags as they are), for an engine (`native`, `interpreter`; the hybrid is not built). It does not measure the ESP32 and
the ESP32-S3 yet: their sizes are in [What runs on the ESP32 and the ESP32-S3](#what-runs-on-the-esp32-and-the-esp32-s3).

```powershell
dotnet build -c Release
dotnet tests\ChipSharp.Tests\bin\Release\net10.0\ChipSharp.Tests.dll measure [--engines native,interpreter,hybrid]
    [--chips host,pico,uno,stm8,esp32c5,ch32v003] [--programs <regex>] [--jobs <n>] [--out <folder>] [--with <csv>]
```

It writes `measurements\` (git ignores it): `measurements.csv`, a row for each program, chip and engine: the flash
(the program's code, constants and data, the runtime, an engine's VM and bytecode, read from the linker's map), the
RAM (the variables, and the stack's deepest point in the run), and the CPU cycles of the simulated run (rp2040js,
avr8js and chipsim each count them: the same every run), from `chipsharp_entry` to the end, the start-up left out, the
runtime's waits for the console, the buses and delays counted apart from the computing; `methods.csv`, the functions
that took the most; and `summary.md`, the tables, with an engine's against native: from which size of program its build
is the smaller, what too big natively fits with it, its slowdown and its RAM cost. A program too big for a chip is
linked with more memory to be measured. The native numbers of today are in
[tests/ChipSharp.Tests/Measurements/baseline-native.md](tests/ChipSharp.Tests/Measurements/baseline-native.md), and the
interpreter's against them in
[tests/ChipSharp.Tests/Measurements/baseline-interpreter.md](tests/ChipSharp.Tests/Measurements/baseline-interpreter.md)
(see [Interpreter mode](#interpreter-mode-experimental)).

## How it works

### Layout

| Folder | What it holds |
|---|---|
| `src/ChipSharp.Frontend` | Reads the IL of a compiled C# `.dll`, finds every method the program uses (the whole-program pass), checks it against what ChipSharp compiles (`chipsharp check`), and translates it into TIR |
| `src/ChipSharp.Ir` | TIR (Typed Intermediate Representation), which every code generator reads: its verifier, printer and builder, and in `Optimizations` the value-range analysis and narrowing |
| `src/ChipSharp.Library` | ChipSharp's own C# for library types (`TimeSpan`, `List<T>`, `StringBuilder`, the exceptions, ...), compiled together with the programs that use them |
| `src/ChipSharp.Backend.Llvm` | The `llvm` code generator: TIR in, LLVM IR text out |
| `src/ChipSharp.Backend.C` | The `c` code generator: TIR in, portable C99 out, for the chips that only have a C compiler (SDCC's) and the PC (`host-c`) |
| `src/ChipSharp.Bytecode` | The `bytecode` code generator: TIR in, ChipSharp bytecode out, for the interpreter engine; the opcode table and `chipsharp_bytecode.h` written from it, the image's format, the disassembler, and the reference VM that runs an image on the PC (`host-bytecode`) |
| `src/ChipSharp.Toolchain.Clang` | The `clang` toolchain: LLVM IR and runtime sources in, a linked program out; as the `zig` toolchain, the same with the clang and ld.lld inside Zig (AVR) |
| `src/ChipSharp.Toolchain.Sdcc` | The `sdcc` toolchain: C in, SDCC's Intel HEX (`.ihx`) and map out, for the Padauk and STM8 chips |
| `src/ChipSharp.Simulators` | `chipsim`: the PFS154 (PDK14), STM8S103, ESP32-C5 and CH32V003 (`RiscV`), and ESP32 and ESP32-S3 (`Xtensa`, `Esp32`) simulators, their peripherals, the devices of their buses (`Devices`: the LCDs, the DS1307, the MPU-6050, the BMP280, the 74HC595, a loopback; the Pico's and the Uno's, in C#), and the command |
| `src/ChipSharp.Chips`, `chips` | Chips as data: the model of a chip's registers, interrupts, pins and memory, its readers (ChipSharp's JSON, CMSIS-SVD, both together), the C headers it writes, and in `Generated` the SDCC chips', the ESP32-C5's, the CH32V003's, the ESP32's and the ESP32-S3's headers; `chips` holds the descriptions (see [A new chip](#a-new-chip-one-contract-one-suite-chips-as-data)) |
| `src/ChipSharp.Image.Esp`, `src/ChipSharp.Flasher.Esptool` | The ESP image (`.bin`: headers, segments, checksum, SHA-256; and its reader) and the flasher that runs esptool on it, with its port detection by USB ids |
| `src/ChipSharp.Runtime.*` | The runtimes, in C: `Shared` (console, text, floats, heap and collector, and `chipsharp_hardware.h`, the hardware contract every chip runtime implements), `Windows` (the PC), `ArmV6M` and `Rp2040` (start-up, UART0, timers, pins, interrupts), `Avr` (any AVR chip's start-up, multiply and divide helpers, soft float), `Atmega328p` (the Uno's pins, Timer1's clock and delays, the pin and timer events, USART0, the TWI, SPI, the ADC and PWM), `Pdk14` (any Padauk PDK14 chip's start-up, interrupt handler and stops, for SDCC), `Pfs154` (its pins, T16's delays and clock, the timer and pin events, PWM; mostly assembly), `Stm8` (any STM8 chip's start-up, stops, failures and 64-bit multiply, for SDCC, and the modules a file is cut into), `Stm8s103` (its pins, TIM1's clock, delays and timer event, the pin event, UART1's console and serial port, I2C, SPI, the ADC and TIM2's PWM), `Riscv32` (any 32-bit RISC-V chip's start-up, trap entry and dispatch, 64-bit division, memory functions, soft float, stops; and its E variant, `riscv32e`, with the multiplication and division a core without M lacks), `Esp32c5` (its first steps: the watchdogs, the CLIC's trap mode), `Ch32v003` (its vector table and first steps: INTSYSCR, `mtvec`, the 48 MHz clock), `Xtensa` (any Xtensa chip's start-up, the vectors with the window handlers, the level-1 interrupt and exception entry and its dispatch, the spill of the register windows for the collector, the stops), `Esp32` (the ESP32's first steps, the clock back on the crystal, pins, TIMG0's delays, clock and timer event, the pin event, UART0's console, the three serial ports, I2C, SPI, the ADCs and the LEDC's PWM), `Espressif` (what the ESP32-C5 and the ESP32-S3 share: the start-up, pins, SYSTIMER's delays and clock, the events, the USB Serial/JTAG console, the failures' messages, I2C, SPI and the LEDC) and `Esp32s3` (the S3's first steps, UART0's half of its console, the serial ports and the ADCs) |
| `src/ChipSharp.Image.Uf2`, `src/ChipSharp.Image.Hex`, `src/ChipSharp.Image.Bin`, `src/ChipSharp.Build`, `src/ChipSharp.Cli` | The `.uf2`, `.hex` and `.bin` (the raw flash, from its origin) images, the build pipeline, and the `chipsharp` command |
| `src/ChipSharp.Flasher.*` | The flashers: `Avrdude` (the Uno), `Uf2Copy` (the Pico), `EasyPdkProg` (the PFS154), `Stm8Flash` (the STM8S103), `WchLink` (the CH32V003: wlink and minichlink, through a WCH-LinkE), and `Shared`, what those that run a programmer's tool share (finding and running it, the serial ports and USB devices plugged in, with their interfaces' drivers) |
| `src/ChipSharp.Hardware` | The library programs reference for pins, timing, the clock, registers, interrupts, serial ports, analog inputs, PWM and the I2C and SPI buses |
| `src/ChipSharp.Components` | Drivers of parts connected to a chip (the character LCD, the 7-segment display, the DS1307 real-time clock, the I2C sensors), plain C# that ChipSharp compiles with the program |
| `src/ChipSharp.Abstractions`, `src/ChipSharp.Targets` | The contracts (code generator, toolchain, image, runtime) and the target files' reader |
| `targets/arch`, `chip`, `board` | Target files |
| `samples`, `examples`, `tests`, `tools/rp2040-sim`, `tools/avr-sim` | See above |

### The whole program

ChipSharp sees the whole program at once: `Main` and every method it reaches, through calls, virtual calls (rapid type
analysis: only the classes the program makes count), delegates and interrupt handlers. Only those methods are
compiled. A virtual call that one method can answer on every object the variable can hold becomes a plain call, and LLVM
inlines across the whole program. The same pass decides, for each array, string and object, where it can live: an
array that stays in its method is on the stack, one in a static field that never changes is a table in flash, one that
escapes is on the heap; text printed straight away is never made into a string. That is why so much works without a
heap.

**Library substitutes.** Library types are compiled from C# in `src/ChipSharp.Library`: a type marked
`[Substitute(typeof(System.TimeSpan))]` stands for `System.TimeSpan`, and only the members the program reaches are
compiled. The collections, `StringBuilder`, `Array.Sort` and the exceptions are .NET 10's own code ported this way, so
they grow, order, check and fail as .NET does. A new library type is C# there, not compiler code, and its tests compare
it with .NET value by value.

### Text

A string literal is **fixed text**: one constant string object in flash (`src/ChipSharp.Frontend/FixedText.cs`), laid
out as a string on the heap is, so code never needs to know which it has. **Printed text** (`PrintedText.cs`) follows
what C# makes of `$"..."`, `+` and `ToString()` (a `DefaultInterpolatedStringHandler`, or `string.Concat`) on IL's
evaluation stack to the `Console.Write` that prints it, and writes the parts one after another: every hole is worked out
first, in order, like .NET, and no string is made. Text that is kept (stored, returned, measured, passed on) is a
**string** (`Strings.cs`): its length, then its chars, 1 byte each when every char is below U+0100 and 2 bytes (UTF-16)
otherwise, always so, so two equal strings have the same form. A
hole of a DateTime, DateOnly or TimeOnly (`$"{now:HH:mm}"`, `now.ToString("d")` printed) is a part of its own
(`FormattedValues.cs`): its format, known from the IL, becomes a constant span of UTF-16 chars in flash, as any string
literal passed as a `ReadOnlySpan<char>` does, and the struct's own `Print` writes it, a few chars at a time through a
buffer on the stack; kept text calls its `Text`, which makes the string. Reading strings (compare, search, measure, print) needs
no heap; making them is the runtime's C (`chipsharp_string.c`, `chipsharp_string_heap.c`), with .NET's results and
messages. Text is written as UTF-8 on every target.

### Arrays and spans

Every array is the same value wherever the program holds one: the address of its elements and its length, so one method
takes arrays on the stack, in flash, in RAM and on the heap alike. `ArrayEscapeAnalysis` follows each array through
the whole program to decide where it lives (an array on the heap has a header and its length in front of its
elements); an empty array of each type is one constant object. A span is the same pair, a view of elements that live
elsewhere, so it needs no heap; `SpanEscapeAnalysis` keeps a span of a `stackalloc` or of an array on the stack from
outliving it. `Array.Copy` and the other `System.Array` methods are compiled for each element type
(`ArrayMethods.cs`); `Sort` and `BinarySearch` are .NET's own introsort and binary search, so equal elements end up
where .NET puts them. On a chip without unaligned access, whose `MemoryMarshal.Cast` checks where a span starts, an
array on the stack (`stackalloc`, a `new` of a constant length) is aligned as an object on the heap is, to 8 bytes, so
that a cast of its span to `long` or `double` works there as it does on .NET; on RV32E, whose stack is 4-byte aligned,
LLVM aligns such a frame itself (52 bytes more over the corpora's programs on the CH32V003, at `-O2`).

### Math

`Math` and `MathF` are runtime functions in C (`src/ChipSharp.Runtime.Shared/chipsharp_float_math.c` and
`chipsharp_math*.c`) and, for what is more than one function (`Round` to digits, `Clamp`, `Sign`, `DivRem`, ...),
ChipSharp.Library's `Math` and `MathF`, .NET's own C# with its checks and messages. `double.Sin(x)` and generic math
over float types (`T.Sqrt`, `T.Sin`) are the same calls (`src/ChipSharp.Frontend/Generics/FloatMath.cs`).

**Exact functions give .NET's bits.** `Floor`, `Ceiling`, `Truncate`, `Round`, `CopySign`, `BitIncrement`,
`MinMagnitude`, `ILogB`, ... work on the bits with integer operations; `ScaleB`, `IEEERemainder` and the estimates
are .NET's arithmetic step for step; `FusedMultiplyAdd` is musl's exact one, in integers.

**Transcendental functions: one implementation, as near .NET's as measured.** .NET does not compute `Sin` or `Pow`
itself: it calls the C runtime, on Windows the UCRT, on Linux glibc, which are not correctly rounded, so their last bit
differs from each other's. Measured on this project's PC (.NET 10, Windows x64, a processor with FMA3) against musl,
CORE-MATH (correctly rounded) and AMD's library, the UCRT turns out to be AMD's: its reference C for `Asin` ...
`Tanh` gives .NET's bits, `Asinh`, `Acosh` and `Atanh` are formulas over `Log1p` and `Log`, and the rest is assembly
that uses the fused multiply-add, for which musl's functions are the nearest (CORE-MATH's correctly rounded ones are
further: .NET is 1 to 2 ulps from the exact result for a fifth of `Asinh`, `Acosh` and `Cbrt`, and they need 128-bit
integers and a fused multiply-add at every step, slow without an FPU). The share of values whose result has .NET's
bits, over 40,000 to 80,000 values each (the others are 1 ulp away; `Cbrt` and `Math.Cosh`: 2):

| Function | From | `Math` | `MathF` |
|---|---|---|---|
| `Sin`, `Cos`, `Tan` | musl (`MathF.Tan`: AMD) | 98.8, 98.8, 97.1 % | 99.9, 99.9, 99.999 % |
| `Asin`, `Acos`, `Atan`, `Atan2` | AMD | 99.6, 99.8, 99.97, 99.995 % | 99.7, 99.9, 100, 100 % |
| `Sinh`, `Cosh`, `Tanh` | AMD | 99.3, 97.9, 99.8 % | 100, 100, 99.9 % |
| `Asinh`, `Acosh`, `Atanh` | the UCRT's formulas over musl's `Log1p` | 94.4, 88.8, 93.7 % | 93.1, 87.6, 92.3 % |
| `Exp`, `Log`, `Log2`, `Log10`, `Pow` | musl | 99.6, 99.9, 99.7, 99.3, 99.9 % | 99.97, 99.6, 100, 96.9, 99.7 % |
| `Cbrt` | musl | 69.4 % | 69.3 % |

Every function computes with `+ - * /` and integers only, each step rounded as IEEE 754 says and none fused, so the PC
(SSE2) and the Pico (compiler-rt's soft float) compute the same bits: the tests run every function both ways on every
value they try, and the same program prints the same bytes on both. The `MathF` functions use float algorithms
(musl's evaluate a short polynomial in doubles, so that a float result is rounded once).

**0 / 0 stays NaN with clang 23.1.** The InstCombine of LLVM 23.1.0 to 23.1.6 makes `(0.0 / x) * y` a zero when x
is never NaN (an integer made a double), also for x = 0, where .NET prints NaN (fixed on LLVM's main by #202482, not
in release/23.x; clang 22, the Uno's, is right). So the llvm code generator writes a division that may be 0 / 0
(unless the divisor is a constant other than 0 and NaN, or the dividend a constant other than 0) as LLVM's
`llvm.experimental.constrained.fdiv` with the default rounding and exceptions, the same quotient, which that fold does
not look into: LLVM still works it out when both are constants and compiles it as it compiles a division (`divsd`,
`__aeabi_ddiv`, `__divdf3`). The samples' code is as large as with a plain division, and the PC as fast; such a
division is only no longer hoisted out of a loop. The C code generator calls a function clang does not inline for it
(with clang only: `host-c`). `ZeroByZeroTests` checks it on the PC through both code generators, on the Pico and on
the ESP32-C5; `tests/upstream/llvm-23-fdiv-zero-by-zero` has the reproducer and the text for LLVM.

A program links only the
functions it calls; on the Pico, beyond the soft-float routines, and the cycles of a call at 125 MHz:

| Family | Flash | Cycles |
|---|---|---|
| `Floor`, `Round` to digits by a `MidpointRounding` | 0.2 KB, 0.4 KB | 107 (`Floor`) |
| `Math.Sin` / `MathF.Sin` (with the reduction of huge arguments) | 8.6 KB / 8.0 KB | 11,500 / 7,000 |
| `Math.Exp` / `MathF.Exp` | 3.0 KB / 1.4 KB | 7,100 / 4,500 |
| `Math.Log`, `Math.Atan2`, `Math.Sinh`, `Math.Cbrt` | 5.5, 5.9, 3.1, 0.9 KB | 8,200 (`Log`), 11,600 (`Atan2`) |
| `Math.Pow` / `MathF.Pow` | 8.7 KB / 2.3 KB | 23,200 / 10,000 |
| `Math.Sqrt`, `Math.FusedMultiplyAdd` | in the float math, 2.0 KB | 1,700 (`Sqrt`) |

Licenses: musl's functions are MIT (with the notices of Sun's fdlibm, Arm's optimized routines and, for `fmaf`,
David Schultz's BSD license), AMD's are BSD-3-Clause; each file has its notices, and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
lists every third-party piece ChipSharp ships (compiler-rt, the Pico SDK's boot2, musl, AMD's library, .NET's code).

### Narrowing

On an 8-bit AVR an `int` operation takes four registers and four instructions, and the IL C# compiles to widens every
byte and short to an int32. ChipSharp puts the arithmetic back in 8 or 16 bits where that gives C#'s result exactly
(`src/ChipSharp.Ir/Optimizations`), once the IL is translated to TIR, for the targets whose `narrowing` capability is on
(by default those with 2-byte pointers): the code for the Pico and the PC is what it was.

**Value ranges.** `TirRangeAnalysis` proves an interval for every integer: from constants, the small types loads and
conversions make (a `byte` is 0 to 255), masks, shifts, divisions, the elements of constant tables, the length of an
array or span (no more than the target's largest memory has bytes: 32,256 on the Uno) and the branches taken (where
`i < 7` is true, i is at most 6). Loops are followed until nothing changes, a range that keeps growing jumping to the
function's next constant, and two more passes take back what the jumps gave away; a function only the program calls
gets the ranges its callers pass, and they get the range it returns. `nint`, whose width only the target knows, has no
range, so a module narrows alike for every target.

**The rules** (`TirNarrowing`). A variable whose every value fits 8 or 16 bits becomes that wide. `+ - * & | ^` and `<<`
are done in N bits when their result fits: their low bits depend only on the operands' low bits, so they wrap alike.
`>>`, division and remainder need the operands to fit too, and never the smallest value divided by -1; a signed division
of values that are never negative is the unsigned one. A comparison is done in N bits when both sides fit, read the same
way: two bytes compared as signed are compared unsigned, an sbyte compared with `200u` takes 16 bits. Where the full value
is needed (a call, memory, an index, a return) it is extended back, exactly. Where narrowing would cost more than it
saves it is not done: an operation narrows narrow operands only (but a multiplication, division or shift, which the AVR
calls helpers or loops for), and a comparison with a value cut from a wider one, such as an array's length, stays wide,
so that LLVM still sees that the check of that index against that length always passes.

**What it gives.** On the Uno the samples' code takes 5% less flash (22,300 bytes instead of 23,550), and none more:
ForLoops 310 bytes instead of 588, Primes 460 instead of 554, LookupTables 1,876 instead of 2,270. On the Pico it would
save 0.6% in all but make some programs larger (the traffic lights by 140 bytes), so it stays off there. The tests run
programs with every small type and operator, written by hand and generated, narrowed on the PC, the simulated Pico and
the Uno, and compare them with .NET; `CHIPSHARP_NARROWING=on` runs the whole suite narrowed (only the tests that compare
TIR text then differ).

### Generics

Like C++ templates (and like .NET itself for structs), ChipSharp makes a copy of a generic method or type for each list
of type arguments the program uses (`src/ChipSharp.Frontend/Generics`): `Program.Max<int>` is a method of its own, and
the generic code itself is never compiled. Through `T`, an instance does what code written for its type does, with no
boxing: a constrained call on a struct calls the struct's own method, generic math is the operation itself. Over
classes too each instance is a class of its own, with its own descriptor and .NET's name (``Box`1[Program+Lane]``):
measured on the Pico, one shared copy over `object`, as .NET shares, would be larger (each caller casts what it gets
back), and LLVM inlines the instances' methods into their callers anyway.

### Objects, virtual calls and interfaces

An object starts with its header, the address of its type's **descriptor** (in flash: size, where its references are,
its base, its .NET name, its virtual method table and interface map), then its fields, its base classes' first
(`src/ChipSharp.Ir/TirTypeDescriptor.cs`). A virtual call loads the header and calls through the table: two loads and
an indirect call. An interface call finds the interface in the object's interface map (a short scan) and calls through
its table. `is`, `as` and casts walk the class's bases or look in the interface map. Each class the program makes has
tables only for the slots that can run two methods or more.

A **delegate** is an object of 16 bytes on the Pico: header, target, method address, and the list of a multicast
delegate. Every invocation is the same four instructions: a null check, two loads, one indirect call. A **box** is an
object of the class `T (boxed)`, its header and the value, with .NET's `ToString`, `Equals` and `GetHashCode` for the
value; in generic code over values, a box whose test the type argument decides is folded away, as .NET's JIT does. A
`Nullable<T>` is a struct, so it needs no heap. A **record** is a class or struct like any other; what C# generates for
it compiles as the program's own code, with ChipSharp's `StringBuilder` for its `ToString` and **type objects**
(`typeof(X)`: one constant object per type in flash, 24 bytes on the Pico) for its `EqualityContract`.

### try/finally, throw and collections

ChipSharp has no exceptions to catch yet: before anything reads a method's IL, its `finally` regions become plain
branches (`src/ChipSharp.Frontend/TryFinally.cs`), so a `finally` runs when its `try` block is left normally. A `throw`
calls the library's `Exceptions.Thrown.Unhandled`, which prints `Unhandled exception. ` and the exception's
`ToString()` and stops the program. The exceptions are library substitutes with .NET 10's messages, and so are `List<T>`,
`Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>` and `Stack<T>` (`src/ChipSharp.Library/Collections`), which
enumerate in .NET's order whatever the hash codes are. A `T[]` is an `IList<T>` and the rest through the library's
`SzArray<T>`, .NET's SZArrayHelper, with the array as `this`. `Comparer<T>.Default` of a class that is not comparable
is .NET's ObjectComparer: two such objects stop the program with its `ArgumentException`, which a sort wraps in .NET's
`InvalidOperationException`, as .NET does. A fault handler (C# puts one around an iterator's body, to dispose it when an
exception leaves it) never runs, as an exception stops the program: no `leave` goes through it.

A **tuple** is a `System.ValueTuple<...>`, whose library substitute (`src/ChipSharp.Library/ValueTuple.cs`) is a generic
struct laid out as .NET's: its elements are public fields, which C# reads and writes itself, so naming, deconstructing,
`==` and `switch` need no heap, and `Equals`, `CompareTo` and `GetHashCode` compare the elements as the default comparers
do, with no comparer object and no box, so a tuple is a dictionary key at no cost of its own. A **collection
expression** into a list is C#'s `CollectionsMarshal.SetCount` and `AsSpan`, and a spread copies through spans: a span
of strings or objects is a span like any other, whose pointer into the middle of the array's elements keeps the array
alive through the conservative scan of the stack; a spread of a sequence is `Enumerable.ToList` or `ToArray`.

### Bytecode

The interpreter engine runs a program as **ChipSharp bytecode**: TIR made into a compact stack code
(`src/ChipSharp.Bytecode`), run by a small VM in C that is flashed once with the chip's runtime and calls the same
hardware contract. The **opcode table** (`OpcodeTable`, 233 opcodes) is the single source of truth, as the hardware
contract is: each opcode's byte, its operands (a fixed number of bytes each, little-endian), its stack effect, the TIR it
serves and its meaning; `chipsharp_bytecode.h`, the C VM's view of it (X-macro lists of the opcodes, the operand formats,
the stable lists of externals and data symbols, every offset of the image), is written from it, and a test keeps the two
the same. The operand stack holds untagged 32-bit cells: an i64, an f64 and an 8-byte address take two, a struct as
many as hold it; every opcode says how wide what it takes is.

**The image** (`BytecodeFormat`, a `.csbc` file) is a 20-byte header (magic `CSBC`, version, flags, length, CRC-32,
entry method), an info block of counts and sizes, then the method table, the externals (each the index of a runtime
function in a stable, append-only list, `BytecodeAbi`, and its signature), the runtime's data it names
(`chipsharp_string_type`), the interrupt handlers, the relocations of the constant data's addresses, the static roots, the
statics' initial values, a pool of 8-byte constants, the constant data and the code. An image under 64 KB takes the
small form, with 16-bit fields. The data is laid out as the native code generators lay it out (`TirLayout`, the type
descriptors), so the runtime's C reads the program's objects and strings as it reads a native program's.

**The emitter** writes each block without moving anything that reads or writes memory: a value used where the stack
has it stays there (DUP for a second or third use), constants, parameters, addresses and slots not written in between
are made again where they are used, the rest go to the frame's temporaries; a compare that only a branch uses is a
compare-and-branch, a store whose address comes after its value takes it on top. ChipSharp.Frontend's helpers become
opcodes (the checked divisions, an array's index check), a slot that copies a parameter or another slot is that one,
small straight methods are put in their callers and leave the image. **The reference VM** (`ReferenceVm`, in C#) runs an
image on the PC, with the runtime's functions ported to C#, and checks each method's stack against its entry; the backend
conformance suite runs every program of every corpus through it (`host-bytecode`), the tests every sample made bytecode
for the Pico, and they print what .NET prints.

**Density.** A program's bytecode against its own native code (its LLVM IR compiled alone with the chip's flags; the VM
and the runtime are the fixed part of each): on the CH32V003 at `-Os`, the 9 examples' code is 1.8 times smaller (the
median 2.0), their whole images 1.2 times smaller than native code and data; over the 94 corpus programs the chip takes,
1.4 and 1.1 (LLVM folds the corpora's constant inputs away). On the Pico, 1.5 and 1.0 for the examples, 1.3 and 1.0 for
the corpora.

### The heap and the collector

The collector (`chipsharp_heap.c`) marks in a bitmap of its own, so an interrupt handler that reads an object during a
collection sees it as it was, and only garbage, which no handler reaches, becomes free. The stack and the registers are
read conservatively; so that a stale word does not keep garbage alive, the collector zeroes the stack its own frames are
about to use, the code generator starts every stack slot at zero, and `GC.Collect()` clears the callee-saved registers
first. Small objects are carved one after another from a free block; one of 256 bytes or more takes the smallest free
block that holds it. On the PC the heap is 256 MB taken from Windows at the start (its pages only when touched). On a
chip, a function in a cycle of calls, or with 256 bytes of stack or more, compares the stack pointer with
`__chipsharp_stack_limit` (1 KB above the stack's bottom) when it starts, and below it says `Stack overflow.` from a stack
of its own (`src/ChipSharp.Backend.Llvm/LlvmStackChecks.cs`).

## Roadmap

| Milestone | Goal |
|---|---|
| M0 (done) | Simple C# compiled to a PC program through LLVM; every sample matches .NET |
| M1 (done, in the simulator) | Blink the Raspberry Pi Pico's LED; every sample also runs on the simulated RP2040 and matches .NET over UART0 |
| M2 (done) | Code for chips without a heap: static fields, `float` and `double` bit for bit, structs, enums, `ref`/`out`/`in`, arrays on the stack, interrupts (timer and pin), `TimeSpan` and the first library substitutes |
| M3 (done) | The heap: classes, garbage collector, strings, interfaces, generics, `Span<T>`, delegates, boxing, records, exceptions you throw, collections |
| M6 (done) | C backend through SDCC: the Padauk PFS154 (2K words, 128 bytes of RAM) and the STM8S103 (8 KB, 1 KB), no heap, 32-bit `double` refused; the chips as data, a hardware contract with a conformance suite, the runtimes, `chipsim`, the flashers (`easypdkprog`, `stm8flash`) and examples (see [PFS154 and STM8S103](#pfs154-and-stm8s103-through-c-and-sdcc)) |
| M7 (done) | Arduino Uno: the ATmega328P, an 8-bit AVR with 2 KB of RAM and no heap, through the LLVM in Zig; constants in flash, 8- and 16-bit arithmetic, its pins, timers, clock, serial port, I2C, SPI, ADC and PWM, `chipsharp flash` with avrdude, Wokwi circuits and examples (see [Arduino Uno](#arduino-uno)) |
| M4 (done) | ESP32-C5 (RISC-V): its target files, the llvm code generator for riscv32, the start-up, Espressif's SVD through the shared generator, `chipsim esp32c5`, the ESP image (byte for byte esptool's) and the esptool flasher, the runtime (pins with pulls, events, the SYSTIMER clock, the USB Serial/JTAG console, UART0, a 224 KB heap with the collector, I2C, SPI, the ADC and PWM), the whole corpus on the simulated chip and 8 examples; not yet tried on a board (see [ESP32-C5](#esp32-c5)) |
| M5 (done) | WCH CH32V003 (RISC-V, RV32EC), C# on a 10-cent chip with 16 KB of flash and 2 KB of RAM: its target files, the riscv32e runtime and the start-up, WCH's SVD through the shared generator, `chipsim ch32v003`, the image `bin` and the wlink flasher (and minichlink), the chip's runtime (pins with pulls, the pin event, SysTick's delays, clock and timer event, USART1's console and serial port, I2C1, SPI1, ADC1 and PWM on TIM1 and TIM2), the whole conformance suite and the 89 heap-free corpus programs that fit, equal to .NET, `ChipSharp.Components` on it and 9 examples; `chipsharp check` refusing what the chip cannot do; not yet tried on a board (see [CH32V003](#ch32v003)) |
| Xtensa (done) | ESP32 and ESP32-S3 (two Xtensa cores each, the program on core 0): their target files, Espressif's LLVM for the llvm code generator, the xtensa runtime (vectors with the window handlers, the level-1 interrupt and exception entry, the start-up, the spill of the register windows), Espressif's SVDs through the shared generator, the ESP images for both chips and esptool, `chipsim esp32` and `esp32s3` (an Xtensa core checked against Espressif's QEMU), the chips' runtimes (pins with pulls, events, the clock, the console, the heap with the collector, three serial ports, I2C, SPI, the ADCs and PWM; the S3's on the layer it shares with the ESP32-C5), the whole corpus and the conformance suite on both simulated chips, the corpus in Espressif's QEMU too, and 9 examples for each board; not yet tried on a board (see [ESP32 and ESP32-S3](#esp32-and-esp32-s3-xtensa)) |
| M8 (done, experimental) | The interpreter engine: ChipSharp bytecode (`src/ChipSharp.Bytecode`, a reference VM in C#), a VM in C on every chip but the PFS154 (the ESP32 and the ESP32-S3, which came after it, not tried), the measurement harness, live upload (`chipsharp run --live`, ABI 3). Measured: no program fits with it that does not natively, so it stays for live upload on the Pico and the ESP32-C5 (see [Interpreter mode](#interpreter-mode-experimental)) |
| Later | Catching exceptions (`try`/`catch`); more chips |
