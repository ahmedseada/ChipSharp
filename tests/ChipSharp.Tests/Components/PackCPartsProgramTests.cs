using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack C's serial and bus parts in programs on the simulated Pico (chipsim's RP2040 with its models of them, which follow
/// the datasheets' messages and timings): the DFPlayer on for long, starting with the board, without a card and never
/// answering, then the volumes it refuses, a missing file, a track's end, an empty folder, an announcement while nothing
/// plays and a command while asleep; the TMC2209 at its address, with every third answer spoilt or write lost, and at
/// another address; the MCP2515 at every bitrate of either crystal, standard, extended and remote frames, a burst that
/// overflows its two buffers, five frames sent in their order, filters (one frame passed by the chip and refused by the
/// driver), loopback and listen-only, and a bus with no other node or shorted. (The SX1276 runs with the SX1262 in
/// <see cref="PackE2PartsProgramTests"/>; ModbusMaster has tests of its own; <see cref="PackCPartsLogicTests"/> has their
/// bytes on .NET.)
/// </summary>
public sealed class PackCPartsProgramTests : IDisposable
{
    private const string Player = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Uart.Open(1, tx: 4, rx: 5, baud: 9600);
        var player = new DfPlayer(port: 1);
        var start = Environment.TickCount;
        var opened = player.Open();
        Console.WriteLine($"open {opened} {player.Sources} {player.Error} {(Environment.TickCount - start) / 100}");
        if (opened)
        {
            Console.WriteLine($"volume {player.Volume(31)} {player.Error} {player.Volume(-1)} {player.Error} {player.Volume(20)}");
            var missing = player.PlayMp3(9);
            Timing.DelayMilliseconds(100);
            var said = player.Poll(out var value);
            Console.WriteLine($"missing {missing} {said} {value}");
            var playing = player.Play(2);
            Timing.DelayMilliseconds(400);
            said = player.Poll(out value);
            Console.WriteLine($"track {playing} {said} {value}");
            Console.WriteLine($"folders {player.TracksIn(5)} {player.TracksIn(1)} {player.Folders} {player.CurrentVolume} {player.Tracks}");
            Console.WriteLine($"announce {player.Announce(1)} {player.Error}");
            var asleep = player.Sleep();
            Timing.DelayMilliseconds(50);
            var played = player.Play(1);
            var error = player.Error;
            var state = player.State;
            said = player.Poll(out value);
            Console.WriteLine($"sleep {asleep} {played} {error} {state} {said} {value}");
        }
        """;

    /// <summary>GPIO 2 and 3: the address's MS1 and MS2.</summary>
    private const string Driver = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Pin.Input(2, Pull.Down);
        Pin.Input(3, Pull.Down);
        var address = (Pin.Read(2) ? Tmc2209Address.Ms1 : Tmc2209Address.None) | (Pin.Read(3) ? Tmc2209Address.Ms2 : Tmc2209Address.None);
        Uart.Open(1, tx: 4, rx: 5, baud: 115200);
        var driver = new Tmc2209(port: 1, address);
        Console.WriteLine($"open {driver.Open()} {driver.Restarted}");
        Console.WriteLine($"current {driver.Current(600)} {driver.Current(1768)} {driver.Current(30)} {driver.Current(1767)} {driver.Current(31)}");
        Console.WriteLine($"steps {driver.Microsteps(3)} {driver.Microsteps(0)} {driver.Microsteps(16)}");
        Console.WriteLine($"stall {driver.StallThreshold(256)} {driver.StallThreshold(100)} {driver.StallGuard} {driver.StepTime} {driver.Status}");
        """;

    /// <summary>GPIO 2 high: a 16 MHz crystal (else 8); GPIO 3 high: the bus's fault, sent into.</summary>
    private const string Bus = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static Mcp2515 s_can;

