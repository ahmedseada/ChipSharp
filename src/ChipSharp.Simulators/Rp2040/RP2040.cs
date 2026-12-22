// Ported to C# from wokwi/rp2040js src/rp2040.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; the module's constants are RP2040's; the
// class implements Rp2.ICoreBus, the seam its core (CortexM0Core) is built on, with uint addresses and values (the core's
// after its >>> 0), each range check that adds to an address made in a long so that it does not wrap; the members are
// built in the constructor, in the order of the class's fields; sram, flash and usbDPRAM are byte arrays and bootrom a
// uint array, read and written little-endian as their DataViews do, and flash16, sramView, flashView and usbDPRAMView
// (views of the same bytes) are not members; onBreak is an Action<uint> property (the harness assigns it), which the
// ICoreBus method calls; the clock listeners are a Rp2.JsSet (JavaScript's Set), and addClockListener returns the delete
// as a Func<bool>; the default logger writes to Console.Out and Console.Error (Node's console). A hook: ConsoleWarn,
// where the parts' direct console.warn calls go (Node: standard error). The blocks not ported yet are placeholders at
// their addresses (an UnimplementedPeripheral of the same name), and the lines that use them are marked
// "placeholder until <file> is ported" with the line to put back.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// Notified after clk_sys changes. Listeners that cache a frequency derived from clk_sys (PIO clock dividers, for
/// instance) use this to re-derive it.
/// </summary>
public delegate void ClockListener(double clkSys, double oldClkSys);

/// <summary>
/// rp2040js's RP2040: the chip's memories and its memory map (the boot ROM, the flash behind XIP, the SRAM, the USB
/// DPRAM, the PPB, the SIO and the APB and AHB blocks), its core, its pins and its blocks.
/// </summary>
public sealed class RP2040 : ICoreBus
{
    public const uint FLASH_START_ADDRESS = 0x10000000;
    public const uint FLASH_END_ADDRESS = 0x14000000;
    public const uint RAM_START_ADDRESS = 0x20000000;
    public const uint APB_START_ADDRESS = 0x40000000;
    public const uint DPRAM_START_ADDRESS = 0x50100000;
    public const uint SIO_START_ADDRESS = 0xd0000000;

    private const string LOG_NAME = "RP2040";

    private const int KB = 1024;
    private const int MB = 1024 * KB;
    private const int MHz = 1_000_000;

    private readonly JsSet<ClockListener> _clockListeners;

