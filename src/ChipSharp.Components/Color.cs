namespace ChipSharp.Components;

/// <summary>
/// Colours by name, for the parts that show colours: WS2812 LEDs (<see cref="Ws2812.Set(int, Rgb)"/>,
/// <see cref="Ws2812Pin.Set(int, Rgb)"/>) and colour TFTs (<see cref="Tft.Fill(Rgb)"/>). A colour is an <see cref="Rgb"/>
/// wherever a part takes one, so a name, an <see cref="Rgb"/> of your own and an <see cref="Hsv"/> all fit:
/// <code>
/// leds.Set(0, Color.Orange);
/// leds.Set(1, new Rgb(255, 64, 0));
/// leds.Set(2, new Hsv(hue: 200));          // a blue, full colour, full brightness
/// tft.Fill(Color.Navy);
/// </code>
/// </summary>
/// <remarks>
/// Each name has CSS's colour of that name (CSS Color Module Level 4, section 6.1, "Named Colors"), except
/// <see cref="Green"/>, which is green at full brightness as an LED shows it (CSS calls that "lime"; CSS's green is
/// <see cref="DarkGreen"/>). A value is red in its bits 16 to 23, green in 8 to 15 and blue in 0 to 7, as CSS writes a
/// colour. A name costs nothing: it is a constant the compiler puts where it is used, and nothing allocates.
/// </remarks>
public enum Color : uint
{
    /// <summary>Off: red 0, green 0, blue 0.</summary>
    Black = 0x000000,

    /// <summary>Every channel full: red 255, green 255, blue 255.</summary>
    White = 0xFFFFFF,

    /// <summary>Red 255, green 0, blue 0.</summary>
    Red = 0xFF0000,

    /// <summary>Red 0, green 255, blue 0: an LED's full green (CSS's "lime").</summary>
    Green = 0x00FF00,

    /// <summary>Red 0, green 0, blue 255.</summary>
    Blue = 0x0000FF,

    /// <summary>Red 255, green 255, blue 0.</summary>
    Yellow = 0xFFFF00,

    /// <summary>Red 0, green 255, blue 255.</summary>
    Cyan = 0x00FFFF,

    /// <summary>Red 255, green 0, blue 255.</summary>
    Magenta = 0xFF00FF,

    /// <summary>Red 255, green 165, blue 0.</summary>
    Orange = 0xFFA500,

    /// <summary>Red 128, green 0, blue 128.</summary>
    Purple = 0x800080,

    /// <summary>Red 255, green 192, blue 203.</summary>
    Pink = 0xFFC0CB,

    /// <summary>Red 128, green 128, blue 128.</summary>
    Gray = 0x808080,

    /// <summary>Red 192, green 192, blue 192.</summary>
    Silver = 0xC0C0C0,

    /// <summary>Red 165, green 42, blue 42.</summary>
    Brown = 0xA52A2A,

    /// <summary>Red 255, green 215, blue 0.</summary>
    Gold = 0xFFD700,

    /// <summary>Red 0, green 128, blue 0 (CSS's "green").</summary>
    DarkGreen = 0x008000,

    /// <summary>Red 0, green 128, blue 128.</summary>
    Teal = 0x008080,

    /// <summary>Red 0, green 0, blue 128.</summary>
    Navy = 0x000080,

    /// <summary>Red 128, green 0, blue 0.</summary>
    Maroon = 0x800000,

    /// <summary>Red 128, green 128, blue 0.</summary>
    Olive = 0x808000,

    /// <summary>Red 75, green 0, blue 130.</summary>
    Indigo = 0x4B0082,

    /// <summary>Red 238, green 130, blue 238.</summary>
    Violet = 0xEE82EE,

    /// <summary>Red 135, green 206, blue 235.</summary>
    SkyBlue = 0x87CEEB,

    /// <summary>Red 64, green 224, blue 208.</summary>
    Turquoise = 0x40E0D0,

    /// <summary>Red 255, green 127, blue 80.</summary>
    Coral = 0xFF7F50,
}

