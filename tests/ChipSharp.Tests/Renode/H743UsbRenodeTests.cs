using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Stm32h743;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The WeAct H743's console on its own USB port (the board "weact-h743-usb") in Renode's STM32H743, whose usb2 is Renode's
/// model of the DWC2 core, with Renode's USB host terminal on it (<see cref="RenodeMachine.H743Usb"/>): the terminal
/// enumerates the device the program makes (SET_ADDRESS, SET_CONFIGURATION, the configuration's descriptors), opens the
/// CDC port (DTR on) and moves bytes on the bulk endpoints. The example's prompt answers Enter, on and status, what it
/// wrote before the port was open is dropped, and ConsolePort echoes what the PC sends. Renode's terminal never sends
/// SET_LINE_CODING, so the 1200-baud touch is not run here (BlackPillUsbConsoleTests and H743UsbConsoleTests check its
/// code).
/// </summary>
public sealed class H743UsbRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 67; // PE3, lit while high

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// The terminal opens the port about 2 s into the run (Renode's host waits 1 s before it resets the bus and 1 s more
    /// before the first SETUP); the prompt the program wrote before is dropped. Enter gives the list, on lights the LED,
    /// status says so; each char typed comes back first.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_USB_prompt_is_enumerated_and_answers_Enter_on_and_status()
    {
        var built = await H743ExampleTests.BuildAsync("h743-usb-serial", _scratch);
        output.WriteLine(built.ToString());
        var run = await RunAsync(built.Elf, 3700, [Typed("\r", 3000), Typed("on\r", 3200), Typed("status\r", 3400)]);

        Assert.Equal(
            "\r\nChipSharp on a WeAct H743, over USB. Commands: on, off, status\r\n" +
            "> on\r\nLED on\r\n" +
            "> status\r\nLED on, 2 commands\r\n" +
            "> ",
            run.Text());
        var led = run.Pins.Where(p => p.Pin == Led && p.State is "low" or "high").ToList();
        Assert.Equal("high", led[^1].State);
        Assert.InRange(led[^1].Milliseconds, 3200, 3300);
    }

    /// <summary>
    /// A program that owns the port (ConsolePort): it waits until the PC has it open (Connected), says so, then sends
    /// back each byte that comes, as raw bytes.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task ConsolePort_on_the_USB_port_sees_the_PC_open_it_and_echoes_what_comes()
    {
        var elf = Build("weact-h743-usb", "Echo", EchoProgram, _scratch);
        var run = await RunAsync(elf, 3500, [Typed("hello", 3000), Typed(" world", 3200)]);

        Assert.Equal("open\r\nhello world", run.Text());
    }

    /// <summary>The ConsolePort program both USB boards' tests run.</summary>
    internal const string EchoProgram = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                ConsolePort.Open();
                while (!ConsolePort.Connected())
                {
                    Timing.DelayMilliseconds(1);
                }

                ConsolePort.Write("open\r\n"u8);
                Span<byte> buffer = stackalloc byte[16];
                while (true)
                {
                    var count = ConsolePort.Read(buffer);
                    if (count > 0)
                    {
                        ConsolePort.Write(buffer[..count]);
                    }
                    else
                    {
                        Timing.DelayMilliseconds(1);
                    }
                }
            }
        }
        """;

    /// <summary>A program built as chipsharp build builds it for <paramref name="board"/>: its .elf.</summary>
    internal static string Build(string board, string name, string source, string scratch)
    {
        var folder = Path.Combine(scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }

    internal static RenodeSend Typed(string text, double at) => new(0, Encoding.ASCII.GetBytes(text), at);

    private async Task<RenodeResult> RunAsync(string elf, double milliseconds, IReadOnlyList<RenodeSend> sends)
    {
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.H743Usb, elf, milliseconds) { Sends = sends },
            Path.Combine(_scratch, Path.GetFileNameWithoutExtension(elf), "renode"));
        output.WriteLine(run.ToString());
        return run;
    }
}
