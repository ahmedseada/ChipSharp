using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Esp32c5;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The ESP32-S3's peripherals of ChipSharp.Hardware's serial ports, buses and outputs, as chipsim's "esp32s3" runs them
/// (<see cref="EspXtensaChip"/> asks this first for an address of theirs): UART1 and UART2 (<see cref="EspUart"/>, the S3's
/// UART, the sources UART1 28 and UART2 29), the LEDC, I2C0 and I2C1, and GP-SPI2 and GP-SPI3 (the ESP32-C5's models,
/// <see cref="Esp32c5Ledc"/>, <see cref="Esp32c5I2c"/> and <see cref="Esp32c5Spi"/>: the same generation of each, register
/// for register, with the S3's <see cref="LedcLayout"/> and clocks), the SAR ADCs and the temperature sensor
/// (<see cref="EspS3Adc"/>) with the analog I2C master's SAR block they are set through and the eFuses' calibration of
/// them (<see cref="EspS3AnalogI2c"/>), and SYSTEM_PERIP_CLK_EN0 and _EN1 and SYSTEM_PERIP_RST_EN0 and _EN1 for them (the S3's TRM,
/// System Registers; ESP-IDF's soc/esp32s3 system_reg.h): a peripheral whose clock bit is clear reads 0 and takes no write
/// (CLK_EN0 resets to 0xF9C1E06F, CLK_EN1 to 0x600: all of these clocked), and a write of its reset bit resets it. Their
/// clocks: the LEDC's LEDC_CONF.APB_CLK_SEL (1 APB, 2 RC_FAST, 3 XTAL), an I2C controller's CLK_CONF (SCLK_SEL 0: XTAL, 1:
/// RC_FAST, over SCLK_DIV_NUM + 1), an SPI controller's CLK_GATE (MST_CLK_SEL 0: XTAL, 1: the PLL's 80 MHz). And the RMT's
/// TX channels (<see cref="EspRmt2"/>, 0x6001_6000, SYSTEM_PERIP_CLK_EN0's and RST_EN0's bit 9), their clock RMT_SYS_CONF's
/// (SCLK_SEL 1 APB, 2 RC_FAST, 3 XTAL: <see cref="EspRmt2.SysConfSclk"/>), what the model does not do stopping the run
/// (<see cref="Stop"/>).
/// <para>
/// The pins, through the GPIO matrix (IO MUX function 1, the GPIO; <see cref="EspGpio"/>'s peripheral side): an LEDC
/// channel's PWM (signals 73-80), an RMT TX channel's output (81-84: driven, not measured as PWM), UART1's and UART2's TX (15, 18: idle high; their bytes go to the ports' monitors while a
/// pin carries TX, and come in while RX reads one), the I2C lines (89-92: open-drain, let go), the SPI clocks (101, 66: at
/// their idle level) and MOSI (103, 68: low between transfers). The I2C and SPI devices are on the buses whatever the
/// pins, as on the C5; MISO reads 0 while FSPIQ (102) or SPI3_Q (67) reads no pin.
/// </para>
/// </summary>
internal sealed class EspS3Peripherals
{
    private const uint Uart1Base = 0x6001_0000, Uart2Base = 0x6002_E000, LedcBase = 0x6001_9000, I2c0Base = 0x6001_3000,
        I2c1Base = 0x6002_7000, Spi2Base = 0x6002_4000, Spi3Base = 0x6002_5000, SensBase = 0x6000_8800, PcntBase = 0x6001_7000,
        RmtBase = 0x6001_6000;
    private const uint ClkEn0 = 0x600C_0018, ClkEn1 = 0x600C_001C, RstEn0 = 0x600C_0020, RstEn1 = 0x600C_0024;
    private const uint LedcConf = 0xD0;

    // SYSTEM_PERIP_CLK_EN0's (and RST_EN0's) bits, and CLK_EN1's UART2 (system_reg.h)
    private const uint Uart1Bit = 1 << 5, Spi2Bit = 1 << 6, I2c0Bit = 1 << 7, LedcBit = 1 << 11, Spi3Bit = 1 << 16,
        I2c1Bit = 1 << 18, Uart2Bit = 1 << 9, PcntBit = 1 << 10, RmtBit = 1 << 9;

    // The GPIO matrix's signals (soc/esp32s3 gpio_sig_map.h)
    private const int LedcSignal0 = 73, RmtSignal0 = 81, Uart1Signal = 15, Uart2Signal = 18, Spi2Clock = 101, Spi2Miso = 102, Spi2Mosi = 103,
        Spi3Clock = 66, Spi3Miso = 67, Spi3Mosi = 68;

