namespace ChipSharp.Hardware;

/// <summary>
/// Why a call of <see cref="Zigbee"/> was false (<see cref="Zigbee.Error"/>). <see cref="None"/> after a call that did what it
/// was asked.
/// </summary>
public enum ZigbeeError : byte
{
    /// <summary>Nothing went wrong: the last call did what it was asked.</summary>
    None = 0,

    /// <summary>The time ran out first: no network was in reach, or none let the board in.</summary>
    Timeout = 1,

    /// <summary>The board keeps a network already (JoinWithCode): <see cref="Zigbee.Forget"/> it first.</summary>
    AlreadyHasNetwork = 2,

    /// <summary>
    /// The text is no install code, or one with a typing mistake: 16, 20, 28 or 36 hex digits, whose last four are a checksum
    /// of the others (JoinWithCode).
    /// </summary>
    BadCode = 3,

    /// <summary>A network was found and did not take the code (JoinWithCode).</summary>
    CodeRefused = 4,

    /// <summary>The board is not in a network now (Report), or its network removed it (Join).</summary>
    NotConnected = 5,

    /// <summary>No memory for the message right now (Report). Report the value again a little later.</summary>
    Busy = 6,

    /// <summary>Something else went wrong, which the radio or its stack did not say.</summary>
    Failed = 7,
}
