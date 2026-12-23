using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// What printing the date takes of the Uno's 31.5 KB. A program that prints dates in one format has that format's code
/// only: LLVM must see the format in the function that prints, though that one checks its stack and stays out of line.
/// It once did not, and every format came along (15.9 KB for the first of these). The formats .NET writes from a pattern
/// that a program picks itself need the custom formatter, 7 KB of it.
/// </summary>
public sealed class UnoDateSizeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrTheory]
    [InlineData("Console.WriteLine(DateTime.Now);")]
    [InlineData("Console.WriteLine(DateOnly.FromDateTime(DateTime.Now));")]
    [InlineData("Console.WriteLine(TimeOnly.FromDateTime(DateTime.Now));")]
    [InlineData("Console.WriteLine($\"{DateTime.Now:g}\");")]
    public void A_program_that_prints_the_date_in_one_format_is_under_7_KB(string print)
    {
        var flash = SdCardPrograms.Build(_scratch, "Date", $"using System;\n{print}\n", "uno").Memory.Code!.Used;

        output.WriteLine($"{print} {flash} bytes");
        Assert.InRange(flash, 1ul, 7 * 1024ul);
    }
}
