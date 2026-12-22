using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// Which slot of the I2S frame an INMP441 sends in, as its L/R pin selects: <see cref="Left"/> with L/R to GND,
/// <see cref="Right"/> with L/R to VDD (TDK InvenSense's datasheet DS-INMP441-00, "Pin Function Descriptions" and
/// "I2S Data Interface"). Two microphones on one bus, one of each, make a stereo pair.
/// </summary>
public enum Inmp441Channel
{
    /// <summary>L/R to GND: the left slot, WS low.</summary>
    Left = 0,

    /// <summary>L/R to VDD: the right slot, WS high.</summary>
    Right = 1,
}

/// <summary>
/// A TDK InvenSense INMP441, the omnidirectional MEMS microphone with an I2S output, on its usual breakout (VDD, GND,
/// SCK, WS, SD and L/R): 24-bit samples of the sound, from 8 to 50 kHz. <c>new</c> starts the chip's I2S bus for it:
/// <code>
/// var mic = new Inmp441(bus: 0, sck: 26, ws: 27, sd: 28);          // L/R to GND; 16 kHz
/// Span&lt;int&gt; sound = stackalloc int[256];                          // 16 ms
/// mic.Read(sound);                                                  // each sample -8388608 to 8388607
/// var rms = Inmp441.Rms(sound);                                     // how loud, the same scale
/// var peak = Inmp441.Peak(sound);
/// var level = mic.Level(sound);                                     // reads, then the RMS
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks, as its datasheet has it (DS-INMP441-00, "I2S Data Interface", Figures 7 and 8): it is a slave of the
/// bus, so the chip drives SCK and WS, 64 SCK cycles a frame (two 32-bit slots), SCK from 0.5 to 3.2 MHz (a sample rate
/// of 7.8 to 50 kHz); in its slot, the one its L/R pin picks, it sends its 24-bit sample, two's complement and most
/// significant bit first, one SCK after WS changes (the Philips format), then leaves SD alone (high impedance) for the
/// rest of the slot and for the other slot. So the bus runs with 32-bit slots and the program's samples in that slot
/// (<see cref="I2sChannels.Left"/> or <see cref="I2sChannels.Right"/>), and <see cref="Read"/> keeps each slot's top
/// 24 bits, the sample, dropping the 8 bits that follow (the line at rest, whatever it read). Its datasheet asks for a
/// 100 kOhm resistor from SD to GND for that rest, which most breakouts have.
/// </para>
/// <para>
/// At power-up, and whenever SCK has stopped, it sends zeros for a start-up time (the datasheet's, 2^18 SCK cycles:
/// about a quarter of a second at 16 kHz) before the sound comes. Its output has a high-pass filter (the datasheet's,
/// about 3.7 Hz at 48 kHz), so silence is near 0. Full scale is 120 dB SPL; its sensitivity -26 dBFS at 94 dB SPL means a
/// normal voice at arm's length gives an RMS of a few thousand of the 8388608.
/// </para>
/// <para>
/// <see cref="Peak"/> and <see cref="Rms"/> are whole-number C# with no floating point and no heap: the largest
/// magnitude, and the square root of the mean of the squares (a 64-bit sum: up to 131072 samples at full scale). They
/// run on .NET too. A struct of 1 byte, no heap; <see cref="Read"/> waits for the samples (the span's length over the
/// sample rate), so an interrupt handler cannot call it; <see cref="Available"/> does not wait.
/// </para>
/// <para>
/// The pins and the rate are I2s.Open's, which <c>chipsharp check</c> holds to the target's I2S table (on the RP2040 and
/// the RP2350 WS is the GPIO after SCK) and the chip's runtime checks when the program runs (docs/hardware/i2s.md). On
/// .NET itself <c>new</c> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Inmp441
{
    private readonly byte _bus;

    /// <summary>
    /// An INMP441 on the I2S <paramref name="bus"/>: its SCK on <paramref name="sck"/>, WS on <paramref name="ws"/> and SD
    /// on <paramref name="sd"/>, its L/R pin wired as <paramref name="channel"/> says, at <paramref name="sampleRate"/>
    /// samples a second (8_000 to 50_000, the microphone's range). Starts the bus (I2s.Open with 32-bit slots, receiving
    /// only); the first quarter of a second or so is the microphone's start-up, zeros.
    /// </summary>
    public Inmp441(int bus, int sck, int ws, int sd, Inmp441Channel channel = Inmp441Channel.Left, int sampleRate = 16_000)
    {
        _bus = (byte)bus;
        I2s.Open(bus, sck, ws, sd, -1, sampleRate, 32,
            channel == Inmp441Channel.Right ? I2sChannels.Right : I2sChannels.Left);
    }

    /// <summary>The I2S bus it is on.</summary>
    public readonly int Bus => _bus;

    /// <summary>How many samples have arrived and wait: a <see cref="Read"/> of that many returns at once. It does not wait.</summary>
    public readonly int Available => I2s.Available(_bus);

    /// <summary>
    /// Fills <paramref name="samples"/> with the next samples, the oldest first, each the microphone's 24-bit value,
    /// -8388608 to 8388607; waits until that many have arrived.
    /// </summary>
    public readonly void Read(Span<int> samples)
    {
        I2s.Read(_bus, samples);
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] >>= 8; // the slot's top 24 bits: the sample (the 8 below are the line at rest)
        }
    }

    /// <summary>
    /// Reads <paramref name="buffer"/>'s length of samples into it (<see cref="Read"/>) and returns their RMS
    /// (<see cref="Rms"/>): how loud those milliseconds were, 0 to 8388608.
    /// </summary>
    public readonly int Level(Span<int> buffer)
    {
        Read(buffer);
        return Rms(buffer);
    }

    /// <summary>The largest magnitude of <paramref name="samples"/> (24-bit ones: 0 to 8388608); 0 for none.</summary>
    public static int Peak(ReadOnlySpan<int> samples)
    {
        var peak = 0;
        foreach (var sample in samples)
        {
            var magnitude = sample < 0 ? -sample : sample;
            peak = magnitude > peak ? magnitude : peak;
        }

        return peak;
    }

    /// <summary>
    /// The root mean square of <paramref name="samples"/> (24-bit ones: 0 to 8388608), in whole numbers: the square root,
    /// rounded down, of the sum of the squares over their number; 0 for none.
    /// </summary>
    public static int Rms(ReadOnlySpan<int> samples)
    {
        if (samples.IsEmpty)
        {
            return 0;
        }

        ulong sum = 0;
        foreach (var sample in samples)
        {
            var magnitude = (ulong)(sample < 0 ? -(long)sample : sample);
            sum += magnitude * magnitude;
        }

        return (int)SquareRoot(sum / (ulong)samples.Length);
    }

    /// <summary>The square root of <paramref name="value"/>, rounded down, bit by bit (no floating point, no division).</summary>
    internal static ulong SquareRoot(ulong value)
    {
        ulong root = 0;
        ulong bit = 1UL << 62;
        while (bit > value)
        {
            bit >>= 2;
        }

        while (bit != 0)
        {
            if (value >= root + bit)
            {
                value -= root + bit;
                root = (root >> 1) + bit;
            }
            else
            {
                root >>= 1;
            }

            bit >>= 2;
        }

        return root;
    }
}
