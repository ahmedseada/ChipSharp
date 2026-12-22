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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/usart.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVRUSART is AvrUsart and USARTConfig
// the record AvrUsartConfig; usart0Config is a static member of AvrUsart; the callbacks are Action delegates
// (onByteTransmit an Action<byte>, onLineTransmit an Action<string>); the line buffer is a StringBuilder; writeByte
// returns a bool?, null where avr8js returns undefined (a byte taken at once); the baud rate is a long, floored as
// avr8js floors it; the base frequency is a double (a fraction kept, as a JavaScript number); the interrupts, the
// config and cyclesPerChar, private in avr8js, are internal, because tools/avr-sim's run.mjs reaches them as JavaScript
// can.

using System.Text;

namespace ChipSharp.Simulators.Avr;

/// <summary>A USART's vectors and registers (avr8js's USARTConfig).</summary>
/// <param name="RxCompleteInterrupt">The receive complete interrupt's vector.</param>
/// <param name="DataRegisterEmptyInterrupt">The data register empty interrupt's vector.</param>
/// <param name="TxCompleteInterrupt">The transmit complete interrupt's vector.</param>
/// <param name="UCSRA">The UCSRA register.</param>
/// <param name="UCSRB">The UCSRB register.</param>
/// <param name="UCSRC">The UCSRC register.</param>
/// <param name="UBRRL">The UBRRL register.</param>
/// <param name="UBRRH">The UBRRH register.</param>
/// <param name="UDR">The UDR register.</param>
public sealed record AvrUsartConfig(int RxCompleteInterrupt, int DataRegisterEmptyInterrupt, int TxCompleteInterrupt,
    int UCSRA, int UCSRB, int UCSRC, int UBRRL, int UBRRH, int UDR);

/// <summary>
/// A USART (avr8js's AVRUSART): a byte written to UDR is handed to <see cref="OnByteTransmit"/> at once and the
/// transmitter is free again one character's time later; a byte given to <see cref="WriteByte"/> is received one
/// character's time later (or at once), into a receiver that holds one byte.
/// </summary>
public sealed class AvrUsart
{
    /// <summary>USART0 of the ATmega328P (avr8js's usart0Config).</summary>
    public static readonly AvrUsartConfig Usart0Config = new(
        RxCompleteInterrupt: 0x24,
        DataRegisterEmptyInterrupt: 0x26,
        TxCompleteInterrupt: 0x28,
        UCSRA: 0xc0,
        UCSRB: 0xc1,
        UCSRC: 0xc2,
        UBRRL: 0xc4,
        UBRRH: 0xc5,
        UDR: 0xc6);

    // Register bits:
    private const int UCSRA_RXC = 0x80; // USART Receive Complete
    private const int UCSRA_TXC = 0x40; // USART Transmit Complete
    private const int UCSRA_UDRE = 0x20; // USART Data Register Empty
    private const int UCSRA_FE = 0x10; // Frame Error
    private const int UCSRA_DOR = 0x8; // Data OverRun
    private const int UCSRA_UPE = 0x4; // USART Parity Error
    private const int UCSRA_U2X = 0x2; // Double the USART Transmission Speed
    private const int UCSRA_MPCM = 0x1; // Multi-processor Communication Mode
    private const int UCSRA_CFG_MASK = UCSRA_U2X;
    private const int UCSRB_RXCIE = 0x80; // RX Complete Interrupt Enable
    private const int UCSRB_TXCIE = 0x40; // TX Complete Interrupt Enable
    private const int UCSRB_UDRIE = 0x20; // USART Data Register Empty Interrupt Enable
    private const int UCSRB_RXEN = 0x10; // Receiver Enable
    private const int UCSRB_TXEN = 0x8; // Transmitter Enable
    private const int UCSRB_UCSZ2 = 0x4; // Character Size 2
    private const int UCSRB_RXB8 = 0x2; // Receive Data Bit 8
    private const int UCSRB_TXB8 = 0x1; // Transmit Data Bit 8
    private const int UCSRB_CFG_MASK = UCSRB_UCSZ2 | UCSRB_RXEN | UCSRB_TXEN;
    private const int UCSRC_UMSEL1 = 0x80; // USART Mode Select 1
    private const int UCSRC_UMSEL0 = 0x40; // USART Mode Select 0
    private const int UCSRC_UPM1 = 0x20; // Parity Mode 1
    private const int UCSRC_UPM0 = 0x10; // Parity Mode 0
    private const int UCSRC_USBS = 0x8; // Stop Bit Select
    private const int UCSRC_UCSZ1 = 0x4; // Character Size 1
    private const int UCSRC_UCSZ0 = 0x2; // Character Size 0
    private const int UCSRC_UCPOL = 0x1; // Clock Polarity

