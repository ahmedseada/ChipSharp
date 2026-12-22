// ChipSharp's own (W6e P5): tools/rp2040-sim/uart-wire.mjs in C#. The serial line between the two simulated chips of
// two-chips.mjs (--uart and --lin, TwoChips): a wire with levels and times, which the chips' UARTs drive bit by bit and
// sample in the middle of each bit, as real ones do. So a break is a line that is low for longer than a character,
// whoever holds it low; two ends that send at once disturb each other; and a byte that something pulls at arrives
// changed. The chips' own simulators send and receive whole bytes, with no line.
//
// The UARTs' own sides, from their manuals, where rp2040js, rp2350js and avr8js leave them out:
//   the PL011 (RP2040 datasheet 4.2.6 and 4.2.8, RP2350 datasheet 12.1.6 and 12.1.8): 32 bytes each way, BUSY, TXFE and
//     TXFF as they are sent (uart-line.mjs: Rp2UartLine, with its onStart), BRK holding TX low; the receive interrupt only
//     at 16 bytes, or the receive timeout once the line has brought nothing for 32 bits; a break as a 0 with BE and its
//     interrupt at once
//   the ATmega328P's USART (DS40002061B 20.6, 20.7 and 20.11): a data register before the shift register, TXEN off gives
//     D1 back to its port; two bytes held on the way in, FE for a byte without its stop bit, and DOR: a third byte is lost
//     here once it has come, on the chip only when the next one's start bit follows it
// They are models by the reader who wrote the drivers they are used with, not measured on a chip.
//
// As in uart-wire.mjs the blocks are taken over through their own fields and methods: the PL011's register
// replacements (ReplacedReadUint32, ReplacedWriteUint32, each wrapping the one before as uart-wire.mjs wraps the object's
// method), its receive FIFO, interrupt status and CheckInterrupts; the USART's hooks in the AVR's data space, and its
// interrupts (avr8js's private fields, internal in AvrUsart). UBRR and the U2X multiplier, private getters in avr8js and
// in AvrUsart, are worked out here from the registers as those getters work them out. The lines printed are
// uart-wire.mjs's:
//
//   line: break 176.6 us, mark 17.3 us: 513 bytes, 0 1 2 3 ... (at most 44.1 us apart)
//                               a frame, once the next break begins or nothing has come for 3 ms: its break and the mark
//                               after it as they were on the wire, its bytes in decimal (the first 12) as a UART at the
//                               sender's speed reads them, and the longest time from one start bit to the next; "3 bytes
//                               without a break" for bytes that came before any
//   A: ! its UART lost a byte   the receiver was full (the PL011's OE, the USART's DOR)

using System.Globalization;
using ChipSharp.Simulators.Avr;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;
using static ChipSharp.Simulators.Rp2.Rp2Options;
using Rp2350Chip = ChipSharp.Simulators.Rp2350.RP2350;
using Rp2350Uart = ChipSharp.Simulators.Rp2350.RPUART;

namespace ChipSharp.Simulators.Rp2;

/// <summary>uart-wire.mjs: <see cref="WireUarts"/> and the two kinds of end, <see cref="Pl011End"/> and <see cref="Usart0End"/>.</summary>
internal static class UartWire
{
    private const uint UARTDR = 0x00, UARTICR = 0x44;
    private const uint DR_BE = 1 << 10;
    private const int RXIM = 1 << 4, RTIM = 1 << 6, BEIM = 1 << 9;
    private const uint LCR_BRK = 1, UARTLCR_H = 0x2c;
    private const double FRAME_ENDS = 3e6; // ns without a byte

    // the USART's UCSRA bits (DS40002061B 20.11.2) and U2X
    private const int RXC = 0x80, TXC = 0x40, UDRE = 0x20, FE = 0x10, DOR = 0x08, U2X = 0x02;

    /// <summary>A character's format as a receiver reads it: a bit's time, its data bits, its parity ('N', 'E' or 'O').</summary>
    internal readonly record struct Format(double BitNanos, int DataBits, char Parity);

    /// <summary>
    /// An end of the line (what two-chips.mjs's chips give): its name, connect(out, heard, driver), which puts its UART on
    /// the wires, and format(), the speed the line's frames are read at.
    /// </summary>
    internal interface IEnd
    {
        string Name { get; }