    public RP2040(IClock? clock = null)
    {
        Clock = clock ?? new SimulationClock();
        Bootrom = new uint[4 * KB];
        Sram = new byte[264 * KB];
        Flash = new byte[16 * MB];
        UsbDPRAM = new byte[4 * KB];

        Core = new CortexM0Core(this);

        /* Clocks */
        ClkSys = 125 * MHz;
        ClkPeri = 125 * MHz;
        XoscFreq = 12 * MHz;
        RoscFreq = 6.5 * MHz;

        PllSys = new UnimplementedPeripheral(this, "PLL_SYS_BASE"); // placeholder until pll.ts is ported: new RPPLL(this, "PLL_SYS_BASE")
        PllUsb = new UnimplementedPeripheral(this, "PLL_USB_BASE"); // placeholder until pll.ts is ported: new RPPLL(this, "PLL_USB_BASE")
        Clocks = new UnimplementedPeripheral(this, "CLOCKS_BASE"); // placeholder until clocks.ts is ported: new RPClocks(this, "CLOCKS_BASE")

        Ppb = new RPPPB(this, "PPB");
        Sio = new RPSIO(this);

        Uart =
        [
            // placeholder until uart.ts is ported: new RPUART(this, "UART0", IRQ.UART0, new(DREQChannel.DREQ_UART0_RX, DREQChannel.DREQ_UART0_TX))
            new UnimplementedPeripheral(this, "UART0"),
            // placeholder until uart.ts is ported: new RPUART(this, "UART1", IRQ.UART1, new(DREQChannel.DREQ_UART1_RX, DREQChannel.DREQ_UART1_TX))
            new UnimplementedPeripheral(this, "UART1"),
        ];
        I2c =
        [
            new UnimplementedPeripheral(this, "I2C0"), // placeholder until i2c.ts is ported: new RPI2C(this, "I2C0", IRQ.I2C0)
            new UnimplementedPeripheral(this, "I2C1"), // placeholder until i2c.ts is ported: new RPI2C(this, "I2C1", IRQ.I2C1)
        ];
        Pwm = new UnimplementedPeripheral(this, "PWM_BASE"); // placeholder until pwm.ts is ported: new RPPWM(this, "PWM_BASE")
        Adc = new UnimplementedPeripheral(this, "ADC"); // placeholder until adc.ts is ported: new RPADC(this, "ADC")

        Gpio = new GPIOPin[30];
        for (var index = 0; index < Gpio.Length; index++)
        {
            Gpio[index] = new GPIOPin(this, index);
        }

        Qspi =
        [
            new GPIOPin(this, 0, "SCLK"),
            new GPIOPin(this, 1, "SS"),
            new GPIOPin(this, 2, "SD0"),
            new GPIOPin(this, 3, "SD1"),
            new GPIOPin(this, 4, "SD2"),
            new GPIOPin(this, 5, "SD3"),
        ];

        Dma = new UnimplementedPeripheral(this, "DMA"); // placeholder until dma.ts is ported: new RPDMA(this, "DMA")
        Pio =
        [
            new UnimplementedPeripheral(this, "PIO0"), // placeholder until pio.ts is ported: new RPPIO(this, "PIO0", IRQ.PIO0_IRQ0, 0)
            new UnimplementedPeripheral(this, "PIO1"), // placeholder until pio.ts is ported: new RPPIO(this, "PIO1", IRQ.PIO1_IRQ0, 1)
        ];
        UsbCtrl = new UnimplementedPeripheral(this, "USB"); // placeholder until usb.ts is ported: new RPUSBController(this, "USB")
        Spi =
        [
            // placeholder until spi.ts is ported: new RPSPI(this, "SPI0", IRQ.SPI0, new(DREQChannel.DREQ_SPI0_RX, DREQChannel.DREQ_SPI0_TX))
            new UnimplementedPeripheral(this, "SPI0"),
            // placeholder until spi.ts is ported: new RPSPI(this, "SPI1", IRQ.SPI1, new(DREQChannel.DREQ_SPI1_RX, DREQChannel.DREQ_SPI1_TX))
            new UnimplementedPeripheral(this, "SPI1"),
        ];

        Logger = new ConsoleLogger(LogLevel.Debug, Console.Out, Console.Error, true);

        _clockListeners = new JsSet<ClockListener>();

        Peripherals = new Dictionary<int, IPeripheral>
        {
            [0x18000] = new UnimplementedPeripheral(this, "SSI"), // placeholder until ssi.ts is ported: new RPSSI(this, "SSI")
            [0x40000] = new UnimplementedPeripheral(this, "SYSINFO_BASE"), // placeholder until sysinfo.ts is ported: new RP2040SysInfo(this, "SYSINFO_BASE")
            [0x40004] = new UnimplementedPeripheral(this, "SYSCFG"), // placeholder until syscfg.ts is ported: new RP2040SysCfg(this, "SYSCFG")
            [0x40008] = Clocks,
            [0x4000c] = new RPReset(this, "RESETS_BASE"),
            [0x40010] = new RPPSM(this, "PSM_BASE"),
            [0x40014] = new RPIO(this, "IO_BANK0_BASE"),
            [0x40018] = new UnimplementedPeripheral(this, "IO_QSPI_BASE"),
            [0x4001c] = new RPPADS(this, "PADS_BANK0_BASE", IIOBank.Bank0),
            [0x40020] = new RPPADS(this, "PADS_QSPI_BASE", IIOBank.Qspi),
            [0x40024] = new UnimplementedPeripheral(this, "XOSC_BASE"), // placeholder until xosc.ts is ported: new RPXOSC(this, "XOSC_BASE")
            [0x40028] = PllSys,
            [0x4002c] = PllUsb,
            [0x40030] = new UnimplementedPeripheral(this, "BUSCTRL_BASE"), // placeholder until busctrl.ts is ported: new RPBUSCTRL(this, "BUSCTRL_BASE")
            [0x40034] = Uart[0],
            [0x40038] = Uart[1],
            [0x4003c] = Spi[0],
            [0x40040] = Spi[1],
            [0x40044] = I2c[0],
            [0x40048] = I2c[1],
            [0x4004c] = Adc,
            [0x40050] = Pwm,
            [0x40054] = new RPTimer(this, "TIMER_BASE"),
            [0x40058] = new UnimplementedPeripheral(this, "WATCHDOG_BASE"), // placeholder until watchdog.ts is ported: new RPWatchdog(this, "WATCHDOG_BASE")
            [0x4005c] = new UnimplementedPeripheral(this, "RTC_BASE"), // placeholder until rtc.ts is ported: new RP2040RTC(this, "RTC_BASE")
            [0x40060] = new UnimplementedPeripheral(this, "ROSC_BASE"),
            [0x40064] = new UnimplementedPeripheral(this, "VREG_AND_CHIP_RESET_BASE"),
            [0x4006c] = new UnimplementedPeripheral(this, "TBMAN_BASE"), // placeholder until tbman.ts is ported: new RPTBMAN(this, "TBMAN_BASE")
            [0x50000] = Dma,
            [0x50110] = UsbCtrl,
            [0x50200] = Pio[0],
            [0x50300] = Pio[1],
        };

        // Debugging
        OnBreak = _ =>
        {
            // TODO: raise HardFault exception
            // console.error('Breakpoint!', code);
        };

        Reset();
    }

