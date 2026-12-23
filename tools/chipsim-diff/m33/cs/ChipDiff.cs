// The chip-level differential, the C# side of js/chip.mjs: chipsim's RP2350 from reset through the A2 boot ROM and the
// program, set up as run.mjs sets it up, each core's state after every instruction, the SIO's and every event traced as
// js/chip.mjs traces rp2350js's. Two private members are reached by reflection, as the Node side reaches rp2350js's:
// each core's Chip, set to the tracing bus between the core and the chip, and the SIO's FIFOs, read.
using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using System.Text;
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;
using ChipSharp.Simulators.Rp2350;
using GPIOPin = ChipSharp.Simulators.Rp2350.GPIOPin;
using GPIOPinState = ChipSharp.Simulators.Rp2350.GPIOPinState;
using IPeripheral = ChipSharp.Simulators.Rp2350.IPeripheral;

namespace M33Diff;

internal static class ChipDiff
{
    public static int Run(string[] args)
    {
        var argv = args;
        if (argv.Length < 2)
        {
            Console.Error.WriteLine("usage: m33diff chip <image.uf2> <out.txt> [js/chip.mjs's options]");
            return 2;
        }

        var image = argv[0];
        var outPath = argv[1];
        var mode = "inst";
        var entry = false;
        long max = long.MaxValue;
        double ms = 1000;
        long chk = 1000;
        long from = -1, to = -1;
        var inputs = new List<(int Pin, bool High, double? At)>();
        var sends = new List<(int Port, List<uint> Bytes, double? At)>();
        var adcs = new List<(int Input, double Reading, double? At)>();
        static List<uint> Unescape(string text)
        {
            var bytes = new List<uint>();
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\\' || i + 1 == text.Length) { foreach (var b in Encoding.UTF8.GetBytes(text[i].ToString())) bytes.Add(b); continue; }
                var next = text[++i];
                switch (next)
                {
                    case 'r': bytes.Add(0x0d); break;
                    case 'n': bytes.Add(0x0a); break;
                    case 't': bytes.Add(0x09); break;
                    case '\\': bytes.Add(0x5c); break;
                    default: bytes.Add(Convert.ToUInt32(text.Substring(i + 1, 2), 16)); i += 2; break;
                }
            }
            return bytes;
        }
        for (var i = 2; i < argv.Length; i++)
        {
            var a = argv[i];
            switch (a)
            {
                case "--mode": mode = argv[++i]; break;
                case "--entry": entry = true; break;
                case "--max": max = long.Parse(argv[++i], CultureInfo.InvariantCulture); break;
                case "--ms": ms = double.Parse(argv[++i], CultureInfo.InvariantCulture); break;
                case "--chk": chk = long.Parse(argv[++i], CultureInfo.InvariantCulture); break;
                case "--from": from = long.Parse(argv[++i], CultureInfo.InvariantCulture); break;
                case "--to": to = long.Parse(argv[++i], CultureInfo.InvariantCulture); break;
                case "--adcset":
                {
                    var m = System.Text.RegularExpressions.Regex.Match(argv[++i], @"^(\d+)=(\d+)(?:@(\d+(?:\.\d+)?)ms)?$");
                    adcs.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                        m.Groups[3].Success ? double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : null));
                    break;
                }
                case "--input":
                {
                    var m = System.Text.RegularExpressions.Regex.Match(argv[++i], @"^(\d+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?$");
                    inputs.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value == "high",
                        m.Groups[3].Success ? double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : null));
                    break;
                }
                case "--send":
                {
                    var m = System.Text.RegularExpressions.Regex.Match(argv[++i], @"^([01])=(.*?)(?:@(\d+(?:\.\d+)?)ms)?$", System.Text.RegularExpressions.RegexOptions.Singleline);
                    sends.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), Unescape(m.Groups[2].Value),
                        m.Groups[3].Success ? double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : null));
                    break;
                }
                default: throw new ArgumentException("bad arg " + a);
            }
        }

        // the boot ROM rp2350js embeds, found as chipsim finds it: CHIPSHARP_RP2350_BOOTROM, else setup's rp2350-bootrom
        var bootBytes = Rp2350BootRom.Load(Environment.GetEnvironmentVariable, out var missing);
        if (bootBytes is null)
        {
            Console.Error.WriteLine(missing);
            return 2;
        }

        var T = new ChipTrace(from, to);
        var bootWords = new uint[bootBytes.Length / 4];
        for (var i = 0; i < bootWords.Length; i++) bootWords[i] = BinaryPrimitives.ReadUInt32LittleEndian(bootBytes.AsSpan(i * 4));
        var mcu = new RP2350(new RP2350Options { Bootrom = bootWords });
        var clock = mcu.Clock;
        mcu.Logger = new CaptureLogger(T);
        mcu.ConsoleWarn = new CaptureWriter(T);

        {
            var data = File.ReadAllBytes(image);
            for (var at = 0; at + 512 <= data.Length; at += 512)
            {
                var address = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 12));
                var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 16));
                data.AsSpan(at + 32, size).CopyTo(mcu.Flash.AsSpan((int)(address - 0x10000000)));
            }
        }

        mcu.Peripherals[0x40048] = new AnsweredBlock(new() { [0x04] = 0x80001000 });
        mcu.Peripherals[0x40058] = new AnsweredBlock(new() { [0x00] = 0x80000000 });
        mcu.Peripherals[0x40108] = new AnsweredBlock(new());
        {
            var ppb = mcu.Ppb;
            static uint Moved(uint offset) => offset >= 0xe400 && offset <= 0xe43f ? offset + 0x100
                : offset >= 0xe010 && offset <= 0xe01f ? offset + 0x10 : offset;
            ppb.ReplacedReadUint32ViaCore = (offset, core) => ppb.ReadUint32ViaCore(Moved(offset), core);
            ppb.ReplacedWriteUint32ViaCore = (offset, value, core) => ppb.WriteUint32ViaCore(Moved(offset), value, core);
        }

        var tracer = new TracingChip(mcu);
        var chipField = typeof(CortexM33Core).GetField("<Chip>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var c in mcu.Core) chipField.SetValue(c, tracer);

        mcu.Reset();
        if (entry)
        {
            mcu.Ppb.CoreState[0].Vtor = 0x10000000;
            mcu.Core[0].Reset(true);
            if (mcu.ReadUint32(0x10000080) != 0)
            {
                mcu.Ppb.CoreState[1].Vtor = 0x10000080;
                mcu.Core[1].Reset(true);
            }
        }

        T.Event($"reset ns={ChipTrace.D(clock.Nanos)}");

        const int PIN_COUNT = 30;
        var driven = new HashSet<int>();
        for (var index = 0; index < mcu.Gpio.Length; index++)
        {
            var pin = mcu.Gpio[index];
            var idx = index;
            pin.AddListener((state, old) => T.Event($"gpio {idx} {(int)state} {(int)old} ns={ChipTrace.D(clock.Nanos)}"));
            if (index < PIN_COUNT)
            {
                pin.AddListener((state, _) =>
                {
                    if (!driven.Contains(idx) && (state == GPIOPinState.Input || state == GPIOPinState.InputPullUp
                        || state == GPIOPinState.InputPullDown))
                    {
                        pin.SetInputValue(state == GPIOPinState.InputPullUp);
                    }
                });
            }
        }

        for (var index = 0; index < mcu.Qspi.Length; index++)
        {
            var idx = index;
            mcu.Qspi[index].AddListener((state, old) => T.Event($"qspi {idx} {(int)state} {(int)old}"));
        }

        for (var port = 0; port < 2; port++)
        {
            var p = port;
            mcu.Uart[port].OnByte = value => T.Event($"uart {p} {value} ns={ChipTrace.D(clock.Nanos)}");
            mcu.Uart[port].OnBaudRateChange = baud => T.Event($"baud {p} {ChipTrace.D(baud)}");
        }

        foreach (var (pin, high, at) in inputs)
        {
            if (at is null)
            {
                driven.Add(pin);
                mcu.Gpio[pin].SetInputValue(high);
            }
            else
            {
                var p = pin;
                var h = high;
                clock.CreateAlarm(() =>
                {
                    T.Event($"input {p} {(h ? "true" : "false")} ns={ChipTrace.D(clock.Nanos)}");
                    driven.Add(p);
                    mcu.Gpio[p].SetInputValue(h);
                }).Schedule(at.Value * 1e6);
            }
        }

        for (var port = 0; port < 2; port++)
        {
            var queue = new Queue<(int Port, List<uint> Bytes, double? At)>(sends.Where(x => x.Port == port));
            if (queue.Count == 0) continue;
            var uart = mcu.Uart[port];
            var p = port;
            List<uint>? send = null;
            var next = 0;
            IAlarm alarm = null!;
            alarm = clock.CreateAlarm(() =>
            {
                if (send is null) { send = queue.Dequeue().Bytes; next = 0; T.Event($"send {p} ns={ChipTrace.D(clock.Nanos)}"); }
                if (next < send.Count) uart.FeedByte(send[next++]);
                var baud = uart.BaudRate;
                if (baud == 0 || double.IsNaN(baud)) baud = 115200;
                var byteNanos = (10 * 1e9) / baud;
                if (next < send.Count) alarm.Schedule(byteNanos);
                else if (queue.Count > 0) { send = null; alarm.Schedule(Math.Max(byteNanos, (queue.Peek().At ?? 0) * 1e6 - clock.Nanos)); }
            });
            alarm.Schedule((queue.Peek().At ?? 0) * 1e6);
        }

        // run.mjs's startSerialAnalog: the temperature sensor's reading at 27 C, then each --adc (here --adcset, its reading)
        mcu.Adc.ChannelValues[4] = Math.Floor((0.706 / 3.3) * 4096 + 0.5);
        foreach (var (input, reading, at) in adcs)
        {
            if (at is null)
            {
                mcu.Adc.ChannelValues[input] = reading;
            }
            else
            {
                var inp = input;
                var rd = reading;
                clock.CreateAlarm(() =>
                {
                    T.Event($"adc {inp} {rd} ns={ChipTrace.D(clock.Nanos)}");
                    mcu.Adc.ChannelValues[inp] = rd;
                }).Schedule(at.Value * 1e6);
            }
        }

        uint? breakpoint = null;
        mcu.Core[0].OnBreak = code => breakpoint = code;
        mcu.Core[1].OnBreak = code => T.Event($"break1 {code}");

        var rxField = typeof(RP2350SIO).GetField("_rxFIFO", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var txField = typeof(RP2350SIO).GetField("_txFIFO", BindingFlags.NonPublic | BindingFlags.Instance)!;
        string SioState()
        {
            var sio = mcu.Sio;
            var parts = new List<string>
            {
                ChipTrace.H(sio.GpioValue), ChipTrace.H(sio.GpioOutputEnable), ChipTrace.H(sio.GpioHiValue), ChipTrace.H(sio.GpioHiOutputEnable),
                ChipTrace.H(sio.SpinLock), string.Join(",", ((FIFO)rxField.GetValue(sio)!).Items.Select(ChipTrace.H)),
                string.Join(",", ((FIFO)txField.GetValue(sio)!).Items.Select(ChipTrace.H)),
            };
            foreach (var sc in sio.SioCore)
            {
                parts.Add(string.Join(",", ChipTrace.H(Js(sc.DivDividend)), ChipTrace.H(Js(sc.DivDivisor)), ChipTrace.D(sc.DivQuotient),
                    ChipTrace.D(sc.DivRemainder), ChipTrace.H(sc.DivCSR), sc.ROE ? 1 : 0, sc.WOF ? 1 : 0));
                foreach (var it in new[] { sc.Interp0, sc.Interp1 })
                {
                    parts.Add(string.Join(",", ChipTrace.D(it.Accum0), ChipTrace.D(it.Accum1), ChipTrace.H(it.Base0), ChipTrace.H(it.Base1),
                        ChipTrace.H(it.Base2), ChipTrace.H(it.Ctrl0), ChipTrace.H(it.Ctrl1), ChipTrace.H(it.Result0), ChipTrace.H(it.Result1),
                        ChipTrace.H(it.Result2), ChipTrace.H(it.Smresult0), ChipTrace.H(it.Smresult1)));
                }
            }

            return string.Join(" ", parts);
        }

        static uint Js(long v) => unchecked((uint)v);

        long snaps = 0;
        var sb = new StringBuilder();
        void Snap(int c)
        {
            var core = mcu.Core[c];
            var regs = core.Regs;
            var st = mcu.Ppb.CoreState[c];
            sb.Clear();
            sb.Append('S').Append(c).Append(' ').Append(snaps).Append(' ');
            for (var i = 0; i < 16; i++) { if (i > 0) sb.Append(','); sb.Append(ChipTrace.H(regs.R[i])); }
            sb.Append(" x=").Append(ChipTrace.H(regs.Xpsr)).Append(" pm=").Append(regs.Primask).Append(" bp=").Append(regs.Basepri)
                .Append(" fm=").Append(regs.Faultmask).Append(" ct=").Append(regs.Control).Append(" msp=").Append(ChipTrace.H((uint)regs.Msp))
                .Append(" psp=").Append(ChipTrace.H((uint)regs.Psp)).Append(" fp=").Append(ChipTrace.H(regs.Fpscr)).Append(" s=");
            for (var i = 0; i < 32; i++)
            {
                var bits = BitConverter.SingleToUInt32Bits(regs.S[i]);
                sb.Append(bits == 0 ? "0" : ChipTrace.H(bits)).Append(',');
            }

            sb.Append(" cyc=").Append(((long)core.Cycles).ToString(CultureInfo.InvariantCulture)).Append(" w=").Append(core.Waiting ? 1 : 0)
                .Append(" ev=").Append(core.EventRegistered ? 1 : 0).Append(" nv=")
                .Append(string.Join(",", ChipTrace.H(st.NvicPending[0]), ChipTrace.H(st.NvicPending[1]), ChipTrace.H(st.NvicEnabled[0]),
                    ChipTrace.H(st.NvicEnabled[1]), ChipTrace.H(st.NvicActive[0]), ChipTrace.H(st.NvicActive[1]), st.PendingSystick ? 1 : 0,
                    st.PendingPendSV ? 1 : 0))
                .Append(" b=").Append(string.Join(";", tracer.Bus));
            tracer.Bus.Clear();
            T.Event(sb.ToString());
            T.Event("sio " + SioState());
            snaps++;
            if (snaps % chk == 0) T.Out.Add($"chk {snaps} {T.Index} {ChipTrace.H(T.Hash)}");
        }

        bool WakeForMaskedInterrupt(CortexM33Core core)
        {
            if (!core.Waiting || core.Regs.Primask == 0) return false;
            var state = mcu.Ppb.CoreState[0];
            var mask = core.Regs.Basepri & 0xe0;
            bool Above(long priority) => mask == 0 || (priority & 0xe0) < mask;
            var pending = state.PendingSystick && state.SystickIntEnable && Above(state.Shpr3 >> 24);
            for (var irq = 0; irq < 52 && !pending; irq++)
            {
                var bank = irq >> 5;
                var bit = 1u << (irq & 31);
                pending = (state.NvicPending[bank] & state.NvicEnabled[bank] & bit) != 0 && Above(state.NvicPriority[irq] << 4);
            }

            if (pending) core.Waiting = false;
            return pending;
        }

        bool NothingCanWake()
        {
            var state = mcu.Ppb.CoreState[0];
            return state.NvicEnabled[0] == 0 && state.NvicEnabled[1] == 0 && !(state.SystickIntEnable && state.SystickTimer.Enable);
        }

        var core0 = mcu.Core[0];
        var core1 = mcu.Core[1];
        var end = ms * 1e6;
        var booted = false;
        var reason = "time";
        long steps = 0;
        while (clock.Nanos < end)
        {
            if (snaps >= max) { reason = "max"; break; }
            if (core0.Waiting)
            {
                if (WakeForMaskedInterrupt(core0)) { T.Event("wake"); continue; }
                if (booted && NothingCanWake()) { reason = $"finished ipsr={core0.Regs.Xpsr & 0x1ff}"; break; }
                var nanos = clock.NanosToNextAlarm;
                if (nanos <= 0) { reason = "sleeps"; break; }
                clock.Tick(Math.Min(nanos, end - clock.Nanos));
                T.Event($"tick ns={ChipTrace.D(clock.Nanos)}");
                continue;
            }

            try
            {
                if (mode == "step")
                {
                    mcu.Step();
                    Snap(0);
                    Snap(1);
                }
                else
                {
                    mcu.CurrentCore = 0;
                    var elapsed = core0.ExecuteInstruction();
                    Snap(0);
                    mcu.CurrentCore = 1;
                    if (core1.Waiting)
                    {
                        if (core1.Cycles < core0.Cycles) core1.Cycles = core0.Cycles;
                    }
                    else
                    {
                        while (core1.Cycles < core0.Cycles)
                        {
                            core1.ExecuteInstruction();
                            Snap(1);
                        }
                    }

                    mcu.StepThings(elapsed);
                }
            }
            catch (InvalidOperationException e)
            {
                T.Event($"error {e.Message}");
                reason = "error";
                break;
            }

            steps++;
            T.Event($"ns={ChipTrace.D(clock.Nanos)}");
            if (!booted && core0.PC >= 0x10000000 && core0.PC < 0x14000000)
            {
                booted = true;
                T.Event($"booted {ChipTrace.H(core0.PC)}");
            }

            if (breakpoint is not null) { T.Event($"breakpoint {breakpoint}"); reason = "breakpoint"; break; }
        }

        T.Event($"end {reason} steps={steps} snaps={snaps}");
        T.Out.Add($"end {reason} steps={steps} snaps={snaps} events={T.Index} hash={ChipTrace.H(T.Hash)} booted={(booted ? "true" : "false")}");
        File.WriteAllText(outPath, string.Join("\n", T.Out) + "\n");
        return 0;
    }
}

