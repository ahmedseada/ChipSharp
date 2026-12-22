// The programs' differential, the C# side of js/programs.mjs: its random programs run through the port's
// CortexM33Core.ExecuteInstruction (Thumb-16, Thumb-32, the FPU, the coprocessors, exceptions), the state after every
// instruction compared with rp2350js's. After a difference the run takes Node's PC, so that one difference does not run
// on. With -c (Node's default flags), a program's first difference is classified: TurboFan's kept signalling-NaN bits
// on a move, or its FMA NaN (the README says why); the rest of that program is not compared.
using ChipSharp.Simulators.Rp2350;

namespace M33Diff;

internal static class ProgramsDiff
{
    public static int Run(string[] args)
    {
        var verbose = args.Contains("-v");
        var classify = args.Contains("-c");
        var skipAfter = args.Contains("-skip") || classify;
        int tfMove = 0, tfFma = 0;
        var paths = args.Where(a => !a.StartsWith('-')).ToArray();
        if (paths.Length != 1)
        {
            Console.Error.WriteLine("usage: m33diff programs <programs> [-c] [-v]");
            return 2;
        }

        var data = File.ReadAllBytes(paths[0]);
        var maxShow = 30;
        var chip = new HashChip(0x8000);
        var core = chip.AddCores();
        uint blCount = 0, breakCount = 0, breakHash = 0, traceCount = 0;
        core.BlTaken = (_, _) => blCount++;
        core.OnBreak = code => { breakCount++; breakHash = HashChip.Mix(breakHash, code); };
        chip.Trace = (coreNumber, pc, tag) => { traceCount++; foreach (var ch in tag) breakHash = HashChip.Mix(breakHash, ch); };
        var regs = core.Regs;
        var st = chip.Ppb.CoreState;
        int pos = 0;
        uint Next() { var v = BitConverter.ToUInt32(data, pos); pos += 4; return v; }
        var names = Names();
        int programs = 0, steps = 0, bad = 0, badPrograms = 0, unexplained = 0;
        var outw = new List<uint>(200);
        var firstBadByOpcode = new Dictionary<string, int>();
        while (pos < data.Length)
        {
            if (Next() != 0x50524f47) throw new InvalidDataException("program header");
            var prog = Next();
            programs++;
            core.Reset();
            core.Cycles = 0;
            for (var i = 0; i < 16; i++) regs.R[i] = Next();
            for (var i = 0; i < 32; i++) regs.S[i] = BitConverter.UInt32BitsToSingle(Next());
            regs.Fpscr = Next(); regs.Xpsr = Next();
            var s0 = st[0]; var s1 = st[1];
            foreach (var s in st)
            {
                s.NvicPending[0] = s.NvicPending[1] = 0; s.NvicEnabled[0] = s.NvicEnabled[1] = 0; s.NvicActive[0] = s.NvicActive[1] = 0;
                Array.Clear(s.NvicPriority); s.PendingNMI = false; s.PendingPendSV = false; s.PendingSystick = false; s.Shpr2 = 0; s.Shpr3 = 0; s.Fpdscr = 0;
            }
            s0.Cpacr = Next(); regs.Primask = (int)Next(); regs.Basepri = 0; regs.Faultmask = 0; regs.Control = (int)Next();
            regs.Msp = Next(); regs.Psp = Next(); regs.Msplim = 0; regs.Psplim = 0;
            for (var i = 0; i < 16; i++) s0.DcpHalves[i] = Next();
            s0.DcpStatus = Next(); s0.RcpSalt = Next(); s0.RcpSaltValid = Next() != 0; s0.RcpCount = (int)Next();
            s1.RcpSalt = Next(); s1.RcpSaltValid = Next() != 0; s1.RcpCount = 0;
            core.Secure = Next() != 0; s0.Shcsr = Next(); s0.Fpccr = Next();
            regs.Basepri = (int)Next(); regs.Faultmask = (int)Next();
            s0.NvicPending[0] = Next(); s0.NvicPending[1] = Next(); s0.NvicEnabled[0] = Next(); s0.NvicEnabled[1] = Next();
            for (var i = 0; i < 52; i += 4) { var v = Next(); for (var j = 0; j < 4; j++) s0.NvicPriority[i + j] = (byte)(v >> (8 * j)); }
            s0.PendingNMI = Next() != 0; s0.PendingPendSV = Next() != 0; s0.PendingSystick = Next() != 0; core.PendingSVCall = Next() != 0;
            s0.Shpr2 = Next(); s0.Shpr3 = Next(); core.InterruptsUpdated = Next() != 0;
            s0.Cfsr = 0; s0.Vtor = HashChip.RAM; s0.Hfsr = 0; s0.Fpcar = 0;
            for (var i = 0; i < chip.RamSize; i += 4) BitConverter.TryWriteBytes(chip.Ram.AsSpan(i), Next());
            var progBad = false;
            while (true)
            {
                var tag = Next();
                if (tag == 0x454e4421) break;
                if (tag != 0x53544550) throw new InvalidDataException("step header");
                chip.ResetCounts(); blCount = 0; breakCount = 0; breakHash = 0; traceCount = 0;
                var pcBefore = regs.Pc;
                uint op0 = chip.ReadUint16(pcBefore & ~1u), op1 = chip.ReadUint16((pcBefore & ~1u) + 2);
                int ret = 0; uint threw = 0, msgHash = 0;
                try { ret = core.ExecuteInstruction(); }
                catch (Exception e)
                {
                    threw = 1;
                    foreach (var ch in e.Message) msgHash = HashChip.Mix(msgHash, ch);
                    if (verbose) Console.WriteLine($"  C# threw {e.GetType().Name}: {e.Message}");
                }
                steps++;
                outw.Clear();
                void W(uint v) => outw.Add(v);
                void Wd(double v) { var b = BitConverter.DoubleToUInt64Bits(v); W((uint)b); W((uint)(b >> 32)); }
                W((uint)ret); W(threw); W(msgHash);
                for (var i = 0; i < 16; i++) W(regs.R[i]); for (var i = 0; i < 32; i++) W(BitConverter.SingleToUInt32Bits(regs.S[i]));
                W(regs.Fpscr); W(regs.Xpsr); W(s0.Cfsr); W((uint)core.PendingFault); W(core.Secure ? 1u : 0); W(core.InterruptsUpdated ? 1u : 0);
                Wd(regs.Msp); Wd(regs.Psp); Wd(core.Cycles);
                foreach (var v in new[] { regs.Primask, regs.Basepri, regs.Faultmask, regs.Control, regs.Msplim, regs.Psplim, regs.MspNs, regs.PspNs, regs.MsplimNs, regs.PsplimNs, regs.PrimaskNs, regs.BasepriNs, regs.FaultmaskNs, regs.ControlNs }) W((uint)v);
                for (var i = 0; i < 16; i++) W(s0.DcpHalves[i]);
                W(s0.DcpStatus); W(s0.RcpSalt); W(s0.RcpSaltValid ? 1u : 0); W((uint)s0.RcpCount); W(s1.RcpSalt); W(s1.RcpSaltValid ? 1u : 0); W((uint)s1.RcpCount);
                W(blCount); W(chip.WHash); W(chip.WCount); W(chip.WarnHash); W(chip.WarnCount); W(s0.Hfsr); W(s0.Fpccr); W(s0.Fpcar); W((uint)core.CurrentMode); W(core.EventRegistered ? 1u : 0);
                W(core.Waiting ? 1u : 0); W(core.CurrentInstrAddr); W((uint)core.BreakRewind); W(breakCount); W(breakHash); W(traceCount); W(core.PendingSVCall ? 1u : 0);
                W(s0.NvicActive[0]); W(s0.NvicActive[1]); W(s0.NvicPending[0]); W(s0.PendingNMI ? 1u : 0); W(s0.NvicPending[1]); W(s0.PendingPendSV ? 1u : 0); W(s0.PendingSystick ? 1u : 0);
                var diffs = new List<int>();
                var js = new uint[outw.Count];
                for (var i = 0; i < outw.Count; i++) { js[i] = Next(); if (js[i] != outw[i]) diffs.Add(i); }
                var repc = Next();
                if (repc != 0) regs.Pc = repc;
                if (progBad && skipAfter) continue;
                if (diffs.Count == 0) continue;
                if (classify && !progBad)
                {
                    var isFpuStore = (op0 & 0xfe00) is 0xec00 or 0xed00 && ((op1 >> 8) & 0xe) == 0xa && (op0 & 0x10) == 0;
                    var isFma = (op0 & 0xff00) == 0xee00 && (((op0 >> 4) & 0xb) == 0x9 || ((op0 >> 4) & 0xb) == 0xa) && (op1 & 0x10) == 0 && ((op1 >> 8) & 0xe) == 0xa;
                    bool QuietOnly(int i) => names[i].StartsWith('s') && names[i].Length <= 3 && char.IsDigit(names[i][1]) || names[i].StartsWith('r') && char.IsDigit(names[i][1]) ?
                        (js[i] | 0x400000) == outw[i] && (js[i] & 0x7fc00000) == 0x7f800000 : names[i] == "wHash" && isFpuStore;
                    bool BothNaN(int i) => names[i].StartsWith('s') && (js[i] & 0x7f800000) == 0x7f800000 && (outw[i] & 0x7f800000) == 0x7f800000 && (js[i] & 0x7fffff) != 0 && (outw[i] & 0x7fffff) != 0;
                    if (diffs.All(QuietOnly)) { tfMove++; progBad = true; badPrograms++; continue; }
                    if (isFma && diffs.All(BothNaN)) { tfFma++; progBad = true; badPrograms++; continue; }
                }
                bad++;
                if (classify) unexplained++;
                if (!progBad)
                {
                    progBad = true; badPrograms++;
                    var key = op0 is >= 0xe800 ? $"{op0 & 0xff00:x4}(32)" : $"{op0 & 0xf800:x4}(16)";
                    firstBadByOpcode[key] = firstBadByOpcode.GetValueOrDefault(key) + 1;
                    if (maxShow-- > 0)
                    {
                        Console.WriteLine($"program {prog} step at pc {pcBefore:x8} ({op0:x4} {op1:x4}): " + string.Join(", ", diffs.Take(12).Select(i => $"{names[i]} js {js[i]:x8} cs {outw[i]:x8}")));
                    }
                }
                // re-align with Node's PC, so that one difference does not run on
                regs.Pc = repc != 0 ? repc : js[3 + 15];
            }
        }
        Console.WriteLine($"programs: {programs} programs, {steps} steps, {bad} steps differ in {badPrograms} programs; first difference by opcode: {string.Join(' ', firstBadByOpcode.OrderBy(p => p.Key).Select(p => p.Key + ":" + p.Value))}" +
            (classify ? $"; classified: {tfMove} TurboFan moves (a signalling NaN's bits kept), {tfFma} TurboFan FMA NaNs, {unexplained} unexplained" : ""));
        return (classify ? unexplained : bad) == 0 ? 0 : 1;
    }