        void Connect(Wire @out, Wire heard, string driver);

        Format Format();
    }

    /// <summary>What <see cref="WireUarts"/> returns: advance(nanos), for the time both chips have reached, and end(), to print the frame under way.</summary>
    internal sealed class Line(Timeline timeline, IReadOnlyList<Action> ends)
    {
        public void Advance(double nanos) => timeline.Run(nanos);

        public void End()
        {
            foreach (var end in ends)
            {
                end();
            }
        }
    }

    /// <summary>What happens at which time, in order; Run(until) as far as both chips have come.</summary>
    internal sealed class Timeline
    {
        private readonly List<Event> _events = [];
        private long _order;

        public double Now { get; private set; }

        public void At(double time, Action run)
        {
            var @event = new Event(Math.Max(time, Now), _order++, run);
            var low = 0;
            var high = _events.Count;
            while (low < high)
            {
                var middle = (low + high) >> 1;
                if (_events[middle].Time <= @event.Time)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            _events.Insert(low, @event);
        }

        public void Run(double until)
        {
            while (_events.Count > 0 && _events[0].Time <= until)
            {
                var @event = _events[0];
                _events.RemoveAt(0);
                Now = @event.Time;
                @event.Run();
            }

            Now = Math.Max(Now, until);
        }

        private sealed record Event(double Time, long Order, Action Run);
    }

    /// <summary>A wire: low while any of its drivers holds it low (LIN's one wire; with one driver, a plain line).</summary>
    internal sealed class Wire(Timeline timeline)
    {
        private readonly HashSet<string> _holding = [];

        public Timeline Timeline => timeline;

        public List<Action<bool>> Listeners { get; } = [];

        public bool High => _holding.Count == 0;

        public void Drive(string driver, bool high)
        {
            var before = High;
            if (high)
            {
                _holding.Remove(driver);
            }
            else
            {
                _holding.Add(driver);
            }

            if (High != before)
            {
                // (forEach: the listeners there when it began, each told the wire's level as it is then)
                for (int i = 0, count = Listeners.Count; i < count; i++)
                {
                    Listeners[i](High);
                }
            }
        }

        /// <summary>A character: its start bit, data (lowest bit first), parity and stop bits, from start on.</summary>
        public void Send(string driver, int value, double start, double bitNanos, Format format)
        {
            var bits = new List<int> { 0 };
            var ones = 0;
            for (var bit = 0; bit < format.DataBits; bit++)
            {
                bits.Add((value >> bit) & 1);
                ones += (value >> bit) & 1;
            }

            if (format.Parity != 'N')
            {
                bits.Add(format.Parity == 'E' ? ones & 1 : 1 - (ones & 1));
            }

            bits.Add(1);
            for (var i = 0; i < bits.Count; i++)
            {
                var high = bits[i] == 1;
                timeline.At(start + i * bitNanos, () => Drive(driver, high));
            }
        }
    }

    private enum ReceiverState
    {
        Idle,
        Busy,
        Held,
    }

    /// <summary>
    /// A UART's receiver on a wire: from a falling edge, a sample in the middle of each bit; received(value, framed), framed
    /// false when the first stop bit was low. After such a character it waits for the line to be high before the next one.
    /// </summary>
    private static void Receiver(Wire wire, Func<Format> format, Action<int, bool> received)
    {
        var state = ReceiverState.Idle;
        wire.Listeners.Add(high =>
        {
            if (high)
            {
                state = state == ReceiverState.Held ? ReceiverState.Idle : state;
                return;
            }

            var (bitNanos, dataBits, parity) = format();
            if (state != ReceiverState.Idle || !(bitNanos > 0))
            {
                return;
            }

            state = ReceiverState.Busy;
            var start = wire.Timeline.Now;
            var last = dataBits + (parity == 'N' ? 0 : 1);
            var value = 0;
            void Sample(int bit) => wire.Timeline.At(start + (bit + 0.5) * bitNanos, () =>
            {
                if (bit == 0 && wire.High)
                {
                    state = ReceiverState.Idle; // a spike, no start bit
                }
                else if (bit <= last)
                {
                    value |= bit > 0 && bit <= dataBits && wire.High ? 1 << (bit - 1) : 0;
                    Sample(bit + 1);
                }
                else
                {
                    state = wire.High ? ReceiverState.Idle : ReceiverState.Held;
                    received(value, wire.High);
                }
            });
            Sample(0);
        });
    }

