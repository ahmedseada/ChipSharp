// Copyright (c) 2023 Mr Beam Lasers GmbH.
// Copyright (c) 2023 Amrith Venkat Kesavamoorthi <amrith@mr-beam.org>
// Copyright (c) 2023 Martin Kiepfer <mrmarteng@teleschirm.org>
// SPDX-License-Identifier: Apache-2.0
//
// This file was changed for ChipSharp. The register values below are those Zephyr's driver of the chip sends
// (github.com/zephyrproject-rtos/zephyr, at commit 7758828748dc8234c144f64670edcc5d1000fd01):
// drivers/display/display_gc9x01x.c, default_init_regs, the two commands before it and COLMOD's 16 bits a pixel, and
// the defaults of dts/bindings/display/galaxycore,gc9x01x.yaml for 0xC3, 0xC4, 0xC9, 0xE8 and 0xF0 to 0xF3. Both files
// have the header above. All 43 commands were compared with them, and have the same values. Changed: written as C#, one
// table of commands, counts and values, with comments of its own; and nine registers the datasheet describes (0x3A and the
// eight of the binding) stand among the others, not after them. That order is the one of the panel maker's example,
// Waveshare's LCD_Module_code/Arduino/LCD_1inch28/LCD_Driver.cpp of 2020-12-22 (in
// files.waveshare.com/upload/8/8d/LCD_Module_code.zip), whose header names the "Waveshare team" and gives the MIT
// license's permission. Both notices are in THIRD-PARTY-NOTICES.txt.

namespace ChipSharp.Components;

/// <summary>
/// The register values that set a <see cref="Gc9a01"/> up between its reset and MADCTL, as Zephyr's driver has them: each
/// a command, the count of its values, and the values; no waits.
/// </summary>
/// <remarks>
/// The chip's datasheet ("GC9A01 DataSheet", Rev. 1.0 Preliminary) describes 12 of the 43 registers: those lines have its
/// section. The other 31 are not in it at all, and Zephyr's file says the same: "There are a lot of undocumented commands
/// within the manufacturer sample code, that are essential for proper operation of the display controller".
/// </remarks>
internal static class Gc9a01Settings
{
    /// <summary>The 43 commands, in flash.</summary>
    public static ReadOnlySpan<byte> Table =>
    [
        0xFE, 0,                                                       // inter register enable 1 (6.4.8), then 2 (6.4.9): the
        0xEF, 0,                                                       // registers after them take values
        0xEB, 1, 0x14,                                                 // not documented
        0x84, 1, 0x40,                                                 // not documented
        0x85, 1, 0xFF,                                                 // not documented
        0x86, 1, 0xFF,                                                 // not documented
        0x87, 1, 0xFF,                                                 // not documented
        0x88, 1, 0x0A,                                                 // not documented
        0x89, 1, 0x21,                                                 // not documented
        0x8A, 1, 0x00,                                                 // not documented
        0x8B, 1, 0x80,                                                 // not documented
        0x8C, 1, 0x01,                                                 // not documented
        0x8D, 1, 0x01,                                                 // not documented
        0x8E, 1, 0xFF,                                                 // not documented
        0x8F, 1, 0xFF,                                                 // not documented
        0xB6, 2, 0x00, 0x20,                                           // display function (6.3.3): SS, from source S360 on
        0x3A, 1, 0x55,                                                 // COLMOD (6.2.22): 16 bits a pixel
        0x90, 4, 0x08, 0x08, 0x08, 0x08,                               // not documented
        0xBD, 1, 0x06,                                                 // not documented
        0xBC, 1, 0x00,                                                 // not documented
        0xFF, 3, 0x60, 0x01, 0x04,                                     // not documented
        0xC3, 1, 0x13,                                                 // power 2 (6.4.4): VREG1's voltages
        0xC4, 1, 0x13,                                                 // power 3 (6.4.5): VREG2's
        0xC9, 1, 0x22,                                                 // power 4 (6.4.6): both
        0xBE, 1, 0x11,                                                 // not documented
        0xE1, 2, 0x10, 0x0E,                                           // not documented
        0xDF, 3, 0x21, 0x0C, 0x02,                                     // not documented
        0xF0, 6, 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A,                   // gamma 1 to 4 (6.4.10 to 6.4.13)
        0xF1, 6, 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F,
        0xF2, 6, 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A,
        0xF3, 6, 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F,
        0xED, 2, 0x1B, 0x0B,                                           // not documented
        0xAE, 1, 0x77,                                                 // not documented
        0xCD, 1, 0x63,                                                 // not documented
        0x70, 9, 0x07, 0x07, 0x04, 0x0E, 0x0F, 0x09, 0x07, 0x08, 0x03, // not documented
        0xE8, 1, 0x34,                                                 // frame rate (6.4.1): 4-dot inversion
        0x62, 12, 0x18, 0x0D, 0x71, 0xED, 0x70, 0x70, 0x18, 0x0F, 0x71, 0xEF, 0x70, 0x70, // not documented
        0x63, 12, 0x18, 0x11, 0x71, 0xF1, 0x70, 0x70, 0x18, 0x13, 0x71, 0xF3, 0x70, 0x70, // not documented
        0x64, 7, 0x28, 0x29, 0xF1, 0x01, 0xF1, 0x00, 0x07,             // not documented
        0x66, 10, 0x3C, 0x00, 0xCD, 0x67, 0x45, 0x45, 0x10, 0x00, 0x00, 0x00, // not documented
        0x67, 10, 0x00, 0x3C, 0x00, 0x00, 0x00, 0x01, 0x54, 0x10, 0x32, 0x98, // not documented
        0x74, 7, 0x10, 0x85, 0x80, 0x00, 0x00, 0x4E, 0x00,             // not documented
        0x98, 2, 0x3E, 0x07,                                           // not documented
    ];
}
