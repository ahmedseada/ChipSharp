namespace ChipSharp.Hardware;

/// <summary>
/// Zigbee: this board as a device of a home's Zigbee network (a light, a socket, a thermometer), over an IEEE 802.15.4 radio.
/// The network switches it and reads it as it does a bought one.
/// <code>
/// var lamp = Zigbee.AddDevice(ZigbeeDevice.OnOffLight);
/// while (!Zigbee.Join())                              // the network the board keeps, or one that is open to new devices
///     Console.WriteLine($"no network yet: {Zigbee.Error}");
///
/// while (true)
/// {
///     if (Zigbee.TryReadChange(out var change))       // someone switched the lamp
///         Pin.Write(LedPin, change.Value != 0);
///     if (ButtonWasPressed())
///     {
///         lit = !lit;
///         Pin.Write(LedPin, lit);
///         Zigbee.Report(lamp, ZigbeeAttribute.OnOff, lit ? 1 : 0);    // and tell the network
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Where it runs</b>: the ESP32-C6, over its own radio (the program is built with ESP-IDF; not beside
/// <see cref="ThreadNetwork"/>, which needs the same radio); and the PC (<c>-t host</c> and <c>host-c</c>, on Windows and on
/// Linux), as a stand-in: nothing is on the air, a script plays the network (the environment variable
/// <c>CHIPSHARP_ZIGBEE_SCRIPT</c>) and a trace says what the program and the network did (<c>CHIPSHARP_ZIGBEE_TRACE</c>).
/// <c>chipsharp check</c> refuses Zigbee on every other target and says why (docs/hardware/zigbee.md).
/// </para>
/// <para>
/// <b>A board cannot make a Zigbee network</b>, only join one: something else runs it, such as a USB coordinator on a
/// computer or a smart home's hub.
/// </para>
/// <para>
/// <b>Prefer <see cref="JoinWithCode"/> to <see cref="Join"/> for a new network.</b> Without a code the network sends its key
/// to a new device under a key that everyone knows, so whoever listens at that moment has it. The install code never belongs
/// in a program's source: <see cref="CreateCode"/> makes one on the board. <c>chipsharp check</c> warns where JoinWithCode
/// gets a text written in the program. The board keeps the network and its key, so all this is needed once
/// (<see cref="HasNetwork"/>); the flash they are kept in is not encrypted, so whoever holds the board can read them.
/// </para>
/// <para>
/// A board keeps one network and has 1 to 8 devices. Every member uses Zigbee's own software, which runs beside the program,
/// so an interrupt handler calls none of them. Native code only: a program built for the interpreter cannot use it. Nothing
/// allocates.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Zigbee
{
    /// <summary>The characters of an install code from <see cref="CreateCode"/>: the room it needs.</summary>
    public const int CodeLength = 36;

    /// <summary>The most devices a board has (<see cref="AddDevice"/>).</summary>
    public const int MaxDevices = 8;

    /// <summary>
    /// Gives this board one more device of this <paramref name="kind"/>: its number, 1 for the first, 2 for the second and so
    /// on, the same after every restart when the program adds them in the same order.
    /// </summary>
    /// <remarks>
    /// Before the first <see cref="Join"/> or <see cref="JoinWithCode"/>: a network asks a board once what it is, when it joins.
    /// Later, or for a ninth device, it stops the program with an <see cref="InvalidOperationException"/>'s message.
    /// </remarks>
    public static int AddDevice(ZigbeeDevice kind) => throw ChipOnly.Method("Zigbee.AddDevice");

    /// <summary>
    /// True when the board keeps a network, from <see cref="Join"/> or <see cref="JoinWithCode"/>, in this run or before the
    /// last restart: <see cref="Join"/> then joins it. False again after <see cref="Forget"/>, and when the network removed
    /// the board.
    /// </summary>
    public static bool HasNetwork => throw ChipOnly.Method("Zigbee.HasNetwork");

    /// <summary>
    /// Joins the network the board keeps, as <paramref name="role"/> (an end device, unless the call says), and waits for it at
    /// most <paramref name="timeoutMilliseconds"/> (60 seconds, unless the call says): true once the board is in it. When it
    /// keeps none it looks for a network that is open to new devices, joins it and keeps it. Again, with another role, changes
    /// the role.
    /// </summary>
    /// <remarks>
    /// False when the time ran out (<see cref="ZigbeeError.Timeout"/>). A board that keeps a network then goes on looking for
    /// it, <see cref="IsConnected"/> says when it is in, and another Join waits on; one that keeps none stops looking, and its
    /// radio is off. When the board loses its network later it looks for it again by itself. With no device
    /// (<see cref="AddDevice"/>) it stops the program with an <see cref="InvalidOperationException"/>'s message, and with a
    /// timeout of 0 or less with an <see cref="ArgumentOutOfRangeException"/>'s.
    /// </remarks>
    public static bool Join(ZigbeeRole role = ZigbeeRole.EndDevice, int timeoutMilliseconds = 60_000) =>
        throw ChipOnly.Method("Zigbee.Join");

    /// <summary>
    /// Joins a network that knows this board's install code: whoever runs the network enters the code there, beside the board's
    /// <see cref="Address"/>. The code is 16, 20, 28 or 36 hex digits, either case, as printed on a device's label or made by
    /// <see cref="CreateCode"/>; spaces, hyphens and colons in it are skipped. The board keeps the network, and is in it when
    /// this is true; after a restart <see cref="Join"/> is enough.
    /// </summary>
    /// <remarks>
    /// Make the code on the board, or type it in once: it does not belong in the program's source. False, with
    /// <see cref="Error"/>: <see cref="ZigbeeError.AlreadyHasNetwork"/>, <see cref="ZigbeeError.BadCode"/> (its last four digits
    /// check the others, so a typing mistake is found before the radio is on), <see cref="ZigbeeError.CodeRefused"/>, or
    /// <see cref="ZigbeeError.Timeout"/> when no network let the board in within <paramref name="timeoutMilliseconds"/> (60
    /// seconds, unless the call says); the radio is off then. No device and a timeout of 0 or less stop the program, as in
    /// <see cref="Join"/>.
    /// </remarks>
    public static bool JoinWithCode(ReadOnlySpan<char> code, ZigbeeRole role = ZigbeeRole.EndDevice,
        int timeoutMilliseconds = 60_000) => throw ChipOnly.Method("Zigbee.JoinWithCode");

    /// <summary>
    /// Writes a new install code into <paramref name="code"/>, <see cref="CodeLength"/> hex digits from the chip's random
    /// generator, the last four of them a checksum: how many characters. Print it once with <see cref="Address"/>, for whoever
    /// runs the network to enter both, and give it to <see cref="JoinWithCode"/>. Nothing keeps it.
    /// </summary>
    /// <remarks>
    /// A shorter span stops the program with an <see cref="ArgumentException"/>'s message. On the PC the code is always the
    /// same one.
    /// </remarks>
    public static int CreateCode(Span<char> code) => throw ChipOnly.Method("Zigbee.CreateCode");

    /// <summary>This board's own address, which it has from the factory: the network knows the board by it.</summary>
    public static ZigbeeAddress Address => throw ChipOnly.Method("Zigbee.Address");

    /// <summary>Leaves the network and forgets it for good: <see cref="HasNetwork"/> is false from then on.</summary>
    public static void Forget() => throw ChipOnly.Method("Zigbee.Forget");

    /// <summary>
    /// Turns the radio off; the board keeps the network, so <see cref="Join"/> comes back. Its devices and their values stay.
    /// </summary>
    public static void Leave() => throw ChipOnly.Method("Zigbee.Leave");

    /// <summary>Whether the board is in its network now.</summary>
    public static ZigbeeState State => throw ChipOnly.Method("Zigbee.State");

    /// <summary>True while the board is in its network.</summary>
    public static bool IsConnected => throw ChipOnly.Method("Zigbee.IsConnected");

    /// <summary>
    /// Says what a value of a device is now: a measured temperature, or a lamp that was switched at the board itself. True once
    /// the news is on its way to the network. That says nothing about whether it arrived.
    /// </summary>
    /// <remarks>
    /// False when the board is not connected (<see cref="ZigbeeError.NotConnected"/>), or has no memory for the message now
    /// (<see cref="ZigbeeError.Busy"/>). The device has the value all the same, and the network can read it once the board is
    /// in it. A change of this value that waits for <see cref="TryReadChange"/> is dropped: the newest one counts. A number that
    /// is no device's, a value its kind does not have, and one out of range stop the program with an
    /// <see cref="ArgumentException"/>'s message.
    /// </remarks>
    public static bool Report(int device, ZigbeeAttribute attribute, int value) => throw ChipOnly.Method("Zigbee.Report");

    /// <summary>
    /// The next value the network changed, in <paramref name="change"/>: true, or false when there is none. It does not wait.
    /// </summary>
    /// <remarks>
    /// Each value waits by itself, and only as it is now: when someone switches a lamp on and off again before the program
    /// looks, it reads one change, to 0. So a slow program ends up right too, and nothing is ever full. Several values of one
    /// command (a lamp on, and its level) come one after the other, in no order that means something.
    /// </remarks>
    public static bool TryReadChange(out ZigbeeChange change) => throw ChipOnly.Method("Zigbee.TryReadChange");

    /// <summary>
    /// Why the last call that can fail did (Join, JoinWithCode, Report); <see cref="ZigbeeError.None"/> when it did what it was
    /// asked.
    /// </summary>
    public static ZigbeeError Error => throw ChipOnly.Method("Zigbee.Error");
}
