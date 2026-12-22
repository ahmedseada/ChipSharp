using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ChipSharp.Flasher.Usb;

/// <summary>
/// Linux's USB, through usbfs: the devices from /sys/bus/usb/devices (each one's idVendor, idProduct, busnum, devnum,
/// serial, product, and the drivers bound to its interfaces), each opened as its file /dev/bus/usb/BBB/DDD and driven
/// with the ioctls of linux/usbdevice_fs.h (USBDEVFS_CLAIMINTERFACE, _CONTROL, _BULK, _RELEASEINTERFACE). No libusb.
/// Opening the file takes a udev rule that lets the user have it (or root); a kernel driver bound to the interface is
/// left as it is (the interface is then busy).
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxUsbHost(string devicesFolder = LinuxUsbHost.Devices, string usbfsFolder = LinuxUsbHost.Usbfs) : IUsbHost
{
    /// <summary>Where sysfs lists the USB devices: 1-1.2 is a device, 1-1.2:1.0 its interface 0 (of configuration 1).</summary>
    public const string Devices = "/sys/bus/usb/devices";

    /// <summary>Where usbfs puts each device's file, by bus and device number.</summary>
    public const string Usbfs = "/dev/bus/usb";

    public IReadOnlyList<UsbFound> Find(UsbId id)
    {
        if (!Directory.Exists(devicesFolder))
        {
            return [];
        }

        var found = new List<UsbFound>();
        foreach (var folder in Directory.GetDirectories(devicesFolder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(folder);
            if (name.Contains(':', StringComparison.Ordinal) || Hex(Read(folder, "idVendor")) != id.VendorId
                || Hex(Read(folder, "idProduct")) != id.ProductId
                || Number(Read(folder, "busnum")) is not { } bus || Number(Read(folder, "devnum")) is not { } device)
            {
                continue;
            }

            found.Add(new UsbFound(id, Path.Combine(usbfsFolder, bus.ToString("D3", CultureInfo.InvariantCulture),
                device.ToString("D3", CultureInfo.InvariantCulture)))
            {
                SerialNumber = Read(folder, "serial"),
                Product = Read(folder, "product"),
                InterfaceDrivers = InterfaceDrivers(folder, name),
                Location = string.Create(CultureInfo.InvariantCulture, $"bus {bus}, device {device} ({name})"),
            });
        }

        return found;
    }

    public IUsbLink Open(UsbFound device, int interfaceNumber)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfNegative(interfaceNumber);
        return LinuxUsbLink.Open(device, interfaceNumber);
    }

    /// <summary>The drivers bound to the device's interfaces: 1-1.2:1.0/driver, a link to .../drivers/cdc_acm, is interface 0's.</summary>
    private static Dictionary<int, string> InterfaceDrivers(string folder, string name)
    {
        var drivers = new Dictionary<int, string>();
        var parent = Path.GetDirectoryName(folder)!;
        foreach (var interfaceFolder in Directory.GetDirectories(parent, name + ":*"))
        {
            var suffix = Path.GetFileName(interfaceFolder)[(name.Length + 1)..];
            var dot = suffix.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0 || Number(suffix[(dot + 1)..]) is not { } number)
            {
                continue;
            }

            var link = new FileInfo(Path.Combine(interfaceFolder, "driver")).LinkTarget;
            if (!string.IsNullOrEmpty(link))
            {
                drivers[number] = Path.GetFileName(link);
            }
        }

        return drivers;
    }

    private static string? Read(string folder, string file)
    {
        try
        {
            var path = Path.Combine(folder, file);
            return File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 0 } text ? text : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? Hex(string? text) =>
        int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static int? Number(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
}

/// <summary>A device opened through usbfs, one interface claimed.</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class LinuxUsbLink : IUsbLink
{
    /// <summary>usbfs's largest bulk transfer by default (usbfs_memory_mb aside): a longer write goes in pieces.</summary>
    internal const int MaxBulk = 16384;

    private const int ReadWrite = 2, CloseOnExec = 524288;        // O_RDWR, O_CLOEXEC (02000000), asm-generic/fcntl.h
    private const int NoPermission = 1, NoEntry = 2, NoAccess = 13, InUse = 16, NoDevice = 19, BadPipe = 32,
        ShutDown = 108, TimedOut = 110;                           // EPERM, ENOENT, EACCES, EBUSY, ENODEV, EPIPE, ESHUTDOWN, ETIMEDOUT

    private readonly int _file;
    private bool _closed;

    private LinuxUsbLink(UsbFound device, int interfaceNumber, int file)
    {
        Device = device;
        Interface = interfaceNumber;
        _file = file;
    }

    public UsbFound Device { get; }

    public int Interface { get; }

    /// <summary>
    /// The ioctl numbers of linux/usbdevice_fs.h, from _IOC (asm-generic/ioctl.h: direction in bits 31..30, the argument's
    /// size in 29..16, the type 'U' in 15..8, the number in 7..0), with the size of this process's structs, so that a
    /// 32-bit process gets its own.
    /// </summary>
    internal static readonly nuint Control = Ioctl(3, 0, sizeof(ControlTransfer)),   // _IOWR('U', 0, struct usbdevfs_ctrltransfer)
        Bulk = Ioctl(3, 2, sizeof(BulkTransfer)),                                     // _IOWR('U', 2, struct usbdevfs_bulktransfer)
        Claim = Ioctl(2, 15, sizeof(uint)),                                           // _IOR('U', 15, unsigned int)
        Release = Ioctl(2, 16, sizeof(uint));                                         // _IOR('U', 16, unsigned int)

    private static nuint Ioctl(uint direction, uint number, int size) =>
        (nuint)((direction << 30) | ((uint)size << 16) | ((uint)'U' << 8) | number);

    public static LinuxUsbLink Open(UsbFound device, int interfaceNumber)
    {
        var file = OpenFile(device.Path, ReadWrite | CloseOnExec);
        if (file < 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw error switch
            {
                NoAccess or NoPermission => new UsbException(UsbFailure.Access,
                    $"Linux does not let this user open {device.Path} (permission denied)"),
                NoEntry or NoDevice => new UsbException(UsbFailure.Disconnected, $"{device.Path} is gone (unplugged?)"),
                _ => Failed("open", device.Path, error),
            };
        }

        var number = (uint)interfaceNumber;
        if (IoctlCall(file, Claim, &number) < 0)
        {
            var error = Marshal.GetLastPInvokeError();
            CloseFile(file);
            throw error switch
            {
                InUse => new UsbException(UsbFailure.Busy, device.InterfaceDrivers.TryGetValue(interfaceNumber, out var driver)
                    ? string.Create(CultureInfo.InvariantCulture, $"the kernel driver {driver} has its interface {interfaceNumber}")
                    : string.Create(CultureInfo.InvariantCulture, $"another program has its interface {interfaceNumber}")),
                NoDevice => new UsbException(UsbFailure.Disconnected, $"{device.Path} is gone (unplugged?)"),
                _ => Failed(string.Create(CultureInfo.InvariantCulture, $"claim interface {interfaceNumber} of"), device.Path, error),
            };
        }

        return new LinuxUsbLink(device, interfaceNumber, file);
    }

    public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds)
    {
        if (!request.IsIn)
        {
            throw new ArgumentException("ControlIn needs an IN request (bit 7 of its request type set).", nameof(request));
        }

        fixed (byte* buffer = data)
        {
            return ControlTransferCall(request, buffer, data.Length, timeoutMilliseconds);
        }
    }

    public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        if (request.IsIn)
        {
            throw new ArgumentException("ControlOut needs an OUT request (bit 7 of its request type clear).", nameof(request));
        }

        fixed (byte* buffer = data)
        {
            var sent = ControlTransferCall(request, buffer, data.Length, timeoutMilliseconds);
            if (sent != data.Length)
            {
                throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                    $"the device took {sent} of a control request's {data.Length} bytes"));
            }
        }
    }

    public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        CheckEndpoint(endpoint);
        fixed (byte* buffer = data)
        {
            var at = 0;
            do
            {
                var length = Math.Min(MaxBulk, data.Length - at);
                var sent = BulkCall((uint)endpoint, buffer + at, length, timeoutMilliseconds, "write to");
                if (sent != length)
                {
                    throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                        $"the device took {sent} of {length} bytes on its endpoint {endpoint}"));
                }

                at += length;
            }
            while (at < data.Length);
        }
    }

    public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds)
    {
        CheckEndpoint(endpoint);
        fixed (byte* buffer = data)
        {
            return BulkCall((uint)endpoint | 128, buffer, Math.Min(MaxBulk, data.Length), timeoutMilliseconds, "read from");
        }
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        var number = (uint)Interface;
        _ = IoctlCall(_file, Release, &number);
        CloseFile(_file);
    }

    private int ControlTransferCall(UsbRequest request, byte* buffer, int length, int timeout)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var transfer = new ControlTransfer
        {
            RequestType = request.RequestType,
            Request = request.Request,
            Value = request.Value,
            Index = request.Index,
            Length = checked((ushort)length),
            Timeout = (uint)Math.Max(1, timeout),
            Data = (nint)buffer,
        };
        var result = IoctlCall(_file, Control, &transfer);
        return result >= 0 ? result : throw TransferFailed(Marshal.GetLastPInvokeError(),
            string.Create(CultureInfo.InvariantCulture, $"control request {request.Request}"), timeout);
    }

    private int BulkCall(uint endpoint, byte* buffer, int length, int timeout, string what)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var transfer = new BulkTransfer
        {
            Endpoint = endpoint,
            Length = (uint)length,
            Timeout = (uint)Math.Max(1, timeout),
            Data = (nint)buffer,
        };
        var result = IoctlCall(_file, Bulk, &transfer);
        return result >= 0 ? result : throw TransferFailed(Marshal.GetLastPInvokeError(),
            string.Create(CultureInfo.InvariantCulture, $"{what} endpoint {endpoint & 15}"), timeout);
    }

    private UsbException TransferFailed(int error, string what, int timeout) => error switch
    {
        TimedOut => new UsbException(UsbFailure.Timeout, string.Create(CultureInfo.InvariantCulture,
            $"{Device}: {what}: no answer within {timeout} ms")),
        BadPipe => new UsbException(UsbFailure.Stall, $"{Device}: {what}: the device refused it (stall)"),
        NoDevice or ShutDown or NoEntry => new UsbException(UsbFailure.Disconnected, $"{Device}: {what}: the device is gone"),
        _ => Failed(what, Device.ToString(), error),
    };

    private static UsbException Failed(string what, string device, int error) => new(UsbFailure.Other,
        string.Create(CultureInfo.InvariantCulture, $"{what} {device} failed: {Marshal.GetPInvokeErrorMessage(error)} (errno {error})"));

    private static void CheckEndpoint(int endpoint) => ArgumentOutOfRangeException.ThrowIfNotEqual(endpoint is >= 1 and <= 15, true, nameof(endpoint));

    /// <summary>struct usbdevfs_ctrltransfer: the setup packet's fields, the timeout (ms) and the data's address.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ControlTransfer
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
        public uint Timeout;
        public nint Data;
    }

    /// <summary>struct usbdevfs_bulktransfer: the endpoint's address (bit 7 set for IN), the length, the timeout (ms), the data.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BulkTransfer
    {
        public uint Endpoint;
        public uint Length;
        public uint Timeout;
        public nint Data;
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenFile([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int CloseFile(int file);

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int IoctlCall(int file, nuint request, void* argument);
}