    private readonly EspGpio _gpio;
    private readonly Action _replan;
    private readonly Esp32c5Ledc _ledc;
    private readonly Esp32c5I2c[] _i2c;
    private readonly Esp32c5Spi[] _spi;
    private readonly EspS3Adc _adc;
    private readonly EspS3AnalogI2c _analogI2c;
    private readonly EspRmt2 _rmt;
    private uint _clock0 = 0xF9C1_E06F, _clock1 = 0x600, _reset0, _reset1 = 0x1FE;

    public EspS3Peripherals(SimulatedChip chip, EspGpio gpio, Func<long> apbHertz, Action replan)
    {
        _gpio = gpio;
        _replan = replan;
        Uart1 = new EspUart(chip, "UART1", true, apbHertz)
        {
            Changed = replan,
            TxConnected = () => gpio.OutputRouted(Uart1Signal),
            RxConnected = () => gpio.InputPin(Uart1Signal) >= 0,
        };
        Uart2 = new EspUart(chip, "UART2", true, apbHertz)
        {
            Changed = replan,
            TxConnected = () => gpio.OutputRouted(Uart2Signal),
            RxConnected = () => gpio.InputPin(Uart2Signal) >= 0,
        };
        _ledc = new Esp32c5Ledc(chip, LedcLayout.Esp32s3)
        {
            Changed = _ => gpio.SignalChanged(),
            ClocksOn = () => (_clock0 & LedcBit) != 0,
        };
        _ledc.SourceHertz = () => (_ledc.Register(LedcConf) & 3) switch
        {
            1 => apbHertz(),
            2 => EspXtensaMap.RcFastHz,
            3 => EspXtensaMap.XtalHz,
            _ => 0,
        };
        _i2c =
        [
            new Esp32c5I2c(chip, new I2cBus("I2C0", chip.Print), I2cSourceHertz),
            new Esp32c5I2c(chip, new I2cBus("I2C1", chip.Print), I2cSourceHertz),
        ];
        _spi =
        [
            new Esp32c5Spi(chip, new SpiBus("SPI0", chip.Print), SpiSourceHertz, () => gpio.InputPin(Spi2Miso) >= 0),
            new Esp32c5Spi(chip, new SpiBus("SPI1", chip.Print), SpiSourceHertz, () => gpio.InputPin(Spi3Miso) >= 0),
        ];
        Analog = new AnalogInputs(EspS3Adc.Pins, EspS3Adc.ReferenceVolts, 4096);
        Pcnt = new EspPcnt(chip, EspPcntLayout.Esp32s3, gpio.InputPin,
            pin => ((gpio.Ports[pin >> 3].Levels >> (pin & 7)) & 1) != 0, apbHertz)
        {
            Changed = replan,
            ClockOn = () => (_clock0 & PcntBit) != 0,
        };
        chip.PinLevelChanged += (port, bit, high) => Pcnt.Edge(port.FirstGpio!.Value + bit, high);
        _analogI2c = new EspS3AnalogI2c(chip);
        _adc = new EspS3Adc(chip, Analog, _analogI2c);
        _rmt = new EspRmt2(chip, EspRmt2Layout.Esp32s3)
        {
            Changed = _ => gpio.SignalChanged(),
            Unmodeled = why => Stop?.Invoke(why),
            ApbHertz = () => apbHertz(),
            SclkHertz = sysConf => EspRmt2.SysConfSclk(sysConf, source => source switch
            {
                1 => apbHertz(),
                2 => EspXtensaMap.RcFastHz,
                3 => EspXtensaMap.XtalHz,
                _ => 0,
            }),
        };
    }

    /// <summary>Stops the run as a failure, saying why: a model was used in a way it does not model (the RMT's).</summary>
    public Action<string>? Stop { get; set; }

    /// <summary>UART1 and UART2, which the chip runs as it runs UART0 (their events, interrupts and serial monitors).</summary>
    public EspUart Uart1 { get; }

    public EspUart Uart2 { get; }

    public IReadOnlyList<I2cBus> I2cBuses => [.. _i2c.Select(controller => controller.Bus)];

    public IReadOnlyList<SpiBus> SpiBuses => [.. _spi.Select(controller => controller.Bus)];

    public AnalogInputs Analog { get; }

