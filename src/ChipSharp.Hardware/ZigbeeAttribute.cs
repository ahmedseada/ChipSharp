namespace ChipSharp.Hardware;

/// <summary>
/// A value of a Zigbee device, which the network can read and, for some, change: what <see cref="Zigbee.Report"/> tells the
/// network and <see cref="ZigbeeChange.Attribute"/> the program. Always a whole number.
/// </summary>
public enum ZigbeeAttribute
{
    /// <summary>1 while the device is on, 0 while it is off.</summary>
    OnOff = 0,

    /// <summary>A light's brightness, 0 to 254 (the brightest).</summary>
    Level = 1,

    /// <summary>
    /// A temperature in hundredths of a degree Celsius: 2150 is 21.5 °C. From -27315 to 32767. The network only reads it.
    /// </summary>
    Temperature = 2,
}
