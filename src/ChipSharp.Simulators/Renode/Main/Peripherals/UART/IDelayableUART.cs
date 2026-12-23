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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/UART/IDelayableUART.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//
#nullable disable
using System;

using ChipSharp.Simulators.Renode.Time;

namespace ChipSharp.Simulators.Renode.Peripherals.UART
{
    public static class IDelayableUARTExtensions
    {
        public static TimeInterval GetActualTransmissionDuration(this IUART @this, uint dataBits = 7)
        {
            return TimeInterval.FromNanoseconds((ulong)Math.Ceiling(
                (
                    1 // start bit
                    + dataBits
                    + (@this.ParityBit == Parity.None ? 0 : 1)
                    + @this.GetNumberOfStopBits()
                ) / @this.BaudRate * 1e9
            ));
        }

        public static double GetNumberOfStopBits(this IUART @this)
        {
            switch(@this.StopBits)
            {
            case Bits.None:
            default:
                return 0;
            case Bits.One:
                return 1;
            case Bits.Half:
                return 0.5;
            case Bits.OneAndAHalf:
                return 1.5;
            case Bits.Two:
                return 2;
            }
        }
    }

    public interface IDelayableUART : IUART
    {
        TimeInterval CharacterTransmissionDelay { get; }

        TimeInterval CharacterReceptionDelay { get; }
    }
}
