using ChipSharp.Build;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The Blue Pill's CAN (the STM32F103's bxCAN, RM0008 chapter 24, at 0x40006400) in Renode: there is nothing to run it
/// on. Renode 1.17.1's STM32F103 platform (platforms/cpus/stm32f103.repl) has no CAN controller, where its STM32F4 has
/// STMCAN and its STM32H7 the MCAN that H743CanRenodeTests runs FDCAN1 on; ChipSharp adds no model of its own (the
/// machine's gap "can", <see cref="RenodeMachine.BluePill"/>). So the loopback program H743CanRenodeTests runs is built
/// and linked for the Blue Pill (on PB9 and PB8, which both chips have for CAN), not run; this test says when a Renode
/// release brings the controller, and the run can be written.
/// </summary>
public sealed class BluePillCanRenodeTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The loopback program builds for the Blue Pill; Renode's STM32F103 has nothing at bxCAN's address.</summary>
    [RenodeFact]
    public void The_Blue_Pill_s_bxCAN_is_built_and_linked_but_Renode_s_STM32F103_has_no_CAN_to_run_it()
    {
        var dll = Path.Combine(_scratch, "Can.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([H743CanRenodeTests.Program], [PicoBuild.HardwareAssembly], "Can"));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "bluepill",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
        });
        Assert.True(File.Exists(result.OutputPath), result.OutputPath);

        var platform = File.ReadAllLines(Path.Combine(RenodeTools.Folder!, "platforms", "cpus", "stm32f103.repl"));
        Assert.Contains(platform, line => line.StartsWith("i2c1: I2C.", StringComparison.Ordinal)); // the right file
        Assert.DoesNotContain(platform, line => line.Contains(": CAN.", StringComparison.Ordinal)
            || line.Contains("0x40006400", StringComparison.OrdinalIgnoreCase));
        Assert.True(RenodeMachine.BluePill.Gaps.ContainsKey("can"));
    }
}
