// Ported to C# from c1570/rp2350js src/peripherals/dma_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins): only its enum DREQChannel2350, which the chip gives the UARTs (and P5's
// blocks) before the DMA itself is ported (P5), changed: a static class of int constants, as the library passes its
// members as numbers. Nothing else.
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
/// The RP2350's DMA requests (DREQ numbers, datasheet 12.6.4.1), by the block and direction that raise them.
/// </summary>
public static class DREQChannel2350
{
    public const int DREQ_PIO0_TX0 = 0;
    public const int DREQ_PIO0_TX1 = 1;
    public const int DREQ_PIO0_TX2 = 2;
    public const int DREQ_PIO0_TX3 = 3;
    public const int DREQ_PIO0_RX0 = 4;
    public const int DREQ_PIO0_RX1 = 5;
    public const int DREQ_PIO0_RX2 = 6;
    public const int DREQ_PIO0_RX3 = 7;
    public const int DREQ_PIO1_TX0 = 8;
    public const int DREQ_PIO1_TX1 = 9;
    public const int DREQ_PIO1_TX2 = 10;
    public const int DREQ_PIO1_TX3 = 11;
    public const int DREQ_PIO1_RX0 = 12;
    public const int DREQ_PIO1_RX1 = 13;
    public const int DREQ_PIO1_RX2 = 14;
    public const int DREQ_PIO1_RX3 = 15;
    public const int DREQ_PIO2_TX0 = 16;
    public const int DREQ_PIO2_TX1 = 17;
    public const int DREQ_PIO2_TX2 = 18;
    public const int DREQ_PIO2_TX3 = 19;
    public const int DREQ_PIO2_RX0 = 20;
    public const int DREQ_PIO2_RX1 = 21;
    public const int DREQ_PIO2_RX2 = 22;
    public const int DREQ_PIO2_RX3 = 23;
    public const int DREQ_SPI0_TX = 24;
    public const int DREQ_SPI0_RX = 25;
    public const int DREQ_SPI1_TX = 26;
    public const int DREQ_SPI1_RX = 27;
    public const int DREQ_UART0_TX = 28;
    public const int DREQ_UART0_RX = 29;
    public const int DREQ_UART1_TX = 30;
    public const int DREQ_UART1_RX = 31;
    public const int DREQ_PWM_WRAP0 = 32;
    public const int DREQ_PWM_WRAP1 = 33;
    public const int DREQ_PWM_WRAP2 = 34;
    public const int DREQ_PWM_WRAP3 = 35;
    public const int DREQ_PWM_WRAP4 = 36;
    public const int DREQ_PWM_WRAP5 = 37;
    public const int DREQ_PWM_WRAP6 = 38;
    public const int DREQ_PWM_WRAP7 = 39;
    public const int DREQ_PWM_WRAP8 = 40;
    public const int DREQ_PWM_WRAP9 = 41;
    public const int DREQ_PWM_WRAP10 = 42;
    public const int DREQ_PWM_WRAP11 = 43;
    public const int DREQ_I2C0_TX = 44;
    public const int DREQ_I2C0_RX = 45;
    public const int DREQ_I2C1_TX = 46;
    public const int DREQ_I2C1_RX = 47;
    public const int DREQ_ADC = 48;
    public const int DREQ_XIP_STREAM = 49;
    public const int DREQ_XIP_QMITX = 50;
    public const int DREQ_XIP_QMIRX = 51;
    public const int DREQ_HSTX = 52;
    public const int DREQ_CORESIGHT = 53;
    public const int DREQ_SHA256 = 54;
    public const int DREQ_MAX = 55;
}
