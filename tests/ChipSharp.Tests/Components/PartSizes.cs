using System.Collections.Concurrent;
using ChipSharp.Build;
using ChipSharp.Tests.Pico;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A board's wiring for the size programs: eight free pins, a PWM pin, a UART and its pins, an SPI bus, its pins, a chip
/// select and one pin more (RST, CE), and a pin for the program's result. The pins are checked against the board's
/// (chipsharp check) by building.
/// </summary>
internal sealed record PartWiring(string Target, int[] Pins, int Pwm, int Port, int Tx, int Rx, int Bus, int Sck, int SpiTx,
    int SpiRx, int Cs, int Extra, int Led)
{
    public static readonly PartWiring Pico = new("pico", [2, 3, 4, 5, 6, 7, 8, 9], 15, 1, 4, 5, 0, 18, 19, 16, 17, 20, 25);
    public static readonly PartWiring Uno = new("uno", [2, 3, 4, 5, 6, 7, 8, 14], 9, 0, 1, 0, 0, 13, 11, 12, 10, 8, 15);
    public static readonly PartWiring Ch32v003 = new("ch32v003-evt", [16, 17, 18, 19, 24, 27, 28, 20], 26, 0, 29, 30, 0, 21, 22, 23, 20, 19, 28);
    public static readonly PartWiring Esp32c5 = new("esp32c5-devkitc", [0, 1, 2, 3, 4, 5, 23, 24], 7, 0, 11, 12, 0, 6, 8, 9, 10, 25, 26);
    public static readonly PartWiring Esp32 = new("esp32-devkitc", [4, 13, 14, 21, 22, 25, 26, 27], 32, 2, 17, 16, 1, 18, 23, 19, 5, 33, 15);
    public static readonly PartWiring Esp32s3 = new("esp32s3-devkitc", [1, 2, 4, 5, 6, 7, 8, 9], 14, 1, 17, 18, 0, 12, 11, 13, 10, 15, 16);
    public static readonly PartWiring Stm8 = new("stm8s103-board", [1, 2, 12, 13, 19, 26, 20, 21], 27, 0, 29, 30, 0, 21, 22, 23, 20, 19, 28);
}

/// <summary>The ChipSharp.Hardware calls a size program's baseline makes: those of the part, without it.</summary>
[Flags]
internal enum HardwareCalls
{
    /// <summary>Pin's Output, Input, Write and Read, Stopwatch, Environment.TickCount, the delays.</summary>
    Pins = 0,

    /// <summary>H1's: Interrupts.Off and Restore, Pin.Low and Release, Pin.PulseIn.</summary>
    Timing = 1,

    /// <summary>Pwm's Output, PulseMicroseconds and Stop.</summary>
    Pwm = 2,

    /// <summary>Uart's Open, ReadByte and WriteByte.</summary>
    Uart = 4,

    /// <summary>Spi's Open and Transfer, a chip select's Pin calls.</summary>
    Spi = 8,
}

