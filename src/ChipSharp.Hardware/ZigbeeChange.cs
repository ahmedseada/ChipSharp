namespace ChipSharp.Hardware;

/// <summary>
/// A value the network changed (<see cref="Zigbee.TryReadChange"/>): someone switched the light on, or dimmed it. The program
/// makes it so: it drives the pin, the network knows already.
/// </summary>
public readonly struct ZigbeeChange
{
    internal ZigbeeChange(int device, ZigbeeAttribute attribute, int value)
    {
        Device = device;
        Attribute = attribute;
        Value = value;
    }

    /// <summary>The device's number, which <see cref="Zigbee.AddDevice"/> gave.</summary>
    public int Device { get; }

    /// <summary>Which of its values.</summary>
    public ZigbeeAttribute Attribute { get; }

    /// <summary>What it is now, in the attribute's own unit: 0 or 1 for <see cref="ZigbeeAttribute.OnOff"/>.</summary>
    public int Value { get; }
}
