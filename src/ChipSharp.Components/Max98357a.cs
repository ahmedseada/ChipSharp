using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An Analog Devices (Maxim) MAX98357A, the class-D amplifier with an I2S input, on its usual breakout (LRC, BCLK, DIN,
/// GAIN, SD, GND, VIN) with a 4 to 8 Ohm speaker: 16-bit samples played, from 8 to 96 kHz, up to about 3 W at 5 V.
/// <c>new</c> starts the chip's I2S bus for it:
/// <code>
/// var amp = new Max98357a(bus: 0, bclk: 26, lrclk: 27, din: 22, sampleRate: 16_000, sd: 21);
/// amp.Tone(Note.A4, milliseconds: 500, volume: 4000);   // a square wave, 440 Hz, then silence
/// amp.Write(samples);                                   // a span of shorts: the sound itself
/// amp.Mute();                                           // SD low: the amplifier off
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it listens, as its datasheet has it (MAX98357A/MAX98357B, 19-7258, "Digital Audio Interface", Figure 4 and the
/// I2S timing table): a slave of the bus, it takes 32, 48 or 64 BCLK cycles a frame (16-, 24- or 32-bit data) at 8 to 96
/// kHz, the data most significant bit first one BCLK after LRCLK changes (the MAX98357A: I2S; the MAX98357B is
/// left-justified and does not suit), left with LRCLK low. The bus runs with 16-bit slots and every sample is sent in
/// both slots (<see cref="I2sChannels.Mono"/>), so whatever the amplifier plays, the left, the right or their mix, it is
/// the sample at full level.
/// </para>
/// <para>
/// SD (SD_MODE in the datasheet, Table 5) is shutdown and channel select by its voltage: below 0.16 V the amplifier is
/// off; 0.16 to 0.77 V it plays (left + right) / 2; 0.77 to 1.4 V the right; above 1.4 V the left. The breakout ties it
/// to VIN through a resistor that, with the chip's own 100 kOhm to GND, picks the mix. Given a pin, <c>new</c> drives it
/// high (the left: the sample) and <see cref="Mute"/> low (off: no hiss, under 1 uA from VIN), <see cref="Unmute"/> high
/// again; leave SD unconnected for an amplifier that is always on.
/// </para>
/// <para>
/// GAIN (the datasheet's Table 8) is wired, not driven: to GND through 100 kOhm 15 dB, to GND 12 dB, unconnected 9 dB
/// (the breakout as sold), to VDD 6 dB, to VDD through 100 kOhm 3 dB. Full scale at 9 dB is about 2.5 V of output peak;
/// start with small volumes (a few thousand of the 32767) and turn up.
/// </para>
/// <para>
/// <see cref="Write"/> and <see cref="Tone"/> put samples in the bus's ring and wait while it is full, so an interrupt
/// handler cannot call them; once the samples are in the ring the sound plays on while the program does other things,
/// and silence follows the last of them (docs/hardware/i2s.md says how on each chip). <see cref="Tone"/> makes a square
/// wave in a 64-sample buffer on the stack, whole numbers only: no heap, no floating point. A struct of 6 bytes. On .NET
/// itself <c>new</c> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Max98357a
{
    private readonly byte _bus;
    private readonly byte _sd;          // the SD pin + 1; 0 for none
    private readonly int _sampleRate;

    /// <summary>
    /// A MAX98357A on the I2S <paramref name="bus"/>: its BCLK on <paramref name="bclk"/>, LRC on
    /// <paramref name="lrclk"/> and DIN on <paramref name="din"/>, at <paramref name="sampleRate"/> samples a second (8_000
    /// to 96_000), and its SD on <paramref name="sd"/> (driven high: on; -1 for SD left to the breakout). Starts the bus
    /// (I2s.Open with 16-bit slots, sending only, each sample in both slots); it plays silence until written.
    /// </summary>
    public Max98357a(int bus, int bclk, int lrclk, int din, int sampleRate = 16_000, int sd = -1)
    {
        _bus = (byte)bus;
        _sampleRate = sampleRate;
        _sd = sd >= 0 && sd < 255 ? (byte)(sd + 1) : (byte)0;
        I2s.Open(bus, bclk, lrclk, -1, din, sampleRate, 16, I2sChannels.Mono);
        if (_sd != 0)
        {
            Pin.Write(sd, true);
            Pin.Output(sd);
        }
    }

    /// <summary>The I2S bus it is on.</summary>
    public readonly int Bus => _bus;

    /// <summary>The samples a second it plays.</summary>
    public readonly int SampleRate => _sampleRate;

    /// <summary>Plays <paramref name="samples"/>, each -32768 to 32767, after what was written before; waits while the ring is full.</summary>
    public readonly void Write(ReadOnlySpan<short> samples) => I2s.Write(_bus, samples);

    /// <summary>
    /// Plays a square wave of <paramref name="hertz"/> (1 to half the sample rate; any other plays silence) for
    /// <paramref name="milliseconds"/>, between +<paramref name="volume"/> and -<paramref name="volume"/> (0 to 32767);
    /// waits while the ring is full. The tones of <see cref="Note"/> suit: <c>amp.Tone(Note.C5, 200, 3000)</c>.
    /// </summary>
    public readonly void Tone(int hertz, int milliseconds, int volume)
    {
        volume = volume < 0 ? 0 : volume > short.MaxValue ? short.MaxValue : volume;
        var period = hertz > 0 && hertz <= _sampleRate / 2 ? _sampleRate / hertz : 0;
        var total = (int)((long)_sampleRate * (milliseconds < 0 ? 0 : milliseconds) / 1000);
        Span<short> buffer = stackalloc short[64];
        var phase = 0;
        while (total > 0)
        {
            var count = total < buffer.Length ? total : buffer.Length;
            for (var i = 0; i < count; i++)
            {
                buffer[i] = period == 0 ? (short)0 : (short)(phase < period / 2 ? volume : -volume);
                phase = phase + 1 == period ? 0 : phase + 1;
            }

            I2s.Write(_bus, buffer[..count]);
            total -= count;
        }
    }

    /// <summary>Plays <paramref name="milliseconds"/> of silence after what was written: a pause between sounds.</summary>
    public readonly void Silence(int milliseconds) => Tone(0, milliseconds, 0);

    /// <summary>SD low: the amplifier off (its output still, under 1 uA). Nothing without an SD pin.</summary>
    public readonly void Mute()
    {
        if (_sd != 0)
        {
            Pin.Write(_sd - 1, false);
        }
    }

    /// <summary>SD high: the amplifier on again, playing the left slot, which holds the sample. Nothing without an SD pin.</summary>
    public readonly void Unmute()
    {
        if (_sd != 0)
        {
            Pin.Write(_sd - 1, true);
        }
    }
}
