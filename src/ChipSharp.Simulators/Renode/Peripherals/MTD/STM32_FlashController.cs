//
// Copyright (c) 2010-2025 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Peripherals/Peripherals/MTD/STM32_FlashController.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//

#nullable disable

using System;

using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Logging;

namespace ChipSharp.Simulators.Renode.Peripherals.MTD
{
    public abstract class STM32_FlashController : BasicDoubleWordPeripheral
    {
        public STM32_FlashController(IMachine machine) : base(machine)
        {
        }

        protected class LockRegister
        {
            public LockRegister(STM32_FlashController owner, string name, uint[] keys, bool unlockedAfterReset = false)
            {
                this.owner = owner;
                this.name = name;
                this.keys = keys;
                this.unlockedAfterReset = unlockedAfterReset;
                IsLocked = this.unlockedAfterReset ? false : true;
            }

            public void ConsumeValue(uint value)
            {
                owner.Log(LogLevel.Debug, "Lock {0} received 0x{1:x8}", name, value);
                if(DisabledUntilReset)
                {
                    owner.Log(LogLevel.Debug, "Lock {0} is disabled until reset, ignoring", name);
                    return;
                }

                if(keyIndex >= keys.Length || keys[keyIndex] != value)
                {
                    owner.Log(LogLevel.Debug, "Lock {0} now disabled until reset after bad write", name);
                    Lock();
                    DisabledUntilReset = true;
                    return;
                }

                if(++keyIndex == keys.Length)
                {
                    IsLocked = false;
                    owner.Log(LogLevel.Debug, "Lock {0} unlocked", name);
                }
            }

            public void Lock()
            {
                if(IsLocked)
                {
                    return;
                }

                owner.Log(LogLevel.Debug, "Lock {0} locked", name);
                IsLocked = true;
                keyIndex = 0;
                Locked?.Invoke();
            }

            public void Reset()
            {
                if(unlockedAfterReset)
                {
                    IsLocked = false;
                }
                else
                {
                    Lock();
                }
                DisabledUntilReset = false;
            }

            public bool IsLocked { get; private set; }

            public bool DisabledUntilReset { get; private set; }

            public event Action Locked;

            private int keyIndex;

            private readonly STM32_FlashController owner;
            private readonly string name;
            private readonly uint[] keys;
            private readonly bool unlockedAfterReset;
        }
    }
}
