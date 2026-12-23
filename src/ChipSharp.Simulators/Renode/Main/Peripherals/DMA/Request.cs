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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/DMA/Request.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//

#nullable disable

namespace ChipSharp.Simulators.Renode.Peripherals.DMA
{
    public struct Request
    {
        public Request(Place source, Place destination, int size, TransferType readTransferType, TransferType writeTransferType,
            bool incrementReadAddress = true, bool incrementWriteAddress = true) : this()
        {
            this.Source = source;
            this.Destination = destination;
            this.Size = size;
            this.ReadTransferType = readTransferType;
            this.WriteTransferType = writeTransferType;
            this.IncrementReadAddress = incrementReadAddress;
            this.IncrementWriteAddress = incrementWriteAddress;
            this.SourceIncrementStep = (ulong)readTransferType;
            this.DestinationIncrementStep = (ulong)writeTransferType;
        }

        public Request(Place source, Place destination, int size, TransferType readTransferType, TransferType writeTransferType,
            ulong sourceIncrementStep, ulong destinationIncrementStep, bool incrementReadAddress = true,
            bool incrementWriteAddress = true) : this()
        {
            this.Source = source;
            this.Destination = destination;
            this.Size = size;
            this.ReadTransferType = readTransferType;
            this.WriteTransferType = writeTransferType;
            this.IncrementReadAddress = incrementReadAddress;
            this.IncrementWriteAddress = incrementWriteAddress;
            this.SourceIncrementStep = sourceIncrementStep;
            this.DestinationIncrementStep = destinationIncrementStep;
        }

        public override string ToString()
        {
            return $"{{{{{Source}, step: {SourceIncrementStep}, type: {ReadTransferType}, inc: {IncrementReadAddress}}} -> {{{Destination}, step: {DestinationIncrementStep}, type: {WriteTransferType}, inc: {IncrementWriteAddress}}}, size: {Size}}}";
        }

        public Place Source { get; private set; }

        public Place Destination { get; private set; }

        public ulong SourceIncrementStep { get; private set; }

        public ulong DestinationIncrementStep { get; private set; }

        public int Size { get; private set; }

        public TransferType ReadTransferType { get; private set; }

        public TransferType WriteTransferType { get; private set; }

        public bool IncrementReadAddress { get; private set; }

        public bool IncrementWriteAddress { get; private set; }
    }
}