    /// <summary>The pulse counter (PCNT, 0x6001_7000: its 4 units; SYSTEM_PERIP_CLK_EN0's and RST_EN0's bit 10).</summary>
    public EspPcnt Pcnt { get; }

    /// <summary>An I2C controller's clock from its CLK_CONF: SCLK_SEL (bit 20) XTAL or RC_FAST, over SCLK_DIV_NUM (bits 0-7) + 1.</summary>
    private static double I2cSourceHertz(uint configuration) =>
        (double)((configuration & (1u << 20)) != 0 ? EspXtensaMap.RcFastHz : EspXtensaMap.XtalHz) / ((configuration & 0xFF) + 1);

    /// <summary>An SPI controller's clock from its CLK_GATE: MST_CLK_SEL (bit 2) the PLL's 80 MHz, else XTAL.</summary>
    private static double SpiSourceHertz(uint gate) => (gate & 4) != 0 ? EspXtensaMap.ApbPllHz : EspXtensaMap.XtalHz;

    private static bool In(uint address, uint start, uint length, out uint offset)
    {
        offset = address - start;
        return offset < length;
    }

    /// <summary>A read of one of these peripherals' registers: true, and its value; false for an address not theirs.</summary>
    public bool TryRead(uint address, out uint value)
    {
        value = address switch
        {
            ClkEn0 => _clock0,
            ClkEn1 => _clock1,
            RstEn0 => _reset0,
            RstEn1 => _reset1,
            _ => 0,
        };
        if (address is ClkEn0 or ClkEn1 or RstEn0 or RstEn1)
        {
            return true;
        }

        if (In(address, Uart1Base, 0x1000, out var offset))
        {
            if (offset == 0)
            {
                _replan(); // a byte taken from the RX FIFO
            }

            value = (_clock0 & Uart1Bit) != 0 ? Uart1.Read(offset) : 0;
            return true;
        }

        if (In(address, Uart2Base, 0x1000, out offset))
        {
            if (offset == 0)
            {
                _replan();
            }

            value = (_clock1 & Uart2Bit) != 0 ? Uart2.Read(offset) : 0;
            return true;
        }

        if (In(address, LedcBase, 0x1000, out offset))
        {
            value = (_clock0 & LedcBit) != 0 ? _ledc.Read(offset) : 0;
            return true;
        }

        if (In(address, I2c0Base, 0x1000, out offset))
        {
            value = (_clock0 & I2c0Bit) != 0 ? _i2c[0].Read(offset) : 0;
            return true;
        }

        if (In(address, I2c1Base, 0x1000, out offset))
        {
            value = (_clock0 & I2c1Bit) != 0 ? _i2c[1].Read(offset) : 0;
            return true;
        }

        if (In(address, Spi2Base, 0x1000, out offset))
        {
            value = (_clock0 & Spi2Bit) != 0 ? _spi[0].Read(offset) : 0;
            return true;
        }

        if (In(address, Spi3Base, 0x1000, out offset))
        {
            value = (_clock0 & Spi3Bit) != 0 ? _spi[1].Read(offset) : 0;
            return true;
        }

        if (In(address, PcntBase, 0x1000, out offset))
        {
            value = (_clock0 & PcntBit) != 0 ? Pcnt.Read(offset) : 0;
            return true;
        }

        if (In(address, RmtBase, 0x1000, out offset))
        {
            value = (_clock0 & RmtBit) != 0 ? _rmt.Read(offset) : 0;
            return true;
        }

        if (In(address, SensBase, 0x200, out offset) && EspS3Adc.Owns(offset))
        {
            value = _adc.Read(offset);
            return true;
        }

        if (EspS3AnalogI2c.Owns(address))
        {
            value = _analogI2c.Read(address);
            return true;
        }

        return false;
    }