// every event hashed (FNV-1a over its UTF-16 units and a newline), the lines in [from, to) kept, as js/chip.mjs's
internal sealed class ChipTrace(long from, long to)
{
    public List<string> Out { get; } = [];

    public long Index { get; private set; }

    public uint Hash { get; private set; } = 0x811c9dc5;

    public void Event(string line)
    {
        var h = Hash;
        foreach (var ch in line) h = (h ^ ch) * 16777619;
        h = (h ^ 10) * 16777619;
        Hash = h;
        if (Index >= from && Index < to) Out.Add($"{Index} {line}");
        Index++;
    }

    public static string H(uint v) => v.ToString("x8", CultureInfo.InvariantCulture);
    public static string D(double v) => BitConverter.DoubleToInt64Bits(v).ToString("x16", CultureInfo.InvariantCulture);
}

internal sealed class CaptureLogger(ChipTrace t) : ILogger
{
    public void Debug(string c, string m) => t.Event($"log debug [{c}] {m}");
    public void Info(string c, string m) => t.Event($"log info [{c}] {m}");
    public void Warn(string c, string m) => t.Event($"log warn [{c}] {m}");
    public void Error(string c, string m)
    {
        t.Event($"log error [{c}] {m}");
        throw new InvalidOperationException($"[{c}] {m}");
    }
}

