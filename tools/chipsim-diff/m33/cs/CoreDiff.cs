// The core's differential, the C# side of js/core.mjs: core-gen.mjs's cases run on the port's CortexM33Core and
// RPPPB2350 with the same fake chip, the same trace written.
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Rp2040;
using ChipSharp.Simulators.Rp2350;
using IPeripheral = ChipSharp.Simulators.Rp2350.IPeripheral;

namespace M33Diff;

internal static class CoreDiff
{
    static string Hex(uint v) => v.ToString("x", CultureInfo.InvariantCulture);
    static string Dec(long v) => v.ToString(CultureInfo.InvariantCulture);
    static string DBits(double d) => BitConverter.DoubleToInt64Bits(d).ToString("x16", CultureInfo.InvariantCulture);

    static uint Sanitize16(uint h) => (h & 0xe000) == 0xe000 && (h & 0x1800) != 0 ? h & ~0x1800u : h;
    static uint Sanitize32(uint w) => Sanitize16(w & 0xffff) | (Sanitize16(w >> 16) << 16);
    static bool IsThumb32(uint h) => (h & 0xe000) == 0xe000 && (h & 0x1800) != 0;

    public static uint OpenBus(uint a)
    {
        var h = unchecked((int)(a ^ 0x9e3779b9) * (int)0x85ebca6b);
        h ^= (int)((uint)h >> 13);
        h = unchecked(h * (int)0xc2b2ae35);
        h ^= (int)((uint)h >> 16);
        return Sanitize32((uint)h);
    }

    sealed class FakeSio(List<string> output) : IM33Sio
    {
        public uint ReadUint32(uint offset, int core) { output.Add($"SIO R {Hex(offset)} {core}"); return 0; }
        public void WriteUint32(uint offset, uint value, int core) => output.Add($"SIO W {Hex(offset)} {Hex(value)} {core}");
    }

    sealed class FakeChip : FakeChipBase, IM33Chip
    {
        public const uint SRAM_BASE = 0x20000000;
        public const uint SRAM_SIZE = 0x10000;
        private readonly List<string> _out;
        public override byte[] Sram { get; } = new byte[SRAM_SIZE];

        public FakeChip(List<string> output)
        {
            _out = output;
            Clock = new SimulationClock();
            Logger = new ListLogger(output);
            ConsoleWarn = new LineWriter(output);
            Sio = new FakeSio(output);
            Ppb = new RPPPB2350(this, "PPB");
            var c0 = new CortexM33Core(this, "core0", 0, CortexMProfile.Rp2350);
            var c1 = new CortexM33Core(this, "core1", 1, CortexMProfile.Rp2350);
            Core = [c0, c1];
            c0.SetOtherCore(c1);
            c1.SetOtherCore(c0);
        }

        public override ILogger Logger { get; }
        public override TextWriter ConsoleWarn { get; }
        public RPPPB2350 Ppb { get; }
        public IM33Sio Sio { get; }
        public override IReadOnlyList<CortexM33Core> Core { get; }
        public override IClock Clock { get; }
        public override int CurrentCore { get; set; }
        public SimulationClock SimClock => (SimulationClock)Clock;
        public override double ClkSys => 150e6;

        private IPeripheral PpbI => Ppb;

        public override void OnTrace(int coreNumber, uint pc, string tag) => _out.Add($"T {coreNumber} {Hex(pc)} {tag}");

        static bool InSram(uint a) => a >= SRAM_BASE && a < SRAM_BASE + SRAM_SIZE;

        public uint Inner32(uint a)
        {
            if (InSram(a)) return BinaryPrimitives.ReadUInt32LittleEndian(Sram.AsSpan((int)((a - SRAM_BASE) & ~3u)));
            if (a >= 0xe0020000 && a < 0xe0030000) return PpbI.ReadUint32ViaCore(a & 0xfffdffff & 0xffffff, CurrentCore);
            if (a >= 0xe0000000 && a < 0xe1000000) return PpbI.ReadUint32ViaCore(a & 0xffffff, CurrentCore);
            return OpenBus(a);
        }

