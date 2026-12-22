//
// Copyright (c) 2010-2026 Antmicro
// Copyright (c) 2011-2015 Realtime Embedded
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/GPIOPort/BaseGPIOPort.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off; not an IRegisterablePeripheral (the monitor's registration of GPIO senders and receivers under the
// port): its Register and Unregister methods are not ported. Nothing else.
//
#nullable disable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Utilities;

namespace ChipSharp.Simulators.Renode.Peripherals.GPIOPort
{
    // Renode's is also registerable (IRegisterablePeripheral: the monitor's registration of GPIO senders and receivers
    // under the port); a chip connects its GPIOs itself, so those Register and Unregister methods are not ported
    public abstract class BaseGPIOPort : INumberedGPIOOutput, IPeripheral, IGPIOReceiver
    {
        public virtual void OnGPIO(int number, bool value)
        {
            if(!CheckPinNumber(number))
            {
                return;
            }

            State[number] = value;
        }

        public virtual void Reset()
        {
            foreach(var connection in Connections.Values)
            {
                connection.Unset();
            }
            for(int i = 0; i < State.Length; ++i)
            {
                State[i] = false;
            }
        }

        public IReadOnlyDictionary<int, IGPIO> Connections { get; }

        protected BaseGPIOPort(IMachine machine, int numberOfConnections)
        {
            var innerConnections = new Dictionary<int, IGPIO>();
            this.NumberOfConnections = numberOfConnections;
            State = new bool[numberOfConnections];
            for(var i = 0; i < numberOfConnections; i++)
            {
                innerConnections[i] = new GPIO();
            }
            this.machine = machine;
            Connections = new ReadOnlyDictionary<int, IGPIO>(innerConnections);
        }

        protected void SetConnectionStateBit(int number, bool value)
        {
            if(!CheckPinNumber(number))
            {
                throw new IndexOutOfRangeException($"Trying to set unexisting connection number {number}");
            }

            if(value)
            {
                Connections[number].Set();
            }
            else
            {
                Connections[number].Unset();
            }
        }

        protected void SetConnectionsStateUsingBits(uint bits)
        {
            foreach(var cn in Connections)
            {
                if((bits & 1u << cn.Key) != 0)
                {
                    cn.Value.Set();
                }
                else
                {
                    cn.Value.Unset();
                }
            }
        }

        protected uint GetSetConnectionBits()
        {
            return BitHelper.GetValueFromBitsArray(Connections.Where(x => x.Key >= 0).OrderBy(x => x.Key).Select(x => x.Value.IsSet));
        }

        protected bool CheckPinNumber(int number)
        {
            if(number < 0 || number >= NumberOfConnections)
            {
                this.Log(LogLevel.Error, $"This peripheral supports gpio inputs from 0 to {NumberOfConnections}, but {number} was called.");
                return false;
            }
            return true;
        }

        protected bool[] State;

        protected readonly int NumberOfConnections;
        protected readonly IMachine machine;
    }
}
