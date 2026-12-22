namespace ChipSharp.Hardware;

/// <summary>
/// What a device of a Zigbee board is (<see cref="Zigbee.AddDevice"/>): Zigbee's own standard kinds, which a home's network
/// shows and switches as it does a bought one. Each has the values named here (<see cref="ZigbeeAttribute"/>).
/// </summary>
public enum ZigbeeDevice
{
    /// <summary>A light that is on or off: <see cref="ZigbeeAttribute.OnOff"/>.</summary>
    OnOffLight = 0,

    /// <summary>A light with a brightness: <see cref="ZigbeeAttribute.OnOff"/> and <see cref="ZigbeeAttribute.Level"/>.</summary>
    DimmableLight = 1,

    /// <summary>A socket or a relay: <see cref="ZigbeeAttribute.OnOff"/>.</summary>
    Outlet = 2,

    /// <summary>A thermometer: <see cref="ZigbeeAttribute.Temperature"/>.</summary>
    TemperatureSensor = 3,
}
