using System.Globalization;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// UART0 of the ESP32 (TRM v5, chapter 13 UART Controller) or the ESP32-S3 (TRM chapter 26), registers by the SVDs,
/// asynchronous, without flow control: the TX FIFO (128 bytes; a write of FIFO adds a byte) goes out a frame at a time
/// (a start bit, CONF0's BIT_NUM data bits, a parity bit with PARITY_EN, STOP_BIT_NUM's stop bits) at the baud rate: the
/// UART's clock over CLKDIV + FRAG / 16 (the ESP32's CLKDIV 20 bits, the S3's 12). The clock: the ESP32's APB (CONF0's
/// TICK_REF_ALWAYS_ON; REF_TICK's 1 MHz without it), the S3's CLK_CONF (SCLK_SEL: APB, RC_FAST or XTAL, over
/// SCLK_DIV_NUM + SCLK_DIV_B / SCLK_DIV_A + 1). Each byte is what the serial output (<see cref="SerialMonitor"/>) prints.
/// --send's bytes come into the RX FIFO (128 bytes; past that RXFIFO_OVF, and the byte is lost), which a read of FIFO
/// (or of its AHB address) takes from. STATUS has both FIFOs' counts; CONF0's RXFIFO_RST and TXFIFO_RST empty them.
/// Interrupts (INT_RAW, INT_ENA, INT_ST, INT_CLR): RXFIFO_FULL (CONF1's RXFIFO_FULL_THRHD bytes or more), TXFIFO_EMPTY
/// (fewer than TXFIFO_EMPTY_THRHD), RXFIFO_OVF, RXFIFO_TOUT (with RX_TOUT_EN, the RX line idle for RX_TOUT_THRHD bit
/// times with bytes in the FIFO: the ESP32's CONF1, the S3's MEM_CONF) and TX_DONE; INT_ST is the interrupt source UART0.
/// The baud rate is printed when a byte goes out or comes in at another than the last printed ("UART0 baud 115200"). The
/// ROM leaves it at 115200 baud from its 40 MHz clock (CLKDIV 347, FRAG 3). On the ESP32, RXFIFO_FULL is "more data than
/// its threshold" and RX_TOUT_THRHD counts 8 bit times with the APB clock (TRM v5, 19.5: "the register counts by UART baud
/// cycle multiplied by 8"); the S3's are as its TRM's. The ESP32's UART1 and UART2 (the same controller) reach the outside
/// through the GPIO matrix only: a byte goes out only while <see cref="TxConnected"/> says a pin carries TX, and one comes
/// in only while <see cref="RxConnected"/> says RX reads a pin (null: always, UART0 on its IO MUX pins).
/// <para>
/// A serial port's line control (ChipSharp.Hardware.Uart's frame formats and breaks): the frame format is printed when a
/// byte goes out in another than the last printed, 8N1 to begin with ("UART2 format 8E1"; on the ESP32, RS485_CONF's DL1_EN
/// (0x44, bit 2) with one stop bit is two, as ESP-IDF sets them, and counts in the frame's time); CONF0's TXD_INV (bit 22)
/// inverts the TX line, so set while the port is idle it holds the line low: a break ("UART2 break", then "UART2 break
/// ended, 176.0 us low"). Parity is not computed, and nothing arrives as a break.
/// </para>
/// <para>
/// The ESP32's baud rate detection (TRM v5, 19.3.4; ESP-IDF 6's uart_detect_bitrate_start and _stop): with AUTOBAUD's EN
/// (0x18, bit 0) set, each change of the RX line (<see cref="RxLevel"/>: the pin the port's RX reads, its level from an
/// --input) counts in RXD_CNT (0x30, 10 bits), and the pulse it ends is kept when it is the shortest so far, in APB
/// cycles less one (ESP-IDF adds the one back): a low pulse (ended by a rise) in LOWPULSE (0x28), a high one in
/// HIGHPULSE (0x2C), the time from the rise before in POSPULSE (0x68), from the fall before in NEGPULSE (0x6C); each
/// 0xFFFFF before its first. A pulse shorter than GLITCH_FILT (bits 8-15) cycles is not counted. A write with EN clear
/// clears them all, as does the port's reset. The bytes the line carries still come only from --send.
/// </para>
/// </summary>
internal sealed class EspUart(SimulatedChip chip, string name, bool s3, Func<long> apbHertz) : ISerialInput
{
    private const int FifoSize = 128;
    private const uint RxFull = 1 << 0, TxEmpty = 1 << 1, RxOverflow = 1 << 4, RxTimeout = 1 << 8, TxDone = 1 << 14;
    private const uint PulseNone = 0xF_FFFF;

