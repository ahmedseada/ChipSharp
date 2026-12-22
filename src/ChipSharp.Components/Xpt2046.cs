using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An XPT2046 on an SPI bus: the touch controller of the resistive screens sold with TFT modules (its pins on them are
/// T_CLK, T_CS, T_DIN, T_DO and T_IRQ; an ADS7846 works the same). It says where the screen is pressed and how hard,
/// as the chip measures it (0 to 4095 each way); a <see cref="TouchCalibration"/> turns that into the screen's pixels.
/// <see cref="Spi.Open"/> the bus at 2 MHz or less, make one, <see cref="Open"/> it, then <see cref="Read"/>:
/// <code>
/// Spi.Open(1, sck: 10, tx: 11, rx: 12, frequency: 2_000_000, mode: 0);
/// var screen = new Xpt2046(bus: 1, cs: 13, irq: 14);           // irq: -1 when T_IRQ is not wired
/// screen.Open();
/// var map = new TouchCalibration(left: 300, right: 3800, top: 3700, bottom: 250, width: 320, height: 240);
/// if (screen.Read(out var touch))                              // false while nothing presses
/// {
///     tft.Pixel(map.X(touch), map.Y(touch), Color.White);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to it, as Xptek's datasheet has it ("XPT2046 Data Sheet", 2007.5,
/// https://www.buydisplay.com/download/ic/XPT2046.pdf; TI's ADS7846, SBAS125H, reads the same): each measurement is a
/// control byte, then 16 clocks that bring its 12 bits, most significant first, after one clock of the chip's (figure
/// 12, 24 clocks a conversion). The control byte (<see cref="Command"/>; tables 6 and 7) is the start bit, the three
/// bits that name what is measured, 0 for 12 bits, 0 for the differential mode, which the sheet recommends for touch
/// (the panel's own ends are the reference, so the supply does not matter), and the two power-down bits.
/// </para>
/// <para>
/// One <see cref="Read"/> measures the pressure, X, Y and the pressure again: a finger that lifts in between would leave
/// a place it never touched, so that is no touch. Each of the panel's plates is a resistor with the panel's capacitance
/// on it, and needs time after the chip switches it on: the first measurement of each kind is thrown away, with the
/// panel kept on after it (PD0 = 1, "Touch Screen Settling", option 2), and X and Y are the middle one of the next
/// three, so that one spoiled by noise from the display does not count. The last measurement has both power-down bits 0,
/// which puts the chip to sleep and turns PENIRQ on (table 8). In all 42 bytes, 0.17 ms at 2 MHz.
/// </para>
/// <para>
/// The pressure comes from two measurements across both plates, Z1 and Z2 ("Pressure Measurement", figure 11): they are
/// far apart while nothing presses (0 and 4095) and come together the harder the press. With X they give the resistance
/// of the contact (equation 3, <see cref="TouchPoint.Ohms"/>), which does not depend on the place;
/// <see cref="TouchPoint.Pressure"/> turns it round, more for a harder press, and at <c>threshold</c> or more the
/// screen counts as touched. 400, unless said otherwise, is a contact of about nine times the X plate, a light touch:
/// this driver's choice, not the datasheet's. A panel that misses presses takes less, one that reports touches by
/// itself more.
/// </para>
/// <para>
/// T_IRQ (PENIRQ) is low while the screen is pressed and the chip asleep. With it wired, <see cref="IsTouched"/> and a
/// <see cref="Read"/> of an untouched screen cost no traffic on the bus. It also goes low during measurements, so a
/// <see cref="Pin.WatchFalling(int)"/> on it sees each <see cref="Read"/> too.
/// </para>
/// <para>
/// SPI mode 0, at most 2 MHz at 2.7 V (Electrical Characteristics): a display on the same bus is far faster, so give the
/// two a bus each, or <see cref="Spi.Open"/> the bus again at each one's clock before using it. The chip takes 2.7 to
/// 5.25 V, and its inputs that of its supply: power it from the board's own logic voltage.
/// </para>
/// <para>
/// A readonly struct of 6 bytes, no heap; one made with <c>default</c> has no chip select, and is never touched. A
/// missing chip is never touched either: lines that read all 0 or all 1 are no press. Nothing waits but the bus,
/// nothing stops the program.
/// </para>
/// <para>
/// How it is proven, for now: built for the Uno, the Pico, the ESP32-S3 and the nRF52840, and run in the Uno's and the
/// Pico's simulators against a model of the datasheet's conversions with a panel of two resistor plates. Not yet tried
/// on a real board.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi"/> and <see cref="Pin"/>: ChipSharp compiles what a program calls of it with the program,
/// and nothing of it into one that does not. <see cref="Command"/>, <see cref="Decode"/>, <see cref="Middle"/>,
/// <see cref="TouchPoint"/> and <see cref="TouchCalibration"/> run on .NET too; the rest reaches ChipSharp.Hardware,
/// which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Xpt2046
{
    /// <summary>The highest value of a measurement: 4095, 12 bits.</summary>
    public const int Highest = 4095;

    // the control byte's bits: start, the measurement in bits 6 to 4, 12 bits (bit 3: 0), differential (bit 2: 0), PD0
    private const byte StartBit = 0x80;
    private const byte StayOn = 0x01;          // PD0 1, PD1 0: the converter and the panel stay on, PENIRQ off

    private readonly byte _bus;
    private readonly byte _select;             // the CS pin + 1; 0 (made with default): no chip
    private readonly byte _irq;                // the PENIRQ pin + 1; 0: not wired
    private readonly ushort _threshold;

    /// <summary>
    /// The controller on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select on
    /// <paramref name="cs"/> (made an output, high) and its PENIRQ, when it is wired, on <paramref name="irq"/> (made an
    /// input with the chip's pull-up; -1 for none). A pressure of <paramref name="threshold"/> or more is a touch.
    /// Sends nothing yet.
    /// </summary>
    public Xpt2046(int bus, int cs, int irq = -1, int threshold = 400)
    {
        _bus = (byte)bus;
        _select = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        _irq = (uint)irq < 255 ? (byte)(irq + 1) : (byte)0;
        _threshold = (ushort)(threshold < 1 ? 1 : threshold > Highest ? Highest : threshold);
        Pin.Write(_select - 1, true);
        Pin.Output(_select - 1);
        if (_irq != 0)
        {
            Pin.Input(_irq - 1, Pull.Up);
        }
    }

    /// <summary>
    /// Sends the chip to sleep with its reference off and PENIRQ on, which after power-up takes one control byte
    /// ("Internal Reference", "PENIRQ Output"): needed for <c>irq</c>, harmless without.
    /// </summary>
    public void Open()
    {
        if (_select != 0)
        {
            Pin.Write(_select - 1, false);
            Measure(TouchMeasurement.Z1, stayOn: false);
            Pin.Write(_select - 1, true);
        }
    }

    /// <summary>
    /// True while something presses the screen: by PENIRQ when it is wired, else by the pressure measured.
    /// </summary>
    public bool IsTouched
    {
        get
        {
            if (_select == 0)
            {
                return false;
            }

            if (_irq != 0)
            {
                return !Pin.Read(_irq - 1);
            }

            Pin.Write(_select - 1, false);
            var x = Settled(TouchMeasurement.X);
            Press(out var z1, out var z2);
            Pin.Write(_select - 1, true);
            return TouchPoint.Press(x, z1, z2) >= _threshold;
        }
    }

    /// <summary>
    /// Measures where the screen is pressed, into <paramref name="touch"/>. True when it was pressed from the first
    /// measurement to the last; false, with <paramref name="touch"/> all 0, when it was not.
    /// </summary>
    public bool Read(out TouchPoint touch)
    {
        touch = default;
        if (_select == 0 || (_irq != 0 && Pin.Read(_irq - 1)))
        {
            return false;
        }

        Pin.Write(_select - 1, false);
        Press(out var z1, out var z2);
        var pressed = TouchPoint.Press(Highest, z1, z2) > 0;           // else nothing presses: no place to measure
        if (pressed)
        {
            var x = Settled(TouchMeasurement.X);
            var y = Settled(TouchMeasurement.Y);
            pressed = TouchPoint.Press(x, z1, z2) >= _threshold;
            Press(out z1, out z2);
            pressed &= TouchPoint.Press(x, z1, z2) >= _threshold;
            if (pressed)
            {
                touch = new TouchPoint(x, y, z1, z2);
            }
        }

        Pin.Write(_select - 1, true);
        return pressed;
    }

    /// <summary>
    /// The control byte that measures <paramref name="what"/> in 12 bits against the panel's own ends (tables 5 to 8): the
    /// start bit, the measurement in bits 6 to 4, then 0s, and bit 0 when the chip and the panel are to
    /// <paramref name="stayOn"/> after it; without, the chip sleeps and PENIRQ is on.
    /// </summary>
    public static byte Command(TouchMeasurement what, bool stayOn) =>
        (byte)(StartBit | ((int)what & 7) << 4 | (stayOn ? StayOn : 0));

    /// <summary>
    /// The 12 bits in the two bytes after a control byte: a clock of the chip's comes first and 3 zeros last (figure 12).
    /// </summary>
    public static int Decode(byte first, byte second) => (first << 8 | second) >> 3 & Highest;

    /// <summary>The middle one of three.</summary>
    public static int Middle(int a, int b, int c)
    {
        var low = a < b ? a : b;
        var high = a < b ? b : a;
        return c < low ? low : c > high ? high : c;
    }

    /// <summary>One measurement: the control byte, then its 16 clocks.</summary>
    private int Measure(TouchMeasurement what, bool stayOn)
    {
        Spi.WriteByte(_bus, Command(what, stayOn));
        var first = (byte)Spi.ReadByte(_bus);
        return Decode(first, (byte)Spi.ReadByte(_bus));
    }

    /// <summary>A place: the first measurement thrown away while the panel settles, then the middle of three.</summary>
    private int Settled(TouchMeasurement what)
    {
        Measure(what, stayOn: true);
        var a = Measure(what, stayOn: true);
        var b = Measure(what, stayOn: true);
        return Middle(a, b, Measure(what, stayOn: true));
    }

    /// <summary>
    /// The two measurements of the pressure, the first thrown away while the panel settles (both are across the same two
    /// plates); the chip sleeps after the last.
    /// </summary>
    private void Press(out int z1, out int z2)
    {
        Measure(TouchMeasurement.Z1, stayOn: true);
        z1 = Measure(TouchMeasurement.Z1, stayOn: true);
        z2 = Measure(TouchMeasurement.Z2, stayOn: false);
    }
}

/// <summary>What an <see cref="Xpt2046"/> measures of the panel: the bits A2 to A0 of its control byte (datasheet, table 5).</summary>
public enum TouchMeasurement : byte
{
    /// <summary>The place along the Y plate: Y+ and Y- driven, read on X+.</summary>
    Y = 1,

    /// <summary>The first of the pressure's two: Y+ and X- driven, read on X+.</summary>
    Z1 = 3,

    /// <summary>The second of the pressure's two: Y+ and X- driven, read on Y-.</summary>
    Z2 = 4,

    /// <summary>The place along the X plate: X+ and X- driven, read on Y+.</summary>
    X = 5,
}

/// <summary>
/// A press as an <see cref="Xpt2046"/> measures it: the place on the panel's two plates (0 to 4095, not pixels: a
/// <see cref="TouchCalibration"/> gives those) and the two values its pressure comes from. A readonly struct of 8 bytes.
/// </summary>
public readonly struct TouchPoint
{
    private const int Noise = 32;              // Z1 + (4095 - Z2) below this: nothing presses

    private readonly ushort _x;
    private readonly ushort _y;
    private readonly ushort _z1;
    private readonly ushort _z2;

    /// <summary>A press at <paramref name="x"/>, <paramref name="y"/> with the chip's Z1 and Z2, each 0 to 4095.</summary>
    public TouchPoint(int x, int y, int z1, int z2)
    {
        _x = (ushort)x;
        _y = (ushort)y;
        _z1 = (ushort)z1;
        _z2 = (ushort)z2;
    }

    /// <summary>The place along the panel's X plate, 0 to 4095.</summary>
    public int X => _x;

    /// <summary>The place along the panel's Y plate, 0 to 4095.</summary>
    public int Y => _y;

    /// <summary>
    /// How hard the press is, the same wherever it is: 0 for none, 2047 for a contact of as many ohms as the X plate has,
    /// more the harder, up to 4095 (<see cref="Press"/>).
    /// </summary>
    public int Pressure => Press(_x, _z1, _z2);

    /// <summary>
    /// The resistance of the contact in ohms, less the harder the press, for a panel whose X plate measures
    /// <paramref name="plateOhms"/> from X+ to X- (a few hundred ohms, up to 8000 here): the datasheet's equation 3, the
    /// plate × X / 4096 × (Z2 / Z1 - 1). -1 for no press.
    /// </summary>
    public int Ohms(int plateOhms) =>
        _z1 == 0 || _z2 < _z1 ? -1 : ((plateOhms * _x) >> 8) * (_z2 - _z1) / _z1 >> 4;

    /// <summary>
    /// The pressure at <paramref name="x"/> with a <paramref name="z1"/> and a <paramref name="z2"/>: 4095 / (1 + r), where
    /// r is the contact's resistance over the X plate's by the datasheet's equation 3, x / 4096 × (z2 / z1 - 1). 0 when the
    /// two together are less than 32 from where they are with no press (0 and 4095), which is noise, and when Z1 is not
    /// below Z2, which no press gives (a missing chip reads so).
    /// </summary>
    public static int Press(int x, int z1, int z2)
    {
        if (z1 == 0 || z1 >= z2 || z1 + Xpt2046.Highest - z2 < Noise)
        {
            return 0;
        }

        return Xpt2046.Highest * 4096 / (4096 + x * (z2 - z1) / z1);
    }
}

/// <summary>
/// Where the screen's edges are in what an <see cref="Xpt2046"/> measures, to turn a <see cref="TouchPoint"/> into pixels.
/// Every panel differs a little, and which way each axis runs depends on how the screen is turned: measure it once and
/// keep the four numbers. Press three marks, <c>margin</c> pixels in from the corners, and <see cref="FromTaps"/> works
/// them out:
/// <code>
/// // topLeft, topRight and bottomRight: what screen.Read gave at (20, 20), (299, 20) and (299, 219) of a 320x240 screen
/// var map = TouchCalibration.FromTaps(topLeft, topRight, bottomRight, width: 320, height: 240, margin: 20);
/// Console.WriteLine($"{map.Left} {map.Right} {map.Top} {map.Bottom} {map.Swapped}");       // to write in the program:
/// var kept = new TouchCalibration(left: 300, right: 3800, top: 3700, bottom: 250, width: 320, height: 240, swapped: true);
/// </code>
/// </summary>
/// <remarks>
/// Each axis is a straight line from one edge to the other, in whole numbers; a panel glued on at an angle is off by
/// that angle. A readonly struct of 14 bytes, no heap, plain C# that runs on .NET too.
/// </remarks>
public readonly struct TouchCalibration
{
    private readonly short _left;
    private readonly short _right;
    private readonly short _top;
    private readonly short _bottom;
    private readonly ushort _width;
    private readonly ushort _height;
    private readonly bool _swapped;

    /// <summary>
    /// The measurements at the screen's <paramref name="left"/>, <paramref name="right"/>, <paramref name="top"/> and
    /// <paramref name="bottom"/> edges (left above right when the axis runs the other way), for a screen of
    /// <paramref name="width"/> by <paramref name="height"/> pixels as it is turned; <paramref name="swapped"/> when the
    /// panel's Y runs across the screen and its X down.
    /// </summary>
    public TouchCalibration(int left, int right, int top, int bottom, int width, int height, bool swapped = false)
    {
        _left = (short)left;
        _right = (short)right;
        _top = (short)top;
        _bottom = (short)bottom;
        _width = (ushort)width;
        _height = (ushort)height;
        _swapped = swapped;
    }

    /// <summary>The measurement at the screen's left edge.</summary>
    public int Left => _left;

    /// <summary>The measurement at the screen's right edge.</summary>
    public int Right => _right;

    /// <summary>The measurement at the screen's top edge.</summary>
    public int Top => _top;

    /// <summary>The measurement at the screen's bottom edge.</summary>
    public int Bottom => _bottom;

    /// <summary>True when the panel's Y runs across the screen and its X down.</summary>
    public bool Swapped => _swapped;

    /// <summary>The pixel across the screen that <paramref name="touch"/> is at, 0 to the width - 1.</summary>
    public int X(TouchPoint touch) => Map(_swapped ? touch.Y : touch.X, _left, _right, _width);

    /// <summary>The pixel down the screen that <paramref name="touch"/> is at, 0 to the height - 1.</summary>
    public int Y(TouchPoint touch) => Map(_swapped ? touch.X : touch.Y, _top, _bottom, _height);

    /// <summary>
    /// The calibration from three presses, on marks <paramref name="margin"/> pixels in from the
    /// <paramref name="topLeft"/>, <paramref name="topRight"/> and <paramref name="bottomRight"/> corners of a screen of
    /// <paramref name="width"/> by <paramref name="height"/> pixels: from the first to the second only the screen's x
    /// changes, which says whether the axes are swapped, and the lines are drawn on to the edges.
    /// </summary>
    public static TouchCalibration FromTaps(TouchPoint topLeft, TouchPoint topRight, TouchPoint bottomRight, int width,
        int height, int margin)
    {
        var swapped = Distance(topLeft.Y, topRight.Y) > Distance(topLeft.X, topRight.X);
        var left = swapped ? topLeft.Y : topLeft.X;
        var right = swapped ? topRight.Y : topRight.X;
        var top = swapped ? topRight.X : topRight.Y;
        var bottom = swapped ? bottomRight.X : bottomRight.Y;
        var across = Beyond(right - left, margin, width);
        var down = Beyond(bottom - top, margin, height);
        return new TouchCalibration(left - across, right + across, top - down, bottom + down, width, height, swapped);
    }

    /// <summary>
    /// The pixel of <paramref name="size"/> (0 to size - 1) that <paramref name="raw"/> is at, when <paramref name="first"/>
    /// is measured at pixel 0 and <paramref name="last"/> at the last one: the nearest, and the nearest edge outside. 0 when
    /// the two are the same.
    /// </summary>
    public static int Map(int raw, int first, int last, int size)
    {
        var span = last - first;
        var at = (raw - first) * (size - 1);
        if (span < 0)
        {
            span = -span;
            at = -at;
        }

        if (span == 0 || at <= 0)
        {
            return 0;
        }

        var pixel = (at + span / 2) / span;
        return pixel < size ? pixel : size - 1;
    }

    /// <summary>What the measurement changes by over the margin, when it changes by <paramref name="span"/> between the marks.</summary>
    private static int Beyond(int span, int margin, int size)
    {
        var between = size - 1 - 2 * margin;
        return between > 0 ? span * margin / between : 0;
    }

    private static int Distance(int a, int b) => a < b ? b - a : a - b;
}
