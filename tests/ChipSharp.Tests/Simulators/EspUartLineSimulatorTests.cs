using System.Globalization;
using ChipSharp.Simulators;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// The serial line control (Uart's frame formats and breaks: docs/hardware/uart.md) on the ESP chips' UARTs as chipsim
/// models them (Esp32/EspUart.cs for the ESP32, the ESP32-S3, the ESP32-C3 and the ESP8266; Esp32c5/Esp32c5Uart.cs for
/// the ESP32-C5 and C6): a port opened at 8E1 sends a break (CONF0's TXD_INV while the port is idle: "UARTn break", then
/// "UARTn break ended, ... us low", at least the 176 us asked) and a byte, then opened again at 7O2 sends another, each
/// format printed once a byte goes out in it, the bytes on the port's line. chipsim computes no parity bit and gives no
/// break to a receiver, so neither is checked. C# built for each board as chipsharp build builds it (the conformance
/// suite's adapters), run in chipsim in process.
/// </summary>
public sealed class EspUartLineSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static string Program(int port, int tx, int rx) => $$"""
        using ChipSharp.Hardware;

        Uart.Open({{port}}, {{tx}}, {{rx}}, 9600, UartParity.Even, 8, UartStopBits.One);
        Timing.DelayMilliseconds(1);
        Uart.SendBreak({{port}}, 176, 12);
        Uart.WriteByte({{port}}, 65);
        Uart.WaitSent({{port}});
        Uart.Open({{port}}, {{tx}}, {{rx}}, 9600, UartParity.Odd, 7, UartStopBits.Two);
        Uart.WriteByte({{port}}, 66);
        Uart.WaitSent({{port}});
        """;

    /// <summary>The RISC-V chips (LLVM's clang): the C3's UART0 (its console is the USB Serial/JTAG port), the C5's and C6's UART0.</summary>
    [PicoTheory]
    [InlineData("esp32c3-supermini", "esp32c3", 0, 21, 20)]
    [InlineData("esp32c5-devkitc", "esp32c5", 0, 11, 12)]
    [InlineData("esp32c6-supermini", "esp32c6", 0, 16, 17)]
    public void A_RISC_V_ESP_chips_UART_sends_its_formats_and_a_break_in_chipsim(string board, string chip, int port, int tx, int rx) =>
        SendsFormatsAndABreak(board, chip, port, tx, rx);

    /// <summary>The Xtensa chips (esp-clang): the ESP32's UART2 and UART1 (through the GPIO matrix), the S3's UART1, the ESP8266's UART0.</summary>
    [XtensaTheory]
    [InlineData("esp32-devkitc", "esp32", 2, 13, 14)]
    [InlineData("esp32-devkitc", "esp32", 1, 17, 16)]
    [InlineData("esp32s3-devkitc", "esp32s3", 1, 17, 18)]
    [InlineData("d1-mini", "esp8266", 0, 1, 3)]
    public void An_Xtensa_ESP_chips_UART_sends_its_formats_and_a_break_in_chipsim(string board, string chip, int port, int tx, int rx) =>
        SendsFormatsAndABreak(board, chip, port, tx, rx);

    private void SendsFormatsAndABreak(string board, string chip, int port, int tx, int rx)
    {
        var adapter = ChipSimulators.Get(board);
        Assert.True(adapter.Missing is null, adapter.Missing);
        var image = adapter.Build(Program(port, tx, rx), $"UartLine{port}", Path.Combine(_scratch, board));

        var run = Simulation.Run(new SimulationOptions { Chip = chip, Image = image, Milliseconds = 60 });

        var name = $"UART{port}";
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
        Assert.Equal([$"{name} format 8E1", $"{name} format 7O2"], run.After($"{name} format "));
        Assert.Equal([65, 66], run.SerialOf(name));
        Assert.Equal([$"{name} break"], run.After($"{name} break").Where(line => line == $"{name} break"));
        var ended = Assert.Single(run.After($"{name} break ended, "));
        var low = double.Parse(ended[$"{name} break ended, ".Length..^" us low".Length], CultureInfo.InvariantCulture);
        Assert.InRange(low, 176, 200);
        // the break before the byte it comes ahead of: its end before the first format, printed as that byte goes out
        Assert.True(run.Times($"{name} break ended")[0] <= run.Times($"{name} format 8E1")[0], run.Output);
        Assert.InRange(run.Times($"{name} break")[0], 1, 3);
    }
}
