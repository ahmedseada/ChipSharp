using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A strip or chain of APA102 addressable RGB LEDs (a "DotStar" strip), or of SK9822 ones, which take the same data, on an
/// SPI bus: the bus's clock to the LEDs' CI (clock in), its TX (MOSI) to their DI (data in). Open the bus at
/// <see cref="Frequency"/> in <see cref="Mode"/>, then make one over a buffer of <see cref="BytesPerLed"/> bytes for each
/// LED:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: Apa102.Frequency, mode: Apa102.Mode);  // CI on GPIO 18, DI on 19
/// Span&lt;byte&gt; leds = stackalloc byte[30 * Apa102.BytesPerLed];                         // 30 LEDs: 120 bytes
/// var strip = new Apa102(bus: 0, leds);
/// strip.Current = 8;                         // the LEDs' own brightness, 0 to 31, for the colours set next
/// strip.Set(0, Color.Red);                   // the first LED red
/// strip.Set(1, new Hsv(hue: 200));           // the second a blue
/// strip.Show();
/// </code>
/// Unlike a WS2812, an APA102 has a clock wire, so no timing is asked of the chip: any SPI clock up to the LEDs' works, on
/// any chip with SPI, the Uno too.
/// </summary>
/// <remarks>
/// <para>
/// What the LEDs take (Shiji Lighting's APA102 datasheet, iPixel LED: the data frame): a start frame of 32 zero bits;
/// then a frame of 32 bits for each LED, from the one nearest the chip, each bit read as CI rises: three 1 bits, 5 bits of
/// global brightness (0 to 31), and 8 bits each of blue, green and red, the high bit first; each LED keeps the first frame
/// that reaches it and passes the rest on, a bit later, from its CO and DO to the next one's CI and DI. The end: the data
/// lags half a clock at each LED, so a chain of n needs n / 2 more clocks after the last frame for it to reach the far end
/// (Tim's "Understanding the APA102 Superled", cpldcpu.com, 2014). The SK9822 (Opsco) takes the same frames, but
/// shows what it took only at the next frame of 32 zero bits, and its global brightness sets its current rather than a
/// slow PWM ("SK9822 - a clone of the APA102?", cpldcpu.com, 2016-12-13). So <see cref="Show"/> sends what that article proposes
/// for both: the start frame, the LEDs' frames, a reset frame of 32 zero bits and an end of (n + 15) / 16 zero bytes, at
/// least n / 2 zero bits, which neither LED takes as a frame (a frame starts with three 1 bits).
/// </para>
/// <para>
/// The buffer is the program's (a <c>stackalloc</c> of a constant size, n × <see cref="BytesPerLed"/>, or a static
/// array) and holds the LEDs' frames as they are sent, 4 bytes each, so <see cref="Set(int, int, int, int)"/> works the
/// bytes out at once and <see cref="Show"/> only sends them. The chain is as long as the buffer holds
/// (<see cref="Count"/>). <see cref="Brightness"/> scales the colours set after it, as value × (brightness + 1) / 256
/// (as <see cref="Ws2812.Brightness"/> does); <see cref="Current"/> is the LEDs' own 5-bit brightness for the LEDs set
/// after it, 31 at first: on an SK9822 it sets the current, so a dim colour keeps all 256 of its steps; on an APA102 it is
/// a PWM of about 440 Hz over the colours' own, which a camera may see flicker. The order is the colours' bytes in each
/// frame, as <see cref="Ws2812Order"/> names them: <see cref="Ws2812Order.Bgr"/> for the APA102 and the SK9822 by their
/// datasheets; an RGBW order counts as its RGB one.
/// </para>
/// <para>
/// The bus's clock: <see cref="Frequency"/>, 4 MHz, which every chip with SPI makes (the Uno at 16 MHz / 4) and which a
/// strip of a few metres carries; the LEDs take more, but each one passes the clock on with a delay, and a long strip may
/// want less (open the bus slower for it). <see cref="Mode"/> 0 (the clock low when idle, data
/// read as it rises, which the LEDs do); mode 3 works too. The bus's RX and chip select are not used. The LEDs run on 5 V
/// and want a high input of about 0.7 × VDD (3.5 V) on DI and CI, as CMOS inputs do: a 3.3 V chip drives them through a
/// 74AHCT125 level shifter (or a short strip straight, which often works, as with a WS2812).
/// </para>
/// <para>
/// How far it is proven: everything but <see cref="Show"/> runs on .NET too (<see cref="Pixel"/>,
/// <see cref="BufferSize"/>, <see cref="EndBytes"/>); the whole driver runs on the simulated Pico and Uno with a model of
/// the chain written from the datasheet (tools/rp2040-sim/devices/apa102.mjs: <c>--spi 0=apa102</c>), which decodes each
/// frame from the bus's bytes and prints the colours. It has not been tried with real LEDs.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Write"/> and <see cref="Spi.WriteByte"/>: ChipSharp compiles what a program calls of it
/// with the program. Nothing allocates and nothing stops the program: an LED outside the chain is not set, a value outside
/// its range is clamped. A <c>ref struct</c> over the buffer, with 4 bytes of its own (the bus, the order, the brightness,
/// the current), so it lives in a method (<c>Main</c>), not in a field, and an interrupt handler cannot use it.
/// </para>
/// </remarks>
public ref struct Apa102
{
    /// <summary>The SPI clock to open the bus at, in hertz: 4 MHz, which every chip with SPI makes.</summary>
    public const int Frequency = 4_000_000;

    /// <summary>The SPI mode to open the bus in: 0, the clock low when idle and the data read as it rises.</summary>
    public const int Mode = 0;

    /// <summary>The buffer's bytes for an LED: 4, its frame. A constant, so <c>stackalloc byte[30 * Apa102.BytesPerLed]</c> works.</summary>
    public const int BytesPerLed = 4;

    /// <summary>The highest <see cref="Current"/>: 31, the LEDs' full brightness.</summary>
    public const int MaxCurrent = 31;

    // an LED frame's first byte: three 1 bits, then the 5 bits of the global brightness
    private const int Marker = 0xE0;

    // the start frame and the SK9822's reset frame: 32 zero bits each
    private const int FrameBytes = 4;

    private readonly Span<byte> _leds;
    private readonly byte _bus;
    private readonly Ws2812Order _order;
    private byte _brightness;
    private byte _current;

    /// <summary>
    /// The chain on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets up at <see cref="Frequency"/>), as many LEDs
    /// as <paramref name="leds"/> holds (4 bytes each), its colours in <paramref name="order"/> (blue, green, red: the
    /// APA102's and the SK9822's): every LED off, at full brightness and current. Sends nothing yet.
    /// </summary>
    public Apa102(int bus, Span<byte> leds, Ws2812Order order = Ws2812Order.Bgr)
    {
        _leds = leds;
        _bus = (byte)bus;
        _order = order;
        _brightness = 255;
        _current = MaxCurrent;
        Clear();
    }

    /// <summary>The LEDs in the chain: as many as the buffer holds, 4 bytes each.</summary>
    public readonly int Count => _leds.Length / BytesPerLed;

    /// <summary>
    /// The brightness of the colours set from now on, 0 to 255 (clamped): each channel becomes value × (brightness + 1)
    /// / 256. 255 at first.
    /// </summary>
    public int Brightness
    {
        readonly get => _brightness;
        set => _brightness = (byte)(value < 0 ? 0 : value > 255 ? 255 : value);
    }

    /// <summary>
    /// The LEDs' own brightness for the LEDs set from now on, 0 to 31 (clamped): the 5 bits of global brightness in each
    /// frame. 31 at first.
    /// </summary>
    public int Current
    {
        readonly get => _current;
        set => _current = (byte)(value < 0 ? 0 : value > MaxCurrent ? MaxCurrent : value);
    }

    /// <summary>LED <paramref name="index"/> (0 the first, nearest the chip) at <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>, 0 to 255 each.</summary>
    public void Set(int index, int red, int green, int blue)
    {
        if ((uint)index < (uint)Count)
        {
            Pixel(red, green, blue, _current, _order, _brightness, _leds.Slice(index * BytesPerLed, BytesPerLed));
        }
    }

    /// <summary>LED <paramref name="index"/> at <paramref name="color"/>: a name (<c>Color.Orange</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Set(int index, Rgb color) => Set(index, color.Red, color.Green, color.Blue);

    /// <summary>Every LED at <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>.</summary>
    public void Fill(int red, int green, int blue)
    {
        var count = Count;
        if (count == 0)
        {
            return;
        }

        // the first LED's frame worked out once, the others copies of it
        var first = _leds.Slice(0, BytesPerLed);
        Pixel(red, green, blue, _current, _order, _brightness, first);
        for (var i = 1; i < count; i++)
        {
            first.CopyTo(_leds.Slice(i * BytesPerLed, BytesPerLed));
        }
    }

    /// <summary>Every LED at <paramref name="color"/>: a name (<c>Color.Orange</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Fill(Rgb color) => Fill(color.Red, color.Green, color.Blue);

    /// <summary>Every LED off (at the next <see cref="Show"/>).</summary>
    public void Clear() => Fill(0, 0, 0);

    /// <summary>
    /// Sends the chain its colours: the start frame, the LEDs' frames, the SK9822's reset frame and the end
    /// (<see cref="EndBytes"/> zero bytes in all after the LEDs). An APA102 shows its colour as its frame reaches it, an
    /// SK9822 at the reset frame.
    /// </summary>
    public readonly void Show()
    {
        var count = Count;
        if (count == 0)
        {
            return;                                 // made with default, or a buffer too short for an LED
        }

        Zeros(FrameBytes);
        Spi.Write(_bus, _leds.Slice(0, count * BytesPerLed));
        Zeros(EndBytes(count));
    }

    /// <summary>The bytes of the buffer for <paramref name="count"/> LEDs: 4 each.</summary>
    public static int BufferSize(int count) => count < 0 ? 0 : count * BytesPerLed;

    /// <summary>
    /// The zero bytes <see cref="Show"/> sends after the frames of <paramref name="count"/> LEDs: 4 (the SK9822's reset
    /// frame) and (count + 15) / 16, at least count / 2 bits, for the data to reach the far end.
    /// </summary>
    public static int EndBytes(int count) => FrameBytes + (count < 0 ? 0 : (count + 15) / 16);

    /// <summary>
    /// The frame of one LED into the first 4 bytes of <paramref name="frame"/>: 224 + <paramref name="current"/> (0 to 31,
    /// clamped), then the colour at <paramref name="brightness"/> (0 to 255; each channel value × (brightness + 1) / 256)
    /// in <paramref name="order"/>.
    /// </summary>
    public static void Pixel(int red, int green, int blue, int current, Ws2812Order order, int brightness, Span<byte> frame)
    {
        int first, second, third;
        switch (order)
        {
            case Ws2812Order.Rgb:
            case Ws2812Order.Rgbw:
                first = red; second = green; third = blue;
                break;
            case Ws2812Order.Grb:
            case Ws2812Order.Grbw:
                first = green; second = red; third = blue;
                break;
            case Ws2812Order.Brg:
                first = blue; second = red; third = green;
                break;
            case Ws2812Order.Rbg:
                first = red; second = blue; third = green;
                break;
            case Ws2812Order.Gbr:
                first = green; second = blue; third = red;
                break;
            default:                                // Bgr: the APA102's and the SK9822's
                first = blue; second = green; third = red;
                break;
        }

        frame[0] = (byte)(Marker | (current < 0 ? 0 : current > MaxCurrent ? MaxCurrent : current));
        frame[1] = (byte)Ws2812.Scale(first, brightness);
        frame[2] = (byte)Ws2812.Scale(second, brightness);
        frame[3] = (byte)Ws2812.Scale(third, brightness);
    }

    /// <summary><paramref name="count"/> zero bytes on the bus.</summary>
    private readonly void Zeros(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Spi.WriteByte(_bus, 0);
        }
    }
}