internal sealed class CaptureWriter(ChipTrace t) : StringWriter
{
    public override void WriteLine(string? value) => t.Event($"console.warn {value}");
}

internal sealed class AnsweredBlock(Dictionary<uint, uint> always) : IPeripheral
{
    private readonly Dictionary<uint, uint> _registers = new();
    public bool ByteAddressable() => false;
    public uint ReadUint32(uint offset)
    {
        var register = offset & 0xfff;
        return _registers.GetValueOrDefault(register) | always.GetValueOrDefault(register);
    }
    public uint ReadUint32ViaCore(uint offset, int core) => ReadUint32(offset);
    public void WriteUint32(uint offset, long value) => _registers[offset & 0xfff] = unchecked((uint)value);
    public void WriteUint32ViaCore(uint offset, long value, int core) => WriteUint32(offset, value);
    public void WriteUint32Atomic(uint offset, long value, uint atomicType)
    {
        var before = ReadUint32(offset);
        var v = unchecked((uint)value);
        var after = atomicType switch { 0 => v, 1 => before ^ v, 2 => before | v, 3 => before & ~v, _ => v };
        WriteUint32(offset, after);
    }
}

internal sealed class TracingChip(RP2350 t) : IM33Chip
{
    public List<string> Bus { get; } = [];
    public string Identifier => t.Identifier;
    public ILogger Logger => t.Logger;
    public TextWriter ConsoleWarn => t.ConsoleWarn;
    public void LoadBootrom(uint[] bootromData) => t.LoadBootrom(bootromData);
    public string Disassembly => t.Disassembly;
    public void LoadDisassembly(string dis) => t.LoadDisassembly(dis);
    public void OnTrace(int coreNumber, uint pc, string tag) => t.OnTrace(coreNumber, pc, tag);
    public IReadOnlyList<CortexM33Core> Core => t.Core;
    public int CurrentCore { get => t.CurrentCore; set => t.CurrentCore = value; }
    public IReadOnlyList<GPIOPin> Qspi => t.Qspi;
    public IReadOnlyList<GPIOPin> Gpio => t.Gpio;
    public uint GpioValues(int startIndex) => t.GpioValues(startIndex);
    public bool GpioRawOutputValue(int index) => t.GpioRawOutputValue(index);
    public bool GpioRawOutputEnable(int index) => t.GpioRawOutputEnable(index);
    public void GpioInputValueHasBeenSet(int index) => t.GpioInputValueHasBeenSet(index);
    public void UpdatePioActiveLists() => t.UpdatePioActiveLists();
    public byte[] Flash => t.Flash;
    public byte[] Sram => t.Sram;
    public void InvalidateFlashDecode(uint address, int len) => t.InvalidateFlashDecode(address, len);
    public byte[] UsbDPRAM => t.UsbDPRAM;
    public double Cycles => t.Cycles;
    public double ClkSys => t.ClkSys;
    public double ClkPeri => t.ClkPeri;
    public double XoscFreq { get => t.XoscFreq; set => t.XoscFreq = value; }
    public double RoscFreq { get => t.RoscFreq; set => t.RoscFreq = value; }
    public double GetPllSysFrequency() => t.GetPllSysFrequency();
    public double GetPllUsbFrequency() => t.GetPllUsbFrequency();
    public void UpdateClocks() => t.UpdateClocks();
    public uint ReadUint32(uint a) { var v = t.ReadUint32(a); Bus.Add($"r4 {ChipTrace.H(a)} {ChipTrace.H(v)}"); return v; }
    public uint ReadUint16(uint a) { var v = t.ReadUint16(a); Bus.Add($"r2 {ChipTrace.H(a)} {ChipTrace.H(v)}"); return v; }
    public uint ReadUint8(uint a) { var v = t.ReadUint8(a); Bus.Add($"r1 {ChipTrace.H(a)} {ChipTrace.H(v)}"); return v; }
    public void WriteUint32(uint a, uint v) { Bus.Add($"w4 {ChipTrace.H(a)} {ChipTrace.H(v)}"); ((IRPChip)t).WriteUint32(a, v); }
    public void WriteUint8(uint a, uint v) { Bus.Add($"w1 {ChipTrace.H(a)} {ChipTrace.H(v)}"); t.WriteUint8(a, v); }
    public void WriteUint16(uint a, uint v) { Bus.Add($"w2 {ChipTrace.H(a)} {ChipTrace.H(v)}"); t.WriteUint16(a, v); }
    public void DmaClearDREQ(int dreq) => t.DmaClearDREQ(dreq);
    public void DmaSetDREQ(int dreq) => t.DmaSetDREQ(dreq);
    public IClock Clock => t.Clock;
    public void Reset() => t.Reset();
    public void SetInterrupt(int irq, bool value) => t.SetInterrupt(irq, value);
    public void SetInterruptCore(int irq, bool value, int core) => t.SetInterruptCore(irq, value, core);
    public void UpdateIOInterrupt() => t.UpdateIOInterrupt();
    public void StepCores() => t.StepCores();
    public void StepThings(double cycles) => t.StepThings(cycles);
    public void Step() => t.Step();
    public RPPPB2350 Ppb => t.Ppb;
    public IM33Sio Sio => t.Sio;
    public CortexMCoreState CoreState(int coreIndex) => ((ICortexMChip)t).CoreState(coreIndex);
    public bool HasCoprocessor(uint coproc) => ((ICortexMChip)t).HasCoprocessor(coproc);
    public int ExecuteCoprocessor(CortexM33Core core, uint hw0, uint hw1) => ((ICortexMChip)t).ExecuteCoprocessor(core, hw0, hw1);
    public IReadOnlyList<ChipSharp.Simulators.Rp2350.RPPIO> Pio => t.Pio;
    public void WriteUint32(uint a, long v) { Bus.Add($"w4 {ChipTrace.H(a)} {ChipTrace.H(unchecked((uint)v))}"); t.WriteUint32(a, v); }
}
