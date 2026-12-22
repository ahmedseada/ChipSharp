// Ported to C# from wokwi/rp2040js src/usb/usb-device.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; the type USBTransferStatus ('ack', 'nak',
// 'stall') is an enum; the interface USBTransferResult is a class (data a byte array, the Uint8Array's bytes) and
// USBEndpointTransfer a record; the interface USBDevice is IUSBDevice, its optional methods onAddressAssigned and
// onConfigured nullable Action properties, null unless a device gives them; the module's constants, its const enums
// StandardRequest and DescriptorType (as static classes of int constants: interfaces.ts has an enum DescriptorType of its
// own, which C#'s one namespace would clash with) and parseSetupPacket are the static class UsbDeviceModule's; what
// parseSetupPacket returns is the record struct SetupPacketFields (direction the string "in" or "out", as the TypeScript's
// const object has it). Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

namespace ChipSharp.Simulators.Rp2040;

/**
 * Interface for simulated USB devices that can be connected to the RP2040 USB host controller.
 */

public enum USBTransferStatus
{
    Ack,
    Nak,
    Stall,
}

public sealed class USBTransferResult(USBTransferStatus status, byte[]? data = null)
{
    public USBTransferStatus Status { get; set; } = status;

    public byte[]? Data { get; set; } = data;
}

public sealed record USBEndpointTransfer(int EndpointAddress, byte[] Data);

/// <summary>Abstract interface for a USB device that can be connected to the RP2040 USB host.</summary>
public interface IUSBDevice
{
    /// <summary>Current device address (0 = default, 1-127 = assigned)</summary>
    int Address { get; set; }

    /// <summary>
    /// Handle a SETUP packet from the host.
    /// </summary>
    /// <param name="setup">8-byte setup packet</param>
    /// <returns>Response data for control IN transfers, or status for control OUT</returns>
    USBTransferResult HandleSetupPacket(byte[] setup);

    /// <summary>
    /// Handle data OUT from host to device (non-control endpoint).
    /// </summary>
    /// <param name="endpointAddress">Endpoint address (0x01-0x0F for OUT endpoints)</param>
    /// <param name="data">Data received from host</param>
    USBTransferResult HandleDataOut(int endpointAddress, byte[] data);

    /// <summary>
    /// Handle data IN request from host (non-control endpoint).
    /// </summary>
    /// <param name="endpointAddress">Endpoint address (0x81-0x8F for IN endpoints)</param>
    /// <returns>Data to send to host, or NAK if no data available</returns>
    USBTransferResult HandleDataIn(int endpointAddress);

    /// <summary>Called when the host resets the USB bus.</summary>
    void OnReset();

    /// <summary>Called when the host assigns a new address to the device.</summary>
    Action<int>? OnAddressAssigned => null;

    /// <summary>Called when the host sets the device configuration.</summary>
    Action<int>? OnConfigured => null;
}

/// <summary>The fields of a SETUP packet, as parseSetupPacket gives them.</summary>
public readonly record struct SetupPacketFields(
    int BmRequestType,
    int BRequest,
    int WValue,
    int WIndex,
    int WLength,
    string Direction,
    int Type,
    int Recipient);

public static class UsbDeviceModule
{
    // USB Setup packet fields - bmRequestType bit masks
    // Direction (bit 7)
    public const int USB_DIR_OUT = 0x00;
    public const int USB_DIR_IN = 0x80;

    // Type (bits 6:5)
    public const int USB_TYPE_STANDARD = 0x00;
    public const int USB_TYPE_CLASS = 0x20;
    public const int USB_TYPE_VENDOR = 0x40;

    // Recipient (bits 4:0)
    public const int USB_RECIP_DEVICE = 0x00;
    public const int USB_RECIP_INTERFACE = 0x01;
    public const int USB_RECIP_ENDPOINT = 0x02;
    public const int USB_RECIP_OTHER = 0x03;

    public static SetupPacketFields ParseSetupPacket(byte[] setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return new SetupPacketFields(
            setup[0],
            setup[1],
            setup[2] | (setup[3] << 8),
            setup[4] | (setup[5] << 8),
            setup[6] | (setup[7] << 8),
            // Helpers
            (setup[0] & 0x80) != 0 ? "in" : "out",
            (setup[0] >> 5) & 0x03, // 0=Standard, 1=Class, 2=Vendor
            setup[0] & 0x1f); // 0=Device, 1=Interface, 2=Endpoint, 3=Other
    }

    public static class StandardRequest
    {
        public const int GetStatus = 0;
        public const int ClearFeature = 1;
        public const int SetFeature = 3;
        public const int SetAddress = 5;
        public const int GetDescriptor = 6;
        public const int SetDescriptor = 7;
        public const int GetConfiguration = 8;
        public const int SetConfiguration = 9;
        public const int GetInterface = 10;
        public const int SetInterface = 11;
        public const int SynchFrame = 12;
    }

    public static class DescriptorType
    {
        public const int Device = 1;
        public const int Configuration = 2;
        public const int String = 3;
        public const int Interface = 4;
        public const int Endpoint = 5;
        public const int DeviceQualifier = 6;
        public const int OtherSpeedConfiguration = 7;
        public const int InterfacePower = 8;
        public const int HID = 0x21;
        public const int HIDReport = 0x22;
        public const int HIDPhysical = 0x23;
    }
}
