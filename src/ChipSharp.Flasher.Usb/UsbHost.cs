namespace ChipSharp.Flasher.Usb;

/// <summary>
/// This computer's USB for ChipSharp's own flashers: WinUSB on Windows, usbfs on Linux, and on any other system a host
/// that says it cannot (<see cref="UsbFailure.Unsupported"/>), so that the flasher points at its outside tool. With the
/// environment variable <see cref="TraceVariable"/> set to a file, every device opened and every transfer is written to
/// it (<see cref="UsbTrace"/>): what a real programmer said, to check a flasher against later.
/// </summary>
public static class UsbHost
{
    /// <summary>The environment variable that names a file to write a trace of every USB transfer to.</summary>
    public const string TraceVariable = "CHIPSHARP_USB_TRACE";

    /// <summary>This computer's USB, traced when <see cref="TraceVariable"/> is set.</summary>
    public static IUsbHost System => FromEnvironment(Environment.GetEnvironmentVariable);

    /// <summary>For tests: this computer's USB, traced when <paramref name="environment"/> gives <see cref="TraceVariable"/>.</summary>
    internal static IUsbHost FromEnvironment(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        IUsbHost host = OperatingSystem.IsWindows() ? new WindowsUsbHost()
            : OperatingSystem.IsLinux() ? new LinuxUsbHost()
            : new UnsupportedUsbHost();
        return environment(TraceVariable) is { Length: > 0 } file ? new UsbTrace(host, file) : host;
    }

    /// <summary>The USB of a system ChipSharp does not talk to (macOS): every call says so.</summary>
    private sealed class UnsupportedUsbHost : IUsbHost
    {
        private static UsbException Unsupported() => new(UsbFailure.Unsupported,
            "ChipSharp's own USB flashers run on Windows (through WinUSB) and Linux (through usbfs), not on this system");

        public IReadOnlyList<UsbFound> Find(UsbId id) => throw Unsupported();

        public IUsbLink Open(UsbFound device, int interfaceNumber) => throw Unsupported();
    }
}
