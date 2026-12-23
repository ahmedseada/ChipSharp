# ATmega32U4

**Not yet tried on a real board**: built and checked on the PC and in the simulator only (December 2026).

The ATmega32U4 (done in code and in the simulator) is Microchip's ATmega32U4 on a Pro Micro clone (`promicro`, 5 V,
16 MHz, USB-C, the Caterina bootloader, Leonardo-compatible): one AVR core (avr5), 16 MHz from a crystal, 28 KB of flash
for the program (of 32 KB: Caterina has 4 KB from 0x7000) and 2.5 KB of RAM, so no heap. It is built through the `llvm`
code generator (`--target=avr`, `-mmcu=atmega32u4`, the clang and ld.lld inside Zig), with the chip's facts as data
(`targets/chip/atmega32u4.json`, `targets/board/promicro.json`, each with its source: the datasheet Atmel-7766J,
Arduino's `boards.txt` and `leonardo` variant, SparkFun's `promicro` variant). On it run the language without a heap and
all of `ChipSharp.Hardware` but the temperature sensor; the console is the chip's own USB, a CDC serial port, as the
Leonardo's `Serial` is. What it does not do is in [The ATmega32U4 limits](#the-atmega32u4-limits).

```powershell
cd examples\promicro-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroBlink.dll -t promicro      # chipsharp-output\promicro\ProMicroBlink.hex
chipsharp flash bin\Release\net10.0\ProMicroBlink.dll -t promicro      # resets the board into Caterina, then AVR109 to it
chipsim atmega32u4 chipsharp-output\promicro\ProMicroBlink.hex --ms 1600   # or run it in the simulator
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroBlink.hex --chip atmega32u4 --ms 1600   # or in tools\avr-sim
```

```
flash 3.3 KB of 28 KB (11.9%), RAM 30 bytes of 2.5 KB (stack 512 bytes reserved)
```

## What the chip has

