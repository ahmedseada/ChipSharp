// Ported to C# from tools/rp2040-sim/usb-classes.mjs (ChipSharp's own): the PC's side of the USB classes a program has
// beside its console (ChipSharp.Hardware's UsbKeyboard, UsbMouse, UsbGamepad, UsbMidi and UsbDisk), for the USB host
// (UsbHost.cs): it finds their interfaces in the configuration, asks each what a PC's driver asks, reads and writes their
// endpoints, and prints what comes; usb-classes.mjs's comment says what each class does and prints, and what its options
// (--usb-lights, --usb-midi, --usb-scsi, --usb-disk-read, --usb-disk-raw, --usb-disk-reset, --usb-control) ask. What is
// wrong is a "USB error: ..." of the host's (exit code 3). The same code, line for line; where the JavaScript reads past the
// end of an array (undefined), the port says what it reads.

using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Rp2;

/// <summary>usb-classes.mjs's UsbClasses: the host's side of the HID, MIDI and mass storage functions.</summary>
public sealed partial class UsbClasses
{
    public static readonly FrozenSet<string> CLASS_OPTIONS = new[]
    {
        "--usb-lights", "--usb-midi", "--usb-scsi", "--usb-disk-read", "--usb-disk-raw", "--usb-disk-reset", "--usb-control",
    }.ToFrozenSet();

    public const string CLASS_USAGE = "[--usb-lights <0-31>@<milliseconds>ms]... [--usb-midi <hex>@<milliseconds>ms]... " +
        "[--usb-scsi <hex>[:in:<bytes>|:out:<hex>*<times>|:file:<path>]@<milliseconds>ms]... " +
        "[--usb-disk-read <file>@<milliseconds>ms]... [--usb-disk-raw <hex>@<milliseconds>ms]... " +
        "[--usb-disk-reset 1@<milliseconds>ms]... [--usb-control <hex>[:<hex>]@<milliseconds>ms]...";

    // ---- What a PC with the US English layout types ----------------------------------------------------------------------

    private const string PLAIN = "abcdefghijklmnopqrstuvwxyz1234567890\n\x1b\b\t -=[]\\\0;'`,./"; // usages 4 to 56 (HUT 10)
    private const string SHIFTED = "ABCDEFGHIJKLMNOPQRSTUVWXYZ!@#$%^&*()\n\x1b\b\t _+{}|\0:\"~<>?";

