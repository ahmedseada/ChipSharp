namespace ChipSharp.Hardware;

/// <summary>
/// Why a call of <see cref="Net"/> did not do what it was asked (<see cref="Net.Error"/>): it returned -1, 0 or
/// <see cref="IpAddress.None"/>, or false, and this says why. <see cref="None"/> after a call that did.
/// </summary>
/// <remarks>
/// The same numbers, 0 to 10, in every runtime and in an ESP-AT modem's driver, so a program that prints or keeps one
/// means the same thing on each.
/// </remarks>
public enum NetError : byte
{
    /// <summary>Nothing went wrong: the last call did what it was asked.</summary>
    None = 0,

    /// <summary>The time ran out first: no answer, no connection, no bytes, no datagram within the timeout.</summary>
    Timeout = 1,

    /// <summary>No such name: the name server answered that the host does not exist.</summary>
    NotFound = 2,

    /// <summary>The host answered that nothing listens on that port (a TCP reset to the connect).</summary>
    Refused = 3,

    /// <summary>No route to the host or its network.</summary>
    Unreachable = 4,

    /// <summary>The connection has ended: the peer closed it and every byte it sent was read, or it was reset.</summary>
    Closed = 5,

    /// <summary>There is no network yet: not joined (Wifi.Connect), or the network not started.</summary>
    NoNetwork = 6,

    /// <summary>Every socket is in use (<see cref="Net.MaxSockets"/>): close one first.</summary>
    NoSocket = 7,

    /// <summary>The port is in use by another socket or program.</summary>
    InUse = 8,

    /// <summary>The network part cannot do it (an ESP-AT modem's second listener, say).</summary>
    NotSupported = 9,

    /// <summary>Something else went wrong, which the stack or the modem did not say.</summary>
    Failed = 10,
}
