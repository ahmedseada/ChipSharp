using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// ChipSharp.Components' Bme280 on the simulated ESP32-DevKitC, the third architecture its 32-bit formulas run on
/// (after the Cortex-M0+, the AVR and RISC-V): with chipsim's BMP280 on I2C0 (SDA GPIO21, SCL GPIO22), the datasheet's
/// worked example gives 25.08 °C and 100656 Pa here too, and the bus log shows the driver's sequence.
/// </summary>
public sealed class Esp32SensorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaFact]
    public void Bme280_reads_chipsims_BMP280_on_the_ESP32s_I2C0()
    {
        var image = Build("Esp32Bme280", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 21, scl: 22, frequency: 100_000);
            var weather = new Bme280(0);
            Console.WriteLine($"{weather.Read()} {weather.Open()} {weather.HasHumidity}");
            Console.WriteLine($"{weather.Read()} {weather.CelsiusHundredths} {weather.Pascals} {weather.HumidityHundredths}");
            Console.WriteLine($"{new Bme280(0, 0x77).Open()}");
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32",
            [image, "--ms", 500.ToString(CultureInfo.InvariantCulture), "--i2c", "0:0x76=bmp280"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False True False\r\nTrue 2508 100656 0\r\nFalse\r\n", Encoding.UTF8.GetString(run.SerialOf("UART0")));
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
        Assert.Equal(["I2C0 0x77 write: no answer"], run.After("I2C0 0x77"));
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
            Target = "esp32-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
            UseCache = false,
        }).OutputPath;
    }
}
