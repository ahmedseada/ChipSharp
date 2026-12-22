//
// Copyright (c) 2010-2021 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/Miscellaneous/CombinedInput.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//
#nullable disable
using System;
using System.Linq;

using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Logging;

namespace ChipSharp.Simulators.Renode.Peripherals.Miscellaneous
{
    public class CombinedInput : IGPIOReceiver
    {
        public CombinedInput(int numberOfInputs)
        {
            inputStates = new bool[numberOfInputs];
            OutputLine = new GPIO();

            Reset();
        }

        public void Reset()
        {
            Array.Clear(inputStates, 0, inputStates.Length);
            OutputLine.Unset();
        }

        public void OnGPIO(int number, bool value)
        {
            if(number < 0 || number >= inputStates.Length)
            {
                this.Log(LogLevel.Error, "Received GPIO signal on an unsupported port #{0} (supported ports are 0 - {1}). Please check the platform configuration", number, inputStates.Length - 1);
                return;
            }

            inputStates[number] = value;
            OutputLine.Set(inputStates.Any(x => x));
        }

        public GPIO OutputLine { get; }

        private readonly bool[] inputStates;
    }
}