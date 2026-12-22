//
// Copyright (c) 2010-2020 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Utilities/IntegerRankExtensions.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//

#nullable disable

using System;

namespace ChipSharp.Simulators.Renode.Utilities
{
    public enum Rank
    {
        Units = 1,
        Tens = 10
    }

    public static class IntegerRankExtensions
    {
        public static int ReadRank(this int value, Rank rank)
        {
            switch(rank)
            {
            case Rank.Tens:
                return (value / 10) % 10;
            case Rank.Units:
                return value % 10;
            default:
                throw new ArgumentException($"Unsupported rank: {rank}");
            }
        }

        // Returns 'current' with updated tens or units
        public static int WithUpdatedRank(this int current, int value, Rank rank)
        {
            if(value < 0 || value > 9)
            {
                throw new ArgumentException($"Expected a single-digit value, but got: {value}");
            }

            switch(rank)
            {
            case Rank.Tens:
                return current + 10 * (value - current.ReadRank(Rank.Tens));
            case Rank.Units:
                return current + (value - current.ReadRank(Rank.Units));
            default:
                throw new ArgumentException($"Unsupported rank: {rank}");
            }
        }
    }
}