        public uint Inner16(uint a)
        {
            if (InSram(a)) return BinaryPrimitives.ReadUInt16LittleEndian(Sram.AsSpan((int)((a - SRAM_BASE) & ~1u)));
            var value = Inner32(a & 0xfffffffc);
            return (a & 0x2) != 0 ? (value & 0xffff0000) >> 16 : value & 0xffff;
        }

        public uint Inner8(uint a)
        {
            if (InSram(a)) return Sram[a - SRAM_BASE];
            var value = Inner16(a & 0xfffffffe);
            return (a & 0x1) != 0 ? (value & 0xff00) >> 8 : value & 0xff;
        }

        void InnerW32(uint a, long v)
        {
            if (InSram(a)) BinaryPrimitives.WriteUInt32LittleEndian(Sram.AsSpan((int)((a - SRAM_BASE) & ~3u)), unchecked((uint)v));
            else if (a >= 0xe0020000 && a < 0xe0030000) PpbI.WriteUint32ViaCore(a & 0xfffdffff & 0xffffff, v, CurrentCore);
            else if (a >= 0xe0000000 && a < 0xe1000000) PpbI.WriteUint32ViaCore(a & 0xffffff, v, CurrentCore);
        }

        public override uint ReadUint32(uint a)
        {
            if ((a & 3) != 0)
            {
                _out.Add($"U32 {Hex(a)}");
                throw new InvalidOperationException($"unaligned word read from {Hex(a)}");
            }

            var v = Inner32(a);
            _out.Add($"R32 {Hex(a)} {Hex(v)}");
            return v;
        }

        public override uint ReadUint16(uint a)
        {
            var v = Inner16(a);
            _out.Add($"R16 {Hex(a)} {Hex(v)}");
            return v;
        }

        public override uint ReadUint8(uint a)
        {
            var v = Inner8(a);
            _out.Add($"R8 {Hex(a)} {Hex(v)}");
            return v;
        }

        public override void WriteUint32(uint a, uint v)
        {
            if ((a & 3) != 0)
            {
                _out.Add($"UW32 {Hex(a)}");
                throw new InvalidOperationException($"unaligned word write to {Hex(a)}");
            }

            _out.Add($"W32 {Hex(a)} {Hex(v)}");
            InnerW32(a, v);
        }

        public override void WriteUint16(uint a, uint v)
        {
            _out.Add($"W16 {Hex(a)} {Hex(v)}");
            if (InSram(a))
            {
                BinaryPrimitives.WriteUInt16LittleEndian(Sram.AsSpan((int)((a - SRAM_BASE) & ~1u)), unchecked((ushort)v));
                return;
            }

            var aligned = a & 0xfffffffc;
            var shift = (int)((a & 0x3) << 3);
            var original = Inner32(aligned);
            InnerW32(aligned, unchecked((int)((original & ~(0xffffu << shift)) | ((v & 0xffff) << shift))));
        }

        public override void WriteUint8(uint a, uint v)
        {
            _out.Add($"W8 {Hex(a)} {Hex(v)}");
            if (InSram(a))
            {
                Sram[a - SRAM_BASE] = unchecked((byte)v);
                return;
            }

            var aligned = a & 0xfffffffc;
            var shift = (int)((a & 0x3) << 3);
            var original = Inner32(aligned);
            InnerW32(aligned, unchecked((int)((original & ~(0xffu << shift)) | ((v & 0xff) << shift))));
        }
    }

