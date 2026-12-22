// Ported to C# from tools/rp2040-sim/uart-line.mjs (ChipSharp's own), its attachUartLine, which both run.mjs files call
// (rp2040-sim's on rp2040js's UARTs, rp2350-sim's on rp2350js's): W6e P1 and P3 wrote it in Rp2040Run, P4 moved it here
// for both runners, on IUartLinePort (what it uses of a PL011). P5 added its onStart, which only two-chips.mjs's
// uart-wire.mjs gives (UartWire), with the clock as uart-wire.mjs hands it (an IClock: two-chips.mjs's stand-in, whose
// alarms are the chip's); run.mjs's runs give neither, and go as before.

using System.Globalization;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;
using static ChipSharp.Simulators.Rp2.Rp2Options;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// What uart-line.mjs uses of a UART, rp2040js's or rp2350js's RPUART (an Arm PL011): its writeUint32, replaced as it
/// replaces it (the block's own still callable); its flags getter, replaced with --uart-timing; its divisor and LCR_H;
/// feedByte.
/// </summary>
internal interface IUartLinePort
{
    /// <summary>The harness's replacement of the block's writeUint32 (BasePeripheral's ReplacedWriteUint32).</summary>
    Action<uint, long>? ReplacedWriteUint32 { set; }

    /// <summary>The block's own writeUint32.</summary>
    void WriteUint32(uint offset, long value);

    /// <summary>The harness's replacement of FR's flags (RPUART's ReplacedFlags).</summary>
    Func<uint>? ReplacedFlags { set; }

    /// <summary>The block's own flags.</summary>
    uint Flags { get; }

    double BaudDivider { get; }

    uint LineCtrlRegister { get; }

    void FeedByte(uint value);
}

/// <summary>rp2040js's RPUART as uart-line.mjs uses it.</summary>
internal sealed class Rp2040UartLinePort(RPUART uart) : IUartLinePort
{
    public Action<uint, long>? ReplacedWriteUint32 { set => uart.ReplacedWriteUint32 = value; }

    public void WriteUint32(uint offset, long value) => uart.WriteUint32(offset, value);

    public Func<uint>? ReplacedFlags { set => uart.ReplacedFlags = value; }

    public uint Flags => uart.Flags;

    public double BaudDivider => uart.BaudDivider;

    public uint LineCtrlRegister => uart.LineCtrlRegister;

    public void FeedByte(uint value) => uart.FeedByte(value);
}

/// <summary>uart-line.mjs's attachUartLine, for both run.mjs files.</summary>
internal static class Rp2UartLine
{
    private const uint UARTDR = 0x00;
    private const uint UARTLCR_H = 0x2c;
    private const uint DR_BE = 1 << 10;
    private const uint LCR_BRK = 1 << 0;
    private const uint LCR_PEN = 1 << 1;
    private const uint LCR_EPS = 1 << 2;
    private const uint LCR_STP2 = 1 << 3;
    private const uint FR_BUSY = 1 << 3;
    private const uint FR_TXFF = 1 << 5;
    private const uint FR_TXFE = 1 << 7;
    private const int FIFO_DEPTH = 32;