            static void Main()
            {
                Pin.Input(2, Pull.Down);
                Pin.Input(3, Pull.Down);
                var crystal = Pin.Read(2) ? 16_000_000 : 8_000_000;
                Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
                s_can = new Mcp2515(bus: 0, cs: 17);
                if (Pin.Read(3))
                {
                    Faulty(crystal);
                    return;
                }

                var opened = 0;
                for (var i = 0; i < 9; i++)
                {
                    opened += s_can.Open(Rate(i), crystal) ? 1 : 0;
                }

                Console.WriteLine($"bitrates {opened} {s_can.Open(400_000, crystal)} {s_can.Open(500_000, 12_000_000)}");
                Console.WriteLine($"open {s_can.Open(500_000, crystal)}");

                // each answered under the next id; a remote frame with its length of bytes 1, 2, 3, ...
                Exchange("std", s_can.Send(291, 1, 2, 3));
                Exchange("ext", s_can.SendExtended(100_001, 9, 8));
                var ask = new CanFrame(300) { Remote = true, Length = 4 };
                Exchange("remote", s_can.Send(ask));

                // five frames back to back, ids 1100 to 1104: two buffers keep the first two, in their order
                s_can.Send(1000, 5);
                Timing.DelayMilliseconds(20);
                var lost = s_can.Lost;
                var first = s_can.Receive(out var one);
                var second = s_can.Receive(out var two);
                Console.WriteLine($"burst {lost} {first} {one.Id} {one.Extended} {second} {two.Id} {two.Extended} {s_can.Receive(out _)}");

                // five sent at once go in their order
                var five = true;
                for (var id = 1; id <= 5; id++)
                {
                    five &= s_can.Send(id, (byte)id);
                }

                Timing.DelayMilliseconds(20);
                while (s_can.Receive(out _))
                {
                }

                Console.WriteLine($"five {five}");

                s_can.Filter(0, 292, 2047);
                s_can.Filter(1, 512, 2040);
                s_can.FilterExtended(2, 100_001, CanFrame.MaxExtendedId);
                Exchange("filtered", s_can.Send(291, 1));
                Exchange("filtered", s_can.Send(515, 2));
                Exchange("filtered", s_can.SendExtended(100_000, 3));
                Exchange("filtered", s_can.Send(292, 4));          // 293: through the chip's two masks, not through the filters
                Exchange("filtered", s_can.Send(300, 5));          // 301: through neither
                s_can.AcceptAll();

                Console.WriteLine($"loopback {s_can.Open(500_000, crystal, CanMode.Loopback)}");
                Exchange("loopback", s_can.Send(77, 7));
                Console.WriteLine($"listen {s_can.Open(500_000, crystal, CanMode.ListenOnly)} {s_can.Send(78, 8)} {s_can.State}");
            }

            static int Rate(int i) => i switch
            {
                0 => 1_000_000, 1 => 800_000, 2 => 500_000, 3 => 250_000, 4 => 125_000, 5 => 100_000, 6 => 50_000, 7 => 20_000,
                _ => 10_000,
            };

            static void Exchange(string what, bool sent)
            {
                Timing.DelayMilliseconds(3);
                var got = s_can.Receive(out var frame);
                Console.WriteLine($"{what} {sent} {got} {(frame.Extended ? "ext" : "std")} {frame.Id} {(frame.Remote ? "remote" : "data")} " +
                    $"{frame.Length} {frame.Data[0]} {frame.Data[1]} {frame.Data[2]} {frame.Data[3]}");
            }

