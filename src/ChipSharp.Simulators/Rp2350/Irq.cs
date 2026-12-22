// Ported to C# from c1570/rp2350js src/irq_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: the enum IRQ2350 is a static class of int constants, as the library passes
// its members as numbers (an irq: number); MAX_HARDWARE_IRQ, the module's other export, is one of them. Nothing else.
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

/// <summary>The RP2350's interrupt lines, by number (the NVIC's IRQ numbers, datasheet 3.2).</summary>
public static class IRQ2350
{
    public const int TIMER0_IRQ_0 = 0;
    public const int TIMER0_IRQ_1 = 1;
    public const int TIMER0_IRQ_2 = 2;
    public const int TIMER0_IRQ_3 = 3;
    public const int TIMER1_IRQ_0 = 4;
    public const int TIMER1_IRQ_1 = 5;
    public const int TIMER1_IRQ_2 = 6;
    public const int TIMER1_IRQ_3 = 7;
    public const int PWM_IRQ_WRAP_0 = 8;
    public const int PWM_IRQ_WRAP_1 = 9;
    public const int DMA_IRQ_0 = 10;
    public const int DMA_IRQ_1 = 11;
    public const int DMA_IRQ_2 = 12;
    public const int DMA_IRQ_3 = 13;
    public const int USBCTRL_IRQ = 14;
    public const int PIO0_IRQ_0 = 15;
    public const int PIO0_IRQ_1 = 16;
    public const int PIO1_IRQ_0 = 17;
    public const int PIO1_IRQ_1 = 18;
    public const int PIO2_IRQ_0 = 19;
    public const int PIO2_IRQ_1 = 20;
    public const int IO_IRQ_BANK0 = 21;
    public const int IO_IRQ_BANK0_NS = 22;
    public const int IO_IRQ_QSPI = 23;
    public const int IO_IRQ_QSPI_NS = 24;
    public const int SIO_IRQ_FIFO = 25;
    public const int SIO_IRQ_BELL = 26;
    public const int SIO_IRQ_FIFO_NS = 27;
    public const int SIO_IRQ_BELL_NS = 28;
    public const int SIO_IRQ_MTIMECMP = 29;
    public const int CLOCKS_IRQ = 30;
    public const int SPI0_IRQ = 31;
    public const int SPI1_IRQ = 32;
    public const int UART0_IRQ = 33;
    public const int UART1_IRQ = 34;
    public const int ADC_IRQ_FIFO = 35;
    public const int I2C0_IRQ = 36;
    public const int I2C1_IRQ = 37;
    public const int OTP_IRQ = 38;
    public const int TRNG_IRQ = 39;
    public const int PROC0_IRQ_CTI = 40;
    public const int PROC1_IRQ_CTI = 41;
    public const int PLL_SYS_IRQ = 42;
    public const int PLL_USB_IRQ = 43;
    public const int POWMAN_IRQ_POW = 44;
    public const int POWMAN_IRQ_TIMER = 45;
    public const int SPAREIRQ_IRQ_0 = 46;
    public const int SPAREIRQ_IRQ_1 = 47;
    public const int SPAREIRQ_IRQ_2 = 48;
    public const int SPAREIRQ_IRQ_3 = 49;

    // kept from rp2350js: SPAREIRQ_IRQ_4 is 40 there (PROC0_IRQ_CTI's number), where the datasheet has 50
    public const int SPAREIRQ_IRQ_4 = 40;
    public const int SPAREIRQ_IRQ_5 = 51;

    /// <summary>The highest hardware interrupt's number: irq_rp2350.ts's MAX_HARDWARE_IRQ.</summary>
    public const int MAX_HARDWARE_IRQ = SPAREIRQ_IRQ_5;
}
