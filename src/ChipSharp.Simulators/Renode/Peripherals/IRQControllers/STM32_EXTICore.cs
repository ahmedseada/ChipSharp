//
// Copyright (c) 2010-2023 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Peripherals/Peripherals/IRQControllers/STM32_EXTICore.cs at
// commit 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; nothing else (STM32F4_EXTI's core, ported with it).
//

#nullable disable

using ChipSharp.Simulators.Renode.Core.Structure.Registers;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Utilities;

namespace ChipSharp.Simulators.Renode.Peripherals.IRQControllers
{
    public class STM32_EXTICore
    {
        public STM32_EXTICore(IPeripheral parent, ulong lineConfigurableMask, bool treatOutOfRangeLinesAsDirect = false,
                              bool separateConfigs = false, bool allowMaskingDirectLines = true)
        {
            this.parent = parent;
            this.treatOutOfRangeLinesAsDirect = treatOutOfRangeLinesAsDirect;
            this.allowMaskingDirectLines = allowMaskingDirectLines;
            this.separateConfigs = separateConfigs;
            LineConfigurableMask = lineConfigurableMask;
        }

        public bool CanSetInterruptValue(byte lineNumber, bool value, out bool isLineConfigurable)
        {
            // Line out of range will never be reported as configurable
            isLineConfigurable = IsLineConfigurable(lineNumber, out var isOutOfRange);
            if(isOutOfRange)
            {
                return treatOutOfRangeLinesAsDirect;
            }

            // When using separeteConfigs the 'InterruptMask' is not used
            if(!separateConfigs && !BitHelper.IsBitSet(InterruptMask.Value, lineNumber))
            {
                if(isLineConfigurable || allowMaskingDirectLines)
                {
                    return false;
                }
            }

            if(isLineConfigurable)
            {
                var raisingEvent = (BitHelper.IsBitSet(RisingEdgeMask.Value, lineNumber) && value);
                var fallingEvent = (BitHelper.IsBitSet(FallingEdgeMask.Value, lineNumber) && !value);

                return raisingEvent || fallingEvent;
            }

            return true;
        }

        public bool IsLineConfigurable(byte lineNumber, out bool isOutOfRange)
        {
            if(lineNumber >= MaxLineNumber)
            {
                if(!treatOutOfRangeLinesAsDirect)
                {
                    parent.Log(LogLevel.Error, "Invalid line number: {0}. Accepted range is [0;{1})", lineNumber, MaxLineNumber);
                }
                isOutOfRange = true;
                return false;
            }
            isOutOfRange = false;
            return BitHelper.IsBitSet(LineConfigurableMask, lineNumber);
        }

        public void UpdatePendingValue(byte bit, bool value)
        {
            IValueRegisterField registerField;
            if(separateConfigs)
            {
                var isRaising = (value != true);
                registerField = isRaising ? PendingRaisingInterrupts : PendingFallingInterrupts;
            }
            else
            {
                registerField = PendingInterrupts;
            }
            var reg = registerField.Value;
            BitHelper.SetBit(ref reg, (byte)bit, value);
            registerField.Value = reg;
        }

        public ulong LineConfigurableMask { get; }

        // Those fields have to be public, as they should be used as out parameters
        // You could use ref properties instead, but mono may generate bad IL for them

        public IValueRegisterField InterruptMask;
        public IValueRegisterField PendingInterrupts;
        public IValueRegisterField RisingEdgeMask;
        public IValueRegisterField FallingEdgeMask;
        // Below fields are used only when the 'separateConfigs' is set
        public IValueRegisterField PendingRaisingInterrupts;
        public IValueRegisterField PendingFallingInterrupts;

        private readonly IPeripheral parent;

        private readonly bool treatOutOfRangeLinesAsDirect;
        private readonly bool allowMaskingDirectLines;
        private readonly bool separateConfigs;

        // Max number is 64 due to using ulongs as backing values
        private const byte MaxLineNumber = 64;
    }
}