    /// <summary>
    /// What uart-wire.mjs uses of a PL011 (rp2040js's or rp2350js's RPUART): its register replacements (the block's own
    /// readUint32 still callable), its receive FIFO, interrupt status and CheckInterrupts, CR's enables, LCR_H, the
    /// divisor, its chip's clk_peri (uart.rp2040 ?? uart.rpchip), and itself as uart-line.mjs takes it.
    /// </summary>
    internal interface IPl011
    {
        IUartLinePort Line { get; }

        Func<uint, uint>? ReplacedReadUint32 { get; set; }

        Action<uint, long>? ReplacedWriteUint32 { get; set; }

        uint ReadUint32(uint offset);

        void WriteUint32(uint offset, long value);

        FIFO RxFIFO { get; }

        uint InterruptStatus { get; set; }

        void CheckInterrupts();

        bool Enabled { get; }

        bool RxEnabled { get; }

        uint LineCtrlRegister { get; }

        double BaudDivider { get; }

        double ClkPeri { get; }
    }

    /// <summary>rp2040js's RPUART as uart-wire.mjs uses it.</summary>
    internal sealed class Rp2040Pl011(RPUART uart, RP2040 chip) : IPl011
    {
        public IUartLinePort Line { get; } = new Rp2040UartLinePort(uart);

        public Func<uint, uint>? ReplacedReadUint32 { get => uart.ReplacedReadUint32; set => uart.ReplacedReadUint32 = value; }

        public Action<uint, long>? ReplacedWriteUint32 { get => uart.ReplacedWriteUint32; set => uart.ReplacedWriteUint32 = value; }

        public uint ReadUint32(uint offset) => uart.ReadUint32(offset);

        public void WriteUint32(uint offset, long value) => uart.WriteUint32(offset, value);

        public FIFO RxFIFO => uart.RxFIFO;

        public uint InterruptStatus { get => uart.InterruptStatus; set => uart.InterruptStatus = value; }

        public void CheckInterrupts() => uart.CheckInterrupts();

        public bool Enabled => uart.Enabled;

        public bool RxEnabled => uart.RxEnabled;

        public uint LineCtrlRegister => uart.LineCtrlRegister;

        public double BaudDivider => uart.BaudDivider;

        public double ClkPeri => chip.ClkPeri;
    }

    /// <summary>rp2350js's RPUART as uart-wire.mjs uses it.</summary>
    internal sealed class Rp2350Pl011(Rp2350Uart uart, Rp2350Chip chip) : IPl011
    {
        public IUartLinePort Line { get; } = new Rp2350UartLinePort(uart);

        public Func<uint, uint>? ReplacedReadUint32 { get => uart.ReplacedReadUint32; set => uart.ReplacedReadUint32 = value; }

        public Action<uint, long>? ReplacedWriteUint32 { get => uart.ReplacedWriteUint32; set => uart.ReplacedWriteUint32 = value; }

        public uint ReadUint32(uint offset) => uart.ReadUint32(offset);

        public void WriteUint32(uint offset, long value) => uart.WriteUint32(offset, value);

        public FIFO RxFIFO => uart.RxFIFO;

        public uint InterruptStatus { get => uart.InterruptStatus; set => uart.InterruptStatus = value; }

        public void CheckInterrupts() => uart.CheckInterrupts();

        public bool Enabled => uart.Enabled;

        public bool RxEnabled => uart.RxEnabled;

        public uint LineCtrlRegister => uart.LineCtrlRegister;

        public double BaudDivider => uart.BaudDivider;

        public double ClkPeri => chip.ClkPeri;
    }

