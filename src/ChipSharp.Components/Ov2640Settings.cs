// Copyright 2015-2016 Espressif Systems (Shanghai) PTE LTD
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
// This file was changed for ChipSharp. The register values below are three of the tables of Espressif's esp32-camera,
// sensors/private_include/ov2640_settings.h (github.com/espressif/esp32-camera, at commit
// 823cf9d4056e47a926a095d9f7a3a250a9ee99cd; the file last changed in ae32d52cc27136d3b37ebcb4efc187dcdeb5fdf0):
// ov2640_settings_cif, ov2640_settings_to_cif and ov2640_settings_jpeg3, every pair in its order. Changed: written as C#,
// each name replaced by its number, the comments, and the end marks left out; the file's other tables are not here. The
// names' numbers are those of sensors/private_include/ov2640_regs.h at the same commit, whose header reads: "This file is
// part of the OpenMV project. Copyright (c) 2013/2014 Ibrahim Abdelkader <i.abdalkader@gmail.com>. This work is licensed
// under the MIT license". Both notices are in THIRD-PARTY-NOTICES.txt.

namespace ChipSharp.Components;

/// <summary>
/// The register values that start an <see cref="Ov2640"/> and make it send JPEG, as Espressif's esp32-camera has them: a
/// register and its value, one pair after another, in the order they are written.
/// </summary>
/// <remarks>
/// OmniVision's datasheet (OV2640, version 1.6, February 28, 2006, tables 12 and 13) names only some of these registers.
/// Of the others it says "All other registers are factory-reserved. Please contact OmniVision Technologies for reference
/// register settings": those are marked reserved below, and Espressif's file is the only source of their values here. The
/// maker's own list is in its "OV2640 Camera Module Software Application Notes", which could not be had. One value is worth
/// knowing: COM2 is 2, which Espressif's names call the outputs at 3 times their drive, and the datasheet 2 times.
/// </remarks>
internal static class Ov2640Settings
{
    /// <summary>After a reset: the sensor and the DSP set up (ov2640_settings_cif).</summary>
    public static ReadOnlySpan<byte> Start =>
    [
        0xFF, 0x00,                                                                    // the DSP's registers
        0x2C, 0xFF,  0x2E, 0xDF,                                                       // reserved
        0xFF, 0x01,                                                                    // the sensor's registers
        0x3C, 0x32,                                                                    // reserved
        0x11, 0x01,                                                                    // CLKRC
        0x09, 0x02,                                                                    // COM2
        0x04, 0x28,                                                                    // REG04
        0x13, 0xE5,                                                                    // COM8
        0x14, 0x48,                                                                    // COM9
        0x2C, 0x0C,  0x33, 0x78,  0x3A, 0x33,  0x3B, 0xFB,  0x3E, 0x00,  0x43, 0x11,   // reserved
        0x16, 0x10,  0x39, 0x92,  0x35, 0xDA,  0x22, 0x1A,  0x37, 0xC3,  0x23, 0x00,   // reserved
        0x34, 0xC0,                                                                    // ARCOM2
        0x06, 0x88,  0x07, 0xC0,                                                       // reserved
        0x0D, 0x87,                                                                    // COM4
        0x0E, 0x41,  0x4C, 0x00,  0x4A, 0x81,  0x21, 0x99,                             // reserved
        0x24, 0x40,                                                                    // AEW
        0x25, 0x38,                                                                    // AEB
        0x26, 0x82,                                                                    // VV
        0x5C, 0x00,  0x63, 0x00,                                                       // reserved
        0x61, 0x70,                                                                    // HISTO_LOW
        0x62, 0x80,                                                                    // HISTO_HIGH
        0x7C, 0x05,  0x20, 0x80,  0x28, 0x30,  0x6C, 0x00,  0x6D, 0x80,  0x6E, 0x00,   // reserved
        0x70, 0x02,  0x71, 0x94,  0x73, 0xC1,  0x3D, 0x34,  0x5A, 0x57,                // reserved
        0x4F, 0xBB,                                                                    // BD50
        0x50, 0x9C,                                                                    // BD60
        0x12, 0x20,                                                                    // COM7
        0x17, 0x11,                                                                    // HREFST
        0x18, 0x43,                                                                    // HREFEND
        0x19, 0x00,                                                                    // VSTRT
        0x1A, 0x25,                                                                    // VEND
        0x32, 0x89,                                                                    // REG32
        0x37, 0xC0,                                                                    // reserved
        0x4F, 0xCA,                                                                    // BD50
        0x50, 0xA8,                                                                    // BD60
        0x6D, 0x00,  0x3D, 0x38,                                                       // reserved
        0xFF, 0x00,                                                                    // the DSP's registers
        0xE5, 0x7F,                                                                    // reserved
        0xF9, 0xC0,                                                                    // MC_BIST
        0x41, 0x24,                                                                    // reserved
        0xE0, 0x14,                                                                    // RESET
        0x76, 0xFF,  0x33, 0xA0,  0x42, 0x20,  0x43, 0x18,  0x4C, 0x00,                // reserved
        0x87, 0x50,                                                                    // CTRL3
        0x88, 0x3F,  0xD7, 0x03,  0xD9, 0x10,                                          // reserved
        0xD3, 0x82,                                                                    // R_DVP_SP
        0xC8, 0x08,  0xC9, 0x80,                                                       // reserved
        0x7C, 0x00,                                                                    // BPADDR
        0x7D, 0x00,                                                                    // BPDATA
        0x7C, 0x03,                                                                    // BPADDR
        0x7D, 0x48,  0x7D, 0x48,                                                       // BPDATA
        0x7C, 0x08,                                                                    // BPADDR
        0x7D, 0x20,  0x7D, 0x10,  0x7D, 0x0E,                                          // BPDATA
        0x90, 0x00,  0x91, 0x0E,  0x91, 0x1A,  0x91, 0x31,  0x91, 0x5A,  0x91, 0x69,   // reserved
        0x91, 0x75,  0x91, 0x7E,  0x91, 0x88,  0x91, 0x8F,  0x91, 0x96,  0x91, 0xA3,   // reserved
        0x91, 0xAF,  0x91, 0xC4,  0x91, 0xD7,  0x91, 0xE8,  0x91, 0x20,  0x92, 0x00,   // reserved
        0x93, 0x06,  0x93, 0xE3,  0x93, 0x05,  0x93, 0x05,  0x93, 0x00,  0x93, 0x04,   // reserved
        0x93, 0x00,  0x93, 0x00,  0x93, 0x00,  0x93, 0x00,  0x93, 0x00,  0x93, 0x00,   // reserved
        0x93, 0x00,  0x96, 0x00,  0x97, 0x08,  0x97, 0x19,  0x97, 0x02,  0x97, 0x0C,   // reserved
        0x97, 0x24,  0x97, 0x30,  0x97, 0x28,  0x97, 0x26,  0x97, 0x02,  0x97, 0x98,   // reserved
        0x97, 0x80,  0x97, 0x00,  0x97, 0x00,  0xA4, 0x00,  0xA8, 0x00,  0xC5, 0x11,   // reserved
        0xC6, 0x51,  0xBF, 0x80,  0xC7, 0x10,  0xB6, 0x66,  0xB8, 0xA5,  0xB7, 0x64,   // reserved
        0xB9, 0x7C,  0xB3, 0xAF,  0xB4, 0x97,  0xB5, 0xFF,  0xB0, 0xC5,  0xB1, 0x94,   // reserved
        0xB2, 0x0F,  0xC4, 0x5C,                                                       // reserved
        0xC3, 0xFD,                                                                    // CTRL1
        0x7F, 0x00,  0xE5, 0x1F,  0xE1, 0x67,  0xDD, 0x7F,                             // reserved
        0xDA, 0x00,                                                                    // IMAGE_MODE
        0xE0, 0x00,                                                                    // RESET
        0x05, 0x00,                                                                    // R_BYPASS
    ];

