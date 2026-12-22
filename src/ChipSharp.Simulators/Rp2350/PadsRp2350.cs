// Ported to C# from c1570/rp2350js src/peripherals/pads_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; a
// pad's value goes to the pin as its 32 bits, GPIOPin's PadValue being a uint); the IIOBank string union ('qspi' or
// 'bank0') is an enum; transferState (the save state) is not ported. Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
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

namespace ChipSharp.Simulators.Rp2350;

/// <summary>Which pins a PADS block drives: the QSPI pins or bank 0's.</summary>
public enum IIOBank
{
    Qspi,
    Bank0,
}

/// <summary>rp2350js's PADS_BANK0 and PADS_QSPI: each pin's pad register (the pin's PadValue) and VOLTAGE_SELECT.</summary>
public sealed class RP2350PADS : BasePeripheral<IRPChip>
{
    private const uint VOLTAGE_SELECT = 0;
    private const uint BANK0_FIRST = 0x4;
    private const uint BANK0_LAST = 0xc0;

    private const uint QSPI_FIRST = 0x4;
    private const uint QSPI_LAST = 0x18;

    private readonly uint _firstPadRegister;
    private readonly uint _lastPadRegister;

    public RP2350PADS(IRPChip rpchip, string name, IIOBank bank)
        : base(rpchip, name)
    {
        Bank = bank;
        _firstPadRegister = Bank == IIOBank.Qspi ? QSPI_FIRST : BANK0_FIRST;
        _lastPadRegister = Bank == IIOBank.Qspi ? QSPI_LAST : BANK0_LAST;
    }

    public IIOBank Bank { get; }

    public uint VoltageSelect { get; set; }

    public GPIOPin GetPinFromOffset(uint offset)
    {
        var gpioIndex = (int)((offset - _firstPadRegister) >> 2);
        if (Bank == IIOBank.Qspi)
        {
            return Rpchip.Qspi[gpioIndex];
        }
        else
        {
            return Rpchip.Gpio[gpioIndex];
        }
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
                VoltageSelect = unchecked((uint)value) & 1;
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
