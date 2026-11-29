using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// The ESP32's peripherals (src/ChipSharp.Runtime.Esp32, wave 2) in Espressif's QEMU, as the check that is not chipsim's:
/// QEMU's esp32 machine models UART0-2 (its -serial 0-2: <see cref="XtensaQemu"/> puts each on a socket), I2C0 and I2C1
/// (with a TMP105 temperature sensor at 0x48 on I2C0: hw/xtensa/esp32.c), SPI0-3 (nothing on SPI2's and SPI3's buses: a
/// transfer completes and reads zeros) and the LEDC's registers (no output: a channel's duty becomes the brightness of an
/// LED of QEMU's, which its trace event led_set_intensity logs in percent of the timer's resolution). It does not model the
/// GPIO matrix, the IO MUX or the ADCs (<see cref="QemuModelTests"/>): the pins are chipsim's to check
/// (Xtensa.Esp32PeripheralTests, the conformance suite's esp32-devkitc cases), and the analog inputs have no check but
/// chipsim's here. Each program is built for esp32-devkitc as <c>chipsharp build</c> builds it, and QEMU loads its ELF.
/// </summary>
public sealed class Esp32PeripheralQemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [QemuFact]
    public async Task Uart1_and_Uart2_send_and_receive_on_QEMUs_serial_ports_and_the_uart_event_runs_for_bytes_that_waited()
    {
        var elf = Build("Uarts", """
            using System;
            using ChipSharp.Hardware;

            Uart.Open(1, tx: 27, rx: 26, baud: 115_200);
            Uart.Open(2, tx: 25, rx: 4, baud: 9600);
            Uart.Write(1, "one\n"u8);
            Uart.Write(2, "two\n"u8);
            Console.WriteLine("ready");
            while (Uart.Available(1) < 3 || Uart.Available(2) < 3)
            {
            }

            Span<byte> bytes = stackalloc byte[3];
            Uart.Read(1, bytes);
            for (var i = 0; i < 3; i++)
            {
                Uart.WriteByte(1, (byte)(bytes[i] + 1));
            }

            Uart.Watch(2);
            while (Echo.Count < 3)
            {
            }

            Console.WriteLine("done");

            static class Echo
            {
                public static volatile int Count;

                [Interrupt(Event.Uart)]
                static void Arrived()
                {
                    var next = Uart.ReadByte(2);
                    while (next >= 0)
                    {
                        Uart.WriteByte(2, (byte)(next - 1));
                        Count++;
                        next = Uart.ReadByte(2);
                    }
                }
            }
            """);

        var run = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(QemuMachine.Esp32, elf) with
        {
            Milliseconds = 2000,
            Sends = [new QemuSend(1, "abc"u8.ToArray(), 20), new QemuSend(2, "xyz"u8.ToArray(), 20)],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("ready\r\ndone\r\n", run.Text);
        Assert.Equal("one\nbcd", Encoding.ASCII.GetString(run.UartOf(1)));
        Assert.Equal("two\nwxy", Encoding.ASCII.GetString(run.UartOf(2)));
    }

    [QemuFact]
    public async Task I2c_writes_and_reads_QEMUs_TMP105_with_a_repeated_start_and_says_when_nothing_answers()
    {
        var elf = Build("Tmp105", """
            using System;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 21, scl: 22, frequency: 100_000);
            I2c.Open(1, sda: 16, scl: 17, frequency: 400_000);
            Span<byte> pointer = stackalloc byte[1];
            Span<byte> value = stackalloc byte[1];
            Span<byte> temperature = stackalloc byte[2];
            Span<byte> config = stackalloc byte[2];
            pointer[0] = 1; // the configuration register
            config[0] = 1;
            config[1] = 0x60; // 12 bits
            Console.WriteLine(I2c.Write(0, 0x48, config));
            Console.WriteLine(I2c.WriteRead(0, 0x48, pointer, value) ? value[0] : -1);
            pointer[0] = 0; // the temperature
            Console.WriteLine(I2c.WriteRead(0, 0x48, pointer, temperature));
            Console.WriteLine(I2c.Probe(0, 0x48));
            Console.WriteLine(I2c.Probe(0, 0x49));
            Console.WriteLine(I2c.Write(0, 0x4a, config));
            Console.WriteLine(I2c.Probe(1, 0x48) ? "on I2C1 too" : "I2C1 empty");
            """);
        var folder = Path.Combine(_scratch, "qemu");

        var run = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(QemuMachine.Esp32, elf) with
        {
            Folder = folder,
            Trace = ["tmp105_write", "i2c_send"],
        });

        // the configuration written and read back through QEMU's TMP105 (pointer, then a repeated start and the read), a
        // NACK at 0x49 and 0x4a, I2C1 a bus of its own without the sensor
        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("True\r\n96\r\nTrue\r\nTrue\r\nFalse\r\nFalse\r\nI2C1 empty\r\n", run.Text);
        var log = File.ReadAllText(Path.Combine(folder, "qemu.log"));
        Assert.Contains("send(addr:0x48) data:0x60", log);
    }

    [QemuFact]
    public async Task A_PWM_duty_is_the_LEDC_channels_duty_on_QEMUs_LED_in_the_high_and_the_low_speed_group()
    {
        var elf = Build("Ledc", """
            using ChipSharp.Hardware;

            Pwm.Output(4, 1000);    // high-speed channel 0, timer 0
            Pwm.Duty(4, 0.25);
            Pwm.Duty(4, 0.75);
            Pwm.Output(12, 2000);   // the other three high-speed timers
            Pwm.Output(13, 3000);
            Pwm.Output(14, 4000);
            Pwm.Output(15, 5000);   // a fifth frequency: low-speed channel 0 (QEMU's ninth LED), timer 0
            Pwm.Duty(15, 0.5);
            Pwm.Stop(4);
            """);
        var folder = Path.Combine(_scratch, "qemu");

        var run = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(QemuMachine.Esp32, elf) with
        {
            Folder = folder,
            Trace = ["led_set_intensity"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        // QEMU's LEDs have no names in the trace: in order, high-speed channel 0's 0 (at Output), 25 and 75 (of 2^14 at
        // 1 kHz), the next three channels' 0, low-speed channel 0's 0 and 50 (of 2^12 at 5 kHz, its low-speed timer's
        // resolution, which PARA_UP took); Pwm.Stop writes no duty
        var intensities = File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => IntensityLine.Match(line))
            .Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal([0, 25, 75, 0, 0, 0, 0, 50], intensities);
    }

    [QemuFact]
    public async Task Spi_transactions_end_on_QEMUs_SPI2_and_SPI3_and_read_zeros_with_nothing_on_the_bus()
    {
        var elf = Build("Spi", """
            using System;
            using ChipSharp.Hardware;

            Span<byte> sent = stackalloc byte[100];
            Span<byte> got = stackalloc byte[100];
            for (var i = 0; i < sent.Length; i++)
            {
                // QEMU's SPI gives back what the bus answers only for a byte whose value is below the transaction's length
                // (esp32_spi_txrx_buffer compares the byte, not its index): 64, then 36 here
                sent[i] = (byte)(i % 30 + 1);
                got[i] = 0xff;
            }

            Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 40_000_000, mode: 0);
            Spi.Transfer(1, sent, got);
            var zeros = true;
            for (var i = 0; i < got.Length; i++)
            {
                zeros &= got[i] == 0;
            }

            Console.WriteLine(zeros);
            Spi.Open(0, sck: 26, tx: 27, rx: 33, frequency: 1_000_000, mode: 3);
            Spi.Write(0, sent);
            Console.WriteLine("written");
            """);
        var folder = Path.Combine(_scratch, "qemu");

        var run = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(QemuMachine.Esp32, elf) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("True\r\nwritten\r\n", run.Text);
        var writes = Writes(folder);
        bool Wrote(uint address, uint value) => writes.Any(w => w.Address == address && w.Value == value);
        // SPI3 at the APB itself (CLOCK's CLK_EQU_SYSCLK) on its IO MUX pins (GPIO18's MCU_SEL 1 with FUN_IE); SPI2 at
        // 40 MHz / 40 = 1 MHz (CLKCNT_N 39, _H 19, _L 39) in mode 3 (PIN's CK_IDLE_EDGE and no chip select, USER's
        // DOUTDIN, USR_MOSI, USR_MISO and CK_I_EDGE, as the reset and ESP-IDF leave it, without CK_OUT_EDGE) through the
        // matrix (GPIO26's OUT_SEL HSPICLK_OUT, 8); each
        // transaction CMD's USR alone, 64 bytes then 36 (MOSI_DLEN 511, 287)
        Assert.True(Wrote(0x3ff65018, 0x8000_0000));
        Assert.True(Wrote(0x3ff49070, (1u << 12) | (1u << 9)));
        Assert.True(Wrote(0x3ff64018, 39u | (19u << 6) | (39u << 12)));
        Assert.True(Wrote(0x3ff64034, 0x2000_0007));
        Assert.True(Wrote(0x3ff6401c, 0x1800_0041));
        Assert.True(Wrote(0x3ff44530 + 4 * 26, 8));
        Assert.True(Wrote(0x3ff64028, 511) && Wrote(0x3ff64028, 287));
        Assert.True(Wrote(0x3ff64000, 1u << 18));
    }

    /// <summary>Builds the top-level program <paramref name="source"/> for esp32-devkitc as <c>chipsharp build</c> does: the .elf's path.</summary>
    private string Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32-devkitc"),
            KeepIntermediates = true,
            UseCache = false,
        });
        return Path.ChangeExtension(result.OutputPath, ".elf");
    }

    /// <summary>The register writes QEMU's memory trace logged in the run's folder, in order: the address and the value.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine.Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    private static readonly Regex WriteLine = new(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b");

    /// <summary>A line of the trace event led_set_intensity: the brightness in percent.</summary>
    private static readonly Regex IntensityLine = new(@"^led_set_intensity .*intensity: (\d+)%");
}
