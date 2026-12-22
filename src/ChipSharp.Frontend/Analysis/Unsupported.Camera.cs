using ChipSharp.Abstractions;

namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of a camera's bus (see <see cref="CameraBusRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A use of ChipSharp.Hardware.CameraBus, or of the parts over it, on a target without a camera's bus (no
    /// <c>"camera": true</c> in its file): "the target 'pico' has none".
    /// </summary>
    public static Unsupported NoCamera(string target) => Rule(
        "ChipSharp.Hardware.CameraBus (the Ov2640's bus) needs a chip whose camera bus ChipSharp drives, on a board with a " +
        $"camera, and the target '{target}' has none (no \"camera\": true in its file)",
        "Build the program for the AI-Thinker ESP32-CAM, the one board that has it so far: -t esp32-cam " +
        "(docs/hardware/camera-bus.md).");

    /// <summary>A use of the camera's bus in a build for the interpreter, which keeps the hardware functions it had.</summary>
    public static Unsupported CameraInterpreted(string target) => Rule(
        $"ChipSharp.Hardware.CameraBus is the native code's only, and this build of the target '{target}' is for the " +
        "interpreter",
        "Build the program to native code (--engine native, the default).");

    /// <summary>
    /// I2s.Open of the I2S bus that the camera's bus is on, in a program that uses the camera: the ESP32's I2S0, by the
    /// target's <c>"camera.i2s"</c>.
    /// </summary>
    public static Unsupported I2sBesideCamera(string target, int bus) => Rule(
        $"I2S bus {bus} (I2s.Open's bus) is the camera's bus on the target '{target}', and this program uses the camera",
        $"The camera takes the whole of I2S bus {bus}: use I2S bus {(bus == 0 ? 1 : 0)} for sound beside it.");

    /// <summary>I2c.Open or I2cTarget.Open of the I2C bus a CameraModule of the same program keeps for the camera's registers.</summary>
    public static Unsupported I2cBesideCamera(string type, int bus) => Rule(
        $"I2C bus {bus} ({type}.Open's bus) is the one the camera's registers are on (CameraModule's i2cBus), and this " +
        "program uses the camera",
        $"The camera keeps that bus: use I2C bus {(bus == 0 ? 1 : 0)} for other parts, or make the CameraModule with the " +
        "other i2cBus.");

    /// <summary>A pin of one of the camera's lines, given to another class in a program that uses the camera.</summary>
    public static Unsupported PinBesideCamera(TargetDescription target, int pin, string role) => Rule(
        $"{PinNames.Of(target, pin)} is {role} on the target '{target.Name}', and this program uses the camera",
        "Any other use of the pin takes the line from the camera: use another pin.");
}
