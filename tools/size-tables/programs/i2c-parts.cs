// page: docs/components/i2c-sensors.md, and i2c-spi-parts.md for the Pcf8575, the Mpr121 and the Mcp4725
// counts: image
// rows: Qmc5883l Hmc5883l Adxl345 Sht4x Bmp180 Mcp9808 Lm75 Vl53l0x Tcs34725 Apds9960 Apds9960Gestures Max30102 Max30102HeartBeat Ina226 Max17048 over Calls: pico uno esp32s3-devkitc nrf52840-supermini
// rows: Scd4x Sgp30 Ens160 Mlx90614 Veml7700 Ltr390 Mpu9250 Bno055 over Calls: pico uno esp32s3-devkitc nrf52840-supermini
// rows: Pcf8575 Mcp4725 over WriteAndRead: pico uno esp32s3-devkitc nrf52840-supermini
// rows: Mpr121 over Calls: pico uno esp32s3-devkitc nrf52840-supermini
// held: Max30102HeartBeat pico: | `Max30102` and `HeartBeat` | #
// held: Max30102HeartBeat uno: | `Max30102` and `HeartBeat` | ... | #
//
// I2C parts: each opened, read once (or in a loop, when it measures by itself) and what it gives printed.

I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
#if Calls
// what every one has without its part: the bus's calls, a wait and the printing
Span<byte> bytes = stackalloc byte[2];
bytes[0] = 1;
I2c.Write(Board.I2cBus, 64, bytes);
I2c.WriteRead(Board.I2cBus, 64, bytes[..1], bytes);
I2c.Read(Board.I2cBus, 64, bytes);
Timing.DelayMilliseconds(1);
Console.WriteLine(bytes[0]);
#elif WriteAndRead
// the same for a part that is only written and read, with no register to name between
Span<byte> bytes = stackalloc byte[2];
bytes[0] = 1;
I2c.Write(Board.I2cBus, 64, bytes);
I2c.Read(Board.I2cBus, 64, bytes);
Console.WriteLine(bytes[0]);
#elif Qmc5883l
var part = new Qmc5883l(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.MilliGaussX + part.MilliGaussY + part.MilliGaussZ + part.HeadingTenths : -1);
#elif Hmc5883l
var part = new Hmc5883l(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.MilliGaussX + part.MilliGaussY + part.MilliGaussZ + part.HeadingTenths : -1);
#elif Adxl345
var part = new Adxl345(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.MilliGX + part.MilliGY + part.MilliGZ : -1);
#elif Sht4x
var part = new Sht4x(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.CelsiusHundredths + part.HumidityHundredths : -1);
#elif Bmp180
var part = new Bmp180(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.CelsiusHundredths + part.Pascals : -1);
#elif Mcp9808
var part = new Mcp9808(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.CelsiusHundredths : -1);
#elif Lm75
var part = new Lm75(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.CelsiusHundredths : -1);
#elif Vl53l0x
var part = new Vl53l0x(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() && part.Valid ? part.Millimeters : -1);
#elif Tcs34725
var part = new Tcs34725(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.Red + part.Green + part.Blue + part.Clear + part.Color.Red : -1);
#elif Apds9960
var part = new Apds9960(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.Proximity + part.Red + part.Green + part.Blue + part.Clear : -1);
#elif Apds9960Gestures
var part = new Apds9960(Board.I2cBus);
part.Open(gestures: true);
while (true)
{
    var gesture = part.ReadGesture();
    if (gesture != Apds9960Gesture.None) Console.WriteLine((int)gesture);
    Timing.DelayMilliseconds(50);
}
#elif Max30102
var part = new Max30102(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.Red + part.Infrared : -1);
#elif Max30102HeartBeat
var part = new Max30102(Board.I2cBus);
var heart = new HeartBeat();
part.Open();
while (true)
{
    while (part.Read())
    {
        if (heart.Add(part.Infrared)) Console.WriteLine(heart.BeatsPerMinute);
    }
}
#elif Ina226
var part = new Ina226(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.BusMillivolts + part.ShuntMicrovolts + part.Milliamps + part.Milliwatts : -1);
#elif Max17048
var part = new Max17048(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.Millivolts + part.PercentTenths + part.ChargeRateTenths : -1);
#elif Scd4x
var part = new Scd4x(Board.I2cBus);
part.Open();
while (true)
{
    if (part.Read()) Console.WriteLine(part.Ppm + part.CelsiusHundredths + part.HumidityHundredths);
    Timing.DelayMilliseconds(100);
}
#elif Sgp30
var part = new Sgp30(Board.I2cBus);
part.Open();
while (true)
{
    if (part.Read()) Console.WriteLine(part.Tvoc + part.EquivalentCo2);
    Timing.DelayMilliseconds(1000);
}
#elif Ens160
var part = new Ens160(Board.I2cBus);
part.Open();
while (true)
{
    if (part.Read()) Console.WriteLine(part.AirQuality + part.Tvoc + part.EquivalentCo2);
    Timing.DelayMilliseconds(100);
}
#elif Mlx90614
var part = new Mlx90614(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.ObjectHundredths + part.AmbientHundredths : -1);
#elif Veml7700
var part = new Veml7700(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read() ? part.Lux + part.White : -1);
#elif Ltr390
var part = new Ltr390(Board.I2cBus);
Console.WriteLine(part.Open() && part.ReadLight() && part.ReadUv() ? part.Lux + part.UvIndexHundredths : -1);
#elif Mpu9250
var part = new Mpu9250(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read()
    ? part.MilliG(part.AccelX) + part.MilliG(part.AccelY) + part.MilliG(part.AccelZ) + part.MilliDegreesPerSecond(part.GyroX) +
        part.MilliDegreesPerSecond(part.GyroY) + part.MilliDegreesPerSecond(part.GyroZ) + part.CelsiusHundredths +
        part.MilliGaussX + part.MilliGaussY + part.MilliGaussZ + part.HeadingTenths
    : -1);
#elif Bno055
var part = new Bno055(Board.I2cBus);
Console.WriteLine(part.Open() && part.Read()
    ? part.HeadingTenths + part.RollTenths + part.PitchTenths + part.W + part.X + part.Y + part.Z + (part.Calibrated ? 1 : 0)
    : -1);
#elif Pcf8575
var part = new Pcf8575(Board.I2cBus);
Console.WriteLine(part.Open() && part.Write(0, false) ? part.Read() : -1);
#elif Mpr121
var part = new Mpr121(Board.I2cBus);
Console.WriteLine(part.Open() ? part.Read() : -1);
#elif Mcp4725
var part = new Mcp4725(Board.I2cBus);
Console.WriteLine(part.Open() && part.Millivolts(1000, 3300) ? part.Read() : -1);
#endif
