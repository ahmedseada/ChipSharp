// page: docs/components/i2c-sensors.md
// counts: flash
// rows: Bme280 Bme280Doubles Ads1115 over RegistersAndWait: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc
// rows: Mpu6050 Ina219 over Registers: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc
// rows: Aht20 Sht31 over CommandsAndWait: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc
// rows: Bh1750 over CommandsAndWait: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// held: Bme280 pico: | `Bme280` | # |
// held: Bme280 uno: | `Bme280` | ... | # |
//
// The first seven sensors: each opened, read once, and every whole number it gives used. The programs of SensorLibraryTests.

I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
#if Bme280
var sensor = new Bme280(Board.I2cBus);
var ok = sensor.Open() && sensor.Read() && (sensor.CelsiusHundredths ^ sensor.Pascals ^ sensor.HumidityHundredths) > 0;
#elif Bme280Doubles
var sensor = new Bme280(Board.I2cBus);
var ok = sensor.Open() && sensor.Read() && sensor.Celsius + sensor.Hectopascals + sensor.Humidity > 0;
#elif Ads1115
var adc = new Ads1115(Board.I2cBus);
var ok = adc.Open() && adc.Millivolts(0) > 0;
#elif Mpu6050
var sensor = new Mpu6050(Board.I2cBus);
var ok = sensor.Open() && sensor.Read() && (sensor.MilliG(sensor.AccelX) ^ sensor.MilliG(sensor.AccelY) ^ sensor.MilliG(sensor.AccelZ) ^
    sensor.CelsiusHundredths ^ sensor.MilliDegreesPerSecond(sensor.GyroX) ^ sensor.MilliDegreesPerSecond(sensor.GyroY) ^
    sensor.MilliDegreesPerSecond(sensor.GyroZ)) > 0;
#elif Ina219
var sensor = new Ina219(Board.I2cBus);
var ok = sensor.Open() && sensor.Read() && (sensor.BusMillivolts ^ sensor.ShuntMicrovolts ^ sensor.Milliamps ^ sensor.Milliwatts) > 0;
#elif Aht20
var sensor = new Aht20(Board.I2cBus);
var ok = sensor.Open() && sensor.Read() && (sensor.CelsiusHundredths ^ sensor.HumidityHundredths) > 0;
#elif Sht31
var sensor = new Sht31(Board.I2cBus);
var ok = sensor.Open() && sensor.Read() && (sensor.CelsiusHundredths ^ sensor.HumidityHundredths) > 0;
#elif Bh1750
var sensor = new Bh1750(Board.I2cBus);
var ok = sensor.Open() && sensor.Read() && sensor.Lux > 0;
#elif Registers
Span<byte> bytes = stackalloc byte[2];
var ok = I2c.Write(Board.I2cBus, 16, bytes) && I2c.WriteRead(Board.I2cBus, 16, bytes.Slice(0, 1), bytes);
#elif RegistersAndWait
Span<byte> bytes = stackalloc byte[2];
var ok = I2c.Write(Board.I2cBus, 16, bytes) && I2c.WriteRead(Board.I2cBus, 16, bytes.Slice(0, 1), bytes);
Timing.DelayMilliseconds(bytes[0]);
#elif CommandsAndWait
Span<byte> bytes = stackalloc byte[2];
var ok = I2c.Write(Board.I2cBus, 16, bytes) && I2c.Read(Board.I2cBus, 16, bytes);
Timing.DelayMilliseconds(bytes[0]);
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
