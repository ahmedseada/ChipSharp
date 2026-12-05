namespace ChipSharp.Simulators.Esp8266;

/// <summary>
/// The ESP8266's GPIO (GPIO0-15: the RTOS SDK's gpio_register.h and gpio_struct.h, PERIPHS_GPIO_BASEADDR 0x60000300), its
/// IO MUX (pin_mux_register.h, PERIPHS_IO_MUX 0x60000800) and GPIO16, the RTC's pad (eagle_soc.h: RTC_GPIO_OUT 0x768,
/// RTC_GPIO_ENABLE 0x774, RTC_GPIO_IN_DATA 0x78C, RTC_GPIO_CONF 0x790, PAD_XPD_DCDC_CONF 0x7A0 of the RTC's 0x60000700).
/// <list type="bullet">
/// <item>OUT (0x00) and its W1TS (0x04) and W1TC (0x08), ENABLE (0x0C, W1TS 0x10, W1TC 0x14), IN (0x18: the pins' levels),
/// STATUS (0x1C, W1TS 0x20, W1TC 0x24), PIN0-15 (0x28 + 4n: SOURCE bit 0, PAD_DRIVER bit 2 for open drain, INT_TYPE bits
/// 7-9: 1 rising, 2 falling, 3 both, 4 low, 5 high).</item>
/// <item>A pad's IO MUX register (by GPIO number, as PERIPHS_IO_MUX_*_U: GPIO0 0x34, GPIO1 0x18, GPIO2 0x38, GPIO3 0x14,
/// GPIO4 0x3C, GPIO5 0x40, GPIO6-11 0x1C-0x30, GPIO12-15 0x04-0x10): its function in bits 4, 5 and 8 (the GPIO's 0 on
/// GPIO0, 2, 4 and 5, 3 on the others; UART0's TX and RX function 0 on GPIO1 and GPIO3), its pull-up bit 7. A pad drives
/// only in the GPIO's function with its ENABLE bit set (push-pull, or open drain: low only); in UART0's function GPIO1
/// and GPIO3 are UART0's (the simulator's UART model sends and receives without them: not printed as pins).</item>
/// <item>GPIO16: the RTC's GPIO when PAD_XPD_DCDC_CONF's bits 0, 1 and 6 read 1 (the RTOS SDK's gpio.c), an output when
/// RTC_GPIO_ENABLE's bit 0 is set, at RTC_GPIO_OUT's bit 0; its pull-down PAD_XPD_DCDC_CONF's bit 3.</item>
/// </list>
/// A pin's change sets its STATUS bit as its INT_TYPE says; the GPIO's interrupt (CPU interrupt 4) is high while a bit of
/// STATUS is, and a level type sets its bit again while the level holds. GPIO16 has no interrupt.
/// </summary>
internal sealed class Esp8266Gpio
{
    private static readonly uint[] IoMux = [0x34, 0x18, 0x38, 0x14, 0x3C, 0x40, 0x1C, 0x20, 0x24, 0x28, 0x2C, 0x30, 0x04, 0x08, 0x0C, 0x10];
    private static readonly uint[] GpioFunction = [0, 3, 0, 3, 0, 0, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3];

    private readonly uint[] _pin = new uint[16];
    private readonly Dictionary<uint, uint> _ioMux = [];
    private uint _out, _enable, _status;
    private uint _rtcOut, _rtcEnable, _rtcConf, _padXpdDcdc;

    public Esp8266Gpio(SimulatedChip chip)
    {
        Low = new GpioPort(chip, 'A', 0xFF, firstGpio: 0) { LevelChanged = (bit, high) => Changed(bit, high) };
        High = new GpioPort(chip, 'B', 0xFF, firstGpio: 8) { LevelChanged = (bit, high) => Changed(8 + bit, high) };
        Rtc = new GpioPort(chip, 'C', 0x01, firstGpio: 16);
        Ports = [Low, High, Rtc];
    }

    /// <summary>GPIO0-7.</summary>
    public GpioPort Low { get; }

    /// <summary>GPIO8-15.</summary>
    public GpioPort High { get; }

    /// <summary>GPIO16.</summary>
    public GpioPort Rtc { get; }

    public IReadOnlyList<GpioPort> Ports { get; }

    /// <summary>The GPIO's interrupt line: a bit of STATUS is set.</summary>
    public bool InterruptPending => (_status & 0xFFFF) != 0;

    /// <summary>Whether a pin's change can raise the interrupt (a pin has an INT_TYPE).</summary>
    public bool InterruptsOn => _pin.Any(p => ((p >> 7) & 7) != 0);

    /// <summary>Called when the interrupt line may have changed.</summary>
    public Action? InterruptChanged { get; set; }

