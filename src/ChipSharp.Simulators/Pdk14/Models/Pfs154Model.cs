namespace ChipSharp.Simulators.Pdk14;

public static partial class Pdk14Models
{
    /// <summary>
    /// The Padauk PFS154 (its 16-pin package): 2K words of MTP program memory and 128 bytes of RAM [PFS154 datasheet
    /// V1.07, 1.2]; the ILRC about 55 kHz at 3 V [4.1, IPD's conditions]; CLKMD 0xF6 after reset [6.3]; the factory's
    /// IHRC trim at word 0x7ED and bandgap trim at 0x7EE, each a <c>ret k</c> (free-pdk's pdk-includes,
    /// device/pfs154.h); PA0 and PA3-PA7, PA5 an input or open-drain output, and PB0-PB7 [3, the pin pages; 5.9]; the
    /// I/O registers at the addresses of section 6's headings (6.1-6.25), as targets/chip/pfs154.json gives them; the
    /// interrupt bits of INTEN and INTRQ [6.4, 6.5]. T16, TM2 and TM3; no ROP.
    /// </summary>
    public static Pdk14ChipModel Pfs154 { get; } = new()
    {
        Name = "PFS154",
        RomWords = 2048,
        RamBytes = 128,
        TicksPerIlrc = 291,
        IhrcTrimWord = 0x7ED,
        BandgapTrimWord = 0x7EE,
        IoRegisters = new Dictionary<string, int>
        {
            ["flag"] = Pdk14Cpu.FlagAddress, ["sp"] = Pdk14Cpu.SpAddress, ["clkmd"] = 0x03, ["inten"] = 0x04,
            ["intrq"] = 0x05, ["t16m"] = 0x06, ["misc"] = 0x08, ["tm2b"] = 0x09, ["integs"] = 0x0C, ["padier"] = 0x0D,
            ["pbdier"] = 0x0E, ["pa"] = 0x10, ["pac"] = 0x11, ["paph"] = 0x12, ["pb"] = 0x14, ["pbc"] = 0x15,
            ["pbph"] = 0x16, ["tm2s"] = 0x17, ["tm2c"] = 0x1C, ["tm2ct"] = 0x1D, ["tm3c"] = 0x32, ["tm3ct"] = 0x33,
            ["tm3s"] = 0x34, ["tm3b"] = 0x35,
        },
        InterruptBits = new Dictionary<string, int>
        {
            ["pa0"] = 0, ["pb0"] = 1, ["t16"] = 2, ["tm2"] = 6, ["tm3"] = 7,
        },
    };
}
