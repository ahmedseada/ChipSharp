namespace ChipSharp.Simulators.Pdk14;

public static partial class Pdk14Models
{
    /// <summary>
    /// The Padauk PMS152 (its 16-pin package): 1.25K words of OTP program memory and 80 bytes of RAM [PMS152 datasheet
    /// V1.10, 1.2; 5.1, Table 1: word 0 and 0x4E6-0x4FF the system's]; the ILRC about 55 kHz at 3 V [4.1]; CLKMD 0xF6
    /// after reset [6.3]; no factory IHRC trim (free-pdk's pms152.h names none), so no trim words here; PA0 and PA3-PA7,
    /// PA5 an input or open-drain output, and PB0-PB7 [3, the pin descriptions]; the I/O registers at the addresses of
    /// section 6's headings (6.1-6.23), as targets/chip/pms152.json gives them, ROP at 0x3a (free-pdk's pms152.h); the
    /// interrupt bits of INTEN and INTRQ [6.4, 6.5]. T16 and TM2; no TM3 (0x32-0x35 are kept bytes); ROP modeled at 0.
    /// The LPWM generators are not modeled (the runtime does not use them).
    /// </summary>
    public static Pdk14ChipModel Pms152 { get; } = new()
    {
        Name = "PMS152",
        RomWords = 1280,
        RamBytes = 80,
        TicksPerIlrc = 291, // 16 MHz / 291 = 54.98 kHz
        IoRegisters = new Dictionary<string, int>
        {
            ["flag"] = Pdk14Cpu.FlagAddress, ["sp"] = Pdk14Cpu.SpAddress, ["clkmd"] = 0x03, ["inten"] = 0x04,
            ["intrq"] = 0x05, ["t16m"] = 0x06, ["misc"] = 0x08, ["tm2b"] = 0x09, ["integs"] = 0x0C, ["padier"] = 0x0D,
            ["pbdier"] = 0x0E, ["pa"] = 0x10, ["pac"] = 0x11, ["paph"] = 0x12, ["pb"] = 0x14, ["pbc"] = 0x15,
            ["pbph"] = 0x16, ["tm2s"] = 0x17, ["tm2c"] = 0x1C, ["tm2ct"] = 0x1D, ["rop"] = 0x3A,
        },
        InterruptBits = new Dictionary<string, int>
        {
            ["pa0"] = 0, ["pb0"] = 1, ["t16"] = 2, ["tm2"] = 6,
        },
    };
}
