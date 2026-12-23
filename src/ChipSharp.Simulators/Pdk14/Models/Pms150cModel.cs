using ChipSharp.Isa.Padauk;

namespace ChipSharp.Simulators.Pdk14;

public static partial class Pdk14Models
{
    /// <summary>
    /// The Padauk PMS150C (its 8-pin packages, S08 and D08), a PDK13 chip: 1K words of OTP program memory and 64 bytes of
    /// RAM [PMS150C datasheet V1.13, 1.2; 5.1, Table 1: 0x3F0-0x3FF the system's]; the ILRC about 59 kHz [4.1]; CLKMD
    /// 0xF6 after reset [6.3]; no factory IHRC trim (free-pdk's pdk-includes, device/pms150c.h, names none), so no trim
    /// words here; PA0 and PA3-PA7, PA5 an input or open-drain output, and no port B [3, the pin figure and table]; the I/O
    /// registers at the addresses of section 6's headings (6.1-6.19: MISC at 0x1b, no PB, no TM3, no ROP), as the
    /// research gives them (the padauk-cores handoff, 4.1) and targets/chip/pms150c.json is to; the interrupt bits of INTEN
    /// and INTRQ: PA0 0, T16 2, TM2 6 (the comparator's 4 is not modeled) [6.4, 6.5]. T16 and TM2 only; TM2's output codes
    /// 10 PA3 and 11 PA4, 01 reserved [6.16]; the timers' pin clocks PA0 and PA4 (no PB0). PADIER's bits 2-1 ("keep 00")
    /// change nothing here, as every PADIER bit.
    /// </summary>
    public static Pdk14ChipModel Pms150c { get; } = new()
    {
        Name = "PMS150C",
        Core = PdkCore.Pdk13,
        RomWords = 1024,
        RamBytes = 64,
        TicksPerIlrc = 271, // 16 MHz / 271 = 59.04 kHz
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
