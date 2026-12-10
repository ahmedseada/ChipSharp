using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The runtime's part for a program that drives PWM or DAC outputs (ChipSharp.Hardware.Pwm, Dac): one header,
/// src/ChipSharp.Runtime.Shared's chipsharp_outputs_off.h, which declares nothing. A code generator adds it to the code
/// of a module that calls Pwm.Output or Dac.Output (<see cref="UsedBy"/>), for any target, as it adds
/// <see cref="ConsolePortRuntime"/>'s; each architecture's failure stop and fault handlers ask whether it is there
/// (<c>__has_include</c>) and then turn the program's interrupts off and its outputs off first (the chip runtime's
/// <c>chipsharp_outputs_off</c>: every PWM output low, every DAC output at 0 V and off). A program without them is built
/// as before, without it.
/// </summary>
public static class OutputsOffRuntime
{
    /// <summary>The header a chip's runtime looks for.</summary>
    public const string HeaderFileName = "chipsharp_outputs_off.h";

    /// <summary>The runtime functions that make an output, as the TIR names them: Pwm.Output's and Dac.Output's.</summary>
    public static IReadOnlyList<string> OutputFunctions { get; } = ["ChipSharp.Runtime.PwmOutput", "ChipSharp.Runtime.DacOutput"];

    private static readonly Lazy<IReadOnlyList<GeneratedFile>> Read = new(() => [new GeneratedFile(HeaderFileName, Text())]);

    /// <summary>The header, as a build writes it next to the program's code.</summary>
    public static IReadOnlyList<GeneratedFile> Files => Read.Value;

    /// <summary>True when <paramref name="module"/> calls Pwm.Output or Dac.Output (it can drive such an output).</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && OutputFunctions.Contains(function.Name, StringComparer.Ordinal));
    }

    private static string Text()
    {
        using var stream = typeof(OutputsOffRuntime).Assembly.GetManifestResourceStream(HeaderFileName)
            ?? throw new ChipSharpException($"The runtime file '{HeaderFileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
