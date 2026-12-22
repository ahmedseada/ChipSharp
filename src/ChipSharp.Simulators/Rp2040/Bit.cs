// Ported to C# from wokwi/rp2040js src/utils/bit.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: the module's three functions are the static class Bits' (bit is
// Bits.Bit, s32 Bits.S32, u32 Bits.U32), taking JavaScript's numbers as doubles and converting them as its | 0 and
// >>> 0 do (Rp2.Js). Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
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

using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>rp2040js's bit helpers.</summary>
public static class Bits
{
    /// <summary>bit(n): <c>1 &lt;&lt; n</c>.</summary>
    public static int Bit(double n) => Js.ShiftLeft(1, n);

    /// <summary>s32(n): <c>n | 0</c>, the number as a signed 32-bit integer.</summary>
    public static int S32(double n) => Js.ToInt32(n);

    /// <summary>u32(n): <c>n &gt;&gt;&gt; 0</c>, the number as an unsigned 32-bit integer.</summary>
    public static uint U32(double n) => Js.ToUint32(n);
}
