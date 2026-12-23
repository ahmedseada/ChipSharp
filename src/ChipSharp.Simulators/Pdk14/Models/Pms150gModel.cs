using ChipSharp.Isa.Padauk;

namespace ChipSharp.Simulators.Pdk14;

public static partial class Pdk14Models
{
    /// <summary>
    /// The Padauk PMS150G (its 8-pin packages, S08, D08 and U08), the PMS150C's successor on the PDK13 core: 1K words of
    /// OTP program memory and 64 bytes of RAM [PMS150G datasheet V0.12, 1.2; 5.1, Table 1: 0x3F0-0x3FF the system's]; the
    /// ILRC about 57 kHz [4.1, fILRC; free-pdk's pdk-includes, device/pms150g.h: ILRC_FREQ 57000]; CLKMD 0xF6 after reset
    /// [6.3]; no factory IHRC trim (pms150g.h names none), so no trim words here; PA0 and PA3-PA7, PA5 an open-drain
    /// output with the blank fuse every ChipSharp program has [8, 9.1.1 (3); pms150g.h: "Blank IC Values 0x0FFD ... PA5
    /// Open Drain"], and no port B [3]. The I/O registers at the addresses of section 6's headings (6.1-6.20), the
    /// PMS150C's [<see cref="Pms150c"/>] as targets/chip/pms150g.json gives them; its pull-lows (PAPL, 0x13, 6.13), which
    /// the runtime does not drive, are not modelled. The interrupt bits of INTEN and INTRQ: PA0 0, T16 2, TM2 6 (the
    /// comparator's 4 is not modelled) [6.4, 6.5]. T16 and TM2 only; TM2's output codes 10 PA3 and 11 PA4, 01 reserved
    /// [6.17]; the timers' pin clocks PA0 and PA4 [6.6, 6.17]. Its program memory is scrambled in the chip (free-pdk's
    /// development table): a programmer's business, not the core's, which runs the program's own words, as here.
    /// </summary>
    public static Pdk14ChipModel Pms150g { get; } = new()
    {
        Name = "PMS150G",
        Core = PdkCore.Pdk13,
        RomWords = 1024,
        RamBytes = 64,
        TicksPerIlrc = 281, // 16 MHz / 281 = 56.94 kHz
        PortBPins = 0,
        Tm2Outputs = [null, null, "PA3", "PA4"],
        IoRegisters = new Dictionary<string, int>
        {
            ["flag"] = Pdk14Cpu.FlagAddress, ["sp"] = Pdk14Cpu.SpAddress, ["clkmd"] = 0x03, ["inten"] = 0x04,
            ["intrq"] = 0x05, ["t16m"] = 0x06, ["tm2b"] = 0x09, ["integs"] = 0x0C, ["padier"] = 0x0D, ["pa"] = 0x10,
            ["pac"] = 0x11, ["paph"] = 0x12, ["tm2s"] = 0x17, ["misc"] = 0x1B, ["tm2c"] = 0x1C, ["tm2ct"] = 0x1D,
        },
        InterruptBits = new Dictionary<string, int>
        {
            ["pa0"] = 0, ["t16"] = 2, ["tm2"] = 6,
        },
    };
}
