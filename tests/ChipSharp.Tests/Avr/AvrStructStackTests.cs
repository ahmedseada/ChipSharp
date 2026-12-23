using System.Globalization;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using static ChipSharp.Tests.Llvm.LlvmSamples;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Structs/Large fix (1f0e8d2a, merged as 56f21cae). With structs of 32 bytes or more in memory, the stack check split
/// each function that had one in two and kept the part with the frame out of line: LLVM could no longer remove the copies,
/// and Structs/Large took 1253 bytes of stack and 17 KB of flash, and stopped. Now such a function is one, may be inlined,
/// and compares the stack pointer its frame gave it, at both ends (a pointer that went past 0 is caught too), then jumps to
/// the message (a call would push its return address over a static field); the zero of such a struct is llvm.memset. So
/// Structs/Large fits again, and a struct too big for the stack stops the program with "Stack overflow." and the static
/// fields below the stack as they were.
/// </summary>
public sealed class AvrStructStackTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Structs/Large (two static structs of 328 bytes, cleared, copied through refs, passed and returned) prints what .NET
    /// prints, its stack's deepest point under 200 bytes below its top (155 since struct-copy-barrier, chipsim's lowest
    /// stack pointer, the start-up's and the console's included) and its flash under 6 KB (5.1).
    /// </summary>
    [AvrSimulatorFact]
    public async Task Structs_Large_prints_what_dotnet_prints_in_under_200_bytes_of_stack_and_6_KB_of_flash()
    {
        var assembly = AvrFixRuns.Compile(StructPrograms.Large, "Large");
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, "Large", Path.Combine(_scratch, "dotnet"));
        var program = UnoBuild.Build(assembly, "Large", Path.Combine(_scratch, "uno"));
        var profile = Path.Combine(_scratch, "profile.json");

        var run = AvrFixRuns.RunUno(program.Hex, 120_000, profile);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(dotnet.Text, run.Text);
        var top = AvrFixRuns.DataAddress(program.Elf, "__chipsharp_stack_top");
        var stack = top - 1 - AvrFixRuns.LowestStackPointer(profile);
        Assert.InRange(stack, 1L, 199L);
        Assert.InRange(program.Memory.Code!.Used, 1UL, (6UL * 1024) - 1);
    }

    /// <summary>
    /// A struct of 420 bytes made zero, passed and returned: right, in under 5 KB of flash (54 KB of copies before).
    /// </summary>
    [AvrSimulatorFact]
    public async Task A_struct_of_420_bytes_made_zero_passed_and_returned_takes_under_5_KB_of_flash()
    {
        var assembly = AvrFixRuns.Compile(AvrStructPrograms.PassedAndReturned420, "Big420");
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, "Big420", Path.Combine(_scratch, "dotnet"));
        var program = UnoBuild.Build(assembly, "Big420", Path.Combine(_scratch, "uno"));

        var run = await AvrSimulator.RunAsync(program.Hex, 120_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(dotnet.Text, AvrFixRuns.Text(run.Usart0));
        Assert.InRange(program.Memory.Code!.Used, 1UL, (5UL * 1024) - 1);
    }

    /// <summary>
    /// Two structs too big for the Uno's stack, by value, below a static field of 300 bytes at the bottom of the RAM: in
    /// Main, whose own check stops it before it has done anything, so the field is still all zero; and in a method that
    /// Main calls once it has filled the field and said "start", so the field holds its pattern. Each time "Stack overflow."
    /// and a stop at BREAK, and the field as it was: nothing below the stack was written, not even the return address a call
    /// to the message would push. Main's frame of two structs of 900 bytes, and the method's of 450 (its frame holds four
    /// copies), take the stack pointer down into the field before the check, as chipsim's lowest stack pointer shows; two of
    /// 1200 bytes each, more than the RAM of 2 KB, take it past 0 and round to the top, which the check catches too: it stops
    /// the program though the stack pointer never went below the limit.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData(true, 900, false)]
    [InlineData(true, 1200, true)]
    [InlineData(false, 450, false)]
    [InlineData(false, 1200, true)]
    public void On_the_Uno_structs_too_big_for_the_stack_say_Stack_overflow_and_leave_the_static_fields_as_they_were(
        bool inMain, int size, bool pastZero)
    {
        const int Keep = 300;
        var name = (inMain ? "Main" : "Method") + size.ToString(CultureInfo.InvariantCulture);
        var program = UnoBuild.Build(AvrFixRuns.Compile(AvrStructPrograms.Overflow(size, Keep, inMain), name), name,
            Path.Combine(_scratch, name));
        var profile = Path.Combine(_scratch, name + ".profile.json");

        var run = AvrFixRuns.RunUno(program.Hex, 10_000, profile);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Contains("the program hit a breakpoint", run.Stopped);
        Assert.Equal((inMain ? "" : "start\r\n") + "Stack overflow.\r\n", run.Text);
        var keep = AvrFixRuns.DataAddress(program.Elf, "P_Keep");
        Assert.Equal(Enumerable.Range(0, Keep).Select(i => inMain ? (byte)0 : (byte)(i ^ 90)), run.Ram.Skip(keep).Take(Keep));
        var lowest = AvrFixRuns.LowestStackPointer(profile);
        if (pastZero)
        {
            Assert.True(lowest >= AvrFixRuns.DataAddress(program.Elf, "__chipsharp_stack_limit"), $"{lowest}");
        }
        else
        {
            Assert.InRange(lowest, keep, keep + Keep - 1);
        }
    }

    /// <summary>
    /// The same on the ATtiny85 (512 bytes of RAM, a margin of 64), with a static field of 64 bytes, structs of 200 and of
    /// 300 bytes. Its model keeps no profile, so where the stack pointer went is not checked here.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData(true, 200)]
    [InlineData(true, 300)]
    [InlineData(false, 200)]
    [InlineData(false, 300)]
    public void On_the_ATtiny85_structs_too_big_for_the_stack_say_Stack_overflow_and_leave_the_static_fields_as_they_were(
        bool inMain, int size)
    {
        const int Keep = 64;
        var name = (inMain ? "Main" : "Method") + size.ToString(CultureInfo.InvariantCulture);
        var assembly = AvrFixRuns.Compile(AvrStructPrograms.Overflow(size, Keep, inMain), name, hardware: true);
        var hex = AvrFixRuns.BuildFor(assembly, name, "attiny85", Path.Combine(_scratch, name));

        var run = AvrFixRuns.RunAttiny85(hex, 10_000);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Contains("the program hit a breakpoint", run.Stopped);
        Assert.Equal((inMain ? "" : "start\r\n") + "Stack overflow.\r\n", run.Text);
        var keep = AvrFixRuns.DataAddress(Path.ChangeExtension(hex, ".elf"), "P_Keep");
        Assert.Equal(Enumerable.Range(0, Keep).Select(i => inMain ? (byte)0 : (byte)(i ^ 90)), run.Ram.Skip(keep).Take(Keep));
    }

    /// <summary>
    /// Structs/Large's .ll: on the Uno no function is split into one that checks and one with the frame (.frame), the
    /// functions that copy its structs check in their own frame, at both ends, and jump to the message. The Pico's checks are
    /// as they were: below the limit only, and a call.
    /// </summary>
    [Fact]
    public void On_an_avr_a_function_that_copies_big_structs_is_one_and_checks_in_its_own_frame()
    {
        var uno = AvrBigStructTests.Ll(StructPrograms.Large, UnoBuild.Target);
        var pico = AvrBigStructTests.Ll(StructPrograms.Large, LlvmTargets.Pico);

        Assert.DoesNotContain(".frame", uno, StringComparison.Ordinal);
        var twice = Define(uno, "Program_Twice");
        Assert.StartsWith(
            "define internal void @Program_Twice(ptr noalias %result, ptr noalias readonly captures(none) %p.block, " +
            "i32 %p.times) nounwind ",
            twice, StringComparison.Ordinal);
        Assert.DoesNotContain("noinline", twice.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains(Text("""
              %stack.pointer = call ptr @llvm.stacksave.p0()
              %stack.low.below = icmp ult ptr %stack.pointer, @__chipsharp_stack_limit
              %stack.low.above = icmp uge ptr %stack.pointer, @__chipsharp_stack_top
              %stack.low = or i1 %stack.low.below, %stack.low.above
              br i1 %stack.low, label %stack_overflow, label %slots
            """), twice, StringComparison.Ordinal);
        Assert.Contains("  call void asm sideeffect \"jmp chipsharp_stack_overflow\", \"\"()\n  unreachable\n", twice,
            StringComparison.Ordinal);

        Assert.DoesNotContain("%stack.low.above", pico, StringComparison.Ordinal);
        Assert.DoesNotContain("jmp chipsharp_stack_overflow", pico, StringComparison.Ordinal);
        Assert.Contains("  call void @chipsharp_stack_overflow()\n", Define(pico, "Program_Twice"), StringComparison.Ordinal);
    }
}
