// Ported to C# from tools/rp2040-sim/two-chips.mjs (ChipSharp's own), W6e P5: runs two chips at once and wires them
// together: the first one's I2C or SPI controller to the second one's, which its program has made a device
// (ChipSharp.Hardware's I2cTarget and SpiPeripheral: DeviceMode, and the Uno's Avr/AvrDeviceMode), or a serial port of
// each (--uart, --lin: the line of UartWire). Each is an RP2040 (a .uf2; the ported rp2040js), an RP2350 (a .uf2; the
// ported rp2350js, booted by the boot ROM CHIPSHARP_RP2350_BOOTROM names, as chipsim rp2350's is) or an Arduino Uno or
// Nano (a .hex; the ported avr8js). Its options, messages and exit codes, its chips as it builds them (not run.mjs's:
// no stand-in boot ROM on the RP2040, the RP2350's three answered blocks and its PPB's moved registers, the Uno's
// timers, ports, USART, TWI and SPI), the order it wires them in, the main loop that keeps the two in step, and the
// lines it prints, to the same streams.
//
// Not two-chips.mjs's (each marked below): where Node would stop with an uncaught JavaScript error (a pin the chip has
// not, an image whose blocks fall outside its flash, a folder named as an image), chipsim prints that error's type and
// message on standard error and exits with Node's code for it, 1, where Node prints its stack trace; an error the main
// loop catches (one in an alarm) has V8's message, as two-chips.mjs prints it. The RP2350's boot ROM missing or wrong is
// chipsim's message, exit code 1, as two-chips.mjs's for rp2350js not installed.
//
// Numbers are written as JavaScript writes them (Devices/JsText.cs), a line ends with "\n" as Node's console.log ends it.

using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Avr;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;
using static ChipSharp.Simulators.Rp2.Rp2Text;
using Rp2350Mcu = ChipSharp.Simulators.Rp2350.RP2350;
using Rp2350Options = ChipSharp.Simulators.Rp2350.RP2350Options;
using Rp2350Peripheral = ChipSharp.Simulators.Rp2350.IPeripheral;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// tools/rp2040-sim/two-chips.mjs in C# (chipsim two-chips): two programs at once, each on a simulated chip of its own
/// (an RP2040 or an RP2350 for a .uf2, an Uno for a .hex), the first one's I2C or SPI controller wired to the second one,
/// or a serial port of each on one line (<see cref="Usage"/> lists the options). Exit code: 0 when it ran for its time, 3
/// when a program went wrong, 1 and 2 for a bad image or arguments.
/// </summary>
public static partial class TwoChips
{
    private const uint FLASH_START = 0x10000000;
    private const uint UF2_MAGIC_START0 = 0x0a324655;
    private const uint UF2_MAGIC_START1 = 0x9e5d5157;
    private const uint UF2_MAGIC_END = 0x0ab16f30;
    private const uint RP2040_FAMILY = 0xe48bff56;
    private const uint RP2350_FAMILY = 0xe48bff59;
    private const double UNO_HZ = 16e6;
    private const uint BOOT2_RAM = 0x20041f00;

    /// <summary>The usage, as the comment at the top of two-chips.mjs gives it (chipsim two-chips --help prints it).</summary>
    public const string Usage = """
        Usage: chipsim two-chips <controller's image> <device's image> [--ms <simulated ms, default 100>]
                                 [--i2c <controller's bus>=<device's bus>]
                                 [--spi <controller's bus>=<device's bus>@<chip select>=<select>]
                                 [--uart <controller's port>=<device's port>]
                                 [--lin <controller's port>=<device's port>]
                                 [--low <microseconds>us@<milliseconds>ms]... [--show <A|B><pin>]...
                                 [--input <A|B><pin>=<high|low>[@<milliseconds>ms]]...
                                 [--wire <controller's pin>=<device's pin>]... [--late <microseconds>]

        Runs two programs at once, as tools/rp2040-sim/two-chips.mjs runs them: a .uf2 on an RP2040 or an RP2350 (by its
        family), a .hex on an Arduino Uno or Nano. The RP2350 boots through Raspberry Pi's boot ROM, the file
        CHIPSHARP_RP2350_BOOTROM names, as chipsim rp2350's does.

            --i2c 0=0             the two chips' I2C0 on one bus
            --spi 0=0@17=17       the two chips' SPI0, each TX to the other's RX; the controller's GPIO 17, an output of its
                                  program, to the device's select pin, GPIO 17
            --uart 1=0            the first chip's UART1 to the second's UART0, each TX to the other's RX, as levels on a wire:
                                  bits, breaks, disturbances. An Uno's one port is 0
            --lin 1=1             the two UARTs on one wire, as on a LIN bus: low when either holds it low, and each hears itself
            --low 60us@12.3ms     something else holds that line low from 12.3 ms on, for 60 us (noise, a short to GND)
            --show B13            prints each change of the second chip's pin 13: low, high, or input while it is no output
            --input B14=low       drives the second chip's pin 14 from outside, as a button would; with @100ms from then on
            --wire 15=14          the controller's GPIO 15, an output, to the device's GPIO 14 (an Uno's pins: 0 to 13 are D0 to
                                  D13, 14 to 19 A0 to A5)
            --late 300            the device starts so many microseconds after the controller

        Output: each chip's lines on its first serial port ("A: " the controller's, "B: " the device's; not of a port --uart or
        --lin wires), the I2C transfers on the bus, the frames on the serial line ("line: "), what the device's model says is
        wrong, and why the run stopped. Exit code 0 when it ran for its time, 3 when a program went wrong (a breakpoint, or an
        access the simulator stops on), 1 and 2 for a bad image or arguments.
        """;

    /// <summary>
    /// Runs two-chips.mjs's command line (without the script's name): the two images and the options, printing to stdout and
    /// stderr what two-chips.mjs prints; returns its exit code. The RP2350's boot ROM is found through the process's
    /// environment (<see cref="Rp2350BootRom"/>).
    /// </summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr) =>
        Run(args, stdout, stderr, Environment.GetEnvironmentVariable);

