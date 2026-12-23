# ESP32-C6

The ESP32-C6 is Espressif's ESP32-C6 (`esp32c6-supermini`, the ESP32-C6 SuperMini, with an ESP32-C6FH4). **It has not yet
been tried on a real board**: everything below has run only in ChipSharp's simulator and in
Espressif's QEMU. The chip has one RISC-V core (the HP CPU), RV32IMAC with Zicsr and Zifencei and no float hardware. It
runs at the 40 MHz crystal and has 4 MB of flash in the package and 512 KB of SRAM: 508.5 KB for the program, a heap of
331 KB. It is built through the `llvm` code generator, as the ESP32-C5 is: `riscv32-unknown-elf` with the ilp32 ABI,
clang with `-march=rv32imac_zicsr_zifencei`, ld.lld. The chip's facts are data (`targets/chip/esp32c6.json`, each with
its source) and its registers come from Espressif's SVD (`chips/esp32c6.json`). On it run the whole language, with the
heap and the garbage collector, and `ChipSharp.Hardware`'s pins with pulls and events, timers, the clock, the console,
a serial port, I2C, SPI, the ADC and PWM. What the chip does not do, and what has not been tried, is in
[The ESP32-C6 limits](#the-esp32-c6-limits).

```powershell
cd examples\esp32c6-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c6Blink.dll -t esp32c6-supermini      # chipsharp-output\esp32c6-supermini\Esp32c6Blink.rom.bin
chipsharp flash bin\Release\net10.0\Esp32c6Blink.dll -t esp32c6-supermini      # builds, then ChipSharp's own flasher (esp-rom) writes it at 0x0
chipsim esp32c6 chipsharp-output\esp32c6-supermini\Esp32c6Blink.rom.bin --ms 1600  # or run it in the simulator
```

```
SRAM 2.4 KB of 508.5 KB (0.5%) (stack 16 KB reserved)
```

## What the chip has

| | ESP32-C6 SuperMini (`esp32c6-supermini`) |
|---|---|
| The program's core | The HP CPU: RV32IMAC, Zicsr, Zifencei, machine mode only; no FPU. The LP core is not used |
| CPU clock | 40 MHz, the crystal, as the ROM leaves it. The build refuses any other `clockHz` (160 MHz needs ESP-IDF's `pmu_init`) |
| Memory for the program | HP SRAM `0x40800000`-`0x4087f210` (508.5 KB). What the image loads stays below `0x4087c610`, where the ROM keeps its stack while it boots; the ROM's stack and the memory its start-up alone uses (11 KB) are the heap's and the stack's once it has jumped to the program. The ROM's data its functions use (`0x4087f564` on) stays out |
| Heap, stack | 331 KB of heap (320 KB before the ROM's stack joined it), 16 KB of stack |
| Flash, the image | 4 MB in the package. `Name.rom.bin` is an ESP image (chip id 13) that `chipsharp flash` writes at `0x0`, where the ROM loads it. `Name.bin` is the same program as an ESP-IDF app, for `0x10000` behind ESP-IDF's bootloader (Wokwi) |
| USB, the console | One USB-C port, the chip's own USB Serial/JTAG (GPIO 12 D-, GPIO 13 D+, `303A:1001`). There is no USB-to-UART bridge. The console is on that port, so the baud rate does not matter |
| Time | SYSTIMER, 16 ticks a microsecond |
| Pins a program has | GPIO 0-9 and 14-23. 12 and 13 are the USB port's. The package has no GPIO 10, 11 or 24-30 |
| Serial ports | UART0 on GPIO 16 (TX) and 17 (RX), 100 to 3,000,000 baud |
| I2C | Bus 0 on any two of the pins (the GPIO matrix), 200 Hz to 1 MHz. The board's labels are SDA 20, SCL 19 |
| SPI | Bus 0 (GP-SPI2) on any of the pins, 39,062 Hz to 20 MHz |
| Analog inputs | 7: ADC1 on GPIO 0-6, 12 bits, read one-shot. The temperature sensor is there too |
| PWM | 6 outputs (the LEDC) on any of the pins, 1 Hz to 1 MHz |
| Bit streams | 2 pins at once (the RMT's 2 TX channels) on any of the pins, 25 ns ticks of the crystal: `Bitstream` and `Ws2812Pin` for WS2812 LEDs, the board's own on GPIO 8 among them ([Bit streams](../hardware/bitstream.md#the-esp32-s3-c3-c5-and-c6)). Not yet tried on a real board |
| Storage | The SPI flash after the program's image (at 0x0, or at 0x10000 behind ESP-IDF's bootloader), from its first free 4 KB sector to the end of the flash: 4 MB less the image. Erased 4 KB, written a byte at a time, through the ROM's flash functions; the code and the interrupts run on meanwhile ([Storage](../hardware/storage.md)) |
| The board's LED | GPIO 15, probably lit when high (medium confidence: the board's sources show it only by example). There is also a WS2812 RGB LED on GPIO 8 (`RGB_LED`), which `Ws2812Pin` drives (a bit stream on the RMT: `esp32c6-rgb-led`) |
| Wokwi's part | None for the SuperMini. The examples' circuits use `board-esp32-c6-devkitc-1` and have not been tried in Wokwi |

## Setting up for the ESP32-C6

From ChipSharp 0.2.0, `chipsharp setup -t esp32c6-supermini` installs LLVM, with `--with-fallback` esptool (for
`chipsharp flash --flasher esptool`) and with `--with-emulators` Espressif's QEMU: [Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| LLVM (clang, ld.lld) | Builds the `llvm` code generator's output, as for the ESP32-C5 and the Pico |
| esptool | Only for `chipsharp flash --flasher esptool`, the fallback: `chipsharp flash` writes the board with ChipSharp's own flasher, `esp-rom` ([esp-rom](../tools/esp-rom.md)), which needs no tool |
| Espressif's QEMU for RISC-V | Only for the QEMU tests: `qemu-system-riscv32` with the `esp32c6` machine, Espressif's portable archive `qemu-riscv32-softmmu-esp_develop_9.2.2_20261109-x86_64-w64-mingw32.tar.xz`, unpacked next to `qemu-system-xtensa` (`D:\Tools\esp-qemu\qemu\bin`). The tests find it there, or through `CHIPSHARP_ESP_QEMU` or the PATH. Without it, they are skipped and say why |
| The USB driver | None to flash: Windows 10 and 11 take the chip's USB Serial/JTAG as a COM port |

## Build, simulate and flash

- **Build.** `chipsharp build -t esp32c6-supermini` writes `Name.rom.bin` (the ROM-direct image), `Name.bin` (the
  ESP-IDF app) and the `.elf`. It prints both paths, the memory report and a line saying which image is which.
- **In the simulator.** `chipsim esp32c6 Name.rom.bin --ms 2000` starts the program as the ROM leaves the chip. Pins,
  buses and inputs come from options: `--input GPIO9=low@200ms`, `--send USB="on\n@100ms"` (or `--send` to UART0),
  `--i2c 0:0x27=lcd1602`, `--spi 0=74hc595@GPIO4` and `--adc GPIO2=1.65V`.
- **In QEMU.** Espressif's QEMU boots the ROM-direct image through the chip's real ROM. The console is the USB port,
  QEMU's third serial:

  ```powershell
  esptool --chip esp32c6 merge-bin --fill-flash-size 4MB -o flash.bin 0x0 Esp32c6Blink.rom.bin
  qemu-system-riscv32 -M esp32c6 -display none -drive file=flash.bin,if=mtd,format=raw -serial null -serial null -serial stdio
  ```

- **In Wokwi.** Upload `Name.bin`, not the `.rom.bin`, on Wokwi's `board-esp32-c6-devkitc-1`: Wokwi puts it at
  `0x10000` behind ESP-IDF's bootloader. This has not been tried.
- **On a board.** `chipsharp flash Name.dll -t esp32c6-supermini` writes `Name.rom.bin` at `0x0` through the board's
  USB-C port with ChipSharp's own flasher, `esp-rom` ([esp-rom](../tools/esp-rom.md)); `--flasher esptool` runs
  `esptool --chip esp32c6 -b 460800 write-flash 0x0 Name.rom.bin` instead. If it cannot connect, hold **BOOT**,
  press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in). This has not been tried.

## The ESP32-C6's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take GPIO numbers. `chipsharp check -t esp32c6-supermini` holds a
program to GPIO 0-9 and 14-23, and to GPIO 0-6 for `Adc`.

| Pin | On the board | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0-6 | 0-6 | ADC1's channels 0-6. 0 and 1 are the 32 kHz crystal's pins (no crystal on the board). 4 and 5 are strapping pins |
| 7 | 7 | |
| 8 | 8 | Strapping pin. The RGB LED's data pin |
| 9 | 9, BOOT | Strapping pin (low at reset is download mode). The BOOT button, to GND |
| 12, 13 | | USB D- and D+: refused |
| 14 | 14 | |
| 15 | 15, LED | Strapping pin. The status LED |
| 16, 17 | TX, RX | UART0 |
| 18-23 | 18-23 | 19 and 20 are the board's SCL and SDA labels |

Inputs have `Pull.Up` and `Pull.Down`, and every pin a program has gets pin events. I2C, SPI and PWM reach any of
them through the GPIO matrix. `chipsharp check` and `build` warn where a program uses a strapping pin (4, 5, 8, 9 and
15: the board file's `"pinWarnings"`), and say what to mind, but not for the uses the board means: the RGB LED's data
(8) driven, as a pin or as a bit stream (`Ws2812Pin`), the status LED (15) driven, BOOT (9) read. `--quiet-warnings` leaves the warnings out.

## The console

`Console.Write` goes to the USB Serial/JTAG port, and `Console.Read` and `Console.ReadLine` read it. A failure prints
what .NET prints (an index out of range, for one) and stops at `ebreak`.

## The ESP32-C6's runtime

The runtime is `src/ChipSharp.Runtime.Esp32c6` on the RISC-V runtime (`src/ChipSharp.Runtime.Riscv32`) and the layer it
shares with the other Espressif chips (`src/ChipSharp.Runtime.Espressif`).

- **The start.** `chipsharp_chip_boot` stops what the ROM leaves running: the RTC watchdog, the super watchdog (its
  auto feed on), MWDT0 and MWDT1. It then sets `mtvec` to the vector table with mode 1 (vectored).
- **Interrupts.** The C6 has PLIC_MX at `0x20001000`, not the C5's CLIC. The interrupt matrix routes the 77 sources to
  CPU lines (a map register at 4 × the source holds the line). The table is 256-byte aligned: line n goes to its entry
  n, and every entry jumps to the one trap entry. The runtime uses lines 16-21, each level-triggered with priority 1
  and a threshold of 1. A line is enabled in PLIC_MX **and in `mie`**: the ROM clears `mie` as it boots, and its own
  `esprv_intc_int_enable` sets both. QEMU found this; without it no interrupt ever came.
- **The clock.** The CPU stays on the 40 MHz crystal. Delays, `Stopwatch` and `DateTime.UtcNow` count on SYSTIMER
  (16 MHz) and wait in `wfi`.
- **The events.** The timer event is SYSTIMER's alarm 1, on line 17. The pin event is GPIO's edge interrupt, on line 18.
  The uart event is UART0's RX FIFO, on lines 19 and 20. USB input is line 21, and the delays are line 16.
- **The buses.** I2C0 and GP-SPI2 through the GPIO matrix, clocked from the crystal.
- **The analog inputs and PWM.** ADC1 one-shot through APB_SARADC. PWM is the LEDC's six channels on its four timers,
  with its configuration register at the C6's `0x1F0`.
- **The pulse counters.** The PCNT's 4 units through the GPIO matrix (PCR_PCNT_CONF's clock): the S3's code
  (`espressif_pulse_counter.h`), `Measure` timed by SYSTIMER ([Pulse counters](../hardware/pulse-counter.md)).

## What runs on the ESP32-C6

Every case of the conformance suite runs on chipsim's `esp32c6-supermini`: pins and pulls, the pin event, the
delays, the timer event and the clock, the console both ways, UART0, I2C, SPI, the ADC, PWM, and a failure. The
console's case runs in QEMU too (`esp32c6-supermini+qemu`). The C6's QEMU tests run its delays, timer and clock, UART0
both ways with the uart event, a failure, and the eight examples of the C5 booted by the ROM (not `esp32c6-rgb-led`:
QEMU has no RMT).

## A program that uses Wi-Fi: the ESP-IDF build

On `esp32c6-supermini`, a program that calls `ChipSharp.Hardware.Wifi` or `Net` is built as an ESP-IDF app (Wi-Fi wave 2, piece
D2): [the ESP-IDF build](esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5) says how and what the program has
there. Every other program is the freestanding build on this page, byte for byte as before. The chip file's `"espIdf"`
block (`targets/chip/esp32c6.json`) has the ESP32-C6's values, and the runtime is `espidf-riscv`; ESP-IDF's
GCC for RISC-V comes with `chipsharp setup -t esp32c6-supermini --with-wifi`.

```
> chipsharp build Esp32c6Wifi.dll -t esp32c6-supermini
esp32c6-supermini: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
```

The CPU runs at 160 MHz there, the program's task on the HP core beside Wi-Fi; the console is ESP-IDF's (UART0 and the
USB-C port, the USB Serial/JTAG); the serial port, I2C, SPI, PWM, the ADC with the temperature sensor, the bit streams,
the pulse counters, Storage and ConsolePort are the freestanding build's, with its pins, limits and messages. Not there:
`Uart`'s line control and `Can`, which `chipsharp check` refuses in a Wifi program. The radio joins 2.4 GHz networks
(Wi-Fi 6). The example: [esp32c6-wifi](../../examples/esp32c6-wifi/README.md), the first real join's checklist; proven
in QEMU, not yet on a board.

A program that uses `ThreadNetwork` is built the same way, on the chip's IEEE 802.15.4 radio: [Thread on the
ESP32-C6](../hardware/thread.md#on-the-esp32-c6), with its sizes, what it can share the radio with, and its example
[esp32c6-thread-button](../../examples/esp32c6-thread-button/README.md).

A program that uses `Zigbee` is too, on the same radio, with Espressif's Zigbee stack, which the same setup installs: [Zigbee on
the ESP32-C6](../hardware/zigbee.md#on-the-esp32-c6), and its example
[esp32c6-zigbee-light](../../examples/esp32c6-zigbee-light/README.md). One program cannot have both Thread and Zigbee.

## Examples for the ESP32-C6

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32c6-supermini` in their folders, or flashed with
`chipsharp flash ... -t esp32c6-supermini`. Each has a `README.md` with its wiring, a Wokwi circuit (not tried) and a
`chipsim esp32c6` command. Eight are the ESP32-C5's on the SuperMini's pins; `esp32c6-rgb-led` lights the board's
own RGB LED; the last three are the standard set's knob, shift register and boot count.

| Example | What it does | ESP32-C6 (`.rom.bin`, SRAM) |
|---|---|---|
| `esp32c6-blink` | The board's LED (GPIO 15) every half second | 2.2 KB, 2.4 KB |
| `esp32c6-button` | BOOT (GPIO 9) toggles the LED through the pin event | 2.2 KB, 2.4 KB |
| `esp32c6-timer-blink` | The LED from the timer event, the uptime on the console | 13.4 KB, 13.8 KB + heap |
| `esp32c6-serial` | A command prompt on the USB console | 21.7 KB, 23.1 KB + heap |
| `esp32c6-classes` | A two-lane traffic light with classes and a list (GPIO 0-3, 18, 19; BOOT) | 14.1 KB, 15.5 KB + heap |
| `esp32c6-servo` | A servo on GPIO 18, 1-2 ms pulses at 50 Hz (the LEDC) | 7.2 KB, 7.5 KB |
| `esp32c6-lcd-clock` | A DS1307's time on a 16x2 LCD (I2C SDA 20, SCL 19) | 25.2 KB, 25.7 KB + heap |
| `esp32c6-lcd-traffic-light` | The Pico's LCD traffic light (lights 21-23, button 18, 7-segment turn display) | 20.9 KB, 22.3 KB + heap |
| `esp32c6-rgb-led` | The board's own WS2812 RGB LED (GPIO 8) cycles six colours, through the RMT (`Ws2812Pin`); a 16-LED ring with two numbers changed | 5.0 KB, 5.3 KB |
| `esp32c6-adc-pwm` | A potentiometer on GPIO 3 (ADC1) sets an LED's brightness on GPIO 18 (PWM at 1 kHz); each 0.1 V on the console | 13.5 KB, 13.9 KB |
| `esp32c6-spi-shift-register` | A 74HC595 on SPI (SCK 7, data 6, latch 2) counts 0-9 on a 7-segment digit | 5.8 KB, 6.0 KB |
| `esp32c6-storage` | A boot count kept in the flash with `Settings`, printed every 2 s | 10.3 KB, 10.8 KB |

## The ESP32-C6 in chipsim

`chipsim esp32c6` (`src/ChipSharp.Simulators/Esp32c6`) is the ESP32-C5's simulator with the C6's numbers. Its sources
are ESP-IDF v6.1.1's `soc/esp32c6` and HAL, the datasheet v1.6, Espressif's SVD and `esp32c6.rom.ld`.

- **The same models as the C5.** UART0, SYSTIMER, the timer groups' watchdogs, LP_WDT and the super watchdog, the USB
  Serial/JTAG port, I2C0, GP-SPI2, the LEDC and the SAR ADC.
- **New for the C6.** PLIC_MX (`EspCpuInterrupts`, written to be shared with the C3, whose INTC has the same
  registers). `RiscVCpu` has a PLIC trap model (`RiscVCore.Esp32c6`): `mtvec` vectored and 256-byte aligned, `mcause`
  0x80000000 | line, `mie` and `mip`, no CLIC CSRs. The GPIO block has the C3's layout (`EspGpioLayout.Esp32c6`: an
  8-bit OUT_SEL whose simple output is 128). The C6 also gets its own PCR and LEDC offsets, the 77-source matrix, the
  ROM's function addresses and 512 KB of SRAM, and the RMT's TX channels (`EspRmt2`, `EspRmt2Layout.Esp32c6`).
- **The start.** The CPU starts as the ROM leaves it: `mie` clear, the CPU on the crystal, and the flash-boot watchdogs
  running. So a program that forgets `mie` or the watchdogs fails in chipsim as it would on the chip.
- **How it was checked.** Its addresses and sources are the SVD's and the chip file's (a test reads both). Its tests
  cover PLIC_MX's priorities, threshold, edge clear and `mie`, the vectored trap, the start-up and a watchdog reset.
  Every conformance case and every example pass in it, and QEMU agrees where QEMU models the chip.

Espressif's QEMU (`esp32c6` machine) is the second opinion. It runs the chip's real ROM, PLIC_MX and SYSTIMER, the USB
port's output (`-serial 2`, no input) and UART0. It has no GPIO matrix model the tests can read, and no I2C, SPI, LEDC,
RMT or ADC. Its UART0 has no RX timeout interrupt, and REG_UPDATE and IO_MUX are unimplemented.

## The ESP32-C6 limits

What the ESP32-C6 does not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| **Not yet tried on a real board** | Everything here has run only in chipsim and in Espressif's QEMU: the boot at `0x0`, the watchdog stop, PLIC_MX and `mie`, the USB console, the pins, the buses, the ADC and PWM. The LED's level on GPIO 15 is from the board's sources (medium confidence) |
| Wokwi | No SuperMini part. The examples' circuits on `board-esp32-c6-devkitc-1` have not been tried |
| The clock | 40 MHz only: 160 MHz is refused until ESP-IDF's `pmu_init` is done and tried. A program that uses Wi-Fi runs at 160 MHz, set by ESP-IDF ([above](#a-program-that-uses-wi-fi-the-esp-idf-build)) |
| The heap | 331 KB. A program that makes no object gets none |
| The flash | The program runs from SRAM: up to 508.5 KB with the stack, less the heap when there is one; what it loads stays below `0x4087c610`, or the build fails. Behind ESP-IDF's bootloader, the program must load below `0x4086b910`, or the build fails. A program too big for the SRAM runs its own code from the flash instead and keeps its constants there (one 16 MB window from `0x42000020`, read through the cache; the runtime stays in the SRAM: [Memory](../language/memory.md)). Checked in QEMU from the ROM-direct image (a test board in DOUT mode: QEMU gives the ROM's reads in the C6's DIO mode one byte late); behind ESP-IDF's bootloader by the image's rules only |
| Pins | GPIO 12 and 13 (USB) are refused. The package has no 10, 11 or 24-30 |
| The RGB LED | The WS2812 on GPIO 8 takes its colours as a bit stream: `Ws2812Pin` drives it through the RMT, not yet tried on a real board (chipsim's RMT model runs it). `Pin` writes are not colours |
| Wi-Fi, Bluetooth, 802.15.4 | Wi-Fi and `Net` through ESP-IDF ([above](#a-program-that-uses-wi-fi-the-esp-idf-build)), not yet tried on a real board; Bluetooth LE through ESP-IDF's NimBLE (step 8: [Bluetooth LE](../hardware/ble.md#the-esp32-c3-c6-and-c5-step-8)), built, not yet tried on a real board; Thread through ESP-IDF's OpenThread ([Thread](../hardware/thread.md#on-the-esp32-c6)), run in QEMU without the radio, not yet tried on a real board; Zigbee through Espressif's stack ([Zigbee](../hardware/zigbee.md#on-the-esp32-c6)), run in QEMU without the radio, not yet tried on a real board |
| The interpreter, the live loader | Not on the C6: the target has no interpreter engine and no live loader (the interpreter is frozen at the chips it has) |
| The LP core, deep sleep | Not used |
