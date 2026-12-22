// Ported to C# from wokwi/rp2040js src/usb/setup.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: the module's four functions are the static class UsbSetup's
// (createSetupPacket is UsbSetup.CreateSetupPacket, and so on), returning byte arrays (the Uint8Array's bytes: each
// value's low 8 bits, as the Uint8Array stores them); getDescriptorPacket's index is an optional parameter. Nothing else.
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

public static class UsbSetup
{
    public static byte[] CreateSetupPacket(SetupPacketParams @params)
    {
        ArgumentNullException.ThrowIfNull(@params);
        var setupPacket = new byte[8];
        setupPacket[0] = unchecked((byte)(((int)@params.DataDirection << 7) | ((int)@params.Type << 5) | (int)@params.Recipient));
        setupPacket[1] = unchecked((byte)@params.BRequest);
        setupPacket[2] = unchecked((byte)(@params.WValue & 0xff));
        setupPacket[3] = unchecked((byte)((@params.WValue >> 8) & 0xff));
        setupPacket[4] = unchecked((byte)(@params.WIndex & 0xff));
        setupPacket[5] = unchecked((byte)((@params.WIndex >> 8) & 0xff));
        setupPacket[6] = unchecked((byte)(@params.WLength & 0xff));
        setupPacket[7] = unchecked((byte)((@params.WLength >> 8) & 0xff));
        return setupPacket;
    }

    public static byte[] SetDeviceAddressPacket(int address) =>
        CreateSetupPacket(new SetupPacketParams(
            DataDirection.HostToDevice,
            SetupType.Standard,
            SetupRecipient.Device,
            (int)SetupRequest.SetAddress,
            address,
            0,
            0));

    public static byte[] GetDescriptorPacket(DescriptorType type, int length, int index = 0) =>
        CreateSetupPacket(new SetupPacketParams(
            DataDirection.DeviceToHost,
            SetupType.Standard,
            SetupRecipient.Device,
            (int)SetupRequest.GetDescriptor,
            (int)type << 8,
            index,
            length));

    public static byte[] SetDeviceConfigurationPacket(int configurationNumber) =>
        CreateSetupPacket(new SetupPacketParams(
            DataDirection.HostToDevice,
            SetupType.Standard,
            SetupRecipient.Device,
            (int)SetupRequest.SetDeviceConfiguration,
            configurationNumber,
            0,
            0));
}