    private static readonly FrozenDictionary<double, string> APPLICATIONS = new Dictionary<double, string>
    {
        [0x10006] = "keyboard", [0x10002] = "mouse", [0x10005] = "gamepad",
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<double, string> NAMES = new Dictionary<double, string>
    {
        [0x10030] = "X", [0x10031] = "Y", [0x10032] = "Z", [0x10035] = "Rz", [0x10038] = "Wheel", [0x10039] = "Hat",
    }.ToFrozenDictionary();

    private readonly UsbHost _host;
    private Dictionary<string, object> _endpoints = []; // "4 in" to what reads or writes it
    private Hid? _hid;
    private Pair? _midi;
    private Pair? _disk;
    private HashSet<string> _halts = []; // "5 in" whose buffer the device made a STALL
    private Dictionary<int, OutQueue> _outs = []; // an OUT endpoint's packets to send: { packets, then }
    private string _typed = "";
    private HashSet<int> _held = [];

    public UsbClasses(UsbHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    // MESSAGES: a channel message's text, by its code index
    private static string? Message(int head, int a, int b) => head switch
    {
        8 => $"note off {Int(a)}, velocity {Int(b)}",
        9 => $"note on {Int(a)}, velocity {Int(b)}",
        10 => $"key pressure {Int(a)}, {Int(b)}",
        11 => $"control {Int(a)}, {Int(b)}",
        12 => $"program {Int(a)}",
        13 => $"channel pressure {Int(a)}",
        14 => $"pitch bend {Int((a | (b << 7)) - 8192)}",
        _ => null,
    };

    // ---- Options --------------------------------------------------------------------------------------------------------

    // parseHex: the bytes of pairs of hex digits (white space between allowed), or null (undefined is not hex either)
    private static byte[]? ParseHex(string? text) =>
        text is not null && HexBytesPattern().IsMatch(text) ? Convert.FromHexString(JsSpacePattern().Replace(text, "")) : null;

    /// <summary>usb-classes.mjs's parseClassOption: one of <see cref="CLASS_OPTIONS"/> into usb's actions: null, or why it is wrong.</summary>
    public static string? ParseClassOption(string arg, string value, UsbOptions usb)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(usb);
        var match = ClassPattern().Match(value);
        if (!match.Success)
        {
            return $"{arg} needs its time, e.g. ...@500ms, not '{value}'.";
        }

        var text = match.Groups[1].Value;
        var at = Rp2040Run.JsNumber(match.Groups[2].Value);
        if (arg == "--usb-lights")
        {
            var lights = Rp2040Run.JsNumber(text);
            if (!(double.IsFinite(lights) && Math.Floor(lights) == lights) || lights < 0 || lights > 31)
            {
                return $"--usb-lights takes a number from 0 to 31, not '{text}'.";
            }

            usb.Actions.Add(new UsbAction(at, classes => classes.Lights((int)lights)));
            return null;
        }

        if (arg == "--usb-midi")
        {
            var bytes = ParseHex(text);
            if (bytes is null)
            {
                return $"--usb-midi takes bytes in hex, e.g. \"09 90 3c 64\", not '{text}'.";
            }

            usb.Actions.Add(new UsbAction(at, classes => classes.MidiSend(Ints(bytes))));
            return null;
        }

        if (arg == "--usb-disk-read")
        {
            usb.Actions.Add(new UsbAction(at, classes => classes.DiskRead(text)));
            return null;
        }

        if (arg == "--usb-disk-reset")
        {
            usb.Actions.Add(new UsbAction(at, classes => classes.DiskQueue(then => classes.Recover(then))));
            return null;
        }

        if (arg == "--usb-disk-raw")
        {
            var bytes = ParseHex(text);
            if (bytes is null)
            {
                return $"--usb-disk-raw takes bytes in hex, not '{text}'.";
            }

            usb.Actions.Add(new UsbAction(at, classes => classes.DiskRaw(Ints(bytes))));
            return null;
        }

        if (arg == "--usb-scsi")
        {
            var scsi = ScsiPattern().Match(text);
            var command = ParseHex(scsi.Success ? scsi.Groups[1].Value : "x");
            var kind = scsi.Success && scsi.Groups[2].Success ? scsi.Groups[2].Value : null;
            var rest = scsi.Success && scsi.Groups[3].Success ? scsi.Groups[3].Value : null;
            var repeat = ScsiRepeatPattern().Match(rest ?? "");
            var pattern = repeat.Success ? repeat.Groups[1].Value : null;
            var times = repeat.Success && repeat.Groups[2].Success ? repeat.Groups[2].Value : null;
            // (a file that cannot be read is an uncaught exception in Node, a crash of the harness; here it is .NET's)
            var output = kind == "file" ? File.ReadAllBytes(rest!) : kind == "out" ? ParseHex(pattern) : null;
            if (command is null || command.Length < 1 || command.Length > 16 || (kind == "out" && output is null) ||
                (kind == "in" && !DigitsPattern().IsMatch(rest!)))
            {
                return "--usb-scsi takes a command of 1 to 16 bytes in hex, then \":in:<bytes>\", \":out:<hex>*<times>\" or \":file:<path>\", " +
                    $"not '{text}'.";
            }

            List<int>? data = null;
            if (output is not null)
            {
                if (kind == "file")
                {
                    data = Ints(output);
                }
                else
                {
                    data = [];
                    var copies = Rp2040Run.JsNumber(times ?? "1");
                    for (var copy = 0; copy < copies; copy++)
                    {
                        data.AddRange(Ints(output));
                    }
                }
            }

            var expected = kind == "in" ? Rp2040Run.JsNumber(rest!) : 0;
            usb.Actions.Add(new UsbAction(at, classes => classes.ScsiPrinted(Ints(command), expected, data is null ? null : [.. data])));
            return null;
        }

        var split = text.Split(':');
        var setup = ParseHex(split[0]);
        var controlData = split.Length > 1 ? ParseHex(split[1]) : null;
        if (setup?.Length != 8 || (split.Length > 1 && controlData is null))
        {
            return $"--usb-control takes the 8 bytes of a SETUP packet in hex, and the data after a ':', not '{text}'.";
        }

        usb.Actions.Add(new UsbAction(at, classes => classes.Control(Ints(setup), controlData is null ? null : Ints(controlData))));
        return null;
    }

    // ---- The report descriptor -------------------------------------------------------------------------------------------

    // The report descriptor's reports: "<type> <id>" (type input, output or feature) to { application (the usage of its
    // top-level collection), bits, fields }, in the order they first come; and what is wrong with it.
    private static (OrderedDictionary<string, HidReport> Reports, List<string> Errors) ParseReportDescriptor(List<int> bytes)
    {
        var reports = new OrderedDictionary<string, HidReport>();
        var errors = new List<string>();
        var stack = new Stack<Globals>();
        var globals = new Globals();
        var locals = new Locals();
        var collections = new List<(double Kind, double Usage)>();
        for (var at = 0; at < bytes.Count;)
        {
            var prefix = bytes[at];
            var length = (prefix & 3) switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
            var kind = (prefix >> 2) & 3;
            var tag = prefix >> 4;
            if (at + 1 + length > bytes.Count)
            {
                errors.Add($"an item of {Int(length)} bytes at {Int(at)} runs past the end");
                break;
            }

            double value = 0;
            for (var i = 0; i < length; i++)
            {
                value += bytes[at + 1 + i] * Math.Pow(2, 8 * i);
            }

            var signed = length > 0 && value >= Math.Pow(2, 8 * length - 1) ? value - Math.Pow(2, 8 * length) : value;
            var usage = length == 4 ? value : globals.Page * 65536 + value;
            at += 1 + length;
            if (kind == 1)
            {
                // global items (6.2.2.7)
                if (tag == 10)
                {
                    stack.Push(globals with { });
                }
                else if (tag == 11)
                {
                    globals = stack.Count > 0 ? stack.Pop() : globals;
                }
                else
                {
                    globals = tag switch
                    {
                        0 => globals with { Page = value },
                        1 => globals with { Min = signed },
                        2 => globals with { Max = signed },
                        7 => globals with { Size = value },
                        8 => globals with { Id = value },
                        9 => globals with { Count = value },
                        _ => globals, // physicalMin, physicalMax, exponent, unit and the reserved tags: not read
                    };
                }
            }
            else if (kind == 2)
            {
                // local items (6.2.2.8)
                if (tag == 0)
                {
                    locals.Usages.Add(usage);
                }
                else if (tag == 1)
                {
                    locals.Low = usage;
                }
                else if (tag == 2)
                {
                    // for (let each = locals.low; each <= usage; each++): with no minimum, the loop's first value is null, which
                    // <= and ++ take as 0 (the usages are kept as runs, so that a wide range takes no room)
                    if ((locals.Low ?? 0) <= usage)
                    {
                        var from = locals.Low ?? 1;
                        if (locals.Low is null)
                        {
                            locals.Usages.Add(null);
                        }

                        if (from <= usage)
                        {
                            locals.Usages.AddRange(from, Math.Floor(usage - from) + 1);
                        }
                    }
                }
            }
            else if (kind == 0)
            {
                // main items (6.2.2.4)
                if (tag == 10)
                {
                    collections.Add((value, locals.Usages.Count > 0 ? locals.Usages[0] ?? 0 : 0)); // (?? takes null as missing too)
                }
                else if (tag == 12)
                {
                    if (collections.Count == 0)
                    {
                        errors.Add("an End Collection with no collection open");
                    }
                    else
                    {
                        collections.RemoveAt(collections.Count - 1);
                    }
                }
                else
                {
                    var type = tag switch { 8 => "input", 9 => "output", 11 => "feature", _ => "undefined" };
                    var key = $"{type} {JsText.Number(globals.Id)}";
                    if (!reports.TryGetValue(key, out var report))
                    {
                        report = new HidReport(collections.Count > 0 ? collections[0].Usage : 0, globals.Id != 0 ? 8 : 0);
                    }

                    report.Fields.Add(new Field(report.Bits, globals.Page, locals.Usages, globals.Size, globals.Count, globals.Min,
                        globals.Max, (Js.ToInt32(value) & 1) != 0, (Js.ToInt32(value) & 2) != 0, (Js.ToInt32(value) & 4) != 0,
                        (Js.ToInt32(value) & 64) != 0));
                    report.Bits += globals.Size * globals.Count;
                    reports[key] = report;
                }

                locals = new Locals();
            }
        }

        if (collections.Count > 0)
        {
            errors.Add($"{Int(collections.Count)} collections are not ended");
        }

        foreach (var (key, report) in reports)
        {
            if (report.Bits % 8 != 0)
            {
                errors.Add($"the {key} report has {JsText.Number(report.Bits)} bits");
            }
        }

        return (reports, errors);
    }

    // Each control of a report: { usage, value } of the variable ones, { usage } of the array's that are held.
    private static List<HidControl> ReadReport(HidReport report, List<int> bytes)
    {
        int Bit(double at)
        {
            var index = Js.ToInt32(at) >> 3;
            var value = index >= 0 && index < bytes.Count ? bytes[index] : 0;
            return (value >> (Js.ToInt32(at) & 7)) & 1;
        }

        var controls = new List<HidControl>();
        foreach (var field in report.Fields)
        {
            for (var i = 0; i < field.Count && !field.Constant; i++)
            {
                double value = 0;
                for (var b = 0; b < field.Size; b++)
                {
                    value += Bit(field.At + i * field.Size + b) * Math.Pow(2, b);
                }

                if (field.Min < 0 && value >= Math.Pow(2, field.Size - 1))
                {
                    value -= Math.Pow(2, field.Size);
                }

                var outside = value < field.Min || value > field.Max;
                if (field.Variable)
                {
                    var index = Math.Min(i, field.Usages.Count - 1);
                    controls.Add(new HidControl(index >= 0 ? field.Usages[index] : UsageList.Undefined, outside ? null : value, outside, field));
                }
                else if (!outside && value != 0)
                {
                    var index = value - field.Min;
                    controls.Add(new HidControl(index >= 0 && index < field.Usages.Count ? field.Usages[index] : UsageList.Undefined, 1, false, field));
                }
            }
        }

        return controls;
    }

    // ---- The host's side of the classes --------------------------------------------------------------------------------

    // The configuration's interfaces after the console's; what each is, printed.
    internal void Configuration(List<int> bytes)
    {
        _endpoints = [];
        _hid = null;
        _midi = null;
        _disk = null;
        _halts = [];
        _outs = [];
        var interfaces = new List<Interface>();
        for (var at = 0; at + 1 < bytes.Count && bytes[at] >= 2; at += bytes[at])
        {
            var descriptor = bytes.Skip(at).Take(bytes[at]).ToList();
            int? D(int i) => i < descriptor.Count ? descriptor[i] : null;
            if (descriptor[1] == 4)
            {
                interfaces.Add(new Interface(D(2), D(4), descriptor.Skip(5).Take(3).ToList()));
            }
            else if (descriptor[1] == 5)
            {
                interfaces.LastOrDefault()?.Endpoints.Add(new Endpoint(
                    (D(2) ?? 0) & 0x0f, ((D(2) ?? 0) & 0x80) != 0 ? "in" : "out", (D(3) ?? 0) & 3,
                    (D(4) ?? 0) | ((D(5) ?? 0) << 8), D(6)));
            }
            else
            {
                interfaces.LastOrDefault()?.Others.Add(descriptor);
            }
        }

        var seen = new HashSet<string>();
        foreach (var each in interfaces)
        {
            if (each.Endpoints.Count != each.Count)
            {
                _host.Error($"interface {Str(each.Number)} has {Int(each.Endpoints.Count)} endpoints, its bNumEndpoints says {Str(each.Count)}");
            }

            foreach (var endpoint in each.Endpoints)
            {
                if (seen.Contains($"{Int(endpoint.Number)} {endpoint.Direction}"))
                {
                    _host.Error($"endpoint {Int(endpoint.Number)} {endpoint.Direction.ToUpperInvariant()} is in the configuration twice");
                }

                seen.Add($"{Int(endpoint.Number)} {endpoint.Direction}");
            }
        }

        var numbers = interfaces.Select(each => each.Number).ToList();
        int? interfaceCount = bytes.Count > 4 ? bytes[4] : null;
        if (numbers.Where((number, i) => number != i).Any() || numbers.Count != interfaceCount)
        {
            // (Array.join writes undefined as nothing)
            _host.Error($"the configuration's interfaces are {string.Join(", ", numbers.Select(number => number is { } n ? Int(n) : ""))}, " +
                $"its bNumInterfaces says {Str(interfaceCount)}");
        }

        var hid = interfaces.Find(each => each.Kind.Count > 0 && each.Kind[0] == 3);
        if (hid is not null)
        {
            var descriptor = hid.Others.Find(other => other.Count > 1 && other[1] == 0x21);
            var input = hid.Endpoints.Find(endpoint => endpoint.Direction == "in" && endpoint.Type == 3);
            if (descriptor?.Count != 9 || input is null)
            {
                _host.Error("the HID interface has no HID descriptor, or no interrupt IN endpoint");
                return;
            }

            _hid = new Hid(hid.Number, descriptor[7] | (descriptor[8] << 8), input);
            _endpoints[$"{Int(input.Number)} in"] = _hid;
            _host.Print($"USB HID interface {Str(hid.Number)}, interrupt IN 0x8{input.Number.ToString("x", CultureInfo.InvariantCulture)} of {Int(input.Size)} bytes " +
                $"every {Str(input.Interval)} ms");
        }

        var midi = interfaces.Find(each => each.Kind.Count > 1 && each.Kind[0] == 1 && each.Kind[1] == 3);
        if (midi is not null)
        {
            _midi = BulkPair("MIDI", midi);
            var header = midi.Others.Find(other => other.Count > 2 && other[1] == 0x24 && other[2] == 1);
            var jacks = midi.Others.Where(other => other.Count > 1 && other[1] == 0x24).ToList();
            if (header is null || ((header.Count > 5 ? header[5] : 0) | ((header.Count > 6 ? header[6] : 0) << 8)) != jacks.Sum(jack => jack.Count))
            {
                _host.Error("the MIDIStreaming header has not the length of its jacks");
            }
        }

        var disk = interfaces.Find(each => each.Kind.Count > 2 && each.Kind[0] == 8 && each.Kind[1] == 6 && each.Kind[2] == 0x50);
        if (disk is not null)
        {
            _disk = BulkPair("disk", disk);
            if (_disk is not null)
            {
                _disk.Tag = 0x10;
                _disk.Reading = null;
                _disk.Waiting = [];
                _disk.Busy = false;
            }
        }
    }

    // The bulk endpoints of a function with one each way.
    private Pair? BulkPair(string name, Interface function)
    {
        var input = function.Endpoints.Find(endpoint => endpoint.Direction == "in" && endpoint.Type == 2);
        var output = function.Endpoints.Find(endpoint => endpoint.Direction == "out" && endpoint.Type == 2);
        if (input is null || output is null)
        {
            _host.Error($"the {name} interface has no bulk endpoint each way");
            return null;
        }

        var pair = new Pair(function.Number, input, output);
        _endpoints[$"{Int(input.Number)} in"] = pair;
        _endpoints[$"{Int(output.Number)} out"] = pair;
        _host.Print($"USB {name} interface {Str(function.Number)}, bulk IN 0x8{input.Number.ToString("x", CultureInfo.InvariantCulture)} and OUT " +
            $"0x0{output.Number.ToString("x", CultureInfo.InvariantCulture)} of {Int(input.Size)} bytes");
        return pair;
    }

    // ---- Bulk OUT -------------------------------------------------------------------------------------------------------

    // The device made an endpoint's buffer a STALL, or not any more.
    internal void Stalled(int endpoint, string direction, bool halted)
    {
        if (halted)
        {
            _halts.Add($"{Int(endpoint)} {direction}");
            var found = _outs.TryGetValue(endpoint, out var @out);
            if (direction == "out" && found)
            {
                _outs.Remove(endpoint);
                Soon(() => @out!.Then?.Invoke(true));
            }
            else if (direction == "in" && _disk?.Input.Number == endpoint)
            {
                var reading = _disk.Reading; // the packet before the STALL is on its way (onEndpointWrite is 10 microseconds late)
                Soon(() =>
                {
                    if (reading is not null && _disk!.Reading == reading)
                    {
                        ReadEnds(true);
                    }
                });
            }
        }
        else
        {
            _halts.Remove($"{Int(endpoint)} {direction}");
        }
    }

    private void Soon(Action run)
    {
        _host.Io.Alarm(run).Schedule(20e3);
    }

    // bytes to a pair's OUT endpoint, a packet at a time as the device takes them; then at the end (true when it was a STALL).
    private void BulkOut(Pair pair, List<int> bytes, Action<bool>? then = null)
    {
        var output = pair.Output;
        if (_halts.Contains($"{Int(output.Number)} out"))
        {
            Soon(() => then?.Invoke(true));
            return;
        }

        var packets = new List<List<int>>();
        for (var at = 0; at < bytes.Count || at == 0; at += output.Size)
        {
            packets.Add(bytes.Skip(at).Take(output.Size).ToList());
        }

        _outs[output.Number] = new OutQueue([.. _outs.GetValueOrDefault(output.Number)?.Packets ?? [], .. packets], then);
        OutArmed(output.Number);
    }

    internal void OutArmed(int endpoint)
    {
        if (!_outs.TryGetValue(endpoint, out var @out) || !_host.OutReady.ContainsKey(endpoint))
        {
            return;
        }

        if (@out.Packets.Count == 1)
        {
            _outs.Remove(endpoint);
        }

        var packet = @out.Packets[0];
        @out.Packets.RemoveAt(0);
        _host.SendTo(endpoint, packet);
        if (@out.Packets.Count == 0)
        {
            @out.Then?.Invoke(false);
        }
    }

    // ---- The drive --------------------------------------------------------------------------------------------------------

    // Reads up to want bytes of the drive's IN endpoint, a short packet or a STALL ending it: then(bytes, whether a STALL).
    private void BulkIn(double want, Action<List<int>, bool> then)
    {
        var disk = _disk!;
        disk.Reading = new Reading(want, then);
        if (_halts.Contains($"{Int(disk.Input.Number)} in"))
        {
            ReadEnds(true);
        }
        else
        {
            _host.ReadSoon();
        }
    }

    private void ReadEnds(bool stall)
    {
        var reading = _disk!.Reading ?? throw new InvalidOperationException("Cannot destructure property 'got' of 'this.disk.reading' as it is null.");
        _disk.Reading = null;
        Soon(() => reading.Then(reading.Got, stall));
    }

    private void DiskPacket(List<int> bytes)
    {
        var disk = _disk!;
        var reading = disk.Reading ?? throw new InvalidOperationException("Cannot read properties of null (reading 'got')");
        reading.Got.AddRange(bytes);
        if (reading.Got.Count > reading.Want)
        {
            _host.Error($"the drive sent {Int(reading.Got.Count)} bytes, {JsText.Number(reading.Want)} were asked for");
        }

        if (bytes.Count < disk.Input.Size || reading.Got.Count >= reading.Want)
        {
            ReadEnds(false);
        }
    }

    private void ClearHalt(int address, Action then)
    {
        _host.Request([2, 1, 0, 0, address, 0, 0, 0], null, (_, _) =>
        {
            _host.Toggles[$"{Int(address & 0x0f)}{((address & 0x80) != 0 ? "in" : "out")}"] = 0;
            then();
        });
    }

    internal void Recover(Action then)
    {
        var disk = _disk!;
        _host.Print("USB disk: Reset Recovery");
        disk.Reading = null;
        _outs.Remove(disk.Output.Number);
        _host.Request([0x21, 0xff, 0, 0, disk.Number ?? 0, 0, 0, 0], null, (_, _) =>
            ClearHalt(0x80 | _disk!.Input.Number, () => ClearHalt(_disk!.Output.Number, then)));
    }

    // One thing at a time: run(then).
    internal void DiskQueue(Action<Action> run)
    {
        var disk = _disk;
        if (disk is null)
        {
            _host.Error("the device has no drive");
            return;
        }

        disk.Waiting.Add(run);
        void Next()
        {
            var first = disk.Waiting.Count > 0 ? disk.Waiting[0] : null;
            if (first is not null)
            {
                disk.Waiting.RemoveAt(0);
            }

            disk.Busy = first is not null;
            first?.Invoke(() => Soon(Next));
        }

        if (!disk.Busy)
        {
            disk.Busy = true;
            Next();
        }
    }

    // A command by BOT: then({ status, residue, data, stalls, broken: whether both endpoints stayed halted }).
    private void Scsi(List<int> command, double expected, List<int>? @out, Action<ScsiResult> then)
    {
        var disk = _disk!;
        var host = _host;
        var tag = disk.Tag++;
        var length = @out?.Count ?? expected;
        static int[] Word(double value) =>
            [Js.ToInt32(value) & 0xff, (int)(Js.ToUint32(value) >> 8) & 0xff, (int)(Js.ToUint32(value) >> 16) & 0xff, (int)(Js.ToUint32(value) >> 24)];
        var result = new ScsiResult();
        var late = host.Io.Alarm(() => host.Error($"the drive has not answered {UsbHost.Dump(command)} for a second"));
        late.Schedule(1e9);
        void Done()
        {
            late.Cancel();
            then(result);
        }

        void Status(bool again) => BulkIn(13, (bytes, stall) =>
        {
            if (stall && again)
            {
                result.Stalls++;
                ClearHalt(0x80 | disk.Input.Number, () => Status(false));
                return;
            }

            if (stall)
            {
                result.Broken = true;
                Done();
                return;
            }

            int At(int at) => at < bytes.Count ? bytes[at] : 0;
            uint Read(int at) => unchecked((uint)(At(at) | (At(at + 1) << 8) | (At(at + 2) << 16) | (At(at + 3) << 24)));
            result.Status = bytes.Count > 12 ? bytes[12] : double.NaN; // (NaN: JavaScript's undefined, which no comparison holds for)
            result.Residue = Read(8);
            if (bytes.Count != 13 || Read(0) != 0x53425355 || Read(4) != tag || result.Status > 2
                || (result.Status < 2 && result.Residue > length))
            {
                host.Error($"the drive's status is {UsbHost.Dump(bytes)}");
            }

            if (result.Status == 2)
            {
                Recover(Done);
            }
            else
            {
                Done();
            }
        });

        List<int> wrapper = [0x55, 0x53, 0x42, 0x43, .. Word(tag), .. Word(length), @out is null && expected > 0 ? 0x80 : 0, 0,
            command.Count, .. command, .. new int[16 - command.Count]];
        BulkOut(disk, wrapper, stalled =>
        {
            if (stalled)
            {
                result.Stalls++;
                result.Broken = true;
                Done();
            }
            else if (@out is not null && @out.Count > 0)
            {
                BulkOut(disk, @out, halted =>
                {
                    result.Stalls += halted ? 1 : 0;
                    if (halted)
                    {
                        ClearHalt(disk.Output.Number, () => Status(true));
                    }
                    else
                    {
                        Status(true);
                    }
                });
            }
            else if (expected > 0)
            {
                BulkIn(expected, (bytes, halted) =>
                {
                    result.Data = bytes;
                    result.Stalls += halted ? 1 : 0;
                    if (halted)
                    {
                        ClearHalt(0x80 | disk.Input.Number, () => Status(true));
                    }
                    else
                    {
                        Status(true);
                    }
                });
            }
            else
            {
                Status(true);
            }
        });
    }

    internal void ScsiPrinted(List<int> command, double expected, List<int>? @out)
    {
        DiskQueue(then => Scsi(command, expected, @out, result =>
        {
            var says = result.Broken ? "no status, both endpoints halted"
                : result.Status switch { 0 => "passed", 1 => "FAILED", 2 => "PHASE ERROR", _ => "undefined" };
            var data = result.Data;
            _host.Print($"USB disk {UsbHost.Dump(command)}: {says}{(result.Residue != 0 && result.Status != 2 ? $", residue {JsText.Number(result.Residue)}" : "")}" +
                $"{(result.Stalls > 0 ? ", STALL" : "")}{(data.Count > 0 ? $", {Int(data.Count)} bytes: {UsbHost.Dump(data.Take(36))}" : "")}" +
                $"{(data.Count > 36 ? " ..." : "")}");
            then();
        }));
    }

    internal void DiskRead(string file)
    {
        DiskQueue(then => Scsi([0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0], 8, null, result =>
        {
            var data = result.Data;
            if (result.Status != 0 || data.Count != 8)
            {
                _host.Error($"the disk's size cannot be read (status {StatusText(result.Status)})");
                then();
                return;
            }

            var blocks = (double)(((uint)data[0] << 24) | ((uint)data[1] << 16) | ((uint)data[2] << 8) | (uint)data[3]) + 1;
            var all = new List<byte>();
            void More()
            {
                var at = all.Count / 512.0;
                if (at == blocks)
                {
                    WriteFile(file, [.. all]);
                    _host.Print($"USB disk: {JsText.Number(blocks)} blocks read");
                    then();
                    return;
                }

                var count = Math.Min(8, blocks - at);
                Scsi([0x28, 0, (int)(Js.ToUint32(at) >> 24), (int)(Js.ToUint32(at) >> 16) & 255, (int)(Js.ToUint32(at) >> 8) & 255,
                    Js.ToInt32(at) & 255, 0, 0, (int)count, 0], count * 512, null, read =>
                {
                    if (read.Status != 0 || read.Data.Count != count * 512)
                    {
                        _host.Error($"block {JsText.Number(at)} of the disk cannot be read (status {StatusText(read.Status)}, " +
                            $"{Int(read.Data.Count)} bytes)");
                        then();
                        return;
                    }

                    all.AddRange(read.Data.Select(value => (byte)value));
                    More();
                });
            }

            More();
        }));
    }

    // A packet where a command belongs, and what the drive does with the status the PC then asks for.
    internal void DiskRaw(List<int> bytes)
    {
        DiskQueue(then => BulkOut(_disk!, bytes, stall =>
        {
            var end = _host.Io.Alarm(() =>
            {
                _disk!.Reading = null;
                _host.Print($"USB disk raw {UsbHost.Dump(bytes)}: no answer");
                then();
            });
            if (stall)
            {
                _host.Print($"USB disk raw {UsbHost.Dump(bytes)}: STALL of the bulk OUT endpoint");
                then();
                return;
            }

            end.Schedule(5e6);
            BulkIn(64, (got, halted) =>
            {
                end.Cancel();
                _host.Print($"USB disk raw {UsbHost.Dump(bytes)}: {(halted ? "STALL" : UsbHost.Dump(got))}");
                then();
            });
        }));
    }

    // ---- MIDI -----------------------------------------------------------------------------------------------------------

    internal void MidiSend(List<int> bytes)
    {
        if (_midi is null)
        {
            _host.Error("--usb-midi: the device has no MIDI function");
            return;
        }

        _host.Print($"USB MIDI sent: {UsbHost.Dump(bytes)}");
        BulkOut(_midi, bytes);
    }

    private void MidiReceived(List<int> bytes)
    {
        if (bytes.Count % 4 != 0 || bytes.Count > _midi!.Input.Size)
        {
            _host.Error($"a MIDI packet of {Int(bytes.Count)} bytes ({UsbHost.Dump(bytes)})");
        }

        for (var at = 0; at + 4 <= bytes.Count; at += 4)
        {
            var (head, status, first, second) = (bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]);
            var says = Message(head, first, second);
            if (says is null || status >> 4 != head || (first | second) > 127)
            {
                _host.Error($"a MIDI event that is no channel message of cable 0: {UsbHost.Dump(bytes.Skip(at).Take(4))}");
                continue;
            }

            _host.Print($"USB MIDI: {UsbHost.Dump([status, first, second])} ({says}, channel {Int((status & 15) + 1)})");
        }
    }

