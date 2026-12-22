using System.Globalization;

namespace ChipSharp.Flasher.Usb;

/// <summary>A USB device's vendor and product ids, as "0483:3748" (lsusb's and Zadig's way).</summary>
public readonly record struct UsbId(int VendorId, int ProductId)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{VendorId:x4}:{ProductId:x4}");
}

/// <summary>
/// A USB device plugged in, as <see cref="IUsbHost.Find"/> found it: its ids, where the system keeps it
/// (<see cref="Path"/>, what <see cref="IUsbHost.Open"/> opens) and what it says of itself.
/// </summary>
/// <param name="Id">Its vendor and product ids.</param>
/// <param name="Path">
/// What opens it: on Linux its usbfs file (/dev/bus/usb/001/007); on Windows its WinUSB device interface's path, or ""
/// when its driver is not WinUSB (<see cref="Driver"/> says which it has).
/// </param>
public sealed record UsbFound(UsbId Id, string Path)
{
    /// <summary>
    /// On Windows, the interface of a composite device this is (its key VID_1A86&amp;PID_8010&amp;MI_00 is interface 0),
    /// each of which has a driver of its own; null for a whole device (always on Linux, where a device is opened whole and
    /// one of its interfaces claimed).
    /// </summary>
    public int? Interface { get; init; }

    /// <summary>The serial number it reports (iSerialNumber); null when it has none.</summary>
    public string? SerialNumber { get; init; }

    /// <summary>What it calls itself, or what the system calls it ("STM32 STLink", "WCH-Link"); null when nothing says.</summary>
    public string? Product { get; init; }

    /// <summary>
    /// The driver it has: on Windows its service ("WinUSB", "WCHLinkDrv", "libusb0"; null for none); on Linux the kernel
    /// drivers of its interfaces, by number, are in <see cref="InterfaceDrivers"/>, and this is null.
    /// </summary>
    public string? Driver { get; init; }

    /// <summary>On Linux, the kernel driver bound to each of its interfaces that has one ("cdc_acm"), by number.</summary>
    public IReadOnlyDictionary<int, string> InterfaceDrivers { get; init; } = new Dictionary<int, string>();

    /// <summary>Where it is plugged in, for messages: "bus 1, device 7" on Linux, its instance id on Windows.</summary>
    public string Location { get; init; } = "";

    /// <summary>"STM32 STLink (USB 0483:3748, serial 066DFF...)".</summary>
    public override string ToString() =>
        $"{Product ?? "a USB device"} (USB {Id}{(SerialNumber is null ? "" : $", serial {SerialNumber}")})";
}

/// <summary>
/// An opened USB device, one of its interfaces claimed: control transfers on its endpoint 0, and bulk (or interrupt)
/// transfers on the interface's endpoints, each waiting at most its timeout. A failed transfer throws a
/// <see cref="UsbException"/> that says why (a timeout, a stall, the device gone). Not for use from two threads at once.
/// </summary>
public interface IUsbLink : IDisposable
{
    /// <summary>The device opened.</summary>
    UsbFound Device { get; }

    /// <summary>The interface claimed.</summary>
    int Interface { get; }

    /// <summary>
    /// A control transfer whose data comes from the device (<paramref name="request"/> must be an IN one): at most
    /// <paramref name="data"/>'s length is asked for; returns how many bytes came.
    /// </summary>
    int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds);

    /// <summary>A control transfer whose data (none for an empty span) goes to the device.</summary>
    void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds);

    /// <summary>Sends <paramref name="data"/> to the OUT endpoint <paramref name="endpoint"/> (its number, 1 to 15), all of it.</summary>
    void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds);

    /// <summary>
    /// Reads from the IN endpoint <paramref name="endpoint"/> (its number, 1 to 15) at most <paramref name="data"/>'s
    /// length; returns how many bytes came (a short packet ends the transfer).
    /// </summary>
    int Read(int endpoint, Span<byte> data, int timeoutMilliseconds);
}

/// <summary>This computer's USB: the devices plugged in, and opening one.</summary>
public interface IUsbHost
{
    /// <summary>
    /// The devices with these ids plugged in now: on Linux one for each device; on Windows one for each device and one for
    /// each interface of a composite one (<see cref="UsbFound.Interface"/>). Throws a <see cref="UsbException"/> when
    /// this computer's USB cannot be listed (<see cref="UsbFailure.Unsupported"/> on macOS).
    /// </summary>
    IReadOnlyList<UsbFound> Find(UsbId id);

    /// <summary>
    /// Opens <paramref name="device"/> and claims its interface <paramref name="interfaceNumber"/>; throws a
    /// <see cref="UsbException"/> that says why it cannot (no permission, in use, the wrong driver, gone).
    /// </summary>
    IUsbLink Open(UsbFound device, int interfaceNumber);
}

/// <summary>Why a USB call failed.</summary>
public enum UsbFailure
{
    /// <summary>Something the other kinds do not name (a protocol error, an overflow).</summary>
    Other,

    /// <summary>The device did not answer in time.</summary>
    Timeout,

    /// <summary>The device refused the request or halted the endpoint (a STALL).</summary>
    Stall,

    /// <summary>The device is gone: unplugged, or it reset itself.</summary>
    Disconnected,

    /// <summary>This user may not open it (Linux: no udev rule gives access to its usbfs file).</summary>
    Access,

    /// <summary>Another program, or a kernel driver, has it (or its interface) already.</summary>
    Busy,

    /// <summary>On Windows its driver is not WinUSB, through which ChipSharp talks to it.</summary>
    Driver,

    /// <summary>This computer's USB is not one ChipSharp talks to (macOS): only Windows and Linux.</summary>
    Unsupported,
}

/// <summary>A USB call that failed, and why (<see cref="Failure"/>); the message says what the system said.</summary>
public sealed class UsbException(UsbFailure failure, string message, Exception? innerException = null)
    : IOException(message, innerException)
{
    public UsbFailure Failure { get; } = failure;
}
