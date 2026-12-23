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
// Ported to C# from renode-infrastructure src/Emulator/Main/Time/ClockEntry.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//
#nullable disable
using System;

using ChipSharp.Simulators.Renode.Utilities;

namespace ChipSharp.Simulators.Renode.Time
{
    public struct ClockEntry
    {
        public ClockEntry(ulong period, ulong frequency, Action handler, IEmulationElement owner, string localName, bool enabled = true, Direction direction = Direction.Ascending, WorkMode workMode = WorkMode.Periodic, ulong step = 1, bool clocked = true) : this()
        {
            this.Value = direction == Direction.Ascending ? 0 : period;
            this.Frequency = frequency;
            this.Step = step;
            this.Period = period;
            this.Handler = handler;
            this.Enabled = enabled;
            this.Direction = direction;
            this.WorkMode = workMode;
            this.Owner = owner;
            this.LocalName = localName;
            this.Ratio = FrequencyToRatio(Step * Frequency);
            this.ValueResiduum = Fraction.Zero;
            this.Clocked = clocked;
        }

        public ClockEntry With(ulong? period = null, ulong? frequency = null, Action handler = null, bool? enabled = null,
            ulong? value = null, Direction? direction = null, WorkMode? workMode = null, ulong? step = null, bool? clocked = null)
        {
            var result = new ClockEntry(
                period ?? Period,
                frequency ?? Frequency,
                handler ?? Handler,
                Owner,
                LocalName,
                enabled ?? Enabled,
                direction ?? Direction,
                workMode ?? WorkMode,
                step ?? Step,
                clocked ?? Clocked);

            result.Value = value ?? Value;
            result.ValueResiduum = frequency != null ? Fraction.Zero : ValueResiduum;
            return result;
        }

        public ulong Value;
        public Fraction ValueResiduum;

        public ulong Period { get; }

        public Action Handler { get; }

        /// <summary>
        /// Soft property for an internally driven, low-level state of a clock entry.
        /// If true, this marks an intent of this clock entry to participate 
        /// in clock source time management tasks. If <see cref="Clocked"/> is set,
        /// <see cref="Value"/> is updated as part of time progress.
        /// </summary>
        /// <seealso cref="Clocked"/>
        public bool Enabled { get; }

        /// <summary>
        /// Hard property for externally driven, high-level state of a clock entry.
        /// It's a clock gating feature and corresponds to physically stopping a clock pulse.
        /// </summary>
        /// <seealso cref="Enabled"/>
        public bool Clocked { get; }

        public Direction Direction { get; }

        public WorkMode WorkMode { get; }

        public IEmulationElement Owner { get; }

        public string LocalName { get; }

        public ulong Step { get; }

        public ulong Frequency { get; }

        // Ratio - i.e. how many emulator ticks are needed for this clock entry tick
        public Fraction Ratio { get; }

        private static Fraction FrequencyToRatio(ulong desiredFrequency)
        {
            var maxHz = TimeInterval.TicksPerSecond;
            return new Fraction(desiredFrequency, maxHz);
        }
    }
}