    // SET_CONFIGURATION is done: what each driver asks first, then the options' actions at their times.
    internal void Configured()
    {
        var hid = _hid;
        if (hid is not null)
        {
            // a PC asks for more than the length (Windows: 64 bytes more); the device answers what it has
            var asked = hid.Length + 64;
            _host.Request([0x81, 6, 0, 0x22, hid.Number ?? 0, 0, asked & 0xff, asked >> 8], null, (bytes, _) =>
            {
                if (bytes!.Count != hid.Length)
                {
                    _host.Error($"the report descriptor has {Int(bytes.Count)} bytes, the HID descriptor says {Int(hid.Length)}");
                }

                var (reports, errors) = ParseReportDescriptor(bytes);
                foreach (var error in errors)
                {
                    _host.Error($"the report descriptor: {error}");
                }

                hid.Reports = reports;
                _host.Print($"USB HID: {string.Join(", ", reports.Where(entry => entry.Key.StartsWith("input", StringComparison.Ordinal)).Select(entry =>
                    $"{APPLICATIONS.GetValueOrDefault(entry.Value.Application) ?? "?"} " +
                    $"(report {entry.Key[6..]}, {JsText.Number(entry.Value.Bits / 8)} bytes)"))}");
                _host.ReadSoon();
            });
            _host.Request([0x21, 0x0a, 0, 0, hid.Number ?? 0, 0, 0, 0], null);
        }

        if (_disk is not null)
        {
            _host.Request([0xa1, 0xfe, 0, 0, _disk.Number ?? 0, 0, 1, 0], null, (bytes, _) =>
            {
                if (bytes!.Count != 1 || bytes[0] != 0)
                {
                    _host.Error($"GET_MAX_LUN answered {UsbHost.Dump(bytes)}");
                }
            });
            DiskQueue(then => Scsi([0x12, 0, 0, 0, 36, 0], 36, null, result =>
            {
                var data = result.Data;
                var text = UsbHost.Latin1(data);
                string Slice(int from, int to) => from < text.Length ? text[from..Math.Min(to, text.Length)] : "";
                _host.Print($"USB disk: \"{Slice(8, 16)}\" \"{Slice(16, 32)}\" \"{Slice(32, 36)}\", type {(data.Count > 0 ? Int(data[0]) : "undefined")}" +
                    $"{(data.Count > 1 && (data[1] & 0x80) != 0 ? ", removable" : "")}");
                then();
            }));
        }

        foreach (var (at, run) in _host.Options.Actions)
        {
            _host.Io.Alarm(() => run(this)).Schedule(Math.Max(0, at * 1e6 - _host.Io.Now));
        }
    }

    internal bool Has(int endpoint, string direction) => _endpoints.ContainsKey($"{Int(endpoint)} {direction}");

    // Whether the host reads endpoint's packet now: an interrupt endpoint once its interval is over, and it is polled then.
    internal bool Reads(int endpoint)
    {
        if (!_endpoints.TryGetValue($"{Int(endpoint)} in", out var reader))
        {
            return true; // for the host's error: an endpoint nobody reads
        }

        if (reader == _hid)
        {
            var hid = _hid!;
            var now = _host.Io.Now;
            // (an interval past the descriptor's end is undefined: its product NaN, which no time is less than)
            if (hid.Reports is null || now - hid.Polled < (hid.Input.Interval is { } interval ? interval * 1e6 : double.NaN))
            {
                return false;
            }

            hid.Polled = now;
        }

        if (reader == _disk)
        {
            return _disk!.Reading is not null;
        }

        return true;
    }

    // A packet of endpoint, its toggle checked.
    internal void Packet(int endpoint, List<int> bytes)
    {
        var reader = _endpoints.GetValueOrDefault($"{Int(endpoint)} in");
        if (reader == _hid)
        {
            Report(bytes);
        }
        else if (reader == _midi)
        {
            MidiReceived(bytes);
        }
        else if (reader == _disk)
        {
            DiskPacket(bytes);
        }
    }

    // ---- HID ------------------------------------------------------------------------------------------------------------

    private void Report(List<int> bytes)
    {
        var hid = _hid!;
        var reports = hid.Reports!;
        var input = hid.Input;
        reports.TryGetValue($"input {(bytes.Count > 0 ? Int(bytes[0]) : "undefined")}", out var report);
        if (report is null || bytes.Count * 8 != report.Bits || bytes.Count > input.Size)
        {
            _host.Error($"a HID report of {Int(bytes.Count)} bytes ({UsbHost.Dump(bytes)}) that the report descriptor does not have");
            return;
        }

        var controls = ReadReport(report, bytes);
        var name = APPLICATIONS.GetValueOrDefault(report.Application) ?? "?";
        List<int> Usages(uint page) => [.. controls.Where(control => Js.ToUint32(control.Usage ?? 0) >> 16 == page && control.Value is { } value && value != 0)
            .Select(control => Js.ToInt32(control.Usage ?? 0) & 0xffff)];
        if (name == "keyboard")
        {
            var keys = Usages(7);
            _host.Print($"USB keyboard: {(keys.Count > 0 ? string.Join(' ', keys.Select(key => key.ToString("x", CultureInfo.InvariantCulture).PadLeft(2, '0'))) : "none")}");
            var shift = keys.Contains(0xe1) || keys.Contains(0xe5);
            var other = keys.Any(key => key >= 0xe0 && key != 0xe1 && key != 0xe5);
            foreach (var key in keys)
            {
                if (!_held.Contains(key) && key >= 4 && key <= 56 && !other)
                {
                    _typed += (shift ? SHIFTED : PLAIN)[key - 4];
                }
            }

            _held = [.. keys];
            return;
        }

        var others = controls.Where(control => Js.ToUint32(control.Usage ?? 0) >> 16 != 9).Select(control =>
            $"{UsageName(control.Usage)} {(control.Outside ? (control.Field.NullState ? "none" : "OUTSIDE") : JsText.Number(control.Value!.Value))}");
        var buttons = Usages(9);
        _host.Print($"USB {name}: buttons {(buttons.Count > 0 ? string.Join(' ', buttons.Select(button => Int(button))) : "none")}, {string.Join(", ", others)}");
    }

    // NAMES[usage] ?? usage.toString(16)
    private static string UsageName(double? usage) =>
        usage is not { } number ? throw new InvalidOperationException("Cannot read properties of null (reading 'toString')")
        : number == UsageList.Undefined ? throw new InvalidOperationException("Cannot read properties of undefined (reading 'toString')")
        : NAMES.GetValueOrDefault(number) ?? ((long)number).ToString("x", CultureInfo.InvariantCulture);

    internal void Lights(int value)
    {
        if (_hid is null)
        {
            _host.Error("--usb-lights: the device has no HID interface");
            return;
        }

        _host.Print($"USB keyboard lights: {Int(value)}");
        _host.Request([0x21, 9, 1, 2, _hid.Number ?? 0, 0, 2, 0], [1, value]);
    }

    internal void Control(List<int> setup, List<int>? data)
    {
        _host.Request([.. setup], data ?? [], (answer, stall) =>
        {
            if (!stall && answer is null && setup[0] == 2 && setup[1] == 1)
            {
                // CLEAR_FEATURE(ENDPOINT_HALT): DATA0 next (USB 2.0 9.4.5)
                _host.Toggles[$"{Int(setup[4] & 0x0f)}{((setup[4] & 0x80) != 0 ? "in" : "out")}"] = 0;
            }

            _host.Print($"USB control {UsbHost.Dump(setup)}{(data is null ? "" : $", data {UsbHost.Dump(data)}")}: " +
                (stall ? "STALL" : answer is null ? "done" : UsbHost.Dump(answer)));
        }, true);
    }

    internal void Finish()
    {
        if (_typed.Length > 0)
        {
            _host.Print($"USB keyboard typed {UsbHost.JsonString(_typed)}");
        }
    }

    // ---- Text, as JavaScript writes it ----------------------------------------------------------------------------------

    private static string Int(long value) => value.ToString(CultureInfo.InvariantCulture);

    // String(value) of a value that may be undefined
    private static string Str(int? value) => value is { } number ? Int(number) : "undefined";

    // String(status): null, undefined (NaN here) or the byte
    private static string StatusText(double? status) =>
        status is not { } value ? "null" : double.IsNaN(value) ? "undefined" : JsText.Number(value);

    private static List<int> Ints(IEnumerable<byte> bytes) => [.. bytes.Select(value => (int)value)];

    // fs.writeFileSync: a file that cannot be written is an error with Node's words for it ("ENOENT: no such file or
    // directory, open 'x'"), which the runner's main loop reports as it reports any other
    private static void WriteFile(string path, byte[] bytes)
    {
        try
        {
            File.WriteAllBytes(path, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                Directory.Exists(path) ? $"EISDIR: illegal operation on a directory, open '{path}'"
                : e is DirectoryNotFoundException or FileNotFoundException ? $"ENOENT: no such file or directory, open '{path}'"
                : e is UnauthorizedAccessException ? $"EACCES: permission denied, open '{path}'"
                : e.Message, e);
        }
    }

    // ---- usb-classes.mjs's patterns, as JavaScript reads them ([0-9] for \d, \z for $, [\s\S] for . with the s flag) -----

    [GeneratedRegex(@"^([\s\S]*)@([0-9]+(?:\.[0-9]+)?)ms\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClassPattern();

    [GeneratedRegex(@"^([^:]*)(?::(in|out|file):([\s\S]*))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScsiPattern();

    [GeneratedRegex(@"^([^*]*)(?:\*([0-9]+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScsiRepeatPattern();

    [GeneratedRegex(@"^[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex DigitsPattern();

    // JavaScript's \s: WhiteSpace and LineTerminator
    private const string JsSpace = @"[\t\n\v\f\r \u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000\ufeff]";

    [GeneratedRegex(@"^(?:[0-9a-fA-F]{2}" + JsSpace + @"*)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexBytesPattern();

    [GeneratedRegex(JsSpace, RegexOptions.CultureInvariant)]
    private static partial Regex JsSpacePattern();

    // ---- the classes' records ----------------------------------------------------------------------------------------------

    // the report descriptor's global items that are read
    private sealed record Globals(double Page = 0, double Min = 0, double Max = 0, double Size = 0, double Count = 0, double Id = 0);

    // its local items: the usages (null: the loop of a maximum with no minimum starts at null) and the minimum
    private sealed class Locals
    {
        public UsageList Usages { get; } = new();

        public double? Low { get; set; }
    }

    private sealed class HidReport(double application, double bits)
    {
        public double Application { get; } = application;

        public double Bits { get; set; } = bits;

        public List<Field> Fields { get; } = [];
    }

    private sealed record Field(double At, double Page, UsageList Usages, double Size, double Count, double Min, double Max,
        bool Constant, bool Variable, bool Relative, bool NullState);

    // the usages of a local item's list: runs of consecutive ones, a null (the loop of a maximum with no minimum starts with
    // one), JavaScript's undefined past the end as Undefined (no usage is negative: the bitwise operators take it as 0)
    private sealed class UsageList
    {
        public const double Undefined = double.NegativeInfinity;

        // the most elements a JavaScript array takes by push in Node.js 22 (V8's limit): one more is a RangeError
        private const double MaxLength = 112813858;

        private readonly List<(double? Start, double Count)> _runs = [];

        public double Count { get; private set; }

        public double? this[double index]
        {
            get
            {
                foreach (var (start, count) in _runs)
                {
                    if (index < count)
                    {
                        return start is { } first ? first + index : null;
                    }

                    index -= count;
                }

                return Undefined;
            }
        }

        public void Add(double? usage) => AddRun(usage, 1);

        public void AddRange(double start, double count) => AddRun(start, count);

        private void AddRun(double? start, double count)
        {
            if (Count + count > MaxLength)
            {
                throw new InvalidOperationException("Invalid array length");
            }

            _runs.Add((start, count));
            Count += count;
        }
    }

    private sealed record HidControl(double? Usage, double? Value, bool Outside, Field Field);

    // an interface of the configuration: its number, bNumEndpoints, class, subclass and protocol, endpoints, other descriptors
    private sealed record Interface(int? Number, int? Count, List<int> Kind)
    {
        public List<Endpoint> Endpoints { get; } = [];

        public List<List<int>> Others { get; } = [];
    }

    private sealed record Endpoint(int Number, string Direction, int Type, int Size, int? Interval);

    private sealed class Hid(int? number, int length, Endpoint input)
    {
        public int? Number { get; } = number;

        public int Length { get; } = length;

        public Endpoint Input { get; } = input;

        public OrderedDictionary<string, HidReport>? Reports { get; set; }

        public double Polled { get; set; } = double.NegativeInfinity;
    }

    // a function's bulk pair (MIDI's, the drive's); the drive's also has its commands' tag, its read and its queue
    private sealed class Pair(int? number, Endpoint input, Endpoint output)
    {
        public int? Number { get; } = number;

        public Endpoint Input { get; } = input;

        public Endpoint Output { get; } = output;

        public long Tag { get; set; }

        public Reading? Reading { get; set; }

        public List<Action<Action>> Waiting { get; set; } = [];

        public bool Busy { get; set; }
    }

    private sealed class Reading(double want, Action<List<int>, bool> then)
    {
        public double Want { get; } = want;

        public List<int> Got { get; } = [];

        public Action<List<int>, bool> Then { get; } = then;
    }

    private sealed record OutQueue(List<List<int>> Packets, Action<bool>? Then);

    private sealed class ScsiResult
    {
        public double? Status { get; set; }

        public double Residue { get; set; }

        public List<int> Data { get; set; } = [];

        public int Stalls { get; set; }

        public bool Broken { get; set; }
    }
}
