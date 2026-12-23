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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/Bus/IBusController.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off; only what the models ask of a bus (GetCPUs, GetCurrentCPU, TryGetCurrentCPU, IsPeripheralEnabled,
// and for the DMA engine WhatIsAt, ReadBytes, WriteBytes and the reads and writes of each width), with
// EnablePeripheral and DisablePeripheral, Renode's extensions over SetPeripheralEnabled, as the bus's own members; no
// cpuState parameter (a CPU's transaction state, which no ported model passes); ChipSharp's SystemBus implements it.
//
#nullable disable
using System.Collections.Generic;

using ChipSharp.Simulators.Renode.Peripherals.CPU;

namespace ChipSharp.Simulators.Renode.Peripherals.Bus
{
    public interface IBusController
    {
        byte ReadByte(ulong address, IPeripheral context = null);

        void WriteByte(ulong address, byte value, IPeripheral context = null);

        ushort ReadWord(ulong address, IPeripheral context = null);

        void WriteWord(ulong address, ushort value, IPeripheral context = null);

        uint ReadDoubleWord(ulong address, IPeripheral context = null);

        void WriteDoubleWord(ulong address, uint value, IPeripheral context = null);

        ulong ReadQuadWord(ulong address, IPeripheral context = null);

        void WriteQuadWord(ulong address, ulong value, IPeripheral context = null);

        void ReadBytes(ulong address, int count, byte[] destination, int startIndex, bool onlyMemory = false, IPeripheral context = null);

        byte[] ReadBytes(ulong address, int count, bool onlyMemory = false, IPeripheral context = null);

        void WriteBytes(byte[] bytes, ulong address, bool onlyMemory = false, IPeripheral context = null);

        void WriteBytes(byte[] bytes, ulong address, int startingIndex, long count, bool onlyMemory = false, IPeripheral context = null);

        void WriteBytes(byte[] bytes, ulong address, long count, bool onlyMemory = false, IPeripheral context = null);

        IBusRegistered<IBusPeripheral> WhatIsAt(ulong address, IPeripheral context = null);

        IEnumerable<ICPU> GetCPUs();

        ICPU GetCurrentCPU();

        bool TryGetCurrentCPU(out ICPU cpu);

        // Renode's are extensions over its SetPeripheralEnabled; here the bus has them itself
        void EnablePeripheral(IPeripheral peripheral);

        void DisablePeripheral(IPeripheral peripheral);

        bool IsPeripheralEnabled(IPeripheral peripheral);
    }
}
