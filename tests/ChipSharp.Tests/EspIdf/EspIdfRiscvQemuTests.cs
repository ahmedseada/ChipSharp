using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Wi-Fi wave 2's piece D2 built and booted in Espressif's QEMU (esp-develop-9.2.2-20261109): programs that use Wifi on
/// the ESP32-C3, C6 and C5 boards, built with ESP-IDF and the runtime espidf-riscv, on QEMU's machines esp32c3, esp32c6
/// and esp32c5 with the network over QEMU's OpenCores Ethernet card (the test boards' "network": "openeth": DHCP gives
/// 10.0.2.15). On each: Wi-Fi with the timer event, Interrupts.Off, the heap and a catch; Net against servers on this PC
/// (TCP, UDP, a refused port); Storage, Settings and StorageBlocks across a restart; the peripherals QEMU has (the serial
/// port both ways) and those it has not (I2C, SPI, PWM, the ADC, the RMT, the C6's pulse counters: they return in time
/// and say what they say with no device); ConsolePort's bytes. QEMU's C6 and C5 UARTs raise no receive timeout, so input
/// there comes in 16 bytes at a time; QEMU sends it at a count of instructions (-icount), so the programs open their port
/// before the join and the input comes during it; QEMU's LEDC does not keep a pin's output signal, so PWM's Duty is not
/// run. What needs no tool is EspIdfRiscvRuntimeTests'.
/// </summary>
public sealed class EspIdfRiscvQemuTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private const string WifiProbe = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int ticks;

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;

            static void Main()
            {
                Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 10_000) + " " + Wifi.IsConnected + " " + Wifi.Address);
                Timing.EveryMilliseconds(10);
                Timing.DelayMilliseconds(200);
                var counted = ticks;
                Console.WriteLine("ticks " + (counted >= 10 && counted <= 30));
                var state = Interrupts.Off();
                var before = ticks;
                Timing.DelayMicroseconds(30_000);
                var held = ticks == before;
                Interrupts.Restore(state);
                Timing.DelayMilliseconds(20);
                Console.WriteLine("held " + held + " after " + (ticks > before));
                Timing.Stop();
                var text = "";
                for (var i = 0; i < 300; i++)
                {
                    text = "string " + i;
                }

                Console.WriteLine(text);
                try
                {
                    var values = new int[2];
                    Console.WriteLine(values[ticks + 5]);
                }
                catch (IndexOutOfRangeException)
                {
                    Console.WriteLine("caught");
                }

                Console.WriteLine("free " + (Memory.SystemFree > 100_000));
                Wifi.Disconnect();
                Console.WriteLine("disconnected " + Wifi.IsConnected);
                Console.WriteLine("done");
            }
        }
        """;

    [EspIdfRiscvTheory]
    [RunsLong]
    [InlineData("esp32c3")]
    [InlineData("esp32c6")]
    [InlineData("esp32c5")]
    public async Task A_Wifi_program_joins_QEMUs_network_with_the_timer_event_Interrupts_Off_the_heap_and_a_catch(string chip)
    {
        var build = EspIdfRiscv.Build(WifiProbe, Path.Combine(_scratch, "wifi"), chip, name: "WifiProbe");
        output.WriteLine(build.Memory.ToString());

        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, chip));
        output.WriteLine(run.ToString());

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(["wifi True True 10.0.2.15", "ticks True", "held True after True", "string 299", "caught", "free True",
            "disconnected False", "done"], Program(run, "wifi "));
        Assert.IsType<ChipSharp.Toolchain.EspIdf.EspIdfSizes>(build.Memory.EspIdf);
    }

    [EspIdfRiscvTheory]
    [RunsLong]
    [InlineData("esp32c3")]
    [InlineData("esp32c6")]
    [InlineData("esp32c5")]
    public async Task Net_reaches_servers_on_this_PC_over_TCP_and_UDP_and_says_Refused_for_a_closed_port(string chip)
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var closedPort = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        using var stop = new CancellationTokenSource();
        var servers = Task.WhenAll(EchoUpperAsync(tcp, stop.Token), ReverseAsync(udp, stop.Token));
        var tcpPort = ((IPEndPoint)tcp.LocalEndpoint).Port;
        var udpPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        var source = $$"""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 10_000) + " " + Wifi.Address);
            var host = new IpAddress(10, 0, 2, 2);
            var socket = Net.Connect(host, {{tcpPort}}, 5000);
            Console.WriteLine("connect " + (socket >= 0) + " " + Net.Error);
            Span<byte> hello = stackalloc byte[5];
            hello[0] = (byte)'h'; hello[1] = (byte)'e'; hello[2] = (byte)'l'; hello[3] = (byte)'l'; hello[4] = (byte)'o';
            Console.WriteLine("write " + Net.Write(socket, hello, 5000));
            Span<byte> back = stackalloc byte[16];
            var got = Net.Read(socket, back, 5000);
            Console.Write("read " + got + " ");
            for (var i = 0; i < got; i++) Console.Write((char)back[i]);
            Console.WriteLine();
            Console.WriteLine("remote " + Net.Remote(socket).Port);
            Net.Close(socket);
            var udp = Net.OpenUdp();
            Console.WriteLine("udp " + (udp >= 0) + " send " + Net.Send(udp, new IpEndPoint(host, {{udpPort}}), hello));
            var n = Net.Receive(udp, back, out var from, 5000);
            Console.Write("receive " + n + " ");
            for (var i = 0; i < n; i++) Console.Write((char)back[i]);
            Console.WriteLine(" from " + from.Address + " " + from.Port);
            Net.Close(udp);
            var refused = Net.Connect(host, {{closedPort}}, 3000);
            Console.WriteLine("refused " + refused + " " + Net.Error);
            Console.WriteLine("done");
            """;

        var build = EspIdfRiscv.Build(source, Path.Combine(_scratch, "net"), chip, name: "NetProbe");
        output.WriteLine(build.Memory.ToString());
        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, chip));
        output.WriteLine(run.ToString());
        await stop.CancelAsync();
        tcp.Stop();
        udp.Close();
        await servers;

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(["wifi True 10.0.2.15", "connect True None", "write 5", "read 5 HELLO", $"remote {tcpPort}",
            "udp True send True", $"receive 5 olleh from 10.0.2.2 {udpPort}", "refused -1 Refused", "done"], Program(run, "wifi "));
    }

    /// <summary>E3's StoreProbe (EspIdfStorageE3QemuTests): Storage, a write across a sector, Settings, StorageBlocks.</summary>
    private const string StoreProbe = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 10_000) + " " + Wifi.Address);
        Console.WriteLine("size " + Storage.Size + " erase " + Storage.EraseSize + " write " + Storage.WriteSize);
        Span<byte> head = stackalloc byte[8];
        Console.WriteLine("read " + Storage.Read(0, head));
        var runs = head[0] == Storage.Erased ? 1 : head[0] + 1;
        Console.WriteLine("erase " + Storage.Erase(0, Storage.EraseSize));
        head[0] = (byte)runs;
        head[1] = 90;
        Console.WriteLine("write " + Storage.Write(0, head) + " run " + runs);
        Span<byte> again = stackalloc byte[8];
        Storage.Read(0, again);
        Console.WriteLine("back " + again[0] + " " + again[1] + " " + again[2]);
        Console.WriteLine("rewrite " + Storage.Write(0, head));
        var odd = new byte[300];
        for (var i = 0; i < odd.Length; i++) odd[i] = (byte)(i * 7);
        Console.WriteLine("erase2 " + Storage.Erase(4096, 8192));
        Console.WriteLine("write300 " + Storage.Write(4096 + 250, odd));
        var back = new byte[300];
        Storage.Read(4096 + 250, back);
        var same = true;
        for (var i = 0; i < odd.Length; i++) same &= back[i] == odd[i];
        Console.WriteLine("same300 " + same);
        const int Boots = 1;
        var boots = Settings.GetInt(Boots) + 1;
        Console.WriteLine("settings " + Settings.SetInt(Boots, boots) + " boots " + boots + " got " + Settings.GetInt(Boots));
        var blocks = new StorageBlocks(16);
        Span<byte> block = stackalloc byte[512];
        blocks.ReadBlock(3, block);
        var stamp = block[0] == Storage.Erased || block[0] == 0 ? 1 : block[0] + 1;
        block.Fill((byte)stamp);
        Console.WriteLine("blocks " + blocks.BlockCount + " write " + blocks.WriteBlock(3, block) + " flush " + blocks.Flush() + " stamp " + stamp);
        blocks.ReadBlock(3, block);
        Console.WriteLine("block3 " + block[0] + " " + block[511]);
        Console.WriteLine("done");
        """;

    /// <summary>
    /// Two runs of the StoreProbe on one flash file: the board's flash (4 MB on the SuperMinis, 8 MB on the C5-DevKitC-1),
    /// Storage from 0x190000, past the 1.5 MB app partition, to its end, Settings' unit ("CSet") in its last 8 KB.
    /// </summary>
    [EspIdfRiscvTheory]
    [RunsLong]
    [InlineData("esp32c3", 4)]
    [InlineData("esp32c6", 4)]
    [InlineData("esp32c5", 8)]
    public async Task Storage_Settings_and_StorageBlocks_keep_their_bytes_across_a_restart(string chip, int megabytes)
    {
        var build = EspIdfRiscv.Build(StoreProbe, Path.Combine(_scratch, "store"), chip, name: "StoreProbe",
            libraries: [PicoBuild.ComponentsAssembly]);
        var options = EspIdfRiscv.Options(build, chip);
        var first = Path.Combine(_scratch, "run1");
        var second = Path.Combine(_scratch, "run2");
        var one = await EspQemu.RunAsync(options with { Folder = first });
        output.WriteLine(one.ToString());
        var two = await EspQemu.RunAsync(options with { Flash = Path.Combine(first, "flash.bin"), Folder = second });
        output.WriteLine(two.ToString());
        var flash = File.ReadAllBytes(Path.Combine(second, "flash.bin"));
        var size = megabytes * 1024 * 1024 - 0x190000;

        Assert.True(one.Stop == QemuStop.Finished, one.ToString());
        Assert.True(two.Stop == QemuStop.Finished, two.ToString());
        string[] Lines(int run) =>
        [
            "wifi True 10.0.2.15", $"size {size} erase 4096 write 1", "read True", "erase True", $"write True run {run}",
            $"back {run} 90 255", "rewrite False", "erase2 True", "write300 True", "same300 True",
            $"settings True boots {run} got {run}", $"blocks 16 write True flush True stamp {run}", $"block3 {run} {run}", "done",
        ];
        Assert.Equal(Lines(1), Program(one, "wifi "));
        Assert.Equal(Lines(2), Program(two, "wifi "));
        Assert.Equal(megabytes * 1024 * 1024, flash.Length);
        Assert.Equal([2, 90], flash[0x190000..0x190002]);
        Assert.Equal("CSet"u8.ToArray(), flash[(flash.Length - 0x2000)..(flash.Length - 0x2000 + 4)]);
    }

    /// <summary>The peripherals' probe of a chip: its UART0 pins and LED pin, and the C6's pulse counters.</summary>
    private static string PeripheralsProbe(string chip)
    {
        var pulses = chip == "esp32c6"
            ? "PulseCounter.Open(5); Console.WriteLine(\"pulses \" + PulseCounter.Read(5) + \" measure \" + " +
              "PulseCounter.Measure(5, 100) + \" gate \" + PulseCounter.Gate(5, 6, 2, 100)); PulseCounter.Close(5);"
            : "";
        return $$"""
        using System;
        using System.Diagnostics;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int events;

            [Interrupt(Event.Uart)]
            static void Received() => events++;

            static void Main()
            {
                // the port first, so that the input QEMU sends during the join (QemuSend) finds it open
                Uart.Open(0, {{EspIdfRiscv.Uart0(chip).Tx}}, {{EspIdfRiscv.Uart0(chip).Rx}}, 115200);
                Uart.Watch(0);
                Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 10_000));
                foreach (var c in "uart0 says\n")
                {
                    Uart.WriteByte(0, (byte)c);
                }

                // the input, 16 bytes, came during the join
                for (var wait = 0; wait < 1000 && Uart.Available(0) < 16; wait++)
                {
                    Timing.DelayMilliseconds(10);
                }

                var n = Uart.Available(0);
                Console.Write("available " + n + " event " + (events > 0) + " got ");
                for (var i = 0; i < n; i++)
                {
                    Console.Write((char)Uart.ReadByte(0));
                }

                Console.WriteLine();
                var watch = Stopwatch.StartNew();
                I2c.Open(0, 4, 5, 100_000);
                Console.WriteLine("i2c probe " + I2c.Probe(0, 72) + " in time " + (watch.ElapsedMilliseconds < 100));
                Spi.Open(0, 6, 7, 2, 1_000_000, 0);
                Span<byte> data = stackalloc byte[4];
                data[0] = 159;
                Spi.Transfer(0, data, data);
                Console.WriteLine("spi in time " + (watch.ElapsedMilliseconds < 200));
                Pwm.Output(3, 1000);
                Pwm.Stop(3);
                Adc.Input(1);
                var reading = Adc.Read(1);
                var celsius = Adc.Temperature();
                Console.WriteLine("adc " + (reading >= 0 && reading < 4096) + " temperature " + (celsius > -50 && celsius < 150)
                    + " in time " + (watch.ElapsedMilliseconds < 300));
                var leds = new Ws2812Pin({{EspIdfRiscv.Led(chip)}}, new byte[12]);
                leds.Set(0, 255, 0, 0);
                leds.Show();
                Console.WriteLine("ws2812 in time " + (watch.ElapsedMilliseconds < 400));
                {{pulses}}
                Console.WriteLine("done");
                Uart.Open(Uart.Available(0) + 3, 1, 2, 9600);   // 3: a port the chip has not, which check cannot see
            }
        }
        """;
    }

    [EspIdfRiscvTheory]
    [RunsLong]
    [InlineData("esp32c3")]
    [InlineData("esp32c6")]
    [InlineData("esp32c5")]
    public async Task The_peripherals_run_beside_Wifi_and_a_port_the_chip_has_not_stops_with_the_chips_words(string chip)
    {
        var build = EspIdfRiscv.Build(PeripheralsProbe(chip), Path.Combine(_scratch, "peripherals"), chip, name: "Peripherals",
            libraries: [PicoBuild.ComponentsAssembly]);
        // 16 bytes: QEMU's C6 and C5 UARTs interrupt at the FIFO's threshold only (no receive timeout in their models)
        var input = "0123456789abcdef"u8.ToArray();

        // at 300 ms of QEMU's instruction count (-icount), during the join
        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, chip) with { Sends = [new QemuSend(0, input, 300)] });
        output.WriteLine(run.ToString());

        var name = chip switch { "esp32c3" => "ESP32-C3", "esp32c6" => "ESP32-C6", _ => "ESP32-C5" };
        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal(
            [
                "wifi True", "uart0 says", "available 16 event True got 0123456789abcdef", "i2c probe False in time True",
                "spi in time True", "adc True temperature True in time True", "ws2812 in time True",
                .. chip == "esp32c6" ? new[] { "pulses 0 measure 0 gate False" } : [],
                "done",
                $"Unhandled exception. System.ArgumentOutOfRangeException: The {name} has one UART for programs, UART0; there is " +
                "no UART3. (Parameter 'port')",
            ],
            Program(run, "wifi "));
    }

    [EspIdfRiscvTheory]
    [RunsLong]
    [InlineData("esp32c3")]
    [InlineData("esp32c6")]
    [InlineData("esp32c5")]
    public async Task ConsolePort_writes_the_programs_bytes_as_they_are_on_UART0_and_reads_what_comes(string chip)
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            ConsolePort.Open();   // first, so that the input QEMU sends during the join finds it open
            var connected = Wifi.Connect("MyNetwork", "password", 10_000);
            ConsolePort.Write("port "u8);
            ConsolePort.WriteByte(connected ? (byte)'1' : (byte)'0');
            ConsolePort.WriteByte(10);
            Span<byte> got = stackalloc byte[32];
            var n = 0;
            for (var i = 0; i < 1000 && n < 16; i++)
            {
                n += ConsolePort.Read(got[n..]);
                Timing.DelayMilliseconds(10);
            }

            ConsolePort.Write("back "u8);
            ConsolePort.Write(got[..n]);
            ConsolePort.WriteByte(10);
            ConsolePort.Flush();
            """;
        var build = EspIdfRiscv.Build(Source, Path.Combine(_scratch, "port"), chip, name: "PortProbe");

        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, chip) with
        {
            Sends = [new QemuSend(0, "ABCDEFGHIJKLMNOP"u8.ToArray(), 300)],
        });
        output.WriteLine(run.ToString());

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(["port 1", "back ABCDEFGHIJKLMNOP"], Program(run, "port "));
    }

    /// <summary>
    /// The program's lines: UART0 from the first line that starts with <paramref name="first"/>, without ESP-IDF's log
    /// lines ("E (258) esp_eth: ...": QEMU's OpenCores MAC has no multicast filter) and QEMU's own.
    /// </summary>
    private static List<string> Program(QemuRun run, string first)
    {
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf(first, StringComparison.Ordinal);
        Assert.True(start >= 0, $"the program's first line is not on UART0:\n{run}");
        return [.. all[start..].Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 0 && !Regex.IsMatch(line, @"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) "))];
    }

    /// <summary>A TCP server that sends each connection's first bytes back in capitals, then closes it.</summary>
    private static async Task EchoUpperAsync(TcpListener listener, CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(cancel);
                var stream = client.GetStream();
                var buffer = new byte[64];
                var n = await stream.ReadAsync(buffer, cancel);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(buffer, 0, n).ToUpperInvariant()), cancel);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException or IOException)
        {
        }
    }

    /// <summary>A UDP server that sends each datagram back reversed.</summary>
    private static async Task ReverseAsync(UdpClient udp, CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var received = await udp.ReceiveAsync(cancel);
                await udp.SendAsync(received.Buffer.Reverse().ToArray(), received.RemoteEndPoint, cancel);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }
    }
}

/// <summary>
/// The RISC-V chips' ESP-IDF builds for the tests (Wi-Fi wave 2's D2), as <see cref="EspIdfEsp32"/> is the ESP32's: a test
/// board of each chip's board for each network, the build in its turn among that board's builds
/// (<see cref="EspIdfBuildTurns"/>), and QEMU's machine for it with the console on UART0 (ESP-IDF's console and the
/// glue's writes), -serial 0, the C5's machine with its bootloader at 0x2000.
/// </summary>
internal static class EspIdfRiscv
{
    private static readonly Lazy<string> Folder = new(WriteTargets);

    private static readonly Lazy<string?> MissingTools = new(FindMissing);

    /// <summary>
    /// Why ESP-IDF apps cannot be built and run for the RISC-V chips here: what <see cref="EspIdfTestBuild.Missing"/> says, or
    /// Espressif's GCC for RISC-V (one for the three chips, which the S3's builds do not need), in the build's own words; null
    /// when they can.
    /// </summary>
    public static string? Missing => EspIdfTestBuild.Missing ?? MissingTools.Value;

    /// <summary>The board of each chip the tests build for.</summary>
    public static string Parent(string chip) => chip switch
    {
        "esp32c3" => "esp32c3-supermini",
        "esp32c6" => "esp32c6-supermini",
        "esp32c5" => "esp32c5-devkitc",
        _ => throw new ArgumentException($"No RISC-V ESP-IDF test board for '{chip}'.", nameof(chip)),
    };

    /// <summary>UART0's pins (soc/uart_pins.h U0TXD_GPIO_NUM, U0RXD_GPIO_NUM).</summary>
    public static (int Tx, int Rx) Uart0(string chip) => chip switch
    {
        "esp32c3" => (21, 20),
        "esp32c6" => (16, 17),
        _ => (11, 12),
    };

    /// <summary>A pin for a WS2812: the C3 SuperMini's GPIO 10, the C6 SuperMini's RGB LED on GPIO 8, the C5-DevKitC-1's on 27.</summary>
    public static int Led(string chip) => chip switch { "esp32c3" => 10, "esp32c6" => 8, _ => 27 };

    /// <summary>The test board of <paramref name="chip"/> for <paramref name="network"/>.</summary>
    public static string Board(string chip, string network = "openeth") =>
        EspIdfBuild.Networks.Contains(network) ? $"{Parent(chip)}-{network}" : throw new ArgumentException($"No network '{network}'.", nameof(network));

    /// <summary>The shipped targets and the test boards, written once for the tests' process.</summary>
    public static string TargetsFolder => Folder.Value;

    /// <summary>
    /// Compiles <paramref name="source"/> as <paramref name="name"/>.dll in <paramref name="folder"/> and builds it for
    /// <paramref name="chip"/>'s test board on <paramref name="network"/> into <paramref name="folder"/>/out, the ELF kept.
    /// </summary>
    public static BuildResult Build(string source, string folder, string chip, string network = "openeth", string name = "Program",
        IReadOnlyList<string>? libraries = null)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, .. libraries ?? []], name));
        EspIdfTestBuild.CopyBeside(folder, libraries);
        var board = Board(chip, network);
        BuildResult Run() => ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = TargetsFolder,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        });

        return EspIdfBuildTurns.Take(board, EspIdfBuildTurns.ShapeOf(dll, new TargetLoader(TargetsFolder).Load(board)), Run);
    }

    /// <summary>QEMU's machine for <paramref name="chip"/>'s ESP-IDF apps: the console on UART0.</summary>
    public static QemuMachine Machine(string chip) => chip switch
    {
        "esp32c3" => QemuMachine.Esp32c3 with { QemuBoard = null, ConsoleSerial = 0 },
        "esp32c6" => QemuMachine.Esp32c6 with { ConsoleSerial = 0 },
        "esp32c5" => Esp32c5,
        _ => throw new ArgumentException($"No QEMU machine for '{chip}'.", nameof(chip)),
    };

    /// <summary>
    /// QEMU's esp32c5 machine (RISC-V, one HP core): its ROM boots the second stage from flash 0x2000; its HP SRAM is at
    /// 0x40800000 (384 KB), its LP SRAM at 0x50000000. Espressif's QEMU models its UART0, SYSTIMER, the interrupt matrix and
    /// the OpenCores MAC; no I2C, SPI, LEDC, ADC or RMT; its bootloader says "W MSPI Timing: tuning fail" there only.
    /// </summary>
    private static readonly QemuMachine Esp32c5 = new("esp32c5", "esp32c5-devkitc", ["esp32c5-rom.bin"], 0x2000,
        [(0x40800000, 0x40860000), (0x50000000, 0x50004000)], IntEnableRegister: -1)
    {
        Architecture = QemuArchitecture.RiscV32,
        ConsoleSerial = 0,
    };

    /// <summary>How to boot <paramref name="result"/> on <paramref name="chip"/>'s machine, as EspIdfTestBuild.Options does the S3's.</summary>
    public static QemuOptions Options(BuildResult result, string chip, bool nic = true, double milliseconds = 20_000) => new()
    {
        Machine = Machine(chip),
        Flash = EspIdfTestBuild.MergedImage(result),
        Symbols = EspIdfTestBuild.Elf(result),
        EspIdf = true,
        Nic = nic,
        Milliseconds = milliseconds,
        BootMilliseconds = 5_000,
        WallClock = TimeSpan.FromMinutes(5),
    };

    private static string? FindMissing()
    {
        try
        {
            var board = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load(Parent("esp32c3"));
            EspIdfTools.Find(EspIdfBuild.On(board, [EspIdfBuild.Wifi]), Environment.GetEnvironmentVariable);
            return null;
        }
        catch (ChipSharpException e)
        {
            return e.Message;
        }
    }

    private static string WriteTargets()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "esp-idf-riscv-targets-" + Guid.NewGuid().ToString("N"));
        return TargetFiles.WithShipped(folder, [.. ((string[])["esp32c3", "esp32c6", "esp32c5"]).SelectMany(chip =>
            EspIdfBuild.Networks.Select(network =>
                (Board(chip, network), $$"""{ "inherits": "{{Parent(chip)}}", "espIdf": { "network": "{{network}}" } }""")))]);
    }
}