    /// <summary>The PL011 of the RP2040 and the RP2350. Sends on the wire out, hears the wire heard.</summary>
    private static void Pl011(IPl011 uart, IClock clock, Wire @out, Wire heard, string driver, Action<string> log)
    {
        var timeline = @out.Timeline;
        Format Fmt()
        {
            var lcr = uart.LineCtrlRegister;
            return new((16 * uart.BaudDivider * 1e9) / uart.ClkPeri, 5 + (int)((lcr >> 5) & 3),
                (lcr & 2) == 0 ? 'N' : (lcr & 4) != 0 ? 'E' : 'O');
        }

        // sending: uart-line.mjs times each byte (its start), and gives FR its flags
        Rp2UartLine.Attach([uart.Line], clock, () => uart.ClkPeri, new UartLineOptions { Timing = true }, (_, _) => { },
            (value, start) => @out.Send(driver, (int)value, start, Fmt().BitNanos, Fmt()));
        // (the receiving side's state, which the interrupts below read: declared here, before the write that uses them)
        var raised = 0; // RT and BE, until ICR clears them
        var last = 0;
        var fifo = uart.RxFIFO;
        var write = uart.ReplacedWriteUint32 ?? uart.WriteUint32;
        uart.ReplacedWriteUint32 = (offset, value) =>
        {
            if (offset == UARTLCR_H)
            {
                timeline.At(clock.Nanos, () => @out.Drive(driver, (value & LCR_BRK) == 0));
            }

            write(offset, value);
            if (offset == UARTICR)
            {
                Interrupts();
            }
        };

        // receiving: the FIFO and its three interrupts
        void Interrupts()
        {
            uart.InterruptStatus = (uart.InterruptStatus & ~(uint)(RXIM | RTIM | BEIM)) | (fifo.ItemCount >= 16 ? (uint)RXIM : 0) |
                unchecked((uint)raised);
            uart.CheckInterrupts();
        }

        var read = uart.ReplacedReadUint32 ?? uart.ReadUint32;
        uart.ReplacedReadUint32 = offset =>
        {
            if (offset != UARTDR)
            {
                return read(offset);
            }

            var value = fifo.Pull();
            raised &= fifo.Empty ? ~RTIM : ~0;
            Interrupts();
            return value;
        };
        var clear = uart.ReplacedWriteUint32!;
        uart.ReplacedWriteUint32 = (offset, value) =>
        {
            raised &= offset == UARTICR ? ~Js.ToInt32(value) : ~0;
            clear(offset, value);
        };
        Receiver(heard, Fmt, (value, framed) =>
        {
            if (!uart.Enabled || !uart.RxEnabled)
            {
                return;
            }

            if (fifo.Full)
            {
                log("! its UART lost a byte");
            }

            var broken = !framed && value == 0;
            fifo.Push(unchecked((uint)value) | (broken ? DR_BE : 0));
            raised |= broken ? BEIM : 0;
            var mine = ++last;
            timeline.At(timeline.Now + 32 * Fmt().BitNanos, () =>
            {
                if (mine == last && !fifo.Empty)
                {
                    raised |= RTIM;
                    Interrupts();
                }
            });
            Interrupts();
        });
    }

    // avr8js's AVRUSART.UBRR and multiplier (private getters, in AvrUsart too)
    private static int Ubrr(AvrCpu cpu, AvrUsartConfig config) => (cpu.Data[config.UBRRH] << 8) | cpu.Data[config.UBRRL];

    private static int Multiplier(AvrCpu cpu, AvrUsartConfig config) => (cpu.Data[config.UCSRA] & U2X) != 0 ? 8 : 16;

