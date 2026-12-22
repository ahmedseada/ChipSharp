// Ported to C# from wokwi/rp2040js src/peripherals/pads.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// type IIOBank ('qspi' | 'bank0') is the enum IIOBank. Nothing else.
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

namespace ChipSharp.Simulators.Rp2040;

/// <summary>Which pads a PADS block has: rp2040js's IIOBank.</summary>
public enum IIOBank
{
    Qspi,
    Bank0,
}

/// <summary>rp2040js's PADS_BANK0 or PADS_QSPI (datasheet 2.19.6.3): VOLTAGE_SELECT and each pin's pad register.</summary>
public sealed class RPPADS : BasePeripheral
{
    private const uint VOLTAGE_SELECT = 0;
    private const uint GPIO_FIRST = 0x4;
    private const uint GPIO_LAST = 0x78;

    private const uint QSPI_FIRST = 0x4;
    private const uint QSPI_LAST = 0x18;

    private readonly uint _firstPadRegister;
    private readonly uint _lastPadRegister;

    public RPPADS(RP2040 rp2040, string name, IIOBank bank)
        : base(rp2040, name)
    {
        Bank = bank;
        _firstPadRegister = Bank == IIOBank.Qspi ? QSPI_FIRST : GPIO_FIRST;
        _lastPadRegister = Bank == IIOBank.Qspi ? QSPI_LAST : GPIO_LAST;
    }

    public IIOBank Bank { get; }

    public uint VoltageSelect { get; set; }

    public GPIOPin GetPinFromOffset(uint offset)
    {
        var gpioIndex = (offset - _firstPadRegister) >> 2;
        if (Bank == IIOBank.Qspi)
        {
            return Rp2040.Qspi[gpioIndex];
        }

        return Rp2040.Gpio[gpioIndex];
    }

    public override uint ReadUint32(uint offset)
    {
        if (offset >= _firstPadRegister && offset <= _lastPadRegister)
        {
            var gpio = GetPinFromOffset(offset);
            return gpio.PadValue;
        }

        switch (offset)
        {
            case VOLTAGE_SELECT:
                return VoltageSelect;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset >= _firstPadRegister && offset <= _lastPadRegister)
        {
            var gpio = GetPinFromOffset(offset);
            var oldInputEnable = gpio.InputEnable;
            gpio.PadValue = unchecked((uint)value);
            gpio.CheckForUpdates();
            if (oldInputEnable != gpio.InputEnable)
            {
                gpio.RefreshInput();
            }

            return;
        }

        switch (offset)
        {
            case VOLTAGE_SELECT:
                VoltageSelect = unchecked((uint)(value & 1));
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