    private readonly Queue<byte> _tx = new();
    private readonly Queue<byte> _rx = new();
    private readonly Dictionary<uint, uint> _other = [];
    private uint _clkdiv = 347 | (3u << 20);
    private uint _conf0 = s3 ? 0x1000_001Cu : 0x0800_001Cu;
    private uint _conf1 = s3 ? 0x0001_8060u : 0x0000_6060u;
    private uint _memConf = s3 ? 0x0014_0012u : 0x88u;
    private uint _clkConf = 0x0370_0000;
    private uint _raw = TxEmpty;
    private uint _enable;
    private bool _shifting;
    private long _frameEnd = long.MaxValue;
    private long _timeoutAt = long.MaxValue;
    private int _printedBaud;
    private string _printedFormat = "8N1";
    private long _breakFrom = -1;
    private bool _lostPrinted;
    private readonly bool _c3;
    private uint _autobaud = 0x1000;
    private uint _lowPulse = PulseNone, _highPulse = PulseNone, _posPulse = PulseNone, _negPulse = PulseNone, _edges;
    private long _lastEdge = -1, _lastRise = -1, _lastFall = -1;

    public string Name { get; } = name;

    /// <summary>
    /// The ESP32-C3's UART (its SVD, chips/svd/esp32c3.svd): the S3's (construct it with s3), but CONF1's thresholds are
    /// 9 bits each (RXFIFO_FULL_THRHD 0-8, TXFIFO_EMPTY_THRHD 9-17) and RX_TOUT_EN is its bit 21, MEM_CONF's RX_TOUT_THRHD
    /// is at bits 16-25; CONF1 resets to 0xC060 and MEM_CONF to 0xA0012.
    /// </summary>
    public bool C3
    {
        get => _c3;
        init
        {
            _c3 = value;
            _conf1 = ResetConf1;
            _memConf = ResetMemConf;
        }
    }

    private uint ResetConf1 => _c3 ? 0x0000_C060u : s3 ? 0x0001_8060u : 0x0000_6060u;

    private uint ResetMemConf => _c3 ? 0x000A_0012u : s3 ? 0x0014_0012u : 0x88u;

    /// <summary>What the port writes.</summary>
    public SerialMonitor Output { get; } = new(chip, name);

    /// <summary>Called when a byte arrived.</summary>
    public Action? Changed { get; set; }

    /// <summary>
    /// Whether the UART always counts the bus's clock (the ESP8266's UART0: no REF_TICK, uart_register.h's CONF0 has no
    /// TICK_REF_ALWAYS_ON), whatever CONF0's bit 27 says; the ESP32's picks APB or REF_TICK by it.
    /// </summary>
    public bool BusClockAlways { get; init; }

    /// <summary>Whether a pin carries the port's TX signal; null: always.</summary>
    public Func<bool>? TxConnected { get; set; }

    /// <summary>Whether the port's RX signal reads a pin; null: always.</summary>
    public Func<bool>? RxConnected { get; set; }

    /// <summary>The port's reset (DPORT_PERIP_RST_EN's bit): its FIFOs empty, its registers as after start-up.</summary>
    public void Reset()
    {
        _tx.Clear();
        _rx.Clear();
        _other.Clear();
        _clkdiv = 0x2B6;
        _conf0 = s3 ? 0x1000_001Cu : 0x0800_001Cu;
        _conf1 = ResetConf1;
        _memConf = ResetMemConf;
        _raw = TxEmpty;
        _enable = 0;
        _shifting = false;
        _frameEnd = long.MaxValue;
        _timeoutAt = long.MaxValue;
        _autobaud = 0x1000;
        ClearAutobaud();
        UpdateLevels();
    }

    /// <summary>Whether the port has the ESP32's baud rate detection registers (not the S3's or the C3's layout).</summary>
    private bool Autobaud => !s3 && !_c3;