| | Pro Micro (`promicro`) |
|---|---|
| The program's core | AVR (avr5), one core, no FPU: float and double in software (compiler-rt), as on the Uno |
| CPU clock | 16 MHz from the crystal; the runtime makes sure the prescaler is 1 (CLKPR) |
| Memory for the program | flash 0x0000–0x6FFF (28672 bytes); RAM 0x100–0xAFD (2558 bytes: RAMEND−1 and RAMEND are the bootloader key's) |
| Heap, stack | no heap; 512 bytes of stack reserved at the end of RAM. The stack has all the static fields leave, less the 128 bytes of the stack check: 2558 - 30 - 128 = 2400 bytes with the 30 bytes above ([how much stack a program has](uno.md#limits-on-the-uno)) |
| Flash, the image | Intel HEX from 0; ChipSharp's own AVR109 client ([avr-serial](../tools/avr-serial.md)) writes it through Caterina (`--flasher avrdude`: avrdude's `avr109`) |
| USB, the console | the chip's own USB on the board's USB-C: a CDC ACM port (`usbser.sys`, no driver), USB 1209:0001 (pid.codes' test id, for testing only) |
| Time | Timer1 at 16 MHz / 8, two counts a microsecond, its overflow counting rounds |
| Pins a program has | D0–D10, D14–D16, A0–A3 (18–21) on the headers; the RX LED (17) and the TX LED (30) |
| Serial ports | USART1 as Uart's port 0: TX D1, RX D0, 489 to 2000000 baud |
| I2C | the TWI, bus 0: SDA D2, SCL D3, 490 to 400000 Hz |
| SPI | bus 0: SCK D15, MOSI D16, MISO D14, 125 kHz to 8 MHz |
| Analog inputs | 9: A0–A3 (ADC7–ADC4) and D4, D6, D8, D9, D10 (ADC8, ADC10–ADC13), 10 bits against 5 V; no temperature sensor |
| PWM | 3: D3 (Timer0), D5 (Timer3), 30 to 62500 Hz; D9 (Timer1's compare A), 1 to 10000 Hz |
| Storage | The 1 KB data EEPROM, a byte at a time (3.4 ms each), no erase needed ([Storage](../hardware/storage.md)) |
| Bit streams | `Bitstream` and `Ws2812Pin` (WS2812 LEDs) on any of the pins above, a loop counted in the clock's cycles that writes any port with ST, interrupts off (some 30 us an LED; USB's interrupts wait too): a 0 high 313 ns and a 1 high 625 ns of 1250 (`V5`), 375 and 813 (`Classic`) ([Bit streams](../hardware/bitstream.md#the-avrs-atmega328p-atmega32u4-attiny85)); `uno-ws2812-ring`'s program on D6 is 7.9 KB here |
| The board's LED | none on D13: the RX LED on PB0 (17) and the TX LED on PD5 (30), lit when low |
| Wokwi's part | none |

## Setting up for the ATmega32U4

From ChipSharp 0.2.0, `chipsharp setup -t promicro` installs Zig (and avrdude with `--with-fallback`), and with
`--with-emulators` Arduino's AVR core, whose bootloaders chipsim's bootloader scenarios run:
[Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| Zig 0.17 or later | the AVR code generator, as for the Uno (`CHIPSHARP_ZIG`, `D:\Tools\zig\zig.exe`, the PATH) |
| avrdude | only for `chipsharp flash --flasher avrdude`: the Arduino IDE's copy, or avrdude on the PATH or in `CHIPSHARP_AVRDUDE`; it speaks `avr109` to Caterina. `chipsharp flash` itself needs no tool: its flasher is ChipSharp's own, avr-serial (`promicro.json`: `"flasher": "avr-serial"`) |
| The USB driver | none on Windows 10 and 11: the program's port and Caterina's are CDC serial ports, which `usbser.sys` takes |
| Node.js 18 or later | only for `tools\avr-sim`, which the tests run for now (`cd tools\avr-sim; npm ci`); chipsim, the other simulator, is built with ChipSharp and needs nothing more |

## Build, simulate and flash

- **Build.** `chipsharp build -t promicro` writes the `.hex` and prints its flash and RAM against 28 KB and 2.5 KB.
- **In the simulator.** `chipsim atmega32u4 <Name>.hex --ms 2000` (or `node tools\avr-sim\run.mjs <Name>.hex --chip
  atmega32u4 --ms 2000`, which the tests run for now, with the same lines) runs it with the chip's ports, timers 0, 1
  and 3, USART1, the TWI, SPI, the ADC, the watchdog and the USB controller, with a PC that enumerates the board and
  opens its port. Options: `--input`, `--send` (USART1), `--adc`, `--i2c`, `--spi`, `--usb-send`, `--usb-file`,
  `--usb-open`, `--usb-port`, `--usb-touch`, `--bootloader lufa`, `--no-usb-host`; chipsim's own: `--boot` with
  Caterina, `--serial-tcp` and `--serial-touch` ([below](#the-atmega32u4-in-the-simulator)).
- **In Wokwi.** Wokwi has no ATmega32U4 board.
- **On a board.** `chipsharp flash <Name>.dll -t promicro`:
  1. Opens the program's port at 1200 baud and closes it. Without `--port` it uses only a port with the target's USB
     ids or an Arduino/SparkFun sketch's (2341:8036/8037, 1B4F:9206/9204).
  2. Waits up to 8 s for Caterina's new port (2341:0036/0037, 1B4F:9205/9203).
  3. Writes the `.hex` to Caterina on that port with ChipSharp's own AVR109 client, at 57600 baud, and reads every
     page back ([avr-serial](../tools/avr-serial.md)). `--flasher avrdude` runs
     `avrdude -c avr109 -p atmega32u4 -P <that port> -b 57600 -D -U flash:w:<hex>:i` instead.
  4. When no port answers (the first upload, a program that stopped answering USB), it asks for a double tap of RST to
     GND and waits 30 s more.

## The ATmega32U4's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take the Leonardo's (and SparkFun's Pro Micro's) numbers.
`chipsharp check -t promicro` names them as the board does and refuses the pins the Pro Micro does not bring out (11,
12, 13, 22, 23).

| Pin | On the board | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0 | RX1 (PD2) | USART1's RX; INT2 |
| 1 | TX0 (PD3) | USART1's TX; INT3 |
| 2 | 2 (PD1) | I2C SDA; INT1 |
| 3 | 3 (PD0) | I2C SCL; INT0; PWM (OC0B) |
| 4 | 4 (PD4) | analog input (ADC8); not watched |
| 5 | 5 (PC6) | PWM (OC3A); not watched |
| 6 | 6 (PD7) | analog input (ADC10); no PWM (Timer4's); not watched |
| 7 | 7 (PE6) | INT6 |
| 8 | 8 (PB4) | analog input (ADC11); pin change |
| 9 | 9 (PB5) | analog input (ADC12); PWM (OC1A); pin change |
| 10 | 10 (PB6) | analog input (ADC13); pin change; no PWM (OC1B is the timer event's) |
| 14 | 14 (PB3) | SPI MISO; pin change |
| 15 | 15 (PB1) | SPI SCK; pin change |
| 16 | 16 (PB2) | SPI MOSI; pin change |
| 17 | the RX LED (PB0), not on the headers | lit when low; SPI's SS; pin change |
| 18–21 | A0–A3 (PF7–PF4) | analog inputs (ADC7–ADC4); not watched |
| 30 | the TX LED (PD5), not on the headers | lit when low; not watched |

## The console

`Console.Write` goes to the chip's own USB, a CDC serial port; `Console.Read` reads what the PC sends to it. The speed a
terminal sets does not matter, except 1200 baud: closing the port at 1200 baud resets the chip into Caterina (Arduino's
CDC.cpp: the key 0x7777 at 0x0800, or at RAMEND−1 under a LUFA bootloader, then the watchdog at 120 ms; any other line
state cancels it). As with the Leonardo's `Serial`, bytes written before a terminal opens the port with DTR or RTS on
are dropped, and so are bytes the PC does not take within 100 ms. A failure prints `Unhandled exception. ...` there.
After the program ends or fails, the USB port keeps answering, so the next upload still resets the board.

## The ATmega32U4's runtime

`src/ChipSharp.Runtime.Atmega32u4`, on `src/ChipSharp.Runtime.Avr`; native only.

- **The clock.** Timer1 at 2 MHz, counting rounds in its overflow interrupt, as on the Uno: the delays, `DateTime.Now`,
  `Stopwatch`, `PulseIn`.
- **The events.** The timer event on Timer1's compare B; the pin event on INT0–INT3 and INT6 (D3, D2, D0, D1, D7) and
  port B's pin change interrupt (D8–D10, D14–D17); the uart event on USART1's receive interrupt.
- **The USB console.** The PLL (16 MHz / 2 to 48 MHz), Arduino's descriptors (IAD, CDC ACM, endpoints 1, 2 and 3), the
  requests in the USB_COM interrupt; written from the datasheet's chapters 21–22 and checked against ArduinoCore-avr's
  USBCore.cpp and CDC.cpp and LUFA. About 2 KB of flash and 13 bytes of RAM in every program.
- **The buses.** The TWI on D2 and D3, SPI on D15, D16 and D14, as on the Uno.
- **The analog inputs and PWM.** The ADC with MUX5 for ADC8–ADC13, against AVcc; PWM on Timer0 (D3, D11), Timer3 in its
  8-bit modes (D5) and Timer1's compare A (D9), whose edges are made as on the Uno: to the half microsecond, pulses and
  gaps of 20 us and more at their counts, shorter ones not made.

## What runs on the ATmega32U4

What needs no heap, as on the Uno. The conformance suite and the corpora have not been run on `promicro` yet. What is
checked:

- every function of the hardware contract links;
- a program using every peripheral builds below Caterina;
- `chipsharp check` takes and refuses the board's pins;
- the examples build and run in the simulator.

## Examples for the ATmega32U4

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t promicro` in their folders, or flashed with
`chipsharp flash ... -t promicro`; each has a `README.md` with its wiring and a simulator command.

| Example | What it does | ATmega32U4 |
|---|---|---|
| `promicro-blink` | Blinks the RX LED (17), lit when low | 3.3 KB, 30 bytes |
| `promicro-serial` | A command prompt on the USB console (`on`, `off`, `status`) with `Console.Read` | 7.4 KB, 88 bytes |
| `promicro-button` | A button on D2 (INT1) toggles the RX LED from the pin event | 3.6 KB, 41 bytes |
| `promicro-timer-blink` | Blinks the RX LED from the timer event (Timer1's compare B), while `Main` does nothing | 3.8 KB, 39 bytes |
| `promicro-adc-pwm` | A potentiometer on A0 sets an LED's brightness on D9 (`Adc.Read`, `Pwm.PulseMicroseconds` of a 1000 us period), each change of 0.1 V on the console | 13.7 KB, 113 bytes |
| `promicro-lcd-clock` | The date and the time from a DS1307 on a 16x2 LCD, both on I2C (D2, D3): `examples/uno-lcd-clock` with the USB console, 1.9 KB below Caterina | 26.1 KB, 109 bytes |
| `promicro-spi-shift-register` | Counts 0 to 9 on a 7-segment digit through a 74HC595 on SPI (D16, D15, the latch on D10) | 8.5 KB, 79 bytes |
| `promicro-storage` | Counts the start-ups in the EEPROM with `Settings` and says `boot 1`, `boot 2`, ... on the console every second (opening the port does not reset the board) | 15.5 KB, 599 bytes |

The console's lines written before a terminal opens the port are dropped, as the Leonardo's `Serial` drops them: the
examples that print once at start-up say so in their README, and `promicro-storage` says its count every second.

## The ATmega32U4 in the simulator

`tools/avr-sim/run.mjs --chip atmega32u4` runs the chip on avr8js with the ATmega32U4's addresses and vectors, from the
datasheet: ports B–F, INT0–INT3 and INT6, PCINT0, timers 0, 1 and 3 (not timer 4), USART1, the TWI, SPI, the EEPROM,
the ADC (MUX5 at ADCSRB's bit 5), the clock prescaler and the watchdog, whose reset ends the run and prints where the
bootloader's key is.

`tools/avr-sim/usb32u4.mjs` models the USB controller: the PLL, the registers, single- and double-bank endpoints, SETUP,
IN and OUT on endpoint 0, bulk IN and OUT with data toggles, and the USB_GEN and USB_COM interrupts. It is checked
against the datasheet's chapters 21–22 and against Arduino's and LUFA's code, and it reports as `USB error` what the
datasheet forbids. Its host enumerates the board as Windows does, opens the port, reads the console, types `--usb-send`
text and does the 1200-baud touch.

It leaves out the bus's electrical side and timing within a frame, low speed, suspend and resume, remote wakeup,
isochronous endpoints, the interrupt endpoint and CRC errors.

`chipsim atmega32u4` runs the same chip and the same USB model in .NET (`src/ChipSharp.Simulators/Avr/Atmega32u4Chip.cs`
and `Usb32u4.cs`, ported from run.mjs and usb32u4.mjs), with the same options and lines: each of the 15 runs of run.mjs
on this chip that the tests made prints the same in chipsim (`tests/scenarios/avr`). `examples/promicro-serial`, in its output
folder, `chipsim atmega32u4 ProMicroSerial.hex --ms 1500 --usb-send "status\r@1000ms"`, its last lines:

```
[   124.035 ms] USB port opened: 115200 baud, DTR on
[  1000.000 ms] input: USB "status\r"
[  1001.177 ms] USB: status
[  1001.177 ms] USB: LED off, 1 commands
[  1500.000 ms] USB: >  (no line ending)
[  1500.000 ms] stopped: 1500 ms of simulated time have passed
```

chipsim adds the board's bootloader: `chipsim atmega32u4 --boot Caterina-promicro16.hex --serial-tcp 5701 --ms 10000`
runs SparkFun's Caterina (the file is in `tests/scenarios/avr-boot/bootloaders`) with the board's USB serial port on
TCP, and `chipsharp flash <Name>.hex -t promicro --port socket://127.0.0.1:5701` writes a program through it
([avr-serial](../tools/avr-serial.md#in-chipsim-by-hand)). With `--serial-touch`, a connection first touches a running
program's port at 1200 baud (DTR on, then off a millisecond later: `src/ChipSharp.Simulators/Avr/AvrSerialTcp.cs`), and
the program resets into Caterina, as the flasher's touch does on a board.
Caterina needed three fixes of the USB model, each ChipSharp's own and marked in `Usb32u4.cs`: VBUSTI is set when the
VBUS pad turns on with the cable in; the host takes endpoint 0's size from the device (Caterina's is 8 bytes, not 64);
and a stalled SET_CONTROL_LINE_STATE still opens the port, as a PC's driver does. The stall is still printed as a `USB
error`, so a run with Caterina ends with exit code 3 (`tests/scenarios/avr-boot/README.md`).

## The ATmega32U4 limits

What the ATmega32U4 does not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| The heap | none: 2.5 KB of RAM |
| The flash | 28 KB below Caterina; the USB console takes about 2 KB of it in every program |
| Pins | 11, 12, 13, 22 and 23 are not on the Pro Micro's headers; D6 is no PWM output (Timer4 is not driven), nor D10 (the timer event's); pins 4, 5, 6, 18–21 and 30 cannot be watched |
| The temperature sensor | refused (`adcTemperature`: false): the datasheet gives no calibration |
| The interpreter, live upload | none: native only |
| USB | test ids 1209:0001 (pid.codes' Test PID: not for a board given to others); no suspend, remote wakeup or serial number; bytes written before the port is opened are dropped (not refused) |
| **Not yet tried on a real board** | everything: the runtime, the USB console and its 1200-baud reset, and the flasher's touch and port wait have run only in the simulator and with stand-ins |
