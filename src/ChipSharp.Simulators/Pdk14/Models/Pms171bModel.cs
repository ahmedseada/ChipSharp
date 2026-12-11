namespace ChipSharp.Simulators.Pdk14;

public static partial class Pdk14Models
{
    /// <summary>
    /// The Padauk PMS171B (its 16-pin package): 1.5K words of OTP program memory and 96 bytes of RAM [PMS171B datasheet
    /// V1.07, 1.2; 5.1, Table 1: word 0 and 0x5E8-0x5FF the system's]; the ILRC about 56 kHz at 5 V [4.1] (free-pdk's
    /// pms171b.h says 50000; the datasheet's is taken); CLKMD 0xF6 after reset [6.3]; no factory IHRC trim (free-pdk's
    /// pms171b.h names none), so no trim words here; PA0 and PA3-PA7, PA5 an input or open-drain output, and PB0-PB7, PB0
    /// an input or open-drain output with no pull-high [3, the pin descriptions; 6.17: PBPH bit 0 reserved]; the I/O
    /// registers at the addresses of section 6's headings, as targets/chip/pms171b.json gives them: MISC at 0x17, TM2S
    /// at 0x1e and TM3B at 0x3f [6.19, 6.24, 6.28], ROP at 0x3a (free-pdk's pms171b.h); the interrupt bits of INTEN and
    /// INTRQ [6.4, 6.5]. T16, TM2 and TM3; ROP modeled at 0.
    /// </summary>
    public static Pdk14ChipModel Pms171b { get; } = new()
    {
        Name = "PMS171B",
        RomWords = 1536,
        RamBytes = 96,
        TicksPerIlrc = 286, // 16 MHz / 286 = 55.94 kHz
        PortBPushPull = 0xFE,
        PortBPullHigh = 0xFE,
        IoRegisters = new Dictionary<string, int>
        {
            ["flag"] = Pdk14Cpu.FlagAddress, ["sp"] = Pdk14Cpu.SpAddress, ["clkmd"] = 0x03, ["inten"] = 0x04,
            ["intrq"] = 0x05, ["t16m"] = 0x06, ["tm2b"] = 0x09, ["integs"] = 0x0C, ["padier"] = 0x0D, ["pbdier"] = 0x0E,
            ["pa"] = 0x10, ["pac"] = 0x11, ["paph"] = 0x12, ["pb"] = 0x14, ["pbc"] = 0x15, ["pbph"] = 0x16,
            ["misc"] = 0x17, ["tm2c"] = 0x1C, ["tm2ct"] = 0x1D, ["tm2s"] = 0x1E, ["tm3c"] = 0x32, ["tm3ct"] = 0x33,
            ["tm3s"] = 0x34, ["rop"] = 0x3A, ["tm3b"] = 0x3F,
        },
        InterruptBits = new Dictionary<string, int>
        {
            ["pa0"] = 0, ["pb0"] = 1, ["t16"] = 2, ["tm2"] = 6, ["tm3"] = 7,
        },
    };
}
