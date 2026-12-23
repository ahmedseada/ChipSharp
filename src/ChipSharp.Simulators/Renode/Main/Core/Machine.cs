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
// Ported to C# from renode-infrastructure src/Emulator/Main/Core/Machine.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: only ScheduleAction, the two
// ObtainManagedThread and ManagedThreadWrappingClockEntry are ported (as they are; ScheduleAction's request that the
// running CPU return from its block goes through the chip's clock source, ChipClockSource.RequestReturn); the rest of the class is ChipSharp's: the machine of a chip (SimulatedChip), its clock
// source a ChipClockSource, its bus a SystemBus, RequestReset and Pause raised as events (ResetRequested,
// PauseRequested) for the chip, RegisterAsAChildOf and UnregisterAsAChildOf kept as a list of who is whose child
// (Children); nullable annotations off.
//
#nullable disable
using System;
using System.Collections.Generic;

using ChipSharp.Simulators.Renode.Core.Structure;
using ChipSharp.Simulators.Renode.Exceptions;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Time;

namespace ChipSharp.Simulators.Renode.Core
{
    // The machine of a chip: its clock source runs on the chip's time (ChipClockSource), its system bus is the little
    // the models ask of one (SystemBus), and a reset or a pause the models request goes to the chip (ResetRequested,
    // PauseRequested). ScheduleAction and the managed threads are Renode's, ported: both are clock entries.
    public sealed class Machine : IMachine
    {
        public Machine(SimulatedChip chip)
        {
            Chip = chip ?? throw new ArgumentNullException(nameof(chip));
            clockSource = new ChipClockSource(chip);
            systemBus = new SystemBus();
        }

        public IManagedThread ObtainManagedThread(Action action, uint frequency, string name = "managed thread", IEmulationElement owner = null, Func<bool> stopCondition = null)
        {
            if(frequency == 0)
            {
                throw new RecoverableException("Frequency must be higher than zero");
            }
            return new ManagedThreadWrappingClockEntry(this, action, frequency, name, owner, stopCondition);
        }

        public IManagedThread ObtainManagedThread(Action action, TimeInterval period, string name = "managed thread", IEmulationElement owner = null, Func<bool> stopCondition = null)
        {
            return new ManagedThreadWrappingClockEntry(this, action, period, name, owner, stopCondition);
        }

        public IBusController GetSystemBus(IBusPeripheral peripheral) => systemBus;

        public void ScheduleAction(TimeInterval delay, Action<TimeInterval> action, string name = null)
        {
            // Renode first has the current CPU report its time (SyncTime)
            // Kept from Renode: the action is given the time it was scheduled (currentTime), not the time it runs, and a delay
            // of 0 runs it at once (AddClockEntry with a period of 0).
            systemBus.CurrentCPU?.SyncTime();
            var currentTime = ElapsedVirtualTime;
            var startTime = currentTime + delay;

            // We can't do this in 1 assignment because we need to refer to clockEntryHandler
            // within the body of the lambda
            Action clockEntryHandler = null;
            clockEntryHandler = () =>
            {
                this.Log(LogLevel.Noisy, "{0}: Executing action scheduled at {1} (current time: {2})", name ?? "unnamed", startTime, currentTime);
                action(currentTime);
                if(!ClockSource.TryRemoveClockEntry(clockEntryHandler))
                {
                    this.Log(LogLevel.Error, "{0}: Failed to remove clock entry after running scheduled action", name ?? "unnamed");
                }
            };

            ClockSource.AddClockEntry(new ClockEntry(delay.Ticks, (long)TimeInterval.TicksPerSecond, clockEntryHandler, this, name, workMode: WorkMode.OneShot));

            // ask CPU to return to C# to recalculate internal timers and make the scheduled action trigger as soon as possible
            clockSource.RequestReturn();
        }

        public void RegisterAsAChildOf(IPeripheral peripheralParent, IPeripheral peripheralChild, IRegistrationPoint registrationPoint)
        {
            // Renode adds the child to the machine's tree of peripherals (its name, the monitor, the machine's reset);
            // here the machine only keeps who is whose: a chip resets and names its peripherals itself
            children.Add((peripheralParent, peripheralChild, registrationPoint));
        }

