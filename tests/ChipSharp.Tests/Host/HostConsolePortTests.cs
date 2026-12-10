using System.Diagnostics;
using ChipSharp.Build;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Host;

/// <summary>
/// ChipSharp.Hardware.ConsolePort on the PC (the targets host and host-c): standard output and standard input as raw
/// bytes. Another program pipes every byte value in, "\r", "\n", 0x00 and 0xFF among them; the program echoes them as
/// they come (Read never waits: from a pipe, what is there), byte for byte, with no "\r" added to a "\n"; then it fails on
/// purpose, and its message goes to standard error, as every failure's on the PC, not into the bytes.
/// </summary>
public sealed class HostConsolePortTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private const string Echo = """
        using System;
        using ChipSharp.Hardware;

        ConsolePort.Open();
        ConsolePort.Write("ok"u8);
        Span<byte> buffer = stackalloc byte[48];
        var total = 0;
        while (total < 300)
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

    [HostFact]
    public void The_PCs_standard_output_and_input_carry_every_byte_as_it_is_and_a_failure_goes_to_standard_error()
    {
        foreach (var target in new[] { "host", "host-c" })
        {
            var folder = Path.Combine(_scratch, target);
            Directory.CreateDirectory(folder);
            var dll = Path.Combine(folder, "Echo.dll");
            File.WriteAllBytes(dll, CSharpCompiler.Compile([Echo], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Echo"));
            var exe = ChipSharpBuilder.Build(dll, new BuildOptions
            {
                Target = target,
                TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
                OutputFolder = Path.Combine(folder, "out"),
            }).OutputPath;

            var (output, error, exitCode) = Run(exe, ConsolePortConformanceTests.Bytes);

            Assert.Equal(1, exitCode);
            Assert.Equal([.. "ok"u8, .. ConsolePortConformanceTests.Bytes], output);
            Assert.Equal("Unhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array.\r\n",
                error);
        }
    }

    /// <summary>Runs <paramref name="exe"/> with <paramref name="input"/> on a pipe into it: its output's bytes, its errors' text, its exit code.</summary>
    private static (byte[] Output, string Error, int ExitCode) Run(string exe, byte[] input)
    {
        using var process = Process.Start(new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        var error = process.StandardError.ReadToEndAsync();
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        process.StandardInput.BaseStream.Write(input);
        process.StandardInput.Close();
        Assert.True(process.WaitForExit(30_000), $"{exe} still runs after 30 s");
        copy.Wait();
        return (output.ToArray(), error.Result, process.ExitCode);
    }
}
