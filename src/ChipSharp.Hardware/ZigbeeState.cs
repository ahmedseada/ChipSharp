namespace ChipSharp.Hardware;

/// <summary>Whether a board is in its Zigbee network now (<see cref="Zigbee.State"/>).</summary>
public enum ZigbeeState
{
    /// <summary>
    /// The radio is off: before Join, after <see cref="Zigbee.Leave"/>, and after the network removed the board
    /// (<see cref="Zigbee.HasNetwork"/> is false then).
    /// </summary>
    Off = 0,

    /// <summary>Not in a network, and looking for it: nobody of it is in reach yet, or the board's parent went away.</summary>
    Searching = 1,

    /// <summary>In the network.</summary>
    Connected = 2,
}