    static string StateLine(string ret, CortexM33Core core, SimulationClock clock)
    {
        var g = core.Regs;
        var sb = new StringBuilder();
        sb.Append("S ").Append(ret).Append(' ').Append(string.Join(',', g.R.Select(Hex)));
        sb.Append($" x={Hex(g.Xpsr)} pm={Dec(g.Primask)} bp={Dec(g.Basepri)} fm={Dec(g.Faultmask)} ct={Dec(g.Control)}");
        sb.Append($" msp={Dec(g.Msp)} psp={Dec(g.Psp)} ml={Dec(g.Msplim)} pl={Dec(g.Psplim)}");
        sb.Append($" ns={Dec(g.MspNs)},{Dec(g.PspNs)},{Dec(g.MsplimNs)},{Dec(g.PsplimNs)},{Dec(g.PrimaskNs)},{Dec(g.BasepriNs)},{Dec(g.FaultmaskNs)},{Dec(g.ControlNs)}");
        sb.Append($" fp={Hex(g.Fpscr)} cy={Dec((long)core.Cycles)} w={B(core.Waiting)} e={B(core.EventRegistered)}");
        sb.Append($" iu={B(core.InterruptsUpdated)} sv={B(core.PendingSVCall)} pf={Dec(core.PendingFault)} md={Dec((int)core.CurrentMode)}");
        sb.Append($" br={Dec(core.BreakRewind)} ci={Hex(core.CurrentInstrAddr)} sec={B(core.Secure)} t={DBits(clock.Nanos)}");
        return sb.ToString();
    }

    static string B(bool b) => b ? "1" : "0";

    static string PpbLine(RPPPB2350 ppb, int c)
    {
        var st = ppb.CoreState[c];
        static string Regions(RegionPair[] rs) => string.Join(',', rs.Select(r => $"{Hex(r.Rbar)}/{Hex(r.Rlar)}"));
        return $"P{c} np={Hex(st.NvicPending[0])},{Hex(st.NvicPending[1])} ne={Hex(st.NvicEnabled[0])},{Hex(st.NvicEnabled[1])} " +
            $"na={Hex(st.NvicActive[0])},{Hex(st.NvicActive[1])} pr={string.Concat(st.NvicPriority.Select(p => Hex(p)))} " +
            $"nmi={B(st.PendingNMI)} psv={B(st.PendingPendSV)} pst={B(st.PendingSystick)} vtor={Hex(st.Vtor)} aircr={Hex(st.Aircr)} " +
            $"scr={Hex(st.Scr)} ccr={Hex(st.Ccr)} shcsr={Hex(st.Shcsr)} cfsr={Hex(st.Cfsr)} hfsr={Hex(st.Hfsr)} cpacr={Hex(st.Cpacr)} " +
            $"shpr2={Hex(st.Shpr2)} shpr3={Hex(st.Shpr3)} fpccr={Hex(st.Fpccr)} fpcar={Hex(st.Fpcar)} fpdscr={Hex(st.Fpdscr)} " +
            $"mpu={Hex(st.MpuCtrl)},{Hex(st.MpuRnr)},{Regions(st.MpuRegions)},{Hex(st.MpuMair[0])},{Hex(st.MpuMair[1])} " +
            $"sau={Hex(st.SauCtrl)},{Hex(st.SauRnr)},{Regions(st.SauRegions)},{Hex(st.Sfsr)},{Hex(st.Sfar)} " +
            $"st={B(st.SystickCountFlag)},{B(st.SystickClkSource)},{B(st.SystickIntEnable)},{Dec(st.SystickReload)}," +
            $"{B(st.SystickTimer.Enable)},{Dec(st.SystickTimer.Counter)},{DBits(st.SystickTimer.RawCounter)} " +
            $"dcp={string.Join(',', st.DcpHalves.Select(Hex))},{Dec(st.DcpStatus)},{Hex(st.RcpSalt)},{B(st.RcpSaltValid)},{Dec(st.RcpCount)}";
    }

    static uint U(JsonElement e) => (uint)e.GetInt64();

    public static int Run(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("usage: m33diff core <cases.json> <trace.txt>");
            return 2;
        }

        using var doc = JsonDocument.Parse(File.ReadAllBytes(args[0]));
        var output = new List<string>();
        long steps = 0;
        var caseCount = 0;
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            caseCount++;
            output.Add($"CASE {Dec(c.GetProperty("seed").GetInt64())}");
            var chip = new FakeChip(output);
            var x = U(c.GetProperty("fill"));
            for (var i = 0; i < FakeChip.SRAM_SIZE / 4; i++)
            {
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                BinaryPrimitives.WriteUInt32LittleEndian(chip.Sram.AsSpan(i * 4), Sanitize32(x));
            }

