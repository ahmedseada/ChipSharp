using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>The size of the pictures an <see cref="Ov2640"/> takes, in pixels.</summary>
public enum Ov2640Size
{
    /// <summary>160 x 120.</summary>
    Qqvga = 0,

    /// <summary>320 x 240.</summary>
    Qvga = 1,

    /// <summary>400 x 296: every pixel the sensor gives in this mode.</summary>
    Cif = 2,
}

/// <summary>Why an <see cref="Ov2640"/>'s method said false.</summary>
public enum Ov2640Error
{
    /// <summary>Nothing went wrong.</summary>
    None = 0,

    /// <summary>
    /// No camera answered on the register bus, or it stopped answering: it is not in its connector, its ribbon is loose, or
    /// it gets no power or no clock.
    /// </summary>
    NoCamera = 1,

    /// <summary>A camera answered, but not an OV2640.</summary>
    OtherCamera = 2,

    /// <summary><see cref="Ov2640.Capture"/> before <see cref="Ov2640.Open"/> said true.</summary>
    NotOpen = 3,

    /// <summary>The camera sent no frame in time, though its registers answer.</summary>
    NoFrame = 4,

    /// <summary>The camera's frames have no bytes.</summary>
    NoData = 5,

    /// <summary>
    /// The picture is whole as far as it goes, but bigger than the buffer, or than the chip takes in one frame: a bigger
    /// buffer, a smaller size, or more compression.
    /// </summary>
    TooBig = 6,

    /// <summary>What came is no whole JPEG picture: bytes were lost or changed on the way. The next one may be good.</summary>
    Damaged = 7,

    /// <summary>The camera sent faster than the chip could store. The picture is lost.</summary>
    Overrun = 8,

    /// <summary>The chip's camera bus failed (<see cref="CameraBusResult.Controller"/>).</summary>
    Bus = 9,
}

/// <summary>
/// An OV2640 camera (OmniVision, 2 megapixels, the ESP32-CAM's): JPEG pictures of up to 400 x 296 pixels into a buffer of
/// the program's.
/// <code>
/// var camera = new Ov2640(CameraModule.Esp32Cam);
/// var buffer = Buffer(32_768);
/// if (camera.Open() &amp;&amp; camera.Capture(buffer, out var length))
/// {
///     // buffer.AsSpan(0, length) is a JPEG file
/// }
/// else
/// {
///     Console.WriteLine(camera.Error);
/// }
///
/// static byte[] Buffer(int size) => new byte[size];    // on the heap, the ESP32-CAM's PSRAM; written where it is used,
///                                                      // new byte[32_768] is on the stack, which has 16 KB there
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Which boards: those whose target's file says <c>"camera": true</c>, the ESP32-CAM so far; <c>chipsharp check</c> refuses
/// it on any other. What it does is <see cref="Ov2640Core{TModule}"/>'s, which runs on .NET over any
/// <see cref="ICameraModule"/>.
/// </para>
/// <para>
/// <see cref="Open"/> takes about 0.4 s, most of it the camera's own settling time; its exposure and white balance go on
/// adjusting themselves for some pictures more, so the first ones can be dark or tinted. The camera takes pictures all the
/// time from then on, and <see cref="Capture"/> takes the next whole one.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program for a camera that fails: the methods say false and <see cref="Error"/>
/// why. A picture that is too big and one that is damaged are told apart, and neither is ever given as a good one. Every
/// method waits, so an interrupt handler cannot call them. A copy of the struct made before <see cref="Open"/> is not open.
/// </para>
/// </remarks>
public struct Ov2640
{
    private Ov2640Core<CameraModule> _core;

    /// <summary>
    /// A camera on <paramref name="module"/>'s pins, which are not touched yet, for pictures of <paramref name="size"/>.
    /// <paramref name="compression"/> is 4 to 63: the lower, the finer the picture and the more bytes it takes; 12 is
    /// Espressif's usual one. A number outside that is taken as the nearest in it.
    /// </summary>
    public Ov2640(CameraModule module, Ov2640Size size = Ov2640Size.Qvga, int compression = 12) =>
        _core = new Ov2640Core<CameraModule>(module, size, compression);

    /// <inheritdoc cref="Ov2640Core{TModule}.Error"/>
    public readonly Ov2640Error Error => _core.Error;

    /// <inheritdoc cref="Ov2640Core{TModule}.Open"/>
    public bool Open() => _core.Open();

    /// <inheritdoc cref="Ov2640Core{TModule}.Capture"/>
    public bool Capture(Span<byte> picture, out int length, int timeoutMilliseconds = 1_000) =>
        _core.Capture(picture, out length, timeoutMilliseconds);

    /// <inheritdoc cref="Ov2640Core{TModule}.Close"/>
    public void Close() => _core.Close();
}

