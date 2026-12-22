using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// The ESP32-CAM's camera (C1) in the whole-program pass: ChipSharp.Hardware.CameraBus and ChipSharp.Components' Ov2640 on
/// its CameraModule pass on the ESP32-CAM, the board whose file says "camera": true (its OV2640 on I2S0), at the pins of its
/// "camera.*" functions; every other target refuses each use with the words of docs/hardware/camera-bus.md; a build for the
/// interpreter refuses it as the native code's only; a constant pin not the line's is refused naming the line; what the
/// camera takes is refused to the rest of the program (I2S bus 0, the camera's register bus, GPIO 0, its XCLK); a program that
/// uses Wifi has no camera's bus; and an interrupt handler cannot use it.
/// </summary>
public sealed class CameraBusCheckTests
{
    private const string Target = "esp32-cam";

    private const string NoCameraHint = "Build the program for the AI-Thinker ESP32-CAM, the one board that has it so far: -t " +
        "esp32-cam (docs/hardware/camera-bus.md).";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static string Program(string xclk = "0", string more = "") => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Frame = new byte[1024];
            static volatile int got;

            static void Main()
            {
                got = CameraBus.Open({{xclk}}, 22, 25, 23, 5, 18, 19, 21, 36, 39, 34, 35, 20_000_000);
                got = (int)CameraBus.Capture(Frame, out var length, 500) + length;
                CameraBus.Close();
                {{more}}
            }
        }
        """;

    private const string Snapshot = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                var camera = new Ov2640(CameraModule.Esp32Cam, Ov2640Size.Qvga, compression: 12);
                var picture = Buffer(32_768);
                if (camera.Open() && camera.Capture(picture, out var length))
                {
                    Console.WriteLine(length);
                }
                else
                {
                    Console.WriteLine((int)camera.Error);
                }

                camera.Close();
            }

            static byte[] Buffer(int size) => new byte[size];
        }
        """;

    private static AnalysisResult Check(string source, string target, string? engine = null) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load(target), engine);

    private static AnalysisResult CheckWithComponents(string source, string target) =>
        WholeProgramPass.Check(IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly],
            "Snapshot"), "Snapshot.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]), Targets.Load(target));

    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;

    [Fact]
    public void The_ESP32_CAM_lets_a_program_use_the_camera_on_its_pins_and_through_an_Ov2640()
    {
        var target = Targets.Load(Target);
        Assert.True(target.HasCapability("camera"));
        Assert.Equal("0", target.Settings["camera"]!["i2s"]!.ToString());

        Assert.True(Check(Program(), Target).IsSupported, Check(Program(), Target).Summary);
        var snapshot = CheckWithComponents(Snapshot, Target);
        Assert.True(snapshot.IsSupported, snapshot.Summary);
        // without a target, a program may use a camera
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Program())).IsSupported);
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("host")]
    public void Every_other_target_refuses_each_use_naming_the_ESP32_CAM(string target)
    {
        Assert.False(Targets.Load(target).HasCapability("camera"));

        var line = Line(Check(Program(), target), "CameraBus (the Ov2640's bus)");

        Assert.StartsWith("ChipSharp.Hardware.CameraBus (the Ov2640's bus) needs a chip whose camera bus ChipSharp drives, on a board " +
            $"with a camera, and the target '{target}' has none (no \"camera\": true in its file): 3 places in Program.Main", line);
        Assert.EndsWith(NoCameraHint, line);

        // a program that uses an Ov2640 is refused at its own use of the camera (CameraModule.Esp32Cam), not inside the part
        var part = Line(CheckWithComponents(Snapshot, target), "CameraBus (the Ov2640's bus)");
        Assert.Contains("(no \"camera\": true in its file): 1 place in Program.Main", part, StringComparison.Ordinal);
        Assert.DoesNotContain("Ov2640Core", part, StringComparison.Ordinal);
    }

    [Fact]
    public void A_build_for_the_interpreter_refuses_the_camera_as_the_native_codes_only()
    {
        var line = Line(Check(Program(), Target, "interpreter"), "native code's only");

        Assert.StartsWith("ChipSharp.Hardware.CameraBus is the native code's only, and this build of the target 'esp32-cam' is for the " +
            "interpreter: 3 places in Program.Main", line);
        Assert.EndsWith("Build the program to native code (--engine native, the default).", line);
        Assert.True(Check(Program(), Target, "native").IsSupported);
    }

    [Fact]
    public void A_constant_pin_that_is_not_its_lines_is_refused_naming_the_line()
    {
        var line = Line(Check(Program(xclk: "4"), Target), "cannot be the camera's XCLK");

        Assert.Contains("cannot be the camera's XCLK on the target 'esp32-cam'", line, StringComparison.Ordinal);
        Assert.Contains("The camera's XCLK can be", line, StringComparison.Ordinal);

        // a pin that is no constant is the runtime's to check
        Assert.True(Check(Program(xclk: "Environment.TickCount > 0 ? 0 : 4"), Target).IsSupported);
    }

    [Fact]
    public void What_the_camera_takes_is_refused_to_the_rest_of_the_program()
    {
        // I2S bus 0, the camera's
        var i2s = Line(Check(Program(more: "I2s.Open(0, 14, 15, -1, 13, 16_000, 16, I2sChannels.Stereo);"), Target), "I2S bus 0");
        Assert.StartsWith("I2S bus 0 (I2s.Open's bus) is the camera's bus on the target 'esp32-cam', and this program uses the camera", i2s);
        Assert.EndsWith("The camera takes the whole of I2S bus 0: use I2S bus 1 for sound beside it.", i2s);

        // GPIO 0, its XCLK, as a plain pin
        var pin = Line(Check(Program(more: "Pin.Output(0);"), Target), "the camera's XCLK on the target");
        Assert.Contains("is the camera's XCLK on the target 'esp32-cam', and this program uses the camera", pin, StringComparison.Ordinal);
        Assert.EndsWith("Any other use of the pin takes the line from the camera: use another pin.", pin);

        // the I2C bus a CameraModule keeps for the camera's registers
        const string Module = """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    var camera = new Ov2640(new CameraModule(0, 22, 25, 23, 5, 18, 19, 21, 36, 39, 34, 35, 26, 27, 32, i2cBus: 1));
                    camera.Open();
                    I2c.Open(1, 14, 15, 100_000);
                }
            }
            """;
        var i2c = Line(CheckWithComponents(Module, Target), "I2C bus 1");
        Assert.StartsWith("I2C bus 1 (I2c.Open's bus) is the one the camera's registers are on (CameraModule's i2cBus), and this " +
            "program uses the camera", i2c);
        Assert.EndsWith("The camera keeps that bus: use I2C bus 0 for other parts, or make the CameraModule with the other i2cBus.", i2c);
    }

    [Fact]
    public void A_program_that_uses_Wifi_has_no_camera_bus_and_a_handler_cannot_use_the_camera()
    {
        var wifi = Line(Check(Program(more: "Wifi.Connect(\"MyNetwork\", \"password\", 10_000);"), Target), "camera bus yet");
        Assert.Contains("is not in a program that uses Wifi on 'esp32-cam' yet: such a program is built with ESP-IDF, and ChipSharp's " +
            "runtime there has no camera bus yet", wifi, StringComparison.Ordinal);

        const string InHandler = """
            using ChipSharp.Hardware;

            class Program
            {
                static readonly byte[] Frame = new byte[64];
                static volatile int got;

                static void Main()
                {
                    CameraBus.Open(0, 22, 25, 23, 5, 18, 19, 21, 36, 39, 34, 35, 20_000_000);
                    Timing.EveryMilliseconds(100);
                }

                [Interrupt(Event.Timer)]
                static void Tick() => got = (int)CameraBus.Capture(Frame, out _, 10);
            }
            """;

        var line = Line(Check(InHandler, Target), "interrupt handler");
        Assert.StartsWith("an interrupt handler cannot use the camera (CameraBus's members, an Ov2640)", line);
        Assert.EndsWith("They wait for a whole picture: set a static volatile field in the handler and use the camera in Main.", line);
    }

    [Fact]
    public void The_ESP32s_ESP_IDF_build_says_it_has_no_camera_and_the_contract_keeps_it_from_the_interpreter()
    {
        foreach (var board in (string[])["esp32-cam", "esp32-devkitc"])
        {
            var target = Targets.Load(board);
            var espIdf = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);
            Assert.False(espIdf.HasCapability("camera"));
        }

        var camera = HardwareContract.Functions.Where(function => function.Section == "Camera bus").ToList();
        Assert.Equal(["CameraBusOpen", "CameraBusClose", "CameraBusCapture", "CameraBusLength"],
            camera.Select(function => function.Name[HardwareContract.RuntimePrefix.Length..]));
        Assert.All(camera, function => Assert.False(function.Interpreter));
        Assert.All(camera, function => Assert.Equal("camera", function.Guard));
    }
}