            var k = 0;
            var codeAt = c.GetProperty("codeAt").GetInt32();
            foreach (var h in c.GetProperty("code").EnumerateArray())
            {
                BinaryPrimitives.WriteUInt16LittleEndian(chip.Sram.AsSpan(codeAt + 2 * k++), (ushort)h.GetInt32());
            }

            k = 0;
            var stubsAt = c.GetProperty("stubsAt").GetInt32();
            foreach (var h in c.GetProperty("stubs").EnumerateArray())
            {
                BinaryPrimitives.WriteUInt16LittleEndian(chip.Sram.AsSpan(stubsAt + 2 * k++), (ushort)h.GetInt32());
            }

            k = 0;
            foreach (var v in c.GetProperty("vectors").EnumerateArray())
            {
                BinaryPrimitives.WriteUInt32LittleEndian(chip.Sram.AsSpan(0xf000 + 4 * k++), U(v));
            }

            var core = chip.Core[0];
            var g = core.Regs;
            var q = c.GetProperty("regs");
            k = 0;
            foreach (var v in q.GetProperty("r").EnumerateArray())
            {
                g.R[k++] = U(v);
            }

            g.Xpsr = U(q.GetProperty("xpsr"));
            g.Primask = q.GetProperty("primask").GetInt32();
            g.Basepri = q.GetProperty("basepri").GetInt32();
            g.Faultmask = q.GetProperty("faultmask").GetInt32();
            g.Control = q.GetProperty("control").GetInt32();
            g.Msp = q.GetProperty("msp").GetInt64();
            g.Psp = q.GetProperty("psp").GetInt64();
            g.Msplim = q.GetProperty("msplim").GetInt32();
            g.Psplim = q.GetProperty("psplim").GetInt32();
            g.MspNs = q.GetProperty("mspNs").GetInt32();
            g.PspNs = q.GetProperty("pspNs").GetInt32();
            g.MsplimNs = q.GetProperty("msplimNs").GetInt32();
            g.PsplimNs = q.GetProperty("psplimNs").GetInt32();
            g.PrimaskNs = q.GetProperty("primaskNs").GetInt32();
            g.BasepriNs = q.GetProperty("basepriNs").GetInt32();
            g.FaultmaskNs = q.GetProperty("faultmaskNs").GetInt32();
            g.ControlNs = q.GetProperty("controlNs").GetInt32();
            g.Fpscr = U(q.GetProperty("fpscr"));
            k = 0;
            foreach (var v in q.GetProperty("s").EnumerateArray())
            {
                g.S[k++] = BitConverter.UInt32BitsToSingle(U(v));
            }

            for (var n = 0; n < 2; n++)
            {
                var index = n;
                chip.Core[n].OnBreak = code => output.Add($"B{index} {Dec(code)}");
                chip.Core[n].BlTaken = (cc, blx) => output.Add($"BL {cc.CoreIndex} {B(blx)}");
            }

            var ppb = chip.Ppb;
            if (c.GetProperty("fix").GetBoolean())
            {
                static uint Moved(uint offset) => offset >= 0xe400 && offset <= 0xe43f ? offset + 0x100
                    : offset >= 0xe010 && offset <= 0xe01f ? offset + 0x10 : offset;
                ppb.ReplacedReadUint32ViaCore = (offset, kk) => ppb.ReadUint32ViaCore(Moved(offset), kk);
                ppb.ReplacedWriteUint32ViaCore = (offset, value, kk) => ppb.WriteUint32ViaCore(Moved(offset), value, kk);
            }

            IPeripheral ppbI = ppb;
            var clock = chip.SimClock;
            var lastF = "";
            string[] lastP = ["", ""];
            var lastC1 = "";
            void Extras()
            {
                var f = "F " + string.Join(',', g.S.Select(s => Hex(BitConverter.SingleToUInt32Bits(s))));
                if (f != lastF) { output.Add(f); lastF = f; }
                for (var n = 0; n < 2; n++)
                {
                    var p = PpbLine(ppb, n);
                    if (p != lastP[n]) { output.Add(p); lastP[n] = p; }
                }

                var c1 = chip.Core[1];
                var l1 = $"C1 w={B(c1.Waiting)} e={B(c1.EventRegistered)} iu={B(c1.InterruptsUpdated)}";
                if (l1 != lastC1) { output.Add(l1); lastC1 = l1; }
            }

