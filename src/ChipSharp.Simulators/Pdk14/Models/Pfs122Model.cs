namespace ChipSharp.Simulators.Pdk14;

public static partial class Pdk14Models
{
    /// <summary>
    /// The Padauk PFS122 (its 16-pin package, S16A), the PFS172's replacement with its register map: 2K words of MTP
    /// program memory and 128 bytes of RAM [PFS122 datasheet V0.05, 1.2]; the ILRC about 56 kHz at 5 V [4.1, as the
    /// PFS172's]; CLKMD 0xF6 after reset [6.3]; PA0 and PA3-PA7, every one a push-pull output, PA5 too [2, the pin table:
    /// "two-state output"], and PB0-PB7; the I/O registers at the addresses of section 6's headings (6.1-6.33: PB at
    /// 0x15, MISC at 0x26, TM2 at 0x30-0x33, TM3 at 0x34-0x37), as targets/chip/pfs122.json gives them; the interrupt bits
    /// of INTEN and INTRQ [6.4, 6.5]. T16, TM2, TM3 and ROP. Assumed from the PFS172 (free-pdk has no header of the
    /// PFS122; its pfs172.h), as the target file says: the factory's IHRC trim at word 0x7ED and bandgap trim at 0x7EE,
    /// and ROP at 0x3D. The pull-lows (PAPL 0x13, PBPL 0x18) are kept as bytes, not modeled.
    /// </summary>
    public static Pdk14ChipModel Pfs122 { get; } = new()
    {
        Name = "PFS122",
        RomWords = 2048,
        RamBytes = 128,
        TicksPerIlrc = 286,
        IhrcTrimWord = 0x7ED,
        BandgapTrimWord = 0x7EE,
        PortAPushPull = 0xFF,
        IoRegisters = new Dictionary<string, int>
        {
            ["flag"] = Pdk14Cpu.FlagAddress, ["sp"] = Pdk14Cpu.SpAddress, ["clkmd"] = 0x03, ["inten"] = 0x04,
            ["intrq"] = 0x05, ["t16m"] = 0x06, ["integs"] = 0x0C, ["padier"] = 0x0D, ["pbdier"] = 0x0E, ["pa"] = 0x10,
            ["pac"] = 0x11, ["paph"] = 0x12, ["pb"] = 0x15, ["pbc"] = 0x16, ["pbph"] = 0x17, ["misc"] = 0x26,
            ["tm2c"] = 0x30, ["tm2ct"] = 0x31, ["tm2s"] = 0x32, ["tm2b"] = 0x33, ["tm3c"] = 0x34, ["tm3ct"] = 0x35,
            ["tm3s"] = 0x36, ["tm3b"] = 0x37, ["rop"] = 0x3D,
        },
        InterruptBits = new Dictionary<string, int>
        {
            ["pa0"] = 0, ["pb0"] = 1, ["t16"] = 2, ["tm2"] = 6, ["tm3"] = 7,
        },
    };
}
