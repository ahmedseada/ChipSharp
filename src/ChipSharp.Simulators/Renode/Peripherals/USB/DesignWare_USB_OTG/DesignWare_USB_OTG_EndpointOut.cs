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
// Ported to C# from renode-infrastructure
// src/Emulator/Peripherals/Peripherals/USB/DesignWare_USB_OTG/DesignWare_USB_OTG_EndpointOut.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; Misc's ToLazyHexString is the model's (DesignWare_USB_OTG.cs); and
// the comments starting "Kept from Renode" (ChipSharp's), which mark where the model differs from ST's reference
// manual. Nothing else.
//

#nullable disable

using ChipSharp.Simulators.Renode.Core.USB;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Utilities;
using ChipSharp.Simulators.Renode.Utilities.Packets;

namespace ChipSharp.Simulators.Renode.Peripherals.USB;

public partial class DesignWare_USB_OTG
{
    private class EndpointOut : Endpoint, IUSBPipeWrite
    {
        public EndpointOut(DesignWare_USB_OTG parent, uint idx) : base(parent, (ulong)Registers.DeviceEpOutRegisters + 0x20 * idx, false, (byte)idx)
        {
            // Intentionally left empty
        }

        public bool MaskMatches(EndpointInterruptMask mask)
        {
            return (mask.TransferComplete && transferCompleteInterruptFlag.Value)
                || (mask.EndpointDisabled && endpointDisabledInterruptFlag.Value)
                || (mask.SetupPhaseDone && setupPhaseDoneInterruptFlag.Value);
        }

        // Kept from Renode: the flags a pop sets, where the F411's core gives "SETUP transaction completed" and "OUT
        // transfer completed" entries of their own
        public void SetInterruptsForPacket(RxPacket packet)
        {
            if(packet.Data.Length > 0)
            {
                transferCompleteInterruptFlag.Value = true;
            }
            if(packet.IsSetup)
            {
                setupPhaseDoneInterruptFlag.Value = true;
                setupPacketReceivedInterruptFlag.Value = true;
            }
        }

        // Kept from Renode: a packet taken whatever the endpoint's arming, one longer than MPSIZ dropped
        public void Write(byte[] data)
        {
            if(!Active || nakStatusFlag.Value)
            {
                parent.WarningLog("Out endpoint #{0} - host tried to write out when endpoint is inactive", endpointNumber);
                return;
            }
            if(data.Length > (int)maxPacketSize.Value)
            {
                parent.WarningLog("Out endpoint #{0} - host didn't respect max packet size, ignoring packet", endpointNumber);
                return;
            }
            parent.DebugLog("Out endpoint #{0} - writing out packet from host - {1}", endpointNumber, ToLazyHexString(data));
            parent.rxFifoPackets.Enqueue(new RxPacket
            {
                IsSetup = false,
                Endpoint = endpointNumber,
                Data = data
            });
            parent.UpdateInterrupts();
        }

        public void SetupPacketWrite(SetupPacket packet)
        {
            if(!Active)
            {
                parent.WarningLog("Out endpoint #{0} - host tried to write setup when endpoint is inactive", endpointNumber);
                return;
            }
            parent.DebugLog("Out endpoint #{0} - writing setup packet from host - {1}", endpointNumber, packet);
            parent.rxFifoPackets.Enqueue(new RxPacket
            {
                IsSetup = true,
                Endpoint = endpointNumber,
                Data = Packet.Encode(packet)
            });
            parent.UpdateInterrupts();
        }
    }
}