            var stopped = false;
            foreach (var a in c.GetProperty("actions").EnumerateArray())
            {
                if (stopped) break;
                var kind = a[0].GetString();
                switch (kind)
                {
                    case "vw": ppbI.WriteUint32ViaCore(U(a[2]), a[3].GetInt64(), a[1].GetInt32()); break;
                    case "vr": output.Add($"VR {Hex(ppbI.ReadUint32ViaCore(U(a[2]), a[1].GetInt32()))}"); break;
                    case "r":
                        try
                        {
                            var w = a[1].GetInt32();
                            if (w == 8) chip.ReadUint8(U(a[2])); else if (w == 16) chip.ReadUint16(U(a[2])); else chip.ReadUint32(U(a[2]));
                        }
                        catch (InvalidOperationException e) { output.Add($"X {e.Message}"); }
                        break;
                    case "w":
                        try
                        {
                            var w = a[1].GetInt32();
                            if (w == 8) chip.WriteUint8(U(a[2]), U(a[3])); else if (w == 16) chip.WriteUint16(U(a[2]), U(a[3]));
                            else chip.WriteUint32(U(a[2]), U(a[3]));
                        }
                        catch (InvalidOperationException e) { output.Add($"X {e.Message}"); }
                        break;
                    case "i": core.SetInterrupt(a[1].GetInt32(), a[2].GetInt32() != 0); break;
                    case "wk": core.Waiting = false; break;
                    case "t": clock.Tick(a[1].GetDouble()); break;
                    case "f": ppb.SetSystickFrequency(a[1].GetDouble()); break;
                    case "reset":
                        try { core.Reset(a[1].GetInt32() != 0); }
                        catch (InvalidOperationException e) { output.Add($"X {e.Message}"); }
                        break;
                    case "u":
                    {
                        if (!core.Waiting) { output.Add("U skip"); break; }
                        var before = core.Cycles;
                        try { core.ExecuteInstructionsUpTo(core.Cycles + a[1].GetInt32()); }
                        catch (InvalidOperationException e) { output.Add($"X {e.Message}"); }
                        clock.Tick(((core.Cycles - before) * 1e9) / chip.ClkSys);
                        output.Add(StateLine("u", core, clock));
                        break;
                    }
                    case "s":
                        for (var n = 0; n < a[1].GetInt32(); n++)
                        {
                            if (!core.Waiting)
                            {
                                var pc = g.Pc & ~1u;
                                if (pc >= 0xe0000000 && pc < 0xe1000000) { output.Add("STOP ppbfetch"); stopped = true; break; }
                                var half = pc >= FakeChip.SRAM_BASE && pc < FakeChip.SRAM_BASE + FakeChip.SRAM_SIZE
                                    ? BinaryPrimitives.ReadUInt16LittleEndian(chip.Sram.AsSpan((int)(pc - FakeChip.SRAM_BASE)))
                                    : ((pc & 2) != 0 ? OpenBus(pc & ~3u) >> 16 : OpenBus(pc & ~3u) & 0xffff);
                                if (IsThumb32(half)) { output.Add("STOP t32"); stopped = true; break; }
                            }

                            string ret;
                            try
                            {
                                var r = core.ExecuteInstruction();
                                clock.Tick((r * 1e9) / chip.ClkSys);
                                ret = Dec(r);
                            }
                            catch (InvalidOperationException e)
                            {
                                ret = "x";
                                output.Add($"X {e.Message}");
                            }

                            steps++;
                            output.Add(StateLine(ret, core, clock));
                            Extras();
                        }

                        break;
                }
            }

            var hsh = 0x811c9dc5u;
            foreach (var b in chip.Sram)
            {
                hsh = unchecked((hsh ^ b) * 16777619);
            }

            output.Add($"M {Hex(hsh)}");
        }

        File.WriteAllText(args[1], string.Join('\n', output) + "\n");
        Console.Error.WriteLine($"{caseCount} cases, {steps} steps, {output.Count} lines");
        return 0;
    }
}
