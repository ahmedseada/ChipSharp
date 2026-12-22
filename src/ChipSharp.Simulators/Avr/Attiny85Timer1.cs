namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATtiny85's Timer/Counter1 as tools/avr-sim/attiny85.mjs models it (its class Timer1, ChipSharp's own code, from
/// the ATtiny25/45/85 datasheet, Atmel-2586Q, section 12): the clock divided by 2^(CS1 - 1); the count up to 255 (normal
/// mode, TOV1 there) or to OCR1C (CTC1, or PWM mode: TOV1 there), then back to 0; in PWM mode (PWM1A, PWM1B) OC1A on PB1
/// and OC1B on PB4 set at 0 and cleared at the compare (COM1x 01 and 10; 11 the other way round), OCR1A and OCR1B taken
/// from their buffers at the wrap to 0; compare A (vector 3), compare B (9) and the overflow (4). Not the PLL's clock
/// (PCKE), the dead time or the complementary outputs on PB0 and PB3. avr8js's ATtiny timer (AvrTimerAttiny.cs) counts
/// up and down in PWM mode and is not used.
/// </summary>
internal sealed class Attiny85Timer1
{
    // the registers, as data addresses (the I/O address + 0x20; DS 22, Register Summary)
    private const int Tifr = 0x58;
    private const int Timsk = 0x59;
    private const int Tccr1 = 0x50;
    private const int Tcnt1 = 0x4f;
    private const int Ocr1a = 0x4e;
    private const int Ocr1c = 0x4d;
    private const int Gtccr = 0x4c;
    private const int Ocr1b = 0x4b;

    private readonly AvrCpu _cpu;
    private readonly AvrIoPort _port;
    private readonly Action<int, bool, long> _onEdge; // (pin, high, cycle): a compare output's level changed
    private readonly Action _fire;
    private long _tcnt; // the count at cycle _last
    private long _last;
    private long _divider;
    private long _ocrA;
    private long _ocrB;
    private long _bufferA;
    private long _bufferB;
    private long _ocrC;
    private bool _pending; // whether _fire is among the clock events: the next count that matters
    private bool _levelA; // OC1A's level (PB1)
    private bool _levelB; // OC1B's level (PB4)

    /// <summary>The timer on <paramref name="cpu"/>, driving its outputs on <paramref name="port"/> (port B).</summary>
    public Attiny85Timer1(AvrCpu cpu, AvrIoPort port, Action<int, bool, long> onEdge)
    {
        _cpu = cpu;
        _port = port;
        _onEdge = onEdge;
        Ovf = new AvrInterruptConfig(Address: 4, EnableRegister: Timsk, EnableMask: 0x04, FlagRegister: Tifr, FlagMask: 0x04);
        CompA = new AvrInterruptConfig(Address: 3, EnableRegister: Timsk, EnableMask: 0x40, FlagRegister: Tifr, FlagMask: 0x40);
        CompB = new AvrInterruptConfig(Address: 9, EnableRegister: Timsk, EnableMask: 0x20, FlagRegister: Tifr, FlagMask: 0x20);
        Interrupts = [Ovf, CompA, CompB];
        _fire = () =>
        {
            _pending = false;
            Step();
        };

        cpu.ReadHooks[Tcnt1] = _ =>
        {
            var count = Count();
            cpu.Data[Tcnt1] = (byte)count;
            return (byte)count;
        };
        cpu.WriteHooks[Tcnt1] = (value, _, _, _) =>
        {
            _tcnt = value;
            _last = _cpu.Cycles;
            Schedule();
            return true;
        };
        cpu.WriteHooks[Ocr1a] = (value, _, _, _) =>
        {
            cpu.Data[Ocr1a] = value;
            _bufferA = value;
            if (!Pwm)
            {
                _ocrA = value;
            }

            Resync();
            return true;
        };
        cpu.WriteHooks[Ocr1b] = (value, _, _, _) =>
        {
            cpu.Data[Ocr1b] = value;
            _bufferB = value;
            if (!Pwm)
            {
                _ocrB = value;
            }

            Resync();
            return true;
        };
        cpu.WriteHooks[Ocr1c] = (value, _, _, _) =>
        {
            cpu.Data[Ocr1c] = value;
            _ocrC = value;
            Resync();
            return true;
        };
        cpu.WriteHooks[Tccr1] = (value, _, _, _) =>
        {
            _tcnt = Count();
            _last = _cpu.Cycles;
            cpu.Data[Tccr1] = value;
            var cs = value & 0x0f;
            _divider = cs == 0 ? 0 : 1L << (cs - 1);
            Outputs();
            Schedule();
            return true;
        };
        cpu.WriteHooks[Gtccr] = (value, _, _, _) =>
        {
            if ((value & 0x02) != 0)
            {
                _tcnt = Count(); // PSR1: the prescaler starts again
                _last = _cpu.Cycles;
            }

            cpu.Data[Gtccr] = (byte)(value & ~0x0e); // FOC1B, FOC1A and PSR1 read as 0
            Outputs();
            Schedule();
            return true;
        };
    }

    /// <summary>The overflow's interrupt (TOV1 in TIFR, TOIE1 in TIMSK; vector 4).</summary>
    public AvrInterruptConfig Ovf { get; }

    /// <summary>Compare A's interrupt (OCF1A, OCIE1A; vector 3).</summary>
    public AvrInterruptConfig CompA { get; }