    /// <summary>The pin named "GPIOn" (0-16), as --input names it; null for another.</summary>
    public (GpioPort Port, int Bit)? Find(string name)
    {
        if (!name.StartsWith("GPIO", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(name.AsSpan(4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n))
        {
            return null;
        }

        return n switch
        {
            < 8 => (Low, n),
            < 16 => (High, n - 8),
            16 => (Rtc, 0),
            _ => null,
        };
    }

    private int Level(int n) => n < 8 ? (Low.Levels >> n) & 1 : (High.Levels >> (n - 8)) & 1;

    public uint Read(uint offset) => offset switch
    {
        0x00 => _out,
        0x0C => _enable,
        0x18 => (uint)(Low.Levels | (High.Levels << 8)),
        0x1C => _status,
        >= 0x28 and < 0x68 => _pin[(offset - 0x28) / 4],
        _ => 0,
    };

    public void Write(uint offset, uint value)
    {
        switch (offset)
        {
            case 0x00: _out = value & 0xFFFF; break;
            case 0x04: _out |= value & 0xFFFF; break;
            case 0x08: _out &= ~value; break;
            case 0x0C: _enable = value & 0xFFFF; break;
            case 0x10: _enable |= value & 0xFFFF; break;
            case 0x14: _enable &= ~value; break;
            case 0x1C: _status = value & 0xFFFF; break;
            case 0x20: _status |= value & 0xFFFF; break;
            case 0x24:
                _status &= ~value;
                LevelInterrupts();
                break;
            case >= 0x28 and < 0x68:
                _pin[(offset - 0x28) / 4] = value;
                LevelInterrupts();
                break;
        }

        Update();
        InterruptChanged?.Invoke();
    }

    public uint ReadIoMux(uint offset) => _ioMux.GetValueOrDefault(offset);

    public void WriteIoMux(uint offset, uint value)
    {
        _ioMux[offset] = value;
        Update();
    }

    /// <summary>A register of the RTC's block (offset from 0x60000700) the GPIO16 has; null for another.</summary>
    public uint? ReadRtc(uint offset) => offset switch
    {
        0x68 => _rtcOut,
        0x74 => _rtcEnable,
        0x8C => (uint)(Rtc.Levels & 1),
        0x90 => _rtcConf,
        0xA0 => _padXpdDcdc,
        _ => null,
    };

    public bool WriteRtc(uint offset, uint value)
    {
        switch (offset)
        {
            case 0x68: _rtcOut = value; break;
            case 0x74: _rtcEnable = value; break;
            case 0x90: _rtcConf = value; break;
            case 0xA0: _padXpdDcdc = value; break;
            default: return false;
        }

        Update();
        return true;
    }

    /// <summary>Each pad's drive and pull from the registers, then the ports' levels (which print what changed).</summary>
    public void Update()
    {
        byte lowDirection = 0, lowOutput = 0, lowPushPull = 0, lowPullUp = 0;
        byte highDirection = 0, highOutput = 0, highPushPull = 0, highPullUp = 0;
        for (var n = 0; n < 16; n++)
        {
            var mux = ReadIoMux(IoMux[n]);
            var function = ((mux >> 4) & 3) | ((mux >> 6) & 4);
            var gpio = function == GpioFunction[n];
            var drives = gpio && (_enable & (1u << n)) != 0;
            var bit = (byte)(1 << (n & 7));
            var pushPull = (_pin[n] & 4) == 0;
            var pullUp = (mux & 0x80) != 0;
            if (n < 8)
            {
                lowDirection |= drives ? bit : (byte)0;
                lowOutput |= (_out & (1u << n)) != 0 ? bit : (byte)0;
                lowPushPull |= pushPull ? bit : (byte)0;
                lowPullUp |= pullUp ? bit : (byte)0;
            }
            else
            {
                highDirection |= drives ? bit : (byte)0;
                highOutput |= (_out & (1u << n)) != 0 ? bit : (byte)0;
                highPushPull |= pushPull ? bit : (byte)0;
                highPullUp |= pullUp ? bit : (byte)0;
            }
        }

        (Low.Direction, Low.Output, Low.PushPull, Low.PullUp) = (lowDirection, lowOutput, lowPushPull, lowPullUp);
        (High.Direction, High.Output, High.PushPull, High.PullUp) = (highDirection, highOutput, highPushPull, highPullUp);
        var rtcGpio = (_padXpdDcdc & 0x43) == 1;
        Rtc.Direction = (byte)(rtcGpio && (_rtcEnable & 1) != 0 ? 1 : 0);
        Rtc.Output = (byte)(_rtcOut & 1);
        Rtc.PullDown = (byte)((_padXpdDcdc >> 3) & 1);
        Low.Update();
        High.Update();
        Rtc.Update();
    }

    /// <summary>A pin's level changed: its STATUS bit as its INT_TYPE says.</summary>
    private void Changed(int n, bool high)
    {
        var type = (_pin[n] >> 7) & 7;
        if (type == 3 || (type == 1 && high) || (type == 2 && !high) || (type == 4 && !high) || (type == 5 && high))
        {
            _status |= 1u << n;
            InterruptChanged?.Invoke();
        }
    }

    /// <summary>A level type's bit set again while its level holds.</summary>
    private void LevelInterrupts()
    {
        for (var n = 0; n < 16; n++)
        {
            var type = (_pin[n] >> 7) & 7;
            if ((type == 4 && Level(n) == 0) || (type == 5 && Level(n) == 1))
            {
                _status |= 1u << n;
            }
        }
    }
}
