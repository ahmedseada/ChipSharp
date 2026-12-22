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
// Ported to C# from renode-infrastructure src/Emulator/Main/Logging/LogLevel.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace; nullable
// annotations off; the five levels, their order and NumericLevel kept, with comparison operators; no parsing, colours
// or the list of levels (the monitor's).
//
#nullable disable
using System;

namespace ChipSharp.Simulators.Renode.Logging
{
    public sealed class LogLevel : IEquatable<LogLevel>, IComparable<LogLevel>
    {
        public static readonly LogLevel Noisy = new LogLevel(Level.Noisy);
        public static readonly LogLevel Debug = new LogLevel(Level.Debug);
        public static readonly LogLevel Info = new LogLevel(Level.Info);
        public static readonly LogLevel Warning = new LogLevel(Level.Warning);
        public static readonly LogLevel Error = new LogLevel(Level.Error);

        public static bool operator <(LogLevel a, LogLevel b) => a.CompareTo(b) < 0;

        public static bool operator >(LogLevel a, LogLevel b) => a.CompareTo(b) > 0;

        public static bool operator <=(LogLevel a, LogLevel b) => a.CompareTo(b) <= 0;

        public static bool operator >=(LogLevel a, LogLevel b) => a.CompareTo(b) >= 0;

        public override string ToString()
        {
            return type.ToString().ToUpperInvariant();
        }

        public override bool Equals(object obj)
        {
            return obj is LogLevel log && Equals(log);
        }

        public override int GetHashCode()
        {
            return type.GetHashCode();
        }

        public bool Equals(LogLevel other)
        {
            return other != null && type == other.type;
        }

        public int CompareTo(LogLevel other)
        {
            return type.CompareTo(other.type);
        }

        public int NumericLevel { get; private set; }

        private LogLevel(Level type)
        {
            this.type = type;
            NumericLevel = (int)type;
        }

        private readonly Level type;

        private enum Level
        {
            Noisy = -1,
            Debug = 0,
            Info = 1,
            Warning = 2,
            Error = 3,
        }
    }
}
