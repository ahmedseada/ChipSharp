using ChipSharp.Runtime.Padauk;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// Every Padauk board the repository ships: each targets/board/*.json whose chain inherits "pdk14" (pfs154-bare, and
/// each chip's board to come), and their chips, for the tests that hold every Padauk chip to the same rules: a new chip's
/// files are data, and these tests take them without an edit.
/// </summary>
internal static class PadaukBoards
{
    public static TargetLoader Targets { get; } = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The boards' names, sorted.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        .. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => Targets.Load(name).InheritanceChain.Contains(PadaukRuntime.Architecture, StringComparer.Ordinal))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The boards, one case each.</summary>
    public static TheoryData<string> Boards
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var name in Names)
            {
                data.Add(name);
            }

            return data;
        }
    }

    /// <summary>The boards' chips (pfs154, ...), one case each, with a board of each.</summary>
    public static TheoryData<string, string> Chips
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var board in Names.GroupBy(Chip).Select(chip => (Chip: chip.Key, Board: chip.First())))
            {
                data.Add(board.Chip, board.Board);
            }

            return data;
        }
    }

    /// <summary>The chip of <paramref name="board"/>, as chipsim and the chip's files name it.</summary>
    public static string Chip(string board) => PadaukRuntime.ChipName(Targets.Load(board));
}
