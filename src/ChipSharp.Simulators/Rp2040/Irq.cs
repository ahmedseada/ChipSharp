// Ported to C# from wokwi/rp2040js src/irq.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: the enum IRQ is a static class of int constants, as the library
// passes its members as numbers (an irq: number); MAX_HARDWARE_IRQ, the module's other export, is one of them.
// Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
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

namespace ChipSharp.Simulators.Rp2040;

/// <summary>The RP2040's interrupt lines, by number (the NVIC's IRQ numbers, datasheet 2.3.2).</summary>
public static class IRQ
{
    public const int TIMER_0 = 0;
    public const int TIMER_1 = 1;
    public const int TIMER_2 = 2;
    public const int TIMER_3 = 3;
    public const int PWM_WRAP = 4;
    public const int USBCTRL = 5;
    public const int XIP = 6;
    public const int PIO0_IRQ0 = 7;
    public const int PIO0_IRQ1 = 8;
    public const int PIO1_IRQ0 = 9;
    public const int PIO1_IRQ1 = 10;
    public const int DMA_IRQ0 = 11;
    public const int DMA_IRQ1 = 12;
    public const int IO_BANK0 = 13;
    public const int IO_QSPI = 14;
    public const int SIO_PROC0 = 15;
    public const int SIO_PROC1 = 16;
    public const int CLOCKS = 17;
    public const int SPI0 = 18;
    public const int SPI1 = 19;
    public const int UART0 = 20;
    public const int UART1 = 21;
    public const int ADC_FIFO = 22;
    public const int I2C0 = 23;
    public const int I2C1 = 24;
    public const int RTC = 25;

    /// <summary>The highest hardware interrupt's number: irq.ts's MAX_HARDWARE_IRQ.</summary>
    public const int MAX_HARDWARE_IRQ = RTC;
}