    /// <summary>
    /// The RX line changed to <paramref name="high"/> now (an --input on the pin the port's RX reads): with AUTOBAUD's EN
    /// set, an edge counted and the pulse it ends measured.
    /// </summary>
    public void RxLevel(bool high)
    {
        if (!Autobaud || (_autobaud & 1) == 0)
        {
            return;
        }

        var now = chip.Ticks;
        if (_lastEdge >= 0 && Cycles(now - _lastEdge) < ((_autobaud >> 8) & 0xFF))
        {
            return; // a glitch: not counted
        }

        _edges = (_edges + 1) & 0x3FF;
        if (_lastEdge >= 0)
        {
            var pulse = Cycles(now - _lastEdge) - 1;
            if (high)
            {
                _lowPulse = Math.Min(_lowPulse, pulse);
            }
            else
            {
                _highPulse = Math.Min(_highPulse, pulse);
            }
        }

        if (high)
        {
            _posPulse = _lastRise >= 0 ? Math.Min(_posPulse, Cycles(now - _lastRise) - 1) : _posPulse;
            _lastRise = now;
        }
        else
        {
            _negPulse = _lastFall >= 0 ? Math.Min(_negPulse, Cycles(now - _lastFall) - 1) : _negPulse;
            _lastFall = now;
        }

        _lastEdge = now;
    }

    /// <summary>A time in the chip's ticks as APB cycles, rounded, at most a count's 20 bits.</summary>
    private uint Cycles(long ticks) =>
        (uint)Math.Clamp(Math.Round(ticks * (double)apbHertz() / SimulatedChip.TicksPerSecond), 1, PulseNone);

    private void ClearAutobaud()
    {
        _lowPulse = _highPulse = _posPulse = _negPulse = PulseNone;
        _edges = 0;
        _lastEdge = _lastRise = _lastFall = -1;
    }

    /// <summary>The tick the last byte of the TX FIFO will have gone out, or long.MaxValue when nothing is going out.</summary>
    public long IdleTick => _shifting ? _frameEnd + (_tx.Count - 1) * FrameTicks() : long.MaxValue;

    public int BaudRate => (int)Math.Round(Baud);

    /// <summary>The baud rate the registers give (0 without a clock).</summary>
    public double Baud
    {
        get
        {
            var divider = (_clkdiv & (s3 ? 0xFFFu : 0xF_FFFFu)) + ((_clkdiv >> 20) & 0xF) / 16.0;
            return divider < 1 ? 0 : Clock / divider;
        }
    }

    /// <summary>The UART's clock, in hertz.</summary>
    private double Clock
    {
        get
        {
            if (!s3)
            {
                return BusClockAlways || (_conf0 & (1u << 27)) != 0 ? apbHertz() : 1_000_000;
            }

            if ((_clkConf & (1u << 22)) == 0)
            {
                return 0;
            }

            double source = ((_clkConf >> 20) & 3) switch
            {
                1 => apbHertz(),
                2 => EspXtensaMap.RcFastHz,
                3 => EspXtensaMap.XtalHz,
                _ => 0,
            };
            var b = _clkConf & 0x3F;
            var a = (_clkConf >> 6) & 0x3F;
            return source / (((_clkConf >> 12) & 0xFF) + 1 + (a == 0 ? 0 : (double)b / a));
        }
    }

    private uint FullThreshold => _c3 ? _conf1 & 0x1FF : s3 ? _conf1 & 0x3FF : _conf1 & 0x7F;

    private uint EmptyThreshold => _c3 ? (_conf1 >> 9) & 0x1FF : s3 ? (_conf1 >> 10) & 0x3FF : (_conf1 >> 8) & 0x7F;

    private bool TimeoutEnabled =>
        _c3 ? (_conf1 & (1u << 21)) != 0 : s3 ? (_conf1 & (1u << 23)) != 0 : (_conf1 & (1u << 31)) != 0;

    private uint TimeoutThreshold =>
        _c3 ? (_memConf >> 16) & 0x3FF : s3 ? (_memConf >> 17) & 0x3FF : ((_conf1 >> 24) & 0x7F) * 8;

    /// <summary>The bytes in the TX FIFO, the one going out not counted (it is in the shift register).</summary>
    private int TxFifoCount => _tx.Count - (_shifting ? 1 : 0);

    /// <summary>The interrupt source UART0: INT_ST.</summary>
    public bool InterruptPending => (_raw & _enable) != 0;

    /// <summary>Whether its interrupts could follow from bytes to come (RX).</summary>
    public bool ReceiveInterrupts => (_enable & (RxFull | RxOverflow | RxTimeout)) != 0;

    /// <summary>The tick of its next event (the frame going out ends, the RX timeout), or long.MaxValue.</summary>
    public long NextEvent => Math.Min(_frameEnd, _timeoutAt);

    /// <summary>The UART's clock changed (APB): a frame going out keeps its end; the next ones take the new rate.</summary>
    public void ClockChanged() => UpdateLevels();

