namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Ble"/>: each member checks its arguments as every target does (a
/// name of 1 to 26 bytes of UTF-8, a UUID in one of its two forms, a maxLength of 1 to 20, an access with Read, Write or
/// Notify, manufacturer data that fits beside the name) and hands them to the runtime (<see cref="ChipRuntime"/>) on the
/// stack: names as UTF-8, UUIDs as the bytes Bluetooth sends, so nothing allocates and the runtime parses no text. What
/// only the runtime knows (a characteristic's number and maxLength, the table's size, Start before Characteristic) it
/// checks itself: the PC's (src/ChipSharp.Runtime.Shared/chipsharp_ble.c, the core every radio shares, over the PC's
/// stand-in); no chip has the runtime's side yet ("ble": false in every chip's file).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Ble))]
internal static class Ble
{
    public static void Advertise(string name)
    {
        Span<byte> text = stackalloc byte[BleArguments.NameBytes];
        var count = BleArguments.Name(name, text);
        byte none = 0;
        ChipRuntime.BleAdvertise(in text[0], count, in none, 0);
    }

    public static void Advertise(string name, ReadOnlySpan<byte> manufacturerData)
    {
        Span<byte> text = stackalloc byte[BleArguments.NameBytes];
        var count = BleArguments.Name(name, text);
        if (manufacturerData.Length < 2)
        {
            Runtime.Throw("System.ArgumentException", "Manufacturer data starts with the company's 16-bit identifier: " +
                "it has at least 2 bytes.", "manufacturerData");
        }

        if (count + manufacturerData.Length > BleArguments.AdvertisedBytes)
        {
            Runtime.Throw("System.ArgumentException", "A Bluetooth LE name and its manufacturer data have at most 24 " +
                "bytes together: an advertisement holds 31, less 3 for its flags and 2 for each one's header.",
                "manufacturerData");
        }

        ChipRuntime.BleAdvertise(in text[0], count, in manufacturerData[0], manufacturerData.Length);
    }

    public static void Advertise(string name, BleCompany company, ReadOnlySpan<byte> data)
    {
        Span<byte> text = stackalloc byte[BleArguments.NameBytes];
        var count = BleArguments.Name(name, text);
        if (count + 2 + data.Length > BleArguments.AdvertisedBytes)
        {
            Runtime.Throw("System.ArgumentException", "A Bluetooth LE name and its manufacturer data have at most 22 " +
                "bytes together after the company's identifier: an advertisement holds 31, less 3 for its flags, 2 for " +
                "each one's header and 2 for the identifier.", "data");
        }

        // the manufacturer data as Bluetooth sends it: the company's identifier, the low byte first, then the data
        Span<byte> manufacturer = stackalloc byte[BleArguments.AdvertisedBytes];
        var identifier = (int)company;
        manufacturer[0] = (byte)identifier;
        manufacturer[1] = (byte)(identifier >> 8);
        data.CopyTo(manufacturer[2..]);
        ChipRuntime.BleAdvertise(in text[0], count, in manufacturer[0], 2 + data.Length);
    }

    public static int Characteristic(string service, string uuid, BleAccess access, int maxLength)
    {
        Span<byte> serviceBytes = stackalloc byte[16];
        var serviceCount = BleArguments.Uuid(service, serviceBytes, "service");
        Span<byte> uuidBytes = stackalloc byte[16];
        var uuidCount = BleArguments.Uuid(uuid, uuidBytes, "uuid");
        var bits = (int)access;
        if (bits == 0 || (bits & ~BleArguments.AccessBits) != 0)
        {
            Runtime.ThrowValue("A characteristic's access is BleAccess.Read, Write or Notify, or several of them " +
                "combined with |.", "access", bits);
        }

        if (maxLength < 1 || maxLength > BleArguments.ValueBytes)
        {
            Runtime.ThrowValue("A characteristic's maxLength is 1 to 20 bytes: one packet of the default MTU (23) less " +
                "the 3 of its header.", "maxLength", maxLength);
        }

        return ChipRuntime.BleCharacteristic(in serviceBytes[0], serviceCount, in uuidBytes[0], uuidCount, bits, maxLength);
    }

