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
// Ported to C# from renode-infrastructure src/Emulator/Peripherals/Peripherals/USB/USB_UART.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; IExternal (Renode's mark of a peripheral outside the machine, for its
// monitor) left out; the machine's local time source is its USBTimeSources.Local, for machine.LocalTimeSource; the
// machine goes to USBHost's constructor too (its master time source); and the comments starting "Kept from Renode"
// (ChipSharp's), which mark where the terminal differs from a PC's serial port. Nothing else.
//

#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;

using ChipSharp.Simulators.Renode.Migrant;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.USB;
using ChipSharp.Simulators.Renode.Extensions.Utilities.USB;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Peripherals.UART;

namespace ChipSharp.Simulators.Renode.Peripherals.USB;

// Kept from Renode, where the terminal differs from a PC's serial port (CDC PSTN 1.2): it reads the configuration
// descriptor (its first 9 bytes, then the whole), opens the port with SET_CONTROL_LINE_STATE (DTR on, RTS off) on the
// communications interface, and never sends SET_LINE_CODING or GET_LINE_CODING (6.3.10, 6.3.11); when it starts
// listening it sends an empty OUT packet (its buffer, empty); the bytes typed into it go out at the time source's next
// sync point as one OUT packet however many they are (more than the endpoint's 64 and the core's model drops it), and
// those typed before the port opened wait until it does; it takes an IN packet as soon as the device has it, and reads
// the interrupt endpoint's (SERIAL_STATE) only to drop them.
public class USB_UART : USBHost, IUART
{
    public USB_UART(IMachine machine) : base(machine)
    {
        this.machine = machine;
    }

    public void WriteChar(byte value)
    {
        // Chars have to be buffered so that eg. `Write Line To Uart` doesn't make multiple single-character packets at the exact same moment, which is something that can overwhelm Zephyr and lead to dropped inputs
        bufferedChars.Add(value);
        if(bufferedChars.Count == 1)
        {
            USBTimeSources.Of(machine).Local.ExecuteInNearestSyncedState(_ => WriteBuffered());
        }
    }

    public override void Dispose()
    {
        if(readPipe != null)
        {
            readPipe.NewPacket -= OnUSBWritten;
        }
        base.Dispose();
    }

    public uint BaudRate { get; set; }

    public Bits StopBits { get; set; }

    public Parity ParityBit { get; set; }

    public byte DataBits { get; set; }

    [field: Transient]
    public event Action<byte> CharReceived;

    protected override void DeviceEnumerated(IUSBConnection conn)
    {
        var ep0 = conn.ConnectEndpointSetup(0);
        ep0.ReadConfigurationDescriptor(0, res =>
        {
            (_, var descs) = res;
            var (controlIface, cdcDescriptors) = IDescriptor.EnumerateInterfaceDescriptors(descs)
                .Where(item => item.Item1.Class == (byte)USBClassCode.CommunicationsCDCControl)
                .FirstOrDefault();

            var (dataIface, dataDescriptors) = IDescriptor.EnumerateInterfaceDescriptors(descs)
                .Where(item => item.Item1.Class == (byte)USBClassCode.CDCData)
                .FirstOrDefault();

            if(cdcDescriptors == null || dataDescriptors == null)
            {
                this.WarningLog("Device doesn't have CDC or CDC-Data interface");
                return;
            }
            ep0.CDCControlLineState(controlIface.Number, rts: false, dtr: true, () =>
            {
                ListenOnInterface(conn, cdcDescriptors, dataDescriptors);
            });
        });
    }

    private static byte? FindEndpoint(IDescriptor[] descriptors, EndpointDirection direction)
    {
        var epDesc = descriptors
            .Where(desc =>
            {
                if(desc is not EndpointDescriptor ep)
                {
                    return false;
                }
                return ep.Direction == direction;
            })
            .FirstOrDefault() as EndpointDescriptor?;

        return epDesc?.EndpointNumber;
    }

    private void WriteBuffered()
    {
        if(writePipe == null)
        {
            return;
        }
        writePipe.Write(bufferedChars.ToArray());
        bufferedChars.Clear();
    }

    private void ListenOnInterface(IUSBConnection conn, IDescriptor[] cdcIfaceDescs, IDescriptor[] dataIfaceDescs)
    {
        if(readPipe != null)
        {
            readPipe.NewPacket -= OnUSBWritten;
        }
        if(interruptPipe != null)
        {
            interruptPipe.NewPacket -= OnUSBInterrupt;
        }

        var interruptEp = FindEndpoint(cdcIfaceDescs, EndpointDirection.In);

        interruptPipe = interruptEp != null ? conn.ConnectEndpointRead(interruptEp.Value) : null;

        if(interruptPipe == null)
        {
            this.WarningLog("CDC interface lacks interrupt endpoint");
        }
        else
        {
            interruptPipe.NewPacket += OnUSBInterrupt;
            // Clear out remnant data
            OnUSBInterrupt();
        }

        var readEp = FindEndpoint(dataIfaceDescs, EndpointDirection.In);

        readPipe = readEp != null ? conn.ConnectEndpointRead(readEp.Value) : null;

        if(readPipe == null)
        {
            this.WarningLog("CDC Data interface lacks read endpoint");
        }
        else
        {
            readPipe.NewPacket += OnUSBWritten;
            OnUSBWritten();
        }

        var writeEp = FindEndpoint(dataIfaceDescs, EndpointDirection.Out);

        writePipe = writeEp != null ? conn.ConnectEndpointWrite(writeEp.Value) : null;

        if(writePipe == null)
        {
            this.WarningLog("CDC Data interface lacks write endpoint");
        }
        WriteBuffered();
    }

    private void OnUSBWritten()
    {
        while(readPipe.TryRead(out var data))
        {
            foreach(var b in data)
            {
                CharReceived?.Invoke(b);
            }
        }
    }

    private void OnUSBInterrupt()
    {
        while(interruptPipe.TryRead(out var data))
        {
            // We don't care about interrupts, but devices will wait indefinitely for us to read them
        }
    }

    private IUSBPipeRead interruptPipe;
    private IUSBPipeRead readPipe;
    private IUSBPipeWrite writePipe;

    private readonly List<byte> bufferedChars = new();
    private readonly IMachine machine;
}