    /// <summary>The sensor reading 400 x 296 pixels of its whole field of view, for the DSP to scale down (ov2640_settings_to_cif).</summary>
    public static ReadOnlySpan<byte> Cif =>
    [
        0xFF, 0x01,                                                                    // the sensor's registers
        0x12, 0x20,                                                                    // COM7
        0x03, 0x0A,                                                                    // COM1
        0x32, 0x89,                                                                    // REG32
        0x17, 0x11,                                                                    // HREFST
        0x18, 0x43,                                                                    // HREFEND
        0x19, 0x00,                                                                    // VSTRT
        0x1A, 0x25,                                                                    // VEND
        0x4F, 0xCA,                                                                    // BD50
        0x50, 0xA8,                                                                    // BD60
        0x5A, 0x23,  0x6D, 0x00,  0x3D, 0x38,  0x39, 0x92,  0x35, 0xDA,  0x22, 0x1A,   // reserved
        0x37, 0xC3,  0x23, 0x00,                                                       // reserved
        0x34, 0xC0,                                                                    // ARCOM2
        0x06, 0x88,  0x07, 0xC0,                                                       // reserved
        0x0D, 0x87,                                                                    // COM4
        0x0E, 0x41,  0x4C, 0x00,                                                       // reserved
        0xFF, 0x00,                                                                    // the DSP's registers
        0xE0, 0x04,                                                                    // RESET
        0xC0, 0x32,                                                                    // HSIZE8
        0xC1, 0x25,                                                                    // VSIZE8
        0x8C, 0x00,                                                                    // SIZEL
        0x51, 0x64,                                                                    // HSIZE
        0x52, 0x4A,                                                                    // VSIZE
        0x53, 0x00,                                                                    // XOFFL
        0x54, 0x00,                                                                    // YOFFL
        0x55, 0x00,                                                                    // VHYX
        0x57, 0x00,                                                                    // TEST
        0x86, 0x3D,                                                                    // CTRL2
        0x50, 0x80,                                                                    // CTRLI
    ];

    /// <summary>JPEG out, with HREF high for the whole frame (ov2640_settings_jpeg3).</summary>
    public static ReadOnlySpan<byte> Jpeg =>
    [
        0xFF, 0x00,                                                                    // the DSP's registers
        0xE0, 0x14,                                                                    // RESET
        0xDA, 0x12,                                                                    // IMAGE_MODE
        0xD7, 0x03,  0xE1, 0x77,  0xE5, 0x1F,  0xD9, 0x10,  0xDF, 0x80,  0x33, 0x80,   // reserved
        0x3C, 0x10,  0xEB, 0x30,  0xDD, 0x7F,                                          // reserved
        0xE0, 0x00,                                                                    // RESET
    ];
}