            static void Faulty(int crystal)
            {
                s_can.Open(500_000, crystal);
                var a = s_can.Send(1, 1);
                var b = s_can.Send(2, 2);
                var c = s_can.Send(3, 3);
                var d = s_can.Send(4, 4);
                Console.WriteLine($"sends {a} {b} {c} {d} {s_can.State}");
                var off = false;
                var back = false;
                for (var i = 0; i < 2000 && !back; i++)
                {
                    var state = s_can.State;
                    off |= state == CanState.BusOff;
                    back = off && state != CanState.BusOff;
                    Timing.DelayMicroseconds(100);
                }

                Console.WriteLine($"off {off} back {back} {s_can.TransmitErrors} {s_can.State}");
            }
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_DFPlayer_opens_as_its_power_came_and_says_what_went_wrong()
    {
        var uf2 = Build(Player, "Player");
        string[] rest =
        [
            "volume False Argument False Argument True",
            "missing True Failed 6",            // taken, then 40 6: no such file
            "track True Finished 2",
            "folders -1 3 2 20 5",              // an empty folder, folder 01's three, two folders, the volume, five tracks
            "announce False Insertion",         // nothing plays to break into
            "sleep True False Asleep Asleep Failed 10",
        ];

        // on for long: it says nothing until it is asked, after the 2 s Open listens
        var on = await Rp2040Simulator.RunAsync(uf2, 5000, "--serial", "1=dfplayer");
        Assert.Equal(["open True Card None 20", .. rest], Lines(on));
        Assert.Contains("DFPlayer plays track 2 (the top folder) at volume 20", on.Output, StringComparison.Ordinal);
        Assert.Contains("DFPlayer track 2 ended", on.Output, StringComparison.Ordinal);

        // its power came with the board's: ready 900 ms later, and it says so
        var boot = await Rp2040Simulator.RunAsync(uf2, 4000, "--serial", "1=dfplayer@boot");
        Assert.Equal(["open True Card None 9", .. rest], Lines(boot));
        Assert.DoesNotContain("is still starting", boot.Output, StringComparison.Ordinal);

        Assert.Equal(["open False None NoSource 20"], Lines(await Rp2040Simulator.RunAsync(uf2, 3000, "--serial", "1=dfplayer@nocard")));
        Assert.Equal(["open False None NoAnswer 25"], Lines(await Rp2040Simulator.RunAsync(uf2, 3000, "--serial", "1=dfplayer@silent")));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_TMC2209_takes_its_settings_through_spoilt_answers_and_lost_writes_and_not_at_another_address()
    {
        var uf2 = Build(Driver, "Driver");
        string[] taken = ["open True False", "current True False False True True", "steps False False True", "stall False True 300 1048575 Standing"];

        var run = await Rp2040Simulator.RunAsync(uf2, 1500, "--serial", "1=tmc2209");
        Assert.Equal(taken, Lines(run));
        Assert.Contains("TMC2209 write IHOLD_IRUN 00021208: run 581 mA, hold 275 mA, 256 microsteps", run.Output, StringComparison.Ordinal);
        Assert.Contains("TMC2209 write IHOLD_IRUN 00021e0e: ", run.Output, StringComparison.Ordinal);
        Assert.Contains("TMC2209 write CHOPCONF 10000053: run 1713 mA, hold 829 mA, 256 microsteps", run.Output, StringComparison.Ordinal);
        Assert.Contains("TMC2209 write CHOPCONF 14020053: run 31 mA, hold 31 mA, 16 microsteps", run.Output, StringComparison.Ordinal);
        Assert.Contains("TMC2209 write SGTHRS 00000064", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("wrong CRC", run.Output, StringComparison.Ordinal);

        var noisy = await Rp2040Simulator.RunAsync(uf2, 3000, "--serial", "1=tmc2209@noisy");
        Assert.Equal(taken, Lines(noisy));
        Assert.Contains("TMC2209 answers with a bit wrong", noisy.Output, StringComparison.Ordinal);
        var deaf = await Rp2040Simulator.RunAsync(uf2, 3000, "--serial", "1=tmc2209@deaf");
        Assert.Equal(taken, Lines(deaf));
        Assert.Contains("TMC2209 misses a write to ", deaf.Output, StringComparison.Ordinal);

        // a driver at address 2: the program that says MS2 high finds it, one that says nothing does not
        Assert.Equal(taken, Lines(await Rp2040Simulator.RunAsync(uf2, 1500, "--serial", "1=tmc2209@2", "--input", "3=high")));
        Assert.Equal(["open False False", "current False False False False False", "steps False False False", "stall False False -1 -1 NoAnswer"],
            Lines(await Rp2040Simulator.RunAsync(uf2, 3000, "--serial", "1=tmc2209@2")));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_MCP2515_sends_and_receives_every_kind_of_frame_in_order_with_its_filters_and_modes()
    {
        var uf2 = Build(Bus, "Bus");

        foreach (var crystal in new[] { 16, 8 })
        {
            var run = await Rp2040Simulator.RunAsync(uf2, 1500, "--input", $"2={(crystal == 16 ? "high" : "low")}",
                "--spi", $"0=mcp2515@17={crystal},500000");
            var lines = Lines(run);

            Assert.Equal([
                $"bitrates {(crystal == 16 ? 9 : 7)} False False",
                "open True",
                "std True True std 292 data 3 1 2 3 0",
                "ext True True ext 100002 data 2 9 8 0 0",
                "remote True True std 300 data 4 1 2 3 4",
                "burst 1 True 1100 False True 1101 True False",
                "five True",
                "filtered True True std 292 data 1 1 0 0 0",
                "filtered True True std 516 data 1 2 0 0 0",
                "filtered True True ext 100001 data 1 3 0 0 0",
                "filtered True False std 0 data 0 0 0 0 0",
                "filtered True False std 0 data 0 0 0 0 0",
                "loopback True",
                "loopback True True std 77 data 1 7 0 0 0",
                "listen True False Active",
            ], lines);

            // the model's bus: each bitrate as the crystal makes it, and what went on it
            foreach (var rate in crystal == 16 ? new[] { 1_000_000, 800_000, 500_000, 250_000, 125_000, 100_000, 50_000, 20_000, 10_000 }
                : [500_000, 250_000, 125_000, 100_000, 50_000, 20_000, 10_000])
            {
                Assert.Contains($"MCP2515 {rate} bit/s, sample point ", run.Output, StringComparison.Ordinal);
            }

            // the five, in the order the program sent them, from whichever buffers
            var sent = Model(run, "MCP2515 sent TXB").Select(line => System.Text.RegularExpressions.Regex.Match(line, @"^MCP2515 sent TXB[0-2] std ([1-5]) \[1\] 0\1$"))
                .Where(match => match.Success).Select(match => match.Groups[1].Value);
            Assert.Equal(["1", "2", "3", "4", "5"], sent);
            Assert.Contains("MCP2515 lost std 1102 [1] 02: both buffers full", run.Output, StringComparison.Ordinal);
            Assert.Contains("MCP2515 received std 293 [1] 04 into RXB0", run.Output, StringComparison.Ordinal);
            Assert.Contains("MCP2515 filtered out std 301 [1] 05", run.Output, StringComparison.Ordinal);
        }
    }

    [SimulatorFact]
    [RunsLong]
    public async Task On_a_CAN_bus_alone_frames_wait_unanswered_and_on_a_shorted_one_it_goes_off_and_comes_back()
    {
        var uf2 = Build(Bus, "Bus");

        // nobody to acknowledge: the three buffers fill and stay, the fourth finds no room, error passive at 128
        var alone = Lines(await Rp2040Simulator.RunAsync(uf2, 1000, "--input", "3=high", "--spi", "0=mcp2515@17=8,500000,alone"));
        Assert.Equal(["sends True True True False Passive", "off False back False 128 Passive"], alone);

        // every frame fails: bus-off, then back by itself once the bus has been idle; the frames still waiting fail again on
        // the shorted bus, the first of them already when it is back (TEC 8)
        var shorted = await Rp2040Simulator.RunAsync(uf2, 1000, "--input", "3=high", "--spi", "0=mcp2515@17=8,500000,short");
        Assert.Equal(["sends True True True False BusOff", "off True back True 8 Active"], Lines(shorted));
        Assert.Contains("MCP2515 bus-off", shorted.Output, StringComparison.Ordinal);
        Assert.Contains("MCP2515 back on the bus", shorted.Output, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Model(SimulatorRun run, string start) =>
        run.Output.Split('\n').Select(line => line.TrimEnd('\r')).Select(line => line.IndexOf(start, StringComparison.Ordinal) is var at and >= 0
            ? line[at..] : null).OfType<string>();

    private static List<string> Lines(SimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        return [.. Encoding.UTF8.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
    }

    private string Build(string source, string name) =>
        PicoBuild.Build(source, name, Path.Combine(_scratch, name + Guid.NewGuid().ToString("N")[..6]), PicoBuild.Pico,
            [PicoBuild.ComponentsAssembly]).Uf2;
}
