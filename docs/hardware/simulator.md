# Hardware in the simulators

## Buses in the simulator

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

## Serial ports, analog inputs and PWM in the simulator

`tools/rp2040-sim/run.mjs` plays the other end. `--send "0=led on\r@100ms"` sends text to UART0's RX (or UART1's, with
`1=`), byte after byte at the port's speed, with `\r`, `\n`, `\t`, `\\` and `\xHH` for those bytes, and prints UART1's
output as it does UART0's. `--adc 26=1.65V` sets an analog input (or `27=2048`, a reading; `temp=30C`, the temperature,
27 C unless given), from the start or `@` a time. A PWM output is printed as it is measured from its edges, when a
period differs from the one before, rather than edge by edge:

```
[    2.033 ms] GPIO15 PWM 1000.00 Hz, duty 25.00% (250.00 us high)
[  302.532 ms] GPIO15 PWM steady low
```

`--send` puts bytes in a port's receiver; a character as a line carries it, for `Uart.DetectBaud`, is `--input`s on the
RX pin, one at each edge, at times to the nanosecond (`--input 1=low@10ms --input 1=high@10.008681ms ...`: a 'U' at
115200 baud). The runtime reads the pin and times the edges on SysTick, which rp2040js and rp2350js count at clk_sys
(rp2350js has SysTick's registers 0x10 above the architecture's addresses: `tools/rp2350-sim/run.mjs` moves the
program's accesses there). chipsim's ESP32 models the UARTs' autobaud registers: with AUTOBAUD's EN set, each change of
the pin a port's RX reads (an `--input`) counts in RXD_CNT, and the pulse it ends is kept in LOWPULSE, HIGHPULSE,
POSPULSE or NEGPULSE when it is the shortest, in APB cycles less one.

A program whose console is the chip's own USB port (the boards `pico-usb` and `rp2350-zero-usb`) meets a USB host on
the USB controller, in both the Pico's and the RP2350's simulator (`tools/rp2040-sim/usb-host.mjs`), with the ATmega32U4
simulator's options: it enumerates the device, opens its CDC serial port (115200 baud, DTR on) and prints each line the
console writes as `USB: ...`; `--usb-send "on\r@400ms"` types into it, `--usb-open 300` opens the port then instead,
`--usb-port 1200:off@500ms` sets the line coding and DTR, `--usb-touch 600` does the 1200-baud touch (the run stops at
the reboot into BOOTSEL), `--usb-file` keeps the console's bytes and `--no-usb-host` leaves the port alone.

chipsim's USB Serial/JTAG port (the ESP32-S3's, C3's, C5's and C6's console) has a host that takes each packet 50
microseconds after it is ready, and sends its bytes while the OUT FIFO has room (64 bytes: it waits, as a PC's USB
does, while the FIFO is full). Its start of frame comes every millisecond: INT_RAW's SOF bit is set by the first frame
after a clear, which is how `ConsolePort.Connected()` and `ConsolePort.Write` tell that a PC is there
([The console's port](console-port.md)).

## DAC outputs in the simulators

chipsim's `esp32` models the ESP32's two DACs (`src/ChipSharp.Simulators/Esp32/EspDac.cs`): a channel is on while its
RTCIO register has both power bits, its voltage 3.3 V * step / 255, and each change of a pin's voltage is printed:

```
[    0.412 ms] GPIO25 DAC 0.000 V (step 0)
[    5.437 ms] GPIO25 DAC 1.294 V (step 100)
[   10.468 ms] GPIO25 DAC off
```

A channel whose source is the cosine generator (as after reset) or DMA says so instead of a voltage: neither is
modelled. Neither are the buffer's limits near 0 V and 3.3 V, its output impedance and its settling: the voltage is the
formula's, at once. Espressif's QEMU has no DAC (nor GPIO), so the ESP32's `Dac` runs in chipsim only.

An ADC1 conversion while `SENS_SAR_MEAS_CTRL2`'s `SAR1_DAC_XPD_FSM` has its reset value (3), which ESP-IDF says makes
the DACs put out a voltage, is printed once, the voltage itself not modelled:

```
[     0.039 ms] ADC1 converts with SAR1_DAC_XPD_FSM 3: the DACs' power follows ADC1's controller (ESP-IDF: ...)
```

ChipSharp's `Adc` clears it before its first conversion, so no program of ChipSharp's prints it; the ESP32's ADC test
checks that it does not.

Renode's STM32H743 platform has only a placeholder where DAC1 is. ChipSharp's overlay (`RenodeMachine.H743`, in the
tests) puts a small Python model there, which keeps what is written and gives the output registers the steps; the run
watches the control, mode and data registers and writes each change of a channel's output to its events (`dac 4
1.650000 2048`, `dac 4 off`), as VREF+ (3.3 V) * step / 4096. The buffer's limits (0.2 V to VREF+ - 0.2 V), its wake-up
and settling, the triggers, waves, DMA and sample-and-hold are not modelled.

## Storage in the simulators

Where each simulator keeps what `Storage` writes, and how to keep it from one run to the next (a reset, as a board
keeps its flash):

- **rp2040-sim** (the Pico): its stand-in boot ROM's flash functions erase and program `rp2040js`'s flash, and stop a run
  that reads flash while XIP is off. `--flash-file <file>` keeps the flash.
- **rp2350-sim** (the RP2350-Zero): Raspberry Pi's bootrom erases and programs it through `rp2350js`'s QMI flash model.
  `--flash-file <file>` keeps the flash.
- **chipsim** (the ESP32-C3, C5, C6): its ROM model's flash holds the ESP image, at the ROM's boot offset (a ROM-direct
  image) or at 0x10000 (an app), and is as big as the image's header says; the ROM's flash chip data is in SRAM, as the
  ROM leaves it. `--flash-file <file>` keeps the flash. chipsim's ESP32 and ESP32-S3 have no ROM functions: run those in
  Espressif's QEMU.
- **Espressif's QEMU** (the ESP32, S3, C3, C6): the chips' own ROMs on QEMU's flash (`-drive file=flash.bin,if=mtd`),
  which QEMU writes back to the file. Make the file the board's flash size, with the image at its offset. The
  conformance suite boots a program that uses Storage from that flash, not from its .elf.
- **avr8js** (the Uno, Nano, Pro Micro, ATtiny85): its EEPROM model; `--eeprom-file <file>` keeps it.
- **chipsim** (the STM8S103, the CH32V003): the STM8S103's data EEPROM; the CH32V003's fast page erase and programming
  and its half-word standard programming. `--flash-file <file>` keeps them.
- **Renode**: the STM32F411's and the STM32H743's own flash controllers (Renode's models); for the Blue Pill and the
  nRF52840, whose platforms have none, a small Python model in ChipSharp's overlay (the FPEC's page erase, the NVMC's).

## Signals on pins

For the [pulse counters](pulse-counter.md), chipsim, `tools/rp2040-sim/run.mjs` and `tools/rp2350-sim/run.mjs` drive
signals on a chip's pins from outside (the RP2 harnesses take GPIO numbers: `--wave 20=100000`, `--loop 20,21=2000000`):

| Option | What it does |
|---|---|
| `--wave GPIO16=100000` | A square wave on the pin, half high and half low, from the start (or `@10ms`, from a time on, a rising edge then). `0` stops it, the pin low. Up to 8 MHz |
| `--loop GPIO16,GPIO17=2000000` | A part in a Padauk chip's calibration loop on a 2 MHz clock: each pass of 7 cycles drives the first pin high for 4 and low for 3 (a 285714 Hz signal), and reads the second pin 2 cycles after the rising edge. Each run of passes that saw it high is a line once it ends. `0` stops it |

Their edges are not printed, and a program that has finished stops the run while a wave goes on. In the RP2
harnesses a PIO state machine that waits for a pin's level rests until the pin changes, so a counter that waits for its
next edge costs a run little. A `--loop` prints:

```
[     7.123 ms] loop: GPIO17 high in 16 passes
```

## Pins in the simulator

`--pin <pin>=<device>` puts a device on a pin, in `tools/rp2040-sim/run.mjs`, `tools/rp2350-sim/run.mjs` and
`tools/avr-sim/run.mjs` (`tools/rp2040-sim/devices/ws2812-pin.mjs`; on the AVRs the pin by its name, `--pin
D6=ws2812`, `--pin PB1=ws2812` with `--chip attiny85`), and in chipsim's ESP32, ESP32-S3, C3, C5 and C6, with the pin
named `GPIO8` (`src/ChipSharp.Simulators/Devices/Ws2812Pin.cs`): it watches the pin's edges with their simulated
times, and the pin's highs and lows go to it instead of being printed. The devices are chains of LEDs on a [bit
stream](bitstream.md), which a program drives with `Bitstream` or `Ws2812Pin` on PIO, on the ESP chips' RMT, or on an
AVR's loop counted in cycles:

| Option | Device |
|---|---|
| `--pin 16=ws2812` | WS2812B LEDs, 24 bits each (green, red, blue), held to the WS2812B-V5's table and the SK6812's |
| `--pin 4=ws2812-classic` | The earlier WS2812B's, held to its table (a 1's low 600 ns at most) |
| `--pin 3=sk6812rgbw` | SK6812RGBW LEDs, 32 bits each (red, green, blue, white) |

A bit is read by its high, as the LED does (longer than the middle between the longest 0 and the shortest 1: a 1); a
low longer than the table's reset ends the frame, and the colours of the LEDs, the first first, are a line. With each
frame whose bits differ from the frame before's, a line gives their highs and lows (each low but the last, the reset's),
and a bit outside a table is a line once a shape and table. The RP2350-Zero's example, `--pin 16=ws2812`:

```
[     0.687 ms] WS2812 GPIO16 bits: 0 is 320/960 ns, 1 is 640/640 ns
[     0.687 ms] WS2812 GPIO16 200000
[   501.023 ms] WS2812 GPIO16 202000
```

and a Pico's bit stream at 200, 1100 and 2000 ns (`Bitstream.Open(7, 200, 1100, 2000, 300_000)`), outside both tables:

```
[     0.377 ms] WS2812 GPIO7 a 1 is high 1088 ns: a WS2812B-V5 wants high 580 to 1000 ns
[     0.377 ms] WS2812 GPIO7 a 1 is high 1088 ns: a SK6812 wants high 450 to 750 ns
[     0.378 ms] WS2812 GPIO7 a 1 is low 896 ns: a SK6812 wants low 450 to 750 ns
[     0.384 ms] WS2812 GPIO7 a 0 is high 192 ns: a WS2812B-V5 wants high 220 to 380 ns
[     0.386 ms] WS2812 GPIO7 a 0 is low 1792 ns: a WS2812B-V5 wants low 580 to 1000 ns
[     0.386 ms] WS2812 GPIO7 a 0 is low 1792 ns: a SK6812 wants low 750 to 1050 ns
[     0.702 ms] WS2812 GPIO7 bits: 0 is 192/1792 ns, 1 is 1088/896 ns
[     0.702 ms] WS2812 GPIO7 00f0ff
```

PIO in time to the cycle: rp2040js (1.4.1) models PIO's instructions, FIFOs, side-set and pins, but runs its state
machines from `setTimeout`, outside the simulated time, one instruction a step whatever its delay, without their
clock dividers; `tools/rp2040-sim/pio.mjs` runs them instead on rp2040js's own state machines, cycle by cycle of
clk_sys through each divider, an instruction's delay after it (after its stall when it stalls), while one has bits to
send. rp2350js (at its pinned commit) steps its own state machines with their dividers and delays; while one has bits to
send, `tools/rp2350-sim/run.mjs` has it step one cycle at a time, so that each edge has its cycle's time, and keeps it
stepping while the core sleeps. A PIO at rest (stalled on an empty TX FIFO) costs a run nothing.
