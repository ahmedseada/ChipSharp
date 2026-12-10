// a ChipTheory's cases, one per chip, are its discoverer's (ChipTheoryDiscoverer), not a data attribute's
#pragma warning disable xUnit1003

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The conformance suite's Uart.DetectBaud and Uart.Close, on every chip whose runtime has them ("uartControl": true): a
/// 'U' (0x55) on a port's RX pin as a sender's line carries it (each edge an input at its time), at standard speeds, at
/// one no standard speed is near (returned as measured) and at one 2% off a standard one (returned as that one), each
/// measured and the port then at its speed; a port closed, its pins inputs, and opened again at another speed, both ways.
/// </summary>
public sealed class UartControlConformanceTests : ConformanceTests
{
    // the speeds a sender sends its 'U' at, and what DetectBaud returns for each: the standard ones, 45000 (as measured:
    // no standard speed is within 3%), and 9800 (2% above 9600: that one)
    private static readonly (int Sent, int Found)[] Speeds =
        [(9600, 9600), (19200, 19200), (57600, 57600), (115200, 115200), (45000, 45000), (9800, 9600)];

    [ChipTheory("uartControl")]
    public async Task DetectBaud_finds_the_speed_of_a_U_and_the_port_runs_at_it(string target)
    {
        var chip = ChipSimulators.Get(target);
        var rx = chip.Pins.Uart0!.Value.Rx;

        var run = await RunAsync(chip, "UartDetectBaud", $$"""
            Uart.Open(0, UartTx, UartRx, 9600);
            for (var i = 0; i < {{Speeds.Length}}; i++)
            {
                var baud = Uart.DetectBaud(0, 50000);
                Uart.WriteByte(0, (byte)(baud >> 24));
                Uart.WriteByte(0, (byte)(baud >> 16));
                Uart.WriteByte(0, (byte)(baud >> 8));
                Uart.WriteByte(0, (byte)baud);
            }
            """, new ChipStimulus(10 * Speeds.Length + 15)
            {
                Inputs = [new(rx, true), .. Speeds.SelectMany((speed, i) => Character(rx, 0x55, speed.Sent, 10 * (i + 1)))],
            });

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        AssertFound(run.SerialOf(0), [.. Speeds.Select(speed => speed.Found)], run);
        AssertSpeeds(chip, run.BaudRates[0], [.. Speeds.Select(speed => speed.Sent)], run);
    }

    /// <summary>
    /// On the chip's second port when its adapter gives one (the Pico's UART1, the ESP32's UART2: not the console's), else
    /// on port 0, the speeds written on port 0.
    /// </summary>
    [ChipTheory("uartControl")]
    public async Task A_port_is_detected_closed_and_opened_again(string target)
    {
        var chip = ChipSimulators.Get(target);
        var (port, tx, rx) = chip.Pins.OtherUart ?? (0, chip.Pins.Uart0!.Value.Tx, chip.Pins.Uart0!.Value.Rx);

        var run = await RunAsync(chip, "UartClose", $$"""
            Check.Start();
            Uart.Open(0, UartTx, UartRx, 115200);
            Uart.Open({{port}}, {{tx}}, {{rx}}, 9600);
            for (var i = 0; i < 2; i++)
            {
                var baud = Uart.DetectBaud({{port}}, 50000);
                Uart.WriteByte(0, (byte)(baud >> 24));
                Uart.WriteByte(0, (byte)(baud >> 16));
                Uart.WriteByte(0, (byte)(baud >> 8));
                Uart.WriteByte(0, (byte)baud);
            }

            Uart.Close({{port}});
            Uart.Close({{port}});
            Timing.DelayMilliseconds(5);
            Uart.Open({{port}}, {{tx}}, {{rx}}, 19200);
            Uart.WriteByte({{port}}, (byte)'b');
            while (Uart.Available({{port}}) < 1)
            {
            }

            Check.That(Uart.ReadByte({{port}}) == 'z' && Uart.Available({{port}}) == 0);
            """, new ChipStimulus(60)
            {
                Inputs = [new(rx, true), .. Character(rx, 0x55, 115200, 10), .. Character(rx, 0x55, 45000, 20)],
                Sends = [new(port, "z"u8.ToArray(), 40)],
            });

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        AssertChecks(chip, run, 1);
        var written = run.SerialOf(0);
        AssertFound(port == 0 ? written[..8] : written, [115200, 45000], run);

        // closed: TX an input with no pull (no longer driven), and RX one too then (or one all along: nothing printed)
        var closed = run.Pins.FirstOrDefault(change => change.Pin == tx && change.State == "input");
        Assert.True(closed is not null, $"TX (pin {tx}) never an input with no pull\n{run}");
        var receiving = run.Pins.LastOrDefault(change => change.Pin == rx && change.Milliseconds <= closed.Milliseconds + 0.01);
        Assert.True(receiving is null || receiving.State == "input", $"RX (pin {rx}) {receiving?.State} once closed\n{run}");
    }

    /// <summary>
    /// The edges of <paramref name="value"/> on <paramref name="pin"/> at <paramref name="baud"/> from
    /// <paramref name="atMilliseconds"/> on, as a sender's line carries it (idle high before and after): a start bit,
    /// eight data bits from the lowest, a stop bit; each change of level an input at its time.
    /// </summary>
    internal static IEnumerable<ChipInput> Character(int pin, byte value, int baud, double atMilliseconds)
    {
        var bit = 1000.0 / baud;
        var level = true;
        for (var i = 0; i < 10; i++)
        {
            var high = i != 0 && (i == 9 || ((value >> (i - 1)) & 1) != 0);
            if (high != level)
            {
                yield return new ChipInput(pin, high, atMilliseconds + i * bit);
                level = high;
            }
        }
    }

    /// <summary>
    /// The speeds the program wrote, four bytes each, high byte first, are <paramref name="expected"/>: a standard one
    /// exactly, the others within 2%.
    /// </summary>
    private static void AssertFound(byte[] written, int[] expected, ChipRun run)
    {
        Assert.True(written.Length == 4 * expected.Length, $"{written.Length} bytes written, not {4 * expected.Length}\n{run}");
        for (var i = 0; i < expected.Length; i++)
        {
            var found = (written[4 * i] << 24) | (written[4 * i + 1] << 16) | (written[4 * i + 2] << 8) | written[4 * i + 3];
            AssertIn(found, expected[i] * 0.98, expected[i] * 1.02, $"the speed found for {expected[i]} baud", run);
            if (expected[i] is 9600 or 19200 or 57600 or 115200)
            {
                Assert.True(found == expected[i], $"the speed found for {expected[i]} baud: {found}, not the standard one\n{run}");
            }
        }
    }

    /// <summary>The port ran at each of <paramref name="sent"/>, in order, within the chip's tolerance.</summary>
    private static void AssertSpeeds(ChipSimulator chip, IReadOnlyList<int> rates, int[] sent, ChipRun run)
    {
        var next = 0;
        foreach (var rate in rates)
        {
            if (next < sent.Length && Math.Abs(rate - sent[next]) <= sent[next] * chip.Tolerances.Baud)
            {
                next++;
            }
        }

        Assert.True(next == sent.Length, $"the port's speeds {string.Join(", ", rates)} do not follow {string.Join(", ", sent)}\n{run}");
    }
}
