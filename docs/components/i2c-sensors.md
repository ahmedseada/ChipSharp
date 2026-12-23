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
it gives (this table and the two below are measured with the programs in
[tools/size-tables](../../tools/size-tables/measure.cs)):

| Part | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| `Bme280` | 1296 | 4076 | 1632 | 1588 | 1816 | 1816 | not a goal |
| `Mpu6050` | 268 | 1234 | 484 | 364 | 356 | 356 | not a goal |
| `Aht20` | 496 | 1192 | 612 | 588 | 660 | 660 | not a goal |
| `Sht31` | 440 | 1062 | 528 | 508 | 572 | 572 | not a goal |
| `Bh1750` | 40 | 122 | 44 | 52 | 48 | 48 | 498 |
| `Ina219` | 500 | 1306 | 864 | 712 | 1276 | 1028 | not a goal |
| `Ads1115` | 368 | 482 | 384 | 384 | 464 | 464 | not a goal |

None of them has RAM of its own: the structs live where the program keeps them (on the stack in these programs), and
only on the ESP32 does the CRC's 16-byte table of the AHT20 and the SHT31 sit in DRAM. The integers need no floating
point; reading the BME280's doubles (`Celsius`, `Hectopascals`, `Humidity`) adds the floating-point library: the part
and its doubles take 4520 bytes on the Pico, 17042 on the Uno, 6732 on the CH32V003, 6668 on the ESP32-C5 and about
6780 on the ESP32 and the ESP32-S3.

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
load's supply (100 mΩ on the common modules): `Open` writes the calibration (4096 for steps of 100 µA, as Adafruit's
32 V / 2 A setting) and the configuration (a 32 V bus, the smallest shunt range that holds the largest current, 12-bit
conversions, continuous: 0x399F for 100 mΩ and 3.2 A), then waits for the first measurement, about 1.1 ms (10 ms at
most), so a `Read` at once gives a measured current, not 0; each `Read` writes the calibration again (a reset clears
it) and reads the bus and shunt voltages, the current and the power.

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

## More sensors, by what they measure

Thirteen more sensors, structs as the seven above and used the same way: make one, `Open` it once, then `Read`, and take
the results as integers. `Open` also waits for a first measurement, so a `Read` right after it has a real one; the wait
is in the table. A part that is not there makes `Open` say `false` within some 10 ms.