/// <summary>
/// A colour as its red, green and blue, 0 to 255 each: what a WS2812 LED and a colour TFT take. A <see cref="Color"/>
/// and an <see cref="Hsv"/> become one where one is wanted.
/// </summary>
/// <remarks>
/// A readonly struct of 3 bytes: no heap, on any chip. The constructor clamps each channel to 0 to 255. Its members
/// run on .NET too.
/// </remarks>
public readonly struct Rgb
{
    private readonly byte _red;
    private readonly byte _green;
    private readonly byte _blue;

    /// <summary>The colour of <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>, 0 to 255 each (clamped).</summary>
    public Rgb(int red, int green, int blue)
    {
        _red = Clamp(red);
        _green = Clamp(green);
        _blue = Clamp(blue);
    }

    /// <summary>Red, 0 to 255.</summary>
    public byte Red => _red;

    /// <summary>Green, 0 to 255.</summary>
    public byte Green => _green;

    /// <summary>Blue, 0 to 255.</summary>
    public byte Blue => _blue;

    /// <summary>The named colour's red, green and blue: <c>Rgb orange = Color.Orange;</c> is 255, 165, 0.</summary>
    public static implicit operator Rgb(Color color)
    {
        var value = (uint)color;
        return new Rgb((int)(value >> 16) & 255, (int)(value >> 8) & 255, (int)value & 255);
    }

    /// <summary>The colour at <paramref name="brightness"/>, 0 to 255 (clamped): each channel × (brightness + 1) / 256, as a WS2812's Brightness scales.</summary>
    public Rgb Scale(int brightness)
    {
        var factor = Clamp(brightness) + 1;
        return new Rgb(_red * factor >> 8, _green * factor >> 8, _blue * factor >> 8);
    }

    /// <summary>
    /// The colour <paramref name="amount"/> of the way from this one to <paramref name="other"/>, 0 (this one) to 255
    /// (<paramref name="other"/>; clamped): for a fade.
    /// </summary>
    public Rgb Blend(Rgb other, int amount)
    {
        var to = (int)Clamp(amount);
        return new Rgb(_red + (other._red - _red) * to / 255, _green + (other._green - _green) * to / 255,
            _blue + (other._blue - _blue) * to / 255);
    }

    /// <summary>As the 16 bits of RGB565 a colour TFT takes: red's top 5 bits, green's top 6, blue's top 5 (<see cref="Tft.Rgb565"/>).</summary>
    public ushort ToRgb565() => (ushort)(((_red >> 3) << 11) | ((_green >> 2) << 5) | (_blue >> 3));

    /// <summary>
    /// The colour the 16 bits of RGB565 stand for (<see cref="Tft.White"/>, <see cref="Tft.Rgb565"/>): each channel's 5 or 6
    /// bits spread over 0 to 255, so that full stays full. For a display that takes more bits than RGB565 has
    /// (<see cref="Ili9488"/>).
    /// </summary>
    public static Rgb FromRgb565(ushort value)
    {
        var red = value >> 11;
        var green = (value >> 5) & 63;
        var blue = value & 31;
        return new Rgb((red << 3) | (red >> 2), (green << 2) | (green >> 4), (blue << 3) | (blue >> 2));
    }

    /// <summary>
    /// The colour as hue, saturation and value (<see cref="Hsv"/>), worked out in whole numbers: <see cref="Color.Red"/> is
    /// hue 0, saturation 255, value 255. A grey has hue 0 and saturation 0.
    /// </summary>
    public Hsv ToHsv()
    {
        int max = _red > _green ? (_red > _blue ? _red : _blue) : (_green > _blue ? _green : _blue);
        int min = _red < _green ? (_red < _blue ? _red : _blue) : (_green < _blue ? _green : _blue);
        var delta = max - min;
        if (delta == 0)
        {
            return new Hsv(0, 0, max);
        }

        int hue;
        if (max == _red)
        {
            hue = 60 * (_green - _blue) / delta;
        }
        else if (max == _green)
        {
            hue = 120 + 60 * (_blue - _red) / delta;
        }
        else
        {
            hue = 240 + 60 * (_red - _green) / delta;
        }

        return new Hsv(hue < 0 ? hue + 360 : hue, delta * 255 / max, max);
    }

    /// <summary>True when both have the same red, green and blue.</summary>
    public bool Equals(Rgb other) => _red == other._red && _green == other._green && _blue == other._blue;

    /// <summary>True when <paramref name="obj"/> is the same colour (on .NET; a ChipSharp program compares two with ==).</summary>
    public override bool Equals(object? obj) => obj is Rgb other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _red << 16 | _green << 8 | _blue;

    /// <summary>True when both have the same red, green and blue.</summary>
    public static bool operator ==(Rgb left, Rgb right) => left.Equals(right);

    /// <summary>True when they differ in a channel.</summary>
    public static bool operator !=(Rgb left, Rgb right) => !left.Equals(right);

    private static byte Clamp(int value) => (byte)(value < 0 ? 0 : value > 255 ? 255 : value);
}

