namespace ChipSharp.Hardware;

/// <summary>
/// Thread: a mesh of small devices over an IEEE 802.15.4 radio (Zigbee's), with IPv6 and no Wi-Fi. Boards pass messages on
/// for each other, so the network reaches further than one radio does, and a board on a battery may sleep most of the time.
/// <code>
/// if (!ThreadNetwork.HasNetwork)
///     ThreadNetwork.Create("Workshop");               // the first board: makes the network and its keys, and keeps them
/// else
///     ThreadNetwork.Join(ThreadRole.Router);          // after a restart: the network it keeps
///
/// ThreadNetwork.Open(5683);                           // the UDP port to listen on
/// ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, "on"u8);
///
/// Span&lt;byte&gt; message = stackalloc byte[32];
/// var count = ThreadNetwork.Receive(message, out var from);   // the oldest message that came; -1 when none waits
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Where it runs</b>: on the ESP32-C6 through ESP-IDF's OpenThread (a program that uses ThreadNetwork is built as an
/// ESP-IDF app by itself) and on the nRF52840 through OpenThread's own sources, each on the chip's own radio and neither yet
/// tried on a real board; and on the PC (<c>-t host</c> and
/// <c>host-c</c>, on Windows and on Linux) as a stand-in: nothing is on the air, a script plays the network (the environment
/// variable <c>CHIPSHARP_THREAD_SCRIPT</c>) and a trace says what the program and the network did
/// (<c>CHIPSHARP_THREAD_TRACE</c>). <c>chipsharp check</c> refuses ThreadNetwork on every other target and says why
/// (docs/hardware/thread.md).
/// </para>
/// <para>
/// <b>The network's keys never belong in a program's source.</b> <see cref="Create"/> makes them on the board,
/// <see cref="Import"/> takes them as text someone types or pastes in once, and <see cref="JoinWithCode"/> takes the code on
/// a device's label, which another board gives <see cref="AddWithCode"/>. The board keeps them, so each is needed once:
/// <see cref="HasNetwork"/> is true after a restart. <c>chipsharp check</c> warns where Import, JoinWithCode or AddWithCode
/// gets a text written in the program. Whoever has the credentials can join the network, read every message in it and send
/// any: treat them as a password. The flash they are kept in is not encrypted, so whoever holds the board can read them.
/// </para>
/// <para>
/// A board keeps one network and opens one UDP port. Messages that come wait in a small queue (2 KB: each takes its bytes and
/// 20 more) until the program reads them; when it is full the oldest go. UDP says nothing about whether a message arrived:
/// let the other board answer when that matters. Every member uses Thread's own software, which runs beside the program, so
/// an interrupt handler calls none of them. Native code only: a program built for the interpreter cannot use it. Nothing
/// allocates.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class ThreadNetwork
{
    /// <summary>The most characters a network's credentials take as text: the room <see cref="Export"/> needs.</summary>
    public const int MaxCredentials = 508;

    /// <summary>
    /// The most bytes <see cref="Send"/> takes, to one board or to all of them. A short message goes further: the radio's
    /// frames have 127 bytes, headers included, a longer message goes out in pieces, and it is lost when one of them is.
    /// </summary>
    public const int MaxMessage = 1224;

    /// <summary>
    /// True when the board keeps a network's credentials, from <see cref="Create"/>, <see cref="Import"/> or
    /// <see cref="JoinWithCode"/>, in this run or before the last restart: <see cref="Join"/> then joins it.
    /// </summary>
    public static bool HasNetwork => throw ChipOnly.Method("ThreadNetwork.HasNetwork");

    /// <summary>
    /// Makes a new network named <paramref name="name"/>, with keys from the chip's random generator, keeps it and starts it,
    /// this board leading: true once it runs. Other boards get into it with the text of <see cref="Export"/>.
    /// </summary>
    /// <remarks>
    /// False, and nothing changes, when the board keeps a network already (<see cref="ThreadError.AlreadyHasNetwork"/>), so a
    /// restart never replaces it: <see cref="Forget"/> it first to make another. False too when it does not run within
    /// <paramref name="timeoutMilliseconds"/> (30 seconds, unless the call says); the network is made and kept all the same,
    /// and the board goes on starting it. A name has 1 to 16 bytes of UTF-8 and a timeout is above 0, or the program stops
    /// with an <see cref="ArgumentException"/>'s message.
    /// </remarks>
    public static bool Create(string name, int timeoutMilliseconds = 30_000) => throw ChipOnly.Method("ThreadNetwork.Create");

    /// <summary>
    /// Joins the network the board keeps, as <paramref name="role"/> (an end device, unless the call says), and waits for it at
    /// most <paramref name="timeoutMilliseconds"/> (60 seconds, unless the call says): true once the board is in it. Again, with
    /// another role, changes the role.
    /// </summary>
    /// <remarks>
    /// False when the board keeps none (<see cref="ThreadError.NoNetwork"/>), and when the time ran out
    /// (<see cref="ThreadError.Timeout"/>): it then goes on looking, <see cref="IsConnected"/> says when it is in, and another
    /// Join waits on. When the board loses the network later it looks for it again by itself. A timeout of 0 or less stops the
    /// program with an <see cref="ArgumentOutOfRangeException"/>'s message.
    /// </remarks>
    public static bool Join(ThreadRole role = ThreadRole.EndDevice, int timeoutMilliseconds = 60_000) =>
        throw ChipOnly.Method("ThreadNetwork.Join");

    /// <summary>
    /// Joins a network that lets this board in by its joining code (6 to 32 letters and digits, without I, O, Q and Z; lower
    /// case is taken as upper case): someone gives the network the same code meanwhile, another board with
    /// <see cref="AddWithCode"/> or a border router's app. The board keeps the credentials it gets, and is in the network when this is true; after a restart <see cref="Join"/> is enough.
    /// </summary>
    /// <remarks>
    /// Read the code from where each board has its own, typed in once, and not from the program's source. False, with
    /// <see cref="Error"/>: <see cref="ThreadError.AlreadyHasNetwork"/>, <see cref="ThreadError.BadCode"/>,
    /// <see cref="ThreadError.CodeRefused"/>, or <see cref="ThreadError.Timeout"/> when nobody let the board in within
    /// <paramref name="timeoutMilliseconds"/> (60 seconds, unless the call says), or when it was let in and the time was over
    /// before it joined: then it keeps the network and Join is the call to make. A timeout of 0 or less stops the program with
    /// an <see cref="ArgumentOutOfRangeException"/>'s message.
    /// </remarks>
    public static bool JoinWithCode(ReadOnlySpan<char> code, ThreadRole role = ThreadRole.EndDevice,
        int timeoutMilliseconds = 60_000) => throw ChipOnly.Method("ThreadNetwork.JoinWithCode");

    /// <summary>
    /// Lets one board into the network this board is in, by its joining code: the other board calls <see cref="JoinWithCode"/>
    /// with the same code meanwhile (the same letters and digits as there). True once it has the network's credentials, which it
    /// keeps; whether it then got into the network, its own JoinWithCode says.
    /// </summary>
    /// <remarks>
    /// Nobody gets in before the call or after it, and each call lets one board in: call it again for the next. Any member can,
    /// an end device too. The code never goes over the air; read it in once, and not from the program's source. False, with
    /// <see cref="Error"/>: <see cref="ThreadError.NoNetwork"/> or <see cref="ThreadError.NotConnected"/> when this board is in
    /// none (Create or Join comes first), <see cref="ThreadError.BadCode"/>, <see cref="ThreadError.Busy"/> when another board or
    /// an app is adding boards to the network now (one at a time can), and after <paramref name="timeoutMilliseconds"/> (two
    /// minutes, unless the call says: time to go to the other board) <see cref="ThreadError.CodeRefused"/> when a board came with
    /// another code, or <see cref="ThreadError.Timeout"/> when none came. The program waits here meanwhile, and messages that
    /// come wait for it. A timeout of 0 or less stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message.
    /// </remarks>
    public static bool AddWithCode(ReadOnlySpan<char> code, int timeoutMilliseconds = 120_000) =>
        throw ChipOnly.Method("ThreadNetwork.AddWithCode");

    /// <summary>
    /// Keeps the network whose credentials are <paramref name="credentials"/>, the text another board's <see cref="Export"/> or a
    /// border router gives (its active operational dataset, in hex digits): true once kept; <see cref="Join"/> then joins it.
    /// Spaces and line ends around the text are ignored.
    /// </summary>
    /// <remarks>
    /// False, and nothing is kept, when the board keeps a network already (<see cref="ThreadError.AlreadyHasNetwork"/>:
    /// <see cref="Forget"/> it first), or the text is not a network's credentials (<see cref="ThreadError.BadCredentials"/>).
    /// </remarks>
    public static bool Import(ReadOnlySpan<char> credentials) => throw ChipOnly.Method("ThreadNetwork.Import");

    /// <summary>
    /// Writes the credentials of the network the board keeps into <paramref name="credentials"/>, as the text
    /// <see cref="Import"/> takes: how many characters, or 0 when it keeps none. They hold the network's key: show them only to
    /// someone who may join.
    /// </summary>
    /// <remarks>
    /// The span has room for <see cref="MaxCredentials"/> characters, or the program stops with an
    /// <see cref="ArgumentException"/>'s message, however long this network's are.
    /// </remarks>
    public static int Export(Span<char> credentials) => throw ChipOnly.Method("ThreadNetwork.Export");

    /// <summary>Leaves the network and forgets its credentials for good: <see cref="HasNetwork"/> is false from then on.</summary>
    public static void Forget() => throw ChipOnly.Method("ThreadNetwork.Forget");

    /// <summary>
    /// Leaves the network and turns the radio off; its credentials stay, so <see cref="Join"/> comes back. An open port stays
    /// open, and messages waiting stay.
    /// </summary>
    public static void Leave() => throw ChipOnly.Method("ThreadNetwork.Leave");

    /// <summary>What the board is in the network now.</summary>
    public static ThreadNetworkState State => throw ChipOnly.Method("ThreadNetwork.State");

    /// <summary>
    /// True while the board is in the network: a child, a router or its leader. A board that leads a network alone is in it too.
    /// </summary>
    public static bool IsConnected => throw ChipOnly.Method("ThreadNetwork.IsConnected");

    /// <summary>
    /// This board's own address in the network, which other boards send to; <see cref="Ipv6Address.None"/> while it is not
    /// connected. It stays the same in the same network, wherever in the mesh the board is.
    /// </summary>
    public static Ipv6Address Address => throw ChipOnly.Method("ThreadNetwork.Address");

    /// <summary>
    /// Opens the UDP port <paramref name="port"/> (1 to 65535): messages to it are kept for <see cref="Receive(Span{byte}, out Ipv6Address)"/>
    /// from then on, and <see cref="Send"/> sends from it. Before or after joining. Again opens another one instead, and the
    /// messages waiting are dropped.
    /// </summary>
    /// <remarks>
    /// False when Thread itself uses the port (<see cref="ThreadError.InUse"/>), and then none is open. A port outside 1 to
    /// 65535 stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message.
    /// </remarks>
    public static bool Open(int port) => throw ChipOnly.Method("ThreadNetwork.Open");

    /// <summary>Closes the UDP port, and drops the messages waiting; nothing when none is open.</summary>
    public static void Close() => throw ChipOnly.Method("ThreadNetwork.Close");

    /// <summary>
    /// Sends <paramref name="data"/>, 0 to <see cref="MaxMessage"/> bytes, to the port <paramref name="port"/> of the board at
    /// <paramref name="to"/>, or of every board (<see cref="Ipv6Address.AllNodes"/>, <see cref="Ipv6Address.AllRouters"/>; this
    /// one does not get it): true once it is on its way. That says nothing about whether it arrived.
    /// </summary>
    /// <remarks>
    /// False when the board is not connected (<see cref="ThreadError.NotConnected"/>), or has no memory for it now
    /// (<see cref="ThreadError.Busy"/>). Before <see cref="Open"/> it stops the program with an
    /// <see cref="InvalidOperationException"/>'s message; so do a longer message, a port outside 1 to 65535 and the address
    /// <see cref="Ipv6Address.None"/>, with an <see cref="ArgumentException"/>'s.
    /// </remarks>
    public static bool Send(Ipv6Address to, int port, params ReadOnlySpan<byte> data) =>
        throw ChipOnly.Method("ThreadNetwork.Send");

    /// <summary>
    /// The oldest message that came, into <paramref name="buffer"/> (cut to its length, the rest of it dropped), and gone from
    /// the queue: how many bytes, with the board it came from in <paramref name="from"/>. -1 when none waits, and then
    /// <paramref name="from"/> is <see cref="Ipv6Address.None"/>; 0 is a message of no bytes. It does not wait.
    /// </summary>
    public static int Receive(Span<byte> buffer, out Ipv6Address from) => throw ChipOnly.Method("ThreadNetwork.Receive");

    /// <summary>
    /// <see cref="Receive(Span{byte}, out Ipv6Address)"/>, with the port it was sent from in <paramref name="port"/> too (0 when
    /// none waits): where to answer a device that sends from another port than it is reached at.
    /// </summary>
    public static int Receive(Span<byte> buffer, out Ipv6Address from, out int port) =>
        throw ChipOnly.Method("ThreadNetwork.Receive");

    /// <summary>
    /// Why the last call that can fail did (Create, Join, JoinWithCode, AddWithCode, Import, Export, Open, Send);
    /// <see cref="ThreadError.None"/> when it did what it was asked.
    /// </summary>
    public static ThreadError Error => throw ChipOnly.Method("ThreadNetwork.Error");
}
