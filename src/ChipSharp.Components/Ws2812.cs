using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A chain of WS2812B addressable RGB LEDs (a "NeoPixel" strip or ring, or the one LED on an ESP32-S3-DevKitC-1,
/// ESP32-C5-DevKitC-1 or ESP32-C6 SuperMini), or of SK6812 and SK6812RGBW ones, driven through an SPI bus's TX (MOSI)
/// pin. Open the bus at <see cref="Frequency"/> in <see cref="Mode"/>, then make one over a buffer of
/// <see cref="BytesPerLed"/> bytes for each LED:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: Ws2812.Frequency, mode: Ws2812.Mode); // the LEDs' DIN on GPIO 19
/// Span&lt;byte&gt; bits = stackalloc byte[8 * Ws2812.BytesPerLed];                          // 8 LEDs: 96 bytes
/// var strip = new Ws2812(bus: 0, bits);
/// strip.Brightness = 64;                                                              // a quarter, for the colours set next
/// strip.Set(0, 255, 0, 0);                                                            // the first LED red
/// strip.Fill(0, 0, 255);                                                              // or every LED blue
/// strip.Show();
/// </code>
/// The SCK pin toggles while the bus sends: leave it unconnected, or give it a pin nothing else uses.
/// </summary>
/// <remarks>
/// <para>
/// What the LEDs take (Worldsemi's WS2812B-V5/W datasheet, "Data Transfer Time" and "Composition of 24bit data"): each LED
/// takes 24 bits, green, red and blue, high bit first, keeps the first 24 that reach it and passes the rest on from DOUT
/// to the next one's DIN; a low longer than the reset time (RES, above 280 µs) ends the frame and every LED shows what it
/// took. A bit is a high pulse and a low: a 0 is high for T0H 220 to 380 ns and low for T0L 580 ns to 1 µs, a 1 high
/// for T1H 580 ns to 1 µs and low for T1L 580 ns to 1 µs. The SK6812 (LED Color, SPC/SK6812 rev. 01, "The data
/// transmission time") wants 0.3, 0.9, 0.6 and 0.6 µs, each ± 0.15 µs, and a reset of 80 µs; the SK6812RGBW (Opsco,
/// SPC/SK6812RGBW rev. 01, sections 10 and 13) the same times, and 32 bits: red, green, blue, then white. The WS2812B
/// before V5 (Worldsemi's earlier WS2812B datasheet, "Data transfer time") wants 0.4, 0.85, 0.8 and 0.45 µs, each
/// ± 150 ns, and a reset above 50 µs.
/// </para>
/// <para>
/// How it makes them: C# cannot time a pin to a tenth of a microsecond, but an SPI controller times its TX pin to its
/// clock, so the bus draws the pulses: 4 bits of the bus for each bit of an LED, 1000 for a 0 and 1100 for a 1
/// (<see cref="Ws2812Timing.V5"/>), two of an LED's bits in each byte, the first in the high nibble. At a bus clock of
/// 3.0 to 3.45 MHz (a bit of the bus 290 to 333 ns) that is every time of the WS2812B-V5's table, and of the SK6812's and
/// the SK6812RGBW's (whose window, 2.86 to 4.0 MHz, holds it). The earlier WS2812B's 1 wants its low at 600 ns or less,
/// which 1100 never meets alongside its high: <see cref="Ws2812Timing.Classic"/> sends 1110 for a 1, which meets that
/// datasheet's every time from 3.15 to 3.33 MHz. Every byte starts high and ends low, so a pause between two bytes
/// only makes a low longer, never a high. <see cref="Show"/> sends the whole buffer with one <see cref="Spi.Write"/>,
/// then waits <see cref="ResetMicroseconds"/> (300 µs, above every datasheet's reset) while the line rests low: the
/// RP2040's controller forces its TX low when idle (RP2040 datasheet 4.4.3.10 to 4.4.3.13: "the transmit data line
/// SSPTXD is arbitrarily forced LOW"); on the other chips the line keeps the last bit sent, a 0, as far as their
/// manuals go (a logic analyser has not looked yet).
/// </para>
/// <para>
/// The bus's clock: <see cref="Frequency"/>, 3.4 MHz, which each chip makes as the nearest at or below it (docs/
/// components/displays.md has the table): the RP2040 3.289 MHz (125 MHz / 38), the ESP32, ESP32-S3 and ESP32-C6
/// 3.333 MHz (40 MHz / 12), the ESP32-C5 3.2 MHz (48 MHz / 15): every datasheet's times, with either timing. The
/// CH32V003 makes 3.0 MHz (48 MHz / 16), at which a 0's low is the V5's 1 µs exactly, but its runtime sends a byte only
/// once the one before has come back (RXNE), and that pause makes it longer. The others' SPI clocks miss the window,
/// so their buses cannot draw the bits: the ATmega328P and ATmega32U4 (16 MHz / 2, 4, 8, ...: 4 or 2 MHz), the
/// STM8S103 (likewise), the STM32F103 (72 MHz / 16 or 32: 4.5 or 2.25 MHz), the ATtiny85 (its USI, 500 kHz at most)
/// and the ESP8266 (its SPI in software, 2 MHz at most). A pin output timed by the chip itself drives them (below): on
/// the AVRs a loop counted in the clock's cycles.
/// </para>
/// <para>
/// How the bytes go out: the RP2040's controller sends them from its FIFO, which the runtime keeps filled, and in
/// <see cref="Mode"/> 1 (SPH 1) it keeps its frame signal low from one byte to the next (datasheet 4.4.3.11); in modes
/// 0 and 2 (SPH 0) it pulses the frame signal high between bytes (4.4.3.10), a pause that its figure 92 draws as about
/// a bit and a half of the bus, which would stretch a 0's low past 1 µs. The ESP chips send 64 bytes at a time (a
/// transaction of their 16 data registers), back to back within one; between two the line rests low for the time
/// the runtime takes to load the next 64, a few microseconds: longer than the datasheets' 1 µs for a low, far shorter
/// than the reset. A chain of up to 5 LEDs (60 bytes; 4 RGBW ones) is one transaction, the boards' own LED too.
/// </para>
/// <para>
/// The buffer is the program's (a <c>stackalloc</c> of a constant size, n × <see cref="BytesPerLed"/> or n ×
/// <see cref="BytesPerRgbwLed"/>, or a static array) and holds what the bus sends: 4 bytes for each channel, 12 for an
/// LED, 16 for an RGBW one (<see cref="BufferSize"/> works it out), so <see cref="Set(int, int, int,
/// int)"/> works the bits out at once and <see cref="Show"/> only sends them. The chain is as long as the buffer holds
/// (<see cref="Count"/>); bytes past the last whole LED are left alone. <see cref="Brightness"/> scales the colours set
/// after it, as value × (brightness + 1) / 256, so 255 keeps them and 0 turns them off; colours set before keep their
/// brightness. The order is the LEDs' (<see cref="Ws2812Order"/>): GRB for the WS2812B and the SK6812, RGBW for the
/// SK6812RGBW by its datasheet; a chain whose red and green come out the other way round takes another.
/// </para>
/// <para>
/// The other way out: a pin the chip times itself, a bit stream (ChipSharp.Hardware's Bitstream: the RP2040's and the
/// RP2350's PIO, the RMT of the ESP32, ESP32-S3, C3, C5 and C6, and on the ATmega328P, the ATmega32U4 and the ATtiny85
/// a loop counted in the clock's cycles, at 8, 16 and 16.5 MHz), which <see cref="Ws2812Pin"/> drives with the same
/// members over the colours themselves, 3 bytes for an LED, on any pin; the RP2350-Zero's LED, on GP16 (SPI0's RX, not
/// a TX), only so, the ESP boards' own LEDs most simply so (no SCK pin to give up), and the Uno's chain the one way
/// within the datasheets' times. A struct of its own rather than a constructor of this one: ChipSharp compiles what a
/// program's calls reach, and one <see cref="Show"/> for both would reach the bit stream on every chip, which every
/// chip without one refuses.
/// </para>
/// <para>
/// How it is tested so far: on .NET, the bits of each channel value (every value, both timings) decoded back with the
/// datasheet's times at each chip's clock, every colour order and the RGBW one, the brightness scale, the buffer's size
/// and a chain's bytes after <see cref="Set(int, int, int, int)"/>, <see cref="Fill(int, int, int)"/> and
/// <see cref="Clear"/>; a PC test that checks and lowers a program of it for the Uno and the Pico (no heap, no
/// floating-point code, the runtime's SPI and wait functions only); and runs in both simulators, whose WS2812 chain
/// (tools/rp2040-sim/devices/ws2812.mjs) decodes the bus's bits back into colours and holds the bus's clock against the
/// datasheet's times: the Pico's frames within them, the Uno's 2 MHz outside them. A board comes later.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Write"/> and <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program
/// calls of it with the program. Nothing allocates and nothing stops the program: an LED outside the chain is not set,
/// a value outside 0 to 255 is clamped. A <c>ref struct</c> over the buffer, with 4 bytes of its own (the bus, the
/// order, the timing, the brightness), so it lives in a method (<c>Main</c>), not in a field, and an interrupt handler
/// cannot use it. On .NET everything but <see cref="Show"/> runs as it is; <see cref="Show"/> reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public ref struct Ws2812
{
    /// <summary>
    /// The SPI clock to open the bus at, in hertz: 3.4 MHz, which each chip takes down to the nearest it makes, 3.0 to
    /// 3.33 MHz on the chips whose buses can draw the bits.
    /// </summary>
    public const int Frequency = 3_400_000;

    /// <summary>
    /// The SPI mode to open the bus in: 1, in which the RP2040's controller does not pulse its frame signal between
    /// bytes (it does in modes 0 and 2); the other chips' buses send the same in any mode.
    /// </summary>
    public const int Mode = 1;

    /// <summary>
    /// How long <see cref="Show"/> keeps the line low after the bits, in microseconds: 300, above the WS2812B-V5's
    /// reset (280 µs), the SK6812's (80 µs) and the earlier WS2812B's (50 µs).
    /// </summary>
    public const int ResetMicroseconds = 300;

    /// <summary>The bytes the bus sends for a channel of 8 bits: 4 (4 bits of the bus for each bit, two in a byte).</summary>
    public const int BytesPerChannel = 4;

    /// <summary>The buffer's bytes for an LED of 3 channels: 12. A constant, so <c>stackalloc byte[8 * Ws2812.BytesPerLed]</c> works.</summary>
    public const int BytesPerLed = 3 * BytesPerChannel;

    /// <summary>The buffer's bytes for an RGBW LED (<see cref="Ws2812Order.Grbw"/>, <see cref="Ws2812Order.Rgbw"/>): 16.</summary>
    public const int BytesPerRgbwLed = 4 * BytesPerChannel;

    // what the bus sends for a 0 (1000), and for a 1 (Ws2812Timing.V5: 1100; Classic: 1110), a nibble each
    private const int Zero = 0b1000;
    private const int OneV5 = 0b1100;
    private const int OneClassic = 0b1110;

    private readonly Span<byte> _bits;
    private readonly byte _bus;
    private readonly Ws2812Order _order;
    private readonly Ws2812Timing _timing;
    private byte _brightness;

    /// <summary>
    /// The chain on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets up at <see cref="Frequency"/>), as many
    /// LEDs as <paramref name="bits"/> holds (<see cref="BufferSize"/> bytes for each), taking their colours in
    /// <paramref name="order"/> with <paramref name="timing"/>'s bits: every LED off, at full brightness. Sends nothing
    /// yet.
    /// </summary>
    public Ws2812(int bus, Span<byte> bits, Ws2812Order order = Ws2812Order.Grb, Ws2812Timing timing = Ws2812Timing.V5)
    {
        _bits = bits;
        _bus = (byte)bus;
        _order = order;
        _timing = timing;
        _brightness = 255;
        Clear();
    }

    /// <summary>The LEDs in the chain: as many as the buffer holds.</summary>
    public readonly int Count => _bits.Length / Stride(_order);

    /// <summary>
    /// The brightness of the colours set from now on, 0 to 255 (clamped): each channel becomes value × (brightness +
    /// 1) / 256. 255 at first.
    /// </summary>
    public int Brightness
    {
        readonly get => _brightness;
        set => _brightness = (byte)Clamp(value);
    }

    /// <summary>LED <paramref name="index"/> (0 the first, nearest the chip) at <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>, 0 to 255 each; white 0 on an RGBW chain.</summary>
    public void Set(int index, int red, int green, int blue) => Set(index, red, green, blue, 0);

    /// <summary>LED <paramref name="index"/> at the colour and <paramref name="white"/> (an RGBW chain's; an RGB one has none).</summary>
    public void Set(int index, int red, int green, int blue, int white)
    {
        var stride = Stride(_order);
        if ((uint)index < (uint)(_bits.Length / stride))
        {
            Pixel(red, green, blue, white, _order, _timing, _brightness, _bits.Slice(index * stride, stride));
        }
    }

    /// <summary>
    /// LED <paramref name="index"/> at <paramref name="color"/>: a name (<c>Color.Orange</c>), an <see cref="Rgb"/> or an
    /// <see cref="Hsv"/>; white 0 on an RGBW chain.
    /// </summary>
    public void Set(int index, Rgb color) => Set(index, color.Red, color.Green, color.Blue, 0);

    /// <summary>Every LED at <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>.</summary>
    public void Fill(int red, int green, int blue) => Fill(red, green, blue, 0);

    /// <summary>Every LED at the colour and <paramref name="white"/>.</summary>
    public void Fill(int red, int green, int blue, int white)
    {
        var stride = Stride(_order);
        var count = _bits.Length / stride;
        if (count == 0)
        {
            return;
        }

        // the first LED's bits worked out once, the others copies of them
        var first = _bits.Slice(0, stride);
        Pixel(red, green, blue, white, _order, _timing, _brightness, first);
        for (var i = 1; i < count; i++)
        {
            first.CopyTo(_bits.Slice(i * stride, stride));
        }
    }

    /// <summary>Every LED at <paramref name="color"/>: a name (<c>Color.Orange</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Fill(Rgb color) => Fill(color.Red, color.Green, color.Blue, 0);

    /// <summary>Every LED off (at the next <see cref="Show"/>).</summary>
    public void Clear() => Fill(0, 0, 0, 0);

    /// <summary>
    /// Sends the chain its colours, then keeps the line low for <see cref="ResetMicroseconds"/>, after which the LEDs
    /// show them.
    /// </summary>
    public readonly void Show()
    {
        var length = Count * Stride(_order);
        if (length == 0)
        {
            return;                                 // made with default, or a buffer too short for an LED
        }

        Spi.Write(_bus, _bits.Slice(0, length));
        Timing.DelayMicroseconds(ResetMicroseconds);
    }

    /// <summary>The bytes of the buffer for <paramref name="count"/> LEDs taking <paramref name="order"/>: 12 each, 16 for RGBW.</summary>
    public static int BufferSize(int count, Ws2812Order order = Ws2812Order.Grb) => count < 0 ? 0 : count * Stride(order);

    /// <summary>The channels of an LED taking <paramref name="order"/>: 3, or 4 for RGBW.</summary>
    public static int Channels(Ws2812Order order) => order >= Ws2812Order.Grbw ? 4 : 3;

    /// <summary><paramref name="value"/> (0 to 255) at <paramref name="brightness"/> (0 to 255): value × (brightness + 1) / 256.</summary>
    public static int Scale(int value, int brightness) => (Clamp(value) * (Clamp(brightness) + 1)) >> 8;

    /// <summary>
    /// The 4 bytes the bus sends for a channel's <paramref name="value"/> (0 to 255, clamped) into
    /// <paramref name="bits"/>: its bits from the highest, two to a byte, each as 1000 (a 0) or, by
    /// <paramref name="timing"/>, 1100 or 1110 (a 1).
    /// </summary>
    public static void Encode(int value, Ws2812Timing timing, Span<byte> bits)
    {
        var level = Clamp(value);
        var one = timing == Ws2812Timing.Classic ? OneClassic : OneV5;
        for (var i = 0; i < BytesPerChannel; i++)
        {
            var high = (level >> (7 - 2 * i)) & 1;
            var low = (level >> (6 - 2 * i)) & 1;
            bits[i] = (byte)(((high != 0 ? one : Zero) << 4) | (low != 0 ? one : Zero));
        }
    }

    /// <summary>
    /// The bytes the bus sends for one LED into <paramref name="bits"/> (<see cref="Channels"/> × 4 of them): the
    /// colour at <paramref name="brightness"/>, its channels in <paramref name="order"/>, each <see cref="Encode"/>d.
    /// </summary>
    public static void Pixel(int red, int green, int blue, int white, Ws2812Order order, Ws2812Timing timing,
        int brightness, Span<byte> bits)
    {
        int first, second, third;
        switch (order)
        {
            case Ws2812Order.Rgb:
            case Ws2812Order.Rgbw:
                first = red; second = green; third = blue;
                break;
            case Ws2812Order.Brg:
                first = blue; second = red; third = green;
                break;
            case Ws2812Order.Bgr:
                first = blue; second = green; third = red;
                break;
            case Ws2812Order.Rbg:
                first = red; second = blue; third = green;
                break;
            case Ws2812Order.Gbr:
                first = green; second = blue; third = red;
                break;
            default:                                // Grb, Grbw
                first = green; second = red; third = blue;
                break;
        }

        Encode(Scale(first, brightness), timing, bits.Slice(0, BytesPerChannel));
        Encode(Scale(second, brightness), timing, bits.Slice(BytesPerChannel, BytesPerChannel));
        Encode(Scale(third, brightness), timing, bits.Slice(2 * BytesPerChannel, BytesPerChannel));
        if (Channels(order) == 4)
        {
            Encode(Scale(white, brightness), timing, bits.Slice(3 * BytesPerChannel, BytesPerChannel));
        }
    }

    private static int Stride(Ws2812Order order) => Channels(order) * BytesPerChannel;

    private static int Clamp(int value) => value < 0 ? 0 : value > 255 ? 255 : value;
}

/// <summary>The order in which an LED takes its channels, each high bit first.</summary>
public enum Ws2812Order : byte
{
    /// <summary>Green, red, blue: the WS2812B's and the SK6812's (their datasheets' 24-bit data).</summary>
    Grb = 0,

    /// <summary>Red, green, blue.</summary>
    Rgb = 1,

    /// <summary>Blue, red, green.</summary>
    Brg = 2,

    /// <summary>Blue, green, red.</summary>
    Bgr = 3,

    /// <summary>Red, blue, green.</summary>
    Rbg = 4,

    /// <summary>Green, blue, red.</summary>
    Gbr = 5,

    /// <summary>Green, red, blue, white: 32 bits, for an RGBW chain that takes green first.</summary>
    Grbw = 6,

    /// <summary>Red, green, blue, white: 32 bits, the SK6812RGBW's (its datasheet's section 13).</summary>
    Rgbw = 7,
}

/// <summary>
/// Which datasheet's times the bits meet: what the bus sends for a 1 (<see cref="Ws2812"/>), or the times a pin's bits
/// are asked for (<see cref="Ws2812Pin"/>: <see cref="Ws2812Pin.ZeroHigh"/>, <see cref="Ws2812Pin.OneHigh"/>,
/// <see cref="Ws2812Pin.Period"/>).
/// </summary>
public enum Ws2812Timing : byte
{
    /// <summary>
    /// 1100 for a 1: the WS2812B-V5's times at a bus clock of 3.0 to 3.45 MHz, the SK6812's and the SK6812RGBW's at
    /// 2.86 to 4.0 MHz. On a pin, a 0 high 300 ns, a 1 high 625 ns, 1250 a bit: the middle of both tables.
    /// </summary>
    V5 = 0,

    /// <summary>
    /// 1110 for a 1: the earlier WS2812B datasheet's times (a 1's low 600 ns at most) at 3.15 to 3.33 MHz. On a pin, its
    /// own 400 and 800 ns of 1250.
    /// </summary>
    Classic = 1,
}
