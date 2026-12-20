namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.BleSerial"/>: Open checks the name as <see cref="Ble"/> does and
/// hands it to the runtime (<see cref="ChipRuntime"/>) as UTF-8 on the stack; the bytes go as their first byte and their
/// length (no bytes as a reference to a local and 0), one byte as a span of one, as <see cref="ConsolePort"/>'s do.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.BleSerial))]
internal static class BleSerial
{
    public static void Open(string name)
    {
        Span<byte> text = stackalloc byte[BleArguments.NameBytes];
        var count = BleArguments.Name(name, text);
        ChipRuntime.BleSerialOpen(in text[0], count);
    }

    public static void Write(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.BleSerialWrite(in none, 0);
        }
        else
        {
            ChipRuntime.BleSerialWrite(in bytes[0], bytes.Length);
        }
    }

    public static void WriteByte(byte value) => ChipRuntime.BleSerialWrite(in value, 1);

    public static int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.BleSerialRead(ref none, 0);
        }

        return ChipRuntime.BleSerialRead(ref buffer[0], buffer.Length);
    }

    public static int ReadByte()
    {
        byte value = 0;
        return ChipRuntime.BleSerialRead(ref value, 1) == 1 ? value : -1;
    }

    public static int Available() => ChipRuntime.BleSerialAvailable();

    public static void Flush() => ChipRuntime.BleSerialFlush();

    public static bool Connected() => ChipRuntime.BleSerialConnected();
}
