// ChipSharp's own code, not avr8js's: the USART receiver's buffer as the chips have it, for chipsim's --boot runs
// (docs/contributing/chipsim-avr.md, phase 3). avr8js's AVRUSART (AvrUsart.cs) holds one received byte; the
// ATmega328P's and the ATmega32U4's USART hold two in a FIFO behind UDR, a third in the receive shift register, and set
// DOR when a fourth comes while all three are full (the datasheets' USART chapter, "Data Reception - The USART
// Receiver", its "Receiving Frames with 5 to 8 Data Bits" (a two-level FIFO behind UDR) and "Receiver Error Flags"
// (DOR): ATmega328P, Atmel-7810D; the ATmega32U4, Atmel-7766J, the same text for USART1). The FE flag is kept with each
// byte, as the chip keeps the error flags with the byte they belong to, and reads with UCSRnA while that byte is the
// next in UDR.

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The USART's receive buffer (ChipSharp's own, on in a --boot run only): UDR's read hook and the input from outside
/// (--send's queue, --break, the serial port on TCP) go through it instead of avr8js's one-byte receiver. A byte whose
/// stop bit has come (<see cref="Receive"/>) goes into the FIFO's two places, else into the shift register, else it is
/// lost and DOR is set with the byte the shift register holds. RXC stays set, and its interrupt pending, while a byte is
/// in the FIFO. Bytes sent from outside with <see cref="Send"/> take a character's time each on the wire, one after the
/// other, at the speed the USART is set to (the PC's side has no speed of its own); one that comes while the receiver is
/// off is lost, as on the chip (<see cref="LostWhileOff"/>).
/// </summary>
public sealed class AvrUsartFifo
{
    private const int RXC = 0x80;
    private const int FE = 0x10;
    private const int DOR = 0x08;
    private const int UPE = 0x04;
    private const int RXEN = 0x10;

    private readonly AvrCpu _cpu;
    private readonly AvrUsart _usart;
    private readonly string _name;
    private readonly Action<string> _print;
    private readonly Queue<Frame> _buffer = new(); // UDR's two places
    private readonly Queue<byte> _wire = new(); // bytes from outside, not yet on their way
    private Frame? _shift; // the receive shift register: the third place
    private bool _onWire;
    private int _generation;

    /// <summary>The buffer of <paramref name="usart"/> (named <paramref name="name"/> in the lines), on <paramref name="cpu"/>.</summary>
    public AvrUsartFifo(AvrCpu cpu, AvrUsart usart, string name, Action<string> print)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(usart);
        ArgumentNullException.ThrowIfNull(print);
        _cpu = cpu;
        _usart = usart;
        _name = name;
        _print = print;
        var config = usart.Config;

        // UDR: the FIFO's first byte, the next one (or the shift register's) moving up behind it
        cpu.ReadHooks[config.UDR] = _ => Read();

        // UCSRnA: RXC while the FIFO holds a byte, FE and DOR as the next byte's (avr8js's UCSRA write clears them in
        // the data space; these bits are read-only on the chip)
        cpu.ReadHooks[config.UCSRA] = _ =>
        {
            var flags = 0;
            if (_buffer.TryPeek(out var next))
            {
                flags = RXC | (next.FrameError ? FE : 0) | (next.Overrun ? DOR : 0);
            }

            return (byte)((cpu.Data[config.UCSRA] & ~(RXC | FE | DOR | UPE)) | flags);
        };

        // UCSRnB: the receiver turned off flushes the buffer ("Disabling the Receiver"); avr8js's own write clears RXC
        // whenever RXEN stays on, so it is set again while bytes wait
        var ucsrb = cpu.WriteHooks[config.UCSRB]!;
        cpu.WriteHooks[config.UCSRB] = (value, oldValue, address, mask) =>
        {
            var handled = ucsrb(value, oldValue, address, mask);
            if ((value & RXEN) == 0)
            {
                Flush();
            }
            else if (_buffer.Count > 0)
            {
                cpu.SetInterruptFlag(usart.RXC);
            }

            return handled;
        };
    }

    /// <summary>How many bytes were lost to an overrun.</summary>
    public int Overruns { get; private set; }

    /// <summary>How many bytes sent with <see cref="Send"/> came while the receiver was off, and were lost.</summary>
    public int LostWhileOff { get; private set; }

    /// <summary>
    /// A byte whose stop bit has just come in (<paramref name="frameError"/>: with no stop bit, a break): into the FIFO, the
    /// shift register, or lost (DOR). Nothing when the receiver is off, as the chip takes nothing then.
    /// </summary>
    public void Receive(byte value, bool frameError = false)
    {
        if (!_usart.RxEnable)
        {
            return;
        }

        var frame = new Frame(value, frameError, false);
        if (_buffer.Count < 2)
        {
            _buffer.Enqueue(frame);
            _cpu.SetInterruptFlag(_usart.RXC);
        }
        else if (_shift is null)
        {
            _shift = frame;
        }
        else
        {
            Overruns++;
            _shift = _shift with { Overrun = true };
            _print($"{_name} overrun: 0x{value:x2} lost, the receive buffer and the shift register full (DOR)");
        }
    }

    /// <summary>Bytes from outside onto the wire (the serial port on TCP), each received a character's time after the one before.</summary>
    public void Send(IEnumerable<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        foreach (var value in bytes)
        {
            _wire.Enqueue(value);
        }

        Feed();
    }

    /// <summary>Puts the next byte on the wire when none is on it.</summary>
    public void Feed()
    {
        if (_onWire || _wire.Count == 0)
        {
            return;
        }

        _onWire = true;
        var value = _wire.Dequeue();
        var generation = _generation;
        _cpu.AddClockEvent(() =>
        {
            if (generation != _generation)
            {
                return; // a reset came while it was on the wire: the chip never saw it
            }

            _onWire = false;
            if (!_usart.RxEnable)
            {
                LostWhileOff++;
            }

            Receive(value);
            Feed();
        }, _usart.CyclesPerChar);
    }

    /// <summary>A reset: the buffer, the shift register and the byte on the wire gone; bytes still to send stay the PC's.</summary>
    public void Reset()
    {
        Flush();
        _generation++;
        _onWire = false;
    }

    private void Flush()
    {
        _buffer.Clear();
        _shift = null;
        _cpu.ClearInterrupt(_usart.RXC);
    }

    private byte Read()
    {
        if (!_buffer.TryDequeue(out var head))
        {
            _cpu.ClearInterrupt(_usart.RXC);
            return 0; // nothing received: avr8js's UDR reads 0 once read
        }

        if (_shift is { } next)
        {
            _buffer.Enqueue(next);
            _shift = null;
        }

        if (_buffer.Count > 0)
        {
            _cpu.SetInterruptFlag(_usart.RXC);
        }
        else
        {
            _cpu.ClearInterrupt(_usart.RXC);
        }

        var mask = _usart.BitsPerChar switch
        {
            5 => 0x1f,
            6 => 0x3f,
            7 => 0x7f,
            _ => 0xff,
        };
        return (byte)(head.Value & mask);
    }

    private sealed record Frame(byte Value, bool FrameError, bool Overrun);
}
