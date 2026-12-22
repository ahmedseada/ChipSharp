// The chip of a fake: IRPChip's members, each throwing unless the fake gives it, as a member the Node side's fake chip
// does not have fails there. rp2350js's core and PPB use only the memory, the logger, console.warn, the cores, the clock,
// clk_sys, onTrace, the PPB and the SIO (IM33Chip's summary); Timer32 and the unimplemented peripheral the logger.
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Rp2040;
using ChipSharp.Simulators.Rp2350;
using GPIOPin = ChipSharp.Simulators.Rp2350.GPIOPin;
using RPPIO = ChipSharp.Simulators.Rp2350.RPPIO;

namespace M33Diff;

internal abstract class FakeChipBase : IRPChip
{
    private static NotSupportedException Missing(string name) => new($"the fake chip has no {name}");

    public abstract ILogger Logger { get; }

    public abstract TextWriter ConsoleWarn { get; }

    public virtual string Identifier => throw Missing(nameof(Identifier));

    public virtual string Disassembly => throw Missing(nameof(Disassembly));

    public virtual IReadOnlyList<CortexM33Core> Core => throw Missing(nameof(Core));

    public virtual int CurrentCore { get => throw Missing(nameof(CurrentCore)); set => throw Missing(nameof(CurrentCore)); }

    public virtual IReadOnlyList<GPIOPin> Qspi => throw Missing(nameof(Qspi));

    public virtual IReadOnlyList<GPIOPin> Gpio => throw Missing(nameof(Gpio));

    public virtual IReadOnlyList<RPPIO> Pio => throw Missing(nameof(Pio));

    public virtual byte[] Flash => throw Missing(nameof(Flash));

    public virtual byte[] Sram => throw Missing(nameof(Sram));

    public virtual byte[] UsbDPRAM => throw Missing(nameof(UsbDPRAM));

    public virtual double Cycles => throw Missing(nameof(Cycles));

    public virtual double ClkSys => throw Missing(nameof(ClkSys));

    public virtual double ClkPeri => throw Missing(nameof(ClkPeri));

    public virtual double XoscFreq { get => throw Missing(nameof(XoscFreq)); set => throw Missing(nameof(XoscFreq)); }

    public virtual double RoscFreq { get => throw Missing(nameof(RoscFreq)); set => throw Missing(nameof(RoscFreq)); }

    public virtual IClock Clock => throw Missing(nameof(Clock));

    public virtual void LoadBootrom(uint[] bootromData) => throw Missing(nameof(LoadBootrom));

    public virtual void LoadDisassembly(string dis) => throw Missing(nameof(LoadDisassembly));

    public virtual void OnTrace(int coreNumber, uint pc, string tag) => throw Missing(nameof(OnTrace));

    public virtual uint GpioValues(int startIndex) => throw Missing(nameof(GpioValues));

    public virtual bool GpioRawOutputValue(int index) => throw Missing(nameof(GpioRawOutputValue));

    public virtual bool GpioRawOutputEnable(int index) => throw Missing(nameof(GpioRawOutputEnable));

    public virtual void GpioInputValueHasBeenSet(int index) => throw Missing(nameof(GpioInputValueHasBeenSet));

    public virtual void UpdatePioActiveLists() => throw Missing(nameof(UpdatePioActiveLists));

    public virtual void InvalidateFlashDecode(uint address, int len) => throw Missing(nameof(InvalidateFlashDecode));

    public virtual double GetPllSysFrequency() => throw Missing(nameof(GetPllSysFrequency));

    public virtual double GetPllUsbFrequency() => throw Missing(nameof(GetPllUsbFrequency));

    public virtual void UpdateClocks() => throw Missing(nameof(UpdateClocks));

    public virtual uint ReadUint32(uint address) => throw Missing(nameof(ReadUint32));

    public virtual uint ReadUint16(uint address) => throw Missing(nameof(ReadUint16));

    public virtual uint ReadUint8(uint address) => throw Missing(nameof(ReadUint8));

    public virtual void WriteUint32(uint address, uint value) => throw Missing(nameof(WriteUint32));

    public virtual void WriteUint32(uint address, long value) => throw Missing(nameof(WriteUint32));

    public virtual void WriteUint8(uint address, uint value) => throw Missing(nameof(WriteUint8));

    public virtual void WriteUint16(uint address, uint value) => throw Missing(nameof(WriteUint16));

    public virtual void DmaClearDREQ(int dreq) => throw Missing(nameof(DmaClearDREQ));

    public virtual void DmaSetDREQ(int dreq) => throw Missing(nameof(DmaSetDREQ));

    public virtual void Reset() => throw Missing(nameof(Reset));

    public virtual void SetInterrupt(int irq, bool value) => throw Missing(nameof(SetInterrupt));

    public virtual void SetInterruptCore(int irq, bool value, int core) => throw Missing(nameof(SetInterruptCore));

    public virtual void UpdateIOInterrupt() => throw Missing(nameof(UpdateIOInterrupt));

    public virtual void StepCores() => throw Missing(nameof(StepCores));

    public virtual void StepThings(double cycles) => throw Missing(nameof(StepThings));

    public virtual void Step() => throw Missing(nameof(Step));
}
