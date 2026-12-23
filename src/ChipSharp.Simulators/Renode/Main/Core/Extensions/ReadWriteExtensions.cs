//
// Copyright (c) 2010-2024 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Core/Extensions/ReadWriteExtensions.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces (the header is
// ReadWriteExtensions.tt's, the template the file is generated from); nullable annotations off; only the twelve
// little-endian extension methods that serve an access of one width from another (ReadWordUsingByte,
// WriteWordUsingByte, ReadDoubleWordUsingByte, WriteDoubleWordUsingByte, ReadByteUsingWord, WriteByteUsingWord,
// ReadDoubleWordUsingWord, WriteDoubleWordUsingWord, ReadByteUsingDoubleWord, WriteByteUsingDoubleWord,
// ReadWordUsingDoubleWord, WriteWordUsingDoubleWord), as they are; not the big-endian or quad-word ones, nor the
// Build* delegates of Renode's bus.
//
#nullable disable
using ChipSharp.Simulators.Renode.Peripherals.Bus;

namespace ChipSharp.Simulators.Renode.Core.Extensions
{
    // How Renode's system bus serves an access of a width the peripheral does not have, from the widths it has (the
    // AllowedTranslations a model declares): a narrower write reads the whole register and writes it back changed, so
    // that a byte written to an NVIC priority register reads the register first, side effects and all.
    public static class ReadWriteExtensions
    {
        public static ushort ReadWordUsingByte(this IBytePeripheral peripheral, long address)
        {
            unchecked
            {
                return (ushort)((ushort)peripheral.ReadByte(address)
                    | (ushort)peripheral.ReadByte(address + 1) << 8
                );
            }
        }

        public static void WriteWordUsingByte(this IBytePeripheral peripheral, long address, ushort value)
        {
            unchecked
            {
                peripheral.WriteByte(address + 0, (byte)(value >> 0));
                peripheral.WriteByte(address + 1, (byte)(value >> 8));
            }
        }

        public static uint ReadDoubleWordUsingByte(this IBytePeripheral peripheral, long address)
        {
            unchecked
            {
                return (uint)((uint)peripheral.ReadByte(address)
                    | (uint)peripheral.ReadByte(address + 1) << 8
                    | (uint)peripheral.ReadByte(address + 2) << 16
                    | (uint)peripheral.ReadByte(address + 3) << 24
                );
            }
        }

        public static void WriteDoubleWordUsingByte(this IBytePeripheral peripheral, long address, uint value)
        {
            unchecked
            {
                peripheral.WriteByte(address + 0, (byte)(value >> 0));
                peripheral.WriteByte(address + 1, (byte)(value >> 8));
                peripheral.WriteByte(address + 2, (byte)(value >> 16));
                peripheral.WriteByte(address + 3, (byte)(value >> 24));
            }
        }

        public static byte ReadByteUsingWord(this IWordPeripheral peripheral, long address)
        {
            unchecked
            {
                var readAddress = address & (~1);
                var offset = (int)(address & 1);
                return (byte)(peripheral.ReadWord(readAddress) >> offset * 8);
            }
        }

        public static void WriteByteUsingWord(this IWordPeripheral peripheral, long address, byte value)
        {
            unchecked
            {
                var writeAddress = address & (~1);
                var offset = (int)(address & 1);
                var oldValue = peripheral.ReadWord(writeAddress) & ~((ushort)0xFF << offset * 8);
                peripheral.WriteWord(writeAddress, (ushort)(oldValue | ((ushort)value << 8 * offset)));
            }
        }

        public static uint ReadDoubleWordUsingWord(this IWordPeripheral peripheral, long address)
        {
            unchecked
            {
                return (uint)((uint)peripheral.ReadWord(address)
                    | (uint)peripheral.ReadWord(address + 2) << 16
                );
            }
        }

        public static void WriteDoubleWordUsingWord(this IWordPeripheral peripheral, long address, uint value)
        {
            unchecked
            {
                peripheral.WriteWord(address + 0, (ushort)(value >> 0));
                peripheral.WriteWord(address + 2, (ushort)(value >> 16));
            }
        }

        public static byte ReadByteUsingDoubleWord(this IDoubleWordPeripheral peripheral, long address)
        {
            unchecked
            {
                var readAddress = address & (~3);
                var offset = (int)(address & 3);
                return (byte)(peripheral.ReadDoubleWord(readAddress) >> offset * 8);
            }
        }

        public static void WriteByteUsingDoubleWord(this IDoubleWordPeripheral peripheral, long address, byte value)
        {
            unchecked
            {
                var writeAddress = address & (~3);
                var offset = (int)(address & 3);
                var oldValue = peripheral.ReadDoubleWord(writeAddress) & ~((uint)0xFF << offset * 8);
                peripheral.WriteDoubleWord(writeAddress, (uint)(oldValue | ((uint)value << 8 * offset)));
            }
        }

        public static ushort ReadWordUsingDoubleWord(this IDoubleWordPeripheral peripheral, long address)
        {
            unchecked
            {
                var readAddress = address & (~3);
                var offset = (int)(address & 3);
                return (ushort)(peripheral.ReadDoubleWord(readAddress) >> offset * 8);
            }
        }

        public static void WriteWordUsingDoubleWord(this IDoubleWordPeripheral peripheral, long address, ushort value)
        {
            unchecked
            {
                var writeAddress = address & (~3);
                var offset = (int)(address & 3);
                var oldValue = peripheral.ReadDoubleWord(writeAddress) & ~((uint)0xFFFF << offset * 8);
                peripheral.WriteDoubleWord(writeAddress, (uint)(oldValue | ((uint)value << 8 * offset)));
            }
        }
    }
}
