# Raspberry Pi Pico and Pico W (RP2040)

Milestones M1 to M3 (done; M1 in the simulator) are Raspberry Pi's RP2040 on the Raspberry Pi Pico (`pico`) and the
Pico W (`pico-w`): two Cortex-M0+ cores (ARMv6-M), 125 MHz, 2 MB of flash and 264 KB of RAM, a heap of 224 KB. It is
built through the `llvm` code generator (triple `thumbv6m-none-eabi`, CPU `cortex-m0plus`; clang and ld.lld), with the
chip's facts as data (`targets/chip/rp2040.json`, `targets/board/pico.json`, `targets/board/pico-w.json`) and its
registers by hand in its runtime, from the RP2040 datasheet (`src/ChipSharp.Runtime.Rp2040`; the chip's file names
Raspberry Pi's SVD, `chips/svd/RP2040.svd`). On it run the whole language, with the heap and the garbage collector; the
console on UART0, 2 serial ports, 4 analog inputs, 16 PWM outputs, 2 I2C and 2 SPI buses; and the interpreter, with
live upload. The Pico W is like the Pico, but its LED is wired to the Wi-Fi chip (CYW43), not a GPIO. What the chip
does not do is in [The RP2040 limits](#the-rp2040-limits).

The first program on a Pico, from `dotnet new console` to the board, is the README's quick start:
[The same program, on a Pico](../../README.md#the-same-program-on-a-pico) and [Run it](../../README.md#run-it).

```powershell
cd examples\pico-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoBlink.dll -t pico      # chipsharp-output\pico\PicoBlink.uf2
chipsharp flash bin\Release\net10.0\PicoBlink.dll -t pico      # builds, then copies the .uf2 to the RPI-RP2 drive
chipsim rp2040 chipsharp-output\pico\PicoBlink.uf2 --ms 3000   # or run it in the simulator
```

`chipsharp build` prints what the program takes; for the README's `Hello`:

```
...\chipsharp-output\pico\Hello.uf2
flash 2.0 KB of 2048 KB (0.1%), RAM 16 bytes of 264 KB (stack 8 KB reserved)
```

## What the chip has

| | Raspberry Pi Pico (`pico`), Pico W (`pico-w`) |
|---|---|
| The program's core | A Cortex-M0+ (ARMv6-M): a 32-bit multiply (`muls`), no divide instruction, no FPU, so float math calls compiler-rt's routines. The boot ROM's fast float routines are not used: they treat subnormal numbers as zero, so results would differ from .NET's |
| CPU clock | 125 MHz: the start-up runs the system PLL from the 12 MHz crystal (clk_sys = clk_peri = 125 MHz, clk_ref = 12 MHz), as pico-sdk's `clocks_init` does |
| Memory for the program | 2 MB of flash at 0x10000000 (an external chip on the board); 264 KB of RAM at 0x20000000. boot2, a 256-byte second-stage bootloader (`boot2_w25q080.bin`), fills the first 256 bytes of flash, so the vector table lands at 0x10000100, where boot2 jumps |
| Heap, stack | 224 KB of heap, 8 KB of stack, 32 KB left for the static fields; a program that makes no object gets no heap at all |
| Flash, the image | A UF2 file (family 0xe48bff56), copied to the `RPI-RP2` drive the boot ROM shows when BOOTSEL is held at power-up |
| USB, the console | The Pico's own USB port does not carry the console: it is UART0 at 115200 baud, GPIO 0 (TX) and GPIO 1 (RX), through a 3.3 V USB-to-serial adapter |
| Time | The timer's 64-bit count of microseconds: the clock; its alarm 0 the delays', its alarm 1 the timer event's |
| Pins a program has | GPIO 0-29; `Pin` ignores any other number. The Pico W: GPIO 0-22 and 26-28, its 23, 24, 25 and 29 are the radio's ([The RP2040's pins](#the-rp2040s-pins)) |
| Serial ports | Two: UART0 (TX GPIO 0, 12, 16 or 28; RX 1, 13, 17 or 29) and UART1 (TX 4, 8, 20 or 24; RX 5, 9, 21 or 25), 120 to 7,812,500 baud |
| I2C | Two: I2C0 (SDA GPIO 0, 4, 8, ..., 28; SCL the pin after each) and I2C1 (SDA 2, 6, 10, ..., 26; SCL the pin after), with the chip's pull-ups on: 2 kHz to 1 MHz |
| SPI | Two: SPI0 (SCK 2, 6, 18 or 22; TX 3, 7, 19 or 23; RX 0, 4, 16 or 20) and SPI1 (SCK 10, 14 or 26; TX 11, 15 or 27; RX 8, 12, 24 or 28): 2 kHz to 62.5 MHz |
| As a device | On another board's bus: [I2C target](../hardware/i2c-target.md) on both I2C buses, to 1 MHz; [SPI peripheral](../hardware/spi-peripheral.md) on both SPI buses, modes 1 and 3, to 10.4 MHz |
| Analog inputs | Four, GPIO 26-29 (29 measures a third of VSYS): 0 to 4095 for 0 to 3.3 V; the temperature sensor, not calibrated (a few degrees off) |
| PWM | 16 outputs, on every GPIO: 8 slices of 2 (GPIO n and n + 16 are the same output), one frequency a slice, 8 Hz to 62.5 MHz |
| Storage | The flash after the program, from its first free 4 KB sector to the end of the 2 MB: about 2 MB less the program. Erased 4 KB, written a byte at a time, through the boot ROM's flash functions; interrupts are off for each sector's erase (45 ms typical) and each 256-byte page's write ([Storage](../hardware/storage.md)) |
| The board's LED | The Pico's on GPIO 25; the Pico W's is wired to the Wi-Fi chip (CYW43), not a GPIO (`"LED": "cyw43:0"`) |
| Wi-Fi | The Pico has none. The Pico W has Infineon's CYW43439 (802.11n, 2.4 GHz) beside the RP2040, on its own SPI (GPIO 23, 24, 25 and 29), which ChipSharp does not drive yet ([Wi-Fi](../hardware/wifi.md)) |
| Wokwi's part | The Raspberry Pi Pico: a new Raspberry Pi Pico project ([Run it](../../README.md#run-it)) |

## Setting up for the RP2040

From ChipSharp 0.2.0, `chipsharp setup -t pico` (or `-t pico-w`, `-t pico-usb`) installs LLVM, and nothing more with
`--with-emulators`: chipsim, which runs the Pico's programs, is built with ChipSharp.
[Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| LLVM (clang and ld.lld) | The `llvm` code generator's toolchain; where ChipSharp finds it is in the README's [What you need](../../README.md#what-you-need) |
| Nothing to flash with | `chipsharp flash` copies the `.uf2` to the Pico's `RPI-RP2` drive (or the one `--port E:\` gives) |
| A 3.3 V USB-to-serial adapter | For the console: its RX to GPIO 0, GND to GND, at 115200 baud |
| The simulator | chipsim needs nothing more: it is built with ChipSharp (`src\ChipSharp.Simulators`). `tools\rp2040-sim`, rp2040js in Node.js, which chipsim is checked against and new scenarios are recorded from: [Node.js](https://nodejs.org) 18 or later, and once `cd tools\rp2040-sim; npm ci` |

## Build, simulate and flash

- **Build.** `chipsharp build -t pico` writes `chipsharp-output\pico\<Name>.uf2` and prints what the program takes of
  the flash and the RAM ([The same program, on a Pico](../../README.md#the-same-program-on-a-pico)).
- **In the simulator.** `chipsim rp2040 <Name>.uf2 --ms 3000` runs it in chipsim, rp2040js ported to .NET ([The RP2040
  and RP2350 in chipsim](../hardware/simulator.md#the-rp2040-and-rp2350-in-chipsim)); the README's
  [Run it](../../README.md#run-it) has what it prints and its options for the pins and the serial ports, and
  [Hardware in the simulators](../hardware/simulator.md) its devices on the buses (`--i2c`, `--spi`), its serial ports,
  analog inputs and PWM. `node tools\rp2040-sim\run.mjs <Name>.uf2 --ms 3000` runs it in rp2040js itself, in Node.js,
  with the same options and lines: the reference chipsim is checked against and new scenarios are recorded from.
- **In Wokwi.** A Raspberry Pi Pico project, an example's `diagram.json` and the `.uf2`: the README's
  [Run it](../../README.md#run-it).
- **On a board.** `chipsharp flash <Name>.dll -t pico` builds the program and copies the `.uf2` to the `RPI-RP2` drive
  the Pico shows when BOOTSEL is held while it is plugged into USB: the README's [Run it](../../README.md#run-it).

## The RP2040's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take GPIO numbers, 0-29; `Pin` ignores any other number.
`chipsharp check -t pico` holds the pins a program gives as constants to the chip's `"pinFunctions"`, `"i2c"` and
`"spi"`, and names a pin a peripheral cannot use: `GPIO 6 cannot be UART1's TX on the target 'pico': ...` (see
[Hardware](../hardware/index.md)).

| Pin | On the board | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0, 1 | GP0, GP1 | UART0's TX and RX: the console; I2C0 SDA, SCL; SPI0 RX (0) |
| 2-7 | GP2-GP7 | I2C1 and I2C0 by pairs; SPI0 (SCK 2 and 6, TX 3 and 7, RX 4); UART1 TX 4, RX 5 |
| 8-15 | GP8-GP15 | SPI1 (RX 8 and 12, SCK 10 and 14, TX 11 and 15); UART1 TX 8, RX 9; UART0 TX 12, RX 13; I2C by pairs |
| 16-22 | GP16-GP22 | SPI0 (RX 16 and 20, SCK 18 and 22, TX 19); UART0 TX 16, RX 17; UART1 TX 20, RX 21; I2C by pairs |
| 23, 24 | on the Pico W, the CYW43439's power switch (23) and SPI data (24): refused there | SPI0 TX 23; SPI1 RX 24; UART1 TX 24; I2C1 SCL 23, I2C0 SDA 24 |
| 25 | the Pico's LED; on the Pico W, the CYW43439's SPI chip select: refused there | UART1 RX 25; I2C0 SCL 25 |
| 26-28 | GP26-GP28 | analog inputs; I2C1 SDA 26, SCL 27; I2C0 SDA 28; SPI1 SCK 26, TX 27, RX 28; UART0 TX 28 |
| 29 | a third of VSYS, an analog input; on the Pico W, the CYW43439's SPI clock: refused there | I2C0 SCL 29; UART0 RX 29 |

Every GPIO is a PWM output: GPIO 2n and 2n + 1 are slice n's, and from GPIO 16 on the slices come round again (see
[PWM outputs](../hardware/pwm.md)).

**The Pico W's radio pins.** On the Pico W, GPIO 23, 24, 25 and 29 are wired to the CYW43439 Wi-Fi chip, which
ChipSharp does not drive yet. A program that drove them would fight the radio or switch it on, so `chipsharp check -t
pico-w` refuses them for every function (`Pin`, `Watch`, `Adc`, `Pwm`, `PulseCounter`, the serial ports and the
buses), and says what each pin is (the board file's `"pinUses"`):

```
GPIO 25 cannot be a pin a program uses on the target 'pico-w'. GPIO 25 is the CYW43 radio's SPI chip select (WL_CS), not an LED: the Pico W's LED is on the radio. A pin a program uses can be GPIO 0 to 22 or 26 to 28.
```

- `Pin.Output(25)`, the Pico's blink, is refused on the Pico W: its LED is on the radio (`"LED": "cyw43:0"`).
- The analog inputs are GPIO 26-28. GPIO 29's VSYS/3 reads only while the radio is idle, which needs its driver.
- The Pico keeps all of GPIO 0-29: the same pins are its power-save pin, VBUS sense, LED and VSYS/3.

## Pico clones with USB-C

Boards sold as "RP2040 Pico" with a USB-C port, often with 4 or 16 MB of flash, build and flash with `-t pico`. Several
boards are sold under that name. What the common ones share with the Pico, and what some add:

- The RP2040, the 12 MHz crystal, GPIO 0-29, the LED on GPIO 25 and BOOTSEL are the Pico's, so `-t pico` fits.
  `chipsharp flash` copies the `.uf2` to the `RPI-RP2` drive as on a Pico.
- More flash than the Pico's 2 MB does no harm: a program has the first 2 MB.
- VCC-GND's YD-RP2040 and boards like it add a **USR** button on GPIO 24 (to GND, no pull-up on the board:
  `Pin.Input(24, Pull.Up)`), a **RESET** button, and a WS2812 RGB LED on GPIO 23, which `Ws2812Pin` lights once the
  pads marked R68 (or RGB) are bridged. There GPIO 23 and 24 are free pins, not the Pico's power-save and VBUS-sense
  pins. Their ADC has a VREF pin of its own: if the pads marked VREF are open, close them (or give VREF a reference)
  before reading `Adc`.
- The flash chip may not be a Winbond one. `boot2_w25q080.bin` starts most; if nothing runs after the copy, a board file
  of your own that inherits `pico` and says `"boot": { "stage2": "boot2_generic_03h.bin" }` starts any, more slowly.
- A bare RP2040 board on Raspberry Pi's reference design, 16 MB of flash and no LED on GPIO 25, has a target of its own:
  [`rp2040-w25q128`](rp2040-w25q128.md) (and `rp2040-w25q128-usb`), with the whole 16 MB and every GPIO free.
- Not yet tried on a real board.

## The console

`Console.Write` and `Console.WriteLine` go to UART0 (GPIO 0, 115200 baud), and `Console.Read` and `Console.ReadLine`
read UART0 (GPIO 1, 115200 baud): 8N1, set up on the first write; a 3.3 V USB-to-serial adapter carries it (the
README's [Run it](../../README.md#run-it)). The board `pico-usb` puts the console on the Pico's own USB port instead, a
CDC serial port with the 1200-baud reset into BOOTSEL ([The console on the Pico's own USB port](index.md#the-console-on-the-picos-own-usb-port));
not yet tried on a real Pico. A failure prints the message .NET prints
there, then the program stops at a breakpoint (see [What C# compiles today](../language/what-compiles.md)).

## The RP2040's runtime

`src/ChipSharp.Runtime.Rp2040`, on `src/ChipSharp.Runtime.ArmV6M` (the runtimes `rp2040` and `armv6m`). Register
addresses and bits are from the RP2040 datasheet; the clock set-up follows pico-sdk's `clocks_init`.

- **The start-up.** boot2, the Pico SDK's, in the first 256 bytes of flash; then the crystal, the system PLL (125 MHz),
  the watchdog's tick generator (the timer counts microseconds), and GPIO and the timer out of reset.
- **The clock.** The timer's 64-bit count of microseconds: `DateTime.Now`, `Clock.Start`, `Stopwatch`,
  `Environment.TickCount`; the delays sleep on its alarm 0 (TIMER_IRQ_0, IRQ 0).
- **The events.** The timer event on alarm 1 (TIMER_IRQ_1, IRQ 1); the pin event on IO_IRQ_BANK0 (IRQ 13), GPIO 0-29's
  edges; the uart event on IRQ 26, which has no peripheral (a "user IRQ"): the UARTs' own interrupts (20 and 21), which
  fill the receive buffers, make it pending.
- **The buses.** Two I2C controllers (GPIO function 3) and two SPI controllers (GPIO function 1).
- **The analog inputs and PWM.** The ADC on GPIO 26-29 and the temperature sensor, a reading 2 microseconds with
  interrupts off; PWM on 8 slices of 2. `Interrupts.Off` is PRIMASK (`cpsid i`), `Pin.PulseIn` SIO's input and the
  timer's microseconds (see [Interrupts off, open-drain lines and pulses](../hardware/interrupts-open-drain-pulses.md)).
- **The pulse counters.** `rp2040_pulse_counter.c`: PIO1's state machines count a pin's rising edges in X (32 bits),
  any GPIO 0-29; `Gate` is a PIO program on a free state machine, in step with the signal to the cycle. PIO1 is
  `Bitstream`'s from its 5th pin on: open the bit streams first ([Pulse counters](../hardware/pulse-counter.md)).

## What runs on the RP2040

The whole language, with the heap and the garbage collector (see [What C# compiles today](../language/what-compiles.md)).
Every sample prints exactly what .NET prints, on the PC and on a simulated Pico: the tests run each one on both and
compare (see [Samples and examples](../tools/samples-and-examples.md) and [Tests](../contributing/tests.md)). The
interpreter runs every sample too, and live upload (`chipsharp run --live`) runs on the Pico, in rp2040js (see
[Interpreter mode](../tools/interpreter-mode.md)).

## Examples for the RP2040

The Pico's examples (`examples/pico-*`), what each does and what it takes of the flash and RAM, are listed in
[Samples and examples](../tools/samples-and-examples.md). Each has a README, the checklist for a real board: its wiring
by GPIO and pin number, `chipsharp build` and `flash` with `-t pico` (or `pico-usb`), the size `build` prints, what the
board shows, and a `chipsim rp2040` command with rp2040js's `run.mjs` command as the reference (for example
[examples/pico-sd-log](../../examples/pico-sd-log/README.md)). `pico-storage` keeps a boot count in the flash after the
program with `Settings`. The examples with the LED on GPIO 25 do not light the Pico W's LED, which is on the Wi-Fi
chip: there is no Pico W example until ChipSharp drives the CYW43439, and an LED of your own on GPIO 25 stands in for
it.

## The RP2040 in rp2040js

`tools/rp2040-sim/run.mjs` runs a `.uf2` in rp2040js, in Node.js: see the README's [Run it](../../README.md#run-it), and
[Hardware in the simulators](../hardware/simulator.md) for its devices on the buses, serial ports, analog inputs and PWM.
rp2040js 1.4.1 has one known fault, the overflow flag of `SBCS` (see [Tests](../contributing/tests.md)); how it times
interrupts and pulses is in [Interrupts off, open-drain lines and pulses](../hardware/interrupts-open-drain-pulses.md).
`chipsim rp2040` is rp2040js 1.4.1 and run.mjs ported to C#: it keeps that fault and rp2040js's other ways, so that a
program prints what it prints in Node.js ([The RP2040 and RP2350 simulators in
chipsim](../contributing/chipsim-rp2.md) lists them).

## The RP2040 limits

What the RP2040 does not do. A limit a program can reach is refused by `chipsharp check` or the build before the
program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| The heap | 224 KB of the 264 KB of RAM |
| The flash | 2 MB, the board's; boot2 has the first 256 bytes |
| Wi-Fi | The Pico W's CYW43439 is not driven yet: `chipsharp check` refuses `ChipSharp.Hardware.Wifi`, saying so. Planned: through the CYW43 driver of the Pico SDK (see [Wi-Fi](../hardware/wifi.md)) |
| The temperature sensor | Not calibrated: a few degrees off (not refused) |
| The boot ROM's float routines | Not used: they treat subnormal numbers as zero (compiler-rt's exact ones instead) |
| **A real board** | M1, blinking the Pico's LED, is done in the simulator (see the [Roadmap](../contributing/roadmap.md)) |
