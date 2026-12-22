// SPDX-FileCopyrightText: 2022 atanisoft (github.com/atanisoft)
//
// SPDX-License-Identifier: MIT
//
// MIT License
//
// Copyright (c) 2022 Mike Dunston
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
//
// The first two lines are those of esp_lcd_ili9488.c, the rest is the LICENSE file beside it, of the driver esp_lcd_ili9488
// (github.com/atanisoft/esp_lcd_ili9488, at commit a0574bac8e3ba0bd90751d98cfe2615b1dc5e800). The register values below are
// those of its table ili9488_init_default, with COLMOD as it is for SPI. This file was changed for ChipSharp: written as C#,
// each a command, the count of its values, and the values, with comments of its own; MADCTL left out, which LargeTft.Open
// sends itself, and the end mark. The other twelve commands were compared with that file and have the same values in the same
// order. The driver's other table, for IPS panels, is not used: it comes from another library. The notice is in
// THIRD-PARTY-NOTICES.txt too.

namespace ChipSharp.Components;

/// <summary>
/// The register values that set an <see cref="Ili9488"/> up between its reset and MADCTL, as esp_lcd_ili9488 has them: each a
/// command, the count of its values, and the values; no waits.
/// </summary>
internal static class Ili9488Settings
{
    /// <summary>The 12 commands, in flash. The sections are those of the chip's datasheet ("ILI9488", V100).</summary>
    public static ReadOnlySpan<byte> Table =>
    [
        0xE0, 15, 0x00, 0x03, 0x09, 0x08, 0x16, 0x0A, 0x3F, 0x78, 0x4C, 0x09, 0x0A, 0x08, 0x16, 0x1A, 0x0F, // positive gamma (5.3.33)
        0xE1, 15, 0x00, 0x16, 0x19, 0x03, 0x0F, 0x05, 0x32, 0x45, 0x46, 0x04, 0x0E, 0x0D, 0x35, 0x37, 0x0F, // negative gamma (5.3.34)
        0xC0, 2, 0x17, 0x15,                                           // power 1 (5.3.12): VREG1OUT 5.0 V, VREG2OUT -4.875 V
        0xC1, 1, 0x41,                                                 // power 2 (5.3.13): the gates' voltages
        0xC5, 3, 0x00, 0x12, 0x80,                                     // VCOM (5.3.17): from this register, not the panel's own memory
        0x3A, 1, 0x66,                                                 // COLMOD (5.2.34): 18 bits a pixel, what the chip takes over SPI
        0xB0, 1, 0x00,                                                 // the interface's mode (5.3.1): SDI and SDO on pins of their own
        0xB1, 1, 0xA0,                                                 // frame rate (5.3.2): 61 Hz
        0xB4, 1, 0x02,                                                 // inversion of the panel's voltage by 2 dots (5.3.5)
        0xB6, 3, 0x02, 0x02, 0x3B,                                     // display function (5.3.7): the datasheet's own values, 480 lines
        0xB7, 1, 0xC6,                                                 // entry mode (5.3.8)
        0xF7, 4, 0xA9, 0x51, 0x2C, 0x02,                               // adjust 3 (5.3.39): for the chip's DSI interface
    ];
}
