using System.Globalization;

namespace ChipSharp.Simulators.Pdk14;

/// <summary>
/// A Padauk PDK14 chip (its 16-pin package), as its model says (<see cref="Pdk14ChipModel"/>; the PFS154 is
/// <see cref="Pdk14Models.Pfs154"/>): the PDK14 core (<see cref="Pdk14Cpu"/>) with the chip's program memory (at most 2K
/// words) and RAM; ports A (PA0, PA3-PA7; PA5 open-drain on most chips) and B (PB0-PB7) with their pull-ups; Timer16,
/// Timer2 and, on a chip with it, Timer3, with their interrupts and outputs; the interrupts of PA0 and PB0; the clock and
/// the watchdog. The I/O registers are at the model's addresses, which are the chip's target file's.
/// <para>
/// The image is SDCC's Intel HEX (sdcc -mpdk14): byte address 2w holds the low byte of the word at word address w, 2w + 1
/// its high byte (6 bits). What it does not fill reads 0x3FFF, as blank program memory, and running into it stops the
/// run as a failure, but the factory's trim values of a chip that has them: on the PFS154 words 0x7ED (IHRCR) and 0x7EE
/// (BGTR) are <c>ret k</c> instructions (of <see cref="Pdk14ChipModel.FactoryTrim"/>), which a program calls to read
/// them. The core's PC has 11 bits on every chip: on a chip with less program memory the words past it are blank. The
/// CPU starts at word 0 with interrupts off.
/// </para>
/// <para>
/// Clocks: the IHRC is exactly 16 MHz (IHRCR, its calibration, changes nothing) and the ILRC 16 MHz / the model's
/// <see cref="Pdk14ChipModel.TicksPerIlrc"/> (291 on the PFS154: 54.98 kHz; the datasheet's is about 55 kHz). The system
/// clock is what CLKMD selects (IHRC/1 to /64, ILRC/1 to /16), the ILRC after reset (CLKMD 0xF6), and an instruction
/// takes 1 or 2 of its cycles (<see cref="Pdk14Cpu"/>). The external oscillator is not there: selecting it stops the
/// run as a failure. The oscillators' enable bits are not modeled (only the ILRC's, for the watchdog).
/// </para>
/// <para>
/// Timer16 counts the clock T16M selects (system clock, IHRC, ILRC, or falling edges of PA0 or PA4), divided by 1, 4, 16
/// or 64, and requests its interrupt (INTRQ bit 2) when bit 8-15 (T16M bits 0-2) of the count rises, or falls (INTEGS
/// bit 4). Timer2 and Timer3 (TM2C/TM3C, TM2S/TM3S, TM2CT/TM3CT, TM2B/TM3B) count their clock (system clock, IHRC,
/// ILRC, or edges of PA0, PB0 or PA4), divided by the prescaler (1, 4, 16, 64) and the scaler (1-32): in period mode
/// from 0 to the bound, where they start again at 0 and toggle their output; in PWM mode from 0 to 255 (or 63), their
/// output high while below the bound. Each requests its interrupt (INTRQ bits 6, 7) when it reaches the bound. Their
/// output (TM2: PB2, PA3, PB4; TM3: PB5, PB6, PB7) drives the pin, measured as PWM. PA0 and PB0 request theirs (INTRQ
/// bits 0, 1) on the edges INTEGS selects. A request is taken when its INTEN bit and the global enable are on.
/// </para>
/// <para>
/// The watchdog (CLKMD bit 1, on after reset) times out after 8K, 16K, 64K or 256K ILRC clocks (MISC bits 0-1) without a
/// wdreset: the chip resets, and the run stops there as a failure. So does the instruction reset, which a runtime runs on
/// a fatal error (the PDK14 has no breakpoint). stopsys stops the clocks until a pin changes, stopexe the CPU until an
/// interrupt request (whose INTEN bit is on) or a pin change; when nothing is left that could wake it (no input to come,
/// no timer whose interrupt is enabled or that drives a pin), the program has finished. PADIER and PBDIER are kept but
/// change nothing: every pin reads its level, and every input that changes from outside wakes the chip (a pin a timer
/// drives does not). The comparator, PWMG, RFC, ADC and LCD driver are registers only. ROP, the code options of the
/// chips that have it, is modeled at 0 only (PA0's and PB0's interrupts, TM2 and TM3 on the IHRC's 16 MHz): a write of
/// anything else stops the run as a failure, so a program that changes them cannot pass unseen.
/// </para>
/// </summary>
public sealed class Pdk14Chip : SimulatedChip, IPdk14Io
{
    /// <summary>The words of program memory the core addresses: an 11-bit PC, on every PDK14 chip.</summary>
    public const int AddressedWords = 2048;