    /// <summary>Compare B's interrupt (OCF1B, OCIE1B; vector 9).</summary>
    public AvrInterruptConfig CompB { get; }

    /// <summary>The three, in attiny85.mjs's order: the overflow, compare A, compare B.</summary>
    public IReadOnlyList<AvrInterruptConfig> Interrupts { get; }

    /// <summary>Whether either PWM mode is on (PWM1A in TCCR1, PWM1B in GTCCR).</summary>
    public bool Pwm => (_cpu.Data[Tccr1] & 0x40) != 0 || (_cpu.Data[Gtccr] & 0x40) != 0;

    private long Top => Pwm || (_cpu.Data[Tccr1] & 0x80) != 0 ? _ocrC : 0xff;

    /// <summary>The compare output mode of a pin's output (1: COM1A in TCCR1; 4: COM1B in GTCCR).</summary>
    public int Com(int pin) => ((pin == 1 ? _cpu.Data[Tccr1] : _cpu.Data[Gtccr]) >> 4) & 0x03;

    // Whether the pin's PWM mode is on: PWM1A (TCCR1) for PB1, PWM1B (GTCCR) for PB4.
    private bool PwmOf(int pin) => ((pin == 1 ? _cpu.Data[Tccr1] : _cpu.Data[Gtccr]) & 0x40) != 0;

    // The count now, between the counts that matter (which Step handles at their times). The cycles since _last are
    // divided as JavaScript divides (a fraction, floored), so that a _last ahead of the cycles counts back as it does there.
    private long Count()
    {
        if (_divider == 0)
        {
            return _tcnt;
        }

        var counts = (long)Math.Floor((double)(_cpu.Cycles - _last) / _divider);
        return Math.Min(_tcnt + counts, Top);
    }

    private void Resync()
    {
        _tcnt = Count();
        _last = _cpu.Cycles - (_cpu.Cycles - _last) % (_divider != 0 ? _divider : 1);
        Schedule();
    }

    // The compare outputs connected (COM1x not 0, in PWM mode) or let go: the pins then follow PORTB.
    private void Outputs()
    {
        foreach (var pin in (ReadOnlySpan<int>)[1, 4])
        {
            var on = Pwm && Com(pin) != 0 && PwmOf(pin);
            _port.TimerOverridePin(pin, on ? AvrPinOverrideMode.Enable : AvrPinOverrideMode.None);
            if (on)
            {
                Drive(pin, pin == 1 ? _levelA : _levelB, _cpu.Cycles);
            }
        }
    }

    // The pin's compare output to high or low, at cycle `at` (the count's own: a clock event runs after the instruction
    // it falls in).
    private void Drive(int pin, bool high, long at)
    {
        if (pin == 1)
        {
            _levelA = high;
        }
        else
        {
            _levelB = high;
        }

        _port.TimerOverridePin(pin, high ? AvrPinOverrideMode.Set : AvrPinOverrideMode.Clear);
        _onEdge(pin, high, at);
    }

    // The next count that matters (a compare's, the wrap to 0) as a clock event.
    private void Schedule()
    {
        if (_pending)
        {
            _cpu.ClearClockEvent(_fire);
            _pending = false;
        }

        if (_divider == 0)
        {
            return;
        }

        var top = Top;
        var distance = top + 1 - _tcnt; // to 0
        foreach (var value in (ReadOnlySpan<long>)[_ocrA, _ocrB])
        {
            if (value > _tcnt && value <= top)
            {
                distance = Math.Min(distance, value - _tcnt);
            }
        }

        _cpu.AddClockEvent(_fire, Math.Max(1, _last + distance * _divider - _cpu.Cycles));
        _pending = true;
    }

    // The count reaches a value that matters: the wrap to 0 (TOV1; in PWM mode the buffers taken and the outputs set),
    // and the compares' matches (OCF1x; in PWM mode the outputs cleared).
    private void Step()
    {
        var top = Top;
        var counts = Math.Max(1, (long)Math.Floor((double)(_cpu.Cycles - _last) / _divider));
        var before = _tcnt;
        _last += counts * _divider;
        _tcnt = before + counts > top ? 0 : before + counts;
        var pwm = Pwm;
        if (_tcnt == 0)
        {
            if (pwm || top == 0xff)
            {
                _cpu.SetInterruptFlag(Ovf);
            }

            if (pwm)
            {
                _ocrA = _bufferA;
                _ocrB = _bufferB;
                foreach (var pin in (ReadOnlySpan<int>)[1, 4])
                {
                    var com = Com(pin);
                    if (com != 0 && PwmOf(pin))
                    {
                        Drive(pin, com != 3, _last);
                    }
                }
            }
        }

        // the compare values as they are now, both taken before either output changes (attiny85.mjs builds its array first)
        var ocrA = _ocrA;
        var ocrB = _ocrB;
        foreach (var (pin, ocr, irq) in (ReadOnlySpan<(int, long, AvrInterruptConfig)>)[(1, ocrA, CompA), (4, ocrB, CompB)])
        {
            if (_tcnt == ocr && ocr <= top)
            {
                _cpu.SetInterruptFlag(irq);
                var com = Com(pin);
                if (pwm && com != 0 && PwmOf(pin))
                {
                    Drive(pin, com == 3, _last);
                }
            }
        }

        Schedule();
    }
}
