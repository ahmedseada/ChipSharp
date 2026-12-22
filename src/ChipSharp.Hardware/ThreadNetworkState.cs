namespace ChipSharp.Hardware;

/// <summary>What a board is in its Thread network now (<see cref="ThreadNetwork.State"/>).</summary>
/// <remarks>Not ThreadState: .NET has one of its own, in System.Threading, which a C# project imports by itself.</remarks>
public enum ThreadNetworkState
{
    /// <summary>The radio is off: before Join or Create, and after <see cref="ThreadNetwork.Leave"/>.</summary>
    Off = 0,

    /// <summary>Not in the network, and looking for it: nobody of it is in reach yet, or the board's parent went away.</summary>
    Searching = 1,

    /// <summary>In the network, through its parent (a router).</summary>
    Child = 2,

    /// <summary>In the network, passing other boards' messages on.</summary>
    Router = 3,

    /// <summary>In the network, a router that also leads it: each network has one, which may change by itself.</summary>
    Leader = 4,
}
