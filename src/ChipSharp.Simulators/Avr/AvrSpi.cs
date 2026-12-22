// The MIT License (MIT)
//
// Copyright (c) 2019-2025 Uri Shaked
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
//
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/spi.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVRSPI is AvrSpi and SPIConfig the
// record AvrSpiConfig; spiConfig is a static member of AvrSpi; onTransfer is a Func<byte, int> and onByte an
// Action<byte> (onTransfer keeps avr8js's deprecation in its comment only, not as an [Obsolete] attribute); the base
// frequency is a double (a JavaScript number); the SPI interrupt, private in avr8js, is internal, because ChipSharp's
// device-mode.mjs reaches it as JavaScript can.

namespace ChipSharp.Simulators.Avr;

/// <summary>An SPI controller's vector and registers (avr8js's SPIConfig).</summary>
/// <param name="SpiInterrupt">The SPI transfer complete interrupt's vector.</param>
/// <param name="SPCR">The SPCR register.</param>
/// <param name="SPSR">The SPSR register.</param>
/// <param name="SPDR">The SPDR register.</param>
public sealed record AvrSpiConfig(int SpiInterrupt, int SPCR, int SPSR, int SPDR);

/// <summary>
/// The SPI controller (avr8js's AVRSPI): a byte written to SPDR is handed to <see cref="OnByte"/>, which must call
/// <see cref="CompleteTransfer"/> with the byte that came back; the default one asks <see cref="OnTransfer"/> for it and
/// completes the transfer <see cref="TransferCycles"/> later.
/// </summary>
public sealed class AvrSpi
{
    /// <summary>The SPI of the ATmega328P (avr8js's spiConfig).</summary>
    public static readonly AvrSpiConfig SpiConfig = new(
        SpiInterrupt: 0x22,
        SPCR: 0x4c,
        SPSR: 0x4d,
        SPDR: 0x4e);

    // Register bits:
    private const int SPCR_SPIE = 0x80; // SPI Interrupt Enable
    private const int SPCR_SPE = 0x40; // SPI Enable
    private const int SPCR_DORD = 0x20; // Data Order
    private const int SPCR_MSTR = 0x10; // Master/Slave Select
    private const int SPCR_CPOL = 0x8; // Clock Polarity
    private const int SPCR_CPHA = 0x4; // Clock Phase
    private const int SPCR_SPR1 = 0x2; // SPI Clock Rate Select 1
    private const int SPCR_SPR0 = 0x1; // SPI Clock Rate Select 0
    private const int SPSR_SPR_MASK = SPCR_SPR1 | SPCR_SPR0;

    private const int SPSR_SPIF = 0x80; // SPI Interrupt Flag
    private const int SPSR_WCOL = 0x40; // Write COLlision Flag
    private const int SPSR_SPI2X = 0x1; // Double SPI Speed Bit

    private const int BitsPerByte = 8;

    private readonly AvrCpu _cpu;
    private readonly AvrSpiConfig _config;
    private readonly double _freqHz;
    private bool _transmissionActive;

    /// <summary>The SPI controller on <paramref name="cpu"/>, with <paramref name="config"/>'s registers, clocked at <paramref name="freqHz"/>.</summary>
    public AvrSpi(AvrCpu cpu, AvrSpiConfig config, double freqHz)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(config);
        _cpu = cpu;
        _config = config;
        _freqHz = freqHz;
        SPI = new AvrInterruptConfig(Address: config.SpiInterrupt, FlagRegister: config.SPSR, FlagMask: SPSR_SPIF,
            EnableRegister: config.SPCR, EnableMask: SPCR_SPIE);
        OnByte = value =>
        {
            var valueIn = OnTransfer(value);
            _cpu.AddClockEvent(() => CompleteTransfer(valueIn), TransferCycles);
        };

