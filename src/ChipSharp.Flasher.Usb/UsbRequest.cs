namespace ChipSharp.Flasher.Usb;

/// <summary>Who a control request is for: the device, one of its interfaces, an endpoint (USB 2.0, 9.3.1: bmRequestType's bits 4..0).</summary>
public enum UsbRecipient
{
    Device = 0,
    Interface = 1,
    Endpoint = 2,
    Other = 3,
}

/// <summary>
/// The setup packet of a control transfer, without its length (the data's span gives that): bmRequestType (bit 7 the
/// direction, set for a transfer to the computer; bits 6..5 the type, standard, class or vendor; bits 4..0 the
/// recipient), bRequest, wValue and wIndex (USB 2.0, 9.3).
/// </summary>
public readonly record struct UsbRequest(byte RequestType, byte Request, ushort Value, ushort Index)
{
    private const byte ToComputer = 128;
    private const byte Class = 32, Vendor = 64;

    /// <summary>True for a request whose data goes to the computer (an IN transfer).</summary>
    public bool IsIn => (RequestType & ToComputer) != 0;

    /// <summary>A vendor request whose data comes from the device.</summary>
    public static UsbRequest VendorIn(byte request, ushort value = 0, ushort index = 0,
        UsbRecipient recipient = UsbRecipient.Device) =>
        new((byte)(ToComputer | Vendor | (byte)recipient), request, value, index);

    /// <summary>A vendor request whose data (if any) goes to the device.</summary>
    public static UsbRequest VendorOut(byte request, ushort value = 0, ushort index = 0,
        UsbRecipient recipient = UsbRecipient.Device) =>
        new((byte)(Vendor | (byte)recipient), request, value, index);

    /// <summary>A class request whose data comes from the device.</summary>
    public static UsbRequest ClassIn(byte request, ushort value = 0, ushort index = 0,
        UsbRecipient recipient = UsbRecipient.Interface) =>
        new((byte)(ToComputer | Class | (byte)recipient), request, value, index);

    /// <summary>A class request whose data (if any) goes to the device.</summary>
    public static UsbRequest ClassOut(byte request, ushort value = 0, ushort index = 0,
        UsbRecipient recipient = UsbRecipient.Interface) =>
        new((byte)(Class | (byte)recipient), request, value, index);

    /// <summary>A standard request whose data comes from the device (GET_DESCRIPTOR, GET_STATUS).</summary>
    public static UsbRequest StandardIn(byte request, ushort value = 0, ushort index = 0,
        UsbRecipient recipient = UsbRecipient.Device) =>
        new((byte)(ToComputer | (byte)recipient), request, value, index);
}
