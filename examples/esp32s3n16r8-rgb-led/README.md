# esp32s3n16r8-rgb-led

The ESP32-S3 N16R8 board's own LED cycles colours: red, yellow, green, cyan, blue and magenta, half a second each, at
an eighth of its brightness. The LED is the board's WS2812 RGB LED on GPIO 48, which takes its colour as 24 timed
pulses that a plain pin cannot make: `Ws2812Pin` (ChipSharp.Components) makes them with one of the ESP32-S3's RMT TX
channels (`Bitstream` in ChipSharp.Hardware), at the WS2812B-V5's times (300 and 625 ns of a 1250 ns bit: 12, 25 and 50
ticks of the RMT's 40 MHz).

**Not yet tried on a real board**: it has run in chipsim only (below), not on an ESP32-S3 N16R8 yet.

## Wiring

None: the LED is on the board. The USB-C N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin) have it on GPIO 48, the
ESP32-S3-DevKitC-1 v1.0's pin; on some of them it lights only once the two pads marked RGB are bridged with solder.
Espressif's own DevKitC-1 v1.1 moved it to GPIO 38: there, change `LedPin` to 38 and build with `-t esp32s3-devkitc`.
If red and green come out the other way round (yellow and cyan look right, red shows green), the board's LED takes its
colours as red, green, blue: give `Ws2812Order.Rgb` as the third argument of `new Ws2812Pin(...)`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3N16r8RgbLed.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3N16r8RgbLed.dll -t esp32s3-n16r8
```

`build` writes two ESP images: `Esp32s3N16r8RgbLed.rom.bin`, which `flash` writes at `0x0` (the chip's ROM loads it, no
bootloader), and `Esp32s3N16r8RgbLed.bin`, the ESP-IDF app (flash it at `0x10000` behind an ESP-IDF bootloader). It
takes 6.7 KB of code and 8.3 KB of SRAM1, the code's bytes included; the program makes no objects, so the PSRAM is not
brought up. `flash` goes through either USB-C port: the one marked **USB** (the chip's own USB Serial/JTAG) first, else
the one marked **COM** (the CH343P bridge). [The ESP32-S3's page](../../docs/targets/esp32s3.md) has the rest, and
[Bit streams](../../docs/hardware/bitstream.md) how the RMT makes the pulses.

## In the simulator

chipsim runs it with its RMT driving GPIO 48; the simulator's WS2812 (`--pin GPIO48=ws2812`) decodes the pin's pulses back
into the LED's colour (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp32s3 chipsharp-output\esp32s3-n16r8\Esp32s3N16r8RgbLed.rom.bin --ms 3200 --pin GPIO48=ws2812
```

```
[     0.379 ms] WS2812 GPIO48 bits: 0 is 313/938 ns, 1 is 625/625 ns
[     0.379 ms] WS2812 GPIO48 200000
[   500.751 ms] WS2812 GPIO48 202000
[  1001.121 ms] WS2812 GPIO48 002000
...
```

Each bit within the WS2812B-V5's times and the SK6812's (the device says so when one is not). chipsim's time goes in
steps of 62.5 ns, so the RMT's 300 ns high shows as 313. `Esp32s3Ws2812Tests` checks it.
