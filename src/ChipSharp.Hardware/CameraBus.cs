namespace ChipSharp.Hardware;

/// <summary>
/// The 8-bit parallel bus of a camera sensor (a "DVP" camera: the OV2640 and its like), on a chip that can receive from
/// one: the ESP32, whose I2S has a camera mode. The chip gives the camera its clock, XCLK; the camera sends a byte on its
/// eight data lines with each PCLK while HREF is high, and VSYNC changes between two frames. It is the bus alone, and
/// gives a frame's bytes as they came: what they are, and how the camera is told what to send, is the camera's driver's to
/// know. The OV2640 of the ESP32-CAM is ChipSharp.Components' <c>Ov2640</c>, which a program uses rather than this:
/// <code>
/// var hertz = CameraBus.Open(xclk: 0, pclk: 22, vsync: 25, href: 23,          // the ESP32-CAM's camera
///     data0: 5, data1: 18, data2: 19, data3: 21, data4: 36, data5: 39, data6: 34, data7: 35, frequency: 20_000_000);
/// // ... the camera is told over I2C what to send ...
/// if (CameraBus.Capture(frame, out var length) == CameraBusResult.Done)
/// {
///     // frame[..length] is one whole frame
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Capture</b> takes one frame, from VSYNC's next falling edge to the one after it, and only the bytes that come while
/// HREF is high. The chip's DMA puts the frame in memory of the runtime's own first, inside the chip, whatever the
/// program does meanwhile; then it is copied to the program's buffer, which may be anywhere, a board's PSRAM too. So the
/// program never has to keep up with the camera. The price is that memory, and a limit on a frame's size: 64 KB of RAM for
/// a frame of 32 KB on the ESP32 (docs/hardware/camera-bus.md).
/// </para>
/// <para>
/// A frame that lost bytes is never given as a good one: every way a frame can fail has its <see cref="CameraBusResult"/>,
/// and every wait an end. The camera must send slowly enough: on the ESP32 its PCLK must be an eighth of XCLK or less.
/// </para>
/// <para>
/// A target's file says <c>"camera": true</c> and which pins each line can be on; <c>chipsharp check</c> refuses CameraBus
/// on a target without it, and a constant pin that is not one of them. On the ESP32 the bus is the chip's I2S bus 0, so
/// <see cref="I2s"/> has only its bus 1 beside it. An interrupt handler never calls these: they wait.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class CameraBus
{
    /// <summary>
    /// Starts the bus on its twelve pins, and the camera's clock on <paramref name="xclk"/> at the fastest rate the chip
    /// makes that is not above <paramref name="frequency"/>; gives that rate. The ESP32 makes 160 MHz over an even number,
    /// 1_000_000 to 40_000_000: 20_000_000 and 10_000_000 exactly, 16 MHz as it is. A pin the chip cannot use for its
    /// line, or a frequency outside that, stops the program with a message that says so. Opening it again starts it again.
    /// </summary>
    public static int Open(int xclk, int pclk, int vsync, int href, int data0, int data1, int data2, int data3, int data4,
        int data5, int data6, int data7, int frequency) => throw ChipOnly.Method("CameraBus.Open");

    /// <summary>Stops the bus and the camera's clock; XCLK's pin is an input again.</summary>
    public static void Close() => throw ChipOnly.Method("CameraBus.Close");

    /// <summary>
    /// Takes the next whole frame into <paramref name="frame"/>. It waits at most
    /// <paramref name="timeoutMilliseconds"/> (1 to 60_000) for the frame to begin, and as long again for it to end.
    /// <paramref name="length"/> is how many bytes came when it says <see cref="CameraBusResult.Done"/> or
    /// <see cref="CameraBusResult.TooBig"/> (then <paramref name="frame"/> has as many of them as it holds, from the
    /// frame's first on), and 0 otherwise, with <paramref name="frame"/> as it was.
    /// </summary>
    public static CameraBusResult Capture(Span<byte> frame, out int length, int timeoutMilliseconds = 1_000) =>
        throw ChipOnly.Method("CameraBus.Capture");
}

/// <summary>How the taking of a frame went (<see cref="CameraBus.Capture"/>).</summary>
public enum CameraBusResult
{
    /// <summary>The whole frame came, and is in the buffer.</summary>
    Done = 0,

    /// <summary>
    /// VSYNC did not change in time: no camera, one with no power or no clock, or one that is not sending.
    /// </summary>
    NoFrame = 1,

    /// <summary>VSYNC changed, but not one byte came with it: HREF or PCLK does not reach the chip, or the camera sends none.</summary>
    NoData = 2,

    /// <summary>
    /// The frame has more bytes than the buffer, or than the chip can take in one frame. The buffer has the first of them.
    /// </summary>
    TooBig = 3,

    /// <summary>The camera sent faster than the chip could store: bytes were lost, and the frame is no good.</summary>
    Overrun = 4,

    /// <summary>The chip's own side failed: its DMA stopped, or what it stored cannot be a camera's bytes.</summary>
    Controller = 5,
}