    public static int Characteristic(BleService service, BleCharacteristic uuid, BleAccess access, int maxLength)
    {
        Span<byte> serviceBytes = stackalloc byte[2];
        BleArguments.Assigned((int)service, serviceBytes);
        Span<byte> uuidBytes = stackalloc byte[2];
        BleArguments.Assigned((int)uuid, uuidBytes);
        return Add(serviceBytes, 2, uuidBytes, 2, access, maxLength);
    }

    public static int Characteristic(string service, BleCharacteristic uuid, BleAccess access, int maxLength)
    {
        Span<byte> serviceBytes = stackalloc byte[16];
        var serviceCount = BleArguments.Uuid(service, serviceBytes, "service");
        Span<byte> uuidBytes = stackalloc byte[2];
        BleArguments.Assigned((int)uuid, uuidBytes);
        return Add(serviceBytes, serviceCount, uuidBytes, 2, access, maxLength);
    }

    /// <summary>
    /// The characteristic of the service and UUID given as the bytes Bluetooth sends (2 or 16 each) added to the table,
    /// once its access and maxLength are checked as Characteristic(string, string, ...) checks them: its number.
    /// </summary>
    private static int Add(ReadOnlySpan<byte> serviceBytes, int serviceCount, ReadOnlySpan<byte> uuidBytes, int uuidCount,
        BleAccess access, int maxLength)
    {
        var bits = (int)access;
        if (bits == 0 || (bits & ~BleArguments.AccessBits) != 0)
        {
            Runtime.ThrowValue("A characteristic's access is BleAccess.Read, Write or Notify, or several of them " +
                "combined with |.", "access", bits);
        }

        if (maxLength < 1 || maxLength > BleArguments.ValueBytes)
        {
            Runtime.ThrowValue("A characteristic's maxLength is 1 to 20 bytes: one packet of the default MTU (23) less " +
                "the 3 of its header.", "maxLength", maxLength);
        }

        return ChipRuntime.BleCharacteristic(in serviceBytes[0], serviceCount, in uuidBytes[0], uuidCount, bits, maxLength);
    }

    public static void Start(string name)
    {
        Span<byte> text = stackalloc byte[BleArguments.NameBytes];
        var count = BleArguments.Name(name, text);
        ChipRuntime.BleStart(in text[0], count);
    }

    public static void Stop() => ChipRuntime.BleStop();

    public static bool IsConnected => ChipRuntime.BleConnected();

    public static void Write(int characteristic, ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.BleWrite(characteristic, in none, 0);
        }
        else
        {
            ChipRuntime.BleWrite(characteristic, in value[0], value.Length);
        }
    }

    public static int Read(int characteristic, Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.BleRead(characteristic, ref none, 0);
        }

        return ChipRuntime.BleRead(characteristic, ref buffer[0], buffer.Length);
    }

    public static bool IsSubscribed(int characteristic) => ChipRuntime.BleSubscribed(characteristic);
}

/// <summary>
/// <see cref="ChipSharp.Hardware.BleAccess"/>, with its values: what a phone may do with a characteristic, handed to the
/// runtime as its bits (1 read, 2 write, 4 notify).
/// </summary>
[Flags]
[Substitute(typeof(ChipSharp.Hardware.BleAccess))]
internal enum BleAccess
{
    Read = 1,
    Write = 2,
    Notify = 4,
}

/// <summary>
/// The arguments of <see cref="Ble"/> and <see cref="BleSerial"/> checked and made into what the runtime takes: a name
/// as UTF-8, a UUID as the bytes Bluetooth sends. A null, or a value outside what Bluetooth LE takes, stops the program
/// with an exception's message, as .NET would throw it.
/// </summary>
internal static class BleArguments
{
    /// <summary>The most bytes of UTF-8 a name has: 31 in an advertisement, less 3 for its flags and 2 for its header.</summary>
    public const int NameBytes = 26;

