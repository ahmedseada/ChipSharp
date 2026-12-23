# ATtiny85

**Not yet tried on a real chip or board**: built and checked on the PC and in the simulator only (December 2026).

The ATtiny85 (done in code and in the simulator) is Microchip's ATtiny85 on two targets: the chip on its own
(`attiny85`, an ATtiny85-20PU in its DIP-8 on a breadboard, 8 MHz from its internal oscillator, flashed through ISP:
an Arduino Uno as ISP, or a USBASP) and the
Digispark (`digispark`, the chip soldered on a board with a USB plug and the micronucleus bootloader, 16.5 MHz). One AVR
core of the small kind (avr25: no MUL, no JMP or CALL), 8 KB of flash (6012 bytes below micronucleus on the Digispark)
and 512 bytes of RAM, so no heap. It is built through the `llvm` code generator (`--target=avr`, `-mmcu=attiny85`, the
clang and ld.lld inside Zig), with the chip's facts as data (`targets/chip/attiny85.json`, `targets/board/digispark.json`,
each with its source: the datasheet Atmel-2586Q, avr-libc's `iotn85.h` and `iotnx5.h`, micronucleus's `t85_default`
configuration, Digistump's `boards.txt`). On it run the language without a heap and `ChipSharp.Hardware` but `Uart` and
`Console.Read`: the chip has no UART, and the console is sent bit by bit on a pin. What it does not do is in
[The ATtiny85 limits](#the-attiny85-limits).

```powershell
cd examples\attiny85-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85Blink.dll -t attiny85                 # chipsharp-output\attiny85\Attiny85Blink.hex
chipsharp flash bin\Release\net10.0\Attiny85Blink.dll -t attiny85 --port COM5     # through the Uno as ISP on COM5
chipsharp flash bin\Release\net10.0\Attiny85Blink.dll -t attiny85 --programmer usbasp   # or through a USBASP, no port
chipsim attiny85 chipsharp-output\attiny85\Attiny85Blink.hex --ms 2000           # or run it in the simulator

cd ..\digispark-blink
dotnet build -c Release
chipsharp flash bin\Release\net10.0\DigisparkBlink.dll -t digispark               # micronucleus: plug the board in when it asks
```

```
flash 1.4 KB of 8 KB (17.0%), RAM 20 bytes of 512 bytes (stack 256 bytes reserved)
flash 1.5 KB of 5.9 KB (25.7%), RAM 21 bytes of 512 bytes (stack 256 bytes reserved)
```

## What the chip has

| | The chip on its own (`attiny85`) | Digispark (`digispark`) |
|---|---|---|
| The program's core | AVR (avr25), one core, no FPU, no MUL: float and double in software, multiplications by a loop | the same |
| CPU clock | 8 MHz, the internal RC oscillator (CKSEL 0010); the runtime sets the prescaler to 1 (CLKPR), so a new chip's CKDIV8 (1 MHz) does not slow the program | 16.5 MHz: the PLL's 64 MHz / 4 with OSCCAL as micronucleus tuned it to USB (lfuse 0xE1) |
| Memory for the program | flash 0x0000–0x1FFF (8192 bytes); RAM 0x60–0x25F (512 bytes) | flash 0x0000–0x177B (6012 bytes: Digistump's `upload.maximum_size`); the same RAM |
| Heap, stack | no heap; 256 bytes of stack reserved at the end of RAM. The stack has all the static fields leave, less the 64 bytes of the stack check: with the 20 bytes of the first line above, 512 - 20 - 64 = 428 ([how much stack a program has](uno.md#limits-on-the-uno)) | the same |
| Flash, the image | Intel HEX from 0; STK500 version 1 at 19200 baud through an Uno running ArduinoISP ([avr-serial](../tools/avr-serial.md)), or through a USBASP (`--programmer usbasp`: the flasher `usbasp`), both ChipSharp's own, the flash erased first | Intel HEX from 0; ChipSharp's own client of micronucleus (`micronucleus-usb`) through the board's USB plug (`--flasher micronucleus`: `micronucleus --run`) |
| USB, the console | no USB, no UART: the console is sent bit by bit on PB3 (pin 2), 115200 baud 8N1, read with a USB-UART adapter | the USB plug is micronucleus's (USB 16d0:0753) and no serial port: the console is sent on P0, 115200 baud 8N1 |
| Time | Timer0 at 8 MHz / 64: a count every 8 us, a round of 2.048 ms counted by its overflow | Timer0 at 16.5 MHz / 64: a count every 3.88 us (128/33), a round of 992.97 us |
| Pins a program has | PB0–PB4 (0–4); PB5 is the reset | P0–P4 (PB0–PB4); P3 and P4 are USB's D− and D+ (a pull-up, zeners); P5 is the reset |
| Serial ports | none | none |
| I2C | the USI, two-wire: bus 0, SDA PB0, SCL PB2, 1 kHz to 400 kHz (at or below; 67 kHz for 100 kHz asked), external pull-ups | the same pins (P0, P2) |
| SPI | the USI, three-wire: bus 0, SCK PB2, DO PB1, DI PB0 (RX -1 for none: PB0 stays the program's), modes 0 and 1, 1 kHz to 500 kHz | the same, to 1 MHz |
| Analog inputs | 3: PB2 (ADC1), PB3 (ADC3), PB4 (ADC2), 10 bits against Vcc (5 V); the temperature sensor against 1.1 V | P2, P3, P4 (P3 reads high through USB's pull-up) |
| PWM | 2: PB1 (OC1A) and PB4 (OC1B) on Timer1, at one frequency, 2 Hz to 500 kHz | P1 and P4, 4 Hz to 1.03 MHz |
| Storage | The 512-byte data EEPROM, a byte at a time (3.4 ms each), no erase needed. An ISP chip erase erases it too unless the EESAVE fuse is set ([Storage](../hardware/storage.md)) | The same |
| Bit streams | `Bitstream` and `Ws2812Pin` (WS2812 LEDs) on PB0–PB4, a loop counted in the clock's cycles that writes PORTB with OUT, interrupts off: at 8 MHz a 0 high 250 ns and a 1 high 625 ns of 1250 (`V5`), 375 and 750 (`Classic`) ([Bit streams](../hardware/bitstream.md#the-avrs-atmega328p-atmega32u4-attiny85)) | the same on P0–P4 at 16.5 MHz: 303 and 606 ns of 1212, 424 and 788 of 1273 |
| The board's LED | none: the examples put one on PB4 | P1 (PB1) on the Model A, lit when high (P0 on the Model B) |
| Wokwi's part | `wokwi-attiny85`, not among wokwi-elements: no `diagram.json` | none |

## Setting up for the ATtiny85

From ChipSharp 0.2.0, `chipsharp setup -t attiny85` installs Zig (and avrdude with `--with-fallback`), `-t digispark`
Zig (and micronucleus with `--with-fallback`, for `--flasher micronucleus`), and with `--with-emulators` Arduino's AVR
core for both (whose bootloaders chipsim's bootloader scenarios run; chipsim itself needs nothing more):
[Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| Zig 0.17 or later | the AVR code generator, as for the Uno (`CHIPSHARP_ZIG`, `D:\Tools\zig\zig.exe`, the PATH) |
| avrdude | only for `chipsharp flash --flasher avrdude` (and micronucleus's bootloader, by hand, below): the Arduino IDE's copy, or avrdude on the PATH or in `CHIPSHARP_AVRDUDE`. `chipsharp flash` itself writes the chip with ChipSharp's own flashers, avr-serial and usbasp (`attiny85.json`: `"flasher": "avr-serial"`) |
| An Arduino Uno as ISP | only to flash the chip on its own: the Uno runs Arduino's ArduinoISP sketch ([below](#the-uno-as-isp)) |
| Or a USBASP | only to flash the chip on its own, in place of the Uno: a USBASP on USB, with WinUSB installed once with [Zadig](https://zadig.akeo.ie) (a udev rule on Linux) ([below](#the-usbasp)) |
| micronucleus | only for `--flasher micronucleus` (a Digispark with micronucleus 1.x, or one with the libusb-win32 driver): micronucleus's command-line tool ([releases](https://github.com/micronucleus/micronucleus/releases): v2.6's `micronucleus-cli-...-x86_64-MINGW64_NT-...zip` for Windows; it publishes no checksum), or Digistump's Arduino core's copy; ChipSharp finds it on the PATH, in `D:\Tools\micronucleus` or where `CHIPSHARP_MICRONUCLEUS` says |
| WinUSB | Windows only, once, for the Digispark's bootloader, which ChipSharp's own flasher talks to through WinUSB: [Zadig](https://zadig.akeo.ie) (Options > List All Devices, then within the 6 s the bootloader runs after a plug-in "Digispark Bootloader" or "Unknown Device", USB 16d0:0753, WinUSB). `--flasher micronucleus` needs libusb-win32 there instead (Zadig's, or Digistump's driver package) |
| A udev rule | Linux only, once: a line that lets your user open USB 16d0:0753, which the flash's message gives (`chipsharp setup -t digispark --check` looks for one) |
| A USB-UART adapter | only to read the console: a CP2102, CH340G or PL2303 at 5 V logic, its RX on the console's pin, GND to GND |

## The Uno as ISP

The chip on its own has no bootloader: it is written through ISP, its reset held low while the programmer clocks the
program in on SCK, MOSI and MISO. An Arduino Uno does it with Arduino's ArduinoISP sketch (File > Examples >
11.ArduinoISP; [arduino-examples](https://github.com/arduino/arduino-examples), `examples/11.ArduinoISP`): STK500
version 1 at 19200 baud (its `BAUDRATE`), the target's reset on D10 and SPI on D11, D12, D13, the ISP clock 1 MHz / 6
("slow enough for an ATtiny85 @ 1 MHz", its comment). Upload the sketch to the Uno, then wire:

| Uno | ATtiny85 (DIP-8) |
|---|---|
| `D10` | pin 1, RESET (PB5) |
| `D11` | pin 5, MOSI (PB0) |
| `D12` | pin 6, MISO (PB1) |
| `D13` | pin 7, SCK (PB2) |
| `5V` | pin 8, VCC |
| `GND` | pin 4, GND |

and a **10 uF capacitor from the Uno's RESET to GND** (minus to GND), after the sketch is on it: opening the Uno's port
would otherwise reset it into its own bootloader, and the flasher would talk to that. `chipsharp flash -t attiny85
--port COM5` then talks STK500 version 1 to ArduinoISP at 19200 baud, with ChipSharp's own client
([avr-serial](../tools/avr-serial.md)): it checks the chip's signature, erases the chip (through ISP the flash is
erased first), writes the pages and reads each one back. It writes what avrdude writes with this line, which
`--flasher avrdude` runs:

```
avrdude -c stk500v1 -p attiny85 -P COM5 -b 19200 -U flash:w:Attiny85Blink.hex:i
```

with no `-D`. `--port` is needed (ChipSharp never guesses which serial port is a programmer), and `flash` writes no
fuse ([The fuses](#the-fuses): `chipsharp fuses`). avr-serial has not been tried with a real ArduinoISP yet: only with a model of its command loop
([avr-serial](../tools/avr-serial.md#what-has-been-tried)). PB3 and PB4 are free of the ISP wires, so the console (PB3)
and the examples' LED (PB4) can stay wired while the Uno does.

## The USBASP

A USBASP does what the Uno as ISP does, with no sketch and no capacitor: a small USB programmer (Thomas Fischl's
[USBasp](https://www.fischl.de/usbasp/), and its many clones) with a 10-pin ISP header. It has no COM port:
ChipSharp's own USBASP client (the flasher `usbasp`) finds it on USB by its id, `16c0:05dc`, and its names ("USBasp" by
"www.fischl.de", as avrdude knows it), so `chipsharp flash` needs no `--port` with it.

**Once, on Windows: the driver.** ChipSharp reaches the USBASP through WinUSB, which Windows does not give it by itself.
Plug the USBASP in, run [Zadig](https://zadig.akeo.ie) (a single program, nothing to install), choose Options > List All
Devices, pick **USBasp** (USB ID `16C0 05DC`) in the list, choose **WinUSB** as the driver and press Install (or
Replace) Driver. `chipsharp setup -t attiny85 --check` says which driver it has. (avrdude 8.3, which
`chipsharp setup --with-fallback` installs for `--flasher avrdude`, also takes WinUSB; only the Arduino IDE's older
avrdude needs libusb-win32: avrdude's wiki, "The story on libusb for Windows".) **On Linux**, a udev rule must let your
user open it: the flash's message gives the line, and `chipsharp setup -t attiny85 --check` looks for one.

**The wiring.** The 10-pin plug's pin 1 is marked with a small triangle; the odd pins (1, 3, 5, 7, 9) are one row, the
even ones (2 to 10) the other, 1 and 2 side by side at the triangle's end. Fischl's design puts its own serial lines on
pins 4 and 6, most clones GND, so take GND from pin 10 (or 8):

| USBASP 10-pin header | ATtiny85 (DIP-8) |
|---|---|
| 1, MOSI | pin 5, MOSI (PB0) |
| 5, RST | pin 1, RESET (PB5) |
| 7, SCK | pin 7, SCK (PB2) |
| 9, MISO | pin 6, MISO (PB1) |
| 10, GND | pin 4, GND |
| 2, VCC | pin 8, VCC: only when the USBASP powers the chip (its "supply target" jumper on, set to 5 V); leave it off when the breadboard has its own 5 V |

(The pins are Fischl's schematic, `circuit/USBasp.sch` of usbasp.2011-05-28; the chip's, the datasheet's section 1.)
Pins 3, 4 and 6 stay unconnected (8 is another GND). Then:

```
chipsharp flash bin\Release\net10.0\Attiny85Blink.dll -t attiny85 --programmer usbasp
```

which writes it with ChipSharp's own USBASP client, with no port and no fuse: it checks the chip's signature (the
target's chip, before anything is erased), erases the flash, writes the program page by page, reads it back and
compares it, then lets go of RESET, and the chip runs it. It clocks the ISP at 93.75 kHz, as avrdude's `-B 10` does: a
new chip runs at 1 MHz (its CKDIV8 fuse), and takes an ISP clock below a quarter of its own, 250 kHz (two of its cycles
high and two low at least), while the USBASP's firmware picks 375 kHz unless told otherwise. A USBASP with a firmware
older than 1.3 cannot change its clock, and the chip is not reached: put the jumper on its slow-SCK pins (JP3, "Slow
SCK", 8 kHz) and flash again. When the USBASP is not found, the device is not a USBASP, or the chip does not answer,
`chipsharp flash` says which, and what to check. Not yet tried on a real USBASP: proven against a model of it and the
chip. With `--flasher avrdude --programmer usbasp` it runs avrdude instead, with no port, no speed, no `-D` and no fuse:

```
avrdude -c usbasp -p attiny85 -B 10 -U flash:w:Attiny85Blink.hex:i
```

## The fuses

| Fuse field | A new chip | The chip on its own, 8 MHz (`attiny85`) | A Digispark (micronucleus's `t85_default`) |
|---|---|---|---|
| clock | the internal 8 MHz RC (CKSEL 0010), slowly rising power (SUT 10) | as it came | the PLL (CKSEL 0001), 16 MHz, tuned to 16.5 by micronucleus |
| CKDIV8 | on: **1 MHz** (DS 6.2.7) | **off**: 8 MHz from reset | off |
| brown-out (BODLEVEL) | off | off | **2.7 V** |
| SELFPRGEN | off | off | on, so that micronucleus can write the flash |
| SPIEN, RSTDISBL, DWEN | ISP on, the reset kept, no debugWIRE | as they came: `chipsharp fuses` never changes them | as they came |

(avr-libc's `iotn85.h`: `LFUSE_DEFAULT`, `HFUSE_DEFAULT`, `EFUSE_DEFAULT`; the datasheet's Tables 20-3, 20-4 and 20-5 and
21-7. Each field's bits and its source are in `targets/chip/attiny85.json`'s `"fuseFields"`; the boards' choices in their
`"fuses"`.) The runtime sets the clock prescaler to 1 at start-up, so a program built for `attiny85` runs at 8 MHz on a
chip with its factory fuses too, and this step is optional. To have 8 MHz from reset on, write the board's fuses once
([chipsharp fuses](../tools/chipsharp-command.md#chipsharp-fuses)):

```
chipsharp fuses -t attiny85 --port COM5
chipsharp fuses -t attiny85 --port COM5 --read     # only says what they are
```

or, through the USBASP, `--programmer usbasp` in place of `--port COM5`. It reads the chip's fuses, says by name what
will change (`CKDIV8 on -> off`) and asks before it writes (`--yes` for a script), then reads them back. `--read` says:

```
attiny85: the ATtiny85's fuses, through ArduinoISP on COM5: clock: internal RC 8 MHz, CKDIV8 on, CKOUT off, BOD off, EESAVE off, WDTON off, SELFPRGEN off, SPIEN on, RSTDISBL off, DWEN off
  bytes: low 0x62, high 0xDF, extended 0xFF
  the board file wants CKDIV8 off: chipsharp fuses -t attiny85 writes them
```

**`chipsharp fuses` never writes RSTDISBL on.** PB5 then stops being the reset, and with it ISP: "After this fuse has
been programmed device can be programmed via high-voltage serial mode, only" (DS Table 20-4, note 2). Only a
high-voltage programmer brings such a chip back. The same holds for DWEN (debugWIRE takes the reset pin too) and for SPIEN
off, which ends ISP itself: it refuses a board file that asks for one, and says why. It refuses the Digispark too, whose
micronucleus can neither read nor write fuses.

## Putting the Digispark bootloader on a bare ATtiny85 (for an HW-260 socket board)

The HW-260 board, like AOKIN's "pluggable Digispark", is a Digispark with a DIP-8 socket in place of a soldered chip.
A bare ATtiny85 in it does nothing over USB until it has micronucleus, the Digispark's bootloader, and micronucleus's
fuses. That is a one-time job for the USBASP (or the Uno as ISP), with the chip on the breadboard wired as in
[The USBASP](#the-usbasp). This is documentation only: ChipSharp does not ship micronucleus, and `chipsharp fuses` does not write a
bootloader board's fuses; these are commands to run by hand.

1. Download micronucleus's released bootloader for the ATtiny85, `t85_default.hex`, from its official repository:
   [`firmware/releases/t85_default.hex`](https://github.com/micronucleus/micronucleus/blob/master/firmware/releases/t85_default.hex)
   (the "Download raw file" button). Its fuses are in the same repository's
   [`firmware/configuration/t85_default/Makefile.inc`](https://github.com/micronucleus/micronucleus/blob/master/firmware/configuration/t85_default/Makefile.inc):
   `FUSEOPT = -U lfuse:w:0xe1:m -U hfuse:w:0xdd:m -U efuse:w:0xfe:m` (the PLL's 16 MHz, which micronucleus tunes to
   USB's 16.5; brown-out at 2.7 V, the reset kept; self-programming on, so that micronucleus can write the flash).
2. Write the bootloader, then the fuses, in the folder where the `.hex` is:

   ```
   avrdude -c usbasp -p attiny85 -B 10 -U flash:w:t85_default.hex:i
   avrdude -c usbasp -p attiny85 -B 10 -U lfuse:w:0xe1:m -U hfuse:w:0xdd:m -U efuse:w:0xfe:m
   ```

   (Through the Uno as ISP instead: `-c stk500v1 -P COM5 -b 19200` in place of `-c usbasp -B 10`.) avrdude reads each
   back and says `verified`.
3. Move the chip into the HW-260's socket, notch to the notch. The board is now a `digispark` target:
   micronucleus runs for some 6 s after the board is plugged in (`AUTO_EXIT_MS 6000`), and `chipsharp flash
   <Name>.dll -t digispark` writes the program through it ([On a Digispark](#build-simulate-and-flash), and the WinUSB
   driver for the bootloader, USB `16d0:0753`, under [Setting up](#setting-up-for-the-attiny85)).

**Not 0x5D.** The same Makefile's `FUSEOPT_DISABLERESET` writes the high fuse 0x5D (RSTDISBL programmed), which makes P5
an I/O pin and the chip unreachable by ISP for good. The high fuse here is **0xDD**, the reset kept, so the USBASP can
always take the chip back (to write it again as an `attiny85`, or to update micronucleus).

## Build, simulate and flash

- **Build.** `chipsharp build -t attiny85` or `-t digispark` writes the `.hex` and prints its flash and RAM against 8 KB
  (5.9 KB on the Digispark) and 512 bytes.
- **In the simulator.** `chipsim attiny85 <Name>.hex [--board digispark] --ms 2000` (or `node tools\avr-sim\run.mjs
  <Name>.hex --chip attiny85 [--board digispark] --ms 2000`, which the tests run for now, with the same lines) runs it
  with the chip's model ([below](#the-attiny85-in-the-simulator)): its pins, Timer0 and Timer1, INT0 and PCINT0, the ADC, the
  USI with the simulator's I2C and SPI devices, the watchdog, and the console read from its pin as text, its bits
  timed. Options: `--input PB2=low@200ms`, `--adc PB4=2.5V`, `--adc temp=30C`, `--i2c 0:104=ds1307`,
  `--spi 0=loopback@PB4`, `--console <pin>[@<baud>]`, `--clock <hertz>`.
- **In Wokwi.** Wokwi simulates the ATtiny85 (`wokwi-attiny85`, Timer0 but not Timer1, so the clock runs and PWM
  does not), but its part's drawing is not among the wokwi-elements whose pin positions the repository's circuits are
  checked against: the examples have no `diagram.json`.
- **On the chip on its own.** `chipsharp flash <Name>.dll -t attiny85 --port COM5`: ChipSharp's own STK500 client
  (avr-serial) through the Uno as ISP; or
  `chipsharp flash <Name>.dll -t attiny85 --programmer usbasp`: through a USBASP, no port. When the programmer does not
  reach the chip, the message says to check the wiring (the programmer's pins to the chip's), and for the Uno the
  capacitor.
- **On a Digispark.** Unplug the board, run `chipsharp flash <Name>.dll -t digispark`, and plug the board in when it
  says (60 s at most: the board's `"micronucleus": { "timeout": 60 }`). ChipSharp's own client of the bootloader
  (`micronucleus-usb`) waits for it (USB 16d0:0753), checks that it is micronucleus 2.x on an ATtiny85 and that the
  program fits below it, erases the flash, writes the program (with the jump to the bootloader at address 0 and the
  program's own start in the bootloader's table, as micronucleus's own tool does) and starts it. A board plugged in
  before runs its old program; a board ChipSharp never sees is, on Windows, one without WinUSB, on Linux one without the
  udev rule; a USB 3 port can miss the bootloader's low-speed USB, where a USB 2 port or a hub does not. A board with
  micronucleus 1.x is refused, saying to flash it with `--flasher micronucleus`, which runs micronucleus's own tool
  (`micronucleus --run --timeout 60 <Name>.hex`); so does one whose bootloader has the libusb-win32 driver. With
  `CHIPSHARP_USB_TRACE=<file>` every USB transfer is written to the file.

## The ATtiny85's pins

`Pin`, `Adc`, `Pwm`, `I2c` and `Spi` take the pin's bit of port B, 0 to 4. `chipsharp check` names them PB0–PB4 on the
chip and P0–P4 on the Digispark, and refuses 5 (the reset) and any other.

| Pin | DIP-8 | Digispark | Besides `Pin` (input, output, `Watch`) |
|---|---|---|---|
| 0 | 5 | P0 | I2C SDA, SPI DI (not with RX -1); the Digispark's console; its Model B's LED |
| 1 | 6 | P1 | PWM (OC1A), SPI DO; the Digispark's LED (Model A) |
| 2 | 7 | P2 | I2C SCL, SPI SCK, INT0, analog input (ADC1) |
| 3 | 2 | P3 | analog input (ADC3); the chip's console; the Digispark's USB D− (1.5 kOhm pull-up, 3.6 V zener) |
| 4 | 3 | P4 | PWM (OC1B), analog input (ADC2); the Digispark's USB D+ (3.6 V zener) |
| (5) | 1 | P5 | the reset: no pin of a program's |

Every pin can be watched: PB2 through INT0 (the chip keeps the edge), the others through the pin change interrupt.

## The console

The ATtiny85 has no UART, so the runtime sends the console's text bit by bit on a pin, the board's `"consoleTx"`: PB3
on the chip on its own, P0 on the Digispark (off its USB pins, its LED and its analog input P2), 115200 baud, 8N1. Each
bit is put on the pin by an OUT and timed by the instructions' cycles: 69 cycles at 8 MHz (115942 baud, 0.6% fast), 143
at 16.5 MHz (115385 baud, 0.2% fast), a loop of 4 cycles a turn and some NOPs, from one OUT to the next exactly.
Interrupts are held off for each byte (87 us), so an interrupt that comes meanwhile waits that long at most; Timer0's
round is longer than two bytes, so the clock loses nothing. The pin drives high (the line idle) from the first write on,
for a byte's time before the first start bit, and is the console's from then on: `Adc`, `Pwm`, `I2c` and `Spi` stop
the program when they are given it afterwards. A failure's message (`Unhandled exception. ...`) goes there too.

Read it with a USB-UART adapter (CP2102, CH340G, PL2303) at 5 V logic: its RX on the pin, GND to GND, a terminal at
115200 baud on the adapter's port. The chip on its own runs on its factory-calibrated oscillator (10% at most, the
datasheet says; typically much closer at 5 V): a console of garbage only is a clock off by more than a serial line
allows (some 4%). The Digispark's clock is micronucleus's, tuned to the USB's frames.

There is no `Console.Read`: receiving bit by bit at 115200 baud needs the start bit's edge seen within half a bit (4
us), which Timer0's interrupt delays longer at 8 MHz. `chipsharp check` refuses it (the target's `"consoleInput":
false`), and `Uart` (`"uart": 0`).

## The ATtiny85's runtime

`src/ChipSharp.Runtime.Attiny85`, on the AVR runtime (`src/ChipSharp.Runtime.Avr`: start-up, the vector table, the
multiply and divide helpers, float in software, the stops), native only. The AVR runtime's assembly needed no change for
the avr25 core: its JMP, CALL and MUL were already macros (`XJMP`, `XCALL`, `__AVR_HAVE_MUL__`) that turn into RJMP,
RCALL and the shift-and-add loops of `__mulsi3`, `__mulhi3` and `__mulqi3`; the vector table is 15 RJMPs. RJMP and
RCALL reach ±4 KB, and the 8 KB chip's program counter wraps round, so every address is in reach (ld.lld writes the
offset's low 12 bits).

- **The clock.** Timer0 counts the clock / 64 in normal mode (its compare outputs off), and its overflow (TIM0_OVF)
  adds a round's microseconds to a 64-bit count, the round's fraction carried (992 32/33 us on the Digispark). Reading
  the clock with interrupts off takes in an overflow that has come and clears its flag, so the delays and the clock go on
  with interrupts off. A delay below 1 ms is a loop of the instructions' cycles (8 or 17 a microsecond); longer, it
  watches Timer0's count from its first instruction, at most a count late (8 us at 8 MHz, 3.9 us at 16.5 MHz) and
  some 30 us at 8 MHz, 15 at 16.5, of its own instructions. The microseconds are made counts by shifts and adds that
  the optimizer cannot make a multiplication again: avr25's software multiply takes hundreds of cycles.
- **The events.** The pin event on INT0 (PB2, its edges the chip's) and PCINT0 (the others, compared with the levels
  seen last); the timer event on Timer0's compare A, set at most half a round ahead.
- **The buses.** The USI: two-wire for I2C as Atmel's AVR310 (start, 8 bits and the acknowledge by the counter's
  overflow, a USITC strobe for each SCL edge, clock stretching up to 25 ms, then a stop), three-wire for SPI as AVR319
  (16 strobes a byte, modes 0 and 1); one at a time, as they share PB0 and PB2. `Spi.Open` takes RX -1 for a bus that
  only sends (a shift register, a display), as the Uno's does: the three-wire mode does not take PB0 over (it reads DI
  only from a pin made an input), so the runtime leaves PB0's direction and level alone and it is a pin of the program's:
  a latch, a chip select, or the Digispark's console once the bus is open (`Spi.Open` itself still stops the program
  when the console has written on PB0, as it does with RX 0). TX is PB1, never -1: DO drives PB1 whenever it is an
  output.
- **The analog inputs and PWM.** The ADC at the clock / 64 or / 128 (125 and 129 kHz), against Vcc; the temperature
  sensor against 1.1 V (1 ms to settle, the first reading dropped), by the datasheet's typical line, made a double from
  its 256ths without the float arithmetic. PWM on Timer1 in PWM mode: the smallest prescaler of 1 to 16384 whose period
  fits 256 counts, OCR1C its top, OC1A (PB1) and OC1B (PB4) set at 0 and cleared at their compare, a duty cycle from
  the double's bits (the double multiply would take 3 KB). Timer0's own outputs (OC0A on PB0, OC0B on PB1) are no PWM
  outputs: Timer0 is the clock's, and its period cannot change. So PB0 has no PWM; PB1 and PB4 have Timer1's, at one
  frequency.
- **Bit streams.** The AVR runtime's loop counted in cycles (`avr_bitstream.c` and `.S`), which writes PORTB with OUT:
  at 8 MHz a byte's 8 bits written out (10 cycles a bit), at 16.5 MHz a bit at a time (a loop of some 60 bytes each
  shape). Interrupts wait while the bits go, some 30 us an LED, so a chain longer than Timer0's round (some 68 LEDs at
  8 MHz, 34 at 16.5 MHz) makes the clock lose a round. A ring of 16 LEDs with `Ws2812Pin` takes 5.7 KB, which fits the
  Digispark's 6012 bytes with some 180 to spare.

## What runs on the ATtiny85

The language without a heap, as on the Uno: structs, static fields, stack arrays (`stackalloc`), string interpolation
into the console, `Span<byte>` for the buses. What fits is the limit: 8 KB, 6012 bytes on the Digispark. The double
arithmetic alone takes 3 to 4 KB a function (`__adddf3`, `__muldf3`, `__divdf3`), so a program that writes a double or
computes with one rarely fits; `Pwm.Duty` and `Adc.Temperature` take and give doubles without it.

## Examples for the ATtiny85

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t attiny85` (or `-t digispark`) in their folders, or
flashed with `chipsharp flash`; each has a `README.md` with its wiring, and the consoles' the USB-UART adapter's.

| Example | What it does | Flash, RAM |
|---|---|---|
| `attiny85-blink` | an LED on PB4, half a second on, half off; the Uno-as-ISP wiring and the fuses | 1.4 KB, 20 bytes |
| `attiny85-button` | a button on PB2 (INT0) toggles the LED on PB4 | 1.1 KB, 23 bytes |
| `attiny85-serial` | a count and the chip's temperature on the console (PB3) | 5.2 KB, 70 bytes |
| `digispark-blink` | the Digispark's LED (P1) | 1.5 KB, 21 bytes |
| `digispark-serial` | a count and the uptime on the console (P0), the LED blinking | 4.9 KB, 70 bytes |
| `digispark-button` | a button on P2 (INT0) toggles the Digispark's LED (P1) | 1.1 KB, 24 bytes |

The examples below use PB0 to PB2 only, the pins the Digispark keeps free of its USB (PB3, PB4), so each builds for
both targets, its README with a section for each, the LED on PB1 (the Digispark's own, P1). Flash and RAM for
`attiny85`, then `digispark`:

| Example | What it does | `attiny85` | `digispark` |
|---|---|---|---|
| `attiny85-timer-blink` | the LED on PB1 blinked from the timer event (Timer0's compare A) | 1.6 KB, 30 bytes | 1.8 KB, 30 bytes |
| `attiny85-adc-pwm` | a potentiometer on PB2 (ADC1) sets the LED's brightness on PB1 (Timer1's PWM): the reading is the pulse in microseconds of a 1024 us period; nothing printed, as a console line would not fit the Digispark | 5.3 KB, 32 bytes | 5.6 KB, 33 bytes |
| `attiny85-i2c-lcd1602` | a title and a count on a 16x2 LCD at address 39, I2C on the USI (SDA PB0, SCL PB2) | 6.8 KB, 74 bytes | does not fit: 7.0 KB asked, 1.2 KB more than 5.9 KB |
| `attiny85-spi-shift-register` | 0 to 9 on a 7-segment digit through a 74HC595 on the USI's SPI (DS PB1, SHCP PB2), the latch on PB0 | 4.7 KB, 25 bytes | 4.8 KB, 26 bytes |
| `attiny85-storage` | the start-ups counted in a byte of the EEPROM (`Storage` on its own) and blinked on the LED; an ISP upload erases the EEPROM, a micronucleus upload does not | 4.5 KB, 67 bytes | 4.7 KB, 68 bytes |

## The ATtiny85 in the simulator

`node tools\avr-sim\run.mjs <Name>.hex --chip attiny85 [--board digispark] --ms 2000` runs the image in avr8js with the
ATtiny85's model (`tools/avr-sim/attiny85.mjs`, which run.mjs hands `--chip attiny85` to; the Uno's, the Nano's and the
Pro Micro's runs print what they did), from the datasheet (Atmel-2586Q). `chipsim attiny85 <Name>.hex [--board
digispark] --ms 2000` runs the same model in .NET (`src/ChipSharp.Simulators/Avr/Attiny85Chip.cs`, with its Timer1, USI
and console, ported from attiny85.mjs on chipsim's port of avr8js), with the same options and lines: each of the 20 runs
of the ATtiny85 the tests made prints the same in chipsim (`tests/scenarios/avr`). `chipsim atmega328p <Name>.hex
--chip attiny85 ...` hands the run to it, as run.mjs does. The table holds for both:

| Part | The model |
|---|---|
| Memory, the core | 8 KB of flash, the program counter wrapping round its 4K words (as RJMP and RCALL count on); 512 bytes of RAM at 0x60; 512 bytes of EEPROM. An instruction the avr25 core lacks (MUL, MULS, MULSU, FMUL, JMP, CALL, ELPM, EIJMP, EICALL), which avr8js would run, stops the run (exit code 3) |
| Port B | PB0–PB5 (avr8js's port), printed as `PB0 high`; `--input PB2=low@200ms` (or `P2`) |
| INT0, PCINT0 | the model's own on GIMSK, GIFR, MCUCR's ISC0 and PCMSK (avr8js's port takes an ATmega's registers) |
| Timer0 | avr8js's 8-bit timer on this chip's registers, bits (TOV0 1, OCF0B 3, OCF0A 4 of TIFR) and vectors (5, 10, 11); TIFR written as the chip does, a one clearing that flag alone |
| Timer1 | the model's own (avr8js's counts up and down in PWM mode, the chip up to OCR1C): CK / 2^(CS1 − 1), normal, CTC and PWM modes, OC1A on PB1 and OC1B on PB4 set at 0 and cleared at their compare, OCR1A and OCR1B taken at OCR1C, TOV1, the compare interrupts (vectors 3, 4, 9); its outputs measured as `PB1 PWM 1000.00 Hz, duty 25.20% (252.00 us high)`. Not the PLL's clock, the dead times or the complementary outputs |
| The ADC | avr8js's, with this chip's ADMUX: ADC0–ADC3 (PB5, PB2, PB4, PB3), the temperature sensor, the band gap, GND; Vcc, 1.1 V and 2.56 V; `--adc PB4=2.5V`, `--adc temp=30C` (300 at 25 C, 1.12 a degree, the runtime's line) |
| The USI | the model's own: two-wire (SDA PB0, SCL PB2, open drain, the bus's pull-ups, a device pulling SDA or holding SCL low, the start and stop detectors) with tools/rp2040-sim's I2C devices (`--i2c 0:104=ds1307`); three-wire (USCK PB2, DO PB1, DI PB0, modes 0 and 1) with its SPI devices (`--spi 0=loopback@PB4`); the 4-bit counter by strobes or USCK's edges, USIOIF, USIBR |
| The watchdog, the clock prescaler | avr8js's, on WDTCR and CLKPR; a watchdog reset stops the run |
| The console | the board's pin (PB3, or P0 with `--board digispark`; `--console <pin>[@<baud>]`, `--console none`) read as a USB-UART adapter's RX would, each byte decoded at its bits' middles: `CONSOLE: count 1` lines, the first byte's bit width as measured (`CONSOLE 115942 baud, 8N1 on PB3 (bit 8.625 us = 69.00 cycles, 0.6% fast)`), and an error (exit code 3) for a byte more than 2% off the speed, an edge more than 5% of a bit off its place, a framing error or a short stop bit; `--usart0 <file>` keeps its bytes |

The examples' READMEs give each one's command; `Attiny85SimulatorTests` and `Attiny85ExampleTests` run them, in
tools/avr-sim for now. `examples/digispark-serial`, in its output folder, `chipsim attiny85 DigisparkSerial.hex --board
digispark --ms 2100`:

```
booting DigisparkSerial.hex (5045 bytes of flash), running 2100 ms of simulated time on an ATtiny85 at 16.5 MHz (digispark)
[     0.041 ms] PB1 low
[     0.667 ms] CONSOLE 115385 baud, 8N1 on PB0 (bit 8.667 us = 143.00 cycles, 0.2% fast)
[     4.860 ms] CONSOLE: ChipSharp on a Digispark: a count every second
[     6.855 ms] CONSOLE: count 0, up 4 ms
[     6.863 ms] PB1 high
[  1009.282 ms] CONSOLE: count 1, up 1006 ms
[  1009.290 ms] PB1 low
[  2011.702 ms] CONSOLE: count 2, up 2009 ms
[  2011.710 ms] PB1 high
[  2100.000 ms] stopped: 2100 ms of simulated time have passed
```

## The ATtiny85 limits

What the ATtiny85 does not do, and what has not been tried. A limit a program can reach is refused by `chipsharp check`
or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| The heap | none: 512 bytes of RAM; what makes an object is refused |
| The flash | 8 KB, 6012 bytes on the Digispark; the double arithmetic takes most of it; the build says what does not fit |
| Pins | PB5 (the reset) is no pin; the Digispark's P3 and P4 are USB's, with its pull-up and zeners |
| Serial ports, `Console.Read` | none: refused |
| PWM | PB1 and PB4 only, at Timer1's one frequency; a servo's 50 Hz has steps of 128 us (124 us on the Digispark) |
| I2C, SPI | one at a time (the USI); I2C needs the bus's pull-ups (the USI's two-wire mode has none); SPI modes 2 and 3 stop the program |
| The console's pin | the console's once the program writes to it; not checked for `Pin` or `Bitstream` |
| Bit streams | at 8 MHz up (the chip's `"bitstream.clockHz"`: a board file at a slower clock is refused by `check`), from bytes in RAM; interrupts off while the bits go, the clock losing a round past some 68 LEDs (34 on the Digispark) |
| Timer0's PWM, the PLL's clock for Timer1, the 2.56 V reference, sleep | not used (the EEPROM is `Storage`'s) |
| **Not yet tried on a real chip** | everything: the boards and chips are on order; it has run in the simulators only, the model of tools/avr-sim and chipsim's port of it |