/// <summary>
/// A colour as hue, saturation and value: the hue a position on the colour wheel in degrees (0 red, 60 yellow, 120
/// green, 180 cyan, 240 blue, 300 magenta), the saturation how much colour (0 grey to 255 full) and the value how bright
/// (0 off to 255 full). Turning the hue a step at a time makes a rainbow; it becomes an <see cref="Rgb"/> wherever one is
/// wanted:
/// <code>
/// for (var i = 0; i &lt; leds.Count; i++)
/// {
///     leds.Set(i, new Hsv(hue: i * 360 / leds.Count));
/// }
/// </code>
/// </summary>
/// <remarks>
/// A readonly struct of 4 bytes: no heap, on any chip; the conversion is whole-number arithmetic, with no floats, so it
/// costs little on an AVR or a Padauk too. A hue outside 0 to 359 wraps around (360 is 0, -60 is 300); saturation and
/// value are clamped to 0 to 255. Its members run on .NET too.
/// </remarks>
public readonly struct Hsv
{
    private readonly ushort _hue;
    private readonly byte _saturation;
    private readonly byte _value;

    /// <summary>
    /// The colour of <paramref name="hue"/> degrees (wrapped to 0 to 359), <paramref name="saturation"/> and
    /// <paramref name="value"/> (0 to 255 each, clamped; full unless given).
    /// </summary>
    public Hsv(int hue, int saturation = 255, int value = 255)
    {
        var wrapped = hue % 360;
        _hue = (ushort)(wrapped < 0 ? wrapped + 360 : wrapped);
        _saturation = (byte)(saturation < 0 ? 0 : saturation > 255 ? 255 : saturation);
        _value = (byte)(value < 0 ? 0 : value > 255 ? 255 : value);
    }

    /// <summary>The hue, 0 to 359 degrees.</summary>
    public int Hue => _hue;

    /// <summary>The saturation, 0 (grey) to 255 (full colour).</summary>
    public byte Saturation => _saturation;

    /// <summary>The value, 0 (off) to 255 (full brightness).</summary>
    public byte Value => _value;

    /// <summary>The colour as red, green and blue: hue 0, saturation 255, value 255 is <see cref="Color.Red"/>.</summary>
    public Rgb ToRgb()
    {
        int v = _value;
        if (_saturation == 0)
        {
            return new Rgb(v, v, v);
        }

        var region = _hue / 60;                                 // 0 to 5: which sixth of the wheel
        var remainder = (_hue - region * 60) * 255 / 60;        // 0 to 255 across it
        var p = v * (255 - _saturation) / 255;
        var q = v * (255 - _saturation * remainder / 255) / 255;
        var t = v * (255 - _saturation * (255 - remainder) / 255) / 255;
        return region switch
        {
            0 => new Rgb(v, t, p),
            1 => new Rgb(q, v, p),
            2 => new Rgb(p, v, t),
            3 => new Rgb(p, q, v),
            4 => new Rgb(t, p, v),
            _ => new Rgb(v, p, q),
        };
    }

    /// <summary>The colour as red, green and blue (<see cref="ToRgb"/>), where an <see cref="Rgb"/> is wanted.</summary>
    public static implicit operator Rgb(Hsv hsv) => hsv.ToRgb();
}