| Part | What it measures | Address | `Open` waits |
|---|---|---|---|
| `Qmc5883l` | The magnetic field, a compass | 13, its only one | 6 ms (30 at most) |
| `Hmc5883l` | The magnetic field, a compass | 30, its only one | 200 ms |
| `Adxl345` | Acceleration | 83, 29 (`Adxl345Address.AltLow`, `AltHigh`) | 12 ms |
| `Sht4x` | Temperature and humidity | 68, 69, 70 (`Sht4xAddress.Ad1b`, `Bd1b`, `Cd1b`: the part's order code) | 2 ms |
| `Bmp180` | Pressure and temperature | 119, its only one | 10 ms |
| `Mcp9808` | Temperature, to ±0.5 °C | 24 to 31 (`AddressPins`) | 38 to 313 ms |
| `Lm75` | Temperature, to ±2 °C | 72 to 79 (`AddressPins`) | 130 or 300 ms |
| `Vl53l0x` | Distance, 30 to 1200 mm | 41, its only one here | as long as its two calibrations take (0.4 s at most) |
| `Tcs34725` | Colour | 41, its only one | 60 ms, by its integration time |
| `Apds9960` | Proximity, colour and a hand's swipe | 57, its only one | 120 ms (200 at most) |
| `Max30102` | A finger's pulse (not a medical device) | 87, its only one | 1 ms (10 at most) |
| `Ina226` | A load's current and power, and its bus voltage | 64 to 79 (`Ina219Pin` for each of A0 and A1) | 3 ms (2.5 s with 1024 samples) |
| `Max17048` | How full a LiPo cell is | 54, its only one | none |

Parts at the same address need a bus each, or an [I2C mux](multiplexers.md): the VL53L0X and the TCS34725 (41), the
MAX17048 and the AS5600 (54), the BMP180 and a BMP280 with SDO high (119), the SHT4x and an SHT31 (68).

**How far they are proven:** each was checked against its maker's datasheet, register by register, and run in the
simulated Pico (and, for the numbers, the simulated Uno) against a model written from that datasheet, with the datasheet's
own example where it gives one: the BMP180's 15.0 °C and 69964 Pa, the INA226's 10 A and 119.8 W, the MCP9808's 25.25 °C.
The models and the drivers were written by the same hands, so that says less than a real part would. **None has been
tried on a real board yet.** All are 3.3 V parts but the INA226, the LM75 and the MCP9808, which take 5 V too: on the Uno use
modules with a regulator and level shifters for the others.

What each adds to a program's flash, in bytes, measured as the table above:

| Part | `pico` | `uno` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Qmc5883l` | 520 | 1876 | 584 | 528 |
| `Hmc5883l` | 492 | 1622 | 516 | 464 |
| `Adxl345` | 152 | 726 | 192 | 160 |
| `Sht4x` | 544 | 1080 | 616 | 560 |
| `Bmp180` | 712 | 2416 | 920 | 752 |
| `Mcp9808` | 104 | 438 | 148 | 120 |
| `Lm75` | 64 | 288 | 80 | 68 |
| `Vl53l0x` | 3496 | 6362 | 3996 | 3696 |
| `Tcs34725` | 228 | 666 | 296 | 212 |
| `Apds9960` | 304 | 1104 | 416 | 316 |
| `Apds9960`, gestures only | 852 | 2130 | 1096 | 892 |
| `Max30102` | 368 | 1208 | 480 | 396 |
| `Max30102` and `HeartBeat` | 616 | 1722 | 804 | 672 |
| `Ina226` | 452 | 900 | 644 | 488 |
| `Max17048` | 288 | 464 | 44 | 156 |

None has RAM of its own. Examples: `examples/pico-compass`, `pico-environment`, `pico-distance-light`,
`pico-battery-clock` and `pico-pulse`, each with its wiring.

## QMC5883L and HMC5883L (compass)

QST's QMC5883L and Honeywell's HMC5883L, two chips on modules that look the same (GY-271, GY-273): most sold today as
"HMC5883L" carry the QMC5883L, which answers at another address and has other registers. `Open` says `false` for the
wrong one, so a program can try both, as `examples/pico-compass` does. The QMC5883L runs at 200 measurements a second,
the HMC5883L at 15 of 8 samples each.

```csharp
new Qmc5883l(bus); Open(range = Qmc5883lRange.Gauss8); Read(); Id; Range                    // Gauss2, Gauss8
new Hmc5883l(bus); Open(gain = Hmc5883lGain.MilliGauss1300); Read(); Gain                   // MilliGauss880 ... MilliGauss8100
X, Y, Z (raw); MilliGaussX, MilliGaussY, MilliGaussZ (1 mG is 0.1 µT); HeadingTenths (3233: 323.3 degrees); Heading(x, y)
```

`HeadingTenths` is the direction of the field's X and Y parts, worked out in whole numbers to within 0.3 of a degree: the
direction of magnetic north from the module's X arrow, while the module is flat. It corrects nothing: iron near it, a
tilt and the difference between magnetic and true north are the program's. `Read` says `false` for a field beyond the
range (a magnet close by).

## ADXL345 (acceleration)

Analog Devices' ADXL345 (the GY-291 modules), at 83 (SDO low) or 29 (SDO high), with CS high: `Open` checks its id and
starts it at 100 samples a second in full resolution, 256 counts a g in every range. I2C only.

```csharp
new Adxl345(bus); new Adxl345(bus, Adxl345Address.AltHigh); Open(range = Adxl345Range.G2); Read(); Range     // G2, G4, G8, G16
X, Y, Z (raw); MilliGX, MilliGY, MilliGZ (1000 is 1 g); ToMilliG(raw)
```

## SHT4x (temperature, humidity)

Sensirion's SHT40, SHT41 and SHT45: `Open` resets it and reads its serial number, its CRCs checked; each `Read` is one
measurement (up to 8.3 ms at the high precision). `Heater` runs its heater to drive off condensation, for 1 or 0.1 s,
then measures: Sensirion allows it a tenth of the time.

```csharp
new Sht4x(bus); new Sht4x(bus, Sht4xAddress.Bd1b); Open(); Read(precision = Sht4xPrecision.High); Serial          // High, Medium, Low
Heater(Sht4xHeater.Milliwatts20For100Ms)   (200, 110 or 20 mW, For1S or For100Ms)
CelsiusHundredths, HumidityHundredths; Celsius, Humidity
```

## BMP180 (pressure, temperature)

Bosch's BMP180 (the GY-68 modules), which the BMP280 replaced: `Open` checks its id and reads its calibration, of which no
word may be 0 or 65535; each `Read` measures the temperature, then the pressure (10 to 31 ms in all), and works both out by
the datasheet's whole-number algorithm, the same on every chip.

```csharp
new Bmp180(bus); Open(mode = Bmp180Mode.Standard); Read(); Mode; Calibration   // UltraLowPower, Standard, HighResolution, UltraHighResolution
CelsiusHundredths, Pascals; Bmp180.CompensateTemperature(ut, calibration, out b5), Bmp180.CompensatePressure(up, b5, oss, calibration)
```

## MCP9808 and LM75 (temperature)

Microchip's MCP9808 and the LM75 family (NXP's LM75B, TI's LM75A and many copies) measure on their own; each `Read` takes
the latest. `Sleep` stops them, `Wake` starts them again.

```csharp
new Mcp9808(bus); new Mcp9808(bus, AddressPins.A0); Open(resolution = Mcp9808Resolution.Sixteenth); Read(); Sleep(); Wake()
new Lm75(bus); new Lm75(bus, AddressPins.A0 | AddressPins.A1); Open(resolution = Lm75Resolution.Eighth); Read(); Sleep(); Wake()
CelsiusHundredths; Celsius; Mcp9808: CelsiusSixteenths; Lm75: Raw (256ths of a degree)
```

An LM75 says nothing of which one it is. NXP's give eighths of a degree; TI's LM75A and the first LM75 give halves and leave
the bits below undefined, so open those with `Lm75Resolution.Half`. Leave 0.3 s between reads: a TI LM75A that is read
without a pause never finishes a conversion.

## VL53L0X (distance)

ST's VL53L0X (the GY-530 modules), a laser that measures how long its light takes: 30 to about 1200 mm, less on dark things
and in sunlight. `Open` sets it up in some 90 transfers; each `Read` is one measurement of 33 ms. `Valid` is `false` with
nothing within reach.

```csharp
new Vl53l0x(bus); Open(); Read(); Millimeters; Valid; Status
```

ST publishes no register map, only the source of its own library, so the driver sends what that library sends, in the
order Pololu's Arduino library boiled it down to. **A program that uses `Vl53l0x` contains ST's table of 80 settings**, under
the BSD 3-clause license, by way of Pololu's library, under the MIT license: both ask that their notices go with the program.
They are in section 19 of [THIRD-PARTY-NOTICES.txt](../../THIRD-PARTY-NOTICES.txt). Left out: other timing budgets, the
long-range setting, continuous measuring, another address (for several sensors with XSHUT) and ST's calibrations for a cover
glass.

## TCS34725 (colour)

ams's TCS34725 (the TCS34721, -23 and -27 too): red, green, blue and unfiltered light, behind an infrared filter. `Color` is
the colour whatever the brightness, as an `Rgb` a WS2812 takes.

```csharp
new Tcs34725(bus); Open(integrationMilliseconds = 50, gain = Tcs34725Gain.X4); Read(); Sleep()                // X1, X4, X16, X60
Red, Green, Blue, Clear (counts, 0 to 65535); Color; Tcs34725.ToColor(red, green, blue, clear)
```

## APDS-9960 (proximity, colour, gestures)

Broadcom's APDS-9960: how near a thing is (0 to 255, some centimetres), its colour, and, opened with `gestures: true`, which
way a hand passes over it. `Read` says `false` when nothing new was measured since the last one (every 0.11 s). Call
`ReadGesture` every 50 ms or so: it gives `None` until a hand has come and gone.

```csharp
new Apds9960(bus); Open(gestures = false); Read(); Proximity; Red, Green, Blue, Clear; Color
ReadGesture()                                                                                // None, Up, Down, Left, Right
```

Up, down, left and right are the sides of the chip's photodiodes, as its datasheet draws them. The settings are those the
datasheet measures its own figures with, and the arithmetic that tells a swipe is ChipSharp's own: it has seen a simulated
hand only. How far away and how fast a real one may pass is not known yet.

## MAX30102 (pulse)

> **Not a medical device.** Neither the driver nor `HeartBeat` is made, tested or approved for one. Do not use what they read
> to diagnose, treat or watch over anybody.

Maxim's MAX30102, a red and an infrared light and what comes back of them through a finger: 100 samples a second of each, 18
bits, 32 of them kept in the chip (0.3 s) until the program takes them. When it comes late, the newest are lost.

```csharp
new Max30102(bus); Open(ledMilliamps = 7); Available(); Read(); Red, Infrared; Read(red, infrared) (spans); ReadTemperature(); Sleep(); Wake()
new HeartBeat(samplesPerSecond = 100); Add(infrared) (true at a beat); BeatsPerMinute (0 until two beats); Finger
```

`HeartBeat` takes the slowly moving level out of the infrared and counts each time the rest falls through 0 after a rise, from
30 to 200 a minute. It is a simple finder, for a finger that is held still, and was tried on a made-up pulse only. The oxygen
in the blood is left out: it needs a calibration against real blood, which is what a medical device has.

## INA226 (current, power)

TI's INA226, the INA219's successor: a bus of up to 36 V, finer steps (2.5 µV, 1.25 mV) and averaging in the chip. `Open`
checks its maker's id and writes the calibration and the configuration.

```csharp
new Ina226(bus, address = Ina226.Address, shuntMilliohms = 100, maxMilliamps = 800, averaging = Ina226Averaging.One); Open(); Read();
new Ina226(bus, a0: Ina219Pin.Vs, a1: Ina219Pin.Gnd)   (each pin to Gnd, Vs, Sda or Scl)
BusMillivolts, ShuntMicrovolts, Milliamps, Milliwatts; StepMicroamps
```

The shunt takes ±81.92 mV: 819 mA through the 100 mΩ of the common modules. For more current, a smaller shunt: `new Ina226(bus,
shuntMilliohms: 2, maxMilliamps: 20000)`. `Read` says `false` when the current or the power is more than its registers hold.

## MAX17048 (battery)

Maxim's MAX17048 (a MAX17049 too, whose voltage is twice what `Millivolts` says), which works out how full one LiPo cell is
from its voltage alone, with no resistor in the current. It runs on the cell itself, so it goes on while the board is off; its
first numbers come about 1 s after the cell is connected.

```csharp
new Max17048(bus); Open(); Read(); Sleep(asleep); QuickStart()
Millivolts, Percent, PercentTenths, ChargeRateTenths (tenths of a percent an hour, below 0 while it empties)
```

## Air, light and motion

Eight more sensors, structs as the ones above and used the same way. Those of the air need time before their numbers mean
something: their `Read` says `false` until then, and `WarmingUp` or `Status` why.

> **The air sensors are hobby sensors, not a safety alarm.** None of them can warn of carbon monoxide, gas or a fire. Do not use
> one in place of a smoke or CO alarm, and build nothing on one that somebody's health depends on. That goes for the PMS5003 and
> the MH-Z19, on a [serial port](serial-bus-parts.md#air-sensors-on-a-serial-port), too.

| Part | What it measures | Address | `Open` waits | Numbers to trust |
|---|---|---|---|---|
| `Scd4x` | CO2, temperature and humidity (SCD40, SCD41, SCD43) | 98, its only one | 0.54 s | after 5 s, then every 5 s; a few minutes after a start for the CO2 |
| `Sgp30` | Volatile organic compounds | 88, its only one | 23 ms | 15 s after `Open`, asked every second |
| `Ens160` | An air-quality index and volatile organic compounds | 82, 83 (`Ens160Address.AddrLow`, `AddrHigh`) | 50 ms at most | 3 minutes after its power; a new one, an hour |
| `Mlx90614` | The temperature of what it looks at (not a medical thermometer) | 90, or what was written into it | 1 s at most | at once |
| `Veml7700` | Light, in lux | 16, its only one | 38 ms to 1.05 s, by its time | at once |
| `Ltr390` | Light, and the ultraviolet index | 83, its only one | nothing; each measurement 0.1 or 0.4 s | at once |
| `Mpu9250` | Acceleration, rotation and the magnetic field | 104, 105 (`Mpu9250Address.Ad0Low`, `Ad0High`) | 0.3 to 0.7 s | at once |
| `Bno055` | How it lies in the room: heading, roll, pitch, quaternion | 40, 41 (`Bno055Address.Com3Low`, `Com3High`) | 0.1 to 2 s | once calibrated |

Parts at the same address need a bus each, or an [I2C mux](multiplexers.md): the LTR-390UV, an ENS160 with ADDR high and an
ADXL345 with SDO low (83), an MPU-9250, an MPU-6050 and a DS1307 (104), a BNO055 with COM3 high, a VL53L0X and a TCS34725
(41), an MLX90614 and an MPR121 (90).

**How far they are proven:** each was written from its maker's datasheet, and run in the simulated Pico and the simulated Uno
against a model written from that datasheet, as slow as the datasheet lets it be, with its own examples where it gives any: the
SCD4x's 500 ppm, 25 °C and 37 %, the MLX90614's 28.75 °C and its PEC, the VEML7700's 5581 counts for 1658 lx. The models and the
drivers come from the same reading of the same papers, so that says less than a real part would. **None has been tried on a real
board yet.** All but the SCD4x and the 5 V versions of the MLX90614 are 3.3 V parts (or less, behind a module's regulator): on the
Uno use level shifters.

What each adds to a program's flash, in bytes, measured as the tables above:

| Part | `pico` | `uno` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Scd4x` | 848 | 1746 | 992 | 1060 |
| `Sgp30` | 828 | 1834 | 1060 | 1028 |
| `Ens160` | 804 | 1747 | 860 | 836 |
| `Mlx90614` | 420 | 942 | 744 | 492 |
| `Veml7700` | 288 | 840 | 360 | 336 |
| `Ltr390` | 632 | 1479 | 872 | 696 |
| `Mpu9250` | 1784 | 4676 | 2396 | 1804 |
| `Bno055` | 724 | 2363 | 1148 | 864 |

None has RAM of its own. Examples: `examples/pico-air-quality`, `pico-light-heat` and `pico-orientation`, each with its wiring.

## SCD4x (CO2)

Sensirion's SCD40, SCD41 and SCD43, which measure real CO2: how stale the air of a room is. Outside there is some 420 ppm; from
1000 on it is time to open a window.

```csharp
new Scd4x(bus); Open(lowPower = false); Read(); Stop()                       // Read is true once for each measurement
Ppm, CelsiusHundredths, HumidityHundredths; Celsius, Humidity
Pressure(pascals); Altitude(meters); TemperatureOffset(hundredths)           // what it corrects by, given again at each start
SelfCalibration(on); Recalibrate(ppm, out correction)
```

**Its calibration.** The sensor calibrates itself, and the driver leaves that on: it takes the lowest CO2 of a week for the 400 ppm
of fresh air. So air the room out for more than 3 minutes at least once a week. Where no fresh air ever comes, turn it off at each
start, or the readings drift low. `Recalibrate` sets it to a value you know, and changes the sensor for good: only your program
calls it, and it is refused until the sensor has measured for 3 minutes.

## SGP30 and ENS160 (air quality)

Two sensors of volatile organic compounds: what solvents, paint, cooking and people give off. They do not know one from another,
and `EquivalentCo2` is what CO2 would go with it, worked out, not measured.

```csharp
new Sgp30(bus); Open(); Read() (once a second, always); WarmingUp; Tvoc (ppb), EquivalentCo2 (ppm)
Humidity(celsiusHundredths, humidityHundredths); Baseline(out co2, out tvoc); RestoreBaseline(co2, tvoc)

new Ens160(bus); new Ens160(bus, Ens160Address.AddrHigh); Open(); Read(early = false); Sleep()
Status (Ok, WarmingUp, FirstHour, Invalid, NoReading); AirQuality (1, the best, to 5), Tvoc, EquivalentCo2; Checked
Climate(celsiusHundredths, humidityHundredths)
```

Both read truer once they know the air's temperature and humidity: give them an SHT4x's or an SCD4x's. Neither has a calibration to
do. The SGP30 learns what clean air is while it runs, and forgets it without power: a program can keep its `Baseline` (in
[Settings](../hardware/storage.md), once an hour, say) and give it back after `Open`. The ENS160 keeps that itself; a new one needs
an hour the first time, and again after each power-up until it has once run for 24 hours without a break.

The ENS160 has a checksum for what it sends, whose description in its datasheet has a slip. `Open` finds out whether the chip does
as the text says, and `Checked` says so; if not, only readings outside the datasheet's ranges are dropped.

## MLX90614 (temperature without touching)

> **Not a medical thermometer.** Neither the driver nor the usual modules are made, tested or approved to take anybody's temperature.

Melexis's MLX90614 (the GY-906 modules) reads the warmth that comes from what it looks at: a cup, a wall, a motor. The common one
sees a cone of 90 degrees, so at 10 cm its reading is the mean of a circle 20 cm wide. A shiny metal shows the room it mirrors.

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);       // no faster: it is an SMBus part
new Mlx90614(bus, address = Mlx90614.Address); Open(); Read(); ObjectHundredths, AmbientHundredths; ObjectCelsius, AmbientCelsius
```

Each reading carries a checksum (the SMBus PEC), which is compared. The chip's address and the emissivity it reckons with are in
its EEPROM, and the driver writes neither: the datasheet asks not to change the emissivity without Melexis's tools, as the
factory's calibration goes with it, and an address write that is cut short leaves a chip nobody finds.

## VEML7700 and LTR-390UV (light, ultraviolet)

```csharp
new Veml7700(bus); Open(gain = Veml7700Gain.Eighth, time = Veml7700Time.Milliseconds100); Read(); Sleep()
Lux, MilliLux; Saturated; Counts, White           // gains Two, One, Quarter, Eighth; times Milliseconds25 ... Milliseconds800

