# I2C sensors

Seven sensors in `ChipSharp.Components`, each a struct: make one with its bus (and its address, where the part has a
choice), `Open` it once, then each `Read` measures (or takes the latest measurement) and keeps the results, which its
properties give as integers in fixed point (hundredths of a degree, pascals, millivolts) and as `double`s worked out
only when read, so a program that reads only the integers needs no floating point. The bus is the program's:
`I2c.Open` it first.

```csharp
I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
var weather = new Bme280(bus: 1);                    // at its usual address; nothing is sent yet
if (weather.Open() && weather.Read())                // false when nothing answers: nothing stops the program
{
    Console.WriteLine($"{weather.CelsiusHundredths} {weather.Pascals}");   // 2508 100656
}
```

What they share: no heap, so several at once, on a chip without a heap too (two MPU-6050s, one with AD0 low and one with
it high, four ADS1115s); keep each in a local or a static field that is not `readonly` (`Open` and `Read` change it, and
a copy of a `readonly` field forgets what they read). `Open` and `Read` say `false` (an ADS1115's reading is
`int.MinValue`) before `Open`, when nothing answers, when a CRC is wrong or a measurement was skipped, and a failed
`Read` leaves the results as they were; no wait is without a bound. The waits are the datasheets' (an AHT20's
measurement 80 ms, a BME280's about 10 ms), so an interrupt handler cannot call the parts that wait. Each part's logic
(its commands, CRCs and decoding, the datasheets' formulas, the setup arithmetic) is public static methods that run on
.NET too (`Bme280.CompensatePressure`, `Crc8.Sensirion`, `Ina219.Calibration`, ...).

**How far they are proven:** their logic on .NET (`tests/ChipSharp.Tests/Components/SensorLogicTests.cs`), against
the datasheets' worked examples (the BMP280's 25.08 °C and 100656 Pa, the SHT3x's CRC, the BH1750's 28067 lx) and their
floating-point formulas, with the edges; built for each chip below (`SensorLibraryTests`, held to the sizes in the
table); and run end to end in the simulators on the models they have. `Bme280` reads the simulated BMP280 (the
datasheet's worked example: 25.08 °C and 100656 Pa by the 32-bit formulas, the same numbers on every chip) on the Pico,
the Uno, the ESP32-C5 and the ESP32, and `Mpu6050` the simulated MPU-6050 in two or three ranges on the Pico, the Uno
and the ESP32-C5, each with its bus log, transfer by transfer; the INA219's and the ADS1115's transfers run on the
simulated Pico against the BMP280 model as a plain register device (their 16-bit words as the datasheets have them; the
numbers read back are not a real one's); and every part says false at once on an empty bus and against a device that
holds the clock low. No simulator has an AHT20, an SHT31 or a BH1750 (nor a BME280's humidity): those have run only on
.NET and in builds, and a board will be their first real run. The parts are 3.3 V chips: on the Uno use a module with a
regulator and a level shifter; on the 3.3 V boards, a module whose pull-ups go to 5 V needs them to 3.3 V instead.

| Part | What it measures | Address |
|---|---|---|
| `Bme280` | Temperature and pressure (BMP280), and humidity (BME280) | 118, 119 (`Bme280Address.SdoLow`, `SdoHigh`) |
| `Mpu6050` | Acceleration, rotation and its own temperature | 104, 105 (`Mpu6050Address.Ad0Low`, `Ad0High`) |
| `Aht20` | Temperature and humidity | 56 (`Aht20.Address`, its only one) |
| `Sht31` | Temperature and humidity (SHT30, SHT35 too) | 68, 69 (`Sht31Address.AddrLow`, `AddrHigh`) |
| `Bh1750` | Light, in lux | 35, 92 (`Bh1750Address.AddrLow`, `AddrHigh`) |
| `Ina219` | A load's current and power, and its bus voltage | 64 to 79 (`Ina219Pin` for each of A0 and A1) |
| `Ads1115` | Four analog inputs, 16 bits (an ADS1015 too) | 72 to 75 (`Ads1115Address`) |

Each part with a choice of address takes it by name too, as its pins choose it: `new Bme280(bus, Bme280Address.SdoHigh)`,
`new Ina219(bus, a0: Ina219Pin.Vs, a1: Ina219Pin.Gnd)` (the names below, and [Names, not numbers](../hardware/names.md#i2c-parts-by-name));
left out, the address is the modules' usual one.

What each adds to a program's flash, in bytes (IRAM on the ESP32 and the ESP32-S3, SRAM on the ESP32-C5), over the same
program's own calls of `I2c` and `Timing` with no part, for a program that opens it, reads once and uses every integer
it gives:

| Part | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| `Bme280` | 1248 | 3762 | 1632 | 1440 | 1696 | 1696 | not a goal |
| `Mpu6050` | 268 | 1234 | 484 | 364 | 356 | 356 | not a goal |
| `Aht20` | 496 | 1192 | 616 | 588 | 660 | 660 | not a goal |
| `Sht31` | 440 | 1062 | 532 | 508 | 572 | 572 | not a goal |
| `Bh1750` | 40 | 122 | 48 | 52 | 48 | 48 | 498 |
| `Ina219` | 288 | 834 | 400 | 352 | 456 | 456 | not a goal |
| `Ads1115` | 368 | 482 | 384 | 384 | 464 | 464 | not a goal |

None of them has RAM of its own: the structs live where the program keeps them (on the stack in these programs), and
only on the ESP32 does the CRC's 16-byte table of the AHT20 and the SHT31 sit in DRAM. The integers need no floating
point; reading the BME280's doubles (`Celsius`, `Hectopascals`, `Humidity`) adds the floating-point library: the part
and its doubles take 4472 bytes on the Pico, 16734 on the Uno, 6732 on the CH32V003, 6524 on the ESP32-C5 and about
6650 on the ESP32 and the ESP32-S3.

## BMP280 and BME280 (pressure, temperature, humidity)

Bosch's BMP280 (temperature and pressure) and BME280 (and humidity), at 118 (SDO to GND, the purple GY-BMP280
modules) or 119 (SDO high, Adafruit's): `Open` tells them apart by the chip id (88, 96: many boards sold as a
"BME280" carry a BMP280), resets the chip and reads its trimming; each `Read` is one forced measurement (x1
oversampling, about 9 ms, 12 ms on a BME280) read in one transfer and worked out by the datasheets' 32-bit integer code
on every chip: no 64-bit arithmetic, and C#'s 32-bit integers give the same numbers on an Uno as on a Pico.

```csharp
new Bme280(bus, address = Bme280.Address); Open(); Read(); HasHumidity;
new Bme280(bus, Bme280Address.SdoHigh)   (SdoLow, SdoHigh: the SDO pin's level)
CelsiusHundredths (2508), Pascals (100656), HumidityHundredths (5499); Celsius, Hectopascals, Humidity (NaN on a BMP280)
```

## MPU-6050 (acceleration, rotation)

InvenSense's MPU-6050 (the GY-521 modules), at 104 (AD0 low) or 105 (AD0 high: beside a DS1307, at 104 too): `Open`
reads WHO_AM_I (any answer will do: a real one answers 104, clones 112, 113, 115 or 152, and `Id` keeps it), wakes the
chip on its gyroscope's PLL and sets both ranges in one transfer; each `Read` takes the 14 bytes of one sample in one.

```csharp
new Mpu6050(bus, address = Mpu6050.Address); Open(accelG = 2, gyroDegrees = 250); Read(); Id; AccelRange; GyroRange;
new Mpu6050(bus, Mpu6050Address.Ad0High)   (Ad0Low, Ad0High: the AD0 pin's level)
AccelX..Z, GyroX..Z, Temperature (raw); MilliG(raw), MilliDegreesPerSecond(raw), CelsiusHundredths; G(raw), DegreesPerSecond(raw), Celsius
```

## AHT20 (temperature, humidity)

Aosong's AHT20, at 56, which it cannot change (also on the "AHT20 + BMP280" boards, whose BMP280 is at 119): `Open`
waits its 40 ms after power-up and initializes it when its status says it is not calibrated; each `Read` sends
0xAC 0x33 0x00, waits 80 ms and reads the seven bytes (again while it is busy, up to five times), their CRC checked.

```csharp
new Aht20(bus); Open(); Read();
CelsiusHundredths, HumidityHundredths; Celsius, Humidity
```

## SHT31 (temperature, humidity)

Sensirion's SHT31 (an SHT30 or SHT35 too), at 68 (ADDR low) or 69: `Open` resets it and reads its status, its CRC
checked; each `Read` is one measurement of high repeatability without clock stretching (0x24 0x00, 15 ms), six bytes,
a CRC for each pair; `Heater` turns its heater on or off.

```csharp
new Sht31(bus, address = Sht31.Address); Open(); Read(); Heater(on);
new Sht31(bus, Sht31Address.AddrHigh)   (AddrLow, AddrHigh: the ADDR pin's level)
CelsiusHundredths, HumidityHundredths; Celsius, Humidity
```

## BH1750 (light)

ROHM's BH1750 (the GY-302 modules), at 35 (ADDR low or not wired) or 92: `Open` powers it on and starts it
measuring continuously at 1 lx, and waits the 180 ms of its first measurement; each `Read` takes the latest, in one
transfer and with no wait.

```csharp
new Bh1750(bus, address = Bh1750.Address); Open(); Read();
new Bh1750(bus, Bh1750Address.AddrHigh)   (AddrLow, AddrHigh: the ADDR pin's level)
Lux (the count / 1.2, rounded: 33680 is 28067 lx, the datasheet's example), Count
```

## INA219 (current, power)

TI's INA219, at 64 (A0 and A1 to GND; up to 79; 64 is a PCA9685's address too), with a shunt resistor in the
load's supply (100 mΩ on the common modules): `Open` writes the configuration (a 32 V bus, the smallest shunt range that
holds the largest current, 12-bit conversions, continuous: 0x399F for 100 mΩ and 3.2 A) and the calibration (4096 for
steps of 100 µA, as Adafruit's 32 V / 2 A setting); each `Read` writes the calibration again (a reset clears it) and
reads the bus and shunt voltages, the current and the power.

```csharp
new Ina219(bus, address = Ina219.Address, shuntMilliohms = 100, maxMilliamps = 3200); Open(); Read();
new Ina219(bus, a0: Ina219Pin.Vs, a1: Ina219Pin.Gnd, shuntMilliohms = 100, maxMilliamps = 3200)   (each pin to Gnd, Vs, Sda or Scl)
BusMillivolts, ShuntMicrovolts, Milliamps, Milliwatts; Volts, Amps, Watts
```

## ADS1115 (analog inputs over I2C)

TI's ADS1115 (16 bits, four inputs; an ADS1015 reads the same numbers, in steps of 16), at 72 (ADDR to GND), 73
(VDD), 74 (SDA) or 75 (SCL): each reading is one single-shot conversion at 128 samples a second (about 10 ms), in
the range the constructor chose (±6.144, 4.096, 2.048, 1.024, 0.512 or 0.256 V; an input must still stay between GND
and VDD).

```csharp
new Ads1115(bus, address = Ads1115.Address, range = 4096); Open(); Range;
new Ads1115(bus, Ads1115Address.Vdd, range = 4096)   (Gnd, Vdd, Sda, Scl: what ADDR is wired to)
Read(channel) (8000 for 1 V at ±4.096 V), ReadDifferential(positive, negative), Millivolts(channel); Volts(channel)
Read(channel, samplesPerSecond), ReadDifferential(positive, negative, samplesPerSecond), Millivolts(channel, samplesPerSecond)
Ads1115.DataRate(samplesPerSecond), Ads1115.ConversionMicroseconds(samplesPerSecond)
```

Another data rate is a reading's own: the readings with `samplesPerSecond` take one of the chip's 8, 16, 32, 64, 128, 250,
475 and 860 samples a second (another number: the slowest of them that is as fast, 8 below and 860 above;
`Ads1115.DataRate(100)` is 128) and wait that conversion and a tenth more (the chip's data rate is within ±10 %) before
they ask whether it is done:

- `adc.Read(0, 860)` waits 1.28 ms, `adc.Read(0, 8)` 137.5 ms; the readings without it stay at 128 a second (9 ms).
- A faster rate reads sooner and with more noise; a slower one filters more of it (the datasheet's noise tables).
- The rate is not kept in the struct: it stays 4 bytes, and a program that reads at 128 a second is built byte for byte
  as before.
- Proven on .NET (each rate's configuration word and wait) and on the simulated Pico (the words on the bus, and the wait
  between the configuration and the first look at OS for 860, 250 and 8 a second).

## AS5600 (magnetic angle)

ams's AS5600 (the "AS5600 encoder" modules), at 54 (`As5600.Address`), its only address: the angle of a diametrically
magnetized magnet turning above the chip, 4096 steps a turn, with no contact. `Open` waits the 10 ms of its power-up and
asks for it; each read is one transfer of a register pair, with no wait. `SetZeroPosition` and `SetMaxPosition` write
ZPOS and MPOS, keeping the register's upper four bits as the datasheet asks, then wait 1 ms; they last until the power
goes. Nothing writes the BURN register (0xFF): the permanent programming, which a chip takes three times at most, is
left out on purpose.

```csharp
var knob = new As5600(bus: 0); knob.Open();
RawAngle(), Angle() (from ZeroPosition on), Magnitude()        // 0 to 4095; -1 when it does not answer
Magnet() (Good, Missing, TooWeak, TooStrong, Unknown), Status() (MD bit 5, ML bit 4, MH bit 3: `Bits.IsSet(status, 5)`)
SetZeroPosition(knob.RawAngle()), SetMaxPosition(position), ZeroPosition(), MaxPosition()
As5600.ToCentidegrees(1024) (9000: 90.00 degrees), As5600.FromRegisters(high, low), As5600.ToMagnet(status)
```

Wiring: VCC to 3.3 V or 5 V (4.5 to 5.5 V in 5 V mode, 3.0 to 3.6 V in 3.3 V mode), GND, SDA, SCL (up to 1 MHz); DIR to
GND for an angle that grows clockwise, to VCC for counterclockwise. A readonly struct of 2 bytes, no heap; chips: every
board with I2C. Proven on .NET (the 12-bit decoding, the magnet from every STATUS byte, the hundredths of a degree for
every count, no method loading 0xFF); `chipsharp check` passes it with no heap for the Uno; and end to end on the
simulated Pico and Uno against the simulators' AS5600 model (`--i2c 0:54=as5600@1024`, or `@none`, `@weak`,
`@strong`). A board will be its first real run.