    /// <summary>What an I/O address is to the simulator, beyond the byte it keeps.</summary>
    private enum Io : byte
    {
        Kept, Clkmd, T16m, Pa, Pac, Paph, Pb, Pbc, Pbph, Tm2c, Tm2s, Tm2b, Tm2ct, Tm3c, Tm3s, Tm3b, Tm3ct, Rop,
    }

    private readonly Pdk14Cpu _cpu;
    private readonly bool[] _loaded;
    private readonly byte[] _io = new byte[64];
    private readonly Io[] _kinds = new Io[64];
    private readonly GpioPort _pa;
    private readonly GpioPort _pb;
    private readonly Timer8 _tm2;
    private readonly Timer8? _tm3;
    private readonly int _imageBytes;
    private readonly int _clkmd, _inten, _intrq, _t16m, _misc, _integs, _tm2c, _tm2s, _tm2b, _tm3c, _tm3s, _tm3b;
    private readonly byte _pa0Request, _pb0Request, _t16Request;
    private long _ticksPerCycle;
    private ushort _t16;
    private long _t16Ticks;
    private int _t16Edges;
    private long _watchdogTicks;

    /// <summary>
    /// The chip <paramref name="model"/> says, with <paramref name="image"/> in its program memory (see
    /// <see cref="Load"/>), just after reset.
    /// </summary>
    public Pdk14Chip(Pdk14ChipModel model, IntelHexImage image)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(image);
        if (model.RomWords is <= 0 or > AddressedWords)
        {
            throw new ArgumentException($"A PDK14 chip has at most {AddressedWords} words of program memory.", nameof(model));
        }

        Model = model;
        // the core's 2K words: the chip's from the image, the rest blank and never loaded
        var rom = new ushort[AddressedWords];
        Array.Fill(rom, (ushort)0x3FFF);
        _loaded = new bool[AddressedWords];
        for (var word = 0; word < model.RomWords && 2 * word + 1 < image.Bytes.Length; word++)
        {
            rom[word] = (ushort)((image.Bytes[2 * word] | (image.Bytes[2 * word + 1] << 8)) & 0x3FFF);
            _loaded[word] = image.Loaded[2 * word] || image.Loaded[2 * word + 1];
        }

        foreach (var word in new[] { model.IhrcTrimWord, model.BandgapTrimWord }.OfType<int>())
        {
            if (!_loaded[word])
            {
                rom[word] = (ushort)(0x0200 | model.FactoryTrim); // ret #k
                _loaded[word] = true;
            }
        }

        _imageBytes = image.Count;
        _clkmd = model.Register("clkmd");
        _inten = model.Register("inten");
        _intrq = model.Register("intrq");
        _t16m = model.Register("t16m");
        _misc = model.Register("misc");
        _integs = model.Register("integs");
        _tm2c = model.Register("tm2c");
        _tm2s = model.Register("tm2s");
        _tm2b = model.Register("tm2b");
        _pa0Request = model.Request("pa0");
        _pb0Request = model.Request("pb0");
        _t16Request = model.Request("t16");
        Kind("clkmd", Io.Clkmd);
        Kind("t16m", Io.T16m);
        Kind("pa", Io.Pa);
        Kind("pac", Io.Pac);
        Kind("paph", Io.Paph);
        Kind("pb", Io.Pb);
        Kind("pbc", Io.Pbc);
        Kind("pbph", Io.Pbph);
        Kind("tm2c", Io.Tm2c);
        Kind("tm2s", Io.Tm2s);
        Kind("tm2b", Io.Tm2b);
        Kind("tm2ct", Io.Tm2ct);
        _cpu = new Pdk14Cpu(rom, new byte[model.RamBytes], this);
        _pa = new GpioPort(this, 'A', model.PortAPins) { PushPull = model.PortAPushPull };
        _pb = new GpioPort(this, 'B', model.PortBPins) { PushPull = model.PortBPushPull };
        _pa.LevelChanged = (bit, high) => PinChanged(_pa, bit, high);
        _pb.LevelChanged = (bit, high) => PinChanged(_pb, bit, high);
        Ports = [_pa, _pb];
        _tm2 = new Timer8(this, model.Request("tm2"), [null, (_pb, 2), (_pa, 3), (_pb, 4)]);
        if (model.HasTm3)
        {
            _tm3c = model.Register("tm3c");
            _tm3s = model.Register("tm3s");
            _tm3b = model.Register("tm3b");
            Kind("tm3c", Io.Tm3c);
            Kind("tm3s", Io.Tm3s);
            Kind("tm3b", Io.Tm3b);
            Kind("tm3ct", Io.Tm3ct);
            _tm3 = new Timer8(this, model.Request("tm3"), [null, (_pb, 5), (_pb, 6), (_pb, 7)]);
        }

