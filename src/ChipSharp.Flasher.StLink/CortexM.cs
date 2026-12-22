namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The Cortex-M core behind the probe (an ST-LINK, a CMSIS-DAP probe: <see cref="IArmTarget"/>), through its debug and
/// system registers (Arm's ARMv7-M Architecture Reference Manual, DDI 0403E: B3.2.3 CPUID, B3.2.6 AIRCR, C1.6.2 DHCSR,
/// C1.6.5 DEMCR): stopped (halted) before its flash is written, so that no program of its own runs meanwhile; reset and
/// stopped at its first instruction, so that its clocks and peripherals are as they are after a reset (the STM32F1's
/// flash needs its HSI clock on, which it is then: PM0075, 1.2); reset again to run the new program; let go of when
/// nothing was written.
/// </summary>
internal sealed class CortexM(IArmTarget target, Action<int> sleep)
{
    /// <summary>CPUID: the core's part number in bits 15-4 (0xC23 a Cortex-M3, 0xC24 an M4, 0xC27 an M7).</summary>
    public const uint Cpuid = 0xE000ED00;

    /// <summary>AIRCR: written with its key, SYSRESETREQ asks for a system reset.</summary>
    public const uint Aircr = 0xE000ED0C;

    /// <summary>DHCSR: written with its key, C_DEBUGEN turns halting debug on and C_HALT stops the core; S_HALT reads whether it has.</summary>
    public const uint Dhcsr = 0xE000EDF0;

    /// <summary>DEMCR: VC_CORERESET makes the core stop at its first instruction after a reset (a vector catch).</summary>
    public const uint Demcr = 0xE000EDFC;

    internal const uint DhcsrKey = 0xA05F0000, DebugEnable = 1u << 0, HaltBit = 1u << 1, Halted = 1u << 17;
    internal const uint CoreResetCatch = 1u << 0;
    internal const uint AircrKey = 0x05FA0000, SystemResetRequest = 1u << 2;

    /// <summary>How long the core may take to stop, after a halt or a reset (milliseconds).</summary>
    public const int HaltTimeout = 1000;

    /// <summary>The core's part number (CPUID bits 15-4).</summary>
    public int PartNumber() => (int)((target.ReadWord(Cpuid) >> 4) & 0xFFF);

    /// <summary>"Cortex-M3" for a part number; null for one not known here.</summary>
    public static string? Name(int partNumber) => partNumber switch
    {
        0xC20 => "Cortex-M0",
        0xC60 => "Cortex-M0+",
        0xC23 => "Cortex-M3",
        0xC24 => "Cortex-M4",
        0xC27 => "Cortex-M7",
        0xD21 => "Cortex-M33",
        _ => null,
    };

    /// <summary>Stops the core where it is (DHCSR: C_DEBUGEN and C_HALT), and waits until it has (S_HALT).</summary>
    public void Halt()
    {
        target.WriteWord(Dhcsr, DhcsrKey | DebugEnable | HaltBit);
        WaitHalted("stop");
    }

    /// <summary>
    /// Resets the chip and stops its core at the first instruction: DHCSR halts it, DEMCR's VC_CORERESET catches the reset,
    /// AIRCR's SYSRESETREQ resets the whole chip (the debug registers stay), then S_HALT is awaited and the catch cleared.
    /// The write of AIRCR may get no good answer, as the chip resets under it; while it resets, the probe's reads may fail,
    /// and are tried again.
    /// </summary>
    public void ResetAndHalt()
    {
        target.WriteWord(Dhcsr, DhcsrKey | DebugEnable | HaltBit);
        var demcr = target.ReadWord(Demcr);
        target.WriteWord(Demcr, demcr | CoreResetCatch);
        RequestReset();
        WaitHalted("stop after its reset");
        target.WriteWord(Demcr, demcr & ~CoreResetCatch);
    }

    /// <summary>
    /// Connect under reset, once the probe has connected over SWD with the reset pin held low: halting debug on and the reset
    /// caught (the debug registers can be written while the chip is held in reset: RM0008 31.11 and RM0383 23.11,
    /// "Capability of the debugger host to connect under system reset"), the pin let go, and the core stops at its first
    /// instruction, before any of the old program has run.
    /// </summary>
    public void HaltOutOfReset()
    {
        target.WriteWord(Dhcsr, DhcsrKey | DebugEnable | HaltBit);
        var demcr = target.ReadWord(Demcr);
        target.WriteWord(Demcr, demcr | CoreResetCatch);
        target.Reset(hold: false);
        WaitHalted("stop as its reset pin was let go");
        target.WriteWord(Demcr, demcr & ~CoreResetCatch);
    }

    /// <summary>Resets the chip to run its program: no reset catch, halting debug off (the core leaves its halt), then SYSRESETREQ.</summary>
    public void ResetAndRun()
    {
        var demcr = target.ReadWord(Demcr);
        target.WriteWord(Demcr, demcr & ~CoreResetCatch);
        target.WriteWord(Dhcsr, DhcsrKey);
        RequestReset();
    }

    /// <summary>Lets the core run on from where it stopped (halting debug off), as when nothing was written.</summary>
    public void Resume() => target.WriteWord(Dhcsr, DhcsrKey);

    private void RequestReset()
    {
        try
        {
            target.WriteWord(Aircr, AircrKey | SystemResetRequest);
        }
        catch (Exception e) when (target.Failure(e) is not null)
        {
            // the chip reset under the write, which got no good answer: what follows reads whether it did
        }
    }

    private void WaitHalted(string what)
    {
        Exception? last = null;
        for (var waited = 0; ; waited += 10)
        {
            try
            {
                if ((target.ReadWord(Dhcsr) & Halted) != 0)
                {
                    return;
                }
            }
            catch (Exception e) when (target.Failure(e) is { } failure && failure != ArmFailure.Unsupported)
            {
                last = e;
            }

            if (waited >= HaltTimeout)
            {
                throw new CoreException($"The chip's core did not {what}" + (last is null ? "" : $" ({last.Message})"));
            }

            sleep(10);
        }
    }
}

/// <summary>The core did not do what it was asked (stop, stop after a reset): the message says what.</summary>
internal sealed class CoreException(string message) : IOException(message);
