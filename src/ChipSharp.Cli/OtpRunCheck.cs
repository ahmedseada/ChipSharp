using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Shared;
using ChipSharp.Simulators;

namespace ChipSharp.Cli;

/// <summary>
/// What <c>chipsharp flash</c> checks before it writes a one-time programmable (OTP) chip, which is written once, for
/// good: that the program runs there. It must fit the chip's program memory (<see cref="OtpProgram.Read"/>: a .dll
/// built for the board fits already, the build checks it; a .hex given as it is may not), and it must run in
/// ChipSharp's simulator of the chip (chipsim's, in this process: <see cref="Simulation.Run"/>) for
/// <see cref="Milliseconds"/> of the chip's time, or to its end, without going wrong: no fatal error (the Padauk runtime's
/// failure stop is the <c>reset</c> instruction, at which chipsim stops), no watchdog reset, no word the image does not
/// fill, nothing the simulator refuses. Otherwise an error says why, and nothing is written. Then the flasher reads the
/// chip and compares it with the program (<see cref="EasyPdkProgFlasher"/>). A flash chip (the PFS154) is not checked
/// here: it is written as before.
/// </summary>
public static class OtpRunCheck
{
    /// <summary>How long the program runs in the simulator, in milliseconds of the chip's time: one second.</summary>
    public const double Milliseconds = 1000;

    /// <summary>
    /// Checks that the program in <paramref name="imagePath"/> runs on <paramref name="board"/>'s chip, when the board's
    /// chip is one-time programmable (<see cref="OtpProgram.IsOneTimeProgrammable"/>), and returns the line that says so.
    /// Null when there is nothing to check here: a flash chip, or a file that is not there or not the board's image
    /// (<see cref="ChipSharpFlasher"/>'s flash says what is wrong with it).
    /// </summary>
    /// <exception cref="ChipSharpException">The program does not fit the chip, or does not run there.</exception>
    public static string? Run(string imagePath, TargetDescription board)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(board);

        var path = Path.GetFullPath(imagePath);
        var image = string.IsNullOrWhiteSpace(board.Image) ? null : "." + DefaultComponents.ImageExtension(board.Image);
        if (!OtpProgram.IsOneTimeProgrammable(board) || !File.Exists(path)
            || (image is not null && !string.Equals(Path.GetExtension(path), image, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        OtpProgram.Read(path, board);
        var name = Path.GetFileName(path);
        const string Once = "is one-time programmable: it is written once, for good, so chipsharp flash writes only a " +
            "program that runs there. Nothing was written.";
        var chip = board.InheritanceChain.FirstOrDefault(Simulation.Chips.ContainsKey)
            ?? throw new ChipSharpException(
                $"ChipSharp's simulator has none of the chips of the {board.Name} ({string.Join(" -> ", board.InheritanceChain)}; " +
                $"chipsim has {string.Join(", ", Simulation.Chips.Keys)}), so chipsharp flash cannot run '{name}' there " +
                $"first. The {board.Name}'s chip {Once}");

        SimulationResult result;
        try
        {
            result = Simulation.Run(new SimulationOptions { Chip = chip, Image = path, Milliseconds = Milliseconds });
        }
        catch (Exception e) when (e is ImageException or UsageException)
        {
            throw new ChipSharpException(
                $"'{name}' is not a program ChipSharp's simulator of the {chip} can run: {e.Message} The {board.Name}'s " +
                $"chip {Once}", e);
        }

        var ms = Milliseconds.ToString(CultureInfo.InvariantCulture);
        if (result.ExitCode != 0)
        {
            throw new ChipSharpException(
                $"'{name}' did not run on ChipSharp's simulator of the {chip}: {result.Chip.StopReason}, after " +
                $"{Time(result.Chip)} of the chip's time (of {ms} ms). The {board.Name}'s chip {Once}" +
                ProgrammerTool.Said("chipsim", result.Output));
        }

        return $"{board.Name}: one-time programmable, so the program ran in ChipSharp's simulator first (chipsim {chip}): " +
            (result.Chip.StopReason is { } stopped
                ? $"{Time(result.Chip)} of the chip's time, to its end ({stopped}), without going wrong"
                : $"{ms} ms of the chip's time without going wrong");
    }

    /// <summary>The chip's time when the run stopped, as chipsim prints it: "0.300 ms".</summary>
    private static string Time(SimulatedChip chip) =>
        (chip.Ticks * 1000.0 / SimulatedChip.TicksPerSecond).ToString("0.000", CultureInfo.InvariantCulture) + " ms";
}
