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
// Ported to C# from renode-infrastructure src/Emulator/Extensions/Utilities/USB/IDescriptor.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; the folder, Main/Core/USB/Descriptors beside the USB framework that
// reads them, for Renode's Extensions/Utilities/USB; DescriptorType is Core.USB's
// (Main/Peripherals/USB/DescriptorType.cs, ported), whose values are those of the one Renode's file names
// (Peripherals/USBDeprecated/DescriptorType.cs, not ported). Nothing else.
//

#nullable disable

using System;
using System.Collections.Generic;

using ChipSharp.Simulators.Renode.Core.USB;
using ChipSharp.Simulators.Renode.Utilities.Packets;

namespace ChipSharp.Simulators.Renode.Extensions.Utilities.USB;

public interface IDescriptor
{
    byte Type { get; }

    byte[] AsBytes { get; }

    public static IDescriptor DecodeDescriptor(byte[] buf, int offset = 0)
    {
        if(buf.Length - offset < 2)
        {
            throw new ArgumentException("Descriptor must be at least two bytes long");
        }
        var len = buf[offset];
        if(offset + len > buf.Length)
        {
            throw new ArgumentException("Descriptor must be fully contianed within buffer");
        }
        var type = buf[offset + 1];
        switch((DescriptorType)type)
        {
        case DescriptorType.Device:
            return Packet.Decode<DeviceDescriptor>(buf, offset);
        case DescriptorType.Configuration:
            return Packet.Decode<ConfigurationDescriptor>(buf, offset);
        case DescriptorType.Interface:
            return Packet.Decode<InterfaceDescriptor>(buf, offset);
        case DescriptorType.Endpoint:
            return Packet.Decode<EndpointDescriptor>(buf, offset);
        default:
            return new RawDescriptor(buf[offset..(offset + len)]);
        }
    }

    public static IEnumerable<IDescriptor> EnumerateDescriptors(byte[] buf)
    {
        var offset = 0;
        while(offset < buf.Length)
        {
            var len = buf[offset];
            yield return DecodeDescriptor(buf, offset);
            offset += len;
        }
    }

    // Some USB descriptors (most notably endpoint descriptors) aren't fully self-describing,
    // their parent interface has to be inferred from the last interface descriptor. This
    // function groups descriptors by their parent interface descriptor
    public static IEnumerable<(InterfaceDescriptor, IDescriptor[])> EnumerateInterfaceDescriptors(IEnumerable<IDescriptor> descs)
    {
        InterfaceDescriptor? lastIface = null;
        List<IDescriptor> descBuf = new();
        foreach(var desc in descs)
        {
            if(desc is InterfaceDescriptor iface)
            {
                if(lastIface != null)
                {
                    yield return (lastIface.Value, descBuf.ToArray());
                }
                lastIface = iface;
                descBuf.Clear();
            }
            else
            {
                descBuf.Add(desc);
            }
        }
        if(lastIface != null)
        {
            yield return (lastIface.Value, descBuf.ToArray());
        }
    }
}
