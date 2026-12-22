namespace ChipSharp.Hardware;

/// <summary>
/// What a board does in a Zigbee network (<see cref="Zigbee.Join"/>): how much it listens, and whether it helps others.
/// </summary>
public enum ZigbeeRole
{
    /// <summary>
    /// Its radio is off most of the time, and it asks its parent (a router) now and then what came for it: the least power,
    /// for a battery. What the network changes reaches it late.
    /// </summary>
    SleepyEndDevice = 0,

    /// <summary>Its radio is always on, and it talks through its parent. It passes nothing on for others.</summary>
    EndDevice = 1,

    /// <summary>Its radio is always on, and it passes other boards' messages on. For a board with a power supply.</summary>
    Router = 2,
}
