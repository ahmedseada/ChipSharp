namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Zigbee"/>: each member checks its arguments as every target does (a kind
/// and a role that are one, a timeout above 0, a value in its attribute's range) and hands them to the runtime
/// (<see cref="ChipRuntime"/>): an install code as its bytes (the text's hex digits are read and written here), the address as
/// two numbers. What a person typed is no mistake of the program's: text that is no code goes over as 0 bytes, which the
/// runtime answers with the error. The runtime's side is the shared core (src/ChipSharp.Runtime.Shared/chipsharp_zigbee.c)
/// over a target's radio: the ESP32-C6's (src/ChipSharp.Runtime.EspIdf/espidf_zigbee.c), and the PC's stand-in ("zigbee": true
/// in host.json: src/ChipSharp.Runtime.Windows/chipsharp_zigbee_windows.c).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Zigbee))]
internal static class Zigbee
{
    /// <summary>The most bytes an install code has: 16 random ones and 2 of the checksum.</summary>
    private const int CodeBytes = 18;

    public const int CodeLength = CodeBytes * 2;

    public const int MaxDevices = 8;

    public static int AddDevice(ZigbeeDevice kind)
    {
        if (kind < ZigbeeDevice.OnOffLight || kind > ZigbeeDevice.TemperatureSensor)
        {
            Runtime.ThrowValue("A Zigbee device is an OnOffLight, a DimmableLight, an Outlet or a TemperatureSensor.", "kind",
                (int)kind);
        }

        return ChipRuntime.ZigbeeAddDevice((int)kind);
    }

    public static bool HasNetwork => ChipRuntime.ZigbeeHasNetwork();

    public static bool Join(ZigbeeRole role, int timeoutMilliseconds)
    {
        CheckRole(role);
        CheckTimeout(timeoutMilliseconds);
        return ChipRuntime.ZigbeeJoin((int)role, timeoutMilliseconds);
    }

    public static bool JoinWithCode(ReadOnlySpan<char> code, ZigbeeRole role, int timeoutMilliseconds)
    {
        CheckRole(role);
        CheckTimeout(timeoutMilliseconds);

        // the digits, two a byte, without what separates them; the runtime checks their number and the checksum
        Span<byte> bytes = stackalloc byte[CodeBytes];
        var digits = 0;
        for (var i = 0; i < code.Length; i++)
        {
            var c = code[i];
            if (c <= ' ' || c == '-' || c == ':')
            {
                continue;
            }

            var digit = Digit(c);
            if (digit < 0 || digits == CodeLength)
            {
                digits = 0;
                break;
            }

            bytes[digits >> 1] = (byte)((digits & 1) == 0 ? digit << 4 : bytes[digits >> 1] | digit);
            digits++;
        }

        return ChipRuntime.ZigbeeJoinWithCode(in bytes[0], (digits & 1) == 0 ? digits >> 1 : 0, (int)role, timeoutMilliseconds);
    }

    public static int CreateCode(Span<char> code)
    {
        if (code.Length < CodeLength)
        {
            Runtime.Throw("System.ArgumentException", "A Zigbee install code needs room for 36 characters (Zigbee.CodeLength).",
                "code");
        }

        Span<byte> bytes = stackalloc byte[CodeBytes];
        var count = ChipRuntime.ZigbeeCreateCode(ref bytes[0], bytes.Length);
        for (var i = 0; i < count; i++)
        {
            code[i * 2] = Hex(bytes[i] >> 4);
            code[i * 2 + 1] = Hex(bytes[i] & 15);
        }

        return count * 2;
    }

    public static ZigbeeAddress Address => new(ChipRuntime.ZigbeeAddress(0), ChipRuntime.ZigbeeAddress(1));

    public static void Forget() => ChipRuntime.ZigbeeForget();

    public static void Leave() => ChipRuntime.ZigbeeLeave();

    public static ZigbeeState State => (ZigbeeState)ChipRuntime.ZigbeeState();

    public static bool IsConnected => ChipRuntime.ZigbeeState() == (int)ZigbeeState.Connected;