/// <summary>
/// The camera's side of <see cref="Ov2640"/> over any <see cref="ICameraModule"/>: how it is found, started and set, and
/// whether what it sent is a picture.
/// </summary>
/// <remarks>
/// <para>
/// Sources. [DS] OmniVision, "OV2640 Color CMOS UXGA (2.0 MegaPixel) CameraChip", preliminary datasheet, version 1.6,
/// February 28, 2006 (files.waveshare.com/wiki/common/OV2640DS_en.pdf). [HW] OmniVision, "OV2640 Hardware Application
/// Notes". [EC] Espressif's esp32-camera, whose register tables are in Ov2640Settings.cs with their licence.
/// </para>
/// <para>
/// <see cref="Open"/>: the power on and XCLK at 20 MHz ([DS] table 8: 6 to 24 MHz); 5 ms ([HW]: 3 ms or more after power
/// before the first register write); the camera at address 48 ([DS]: 60 for write and 61 for read, in hexadecimal, eight bits
/// with the direction) must say it is OmniVision's (MIDH and MIDL) and an OV2640 (PIDH; PIDL, its version, is not looked
/// at); then a reset (COM7's bit 7) and 5 ms ([HW]: 2 ms or more), [EC]'s start-up table, its table for 400 x 296 with the
/// DSP bypassed meanwhile, the size of the picture, the clocks, its table for JPEG, and the compression (Qs). Then 300 ms,
/// [DS] table 7's longest settling time for a register's setting.
/// </para>
/// <para>
/// The clocks. The chip's bus takes a PCLK of an eighth of XCLK at most (<see cref="CameraBus"/>). [DS] gives PCLK as the
/// DSP's clock over R_DVP_SP, and that clock as 48 MHz, twice its usual 24 MHz XVCLK. So R_DVP_SP is 16, its automatic mode
/// off, and CLKRC divides by 1: PCLK is 2 x 20 / 16 = 2.5 MHz, an eighth of 20 MHz, or less if the DSP's clock is not
/// doubled. [EC] runs PCLK twice as fast, with R_DVP_SP 8.
/// </para>
/// <para>
/// The size. In the mode for 400 x 296 the DSP takes the whole of the sensor's picture (HSIZE and VSIZE, in [EC]'s table)
/// and scales it to ZMOW x ZMOH, each a quarter of the pixels ([DS] table 12). 320 x 240 and 160 x 120 are not quite of the
/// same shape, so they are some 1% narrower than they should be.
/// </para>
/// <para>
/// <see cref="Capture"/>: the bus's next frame, then <see cref="JpegFrame.Check"/>, which finds the picture's end in it. A
/// frame too big for the buffer can still hold a whole picture at its start, as the camera fills up a frame: that is good.
/// Without the picture's end it is <see cref="Ov2640Error.TooBig"/>; a frame that came whole without one, or that is no
/// JPEG, is <see cref="Ov2640Error.Damaged"/>.
/// </para>
/// </remarks>
public struct Ov2640Core<TModule> where TModule : struct, ICameraModule
{
    private const int Address = 0x30;           // [DS] "Register Set": slave addresses 60 (write) and 61 (read)
    private const int Clock = 20_000_000;       // XCLK
    private const int LeastCompression = 4;
    private const int MostCompression = 63;

    // registers ([DS] tables 12 and 13); BankSelect is in both banks
    private const byte BankSelect = 0xFF;       // RA_DLMT: 0 the DSP's registers, 1 the sensor's
    private const byte DspBank = 0;
    private const byte SensorBank = 1;
    private const byte Bypass = 0x05;           // DSP, R_BYPASS: bit 0, the sensor out directly
    private const byte Quantization = 0x44;     // DSP, Qs: the quantization scale factor
    private const byte OutWidth = 0x5A;         // DSP, ZMOW: OUTW[7:0], a quarter of the pixels
    private const byte OutHeight = 0x5B;        // DSP, ZMOH: OUTH[7:0]
    private const byte OutHigh = 0x5C;          // DSP, ZMHH: OUTH[8], OUTW[9:8], and the zoom speed
    private const byte PixelClock = 0xD3;       // DSP, R_DVP_SP: bit 7 automatic, bits 6-0 the divider
    private const byte ProductHigh = 0x0A;      // sensor, PIDH: 26
    private const byte ClockControl = 0x11;     // sensor, CLKRC: bit 7 the doubler, bits 5-0 the divider less 1
    private const byte Control7 = 0x12;         // sensor, COM7: bit 7 resets every register
    private const byte MakerHigh = 0x1C;        // sensor, MIDH: 7F
    private const byte MakerLow = 0x1D;         // sensor, MIDL: A2

    private const int Product = 0x26;
    private const int MakerHighValue = 0x7F;
    private const int MakerLowValue = 0xA2;
    private const byte Reset = 0x80;
    private const byte PixelClockDivider = 16;

    private TModule _module;
    private readonly Ov2640Size _size;
    private readonly byte _compression;
    private bool _open;

