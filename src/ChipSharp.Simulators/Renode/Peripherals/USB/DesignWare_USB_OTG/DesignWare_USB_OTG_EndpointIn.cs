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
// src/Emulator/Peripherals/Peripherals/USB/DesignWare_USB_OTG/DesignWare_USB_OTG_EndpointIn.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; the endpoint gives the pipes' master time source
// (IUSBPipeRead.TimeSource, ChipSharp's member: the machine's USBTimeSources.Master); Misc's DequeueRange is the
// model's (DesignWare_USB_OTG.cs); and the comments starting "Kept from Renode" (ChipSharp's), which mark where the
// model differs from ST's reference manual. Nothing else.
//

#nullable disable

using System;
using System.Collections.Generic;

using ChipSharp.Simulators.Renode.Core.Structure.Registers;
using ChipSharp.Simulators.Renode.Core.USB;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Utilities;

namespace ChipSharp.Simulators.Renode.Peripherals.USB;

public partial class DesignWare_USB_OTG
{
    private class EndpointIn : Endpoint, IUSBPipeRead
    {
        public EndpointIn(DesignWare_USB_OTG parent, uint idx, IFlagRegisterField fifoEmptyInterruptMaskFlag) : base(parent, (ulong)Registers.DeviceEpInRegisters + 0x20 * idx, true, (byte)idx)
        {
            this.fifoEmptyInterruptMaskFlag = fifoEmptyInterruptMaskFlag;
        }

        public bool MaskMatches(EndpointInterruptMask mask)
        {
            return (mask.TransferComplete && transferCompleteInterruptFlag.Value)
                || (mask.EndpointDisabled && endpointDisabledInterruptFlag.Value)
                || (fifoEmptyInterruptMaskFlag.Value && txFifoEmptyInterruptFlag.Value);
        }

        public void Flush()
        {
            fifo.Clear();
        }

        // Kept from Renode: the whole transfer (XFRSIZ) is one packet, whatever MPSIZ and PKTCNT
        public void SubmitData(uint data)
        {
            var bytesToTake = Math.Min(FifoAvailableSpace, sizeof(uint));
            var bytes = BitHelper.GetBytesFromValue(data, sizeof(uint), reverse: true)[0..(int)bytesToTake];
            fifo.EnqueueRange(bytes);
            parent.DebugLog("In endpoint #{0} - got {1:X08} from device, taking {2}", endpointNumber, data, bytesToTake);

            var hasPacket = fifo.Count >= (int)transferSizeField.Value;
            if(hasPacket)
            {
                parent.DebugLog("In endpoint #{0} - got full packet from device, notifying host", endpointNumber);
                NewPacket?.Invoke();
            }
            txFifoEmptyInterruptFlag.Value = !hasPacket;
            parent.UpdateInterrupts();
        }

        public bool TryRead(out byte[] data)
        {
            data = null;
            if(!Active)
            {
                parent.WarningLog("In endpoint #{0} - host tried to read when endpoint is inactive", endpointNumber);
                return false;
            }
            if(!endpointEnabledFlag.Value || nakStatusFlag.Value)
            {
                parent.DebugLog("In endpoint #{0} - host tried to read an empty endpoint", endpointNumber);
                return false;
            }
            parent.DebugLog("In endpoint #{0} - host tried to read at {1}/{2} (max: {3})", endpointNumber, fifo.Count, transferSizeField.Value, maxPacketSize.Value);
            if(fifo.Count < (int)transferSizeField.Value)
            {
                return false;
            }
            data = DequeueRange(fifo, (int)transferSizeField.Value);
            if(fifo.Count == 0)
            {
                txFifoEmptyInterruptFlag.Value = true;
                transferCompleteInterruptFlag.Value = true;
                endpointEnabledFlag.Value = false;
            }
            parent.UpdateInterrupts();
            return true;
        }

        public event Action NewPacket;

        public SyncedStateTimeSource TimeSource => USBTimeSources.Of(parent.machine).Master;

        protected override void OnEndpointEnable()
        {
            if(transferSizeField.Value == 0)
            {
                NewPacket?.Invoke();
            }
            txFifoEmptyInterruptFlag.Value = fifo.Count < (int)transferSizeField.Value;
            parent.UpdateInterrupts();
        }

        // Kept from Renode: DTXFSTS's room is what XFRSIZ has left, not the FIFO RAM's
        protected override ulong FifoAvailableSpace => (ulong)Math.Max(0, (int)transferSizeField.Value - fifo.Count);

        private readonly Queue<byte> fifo = new();

        private readonly IFlagRegisterField fifoEmptyInterruptMaskFlag;
    }
}
