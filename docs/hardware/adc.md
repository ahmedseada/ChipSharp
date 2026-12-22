# Analog inputs (ADC)

```csharp
Adc.Input(26);                      // GPIO 26, the Pico's ADC0
var reading = Adc.Read(26);         // 0 (0 V) to 4095 (3.3 V)
var volts = Adc.Volts(26);          // reading * 3.3 / 4096
var celsius = Adc.Temperature();    // the chip's own sensor: 27 - (volts - 0.706) / 0.001721
```

The Pico's analog inputs are GPIO 26, 27 and 28, and 29, which measures a third of VSYS. A reading takes 2
microseconds, with interrupts off; the temperature sensor needs no `Input` and is not calibrated (a few degrees off).
The CH32V003's are A0-A7 (PA2, PA1, PC4, PD2, PD3, PD5, PD6, PD4), 10 bits against VDD (3.3 V), and it has no
temperature sensor: `chipsharp check` refuses `Adc.Temperature` there (see [CH32V003](../targets/ch32v003.md)).
The ESP32's are ADC1's GPIO 32-39 and ADC2's 0, 2, 4, 12-15 and 25-27, 12 bits at 12 dB (about 3.3 V), and it has no
documented temperature sensor: `chipsharp check` refuses `Adc.Temperature` there too (see [The ESP32's
peripherals](../targets/esp32.md#the-esp32s-peripherals)). Its first `Adc.Read` takes the DACs' power from ADC1's
controller (as ESP-IDF does), so an ADC1 reading never makes GPIO 25 or 26 put out a voltage, with or without `Dac`,
and `Dac` and `Adc` can start in any order. The ESP32-S3's are ADC1's GPIO 1-10 and ADC2's 11-20 (the DevKitC-1 leaves 1-18),
12 bits at 12 dB (3.1 V is 4095), and `Adc.Temperature` reads its sensor (see [The ESP32-S3's
peripherals](../targets/esp32s3.md#the-esp32-s3s-peripherals)). A program that uses `Wifi` on either chip, built with
ESP-IDF, reads ADC1 alone (the ESP32's GPIO 32-39, the S3's GPIO 1-10, and the S3's temperature sensor), as the
freestanding build reads it: ADC2 is the Wi-Fi radio's while Wi-Fi is on, so `chipsharp check` refuses a constant pin of
ADC2 there and the runtime stops at any other ([ESP-IDF builds](../targets/esp-idf.md#pwm-the-adc-and-the-dac-in-a-wi-fi-program)).
The Uno's are A0 to A5 (pins 14 to 19), read in its 10 bits: `Adc.Read(14)` is 0 to 1023 (5 V), `Adc.Volts` reading *
5 / 1024, so the volts are the same on both chips and the readings each chip's own (see [Arduino Uno](../targets/uno.md#the-chips-timers-clock-and-buses)).
The Nano's are A0 to A7 (pins 14 to 21), read as the Uno's: A6 and A7, which its TQFP has and the Uno's DIP has not,
are analog inputs and nothing else (see [Arduino Nano](../targets/nano.md), and `examples/nano-analog`).
