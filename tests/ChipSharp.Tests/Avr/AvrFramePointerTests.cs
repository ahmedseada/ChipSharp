using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using static ChipSharp.Tests.Llvm.LlvmSamples;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The AVR frame pointer fault fixed in c7734e10 (r/avr-old-workarounds, merged as 564b18bc). A function that makes a call
/// with arguments on the stack gets a byte of stack, so that LLVM sets the room of its calls up once, in the prologue,
/// through Y (LlvmAvrCalls). Since 1f0e8d2a a function that copies big structs checks the stack before its slots, and the
/// byte was made after that check: not in LLVM's entry block, so no place in the frame, and LLVM set the stack up call by
/// call again, through Z, where an argument was. The byte is made with the others now, its store after the check; the
/// random programs that were wrong print what .NET prints, and the build that stopped on a lost product goes through.
/// </summary>
public sealed class AvrFramePointerTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A method that copies a struct of 40 bytes and calls one that takes arguments on the stack (47609712495669 for 19509
    /// before), two generated programs of structs and products that were wrong, and a tree walk 59 levels deep whose helper
    /// has a loop and many variables, every one of its 59 lines.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData("Late1")]
    [InlineData("Shp38")]
    [InlineData("Shp354")]
    [InlineData("Rec1")]
    public async Task Programs_that_copy_big_structs_and_pass_arguments_on_the_stack_print_what_dotnet_prints(string name)
    {
        var source = name switch
        {
            "Late1" => AvrProductPrograms.Late1,
            "Shp38" => AvrProductPrograms.Shp38,
            "Shp354" => AvrProductPrograms.Shp354,
            _ => AvrProductPrograms.Rec1,
        };
        var assembly = AvrFixRuns.Compile(source, name);
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, name, Path.Combine(_scratch, "dotnet"));
        var program = UnoBuild.Build(assembly, name, Path.Combine(_scratch, "uno"));

        var run = await AvrSimulator.RunAsync(program.Hex, 120_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(dotnet.Text, AvrFixRuns.Text(run.Usart0));
        if (name == "Rec1")
        {
            Assert.Equal(59, run.Usart0Lines.Count);
        }
        else if (name == "Late1")
        {
            Assert.StartsWith("19509\r\n", AvrFixRuns.Text(run.Usart0), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Main of that program copies big structs and calls with arguments on the stack: its byte of stack is made in the first
    /// block, with the slots, before the stack pointer is read for the check; its store, which writes to the stack, comes
    /// after the check, in the block that clears the slots.
    /// </summary>
    [Fact]
    public void The_byte_that_gives_a_function_its_frame_pointer_is_in_the_entry_block_and_written_after_the_check()
    {
        var main = Define(AvrBigStructTests.Ll(AvrProductPrograms.Late1, UnoBuild.Target), "Program_Main");

        var lines = main.Split('\n');
        Assert.Equal("allocas:", lines[1]);
        var entry = lines.Skip(2).TakeWhile(line => line.StartsWith("  ", StringComparison.Ordinal)).ToList();
        Assert.Equal("slots:", lines[2 + entry.Count + 1]);
        var frame = entry.IndexOf("  %avr.frame = alloca i8, align 1");
        var check = entry.IndexOf("  %stack.pointer = call ptr @llvm.stacksave.p0()");
        Assert.True(frame >= 0 && frame < check, main);
        Assert.DoesNotContain(entry, line => line.Contains("store volatile i8 0, ptr %avr.frame", StringComparison.Ordinal));
        var slots = lines.Skip(2 + entry.Count + 2).TakeWhile(line => line.StartsWith("  ", StringComparison.Ordinal));
        Assert.Contains("  store volatile i8 0, ptr %avr.frame, align 1", slots);
    }
}
