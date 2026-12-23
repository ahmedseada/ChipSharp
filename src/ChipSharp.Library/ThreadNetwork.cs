namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.ThreadNetwork"/>: each member checks its arguments as every target does
/// (the name 1 to 16 bytes of UTF-8, a timeout above 0, a port of 1 to 65535, a message of at most 1224 bytes) and hands them
/// to the runtime (<see cref="ChipRuntime"/>): an address as four numbers, the credentials as their bytes (the text's hex
/// digits are read and written here), a code as its upper-case letters. What a person typed is no mistake of the program's:
/// text that is no credentials or no code goes over as 0 bytes, which the runtime answers with the error. The runtime's side
/// is the shared core (src/ChipSharp.Runtime.Shared/chipsharp_thread.c) over a target's radio: ESP-IDF's OpenThread
/// on the ESP32-C6 (chipsharp_thread_openthread.c beside it), the PC's stand-in ("thread": true in host.json:
/// src/ChipSharp.Runtime.Windows/chipsharp_thread_windows.c).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.ThreadNetwork))]
internal static class ThreadNetwork
{
    /// <summary>The most bytes a network's name has: OpenThread's OT_NETWORK_NAME_MAX_SIZE (include/openthread/dataset.h).</summary>
    private const int NameBytes = 16;

    /// <summary>The most bytes a network's credentials have: OT_OPERATIONAL_DATASET_MAX_LENGTH (the same file).</summary>
    private const int CredentialBytes = 254;

    /// <summary>The shortest and the longest joining code (OpenThread's src/core/meshcop/meshcop.hpp, JoinerPskd).</summary>
    private const int CodeMinimum = 6;

    private const int CodeMaximum = 32;

    public const int MaxCredentials = CredentialBytes * 2;

    public const int MaxMessage = 1224;

    public static bool HasNetwork => ChipRuntime.ThreadHasNetwork();

    public static bool Create(string name, int timeoutMilliseconds)
    {
        if (name is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", "name");
        }

        Span<byte> bytes = stackalloc byte[NameBytes];
        var count = Utf8Text.Encode(name, bytes);
        if (count <= 0)
        {
            Runtime.Throw("System.ArgumentException", "A Thread network's name has 1 to 16 bytes of UTF-8.", "name");
        }

        CheckTimeout(timeoutMilliseconds);
        return ChipRuntime.ThreadCreate(in bytes[0], count, timeoutMilliseconds);
    }

    public static bool Join(ThreadRole role, int timeoutMilliseconds)
    {
        CheckRole(role);
        CheckTimeout(timeoutMilliseconds);
        return ChipRuntime.ThreadJoin((int)role, timeoutMilliseconds);
    }

    public static bool JoinWithCode(ReadOnlySpan<char> code, ThreadRole role, int timeoutMilliseconds)
    {
        CheckRole(role);
        CheckTimeout(timeoutMilliseconds);
        code = Trimmed(code);
        Span<byte> bytes = stackalloc byte[CodeMaximum];
        var count = Letters(code, bytes);
        return ChipRuntime.ThreadJoinWithCode(in bytes[0], count, (int)role, timeoutMilliseconds);
    }

    public static bool AddWithCode(ReadOnlySpan<char> code, int timeoutMilliseconds)
    {
        CheckTimeout(timeoutMilliseconds);
        code = Trimmed(code);
        Span<byte> bytes = stackalloc byte[CodeMaximum];
        var count = Letters(code, bytes);
        return ChipRuntime.ThreadAddWithCode(in bytes[0], count, timeoutMilliseconds);
    }

    /// <summary>A joining code's characters into <paramref name="bytes"/>, in upper case: how many, 0 for text that is no code.</summary>
    private static int Letters(ReadOnlySpan<char> code, Span<byte> bytes)
    {
        var count = code.Length >= CodeMinimum && code.Length <= CodeMaximum ? code.Length : 0;
        for (var i = 0; i < count; i++)
        {
            var c = code[i];
            if (c >= 'a' && c <= 'z')
            {
                c = (char)(c - 32);
            }

            if (!(c >= '0' && c <= '9' || c >= 'A' && c <= 'Y') || c == 'I' || c == 'O' || c == 'Q')
            {
                count = 0;
                break;
            }

            bytes[i] = (byte)c;
        }

        return count;
    }

    public static bool Import(ReadOnlySpan<char> credentials)
    {
        credentials = Trimmed(credentials);
        Span<byte> bytes = stackalloc byte[CredentialBytes];
        var count = credentials.Length <= MaxCredentials && (credentials.Length & 1) == 0 ? credentials.Length >> 1 : 0;
        for (var i = 0; i < count; i++)
        {
            var high = Digit(credentials[i * 2]);
            var low = Digit(credentials[i * 2 + 1]);
            if (high < 0 || low < 0)
            {
                count = 0;
                break;
            }

            bytes[i] = (byte)(high << 4 | low);
        }

        return ChipRuntime.ThreadImport(in bytes[0], count);
    }

