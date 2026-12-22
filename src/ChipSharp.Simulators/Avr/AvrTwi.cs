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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/twi.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVRTWI is AvrTwi, TWIConfig the
// record AvrTwiConfig, TWIEventHandler the interface IAvrTwiEventHandler and NoopTWIEventHandler AvrNoopTwiEventHandler
// (its methods virtual, so that a class can override them as a JavaScript subclass does); twiConfig is a static member
// of AvrTwi; the base frequency is a double (a JavaScript number); busy, private in avr8js, is internal, because
// ChipSharp's device-mode.mjs clears it as JavaScript can.

namespace ChipSharp.Simulators.Avr;

/// <summary>What the bus does for the TWI's steps (avr8js's TWIEventHandler); each step ends with its AvrTwi.Complete* call.</summary>
public interface IAvrTwiEventHandler
{
    /// <summary>A START (or a repeated START when <paramref name="repeated"/>); ends with <see cref="AvrTwi.CompleteStart"/>.</summary>
    void Start(bool repeated);

    /// <summary>A STOP; ends with <see cref="AvrTwi.CompleteStop"/>.</summary>
    void Stop();

    /// <summary>The address <paramref name="addr"/> (7 bits) sent, to write or read; ends with <see cref="AvrTwi.CompleteConnect"/>.</summary>
    void ConnectToSlave(byte addr, bool write);

    /// <summary>A byte sent; ends with <see cref="AvrTwi.CompleteWrite"/>.</summary>
    void WriteByte(byte value);

    /// <summary>A byte to read, then an ACK when <paramref name="ack"/>; ends with <see cref="AvrTwi.CompleteRead"/>.</summary>
    void ReadByte(bool ack);
}

/// <summary>A TWI's vector and registers (avr8js's TWIConfig).</summary>
/// <param name="TwiInterrupt">The TWI interrupt's vector.</param>
/// <param name="TWBR">The TWBR register.</param>
/// <param name="TWCR">The TWCR register.</param>
/// <param name="TWSR">The TWSR register.</param>
/// <param name="TWDR">The TWDR register.</param>
/// <param name="TWAR">The TWAR register.</param>
/// <param name="TWAMR">The TWAMR register.</param>
public sealed record AvrTwiConfig(int TwiInterrupt, int TWBR, int TWCR, int TWSR, int TWDR, int TWAR, int TWAMR);

/// <summary>A simple TWI Event Handler that sends a NACK for all events (avr8js's NoopTWIEventHandler).</summary>
public class AvrNoopTwiEventHandler : IAvrTwiEventHandler
{
    /// <summary>A handler for <paramref name="twi"/>.</summary>
    public AvrNoopTwiEventHandler(AvrTwi twi)
    {
        Twi = twi;
    }

    /// <summary>The TWI it answers.</summary>
    protected AvrTwi Twi { get; }

    /// <inheritdoc/>
    public virtual void Start(bool repeated) => Twi.CompleteStart();

    /// <inheritdoc/>
    public virtual void Stop() => Twi.CompleteStop();

    /// <inheritdoc/>
    public virtual void ConnectToSlave(byte addr, bool write) => Twi.CompleteConnect(false);

    /// <inheritdoc/>
    public virtual void WriteByte(byte value) => Twi.CompleteWrite(false);

    /// <inheritdoc/>
    public virtual void ReadByte(bool ack) => Twi.CompleteRead(0xff);
}

/// <summary>
/// The TWI (I2C) as the bus's master (avr8js's AVRTWI): a write of TWCR with TWINT starts the next step (a START, a
/// STOP, the address, a byte out or a byte in) on the next clock event; <see cref="EventHandler"/> does it on the bus and
/// calls the matching Complete* method, which sets the status and TWINT.
/// </summary>
public sealed class AvrTwi
{
    /// <summary>The TWI of the ATmega328P (avr8js's twiConfig).</summary>
    public static readonly AvrTwiConfig TwiConfig = new(
        TwiInterrupt: 0x30,
        TWBR: 0xb8,
        TWSR: 0xb9,
        TWAR: 0xba,
        TWDR: 0xbb,
        TWCR: 0xbc,
        TWAMR: 0xbd);

