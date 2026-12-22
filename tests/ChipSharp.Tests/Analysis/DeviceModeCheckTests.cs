using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// Device mode in the whole-program pass (ChipSharp.Hardware's I2cTarget and SpiPeripheral, P1 and P1b): the targets whose
/// files say "i2cTarget" or "spiPeripheral" let a program use them, every other refuses them with the reason its file gives
/// (the ESP32's controller cannot hold the clock); Open's constants are checked against the chip (the address, the SPI
/// modes, the bus's pins), its buffers must last, a handler names the events the target has; a program that uses Wifi on
/// the ESP32-S3 has neither; and a build for the interpreter refuses both, cleanly, before the bytecode is made.
/// </summary>
public sealed class DeviceModeCheckTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>A program whose device is an I2C target at <paramref name="open"/>'s arguments, buffers that last.</summary>
    private static string I2cTargetProgram(string open, string more = "") => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static volatile int got;

            static void Main()
            {
                I2cTarget.Open({{open}});
                got = I2cTarget.Read(0, Received);
                if (I2cTarget.IsRequested(0))
                {
                    I2cTarget.Reply(0, Reply);
                }
                {{more}}
            }
        }
        """;

    /// <summary>A program whose device is an SPI peripheral at <paramref name="open"/>'s arguments, buffers that last.</summary>
    private static string SpiPeripheralProgram(string open) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static volatile int got;

            static void Main()
            {
                SpiPeripheral.Open({{open}});
                got = SpiPeripheral.Read(0, Received);
                SpiPeripheral.Reply(0, Reply);
                SpiPeripheral.Close(0);
            }
        }
        """;

    private static AnalysisResult Check(string source, string target, string? engine = null) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load(target), engine);

    /// <summary>The one group whose line contains <paramref name="text"/>.</summary>
    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;

    [Theory]
    [InlineData("pico", "0, sda: 4, scl: 5, address: 66, Received, Reply")]
    [InlineData("rp2350-zero", "1, sda: 6, scl: 7, address: 8, Received, Reply")]
    [InlineData("uno", "0, sda: 18, scl: 19, address: 119, Received, Reply")]
    [InlineData("bluepill", "0, sda: 23, scl: 22, address: 66, Received, Reply")]
    [InlineData("blackpill-f411", "0, sda: 23, scl: 22, address: 66, Received, Reply")]
    [InlineData("esp32s3-devkitc", "0, sda: 8, scl: 9, address: 66, Received, Reply")]
    public void The_chips_with_an_I2C_target_let_a_program_use_it(string target, string open)
    {
        var analysis = Check(I2cTargetProgram(open), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Theory]
    [InlineData("pico", "0, sck: 18, tx: 19, rx: 16, select: 17, mode: 1, Received, Reply")]
    [InlineData("pico", "1, sck: 10, tx: 11, rx: 8, select: 25, mode: 3, Received, Reply")]
    [InlineData("uno", "0, sck: 13, tx: 12, rx: 11, select: 10, mode: 0, Received, Reply")]
    [InlineData("uno", "0, sck: 13, tx: 12, rx: 11, select: 10, mode: 2, Received, Reply")]
    [InlineData("bluepill", "0, sck: 5, tx: 6, rx: 7, select: 4, mode: 3, Received, Reply")]
    [InlineData("esp32-devkitc", "0, sck: 14, tx: 12, rx: 13, select: 15, mode: 0, Received, Reply")]
    [InlineData("esp32s3-devkitc", "0, sck: 12, tx: 13, rx: 11, select: 10, mode: 2, Received, Reply")]
    public void The_chips_with_an_SPI_peripheral_let_a_program_use_it(string target, string open)
    {
        var analysis = Check(SpiPeripheralProgram(open), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Theory]
    [InlineData("weact-h743", true)]
    [InlineData("esp32c3-supermini", true)]
    [InlineData("nrf52840-supermini", true)]
    [InlineData("pfs154-bare", false)]
    public void A_target_without_an_I2C_target_refuses_it_and_names_the_chips_that_have_one(string target, bool controls)
    {
        var analysis = Check(I2cTargetProgram("0, 4, 5, 66, Received, Reply"), target);

        Assert.False(analysis.IsSupported);
        var line = Line(analysis, "I2cTarget makes the chip");
        Assert.StartsWith("ChipSharp.Hardware.I2cTarget makes the chip a device on another chip's I2C bus, which ChipSharp " +
            $"does not do on the target '{target}' (no \"i2cTarget\" in its file): 4 places in Program.Main", line);
        Assert.Contains("Build the program for a chip that has it: docs/hardware/i2c-target.md lists them, the Pico among them.",
            line);
        Assert.Equal(controls, line.EndsWith($" '{target}' can be the bus's controller, with I2c: the other board is the " +
            "device then.", StringComparison.Ordinal));
    }

    [Fact]
    public void The_ESP32_refuses_the_I2C_target_with_the_reason_and_has_the_SPI_peripheral()
    {
        foreach (var board in new[] { "esp32-devkitc", "esp32-cam" })
        {
            var analysis = Check(I2cTargetProgram("0, 21, 22, 66, Received, Reply"), board);

            var line = Line(analysis, "I2cTarget makes the chip");
            Assert.EndsWith("The ESP32's I2C controller cannot hold the clock as a device, so an answer that is not ready in " +
                "time would be lost. SpiPeripheral works on this board, and I2cTarget on an ESP32-S3 or a Pico.", line);
            Assert.True(Targets.Load(board).HasCapability("spiPeripheral"));
        }
    }

    [Fact]
    public void A_target_without_an_SPI_peripheral_refuses_it()
    {
        var analysis = Check(SpiPeripheralProgram("0, 18, 19, 16, 17, 1, Received, Reply"), "weact-h743");

        var line = Line(analysis, "SpiPeripheral makes the chip");
        Assert.StartsWith("ChipSharp.Hardware.SpiPeripheral makes the chip a device on another chip's SPI bus, which " +
            "ChipSharp does not do on the target 'weact-h743' (no \"spiPeripheral\" in its file): 4 places in Program.Main", line);
        Assert.EndsWith("Build the program for a chip that has it: docs/hardware/spi-peripheral.md lists them, the Pico among " +
            "them. 'weact-h743' can be the bus's controller, with Spi: the other board is the device then.", line);
    }

    [Theory]
    [InlineData("weact-h743", "i2cTarget", "\"timer\" (Event.Timer), \"pin\" (Event.Pin) and \"uart\" (Event.Uart)")]
    [InlineData("esp32-devkitc", "i2cTarget",
        "\"timer\" (Event.Timer), \"pin\" (Event.Pin), \"uart\" (Event.Uart) and \"spiPeripheral\" (Event.SpiPeripheral)")]
    [InlineData("esp32c3-supermini", "spiPeripheral",
        "\"timer\" (Event.Timer), \"pin\" (Event.Pin) and \"uart\" (Event.Uart)")]
    public void A_handler_of_a_device_event_the_target_does_not_have_is_refused(string target, string name, string events)
    {
        var source = $$"""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int count;

                static void Main() { }

                [Interrupt(Event.{{char.ToUpperInvariant(name[0])}}{{name[1..]}})]
                static void OnDevice() => count++;
            }
            """;

        var analysis = Check(source, target);

        Assert.Contains($"Program.OnDevice(): [Interrupt(\"{name}\")] names an event target '{target}' does not have. Its " +
            $"events are {events}.", analysis.Problems.Select(problem => problem.Line));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(0)]
    [InlineData(120)]
    [InlineData(127)]
    public void An_address_the_I2C_bus_reserves_is_refused(int address)
    {
        var analysis = Check(I2cTargetProgram($"0, 4, 5, {address}, Received, Reply"), "pico");

        var line = Line(analysis, "is not an address an I2C target can have");
        Assert.StartsWith($"{address} is not an address an I2C target can have (I2cTarget.Open's address): 1 place in " +
            "Program.Main", line);
        Assert.EndsWith("Take one from 8 to 119: the I2C bus reserves the others for itself. No other device on the bus may " +
            "have it (I2c.Scan on the controller lists them).", line);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void The_Pico_is_an_SPI_peripheral_in_modes_1_and_3_alone(int mode)
    {
        var analysis = Check(SpiPeripheralProgram($"0, 18, 19, 16, 17, {mode}, Received, Reply"), "pico");

        var line = Line(analysis, "cannot be an SPI peripheral");
        Assert.StartsWith($"the target 'pico' cannot be an SPI peripheral in mode {mode} (SpiPeripheral.Open's mode): 1 place " +
            "in Program.Main", line);
        Assert.EndsWith("Use mode 1 or 3, and the same one on the controller (Spi.Open's mode): in the others this chip takes " +
            "one byte per select, and loses the rest of a transfer.", line);
        Assert.Equal("[1,3]", Targets.Load("rp2350-zero").Settings["spiPeripheral"]!["modes"]!.ToJsonString());
    }

    [Fact]
    public void A_mode_that_does_not_exist_is_refused_on_every_chip()
    {
        var analysis = Check(SpiPeripheralProgram("0, 13, 12, 11, 10, 4, Received, Reply"), "uno");

        Assert.StartsWith("SPI mode 4 (SpiPeripheral.Open's mode) does not exist: 1 place in Program.Main",
            Line(analysis, "SPI mode 4"));
    }

    [Fact]
    public void The_pins_must_be_the_buses_and_the_Pico_Ws_radio_select_is_not_one()
    {
        var uno = Check(I2cTargetProgram("0, sda: 4, scl: 19, address: 66, Received, Reply"), "uno");
        Assert.Contains("is not an SDA pin of I2C bus 0 (I2cTarget.Open's sda) on target 'uno'", Line(uno, "SDA pin"));

        var select = Check(SpiPeripheralProgram("0, 18, 19, 16, 9, 1, Received, Reply"), "pico");
        Assert.Contains("is not a SELECT pin of SPI bus 0 (SpiPeripheral.Open's select) on target 'pico'",
            Line(select, "SELECT pin"));

        // GPIO 25 is a select of bus 1 on the Pico, and the CYW43439's chip select (WL_CS) on the Pico W
        var w = Check(SpiPeripheralProgram("1, 10, 11, 8, 25, 1, Received, Reply"), "pico-w");
        var line = Line(w, "SELECT pin");
        Assert.Contains("is not a SELECT pin of SPI bus 1 (SpiPeripheral.Open's select) on target 'pico-w'", line);
        Assert.Contains("WL_CS", line);
        Assert.True(Check(SpiPeripheralProgram("1, 10, 11, 8, 25, 1, Received, Reply"), "pico").IsSupported);
    }

    [Fact]
    public void Open_takes_static_readonly_arrays_and_two_different_ones()
    {
        const string Local = """
            using ChipSharp.Hardware;

            class Program
            {
                static readonly byte[] Reply = new byte[8];

                static void Main()
                {
                    var received = new byte[8];
                    I2cTarget.Open(0, 4, 5, 66, received, Reply);
                }
            }
            """;
        const string Same = """
            using ChipSharp.Hardware;

            class Program
            {
                static readonly byte[] Buffer = new byte[8];

                static void Main()
                {
                    SpiPeripheral.Open(0, 18, 19, 16, 17, 1, Buffer, Buffer);
                }
            }
            """;

        var local = WholeProgramPass.Check(InterruptCheckTests.Load(Local));
        var line = Line(local, "buffer must be a static readonly array");
        Assert.StartsWith("I2cTarget.Open's received buffer must be a static readonly array: 1 place in Program.Main", line);
        Assert.Contains("The chip uses it from its interrupt long after Open has returned", line);

        var same = WholeProgramPass.Check(InterruptCheckTests.Load(Same), Targets.Load("pico"));
        Assert.StartsWith("SpiPeripheral.Open's received and reply are the same buffer, Buffer: 1 place in Program.Main",
            Line(same, "are the same buffer"));
    }

    [Fact]
    public void A_program_that_uses_Wifi_on_the_ESP32_S3_has_no_device_mode_yet()
    {
        var source = I2cTargetProgram("0, 8, 9, 66, Received, Reply", "Wifi.Connect(\"home\", \"secret\", 10000);");

        var analysis = Check(source, "esp32s3-devkitc");

        Assert.StartsWith("ChipSharp.Hardware.I2cTarget is not in a program that uses Wifi on 'esp32s3-devkitc' yet: such a " +
            "program is built with ESP-IDF, and ChipSharp's runtime there has no I2C device mode yet",
            Line(analysis, "I2cTarget is not in a program that uses Wifi"));
        Assert.True(Check(I2cTargetProgram("0, 8, 9, 66, Received, Reply"), "esp32s3-devkitc").IsSupported);
    }

    [Theory]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("bluepill")]
    public void A_build_for_the_interpreter_refuses_both_classes_as_the_native_codes_alone(string target)
    {
        var i2c = Check(I2cTargetProgram(target == "pico" ? "0, 4, 5, 66, Received, Reply"
            : target == "uno" ? "0, 18, 19, 66, Received, Reply" : "0, 23, 22, 66, Received, Reply"), target, "interpreter");
        var spi = Check(SpiPeripheralProgram(target == "pico" ? "0, 18, 19, 16, 17, 1, Received, Reply"
            : target == "uno" ? "0, 13, 12, 11, 10, 0, Received, Reply" : "0, 5, 6, 7, 4, 0, Received, Reply"), target, "interpreter");

        foreach (var (analysis, type, places) in new[] { (i2c, "I2cTarget", 4), (spi, "SpiPeripheral", 4) })
        {
            Assert.False(analysis.IsSupported);
            var line = Assert.Single(analysis.Groups).Line;
            Assert.StartsWith($"ChipSharp.Hardware.{type} is the native code's only, and this build of the target '{target}' " +
                $"is for the interpreter: {places} places in Program.Main", line);
            Assert.EndsWith("Build the program to native code (--engine native, the default).", line);
            Assert.Equal("interpreter", analysis.DetailsEngine);
        }

        // and natively, the target's own engine, they pass
        Assert.True(Check(I2cTargetProgram(target == "pico" ? "0, 4, 5, 66, Received, Reply"
            : target == "uno" ? "0, 18, 19, 66, Received, Reply" : "0, 23, 22, 66, Received, Reply"), target, "native").IsSupported);
    }

    [Fact]
    public async Task Build_with_the_interpreter_refuses_SpiPeripheral_cleanly_where_it_crashed_on_the_signature()
    {
        // SpiPeripheral.Open has ten parameters, more than a signature of the bytecode holds (nine): the build stopped
        // with "A signature holds at most 9 parameters"; the check refuses it first now, with the native-only words
        var dll = Path.Combine(_scratch, "Device.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([SpiPeripheralProgram("0, 18, 19, 16, 17, 1, Received, Reply")],
            [Pico.PicoBuild.HardwareAssembly], "Device"));

        var build = await ChipSharpCli.RunInAsync(_scratch, "build", dll, "-t", "pico", "--engine", "interpreter");
        var check = await ChipSharpCli.RunAsync("check", dll, "-t", "pico", "--engine", "interpreter");

        Assert.Equal(1, build.ExitCode);
        Assert.DoesNotContain("signature", build.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Unhandled exception", build.Error, StringComparison.Ordinal);
        Assert.Contains("ChipSharp.Hardware.SpiPeripheral is the native code's only, and this build of the target 'pico' is " +
            "for the interpreter", build.Error, StringComparison.Ordinal);
        Assert.Contains($"For every place, run: chipsharp check {ChipSharpCli.Quoted(dll)} -t pico --engine interpreter --details",
            build.Error, StringComparison.Ordinal);
        Assert.Equal((1, build.Error.ReplaceLineEndings("\n")), (check.ExitCode, check.Error.ReplaceLineEndings("\n")));
        Assert.False(Directory.Exists(Path.Combine(_scratch, "chipsharp-output", "pico")) &&
            Directory.GetFiles(Path.Combine(_scratch, "chipsharp-output", "pico"), "*.uf2").Length > 0);
    }

    [Fact]
    public void The_camera_bus_is_refused_in_a_build_for_the_interpreter_too()
    {
        // CameraBus.Open has thirteen parameters: the same crash, the same clean refusal
        const string Camera = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int hertz;

                static void Main()
                {
                    hertz = CameraBus.Open(0, 22, 25, 23, 5, 18, 19, 21, 36, 39, 34, 35, 20000000);
                }
            }
            """;

        var interpreted = Check(Camera, "esp32-cam", "interpreter");

        Assert.StartsWith("ChipSharp.Hardware.CameraBus is the native code's only, and this build of the target 'esp32-cam' " +
            "is for the interpreter: 1 place in Program.Main", Assert.Single(interpreted.Groups).Line);
        Assert.True(Check(Camera, "esp32-cam").IsSupported);
    }
}
