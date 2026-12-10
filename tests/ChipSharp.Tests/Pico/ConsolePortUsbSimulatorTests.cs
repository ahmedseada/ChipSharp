using System.Text;
using ChipSharp.Build;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Rp2350;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Hardware.ConsolePort on the boards whose console is a USB CDC serial port, ChipSharp's own: pico-usb
/// (rp2040js), rp2350-zero-usb (rp2350js), both with tools/rp2040-sim's USB host, and promicro (avr8js with
/// tools/avr-sim's). The PC opens the port; the program waits for that (Connected), writes "ok", and is busy for 100 ms
/// while the PC sends 600 bytes (every byte value, "\r", "\n", 0x00 and 0xFF among them), more than the receive buffer
/// holds: the PC's packets wait (NAK) and none is lost. Then it echoes all of them as they come, flushes, and fails on
/// purpose: the PC reads "ok" and the 600 bytes, byte for byte, and not a byte of the failure's message.
/// </summary>
public sealed class ConsolePortUsbSimulatorTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The bytes the PC sends: the conformance suite's 300, twice.</summary>
    internal static readonly byte[] Sent = [.. ConsolePortConformanceTests.Bytes, .. ConsolePortConformanceTests.Bytes];

    internal const string Echo = """
        using System;
        using ChipSharp.Hardware;

        ConsolePort.Open();
        while (!ConsolePort.Connected())
        {
        }

        ConsolePort.Write("ok"u8);
        Timing.DelayMilliseconds(100);
        Span<byte> buffer = stackalloc byte[48];
        var total = 0;
        while (total < 600)
        {
            var count = ConsolePort.Read(buffer);
            ConsolePort.Write(buffer[..count]);
            total += count;
        }

        ConsolePort.Flush();
        var values = new int[2];
        values[Program.Index] = 1;

        partial class Program
        {
            static int Index = 2;
        }
        """;

    /// <summary>The 600 bytes as the simulators' --usb-send takes them, each as \xHH, sent from 150 ms on.</summary>
    private static string Send => string.Concat(Sent.Select(b => $"\\x{b:x2}")) + "@150ms";

    [SimulatorFact]
    public async Task The_Picos_USB_port_carries_every_byte_both_ways_loses_none_while_busy_and_no_failure_text()
    {
        var folder = Path.Combine(_scratch, "pico");
        var uf2 = PicoUsbSimulatorTests.BuildUf2(Echo, "Echo", folder, Targets.Load("pico-usb"), new Rp2040Runtime());
        var file = Path.Combine(folder, "usb.bin");

        var run = await Rp2040Simulator.RunAsync(uf2, 600, "--usb-send", Send, "--usb-file", file);

        Assert.True(run.ExitCode == 3, run.ToString()); // the failure's breakpoint
        Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
        Assert.Equal([.. "ok"u8, .. Sent], File.ReadAllBytes(file));
    }

    [Rp2350SimulatorFact]
    public async Task The_RP2350_Zeros_USB_port_carries_every_byte_both_ways_loses_none_while_busy_and_no_failure_text()
    {
        var folder = Path.Combine(_scratch, "rp2350");
        var uf2 = PicoUsbSimulatorTests.BuildUf2(Echo, "Echo", folder, Targets.Load("rp2350-zero-usb"), new Rp2350Runtime());
        var file = Path.Combine(folder, "usb.bin");

        var run = await Rp2350Simulator.RunAsync(uf2, 600, "--usb-send", Send, "--usb-file", file);

        Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
        Assert.Equal([.. "ok"u8, .. Sent], File.ReadAllBytes(file));
    }

    [AvrSimulatorFact]
    public async Task The_Pro_Micros_USB_port_carries_every_byte_both_ways_loses_none_while_busy_and_no_failure_text()
    {
        var folder = Path.Combine(_scratch, "promicro");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Echo.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([Echo], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Echo"));
        var hex = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "promicro",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
        var file = Path.Combine(folder, "usb.bin");

        var run = await ProMicroSimulatorTests.RunAsync(hex, 600, "--usb-send", Send, "--usb-file", file);

        Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
        Assert.Equal([.. "ok"u8, .. Sent], File.ReadAllBytes(file));
        Assert.DoesNotContain("Unhandled", Encoding.ASCII.GetString(File.ReadAllBytes(file)), StringComparison.Ordinal);
    }
}
