namespace ChipSharp.Components;

/// <summary>
/// The time of the drivers compiled in this assembly: it stands still until a test, or the stand-in a driver talks to,
/// moves it. Each thread has its own (a test runs on one), so the tests run at once as the others do.
/// </summary>
public static class TestClock
{
    [ThreadStatic]
    private static long s_microseconds;

    /// <summary>Microseconds since the board started.</summary>
    public static long Microseconds
    {
        get => s_microseconds;
        set => s_microseconds = value;
    }

    /// <summary>Milliseconds since the board started: setting it moves the time to that millisecond's begin.</summary>
    public static long Milliseconds
    {
        get => s_microseconds / 1000;
        set => s_microseconds = value * 1000;
    }
}

/// <summary>System.Environment's count of milliseconds, by <see cref="TestClock"/>: it wraps as the real one does.</summary>
internal static class Environment
{
    public static int TickCount => unchecked((int)TestClock.Milliseconds);
}

/// <summary>System.Diagnostics.Stopwatch's microseconds, as on the chips, by <see cref="TestClock"/>.</summary>
internal static class Stopwatch
{
    public const long Frequency = 1_000_000;

    public static long GetTimestamp() => TestClock.Microseconds;

    public static TimeSpan GetElapsedTime(long start, long end) => TimeSpan.FromMicroseconds(end - start);
}
