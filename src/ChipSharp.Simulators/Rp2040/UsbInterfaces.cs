// Ported to C# from wokwi/rp2040js src/usb/interfaces.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; the interface ISetupPacketParams is the
// record SetupPacketParams (its 16-bit fields ints, bRequest an int, as SetupRequest | number allows any number); the
// DescriptorType member Configration keeps its spelling. Nothing else.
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

public enum DataDirection
{
    HostToDevice,
    DeviceToHost,
}

public enum SetupType
{
    Standard,
    Class,
    Vendor,
    Reserved,
}

public enum SetupRecipient
{
    Device,
    Interface,
    Endpoint,
    Other,
}

public enum SetupRequest
{
    GetStatus,
    ClearFeature,
    Reserved1,
    SetFeature,
    Reserved2,
    SetAddress,
    GetDescriptor,
    SetDescriptor,
    GetConfiguration,
    SetDeviceConfiguration,
    GetInterface,
    SetInterface,
    SynchFrame,
}

public enum DescriptorType
{
    Device = 1,
    Configration = 2,
    String = 3,
    Interface = 4,
    Endpoint = 5,
}

/// <summary>ISetupPacketParams: the fields of a SETUP packet (bRequest a SetupRequest or any number).</summary>
public sealed record SetupPacketParams(
    DataDirection DataDirection,
    SetupType Type,
    SetupRecipient Recipient,
    int BRequest,
    int WValue /* 16 bits */,
    int WIndex /* 16 bits */,
    int WLength /* 16 bits */);
