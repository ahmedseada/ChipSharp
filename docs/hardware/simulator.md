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

A program whose console is the chip's own USB port (the boards `pico-usb` and `rp2350-zero-usb`) meets a USB host on
the USB controller, in both the Pico's and the RP2350's simulator (`tools/rp2040-sim/usb-host.mjs`), with the ATmega32U4
simulator's options: it enumerates the device, opens its CDC serial port (115200 baud, DTR on) and prints each line the
console writes as `USB: ...`; `--usb-send "on\r@400ms"` types into it, `--usb-open 300` opens the port then instead,
`--usb-port 1200:off@500ms` sets the line coding and DTR, `--usb-touch 600` does the 1200-baud touch (the run stops at
the reboot into BOOTSEL), `--usb-file` keeps the console's bytes and `--no-usb-host` leaves the port alone.
