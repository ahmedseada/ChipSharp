using System.Globalization;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The ESP32-S3's internal analog I2C master at 0x6000_E000, which neither the TRM nor the SVD describes: as the S3's own
/// ROM drives it (esp32s3_rev0_rom.elf, esp-rom-elfs: rom_chip_i2c_readReg_org, rom_chip_i2c_writeReg, rom_get_i2c_hostid,
/// rom_get_i2c_read_mask, which ESP-IDF's REGI2C_WRITE_MASK calls on the S3 through rom_i2c_writeReg_Mask) and as ESP-IDF
/// drives the S2's, the same block at the same addresses, by registers (esp_rom_regi2c_esp32s2.c), with the one slave of
/// it chipsim models: the SAR ADCs' and the temperature sensor's block 0x69 (soc/esp32s3 regi2c_saradc.h).
/// <para>
/// A host's control register (0x6000_E000 for host 0, which the ROM picks for the block 0x69; 0x6000_E004 for host 1, which
/// it picks for the blocks 0x62 to 0x64) takes the slave (bits 0-7), the register (8-15), the data (16-23) and a write (bit
/// 24); a read puts the register's value in bits 16-23; BUSY (bit 25) reads 0, the command done at once. The SAR block
/// answers only on host 0, and only while ANA_CONFIG (0x6000_E044) clears its bit 18 (I2C_SAR_M, "clear to enable SAR",
/// set here after reset) and ANA_CONFIG2 (0x6000_E048) sets its bit 16 (ANA_SAR_CFG2): otherwise a write is lost, with a
/// line, and a read reads 0. Its registers are 0 after reset. A change of a field ESP-IDF sets is printed: each unit's
/// DREF (regs 2 and 5, bits 6:4), initial code (regs 1 and 0, 4 and 3: 12 bits) and the sensor's range, TSENS_DAC (reg 6,
/// bits 3:0).
/// </para>
/// <para>
/// The eFuses' BLOCK2 (SYS_DATA_PART1: EFUSE_RD_SYS_PART1_DATA0-7, 0x6000_705C on) of a calibrated chip
/// (BLK_VERSION_MAJOR 1, "ADC calib V1": esp_efuse_table.csv) with the SAR's initial codes: ADC1's at 0 dB 100 more than
/// ESP-IDF's 1850, the next attenuations 20, 30 and 40 more than its steps (esp_efuse_rtc_calib.c: + 90, + 0, + 70), so
/// 2200 at 12 dB; ADC2's 50 more than 2020, then 10, 20, 30: 2130 (<see cref="InitialCode"/>).
/// </para>
/// </summary>
internal sealed class EspS3AnalogI2c(SimulatedChip chip)
{
    public const uint Base = 0x6000_E000, EfuseBlock2 = 0x6000_705C;
    private const uint AnaConfig = 0x44, AnaConfig2 = 0x48, SarBlock = 0x69, SarMask = 1u << 18, SarCfg2 = 1u << 16;
    private const uint Write = 1u << 24;

    private static readonly uint[] Block2 = CalibratedBlock2();

    private readonly byte[] _sar = new byte[16];
    private readonly uint[] _control = new uint[2];
    private uint _config = 0x3FF00 | SarMask, _config2;
    private bool _lostPrinted;

    /// <summary>The initial code ESP-IDF writes for ADC1 (unit 0) or ADC2 at an attenuation (0-3), from the eFuses.</summary>
    public static uint InitialCode(int unit, int attenuation)
    {
        int[] diffs = unit == 0 ? [100, 20, 30, 40] : [50, 10, 20, 30];
        int[] steps = unit == 0 ? [1850, 90, 0, 70] : [2020, 0, 0, 0];
        var code = 0;
        for (var a = 0; a <= attenuation; a++)
        {
            code += diffs[a] + steps[a];
        }

        return (uint)code;
    }

    /// <summary>A unit's DREF (bits 6:4 of reg 2 or 5) as the block holds it.</summary>
    public uint Dref(int unit) => (uint)(_sar[unit == 0 ? 2 : 5] >> 4) & 7;

    /// <summary>A unit's initial code (12 bits: reg 1 or 4 the high 4, reg 0 or 3 the low 8) as the block holds it.</summary>
    public uint Code(int unit) => ((uint)(_sar[unit == 0 ? 1 : 4] & 0xF) << 8) | _sar[unit == 0 ? 0 : 3];

