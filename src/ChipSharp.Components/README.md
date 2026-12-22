# ChipSharp.Components

Drivers in plain C# for the parts a [ChipSharp](https://github.com/ahmedseada/ChipSharp) program connects to a chip:
LCDs and other displays, sensors, clocks, flash memory and SD cards, motors, WS2812 LEDs and more. ChipSharp compiles
C# ahead of time into native code for microcontrollers (Arduino, Raspberry Pi Pico, ESP32, STM32 and more); the
[`chipsharp` tool](https://www.nuget.org/packages/ChipSharp) compiles what a program calls of these drivers together
with the program, and nothing of those it does not use. The drivers are written over
[ChipSharp.Hardware](https://www.nuget.org/packages/ChipSharp.Hardware), which this package brings with it. Most are
structs that make nothing on a heap, so they run on the smallest chips too.

**Status: early.** Only the Arduino Uno has run every example on a real board, and the Arduino Nano most of its
own; every other board has so far run in simulators and emulators only. Most drivers are checked against their
datasheets and in the simulators; each driver's page says how far it has been tried
([status by chip](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/index.md#status-by-chip)).

## Install and use

```powershell
dotnet tool install -g ChipSharp        # the chipsharp command
dotnet new console -n Counter
cd Counter
dotnet add package ChipSharp.Components
```

The project file then has (ChipSharp.Hardware comes with it):

```xml
<PackageReference Include="ChipSharp.Components" Version="0.2.0" />
```

```powershell
dotnet build -c Release
chipsharp build bin\Release\net10.0\Counter.dll -t uno               # chipsharp-output\uno\Counter.hex
chipsharp flash bin\Release\net10.0\Counter.dll -t uno --port COM5   # builds, then flashes it
```

`chipsharp build` runs LLVM's clang (and, for an AVR board such as the Uno, the clang inside Zig; for the Xtensa
boards, Espressif's LLVM); `chipsharp flash` runs the board's flasher (avrdude, esptool, probe-rs, ...). The
[`ChipSharp` tool's page](https://www.nuget.org/packages/ChipSharp) says what each board needs, and
[the README's quick start](https://github.com/ahmedseada/ChipSharp#quick-start) how to set them up.

## The parts

| Kind | Parts | Pages |
|---|---|---|
| Displays | Character LCDs (HD44780, on an I2C backpack or straight on six pins), 7-segment displays (one digit, or 2 to 8 lit one at a time), bare 8x8 LED matrices, SSD1306, SH1106 and SSD1309 OLEDs, the SSD1327 greyscale OLED, MAX7219, TM1637, TM1638 LED and key boards, HT16K33 matrix and 7-segment backpacks, ST7735, ST7789 and ILI9341 TFTs (by 4 or 3 wires), WS2812B and SK6812 LEDs, APA102 and SK9822 LEDs | [LCD](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/lcd.md), [7-segment](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/seven-segment.md), [displays](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/displays.md) |
| More I2C sensors | QMC5883L and HMC5883L compasses, ADXL345, SHT4x, BMP180, MCP9808, LM75, VL53L0X, TCS34725, APDS-9960, MAX30102 (not a medical device), INA226, MAX17048; the PCF8563 clock, MPR121 touch controller, PCF8575 expander and MCP4725 DAC | [I2C sensors](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/i2c-sensors.md#more-sensors-by-what-they-measure), [I2C and SPI parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/i2c-spi-parts.md), [clocks](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/ds1307.md#pcf8563) |
| Air, light, motion and NFC | SCD4x and MH-Z19 (CO2), PMS5003 (dust), SGP30 and ENS160 (air quality): hobby sensors, not safety alarms; MLX90614 (not a medical thermometer), VEML7700, LTR-390UV; MPU-9250, BNO055; the PN532 NFC reader and NDEF messages | [I2C sensors](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/i2c-sensors.md#air-light-and-motion), [serial parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/serial-bus-parts.md#air-sensors-on-a-serial-port), [radio parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/radio-parts.md#nfc-reader-pn532) |
| Sensors | BMP280 and BME280, MPU-6050, AHT20, SHT31, BH1750, INA219, ADS1115, AS5600, HC-SR04, DHT22 and DHT11, DS18B20, HX711 | [I2C sensors](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/i2c-sensors.md), [timing-protocol parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/timing-protocol-parts.md) |
| Multiplexers | Select-pin analog muxes: 2 to 16 channels on one pin (74HC4051, CD74HC4067, CD4051B, CD4067B, 4052, 4053); I2C muxes: one bus fanned out to 2, 4 or 8, for chips at the same address (TCA9548A, PCA9548A, PCA9546A, PCA9545A, PCA9544A, PCA9542A, PCA9547) | [Multiplexers](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/multiplexers.md) |
| Clocks, memory, buses | DS1307, DS1302 and DS3231, AT24C, W25Q flash, SD cards (on an SPI bus, or on the chip's own SD bus) with FAT (and exFAT, to read), the chip's own flash as settings (`Settings`) or a FAT volume (`StorageBlocks`), the board's external flash the same way (`ExternalFlashArea`), files on FRAM and EEPROM, 23K256 and 23LC1024 SRAM, APS6404L PSRAM, MB85RS and MB85RC FRAM, 25LC EEPROM, 74HC595 and 74HC165, MCP3008, MCP4822, PCF8574, MCP23017, PCA9685 | [DS1307](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/ds1307.md), [I2C and SPI parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/i2c-spi-parts.md), [SD card, W25Q and FAT](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/sd-card-fat.md), [external memory](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/external-memory.md), [Settings and StorageBlocks](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/storage.md#settings-and-storageblocks) |
| USB | Any block device (an SD card, the chip's flash, FRAM, RAM) as a USB drive on the PC (`UsbDrive`), on the boards whose console is the chip's own USB port | [USB devices](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/usb-devices.md#a-usb-drive) |
| SPI sensors and screens | MAX6675 and MAX31855 thermocouple converters, the XPT2046 touch controller of TFT modules, the Nokia 5110's PCD8544 LCD, SSD1680 e-paper, the round GC9A01 TFT, ILI9488 and ST7796 TFTs of 320x480 | [I2C and SPI parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/i2c-spi-parts.md), [displays](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/displays.md) |
| Input and motion | A debounced button, a rotary encoder, a keypad, NEC infrared remotes, relays, a buzzer, servos, DC motors (L298N, TB6612FNG, DRV8833, "L298N mini") and stepper motors, step/direction drivers, GPS receivers | [Pin, PWM and serial parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/pin-pwm-serial-parts.md) |
| Camera | The OV2640 of the ESP32-CAM: JPEG pictures of up to 400 x 296 | [Camera](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/camera.md) |
| Lighting and vehicle buses | DMX512, sending and receiving, through an RS485 transceiver; LIN, the commander and a responder, through a LIN transceiver | [DMX512 and LIN](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/dmx-lin.md) |
| Radio | The RC522 RFID reader, the nRF24L01+ radio, HC-12 433 MHz serial radios, ESP-AT Wi-Fi modems | [Radio parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/radio-parts.md) |
| Serial and bus parts | DFPlayer Mini MP3 players, TMC2209 stepper drivers' settings, CAN over SPI (MCP2515), LoRa radios (SX1276, RFM95W, SX1262), RS485 with Modbus RTU | [Serial and bus parts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/serial-bus-parts.md) |
| Ethernet | A wired network for any chip with SPI: the W5500, with TCP, UDP, DHCP and DNS | [Ethernet](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/ethernet.md) |
| Network | HTTP/1.1, MQTT 3.1.1 and SNTP clients, over the target's own network or any part behind `INetwork` | [HTTP, MQTT and SNTP](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/network-protocols.md) |
| Bluetooth | HM-10 and its clones (BLE), HC-05 and HC-06 (classic), as serial links to a phone | [Bluetooth modules](https://github.com/ahmedseada/ChipSharp/blob/main/docs/components/bluetooth-modules.md) |

## Two kinds of chips

**Tier 1, chips without a heap** (the Uno, the Nano, the Pro Micro, the ATtiny85, the CH32V003, ...): the parts are
structs, so they need no heap. This one, for the Uno (`-t uno`), counts the presses of a `Button` on a
`SevenSegment` display:

```csharp
// Tier 1, a chip without a heap: an Arduino Uno. ChipSharp.Components' Button (debounced) on D2 counts presses on a
// common-cathode 7-segment display (segments a to g on D3 to D9), 0 to 9 and round again. Both parts are structs:
// nothing is made on a heap.
using ChipSharp.Components;
using ChipSharp.Hardware;

var button = new Button(pin: 2);                                // to GND, the pin's own pull-up on
var digit = new SevenSegment(a: 3, b: 4, c: 5, d: 6, e: 7, f: 8, g: 9);
var count = 0;
digit.Show(count);
while (true)
{
    button.Update();
    if (button.Pressed)                                         // once a press, however much the contacts bounce
    {
        count = (count + 1) % 10;
        digit.Show(count);
    }
}
```

**Tier 2, chips with a heap and the garbage collector** (the Pico, the RP2350, the ESP32s, the STM32s, the
nRF52840, ...): the whole language, with classes, records, strings, `List<T>` and `try`/`catch`. This one, for the Pico
(`-t pico`), logs a `Bme280`'s readings:

```csharp
// Tier 2, a chip with a heap and the garbage collector: a Raspberry Pi Pico. A BMP280 (or BME280) on I2C0 (SDA
// GPIO 4, SCL GPIO 5, address 0x76) read every 2 s by ChipSharp.Components' Bme280; a class keeps the last minute of
// readings in a List and prints each with the minute's lowest and highest temperature. A sensor that stops answering
// throws; the loop catches it, says so and opens the sensor again.
using ChipSharp.Components;
using ChipSharp.Hardware;

I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
var sensor = new Bme280(bus: 0);
var log = new AirLog(capacity: 30);
var open = sensor.Open();
while (true)
{
    try
    {
        if (!open || !sensor.Read())
        {
            throw new SensorException("the BMP280 does not answer");
        }

        log.Add(new Reading(sensor.CelsiusHundredths, sensor.Pascals));
        Console.WriteLine(log.Report());
    }
    catch (SensorException e)
    {
        Console.WriteLine($"{e.Message}: trying again");
        open = sensor.Open();
    }

    Timing.DelayMilliseconds(2000);
}

// One reading: 2512 is 25.12 °C, 101325 pascals 1013.25 hPa.
record Reading(int CelsiusHundredths, int Pascals)
{
    public override string ToString() => $"{Hundredths(CelsiusHundredths)} C, {Hundredths(Pascals)} hPa";

    public static string Hundredths(int value) => $"{value / 100}.{Math.Abs(value % 100):D2}";
}

sealed class AirLog
{
    readonly List<Reading> _readings = new();
    readonly int _capacity;

    public AirLog(int capacity) => _capacity = capacity;

    public void Add(Reading reading)
    {
        if (_readings.Count == _capacity)
        {
            _readings.RemoveAt(0);
        }

        _readings.Add(reading);
    }

    public string Report()
    {
        var low = int.MaxValue;
        var high = int.MinValue;
        foreach (var reading in _readings)
        {
            low = Math.Min(low, reading.CelsiusHundredths);
            high = Math.Max(high, reading.CelsiusHundredths);
        }

        return $"{_readings[^1]}   last {_readings.Count}: {Reading.Hundredths(low)} to {Reading.Hundredths(high)} C";
    }
}

sealed class SensorException(string message) : Exception(message);
```

Both were built with the `chipsharp` tool from projects that reference this package. What compiles where, in full:
[what C# compiles today](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/what-compiles.md).

## More

- [The README](https://github.com/ahmedseada/ChipSharp#readme): the boards, the quick start, how it works
- [The documentation](https://github.com/ahmedseada/ChipSharp/blob/main/docs/index.md) and
  [the examples](https://github.com/ahmedseada/ChipSharp/tree/main/examples)
- [Changes](https://github.com/ahmedseada/ChipSharp/blob/main/CHANGELOG.md)

Copyright 2026 Ahmed Seada, under the [Apache License 2.0](https://github.com/ahmedseada/ChipSharp/blob/main/LICENSE).
Where a driver follows another's code (a library's algorithm, a datasheet's example), its source says so;
`THIRD-PARTY-NOTICES.txt` in this package has the licenses of the code ChipSharp ships that others wrote.