    /// <summary>
    /// The ATmega328P's USART0: usart is avr8js's (on <paramref name="cpu"/>, clocked at <paramref name="freqHz"/>: its
    /// cpu and freqHz), d1 tells the level port D gives D1. Sends on the wire out, hears heard; returns pin(), for each
    /// change of port D.
    /// </summary>
    private static Action Usart0(AvrUsart usart, AvrCpu cpu, double freqHz, Func<bool> d1, Wire @out, Wire heard, string driver,
        Action<string> log)
    {
        var config = usart.Config;
        var timeline = @out.Timeline;
        double Nanos() => (cpu.Cycles * 1e9) / freqHz;
        Format Fmt() => new(((Ubrr(cpu, config) + 1) * Multiplier(cpu, config) * 1e9) / freqHz, usart.BitsPerChar,
            !usart.ParityEnabled ? 'N' : usart.ParityOdd ? 'O' : 'E');

        // sending: UDR in front of the shift register
        var shifting = false;
        int? waiting = null;
        void Shift(int value)
        {
            shifting = true;
            @out.Send(driver, value, Nanos(), Fmt().BitNanos, Fmt());
            cpu.AddClockEvent(() =>
            {
                shifting = false;
                if (waiting is null)
                {
                    cpu.SetInterruptFlag(usart.TXC);
                }
                else
                {
                    var next = waiting.Value;
                    waiting = null;
                    Shift(next);
                    cpu.SetInterruptFlag(usart.UDRE);
                }
            }, usart.CyclesPerChar);
        }

        cpu.WriteHooks[config.UDR] = (value, _, _, _) =>
        {
            cpu.ClearInterrupt(usart.TXC);
            if (shifting)
            {
                waiting = value;
                cpu.ClearInterrupt(usart.UDRE);
            }
            else
            {
                Shift(value);
            }

            return false; // (undefined: the data space keeps the value too)
        };

        // with the transmitter off D1 is the port's
        void Pin()
        {
            timeline.At(Nanos(), () => @out.Drive($"{driver}'s pin", usart.TxEnable || d1()));
        }

        var control = cpu.WriteHooks[config.UCSRB]!;
        cpu.WriteHooks[config.UCSRB] = (value, oldValue, address, mask) =>
        {
            var done = control(value, oldValue, address, mask);
            Pin();
            return done;
        };

        // receiving: two bytes, FE with the one it belongs to
        var held = new List<(int Value, int Fe)>();
        var overrun = 0;
        cpu.ReadHooks[config.UCSRA] = _ => unchecked((byte)((cpu.Data[config.UCSRA] & 0x03) |
            (held.Count > 0 ? RXC | held[0].Fe | overrun : 0) | (waiting is null ? UDRE : 0) | (cpu.Data[config.UCSRA] & TXC)));
        cpu.ReadHooks[config.UDR] = _ =>
        {
            var value = 0;
            if (held.Count > 0)
            {
                value = held[0].Value;
                held.RemoveAt(0);
            }

            overrun = 0;
            if (held.Count == 0)
            {
                cpu.ClearInterrupt(usart.RXC);
            }

            return unchecked((byte)value);
        };
        Receiver(heard, Fmt, (value, framed) =>
        {
            if (!usart.RxEnable)
            {
                return;
            }

            if (held.Count == 2)
            {
                overrun = DOR;
                log("! its UART lost a byte");
                return;
            }

            held.Add((value, framed ? 0 : FE));
            cpu.SetInterruptFlag(usart.RXC);
        });
        return Pin;
    }

    /// <summary>Prints the frames on a wire, as the comment at the top says, reading it at the speed format() gives; returns end().</summary>
    private static Action Watch(Wire wire, Func<Format> format, Action<string> print)
    {
        var timeline = wire.Timeline;
        var fell = 0.0;
        var rose = 0.0;
        Frame? frame = null;
        var last = 0;
        void End()
        {
            if (frame is not null && (frame.Low is not null || frame.Bytes.Count > 0))
            {
                var (low, mark, bytes, gap) = (frame.Low, frame.Mark, frame.Bytes, frame.Gap);
                var shown = string.Join(' ', bytes.Take(12).Select(value => value.ToString(CultureInfo.InvariantCulture))) +
                    (bytes.Count > 12 ? " ..." : "");
                var count = $"{bytes.Count.ToString(CultureInfo.InvariantCulture)} byte{(bytes.Count == 1 ? "" : "s")}";
                var apart = gap > 0 ? $" (at most {JsText.Fixed(gap / 1e3, 1)} us apart)" : "";
                print(low is null ? $"{count} without a break, {shown}{apart}"
                    : $"break {JsText.Fixed(low.Value / 1e3, 1)} us, mark {(mark is null ? "without end" : $"{JsText.Fixed(mark.Value / 1e3, 1)} us")}: {count}" +
                        (bytes.Count > 0 ? $", {shown}{apart}" : ""));
            }

            frame = null;
        }

        var started = 0.0;
        Receiver(wire, format, (value, framed) =>
        {
            if (!framed)
            {
                return; // a break is told by its length, below
            }

            frame ??= new Frame(null, null);
            if (frame.Bytes.Count == 0)
            {
                frame.Mark = frame.Rose is null ? null : started - frame.Rose.Value;
            }
            else
            {
                frame.Gap = Math.Max(frame.Gap, started - frame.Last!.Value);
            }

            frame.Last = started;
            frame.Bytes.Add(value);
            var mine = ++last;
            timeline.At(timeline.Now + FRAME_ENDS, () =>
            {
                if (mine == last)
                {
                    End();
                }
            });
        });
        var free = 0.0; // when the character under way is over
        wire.Listeners.Add(high =>
        {
            var bitNanos = format().BitNanos;
            if (!high)
            {
                fell = timeline.Now;
                if (fell >= free)
                {
                    started = fell; // a start bit
                    free = fell + 9.5 * bitNanos;
                }

                return;
            }

            rose = timeline.Now;
            if (rose - fell > 9.6 * bitNanos)
            {
                End();
                frame = new Frame(rose - fell, rose);
                free = rose;
            }
        });
        return End;
    }

