// Software License Agreement (BSD License)
//
// Copyright (c) 2012, Adafruit Industries
// All rights reserved.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions are met:
// 1. Redistributions of source code must retain the above copyright
// notice, this list of conditions and the following disclaimer.
// 2. Redistributions in binary form must reproduce the above copyright
// notice, this list of conditions and the following disclaimer in the
// documentation and/or other materials provided with the distribution.
// 3. Neither the name of the copyright holders nor the
// names of its contributors may be used to endorse or promote products
// derived from this software without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS ''AS IS'' AND ANY
// EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
// WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
// DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER BE LIABLE FOR ANY
// DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
// (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
// LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
// ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
// (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
// SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
//
// This file was changed for ChipSharp. The values below are those Adafruit_SSD1327's begin sends
// (github.com/adafruit/Adafruit_SSD1327, at commit 6404a444267240bfc19f55c7080c36c9710d13b9: Adafruit_SSD1327.cpp, the
// table init_128x128, for a 128x128 panel), whose license.txt is the text above and whose header says "Written by
// Limor Fried/Ladyada for Adafruit Industries. BSD license, check license.txt for more information. All text above, and
// the splash screen below must be included in any redistribution" (ChipSharp has no splash screen). Changed: written
// as C#, in one write with its control byte; the display stays off (AF is sent after the memory is cleared). The notice
// is in THIRD-PARTY-NOTICES.txt.

namespace ChipSharp.Components;

/// <summary>The write that sets an <see cref="Ssd1327"/> up, as Adafruit_SSD1327's begin has it (the notice above).</summary>
internal static class Ssd1327Settings
{
    /// <summary>
    /// The control byte, then: AE, 81 80, A0 51, A1 00, A2 00, A6, A8 7F, B1 11, B3 00, AB 01, B6 04, BE 0F, BC 08, D5 62,
    /// FD 12, A4.
    /// </summary>
    public static ReadOnlySpan<byte> Setup =>
    [
        Ssd1306.Commands, 0xAE, 0x81, 0x80, 0xA0, 0x51, 0xA1, 0x00, 0xA2, 0x00, 0xA6, 0xA8, 0x7F, 0xB1, 0x11, 0xB3, 0x00,
        0xAB, 0x01, 0xB6, 0x04, 0xBE, 0x0F, 0xBC, 0x08, 0xD5, 0x62, 0xFD, 0x12, 0xA4,
    ];
}