/// <summary>
/// What a part (or ChipSharp.Hardware's H1 calls) takes of a chip's memory, as chipsharp build -t reports it: a program
/// that uses the part's whole-number members against the same program's ChipSharp.Hardware calls without it (its
/// baseline), the way the SD card's sizes are measured (<see cref="SdCardPrograms"/>). A baseline is built once per board
/// and set of calls.
/// </summary>
internal static class PartSizes
{
    /// <summary>The parts and the calls of H1, by name: the calls their baseline makes, and what the program does with them.</summary>
    public static readonly IReadOnlyDictionary<string, (HardwareCalls Calls, Func<PartWiring, string> Use)> Parts =
        new Dictionary<string, (HardwareCalls, Func<PartWiring, string>)>
        {
            ["Button"] = (HardwareCalls.Pins, w => $"var button = new Button({w.Pins[5]}); if (button.Update() && button.Pressed) t++;"),
            ["Encoder"] = (HardwareCalls.Pins, w => $"var knob = new Encoder({w.Pins[5]}, {w.Pins[6]}); t += knob.Update() + knob.Position;"),
            ["Relay"] = (HardwareCalls.Pins, w => $"var relay = new Relay({w.Pins[5]}); relay.On(); relay.Toggle(); if (relay.IsOn) t++;"),
            ["Buzzer"] = (HardwareCalls.Pwm, w => $"var buzzer = new Buzzer({w.Pwm}); buzzer.Play(Note.A4, 100); buzzer.Tone(2000); buzzer.Off();"),
            ["Servo"] = (HardwareCalls.Pwm, w => $"var arm = new Servo({w.Pwm}); arm.Angle(45); arm.Pulse(1500); arm.Stop();"),
            ["Motor"] = (HardwareCalls.Pwm, w => $"var motor = new Motor({w.Pwm}, {w.Pins[5]}, {w.Pins[6]}); motor.Speed(60); motor.Brake(); motor.Coast();"),
            ["Gps"] = (HardwareCalls.Uart, w => $"var gps = new Gps(); if (gps.Update({w.Port}) > 0 && gps.Fix) t += gps.Latitude + gps.Longitude + gps.Satellites;"),
            ["Ultrasonic"] = (HardwareCalls.Timing, w => $"var sonar = new Ultrasonic({w.Pins[5]}, {w.Pins[6]}); t += sonar.Centimeters() + sonar.Millimeters(25);"),
            ["Dht"] = (HardwareCalls.Timing, w => $"var air = new Dht({w.Pins[5]}); if (air.Read()) t += air.CelsiusTenths + air.HumidityTenths;"),
            ["OneWire"] = (HardwareCalls.Timing, w => $$"""
                var bus = new OneWire({{w.Pins[5]}});
                var search = default(OneWireSearch);
                while (bus.Search(ref search, out var rom)) t += OneWire.Family(rom);
                if (bus.Reset()) { bus.Skip(); bus.Write(0x44); t += bus.Read(); }
                """),
            ["OneWire+Ds18b20"] = (HardwareCalls.Timing, w => $$"""
                var bus = new OneWire({{w.Pins[5]}});
                var search = default(OneWireSearch);
                while (bus.Search(ref search, out var rom)) t += OneWire.Family(rom);
                var water = new Ds18b20(bus);
                if (water.ConvertAndWait() && water.Read()) t += water.CelsiusHundredths;
                """),
            ["Hx711"] = (HardwareCalls.Timing, w => $"var scale = new Hx711({w.Pins[5]}, {w.Pins[6]}); scale.CountsPerUnit = 420; if (scale.Tare() && scale.Units(out var grams)) t += grams;"),
            ["IrNec"] = (HardwareCalls.Pins, w => $"var ir = new IrNec({w.Pins[5]}); if (ir.Receive(out var address, out var command, out var repeat) && !repeat) t += address + command;"),
            ["Keypad"] = (HardwareCalls.Pins, w => $"var keys = new Keypad({string.Join(", ", w.Pins)}); t += keys.Read();"),
            ["Rc522"] = (HardwareCalls.Spi, w => $$"""
                var reader = new Rc522({{w.Bus}}, {{w.Cs}}, {{w.Extra}});
                Span<byte> uid = stackalloc byte[10];
                if (reader.Open() && reader.Present() && reader.ReadUid(uid, out var length))
                {
                    Span<byte> key = stackalloc byte[6];
                    key.Fill(0xFF);
                    Span<byte> block = stackalloc byte[16];
                    if (reader.Authenticate(4, key, uid[..length]) && reader.Read(4, block) && reader.Write(4, block)) t += block[0];
                    reader.Halt();
                    reader.StopCrypto();
                }
                """),
            ["Nrf24"] = (HardwareCalls.Spi, w => $$"""
                var radio = new Nrf24({{w.Bus}}, {{w.Cs}}, {{w.Extra}});
                if (radio.Open())
                {
                    radio.Address("1Node"u8);
                    if (radio.Send("hello"u8)) t++;
                    radio.Listen(1, "2Node"u8);
                    radio.StartListening();
                    Span<byte> packet = stackalloc byte[32];
                    if (radio.Available(out var pipe)) t += radio.Receive(packet) + pipe;
                }
                """),
            ["EspAt"] = (HardwareCalls.Uart, w => $$"""
                if (EspAt.Open({{w.Port}}) && EspAt.Connect("lab", "secret") && EspAt.IsConnected) t += EspAt.Reason;
                EspAt.Disconnect();
                """),
            ["Interrupts.Off/Restore"] = (HardwareCalls.Pins, _ => "var state = Interrupts.Off(); t++; Interrupts.Restore(state);"),
            ["Pin.Low/Release"] = (HardwareCalls.Pins, w => $"Pin.Low({w.Pins[5]}); Pin.Release({w.Pins[5]});"),
            ["Pin.PulseIn"] = (HardwareCalls.Pins, w => $"t += Pin.PulseIn({w.Pins[5]}, true, 30_000);"),
        };

