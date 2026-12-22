//
// Copyright (c) 2010-2022 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/Bus/AllowedTranslation.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace; nullable
// annotations off. Nothing else.
//
#nullable disable
using System;

namespace ChipSharp.Simulators.Renode.Peripherals.Bus
{
    [Flags]
    public enum AllowedTranslation
    {
        ByteToWord = 1 << 0,
        ByteToDoubleWord = 1 << 1,
        ByteToQuadWord = 1 << 2,
        WordToByte = 1 << 3,
        WordToDoubleWord = 1 << 4,
        WordToQuadWord = 1 << 5,
        DoubleWordToByte = 1 << 6,
        DoubleWordToWord = 1 << 7,
        DoubleWordToQuadWord = 1 << 8,
        QuadWordToByte = 1 << 9,
        QuadWordToWord = 1 << 10,
        QuadWordToDoubleWord = 1 << 11,
    }
}