// MIT License
//
// Copyright (c) 2025 Limor Fried/Ladyada for Adafruit Industries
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
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
//
// The notice above is that of Adafruit_ST7796S.cpp in Adafruit's ST77xx library
// (github.com/adafruit/Adafruit-ST7735-Library, at commit d568339f957380ceb05dda57f6712c2704a6394f). The register values
// below are those of its table st7796s_init. This file was changed for ChipSharp: written as C#, each a command, the count of
// its values, and the values, with comments of its own; SWRESET, MADCTL, SLPOUT and DISPON left out, which LargeTft.Open
// sends itself, so the count of commands and the waits too. The ten commands that are left were compared with that file and
// have the same values in the same order. The notice is in THIRD-PARTY-NOTICES.txt too.

namespace ChipSharp.Components;

/// <summary>
/// The register values that set an <see cref="St7796"/> up between its reset and MADCTL, as Adafruit's driver has them: each
/// a command, the count of its values, and the values; no waits.
/// </summary>
internal static class St7796Settings
{
    /// <summary>The 10 commands, in flash. The sections are those of the chip's datasheet ("ST7796S", V1.0, 2014/11).</summary>
    public static ReadOnlySpan<byte> Table =>
    [
        0xF0, 1, 0xC3,                                                 // CSCON (9.3.23): the commands after 0xB0 take values
        0xF0, 1, 0x96,
        0xC5, 1, 0x1C,                                                 // VCOM (9.3.12): 1.0 V, the datasheet's own value
        0x3A, 1, 0x55,                                                 // COLMOD (9.2.32): 16 bits a pixel
        0xB0, 1, 0x80,                                                 // the interface's mode (9.3.1)
        0xB4, 1, 0x00,                                                 // inversion of the panel's voltage by columns (9.3.5)
        0xB6, 3, 0x80, 0x02, 0x3B,                                     // display function (9.3.7): the datasheet's own values, 480 lines
        0xB7, 1, 0xC6,                                                 // entry mode (9.3.8): red's and blue's sixth bit as green's
        0xF0, 1, 0x69,                                                 // CSCON: no more values
        0xF0, 1, 0x3C,
    ];
}