    // Register bits:
    private const int TWCR_TWINT = 0x80; // TWI Interrupt Flag
    private const int TWCR_TWEA = 0x40; // TWI Enable Acknowledge Bit
    private const int TWCR_TWSTA = 0x20; // TWI START Condition Bit
    private const int TWCR_TWSTO = 0x10; // TWI STOP Condition Bit
    private const int TWCR_TWWC = 0x8; //TWI Write Collision Flag
    private const int TWCR_TWEN = 0x4; //  TWI Enable Bit
    private const int TWCR_TWIE = 0x1; // TWI Interrupt Enable
    private const int TWSR_TWS_MASK = 0xf8; // TWI Status
    private const int TWSR_TWPS1 = 0x2; // TWI Prescaler Bits
    private const int TWSR_TWPS0 = 0x1; // TWI Prescaler Bits
    private const int TWSR_TWPS_MASK = TWSR_TWPS1 | TWSR_TWPS0; // TWI Prescaler mask
    private const int TWAR_TWA_MASK = 0xfe; //  TWI (Slave) Address Register
    private const int TWAR_TWGCE = 0x1; // TWI General Call Recognition Enable Bit

    private const int STATUS_BUS_ERROR = 0x0;
    private const int STATUS_TWI_IDLE = 0xf8;

    // Master states
    private const int STATUS_START = 0x08;
    private const int STATUS_REPEATED_START = 0x10;
    private const int STATUS_SLAW_ACK = 0x18;
    private const int STATUS_SLAW_NACK = 0x20;
    private const int STATUS_DATA_SENT_ACK = 0x28;
    private const int STATUS_DATA_SENT_NACK = 0x30;
    private const int STATUS_DATA_LOST_ARBITRATION = 0x38;
    private const int STATUS_SLAR_ACK = 0x40;
    private const int STATUS_SLAR_NACK = 0x48;
    private const int STATUS_DATA_RECEIVED_ACK = 0x50;
    private const int STATUS_DATA_RECEIVED_NACK = 0x58;

    // TODO (avr8js's): add slave states

    private readonly AvrCpu _cpu;
    private readonly AvrTwiConfig _config;
    private readonly double _freqHz;

    // Interrupts
    private readonly AvrInterruptConfig TWI;

    /// <summary>The TWI on <paramref name="cpu"/>, with <paramref name="config"/>'s registers, clocked at <paramref name="freqHz"/>.</summary>
    public AvrTwi(AvrCpu cpu, AvrTwiConfig config, double freqHz)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(config);
        _cpu = cpu;
        _config = config;
        _freqHz = freqHz;
        EventHandler = new AvrNoopTwiEventHandler(this);
        TWI = new AvrInterruptConfig(Address: config.TwiInterrupt, FlagRegister: config.TWCR, FlagMask: TWCR_TWINT,
            EnableRegister: config.TWCR, EnableMask: TWCR_TWIE);

