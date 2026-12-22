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
// Ported to C# from renode-infrastructure src/Emulator/Main/Core/Structure/Registers/RegisterSelector.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

using ChipSharp.Simulators.Renode.Peripherals.CPU;

namespace ChipSharp.Simulators.Renode.Core.Structure.Registers
{
    public sealed class RegisterSelector<T> : IPeripheralRegister<T>
    {
        public RegisterSelector()
        {
            conditionalRegisters = new List<ConditionalRegister>();
        }

        public T Read()
        {
            return GetRegister().Read();
        }

        public void Write(long offset, T value)
        {
            GetRegister().Write(offset, value);
        }

        public void Reset()
        {
            foreach(var c in conditionalRegisters)
            {
                c.Register.Reset();
            }
        }

        public void ShadowReloadValue()
        {
            foreach(var c in conditionalRegisters)
            {
                c.Register.ShadowReloadValue();
            }
        }

        public void ShadowReloadCallbacks()
        {
            foreach(var c in conditionalRegisters)
            {
                c.Register.ShadowReloadCallbacks();
            }
        }

        public void AddRegister(IPeripheralRegister<T> register, Func<bool> condition)
        {
            if(conditionalRegisters.Any(r => r.Condition == null))
            {
                throw new ArgumentException("Cannot add a conditional register because there is already an unconditional register in the collection");
            }
            if(conditionalRegisters.Any() && condition == null)
            {
                throw new ArgumentException("Cannot add an unconditional register because there is already a conditional register in the collection");
            }
            conditionalRegisters.Add(new ConditionalRegister(register, condition));
        }

        public bool HasRegister()
        {
            return conditionalRegisters.Count == 1 || conditionalRegisters.Any(c => c.Condition());
        }

        public string[,] Dump(bool allowSideEffects = false)
        {
            return GetRegister().Dump(allowSideEffects);
        }

        private IPeripheralRegister<T> GetRegister()
        {
            if(conditionalRegisters.Count == 1)
            {
                return conditionalRegisters[0].Register;
            }
            var result = conditionalRegisters.Where(c => c.Condition()).ToArray();
            if(result.Length > 1)
            {
                throw new CpuAbortException("Encountered multiple registers with valid condition!");
            }
            else if(result.Length == 0)
            {
                throw new CpuAbortException("No register found with valid condition!");
            }
            return result[0].Register;
        }

        private readonly IList<ConditionalRegister> conditionalRegisters;

        private class ConditionalRegister
        {
            public ConditionalRegister(IPeripheralRegister<T> reg, Func<bool> cond)
            {
                Register = reg;
                Condition = cond;
            }

            public IPeripheralRegister<T> Register { get; }

            public Func<bool> Condition { get; }
        }
    }
}