        public void UnregisterAsAChildOf(IPeripheral peripheralParent, IPeripheral peripheralChild)
        {
            children.RemoveAll(x => ReferenceEquals(x.Parent, peripheralParent) && ReferenceEquals(x.Child, peripheralChild));
        }

        public void RequestReset()
        {
            ResetRequested?.Invoke();
        }

        public void Pause()
        {
            PauseRequested?.Invoke();
        }

        /// <summary>The chip whose time the machine runs on.</summary>
        public SimulatedChip Chip { get; }

        public IClockSource ClockSource => clockSource;

        public IBusController SystemBus => systemBus;

        /// <summary>The bus, as its own type: the chip tells it its CPU and the CPU's accesses.</summary>
        public SystemBus Bus => systemBus;

        public TimeInterval ElapsedVirtualTime => clockSource.CurrentValue;

        /// <summary>The peripherals registered under others (an I2C device under its controller), in that order.</summary>
        public IReadOnlyList<(IPeripheral Parent, IPeripheral Child, IRegistrationPoint RegistrationPoint)> Children => children;

        /// <summary>A model asked for the machine's reset (Renode resets the whole machine).</summary>
        public event Action ResetRequested;

        /// <summary>A model asked for the emulation to pause (the NVIC's PauseInsteadOfReset).</summary>
        public event Action PauseRequested;

        private readonly ChipClockSource clockSource;
        private readonly SystemBus systemBus;
        private readonly List<(IPeripheral Parent, IPeripheral Child, IRegistrationPoint RegistrationPoint)> children = new List<(IPeripheral, IPeripheral, IRegistrationPoint)>();

        private class ManagedThreadWrappingClockEntry : IManagedThread
        {
            public ManagedThreadWrappingClockEntry(IMachine machine, Action action, uint frequency, string name, IEmulationElement owner, Func<bool> stopCondition = null)
                : this(machine, action, stopCondition)
            {
                machine.ClockSource.AddClockEntry(new ClockEntry(1, frequency, this.action, owner ?? machine, name, enabled: false));
            }

            public ManagedThreadWrappingClockEntry(IMachine machine, Action action, TimeInterval period, string name, IEmulationElement owner, Func<bool> stopCondition = null)
                : this(machine, action, stopCondition)
            {
                machine.ClockSource.AddClockEntry(new ClockEntry(period.Ticks, (long)TimeInterval.TicksPerSecond, this.action, owner ?? machine, name, enabled: false));
            }

            public void Dispose()
            {
                machine.ClockSource.TryRemoveClockEntry(action);
            }

            public void Start()
            {
                machine.ClockSource.ExchangeClockEntryWith(
                    action, x => x.With(enabled: true));
            }

            public void StartDelayed(TimeInterval delay)
            {
                Action<TimeInterval> startThread = ts =>
                {
                    Start();

                    // Let's have the first action run precisely at the specified time.
                    action();
                };
                var name = machine.ClockSource.GetClockEntry(action).LocalName;
                machine.ScheduleAction(delay, startThread, name);
            }

            public void Stop()
            {
                machine.ClockSource.ExchangeClockEntryWith(action, x => x.With(enabled: false));
            }

            public void Restart()
            {
                machine.ClockSource.ExchangeClockEntryWith(action, x => x.With(enabled: true, value: x.Direction == Direction.Ascending ? 0 : x.Period));
            }

            public uint Frequency
            {
                get => (uint)machine.ClockSource.GetClockEntry(action).Frequency;
                set => machine.ClockSource.ExchangeClockEntryWith(action, entry => entry.With(frequency: value));
            }

            public TimeInterval Period
            {
                get
                {
                    var entry = machine.ClockSource.GetClockEntry(action);
                    return TimeInterval.FromTicks(entry.Period * TimeInterval.TicksPerSecond / entry.Frequency);
                }
                set => machine.ClockSource.ExchangeClockEntryWith(action, entry => entry.With(period: value.Ticks, frequency: TimeInterval.TicksPerSecond));
            }

            private ManagedThreadWrappingClockEntry(IMachine machine, Action action, Func<bool> stopCondition = null)
            {
                this.action = () =>
                {
                    if(stopCondition?.Invoke() ?? false)
                    {
                        Stop();
                    }
                    else
                    {
                        action();
                    }
                };
                this.machine = machine;
            }

            private readonly Action action;
            private readonly IMachine machine;
        }
    }
}