    private static string[] Names()
    {
        var l = new List<string> { "ret", "threw", "msgHash" };
        for (var i = 0; i < 16; i++) l.Add("r" + i);
        for (var i = 0; i < 32; i++) l.Add("s" + i);
        l.AddRange(["fpscr", "xpsr", "cfsr", "pendingFault", "secure", "interruptsUpdated", "msp.lo", "msp.hi", "psp.lo", "psp.hi", "cycles.lo", "cycles.hi",
            "primask", "basepri", "faultmask", "control", "msplim", "psplim", "mspNs", "pspNs", "msplimNs", "psplimNs", "primaskNs", "basepriNs", "faultmaskNs", "controlNs"]);
        for (var i = 0; i < 16; i++) l.Add("dcp" + i);
        l.AddRange(["dcpStatus", "rcpSalt0", "rcpValid0", "rcpCount0", "rcpSalt1", "rcpValid1", "rcpCount1", "blTaken", "wHash", "wCount", "warnHash", "warnCount", "hfsr", "fpccr", "fpcar", "currentMode", "eventRegistered",
            "waiting", "currentInstrAddr", "breakRewind", "breakCount", "breakHash", "traceCount", "pendingSVCall", "nvicActive0", "nvicActive1", "nvicPending0", "pendingNMI", "nvicPending1", "pendingPendSV", "pendingSystick"]);
        return l.ToArray();
    }
}
