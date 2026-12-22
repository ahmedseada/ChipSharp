// Ported to C# from c1570/rp2350js src/rpchip.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: C# names and types (addresses and values uints, as the chip's bus has them
// after its >>> 0; clk_sys, clk_peri, the oscillators' frequencies and the cycle count doubles, JavaScript's numbers);
// ClockListener is a delegate, as rp2040js's; the cores are rp2350js's Cortex-M33 (ICpuCore and the Hazard3 cores are
// not ported); the DMA's dma_setDREQ and dma_clearDREQ are DmaSetDREQ and DmaClearDREQ; the PIOs (pio) a read-only
// list; writeUint32's value, JavaScript's number, is a uint and, for a block that hands on an int32 it worked out (the
// DMA), a long; reset() and stepCores() are the RP2350's Reset(false) and StepCores(), whose cycles the interface drops;
// no save-state members (getSerializationQuirks, serializeSize, serialize, unserialize). ConsoleWarn added, where the
// library's console.warn writes (as Rp2040.RP2040.ConsoleWarn), so that a runner can send it to its own standard error.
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

using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// Notified after clk_sys changes. Listeners that cache a frequency derived from clk_sys (PIO clock dividers, for
/// instance) use this to re-derive it.
/// </summary>
public delegate void ClockListener(double clkSys, double oldClkSys);

/// <summary>What every RP2350 block asks of its chip: rp2350js's IRPChip.</summary>
public interface IRPChip
{
    /// <summary>"rp2350" (rp2040js's chip is "rp2040").</summary>
    string Identifier { get; }

    ILogger Logger { get; }

    /// <summary>Where the library's console.warn writes (Node's standard error). Not rpchip.ts's: a hook.</summary>
    TextWriter ConsoleWarn { get; }

    void LoadBootrom(uint[] bootromData);

    string Disassembly { get; }

    void LoadDisassembly(string dis);

    /// <summary>
    /// A profiler trace tag the core found after a branch (chip.onTrace, a field run.mjs may set): the core's index,
    /// the branch's address and the tag.
    /// </summary>
    void OnTrace(int coreNumber, uint pc, string tag);

    /// <summary>The cores: core[0] and core[1].</summary>
    IReadOnlyList<CortexM33Core> Core { get; }

    /// <summary>Index (0/1) of the core currently executing: selects the SIO's and the PPB's core view.</summary>
    int CurrentCore { get; set; }

    IReadOnlyList<GPIOPin> Qspi { get; }

    IReadOnlyList<GPIOPin> Gpio { get; }

    /// <summary>
    /// The input levels of 32 pins from <paramref name="startIndex"/> on, a bit each (the SIO's GPIO_IN).
    /// </summary>
    uint GpioValues(int startIndex);

    bool GpioRawOutputValue(int index);

    bool GpioRawOutputEnable(int index);

    void GpioInputValueHasBeenSet(int index);

    /// <summary>Called when a PIO state machine is enabled or disabled.</summary>
    void UpdatePioActiveLists();

    /// <summary>The three PIO blocks (a state machine's IRQ index may name a neighbour's flags).</summary>
    IReadOnlyList<RPPIO> Pio { get; }

    byte[] Flash { get; }

    byte[] Sram { get; }

    /// <summary>
    /// Drop cached instruction decodes covering a flash byte range (offsets into <see cref="Flash"/>). The RP2350's
    /// decode cache is its Hazard3 cores' (not ported), so on the Arm cores this does nothing.
    /// </summary>
    void InvalidateFlashDecode(uint address, int len);

    byte[] UsbDPRAM { get; }

    double Cycles { get; }

    double ClkSys { get; }

    double ClkPeri { get; }

    /// <summary>Crystal oscillator frequency, in Hz. 12 MHz on the Raspberry Pi Pico boards.</summary>
    double XoscFreq { get; set; }

    /// <summary>Ring oscillator frequency, in Hz. Varies with voltage/temperature on real silicon.</summary>
    double RoscFreq { get; set; }

    /// <summary>PLL_SYS output frequency, in Hz, derived from its divider registers.</summary>
    double GetPllSysFrequency();

    /// <summary>PLL_USB output frequency, in Hz, derived from its divider registers.</summary>
    double GetPllUsbFrequency();

    /// <summary>
    /// Recomputes clkSys and clkPeri from the PLL and CLOCKS registers and updates the peripherals derived from them.
    /// Until firmware configures the clock tree, each keeps its default. Called by the PLL and CLOCKS peripherals when
    /// their registers change.
    /// </summary>
    void UpdateClocks();

    uint ReadUint32(uint address);

    uint ReadUint16(uint address);

    uint ReadUint8(uint address);

    void WriteUint32(uint address, uint value);

    /// <summary>
    /// A word write with JavaScript's number: the uint32 or the int32 a block works out (the DMA's byte-swapped word),
    /// which a peripheral is given as it is.
    /// </summary>
    void WriteUint32(uint address, long value);

    void WriteUint8(uint address, uint value);

    void WriteUint16(uint address, uint value);

    /// <summary>rpchip.ts's dma_clearDREQ.</summary>
    void DmaClearDREQ(int dreq);

    /// <summary>rpchip.ts's dma_setDREQ.</summary>
    void DmaSetDREQ(int dreq);

    IClock Clock { get; }

    void Reset();

    void SetInterrupt(int irq, bool value);

    void SetInterruptCore(int irq, bool value, int core);

    void UpdateIOInterrupt();

    void StepCores();

    void StepThings(double cycles);

    void Step();
}