    /// <summary>The temperature sensor's range, TSENS_DAC (reg 6, bits 3:0).</summary>
    public uint TsensDac => (uint)_sar[6] & 0xF;

    public static bool Owns(uint address) => address - Base < 0x50 || address - EfuseBlock2 < 0x20;

    public uint Read(uint address)
    {
        if (address - EfuseBlock2 < 0x20)
        {
            return Block2[(address - EfuseBlock2) / 4];
        }

        return (address - Base) switch
        {
            0x00 or 0x04 => _control[(address - Base) / 4],
            AnaConfig => _config,
            AnaConfig2 => _config2,
            _ => 0,
        };
    }

    public void WriteRegister(uint address, uint value)
    {
        if (address - EfuseBlock2 < 0x20)
        {
            return; // read only
        }

        switch (address - Base)
        {
            case AnaConfig:
                _config = value;
                return;
            case AnaConfig2:
                _config2 = value;
                return;
            case 0x00 or 0x04:
                Command((int)(address - Base) / 4, value);
                return;
        }
    }

    private void Command(int host, uint value)
    {
        var slave = value & 0xFF;
        var register = (int)((value >> 8) & 0xFF);
        var answers = host == 0 && slave == SarBlock && register < _sar.Length && (_config & SarMask) == 0
            && (_config2 & SarCfg2) != 0;
        if ((value & Write) != 0)
        {
            if (answers)
            {
                Set(register, (byte)(value >> 16));
            }
            else if (slave == SarBlock && !_lostPrinted)
            {
                _lostPrinted = true;
                chip.Print(string.Format(CultureInfo.InvariantCulture,
                    "analog I2C: a write to the SAR block (0x69) on host {0} with ANA_CONFIG 0x{1:x8} and ANA_CONFIG2 0x{2:x8}: " +
                    "it answers on host 0 only while ANA_CONFIG's bit 18 is clear and ANA_CONFIG2's bit 16 set, so the write " +
                    "is lost", host, _config, _config2));
            }

            _control[host] = value & ~(1u << 25);
            return;
        }

        var data = answers ? _sar[register] : 0u;
        _control[host] = (value & ~(0xFFu << 16) & ~(1u << 25)) | (data << 16);
    }

    private void Set(int register, byte value)
    {
        var dref = new[] { Dref(0), Dref(1) };
        var code = new[] { Code(0), Code(1) };
        var dac = TsensDac;
        _sar[register] = value;
        for (var unit = 0; unit < 2; unit++)
        {
            if (Dref(unit) != dref[unit])
            {
                chip.Print($"analog I2C: SAR ADC{unit + 1} DREF {Dref(unit)}");
            }

            if (Code(unit) != code[unit])
            {
                chip.Print($"analog I2C: SAR ADC{unit + 1} initial code {Code(unit)}");
            }
        }

        if (TsensDac != dac)
        {
            chip.Print($"analog I2C: TSENS_DAC {TsensDac}");
        }
    }

    /// <summary>BLOCK2's eight words: BLK_VERSION_MAJOR 1 and the initial codes' fields (esp_efuse_table.csv's bits).</summary>
    private static uint[] CalibratedBlock2()
    {
        var words = new uint[8];
        void Put(int bit, int count, uint value)
        {
            for (var i = 0; i < count; i++)
            {
                if (((value >> i) & 1) != 0)
                {
                    words[(bit + i) / 32] |= 1u << ((bit + i) % 32);
                }
            }
        }

        Put(128, 2, 1);       // BLK_VERSION_MAJOR: ADC calib V1
        Put(149, 8, 100);     // ADC1_INIT_CODE_ATTEN0
        Put(157, 6, 20);      // ADC1_INIT_CODE_ATTEN1
        Put(163, 6, 30);      // ADC1_INIT_CODE_ATTEN2
        Put(169, 6, 40);      // ADC1_INIT_CODE_ATTEN3
        Put(175, 8, 50);      // ADC2_INIT_CODE_ATTEN0
        Put(183, 6, 10);      // ADC2_INIT_CODE_ATTEN1
        Put(189, 6, 20);      // ADC2_INIT_CODE_ATTEN2
        Put(195, 6, 30);      // ADC2_INIT_CODE_ATTEN3
        return words;
    }
}
