using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// ChipSharp.Components' Bme280 and Mpu6050 on the simulated ESP32-C5-DevKitC-1, unchanged from the Pico's and the
/// Uno's but for the pins (I2C0 on GPIO4 and GPIO5), with chipsim's own models (src/ChipSharp.Simulators/Devices/
/// Sensors.cs): the simulated BMP280 (the datasheet's worked example: 25.08 °C, 100656 Pa) and the simulated MPU-6050 in
/// two ranges, each with its bus log.
/// </summary>
public sealed class Esp32c5SensorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void Bme280_and_Mpu6050_read_chipsims_BMP280_and_MPU_6050_on_I2C0()
    {
        var image = Build("C5Sensors", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
            var weather = new Bme280(0);
            Console.WriteLine($"{weather.Open()} {weather.HasHumidity} {weather.Read()} {weather.CelsiusHundredths} {weather.Pascals}");

            var motion = new Mpu6050(0);
            Console.WriteLine($"{motion.Open()} {motion.Read()} {motion.Id:X2} {motion.AccelX} {motion.AccelY} {motion.AccelZ} {motion.Temperature} {motion.GyroX}");
            Console.WriteLine($"{motion.MilliG(motion.AccelZ)} {motion.CelsiusHundredths} {motion.MilliDegreesPerSecond(motion.GyroX)}");
            Console.WriteLine($"{motion.Open(accelG: 16, gyroDegrees: 2000)} {motion.Read()} {motion.AccelZ} {motion.GyroX} {motion.MilliG(motion.AccelZ)} {motion.MilliDegreesPerSecond(motion.GyroX)}");
            Console.WriteLine($"{new Mpu6050(0, 0x69).Open()} {new Bme280(0, 0x77).Open()}");
            """);

        var run = Run(image, 500, "--i2c", "0:0x76=bmp280", "--i2c", "0:0x68=mpu6050");

        // at ±16 g, 1 g is 2048; at ±2000 °/s, 10 °/s is 164 (16.4 a degree): 10015 mdeg/s, as the register map's 16.4 has it
        Assert.Equal(
            "True False True 2508 100656\r\nTrue True 68 8192 -4096 16384 -4260 1310\r\n1000 2400 10000\r\n" +
            "True True 2048 164 1000 10015\r\nFalse False\r\n",
            Text(run));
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
                "I2C0 0x68 write 1b 00 00",
                "I2C0 0x68 write 3b, read 20 00 f0 00 40 00 ef 5c 05 1e fd 71 00 00",
                "I2C0 0x68 write 75, read 68",
                "I2C0 0x68 write 6b 01",
                "I2C0 0x68 write 1b 18 18",
                "I2C0 0x68 write 3b, read 04 00 fe 00 08 00 ef 5c 00 a4 ff ae 00 00",
            ],
            run.After("I2C0 0x68"));
        Assert.Equal(["I2C0 0x69 write: no answer"], run.After("I2C0 0x69"));
    }

    /// <summary>Builds C# (with ChipSharp.Components) for the board; the image's path.</summary>
    private string Build(string name, string source)
    {
        Directory.CreateDirectory(_scratch);
        var components = PicoBuild.ComponentsAssembly;
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], name));
        File.Copy(components, Path.Combine(_scratch, Path.GetFileName(components)), overwrite: true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32c5-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
            UseCache = false,
        }).OutputPath;
    }

    private static SimulationResult Run(string image, double milliseconds, params string[] options)
    {
        var run = Simulation.Run(SimulationOptions.Parse("esp32c5",
            [image, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. options]));
        Assert.True(run.ExitCode == 0, run.ToString());
        return run;
    }

    private static string Text(SimulationResult run) => Encoding.UTF8.GetString(run.SerialOf("USB"));
}
