//
// Copyright (c) 2021 Zisis Adamos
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
// Ported to C# from renode-infrastructure src/Emulator/Peripherals/Peripherals/Timers/STM32_IndependentWatchdog.cs at
// commit 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; and the comments starting "Kept from Renode" (ChipSharp's), which
// mark where the model differs from ST's reference manual. Nothing else.
//

#nullable disable

using System;

using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.Structure.Registers;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Time;

namespace ChipSharp.Simulators.Renode.Peripherals.Timers
{
    public class STM32_IndependentWatchdog : BasicDoubleWordPeripheral, IKnownSize
    {
        //TODO: Stop timer on debug stop.
        //TODO: Use RCC to set restart cause.
        public STM32_IndependentWatchdog(IMachine machine, ulong frequency, bool windowOption = true, uint defaultPrescaler = 0) : base(machine)
        {
            watchdogTimer = new LimitTimer(machine.ClockSource, frequency, this, "STM32_IWDG", DefaultReloadValue, workMode: WorkMode.OneShot, enabled: false, eventEnabled: true, autoUpdate: true, divider: DefaultPrescalerValue);
            watchdogTimer.LimitReached += TimerLimitReachedCallback;
            this.defaultPrescaler = defaultPrescaler;
            this.windowOption = windowOption;
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            base.Reset();
            watchdogTimer.Reset();
            registersUnlocked = false;
            reloadValue = DefaultReloadValue;
            window = DefaultWindow;
            windowEnabled = false;
        }

        public long Size => 0x400;

        private void DefineRegisters()
        {
            Registers.Key.Define(this)
            .WithEnumField<DoubleWordRegister, Key>(0, 16, FieldMode.Write, writeCallback: (_, value) =>
            {
                registersUnlocked = false;
                switch(value)
                {
                case Key.Reload:
                    if(windowEnabled && watchdogTimer.Value > window)
                    {
                        this.Log(LogLevel.Warning, "Watchdog reloaded outside of window, triggering reset!");
                        machine.RequestReset();
                    }
                    else
                    {
                        Reload();
                    }
                    break;
                case Key.Start:
                    watchdogTimer.Enabled = true;
                    break;
                case Key.Unlock:
                    registersUnlocked = true;
                    break;
                }
            }, name: "KEY")
            .WithReservedBits(16, 16);

            // Kept from Renode: PR resets to the platform's defaultPrescaler (4 on the STM32F4) while the counter
            // divides by 4, PR 0's divider, until PR is written; and PR and RLR written without the key keep the value
            // written though the watchdog ignores it. The chip's PR resets to 0 and ignores such writes.
            Registers.Prescaler.Define(this, defaultPrescaler)
            .WithValueField(0, 3, writeCallback: (_, value) =>
            {
                if(registersUnlocked)
                {
                    var divider = (ulong)Math.Pow(2, (2 + value));
                    if(divider > 256)
                    {
                        divider = 256;
                    }
                    watchdogTimer.Divider = divider;
                }
                else
                {
                    this.Log(LogLevel.Warning, "Trying to change watchdog prescaler value without unlocking it");
                }
            }, name: "PR")
            .WithReservedBits(3, 29);

            Registers.Reload.Define(this, DefaultReloadValue)
            .WithValueField(0, 12, writeCallback: (_, value) =>
            {
                if(registersUnlocked)
                {
                    reloadValue = (uint)value;
                }
                else
                {
                    this.Log(LogLevel.Warning, "Trying to change watchdog reload value without unlocking it");
                }
            }, name: "RL")
            .WithReservedBits(12, 20);

            Registers.Status.Define(this)
            .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => false, name: "PVU")
            .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => false, name: "RVU")
            .WithFlag(2, FieldMode.Read, valueProviderCallback: _ => false, name: "WVU")
            .WithReservedBits(3, 29);

            if(windowOption)
            {
                Registers.Window.Define(this, DefaultWindow)
                .WithValueField(0, 12, writeCallback: (_, value) =>
                {
                    if(registersUnlocked)
                    {
                        windowEnabled = true;
                        window = (uint)value;
                        Reload();
                    }
                    else
                    {
                        this.Log(LogLevel.Warning, "Trying to change watchdog window without unlocking it");
                    }
                }, name: "WIN")
                .WithReservedBits(12, 20);
            }
        }

        private void Reload()
        {
            watchdogTimer.Limit = reloadValue;
        }

        // Kept from Renode: the end of the count asks for the machine's reset (Renode resets every peripheral at its
        // next synced state); PVU, RVU and WVU always read 0.
        private void TimerLimitReachedCallback()
        {
            this.Log(LogLevel.Warning, "Watchdog reset triggered!");
            machine.RequestReset();
        }

        private bool registersUnlocked;
        private uint reloadValue;
        private uint window;
        private bool windowEnabled;

        private readonly LimitTimer watchdogTimer;
        private readonly uint defaultPrescaler;
        private readonly bool windowOption;

        private const uint DefaultReloadValue = 0xFFF;
        private const uint DefaultWindow = 0xFFF;
        private const int DefaultPrescalerValue = 4;

        private enum Key
        {
            Unlock = 0x5555,
            Reload  = 0xAAAA,
            Start  = 0xCCCC
        }

        private enum Registers
        {
            Key = 0x0,
            Prescaler = 0x4,
            Reload = 0x8,
            Status = 0xC,
            Window = 0x10,
        }
    }
}