    public static int Export(Span<char> credentials)
    {
        if (credentials.Length < MaxCredentials)
        {
            Runtime.Throw("System.ArgumentException", "A Thread network's credentials need room for 508 characters " +
                "(ThreadNetwork.MaxCredentials).", "credentials");
        }

        Span<byte> bytes = stackalloc byte[CredentialBytes];
        var count = ChipRuntime.ThreadExport(ref bytes[0], bytes.Length);
        for (var i = 0; i < count; i++)
        {
            credentials[i * 2] = Hex(bytes[i] >> 4);
            credentials[i * 2 + 1] = Hex(bytes[i] & 15);
        }

        return count * 2;
    }

    public static void Forget() => ChipRuntime.ThreadForget();

    public static void Leave() => ChipRuntime.ThreadLeave();

    public static ThreadNetworkState State => (ThreadNetworkState)ChipRuntime.ThreadState();

    public static bool IsConnected => ChipRuntime.ThreadState() >= (int)ThreadNetworkState.Child;

    public static Ipv6Address Address => new(ChipRuntime.ThreadAddress(0), ChipRuntime.ThreadAddress(1),
        ChipRuntime.ThreadAddress(2), ChipRuntime.ThreadAddress(3));

    public static bool Open(int port)
    {
        CheckPort(port);
        return ChipRuntime.ThreadOpen(port);
    }

    public static void Close() => ChipRuntime.ThreadClose();

    public static bool Send(Ipv6Address to, int port, ReadOnlySpan<byte> data)
    {
        if (to == Ipv6Address.None)
        {
            Runtime.Throw("System.ArgumentException", "A Thread message needs an address to go to: Ipv6Address.None is none.",
                "to");
        }

        CheckPort(port);
        if (data.Length > MaxMessage)
        {
            Runtime.Throw("System.ArgumentException", "A Thread message has at most 1224 bytes (ThreadNetwork.MaxMessage).",
                "data");
        }

        if (data.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.ThreadSend(to.First, to.Second, to.Third, to.Fourth, port, in none, 0);
        }

        return ChipRuntime.ThreadSend(to.First, to.Second, to.Third, to.Fourth, port, in data[0], data.Length);
    }

    public static int Receive(Span<byte> buffer, out Ipv6Address from) => Receive(buffer, out from, out _);

    public static int Receive(Span<byte> buffer, out Ipv6Address from, out int port)
    {
        int count;
        if (buffer.IsEmpty)
        {
            byte none = 0;
            count = ChipRuntime.ThreadReceive(ref none, 0);
        }
        else
        {
            count = ChipRuntime.ThreadReceive(ref buffer[0], buffer.Length);
        }

        if (count < 0)
        {
            from = default;
            port = 0;
            return -1;
        }

        from = new Ipv6Address(ChipRuntime.ThreadSender(0), ChipRuntime.ThreadSender(1), ChipRuntime.ThreadSender(2),
            ChipRuntime.ThreadSender(3));
        port = ChipRuntime.ThreadSenderPort();
        return count;
    }

    public static ThreadError Error => (ThreadError)ChipRuntime.ThreadError();

    private static void CheckTimeout(int timeoutMilliseconds)
    {
        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time ThreadNetwork waits for the network must be above 0 milliseconds.",
                "timeoutMilliseconds", timeoutMilliseconds);
        }
    }

    private static void CheckRole(ThreadRole role)
    {
        if (role < ThreadRole.SleepyEndDevice || role > ThreadRole.Router)
        {
            Runtime.ThrowValue("A Thread role is SleepyEndDevice, EndDevice or Router.", "role", (int)role);
        }
    }

    private static void CheckPort(int port)
    {
        if (port < 1 || port > 65535)
        {
            Runtime.ThrowValue("A UDP port is 1 to 65535.", "port", port);
        }
    }

    /// <summary>The text without the spaces, tabs and line ends around it, as a line typed at a console has them.</summary>
    private static ReadOnlySpan<char> Trimmed(ReadOnlySpan<char> text)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && text[start] <= ' ')
        {
            start++;
        }

        while (end > start && text[end - 1] <= ' ')
        {
            end--;
        }

        return text.Slice(start, end - start);
    }

    /// <summary>The value of the hex digit <paramref name="c"/>, either case; -1 for any other char.</summary>
    private static int Digit(char c) =>
        c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;

    /// <summary>The lower-case hex digit of <paramref name="value"/>, 0 to 15.</summary>
    private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ThreadRole"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ThreadRole))]
internal enum ThreadRole
{
    SleepyEndDevice = 0,
    EndDevice = 1,
    Router = 2,
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ThreadNetworkState"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ThreadNetworkState))]
internal enum ThreadNetworkState
{
    Off = 0,
    Searching = 1,
    Child = 2,
    Router = 3,
    Leader = 4,
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ThreadError"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ThreadError))]
internal enum ThreadError : byte
{
    None = 0,
    Timeout = 1,
    NoNetwork = 2,
    AlreadyHasNetwork = 3,
    BadCredentials = 4,
    BadCode = 5,
    CodeRefused = 6,
    NotConnected = 7,
    InUse = 8,
    Busy = 9,
    Failed = 10,
}
