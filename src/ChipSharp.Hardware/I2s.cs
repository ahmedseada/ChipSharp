namespace ChipSharp.Hardware;

/// <summary>
/// Which of an I2S frame's two slots a program reads and writes: both (stereo), or one (a microphone whose L/R pin
/// picks its slot, an amplifier that plays one).
/// </summary>
public enum I2sChannels
{
    /// <summary>Both slots: the samples go left, right, left, right, ..., one span element a slot.</summary>
    Stereo = 0,

    /// <summary>
    /// The left slot only (WS low): one sample a frame. Received, the right slot is dropped; sent, the right slot is
    /// silent. An INMP441 with its L/R pin low sends in it.
    /// </summary>
    Left = 1,

    /// <summary>The right slot only (WS high): one sample a frame, the left slot dropped or silent. An INMP441 with L/R high.</summary>
    Right = 2,

    /// <summary>
    /// One sample a frame, sent in both slots (so an amplifier that plays the left, the right, or their mix, such as a
    /// MAX98357A as sold, plays it at full level); received, the left slot's.
    /// </summary>
    Mono = 3,
}

/// <summary>
/// The chip's I2S buses: digital audio on three wires, a bit clock (SCK, also called BCLK), a word select (WS, LRCLK)
/// that says which slot of a frame, left or right, the bits belong to, and a data line each way, for microphones
/// (INMP441, SPH0645), amplifiers (MAX98357A) and converters (PCM5102, PCM1808). The chip drives SCK and WS (it is the
/// bus's controller), one frame a sample period, and sends or receives each slot's sample most significant bit first,
/// in the Philips format: WS changes one SCK before a slot's first bit. <see cref="Open"/> a bus, then
/// <see cref="Read(int, Span{short})"/> what arrived and <see cref="Write(int, ReadOnlySpan{short})"/> what to play:
/// <code>
/// I2s.Open(0, sck: 26, ws: 27, dataIn: 28, dataOut: -1, sampleRate: 16_000, bits: 32, I2sChannels.Left);  // an INMP441
/// Span&lt;int&gt; samples = stackalloc int[256];
/// I2s.Read(0, samples);                 // 16 ms of sound: waits until 256 samples have arrived
/// </code>
/// ChipSharp.Components' <c>Inmp441</c> and <c>Max98357a</c> are the usual microphone and amplifier over it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Samples.</b> A sample is a whole number, signed, its full range the type's whatever the slot's width: a
/// <c>short</c> is a slot's top 16 bits (-32768 to 32767), an <c>int</c> its 32 (a 16-bit slot's sample in the top 16
/// bits, the bottom 16 zero; an INMP441's 24-bit sample in the top 24, the bottom 8 zero). So a program picks the type
/// for what it does, <c>short</c> for half the memory, <c>int</c> for every bit a part sends, and the same code works
/// with 16- and 32-bit slots. In <see cref="I2sChannels.Stereo"/> the elements are left, right, left, right; in the
/// others one a frame.
/// </para>
/// <para>
/// <b>Buffers.</b> The chip moves the samples itself, with DMA, into and out of a ring of buffers in the runtime's own
/// memory (none of the program's, no heap): it keeps receiving while the program does other things, and keeps sending
/// what was written, then silence. A program reads often enough that the ring does not fill (the chip's ring holds tens
/// of milliseconds: docs/hardware/i2s.md says how much on each), or the oldest samples are overwritten.
/// <see cref="Available"/> says how many samples wait, without waiting. Write returns once the samples are in the
/// ring, not once they are played; a few milliseconds of them wait there.
/// </para>
/// <para>
/// <b>Which chips have it.</b> A target whose file says <c>"i2s"</c> (how many buses) among its capabilities: the
/// ESP32 and the ESP32-S3 (their I2S peripherals, any pin through the GPIO matrix), the RP2040 and the RP2350 (a PIO
/// state machine with DMA, WS on the pin after SCK). <c>chipsharp check</c> refuses I2s on every other target, and a
/// constant pin, rate or width the target's file does not have. A bus, pin, rate or width the chip cannot take, a read
/// of a bus that does not receive, and a use before Open stop the program with a message that says why.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class I2s
{
    /// <summary>
    /// Starts <paramref name="bus"/> as the bus's controller: SCK on <paramref name="sck"/> and WS on
    /// <paramref name="ws"/> (driven from now on), receiving on <paramref name="dataIn"/> and sending on
    /// <paramref name="dataOut"/> (-1 for none: a microphone needs no dataOut, an amplifier no dataIn; one at least), at
    /// <paramref name="sampleRate"/> frames a second (8_000 to 96_000 on every chip that has I2S; 16_000 suits speech,
    /// 44_100 or 48_000 music), each slot <paramref name="bits"/> wide (16 or 32: SCK runs at 32 or 64 times the sample
    /// rate; a 24-bit part, an INMP441, sends in 32-bit slots), the program's samples in the slots
    /// <paramref name="channels"/> says. What is sent starts silent. Open again to change it (the ring starts empty).
    /// </summary>
    public static void Open(int bus, int sck, int ws, int dataIn, int dataOut, int sampleRate, int bits,
        I2sChannels channels) => throw ChipOnly.Method("I2s.Open");

    /// <summary>
    /// Fills <paramref name="samples"/> with what arrived, oldest first, each a slot's top 16 bits; waits until that many
    /// have arrived (at most the span's length over the sample rate). The bus must receive (a dataIn pin).
    /// </summary>
    public static void Read(int bus, Span<short> samples) => throw ChipOnly.Method("I2s.Read");

    /// <summary>
    /// Fills <paramref name="samples"/> with what arrived, oldest first, each a whole slot (a 16-bit slot's sample in the
    /// top 16 bits); waits until that many have arrived. The bus must receive (a dataIn pin).
    /// </summary>
    public static void Read(int bus, Span<int> samples) => throw ChipOnly.Method("I2s.Read");

    /// <summary>
    /// Puts <paramref name="samples"/> in the ring to be sent, each the top 16 bits of its slot (the rest zero); waits
    /// while the ring is full, and returns once the last is in it. The bus must send (a dataOut pin).
    /// </summary>
    public static void Write(int bus, ReadOnlySpan<short> samples) => throw ChipOnly.Method("I2s.Write");

    /// <summary>
    /// Puts <paramref name="samples"/> in the ring to be sent, each a whole slot (a 16-bit slot takes the top 16 bits);
    /// waits while the ring is full, and returns once the last is in it. The bus must send (a dataOut pin).
    /// </summary>
    public static void Write(int bus, ReadOnlySpan<int> samples) => throw ChipOnly.Method("I2s.Write");

    /// <summary>
    /// How many samples have arrived and wait to be read (in <see cref="I2sChannels.Stereo"/>, two a frame); a
    /// <see cref="Read(int, Span{int})"/> of that many returns at once. It does not wait; 0 on a bus that only sends.
    /// </summary>
    public static int Available(int bus) => throw ChipOnly.Method("I2s.Available");

    /// <summary>
    /// Stops <paramref name="bus"/>: SCK and WS stop, what waits in the ring is dropped, and the pins are inputs again.
    /// Nothing for a bus that is not open.
    /// </summary>
    public static void Close(int bus) => throw ChipOnly.Method("I2s.Close");
}
