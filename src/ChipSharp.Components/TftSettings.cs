// From two libraries of Adafruit Industries, whose texts ask to be kept with what is redistributed:
//
// Adafruit_ILI9341 (github.com/adafruit/Adafruit_ILI9341, at commit 432ca96445580b58c5d5bf914dd8aa915a0bae6e),
// Adafruit_ILI9341.cpp: initcmd. Its header says:
//   Written by Limor "ladyada" Fried for Adafruit Industries.
//   BSD license, all text here must be included in any redistribution.
// Its README.md says "MIT license, all text above must be included in any redistribution"; the repository has no license
// file.
//
// Adafruit-ST7735-Library (github.com/adafruit/Adafruit-ST7735-Library, at commit
// d568339f957380ceb05dda57f6712c2704a6394f): Adafruit_ST7735.cpp (Rcmd1, Rcmd3, initR's and setRotation's offsets),
// Adafruit_ST7789.cpp (generic_st7789, init's offsets), Adafruit_ST77xx.cpp (setRotation's MADCTL values). Its header
// (Adafruit_ST77xx.cpp, README.txt) says:
//   Written by Limor Fried/Ladyada for Adafruit Industries.
//   MIT license, all text above must be included in any redistribution
//
// This file was changed for ChipSharp: the values written as C#, in Adafruit's encoding of a command, its count (+ 0x80
// for a wait) and its parameters, but without each list's count of commands; the ILI9341's begins with SWRESET and its
// 150 ms, which Adafruit's begin sends before initcmd; the ST7789's CASET and RASET and the ST7735's Rcmd2 are left out
// (every drawing sets its own window); the offsets of each panel in one row with its flags. Every value was compared with
// those files. Both headers, whole, are in THIRD-PARTY-NOTICES.txt.

namespace ChipSharp.Components;

/// <summary>
/// The tables a <see cref="Tft"/> sets its panel up with, and each panel's size, offsets and flags: Adafruit's values
/// (the notice above).
/// </summary>
internal static class TftSettings
{
    /// <summary>
    /// Each panel's row: its width, its height / 8, the column and row offsets of rotations 0 and 1 (colstart,
    /// rowstart), those of rotations 2 and 3 (colstart2, rowstart2), its flags: Adafruit's values.
    /// </summary>
    public static ReadOnlySpan<byte> Panels =>
    [
        240, 320 / 8, 0, 0, 0, 0, Tft.FamilyIli9341 | Tft.FlagBgr,      // Ili9341
        240, 320 / 8, 0, 0, 0, 0, Tft.FamilySt7789,                     // St7789: 240x320
        240, 240 / 8, 0, 80, 0, 0, Tft.FamilySt7789,                    // St7789Square: 240x240, rows 80 to 319 at first
        135, 240 / 8, 53, 40, 52, 40, Tft.FamilySt7789,                 // St7789Small: 135x240, centred
        128, 160 / 8, 0, 0, 0, 0, Tft.FamilySt7735 | Tft.FlagBgr,       // St7735: the red tab
        128, 160 / 8, 0, 0, 0, 0, Tft.FamilySt7735,                     // St7735Black: the black tab, RGB
        128, 160 / 8, 2, 1, 2, 1, Tft.FamilySt7735 | Tft.FlagBgr,       // St7735Green: the green tab
        128, 128 / 8, 2, 3, 2, 1, Tft.FamilySt7735 | Tft.FlagBgr,       // St7735Square: 1.44-inch, the green tab 144
        80, 160 / 8, 24, 0, 24, 0, Tft.FamilySt7735,                    // St7735Mini: 0.96-inch, RGB
        80, 160 / 8, 26, 1, 26, 1, Tft.FamilySt7735 | Tft.FlagBgr | Tft.FlagInvert, // St7735MiniPlugin: 0.96-inch IPS, inverted
    ];