    private readonly AvrCpu _cpu;
    private readonly double _freqHz;
    private readonly StringBuilder _lineBuffer = new();
    private bool _rxBusyValue;
    private int _rxByte;

    /// <summary>A USART on <paramref name="cpu"/>, with <paramref name="config"/>'s registers, clocked at <paramref name="freqHz"/>.</summary>
    public AvrUsart(AvrCpu cpu, AvrUsartConfig config, double freqHz)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(config);
        _cpu = cpu;
        Config = config;
        _freqHz = freqHz;
        RXC = new AvrInterruptConfig(Address: config.RxCompleteInterrupt, FlagRegister: config.UCSRA,
            FlagMask: UCSRA_RXC, EnableRegister: config.UCSRB, EnableMask: UCSRB_RXCIE, Constant: true);
        UDRE = new AvrInterruptConfig(Address: config.DataRegisterEmptyInterrupt, FlagRegister: config.UCSRA,
            FlagMask: UCSRA_UDRE, EnableRegister: config.UCSRB, EnableMask: UCSRB_UDRIE);
        TXC = new AvrInterruptConfig(Address: config.TxCompleteInterrupt, FlagRegister: config.UCSRA,
            FlagMask: UCSRA_TXC, EnableRegister: config.UCSRB, EnableMask: UCSRB_TXCIE);