    /// <summary>A camera on <paramref name="module"/>, as <see cref="Ov2640(CameraModule, Ov2640Size, int)"/> has it.</summary>
    public Ov2640Core(TModule module, Ov2640Size size, int compression)
    {
        _module = module;
        _size = size;
        _compression = (byte)Math.Clamp(compression, LeastCompression, MostCompression);
    }

    /// <summary>Why the last <see cref="Open"/> or <see cref="Capture"/> said false; None after one that said true.</summary>
    public Ov2640Error Error { get; private set; }

    /// <summary>
    /// Powers the camera, finds it and sets it to send JPEG pictures; true when it is ready. False, with
    /// <see cref="Error"/> saying why and the camera's power off again, when no OV2640 answers. Opening it again starts it
    /// again.
    /// </summary>
    public bool Open()
    {
        _open = false;
        Error = Ov2640Error.NoCamera;
        if (!_module.Open(Clock))
        {
            return false;
        }

        if (!Start())
        {
            _module.Close();
            return false;
        }

        Error = Ov2640Error.None;
        _open = true;
        return true;
    }

    /// <summary>
    /// Takes the next whole picture into <paramref name="picture"/>: <paramref name="length"/> bytes, a JPEG file as it is.
    /// It waits at most <paramref name="timeoutMilliseconds"/> (1 to 60_000) for the picture to begin and as long again for
    /// its end. False, with <see cref="Error"/> saying why, when there is no good one; <paramref name="length"/> is then 0,
    /// but after <see cref="Ov2640Error.TooBig"/> the bytes of the camera's frame, or as many as the chip took of it.
    /// </summary>
    public bool Capture(Span<byte> picture, out int length, int timeoutMilliseconds = 1_000)
    {
        length = 0;
        if (!_open)
        {
            Error = Ov2640Error.NotOpen;
            return false;
        }

        var result = _module.Capture(picture, out var came, timeoutMilliseconds);
        Error = result switch
        {
            CameraBusResult.Done or CameraBusResult.TooBig => Ov2640Error.None,
            CameraBusResult.NoFrame => Ov2640Error.NoFrame,
            CameraBusResult.NoData => Ov2640Error.NoData,
            CameraBusResult.Overrun => Ov2640Error.Overrun,
            _ => Ov2640Error.Bus,
        };
        if (Error != Ov2640Error.None)
        {
            return false;
        }

        var state = JpegFrame.Check(picture[..Math.Min(came, picture.Length)], out length);
        if (state == JpegState.Whole)
        {
            return true;
        }

        if (result == CameraBusResult.TooBig && state == JpegState.Cut)
        {
            length = came;
            Error = Ov2640Error.TooBig;
        }
        else
        {
            Error = Ov2640Error.Damaged;
        }

        return false;
    }

    /// <summary>Stops the camera's clock and takes its power away; <see cref="Open"/> starts it again.</summary>
    public void Close()
    {
        _open = false;
        _module.Close();
    }

    /// <summary>Finds the camera and sets it; false, with <see cref="Error"/>, when it is not an OV2640 or stops answering.</summary>
    private bool Start()
    {
        _module.Delay(5);
        if (!Write(BankSelect, SensorBank))
        {
            return false;
        }

        var product = _module.Read(Address, ProductHigh);
        var high = _module.Read(Address, MakerHigh);
        var low = _module.Read(Address, MakerLow);
        if (product < 0 || high < 0 || low < 0)
        {
            return false;
        }

        if (product != Product || high != MakerHighValue || low != MakerLowValue)
        {
            Error = Ov2640Error.OtherCamera;
            return false;
        }

        if (!Write(Control7, Reset))
        {
            return false;
        }

        _module.Delay(5);
        var (width, height) = _size switch
        {
            Ov2640Size.Qqvga => (160, 120),
            Ov2640Size.Cif => (400, 296),
            _ => (320, 240),
        };
        if (!Write(Ov2640Settings.Start)
            || !Write(BankSelect, DspBank) || !Write(Bypass, 1)
            || !Write(Ov2640Settings.Cif)                                       // leaves the DSP's bank selected
            || !Write(OutWidth, (byte)(width / 4)) || !Write(OutHeight, (byte)(height / 4)) || !Write(OutHigh, 0)
            || !Write(BankSelect, SensorBank) || !Write(ClockControl, 0)
            || !Write(BankSelect, DspBank) || !Write(PixelClock, PixelClockDivider) || !Write(Bypass, 0)
            || !Write(Ov2640Settings.Jpeg)
            || !Write(Quantization, _compression))
        {
            return false;
        }

        _module.Delay(300);
        return true;
    }

    private bool Write(byte register, byte value) => _module.Write(Address, register, value);

    /// <summary>Writes a table's registers, in order; false at the first the camera does not take.</summary>
    private bool Write(ReadOnlySpan<byte> table)
    {
        for (var i = 0; i + 1 < table.Length; i += 2)
        {
            if (!Write(table[i], table[i + 1]))
            {
                return false;
            }
        }

        return true;
    }
}
