# ChipSharp's own AVR flasher: `avr-serial`

`chipsharp flash` writes the AVR boards with its own clients of what avrdude talks to on a serial port, the flasher
`avr-serial` (src/ChipSharp.Flasher.Avrdude/AvrSerialFlasher.cs and Serial/): no avrdude. avrdude stays, as the flasher
`avrdude`: `chipsharp flash --flasher avrdude`. A USBASP (`--programmer usbasp`) is a USB device, not a serial port:
`avr-serial` hands it to ChipSharp's own USBASP client, the flasher `usbasp` (src/ChipSharp.Flasher.UsbAsp;
[The USBASP](../targets/attiny85.md#the-usbasp)), and `--flasher avrdude --programmer usbasp` runs avrdude's
(AvrSerialFlasher.cs, `FlashAsync`).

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
which resets when the connection opens (as an Uno's DTR auto-reset does) or waits in its bootloader already. chipsim's
`--serial-tcp` is such a board ([below](#in-chipsim-by-hand)).

## What has been tried

First, each bootloader was run, its real firmware, in avr8js (tools/avr-sim's copy), with a test harness that adds what
avr8js leaves out: SPM (the instruction a bootloader writes the flash with), the boot reset vector and the interrupt
vectors in the boot section, the receiver's two-byte FIFO, and, for Caterina, the VBUS interrupt LUFA waits for and a
USB host that takes an 8-byte endpoint 0. avrdude 8.3 wrote the same program through the same harness, for comparison.

| Board | Firmware | Result |
|---|---|---|
| `uno` | Optiboot 4.4 (ArduinoCore-avr's optiboot_atmega328.hex) | written, read back; the whole flash the same as avrdude's; the program then runs and prints |
| `nano-old-bootloader` | ATmegaBOOT (ArduinoCore-avr's ATmegaBOOT_168_atmega328.hex) | the same |
| `promicro` | Caterina (SparkFun's Caterina-promicro16.hex) | the same; the program then comes up on USB as its own port and answers commands |
| `attiny85`, `atmega328p-bare` | ArduinoISP: a model of its command loop, written from its source (there is no ArduinoISP firmware to run here) | the same commands as avrdude's (one chip erase, the same page writes), the chip's flash the same as avrdude's |

Now chipsim runs the three bootloaders itself: it has what that harness added (SPM, the boot reset vector, the
vectors in the boot section, the receiver's FIFO, and for Caterina the VBUS interrupt and the 8-byte endpoint 0), and
serves the board's serial port on TCP ([The AVR chips in chipsim](../hardware/simulator.md#the-avr-chips-in-chipsim)).
`chipsharp flash` wrote a ChipSharp program through each bootloader over that port, read it back, and the bootloader
started it. `tests/scenarios/avr-boot` keeps each session and plays it back in chipsim (its `README.md`):

| Board | Bootloader in chipsim | Result |
|---|---|---|
| `uno` | Optiboot 4.4 | 40 pages written and read back; Optiboot starts the program through its watchdog; the program then echoes what a terminal types |
| `nano-old-bootloader` | ATmegaBOOT | the same at 57600 baud; ATmegaBOOT jumps to the program once nothing more comes |
| `promicro` | Caterina | 42 pages over the USB serial port; Caterina starts the program, which comes up on USB as its own port. And a program running already, reset into Caterina by a 1200-baud touch of its port (chipsim's `--serial-touch`), then written over |

### In chipsim, by hand

Start chipsim with the bootloader and a TCP port, then flash to that port. The Uno, with Optiboot from Arduino's AVR
core 1.8.8 (`https://downloads.arduino.cc/cores/staging/avr-1.8.8.tar.bz2`, the file
`bootloaders/optiboot/optiboot_atmega328.hex`; setup/tools.json's tool `arduino-avr-core` pins it, and
`tests/scenarios/avr-boot/bootloaders.json` its SHA-256), and `examples/uno-serial`'s `.hex`:

```
chipsim atmega328p --boot optiboot_atmega328.hex --serial-tcp 5700 --ms 10000
chipsharp flash UnoSerial.hex -t uno --port socket://127.0.0.1:5700
```

```
socket://127.0.0.1:5700: connecting to the bootloader (STK500) at 115200 baud (avr-serial: ChipSharp's own; --flasher avrdude runs avrdude)
socket://127.0.0.1:5700: the bootloader (STK500 4.4), the atmega328p
socket://127.0.0.1:5700: writing, 16 of 40 pages of 128 bytes
socket://127.0.0.1:5700: writing, 32 of 40 pages of 128 bytes
socket://127.0.0.1:5700: writing, 40 of 40 pages of 128 bytes
socket://127.0.0.1:5700: 5099 bytes written and verified (40 pages); the uno runs it
```

chipsim prints the reset the connection makes, the bootloader's answers as `USART0:` lines (bytes, not text), the
watchdog's reset into the program, then the program's own lines (`USART0: count 0`), and at the end what the
bootloader wrote: `self-programming: SPM wrote 40 pages and erased 40 (of 128 bytes)`. While it serves the port, its
simulated time keeps to the PC's, so the flasher's timeouts are a board's. The older Nano is the same with
`bootloaders/atmega/ATmegaBOOT_168_atmega328.hex` and `-t nano-old-bootloader`; the Pro Micro is `chipsim atmega32u4
--boot Caterina-promicro16.hex --serial-tcp 5701 --ms 10000` (the file is in `tests/scenarios/avr-boot/bootloaders`)
and `-t promicro`. The Pro Micro's run ends with exit code 3: Caterina stalls the host's SET_CONTROL_LINE_STATE, which
chipsim's USB host counts as an error (`tests/scenarios/avr-boot/README.md`).

Not tried on a board yet: the reset through DTR and RTS, the flasher's 1200-baud touch (a TCP port has neither:
chipsim resets the ATmega328P when the connection opens, and touches the ATmega32U4's port itself with
`--serial-touch`), and the real ArduinoISP sketch. Until then `--flasher avrdude` flashes the same boards with avrdude.
