using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A chain of WS2812B LEDs (or SK6812 and SK6812RGBW ones) on a pin the chip times itself (ChipSharp.Hardware's
/// <see cref="Bitstream"/>): <see cref="Ws2812"/>'s second way out, for a pin no SPI bus's TX reaches, such as the
/// RP2350-Zero's own LED on GPIO 16, and the simplest way to the ESP boards' own LEDs (the ESP32-C6 SuperMini's on GPIO 8,
/// the ESP32-C5-DevKitC-1's on GPIO 27, the ESP32-S3 boards' on GPIO 48 or 38: each board file's "RGB_LED"). The same
/// members as <see cref="Ws2812"/>, over a buffer of the colours themselves,
/// <see cref="BytesPerLed"/> bytes for each LED:
/// <code>
/// Span&lt;byte&gt; colours = stackalloc byte[8 * Ws2812Pin.BytesPerLed];   // 8 LEDs: 24 bytes
/// var strip = new Ws2812Pin(pin: 16, colours);                            // the LEDs' DIN on GPIO 16
/// strip.Brightness = 64;                                                  // a quarter, for the colours set next
/// strip.Set(0, 255, 0, 0);                                                // the first LED red
/// strip.Fill(0, 0, 255);                                                  // or every LED blue
/// strip.Show();
/// </code>
/// Only a chip with a bit stream has it (its target file's <c>"bitstream": true</c>: the RP2040 and the RP2350, through
/// PIO; the ESP32, S3, C3, C5 and C6, through the RMT; the ATmega328P, the ATmega32U4 and the ATtiny85, through a loop
/// counted in the clock's cycles); <c>chipsharp check</c> refuses it on any other, where <see cref="Ws2812"/> over an
/// SPI bus may serve, and refuses a constant pin the board keeps for itself (its <c>"pinFunctions"."bitstream"</c>:
/// a USB pin, the flash's, an ESP32's input-only GPIO 34-39, a Nano's A6 and A7).
/// </summary>
/// <remarks>
/// <para>
/// What the LEDs take is <see cref="Ws2812"/>'s: 24 bits an LED (green, red, blue, high bit first; 32 for an SK6812RGBW),
/// each a high then a low, the high's length the bit, and a low longer than the reset time ends the frame. How it makes
/// them: <see cref="Show"/> sets the pin up as a bit stream with the timing's times (<see cref="ZeroHigh"/>,
/// <see cref="OneHigh"/>, <see cref="Period"/>; at once when it is one already) and writes the buffer, whose bytes are
/// the bits as they go; the bit stream keeps the line low for <see cref="Ws2812.ResetMicroseconds"/> (300 µs) after the
/// last, above every datasheet's reset. The times, in nanoseconds:
/// </para>
/// <list type="bullet">
/// <item><see cref="Ws2812Timing.V5"/>: a 0 high 300 and low 950, a 1 high 625 and low 625, 1250 a bit (800 kHz): the
/// middle of what the WS2812B-V5 (Worldsemi, "Data Transfer Time": T0H 220 to 380, T0L and T1H and T1L 580 to 1000) and
/// the SK6812 (0.3, 0.9, 0.6 and 0.6 µs, each ± 0.15 µs) both take, at least 45 ns inside each.</item>
/// <item><see cref="Ws2812Timing.Classic"/>: 400 and 850, 800 and 450, 1250 a bit: the earlier WS2812B datasheet's own
/// times (each ± 150 ns), whose 1's low of 600 ns at most no time of the WS2812B-V5's 1 (580 ns or more) leaves room
/// for.</item>
/// </list>
/// <para>
/// The chip makes each time as nearly as its clock divides: on the RP2040 (125 MHz, 8 ns) and the RP2350 (150 MHz,
/// 6.7 ns) within 20 ns, on the ESP32s' RMT (25 ns ticks; 20.8 ns on the C5) exactly for both timings, and on the AVRs
/// to a cycle of the clock (V5: 313 and 625 ns of 1250 at 16 MHz, 250 and 625 at 8 MHz, 303 and 606 of 1212 at 16.5
/// MHz), every time inside the tables (docs/hardware/bitstream.md has each chip's). On the AVRs interrupts wait while
/// the bits go, some 30 µs an LED.
/// </para>
/// <para>
/// The buffer is the program's (a <c>stackalloc</c> of a constant size, n × <see cref="BytesPerLed"/> or n ×
/// <see cref="BytesPerRgbwLed"/>, or a static array) and holds the colours as the LEDs take them, in their order and at
/// their brightness, so <see cref="Set(int, int, int, int)"/> works them out at once and <see cref="Show"/> only sends
/// them. The chain is as long as the buffer holds (<see cref="Count"/>); bytes past the last whole LED are left alone.
/// <see cref="Brightness"/>, the colour orders and the timings are <see cref="Ws2812"/>'s.
/// </para>
/// <para>
/// Plain C# over <see cref="Bitstream.Open"/> and <see cref="Bitstream.Write"/>: ChipSharp compiles what a program calls
/// of it with the program. Nothing allocates, and nothing stops the program but a pin the chip has no bit stream on: an
/// LED outside the chain is not set, a value outside 0 to 255 is clamped. A <c>ref struct</c> over the buffer, with 8
/// bytes of its own (the pin, the order, the timing, the brightness), so it lives in a method (<c>Main</c>), not in a
/// field, and an interrupt handler cannot use it. On .NET everything but <see cref="Show"/> runs as it is;
/// <see cref="Show"/> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// <para>
/// Not yet tried on a real board: the PC tests check the bytes and the times, and both simulators decode the pin's
/// pulses back into colours (docs/components/displays.md says how far each goes).
/// </para>
/// </remarks>
public ref struct Ws2812Pin
{
    /// <summary>The buffer's bytes for an LED of 3 channels: 3. A constant, so <c>stackalloc byte[8 * Ws2812Pin.BytesPerLed]</c> works.</summary>
    public const int BytesPerLed = 3;

    /// <summary>The buffer's bytes for an RGBW LED (<see cref="Ws2812Order.Grbw"/>, <see cref="Ws2812Order.Rgbw"/>): 4.</summary>
    public const int BytesPerRgbwLed = 4;

    private readonly Span<byte> _colours;
    private readonly int _pin;
    private readonly Ws2812Order _order;
    private readonly Ws2812Timing _timing;
    private byte _brightness;

    /// <summary>
    /// The chain on <paramref name="pin"/>, as many LEDs as <paramref name="colours"/> holds (<see cref="BufferSize"/>
    /// bytes for each), taking their colours in <paramref name="order"/> at <paramref name="timing"/>'s times: every LED
    /// off, at full brightness. Sends nothing yet, and leaves the pin as it is until the first <see cref="Show"/>.
    /// </summary>
    public Ws2812Pin(int pin, Span<byte> colours, Ws2812Order order = Ws2812Order.Grb, Ws2812Timing timing = Ws2812Timing.V5)
    {
        _colours = colours;
        _pin = pin;
        _order = order;
        _timing = timing;
        _brightness = 255;
        Clear();
    }

    /// <summary>The LEDs in the chain: as many as the buffer holds.</summary>
    public readonly int Count => _colours.Length / Ws2812.Channels(_order);

    /// <summary>
    /// The brightness of the colours set from now on, 0 to 255 (clamped): each channel becomes value × (brightness +
    /// 1) / 256. 255 at first.
    /// </summary>
    public int Brightness
    {
        readonly get => _brightness;
        set => _brightness = (byte)(value < 0 ? 0 : value > 255 ? 255 : value);
    }

    /// <summary>LED <paramref name="index"/> (0 the first, nearest the chip) at <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>, 0 to 255 each; white 0 on an RGBW chain.</summary>
    public void Set(int index, int red, int green, int blue) => Set(index, red, green, blue, 0);

    /// <summary>LED <paramref name="index"/> at the colour and <paramref name="white"/> (an RGBW chain's; an RGB one has none).</summary>
    public void Set(int index, int red, int green, int blue, int white)
    {
        var stride = Ws2812.Channels(_order);
        if ((uint)index < (uint)(_colours.Length / stride))
        {
            Pixel(red, green, blue, white, _order, _brightness, _colours.Slice(index * stride, stride));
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
        var stride = Ws2812.Channels(_order);
        var count = _colours.Length / stride;
        if (count == 0)
        {
            return;
        }

        // the first LED's bytes worked out once, the others copies of them
        var first = _colours.Slice(0, stride);
        Pixel(red, green, blue, white, _order, _brightness, first);
        for (var i = 1; i < count; i++)
        {
            first.CopyTo(_colours.Slice(i * stride, stride));
        }
    }

    /// <summary>Every LED at <paramref name="color"/>: a name (<c>Color.Orange</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Fill(Rgb color) => Fill(color.Red, color.Green, color.Blue, 0);

    /// <summary>Every LED off (at the next <see cref="Show"/>).</summary>
    public void Clear() => Fill(0, 0, 0, 0);

    /// <summary>
    /// Sends the chain its colours on the pin (made a bit stream at the timing's times first, at once when it is one
    /// already), then keeps the line low for <see cref="Ws2812.ResetMicroseconds"/>, after which the LEDs show them.
    /// </summary>
    public readonly void Show()
    {
        var length = Count * Ws2812.Channels(_order);
        if (length == 0)
        {
            return;                                 // made with default, or a buffer too short for an LED
        }

        Bitstream.Open(_pin, ZeroHigh(_timing), OneHigh(_timing), Period(_timing), Ws2812.ResetMicroseconds * 1000);
        Bitstream.Write(_pin, _colours.Slice(0, length));
    }

    /// <summary>The bytes of the buffer for <paramref name="count"/> LEDs taking <paramref name="order"/>: 3 each, 4 for RGBW.</summary>
    public static int BufferSize(int count, Ws2812Order order = Ws2812Order.Grb) =>
        count < 0 ? 0 : count * Ws2812.Channels(order);

    /// <summary>How long a 0 is high with <paramref name="timing"/>, in nanoseconds: 300 (V5), 400 (Classic).</summary>
    public static int ZeroHigh(Ws2812Timing timing) => timing == Ws2812Timing.Classic ? 400 : 300;

    /// <summary>How long a 1 is high with <paramref name="timing"/>, in nanoseconds: 625 (V5), 800 (Classic).</summary>
    public static int OneHigh(Ws2812Timing timing) => timing == Ws2812Timing.Classic ? 800 : 625;

    /// <summary>How long a bit is, high and low, in nanoseconds: 1250 (800 kHz) with either timing.</summary>
    public static int Period(Ws2812Timing timing) => 1250;

    /// <summary>
    /// The bytes of one LED into <paramref name="colour"/> (<see cref="Ws2812.Channels"/> of them): the colour at
    /// <paramref name="brightness"/>, its channels in <paramref name="order"/>.
    /// </summary>
    public static void Pixel(int red, int green, int blue, int white, Ws2812Order order, int brightness,
        Span<byte> colour)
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

        colour[0] = (byte)Ws2812.Scale(first, brightness);
        colour[1] = (byte)Ws2812.Scale(second, brightness);
        colour[2] = (byte)Ws2812.Scale(third, brightness);
        if (Ws2812.Channels(order) == 4)
        {
            colour[3] = (byte)Ws2812.Scale(white, brightness);
        }
    }
}
