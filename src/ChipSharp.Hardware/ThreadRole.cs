namespace ChipSharp.Hardware;

/// <summary>What a board does in a Thread network (<see cref="ThreadNetwork.Join"/>): how much it listens, and whether it helps others.</summary>
public enum ThreadRole
{
    /// <summary>
    /// Its radio is off most of the time, and it asks its parent (a router) every 3 seconds what came for it: the least
    /// power, for a battery. Messages reach it that late, and those to <see cref="Ipv6Address.AllNodes"/> not at all.
    /// </summary>
    SleepyEndDevice = 0,

    /// <summary>Its radio is always on, and it talks through its parent. It passes nothing on for others.</summary>
    EndDevice = 1,

    /// <summary>
    /// Its radio is always on, and it passes other boards' messages on when the network wants another router (the network
    /// decides, so it may be a <see cref="ThreadNetworkState.Child"/> for a while, or stay one). With no other board in reach it
    /// leads the network by itself. For a board with a power supply.
    /// </summary>
    Router = 2,
}