    public IClock Clock { get; }

    public uint[] Bootrom { get; }

    public byte[] Sram { get; }

    public byte[] Flash { get; }

    public byte[] UsbDPRAM { get; }

    public CortexM0Core Core { get; }

    public double ClkSys { get; set; }

    public double ClkPeri { get; set; }

    /// <summary>Crystal oscillator frequency. 12 MHz on the Raspberry Pi Pico and most other boards.</summary>
    public double XoscFreq { get; set; }

    /// <summary>Ring oscillator frequency. Varies with voltage/temperature on real silicon.</summary>
    public double RoscFreq { get; set; }

    public UnimplementedPeripheral PllSys { get; } // placeholder until pll.ts is ported: RPPLL

    public UnimplementedPeripheral PllUsb { get; } // placeholder until pll.ts is ported: RPPLL

    public UnimplementedPeripheral Clocks { get; } // placeholder until clocks.ts is ported: RPClocks

    public RPPPB Ppb { get; }

    public RPSIO Sio { get; }

    public UnimplementedPeripheral[] Uart { get; } // placeholder until uart.ts is ported: RPUART[]

    public UnimplementedPeripheral[] I2c { get; } // placeholder until i2c.ts is ported: RPI2C[]

    public UnimplementedPeripheral Pwm { get; } // placeholder until pwm.ts is ported: RPPWM

    public UnimplementedPeripheral Adc { get; } // placeholder until adc.ts is ported: RPADC

    public GPIOPin[] Gpio { get; }

    public GPIOPin[] Qspi { get; }

    public UnimplementedPeripheral Dma { get; } // placeholder until dma.ts is ported: RPDMA

    public UnimplementedPeripheral[] Pio { get; } // placeholder until pio.ts is ported: RPPIO[]

    public UnimplementedPeripheral UsbCtrl { get; } // placeholder until usb.ts is ported: RPUSBController

    public UnimplementedPeripheral[] Spi { get; } // placeholder until spi.ts is ported: RPSPI[]

    public ILogger Logger { get; set; }

    /// <summary>
    /// Where the parts' direct console.warn calls go (sio.ts's invalid addresses, peripheral.ts's atomicUpdate), which
    /// Node writes to standard error. Not rp2040js's: a hook, so that a run in a process writes them to its own stream.
    /// </summary>
    public TextWriter ConsoleWarn { get; set; } = Console.Error;

