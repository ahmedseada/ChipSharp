// Ported to C# from c1570/rp2350js src/peripherals/ppb_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins): the part of its M33CoreState that the core reads and writes, changed:
// C# names and types, as in Rp2350/PpbRp2350.cs (the registers uints, the same 32 bits as JavaScript's numbers; the
// NVIC's banks uint[2], the priorities a byte array as the Uint8Array; a class, as the TypeScript's object is shared by
// reference); split from Rp2350/PpbRp2350.cs's M33CoreState in W6g, when the core moved to CortexM/ to be shared with
// the ARMv7-M chips (docs/contributing/chipsim-arm.md): this class holds the NVIC, the pending system exceptions, VTOR,
// the SCB's registers and the FPU's context registers, the fields the TypeScript lists first; the RP2350's
// M33CoreState derives from it and adds the rest (the DCP, the RCP, the MPU, the SAU and SysTick); the number of
// interrupts, 52 in the TypeScript's Uint8Array, is given to the constructor. Nothing else: the same fields, the same
// starting values.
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

/// <summary>
/// A core's exception state, kept by its chip's PPB: the NVIC, the pending system exceptions, VTOR, the SCB's registers
/// and the FPU's context registers. The core reaches it through <see cref="ICortexMChip.CoreState"/>; the PPB's
/// register reads and writes change it. A chip's PPB may keep more for each core in a class derived from this one (the
/// RP2350's M33CoreState adds its coprocessors' state, the MPU, the SAU and SysTick).
/// </summary>
public class CortexMCoreState
{
    /// <param name="externalInterrupts">How many interrupts the NVIC has (the RP2350's 52), each its priority.</param>
    public CortexMCoreState(int externalInterrupts)
    {
        NvicPriority = new byte[externalInterrupts];
    }

    // NVIC pending/enable/active bitmasks — 2 banks × 32 bits = 64 (52 used).
    public uint[] NvicPending { get; } = new uint[2];

    public uint[] NvicEnabled { get; } = new uint[2];

    public uint[] NvicActive { get; } = new uint[2];

    // Per-IRQ priority (4 bits each, top nibble of byte per ARMv8-M).
    public byte[] NvicPriority { get; }

    // System exception pending flags.
    public bool PendingNMI { get; set; }

    public bool PendingPendSV { get; set; }

    public bool PendingSystick { get; set; }

    // VTOR (secure alias only in v1).
    public uint Vtor { get; set; }

    // SCB scratch for AIRCR / SCR / CCR / SHCSR / CFSR / HFSR / CPACR.
    public uint Aircr { get; set; }

    public uint Scr { get; set; }

    public uint Ccr { get; set; }

    public uint Shcsr { get; set; }

    public uint Cfsr { get; set; }

    public uint Hfsr { get; set; }

    public uint Cpacr { get; set; }

    public uint Shpr2 { get; set; }

    public uint Shpr3 { get; set; }

    // Floating-point context registers.
    public uint Fpccr { get; set; }

    public uint Fpcar { get; set; }

    public uint Fpdscr { get; set; }
}