    /// <summary>A write of one of these peripherals' registers: true; false for an address not theirs.</summary>
    public bool TryWrite(uint address, uint value)
    {
        switch (address)
        {
            case ClkEn0:
                _clock0 = value;
                _ledc.ClocksChanged();
                _gpio.SignalChanged();
                return true;
            case ClkEn1:
                _clock1 = value;
                return true;
            case RstEn0:
                _reset0 = value;
                Reset(value, 0);
                return true;
            case RstEn1:
                _reset1 = value;
                Reset(0, value);
                return true;
        }

        if (In(address, Uart1Base, 0x1000, out var offset))
        {
            if ((_clock0 & Uart1Bit) != 0)
            {
                Uart1.Write(offset, value);
            }

            return true;
        }

        if (In(address, Uart2Base, 0x1000, out offset))
        {
            if ((_clock1 & Uart2Bit) != 0)
            {
                Uart2.Write(offset, value);
            }

            return true;
        }

        if (In(address, LedcBase, 0x1000, out offset))
        {
            if ((_clock0 & LedcBit) != 0)
            {
                _ledc.Write(offset, value);
            }

            return true;
        }

        if (In(address, I2c0Base, 0x1000, out offset))
        {
            if ((_clock0 & I2c0Bit) != 0)
            {
                _i2c[0].Write(offset, value);
            }

            return true;
        }

        if (In(address, I2c1Base, 0x1000, out offset))
        {
            if ((_clock0 & I2c1Bit) != 0)
            {
                _i2c[1].Write(offset, value);
            }

            return true;
        }

        if (In(address, Spi2Base, 0x1000, out offset))
        {
            if ((_clock0 & Spi2Bit) != 0)
            {
                _spi[0].Write(offset, value);
            }

            return true;
        }

        if (In(address, Spi3Base, 0x1000, out offset))
        {
            if ((_clock0 & Spi3Bit) != 0)
            {
                _spi[1].Write(offset, value);
            }

            return true;
        }

        if (In(address, PcntBase, 0x1000, out offset))
        {
            if ((_clock0 & PcntBit) != 0)
            {
                Pcnt.Write(offset, value);
            }

            return true;
        }

        if (In(address, RmtBase, 0x1000, out offset))
        {
            if ((_clock0 & RmtBit) != 0)
            {
                _rmt.Write(offset, value);
            }

            return true;
        }

        if (In(address, SensBase, 0x200, out offset) && EspS3Adc.Owns(offset))
        {
            _adc.Write(offset, value);
            return true;
        }

        if (EspS3AnalogI2c.Owns(address))
        {
            _analogI2c.WriteRegister(address, value);
            return true;
        }

        return false;
    }

    /// <summary>SYSTEM_PERIP_RST_EN0 or _EN1 written: each modelled peripheral whose bit is set is reset.</summary>
    private void Reset(uint bits0, uint bits1)
    {
        if ((bits0 & Uart1Bit) != 0)
        {
            Uart1.Reset();
        }

        if ((bits1 & Uart2Bit) != 0)
        {
            Uart2.Reset();
        }

        if ((bits0 & LedcBit) != 0)
        {
            _ledc.Reset();
        }

        if ((bits0 & PcntBit) != 0)
        {
            Pcnt.Reset();
        }

        if ((bits0 & RmtBit) != 0)
        {
            _rmt.Reset();
        }

        if ((bits0 & I2c0Bit) != 0)
        {
            _i2c[0].Reset();
        }

        if ((bits0 & I2c1Bit) != 0)
        {
            _i2c[1].Reset();
        }

        if ((bits0 & Spi2Bit) != 0)
        {
            _spi[0].Reset();
        }

        if ((bits0 & Spi3Bit) != 0)
        {
            _spi[1].Reset();
        }

        _gpio.SignalChanged();
    }

    /// <summary>
    /// What these peripherals do with a pin whose output they have (<see cref="EspGpio.Peripheral"/>): through the GPIO
    /// matrix (function 1, the GPIO) an LEDC channel's PWM, an RMT TX channel's level, UART1's and UART2's TX (idle high), the I2C lines (open-drain,
    /// let go), the SPI clocks (at their idle level) and MOSI (low between transfers). Null for any other (and for an IO MUX
    /// function of a pin's own, UART0's on GPIO 43 and 44 among them, which the chip shows as before).
    /// </summary>
    public EspDrive? PeripheralOnPin(int pin, uint function, uint signal)
    {
        _ = pin;
        if (function != 1)
        {
            return null;
        }

        return signal switch
        {
            >= LedcSignal0 and < LedcSignal0 + 8 =>
                new EspDrive(_ledc.Level((int)signal - LedcSignal0), _ledc.PeriodTicks((int)signal - LedcSignal0)),
            >= RmtSignal0 and < RmtSignal0 + 4 => new EspDrive(_rmt.Level((int)signal - RmtSignal0)),
            Uart1Signal or Uart2Signal => new EspDrive(true),
            >= 89 and <= 92 => new EspDrive(true, Released: true),
            Spi2Clock => new EspDrive(_spi[0].ClockIdleHigh),
            Spi3Clock => new EspDrive(_spi[1].ClockIdleHigh),
            Spi2Mosi or Spi3Mosi => new EspDrive(false),
            _ => null,
        };
    }
}