    /// <summary>The most bytes a name and manufacturer data have together: 31, less the flags (3) and two headers (2 each).</summary>
    public const int AdvertisedBytes = 24;

    /// <summary>The most bytes a value has: the default MTU (23) less the 3 of ATT's header.</summary>
    public const int ValueBytes = 20;

    /// <summary>Read, Write and Notify: the bits of <see cref="BleAccess"/>.</summary>
    public const int AccessBits = 7;

    /// <summary>
    /// <paramref name="name"/> in UTF-8 into <paramref name="bytes"/> (26 of them): how many it took, 1 to 26. A null,
    /// an empty name or a longer one stops the program with an exception's message.
    /// </summary>
    public static int Name(string name, Span<byte> bytes)
    {
        if (name is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", "name");
        }

        var count = Utf8Text.Encode(name, bytes);
        if (count <= 0)
        {
            Runtime.Throw("System.ArgumentException", "A Bluetooth LE name has 1 to 26 bytes of UTF-8: an advertisement " +
                "holds 31, less 3 for its flags and 2 for the name's header.", "name");
        }

        return count;
    }

    /// <summary>
    /// The UUID <paramref name="text"/> into <paramref name="bytes"/> (16 of them) as Bluetooth sends it, the least
    /// significant byte first: 2 bytes for 4 hex digits ("180F"), 16 for 32 in the form 8-4-4-4-12; any case. A null or
    /// any other text stops the program with an exception's message that names <paramref name="parameter"/>.
    /// </summary>
    public static int Uuid(string text, Span<byte> bytes, string parameter)
    {
        if (text is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", parameter);
        }

        if (text.Length == 4)
        {
            var value = 0;
            for (var i = 0; i < 4; i++)
            {
                var digit = Hex(text[i]);
                if (digit < 0)
                {
                    return NotUuid(parameter);
                }

                value = value << 4 | digit;
            }

            bytes[0] = (byte)value;
            bytes[1] = (byte)(value >> 8);
            return 2;
        }

        if (text.Length != 36)
        {
            return NotUuid(parameter);
        }

        // the text's first byte is the most significant, which Bluetooth sends last
        var nibbles = 0;
        for (var i = 0; i < 36; i++)
        {
            if (i == 8 || i == 13 || i == 18 || i == 23)
            {
                if (text[i] != '-')
                {
                    return NotUuid(parameter);
                }

                continue;
            }

            var digit = Hex(text[i]);
            if (digit < 0)
            {
                return NotUuid(parameter);
            }

            var at = 15 - nibbles / 2;
            bytes[at] = (byte)(nibbles % 2 == 0 ? digit << 4 : bytes[at] | digit);
            nibbles++;
        }

        return 16;
    }

    /// <summary>
    /// A 16-bit UUID the Bluetooth SIG assigns (a BleService's or BleCharacteristic's value) into <paramref name="bytes"/>
    /// (2 of them) as Bluetooth sends it, the low byte first, as <see cref="Uuid"/> makes "180F".
    /// </summary>
    public static void Assigned(int value, Span<byte> bytes)
    {
        bytes[0] = (byte)value;
        bytes[1] = (byte)(value >> 8);
    }

    /// <summary>Stops the program: the text given as <paramref name="parameter"/> is not a UUID.</summary>
    private static int NotUuid(string parameter)
    {
        Runtime.Throw("System.ArgumentException", "A Bluetooth LE UUID is 4 hex digits (\"180F\") or 32 in the form " +
            "8-4-4-4-12 (\"6E400001-B5A3-F393-E0A9-E50E24DCCA9E\").", parameter);
        return 0;
    }

    /// <summary>The value of the hex digit <paramref name="c"/>, either case; -1 for any other char.</summary>
    private static int Hex(char c) =>
        c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
}