    /// <summary>
    /// uart-line.mjs's attachUartLine: a frame format other than the one printed last (8N1 to begin with) and a break
    /// sent, each printed; with --uart-timing the bytes sent timed as the PL011 sends them (FR's BUSY, TXFE and TXFF; each
    /// run of them printed once its last stop bit has gone); and --break's breaks into a receiver. Each line goes to
    /// <paramref name="log"/> with the clock's time; <paramref name="clkPeri"/> is the chip's clk_peri (uart.rp2040 ??
    /// uart.rpchip's clkPeri). With <paramref name="onStart"/> (options.onStart: uart-wire.mjs's, for two-chips.mjs) it is told,
    /// with --uart-timing, each byte the program writes and when its start bit begins.
    /// </summary>
    public static void Attach(IReadOnlyList<IUartLinePort> uarts, IClock clock, Func<double> clkPeri, UartLineOptions options,
        Action<double, string> log, Action<uint, double>? onStart = null)
    {
        for (var port = 0; port < uarts.Count; port++)
        {
            var uart = uarts[port];
            var name = $"UART{port.ToString(CultureInfo.InvariantCulture)}";
            var shown = "8N1"; // the format last printed: 8N1 to begin with
            double? breakSince = null;
            // --uart-timing: when each byte waiting starts (nanos), when the last one ends, and the bytes of the run
            var starts = new Queue<double>();
            var end = 0.0;
            var run = new List<uint>();
            IAlarm idle = null!;
            idle = clock.CreateAlarm(() =>
            {
                if (clock.Nanos < end)
                {
                    idle.Schedule(end - clock.Nanos);
                    return;
                }

                var shownBytes = string.Join(' ', run.Take(16).Select(value => JsText.Hex((int)value)));
                var more = run.Count > 16 ? $" and {(run.Count - 16).ToString(CultureInfo.InvariantCulture)} more" : "";
                log(clock.Nanos, $"{name} sent {run.Count.ToString(CultureInfo.InvariantCulture)} byte{(run.Count == 1 ? "" : "s")}: " +
                    $"{shownBytes}{more}, the last stop bit at {JsText.Fixed(end / 1e6, 3)} ms");
                run.Clear();
            });

            uart.ReplacedWriteUint32 = (offset, value) =>
            {
                if (offset == UARTLCR_H)
                {
                    var format = FormatOf(unchecked((uint)value));
                    if (format != shown)
                    {
                        shown = format;
                        log(clock.Nanos, $"{name} format {format}");
                    }

                    if ((value & LCR_BRK) != 0 && breakSince is null)
                    {
                        breakSince = clock.Nanos;
                        log(clock.Nanos, $"{name} break");
                    }
                    else if ((value & LCR_BRK) == 0 && breakSince is not null)
                    {
                        log(clock.Nanos, $"{name} break ended, {JsText.Fixed((clock.Nanos - breakSince.Value) / 1e3, 3)} us low");
                        breakSince = null;
                    }
                }
                else if (offset == UARTDR && options.Timing)
                {
                    // the byte starts once the one before has ended, and takes its frame's bits (LCR_H's, as it was before
                    // this write) at 16 * the divisor clk_peri cycles a bit
                    var bitNanos = (16 * uart.BaudDivider * 1e9) / clkPeri();
                    var start = Math.Max(clock.Nanos, end);
                    starts.Enqueue(start);
                    onStart?.Invoke(unchecked((uint)value) & 0xff, start);
                    end = start + BitsOf(uart.LineCtrlRegister) * bitNanos;
                    if (run.Count == 0)
                    {
                        idle.Schedule(end - clock.Nanos);
                    }

                    run.Add(unchecked((uint)value) & 0xff);
                }

                uart.WriteUint32(offset, value);
            };

            if (options.Timing)
            {
                // FR as the PL011 has it while it sends, in place of the class's (uart-line.mjs defines its own flags on the
                // object, which readUint32 reads): BUSY until the last stop bit has gone, TXFE only when no byte waits to
                // start, TXFF when 32 do
                uart.ReplacedFlags = () =>
                {
                    while (starts.Count > 0 && starts.Peek() <= clock.Nanos)
                    {
                        starts.Dequeue();
                    }

                    var sending = clock.Nanos < end;
                    return (uart.Flags & ~(FR_TXFE | FR_TXFF)) | (sending ? FR_BUSY : 0) | (starts.Count == 0 ? FR_TXFE : 0) |
                        (starts.Count >= FIFO_DEPTH ? FR_TXFF : 0);
                };
            }
        }

        foreach (var (port, at) in options.Breaks)
        {
            clock.CreateAlarm(() =>
            {
                log(clock.Nanos, $"input: UART{port.ToString(CultureInfo.InvariantCulture)} break");
                uarts[port].FeedByte(DR_BE);
            }).Schedule(at * 1e6);
        }
    }

    // The frame format LCR_H says, e.g. "8E1" (uart-line.mjs's formatOf).
    private static string FormatOf(uint lcr)
    {
        var parity = (lcr & LCR_PEN) == 0 ? 'N' : (lcr & LCR_EPS) != 0 ? 'E' : 'O';
        return $"{5 + ((lcr >> 5) & 3)}{parity}{((lcr & LCR_STP2) != 0 ? 2 : 1)}";
    }

    // The bits of a character in LCR_H's format: start, data, parity, stop (uart-line.mjs's bitsOf).
    private static uint BitsOf(uint lcr) => 1 + 5 + ((lcr >> 5) & 3) + ((lcr & LCR_PEN) != 0 ? 1u : 0) + ((lcr & LCR_STP2) != 0 ? 2u : 1);
}
