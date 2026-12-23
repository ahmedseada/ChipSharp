# attiny85-i2c-lcd1602

Shows a title and a count on a 16x2 character LCD, an HD44780 behind a PCF8574 I2C backpack at address 39, the count going up once a second:

```
+----------------+
|Hello, ChipSharp|
|count 12        |
+----------------+
```

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

The ATtiny85 has no I2C controller: ChipSharp's `I2c` drives the bus with the chip's USI in its two-wire mode, SDA on PB0 and SCL on PB2, as Atmel's AVR310 does. `Lcd` (ChipSharp.Components) waits for the display to power up, puts it in 4-bit mode and clears it; `Lcd.Line` writes a whole row, and `Lcd.Write` the count digit by digit, with no string made. If no LCD answers, the program lights an LED on PB1 and stops. It writes nothing to the console.

It is built for the chip on its own (`attiny85`, 8 MHz). **It does not fit the Digispark**: the build asks 7.0 KB of flash, 1.2 KB more than the 6012 bytes micronucleus leaves (below, "On the Digispark").

## Wiring

The ATtiny85 wired to the Uno as ISP (or to a USBASP), as `examples/attiny85-blink` says, and:

| ATtiny85 | To |
|---|---|
| pin 5 (`PB0`) | the backpack's SDA |
| pin 7 (`PB2`) | the backpack's SCL |
| pin 8 (`VCC`) | the backpack's VCC (5 V) |
| pin 4 (`GND`) | the backpack's GND |
| pin 6 (`PB1`) | a 330 ohm resistor, then an LED's anode; its cathode to GND (it lights when no LCD answers) |

The USI has no pull-ups in its two-wire mode and `I2c.Open` turns on none: the backpack's own resistors (4.7 or 10 kOhm on SDA and SCL, on most modules) pull the bus up. A backpack without them needs a 4.7 kOhm resistor from each of SDA and SCL to 5 V. A PCF8574A backpack is at 63, not 39 (`Lcd.Open(Bus, LcdAddress.Pcf8574A)`). PB0 and PB2 are also the ISP's MOSI and SCK: if the flash fails with the LCD wired, take the backpack's SDA and SCL off while the chip is written.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85I2cLcd1602.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85I2cLcd1602.dll -t attiny85 --port COM5
```

It takes **6.8 KB** of the ATtiny85's 8 KB of flash and **74 bytes** of its 512 bytes of RAM (`build` says `flash 6.8 KB of 8 KB (85.6%), RAM 74 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it through the Uno as ISP with ChipSharp's own flasher (avr-serial), as `examples/attiny85-blink` says; through a USBASP, `--programmer usbasp` in place of `--port COM5`.

## On the chip

The LCD's backlight comes on, `Hello, ChipSharp` on the top row, and `count 0`, `count 1`, ... on the bottom one, a second apart. If the LED on PB1 lights instead, no LCD answered at 39: check the wiring and the backpack's address.

## In the simulator

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated LCD at address 39:

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85I2cLcd1602.hex --ms 3500 --i2c 0:39=lcd1602
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85I2cLcd1602.hex --chip attiny85 --ms 3500 --i2c 0:39=lcd1602
```

It prints the LCD's set-up (`LCD 0x27 backlight on`), then its two rows each time they change: `|Hello, ChipSharp|` and `|count 0         |` at 110 ms, `|count 1         |` at 1112 ms, up to `|count 3         |`.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.

## On the Digispark

It does not fit. Built for `digispark` (`chipsharp build bin\Release\net10.0\Attiny85I2cLcd1602.dll -t digispark`), the build stops: `error: Attiny85I2cLcd1602 does not fit in target 'digispark': its code, constants and the starting values of its variables need 7.0 KB of flash, 1.2 KB more than the target's 5.9 KB.` The I2C and LCD code alone, `Lcd.Open` and one line, take 5.6 KB there; the second line, the count's digits and the delay are the rest. The pins would be free (P0 and P2), so a smaller program, one that shows fixed text, does fit.
