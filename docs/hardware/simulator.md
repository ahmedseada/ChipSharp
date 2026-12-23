# Hardware in the simulators

## Buses in the simulator

`tools/rp2040-sim/run.mjs` puts simulated devices on the buses (`tools/rp2040-sim/devices`; `devices/catalog.mjs` is
what `tools/avr-sim/run.mjs` shares of them, for the Uno's and the Nano's bus 0: `--i2c 0:0x27=lcd1602`, `--spi 0=74hc595@D10`; chipsim
has them in C#, for the STM8S103, the ESP32-C5, the CH32V003, the ESP32 and the ESP32-S3: `chipsim ch32v003 Name.bin
--i2c 0:0x27=lcd1602 --spi 0=74hc595@PC4`, for the AVR chips: `chipsim atmega328p Name.hex --i2c 0:39=lcd1602 --spi
0=74hc595@D10`, and for the RP2040 and the RP2350 with run.mjs's options: `chipsim rp2040 Name.uf2 --i2c 1:39=lcd1602`,
[below](#the-rp2040-and-rp2350-in-chipsim)), and prints what the buses do with the pin changes:

| Option | Device |
|---|---|
| `--i2c 0:0x68=mpu6050` | An MPU-6050 at 0x68 on I2C0: `WHO_AM_I` 0x68, asleep until woken, a still board's measurements |
| `--i2c 0:0x76=bmp280` | A BMP280 with the datasheet's example calibration and readings (25.08 °C) |
| `--i2c 0:0x0D=qmc5883l`, `0:0x1E=hmc5883l` | A compass in a still field, a heading of 323.1 degrees; `@overflow` for a field beyond its range (`devices/compasses.mjs`) |
| `--i2c 0:0x53=adxl345`, `0:0x40=ina226`, `0:0x36=max17048` | A tilted accelerometer, a power monitor with its datasheet's example (20 mV at 11.98 V; `@overflow`) and a LiPo gauge at 87.5 % (`devices/motion-power.mjs`) |
| `--i2c 0:0x44=sht4x`, `0:0x77=bmp180`, `0:0x18=mcp9808`, `0:0x48=lm75` | Temperature sensors, each ready only after its conversion time: 25.00 °C and 45 %, the BMP180's datasheet example (15.0 °C, 69964 Pa), 25.25 °C, and 23.125 °C (`lm75@half`: a 9-bit chip, 23.0 °C with its undefined bits set) (`devices/temperature.mjs`) |
| `--i2c 0:0x29=vl53l0x@150`, `vl53l0x@none` | A distance sensor with something at 150 mm (291 unless given), or nothing within reach (`devices/optical.mjs`) |
| `--i2c 0:0x29=tcs34725`, `0:0x39=apds9960@left` | Colour sensors in an orange light; on the APDS-9960 a hand passes once a second, `up`, `down`, `left` or `right`, when it is opened for gestures |
| `--i2c 0:0x57=max30102@72` | A pulse sensor with a finger on it, its heart at 72 a minute (30 to 240) |
| `--i2c 0:0x51=pcf8563@2026-12-22T18:00:00`, `pcf8563@halted` | A real-time clock, as the DS1307 below, with its alarm; `halted` is a new one, whose time is not to be trusted (`devices/io-parts.mjs`) |
| `--i2c 0:0x5A=mpr121@9`, `0:0x20=pcf8575@32768`, `0:0x60=mcp4725` | A touch controller with pads 0 and 3 touched (the number's bits; `@overcurrent`: stopped by its fault), an I/O expander with P17 held low, and a DAC: `MCP4725 0x60 output 1241 of 4096` |
| `--i2c 0:0x62=scd4x`, `0:0x58=sgp30`, `0:0x53=ens160` | Air sensors, each with its datasheet's waits (`devices/air.mjs`): 500 ppm, 25 °C and 37 % every 5 s (`scd4x@fast`: every 0.1 s; `@badcrc`: every second one with a wrong CRC); 125 ppb after 15 s (`sgp30@badcrc`); an ENS160 that warms up, or `@warm`, `@new`, `@invalid`, `@nomisr`, `@noise` |
| `--i2c 0:0x5A=mlx90614`, `0:0x10=veml7700@1658`, `0:0x53=ltr390@200:550` | An infrared thermometer at 28.75 °C (`@badpec`, `@flag`: its error flag), and light sensors in a light of so many lux and a UV index of 5.5 (`devices/light-heat.mjs`) |
| `--i2c 0:0x68=mpu9250`, `0:0x28=bno055` | A motion sensor with its magnetometer on its auxiliary bus (`@6500`: without one; `@overflow`: a magnet close by), and an orientation sensor at a heading of 123.4 degrees (`@running` since before the program, `@failed` its own test, `@reset`: its power dips after 1.5 s) (`devices/motion-fusion.mjs`) |
| `--i2c 0:0x24=pn532`, `--spi 0=pn532@17` | An NFC reader with an NTAG213 that has a link and a text (`devices/pn532.mjs`); `pn532@none` (on SPI `pn532@17=none`), `classic`, `bank`, `long`, `blank`, `evil`, `records`, `badsum`, `mute`: other cards, wrong lengths and checksums, a chip that never answers |
| `--serial 1=pms5003`, `--serial 1=mhz19` | A dust sensor and a CO2 sensor on UART1 (`devices/air-serial.mjs`): `@settled` on for long, `@noise` wrong checksums and stray bytes, `@silent`, and `pms5003@asleep`. In chipsim on `chipsim rp2040` and the AVR chips, as the other `--serial` devices ([below](#devices-on-a-serial-port-a-can-bus-and-in-the-air)) |
| `--i2c 1:0x50=stuck` | A device that holds the clock low once addressed: the transfer gives up |
| `--spi 0=74hc595@17` | A 74HC595 on SPI0, its latch on GPIO 17: its outputs reported like pins (`SPI0 74HC595 Q3 high`) |
| `--spi 0=loopback`, `--spi 1=loopback@13` | RX wired to TX: every byte comes back (with a pin: only while it is low) |
| `--i2c 1:0x27=lcd1602`, `--i2c 0:0x3f=lcd2004` | A 16x2 (20x4) character LCD on a PCF8574 backpack: an HD44780 in 4- and 8-bit mode with its instructions, its DDRAM and its busy times, printing what it shows (below) |
| `--i2c 1:0x68=ds1307`, `ds1307@2026-11-27T18:00:00`, `ds1307@halted` | A DS1307 real-time clock: its registers, RAM and clock-halt bit, counting with the simulated time from the PC's local time, from a date, or halted as a new one is; a write of the time prints `DS1307 0x68 set to 2026-11-27 18:00:00 (Friday, day 6), running` |
| `--i2c 0:0x48=ads1115` | An ADS1115 16-bit analog-to-digital converter (`devices/ads1115.mjs`): its four registers, single-shot and continuous conversions at the data rate's time (8 to 860 a second), the six ranges, single and differential inputs; its inputs' voltages from `--adc` (below) |
| `--spi 0=mcp4822@17` | An MCP4822 two-channel 12-bit DAC with its chip select on GPIO 17 (`devices/mcp4822.mjs`): each write a line, `SPI0 MCP4822 A: code 2048, gain 2x, on: 2.048 V` or `SPI0 MCP4822 B: code 0, gain 1x, shut down` |
| `--spi 0=max6675@17=25.75,open@700ms`, `--spi 0=max31855@17=-0.25/25.0625,gnd@500ms` | A thermocouple converter with its chip select on GPIO 17 (`devices/thermocouples.mjs`), its temperature from a list, each from its time on; `open`, and on the MAX31855 `gnd` and `vcc`, for a thermocouple that is open or shorted, and the chip's own temperature after a `/`: each read a line, `SPI0 MAX31855 read fffc1910: -0.25 C, the chip 25.0625 C` |
| `--spi 0=xpt2046@17,22=1200/3000/400@50ms,up@300ms` | An XPT2046 touch controller with its chip select on GPIO 17 and its PENIRQ on GPIO 22, which may be left out (`devices/xpt2046.mjs`): its panel pressed at X 1200, Y 3000 (0 to 4095 each) through a contact of 400 ohms, or `up`, each from its time on. Each select a line, its measurements in order |
| `--spi 0=pcd8544@17,20,21=screen.png` | The Nokia 5110's 84x48 LCD with its chip select on GPIO 17, D/C on 20 and RES on 21 (`devices/pcd8544.mjs`): what the display does a line, `SPI0 PCD8544 normal, VLCD 6.42 V, bias 1/8, TC 0`, and the picture it holds at the end in a PNG file, when one is named |
| `--spi 0=ssd1680-213@17,20,21,22=paper.png` | A 2.13-inch e-paper panel behind an SSD1680 with its chip select on GPIO 17, D/C on 20, RES on 21 and BUSY on 22 (`devices/ssd1680.mjs`; `ssd1680-290` the 2.9-inch one): BUSY high for 2 s a refresh, what is sent meanwhile lost and said, and what the panel shows in a PNG file at each refresh, when one is named |
| `--spi 0=gc9a01@17,20,21=dial.png` | A round 240x240 colour TFT behind a GC9A01 with its chip select on GPIO 17, D/C on 20 and its reset on 21, which may be left out (`devices/gc9a01.mjs`): its set-up a line, with the registers that are not in the datasheet counted, and its picture at the end in a PNG file, when one is named |
| `--i2c 0:0x70=ht16k33@digits`, `@matrix`, `@rows`, `-k0:1` | A Holtek HT16K33 LED driver with key scan (`devices/ht16k33.mjs`): its state a line (`HT16K33 0x70 on, 16/16, blink off`), and its memory when it changes, as a 4-digit backpack shows it (`HT16K33 0x70 "12:34"`), as an 8x8 matrix backpack does (8 rows of `#` and `.`), or as COM lines of 16 bits; `-k<line>:<key>` holds a key from the start, which the key memory reports once |
| `--i2c 0:0x3c=ssd1309=screen.png`, `--i2c 0:0x3d=ssd1327=grey.png` | A 128x64 OLED behind an SSD1309 and a 128x128 greyscale one behind an SSD1327 (`devices/oleds.mjs`), the file optional: the state a line (`SSD1309 0x3c on, contrast 127`), each row of text read back with ChipSharp's font once the panel settles (`SSD1309 0x3c row 2: \|up 5                 \|`; `SSD1327 0x3d row 13 (grey 15): ...`), a command outside the chip's table refused and said once (the SSD1306's charge pump on an SSD1309), and the picture in a PNG file at the end. The only `--i2c` devices that take a file, after a second `=` |
| `--spi 0=apa102` | A chain of APA102 or SK9822 LEDs on SPI0's clock and TX (`devices/apa102.mjs`): each frame found in the bus's bytes, its LEDs' colours and brightness a line when they change (`SPI0 APA102 30 LEDs: ff0000/4 ...`), and once a start frame or an end too short. Also in `tools/avr-sim/run.mjs` |
| `--spi 0=st7796@17,20,21=screen.png`, `--spi 0=ili9488@17,20,21=screen.png` | A 320x480 colour TFT behind an ST7796S or an ILI9488 with its chip select on GPIO 17, D/C on 20 and its reset on 21, which may be left out (`devices/large-tft.mjs`): its set-up a line, what comes too soon after a reset lost and said, pixels in a form the chip does not take over SPI too, and its picture at the end in a PNG file, turned as the program turned it. `st7796-ips`, `ili9488-ips`: a panel that wants inverting; `st7796-mirrored`: Waveshare's |
| `--spi 0=ili9341@17,20,21=screen.png`, `--spi 0=st7789-small@17,20,21=screen.png` | A smaller colour TFT, the same way (`devices/large-tft.mjs`): `ili9341`, `st7789` (240x320), `st7789-square` (240x240), `st7789-small` (135x240), `st7735`, `-black`, `-green` (128x160), `-square` (128x128), `-mini` and `-mini-plugin` (80x160), the panels of `TftPanel`. The picture is the glass's own pixels, so an offset that is wrong shows. In chipsim too (`src/ChipSharp.Simulators/Devices/LargeTft.cs`), `chipsim rp2040` among them |
| `--spi 0=ili9341-3wire@17,21=screen.png` | Any of those by its 3-wire interface, with no D/C pin: `-3wire` after the name, then the chip select and maybe the reset (`devices/three-wire.mjs`). Every nine clocks are a frame, a frame that is not finished when the chip select goes high is dropped, and the end says how many there were: `SPI0 ILI9341 3-wire: 169330 frames, 1542 bits of unfinished frames dropped`. In chipsim too (`src/ChipSharp.Simulators/Devices/ThreeWire.cs`), `chipsim rp2040` among them |
| `--spi 0=sx1262@17,21,20=868100000`, `--spi 1=sx1262@3,2,15,20=433500000,12,125,tcxo1700` | An SX1262 LoRa radio with its chip select on GPIO 17, BUSY on 21 and its reset on 20 (and DIO1 on a fourth pin), and a second radio in the air on that frequency, which sends each packet back, at spreading factor 7 and 125 kHz unless said (`devices/sx1262.mjs`): BUSY is high while it works, and a command that comes then is lost and said. `tcxo1700`: a module whose TCXO wants 1.7 V of DIO3, without which it has no clock |
| `--spi 0=sdcard@17=card.img` | An SD card of high capacity with its chip select on GPIO 17, its blocks a disk image's (`devices/sd-card.mjs`): it starts up, reads and writes single blocks and checks CRCs in the cards' SPI mode; what the program writes goes into the file when the run ends. It prints `SPI0 SD card ready, 9216 KB`, each block written and, at the end, how many blocks were read and written |

Every `--i2c` and `--spi` row is in chipsim too, except the rows that say so, with the same names, options and lines
(`src/ChipSharp.Simulators/Devices/DeviceCatalog.cs` and `SpiParts.cs` list them), on each of its chips that has the bus.
The `--serial` rows are in `chipsim rp2040` and on chipsim's AVR chips (`--serial 0=`).

An ADS1115's inputs read 0 V unless `--adc` gives them, by the converter's address and the input, the way it gives a
chip's analog pins: `--adc 0x48:A0=1.25V`, or `--adc 0x48:A1=0.6V@100ms` from a time on (printed then, `input: ADS1115
0x48 A1 0.600 V`). A result is the input's voltage over the range's full scale times 32768, rounded down (125 µV a step
at ±4.096 V); a conversion takes one period of the data rate, and the configuration's OS bit reads 0 until it is done.
The converter prints a line when a write changes what it converts, `ADS1115 0x48 AIN0 against GND, +-4.096 V, 860 a
second, single-shot`, and one for a start while a conversion is under way (which, as the datasheet says, does nothing).
The MCP4822 changes its outputs when its chip select goes high (/LDAC tied low): a select of fewer than 16 bits is
ignored, and one of more takes the first 16, each with a line. Both run in `tools/avr-sim/run.mjs` too (`--i2c
0:0x48=ads1115 --adc 0x48:A0=1.25V`, `--spi 0=mcp4822@D9`), in `tools/rp2350-sim/run.mjs`, and in chipsim (`chipsim
atmega328p Name.hex --i2c 0:72=ads1115 --adc 72:A0=1.25V`, `--spi 0=mcp4822@D9`).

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

## Two boards in the simulator

`chipsim two-chips` runs two programs at once, each on a simulated board of its own, with the I2C or SPI controller of
the first joined to the second's, which its program has made a device ([`I2cTarget`](i2c-target.md),
[`SpiPeripheral`](spi-peripheral.md)), or a serial port of each on one line. A `.uf2` runs on an RP2040 or an RP2350, a
`.hex` on an Uno.

```powershell
chipsim two-chips Controller.uf2 Device.uf2 --i2c 0=0 --ms 200         # the two boards' I2C0
chipsim two-chips Controller.uf2 Device.hex --spi 0=0@17=10 --ms 200   # a Pico's SPI0, an Uno's
chipsim two-chips Sender.uf2 Receiver.hex --uart 1=0 --ms 100          # a Pico's UART1, an Uno's port
```

| Option | What it joins |
|---|---|
| `--i2c 0=0` | The first board's bus 0 to the second's bus 0 |
| `--spi 0=0@17=17` | The two SPI buses, TX to RX both ways, and the first board's pin 17 (its chip select) to the second's select pin 17 |
| `--uart 1=0` | The first board's UART1 and the second's UART0, each TX to the other's RX |
| `--lin 1=1` | The two UARTs on one wire, as on a LIN bus |
| `--low 60us@12.3ms` | Something else holds that line low from 12.3 ms on, for 60 µs |
| `--input B14=low` | The second board's pin 14 driven from outside, as a button would; with `@100ms` from then on |
| `--show B13` | Prints each change of the second board's pin 13 |
| `--wire 15=14` | The first board's pin 15, an output, to the second's pin 14 |
| `--late 300` | The second board starts 300 µs after the first |
| `--ms 200` | How long it runs, in simulated time |

The first board's lines begin with `A:`, the second's with `B:`. The device's side of the buses
(`src/ChipSharp.Simulators/Rp2/DeviceMode.cs` and `Avr/AvrDeviceMode.cs`) is written from the datasheets, as rp2040js,
rp2350js and avr8js have only the controller's, and prints a line where a program does what they forbid; the serial
line is `Rp2/UartWire.cs`. The RP2350 boots through Raspberry Pi's boot ROM, found as `chipsim rp2350` finds it ([The
RP2040 and RP2350 in chipsim](#the-rp2040-and-rp2350-in-chipsim)); `chipsim two-chips --help` lists the options.

`tools/rp2040-sim/two-chips.mjs` is the Node.js original, with the same options, lines and exit codes (its device's
side in `device-mode.mjs`, here and in `tools/avr-sim`; each folder it uses, `tools/rp2040-sim`, `tools/rp2350-sim` and
`tools/avr-sim`, needs its own `npm ci`): `node tools/rp2040-sim/two-chips.mjs Controller.uf2 Device.hex --spi
0=0@17=10 --ms 200`. It is the reference: `tests/scenarios/two-chips` holds the runs recorded from it, which chipsim is
checked against.

### Two serial ports on one line

With `--uart` or `--lin` the line has levels and times (`tools/rp2040-sim/uart-wire.mjs`): each UART puts its bits on it
and reads it in the middle of each bit. So a break is a line held low, two ends that talk at once disturb each other, and
`--low` changes the bit it hits. Each frame is a line of its own, once the next break begins or nothing has come for 3 ms:

```
[    15.243 ms] line: break 678.8 us, mark 107.9 us: 4 bytes, 85 80 0 175 (at most 520.8 us apart)
[    12.985 ms] line: something holds it low for 45 us
```

The bytes are decimal, the first 12 of them; `apart` is the longest time from one start bit to the next. The port `--uart`
or `--lin` uses is not printed as text, so a program on an Uno says what it found with its pins (`--show`). The RP2040's
and RP2350's receive interrupt comes as their datasheets have it, at 16 bytes or after 32 bits of quiet, where `run.mjs`
raises it for each byte (so there the uart event is as soon as a poll, which it is not on the chip); the ATmega328P holds
two bytes, and one more is lost and printed. Not with `--late`.

`tools/stm32-sim/device-mode.mjs` runs a Blue Pill's or a Black Pill's program as the device in Renode, with a script as
the controller (`w 66 1 200` a write, `r 66 2` a read, `t 1000000 1 2 3` an SPI transfer at 1 MHz; its first lines list
them all):

```powershell
node tools/stm32-sim/device-mode.mjs bluepill Device.elf --i2c script.txt --ms 50
```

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
`--usb-port 1200:off@500ms` sets the line coding and DTR, `--usb-pause 300-2000` (these two only) has the PC take
nothing from 300 to 2000 ms with the port open, as a terminal that hangs, `--usb-touch 600` does the 1200-baud touch (the
run stops at the reboot into BOOTSEL), `--usb-file` keeps the console's bytes and `--no-usb-host` leaves the port alone.

The host has a driver for the [USB classes](usb-devices.md) too (`tools/rp2040-sim/usb-classes.mjs`). It reads the
report descriptor and prints each report by it (`USB keyboard: e1 0b`, `USB mouse: buttons 1, X 5, Y -5, Wheel 0`), and
at the end what the keyboard typed on the US layout; prints each MIDI message; and checks each status of the drive.
`--usb-lights 2@300ms` sets the keyboard's lights (Caps Lock), `--usb-midi "09 90 3c 64@300ms"` sends MIDI events,
`--usb-scsi "28 00 00 00 00 00 00 00 01 00:in:512@300ms"` sends the drive a command (`:out:5a*512` with data, `:file:<path>`
with a file's), `--usb-disk-read disk.img@500ms` reads the whole disk into a file, `--usb-disk-raw` sends a packet that is
no command, `--usb-disk-reset 1@600ms` does a Reset Recovery, and `--usb-control "<setup bytes>[:<data>]@300ms"` sends
any control transfer and prints the answer or `STALL`.

chipsim's USB Serial/JTAG port (the ESP32-S3's, C3's, C5's and C6's console) has a host that takes each packet 50
microseconds after it is ready, and sends its bytes while the OUT FIFO has room (64 bytes: it waits, as a PC's USB
does, while the FIFO is full). Its start of frame comes every millisecond: INT_RAW's SOF bit is set by the first frame
after a clear, which is how `ConsolePort.Connected()` and `ConsolePort.Write` tell that a PC is there
([The console's port](console-port.md)).

## Devices on a serial port, a CAN bus and in the air

`tools/rp2040-sim/run.mjs` puts a device on a UART of the Pico's with `--serial <uart>=<device>[@<option>]`
(`devices/serial-devices.mjs`): each byte takes its time on the wire, both ways, and the device prints what it takes and does.

| Option | Device |
|---|---|
| `--serial 1=dfplayer`, `@boot`, `@nocard`, `@silent` | A DFPlayer Mini (`devices/dfplayer.mjs`): on for long, starting with the board, without a card, or never answering |
| `--serial 1=tmc2209`, `@1` to `@3`, `@noisy`, `@deaf` | A TMC2209's one-wire port and registers (`devices/tmc2209.mjs`), at address 0 or another, with each third answer spoilt or each third write lost |
| `--serial 1=espat`, `@3.3`, `@1.7`, `@example.com=127.0.0.1:8080`, `@silent`, `@restart=1500`, `@any`; several with commas | An ESP-AT Wi-Fi modem (`devices/espat.mjs`), its connections the PC's own sockets: [below](#a-wi-fi-modem-with-real-connections) |
| `--serial 1=modbus`, `@8n1`, `@echo`, `@echoless`, `@junk`, `@wrong`, `@cut`, `@other`, `@fast`, `@slow`, `@noise` | A Modbus RTU unit, number 17 (`devices/modbus-unit.mjs` says what each does); with `--uart-timing`, so that `Uart.WaitSent` waits |
| `--serial 1=hc12@6`, `@6c21`, `@6none` | An HC-12 433 MHz radio module with its SET pin on GPIO 6 (`devices/hc12.mjs`): command mode 40 ms after SET falls, each command and its answer a line (`UART1 HC-12 AT+C001: OK+C001`), the settings when SET rises; in the air a second module on channel 1, FU3, 9600 baud (`c21`: on channel 21; `none`: no other module) that sends back each packet it hears (`UART1 HC-12 sent "..."`, `heard "..."`). A byte at another speed than the module's, a command too soon after SET falls or command mode too soon after it rose is said once. In `tools/avr-sim/run.mjs` (`--serial 0=hc12@6`) it has no SET pin: transparent mode only |

`tools/avr-sim/run.mjs` has `--serial` too, for the Uno's one port: `--serial 0=espat`, with the same devices. The console's text
goes to the device there, as on the board. chipsim takes `--serial` with the same devices on `chipsim rp2040` and on
the AVR chips (`chipsim atmega328p`, on the 32U4 its USART1; `chipsim atmega328p --help`), in
src/ChipSharp.Simulators/Devices/SerialDevices.cs; the ATtiny85 has no USART, so neither attiny85.mjs nor chipsim
gives it one.

Two devices of the SPI buses have a partner of their own, in `tools/avr-sim/run.mjs` and chipsim too: `--spi 0=mcp2515@17=8,500000` is
an MCP2515 with an 8 MHz crystal and a second node on its CAN bus at 500 kbit/s (`,alone`: no such node; `,short`: the bus
shorted), which answers each frame under the next id; `--spi 0=sx1276@17=868100000` is an SX1276 with a second LoRa radio
in the air on that frequency, which sends each packet back (`,12,125`: at spreading factor 12 and 125 kHz).

### A Wi-Fi modem with real connections

`--serial 1=espat` is a module with Espressif's AT firmware, for `EspAt` and `EspAtNet`
([Wi-Fi modem](../components/radio-parts.md#wi-fi-modem-esp-at)). A connection the simulated program makes is a connection of
the PC, so it can be tried against a real server that runs there:

```
node tools/rp2040-sim/run.mjs PicoEspAtWeb.uf2 --ms 60000 --serial 1=espat@example.com=127.0.0.1:8080
node tools/avr-sim/run.mjs UnoWeb.hex --ms 20000 --serial 0=espat@1.7,web.test=127.0.0.1:8080
```

- **It connects to `127.0.0.1` alone, the PC itself**, and sends datagrams there alone. With `any` it reaches other addresses
  too, and knows the names the PC knows: only for a program you trust with your network. A server in the program
  (`AT+CIPSERVER`) listens on `127.0.0.1` always, on the program's port. A UDP socket is on `127.0.0.1` too, except with `any` and a peer
  elsewhere: it is then open on every network the PC is on, so that answers arrive.
- `example.com=127.0.0.1:8080` lets a name stand for a server on the PC; without a port, on the port the program asks for. The
  name gets an address of its own, `203.0.113.1` and up. A name that is not given is not found.
- `3.3`, `2.2` (the one without an option), `1.7` and `1.6` choose the firmware whose commands and answers it has;
  `silent` never answers; `restart=1500` starts again at 1.5 s.
- Any network can be joined with any password, but the network `none` (reason 3) and the password `wrong` (reason 2).
- While something is open, the simulated time does not run ahead of the PC's, so a timeout is as long as on a board.

It prints what its network does: `UART1 ESP-AT joins lab`, `link 4: connected to 127.0.0.1:8080`, `link 0: a client from
127.0.0.1:50123`, `link 4: ended by the other side, 1353 bytes received`. It is written from Espressif's documents, not from a
module, so it proves the program and the driver against those documents, no more.

## An Ethernet chip whose sockets are the PC's

`--spi 0=w5500@17` (`,20` for a reset pin) puts a W5500 on the bus in the Pico's, the RP2350's and the Uno's simulator
(`devices/w5500.mjs`), and in chipsim (`src/ChipSharp.Simulators/Devices/W5500.cs` and `PcSockets.cs`: `chipsim
atmega328p Name.hex --spi 0=w5500@D10`). The program's sockets are real sockets of the PC (`devices/pc-sockets.mjs`), so it talks to servers and
clients that run there. The network has the numbers of Espressif's QEMU:

| Address | What it is |
|---|---|
| 10.0.2.15 | the program, from the model's DHCP server |
| 10.0.2.2 | the PC: a connection or datagram to it goes to 127.0.0.1, the same port; also the router and DHCP server |
| 10.0.2.3 | the name server, the model's own: `pc.test` is 10.0.2.2, `www.pc.test` an alias of it, no other name exists |

A port the program listens on gets a free port of 127.0.0.1, which is printed. **Nothing leaves the PC and nobody else reaches
the program**, unless you add the word `any`: then any address is reached from the PC's own network, and what the program
listens on is open to that network.

```
[   407.784 ms] SPI0 W5500 02:00:00:0a:14:1e is 10.0.2.15, mask 255.255.255.0, router 10.0.2.2
[   411.094 ms] SPI0 W5500 DNS pc.test: 10.0.2.2
[   412.402 ms] SPI0 W5500 socket 0 connects to 10.0.2.2:58182 from port 23229
[   434.457 ms] SPI0 W5500 socket 0 connected
[   464.751 ms] SPI0 W5500 port 80 is 127.0.0.1:58190 on the PC
[   466.350 ms] SPI0 W5500 socket 1 takes a caller on port 80: 10.0.2.2:58191
```

Words after `=`, separated by commas: `80:8080` (port 80 is port 8080 of the PC), `lease:20` (an address for 20 seconds),
`taken` (another device has 10.0.2.15), `nodhcp`, `dhcp`, `unplug`, `plug` and `restart`; those last five may have a time:
`--spi 0=w5500@17=80:8080,unplug@2000ms,plug@3000ms`. What the datasheet forbids is printed as `W5500 misuse: ...`. The chip
select's edges are not printed, as there are thousands a second. While a socket is open the simulated time waits for the real one,
as the servers live in it.

## Serial line control in the simulators

What `Uart`'s frame formats, breaks, `WaitSent` and driver-enable pin ([Serial ports](uart.md#frame-formats)) do is
printed where a simulator has the UART:

```
[     0.036 ms] UART1 format 8E1
[     0.037 ms] GPIO6 low
[     0.038 ms] GPIO6 high
[     4.625 ms] UART1 sent 8 bytes: 01 03 00 00 00 02 c4 0b, the last stop bit at 4.625 ms
[     4.626 ms] GPIO6 low
[     0.038 ms] UART1 break
[     0.214 ms] UART1 break ended, 176.352 us low
```

- `tools/rp2040-sim/run.mjs` and `tools/rp2350-sim/run.mjs` (`tools/rp2040-sim/uart-line.mjs`): a frame format other
  than 8N1 when `LCR_H` sets one, and each break `LCR_H`'s `BRK` makes, with its length. rp2040js and rp2350js send a
  byte the moment the program writes it and never say `BUSY`; `--uart-timing` times the bytes as the PL011 would (each
  its frame's bits at the port's speed, one after the other; `BUSY` from the first until the last one's stop bit,
  `TXFE` while none waits, `TXFF` at 32) and prints each run of them once its last stop bit has gone, so a
  driver-enable pin's fall can be set against it. Without it the UART is rp2040js's as before. `--break 1@10ms` puts a
  break in UART1's receiver then: a 0 with `BE`, as the PL011 loads one.
- `tools/avr-sim/run.mjs`: a frame format other than 8N1; avr8js times each byte by its format's bits. With
  `--uart-timing` the USART has the transmit buffer the chip has in front of its shift register (avr8js sets `UDRE` and
  `TXC` together a character after each write, so bytes went with a gap and a driver-enable pin dropped between them)
  and each run is printed once its last stop bit has gone. A break is D1's own lines (`D1 low`, `D1 high`): the
  runtime gives the pin to the port while the transmitter is off. `--break @10ms` puts a 0 with `FE` in the receiver.
  chipsim's ATmega328P and ATmega32U4 do the same, with the same options and lines (`chipsim atmega328p Name.hex
  --uart-timing --break @100ms` prints `input: USART0 break` and `USART0 sent 1 byte: 00, ...` as run.mjs does).
- chipsim: the ESP32's, ESP32-S3's, C3's and ESP8266's UARTs (`EspUart`) and the C5's and C6's (`Esp32c5Uart`) print a
  frame format other than 8N1 when a byte goes out in it, and each break `CONF0`'s `TXD_INV` makes, with its length; the
  ESP32's two stop bits (one, and `RS485_CONF`'s `DL1_EN`) count in a frame's time. The CH32V003's USART1 and the
  STM8S103's UART1 print their formats; their breaks are the TX pin's lines (`PD5 low`, `PD5 high`). Their frames are
  timed by their formats and their `TC` comes after the last stop bit, so a driver-enable pin's fall is the runtime's
  interrupt's, as on the chip.

None of them computes or checks a parity bit, and only rp2040-sim, rp2350-sim, avr-sim and chipsim's ATmega328P and
ATmega32U4 put a break in a receiver.
The STM32s and the nRF52840 run in Renode, the tests' simulator for them, which models none of this: their line
control builds, and is checked on a board.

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

## A Padauk chip in a programmer's socket

`--padauk` puts a Padauk chip in the socket of a programmer whose firmware runs in the simulator, in programming mode,
so that the programmer can be checked end to end with a chip there: PdkSharp's firmware, which speaks easypdkprog's
protocol, on the Pico and the RP2350-Zero (`tools/rp2040-sim/run.mjs`, `tools/rp2350-sim/run.mjs`:
`tools/rp2040-sim/devices/padauk-socket.mjs`) and on the ESP32 (chipsim:
`src/ChipSharp.Simulators/Devices/PadaukSocket.cs`). Both read their chips from
`tools/rp2040-sim/devices/padauk-chips.json`: the PFS154, PFS173, PFS172, PFS122 (as a PFS172, as ChipSharp writes it),
PMS150C, PMS154C, PMS171B, PMS152 and PMS133 (read only, as easypdkprog 1.3 has it), each with easypdkprog 1.3's
facts, the PMS150G with free-pdk's development table's ([PMS150G](../targets/pms150g.md)), and `empty` for a socket
with nothing in it. The option names the chip, then the programmer's pins and supplies:

| Key | What it is |
|---|---|
| `pa3=10`, `pa6=11`, `pa4=12` | The programmer's pins on the chip's PA3 (the clock), PA6 (the flash chips' data and every chip's answers) and PA4 (the OTP chips' data; needed for an OTP chip) |
| `vdd=3x1.918`, `vpp=2x3.779` | Each supply: a pin times the stage's gain. In the RP2 harnesses the pin is a PWM output through two RC stages (`rc=0.47`, milliseconds, unless given), 3.3 V times its duty; in chipsim `GPIO25` and `GPIO26` are the ESP32's DACs. Or a fixed supply, `vdd=5V` |
| `boost=7` | The pin of the stages' +15 V switch: while it is low both supplies are 0 V |
| `vdd-sense=26/6`, `vpp-sense=27/6` | Where the programmer measures each supply: an analog input of the chip (RP2: 26 to 29; chipsim: `GPIO34`), or an ADS1115's input (`0x48:A0/6`, with `--i2c 0:0x48=ads1115`), given the supply over the divider, less an offset (`GPIO34/6-0.142`). It overrides an `--adc` on that input, and makes the firmware's regulation see what its outputs do |
| `file=chip.bin` | The chip's program memory, read from the file when it is there and written back at the end (2 bytes a word, low byte first; Intel HEX when the name ends in `.hex` or `.ihx`), so an OTP chip stays written from one run to the next |

PdkSharp's boards, as their firmware wires them (the RP2 gains are the stages' times the RC filters' loss into the
stages' 220k, 0.959):

```
node tools\rp2040-sim\run.mjs PdkSharp.Pico.uf2 --padauk pfs154,pa3=10,pa6=11,pa4=12,vdd=3x1.918,vpp=2x3.779,boost=7,vdd-sense=26/6,vpp-sense=27/6 ...
node tools\rp2040-sim\run.mjs PdkSharp.Pico.uf2 --i2c 0:0x48=ads1115 --padauk pms171b,pa3=10,pa6=11,pa4=12,vdd=3x1.918,vpp=2x3.779,boost=7,vdd-sense=0x48:A0/6,vpp-sense=0x48:A1/6 ...
chipsim esp32 PdkSharp.Esp32.rom.bin --padauk pfs173,pa3=GPIO18,pa6=GPIO19,pa4=GPIO21,vdd=GPIO26x2,vpp=GPIO25x3.941,boost=GPIO27,vdd-sense=GPIO34/6-0.142,vpp-sense=GPIO35/6-0.142 ...
```

(The ESP32's ADC1 reads about 0.142 V low, which PdkSharp's firmware adds back; chipsim's ADC reads exactly, so the
sense takes it off.) What the chip does, as easypdkprog 1.3's firmware drives it:

- **Programming mode**: VDD comes up (1.5 V) while VPP is up (3.5 V or more), and lasts until VDD goes, with VPP at 0 V
  too (the PFS172's reads and writes). VDD without VPP runs the chip's program, which is not modelled.
- **The key**: the first 32 bits, taken on PA3's rising edges, `0xA5A5A5A0` and the command on PA6 for a flash chip,
  which answers on the next 16 clocks (17 for the PFS172) with its 12-bit id; `0xA5A5A5A0` (PMS150C, PMS154C) or
  `0x5A5A5A50` (PMS171B, PMS152, PMS133) and the command on PA4 for an OTP chip, with no answer. Another key is ignored
  until VDD goes.
- **Read**: a word's address, then its bits on PA6 (and one more clock on a flash chip).
- **Write**: a block of words and its address, then the programming pulses (the flash chips' long clocks; the OTP
  chips' PA4 pulses with PA3 held high). A word's bits only go from 1 to 0: a flash chip's need an erase first, an OTP
  chip's go once, and a word written over one that is not blank keeps what it had cleared, and says so. An OTP chip puts
  its id on PA6 while a block's address comes in, which is how easypdkprog reads an OTP chip's id, from a write it
  leaves before its pulses.
- **Erase** (flash only): each PA3 high of a millisecond or more is an erase pulse; with one, every word but the factory
  area (the words easypdkprog leaves alone) is blank once VDD goes.
- **Voltages**: a write's pulses and an erase's must come at the chip's VDD and VPP for them, within 5 % or 0.2 V; at
  others the block is not written (the erase not done), and a line says so.
- **Scrambling** (the PMS150G): the chip keeps the first 32 words of every 64 with bits moved (0 and 11, 2 and 6, 4 and 9
  swapped). The socket keeps the program's words, the ones the chip runs (so `file=` holds what `chipsim pms150g` can
  run), and sends a read's word and takes a write's word as the chip keeps them.

Its lines, each `socket <CHIP> ...`:

```
[   344.105 ms] socket PFS154 programming mode (VPP 4.49 V when VDD came up)
[   367.426 ms] socket PFS154 read command at VDD 1.99 V, VPP 4.49 V; answered 0x0aa1
[   444.881 ms] socket PMS171B key 0xa5a5a5a7 at VDD 1.99 V, VPP 4.49 V: not its own, ignored until VDD goes
[   522.396 ms] socket PMS171B write command at VDD 1.99 V, VPP 4.49 V
[  1390.447 ms] socket PFS154 read 2031 words, 0x000 to 0x7ff, at VDD 2.49 V, VPP 5.49 V
[  1844.864 ms] socket PFS154 wrote 2 blocks, 6 words from 0x010 to 0x017, at VDD 5.79 V, VPP 8.49 V; pulses 15.9 to 16.0 us
[  1045.303 ms] socket PFS154 erased: 2 pulses of 5.0 ms at VDD 2.99 V, VPP 8.99 V
[  2842.724 ms] socket PFS154 write of 0x020 to 0x023 at VDD 5.00 V, VPP 8.49 V, not its 5.80 V and 8.50 V: not written
[  1576.550 ms] socket PMS150C word 0x001 written again: 0x0034 over 0x1234; an OTP bit only goes from 1 to 0, once; it holds 0x0034
[   334.104 ms] socket empty VDD up with VPP 4.49 V: nothing in the socket
```

A read, a write and an erase are each summed up once VDD goes. Not modelled: the chips' 16-bit OTP3_1 kind (PMC251 and
others, which easypdkprog 1.3 only reads) and the PMS150G (easypdkprog's unreleased protocol), the fuse's security
bit, the factory's trims of the OTP chips (the flash chips' are `ret 0x80` at chipsim's words, 0x7ED and 0x7EE), the
chip's own program (for calibration, `--loop` stands in for it) and how much programming a real chip needs.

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
- **chipsim** (the ESP8266, the D1 Mini): the module's 4 MB of flash, which chipsim's ROM functions (`SPIEraseSector`,
  `SPIWrite`) erase and program. `--flash-file <file>` keeps it, the image's own bytes taken from the image at the start
  of each run, as `chipsharp flash` writes it over the flash.
- **Espressif's QEMU** (the ESP32, S3, C3, C6): the chips' own ROMs on QEMU's flash (`-drive file=flash.bin,if=mtd`),
  which QEMU writes back to the file. Make the file the board's flash size, with the image at its offset. The
  conformance suite boots a program that uses Storage from that flash, not from its .elf.
- **avr8js** (the Uno, Nano, Pro Micro, ATtiny85): its EEPROM model; `--eeprom-file <file>` keeps it. The same in
  chipsim's AVR chips (`src/ChipSharp.Simulators/Avr/AvrEeprom.cs`, ported from it), with the same option.
  `chipsim atmega328p` and `atmega32u4` also take `--flash-file <file>`, which writes the 32 KB of flash at the end of
  the run, for what a bootloader wrote (`--boot`, [below](#the-avr-chips-in-chipsim)).
- **chipsim** (the STM8S103, the CH32V003): the STM8S103's data EEPROM; the CH32V003's fast page erase and programming
  and its half-word standard programming. `--flash-file <file>` keeps them.
- **Renode**: the STM32F411's and the STM32H743's own flash controllers (Renode's models); for the Blue Pill and the
  nRF52840, whose platforms have none, a small Python model in ChipSharp's overlay (the FPEC's page erase, the NVMC's).

## Signals on pins

For the [pulse counters](pulse-counter.md), chipsim (not its AVR chips), `tools/rp2040-sim/run.mjs` and `tools/rp2350-sim/run.mjs` drive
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
named `GPIO8`, and its ATmega328P, ATmega32U4 and ATtiny85, with the pin named as in run.mjs (`chipsim atmega328p
Name.hex --pin D6=ws2812`, `chipsim attiny85 Name.hex --pin PB1=ws2812`)
(`src/ChipSharp.Simulators/Devices/Ws2812Pin.cs`): it watches the pin's edges with their simulated
times, and the pin's highs and lows go to it instead of being printed. The devices are chains of LEDs on a [bit
stream](bitstream.md), which a program drives with `Bitstream` or `Ws2812Pin` on PIO, on the ESP chips' RMT, or on an
AVR's loop counted in cycles:

| Option | Device |
|---|---|
| `--pin 16=ws2812` | WS2812B LEDs, 24 bits each (green, red, blue), held to the WS2812B-V5's table and the SK6812's |
| `--pin 4=ws2812-classic` | The earlier WS2812B's, held to its table (a 1's low 600 ns at most) |
| `--pin 3=sk6812rgbw` | SK6812RGBW LEDs, 32 bits each (red, green, blue, white) |
| `--lcd 12,11,5,4,3,2=lcd1602` | In the three `run.mjs` (not `--chip attiny85`) and in chipsim (not `chipsim attiny85`; `chipsim atmega328p Name.hex --lcd D12,D11,D5,D4,D3,D2=lcd1602`): a 16x2 (`lcd2004`: 20x4) character LCD with no backpack, its RS, E and D4 to D7 on those pins and RW on GND ([LcdPins](../components/lcd.md#without-a-backpack-lcdpins)); a seventh pin lights the backlight when high. It prints its rows as the LCD on a backpack does, as `LCD pins`, and once for each kind a pulse shorter than the HD44780's bus timing at 2.7 to 4.5 V: `LCD pins E high 125 ns: PWEH is at least 450 ns` (`tools/rp2040-sim/devices/lcd-pins.mjs`) |
| `--tm1638 10,11,12=0,1@500ms,0@600ms` | In `tools/rp2040-sim/run.mjs` and `tools/avr-sim/run.mjs` (`--tm1638 D2,D3,D4`), and in chipsim: `chipsim atmega328p` and `atmega32u4` (`--tm1638 D2,D3,D4`) and the chips of `chipsim --help`'s first line (`--tm1638 PD2,PD3,PD4` on the STM8S103) and `chipsim rp2040` (`--tm1638 10,11,12`), not `chipsim attiny85` (`src/ChipSharp.Simulators/Devices/Tm1638.cs`): a TM1638 LED and key board (the LED&KEY board) with STB on GPIO 10, CLK on 11 and DIO on 12 (`tools/rp2040-sim/devices/tm1638.mjs`), its buttons pressed as a number (bit 0 S1 to bit 7 S8) from each time on. It decodes the three pins (DIO open drain both ways, the chip answering key reads on it), prints its digits, LEDs and brightness when they change (`TM1638 \|   -1250\| LEDs *....... brightness 4`) and each key read that found a key, and once a CLK pulse shorter than 400 ns or a key read less than 1 us after its instruction |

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

## The AVR chips in chipsim

chipsim runs the AVR boards' programs as `tools/avr-sim/run.mjs` runs them on avr8js, in .NET
(`src/ChipSharp.Simulators/Avr`: avr8js 0.21.1's CPU and peripherals ported to C#, and run.mjs's chips, see
[The AVR simulator in chipsim](../contributing/chipsim-avr.md)). It takes run.mjs's option names and prints run.mjs's
lines, cycle for cycle: each of the 354 runs of run.mjs the tests made (`tests/scenarios/avr`) prints the same in
chipsim. The tests still run `tools/avr-sim`, which stays.

| Command | What it runs |
|---|---|
| `chipsim atmega328p Name.hex --ms 2000` | An ATmega328P: the Uno, the Nano, and the chip on its own (`--clock 8000000` for `atmega328p-bare`) |
| `chipsim atmega32u4 Name.hex --ms 2000` | The Pro Micro's ATmega32U4, with its USB port and a PC's USB host on it (`--usb-send`, `--usb-touch`, ...) |
| `chipsim attiny85 Name.hex --ms 2000` | An ATtiny85 on its own at 8 MHz, or the Digispark at 16.5 MHz (`--board digispark`) |
| `chipsim atmega328p Name.hex --chip attiny85 ...` | The same as `chipsim attiny85`: the run is handed over, as run.mjs hands it to `attiny85.mjs` |

`chipsim atmega328p --help` and `chipsim attiny85 --help` list the options. The ATtiny85 has no `--lcd`, no `--tm1638`
and no `--serial`, in run.mjs or in chipsim. `examples/uno-blink`, built for the Uno, in its output folder:

```
> chipsim atmega328p UnoBlink.hex --ms 1600
booting UnoBlink.hex (1194 bytes of flash), running 1600 ms of simulated time
[     0.016 ms] D13 low
[     0.021 ms] D13 high
[   500.036 ms] D13 low
[  1000.051 ms] D13 high
[  1500.066 ms] D13 low
[  1600.000 ms] stopped: 1600 ms of simulated time have passed
```

run.mjs prints the same lines for the same `.hex` and options.

`--serial 0=<device>[@<option>]` puts a device on the serial port's two wires, TX (D1) and RX (D0), as run.mjs's does:
the ATmega328P's USART0, the ATmega32U4's USART1. The devices and their options are the Pico's
([above](#devices-on-a-serial-port-a-can-bus-and-in-the-air)): `dfplayer`, `tmc2209`, `modbus`, `pms5003`, `mhz19`,
`espat` and `hc12`. The board has the one port, so the device gets the console's text too, as on the board. As in run.mjs,
the HC-12 has no SET pin here (transparent mode only), and the Modbus unit says it cannot read the port's format: run.mjs
gives the devices the parity bit and the stop bits, and the unit reads the word length too. With a device on the port the
chip runs one more instruction once interrupts are allowed again (SEI, RETI) before it takes one, as the ATmega328P
does (its datasheet's 6.7) and run.mjs does with `--serial`; a run without `--serial` is timed as before. A program that
opens a DFPlayer Mini (`DfPlayer` on port 0 at 9600 baud), sets its volume and plays the first track, then prints what it
found:

```
> chipsim atmega328p UnoDf.hex --ms 4000 --serial 0=dfplayer@boot
booting UnoDf.hex (7068 bytes of flash), running 4000 ms of simulated time
[     0.109 ms] USART0 baud 9615
[   900.000 ms] UART0 DFPlayer ready, sources 2
[   920.859 ms] UART0 DFPlayer command 6, 20 (answer wanted)
[   956.713 ms] UART0 DFPlayer command 18, 1 (answer wanted)
[   956.713 ms] UART0 DFPlayer plays track 1 (folder MP3) at volume 20
[  1256.713 ms] UART0 DFPlayer track 1 ended
[  1283.134 ms] UART0 DFPlayer command 72, 0
[  1309.697 ms] UART0 DFPlayer a stray byte 64
...
[  1375.301 ms] stopped: the program has finished: the CPU sleeps with interrupts off, so nothing can wake it
```

The stray bytes are the program's own console line, which reaches the player too. run.mjs prints the same lines.

chipsim adds what run.mjs does not have: a board's real bootloader, so that ChipSharp's flasher can be tried against it
([avr-serial](../tools/avr-serial.md#what-has-been-tried)). `--boot <bootloader.hex>` puts the bootloader in the boot
section and starts the chip there; a program given too is what the flash holds already, and the rest of the flash is
erased. With it the chip writes its own flash (SPM), moves its interrupt vectors (IVSEL), holds two received bytes, and
goes on after a watchdog reset and an external one (`--reset`). `--serial-tcp <port>` serves the serial port (the
ATmega32U4's USB port) on 127.0.0.1: a connection resets an ATmega328P, as opening an Uno's port does, and
`--serial-touch` has it touch the ATmega32U4's port at 1200 baud first. While it serves the port, the simulated time
keeps to the PC's. `--serial-record` keeps what came on the port, `--serial-replay` plays it back, and `--flash-file`
writes the flash at the end (`chipsim atmega328p --help`). `tests/scenarios/avr-boot` holds four flashes through
Optiboot, ATmegaBOOT and Caterina, played back from their recorded sessions (its `README.md`).

## The RP2040 and RP2350 in chipsim

chipsim runs the RP2 boards' programs as `tools/rp2040-sim/run.mjs`, `tools/rp2350-sim/run.mjs` and
`tools/rp2040-sim/two-chips.mjs` run them, in .NET, with no Node.js (`src/ChipSharp.Simulators/Rp2040` and `Rp2350`:
rp2040js 1.4.1 and rp2350js, at the commit `tools/rp2350-sim/setup.mjs` pins and with its fixes, ported to C#; `Rp2`:
the three .mjs files and the modules they import; see [The RP2040 and RP2350 simulators in
chipsim](../contributing/chipsim-rp2.md)). Each command takes its .mjs file's options, prints its lines to the same
stream, instruction for instruction, writes the same files and ends with the same exit code: every run of the three
.mjs files the tests made, and every command of the examples and of these pages (`tests/scenarios/rp2040`, `rp2350`
and `two-chips`, 911 runs), prints the same in chipsim, byte for byte. Standard error is the same but for the time of
day that the simulators' logger puts in front of its lines.

| Command | What it runs | Node.js's |
|---|---|---|
| `chipsim rp2040 Name.uf2 --ms 2000` | A Raspberry Pi Pico's RP2040, with every option of its run.mjs: the devices on the buses, the pins and the serial ports, PIO and DMA, the USB host and its classes, `--profile` | `node tools/rp2040-sim/run.mjs Name.uf2 --ms 2000` |
| `chipsim rp2350 Name.uf2 --ms 2000` | An RP2350 board's chip (the RP2350-Zero's; the Pico Plus 2's with `--psram`), booted by Raspberry Pi's boot ROM (below), with every option of its run.mjs | `node tools/rp2350-sim/run.mjs Name.uf2 --ms 2000` |
| `chipsim two-chips Controller.uf2 Device.hex --i2c 0=0 --ms 200` | Two programs at once, wired together ([Two boards in the simulator](#two-boards-in-the-simulator)) | `node tools/rp2040-sim/two-chips.mjs ...` |

The comment at the top of each .mjs file says what each option does, and this page what the devices print. The messages
are the .mjs files' too, and begin as theirs do, with `run.mjs:` or `two-chips.mjs:`. `chipsim two-chips --help` prints
the usage; `chipsim rp2040` and `chipsim rp2350` have no `--help`, as run.mjs has none: an option they do not know, or
no image, prints the usage (exit code 2). `examples/pico-blink`, built for the Pico, in its output folder:

```
> chipsim rp2040 PicoBlink.uf2 --ms 3000
booting PicoBlink.uf2 (5 UF2 blocks), running 3000 ms of simulated time
[     0.020 ms] GPIO25 input pull-down
[     0.021 ms] GPIO25 low
[     0.021 ms] GPIO25 high
[   500.022 ms] GPIO25 low
[  1000.021 ms] GPIO25 high
[  1500.022 ms] GPIO25 low
[  2000.023 ms] GPIO25 high
[  2500.024 ms] GPIO25 low
[  3000.000 ms] stopped: 3000 ms of simulated time have passed
```

run.mjs prints the same lines for the same image and options; on the RP2350 the second line says where the boot ROM
entered the image (`booted: ...`), as there.

**The RP2350's boot ROM.** `chipsim rp2350`, and `chipsim two-chips` with an RP2350's image, starts the chip through
Raspberry Pi's own boot ROM, as rp2350js does: `bootrom-combined.bin` of the release A2 of
[pico-bootrom-rp2350](https://github.com/raspberrypi/pico-bootrom-rp2350) (32 KB; BSD-3-Clause, but for two files its
licence names). rp2350js carries a copy; ChipSharp does not, so chipsim reads it from a file: the one the environment
variable `CHIPSHARP_RP2350_BOOTROM` names (or `bootrom-combined.bin` in the folder it names), else setup's
`rp2350-bootrom` ([Setting up the tools](../tools/setup-tools.md)), which `chipsharp setup -t rp2350-zero
--with-emulators` fetches for the RP2350 boards, pinned by its SHA-256 and confirmed against the release's download on
2026-12-22. chipsim checks the file by its SHA-256, which is that of rp2350js's copy, so that it runs the bytes rp2350js
runs. Without the file, or with another, the run stops before it starts and says where it looked and what to set
(`src/ChipSharp.Simulators/Rp2/Rp2350BootRom.cs`).

**Exit codes**, as the .mjs files give them:

| Code | `chipsim rp2040`, `chipsim rp2350` | `chipsim two-chips` |
|---|---|---|
| 0 | The program ran: to its end, or for the whole time | It ran for its time |
| 1 | The image is not valid; on the RP2350 also when the boot ROM does not start it | An image is not valid, or the RP2350's boot ROM file is missing or wrong; or an error that stops two-chips.mjs in Node.js (a pin a chip has not, a folder as an image): chipsim prints its type and message |
| 2 | Wrong arguments; on the RP2350 also when the boot ROM file is missing or wrong | Wrong arguments |
| 3 | The program went wrong: a breakpoint (the runtime's stop on a division by zero or a failure), a core stuck in an exception handler (a HardFault), something the simulator stops on (an unaligned access), the boot ROM's flash functions misused, or what the USB host found wrong | A program went wrong: a breakpoint, or an access the simulator stops on |

chipsim keeps rp2040js's and rp2350js's ways where they differ from the chips (the overflow flag of the M0+'s `SBCS`,
the UARTs that send at once, ...), so that a program prints what it prints in Node.js; [the contract's
list](../contributing/chipsim-rp2.md#where-rp2040js-and-rp2350js-differ-from-the-silicon-kept-for-now) has each, and the
few places where the two still differ: where Node.js itself fails (an error it stops on, a loop it never leaves) or a
message is V8's own. As a command, chipsim takes about 30 % longer than Node.js over a short run, as most are, because
.NET compiles the simulator's code as the run starts; a run of a second or more is 1.3 to 1.7 times faster. In one
process, as the tests run it, the 909 recorded runs take 193 s, where Node.js takes 465 s ([Speed against
Node](../contributing/chipsim-rp2.md#speed-against-node)).

The Node.js simulators stay: they are the reference, and a new scenario is recorded from them before chipsim is
compared with it (each scenario folder's `README.md` says how).
