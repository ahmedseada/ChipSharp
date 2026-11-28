using System.Globalization;
using ChipSharp.Live;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Live;

/// <summary>
/// The live loader on the Uno, in avr8js (tools/avr-sim): the program is kept in the ATmega328P's EEPROM (the flash is
/// for the boot loader's section to write) and run from a copy in RAM.
/// </summary>
public sealed class UnoLiveTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task An_upload_goes_into_the_EEPROM_and_runs_in_place_of_the_built_in_program()
    {
        var firmware = LiveFirmware.Uno(_scratch, LiveImages.Text("built-in"));

        var run = await Run(firmware, 2500, LiveImages.Upload(LiveImages.Text("uploaded to the Uno"), 64));

        var (frames, text) = LiveImages.Split(run.Usart0);
        Assert.True(run.ExitCode == 0, run.ToString());
        // hello, begin, two writes (135 bytes), verify, run
        Assert.Equal("i#1 a#2 a#3 a#4 a#5 a#6 a#7", LiveImages.Answers(frames));
        var info = LiveInfo.Parse(frames[0].Payload)!;
        Assert.Equal((LiveStoreKind.Eeprom, 64, 500u, LiveProgramSource.BuiltIn), (info.Store, info.MaxWrite, info.Capacity, info.Source));
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("built-in", lines[0]);
        Assert.Equal("uploaded to the Uno", lines[^1]);
    }

    [AvrSimulatorFact]
    public async Task An_image_the_firmware_cannot_run_is_refused_and_the_program_before_runs_on()
    {
        var firmware = LiveFirmware.Uno(_scratch, LiveImages.Text("built-in"));

        // compiled for ABI 2: verify refuses it (the ABI, and the image's ABI version in the nak's number)
        var run = await Run(firmware, 1500, LiveImages.Upload(LiveImages.Text("for other firmware", abi: 2), 64, run: false));

        var (frames, text) = LiveImages.Split(run.Usart0);
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("i#1 a#2 a#3 a#4 a#5 n#6(11)", LiveImages.Answers(frames));
        var nak = LiveNak.Parse(frames[^1].Payload)!;
        Assert.Equal(LiveNak.RefusedAbi | (2u << 16), nak.Number);
        Assert.Contains("ABI version 2", nak.Describe(), StringComparison.Ordinal);
        Assert.DoesNotContain("for other firmware", text, StringComparison.Ordinal);
        Assert.EndsWith("built-in\r\n", text, StringComparison.Ordinal);
    }

    [AvrSimulatorFact]
    public async Task The_EEPROM_keeps_the_uploaded_program_for_the_next_start()
    {
        var firmware = LiveFirmware.Uno(_scratch);
        var eeprom = Path.Combine(_scratch, "eeprom.bin");

        var first = await Run(firmware, 2000, LiveImages.Upload(LiveImages.Text("kept in EEPROM"), 64), eeprom);
        var second = await Run(firmware, 100, [], eeprom);

        Assert.True(first.ExitCode == 0, first.ToString());
        Assert.StartsWith("no program\r\n", LiveImages.Split(first.Usart0).Text, StringComparison.Ordinal);
        Assert.StartsWith("kept in EEPROM\r\n", LiveImages.Split(second.Usart0).Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Runs the firmware with <paramref name="frames"/> sent on USART0 from 100 ms on, one every 250 ms (an EEPROM write of
    /// 64 bytes takes 230 ms).
    /// </summary>
    private async Task<AvrSimulatorRun> Run(string firmware, int milliseconds, IReadOnlyList<byte[]> frames, string? eeprom = null)
    {
        var options = new List<string>();
        for (var i = 0; i < frames.Count; i++)
        {
            var file = Path.Combine(_scratch, string.Create(CultureInfo.InvariantCulture, $"frame{i}.bin"));
            await File.WriteAllBytesAsync(file, frames[i]);
            options.AddRange(["--send-file", string.Create(CultureInfo.InvariantCulture, $"{file}@{100 + 250 * i}ms")]);
        }

        if (eeprom is not null)
        {
            options.AddRange(["--eeprom-file", eeprom]);
        }

        return await AvrSimulator.RunAsync(firmware, milliseconds, [.. options]);
    }
}
