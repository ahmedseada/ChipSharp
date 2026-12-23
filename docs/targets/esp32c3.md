# ESP32-C3

The ESP32-C3 is Espressif's ESP32-C3 (`esp32c3-supermini`, the ESP32-C3 SuperMini). **It has not yet been tried on a
real board**: everything below has run only in ChipSharp's simulator and in Espressif's QEMU.
The chip has one RISC-V core, RV32IMC with Zicsr and Zifencei: no atomics (no A) and no float hardware. It runs at the
40 MHz crystal and has 4 MB of flash and 400 KB of SRAM, of which the program has 379.8 KB (SRAM1 below the ROM's data
its functions use, the instruction cache's 16 KB apart): a heap of 266 KB. It is built through the `llvm` code generator, as the ESP32-C6
is: `riscv32-unknown-elf` with the ilp32 ABI, clang with `-march=rv32imc_zicsr_zifencei`, ld.lld. Its SRAM is one memory
on two buses, as the ESP32-S3's is: the code runs from its instruction-bus addresses (`0x40380000` on) and the constants,
variables, heap and stack are at its data-bus addresses after the code's bytes (`0x3fc80000` on, 0x700000 lower). The
chip's facts are data (`targets/chip/esp32c3.json`, each with its source) and its registers come from Espressif's SVD
(`chips/esp32c3.json`). On it run the whole language, with the heap and the garbage collector, and
`ChipSharp.Hardware`'s pins with pulls and events, timers, the clock, the console, a serial port, I2C, SPI, the ADC and
PWM. What the chip does not do, and what has not been tried, is in [The ESP32-C3 limits](#the-esp32-c3-limits).

```powershell
cd examples\esp32c3-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3Blink.dll -t esp32c3-supermini      # chipsharp-output\esp32c3-supermini\Esp32c3Blink.rom.bin
chipsharp flash bin\Release\net10.0\Esp32c3Blink.dll -t esp32c3-supermini      # builds, then ChipSharp's own flasher (esp-rom) writes it at 0x0
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3Blink.rom.bin --ms 1600  # or run it in the simulator
```

```
iram 1.7 KB of 369.8 KB (0.5%), dram 2.4 KB of 379.8 KB (stack 16 KB reserved)
```

## What the chip has

| | ESP32-C3 SuperMini (`esp32c3-supermini`) |
|---|---|
| The program's core | RV32IMC, Zicsr, Zifencei, machine mode only; no A, no FPU |
| CPU clock | 40 MHz, the crystal, undivided: the start-up puts it there whoever started the program. The build refuses any other `clockHz` (the PLL's 80 and 160 MHz are not done yet) |
| Memory for the program | SRAM1, `0x40380000`-`0x403dc710` as instructions and `0x3fc80000`-`0x3fcdef10` as data (379.8 KB): the code, then the constants, variables, heap and stack. What the image loads stays below `0x3fcdc710`, where the ROM keeps its stack while it boots; the ROM's stack and the memory its start-up alone uses (10 KB) are the heap's and the stack's once it has jumped to the program. The ROM's data its functions use (`0x3fcdf060` on) stays out |
| Heap, stack | 266 KB of heap (256 KB before the ROM's stack joined it), 16 KB of stack |
| Flash, the image | 4 MB. `Name.rom.bin` is an ESP image (chip id 5) that `chipsharp flash` writes at `0x0`, where the ROM loads it. `Name.bin` is the same program as an ESP-IDF app, for `0x10000` behind ESP-IDF's bootloader (Wokwi) |
| USB, the console | One USB-C port, the chip's own USB Serial/JTAG (GPIO 18 D-, GPIO 19 D+, `303A:1001`). There is no USB-to-UART bridge. The console is on that port, so the baud rate does not matter; a board file of one's own can put it on UART0 (`"consolePort": "uart0"`, below) |
| Time | SYSTIMER, 16 ticks a microsecond |
| Pins a program has | GPIO 0-10, 20 and 21, every pin the board brings out. 18 and 19 are the USB port's; 11-17 are the flash's and not on the board |
| Serial ports | UART0 on GPIO 21 (TX) and 20 (RX), 100 to 2,500,000 baud |
| I2C | Bus 0 on any two of the pins (the GPIO matrix), 200 Hz to 1 MHz. Arduino's pin map names SDA 8 and SCL 9 |
| SPI | Bus 0 (GP-SPI2) on any of the pins, 39,062 Hz to 20 MHz |
| Analog inputs | 5: ADC1 on GPIO 0-4, 12 bits, read one-shot. The temperature sensor is there too. ADC2 (GPIO 5) is not read: ESP-IDF refuses it on the C3 |
| PWM | 6 outputs (the LEDC) on any of the pins, 5 Hz to 1 MHz |
| Bit streams | 2 pins at once (the RMT's 2 TX channels) on any of the pins, 25 ns ticks of the crystal: `Bitstream` and `Ws2812Pin` for WS2812 LEDs ([Bit streams](../hardware/bitstream.md#the-esp32-s3-c3-c5-and-c6)). Not yet tried on a real board |
| Storage | The SPI flash after the program's image (at 0x0, or at 0x10000 behind ESP-IDF's bootloader), from its first free 4 KB sector to the end of the flash: 4 MB less the image. Erased 4 KB, written a byte at a time, through the ROM's flash functions; the code and the interrupts run on meanwhile ([Storage](../hardware/storage.md)) |
| The board's LED | GPIO 8, a blue LED lit when the pin is **low**. The standard board has no WS2812 ("Plus" and "RGB" variants put one on GPIO 8) |
| Wokwi's part | None for the SuperMini. The examples' circuits use `board-esp32-c3-devkitm-1` and have not been tried in Wokwi |

## Setting up for the ESP32-C3

From ChipSharp 0.2.0, `chipsharp setup -t esp32c3-supermini` installs LLVM, with `--with-fallback` esptool (for
`chipsharp flash --flasher esptool`) and with `--with-emulators` Espressif's QEMU: [Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| LLVM (clang, ld.lld) | Builds the `llvm` code generator's output, as for the ESP32-C6 and the Pico |
| esptool | Only for `chipsharp flash --flasher esptool`, the fallback: `chipsharp flash` writes the board with ChipSharp's own flasher, `esp-rom` ([esp-rom](../tools/esp-rom.md)), which needs no tool |
| Espressif's QEMU for RISC-V | Only for the QEMU tests: `qemu-system-riscv32` with the `esp32c3` machine and its ROM, `esp32c3-rom.bin`, from the archive the ESP32-C6's tests use, `qemu-riscv32-softmmu-esp_develop_9.2.2_20261109-x86_64-w64-mingw32.tar.xz` (`D:\Tools\esp-qemu\qemu\bin`). The tests find it there, or through `CHIPSHARP_ESP_QEMU` or the PATH. Without it, they are skipped and say why |
| The USB driver | None to flash: Windows 10 and 11 take the chip's USB Serial/JTAG as a COM port |

## Build, simulate and flash

- **Build.** `chipsharp build -t esp32c3-supermini` writes `Name.rom.bin` (the ROM-direct image), `Name.bin` (the
  ESP-IDF app) and the `.elf`. It prints both paths, the memory report (the instruction bus's and the data bus's) and a
  line saying which image is which.
- **In the simulator.** `chipsim esp32c3 Name.rom.bin --ms 2000` starts the program as the ROM leaves the chip. Pins,
  buses and inputs come from options: `--input GPIO9=low@200ms`, `--send USB="on\n@100ms"` (or `--send` to UART0),
  `--i2c 0:0x27=lcd1602`, `--spi 0=74hc595@GPIO7` and `--adc GPIO2=1.65V`.
- **In QEMU.** Espressif's QEMU boots the ROM-direct image through the chip's real ROM. Its USB Serial/JTAG controller is
  a stub that reads 0, so a program for QEMU is built with the console on UART0, QEMU's first serial port: a board file
  that inherits the SuperMini, as the tests have it,

  ```json
  { "inherits": "esp32c3-supermini", "consolePort": "uart0" }
  ```

  ```powershell
  esptool --chip esp32c3 merge-bin --fill-flash-size 4MB -o flash.bin 0x0 Esp32c3Blink.rom.bin
  qemu-system-riscv32 -M esp32c3 -display none -drive file=flash.bin,if=mtd,format=raw -serial stdio
  ```

- **In Wokwi.** Upload `Name.bin`, not the `.rom.bin`, on Wokwi's `board-esp32-c3-devkitm-1`: Wokwi puts it at
  `0x10000` behind ESP-IDF's bootloader. This has not been tried.
- **On a board.** `chipsharp flash Name.dll -t esp32c3-supermini` writes `Name.rom.bin` at `0x0` through the board's
  USB-C port with ChipSharp's own flasher, `esp-rom` ([esp-rom](../tools/esp-rom.md)); `--flasher esptool` runs
  `esptool --chip esp32c3 -b 460800 write-flash 0x0 Name.rom.bin` instead. If it cannot connect, hold **BOOT**,
  press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in). This has not been tried.

## The ESP32-C3's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take GPIO numbers. `chipsharp check -t esp32c3-supermini` holds a
program to GPIO 0-10, 20 and 21, and to GPIO 0-4 for `Adc`.

| Pin | On the board | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0, 1 | 0, 1 | ADC1's channels 0 and 1; the 32 kHz crystal's pins (no crystal on the board) |
| 2 | 2 | ADC1's channel 2. Strapping pin |
| 3 | 3 | ADC1's channel 3 |
| 4 | 4 | ADC1's channel 4. JTAG's MTMS when the eFuses pick the pins (JTAG is on USB by default) |
| 5-7 | 5-7 | JTAG's MTDI, MTCK and MTDO, as 4 |
| 8 | 8 | Strapping pin. The board's blue LED, lit when low |
| 9 | 9, BOOT | Strapping pin (low at reset is download mode). The BOOT button, to GND |
| 10 | 10 | |
| 18, 19 | | USB D- and D+: refused |
| 20, 21 | RX, TX | UART0 |

Inputs have `Pull.Up` and `Pull.Down`, and every pin a program has gets pin events. I2C, SPI and PWM reach any of
them through the GPIO matrix. `chipsharp check` and `build` warn where a program uses a strapping pin (2, 8 and 9: the
board file's `"pinWarnings"`), and say what to mind, but not for the uses the board means: the LED (8) driven, BOOT (9)
read, 8 and 9 as I2C's SDA and SCL, and 2 as an input. `--quiet-warnings` leaves the warnings out.

## The console

`Console.Write` goes to the USB Serial/JTAG port, and `Console.Read` and `Console.ReadLine` read it. A failure prints
what .NET prints (an index out of range, for one) and stops at `ebreak`. With `"consolePort": "uart0"` in a board file
of one's own, the console is UART0 alone instead (GPIO 21 TX, GPIO 20 RX, 115200 baud, for a USB-to-UART adapter on
those pins, or QEMU), and a program's `Uart.Open(0, ...)` shares the port with it, as on the ESP32-S3.

## The ESP32-C3's runtime

The runtime is `src/ChipSharp.Runtime.Esp32c3` on the RISC-V runtime (`src/ChipSharp.Runtime.Riscv32`) and the layer it
shares with the other Espressif chips (`src/ChipSharp.Runtime.Espressif`). The C3 is two of the chips before it: its
core and its trap model are the C6's, its peripherals the S3's generation (no PCR: the clocks and resets are SYSTEM's).

- **The start.** `chipsharp_chip_boot` stops what the ROM leaves running: the RTC watchdog and the super watchdog (its
  auto feed on) in RTC_CNTL, MWDT0 and MWDT1. It puts the CPU on the crystal, undivided, and sets `mtvec` to the vector
  table with mode 1 (vectored).
- **Interrupts.** The C3's controller is INTC: the C6's PLIC_MX registers, at `0x600c2104` in the interrupt matrix
  (`CPU_INT_ENABLE`, `TYPE`, `CLEAR`, `PRI_n`, `THRESH`). The matrix routes the 62 sources to CPU lines (a map register
  at 4 × the source holds the line). The table is the C6's, 256-byte aligned: line n goes to its entry n, and every entry
  jumps to the one trap entry. The runtime uses lines 16-22, each level-triggered with priority 1 and a threshold of 1.
  A line is enabled in INTC alone: **the C3 has no `mie` to set.** Its ROM never writes `mie`, and its
  `esprv_intc_int_enable`, which ESP-IDF calls for the C3, is `CPU_INT_ENABLE |= mask` and nothing more (the ROM's code,
  disassembled); no ESP-IDF code for the C3 names `mie`. So the runtime names it nowhere, and chipsim's C3 takes a csr of
  `mie` as the illegal instruction the C3's CSR list makes it.
- **No atomics.** The C3 has no A, so clang emits no `lr`, `sc` or `amo*` (the tests look). ChipSharp's one atomic step,
  an event's add and remove (`Interlocked.CompareExchange` on a reference), takes the heap's lock: interrupts off.
- **The clock.** The CPU on the 40 MHz crystal. Delays, `Stopwatch` and `DateTime.UtcNow` count on SYSTIMER (16 MHz)
  and wait in `wfi`.
- **The events.** The timer event is SYSTIMER's alarm 1, on line 17. The pin event is GPIO's edge interrupt, on line 18.
  The uart event is UART0's RX FIFO, on lines 19 and 20. USB input is line 21, the console's UART0 input (with
  `"consolePort": "uart0"`) line 22, and the delays are line 16.
- **The buses.** I2C0 and GP-SPI2 through the GPIO matrix, clocked from the crystal (their own CLK_CONF and CLK_GATE),
  their clocks and resets in SYSTEM's PERIP_CLK_EN0 and PERIP_RST_EN0.
- **The analog inputs and PWM.** ADC1 one-shot through APB_SARADC, its digital controller on APB (40 MHz: the CPU's
  clock); uncalibrated. PWM is the LEDC's six channels on its four timers, from the crystal (`LEDC_CONF`'s APB_CLK_SEL 3),
  13 bits at most (100% duty is broken at 14 on the C3).
- **Bit streams.** The RMT's 2 TX channels (`espressif_bitstream.h`, shared with the S3, C5 and C6), clocked from the
  crystal (`RMT_SYS_CONF`'s SCLK_SEL 3), each bit one word of the channel's RAM block, refilled as it sends with
  interrupts held off (about 30 us an LED).

## What runs on the ESP32-C3

Every case of the conformance suite runs on chipsim's `esp32c3-supermini`: pins and pulls, the pin event, the delays,
the timer event and the clock, the console both ways, UART0, I2C, SPI, the ADC, PWM, and a failure. The suite's programs
take 14 pins and the board brings out 13, so the adapter uses every one of them and puts SPI's SCK and MOSI on GPIO 18
and 19, which chipsim's USB port does not need. The console's two cases run in QEMU too (`esp32c3-supermini+qemu`,
built with the console on UART0). The C3's QEMU tests run its delays, timer and clock (loaded by QEMU and booted by the
ROM), UART0 both ways with the uart event between the console's lines, `Console.ReadLine` on UART0, a failure, and all
eight examples booted by the ROM.

## A program that uses Wi-Fi: the ESP-IDF build

On `esp32c3-supermini`, a program that calls `ChipSharp.Hardware.Wifi` or `Net` is built as an ESP-IDF app (Wi-Fi wave 2, piece
D2): [the ESP-IDF build](esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5) says how and what the program has
there. Every other program is the freestanding build on this page, byte for byte as before. The chip file's `"espIdf"`
block (`targets/chip/esp32c3.json`) has the ESP32-C3's values, and the runtime is `espidf-riscv`; ESP-IDF's
GCC for RISC-V comes with `chipsharp setup -t esp32c3-supermini --with-wifi`.

```
> chipsharp build Esp32c3Wifi.dll -t esp32c3-supermini
esp32c3-supermini: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
```

The CPU runs at 160 MHz there, the program's task on the one core beside Wi-Fi; the console is ESP-IDF's (UART0 and the
USB-C port, the USB Serial/JTAG); the serial port, I2C, SPI, PWM, the ADC with the temperature sensor, the bit streams,
Storage and ConsolePort are the freestanding build's, with its pins, limits and messages. Not there: `Uart`'s line
control and `Can`, which `chipsharp check` refuses in a Wifi program. The radio joins 2.4 GHz networks (802.11 b/g/n).
The example: [esp32c3-wifi](../../examples/esp32c3-wifi/README.md), the first real join's checklist; proven in QEMU, not
yet on a board.

## Examples for the ESP32-C3

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32c3-supermini` in their folders, or flashed with
`chipsharp flash ... -t esp32c3-supermini`. Each has a `README.md` with its wiring, a Wokwi circuit (not tried) and a
`chipsim esp32c3` command. Eight are the ESP32-C6's on the SuperMini's pins; the last three are the standard set's
knob, shift register and boot count.

| Example | What it does | ESP32-C3 (`.rom.bin`; instruction bus, data bus) |
|---|---|---|
| `esp32c3-blink` | The board's LED (GPIO 8) every half second | 2.2 KB; 1.7 KB, 2.4 KB |
| `esp32c3-button` | BOOT (GPIO 9) toggles the LED through the pin event | 2.2 KB; 1.7 KB, 2.4 KB |
| `esp32c3-timer-blink` | The LED from the timer event, the uptime on the console | 13.4 KB; 12.3 KB, 13.9 KB + heap |
| `esp32c3-serial` | A command prompt on the USB console | 21.8 KB; 16.5 KB, 23.1 KB + heap |
| `esp32c3-classes` | A two-lane traffic light with classes and a list (GPIO 0, 1, 3-6; BOOT) | 14.2 KB; 10.9 KB, 15.5 KB + heap |
| `esp32c3-servo` | A servo on GPIO 10, 1-2 ms pulses at 50 Hz (the LEDC) | 7.2 KB; 5.7 KB, 7.5 KB |
| `esp32c3-lcd-clock` | A DS1307's time on a 16x2 LCD (I2C SDA 8, SCL 9) | 25.4 KB; 21.8 KB, 25.8 KB + heap |
| `esp32c3-lcd-traffic-light` | The Pico's LCD traffic light without its heartbeat (lights 0, 1, 3, button 2, 7-segment turn display): it takes all 13 pins | 20.6 KB; 15.8 KB, 21.9 KB + heap |
| `esp32c3-adc-pwm` | A potentiometer on GPIO 3 (ADC1) sets an LED's brightness on GPIO 10 (PWM at 1 kHz); each 0.1 V on the console | 13.4 KB; 11.6 KB, 13.7 KB |
| `esp32c3-spi-shift-register` | A 74HC595 on SPI (SCK 4, data 6, latch 7) counts 0-9 on a 7-segment digit | 5.8 KB; 4.4 KB, 6.1 KB |
| `esp32c3-storage` | A boot count kept in the flash with `Settings`, printed every 2 s | 10.4 KB; 8.9 KB, 10.9 KB |

## The ESP32-C3 in chipsim

`chipsim esp32c3` (`src/ChipSharp.Simulators/Esp32c3`) is the ESP32-C6's simulator with the C3's numbers, and the
ESP32-S3's peripheral models where the C3 has the S3's. Its sources are ESP-IDF v6.1.1's `soc/esp32c3` and HAL,
Espressif's SVD and `esp32c3.rom.ld`.

- **The core.** `RiscVCore.Esp32c3`: RV32IMC, no A; the C6's PLIC trap model (`mtvec` vectored and 256-byte aligned,
  `mcause` 0x80000000 | line) without `mie` and `mip`, whose csr is an illegal instruction.
- **INTC.** `EspCpuInterrupts`, the C6's PLIC_MX, at `0x104` in the interrupt matrix; the 62-source matrix.
- **The memory.** SRAM1 at `0x40380000` and `0x3fc80000`, one array: a fetch from the data bus's addresses and a byte
  through the instruction bus's are bus errors; the RTC memory; the flash's two mapped ranges.
- **The peripherals.** The S3's generation: UART0 (`EspUart`, with the C3's CONF1 and MEM_CONF fields), I2C0, GP-SPI2, the LEDC (`LedcLayout.Esp32c3`, 6
  channels), the RMT's TX channels (`EspRmt2`, `EspRmt2Layout.Esp32c3`), RTC_CNTL's watchdogs (`EspRtcWatchdog` with WDTCONFIG0 at `0x90`), SYSTEM's peripheral clocks and resets
  (a peripheral whose clock is off reads 0) and the CPU's clock. The C5's and C6's: SYSTIMER, the USB Serial/JTAG port,
  the timer groups' watchdogs, the SAR ADC1. The GPIO block has the C6's layout with 22 pins and IN_SEL's matrix bit 6
  (`EspGpioLayout.Esp32c3`). The ROM's function table is the C3's (`Esp32c5Rom.Esp32c3Functions`).
- **The start.** As the ROM leaves the chip: interrupts off, no line enabled, the CPU on the crystal, the flash-boot
  watchdogs running. A program that forgets the watchdogs fails in chipsim as it would on the chip, and one that names
  `mie` stops at the illegal instruction.
- **How it was checked.** Its addresses and sources are the SVD's and the chip file's (a test reads both). Its tests
  cover the C3 core's traps and missing CSRs and A, INTC at its place, SRAM1's two buses, the start-up and a watchdog
  reset. Every conformance case and the eight examples pass in it, and QEMU agrees where QEMU models the chip.

Espressif's QEMU (`esp32c3` machine) is the second opinion. It runs the chip's real ROM, INTC and SYSTIMER, and UART0
both ways; its CPU takes INTC's lines with no `mie` too. Its USB Serial/JTAG controller is a stub that reads 0, its
GPIO block keeps no output selection (so the servo example stops at its first pulse there), its clock model keeps the
CPU on the PLL whatever is written, and it has no I2C, SPI, LEDC, RMT or ADC (its source, `hw/riscv/esp32c3.c`, has no
RMT device; this laptop has no riscv32 QEMU to run).

## The ESP32-C3 limits

What the ESP32-C3 does not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| **Not yet tried on a real board** | Everything here has run only in chipsim and in Espressif's QEMU: the boot at `0x0`, the watchdog stop, INTC without `mie`, the USB console, the pins, the buses, the ADC and PWM |
| Wokwi | No SuperMini part. The examples' circuits on `board-esp32-c3-devkitm-1` have not been tried |
| The clock | 40 MHz only: the PLL's 80 and 160 MHz are refused until ESP-IDF's switch to them is done and tried. A program that uses Wi-Fi runs at 160 MHz, set by ESP-IDF ([above](#a-program-that-uses-wi-fi-the-esp-idf-build)) |
| The heap | 266 KB. A program that makes no object gets none |
| SRAM | The program runs from SRAM1: up to 379.8 KB with the stack, less the heap when there is one; what it loads (code, constants, the starting values of its variables) stays below `0x3fcdc710`, or the build fails. Behind ESP-IDF's bootloader, the program must load below `0x403ce710` (`0x3fcce710` on the data bus), or the build fails. A program too big for the SRAM runs its own code from the flash and keeps its constants there (code from `0x42000020` on the instruction bus, constants from the 64 KB page after the code's on the data bus, 8 MB of windows, read through the cache; the runtime stays in SRAM1: [Memory](../language/memory.md)). Checked in QEMU from the ROM-direct image; behind ESP-IDF's bootloader by the image's rules only |
| Pins | GPIO 18 and 19 (USB) and 11-17 (the flash's, not on the board) are refused |
| ADC2 | GPIO 5's channel is not read: ESP-IDF refuses ADC2 on the C3 |
| The ADC's calibration | Not done: a reading's scale may be some percent off the nominal |
| Wi-Fi, Bluetooth | Wi-Fi and `Net` through ESP-IDF ([above](#a-program-that-uses-wi-fi-the-esp-idf-build)), not yet tried on a real board; Bluetooth LE through ESP-IDF's NimBLE (step 8: [Bluetooth LE](../hardware/ble.md#the-esp32-c3-c6-and-c5-step-8)), built, not yet tried on a real board |
| `PulseCounter` | The C3 has no pulse counter (no PCNT): `chipsharp check` refuses it |
| The interpreter, the live loader | Not on the C3: the target has no interpreter engine and no live loader (the interpreter is frozen at the chips it has) |
| Deep sleep | Not used |
