// Stand-ins for the RP2350 blocks W2 ports in this phase (W6e P4): each has rp2350js's constructor and the members the
// chip (RP2350.cs) calls, and answers on the bus as UnimplementedPeripheral does. ChipSharp's own, not rp2350js's: W2
// deletes this file when its ports (named as these are) are merged.

namespace ChipSharp.Simulators.Rp2350;

/// <summary>Which pads a PADS block has (pads_rp2350.ts's IIOBank, 'bank0' or 'qspi').</summary>
public enum IIOBank
{
    Qspi,
    Bank0,
}

/// <summary>A UART's DMA requests (uart.ts's IUARTDMAChannels): DREQChannel2350 numbers.</summary>
public readonly record struct IUARTDMAChannels(int Rx, int Tx);

public class RPClocks(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    /// <summary>clk_sys in Hz, from the registers: 0 until the program sets the clock tree up.</summary>
    public double SysFreq => 0;

    /// <summary>clk_peri in Hz, from the registers: 0 until the program sets the clock tree up.</summary>
    public double PeriFreq => 0;
}

public class RP2350PLL(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    /// <summary>The PLL's output in Hz, from its registers.</summary>
    public double Frequency => 0;
}

public class RP2350IO(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RP2350PADS(IRPChip rpchip, string name, IIOBank bank) : BasePeripheral<IRPChip>(rpchip, name)
{
    public IIOBank Bank { get; } = bank;
}

public class RPIOQSPI(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RPXIPQMI(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    /// <summary>The IO_QSPI block, whose bitbanged chip select the QMI follows (the chip sets it).</summary>
    public RPIOQSPI? IoQspi { get; set; }
}

public class RPReset(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RP2350PSM(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RP2350POWMAN(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RPWatchdog(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    /// <summary>What a watchdog timeout does (the chip sets it: a reset of the chip).</summary>
    public Action? OnWatchdogTrigger { get; set; }

    public void Reset()
    {
    }
}

public class RPTimer(IRPChip rpchip, string name, int timerIrqBase) : BasePeripheral<IRPChip>(rpchip, name)
{
    public int Timer_irq_base { get; } = timerIrqBase;
}

public class RPUART(IRPChip rpchip, string name, int irq, IUARTDMAChannels dreq) : BasePeripheral<IRPChip>(rpchip, name)
{
    public int Irq { get; } = irq;

    public IUARTDMAChannels Dreq { get; } = dreq;

    /// <summary>clk_peri changed: the baud rate is worked out again.</summary>
    public void ClkPeriChanged()
    {
    }
}

public class RPBootRAM(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    public override bool ByteAddressable() => true;
}

public class RP2350TRNG(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RP2350SHA256(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RP2350OTP(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    public override void WriteUint32(uint offset, long value)
    {
    }
}

public class RP2350OTPData(IRPChip rpchip, string name, RP2350OTP otp) : BasePeripheral<IRPChip>(rpchip, name)
{
    public RP2350OTP Otp { get; } = otp;
}

public class RP2350SysInfo(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RP2350SysCfg(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);

public class RPTBMAN(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);
