using System.Globalization;

namespace ChipSharp.Frontend.Analysis;

/// <summary>What a program may not do with I2cTarget and SpiPeripheral (see <see cref="DeviceModeRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>A use of I2cTarget (or SpiPeripheral) on a target whose runtime cannot be another chip's device.</summary>
    /// <param name="type">The class, "I2cTarget" or "SpiPeripheral".</param>
    /// <param name="bus">The bus as people write it, "I2C" or "SPI".</param>
    /// <param name="capability">The capability, e.g. "i2cTarget".</param>
    /// <param name="target">The target's name.</param>
    /// <param name="controls">True when the target has the bus as its controller (I2c or Spi).</param>
    /// <param name="why">The reason, and what to do instead, from the target's file; null for the general advice.</param>
    public static Unsupported NoDeviceMode(string type, string bus, string capability, string target, bool controls,
        string? why) => Rule(
        $"ChipSharp.Hardware.{type} makes the chip a device on another chip's {bus} bus, which ChipSharp does not do on the " +
        $"target '{target}' (no \"{capability}\" in its file)",
        why ?? $"Build the program for a chip that has it: docs/hardware/{(bus == "I2C" ? "i2c-target" : "spi-peripheral")}.md lists " +
        $"them, the Pico among them.{(controls ? $" '{target}' can be the bus's controller, with {(bus == "I2C" ? "I2c" : "Spi")}: the " +
        "other board is the device then." : "")}");

    /// <summary>
    /// A use of I2cTarget or SpiPeripheral (<paramref name="type"/>) in a build for the interpreter, which keeps the hardware
    /// functions it had: device mode is the native code's only.
    /// </summary>
    public static Unsupported DeviceModeInterpreted(string type, string target) => Rule(
        $"ChipSharp.Hardware.{type} is the native code's only, and this build of the target '{target}' is for the " +
        "interpreter",
        "Build the program to native code (--engine native, the default).");

    /// <summary>A constant address of I2cTarget.Open's that the I2C bus reserves, or that does not exist.</summary>
    public static Unsupported TargetAddress(int address, int lowest, int highest) => Rule(
        $"{Number(address)} is not an address an I2C target can have (I2cTarget.Open's address)",
        $"Take one from {Number(lowest)} to {Number(highest)}: the I2C bus reserves the others for itself. No other device on " +
        "the bus may have it (I2c.Scan on the controller lists them).");

    /// <summary>A constant mode of SpiPeripheral.Open's that the chip's controller does not do as a peripheral.</summary>
    public static Unsupported PeripheralMode(int mode, IReadOnlyList<int> modes, string target) => Rule(
        $"the target '{target}' cannot be an SPI peripheral in mode {Number(mode)} (SpiPeripheral.Open's mode)",
        $"Use mode {string.Join(" or ", modes.Select(Number))}, and the same one on the controller " +
        $"(Spi.Open's mode): in the others this chip takes one byte per select, and loses the rest of a transfer.");

    /// <summary>A buffer of Open's that is not memory for as long as the program runs.</summary>
    /// <param name="type">The class, "I2cTarget" or "SpiPeripheral".</param>
    /// <param name="parameter">Open's parameter, "received" or "reply".</param>
    public static Unsupported DeviceBuffer(string type, string parameter) => Rule(
        $"{type}.Open's {parameter} buffer must be a static readonly array",
        "The chip uses it from its interrupt long after Open has returned, so it must last as long as the program, and Open " +
        "must name it itself: static readonly byte[] " +
        $"{(parameter == "received" ? "Received" : "Prepared")} = new byte[32]; in the class, and {type}.Open(..., " +
        "Received, Prepared). A static Bytes32 works too; an array or stackalloc of a method, a parameter and an array field " +
        "without readonly do not.");

    /// <summary>One array given to Open as both buffers.</summary>
    public static Unsupported SameDeviceBuffer(string type, string field) => Rule(
        $"{type}.Open's received and reply are the same buffer, {field}",
        "What comes in would overwrite the reply on its way out: give it two, each as long as the longest message its way.");

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
}
