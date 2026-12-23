// The framework differential's peripheral (tools/chipsim-diff/renode/README.md): Renode 1.17.1 compiles it (include
// @FrameworkProbe.cs) against Antmicro's framework, and the runner (cs/) against chipsim's port, with CHIPSHARP defined.
// Every callback writes to a trace that TakeTrace returns, with the clock source's time for the timers'.
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

#if CHIPSHARP
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.Structure.Registers;
using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Peripherals.Timers;
using ChipSharp.Simulators.Renode.Time;
#else
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;
#endif

#if CHIPSHARP
namespace ChipSharp.Simulators.Renode.Peripherals.Miscellaneous
#else
namespace Antmicro.Renode.Peripherals.Miscellaneous
#endif
{
    public class FrameworkProbe : BasicDoubleWordPeripheral, IKnownSize, IGPIOReceiver
    {
        public FrameworkProbe(IMachine machine) : base(machine)
        {
            Registers.Modes.Define(this, 0x0A5A3C70)
                .WithValueField(0, 4, readCallback: (o, n) => L($"a:r:{o}:{n}"), writeCallback: (o, n) => L($"a:w:{o}:{n}"), changeCallback: (o, n) => L($"a:c:{o}:{n}"), name: "a")
                .WithFlag(4, FieldMode.Read | FieldMode.WriteOneToClear, writeCallback: (o, n) => L($"b:w:{o}:{n}"), changeCallback: (o, n) => L($"b:c:{o}:{n}"), name: "w1c")
                .WithFlag(5, FieldMode.Read | FieldMode.WriteZeroToClear, changeCallback: (o, n) => L($"c:c:{o}:{n}"), name: "w0c")
                .WithFlag(6, FieldMode.ReadToClear, readCallback: (o, n) => L($"d:r:{o}:{n}"), changeCallback: (o, n) => L($"d:c:{o}:{n}"), name: "rtc")
                .WithFlag(7, FieldMode.Read | FieldMode.Set, changeCallback: (o, n) => L($"e:c:{o}:{n}"), name: "set")
                .WithFlag(8, FieldMode.Read | FieldMode.WriteOneToToggle, changeCallback: (o, n) => L($"f:c:{o}:{n}"), name: "w1t")
                .WithFlag(9, FieldMode.Read | FieldMode.WriteZeroToSet, changeCallback: (o, n) => L($"g:c:{o}:{n}"), name: "w0s")
                .WithFlag(10, FieldMode.Read | FieldMode.WriteZeroToToggle, changeCallback: (o, n) => L($"h:c:{o}:{n}"), name: "w0t")
                .WithFlag(11, FieldMode.Read | FieldMode.WriteToClear, changeCallback: (o, n) => L($"i:c:{o}:{n}"), name: "wtc")
                .WithFlag(12, FieldMode.Read | FieldMode.WriteToSet, changeCallback: (o, n) => L($"j:c:{o}:{n}"), name: "wts")
                .WithFlag(13, FieldMode.ReadToSet, changeCallback: (o, n) => L($"k:c:{o}:{n}"), name: "rts")
                .WithFlag(14, FieldMode.Read, valueProviderCallback: _ => provided, name: "ro")
                .WithReservedBits(15, 1)
                .WithValueField(16, 4, FieldMode.Write, writeCallback: (o, n) => L($"wo:w:{o}:{n}"), name: "wo")
                .WithTag("TAG", 20, 4)
                .WithReservedBits(24, 4)
                .WithEnumField<DoubleWordRegister, Mode>(28, 4, out mode, writeCallback: (o, n) => L($"m:w:{o}:{n}"), changeCallback: (o, n) => L($"m:c:{o}:{n}"), name: "mode")
                .WithBeforeReadCallback(v => L($"R:br:{v:X}"))
                .WithReadCallback((o, n) => L($"R:r:{o:X}:{n:X}"))
                .WithWriteCallback((o, n) => L($"R:w:{o:X}:{n:X}"))
                .WithChangeCallback((o, n) => L($"R:c:{o:X}:{n:X}"));

            Registers.Arrays.Define(this)
                .WithValueFields(0, 4, 4, writeCallback: (i, o, n) => L($"vf{i}:w:{o}:{n}"), valueProviderCallback: (i, v) => i == 3 ? (ulong)(i + counter) : v, name: "vf")
                .WithFlags(16, 4, FieldMode.Read | FieldMode.WriteOneToClear, changeCallback: (i, o, n) => L($"fl{i}:c:{o}:{n}"), name: "fl")
                .WithEnumFields<DoubleWordRegister, Mode>(24, 2, 4, changeCallback: (i, o, n) => L($"ef{i}:c:{o}:{n}"), name: "ef");

            RegistersCollection.AddConditionalRegister((long)Registers.Conditional, new DoubleWordRegister(this, 0x11).WithValueField(0, 32, name: "c0"), () => !select.Value);
            RegistersCollection.AddConditionalRegister((long)Registers.Conditional, new DoubleWordRegister(this, 0x22).WithValueField(0, 16, name: "c1"), () => select.Value);

            Registers.Control.Define(this)
                .WithFlag(0, out select, name: "select")
                .WithFlag(1, out writable, name: "writable")
                .WithValueField(8, 8, writeCallback: (_, v) => counter = (uint)v, valueProviderCallback: _ => counter, name: "counter")
                .WithFlag(31, writeCallback: (_, v) => { if(v) { RegistersCollection.Reset(); L("reset"); } }, name: "reset");

            Registers.Sticky.Define(this, 0xF0)
                .WithValueField(0, 8, softResettable: false, name: "sticky")
                .WithValueField(8, 8, name: "plain")
                .WithIgnoredBits(16, 16);

            Registers.Guarded.Define(this)
                .WithConditionallyWritableValueField(0, 8, out var guarded, () => writable.Value, changeCallback: (o, n) => L($"gv:c:{o}:{n}"), name: "guarded")
                .WithConditionallyWritableFlag(8, out var guardedFlag, () => writable.Value, name: "guardedFlag");

            lt = new LimitTimer(machine.ClockSource, 1000000, this, "lt", limit: 1000, direction: Direction.Descending, enabled: false, eventEnabled: true);
            lt.LimitReached += () => L($"LT@{Now}:{lt.Value}");
            ct = new ComparingTimer(machine.ClockSource, 32768, this, "ct", limit: 0xFFFFFFFF, compare: 500, enabled: false, eventEnabled: true);
            ct.CompareReached += () => L($"CT@{Now}:{ct.Value}");

            gpio = new GPIO();
            gpio.Connect(this, 1);
            gpio.AddStateChangedHook(v => L($"hook:{v}"));
            combined = new CombinedInput(3);
            combined.OutputLine.Connect(this, 9);
        }

        public override void Reset()
        {
            base.Reset();
        }

        public void OnGPIO(int number, bool value)
        {
            L($"rx{number}:{value}");
        }

        public string TakeTrace()
        {
            var s = "<" + string.Join(" ", trace) + ">";
            trace.Clear();
            return s;
        }

        public void Provide(bool value)
        {
            provided = value;
        }

        public string Fields()
        {
            return $"mode={mode.Value} select={select.Value} writable={writable.Value} counter={counter}";
        }

        public void LtEnable(bool v) { lt.Enabled = v; }
        public void LtLimit(ulong v) { lt.Limit = v; }
        public void LtValue(ulong v) { lt.Value = v; }
        public void LtDivider(ulong v) { lt.Divider = v; }
        public void LtFrequency(ulong v) { lt.Frequency = v; }
        public void LtOneShot(bool v) { lt.Mode = v ? WorkMode.OneShot : WorkMode.Periodic; }
        public void LtDescending(bool v) { lt.Direction = v ? Direction.Descending : Direction.Ascending; }
        public void LtAutoUpdate(bool v) { lt.AutoUpdate = v; }
        public void LtEvent(bool v) { lt.EventEnabled = v; }
        public void LtClear() { lt.ClearInterrupt(); }
        public void LtReset() { lt.Reset(); }
        public void LtResetValue() { lt.ResetValue(); }
        public string LtRead() { return $"v={lt.Value} lim={lt.Limit} en={lt.Enabled} raw={lt.RawInterrupt} irq={lt.Interrupt} dir={lt.Direction} mode={lt.Mode} div={lt.Divider}"; }
        public string LtStep(ulong inc, ulong dec) { var a = lt.Increment(inc); var b = lt.Decrement(dec); return $"inc={a} dec={b} v={lt.Value}"; }

        public void CtEnable(bool v) { ct.Enabled = v; }
        public void CtCompare(ulong v) { ct.Compare = v; }
        public void CtValue(ulong v) { ct.Value = v; }
        public void CtDivider(ulong v) { ct.Divider = v; }
        public string CtRead() { return $"v={ct.Value} cmp={ct.Compare} en={ct.Enabled}"; }

        public void Schedule(ulong ns)
        {
            machine.ScheduleAction(TimeInterval.FromNanoseconds(ns), t => L($"SA@{Now}:{t.Ticks}"));
        }

        public void ThreadCreate(ulong periodNs, ulong stopAfter)
        {
            thread?.Dispose();
            runs = 0;
            thread = machine.ObtainManagedThread(() => { runs++; L($"MT@{Now}:{runs}"); }, TimeInterval.FromNanoseconds(periodNs), "mt", this, () => stopAfter != 0 && runs >= stopAfter);
        }

        public void ThreadCreateHz(ulong hz)
        {
            thread?.Dispose();
            runs = 0;
            thread = machine.ObtainManagedThread(() => { runs++; L($"MT@{Now}:{runs}"); }, (uint)hz, "mt", this, null);
        }

        public void ThreadStart() { thread.Start(); }
        public void ThreadRestart() { thread.Restart(); }
        public void ThreadStop() { thread.Stop(); }
        public void ThreadDelayed(ulong ns) { thread.StartDelayed(TimeInterval.FromNanoseconds(ns)); }
        public string ThreadRead() { return $"period={thread.Period.Ticks} freq={thread.Frequency}"; }

        public void GpioSet(bool v) { gpio.Set(v); }
        public void GpioBlink() { gpio.Blink(); }
        public void GpioToggle() { gpio.Toggle(); }
        public string GpioRead() { return $"set={gpio.IsSet} connected={gpio.IsConnected} endpoints={gpio.Endpoints.Count}"; }
        public void CombinedSet(int n, bool v) { combined.OnGPIO(n, v); }
        public string CombinedRead() { return $"out={combined.OutputLine.IsSet}"; }
        public void CombinedReset() { combined.Reset(); }

        public long Size => 0x100;

        private ulong Now => machine.ClockSource.CurrentValue.Ticks;

        private void L(string s)
        {
            trace.Add(s);
        }

        private bool provided;
        private uint counter;
        private ulong runs;
        private IManagedThread thread;
        private readonly IEnumRegisterField<Mode> mode;
        private readonly IFlagRegisterField select;
        private readonly IFlagRegisterField writable;
        private readonly LimitTimer lt;
        private readonly ComparingTimer ct;
        private readonly GPIO gpio;
        private readonly CombinedInput combined;
        private readonly List<string> trace = new List<string>();

        private enum Mode
        {
            Zero = 0,
            One = 1,
            Two = 2,
            Twelve = 12,
        }

        private enum Registers
        {
            Modes = 0x00,
            Arrays = 0x04,
            Conditional = 0x08,
            Control = 0x0C,
            Sticky = 0x10,
            Guarded = 0x14,
        }
    }
}