new Ltr390(bus); Open(gain = Ltr390Gain.Three); ReadLight(); ReadUv()        // One, Three, Six, Nine, Eighteen
Lux, MilliLux; Saturated; UvIndex, UvIndexHundredths; LightCounts, UvCount
```

Vishay's VEML7700 goes up to 35000 lx in steps of half a lux with what `Open` sets unless told; for direct sun take
`Milliseconds25`, for a dark room `Veml7700Gain.Two` and `Milliseconds800` (4 thousandths of a lux). Its readings in bright light
are corrected as Vishay's application note says.

Lite-On's LTR-390UV measures one thing at a time, light in 0.1 s or ultraviolet in 0.4 s. Its UV index is right to ±1 below 5 and to a
fifth above, under the open sky: glass keeps the ultraviolet out. Do not decide by it how long to stay in the sun.

## MPU-9250 (acceleration, rotation, magnetic field)

InvenSense's MPU-9250 and MPU-9255: the MPU-6050 with a magnetometer beside it, AKM's AK8963, which it reads by itself, so that two of
them on one bus do not get in each other's way.

```csharp
new Mpu9250(bus); new Mpu9250(bus, Mpu9250Address.Ad0High); Open(accelG = 2, gyroDegrees = 250); Read(); Id; HasMagnetometer; MagneticValid
AccelX..Z, GyroX..Z (raw); MilliG(raw), MilliDegreesPerSecond(raw); CelsiusHundredths
MilliGaussX, MilliGaussY, MilliGaussZ (along the accelerometer's axes); HeadingTenths
```

**Many modules sold as MPU-9250 carry an MPU-6500**, which has no magnetometer: `Open` is `true` for one and `HasMagnetometer`
`false`. The heading is for a sensor held flat, as the QMC5883L's above.

## BNO055 (orientation)

Bosch's BNO055 has the same three sensors and a processor that works out from them how it lies: Bosch's own program, inside the chip.

```csharp
new Bno055(bus); new Bno055(bus, Bno055Address.Com3High); Open(mode = Bno055Mode.Ndof); Read()      // Imu, Compass, M4g, NdofSlowCalibration
HeadingTenths, RollTenths, PitchTenths; W, X, Y, Z (the quaternion, 16384 is 1); Celsius
LinearMilliGX..Z (its own movement), GravityMilliGX..Z; MilliDegreesPerSecondX..Z
Calibrated; SystemCalibration, GyroCalibration, AccelCalibration, MagnetometerCalibration (0 to 3)
ReadCalibration(profile), RestoreCalibration(profile)                                               // Bno055.CalibrationLength bytes
```

It calibrates itself after each power-up while you move it: still for some seconds, slowly onto each of its six sides, then an 8 in
the air. Until `MagnetometerCalibration` is 3 its heading is not north. A program can keep the result and give it back after the next
start. `Bno055Mode.Imu` leaves the magnetometer out, for a place full of iron: its heading then starts at 0 wherever it points, and
drifts. The chip holds the I2C clock while it thinks; should it ever hold it for more than the millisecond ChipSharp waits for a
byte, that `Read` says `false`.