    /// <summary>A byte's stop bit has arrived on RX.</summary>
    public void Receive(byte value)
    {
        if (RxConnected is { } connected && !connected())
        {
            if (!_lostPrinted)
            {
                chip.Print($"{Name} RX reads no pin: the bytes sent to it are lost");
                _lostPrinted = true;
            }

            return;
        }

        if (_rx.Count >= FifoSize)
        {
            _raw |= RxOverflow;
        }
        else
        {
            _rx.Enqueue(value);
        }

        PrintBaud();
        var bit = BitTicks();
        _timeoutAt = TimeoutEnabled && bit > 0 ? chip.Ticks + (long)(Math.Max(TimeoutThreshold, 1) * bit) : long.MaxValue;
        UpdateLevels();
        Changed?.Invoke();
    }

    /// <summary>Lets the frame going out end, and the RX timeout come, when they are due.</summary>
    public void Advance()
    {
        while (_frameEnd <= chip.Ticks)
        {
            var end = chip.Ticks;
            chip.SetTime(_frameEnd);
            var sent = _tx.Dequeue();
            if (TxConnected is not { } carried || carried())
            {
                Output.Write(sent);
            }
            chip.SetTime(end);
            _shifting = false;
            var finished = _frameEnd;
            _frameEnd = long.MaxValue;
            if (_tx.Count > 0)
            {
                StartFrame(finished);
            }
            else
            {
                _raw |= TxDone;
            }
        }

        if (_timeoutAt <= chip.Ticks)
        {
            _timeoutAt = long.MaxValue;
            if (_rx.Count > 0)
            {
                _raw |= RxTimeout;
            }
        }

        UpdateLevels();
    }

    /// <summary>A byte the ROM's console functions would write: to the TX FIFO.</summary>
    public void Put(byte value) => Write(0, value);

    public uint Read(uint offset)
    {
        switch (offset)
        {
            case 0x00:
                var value = _rx.Count > 0 ? _rx.Dequeue() : 0u;
                UpdateLevels();
                return value;
            case 0x04:
                return _raw;
            case 0x08:
                return _raw & _enable;
            case 0x0C:
                return _enable;
            case 0x14:
                return _clkdiv;
            case 0x1C: // STATUS: RXD and TXD idle high
                return s3
                    ? (uint)Math.Min(_rx.Count, 1023) | ((uint)Math.Min(TxFifoCount, 1023) << 16) | 0xE000_C000
                    : (uint)Math.Min(_rx.Count, 255) | ((uint)Math.Min(TxFifoCount, 255) << 16) | 0xE000_C000 | (_shifting ? 1u << 24 : 0);
            case 0x20:
                return _conf0;
            case 0x24:
                return _conf1;
            case 0x58 when !s3:
                return _memConf;
            case 0x60 when s3:
                return _memConf;
            case 0x6C when s3: // FSM_STATUS: the transmitter's state, 0 when idle
                return _shifting ? 0x20u : 0;
            case 0x78 when s3:
                return _clkConf;
            case 0x78 when !s3:
                return 0x1512_2500;
            case 0x7C when s3:
                return 0x0200_8270;
            case 0x7C when !s3:
                return 0x500;
            case 0x80 when s3:
                return _other.GetValueOrDefault(offset, 0x4000_0500u) & 0x7FFF_FFFF; // REG_UPDATE clears itself
            case 0x18 when Autobaud:
                return _autobaud;
            case 0x28 when Autobaud:
                return _lowPulse;
            case 0x2C when Autobaud:
                return _highPulse;
            case 0x30 when Autobaud:
                return _edges;
            case 0x68 when Autobaud:
                return _posPulse;
            case 0x6C when Autobaud:
                return _negPulse;
            default:
                return _other.GetValueOrDefault(offset);
        }
    }