    public static bool Report(int device, ZigbeeAttribute attribute, int value)
    {
        switch (attribute)
        {
            case ZigbeeAttribute.OnOff:
                if (value < 0 || value > 1)
                {
                    Runtime.ThrowValue("A Zigbee device's OnOff is 0 or 1.", "value", value);
                }

                break;

            case ZigbeeAttribute.Level:
                if (value < 0 || value > 254)
                {
                    Runtime.ThrowValue("A Zigbee device's Level is 0 to 254.", "value", value);
                }

                break;

            case ZigbeeAttribute.Temperature:
                if (value < -27315 || value > 32767)
                {
                    Runtime.ThrowValue("A Zigbee device's Temperature is -27315 to 32767, in hundredths of a degree Celsius.",
                        "value", value);
                }

                break;

            default:
                Runtime.ThrowValue("A Zigbee device's value is its OnOff, its Level or its Temperature.", "attribute",
                    (int)attribute);
                break;
        }

        return ChipRuntime.ZigbeeReport(device, (int)attribute, value);
    }

    public static bool TryReadChange(out ZigbeeChange change)
    {
        // the device's number in the bits from 8 on, its attribute below; 0 when nothing changed
        var which = ChipRuntime.ZigbeeReadChange();
        if (which == 0)
        {
            change = default;
            return false;
        }

        change = new ZigbeeChange(which >> 8, (ZigbeeAttribute)(which & 255), ChipRuntime.ZigbeeChangeValue());
        return true;
    }

    public static ZigbeeError Error => (ZigbeeError)ChipRuntime.ZigbeeError();

    private static void CheckTimeout(int timeoutMilliseconds)
    {
        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time Zigbee waits for the network must be above 0 milliseconds.", "timeoutMilliseconds",
                timeoutMilliseconds);
        }
    }

    private static void CheckRole(ZigbeeRole role)
    {
        if (role < ZigbeeRole.SleepyEndDevice || role > ZigbeeRole.Router)
        {
            Runtime.ThrowValue("A Zigbee role is SleepyEndDevice, EndDevice or Router.", "role", (int)role);
        }
    }

    /// <summary>The value of the hex digit <paramref name="c"/>, either case; -1 for any other char.</summary>
    private static int Digit(char c) =>
        c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;

    /// <summary>The upper-case hex digit of <paramref name="value"/>, 0 to 15: as labels print a code.</summary>
    private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'A' + value - 10);
}

/// <summary>ChipSharp's C# for <see cref="ChipSharp.Hardware.ZigbeeChange"/>: three numbers.</summary>
[Substitute(typeof(ChipSharp.Hardware.ZigbeeChange))]
internal readonly struct ZigbeeChange
{
    internal ZigbeeChange(int device, ZigbeeAttribute attribute, int value)
    {
        Device = device;
        Attribute = attribute;
        Value = value;
    }

    public int Device { get; }

    public ZigbeeAttribute Attribute { get; }

    public int Value { get; }
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ZigbeeDevice"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ZigbeeDevice))]
internal enum ZigbeeDevice
{
    OnOffLight = 0,
    DimmableLight = 1,
    Outlet = 2,
    TemperatureSensor = 3,
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ZigbeeAttribute"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ZigbeeAttribute))]
internal enum ZigbeeAttribute
{
    OnOff = 0,
    Level = 1,
    Temperature = 2,
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ZigbeeRole"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ZigbeeRole))]
internal enum ZigbeeRole
{
    SleepyEndDevice = 0,
    EndDevice = 1,
    Router = 2,
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ZigbeeState"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ZigbeeState))]
internal enum ZigbeeState
{
    Off = 0,
    Searching = 1,
    Connected = 2,
}

/// <summary>ChipSharp's twin of <see cref="ChipSharp.Hardware.ZigbeeError"/>: the same names and values.</summary>
[Substitute(typeof(ChipSharp.Hardware.ZigbeeError))]
internal enum ZigbeeError : byte
{
    None = 0,
    Timeout = 1,
    AlreadyHasNetwork = 2,
    BadCode = 3,
    CodeRefused = 4,
    NotConnected = 5,
    Busy = 6,
    Failed = 7,
}
