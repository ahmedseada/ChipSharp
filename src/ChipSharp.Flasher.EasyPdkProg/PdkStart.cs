using System.Collections.Concurrent;
using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.EasyPdkProg;

/// <summary>
/// <c>chipsharp start -t &lt;padauk board&gt;</c>: the chip in the programmer's socket runs, as easypdkprog's <c>start</c>
/// runs it (easypdkprog.c, its 's' command; fpdkcom.c's FPDKCOM_IC_StartExecution): 'X' with its VDD (5.0 V unless
/// given, easypdkprog's own run VDD; never above the chip's datasheet's operating voltage, its target's
/// "programming.run"), then what the chip's serial port sends, from the programmer's 'D' frames, goes to the output, and
/// what is typed goes to the chip in 'D' frames, until the run is cancelled (Ctrl+C). Then 'Q', on a cancel and on any
/// failure alike, so that the supplies always end off.
/// </summary>
public static class PdkStart
{
    /// <summary>easypdkprog's own run VDD (easypdkprog.c: runvdd 5.0), when --vdd is not given.</summary>
    public const int DefaultMillivolts = 5000;

    /// <summary>The flashers whose boards are Padauk chips in a programmer's socket.</summary>
    public static bool IsPadaukBoard(TargetDescription target) =>
        target.Flasher is EasyPdkClientFlasher.FlasherName or EasyPdkProgFlasher.ToolId;

    /// <summary>
    /// --vdd (volts, e.g. "4.5") in millivolts, checked against <paramref name="chip"/>'s operating voltage; easypdkprog's
    /// 5.0 V when not given (and the chip allows it). An error that says the chip's range when it is outside it.
    /// </summary>
    public static int Millivolts(PdkProgramming chip, string? vdd, string board)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (chip.RunMaxMillivolts == 0)
        {
            throw new ChipSharpException($"Target '{board}': its chip's \"programming\" says no VDD to run at (\"run\": " +
                "{ \"maxVdd\": volts }, its datasheet's operating voltage), so chipsharp start cannot run it.");
        }

        string Volts(int millivolts) => (millivolts / 1000.0).ToString("0.0#", CultureInfo.InvariantCulture) + " V";
        var range = chip.RunMinMillivolts > 0
            ? $"{Volts(chip.RunMinMillivolts)} to {Volts(chip.RunMaxMillivolts)}"
            : $"up to {Volts(chip.RunMaxMillivolts)}";
        var source = chip.RunMinMillivolts > 0
            ? "its datasheet's operating voltage, the target's \"programming.run\""
            : "no datasheet range is known here: easypdkprog's own run VDD, the target's \"programming.run\"";
        int millivolts;
        if (string.IsNullOrWhiteSpace(vdd))
        {
            millivolts = Math.Min(DefaultMillivolts, chip.RunMaxMillivolts);
        }
        else if (double.TryParse(vdd.Trim().TrimEnd('V', 'v'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                     out var volts) && volts is > 0 and < 20)
        {
            millivolts = (int)Math.Round(volts * 1000);
        }
        else
        {
            throw new ChipSharpException($"--vdd {vdd}: the supply the {chip.Ic} runs at, in volts, e.g. --vdd 3.3 ({range}).");
        }

        return millivolts <= chip.RunMaxMillivolts && millivolts >= chip.RunMinMillivolts
            ? millivolts
            : throw new ChipSharpException($"--vdd {vdd}: the {chip.Ic} runs at {range} ({source}); outside it the chip may be " +
                "damaged or not run. Nothing was started.");
    }

    /// <summary>
    /// Runs the chip in the socket of the programmer on <paramref name="link"/> at <paramref name="millivolts"/>, its
    /// serial port's bytes to <paramref name="output"/>, the bytes <paramref name="input"/> gives to it, until
    /// <paramref name="cancellation"/>; 'Q' at the end whatever happened. <paramref name="say"/> gets the lines about it.
    /// </summary>
    public static void Run(IEasyPdkLink link, PdkProgramming chip, int millivolts, Stream output, Stream? input,
        Action<string> say, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(say);
        var session = new EasyPdkSession(link);
        var where = session.Where;
        var volts = (millivolts / 1000.0).ToString("0.0#", CultureInfo.InvariantCulture);
        var typed = new ConcurrentQueue<byte[]>();
        try
        {
            var version = session.Version();
            say($"{where}: {(version.IsPdkSharp ? "PdkSharp programmer" : "an Easy PDK programmer")} ({version.Text})");
            if (!session.StartRunning(millivolts))
            {
                throw new ChipSharpException($"The programmer on {where} refused to run the chip at {volts} V (it answered 'X' " +
                    "with an error frame): is a chip in its socket, and its +15 V there?");
            }

            say($"{where}: the {chip.Ic} runs in the programmer's socket at VDD {volts} V; its serial port follows (the " +
                "programmer finds its speed from the chip's first 'U'), and what you type goes to it. Ctrl+C stops it and " +
                "switches the supplies off.");
            if (input is not null)
            {
                var reader = new Thread(() =>
                {
                    var buffer = new byte[256];
                    try
                    {
                        int count;
                        while (!cancellation.IsCancellationRequested && (count = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            typed.Enqueue(buffer[..count]);
                        }
                    }
                    catch (Exception e) when (e is IOException or ObjectDisposedException)
                    {
                        // the input closed: nothing more to send
                    }
                })
                { IsBackground = true, Name = "chipsharp start input" };
                reader.Start();
            }

            while (!cancellation.IsCancellationRequested)
            {
                var received = session.ReceiveRunning(TimeSpan.FromMilliseconds(50));
                if (received.Length > 0)
                {
                    output.Write(received);
                    output.Flush();
                }

                while (typed.TryDequeue(out var bytes))
                {
                    session.SendRunning(bytes);
                }
            }
        }
        finally
        {
            // everything off, whatever ended the run
            say(session.Stop()
                ? $"{where}: the {chip.Ic} stopped; the supplies are off"
                : $"{where}: the programmer did not answer 'Q' (everything off): unplug it before you take the chip out");
        }
    }
}