        Reset();
        _cpu.WriteHooks[config.UCSRA] = (value, oldValue, _, _) =>
        {
            cpu.Data[config.UCSRA] = (byte)(value & (UCSRA_MPCM | UCSRA_U2X));
            cpu.ClearInterruptByFlag(TXC, value);
            if ((value & UCSRA_CFG_MASK) != (oldValue & UCSRA_CFG_MASK))
            {
                OnConfigurationChange?.Invoke();
            }

            return true;
        };
        _cpu.WriteHooks[config.UCSRB] = (value, oldValue, _, _) =>
        {
            cpu.UpdateInterruptEnable(RXC, value);
            cpu.UpdateInterruptEnable(UDRE, value);
            cpu.UpdateInterruptEnable(TXC, value);
            if ((value & UCSRB_RXEN) != 0 && (oldValue & UCSRB_RXEN) != 0)
            {
                cpu.ClearInterrupt(RXC);
            }

            if ((value & UCSRB_TXEN) != 0 && (oldValue & UCSRB_TXEN) == 0)
            {
                // Enabling the transmission - mark UDR as empty
                cpu.SetInterruptFlag(UDRE);
            }

            cpu.Data[config.UCSRB] = value;
            if ((value & UCSRB_CFG_MASK) != (oldValue & UCSRB_CFG_MASK))
            {
                OnConfigurationChange?.Invoke();
            }

            return true;
        };
        _cpu.WriteHooks[config.UCSRC] = (value, _, _, _) =>
        {
            cpu.Data[config.UCSRC] = value;
            OnConfigurationChange?.Invoke();
            return true;
        };
        _cpu.ReadHooks[config.UDR] = _ =>
        {
            var mask = RxMask(BitsPerChar);
            var result = _rxByte & mask;
            _rxByte = 0;
            _cpu.ClearInterrupt(RXC);
            return (byte)result;
        };
        _cpu.WriteHooks[config.UDR] = (value, _, _, _) =>
        {
            OnByteTransmit?.Invoke(value);

            if (OnLineTransmit is { } onLineTransmit)
            {
                var ch = (char)value;
                if (ch == '\n')
                {
                    onLineTransmit(_lineBuffer.ToString());
                    _lineBuffer.Clear();
                }
                else
                {
                    _lineBuffer.Append(ch);
                }
            }

            _cpu.AddClockEvent(() =>
            {
                cpu.SetInterruptFlag(UDRE);
                cpu.SetInterruptFlag(TXC);
            }, CyclesPerChar);
            _cpu.ClearInterrupt(TXC);
            _cpu.ClearInterrupt(UDRE);
            return false;
        };
        _cpu.WriteHooks[config.UBRRH] = (value, _, _, _) =>
        {
            _cpu.Data[config.UBRRH] = value;
            OnConfigurationChange?.Invoke();
            return true;
        };
        _cpu.WriteHooks[config.UBRRL] = (value, _, _, _) =>
        {
            _cpu.Data[config.UBRRL] = value;
            OnConfigurationChange?.Invoke();
            return true;
        };
    }

    /// <summary>Called with each byte the program writes to UDR, at the moment it writes it.</summary>
    public Action<byte>? OnByteTransmit { get; set; }

    /// <summary>Called with each line the program writes (the characters before a '\n', without it).</summary>
    public Action<string>? OnLineTransmit { get; set; }

    /// <summary>Called when a byte has been received (RXC set).</summary>
    public Action? OnRxComplete { get; set; }

    /// <summary>Called when the program writes UCSRC, UBRRH or UBRRL, or changes U2X, UCSZ2, RXEN or TXEN.</summary>
    public Action? OnConfigurationChange { get; set; }

    /// <summary>Whether a byte given to <see cref="WriteByte"/> is still on its way in.</summary>
    public bool RxBusy => _rxBusyValue;

    /// <summary>Whether the receiver is on (RXEN).</summary>
    public bool RxEnable => (_cpu.Data[Config.UCSRB] & UCSRB_RXEN) != 0;

    /// <summary>Whether the transmitter is on (TXEN).</summary>
    public bool TxEnable => (_cpu.Data[Config.UCSRB] & UCSRB_TXEN) != 0;

    /// <summary>The baud rate UBRR and U2X give at the base frequency, floored.</summary>
    public long BaudRate => (long)Math.Floor((double)_freqHz / (Multiplier * (1 + UBRR)));

    /// <summary>The data bits of a character (UCSZ): 5 to 9; the reserved values 4 to 6 count as 9.</summary>
    public int BitsPerChar
    {
        get
        {
            var ucsz = ((_cpu.Data[Config.UCSRC] & (UCSRC_UCSZ1 | UCSRC_UCSZ0)) >> 1) |
                (_cpu.Data[Config.UCSRB] & UCSRB_UCSZ2);
            return ucsz switch
            {
                0 => 5,
                1 => 6,
                2 => 7,
                3 => 8,
                _ => 9, // 4..6 are reserved
            };
        }
    }

    /// <summary>The stop bits (USBS): 1 or 2.</summary>
    public int StopBits => (_cpu.Data[Config.UCSRC] & UCSRC_USBS) != 0 ? 2 : 1;

    /// <summary>Whether a parity bit is sent (UPM1).</summary>
    public bool ParityEnabled => (_cpu.Data[Config.UCSRC] & UCSRC_UPM1) != 0;

    /// <summary>Whether the parity is odd (UPM0).</summary>
    public bool ParityOdd => (_cpu.Data[Config.UCSRC] & UCSRC_UPM0) != 0;

    /// <summary>The USART's vectors and registers (private in avr8js).</summary>
    internal AvrUsartConfig Config { get; }

    /// <summary>The receive complete interrupt (private in avr8js).</summary>
    internal AvrInterruptConfig RXC { get; }

    /// <summary>The data register empty interrupt (private in avr8js).</summary>
    internal AvrInterruptConfig UDRE { get; }

    /// <summary>The transmit complete interrupt (private in avr8js).</summary>
    internal AvrInterruptConfig TXC { get; }

    /// <summary>The clock cycles of one character: its start bit, data bits, parity bit and stop bits (private in avr8js).</summary>
    internal int CyclesPerChar
    {
        get
        {
            var symbolsPerChar = 1 + BitsPerChar + StopBits + (ParityEnabled ? 1 : 0);
            return (UBRR + 1) * Multiplier * symbolsPerChar;
        }
    }

    private int UBRR => (_cpu.Data[Config.UBRRH] << 8) | _cpu.Data[Config.UBRRL];

    private int Multiplier => (_cpu.Data[Config.UCSRA] & UCSRA_U2X) != 0 ? 8 : 16;

    /// <summary>Puts the registers and the receiver back as at start (UDR empty, 8 data bits).</summary>
    public void Reset()
    {
        _cpu.Data[Config.UCSRA] = UCSRA_UDRE;
        _cpu.Data[Config.UCSRB] = 0;
        _cpu.Data[Config.UCSRC] = UCSRC_UCSZ1 | UCSRC_UCSZ0; // default: 8 bits per byte
        _rxBusyValue = false;
        _rxByte = 0;
        _lineBuffer.Clear();
    }

    /// <summary>
    /// Receives <paramref name="value"/>: false when the receiver is busy or off; else true, the byte arriving one
    /// character's time later; or, when <paramref name="immediate"/>, null (avr8js's undefined) and the byte in at once.
    /// </summary>
    public bool? WriteByte(int value, bool immediate = false)
    {
        var cpu = _cpu;
        if (_rxBusyValue || !RxEnable)
        {
            return false;
        }

        if (immediate)
        {
            _rxByte = value;
            cpu.SetInterruptFlag(RXC);
            OnRxComplete?.Invoke();
            return null;
        }

        _rxBusyValue = true;
        cpu.AddClockEvent(() =>
        {
            _rxBusyValue = false;
            WriteByte(value, true);
        }, CyclesPerChar);
        return true;
    }

    // avr8js's rxMasks, by bits per character
    private static int RxMask(int bitsPerChar) => bitsPerChar switch
    {
        5 => 0x1f,
        6 => 0x3f,
        7 => 0x7f,
        8 => 0xff,
        9 => 0xff,
        _ => 0xff,
    };
}
