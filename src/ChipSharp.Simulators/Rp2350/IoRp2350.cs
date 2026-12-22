// Ported to C# from c1570/rp2350js src/peripherals/io_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; a
// CTRL write goes to the pin as its 32 bits, GPIOPin's Ctrl being a uint). Nothing else.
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

/// <summary>
/// rp2350js's IO_BANK0: each pin's STATUS and CTRL, and the raw, enabled, forced and status interrupt registers of
/// processor 0, four bits a pin.
/// </summary>
public sealed class RP2350IO : BasePeripheral<IRPChip>
{
    private const uint GPIO_CTRL_LAST = 0x17c;
    private const uint INTR0 = 0x230;
    private const uint PROC0_INTE0 = 0x248;
    private const uint PROC0_INTF0 = 0x260;
    private const uint PROC0_INTS0 = 0x278;
    private const uint PROC0_INTS5 = 0x28c;

    public RP2350IO(IRPChip rpchip, string name)
        : base(rpchip, name)
    {
    }

    public override uint ReadUint32(uint offset)
    {
        if (offset <= GPIO_CTRL_LAST)
        {
            // Inlined (not a getPinFromOffset() helper): cts2c would heap-allocate the
            // returned object per call, and this is a hot path (every GPIO register access).
            var gpio = Rpchip.Gpio[(int)(offset >> 3)];
            var isCtrl = (offset & 0x4) != 0;
            return isCtrl ? gpio.Ctrl : gpio.Status;
        }

        if (offset >= INTR0 && offset <= PROC0_INTS5)
        {
            // INTR0..5, PROC0_INTE0..5, PROC0_INTF0..5 and PROC0_INTS0..5 each
            // occupy 6 consecutive registers (8 pins per register, 4 bits per pin),
            // and the four groups repeat every 0x18 bytes.
            var groupOffset = (offset - INTR0) % 0x18;
            var startIndex = (int)(groupOffset * 2);
            var register = offset - groupOffset;
            var gpio = Rpchip.Gpio;
            var result = 0u;
            for (var index = 7; index >= 0; index--)
            {
                if (index + startIndex >= gpio.Count)
                {
                    continue;
                }

                var pin = gpio[index + startIndex];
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
            var gpio = Rpchip.Gpio[(int)(offset >> 3)];
            var isCtrl = (offset & 0x4) != 0;
            if (isCtrl)
            {
                gpio.Ctrl = unchecked((uint)value);
                gpio.CheckForUpdates();
            }

            return;
        }

        if (offset >= INTR0 && offset <= PROC0_INTS5)
        {
            var groupOffset = (offset - INTR0) % 0x18;
            var startIndex = (int)(groupOffset * 2);
            var register = offset - groupOffset;
            var gpio = Rpchip.Gpio;
            for (var index = 0; index < 8; index++)
            {
                if (index + startIndex >= gpio.Count)
                {
                    continue;
                }

                var pin = gpio[index + startIndex];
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
                            Rpchip.UpdateIOInterrupt();
                        }

                        break;
                    case PROC0_INTF0:
                        if (pin.IrqForceMask != pinValue)
                        {
                            pin.IrqForceMask = pinValue;
                            Rpchip.UpdateIOInterrupt();
                        }

                        break;
                }
            }

            return;
        }

        base.WriteUint32(offset, value);
    }
}
