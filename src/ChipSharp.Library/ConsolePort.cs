namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.ConsolePort"/>: the runtime's functions (on the ESP32, in
/// esp32_console.c), the bytes handed over as their first byte and their length (no bytes as a reference to a local and
/// 0); one byte as a span of one.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.ConsolePort))]
internal static class ConsolePort
{
    public static void Open() => ChipRuntime.ConsolePortOpen();

    public static void Write(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.ConsolePortWrite(in none, 0);
        }
        else
        {
            ChipRuntime.ConsolePortWrite(in bytes[0], bytes.Length);
        }
    }

    public static void WriteByte(byte value) => ChipRuntime.ConsolePortWrite(in value, 1);

    public static int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.ConsolePortRead(ref none, 0);
        }

        return ChipRuntime.ConsolePortRead(ref buffer[0], buffer.Length);
    }

    public static int ReadByte()
    {
        byte value = 0;
        return ChipRuntime.ConsolePortRead(ref value, 1) == 1 ? value : -1;
    }

    public static int Available() => ChipRuntime.ConsolePortAvailable();

    public static void Flush() => ChipRuntime.ConsolePortFlush();

    public static bool Connected() => ChipRuntime.ConsolePortConnected();
}
