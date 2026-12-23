namespace ChipSharp.Hardware;

/// <summary>
/// Why a call of <see cref="ThreadNetwork"/> was false, or <see cref="ThreadNetwork.Export"/> 0
/// (<see cref="ThreadNetwork.Error"/>). <see cref="None"/> after a call that did what it was asked.
/// </summary>
public enum ThreadError : byte
{
    /// <summary>Nothing went wrong: the last call did what it was asked.</summary>
    None = 0,

    /// <summary>The time ran out first: nobody of the network was in reach, nobody let the board in, or none came to be let in.</summary>
    Timeout = 1,

    /// <summary>The board keeps no network yet (Join, AddWithCode, Export): Create, Import or JoinWithCode gives it one.</summary>
    NoNetwork = 2,

    /// <summary>The board keeps a network already (Create, Import, JoinWithCode): <see cref="ThreadNetwork.Forget"/> it first.</summary>
    AlreadyHasNetwork = 3,

    /// <summary>The text is no Thread network's credentials, or not all of them (Import).</summary>
    BadCredentials = 4,

    /// <summary>The text is no joining code: 6 to 32 letters and digits, without I, O, Q and Z (JoinWithCode, AddWithCode).</summary>
    BadCode = 5,

    /// <summary>
    /// The network was found and did not take the code (JoinWithCode), or a board came with another code than this one, or was
    /// lost halfway (AddWithCode).
    /// </summary>
    CodeRefused = 6,

    /// <summary>The board is not in the network now (AddWithCode, Send).</summary>
    NotConnected = 7,

    /// <summary>Another part of the board uses the port (Open): Thread itself uses a few.</summary>
    InUse = 8,

    /// <summary>
    /// No memory for the message right now (Send): too many wait to go out. Or another board, or an app, is adding boards to the
    /// network (AddWithCode): one at a time can. Try again a little later.
    /// </summary>
    Busy = 9,

    /// <summary>Something else went wrong, which the radio or its stack did not say.</summary>
    Failed = 10,
}