        UpdateStatus(STATUS_TWI_IDLE);
        _cpu.WriteHooks[config.TWCR] = (value, _, _, _) =>
        {
            _cpu.Data[config.TWCR] = value;
            var clearInt = value & TWCR_TWINT;
            _cpu.ClearInterruptByFlag(TWI, value);
            _cpu.UpdateInterruptEnable(TWI, value);
            var status = Status;
            if (clearInt != 0 && (value & TWCR_TWEN) != 0 && !Busy)
            {
                var twdrValue = _cpu.Data[_config.TWDR];
                _cpu.AddClockEvent(() =>
                {
                    if ((value & TWCR_TWSTA) != 0)
                    {
                        Busy = true;
                        EventHandler.Start(status != STATUS_TWI_IDLE);
                    }
                    else if ((value & TWCR_TWSTO) != 0)
                    {
                        Busy = true;
                        EventHandler.Stop();
                    }
                    else if (status == STATUS_START || status == STATUS_REPEATED_START)
                    {
                        Busy = true;
                        EventHandler.ConnectToSlave((byte)(twdrValue >> 1), (twdrValue & 0x1) == 0);
                    }
                    else if (status == STATUS_SLAW_ACK || status == STATUS_DATA_SENT_ACK)
                    {
                        Busy = true;
                        EventHandler.WriteByte(twdrValue);
                    }
                    else if (status == STATUS_SLAR_ACK || status == STATUS_DATA_RECEIVED_ACK)
                    {
                        Busy = true;
                        var ack = (value & TWCR_TWEA) != 0;
                        EventHandler.ReadByte(ack);
                    }
                }, 0);
                return true;
            }

            return false;
        };
    }

    /// <summary>What the bus does for each step; by default an <see cref="AvrNoopTwiEventHandler"/>.</summary>
    public IAvrTwiEventHandler EventHandler { get; set; }

    /// <summary>The bit rate prescaler (TWPS): 1, 4, 16 or 64.</summary>
    public int Prescaler => (_cpu.Data[_config.TWSR] & TWSR_TWPS_MASK) switch
    {
        0 => 1,
        1 => 4,
        2 => 16,
        3 => 64,

        // We should never get here:
        _ => throw new InvalidOperationException("Invalid prescaler value!"),
    };

    /// <summary>The SCL frequency TWBR and the prescaler give at the base frequency, in hertz.</summary>
    public double SclFrequency => (double)_freqHz / (16 + 2 * _cpu.Data[_config.TWBR] * Prescaler);

    /// <summary>Whether a step is under way on the bus (private in avr8js).</summary>
    internal bool Busy { get; set; }

    private int Status => _cpu.Data[_config.TWSR] & TWSR_TWS_MASK;

    /// <summary>Ends a START: the status is START, or REPEATED START when the bus was not idle.</summary>
    public void CompleteStart()
    {
        Busy = false;
        UpdateStatus(Status == STATUS_TWI_IDLE ? STATUS_START : STATUS_REPEATED_START);
    }

    /// <summary>Ends a STOP: TWSTO cleared, the status idle.</summary>
    public void CompleteStop()
    {
        Busy = false;
        _cpu.Data[_config.TWCR] &= unchecked((byte)~TWCR_TWSTO);
        UpdateStatus(STATUS_TWI_IDLE);
    }

    /// <summary>Ends the address: answered (<paramref name="ack"/>) or not, for a read or a write as TWDR's bit 0 says.</summary>
    public void CompleteConnect(bool ack)
    {
        Busy = false;
        if ((_cpu.Data[_config.TWDR] & 0x1) != 0)
        {
            UpdateStatus(ack ? STATUS_SLAR_ACK : STATUS_SLAR_NACK);
        }
        else
        {
            UpdateStatus(ack ? STATUS_SLAW_ACK : STATUS_SLAW_NACK);
        }
    }

    /// <summary>Ends a byte sent: taken (<paramref name="ack"/>) or not.</summary>
    public void CompleteWrite(bool ack)
    {
        Busy = false;
        UpdateStatus(ack ? STATUS_DATA_SENT_ACK : STATUS_DATA_SENT_NACK);
    }

    /// <summary>Ends a byte read: <paramref name="value"/> in TWDR, the status by TWEA (ACK or NACK sent).</summary>
    public void CompleteRead(byte value)
    {
        Busy = false;
        var ack = (_cpu.Data[_config.TWCR] & TWCR_TWEA) != 0;
        _cpu.Data[_config.TWDR] = value;
        UpdateStatus(ack ? STATUS_DATA_RECEIVED_ACK : STATUS_DATA_RECEIVED_NACK);
    }

    private void UpdateStatus(int value)
    {
        var twsr = _config.TWSR;
        _cpu.Data[twsr] = (byte)((_cpu.Data[twsr] & ~TWSR_TWS_MASK) | value);
        _cpu.SetInterruptFlag(TWI);
    }
}
