using ChipSharp.Tests.Sdcc;
using Xunit.Sdk;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// A test built with SDCC for one Padauk board that ships later (the PMS150C's, wave 2's C2; the PFS173's, C3): skipped,
/// with the reason, on a machine without SDCC and until targets/board/&lt;board&gt;.json is in the repository; then it
/// runs as it is, on the board C2 or C3 adds.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
[AttributeUsage(AttributeTargets.Method)]
public sealed class PadaukBoardFactAttribute : FactAttribute
{
    public PadaukBoardFactAttribute(string board)
    {
        if (SdccInstall.Missing.Value is { } reason)
        {
            Skip = reason;
        }
        else if (!PadaukScratchChips.IsShipped("board", board))
        {
            var piece = board.StartsWith("pms150c", StringComparison.Ordinal) ? "C2 (the PMS150C)" : "C3 (the PFS173)";
            Skip = $"waiting for wave 2's {piece}: targets/board/{board}.json and its chip's files and headers are not in the " +
                "repository yet";
        }
    }
}
