using ChipSharp.Abstractions;

namespace ChipSharp.Frontend.Analysis;

internal sealed partial record Unsupported
{
    /// <summary>
    /// A method that may call itself, directly or through others, on a Padauk target built with ChipSharp's own back end,
    /// which gives every method fixed cells in RAM and so cannot run one twice at once (docs/contributing/padauk-backend.md).
    /// </summary>
    public static Unsupported PadaukOwnRecursion(string target) => Rule(
        $"A method that calls itself, directly or through others, is not built yet by ChipSharp's own Padauk back end " +
        $"(the target '{target}' builds with it: \"{PadaukBackends.Key}\" or {PadaukBackends.Option} {PadaukBackends.Own})",
        "Write it as a loop, or " + Lower(PadaukBackends.SdccHint(target)));

    /// <summary>
    /// A float on a Padauk target built with ChipSharp's own back end, which has no floating point yet (the SDCC route has
    /// ChipSharp's IEEE routines).
    /// </summary>
    public static Unsupported PadaukOwnFloat(string target) => Rule(
        $"float is not built yet by ChipSharp's own Padauk back end (the target '{target}' builds with it: " +
        $"\"{PadaukBackends.Key}\" or {PadaukBackends.Option} {PadaukBackends.Own})",
        "Compute in whole numbers (a value in tenths, for instance), or " + Lower(PadaukBackends.SdccHint(target)));

    private static string Lower(string sentence) => char.ToLowerInvariant(sentence[0]) + sentence[1..];
}
