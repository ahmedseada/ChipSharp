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
// This file was changed for ChipSharp. The values below are those Adafruit_SSD1306's begin sends
// (github.com/adafruit/Adafruit_SSD1306, at commit 67dee7c809a9b1442362f1ba331cf4105e222526: Adafruit_SSD1306.cpp,
// init1 to init5 and the values between them, for a 128x64 panel with the charge pump on, SSD1306_SWITCHCAPVCC), whose
// license.txt is the text above and whose header says "Written by Limor Fried/Ladyada for Adafruit Industries, with
// contributions from the open source community. BSD license, all text above, and the splash screen included below, must
// be included in any redistribution" (ChipSharp has no splash screen). Changed: written as C#, in one write with its
// control byte; the display stays off (AF is sent after the memory is cleared); a 128x32 panel's values are put in by
// Ssd1306.Init. The notice is in THIRD-PARTY-NOTICES.txt.

namespace ChipSharp.Components;

/// <summary>The write that sets an <see cref="Ssd1306"/> up, as Adafruit_SSD1306's begin has it (the notice above).</summary>
internal static class Ssd1306Settings
{
    /// <summary>
    /// The control byte, then: AE, D5 80, A8 3F, D3 00, 40, 8D 14, 20 00, A1, C8, DA 12, 81 CF, D9 F1, DB 40, A4, A6, 2E.
    /// </summary>
    public static ReadOnlySpan<byte> Setup =>
    [
        Ssd1306.Commands, 0xAE, 0xD5, 0x80, 0xA8, 0x3F, 0xD3, 0x00, 0x40, 0x8D, 0x14, 0x20, 0x00, 0xA1, 0xC8, 0xDA, 0x12,
        0x81, 0xCF, 0xD9, 0xF1, 0xDB, 0x40, 0xA4, 0xA6, 0x2E,
    ];
}
