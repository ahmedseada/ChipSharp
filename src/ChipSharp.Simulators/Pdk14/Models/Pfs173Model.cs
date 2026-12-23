using ChipSharp.Isa.Padauk;

namespace ChipSharp.Simulators.Pdk14;

public static partial class Pdk14Models
{
    /// <summary>
    /// The Padauk PFS173 (its 16-pin package, S16 and D16), a PDK15 chip: 3K words of MTP program memory and 256 bytes of
    /// RAM [PFS173 datasheet V1.05, 1.2; 5.1, Table 1: 0xBC0-0xBFF the system's]; the ILRC about 93 kHz at 5 V [4.1];
    /// CLKMD 0xF6 after reset [6.3]; the factory's IHRC trim at word 0xBED and bandgap trim at 0xBEE, each a <c>ret k</c>
    /// (free-pdk's pdk-includes, device/pfs173.h); PA0 and PA3-PA7, PA5 an input or open-drain output, and PB0-PB7 [3, the
    /// 16-pin figure; 8] (port C, only in the 20-pin packages, is left out); the I/O registers at the addresses of section
    /// 6's headings (6.1-6.37: PB at 0x13, MISC at 0x26, TM2 at 0x30-0x33, TM3 at 0x34-0x37) and ROP at 0x67
    /// (pfs173.h), as the research gives them (the padauk-cores handoff, 4.2) and targets/chip/pfs173.json is to; the
    /// interrupt bits of INTEN and INTRQ with ROP 0: PA0 0, PB0 1, T16 2, TM2 6, TM3 7 (the ADC's 3, the comparator's 4 and
    /// the PWMG's 5 are not modeled) [6.4, 6.5]. T16, TM2, TM3 and ROP (modeled at 0). xor io, a stops the run: free-pdk's
    /// PDK15 table marks it not supported on the PFS173 though the datasheet (7.4) lists it, and until a real chip
    /// answers ChipSharp does not use it there (the coordinator's decision on the handoff's Q1).
    /// </summary>
    public static Pdk14ChipModel Pfs173 { get; } = new()
    {
        Name = "PFS173",
        Core = PdkCore.Pdk15,
        RomWords = 3072,
        RamBytes = 256,
        TicksPerIlrc = 172, // 16 MHz / 172 = 93.02 kHz
        IhrcTrimWord = 0xBED,
        BandgapTrimWord = 0xBEE,
        IoRegisters = new Dictionary<string, int>
        {
            ["flag"] = Pdk14Cpu.FlagAddress, ["sp"] = Pdk14Cpu.SpAddress, ["clkmd"] = 0x03, ["inten"] = 0x04,
            ["intrq"] = 0x05, ["t16m"] = 0x06, ["integs"] = 0x0C, ["padier"] = 0x0D, ["pbdier"] = 0x0E, ["pa"] = 0x10,
            ["pac"] = 0x11, ["paph"] = 0x12, ["pb"] = 0x13, ["pbc"] = 0x14, ["pbph"] = 0x15, ["misc"] = 0x26,
            ["tm2c"] = 0x30, ["tm2ct"] = 0x31, ["tm2s"] = 0x32, ["tm2b"] = 0x33, ["tm3c"] = 0x34, ["tm3ct"] = 0x35,
            ["tm3s"] = 0x36, ["tm3b"] = 0x37, ["rop"] = 0x67,
        },
        InterruptBits = new Dictionary<string, int>
        {
            ["pa0"] = 0, ["pb0"] = 1, ["t16"] = 2, ["tm2"] = 6, ["tm3"] = 7,
        },
        Unsupported = new Dictionary<PdkOp, string>
        {
            [PdkOp.XorIoA] = "the PFS173 may not have xor io, a: free-pdk's PDK15 table marks it not supported there, " +
                "though its datasheet (7.4) lists it; until a real chip answers, ChipSharp toggles a pin without it on PDK15",
        },
    };
}
