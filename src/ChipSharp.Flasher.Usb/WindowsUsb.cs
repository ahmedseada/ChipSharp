using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ChipSharp.Flasher.Usb;

/// <summary>
/// Windows' USB, through WinUSB (winusb.dll, Windows' own driver for a device with no driver of its own, which Zadig or
/// a vendor's package such as ST's ST-LINK driver installs): the devices plugged in from SetupAPI (each USB device and
/// each interface of a composite one, with its driver, its serial number and, for a WinUSB one, its device interface),
/// each opened with CreateFile and WinUsb_Initialize, and driven with WinUsb_ControlTransfer, WinUsb_WritePipe and
/// WinUsb_ReadPipe. A device whose driver is another (WCH's WCHLinkDrv, Zadig's libusb-win32 or libusbK) is listed, with
/// its driver, but cannot be opened here: it needs WinUSB.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsUsbHost : IUsbHost
{
    private const uint Present = 2, AllClasses = 4, DeviceInterface = 16;             // DIGCF_PRESENT, _ALLCLASSES, _DEVICEINTERFACE
    private const uint ServiceProperty = 4, DescriptionProperty = 0, FriendlyNameProperty = 12; // SPDRP_SERVICE, _DEVICEDESC, _FRIENDLYNAME
    private const int GlobalScope = 1, DeviceKey = 1;                                  // DICS_FLAG_GLOBAL, DIREG_DEV
    private const int KeyRead = 131097;                                               // KEY_READ
    private const int NoMoreItems = 259;                                              // ERROR_NO_MORE_ITEMS
    private static readonly nint Invalid = -1;

    /// <summary>The driver ChipSharp talks to a device through.</summary>
    public const string WinUsb = "WinUSB";

    public IReadOnlyList<UsbFound> Find(UsbId id)
    {
        var set = SetupDiGetClassDevsW(0, "USB", 0, Present | AllClasses);
        if (set == Invalid)
        {
            throw new UsbException(UsbFailure.Other, $"Windows did not list the USB devices (error {Marshal.GetLastPInvokeError()})");
        }

        var found = new List<UsbFound>();
        try
        {
            var data = new DeviceInfoData { Size = (uint)Marshal.SizeOf<DeviceInfoData>() };
            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref data); index++)
            {
                var instance = InstanceId(set, ref data);
                if (instance is null || Ids().Match(instance) is not { Success: true } match
                    || Hex(match.Groups[1].Value) != id.VendorId || Hex(match.Groups[2].Value) != id.ProductId)
                {
                    continue;
                }

                int? interfaceNumber = match.Groups[3].Success ? Hex(match.Groups[3].Value) : null;
                var driver = Text(set, ref data, ServiceProperty);
                var path = string.Equals(driver, WinUsb, StringComparison.OrdinalIgnoreCase)
                    ? InterfacePath(set, ref data, instance) ?? ""
                    : "";
                found.Add(new UsbFound(id, path)
                {
                    Interface = interfaceNumber,
                    SerialNumber = Serial(interfaceNumber is null ? instance : ParentId(data.DevInst)),
                    Product = Text(set, ref data, FriendlyNameProperty) ?? Text(set, ref data, DescriptionProperty)?.Split(';')[^1],
                    Driver = driver,
                    Location = instance,
                });
            }

            var error = Marshal.GetLastPInvokeError();
            if (error is not (0 or NoMoreItems))
            {
                throw new UsbException(UsbFailure.Other, $"Windows stopped listing the USB devices (error {error})");
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return found;
    }

    public IUsbLink Open(UsbFound device, int interfaceNumber)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfNegative(interfaceNumber);

        if (!string.Equals(device.Driver, WinUsb, StringComparison.OrdinalIgnoreCase) || device.Path.Length == 0)
        {
            throw new UsbException(UsbFailure.Driver, device.Driver is null
                ? $"Windows has no driver for {device}"
                : $"{device} has the driver {device.Driver}, not WinUSB");
        }

        return WindowsUsbLink.Open(device, interfaceNumber);
    }

    /// <summary>The device's instance id: USB\VID_0483&amp;PID_3748\066DFF..., USB\VID_1A86&amp;PID_8010&amp;MI_00\7&amp;...</summary>
    private static string? InstanceId(nint set, ref DeviceInfoData data)
    {
        var buffer = new char[512];
        return SetupDiGetDeviceInstanceIdW(set, ref data, buffer, (uint)buffer.Length, out var length)
            ? new string(buffer, 0, (int)Math.Max(0, length - 1))
            : null;
    }

    /// <summary>A text property of the device (its service, its description), or null.</summary>
    private static string? Text(nint set, ref DeviceInfoData data, uint property)
    {
        var buffer = new byte[1024];
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, buffer, (uint)buffer.Length, out var length))
        {
            return null;
        }

        var text = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(length, (uint)buffer.Length)).TrimEnd('\0').Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>The instance id of a device node's parent (a composite interface's device), or null.</summary>
    private static string? ParentId(uint node)
    {
        if (CM_Get_Parent(out var parent, node, 0) != 0)
        {
            return null;
        }

        var buffer = new char[512];
        return CM_Get_Device_IDW(parent, buffer, (uint)buffer.Length, 0) == 0 ? new string(buffer).TrimEnd('\0') : null;
    }

    /// <summary>
    /// The serial number in an instance id's last part (USB\VID_0483&amp;PID_3748\066DFF...); null for one Windows made up
    /// for a device with none (7&amp;2a3b...&amp;0&amp;1, which has an ampersand).
    /// </summary>
    internal static string? Serial(string? instance)
    {
        var last = instance?.Split('\\') is { Length: 3 } parts ? parts[2] : null;
        return string.IsNullOrWhiteSpace(last) || last.Contains('&', StringComparison.Ordinal) ? null : last;
    }

    /// <summary>
    /// The path of a WinUSB device's interface, to open: its DeviceInterfaceGUIDs (or DeviceInterfaceGUID), from its
    /// device key (where the INF, Zadig or the device's MS OS descriptors put them), then SetupAPI's interface of that
    /// class on this device. Null when it has none.
    /// </summary>
    private static string? InterfacePath(nint set, ref DeviceInfoData data, string instance)
    {
        var handle = SetupDiOpenDevRegKey(set, ref data, GlobalScope, 0, DeviceKey, KeyRead);
        if (handle == Invalid)
        {
            return null;
        }

        string[] guids;
        using (var key = RegistryKey.FromHandle(new SafeRegistryHandle(handle, ownsHandle: true)))
        {
            guids = key.GetValue("DeviceInterfaceGUIDs") as string[]
                ?? (key.GetValue("DeviceInterfaceGUID") is string one ? [one] : []);
        }

        foreach (var text in guids)
        {
            if (Guid.TryParse(text, out var guid) && DevicePath(guid, instance) is { } path)
            {
                return path;
            }
        }

        return null;
    }

    private static string? DevicePath(Guid guid, string instance)
    {
        var set = SetupDiGetClassDevsW(ref guid, instance, 0, Present | DeviceInterface);
        if (set == Invalid)
        {
            return null;
        }

        try
        {
            var data = new DeviceInterfaceData { Size = (uint)Marshal.SizeOf<DeviceInterfaceData>() };
            if (!SetupDiEnumDeviceInterfaces(set, 0, ref guid, 0, ref data))
            {
                return null;
            }

            SetupDiGetDeviceInterfaceDetailW(set, ref data, 0, 0, out var size, 0);
            if (size == 0)
            {
                return null;
            }

            var detail = Marshal.AllocHGlobal((int)size);
            try
            {
                // SP_DEVICE_INTERFACE_DETAIL_DATA_W: cbSize is the struct's own size (8 in a 64-bit process, 6 in a
                // 32-bit one), then the path's chars
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                return SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out _, 0)
                    ? Marshal.PtrToStringUni(detail + 4)
                    : null;
            }
            finally
            {
                Marshal.FreeHGlobal(detail);
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static int Hex(string text) => int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})(?:&MI_([0-9A-Fa-f]{2}))?", RegexOptions.IgnoreCase)]
    private static partial Regex Ids();

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DevInst;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public uint Size;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public nint Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SetupDiGetClassDevsW(nint classGuid, string enumerator, nint parent, uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")]
    private static extern nint SetupDiGetClassDevsW(ref Guid classGuid, string enumerator, nint parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(nint set, uint index, ref DeviceInfoData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(nint set, ref DeviceInfoData data, [Out] char[] id, uint size,
        out uint required);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(nint set, ref DeviceInfoData data, uint property,
        out uint type, [Out] byte[] buffer, uint size, out uint required);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern nint SetupDiOpenDevRegKey(nint set, ref DeviceInfoData data, int scope, int profile, int keyType,
        int access);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint data, ref Guid guid, uint index,
        ref DeviceInterfaceData interfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(nint set, ref DeviceInterfaceData interfaceData, nint detail,
        uint size, out uint required, nint data);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(nint set);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint node, [Out] char[] buffer, uint length, uint flags);
}

/// <summary>A device opened through WinUSB, one interface claimed.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsUsbLink : IUsbLink
{
    private const uint GenericRead = 2147483648, GenericWrite = 1073741824, ShareRead = 1, ShareWrite = 2, OpenExisting = 3,
        Normal = 128, Overlapped = 1073741824;                                         // CreateFile's flags
    private const uint TransferTimeout = 3;                                            // PIPE_TRANSFER_TIMEOUT
    private const int FileNotFound = 2, PathNotFound = 3, AccessDenied = 5, BadCommand = 22, GeneralFailure = 31,
        SemaphoreTimeout = 121, NoSuchDevice = 433, NotConnected = 1167;               // Win32 errors

    private readonly SafeFileHandle _file;
    private readonly nint _winUsb;
    private readonly nint _interface;
    private readonly Dictionary<byte, int> _timeouts = [];
    private bool _closed;

    private WindowsUsbLink(UsbFound device, int interfaceNumber, SafeFileHandle file, nint winUsb, nint usbInterface)
    {
        Device = device;
        Interface = interfaceNumber;
        _file = file;
        _winUsb = winUsb;
        _interface = usbInterface;
    }

    public UsbFound Device { get; }

    public int Interface { get; }

    public static WindowsUsbLink Open(UsbFound device, int interfaceNumber)
    {
        var file = CreateFileW(device.Path, GenericRead | GenericWrite, ShareRead | ShareWrite, 0, OpenExisting,
            Normal | Overlapped, 0);
        if (file.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            file.Dispose();
            throw error switch
            {
                AccessDenied => new UsbException(UsbFailure.Busy, "another program has it open"),
                FileNotFound or PathNotFound or NoSuchDevice or NotConnected =>
                    new UsbException(UsbFailure.Disconnected, $"{device} is gone (unplugged?)"),
                _ => new UsbException(UsbFailure.Other, $"Windows could not open {device} (error {error})"),
            };
        }

        if (!WinUsb_Initialize(file, out var winUsb))
        {
            var error = Marshal.GetLastPInvokeError();
            file.Dispose();
            throw new UsbException(UsbFailure.Driver, $"WinUSB could not take {device} (error {error})");
        }

        // a composite device's interface node is that interface; a whole device's first interface is its default one, and
        // each further one is an associated interface (its index counted from the one after the first)
        var usbInterface = winUsb;
        var first = FirstInterface(winUsb);
        if (device.Interface is null && first is { } number && interfaceNumber > number)
        {
            if (!WinUsb_GetAssociatedInterface(winUsb, (byte)(interfaceNumber - number - 1), out usbInterface))
            {
                var error = Marshal.GetLastPInvokeError();
                WinUsb_Free(winUsb);
                file.Dispose();
                throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                    $"{device} has no interface {interfaceNumber} WinUSB can reach (error {error})"));
            }
        }
        else if (first is { } other && other != interfaceNumber)
        {
            WinUsb_Free(winUsb);
            file.Dispose();
            throw new UsbException(UsbFailure.Driver, string.Create(CultureInfo.InvariantCulture,
                $"WinUSB has {device}'s interface {other}, not its interface {interfaceNumber}: install WinUSB on interface {interfaceNumber}"));
        }

        return new WindowsUsbLink(device, interfaceNumber, file, winUsb, usbInterface);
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
        var pipe = Pipe(endpoint, timeoutMilliseconds, toComputer: false);
        fixed (byte* buffer = data)
        {
            if (!WinUsb_WritePipe(_interface, pipe, buffer, (uint)data.Length, out var sent, 0))
            {
                throw TransferFailed(Marshal.GetLastPInvokeError(),
                    string.Create(CultureInfo.InvariantCulture, $"write to endpoint {endpoint}"), timeoutMilliseconds);
            }

            if (sent != data.Length)
            {
                throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                    $"the device took {sent} of {data.Length} bytes on its endpoint {endpoint}"));
            }
        }
    }

    public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds)
    {
        var pipe = Pipe(endpoint, timeoutMilliseconds, toComputer: true);
        fixed (byte* buffer = data)
        {
            return WinUsb_ReadPipe(_interface, pipe, buffer, (uint)data.Length, out var read, 0)
                ? (int)read
                : throw TransferFailed(Marshal.GetLastPInvokeError(),
                    string.Create(CultureInfo.InvariantCulture, $"read from endpoint {endpoint}"), timeoutMilliseconds);
        }
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        if (_interface != _winUsb)
        {
            WinUsb_Free(_interface);
        }

        WinUsb_Free(_winUsb);
        _file.Dispose();
    }

    private int ControlTransferCall(UsbRequest request, byte* buffer, int length, int timeout)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        Timeout(0, timeout);
        var setup = new SetupPacket
        {
            RequestType = request.RequestType,
            Request = request.Request,
            Value = request.Value,
            Index = request.Index,
            Length = checked((ushort)length),
        };
        return WinUsb_ControlTransfer(_winUsb, setup, buffer, (uint)length, out var done, 0)
            ? (int)done
            : throw TransferFailed(Marshal.GetLastPInvokeError(),
                string.Create(CultureInfo.InvariantCulture, $"control request {request.Request}"), timeout);
    }

    /// <summary>The pipe of an endpoint (its address: bit 7 set for IN), with its timeout set.</summary>
    private byte Pipe(int endpoint, int timeout, bool toComputer)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        ArgumentOutOfRangeException.ThrowIfNotEqual(endpoint is >= 1 and <= 15, true, nameof(endpoint));
        var pipe = (byte)(endpoint | (toComputer ? 128 : 0));
        Timeout(pipe, timeout);
        return pipe;
    }

    private void Timeout(byte pipe, int timeout)
    {
        var milliseconds = Math.Max(1, timeout);
        if (_timeouts.TryGetValue(pipe, out var set) && set == milliseconds)
        {
            return;
        }

        var value = (uint)milliseconds;
        // the control pipe's policy is the device's (the default interface's); a bulk pipe's is its interface's
        if (WinUsb_SetPipePolicy(pipe == 0 ? _winUsb : _interface, pipe, TransferTimeout, sizeof(uint), ref value))
        {
            _timeouts[pipe] = milliseconds;
        }
    }

    private UsbException TransferFailed(int error, string what, int timeout) => error switch
    {
        SemaphoreTimeout => new UsbException(UsbFailure.Timeout, string.Create(CultureInfo.InvariantCulture,
            $"{Device}: {what}: no answer within {timeout} ms")),
        GeneralFailure => new UsbException(UsbFailure.Stall, $"{Device}: {what}: the device refused it (stall)"),
        BadCommand or NoSuchDevice or NotConnected or FileNotFound =>
            new UsbException(UsbFailure.Disconnected, $"{Device}: {what}: the device is gone"),
        _ => new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture, $"{Device}: {what} failed (error {error})")),
    };

    /// <summary>The number of the interface a WinUSB handle has first (its default one), or null when it does not say.</summary>
    private static int? FirstInterface(nint winUsb) =>
        WinUsb_QueryInterfaceSettings(winUsb, 0, out var descriptor) ? descriptor.InterfaceNumber : null;

    /// <summary>WINUSB_SETUP_PACKET: the setup packet, packed in 8 bytes.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SetupPacket
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    /// <summary>USB_INTERFACE_DESCRIPTOR (USB 2.0, 9.6.5), packed in 9 bytes.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct InterfaceDescriptor
    {
        public byte Length;
        public byte DescriptorType;
        public byte InterfaceNumber;
        public byte AlternateSetting;
        public byte Endpoints;
        public byte Class;
        public byte SubClass;
        public byte Protocol;
        public byte InterfaceName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation,
        uint flags, nint template);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_Initialize(SafeFileHandle file, out nint winUsb);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_Free(nint winUsb);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_GetAssociatedInterface(nint winUsb, byte index, out nint associated);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_QueryInterfaceSettings(nint winUsb, byte alternate, out InterfaceDescriptor descriptor);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_ControlTransfer(nint winUsb, SetupPacket setup, byte* buffer, uint length,
        out uint transferred, nint overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_WritePipe(nint usbInterface, byte pipe, byte* buffer, uint length, out uint transferred,
        nint overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_ReadPipe(nint usbInterface, byte pipe, byte* buffer, uint length, out uint transferred,
        nint overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinUsb_SetPipePolicy(nint usbInterface, byte pipe, uint policy, uint length, ref uint value);
}
