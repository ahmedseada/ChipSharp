// The Thumb-32 differential, the C# side of js/thumb32.mjs: each case of its file (an input state and one Thumb-32
// instruction, the FPU's and the coprocessors' among them) run through ExecuteThumb32.Execute, the output compared word
// by word with rp2350js's. With a second Node run of the same cases (Node's default flags first, then --max-opt=2), a
// case that matches only the second is counted as TurboFan's (the README says why), not as a difference.
using ChipSharp.Simulators.CortexM;

namespace M33Diff;

internal static class Thumb32Diff
{
    private const int IN = 88, OUT = 108;

    public static int Run(string[] args)
    {
        var paths = args.Where(a => !a.StartsWith('-')).ToArray();
        if (paths.Length is < 1 or > 2)
        {
            Console.Error.WriteLine("usage: m33diff thumb32 <cases> [<second run>] [-v]");
            return 2;
        }

        var verbose = args.Contains("-v");
        var data = File.ReadAllBytes(paths[0]);
        var altData = paths.Length > 1 ? File.ReadAllBytes(paths[1]) : null; // a second Node run (another V8 tier)
        var chip = new HashChip(0x1000);
        var core = chip.AddCores();
        uint blCount = 0;
        core.BlTaken = (_, _) => blCount++;
        var regs = core.Regs;
        var st = chip.Ppb.CoreState;
        uint Rd(byte[] d, int at) => BitConverter.ToUInt32(d, at * 4);
        var ramInit = new byte[chip.RamSize];
        Array.Copy(data, 0, ramInit, 0, ramInit.Length);
        var pos = (int)(chip.RamSize / 4);
        var n = (data.Length / 4 - pos) / (IN + OUT);
        var outw = new uint[OUT];
        int bad = 0, matchAltOnly = 0;
        var badByHw = new Dictionary<string, int>();
        var names = BuildNames();
        for (var c = 0; c < n; c++)
        {
            var b = pos + c * (IN + OUT);
            uint I(int k) => Rd(data, b + k);
            var hw0 = I(0); var hw1 = I(1); var opcodePC = I(2);
            Array.Copy(ramInit, chip.Ram, ramInit.Length);
            regs.Reset();
            for (var i = 0; i < 16; i++) regs.R[i] = I(3 + i);
            for (var i = 0; i < 32; i++) regs.S[i] = BitConverter.UInt32BitsToSingle(I(19 + i));
            regs.Fpscr = I(51); regs.Xpsr = I(52);
            var s0 = st[0]; var s1 = st[1];
            s0.Cpacr = I(53); regs.Primask = (int)I(54); regs.Basepri = (int)I(55); regs.Faultmask = (int)I(56); regs.Control = (int)I(57);
            regs.Msp = I(58); regs.Psp = I(59); regs.Msplim = (int)I(60); regs.Psplim = (int)I(61);
            regs.MspNs = 0; regs.PspNs = 0; regs.MsplimNs = 0; regs.PsplimNs = 0; regs.PrimaskNs = 0; regs.BasepriNs = 0; regs.FaultmaskNs = 0; regs.ControlNs = 0;
            for (var i = 0; i < 16; i++) s0.DcpHalves[i] = I(62 + i);
            s0.DcpStatus = I(78); s0.RcpSalt = I(79); s0.RcpSaltValid = I(80) != 0; s0.RcpCount = (int)I(81);
            s1.RcpSalt = I(82); s1.RcpSaltValid = I(83) != 0;
            core.Secure = I(84) != 0; s0.Cfsr = I(85); s0.Shcsr = I(86); s0.Vtor = I(87); s0.Hfsr = 0; s0.Fpccr = 0; s0.Fpcar = 0;
            core.PendingFault = -1; core.InterruptsUpdated = false; core.EventRegistered = false;
            core.CurrentMode = regs.InHandlerMode() ? ExecutionModeM33.Handler : ExecutionModeM33.Thread;
            core.CurrentInstrAddr = opcodePC;
            chip.ResetCounts(); blCount = 0;
            int ret = 0; uint threw = 0;
            try { ret = ExecuteThumb32.Execute(core, opcodePC, hw0, hw1); }
            catch (Exception e) { threw = 1; chip.WarnHash = HashChip.Mix(chip.WarnHash, 0xdead); if (verbose) Console.WriteLine(e.GetType().Name + " " + e.Message); }
            var k = 0;
            void W(uint v) => outw[k++] = v;
            void Wd(double v) { var bits = BitConverter.DoubleToUInt64Bits(v); W((uint)bits); W((uint)(bits >> 32)); }
            W((uint)ret); W(threw); for (var i = 0; i < 16; i++) W(regs.R[i]); for (var i = 0; i < 32; i++) W(BitConverter.SingleToUInt32Bits(regs.S[i]));
            W(regs.Fpscr); W(regs.Xpsr); W(s0.Cfsr); W((uint)core.PendingFault); W(core.Secure ? 1u : 0); W(core.InterruptsUpdated ? 1u : 0);
            Wd(regs.Msp); Wd(regs.Psp);
            foreach (var v in new[] { regs.Primask, regs.Basepri, regs.Faultmask, regs.Control, regs.Msplim, regs.Psplim, regs.MspNs, regs.PspNs, regs.MsplimNs, regs.PsplimNs, regs.PrimaskNs, regs.BasepriNs, regs.FaultmaskNs, regs.ControlNs }) W((uint)v);
            for (var i = 0; i < 16; i++) W(s0.DcpHalves[i]);
            W(s0.DcpStatus); W(s0.RcpSalt); W(s0.RcpSaltValid ? 1u : 0); W((uint)s0.RcpCount); W(s1.RcpSalt); W(s1.RcpSaltValid ? 1u : 0); W((uint)s1.RcpCount);
            W(blCount); W(chip.WHash); W(chip.WCount); W(chip.WarnHash); W(chip.WarnCount); W(s0.Hfsr); W(s0.Fpccr); W(s0.Fpcar); W((uint)core.CurrentMode); W(core.EventRegistered ? 1u : 0);
            W(0);
            var o = b + IN;
            var diffs = new List<int>();
            for (var i = 0; i < OUT; i++) if (Rd(data, o + i) != outw[i]) diffs.Add(i);
            if (diffs.Count == 0) continue;
            var altOk = altData != null && Enumerable.Range(0, OUT).All(i => Rd(altData, o + i) == outw[i]);
            if (altOk) { matchAltOnly++; if (verbose) Console.WriteLine($"case {c} hw {hw0:x4} {hw1:x4}: matches the second Node run only"); continue; }
            bad++;
            var key = $"{hw0 & 0xff00:x4}";
            badByHw[key] = badByHw.GetValueOrDefault(key) + 1;
            if (bad <= 40 || verbose)
            {
                Console.WriteLine($"case {c} hw {hw0:x4} {hw1:x4} pc {opcodePC:x8}: " + string.Join(", ", diffs.Select(i => $"{names[i]} js {Rd(data, o + i):x8} cs {outw[i]:x8}")));
            }
        }
        Console.WriteLine($"thumb32: {n} cases, {bad} differences" + (altData is null ? "" : $", {matchAltOnly} matching only the second run (TurboFan's)") + $"; by the first halfword's top byte: {string.Join(' ', badByHw.OrderBy(p => p.Key).Select(p => p.Key + ":" + p.Value))}");
        return bad == 0 ? 0 : 1;
    }

    private static string[] BuildNames()
    {
        var l = new List<string> { "ret", "threw" };
        for (var i = 0; i < 16; i++) l.Add("r" + i);
        for (var i = 0; i < 32; i++) l.Add("s" + i);
        l.AddRange(["fpscr", "xpsr", "cfsr", "pendingFault", "secure", "interruptsUpdated", "msp.lo", "msp.hi", "psp.lo", "psp.hi",
            "primask", "basepri", "faultmask", "control", "msplim", "psplim", "mspNs", "pspNs", "msplimNs", "psplimNs", "primaskNs", "basepriNs", "faultmaskNs", "controlNs"]);
        for (var i = 0; i < 16; i++) l.Add("dcp" + i);
        l.AddRange(["dcpStatus", "rcpSalt0", "rcpValid0", "rcpCount0", "rcpSalt1", "rcpValid1", "rcpCount1", "blTaken", "wHash", "wCount", "warnHash", "warnCount", "hfsr", "fpccr", "fpcar", "currentMode", "eventRegistered", "pad"]);
        return l.ToArray();
    }
}
