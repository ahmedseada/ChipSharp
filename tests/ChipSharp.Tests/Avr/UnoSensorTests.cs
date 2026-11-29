using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Components' Bme280 and Mpu6050 on the simulated Uno (avr8js), unchanged from the Pico's, with the models
/// tools/avr-sim shares with rp2040js: the simulated BMP280 (the datasheet's worked example: 25.08 °C, 100656 Pa by the
/// 32-bit formula, the same number as on the Pico) and the simulated MPU-6050 in ±4 g and ±500 °/s, on the Uno's I2C bus
/// (A4, A5), each with its bus log, the numbers said with <see cref="UnoSay"/>; on a chip with no heap and no 64-bit
/// arithmetic in the formulas.
/// </summary>
public sealed class UnoSensorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task Bme280_and_Mpu6050_read_the_simulated_BMP280_and_MPU_6050_on_the_Unos_bus()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoSensors", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
            var weather = new Bme280(0);
            Say.Bool(weather.Open());
            Say.Bool(weather.HasHumidity);
            Say.Bool(weather.Read());
            Say.Space();
            Say.Number(weather.CelsiusHundredths);
            Say.Space();
            Say.Number(weather.Pascals);
            Say.Line();

            var motion = new Mpu6050(0);
            Say.Bool(motion.Open(accelG: 4, gyroDegrees: 500));
            Say.Bool(motion.Read());
            Say.Space();
            Say.Hex(motion.Id);
            Say.Space();
            Say.Number(motion.AccelX);
            Say.Space();
            Say.Number(motion.AccelZ);
            Say.Space();
            Say.Number(motion.Temperature);
            Say.Space();
            Say.Number(motion.GyroX);
            Say.Line();
            Say.Number(motion.MilliG(motion.AccelX));
            Say.Space();
            Say.Number(motion.MilliG(motion.AccelY));
            Say.Space();
            Say.Number(motion.MilliG(motion.AccelZ));
            Say.Space();
            Say.Number(motion.CelsiusHundredths);
            Say.Space();
            Say.Number(motion.MilliDegreesPerSecond(motion.GyroX));
            Say.Line();

            var missing = new Bme280(0, 0x77);
            Say.Bool(missing.Open());
            Say.Bool(missing.Read());
            Say.Line();
            """ + UnoSay.Source, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 500, "--i2c", "0:0x76=bmp280", "--i2c", "0:0x68=mpu6050");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("TFT 2508 100656\nTT 68 4096 8192 -4260 655\n500 -250 1000 2400 10000\nFF\n",
            Encoding.ASCII.GetString(run.Usart0));
        Assert.Equal(
            [
                "I2C0 0x76 write d0, read 58",
                "I2C0 0x76 write e0 b6",
                "I2C0 0x76 write f3, read 00",
                "I2C0 0x76 write 88, read 70 6b 43 67 18 fc 7d 8e 43 d6 d0 0b 27 0b 8c 00 f9 ff 8c 3c f8 c6 70 17",
                "I2C0 0x76 write f4 25",
                "I2C0 0x76 write f3, read 00",
                "I2C0 0x76 write f7, read 65 5a c0 7e ed 00",
            ],
            run.After("I2C0 0x76"));
        Assert.Equal(
            [
                "I2C0 0x68 write 75, read 68",
                "I2C0 0x68 write 6b 01",
                "I2C0 0x68 write 1b 08 08",
                "I2C0 0x68 write 3b, read 10 00 f8 00 20 00 ef 5c 02 8f fe b9 00 00",
            ],
            run.After("I2C0 0x68"));
        Assert.Equal(["I2C0 0x77 write: no answer"], run.After("I2C0 0x77"));
    }
}
