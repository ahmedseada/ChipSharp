namespace ChipSharp.Components;

/// <summary>
/// The address pins of an I2C chip that has several (A0, A1, A2, ...), each wired high (to VCC) or low (to GND): the
/// pins named here are the high ones, combined with |, and every pin not named is low. A part that takes them adds them
/// to its chip's first address, as its datasheet's address table does: <c>new Pcf8574(bus: 0, AddressPins.A0)</c> is
/// the PCF8574 with A0 high and A1, A2 low, <c>new Mcp23017(bus: 0, AddressPins.A0 | AddressPins.A2)</c> the MCP23017
/// with A0 and A2 high.
/// </summary>
/// <remarks>
/// The parts that take them, and the pins each has: <see cref="Pcf8574"/> (A0 to A2), <see cref="Mcp23017"/> (A0 to
/// A2), <see cref="At24c"/> (A0 to A2), <see cref="I2cMux"/> (A0 to A2), <see cref="Pca9685"/> (A0 to A5),
/// <see cref="Lm75"/>, <see cref="Mcp9808"/> and <see cref="Pcf8575"/> (A0 to A2) and <see cref="Mcp4725"/> (A0). A pin the
/// chip does not have adds nothing to its address. A breakout board often pulls its pins to one side with resistors and
/// has pads or jumpers to change them; its silkscreen says which way.
/// </remarks>
[Flags]
public enum AddressPins
{
    /// <summary>Every address pin low: the chip's first address.</summary>
    None = 0,

    /// <summary>A0 high: bit 0 of the address.</summary>
    A0 = 1,

    /// <summary>A1 high: bit 1 of the address.</summary>
    A1 = 2,

    /// <summary>A2 high: bit 2 of the address.</summary>
    A2 = 4,

    /// <summary>A3 high: bit 3 of the address (the PCA9685's).</summary>
    A3 = 8,

    /// <summary>A4 high: bit 4 of the address (the PCA9685's).</summary>
    A4 = 16,

    /// <summary>A5 high: bit 5 of the address (the PCA9685's).</summary>
    A5 = 32,
}
