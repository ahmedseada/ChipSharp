using ChipSharp.Simulators;
using ChipSharp.Tests.Simulators;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The WEMOS D1 Mini (d1-mini, the ESP8266), in ChipSharp's own simulator (chipsim's "esp8266", in process), which boots
/// the flash image the build writes (Name.bin, from flash offset 0) as the ROM does: for the storage case, whose program
/// calls the ROM's flash functions (SPIRead, SPIWrite, SPIEraseSector) with the cache off, from IRAM, and finds its area
/// after the code to the end of the 4 MB flash. Its other cases are the D1 Mini's own tests (Esp8266ChipsimTests), which
/// came with the chip; this slot is the storage case's. The console is UART0 (GPIO1 TX, GPIO3 RX), port 0.
/// </summary>
internal sealed class Esp8266ChipSimulator() : ChipSimulator("d1-mini")
{
    public override string? Missing => XtensaTools.MissingClang.Value;

    /// <summary>The storage case only (<see cref="StorageConformanceTests"/>).</summary>
    public override bool Runs(string test) =>
        test == nameof(StorageConformanceTests.Storage_erases_writes_reads_back_and_refuses_a_write_over_flash_not_erased);

    // the board's pins (D0, D4, D3, D8 and RX; I2C on D2 and D1, SPI on D5, D7 and D6, the board's usual ones): eleven
    // pins, one short of UART0's two besides, which the console has; the storage case uses none of them
    public override ChipPins Pins { get; } = new(Output: 16, Second: 2, Pass: 0, Fail: 15, Input: 3)
    {
        I2c0 = (4, 5),
        Spi0 = (14, 13, 12),
    };

    // the CPU at 52 MHz
    public override ChipTolerances Tolerances { get; } = new(DelaySlackMilliseconds: 0.020, LatencyMilliseconds: 0.020,
        ClockMilliseconds: 0.020);

    public override Task<ChipRun> RunAsync(string image, ChipStimulus stimulus)
    {
        return Task.Run(() =>
        {
            var result = Simulation.Run(new SimulationOptions
            {
                Chip = "esp8266",
                Image = image,
                Milliseconds = stimulus.Milliseconds,
                Sends = [.. stimulus.Sends.Select(send => send.Port == 0
                    ? new SerialSend(send.Bytes, send.AtMilliseconds, "UART0")
                    : throw new NotSupportedException($"the D1 Mini's adapter has no serial port {send.Port}."))],
            });
            return new ChipRun
            {
                Stop = result.ExitCode == 3 ? ChipStop.Failed
                    : result.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal) ? ChipStop.Finished
                    : ChipStop.TimeUp,
                Pins = [],
                Serial = new Dictionary<int, byte[]> { [0] = result.SerialOf("UART0") },
                BaudRates = new Dictionary<int, IReadOnlyList<int>>(),
                Bus = [],
                Pwm = [],
                Output = result.ToString(),
            };
        });
    }
}
