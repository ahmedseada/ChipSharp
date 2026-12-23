// Ported to C# from c1570/rp2350js src/cortex-m33/conditions.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: conditionPassed is Conditions.ConditionPassed; the condition a
// uint. Moved from src/ChipSharp.Simulators/Rp2350/ to CortexM/ (namespace ChipSharp.Simulators.CortexM) in W6g,
// unchanged, to share the core with the ARMv7-M chips (docs/contributing/chipsim-arm.md). Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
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

namespace ChipSharp.Simulators.CortexM;

public static class Conditions
{
    /// <summary>
    /// Evaluate an ARM condition code (cond[3:0]) against the current APSR flags.
    /// Table per ARMv7-M Architecture Reference Manual §A8.3 (identical on ARMv8-M).
    /// cond >= 0xE (AL / unconditional-with-IT-suffix) always passes.
    /// </summary>
    /// <param name="regs">current register file</param>
    /// <param name="cond">condition code nibble (0x0..0xF)</param>
    /// <returns>true if the instruction should execute</returns>
    public static bool ConditionPassed(M33Registers regs, uint cond)
    {
        ArgumentNullException.ThrowIfNull(regs);
        switch (cond & 0xf)
        {
            case 0x0:
                return regs.Z; // EQ
            case 0x1:
                return !regs.Z; // NE
            case 0x2:
                return regs.C; // CS / HS
            case 0x3:
                return !regs.C; // CC / LO
            case 0x4:
                return regs.N; // MI
            case 0x5:
                return !regs.N; // PL
            case 0x6:
                return regs.V; // VS
            case 0x7:
                return !regs.V; // VC
            case 0x8:
                return regs.C && !regs.Z; // HI
            case 0x9:
                return !regs.C || regs.Z; // LS
            case 0xa:
                return regs.N == regs.V; // GE
            case 0xb:
                return regs.N != regs.V; // LT
            case 0xc:
                return !regs.Z && regs.N == regs.V; // GT
            case 0xd:
                return regs.Z || regs.N != regs.V; // LE
            case 0xe:
                return true; // AL
            default:
                return true; // 0xF — unconditional or IT-suffix escape
        }
    }
}