    /// <summary>The blocks of the APB and AHB, by their address's bits 31:14, times 4 (rp2040js's keys).</summary>
    public Dictionary<int, IPeripheral> Peripherals { get; }

    /// <summary>A BKPT the core ran, with its immediate: the harness assigns it.</summary>
    public Action<uint> OnBreak { get; set; }

    public void LoadBootrom(uint[] bootromData)
    {
        ArgumentNullException.ThrowIfNull(bootromData);
        bootromData.CopyTo(Bootrom, 0);
        Reset();
    }

    public void Reset()
    {
        Core.Reset();
        // placeholder until pwm.ts is ported: Pwm.Reset();
        Flash.AsSpan().Fill(0xff);
    }

    public uint ReadUint32(uint address)
    {
        // address = address >>> 0: a uint already
        if ((address & 0x3) != 0)
        {
            Logger.Error(LOG_NAME, $"read from address {Hex(address)}, which is not 32 bit aligned");
        }

        var bootrom = Bootrom;
        if (address < bootrom.Length * 4)
        {
            // kept from rp2040js: an address that is not a multiple of 4 (after the error above, when the logger does not
            // throw) reads bootrom[address / 4], a fraction, which the Uint32Array does not have: undefined, which the
            // core's register takes as 0 (the silicon faults on an unaligned word read)
            return (address & 0x3) == 0 ? bootrom[address / 4] : 0;
        }
        else if (address >= FLASH_START_ADDRESS && address < FLASH_END_ADDRESS)
        {
            // Flash is mirrored four times:
            // - 0x10000000 XIP
            // - 0x11000000 XIP_NOALLOC
            // - 0x12000000 XIP_NOCACHE
            // - 0x13000000 XIP_NOCACHE_NOALLOC
            var offset = address & 0x00ff_ffff;
            if (offset + 3 < Flash.Length)
            {
                return BinaryPrimitives.ReadUInt32LittleEndian(Flash.AsSpan((int)offset));
            }
        }
        else if (address >= RAM_START_ADDRESS && (long)address + 3 < RAM_START_ADDRESS + Sram.Length)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(Sram.AsSpan((int)(address - RAM_START_ADDRESS)));
        }
        else if (
            address >= DPRAM_START_ADDRESS &&
            (long)address + 3 < DPRAM_START_ADDRESS + UsbDPRAM.Length)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(UsbDPRAM.AsSpan((int)(address - DPRAM_START_ADDRESS)));
        }
        else if (address >> 12 == 0xe000e)
        {
            return ((IPeripheral)Ppb).ReadUint32(address & 0xfff);
        }
        else if (address >= SIO_START_ADDRESS && address < SIO_START_ADDRESS + 0x10000000)
        {
            return Sio.ReadUint32(address - SIO_START_ADDRESS);
        }

        var peripheral = FindPeripheral(address);
        if (peripheral is not null)
        {
            return peripheral.ReadUint32(address & 0x3fff);
        }

        Logger.Warn(LOG_NAME, $"Read from invalid memory address: {Hex(address)}");
        return 0xffffffff;
    }

    /// <summary>
    /// Recomputes <see cref="ClkSys"/> and <see cref="ClkPeri"/> from the PLL and CLOCKS registers and updates the
    /// peripherals derived from them. Until firmware configures the clock tree, each keeps its default.
    /// </summary>
    public void UpdateClocks()
    {
        UpdateClkSys();
        UpdateClkPeri();
    }

    private void UpdateClkSys()
    {
        // placeholder until clocks.ts is ported: var clkSys = Clocks.SysFreq;
        var clkSys = 0.0;
        // 0 means clk_sys is fed from an unmodelled or unconfigured source: keep the last value
        if (clkSys == 0 || double.IsNaN(clkSys) || clkSys == ClkSys)
        {
            return;
        }

        var oldClkSys = ClkSys;
        ClkSys = clkSys;
        Ppb.SystickTimer.Frequency = clkSys;
        // placeholder until pwm.ts is ported:
        // foreach (var channel in Pwm.Channels)
        // {
        //     channel.Timer.Frequency = Pwm.ClockFreq;
        // }
        foreach (var listener in _clockListeners)
        {
            listener(clkSys, oldClkSys);
        }
    }

    private void UpdateClkPeri()
    {
        // placeholder until clocks.ts is ported: var clkPeri = Clocks.PeriFreq;
        var clkPeri = 0.0;
        // 0 means the clock generator is stopped, or the source is one we do not model
        if (clkPeri == 0 || double.IsNaN(clkPeri) || clkPeri == ClkPeri)
        {
            return;
        }

        ClkPeri = clkPeri;
        // placeholder until uart.ts is ported:
        // foreach (var uart in Uart)
        // {
        //     uart.ClkPeriChanged();
        // }
    }

    /// <summary>Registers a listener to be notified whenever clk_sys changes. Returns an unsubscribe function.</summary>
    public Func<bool> AddClockListener(ClockListener listener)
    {
        _clockListeners.Add(listener);
        return () => _clockListeners.Delete(listener);
    }

    public IPeripheral? FindPeripheral(uint address) =>
        Peripherals.GetValueOrDefault((int)((address >> 14) << 2));

    /// <summary>We assume the address is 16-bit aligned.</summary>
    public uint ReadUint16(uint address)
    {
        if (address >= FLASH_START_ADDRESS && (long)address + 1 < FLASH_START_ADDRESS + Flash.Length)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(Flash.AsSpan((int)(address - FLASH_START_ADDRESS)));
        }
        else if (address >= RAM_START_ADDRESS && (long)address + 1 < RAM_START_ADDRESS + Sram.Length)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(Sram.AsSpan((int)(address - RAM_START_ADDRESS)));
        }

        var value = ReadUint32(address & 0xfffffffc);
        return (address & 0x2) != 0 ? (value & 0xffff0000) >> 16 : value & 0xffff;
    }

    public uint ReadUint8(uint address)
    {
        if (address >= FLASH_START_ADDRESS && (long)address < FLASH_START_ADDRESS + Flash.Length)
        {
            return Flash[address - FLASH_START_ADDRESS];
        }
        else if (address >= RAM_START_ADDRESS && (long)address < RAM_START_ADDRESS + Sram.Length)
        {
            return Sram[address - RAM_START_ADDRESS];
        }

        var value = ReadUint16(address & 0xfffffffe);
        return (address & 0x1) != 0 ? (value & 0xff00) >> 8 : value & 0xff;
    }

    public void WriteUint32(uint address, uint value)
    {
        // address = address >>> 0: a uint already
        var bootrom = Bootrom;
        var peripheral = FindPeripheral(address);
        if (peripheral is not null)
        {
            var atomicType = (address & 0x3000) >> 12;
            var offset = address & 0xfff;
            peripheral.WriteUint32Atomic(offset, value, atomicType);
        }
        else if (address < bootrom.Length * 4)
        {
            // kept from rp2040js: a write changes the boot ROM (the silicon's is read-only); bootrom[address / 4] = value
            // at an address that is not a multiple of 4 is a fraction, which the Uint32Array ignores
            if ((address & 0x3) == 0)
            {
                bootrom[address / 4] = value;
            }
        }
        else if (
            address >= FLASH_START_ADDRESS &&
            (long)address + 3 < FLASH_START_ADDRESS + Flash.Length)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(Flash.AsSpan((int)(address - FLASH_START_ADDRESS)), value);
        }
        else if (address >= RAM_START_ADDRESS && (long)address + 3 < RAM_START_ADDRESS + Sram.Length)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(Sram.AsSpan((int)(address - RAM_START_ADDRESS)), value);
        }
        else if (
            address >= DPRAM_START_ADDRESS &&
            (long)address + 3 < DPRAM_START_ADDRESS + UsbDPRAM.Length)
        {
            var offset = address - DPRAM_START_ADDRESS;
            BinaryPrimitives.WriteUInt32LittleEndian(UsbDPRAM.AsSpan((int)offset), value);
            // placeholder until usb.ts is ported: UsbCtrl.DPRAMUpdated(offset, value);
        }
        else if (address >= SIO_START_ADDRESS && address < SIO_START_ADDRESS + 0x10000000)
        {
            Sio.WriteUint32(address - SIO_START_ADDRESS, value);
        }
        else if (address >> 12 == 0xe000e)
        {
            ((IPeripheral)Ppb).WriteUint32(address & 0xfff, value);
        }
        else
        {
            Logger.Warn(LOG_NAME, $"Write to undefined address: {Hex(address)}");
        }
    }

    public void WriteUint8(uint address, uint value)
    {
        if (address >= RAM_START_ADDRESS && (long)address < RAM_START_ADDRESS + Sram.Length)
        {
            Sram[address - RAM_START_ADDRESS] = unchecked((byte)value);
            return;
        }

        var alignedAddress = address & 0xfffffffc;
        var offset = (int)(address & 0x3);
        var peripheral = FindPeripheral(address);
        if (peripheral is not null)
        {
            var atomicType = (alignedAddress & 0x3000) >> 12;
            var peripheralOffset = alignedAddress & 0xfff;
            var b = (int)(value & 0xff);
            peripheral.WriteUint32Atomic(
                peripheralOffset,
                b | (b << 8) | (b << 16) | (b << 24),
                atomicType);
            return;
        }

        var originalValue = ReadUint32(alignedAddress);
        // new DataView(new Uint32Array([originalValue]).buffer).setUint8(offset, value): byte offset of the word
        var shift = 8 * offset;
        var newValue = (originalValue & ~(0xffu << shift)) | ((value & 0xff) << shift);
        WriteUint32(alignedAddress, newValue);
    }

    public void WriteUint16(uint address, uint value)
    {
        // we assume that addess is 16-bit aligned.
        // Ideally we should generate a fault if not!

        if (address >= RAM_START_ADDRESS && (long)address + 1 < RAM_START_ADDRESS + Sram.Length)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(Sram.AsSpan((int)(address - RAM_START_ADDRESS)), unchecked((ushort)value));
            return;
        }

        var alignedAddress = address & 0xfffffffc;
        var offset = (int)(address & 0x3);
        var peripheral = FindPeripheral(address);
        if (peripheral is not null)
        {
            var atomicType = (alignedAddress & 0x3000) >> 12;
            var peripheralOffset = alignedAddress & 0xfff;
            var h = (int)(value & 0xffff);
            peripheral.WriteUint32Atomic(peripheralOffset, h | (h << 16), atomicType);
            return;
        }

        if (offset == 3)
        {
            // The halfword spans two words
            WriteUint8(address, value & 0xff);
            WriteUint8(address + 1, (value >> 8) & 0xff);
            return;
        }

        var originalValue = ReadUint32(alignedAddress);
        // new DataView(new Uint32Array([originalValue]).buffer).setUint16(offset, value, true): bytes offset and
        // offset + 1 of the word
        var shift = 8 * offset;
        var newValue = (originalValue & ~(0xffffu << shift)) | ((value & 0xffff) << shift);
        WriteUint32(alignedAddress, newValue);
    }

    /// <summary>The input levels of GPIO 0 to 29, a bit each (SIO's GPIO_IN).</summary>
    public uint GpioValues
    {
        get
        {
            var gpio = Gpio;
            var result = 0u;
            for (var gpioIndex = 0; gpioIndex < gpio.Length; gpioIndex++)
            {
                if (gpio[gpioIndex].InputValue)
                {
                    result |= 1u << gpioIndex;
                }
            }

            return result;
        }
    }

    public void SetInterrupt(int irq, bool value)
    {
        Core.SetInterrupt(irq, value);
    }

    public void UpdateIOInterrupt()
    {
        var interruptValue = false;
        foreach (var pin in Gpio)
        {
            if (pin.IrqValue)
            {
                interruptValue = true;
            }
        }

        SetInterrupt(IRQ.IO_BANK0, interruptValue);
    }

    public void Step()
    {
        Core.ExecuteInstruction();
    }

    void ICoreBus.OnBreak(uint code) => OnBreak(code);

    // JavaScript's address.toString(16)
    private static string Hex(uint value) => value.ToString("x", CultureInfo.InvariantCulture);
}
