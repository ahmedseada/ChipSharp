// Ported to C# from wokwi/rp2040js src/peripherals/io.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values);
// getPinFromOffset returns a tuple. Nothing else.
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

/// <summary>
/// rp2040js's IO_BANK0 (datasheet 2.19.6.1): each pin's STATUS and CTRL, and processor 0's interrupt registers (INTR,
/// PROC0_INTE, PROC0_INTF, PROC0_INTS).
/// </summary>
public sealed class RPIO(RP2040 rp2040, string name) : BasePeripheral(rp2040, name)
{
    private const uint GPIO_CTRL_LAST = 0x0ec;
    private const uint INTR0 = 0xf0;
    private const uint PROC0_INTE0 = 0x100;
    private const uint PROC0_INTF0 = 0x110;
    private const uint PROC0_INTS0 = 0x120;
    private const uint PROC0_INTS3 = 0x12c;

    public (GPIOPin Gpio, bool IsCtrl) GetPinFromOffset(uint offset)
    {
        var gpioIndex = offset >> 3;
        return (Rp2040.Gpio[gpioIndex], (offset & 0x4) != 0);
    }

    public override uint ReadUint32(uint offset)
    {
        if (offset <= GPIO_CTRL_LAST)
        {
            var (gpio, isCtrl) = GetPinFromOffset(offset);
            return isCtrl ? gpio.Ctrl : gpio.Status;
        }

        if (offset >= INTR0 && offset <= PROC0_INTS3)
        {
            var startIndex = (int)((offset & 0xf) * 2);
            var register = offset & ~0xfu;
            var gpio = Rp2040.Gpio;
            var result = 0u;
            for (var index = 7; index >= 0; index--)
            {
                var pinIndex = index + startIndex;
                if (pinIndex >= gpio.Length)
                {
                    continue; // gpio[index + startIndex] is undefined
                }

                var pin = gpio[pinIndex];
                result <<= 4;
                switch (register)
                {
                    case INTR0:
                        result |= pin.IrqStatus;
                        break;
                    case PROC0_INTE0:
                        result |= pin.IrqEnableMask;
                        break;
                    case PROC0_INTF0:
                        result |= pin.IrqForceMask;
                        break;
                    case PROC0_INTS0:
                        result |= (pin.IrqStatus & pin.IrqEnableMask) | pin.IrqForceMask;
                        break;
                }
            }

            return result;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset <= GPIO_CTRL_LAST)
        {
            var (gpio, isCtrl) = GetPinFromOffset(offset);
            if (isCtrl)
            {
                gpio.Ctrl = unchecked((uint)value);
                gpio.CheckForUpdates();
            }

            return;
        }

        if (offset >= INTR0 && offset <= PROC0_INTS3)
        {
            var startIndex = (int)((offset & 0xf) * 2);
            var register = offset & ~0xfu;
            var gpio = Rp2040.Gpio;
            for (var index = 0; index < 8; index++)
            {
                var pinIndex = index + startIndex;
                if (pinIndex >= gpio.Length)
                {
                    continue; // gpio[index + startIndex] is undefined
                }

                var pin = gpio[pinIndex];
                var pinValue = (uint)((unchecked((int)value) >> (index * 4)) & 0xf);
                var pinRawWriteValue = (uint)((unchecked((int)RawWriteValue) >> (index * 4)) & 0xf);
                switch (register)
                {
                    case INTR0:
                        pin.UpdateIRQValue(pinRawWriteValue);
                        break;
                    case PROC0_INTE0:
                        if (pin.IrqEnableMask != pinValue)
                        {
                            pin.IrqEnableMask = pinValue;
                            Rp2040.UpdateIOInterrupt();
                        }

                        break;
                    case PROC0_INTF0:
                        if (pin.IrqForceMask != pinValue)
                        {
                            pin.IrqForceMask = pinValue;
                            Rp2040.UpdateIOInterrupt();
                        }

                        break;
                }
            }

            return;
        }

        base.WriteUint32(offset, value);
    }
}