        if (model.Rop is not null)
        {
            Kind("rop", Io.Rop);
        }

        _io[_clkmd] = model.ClkmdAtReset;
        _io[model.Register("padier")] = 0xFF;
        _io[model.Register("pbdier")] = 0xFF;
        UpdateClock();

        void Kind(string name, Io kind) => _kinds[model.Register(name)] = kind;
    }

    /// <summary>Loads an Intel HEX file (as <c>sdcc -mpdk14</c> writes it) into a new chip of <paramref name="model"/>.</summary>
    public static Pdk14Chip Load(Pdk14ChipModel model, string path)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new(model, IntelHexImage.Load(path, 0, model.RomWords * 2, 0xFF, string.Create(CultureInfo.InvariantCulture,
            $"the {model.Name}'s {model.RomWords} words of program memory (byte addresses)")));
    }

    /// <summary>The chip's model: its memories, registers and interrupt bits.</summary>
    public Pdk14ChipModel Model { get; }

    public override string Name => Model.Name;

    public override IReadOnlyList<GpioPort> Ports { get; }

    public override int ImageBytes => _imageBytes;

    /// <summary>The PC as a byte address, as SDCC's listings and .map give code addresses.</summary>
    public override int ProgramCounter => _cpu.Pc * 2;

    /// <summary>The CPU: its registers and RAM.</summary>
    public Pdk14Cpu Cpu => _cpu;

    public override byte[] Ram => _cpu.Ram;

    /// <summary>The system clock's frequency, in hertz.</summary>
    public double SystemClockHertz => (double)TicksPerSecond / _ticksPerCycle;

    ushort IPdk14Io.Timer16
    {
        get => _t16;
        set => _t16 = value;
    }

    byte IPdk14Io.Read(int address) => _kinds[address] switch
    {
        Io.Pa => _pa.Levels,
        Io.Pac => _pa.Direction,
        Io.Paph => _pa.PullUp,
        Io.Pb => _pb.Levels,
        Io.Pbc => _pb.Direction,
        Io.Pbph => _pb.PullUp,
        Io.Tm2ct => _tm2.Counter,
        Io.Tm3ct => _tm3!.Counter,
        _ => _io[address],
    };

    void IPdk14Io.Write(int address, byte value)
    {
        _io[address] = value;
        switch (_kinds[address])
        {
            case Io.Clkmd:
                UpdateClock();
                break;
            case Io.Pa:
                _pa.Output = value;
                _pa.Update();
                break;
            case Io.Pac:
                _pa.Direction = value;
                _pa.Update();
                break;
            case Io.Paph:
                _pa.PullUp = value;
                _pa.Update();
                break;
            case Io.Pb:
                _pb.Output = value;
                _pb.Update();
                break;
            case Io.Pbc:
                _pb.Direction = value;
                _pb.Update();
                break;
            case Io.Pbph:
                _pb.PullUp = (byte)(value & Model.PortBPullHigh);
                _pb.Update();
                break;
            case Io.T16m:
                _t16Ticks = 0;
                _t16Edges = 0;
                break;
            case Io.Tm2c or Io.Tm2s or Io.Tm2b:
                _tm2.Configure(_io[_tm2c], _io[_tm2s], _io[_tm2b]);
                break;
            case Io.Tm2ct:
                _tm2.Counter = value;
                break;
            case Io.Tm3c or Io.Tm3s or Io.Tm3b:
                _tm3!.Configure(_io[_tm3c], _io[_tm3s], _io[_tm3b]);
                break;
            case Io.Tm3ct:
                _tm3!.Counter = value;
                break;
            case Io.Rop when value != 0:
                throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                    $"the program wrote 0x{value:x2} to ROP (I/O 0x{address:x2}), the {Model.Name}'s code options: the " +
                    $"simulator has them at 0 only (PA0's and PB0's interrupts, TM2 and TM3 on the IHRC's 16 MHz)"));
        }
    }

    void IPdk14Io.ResetWatchdog() => _watchdogTicks = 0;

    protected override void Step(long limit)
    {
        switch (_cpu.Sleep)
        {
            case Pdk14Sleep.StopSys:
                // the clocks have stopped: only a pin that changes (an input to come) wakes the chip
                if (!InputsAhead)
                {
                    Finish("the program has finished: stopsys stopped the clocks, and no input is left to wake the chip");
                    return;
                }

                Ticks = Math.Max(Ticks, limit);
                return;
            case Pdk14Sleep.StopExe:
                var next = TicksToNextEvent();
                if (next == long.MaxValue && !InputsAhead)
                {
                    Finish("the program has finished: stopexe stopped the CPU, and nothing is left to wake it " +
                        "(no input to come, no timer whose interrupt is enabled)");
                    return;
                }

                var ticks = Math.Clamp(Math.Min(next, limit - Ticks), 1, long.MaxValue);
                Ticks += ticks;
                Advance(ticks);
                if ((_io[_inten] & _io[_intrq]) != 0)
                {
                    _cpu.Sleep = Pdk14Sleep.None;
                }

                TakeInterrupt();
                return;
        }

        if (!_loaded[_cpu.Pc])
        {
            throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                $"the program ran into program memory the image does not fill, at pc 0x{_cpu.Pc * 2:x4} (word 0x{_cpu.Pc:x3})"));
        }

        RunHook(_cpu.Pc * 2);
        var at = _cpu.Pc;
        var cycles = _cpu.Step();
        if (_cpu.ResetRequested)
        {
            Fail(string.Create(CultureInfo.InvariantCulture,
                $"the program reset the chip (reset) at pc 0x{at * 2:x4}, as a runtime does on a fatal error"));
            return;
        }

        var elapsed = cycles * _ticksPerCycle;
        Ticks += elapsed;
        Advance(elapsed);
        TakeInterrupt();
    }

    private void TakeInterrupt()
    {
        if (_cpu.InterruptsEnabled && (_io[_inten] & _io[_intrq]) != 0)
        {
            var elapsed = _cpu.Interrupt() * _ticksPerCycle;
            Ticks += elapsed;
            Advance(elapsed);
        }
    }

    /// <summary>Lets <paramref name="ticks"/> pass for the timers and the watchdog.</summary>
    private void Advance(long ticks)
    {
        var t16Clock = T16Clock();
        if (t16Clock > 0)
        {
            _t16Ticks += ticks;
            if (_t16Ticks >= t16Clock)
            {
                var counts = _t16Ticks / t16Clock;
                _t16Ticks -= counts * t16Clock;
                CountT16((int)Math.Min(counts, 0x10000));
            }
        }

        _tm2.Advance(ticks);
        _tm3?.Advance(ticks);
        if ((_io[_clkmd] & 0x06) == 0x06) // the watchdog on, with the ILRC
        {
            _watchdogTicks += ticks;
            if (_watchdogTicks >= WatchdogTimeout)
            {
                Fail(string.Create(CultureInfo.InvariantCulture,
                    $"the watchdog reset the chip: the program ran no wdreset for {WatchdogTimeout / Model.TicksPerIlrc} " +
                    $"ILRC clocks (CLKMD bit 1 turns the watchdog off; it is on after reset)"));
            }
        }
    }

    /// <summary>The watchdog's time-out, in ticks: 8K, 16K, 64K or 256K ILRC clocks.</summary>
    private long WatchdogTimeout =>
        ((_io[_misc] & 3) switch { 0 => 8192L, 1 => 16384L, 2 => 65536L, _ => 262144L }) * Model.TicksPerIlrc;

    /// <summary>Ticks of a Timer16 count (its clock, divided), or 0 when it counts pin edges or nothing.</summary>
    private long T16Clock()
    {
        var mode = _io[_t16m];
        long source = (mode >> 5) switch
        {
            1 => _ticksPerCycle,
            4 => 1,
            6 => Model.TicksPerIlrc,
            _ => 0, // off, the external oscillator, or pin edges
        };
        return source * T16Divider(mode);
    }

    private static int T16Divider(byte mode) => 1 << (2 * ((mode >> 3) & 3));

    /// <summary>Timer16 counts <paramref name="counts"/> times; its interrupt is requested when the bit T16M selects rises (or falls).</summary>
    private void CountT16(int counts)
    {
        var bit = 8 + (_io[_t16m] & 7);
        var period = 1 << (bit + 1);
        var before = _t16;
        var after = before + counts;
        // the selected edges between: the counts where bit goes 0 -> 1 (or 1 -> 0) on the way from before to after
        var target = (_io[_integs] & 0x10) == 0 ? 1 << bit : 0;
        var edges = Floor(after - target, period) - Floor(before - target, period);
        _t16 = (ushort)after;
        if (edges > 0)
        {
            _io[_intrq] |= _t16Request;
        }

        static long Floor(long value, int period) => value >= 0 ? value / period : -((-value + period - 1) / period);
    }

    /// <summary>
    /// The ticks until a timer can next request an interrupt or change its pin (or the watchdog time out): what a CPU in
    /// stopexe must not skip; long.MaxValue when nothing will.
    /// </summary>
    private long TicksToNextEvent()
    {
        var next = long.MaxValue;
        var t16Clock = T16Clock();
        if (t16Clock > 0 && (_io[_inten] & _t16Request) != 0)
        {
            var bit = 8 + (_io[_t16m] & 7);
            var period = 1 << (bit + 1);
            var target = (_io[_integs] & 0x10) == 0 ? 1 << bit : 0;
            var counts = (target - (_t16 % period) + period) % period;
            counts = counts == 0 ? period : counts;
            next = Math.Min(next, counts * t16Clock - _t16Ticks);
        }

        next = Math.Min(next, _tm2.TicksToEvent((_io[_inten] & _tm2.Request) != 0));
        if (_tm3 is not null)
        {
            next = Math.Min(next, _tm3.TicksToEvent((_io[_inten] & _tm3.Request) != 0));
        }

        if ((_io[_clkmd] & 0x06) == 0x06)
        {
            next = Math.Min(next, WatchdogTimeout - _watchdogTicks);
        }

        return next;
    }

    private void UpdateClock()
    {
        var clkmd = _io[_clkmd];
        var select = clkmd >> 5;
        var ilrc = Model.TicksPerIlrc;
        long ticks = (clkmd & 0x08) == 0
            ? select switch { 0 => 4, 1 => 2, 2 => 1, 6 => 4 * ilrc, 7 => ilrc, _ => 0 }
            : select switch { 0 => 16, 1 => 8, 2 => 16 * ilrc, 3 => 32, 4 => 64, 6 => 2 * ilrc, _ => 0 };
        if (ticks == 0)
        {
            throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                $"the program set CLKMD to 0x{clkmd:x2}: a system clock the simulator does not have (the external " +
                $"oscillator, or a reserved setting)"));
        }

        _ticksPerCycle = ticks;
    }

    /// <summary>A pin's level changed: PA0's and PB0's interrupts, the timers' pin clocks, waking up.</summary>
    private void PinChanged(GpioPort port, int bit, bool high)
    {
        if (bit == 0)
        {
            var edges = port == _pa ? _io[_integs] & 3 : (_io[_integs] >> 2) & 3;
            if (edges == 0 || (edges == 1 && high) || (edges == 2 && !high))
            {
                _io[_intrq] |= port == _pa ? _pa0Request : _pb0Request;
            }
        }

        // Timer16 counts falling edges of PA0 (source 7) or PA4 (source 3)
        var source = _io[_t16m] >> 5;
        if (!high && port == _pa && ((source == 7 && bit == 0) || (source == 3 && bit == 4)) &&
            ++_t16Edges >= T16Divider(_io[_t16m]))
        {
            _t16Edges = 0;
            CountT16(1);
        }

        _tm2.PinEdge(port == _pa, bit, high);
        _tm3?.PinEdge(port == _pa, bit, high);
        var mask = 1 << bit;
        if ((port.Direction & mask) == 0 && (port.OutsideDriven & mask) != 0 && (port.PeripheralDriven & mask) == 0)
        {
            _cpu.Sleep = Pdk14Sleep.None; // an input changed from outside: that wakes the chip from stopsys and stopexe
        }
    }

    /// <summary>Timer2 or Timer3: an 8-bit counter with a period mode and a PWM mode, its interrupt, its output pin.</summary>
    private sealed class Timer8(Pdk14Chip chip, byte request, (GpioPort Port, int Bit)?[] outputs)
    {
        private byte _control;
        private byte _scale;
        private byte _bound;
        private long _ticks;
        private int _edges;
        private bool _toggle;
        private bool? _level;
        private (GpioPort Port, int Bit)? _output;

        public byte Counter { get; set; }

        /// <summary>Its request's mask in INTRQ and INTEN.</summary>
        public byte Request => request;

        private bool PwmMode => (_control & 0x02) != 0;

        private int Top => (_scale & 0x80) != 0 ? 63 : 255;

        private int Divider => (1 << (2 * ((_scale >> 5) & 3))) * ((_scale & 0x1F) + 1);

        /// <summary>Ticks of a count, or 0 when the timer counts pin edges or nothing.</summary>
        private long CountTicks => (_control >> 4) switch
        {
            1 => chip._ticksPerCycle * Divider,
            2 => Divider,
            4 => (long)chip.Model.TicksPerIlrc * Divider,
            _ => 0,
        };

        public void Configure(byte control, byte scale, byte bound)
        {
            _control = control;
            _scale = scale;
            _bound = bound;
            var output = outputs[(control >> 2) & 3];
            if (output != _output && _output is var (oldPort, oldBit))
            {
                oldPort.DriveFromPeripheral(oldBit, false, false, 0);
            }

            _output = output;
            _level = null;
            Drive();
        }

        public void Advance(long ticks)
        {
            var countTicks = CountTicks;
            if (countTicks == 0)
            {
                return;
            }

            _ticks += ticks;
            var end = chip.Ticks;
            while (_ticks >= countTicks)
            {
                _ticks -= countTicks;
                chip.SetTime(end - _ticks); // the count's own tick, for the pin's edge
                Count();
            }

            chip.SetTime(end);
        }

        /// <summary>A pin's edge, which the timer counts when its clock is that pin's (TM2C bits 4-7: 8-13).</summary>
        public void PinEdge(bool portA, int bit, bool high)
        {
            var source = _control >> 4;
            var counted = source switch
            {
                8 or 9 => portA && bit == 0 && high == (source == 8),
                10 or 11 => !portA && bit == 0 && high == (source == 10),
                12 or 13 => portA && bit == 4 && high == (source == 12),
                _ => false,
            };
            if (counted && ++_edges >= Divider)
            {
                _edges = 0;
                Count();
            }
        }

        /// <summary>
        /// The ticks until the counter next reaches its bound (when <paramref name="interrupt"/> is enabled) or changes its
        /// output pin, or long.MaxValue when neither happens by itself.
        /// </summary>
        public long TicksToEvent(bool interrupt)
        {
            var countTicks = CountTicks;
            if (countTicks == 0 || (!interrupt && _output is null))
            {
                return long.MaxValue;
            }

            // the bound, and in PWM mode the wrap to 0 too (the pin rises there)
            var counts = PwmMode ? ((_bound - Counter - 1) & Top) + 1 : ((_bound - Counter) & 0xFF) + 1;
            if (PwmMode && _output is not null)
            {
                counts = Math.Min(counts, Top - Counter + 1);
            }

            return counts * countTicks - _ticks;
        }

        private void Count()
        {
            if (PwmMode)
            {
                Counter = (byte)((Counter + 1) & Top);
                if (Counter == (_bound & Top))
                {
                    chip._io[chip._intrq] |= request;
                }
            }
            else if (Counter == _bound)
            {
                Counter = 0;
                _toggle = !_toggle;
                chip._io[chip._intrq] |= request;
            }
            else
            {
                Counter++;
            }

            Drive();
        }

        /// <summary>Drives the output pin, when one is selected: the toggle in period mode, below the bound in PWM mode.</summary>
        private void Drive()
        {
            if (_output is not var (port, bit))
            {
                return;
            }

            var high = (PwmMode ? Counter < _bound : _toggle) ^ ((_control & 1) != 0);
            if (high == _level)
            {
                return;
            }

            _level = high;
            var period = PwmMode ? (Top + 1) * CountTicks : 2 * (_bound + 1) * CountTicks;
            port.DriveFromPeripheral(bit, true, high, period > 0 ? period : TicksPerSecond);
        }
    }
}
