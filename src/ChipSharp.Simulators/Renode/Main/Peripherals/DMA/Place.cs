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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/DMA/Place.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//

#nullable disable

using ChipSharp.Simulators.Renode.Utilities;

namespace ChipSharp.Simulators.Renode.Peripherals.DMA
{
    public class Place
    {
        public Place(byte[] array, int startIndex)
        {
            Array = array;
            StartIndex = startIndex;
        }

        public Place(ulong address)
        {
            Address = address;
        }

        public override string ToString()
        {
            return Address.HasValue ? $"0x{Address:X}" : $"{{{Misc.PrettyPrintCollectionHex(Array)}, start: {StartIndex}}}";
        }

        public ulong? Address { get; private set; }

        public byte[] Array { get; private set; }

        public int? StartIndex { get; private set; }

        public static implicit operator Place(ulong address)
        {
            return new Place(address);
        }
    }
}
