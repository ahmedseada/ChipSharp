//
// Copyright (c) 2010-2026 Antmicro
//
// This file is licensed under the MIT License.
// Full license text is available in 'licenses/MIT.txt'.
//
// The MIT License (MIT)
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
//
// Ported to C# from renode-infrastructure src/Emulator/Extensions/Utilities/USB/EndpointDescriptor.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; the folder, Main/Core/USB/Descriptors beside the USB framework that
// reads them, for Renode's Extensions/Utilities/USB. Nothing else.
//

#nullable disable

using ChipSharp.Simulators.Renode.Utilities.Packets;

namespace ChipSharp.Simulators.Renode.Extensions.Utilities.USB;

[LeastSignificantByteFirst]
public struct EndpointDescriptor : IDescriptor
{
    [PacketField, Offset(bytes: 0)]
    public byte Length;
    [PacketField, Offset(bytes: 1)]
    public byte Type;

    [PacketField, Offset(bytes: 2, bits: 0), Width(bits: 4)]
    public byte EndpointNumber;

    [PacketField, Offset(bytes: 2, bits: 7), Width(bits: 1)]
    public EndpointDirection Direction;

    [PacketField, Offset(bytes: 3)]
    public byte Attributes;
    [PacketField, Offset(bytes: 4)]
    public ushort MaxPacketSize;
    [PacketField, Offset(bytes: 6)]
    public byte Interval;

    byte IDescriptor.Type => Type;

    public byte[] AsBytes => Packet.Encode(this);

    public override string ToString()
    {
        return $"[EndpointDescriptor Length = {Length}, Type = {Type}, EndpointNumber = {EndpointNumber}, Direction = {Direction}, Attributes = {Attributes}, MaxPacketSize = {MaxPacketSize}, Interval = {Interval}]";
    }
}

public enum EndpointDirection : byte
{
    Out,
    In
}