    private static readonly ConcurrentDictionary<(string, HardwareCalls), Lazy<BuildResult>> Baselines = new();

    /// <summary>
    /// Builds <paramref name="part"/>'s program and its baseline for the board, writes the sizes to the test's output and
    /// returns what the part takes of flash (code and constants) and of RAM over its baseline.
    /// </summary>
    public static (ulong Flash, ulong Ram) Cost(ITestOutputHelper output, string scratch, PartWiring wiring, string part)
    {
        var (calls, use) = Parts[part];
        var baseline = Baselines.GetOrAdd((wiring.Target, calls), key => new Lazy<BuildResult>(() =>
            SdCardPrograms.Build(Path.Combine(Path.GetTempPath(), "chipsharp-tests", "part-sizes-" + Guid.NewGuid().ToString("N")),
                "Baseline", Program(wiring, calls, ""), wiring.Target))).Value;
        var name = new string([.. part.Where(char.IsLetterOrDigit)]);
        var program = SdCardPrograms.Build(scratch, name, Program(wiring, calls, use(wiring)), wiring.Target);
        var flash = program.Memory.Code!.Used - baseline.Memory.Code!.Used;
        var ram = program.Memory.Data!.Used - baseline.Memory.Data!.Used;
        output.WriteLine($"{wiring.Target}: baseline {baseline.Memory}");
        output.WriteLine($"{wiring.Target}: {part} {program.Memory}");
        output.WriteLine($"{wiring.Target}: {part} takes {flash} bytes of {program.Memory.Code.Region}, {ram} bytes of {program.Memory.Data.Region}");
        return (flash, ram);
    }

    /// <summary>The program: the calls' baseline, then <paramref name="use"/>, its result on the result pin.</summary>
    public static string Program(PartWiring w, HardwareCalls calls, string use)
    {
        var lines = new List<string>
        {
            "using System;", "using System.Diagnostics;", "using ChipSharp.Components;", "using ChipSharp.Hardware;", "",
            "long t = Stopwatch.GetTimestamp() + Environment.TickCount;",
            $"Pin.Output({w.Pins[0]}); Pin.Write({w.Pins[0]}, Pin.Read({w.Pins[1]})); Pin.Input({w.Pins[1]}); Pin.Input({w.Pins[2]}, Pull.Up);",
            "Timing.DelayMicroseconds(10); Timing.DelayMilliseconds(1);",
        };
        if (calls.HasFlag(HardwareCalls.Timing))
        {
            lines.Add($"var s = Interrupts.Off(); Pin.Low({w.Pins[3]}); Pin.Release({w.Pins[3]}); Interrupts.Restore(s); t += Pin.PulseIn({w.Pins[4]}, true, 1000);");
        }

        if (calls.HasFlag(HardwareCalls.Pwm))
        {
            lines.Add($"Pwm.Output({w.Pwm}, 50); Pwm.PulseMicroseconds({w.Pwm}, 1500); Pwm.Stop({w.Pwm});");
        }

        if (calls.HasFlag(HardwareCalls.Uart))
        {
            lines.Add($"Uart.Open({w.Port}, {w.Tx}, {w.Rx}, 9600); Uart.WriteByte({w.Port}, (byte)Uart.ReadByte({w.Port}));");
        }

        if (calls.HasFlag(HardwareCalls.Spi))
        {
            lines.Add($"Pin.Output({w.Cs}); Pin.Write({w.Cs}, true); Pin.Output({w.Extra}); Spi.Open({w.Bus}, {w.Sck}, {w.SpiTx}, {w.SpiRx}, 1_000_000, 0);");
            lines.Add($"Span<byte> b = stackalloc byte[2]; Spi.Transfer({w.Bus}, b, b); t += b[0];");
        }

        lines.Add(use);
        lines.Add($"Pin.Output({w.Led}); Pin.Write({w.Led}, t > 5);");
        return string.Join("\n", lines);
    }
}
