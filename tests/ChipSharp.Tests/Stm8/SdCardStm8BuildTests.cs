using ChipSharp.Abstractions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Stm8;

/// <summary>
/// SdCard does not fit the blue STM8S103 board: its 32-bit block numbers and sizes take SDCC's STM8 code far past the
/// chip's 8 KB of flash. The build says so, in its own words, rather than make an image that is not there.
/// </summary>
public sealed class SdCardStm8BuildTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SdccFact]
    public void On_the_STM8S103_it_does_not_fit_and_the_build_says_so()
    {
        var error = Assert.Throws<ChipSharpException>(() =>
            SdCardPrograms.Build(_scratch, "SdCardStm8", SdCardPrograms.Card(SdCardPrograms.Stm8), "stm8s103-board"));

        Assert.Matches(@"^SdCardStm8 does not fit in target 'stm8s103-board': its code, constants and the starting values " +
            @"of its variables need [0-9.]+ KB of flash, [0-9.]+ KB more than the target's 8 KB", error.Message);
    }
}
