# ATmega328P on its own

**Not yet tried on a real chip**: built and checked on the PC only (December 2026).

The ATmega328P on its own (done in code) is the Arduino Uno's chip without the Uno: an ATmega328P-PU in its DIP-28 on a
breadboard, with no bootloader, flashed through ISP (an Arduino Uno as ISP, or a USBASP). It has two targets, one for
each clock: `atmega328p-bare`, 8 MHz from the chip's internal oscillator, with the chip as it comes (no fuse changed),
and `atmega328p-bare-16mhz`, 16 MHz from a crystal, once `chipsharp fuses` has written its fuses. One AVR core (avr5), 32
KB of flash, all of it the program's (no bootloader), and 2 KB of RAM, so no heap. It is built as the Uno is, through
the `llvm` code generator (`--target=avr`, `-mmcu=atmega328p`, the clang and ld.lld inside Zig), with the board's facts as
data (`targets/board/atmega328p-bare.json`, `targets/board/atmega328p-bare-16mhz.json`, each with its source: Microchip's
datasheet "ATmega328/P", Atmel-42735B-ATmega328/P_Datasheet_Complete-11/2016, avr-libc's `iom328p.h`, Arduino's
`boards.txt`). The pins are numbered as the Uno's, so every program written for the Uno builds for both boards as it is,
and so do the Uno's examples. On it run the language without a heap and all of `ChipSharp.Hardware`, as on the Uno
([Arduino Uno](uno.md)). What it does not do is in [The ATmega328P limits](#the-atmega328p-limits).

```powershell
cd examples\uno-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoBlink.dll -t atmega328p-bare                      # chipsharp-output\atmega328p-bare\UnoBlink.hex
chipsharp flash bin\Release\net10.0\UnoBlink.dll -t atmega328p-bare --programmer usbasp  # through a USBASP
chipsharp flash bin\Release\net10.0\UnoBlink.dll -t atmega328p-bare --port COM5          # or through the Uno as ISP on COM5
```

```
flash 1.2 KB of 32 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)
```

## What the chip has

| | 8 MHz, the internal oscillator (`atmega328p-bare`) | 16 MHz, a crystal (`atmega328p-bare-16mhz`) |
|---|---|---|
| The program's core | AVR (avr5), one core, no FPU: float and double in software | the same |
| CPU clock | 8 MHz from the internal RC oscillator (the factory's CKSEL 0010). A new chip divides it by 8 (its CKDIV8 fuse: 1 MHz); the runtime sets the clock prescaler to 1 at start-up (CLKPR), so the program runs at 8 MHz with the fuses as they came | 16 MHz from a crystal on XTAL1 and XTAL2 (pins 9, 10), once the low fuse is 0xFF ([The fuses](#the-fuses)) |
| Memory for the program | flash 0x0000–0x7FFF (32768 bytes: no bootloader); RAM 0x100–0x8FF (2 KB) | the same |
| Heap, stack | no heap; 512 bytes of stack reserved at the end of RAM | the same |
| Flash, the image | Intel HEX from 0, written through ISP by ChipSharp's own flashers: `usbasp` through a USBASP (`--programmer usbasp`), or [avr-serial](../tools/avr-serial.md)'s STK500 at 19200 baud through an Uno running ArduinoISP; the flash erased first | the same |
| USB, the console | no USB: the console is USART0, TX on PD1 (pin 3), RX on PD0 (pin 2), 115200 baud 8N1 (111111 really, 3.5% slow), through a USB-UART adapter | the same pins, 115200 baud (117647, 2.1% fast, as the Uno's) |
| Time | Timer1 at 8 MHz / 8: a count every microsecond | Timer1 at 16 MHz / 8: a count every half microsecond, as the Uno's |
| Pins a program has | D0–D13 and A0–A5, the Uno's numbers (0–19) | the same |
| Serial ports | USART0 (D0, D1), 245 to 1000000 baud | USART0, 489 to 2000000 baud |
| I2C | the TWI, bus 0, SDA on A4 (pin 27), SCL on A5 (pin 28), 245 Hz to 400 kHz | 490 Hz to 400 kHz |
| SPI | bus 0, SCK D13 (pin 19), TX D11 (pin 17), RX D12 (pin 18), 8 MHz / 2 to 128: 62.5 kHz to 4 MHz | 16 MHz / 2 to 128: 125 kHz to 8 MHz |
| As a device on another board's bus | [I2C target](../hardware/i2c-target.md) on the I2C pins, to 400 kHz; [SPI peripheral](../hardware/spi-peripheral.md) with SCK D13, TX D12, RX D11, select D10 (pin 16), to 1 MHz with a pause between the bytes | the same, SPI to 2 MHz |
| Analog inputs | 6: A0–A5 (pins 23–28), 10 bits against AVCC (5 V); the temperature sensor | the same |
| PWM | D3, D5, D6, D11 on Timer0 and Timer2 (15 Hz to 31 kHz, half the Uno's frequencies); D9 on Timer1, any frequency from 1 Hz to 5 kHz, to the microsecond | the Uno's: 30 Hz to 62.5 kHz; D9 1 Hz to 10 kHz, to the half microsecond |
| Storage | the 1 KB data EEPROM, a byte at a time ([Storage](../hardware/storage.md)); an ISP chip erase erases it too unless the EESAVE fuse is set | the same |
| Bit streams | `Bitstream` and `Ws2812Pin` (WS2812 LEDs) on D0–D13 and A0–A5, a loop counted in the clock's cycles, interrupts off: 10 cycles a bit leave room for OUT only, so a loop of each timing for each port (B, C, D), the 8 MHz images 0.9 KB larger; a 0 high 250 ns and a 1 high 625 ns of 1250 (`V5`), 375 and 750 (`Classic`), the RC oscillator's error moving them all alike ([Bit streams](../hardware/bitstream.md#the-avrs-atmega328p-atmega32u4-attiny85)) | the Uno's: ST, one loop for every port; 313 and 625 ns, 375 and 813 |
| The board's LED | none: put one on D13 (PB5, pin 19) through a 1 kOhm resistor, as the Uno's LED "L" | the same |
| Wokwi's part | none (Wokwi's Uno runs at 16 MHz) | Wokwi's `wokwi-arduino-uno` runs the `.hex` as it runs the Uno's: the same chip and clock |

## Setting up for the ATmega328P

`chipsharp setup -t atmega328p-bare` installs Zig (and avrdude with `--with-fallback`), as for the Uno, and names the
drivers below:
[Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| Zig 0.17 or later | the AVR code generator, as for the Uno (`CHIPSHARP_ZIG`, `D:\Tools\zig\zig.exe`, the PATH) |
| avrdude | only for `chipsharp flash --flasher avrdude`: `chipsharp setup --with-fallback`'s, the Arduino IDE's copy, or avrdude on the PATH or in `CHIPSHARP_AVRDUDE`. `chipsharp flash` itself writes the chip with ChipSharp's own flashers, avr-serial and usbasp (`atmega328p-bare.json`: `"flasher": "avr-serial"`) |
| A USBASP, or an Uno as ISP | to flash the chip, which has no bootloader, and to write its fuses (`chipsharp fuses`): [the USBASP](attiny85.md#the-usbasp) (once on Windows: WinUSB with [Zadig](https://zadig.akeo.ie)), or an Uno running Arduino's ArduinoISP sketch ([The Uno as ISP](attiny85.md#the-uno-as-isp)) |
| A USB-UART adapter | to read the console: a CH340G (USB `1a86:7523`), CP2102 (`10c4:ea60`) or PL2303 (`067b:2303`) at 5 V logic; Windows Update installs each one's driver |
| For the 16 MHz board | a 16 MHz crystal and two 22 pF capacitors, and its fuses written once with `chipsharp fuses` ([The fuses](#the-fuses)) |

## The chip on a breadboard

The least the chip needs (the datasheet's Figure 5-1 has the pins, 13.2.3 the crystal):

- **Power**: pins 7 (VCC) and 20 (AVCC) to 5 V, pins 8 and 22 to GND, and a 100 nF capacitor across 7 and 8 and another
  across 20 and 22, close to the chip. AVCC must be wired even without the ADC: it feeds port C. The 5 V can come from
  the USB-UART adapter's 5V pin or from the USBASP (its "supply target" jumper): one of them, not both.
- **Reset**: a 10 kOhm resistor from pin 1 (RESET) to 5 V. A push button from pin 1 to GND restarts the program.
- **The 16 MHz board only**: the crystal between pins 9 and 10, a 22 pF capacitor from each of them to GND.
- **The examples' LED**: D13 is PB5, pin 19, which is also the ISP's SCK: an LED with a 1 kOhm resistor to GND there
  flickers while the chip is written, as the Uno's LED "L" does, and does no harm.

## Flashing through ISP

The chip has no bootloader, so it is written through ISP: its RESET held low while the programmer clocks the program in
on SCK, MOSI and MISO. `chipsharp flash` writes only the flash, never a fuse: `chipsharp fuses` does ([The fuses](#the-fuses)).

**Through a USBASP** (`--programmer usbasp`, no port: ChipSharp's own USBASP client finds it on USB). Install its
driver once with Zadig, as [The USBASP](attiny85.md#the-usbasp) says, then wire its 10-pin header (take GND from pin 10
or 8):

| USBASP 10-pin header | ATmega328P (DIP-28) |
|---|---|
| 1, MOSI | pin 17, MOSI (PB3, D11) |
| 5, RST | pin 1, RESET (PC6) |
| 7, SCK | pin 19, SCK (PB5, D13) |
| 9, MISO | pin 18, MISO (PB4, D12) |
| 10, GND | pin 8 (and 22) |
| 2, VCC | pins 7 and 20: only when the USBASP powers the chip (its supply jumper on, 5 V) |

```
chipsharp flash bin\Release\net10.0\UnoBlink.dll -t atmega328p-bare --programmer usbasp
```

writes it with ChipSharp's own USBASP client, the flasher `usbasp` (UsbAspFlasher.cs), as
`avrdude -c usbasp -p atmega328p -B 10 -U flash:w:UnoBlink.hex:i` does (`--flasher avrdude --programmer usbasp` runs
that line). It keeps the ISP clock at 93.75 kHz, as `-B 10` does: a new chip runs at 1 MHz while it is written (its
fuses' clock; the runtime's prescaler is set only once the program runs) and takes an ISP clock high and low for more
than two of its cycles each (DS 31.8, "Serial Downloading"). An old USBASP firmware that cannot slow its clock needs
the jumper on its slow-SCK pins (JP3).

**Through the Uno as ISP** (`--port` with the Uno's port): upload Arduino's ArduinoISP sketch to the Uno, put a 10 uF
capacitor from the Uno's RESET to GND, and wire:

| Uno | ATmega328P (DIP-28) |
|---|---|
| `D10` | pin 1, RESET |
| `D11` | pin 17, MOSI (PB3) |
| `D12` | pin 18, MISO (PB4) |
| `D13` | pin 19, SCK (PB5) |
| `5V` | pins 7 and 20 |
| `GND` | pins 8 and 22 |

```
chipsharp flash bin\Release\net10.0\UnoBlink.dll -t atmega328p-bare --port COM5
```

talks STK500 version 1 to ArduinoISP with ChipSharp's own client ([avr-serial](../tools/avr-serial.md)): the chip
erased, the pages written and read back, as `avrdude -c stk500v1 -p atmega328p -P COM5 -b 19200 -U
flash:w:UnoBlink.hex:i` writes them (`--flasher avrdude` runs that line). The 16 MHz board is flashed the same way,
with `-t atmega328p-bare-16mhz`. When the programmer does not reach the chip, the message gives this wiring for the
programmer used; a chip whose fuses pick the crystal answers only with the crystal in place.

## The fuses

| Fuse field | A new chip | `atmega328p-bare` (8 MHz) | `atmega328p-bare-16mhz` |
|---|---|---|---|
| clock | the internal 8 MHz RC (CKSEL 0010), slowly rising power (SUT 10) | as it came | **the low power crystal oscillator, 8 to 16 MHz** (CKSEL 1111), a crystal with slowly rising power (SUT 11: 16K CK and 65 ms from reset) |
| CKDIV8 | on: **1 MHz** | on, as it came: the runtime sets the prescaler to 1 | **off** |
| brown-out (BODLEVEL) | off | off | off |
| boot section, BOOTRST | 2048 words; BOOTRST off: no bootloader, the reset at address 0 | as it came | as it came |
| SPIEN, RSTDISBL, DWEN | ISP on, the reset kept, no debugWIRE | as they came: `chipsharp fuses` never changes them | as they came |

(The datasheet's Tables 31-5, 31-6 and 31-7 and 13.2.1, "The device is shipped with internal RC oscillator at 8.0MHz and
with the fuse CKDIV8 programmed, resulting in 1.0MHz system clock"; Tables 13-1, 13-3 and 13-4 for the crystal; avr-libc's
`iom328p.h`: `LFUSE_DEFAULT`, `HFUSE_DEFAULT`; Arduino's `boards.txt`: `uno.bootloader.low_fuses`, the Uno's. Each field's
bits and its source are in `targets/chip/atmega328p.json`'s `"fuseFields"`; each board's choice in its `"fuses"`.)

For the 16 MHz board, write its fuses once, with the crystal and its two capacitors already on the breadboard
([chipsharp fuses](../tools/chipsharp-command.md#chipsharp-fuses)):

```
chipsharp fuses -t atmega328p-bare-16mhz --programmer usbasp
chipsharp fuses -t atmega328p-bare-16mhz --programmer usbasp --read     # only says what they are
```

(through the Uno as ISP: `--port COM5` in place of `--programmer usbasp`). It reads the chip's fuses, says by name what
will change and asks before it writes (`--yes` for a script), then reads them back:

```
atmega328p-bare-16mhz: the ATmega328P's fuses, through the USBASP: clock: internal RC 8 MHz, CKDIV8 on, CKOUT off, BOD off, EESAVE off, WDTON off, boot section 2048 words, BOOTRST off, SPIEN on, RSTDISBL off, DWEN off (low 0x62, high 0xD9, extended 0xFF)
chipsharp fuses writes:
  clock: internal RC 8 MHz -> crystal 8 to 16 MHz (low power oscillator)
  CKDIV8 on -> off
  bytes: low 0x62 -> 0xFF
  then the chip runs, and answers ISP, only with its crystal in place
Write them? [y/N] y
Written and read back: clock: crystal 8 to 16 MHz (low power oscillator), CKDIV8 off, CKOUT off, BOD off, EESAVE off, WDTON off, boot section 2048 words, BOOTRST off, SPIEN on, RSTDISBL off, DWEN off (low 0xFF, high 0xD9, extended 0xFF)
From now on the chip runs, and answers ISP, only with its crystal in place.
```

From then on the chip runs, and answers ISP, only with the crystal. To take it back to the internal oscillator,
`chipsharp fuses -t atmega328p-bare` writes the factory's (with the crystal still in place). On a noisy breadboard the full
swing oscillator (CKSEL 0111, DS 13.4) is the sturdier choice for the same crystal: `"clock": "full-swing-crystal"` in a
board file's `"fuses"`.

**`chipsharp fuses` never writes RSTDISBL on or DWEN on** (debugWIRE): both take the reset pin, and with it ISP; only a
high-voltage programmer brings such a chip back. Nor SPIEN off, which ends ISP itself. It refuses a board file that asks
for one, and says why.

## Build, simulate and flash

- **Build.** `chipsharp build -t atmega328p-bare` or `-t atmega328p-bare-16mhz` writes the `.hex` and prints its flash
  and RAM against 32 KB and 2 KB.
- **In the simulator.** [The ATmega328P in the simulator](#the-atmega328p-in-the-simulator).
- **In Wokwi.** The 16 MHz board's `.hex` runs on Wokwi's Arduino Uno as the Uno's does ([Arduino Uno](uno.md)): the
  same chip, clock and pin numbers. Wokwi has no ATmega328P at 8 MHz.
- **On the chip.** `chipsharp flash <Name>.dll -t atmega328p-bare --programmer usbasp`, or `--port COM5` through the Uno
  as ISP ([Flashing through ISP](#flashing-through-isp)).

## The ATmega328P's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take the Uno's numbers, and `chipsharp check` names them as the Uno's
headers do (`pin 13 (D13)`); the runtime's messages name the board "the ATmega328P at 8 MHz" or "at 16 MHz". Each pin's
place on the DIP-28 (the datasheet's Figure 5-1):

| Pin | Name | Port, DIP-28 pin | Besides `Pin` (input, output, `Watch`) |
|---|---|---|---|
| 0, 1 | D0, D1 | PD0, PD1: pins 2, 3 | USART0's RX and TX: the console's (the USB-UART adapter's TX to pin 2, its RX to pin 3) |
| 2, 3 | D2, D3 | PD2, PD3: pins 4, 5 | INT0, INT1 for `Pin.Watch...`; D3 is a PWM output (Timer2) |
| 4 | D4 | PD4: pin 6 | |
| 5, 6 | D5, D6 | PD5, PD6: pins 11, 12 | PWM outputs (Timer0) |
| 7 | D7 | PD7: pin 13 | |
| 8 | D8 | PB0: pin 14 | |
| 9 | D9 | PB1: pin 15 | a PWM output timed by Timer1: the pin for a servo |
| 10 | D10 | PB2: pin 16 | SPI's usual chip select; no PWM output |
| 11, 12, 13 | D11, D12, D13 | PB3, PB4, PB5: pins 17, 18, 19 | SPI's TX, RX and SCK, and the ISP's MOSI, MISO and SCK; D11 is a PWM output (Timer2); the examples' LED on D13 |
| 14 to 17 | A0 to A3 | PC0 to PC3: pins 23 to 26 | analog inputs |
| 18, 19 | A4, A5 | PC4, PC5: pins 27, 28 | analog inputs; the I2C bus's SDA and SCL |
| (none) | RESET | PC6: pin 1 | the reset, 10 kOhm to 5 V |
| (none) | XTAL1, XTAL2 | PB6, PB7: pins 9, 10 | the crystal on the 16 MHz board; no pin of a program's on either |

## The console

`Console.Write` and `Console.WriteLine` go to USART0's TX, PD1 (pin 3); `Console.Read` and `Uart` read its RX, PD0
(pin 2), at 115200 baud, 8N1, as on the Uno. Read it with a USB-UART adapter at 5 V logic (a CH340G, CP2102 or PL2303):
its TX to pin 2, its RX to pin 3, GND to GND, and a terminal at 115200 baud on the adapter's COM port. The adapter's DTR
stays unconnected: there is no bootloader to reset into. A failure's message (`Unhandled exception. ...`) goes there
too.

On the 16 MHz board 115200 baud is 117647 (2.1% fast), as on the Uno. On the 8 MHz board it is 111111 (UBRR0 8, 3.5%
slow, the datasheet's Table 24-6), as the Arduino core makes it at 8 MHz, and the internal oscillator adds its own error
(its factory calibration is within 10%, Table 32-5; at 5 V and room temperature it is usually within a few percent).
Most adapters read that; if the console shows garbage, the clock is too far off for 115200. Then either use the 16 MHz
board, or start the program with `Uart.Open(0, 1, 0, 38400)` and set the terminal to 38400: at 8 MHz 38400 baud is 0.2%
off (Table 24-6), and the console keeps the speed `Uart.Open` gave it. (`chipsharp run`'s live upload, for the
interpreter firmware, always talks at 115200.)

## The ATmega328P's runtime

The Uno's: `src/ChipSharp.Runtime.Avr` and `src/ChipSharp.Runtime.Atmega328p`, which take the board's clock from the
header they write for the target (`atmega328p_board.h`: `ATMEGA328P_CLOCK_HZ`, the counts of Timer1 a microsecond, UBRR0
for 115200 baud, the ADC's prescaler, and on the 8 MHz board `ATMEGA328P_CLKPS`). At 16 MHz every one of them is the
Uno's constant, so the Uno's and the Nano's programs are built as before, byte for byte.

- **The clock.** On the 8 MHz board the start-up first writes CLKPR (CLKPCE, then the prescaler 1 within four cycles,
  DS 13.12.2), as the board's `"clock": { "source": "rc", "divider": 1 }` asks; the 16 MHz board leaves CLKPR as its
  fuses set it. Timer1 counts the clock / 8 for the clock, the delays and the timer event: a count every microsecond at
  8 MHz, every half microsecond at 16.
- **The events.** As on the Uno: INT0 and INT1 on D2 and D3, the pin change interrupts on the others, the timer event on
  Timer1's compare B.
- **The buses.** The TWI for I2C, the clock / (16 + 2 * TWBR * prescaler): 100 kHz is TWBR 32 at 8 MHz (72 at 16),
  400 kHz TWBR 2 (12 at 16). SPI at the clock / 2 to 128.
- **The analog inputs and PWM.** The ADC at the clock / 64 at 8 MHz, / 128 at 16: 125 kHz either way. Timer0 and
  Timer2 make half the Uno's frequencies at 8 MHz (31250, 15686, 3906, 1961, 488, 245, 122, 61, 31 and 15 Hz on
  Timer0); D9's edges keep their counts of Timer1, so its frequencies end at 5 kHz at 8 MHz, and its shortest pulse or
  gap is 40 counts there too: 40 us at 8 MHz (a count is a microsecond), 20 us at 16. Shorter ones are not made (the pin
  stays low, or high); from there on each is made at its counts, as on the Uno, the interrupt setting the compare to
  the next edge some 14 us after each edge at 8 MHz (7 at 16).

## What runs on the ATmega328P

What runs on the Uno ([What runs on the Uno](uno.md#what-runs-on-the-uno)): the language without a heap, with 32 KB of
flash for the program, 512 bytes more than the Uno's 31.5 KB.

## Examples for the ATmega328P

The Uno's examples (`examples\uno-*`) build for both boards as they are; their pins are the Uno's numbers, so the
wiring is the Uno's, on the DIP-28 pins of the table above (the LED "L" is one you add on D13, pin 19). Built with
`chipsharp build bin\Release\net10.0\<Name>.dll -t atmega328p-bare` (or `-t atmega328p-bare-16mhz`):

| Example | What it does | 8 MHz | 16 MHz |
|---|---|---|---|
| `uno-blink` | an LED on D13, half a second on, half off | 1.2 KB, 17 bytes | 1.2 KB, 17 bytes |
| `uno-button` | a button between D2 and GND toggles the LED (the pin event, D2's pull-up) | 1.6 KB, 26 bytes | 1.6 KB, 26 bytes |
| `uno-timer-blink` | the LED blinked from the timer event (Timer1) | 1.5 KB, 26 bytes | 1.6 KB, 26 bytes |
| `uno-serial` | a count on the console every second, and what is typed into it sent straight back | 5.0 KB, 134 bytes | 5.0 KB, 134 bytes |
| `uno-servo` | a servo on D9 follows a potentiometer on A0 | 10.1 KB, 98 bytes | 10.1 KB, 98 bytes |
| `uno-traffic-light` | a traffic light (A0 to A2), a 7-segment countdown, a 16x2 LCD on I2C, a button on D2 | 13.0 KB, 136 bytes | 13.0 KB, 136 bytes |
| `uno-lcd-clock` | the date and time from a DS1307 on a 16x2 LCD, both on I2C | 23.7 KB, 96 bytes | 23.7 KB, 96 bytes |
| `uno-pwm-fade` | an LED on D9 (pin 15) fades up and down, a second each way, PWM at 1 kHz | 6.9 KB, 48 bytes | 6.9 KB, 48 bytes |
| `uno-storage` | the start-ups counted in the EEPROM (`Settings`), `boot 1`, `boot 2`, ... on the console; an ISP upload erases the EEPROM too, so the count starts again after each one | 14.8 KB, 578 bytes | 14.8 KB, 578 bytes |

Two examples are the chip's own, written for the breadboard: each README is the checklist for the bare chip, with
its power, reset and ISP wiring (a USBASP, or an Uno as ISP), both targets, and the 16 MHz board's crystal and its
optional `chipsharp fuses` step.

| Example | What it does | 8 MHz | 16 MHz |
|---|---|---|---|
| `atmega328p-blink` | an LED on D13 (pin 19), half a second on, half off: the breadboard's power, reset, ISP wiring and the 16 MHz board's crystal and fuses | 1.2 KB, 17 bytes | 1.2 KB, 17 bytes |
| `atmega328p-serial` | a command prompt (`on`, `off`, `status`) through a USB-UART adapter on pins 2 and 3, at 38400 baud, which is 0.2% off at both clocks (115200 is 3.5% slow at 8 MHz); the LED on D13 | 6.6 KB, 144 bytes | 6.6 KB, 144 bytes |

## The ATmega328P in the simulator

`chipsim atmega328p <Name>.hex --ms 2000` runs the 16 MHz board's image as it runs the Uno's ([Arduino
Uno](uno.md)), and so does `node tools\avr-sim\run.mjs <Name>.hex --ms 2000`, which the tests run for now, with the same
lines ([The AVR chips in chipsim](../hardware/simulator.md#the-avr-chips-in-chipsim)). The 8 MHz board's runs with
`--clock 8000000`: the same model at 8 MHz (avr8js's timers, USART, TWI, SPI and ADC take the clock, and chipsim's port
of them), so that its timing, its console's speed and its PWM frequencies are those of the chip at 8 MHz.
`examples/uno-serial` built for `atmega328p-bare`, `chipsim atmega328p UnoSerial.hex --clock 8000000 --ms 2000`:

```
booting UnoSerial.hex (5117 bytes of flash), running 2000 ms of simulated time
[     0.216 ms] USART0 baud 111111
[     8.593 ms] USART0: ChipSharp on an Arduino Uno: a count every second; type, and it comes back
[     9.531 ms] USART0: count 0
[  1013.130 ms] USART0: count 1
[  2000.000 ms] stopped: 2000 ms of simulated time have passed
```

Not the internal oscillator's own error, nor the fuses: the simulator starts the chip at the clock it is given.

## The ATmega328P limits

What the ATmega328P on its own does not do, and what has not been tried. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| The heap | none: 2 KB of RAM; what makes an object is refused |
| Flashing | through ISP only (a USBASP or an Uno as ISP): no bootloader, so no `chipsharp flash` over the USB-UART adapter |
| The fuses | written by `chipsharp fuses` only, as the board file states them ([The fuses](#the-fuses)); not yet tried on a real chip |
| The 8 MHz clock | the internal oscillator's: the delays, the clock and the console's speed are as close as it is (within 10% by the datasheet, usually far closer); its 115200 baud is 3.5% slow besides ([The console](#the-console)) |
| Clocks | 8 MHz (the internal oscillator) and 16 MHz (a crystal) only; another `"clockHz"` is refused by the runtime |
| SPI, PWM at 8 MHz | half the 16 MHz clocks: SPI to 4 MHz, Timer0 and Timer2 to 31250 Hz, D9 to 5 kHz; a constant beyond is refused (SPI) or stops the program with a message (PWM) |
| `chipsharp run` (the interpreter's live upload) | at 115200 baud, as on the Uno: on the 8 MHz board as reliable as its console at that speed |
| **Not yet tried on a real chip** | everything: built and checked on the PC only |