    public void Write(uint offset, uint value)
    {
        switch (offset)
        {
            case 0x00:
                if (TxFifoCount < FifoSize && (_conf0 & (1u << 18)) == 0)
                {
                    _tx.Enqueue((byte)value);
                    if (!_shifting)
                    {
                        StartFrame(chip.Ticks);
                    }
                }

                break;
            case 0x04:
                _raw = value & 0x7FFFF;
                break;
            case 0x0C:
                _enable = value & 0x7FFFF;
                break;
            case 0x10:
                _raw &= ~value;
                break;
            case 0x14:
                _clkdiv = value & (s3 ? 0x00F0_0FFFu : 0x00FF_FFFFu);
                break;
            case 0x20:
                Inverted((value & (1u << 22)) != 0);
                _conf0 = value;
                if ((value & (1u << 17)) != 0)
                {
                    _rx.Clear(); // RXFIFO_RST
                }

                if ((value & (1u << 18)) != 0 && !_shifting)
                {
                    _tx.Clear(); // TXFIFO_RST
                }

                break;
            case 0x24:
                _conf1 = value;
                break;
            case 0x58 when !s3:
                _memConf = value;
                break;
            case 0x60 when s3:
                _memConf = value;
                break;
            case 0x78 when s3:
                _clkConf = value;
                break;
            case 0x18 when Autobaud:
                if ((value & 1) == 0 || (_autobaud & 1) == 0)
                {
                    ClearAutobaud(); // EN off clears the counts; EN on starts from them cleared
                }

                _autobaud = value & 0xFF01;
                break;
            default:
                _other[offset] = value;
                break;
        }

        UpdateLevels();
    }

    /// <summary>Prints the baud rate when a byte goes out or comes in at another than the last printed, and the format.</summary>
    private void PrintBaud()
    {
        var baud = BaudRate;
        if (baud > 0 && baud != _printedBaud)
        {
            chip.Print(string.Create(CultureInfo.InvariantCulture, $"{Name} baud {baud}"));
            _printedBaud = baud;
        }

        var format = Format();
        if (format != _printedFormat)
        {
            chip.Print($"{Name} format {format}");
            _printedFormat = format;
        }
    }

    /// <summary>A bit time, in ticks; 0 without a clock.</summary>
    private double BitTicks()
    {
        var baud = Baud;
        return baud > 0 ? SimulatedChip.TicksPerSecond / baud : 0;
    }

    /// <summary>A frame's ticks: a start bit, the data bits, the parity bit, the stop bits.</summary>
    private long FrameTicks()
    {
        var dataBits = 5 + (int)((_conf0 >> 2) & 3);
        var parity = (_conf0 & 2) != 0 ? 1 : 0;
        var halfStops = ((_conf0 >> 4) & 3) switch { 2 => 3, 3 => 4, _ => 2 } + (SecondStopBit ? 2 : 0);
        return Math.Max(1, (long)Math.Round((1 + dataBits + parity + halfStops / 2.0) * BitTicks()));
    }

    /// <summary>The ESP32's two stop bits as ESP-IDF sets them: RS485_CONF's DL1_EN, a bit's delay after the stop bit.</summary>
    private bool SecondStopBit => Autobaud && !BusClockAlways && _other.TryGetValue(0x44, out var rs485) && (rs485 & 4) != 0;

    /// <summary>The frame format as printed: data bits, parity N, E or O, stop bits (1, 1.5, 2).</summary>
    private string Format()
    {
        var parity = (_conf0 & 2) == 0 ? 'N' : (_conf0 & 1) != 0 ? 'O' : 'E';
        var stops = ((_conf0 >> 4) & 3) switch { 2 => "1.5", 3 => "2", _ => "1" };
        return $"{5 + ((_conf0 >> 2) & 3)}{parity}{(SecondStopBit && stops == "1" ? "2" : stops)}";
    }

    /// <summary>CONF0's TXD_INV set or cleared: while the port is idle, the line low (a break) from then on, or high again.</summary>
    private void Inverted(bool inverted)
    {
        if (inverted && _breakFrom < 0)
        {
            _breakFrom = chip.Ticks;
            chip.Print($"{Name} break");
        }
        else if (!inverted && _breakFrom >= 0)
        {
            var microseconds = (chip.Ticks - _breakFrom) * 1e6 / SimulatedChip.TicksPerSecond;
            chip.Print(string.Create(CultureInfo.InvariantCulture, $"{Name} break ended, {microseconds:0.0} us low"));
            _breakFrom = -1;
        }
    }

    private void StartFrame(long from)
    {
        if (BitTicks() <= 0 || _tx.Count == 0)
        {
            return; // no clock: the byte waits
        }

        PrintBaud();
        _shifting = true;
        _frameEnd = from + FrameTicks();
        _raw &= ~TxDone;
    }

    private void UpdateLevels()
    {
        if (s3 ? _rx.Count >= Math.Max(FullThreshold, 1) : _rx.Count > FullThreshold)
        {
            _raw |= RxFull;
        }

        if (TxFifoCount < EmptyThreshold)
        {
            _raw |= TxEmpty;
        }
    }
}