        var spcr = config.SPCR;
        var spsr = config.SPSR;
        var spdr = config.SPDR;
        cpu.WriteHooks[spdr] = (value, _, _, _) =>
        {
            if ((cpu.Data[spcr] & SPCR_SPE) == 0)
            {
                // SPI not enabled, ignore write (avr8js returns nothing here, so the byte is still stored in SPDR)
                return false;
            }

            // Write collision
            if (_transmissionActive)
            {
                cpu.Data[spsr] |= SPSR_WCOL;
                return true;
            }

            // Clear write collision / interrupt flags
            cpu.Data[spsr] &= unchecked((byte)~SPSR_WCOL);
            _cpu.ClearInterrupt(SPI);

            _transmissionActive = true;
            OnByte(value);
            return true;
        };
        cpu.WriteHooks[spcr] = (value, _, _, _) =>
        {
            _cpu.UpdateInterruptEnable(SPI, value);
            return false;
        };
        cpu.WriteHooks[spsr] = (value, _, _, _) =>
        {
            _cpu.Data[spsr] = value;
            _cpu.ClearInterruptByFlag(SPI, value);
            return false;
        };
    }

    /// <summary>
    /// Deprecated in avr8js (use <see cref="OnByte"/>): the byte that comes back for the byte sent; by default 0.
    /// </summary>
    public Func<byte, int> OnTransfer { get; set; } = _ => 0;

    /// <summary>
    /// SPI byte transfer callback. Invoked whenever the user code starts an SPI transaction. You can override this with
    /// your own SPI handler logic. The callback receives the byte sent over the SPI MOSI line. It should call
    /// <see cref="CompleteTransfer"/> within <see cref="TransferCycles"/> CPU cycles.
    /// </summary>
    public Action<byte> OnByte { get; set; }

    /// <summary>Whether the controller is the bus's master (MSTR).</summary>
    public bool IsMaster => (_cpu.Data[_config.SPCR] & SPCR_MSTR) != 0;

    /// <summary>"lsbFirst" or "msbFirst" (DORD), as avr8js names them.</summary>
    public string DataOrder => (_cpu.Data[_config.SPCR] & SPCR_DORD) != 0 ? "lsbFirst" : "msbFirst";

    /// <summary>The SPI mode as avr8js works it out: 2 for CPHA plus 1 for CPOL.</summary>
    public int SpiMode
    {
        get
        {
            var cpha = _cpu.Data[_config.SPCR] & SPCR_CPHA;
            var cpol = _cpu.Data[_config.SPCR] & SPCR_CPOL;
            return (cpha != 0 ? 2 : 0) | (cpol != 0 ? 1 : 0);
        }
    }

    /// <summary>The clock divider (SPR1, SPR0 and SPI2X); it only matters in master mode.</summary>
    public int ClockDivider
    {
        get
        {
            var @base = (_cpu.Data[_config.SPSR] & SPSR_SPI2X) != 0 ? 2 : 4;
            return (_cpu.Data[_config.SPCR] & SPSR_SPR_MASK) switch
            {
                0b00 => @base,
                0b01 => @base * 4,
                0b10 => @base * 16,
                0b11 => @base * 32,

                // We should never get here:
                _ => throw new InvalidOperationException("Invalid divider value!"),
            };
        }
    }

    /// <summary>Number of cycles to complete a single byte SPI transaction.</summary>
    public int TransferCycles => ClockDivider * BitsPerByte;

    /// <summary>The SPI frequency, in hertz; it only matters in master mode (a peripheral can go up to F(osc) / 4).</summary>
    public double SpiFrequency => (double)_freqHz / ClockDivider;

    /// <summary>The SPI transfer complete interrupt (private in avr8js).</summary>
    internal AvrInterruptConfig SPI { get; }

    /// <summary>Ends a transfer in progress, if any (avr8js's reset).</summary>
    public void Reset()
    {
        _transmissionActive = false;
    }

    /// <summary>
    /// Completes an SPI transaction. Call this method only from the <see cref="OnByte"/> callback.
    /// <paramref name="receivedByte"/> is the byte read from the SPI MISO line; it is stored as a byte, as avr8js's typed
    /// array stores it.
    /// </summary>
    public void CompleteTransfer(int receivedByte)
    {
        _cpu.Data[_config.SPDR] = (byte)receivedByte;
        _cpu.SetInterruptFlag(SPI);
        _transmissionActive = false;
    }
}
