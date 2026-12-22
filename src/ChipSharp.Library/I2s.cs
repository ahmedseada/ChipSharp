using System.Runtime.InteropServices;

namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.I2s"/>: the runtime's functions (on the RP2040, rp2040_i2s.c, a PIO
/// state machine with DMA; on the ESP32s, their I2S peripherals), which check the bus, the pins and the numbers
/// themselves. A span of samples is handed over as its first byte (<see cref="MemoryMarshal.AsBytes{T}(Span{T})"/>), its
/// number of samples and the bytes a sample takes, 2 for a short and 4 for an int (an empty one as a reference to a local
/// and 0).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.I2s))]
internal static class I2s
{
    public static void Open(int bus, int sck, int ws, int dataIn, int dataOut, int sampleRate, int bits,
        I2sChannels channels) =>
        ChipRuntime.I2sOpen(bus, sck, ws, dataIn, dataOut, sampleRate, bits, (int)channels);

    public static void Read(int bus, Span<short> samples)
    {
        if (samples.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.I2sRead(bus, ref none, 0, 2);
        }
        else
        {
            ChipRuntime.I2sRead(bus, ref MemoryMarshal.AsBytes(samples)[0], samples.Length, 2);
        }
    }

    public static void Read(int bus, Span<int> samples)
    {
        if (samples.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.I2sRead(bus, ref none, 0, 4);
        }
        else
        {
            ChipRuntime.I2sRead(bus, ref MemoryMarshal.AsBytes(samples)[0], samples.Length, 4);
        }
    }

    public static void Write(int bus, ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.I2sWrite(bus, in none, 0, 2);
        }
        else
        {
            ChipRuntime.I2sWrite(bus, in MemoryMarshal.AsBytes(samples)[0], samples.Length, 2);
        }
    }

    public static void Write(int bus, ReadOnlySpan<int> samples)
    {
        if (samples.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.I2sWrite(bus, in none, 0, 4);
        }
        else
        {
            ChipRuntime.I2sWrite(bus, in MemoryMarshal.AsBytes(samples)[0], samples.Length, 4);
        }
    }

    public static int Available(int bus) => ChipRuntime.I2sAvailable(bus);

    public static void Close(int bus) => ChipRuntime.I2sClose(bus);
}

/// <summary>
/// <see cref="ChipSharp.Hardware.I2sChannels"/>, with its values, handed to the runtime as they are (0 both slots, 1 the
/// left, 2 the right, 3 one sample in both).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.I2sChannels))]
internal enum I2sChannels
{
    Stereo = 0,
    Left = 1,
    Right = 2,
    Mono = 3,
}
