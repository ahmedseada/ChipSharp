namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.CameraBus"/>: the buffer and the timeout checked here (a mistake stops
/// the program with an ArgumentOutOfRangeException), then the chip runtime's functions (esp32_camera.h), which check the
/// pins and the clock and stop a program that has not opened the bus. The buffer is handed over as its first byte and its
/// length.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.CameraBus))]
internal static class CameraBus
{
    private const int LongestTimeout = 60_000;

    public static int Open(int xclk, int pclk, int vsync, int href, int data0, int data1, int data2, int data3, int data4,
        int data5, int data6, int data7, int frequency) =>
        ChipRuntime.CameraBusOpen(xclk, pclk, vsync, href, data0, data1, data2, data3, data4, data5, data6, data7, frequency);

    public static void Close() => ChipRuntime.CameraBusClose();

    public static CameraBusResult Capture(Span<byte> frame, out int length, int timeoutMilliseconds)
    {
        if (frame.Length == 0)
        {
            Runtime.ThrowValue("A frame needs a buffer of at least one byte.", "frame", 0);
        }

        if (timeoutMilliseconds < 1 || timeoutMilliseconds > LongestTimeout)
        {
            Runtime.ThrowValue("The camera's timeout is 1 to 60000 ms.", "timeoutMilliseconds", timeoutMilliseconds);
        }

        var result = (CameraBusResult)ChipRuntime.CameraBusCapture(ref frame[0], frame.Length, timeoutMilliseconds);
        length = ChipRuntime.CameraBusLength();
        return result;
    }
}

/// <summary><see cref="ChipSharp.Hardware.CameraBusResult"/>, with its values: how it went, as the runtime says it.</summary>
[Substitute(typeof(ChipSharp.Hardware.CameraBusResult))]
internal enum CameraBusResult
{
    Done = 0,
    NoFrame = 1,
    NoData = 2,
    TooBig = 3,
    Overrun = 4,
    Controller = 5,
}