    /// <summary>A frame under way: its break's length, when the line rose after it, the mark, its bytes, the last start bit, the longest gap.</summary>
    private sealed class Frame(double? low, double? rose)
    {
        public double? Low { get; } = low;

        public double? Rose { get; } = rose;

        public double? Mark { get; set; }

        public List<int> Bytes { get; } = [];

        public double? Last { get; set; }

        public double Gap { get; set; }
    }

    /// <summary>
    /// Wires a serial port of chip a to one of chip b. oneWire: both on one wire, each hearing itself too (LIN); otherwise
    /// each one's TX to the other's RX. lows: (at, long) in ns, times something else holds the wire (a's TX, when there are
    /// two) low. print(nanos, text) prints a line at a time of the line's.
    /// </summary>
    public static Line WireUarts(IEnd a, IEnd b, bool oneWire, IReadOnlyList<(double At, double Long)> lows, Action<double, string> print)
    {
        var timeline = new Timeline();
        var wire = new Wire(timeline);
        var back = oneWire ? wire : new Wire(timeline);
        a.Connect(wire, back, a.Name);
        b.Connect(back, wire, b.Name);
        Action<string> Say(string name) => text => print(timeline.Now, $"{name}: {text}");
        var ends = new List<Action> { Watch(wire, a.Format, Say("line")) };
        if (!oneWire)
        {
            ends.Add(Watch(back, b.Format, Say("line back")));
        }

        foreach (var (at, @long) in lows)
        {
            timeline.At(at, () =>
            {
                print(at, $"line: something holds it low for {JsText.Number(@long / 1e3)} us");
                wire.Drive("something", false);
            });
            timeline.At(at + @long, () => wire.Drive("something", true));
        }

        return new Line(timeline, ends);
    }

    /// <summary>An end of the line on a PL011 (rp2040js's or rp2350js's), with the chip's clock as two-chips.mjs hands it.</summary>
    public static IEnd Pl011End(string name, IPl011 uart, IClock clock, Action<string> log) => new Pl011EndOf(name, uart, clock, log);

    /// <summary>
    /// An end of the line on an ATmega328P's USART0 (avr8js's, on <paramref name="cpu"/> at <paramref name="freqHz"/>); d1() is
    /// the level its port gives D1, changed(call) follows it.
    /// </summary>
    public static IEnd Usart0End(string name, AvrUsart usart, AvrCpu cpu, double freqHz, Func<bool> d1, Action<Action> changed,
        Action<string> log) => new Usart0EndOf(name, usart, cpu, freqHz, d1, changed, log);

    private sealed class Pl011EndOf(string name, IPl011 uart, IClock clock, Action<string> log) : IEnd
    {
        public string Name => name;

        public void Connect(Wire @out, Wire heard, string driver) => Pl011(uart, clock, @out, heard, driver, log);

        public Format Format() => new((16 * uart.BaudDivider * 1e9) / uart.ClkPeri, 8, 'N');
    }

    private sealed class Usart0EndOf(string name, AvrUsart usart, AvrCpu cpu, double freqHz, Func<bool> d1, Action<Action> changed,
        Action<string> log) : IEnd
    {
        public string Name => name;

        public void Connect(Wire @out, Wire heard, string driver) => changed(Usart0(usart, cpu, freqHz, d1, @out, heard, driver, log));

        public Format Format() => new(((Ubrr(cpu, usart.Config) + 1) * Multiplier(cpu, usart.Config) * 1e9) / freqHz, 8, 'N');
    }
}
