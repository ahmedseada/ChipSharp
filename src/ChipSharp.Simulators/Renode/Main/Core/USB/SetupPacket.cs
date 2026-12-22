//
// Copyright (c) 2010-2018 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/USB/SetupPacket.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none; the folder, Main/Core/USB after the namespace (Core.USB) for Renode's
// Main/Peripherals/USB. Nothing else.
//

#nullable disable

using ChipSharp.Simulators.Renode.Utilities.Packets;

namespace ChipSharp.Simulators.Renode.Core.USB
{
    [LeastSignificantByteFirst]
    public struct SetupPacket
    {
        [PacketField, Width(bits: 5)]
        public PacketRecipient Recipient;
        [PacketField, Offset(bytes: 0, bits: 5), Width(bits: 2)]
        public PacketType Type;
        [PacketField, Offset(bytes: 0, bits: 7), Width(bits: 1)]
        public Direction Direction;
        [PacketField]
        public byte Request;
        [PacketField]
        public ushort Value;
        [PacketField]
        public ushort Index;
        [PacketField]
        public ushort Count;

        public override string ToString()
        {
            return $"[Recipient: {Recipient}, Type: {Type}, Direction: {Direction}, Request: {DecodeRequest()} (0x{Request:X}), Value: 0x{Value:X}, Index: 0x{Index:X}, Count: 0x{Count:X}]";
        }

        private string DecodeRequest()
        {
            if(Type == PacketType.Standard)
            {
                return ((StandardRequest)Request).ToString();
            }
            return "[unknown]";
        }
    }
}
