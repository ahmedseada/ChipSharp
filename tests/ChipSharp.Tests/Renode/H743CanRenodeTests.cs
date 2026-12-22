using ChipSharp.Build;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// Native CAN on the STM32H743 in Renode's STM32H743, whose FDCAN1 is Renode's MCAN model with the 10 KB message RAM:
/// the controller's loopback at 500 kbit/s (a standard frame, an extended one and a remote one, back in the order sent);
/// at 125 kbit/s the filters, standard 512 to 519 and extended 77777 alone (the frames others need never reach the
/// program), then AcceptAll; the bus error-active all along.
/// </summary>
public sealed class H743CanRenodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The loopback program (BluePillCanRenodeTests builds it for the Blue Pill, whose Renode has no CAN).</summary>
    internal const string Program = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Can.Open(0, 25, 24, 500_000, CanMode.Loopback);          // FDCAN1: TX PB9, RX PB8
                Console.WriteLine($"sent {Can.Send(0, 291, 1, 2, 3)} {Can.SendExtended(0, 77_777, 4, 5)} " +
                    $"{Can.Send(0, new CanFrame(85) { Remote = true, Length = 2 })}");
                Received();

                Can.Close(0);
                Can.Open(0, 25, 24, 125_000, CanMode.Loopback);
                Can.Filter(0, 0, 512, 2040);                             // 512 to 519
                Can.FilterExtended(0, 1, 77_777, CanFrame.MaxExtendedId);
                Can.Send(0, 511, 1);
                Can.Send(0, 512, 2);
                Can.Send(0, 519, 3);
                Can.Send(0, 520, 4);
                Can.SendExtended(0, 77_777, 5);
                Can.SendExtended(0, 77_778, 6);
                Can.SendExtended(0, 512, 7);                             // an extended 512: no standard filter's
                Received();

                Can.AcceptAll(0);
                Can.Send(0, 7, 8);
                Can.SendExtended(0, 77_778, 9);
                Received();
                Console.WriteLine($"state {(int)Can.State(0)} errors {Can.TransmitErrors(0)} {Can.ReceiveErrors(0)} lost {Can.Lost(0)}");
                Can.Close(0);
            }

            static void Received()
            {
                Timing.DelayMilliseconds(20);
                Console.WriteLine($"available {Can.Available(0)}");
                while (Can.Receive(0, out var frame))
                {
                    Console.WriteLine($"{frame.Id} {(frame.Extended ? "ext" : "std")}{(frame.Remote ? " remote" : "")} " +
                        $"{frame.Length} {(frame.Remote ? 0 : frame.Data[0])}");
                }
            }
        }
        """;

    [RenodeFact]
    [RunsLong]
    public async Task FDCAN1_receives_its_own_frames_in_loopback_through_its_filters()
    {
        var folder = Path.Combine(_scratch, "can");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Can.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([Program], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Can"));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "weact-h743",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });

        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.H743, result.OutputPath, 2000),
            Path.Combine(_scratch, "renode"));
        output.WriteLine(run.ToString());

        Assert.True(run.Stop == RenodeStop.Finished, run.ToString());
        Assert.Equal(
            [
                "sent True True True",
                "available 3",
                "291 std 3 1",
                "77777 ext 2 4",
                "85 std remote 2 0",
                "available 3",
                "512 std 1 2",
                "519 std 1 3",
                "77777 ext 1 5",
                "available 2",
                "7 std 1 8",
                "77778 ext 1 9",
                "state 0 errors 0 0 lost 0",
            ],
            run.Text().Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }
}