    /// <summary>The ILI9341's: SWRESET, then Adafruit_ILI9341's <c>initcmd</c>.</summary>
    public static ReadOnlySpan<byte> Ili9341 =>
    [
        0x01, Tft.Delay, 150,                                              // SWRESET
        0xEF, 3, 0x03, 0x80, 0x02,
        0xCF, 3, 0x00, 0xC1, 0x30,
        0xED, 4, 0x64, 0x03, 0x12, 0x81,
        0xE8, 3, 0x85, 0x00, 0x78,
        0xCB, 5, 0x39, 0x2C, 0x00, 0x34, 0x02,
        0xF7, 1, 0x20,
        0xEA, 2, 0x00, 0x00,
        0xC0, 1, 0x23,                                                 // PWCTR1
        0xC1, 1, 0x10,                                                 // PWCTR2
        0xC5, 2, 0x3E, 0x28,                                           // VMCTR1
        0xC7, 1, 0x86,                                                 // VMCTR2
        0x36, 1, 0x48,                                                 // MADCTL
        0x37, 1, 0x00,                                                 // VSCRSADD
        0x3A, 1, 0x55,                                                 // COLMOD: 16 bits a pixel
        0xB1, 2, 0x00, 0x18,                                           // FRMCTR1
        0xB6, 3, 0x08, 0x82, 0x27,                                     // DFUNCTR
        0xF2, 1, 0x00,                                                 // 3-gamma off
        0x26, 1, 0x01,                                                 // GAMMASET
        0xE0, 15, 0x0F, 0x31, 0x2B, 0x0C, 0x0E, 0x08, 0x4E, 0xF1, 0x37, 0x07, 0x10, 0x03, 0x0E, 0x09, 0x00,
        0xE1, 15, 0x00, 0x0E, 0x14, 0x03, 0x11, 0x07, 0x31, 0xC1, 0x48, 0x08, 0x0F, 0x0C, 0x31, 0x36, 0x0F,
        0x11, Tft.Delay, 150,                                              // SLPOUT
        0x29, Tft.Delay, 150,                                              // DISPON
    ];

    /// <summary>The ST7735's: Adafruit_ST7735's <c>Rcmd1</c>, then its <c>Rcmd3</c>.</summary>
    public static ReadOnlySpan<byte> St7735 =>
    [
        0x01, Tft.Delay, 150,                                              // SWRESET
        0x11, Tft.Delay, 255,                                              // SLPOUT, 500 ms
        0xB1, 3, 0x01, 0x2C, 0x2D,                                     // FRMCTR1
        0xB2, 3, 0x01, 0x2C, 0x2D,                                     // FRMCTR2
        0xB3, 6, 0x01, 0x2C, 0x2D, 0x01, 0x2C, 0x2D,                   // FRMCTR3
        0xB4, 1, 0x07,                                                 // INVCTR
        0xC0, 3, 0xA2, 0x02, 0x84,                                     // PWCTR1
        0xC1, 1, 0xC5,                                                 // PWCTR2
        0xC2, 2, 0x0A, 0x00,                                           // PWCTR3
        0xC3, 2, 0x8A, 0x2A,                                           // PWCTR4
        0xC4, 2, 0x8A, 0xEE,                                           // PWCTR5
        0xC5, 1, 0x0E,                                                 // VMCTR1
        0x20, 0,                                                       // INVOFF
        0x36, 1, 0xC8,                                                 // MADCTL
        0x3A, 1, 0x05,                                                 // COLMOD: 16 bits a pixel
        0xE0, 16, 0x02, 0x1C, 0x07, 0x12, 0x37, 0x32, 0x29, 0x2D, 0x29, 0x25, 0x2B, 0x39, 0x00, 0x01, 0x03, 0x10,
        0xE1, 16, 0x03, 0x1D, 0x07, 0x06, 0x2E, 0x2C, 0x29, 0x2D, 0x2E, 0x2E, 0x37, 0x3F, 0x00, 0x00, 0x02, 0x10,
        0x13, Tft.Delay, 10,                                               // NORON
        0x29, Tft.Delay, 100,                                              // DISPON
    ];

    /// <summary>The ST7789's: Adafruit_ST7789's <c>generic_st7789</c>, its CASET and RASET left out.</summary>
    public static ReadOnlySpan<byte> St7789 =>
    [
        0x01, Tft.Delay, 150,                                              // SWRESET
        0x11, Tft.Delay, 10,                                               // SLPOUT
        0x3A, 1 | Tft.Delay, 0x55, 10,                                     // COLMOD: 16 bits a pixel
        0x36, 1, 0x08,                                                 // MADCTL
        0x21, Tft.Delay, 10,                                               // INVON
        0x13, Tft.Delay, 10,                                               // NORON
        0x29, Tft.Delay, 10,                                               // DISPON
    ];
}
