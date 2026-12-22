# ChipSharp's own AVR flasher: `avr-serial`

`chipsharp flash` writes the AVR boards with its own clients of what avrdude talks to on a serial port, the flasher
`avr-serial` (src/ChipSharp.Flasher.Avrdude/AvrSerialFlasher.cs and Serial/): no avrdude. avrdude stays, as the flasher
`avrdude`: `chipsharp flash --flasher avrdude`. A USBASP (`--programmer usbasp`) is a USB device, not a serial port:
`avr-serial` hands it to avrdude.

It reads the same target settings as avrdude did (`"avrdude"`: the programmer, the speed, `"touch1200"`, `"isp"`; the
chip's `"mmcu"`), writes the pages of the `.hex` that hold any of its bytes (avrdude's `-U flash:w:Name.hex:i`), and
reads every page back to check it.

## The boards

| Board | Talks to | Protocol | How |
|---|---|---|---|
| `uno`, `nano` | Optiboot, the bootloader, at 115200 baud | STK500 version 1 | resets the board through DTR and RTS, as avrdude's `arduino` programmer does; the bootloader erases each page as it writes it, and starts the program when it is left |
| `nano-old-bootloader` | ATmegaBOOT, at 57600 baud | STK500 version 1 | the same |
| `promicro` | Caterina, the ATmega32U4's bootloader | AVR109 | the program's port opened at 1200 baud and closed (the "1200-baud touch"), then the bootloader's port that comes; the same as avrdude's `avr109` |
| `attiny85`, `atmega328p-bare`, `atmega328p-bare-16mhz` | an Arduino Uno running Arduino's ArduinoISP sketch, at 19200 baud | STK500 version 1 | the chip erased first (ISP writes only erased flash), never a fuse; the Uno is not reset (the 10 uF capacitor on its RESET) |

The protocols are Atmel's: AVR061 (*STK500 Communication Protocol*) and AVR109 (*Self-programming*). The order of the
commands, the reset and the retries of the first sync are avrdude's (arduino.c, stk500.c, butterfly.c), which these
bootloaders were made for. The chips' facts (signatures, page sizes, erase times) are avrdude.conf's and the datasheets'.

## A TCP serial port

`--port socket://host:port` talks to a board over TCP, with no reset lines and no 1200-baud touch: a simulated board,
which resets when the connection opens (as an Uno's DTR auto-reset does) or waits in its bootloader already.

## What has been tried

Each bootloader was run, its real firmware, in avr8js (tools/avr-sim's copy), with a test harness that adds what
avr8js leaves out: SPM (the instruction a bootloader writes the flash with), the boot reset vector and the interrupt
vectors in the boot section, the receiver's two-byte FIFO, and, for Caterina, the VBUS interrupt LUFA waits for and a
USB host that takes an 8-byte endpoint 0. avrdude 8.3 wrote the same program through the same harness, for comparison.

| Board | Firmware | Result |
|---|---|---|
| `uno` | Optiboot 4.4 (ArduinoCore-avr's optiboot_atmega328.hex) | written, read back; the whole flash the same as avrdude's; the program then runs and prints |
| `nano-old-bootloader` | ATmegaBOOT (ArduinoCore-avr's ATmegaBOOT_168_atmega328.hex) | the same |
| `promicro` | Caterina (SparkFun's Caterina-promicro16.hex) | the same; the program then comes up on USB as its own port and answers commands |
| `attiny85`, `atmega328p-bare` | ArduinoISP: a model of its command loop, written from its source (there is no ArduinoISP firmware to run here) | the same commands as avrdude's (one chip erase, the same page writes), the chip's flash the same as avrdude's |

Not tried on a board yet: the reset through DTR and RTS, the 1200-baud touch (a simulated board has neither), and
the real ArduinoISP sketch. Until then `--flasher avrdude` flashes the same boards with avrdude.