    /// <summary>As <see cref="Run(IReadOnlyList{string}, TextWriter, TextWriter)"/>, the boot ROM found through <paramref name="environment"/>.</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ArgumentNullException.ThrowIfNull(environment);
        try
        {
            return new Session(stdout, stderr, environment).Execute(args);
        }
        catch (ExitException exit)
        {
            return exit.Code;
        }
        catch (UncaughtException uncaught)
        {
            // not two-chips.mjs's: Node prints the error's stack trace and exits with 1; this is its last line
            stderr.Write($"{uncaught.Kind}: {uncaught.Message}\n");
            return 1;
        }
    }

    /// <summary>two-chips.mjs's process.exit: the run ends there with this code.</summary>
    private sealed class ExitException(int code) : Exception
    {
        public int Code { get; } = code;
    }

    /// <summary>
    /// A JavaScript error two-chips.mjs would throw where the port has none of its own (a property of undefined, a typed
    /// array's set out of bounds): its V8 message, and its kind ("TypeError", "RangeError"). The main loop catches it as it
    /// catches the simulators' errors; outside it, Node stops with it (exit code 1).
    /// </summary>
    private sealed class UncaughtException(string kind, string message) : Exception(message)
    {
        public string Kind { get; } = kind;
    }

    private enum Family
    {
        Uno,
        Rp2040,
        Rp2350,
    }

    private sealed record Image(Family Family, IReadOnlyList<(long Address, byte[] Bytes)> Blocks);

    private sealed class Options
    {
        public List<string> Images { get; } = [];

        public double Ms { get; set; } = 100;

        public (int Bus, int Device)? I2c { get; set; }

        public (int Bus, int Device, double From, double To)? Spi { get; set; }

        public (int From, int To, bool OneWire)? Uart { get; set; }

        public List<(double At, double Long)> Lows { get; } = [];

        public List<(char Name, double Pin)> Shows { get; } = [];

        public List<(char Name, double Pin, bool High, double At)> Inputs { get; } = [];

        public List<(double From, double To)> Wires { get; } = [];

        public double Late { get; set; }
    }

    /// <summary>One run: two-chips.mjs's module state.</summary>
    private sealed class Session(TextWriter stdout, TextWriter stderr, Func<string, string?> environment)
    {
        private void Log(string line)
        {
            stdout.Write(line);
            stdout.Write('\n');
        }

        private ExitException Stop(string message, int code)
        {
            stderr.Write($"two-chips.mjs: {message}\n");
            return new ExitException(code);
        }

        private Options Parse(IReadOnlyList<string> args)
        {
            var options = new Options();
            string? Arg(int index) => index < args.Count ? args[index] : null;
            double[] Numbers(string? text, Regex pattern, string what)
            {
                var match = pattern.Match(text ?? "");
                return match.Success
                    ? [.. match.Groups.Cast<Group>().Skip(1).Select(group => Rp2Text.JsNumber(group.Value))]
                    : throw Stop($"{what}: not '{Str(text)}' (see the comment at the top of the file).", 2);
            }

            for (var i = 0; i < args.Count; i++)
            {
                switch (args[i])
                {
                    case "--ms":
                        options.Ms = Numbers(Arg(++i), DecimalPattern(), "--ms")[0];
                        break;
                    case "--late":
                        options.Late = Numbers(Arg(++i), WholePattern(), "--late")[0];
                        break;
                    case "--i2c":
                    {
                        var n = Numbers(Arg(++i), PairPattern(), "--i2c");
                        options.I2c = ((int)n[0], (int)n[1]);
                        break;
                    }

                    case "--spi":
                    {
                        var n = Numbers(Arg(++i), SpiPattern(), "--spi");
                        options.Spi = ((int)n[0], (int)n[1], n[2], n[3]);
                        break;
                    }

                    case "--uart":
                    case "--lin":
                    {
                        var n = Numbers(Arg(i + 1), PairPattern(), args[i]);
                        options.Uart = ((int)n[0], (int)n[1], args[i++] == "--lin");
                        break;
                    }

                    case "--low":
                    {
                        var n = Numbers(Arg(++i), LowPattern(), "--low");
                        options.Lows.Add((n[1] * 1e6, n[0] * 1e3));
                        break;
                    }

                    case "--input":
                    {
                        var match = InputPattern().Match(Arg(++i) ?? "");
                        if (!match.Success)
                        {
                            throw Stop($"--input: not '{Str(Arg(i))}' (see the comment at the top of the file).", 2);
                        }

                        options.Inputs.Add((match.Groups[1].Value[0], Rp2Text.JsNumber(match.Groups[2].Value), match.Groups[3].Value == "high",
                            (match.Groups[4].Success ? Rp2Text.JsNumber(match.Groups[4].Value) : 0) * 1e6));
                        break;
                    }

                    case "--show":
                    {
                        var name = Arg(++i) is { Length: > 0 } text ? text[0] : '\0';
                        options.Shows.Add((name, Numbers(Arg(i), ShowPattern(), "--show")[0]));
                        break;
                    }

                    case "--wire":
                    {
                        var n = Numbers(Arg(++i), WirePattern(), "--wire");
                        options.Wires.Add((n[0], n[1]));
                        break;
                    }

                    default:
                        options.Images.Add(args[i]);
                        break;
                }
            }

            return options.Images.Count == 2 ? options : throw Stop("it needs two images, the controller's and the device's.", 2);
        }

        // An Intel HEX file's data records (run.mjs of tools/avr-sim checks the file's form; the address records are not
        // needed for 32 KB): each line, trimmed as JavaScript trims, its first character dropped, read as hex (Node's
        // Buffer.from(text, 'hex'): pairs of digits up to the first that is not)
        private static List<(long Address, byte[] Bytes)> ReadHex(string text)
        {
            var blocks = new List<(long Address, byte[] Bytes)>();
            foreach (var line in text.Split('\n'))
            {
                var trimmed = JsTrim(line);
                var record = HexBytes(trimmed.Length > 0 ? trimmed[1..] : "");
                if (record.Count > 3 && record[3] == 0)
                {
                    var end = Math.Min(record.Count, 4 + record[0]);
                    blocks.Add(((record[1] << 8) | record[2], [.. record.Skip(4).Take(Math.Max(0, end - 4))]));
                }
            }

            return blocks;
        }

        // JavaScript's String.prototype.trim on a Latin-1 text: its white space and line terminators of the first 256
        private static string JsTrim(string text) => text.Trim('\t', '\n', '\v', '\f', '\r', ' ', '\u00a0');

        private static List<byte> HexBytes(string text)
        {
            var bytes = new List<byte>();
            for (var at = 0; at + 1 < text.Length; at += 2)
            {
                var high = HexDigit(text[at]);
                var low = HexDigit(text[at + 1]);
                if (high < 0 || low < 0)
                {
                    break;
                }

                bytes.Add((byte)((high << 4) | low));
            }

            return bytes;
        }

        private static int HexDigit(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1,
        };

        // The image's bytes into flash, and which chip's it is.
        private Image Read(string path)
        {
            if (Directory.Exists(path))
            {
                // not two-chips.mjs's: Node's readFileSync throws (EISDIR), uncaught
                throw new UncaughtException("Error", "EISDIR: illegal operation on a directory, read");
            }

            var data = File.Exists(path) ? File.ReadAllBytes(path) : throw Stop($"there is no '{path}'.", 1);
            if (path.EndsWith(".hex", StringComparison.Ordinal))
            {
                return new Image(Family.Uno, ReadHex(Latin1([.. data])));
            }

            uint Word(int at) => BitConverter.ToUInt32(data, at);
            var blocks = new List<(long Address, byte[] Bytes, uint Family)>();
            for (var at = 0; at + 512 <= data.Length; at += 512)
            {
                if (Word(at) != UF2_MAGIC_START0 || Word(at + 4) != UF2_MAGIC_START1 || Word(at + 508) != UF2_MAGIC_END)
                {
                    throw Stop($"'{path}' is not a UF2 file.", 1);
                }

                var start = at + 32;
                var end = (int)Math.Min(data.Length, start + (long)Word(at + 16));
                blocks.Add((Word(at + 12) - (long)FLASH_START, data[start..Math.Max(start, end)], Word(at + 28)));
            }

            var family = blocks.Count > 0 ? blocks[0].Family : 0;
            return blocks.Count > 0 && (family == RP2040_FAMILY || family == RP2350_FAMILY)
                ? new Image(family == RP2040_FAMILY ? Family.Rp2040 : Family.Rp2350, [.. blocks.Select(block => (block.Address, block.Bytes))])
                : throw Stop($"'{path}' is not for the RP2040 or the RP2350.", 1);
        }

        public int Execute(IReadOnlyList<string> args)
        {
            var options = Parse(args);
            var images = new List<Image>();
            foreach (var path in options.Images)
            {
                images.Add(Read(path));
            }

            uint[]? bootrom = null;
            if (images.Any(image => image.Family == Family.Rp2350))
            {
                // not two-chips.mjs's: the boot ROM rp2350js embeds, which ChipSharp does not include (two-chips.mjs stops
                // with exit code 1 when rp2350js is not installed)
                var bytes = Rp2350BootRom.Load(environment, out var missing);
                if (bytes is null)
                {
                    throw Stop(missing!, 1);
                }

                bootrom = new uint[bytes.Length / 4];
                Buffer.BlockCopy(bytes, 0, bootrom, 0, bytes.Length); // little-endian, as rp2350js's Uint32Array holds it
            }

            var chips = new List<Chip>();
            for (var i = 0; i < images.Count; i++)
            {
                var name = "AB"[i].ToString();
                chips.Add(images[i].Family switch
                {
                    Family.Uno => new UnoChip(name, images[i], stdout),
                    Family.Rp2040 => new Rp2040Chip(name, images[i], stdout, stderr),
                    _ => new Rp2350Chip(name, images[i], bootrom!, stdout, stderr),
                });
            }

            var (a, b) = (chips[0], chips[1]);

            // the wires: an output of the controller's program, on a pin of the device's
            void Wire(double from, double to, Action<bool>? changed) => a.Watch(from, low =>
            {
                b.Drive(to, !low);
                changed?.Invoke(low);
            });
            foreach (var (from, to) in options.Wires)
            {
                Wire(from, to, null);
            }

            if (options.I2c is { } i2c)
            {
                var (bus, device) = i2c;
                var controller = a.I2cController(bus);
                // kept from Node: an Uno's a.targets[1] is undefined, which wireI2c takes (UndefinedTarget)
                var own = bus < a.Targets.Count ? a.Targets[bus] : new UndefinedTarget();
                var target = device < b.Targets.Count ? b.Targets[device] : throw Stop("the device has no such I2C bus.", 2);
                DeviceMode.WireI2c(controller, own, target, a.Alarm, () => a.I2cBitNanos(bus), text => a.Log($"I2C {text}"));
            }

            if (options.Spi is { } spi)
            {
                var (spiBus, spiDevice, spiFrom, spiTo) = spi;
                var peripheral = spiDevice < b.Peripherals.Count ? b.Peripherals[spiDevice] : throw Stop("the device has no such SPI bus.", 2);
                Wire(spiFrom, spiTo, low => peripheral.Select(low));
                DeviceMode.WireSpi(a.SpiController(spiBus), peripheral, a.Alarm);
            }

            UartWire.Line? line = null;
            if (options.Uart is { } uart)
            {
                var (uartFrom, uartTo, oneWire) = uart;
                if (options.Late > 0)
                {
                    throw Stop("--late is not for a serial line: both ends keep one time.", 2);
                }

                var aEnd = a.UartEnd(uartFrom, Stop);
                var bEnd = b.UartEnd(uartTo, Stop);
                line = UartWire.WireUarts(aEnd, bEnd, oneWire, options.Lows, (nanos, text) => Log($"{Milliseconds(nanos)} {text}"));
            }

            foreach (var (name, pin, high, at) in options.Inputs)
            {
                var chip = name == 'A' ? a : b;
                if (at == 0)
                {
                    chip.Drive(pin, high);
                }
                else
                {
                    chip.Alarm(at, () =>
                    {
                        chip.Log($"input: pin {JsText.Number(pin)} {(high ? "high" : "low")}");
                        chip.Drive(pin, high);
                    });
                }
            }

            foreach (var (name, pin) in options.Shows)
            {
                var chip = name == 'A' ? a : b;
                string? was = null;
                chip.Show(pin, state =>
                {
                    if (state != was)
                    {
                        was = state;
                        chip.Log($"pin {JsText.Number(pin)} {state}");
                    }
                });
            }

            // in step: the chip that is behind goes on, an instruction at a time, asleep no more than 100 ns past the other
            var end = options.Ms * 1e6;
            var late = options.Late * 1000;
            var reason = $"{JsText.Number(options.Ms)} ms of simulated time have passed";
            var exitCode = 0;
            while (a.Nanos < end)
            {
                var chip = a.Nanos <= b.Nanos + late ? a : b;
                var other = chip == a ? b.Nanos + late : a.Nanos - late;
                line?.Advance(Math.Min(a.Nanos, b.Nanos));
                try
                {
                    chip.Step(other + 100);
                }
                catch (Exception e) when (e is not ExitException)
                {
                    reason = $"{chip.Name}'s simulator stopped at pc 0x{JsHex(chip.Pc)}: {e.Message}";
                    exitCode = 3;
                    break;
                }

                if (chip.Broken)
                {
                    reason = $"{chip.Name}'s program hit a breakpoint at pc 0x{JsHex(chip.Pc)}";
                    exitCode = 3;
                    break;
                }
            }

            line?.End();
            Log($"stopped: {reason}");
            return exitCode;
        }
    }

    /// <summary>
    /// two-chips.mjs's a.targets[bus] where the controller (an Uno, with one TWI) has no such bus: undefined, which wireI2c
    /// takes and reads its epoch from at the first transfer (a TypeError the main loop catches).
    /// </summary>
    private sealed class UndefinedTarget : II2cBusTarget
    {
        private static UncaughtException Undefined(string what) => new("TypeError", $"Cannot read properties of undefined (reading '{what}')");

        public int Epoch => throw Undefined("epoch");

        public bool Holds() => throw Undefined("holds");

        public bool SdaLow() => throw Undefined("sdaLow");

        public void Start(bool restart) => throw Undefined("start");

        public bool Address(int address, bool reading) => throw Undefined("address");

        public void Write(int value, Action<bool> done) => throw Undefined("write");

        public void Read(Action<int> done) => throw Undefined("read");

        public void Acknowledged(bool more) => throw Undefined("acknowledged");

        public void Stop() => throw Undefined("stop");
    }

    // TypedArray.prototype.set(bytes, address): a RangeError when they do not fit (kept from Node: two-chips.mjs stops
    // with it, uncaught)
    private static void Set(byte[] target, long address, byte[] bytes)
    {
        if (address < 0 || address + bytes.Length > target.Length)
        {
            throw new UncaughtException("RangeError", "offset is out of bounds");
        }

        bytes.CopyTo(target, address);
    }

    /// <summary>A chip started at its image, with what every kind has in common: its name, its time, its lines (two-chips.mjs's Chip).</summary>
    private abstract class Chip(string name, TextWriter stdout)
    {
        private readonly List<byte> _line = [];

        public string Name => name;

        /// <summary>Set when the program hit a breakpoint (two-chips.mjs's broken, not null).</summary>
        public bool Broken { get; protected set; }

        /// <summary>The chip's time, in nanoseconds (clock.nanos).</summary>
        public abstract double Nanos { get; }

        /// <summary>Runs <paramref name="callback"/> <paramref name="nanos"/> from now, on the chip's clock (alarm).</summary>
        public abstract void Alarm(double nanos, Action callback);

        public abstract uint Pc { get; }

        public abstract IReadOnlyList<II2cBusTarget> Targets { get; }

        public abstract IReadOnlyList<ISpiBusPeripheral> Peripherals { get; }

        public void Warn(string text) => Log($"! {text}");

        /// <summary>A byte of its first serial port: each line printed (Latin-1, without a carriage return at its end).</summary>
        public void Serial(uint value)
        {
            if (value != 0x0a)
            {
                _line.Add(unchecked((byte)value));
                return;
            }

            Log(StripCr(Latin1(_line)));
            _line.Clear();
        }

        public void Log(string text)
        {
            stdout.Write($"{Milliseconds(Nanos)} {name}: {text}");
            stdout.Write('\n');
        }

        public abstract II2cBusController I2cController(int bus);

        public abstract double I2cBitNanos(int bus);

        public abstract ISpiBusController SpiController(int bus);

        /// <summary>What it does with a pin ("low", "high" or "input"), now and at each change.</summary>
        public abstract void Show(double pin, Action<string> changed);

        /// <summary>A serial port as an end of the line between the chips (stop: two-chips.mjs's stop, for a port it has not).</summary>
        public abstract UartWire.IEnd UartEnd(int port, Func<string, int, Exception> stop);

        /// <summary>An output's level: low(true or false) now and at each change.</summary>
        public abstract void Watch(double pin, Action<bool> low);

        public abstract void Drive(double pin, bool high);

        /// <summary>One instruction, or asleep until the next alarm but no further than until.</summary>
        public abstract void Step(double until);
    }

    /// <summary>The clock of a chip as uart-wire.mjs takes it from two-chips.mjs: its time, and alarms that are new ones of the chip's at each schedule.</summary>
    private sealed class ChipClock(Chip chip) : IClock
    {
        public double Nanos => chip.Nanos;

        public IAlarm CreateAlarm(Action callback) => new Alarm(chip, callback);

        // { schedule: (nanos) => alarm(nanos, callback) } (rp2350js takes its callbacks otherwise): no cancel
        private sealed class Alarm(Chip chip, Action callback) : IAlarm
        {
            public void Schedule(double deltaNanos) => chip.Alarm(deltaNanos, callback);

            // kept from Node: the object has no cancel (uart-line.mjs never calls it)
            public void Cancel() => throw new UncaughtException("TypeError", "alarm.cancel is not a function");
        }
    }

    /// <summary>The RP2040 and the RP2350, whose simulators have the same shapes (two-chips.mjs's Rp2).</summary>
    private abstract class RpChip(string name, TextWriter stdout) : Chip(name, stdout)
    {
        private readonly HashSet<int> _wired = []; // gpio[pin].wired
        private DeviceMode.Rp2I2cTarget[] _targets = [];
        private DeviceMode.Rp2SpiPeripheral[] _peripherals = [];

        public override IReadOnlyList<II2cBusTarget> Targets => _targets;

        public override IReadOnlyList<ISpiBusPeripheral> Peripherals => _peripherals;

        /// <summary>The length of the chip's gpio array: a pin past it is undefined.</summary>
        protected abstract int GpioCount { get; }

        /// <summary>gpio[pin].value, as rp2040js's GPIOPinState's number (Low 0, High 1, Input 2, InputPullUp 3, ...).</summary>
        protected abstract int PinValue(int pin);

        /// <summary>gpio[pin].addListener: the listener gets the pin's new state, as a number.</summary>
        protected abstract void AddPinListener(int pin, Action<int> listener);

        protected abstract void SetInputValue(int pin, bool high);

        protected abstract bool Waiting { get; }

        protected abstract SimulationClock Clock { get; }

        protected abstract double ClkSys { get; }

        protected abstract IRp2I2c I2c(int bus);

        protected abstract (uint High, uint Low) FsClockPeriods(int bus);

        protected abstract IRp2Spi Spi(int bus);

        protected abstract double ClkPeri { get; }

        protected abstract UartWire.IPl011 Pl011(int port);

        /// <summary>WFI wakes for an interrupt PRIMASK holds back (the RP2350's); true when the core runs.</summary>
        protected abstract bool Wake();

        protected abstract void Execute();

        public override double Nanos => Clock.Nanos;

        /// <summary>
        /// The Rp2 constructor's part: the I2C and SPI controllers in device mode, RESETS resetting them (bits from
        /// <paramref name="i2cBit"/> and <paramref name="spiBit"/>), UART0's bytes as lines, a pin nothing drives following its
        /// pad's pull.
        /// </summary>
        protected void Start(DeviceMode.Rp2I2cTarget[] targets, DeviceMode.Rp2SpiPeripheral[] peripherals, Action<IReadOnlyList<(int Bit, Action Reset)>> resetBlocks,
            int i2cBit, int spiBit, Action<Action<uint>> uart0OnByte)
        {
            _targets = targets;
            _peripherals = peripherals;
            resetBlocks([.. targets.Select((target, bus) => (i2cBit + bus, (Action)target.Reset)),
                .. peripherals.Select((peripheral, bus) => (spiBit + bus, (Action)peripheral.Reset))]);
            uart0OnByte(Serial);

            // a pin nothing drives follows its pad's pull, as run.mjs has it
            for (var index = 0; index < 30; index++)
            {
                var pin = index;
                AddPinListener(pin, state =>
                {
                    if (!_wired.Contains(pin) && state >= 2)
                    {
                        SetInputValue(pin, state == 3);
                    }
                });
            }
        }

        // gpio[pin], undefined past the chip's pins: what two-chips.mjs then does with it throws (kept from Node: V8's
        // TypeError, which the main loop catches in an alarm, and which ends the run with exit code 1 elsewhere)
        private int Gpio(double pin, string error) =>
            pin >= 0 && pin < GpioCount && Math.Floor(pin) == pin ? (int)pin : throw new UncaughtException("TypeError", error);

        private const string READING_ADD_LISTENER = "Cannot read properties of undefined (reading 'addListener')";

        public override II2cBusController I2cController(int bus) => DeviceMode.I2cController(I2c(bus));

        public override double I2cBitNanos(int bus)
        {
            var (high, low) = FsClockPeriods(bus);
            return ((high + low) * 1e9) / ClkSys;
        }

        public override ISpiBusController SpiController(int bus) => DeviceMode.SpiController(Spi(bus), () => ClkPeri);

        public override void Show(double pin, Action<string> changed)
        {
            var gpio = Gpio(pin, READING_ADD_LISTENER);
            void Follow() => changed(PinValue(gpio) == 0 ? "low" : PinValue(gpio) == 1 ? "high" : "input");
            AddPinListener(gpio, _ => Follow());
            Follow();
        }

        public override UartWire.IEnd UartEnd(int port, Func<string, int, Exception> stop)
        {
            var uart = Pl011(port); // (its onByte: () => {}, set there)
            return UartWire.Pl011End(Name, uart, new ChipClock(this), Log);
        }

        public override void Watch(double pin, Action<bool> low)
        {
            var gpio = Gpio(pin, READING_ADD_LISTENER);
            void Follow() => low(PinValue(gpio) == 0);
            AddPinListener(gpio, _ => Follow());
            Follow();
        }

        public override void Drive(double pin, bool high)
        {
            var gpio = Gpio(pin, "Cannot set properties of undefined (setting 'wired')");
            _wired.Add(gpio);
            SetInputValue(gpio, high);
        }

        public override void Step(double until)
        {
            foreach (var target in _targets)
            {
                target.Poll();
            }

            foreach (var peripheral in _peripherals)
            {
                peripheral.Poll();
            }

            if (Waiting && !Wake())
            {
                var clock = Clock;
                var next = clock.NextAlarm is not null ? clock.NanosToNextAlarm : double.PositiveInfinity;
                clock.Tick(Math.Max(Math.Min(next > 0 ? next : 100, until - clock.Nanos), 1));
                return;
            }

            Execute();
        }
    }

    /// <summary>The RP2040 (two-chips.mjs's Rp2040): rp2040js's, boot2 copied to RAM and run with lr 0.</summary>
    private sealed class Rp2040Chip : RpChip
    {
        private readonly RP2040 _mcu;
        private readonly SimulationClock _clock = new();

        public Rp2040Chip(string name, Image image, TextWriter stdout, TextWriter stderr)
            : base(name, stdout)
        {
            var mcu = _mcu = new RP2040(_clock);
            mcu.Logger = new ConsoleLogger(LogLevel.Error, stdout, stderr, true);
            mcu.ConsoleWarn = stderr;
            foreach (var (address, bytes) in image.Blocks)
            {
                Set(mcu.Flash, address, bytes);
            }

            Start([.. mcu.I2c.Select(i2c => DeviceMode.TargetMode(mcu, i2c, Warn))],
                [.. mcu.Spi.Select(spi => DeviceMode.PeripheralMode(mcu, spi, Warn))],
                blocks => DeviceMode.ResetBlocks((RPReset)mcu.Peripherals[0x4000c], blocks), 3, 16,
                onByte => mcu.Uart[0].OnByte = onByte);

            // the boot ROM's part: boot2 in RAM, run with lr 0 (run.mjs checks its CRC too)
            mcu.Flash.AsSpan(0, 256).CopyTo(mcu.Sram.AsSpan((int)(BOOT2_RAM - 0x20000000)));
            var core = mcu.Core;
            core.SP = BOOT2_RAM;
            core.LR = 0;
            core.PC = BOOT2_RAM;
            mcu.OnBreak = _ => Broken = true;
            // the NVIC clears an interrupt's pending bit as its handler starts (ARMv6-M ARM B3.4.1), and a block whose line is
            // still high sets it again (poll); rp2040js leaves it to the block, so one the program made pending would never
            // end (docs/contributing/chipsim-rp2.md's kept table: two-chips.mjs clears it for the I2C and SPI interrupts,
            // run.mjs does not)
            // kept from rp2040js: the handler starts at its vector's address with bit 0 still set (the ARMv6-M ARM's
            // ExceptionTaken drops it): run.mjs clears it as the handler starts, two-chips.mjs does not, nor does this
            var enter = core.ExceptionEntry;
            core.ExceptionEntry = number =>
            {
                if (mcu.I2c.Any(i2c => i2c.Irq == number - 16) || mcu.Spi.Any(spi => spi.Irq == number - 16))
                {
                    core.PendingInterrupts &= ~(1 << (number - 16));
                }

                enter(number);
            };
        }

        public override uint Pc => _mcu.Core.PC;

        public override void Alarm(double nanos, Action callback) => _clock.CreateAlarm(callback).Schedule(nanos);

        protected override int GpioCount => _mcu.Gpio.Length;

        protected override int PinValue(int pin) => (int)_mcu.Gpio[pin].Value;

        protected override void AddPinListener(int pin, Action<int> listener) => _mcu.Gpio[pin].AddListener((state, _) => listener((int)state));

        protected override void SetInputValue(int pin, bool high) => _mcu.Gpio[pin].SetInputValue(high);

        protected override bool Waiting => _mcu.Core.Waiting;

        protected override SimulationClock Clock => _clock;

        protected override double ClkSys => _mcu.ClkSys;

        protected override double ClkPeri => _mcu.ClkPeri;

        protected override IRp2I2c I2c(int bus) => _mcu.I2c[bus];

        protected override (uint High, uint Low) FsClockPeriods(int bus) => (_mcu.I2c[bus].FsClockHighPeriod, _mcu.I2c[bus].FsClockLowPeriod);

        protected override IRp2Spi Spi(int bus) => _mcu.Spi[bus];

        protected override UartWire.IPl011 Pl011(int port)
        {
            _mcu.Uart[port].OnByte = _ => { };
            return new UartWire.Rp2040Pl011(_mcu.Uart[port], _mcu);
        }

        protected override bool Wake() => false;

        protected override void Execute()
        {
            var cycles = _mcu.Core.ExecuteInstruction();
            _clock.Tick((cycles * 1e9) / _mcu.ClkSys);
        }
    }

    /// <summary>
    /// Read-only answers of blocks rp2350js does not model (as tools/rp2350-sim/run.mjs has them: XOSC stable, PLL_USB
    /// locked): two-chips.mjs's Answers, which keeps nothing written.
    /// </summary>
    private sealed class Answers(Dictionary<uint, uint> answers) : Rp2350Peripheral
    {
        public uint ReadUint32(uint offset) => answers.GetValueOrDefault(offset);

        public uint ReadUint32ViaCore(uint offset, int core) => ReadUint32(offset);

        public void WriteUint32(uint offset, long value)
        {
        }

        public void WriteUint32ViaCore(uint offset, long value, int core)
        {
        }

        public void WriteUint32Atomic(uint offset, long value, uint atomicType)
        {
        }

        // kept from Node: two-chips.mjs's Answers has no byteAddressable, so a byte or halfword write to one of these blocks
        // throws there (V8's TypeError, which the main loop catches)
        public bool ByteAddressable() => throw new UncaughtException("TypeError", "peripheral.byteAddressable is not a function");
    }

    /// <summary>The RP2350 (two-chips.mjs's Rp2350): rp2350js's, booted by its boot ROM from reset.</summary>
    private sealed class Rp2350Chip : RpChip
    {
        private readonly Rp2350Mcu _mcu;

        public Rp2350Chip(string name, Image image, uint[] bootrom, TextWriter stdout, TextWriter stderr)
            : base(name, stdout)
        {
            // new RP2350({ coreArch: 'arm' }), whose constructor copies its A2 boot ROM in before its first reset
            var mcu = _mcu = new Rp2350Mcu(new Rp2350Options { Bootrom = bootrom });
            mcu.Logger = new ConsoleLogger(LogLevel.Error, stdout, stderr, true);
            mcu.ConsoleWarn = stderr;
            foreach (var (address, bytes) in image.Blocks)
            {
                Set(mcu.Flash, address, bytes);
            }

            mcu.Peripherals[0x40048] = new Answers(new() { [0x04] = 0x80001000 });
            mcu.Peripherals[0x40058] = new Answers(new() { [0x00] = 0x80000000 });
            mcu.Peripherals[0x40108] = new Answers([]);
            // the NVIC's priorities and SysTick where the architecture has them (run.mjs's fixSystemRegisters says why)
            var ppb = mcu.Ppb;
            static uint Moved(uint offset) => offset is >= 0xe400 and <= 0xe43f ? offset + 0x100
                : offset is >= 0xe010 and <= 0xe01f ? offset + 0x10 : offset;
            ppb.ReplacedReadUint32ViaCore = (offset, core) => ppb.ReadUint32ViaCore(Moved(offset), core);
            ppb.ReplacedWriteUint32ViaCore = (offset, value, core) => ppb.WriteUint32ViaCore(Moved(offset), value, core);
            mcu.Reset();
            Start([.. mcu.I2c.Select(i2c => DeviceMode.TargetMode(mcu, i2c, Warn))],
                [.. mcu.Spi.Select(spi => DeviceMode.PeripheralMode(mcu, spi, Warn))],
                blocks => DeviceMode.ResetBlocks(mcu.Resets, blocks), 4, 18,
                onByte => mcu.Uart[0].OnByte = onByte);
            mcu.Core[0].OnBreak = _ => Broken = true;
        }

        public override uint Pc => _mcu.Core[0].PC;

        public override void Alarm(double nanos, Action callback) => _mcu.Clock.CreateAlarm(callback).Schedule(nanos);

        protected override int GpioCount => _mcu.Gpio.Length;

        protected override int PinValue(int pin) => (int)_mcu.Gpio[pin].Value;

        protected override void AddPinListener(int pin, Action<int> listener) => _mcu.Gpio[pin].AddListener((state, _) => listener((int)state));

        protected override void SetInputValue(int pin, bool high) => _mcu.Gpio[pin].SetInputValue(high);

        protected override bool Waiting => _mcu.Core[0].Waiting;

        protected override SimulationClock Clock => _mcu.Clock;

        protected override double ClkSys => _mcu.ClkSys;

        protected override double ClkPeri => _mcu.ClkPeri;

        protected override IRp2I2c I2c(int bus) => _mcu.I2c[bus];

        protected override (uint High, uint Low) FsClockPeriods(int bus) => (_mcu.I2c[bus].FsClockHighPeriod, _mcu.I2c[bus].FsClockLowPeriod);

        protected override IRp2Spi Spi(int bus) => _mcu.Spi[bus];

        protected override UartWire.IPl011 Pl011(int port)
        {
            _mcu.Uart[port].OnByte = _ => { };
            return new UartWire.Rp2350Pl011(_mcu.Uart[port], _mcu);
        }

        // WFI wakes for an interrupt PRIMASK holds back (run.mjs's wakeForMaskedInterrupt, as two-chips.mjs has it: any
        // enabled interrupt pending, whatever its priority)
        protected override bool Wake()
        {
            var state = _mcu.Ppb.CoreState[0];
            var core = _mcu.Core[0];
            if (core.Regs.Primask != 0 && ((state.NvicPending[0] & state.NvicEnabled[0]) != 0 || (state.NvicPending[1] & state.NvicEnabled[1]) != 0))
            {
                core.Waiting = false;
            }

            return !core.Waiting;
        }

        protected override void Execute() => _mcu.Step();
    }

    /// <summary>An Arduino Uno (or a Nano): the ATmega328P at 16 MHz (two-chips.mjs's Uno).</summary>
    private sealed class UnoChip : Chip
    {
        private readonly AvrCpu _cpu;
        private readonly AvrIoPort[] _ports;
        private readonly HashSet<double> _wired = [];
        private readonly AvrUsart _usart;
        private readonly AvrTwi _twi;
        private readonly AvrSpi _spi;
        private readonly II2cBusTarget[] _targets;
        private readonly ISpiBusPeripheral[] _peripherals;

        public UnoChip(string name, Image image, TextWriter stdout)
            : base(name, stdout)
        {
            var bytes = new byte[0x8000];
            foreach (var (address, data) in image.Blocks)
            {
                Set(bytes, address, data);
            }

            var program = new ushort[0x4000];
            Buffer.BlockCopy(bytes, 0, program, 0, bytes.Length); // (a Uint16Array over the bytes: little-endian)
            var cpu = _cpu = new AvrCpu(program, 2048);
            foreach (var config in (AvrTimerConfig[])[AvrTimer.Timer0Config, AvrTimer.Timer1Config, AvrTimer.Timer2Config])
            {
                _ = new AvrTimer(cpu, config);
            }

            _ports = [.. ((AvrPortConfig[])[AvrIoPort.PortDConfig, AvrIoPort.PortBConfig, AvrIoPort.PortCConfig]).Select((config, index) =>
            {
                var port = new AvrIoPort(cpu, config);
                port.AddListener((_, _) =>
                {
                    for (var bit = 0; bit < 8; bit++)
                    {
                        if (!_wired.Contains(index * 8 + bit))
                        {
                            port.SetPin(bit, port.PinState(bit) == AvrPinState.InputPullUp); // follows its pull-up
                        }
                    }
                });
                return port;
            })];
            _usart = new AvrUsart(cpu, AvrUsart.Usart0Config, UNO_HZ) { OnByteTransmit = value => Serial(value) };
            _twi = new AvrTwi(cpu, AvrTwi.TwiConfig, UNO_HZ);
            _spi = new AvrSpi(cpu, AvrSpi.SpiConfig, UNO_HZ);
            _targets = [DeviceMode.BusTarget(AvrDeviceMode.TargetMode(cpu, _twi, Warn))];
            _peripherals = [DeviceMode.BusPeripheral(AvrDeviceMode.PeripheralMode(cpu, _spi, Warn))];
        }

        public override double Nanos => (_cpu.Cycles * 1e9) / UNO_HZ;

        public override void Alarm(double nanos, Action callback) => _cpu.AddClockEvent(callback, (long)JsText.Round((nanos * UNO_HZ) / 1e9));

        public override uint Pc => unchecked((uint)(_cpu.Pc * 2));

        public override IReadOnlyList<II2cBusTarget> Targets => _targets;

        public override IReadOnlyList<ISpiBusPeripheral> Peripherals => _peripherals;

        // D0-D7 are port D, D8-D13 port B, A0-A5 port C
        private static (int Port, int Bit) Place(double pin) =>
            pin < 8 ? (0, Js.ToInt32(pin)) : pin < 14 ? (1, Js.ToInt32(pin - 8)) : (2, Js.ToInt32(pin - 14));

        // avr8js's TWI with the callbacks rp2040js's I2C has
        public override II2cBusController I2cController(int bus)
        {
            var controller = new TwiController(_twi);
            _twi.EventHandler = controller;
            return controller;
        }

        public override double I2cBitNanos(int bus) => 1e9 / _twi.SclFrequency;

        public override ISpiBusController SpiController(int bus) => new SpiControllerOf(_cpu, _spi);

        public override void Show(double pin, Action<string> changed)
        {
            var (port, bit) = Place(pin);
            void Follow()
            {
                var state = _ports[port].PinState(bit);
                changed(state == AvrPinState.Low ? "low" : state == AvrPinState.High ? "high" : "input");
            }

            _ports[port].AddListener((_, _) => Follow());
            Follow();
        }

        public override UartWire.IEnd UartEnd(int port, Func<string, int, Exception> stop) => port == 0
            ? UartWire.Usart0End(Name, _usart, _cpu, UNO_HZ, () => _ports[0].PinState(1) != AvrPinState.Low,
                changed => _ports[0].AddListener((_, _) => changed()), Log)
            : throw stop("an Uno has one serial port, 0.", 2);

        public override void Watch(double pin, Action<bool> low)
        {
            var (port, bit) = Place(pin);
            void Follow() => low(_ports[port].PinState(bit) == AvrPinState.Low);
            _ports[port].AddListener((_, _) => Follow());
            Follow();
        }

        public override void Drive(double pin, bool high)
        {
            var (port, bit) = Place(pin);
            _wired.Add(port * 8 + (pin < 8 ? pin : pin < 14 ? pin - 8 : pin - 14)); // (this.wired.add(port * 8 + bit): numbers)
            _ports[port].SetPin(bit, high);
        }

        public override void Step(double until)
        {
            var cpu = _cpu;
            var opcode = cpu.Pc < cpu.ProgMem.Length ? cpu.ProgMem[cpu.Pc] : -1;
            if (opcode == 0x9598)
            {
                Broken = true; // BREAK: the runtime's stop after a failure
            }
            else if (opcode == 0x9588 && !cpu.InterruptsEnabled)
            {
                cpu.Cycles += (long)Math.Max(1, Math.Ceiling(((until - Nanos) * UNO_HZ) / 1e9)); // SLEEP: the program is over
                cpu.Tick();
            }
            else
            {
                AvrInstruction.Execute(cpu);
                cpu.Tick();
            }
        }

        /// <summary>avr8js's TWI as rp2040js's I2C's callbacks: twi.eventHandler calls them, the Complete methods answer.</summary>
        private sealed class TwiController(AvrTwi twi) : II2cBusController, IAvrTwiEventHandler
        {
            private Action<bool>? _onStart;
            private Action<int, int>? _onConnect;
            private Action<int>? _onWriteByte;
            private Action<bool>? _onReadByte;
            private Action? _onStop;

            public Action<bool> OnStart { set => _onStart = value; }

            public Action<int, int> OnConnect { set => _onConnect = value; }

            public Action<int> OnWriteByte { set => _onWriteByte = value; }

            public Action<bool> OnReadByte { set => _onReadByte = value; }

            public Action OnStop { set => _onStop = value; }

            public void CompleteStart() => twi.CompleteStart();

            public void CompleteConnect(bool answered) => twi.CompleteConnect(answered);

            public void CompleteWrite(bool taken) => twi.CompleteWrite(taken);

            public void CompleteRead(int value) => twi.CompleteRead(unchecked((byte)value));

            public void CompleteStop() => twi.CompleteStop();

            void IAvrTwiEventHandler.Start(bool repeated) => _onStart!(repeated);

            void IAvrTwiEventHandler.Stop() => _onStop!();

            void IAvrTwiEventHandler.ConnectToSlave(byte addr, bool write) => _onConnect!(addr, write ? 0 : 1);

            void IAvrTwiEventHandler.WriteByte(byte value) => _onWriteByte!(value);

            void IAvrTwiEventHandler.ReadByte(bool ack) => _onReadByte!(ack);
        }

        /// <summary>avr8js's SPI as wireSpi takes a controller: its mode (CPOL and CPHA from SPCR), a bit's time, the byte's callbacks.</summary>
        private sealed class SpiControllerOf(AvrCpu cpu, AvrSpi spi) : ISpiBusController
        {
            public int Mode() => (cpu.Data[AvrSpi.SpiConfig.SPCR] >> 2) & 3;

            public double BitNanos() => 1e9 / spi.SpiFrequency;

            public Action<int> OnTransmit { set => spi.OnByte = transmitted => value(transmitted); }

            public void CompleteTransmit(int value) => spi.CompleteTransfer(value);
        }
    }

    // the options' patterns: JavaScript's \d is [0-9], and its $ (without the m flag) the end of the text
    [GeneratedRegex(@"\A([0-9]+(?:\.[0-9]+)?)\z")]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"\A([0-9]+)\z")]
    private static partial Regex WholePattern();

    [GeneratedRegex(@"\A([01])=([01])\z")]
    private static partial Regex PairPattern();

    [GeneratedRegex(@"\A([01])=([01])@([0-9]+)=([0-9]+)\z")]
    private static partial Regex SpiPattern();

    [GeneratedRegex(@"\A([0-9]+(?:\.[0-9]+)?)us@([0-9]+(?:\.[0-9]+)?)ms\z")]
    private static partial Regex LowPattern();

    [GeneratedRegex(@"\A([AB])([0-9]+)=(high|low)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z")]
    private static partial Regex InputPattern();

    [GeneratedRegex(@"\A[AB]([0-9]+)\z")]
    private static partial Regex ShowPattern();

    [GeneratedRegex(@"\A([0-9]+)=([0-9]+)\z")]
    private static partial Regex WirePattern();
}
