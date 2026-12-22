// Ported to C# from tools/rp2040-sim/usb-host.mjs (ChipSharp's own): a USB host on the RP2040's and the RP2350's USB
// controller, for the USB console of a board whose "consolePort" is "usb" (src/ChipSharp.Runtime.Shared/chipsharp_usb_cdc.c
// and chipsharp_rp2_usb.c): it enumerates the device as Windows does, opens its CDC serial port as a terminal does (115200
// baud, DTR and RTS on), prints what the console writes, types text into it, and does the 1200-baud touch. usb-host.mjs's
// comment says what it does and checks; this is the same host, line for line, on the same seam: the controller and the
// simulated time come through IUsbHostIo (usb-host.mjs's io: usb, dpram, now, alarm, deliver, print), and what it uses of
// the controller is IRp2UsbController (rp2040js's RPUSBController gives it; rp2350js's will).
//
// Its options (USB_OPTIONS, USB_USAGE, usbOptions and parseUsbOption) are here too, as in usb-host.mjs, so that both chips'
// runners take them from one place.

using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// usb-host.mjs's io: the controller (usb), its DPRAM (dpram, read as little-endian words), the simulated time (now, in
/// nanoseconds), an alarm of the simulated clock (alarm(callback): schedule(nanoseconds from now), cancel()), an OUT
/// buffer's bytes for the device (deliver: the controller's endpointReadDone) and a line with its time (print).
/// </summary>
public interface IUsbHostIo
{
    IRp2UsbController Usb { get; }

    byte[] Dpram { get; }

    double Now { get; }

    IAlarm Alarm(Action callback);

    void Deliver(int endpoint, IReadOnlyList<int> bytes);

    void Print(string text);
}

/// <summary>An <see cref="IUsbHostIo"/> made of the runner's functions, as run.mjs builds usb-host.mjs's io object.</summary>
public sealed class UsbHostIo(
    IRp2UsbController usb,
    byte[] dpram,
    Func<double> now,
    Func<Action, IAlarm> alarm,
    Action<int, IReadOnlyList<int>> deliver,
    Action<string> print) : IUsbHostIo
{
    public IRp2UsbController Usb { get; } = usb;

    public byte[] Dpram { get; } = dpram;

    public double Now => now();

    public IAlarm Alarm(Action callback) => alarm(callback);

    public void Deliver(int endpoint, IReadOnlyList<int> bytes) => deliver(endpoint, bytes);

    public void Print(string text) => print(text);
}

/// <summary>A --usb-send: its bytes, its time in milliseconds and its label ("..." escaped as --send's).</summary>
public sealed record UsbSend(IReadOnlyList<byte> Bytes, double At, string Label);

/// <summary>A --usb-port (or half of a --usb-touch): the speed, DTR on or off, the time in milliseconds.</summary>
public sealed record UsbPort(double Baud, bool Dtr, double At);

/// <summary>One of usb-classes.mjs's actions: its time in milliseconds and what it does with the classes.</summary>
public sealed record UsbAction(double At, Action<UsbClasses> Run);

/// <summary>usb-host.mjs's usbOptions(): what the USB options asked.</summary>
public sealed class UsbOptions
{
    public bool Host { get; set; } = true;

    public double? Open { get; set; }

    public List<UsbSend> Sends { get; } = [];

    public List<UsbPort> Ports { get; } = [];

    public (double From, double? To)? Pause { get; set; }

    public string? File { get; set; }

    public List<UsbAction> Actions { get; } = [];
}

/// <summary>
/// usb-host.mjs's UsbHost: the PC's side of the USB port, on the chip's USB controller. It is attached once the program's
/// pull-up is on; <see cref="Errors"/> counts the "USB error: ..." lines (the runner's exit code 3).
/// </summary>
public sealed partial class UsbHost
{
    private const double ATTACH_MS = 100; // the host's wait after the attach (USB 2.0 7.1.7.3: at least 100 ms)
    private const double RESET_RECOVERY_MS = 10; // after the bus reset (USB 2.0 7.1.7.5: TRSTRCY)
    private const double ADDRESS_RECOVERY_MS = 2; // after SET_ADDRESS (USB 2.0 9.2.6.3)
    private const double TRANSFER_LIMIT_MS = 500; // a control transfer that takes longer is an error
    internal const double STEP_US = 20;
    private const int DEVICE_ADDRESS = 5;

    // The registers (offsets in the block) and their bits
    private const uint ADDR_ENDP = 0x00;
    private const uint MAIN_CTRL = 0x40;
    private const uint SIE_CTRL = 0x4c;
    private const uint USB_MUXING = 0x74;
    private const uint USB_PWR = 0x78;
    private const uint CONTROLLER_EN = 1 << 0;
    private const uint HOST_NDEVICE = 1 << 1;
    private const uint PULLUP_EN = 1 << 16;
    private const uint TO_PHY = 1 << 0;
    private const uint VBUS_DETECT = 1 << 2;
    private const uint VBUS_DETECT_OVERRIDE_EN = 1 << 3;

    // The DPRAM's buffer controls, 0x80 (EP0 IN) to 0xfc (EP15 OUT), buffer 0's bits
    private const uint BUFFER_CONTROLS = 0x80;
    private const uint AVAILABLE = 1 << 10;
    private const uint STALL = 1 << 11;
    private const uint DATA1 = 1 << 13;
    private const uint LENGTH = 0x3ff;

    private static readonly FrozenDictionary<int, string> REQUESTS = new Dictionary<int, string>
    {
        [0] = "GET_STATUS", [1] = "CLEAR_FEATURE", [3] = "SET_FEATURE", [5] = "SET_ADDRESS", [6] = "GET_DESCRIPTOR",
        [8] = "GET_CONFIGURATION", [9] = "SET_CONFIGURATION", [0x20] = "SET_LINE_CODING", [0x21] = "GET_LINE_CODING",
        [0x22] = "SET_CONTROL_LINE_STATE",
    }.ToFrozenDictionary();

    public static readonly FrozenSet<string> USB_OPTIONS = new[]
    {
        "--usb-send", "--usb-file", "--usb-open", "--usb-port", "--usb-pause", "--usb-touch", "--no-usb-host",
    }.Concat(UsbClasses.CLASS_OPTIONS).ToFrozenSet();

    public const string USB_USAGE = "[--usb-send <text>[@<milliseconds>ms]]... [--usb-file <file>] [--usb-open <milliseconds>] " +
        "[--usb-port <baud>:<on|off>@<milliseconds>ms]... [--usb-pause <milliseconds>[-<milliseconds>]] " +
        "[--usb-touch <milliseconds>] [--no-usb-host] " + UsbClasses.CLASS_USAGE;

    private readonly IUsbHostIo _io;
    private readonly UsbOptions _options;
    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Dictionary<uint, uint> _written = [];
    private readonly List<int> _sendQueue = [];
    private readonly Dictionary<string, string> _strings = [];
    private readonly UsbClasses _classes;
    private readonly IAlarm _next;
    private readonly Action<uint, uint> _dpramUpdated;
    private List<byte> _line = [];
    private string _state = "detached";
    private int _generation;
    private List<Transfer> _queue = [];
    private Transfer? _transfer;
    private int _address;
    private double _pauseUntil;
    private Dictionary<string, List<Arm>> _arms = [];
    private bool _open;
    private bool _opened;
    private bool _paused; // --usb-pause: the port is open, and the PC takes nothing
    private CdcFunction? _function;
    private OrderedDictionary<uint, int>? _pendingIn;
    private IAlarm? _readNext;
    private double? _lastRead;

    // io: the controller and the simulated time (IUsbHostIo). options: usbOptions()'s.
    public UsbHost(IUsbHostIo io, UsbOptions options)
    {
        ArgumentNullException.ThrowIfNull(io);
        ArgumentNullException.ThrowIfNull(options);
        _io = io;
        _options = options;
        _classes = new UsbClasses(this);
        _next = io.Alarm(StartNext);

        var usb = io.Usb;
        var writeRegister = usb.ReplacedWriteUint32Atomic ?? usb.WriteUint32Atomic;
        usb.ReplacedWriteUint32Atomic = (offset, value, atomicType) =>
        {
            writeRegister(offset, value, atomicType);
            Register(offset & 0xfff, unchecked((uint)value), atomicType);
        };
        var dpramUpdated = usb.DPRAMUpdated;
        _dpramUpdated = dpramUpdated;
        usb.DPRAMUpdated = (offset, value) =>
        {
            if (DpramWritten(offset, value))
            {
                dpramUpdated(offset, value);
            }
        };
        usb.OnUSBEnabled = () => { };
        usb.OnResetReceived = ResetEnded;
        usb.OnEndpointWrite = (endpoint, buffer) => InPacket(endpoint, [.. buffer.Select(value => (int)value)]);
        usb.OnEndpointRead = OutArmed;
    }

    /// <summary>How many "USB error: ..." lines it printed.</summary>
    public int Errors { get; private set; }

    /// <summary>The console's bytes, read from its bulk IN endpoint (--usb-file).</summary>
    public List<byte> ConsoleBytes { get; } = [];

    /// <summary>Whether the program's pull-up is on (the controller enabled in device mode).</summary>
    public bool Attached { get; private set; }

    internal IUsbHostIo Io => _io;

    internal UsbOptions Options => _options;

    // "3in": the data toggle of an endpoint and direction, each its own (USB 2.0 8.6)
    internal Dictionary<string, int> Toggles { get; private set; } = [];

    // an OUT endpoint whose buffer the device has ready: its length
    internal Dictionary<int, int> OutReady { get; private set; } = [];

    internal void Error(string text)
    {
        Errors++;
        _io.Print($"USB error: {text}");
    }

    internal void Print(string text)
    {
        _io.Print(text);
    }

    // ---- The device's writes ------------------------------------------------------------------------------------------

    private void Register(uint offset, uint value, uint atomicType)
    {
        var before = _registers.GetValueOrDefault(offset);
        var after = atomicType switch
        {
            0 => value,
            1 => before ^ value,
            2 => before | value,
            3 => before & ~value,
            _ => value,
        };
        _registers[offset] = after;
        // (in the model the device sees its status stage's IN taken as soon as it makes it AVAILABLE)
        if (offset == ADDR_ENDP && _transfer?.Name == "SET_ADDRESS" && !_transfer.StatusArmed)
        {
            Error($"SET_ADDRESS: the device took address {Int(after & 0x7f)} before its status stage (USB 2.0 9.4.6)");
        }

        if (offset == MAIN_CTRL || offset == SIE_CTRL)
        {
            var main = _registers.GetValueOrDefault(MAIN_CTRL);
            var attached = (main & CONTROLLER_EN) != 0 && (main & HOST_NDEVICE) == 0
                && (_registers.GetValueOrDefault(SIE_CTRL) & PULLUP_EN) != 0;
            if (attached != Attached)
            {
                Attached = attached;
                AttachChanged(attached);
            }
        }
    }

    // A write of the DPRAM: true when the model takes it now; false for a bulk IN buffer made AVAILABLE, which the host
    // reads later (readIn).
    private bool DpramWritten(uint offset, uint value)
    {
        if (offset < BUFFER_CONTROLS || offset > 0xfc)
        {
            return true;
        }

        var endpoint = (int)((offset - BUFFER_CONTROLS) >> 3);
        var direction = (offset & 4) != 0 ? "out" : "in";
        uint? before = _written.TryGetValue(offset, out var was) ? was : null;
        _written[offset] = value;
        if (endpoint != 0 && (value == 0 || (value & STALL) != 0))
        {
            _arms[$"{Int(endpoint)}{direction}"] = []; // the device took its buffer back
            OutReady.Remove(direction == "out" ? endpoint : -1);
        }

        if (endpoint != 0)
        {
            _classes.Stalled(endpoint, direction, (value & STALL) != 0);
        }

        if ((value & AVAILABLE) != 0)
        {
            // (value & ~AVAILABLE is JavaScript's int32: a value with bit 31 set is never the one written before)
            if (before is not { } previous || previous != (long)unchecked((int)(value & ~AVAILABLE)))
            {
                Error($"endpoint {Int(endpoint)} {direction.ToUpperInvariant()}'s buffer control was made AVAILABLE in the same write " +
                    $"as its other bits (0x{value.ToString("x", CultureInfo.InvariantCulture)}): the datasheet (4.1.2.5.1) has them written first");
            }

            var key = $"{Int(endpoint)}{direction}";
            _arms[key] = [.. _arms.GetValueOrDefault(key) ?? [], new Arm((value & DATA1) != 0 ? 1 : 0, (int)(value & LENGTH))];
            if (endpoint == 0 && direction == "in" && _transfer?.Stage == "status-in")
            {
                _transfer.StatusArmed = true;
            }
        }

        if ((value & STALL) != 0 && endpoint == 0 && _transfer is not null)
        {
            var transfer = _transfer;
            if (transfer.ExpectStall)
            {
                Done(transfer, null, true);
            }
            else
            {
                Error($"{transfer.Name} ({Dump(transfer.Setup)}) was stalled");
                Drop();
            }
        }

        if ((value & AVAILABLE) != 0 && endpoint != 0 && direction == "in" && _options.Host)
        {
            ReadIn(offset, endpoint);
            return false;
        }

        return true;
    }

    // A bulk (or interrupt) IN buffer the device made AVAILABLE, read as a host reads it: while the port is open, one
    // transaction a STEP_US at most, so that the device sees its buffer busy until then and the bytes the program writes
    // meanwhile wait for the next packet, as on a bus (the model would take every buffer at once). The model takes it then
    // (BUFF_STATUS, the bytes to onEndpointWrite 10 microseconds later), unless the device took it back meanwhile.
    private void ReadIn(uint offset, int endpoint)
    {
        if (endpoint == _function?.In && !_opened)
        {
            Error("the device made a packet AVAILABLE on its bulk IN endpoint before the port was opened: its output is " +
                "dropped until then");
        }

        _pendingIn ??= [];
        _pendingIn[offset] = endpoint;
        _readNext ??= _io.Alarm(ReadNextFired);
        ReadSoon();
    }

    private void ReadNextFired()
    {
        var pendingIn = _pendingIn!;
        var now = _io.Now;
        foreach (var (at, number) in pendingIn.ToArray())
        {
            if (_state == "detached")
            {
                pendingIn.Remove(at);
            }
            else if (Reads(number))
            {
                pendingIn.Remove(at);
                _lastRead = now;
                var value = BinaryPrimitives.ReadUInt32LittleEndian(_io.Dpram.AsSpan((int)at));
                if ((value & AVAILABLE) != 0)
                {
                    _dpramUpdated(at, value);
                }

                break; // one transaction a step
            }
        }

        if (pendingIn.Values.Any(number => (_open && !_paused) || number != _function?.In))
        {
            _readNext!.Schedule(STEP_US * 1e3);
        }
    }

    // Whether the host reads endpoint now: the console's while the port is open, a class's when its driver does.
    private bool Reads(int endpoint) => endpoint == _function?.In ? _open && !_paused : _classes.Reads(endpoint);

    internal void ReadSoon()
    {
        if (_pendingIn?.Count > 0)
        {
            _readNext!.Schedule(Math.Max(STEP_US * 1e3 - (_io.Now - (_lastRead ?? double.NegativeInfinity)), 1e3));
        }
    }

    private Arm? TakeArm(int endpoint, string direction)
    {
        var key = $"{Int(endpoint)}{direction}";
        var list = _arms.GetValueOrDefault(key) ?? [];
        Arm? arm = null;
        if (list.Count > 0)
        {
            arm = list[0];
            list.RemoveAt(0);
        }

        _arms[key] = list;
        return arm;
    }

    // ---- The bus ------------------------------------------------------------------------------------------------------

    private void AttachChanged(bool attached)
    {
        if (!_options.Host)
        {
            return;
        }

        _generation++;
        if (!attached)
        {
            Print("USB detached");
            _state = "detached";
            Drop();
            _queue = [];
            _open = false;
            return;
        }

        var muxing = _registers.GetValueOrDefault(USB_MUXING);
        var power = _registers.GetValueOrDefault(USB_PWR);
        if ((muxing & TO_PHY) == 0)
        {
            Error($"USB_MUXING is 0x{muxing.ToString("x", CultureInfo.InvariantCulture)}: the controller is not connected to the PHY (TO_PHY)");
        }

        if ((power & (VBUS_DETECT | VBUS_DETECT_OVERRIDE_EN)) != (VBUS_DETECT | VBUS_DETECT_OVERRIDE_EN))
        {
            Error($"USB_PWR is 0x{power.ToString("x", CultureInfo.InvariantCulture)}: VBUS is not forced present, and the board wires none to the block");
        }

        Print("USB attached, full speed");
        _state = "attached";
        var generation = _generation;
        _io.Alarm(() =>
        {
            if (_generation == generation && Attached)
            {
                Print("USB bus reset");
                _state = "reset";
                _io.Usb.ResetDevice();
            }
        }).Schedule(ATTACH_MS * 1e6);
    }

    // The device cleared BUS_RESET: address 0, its endpoints but 0 off; the enumeration after the reset's recovery.
    private void ResetEnded()
    {
        if (_state != "reset")
        {
            return;
        }

        if ((_registers.GetValueOrDefault(ADDR_ENDP) & 0x7f) != 0)
        {
            Error($"the device kept address {Int(_registers[ADDR_ENDP] & 0x7f)} through the bus reset");
        }

        _state = "default";
        _address = 0;
        Toggles = [];
        _arms = [];
        OutReady = [];
        _open = false;
        _pauseUntil = _io.Now + RESET_RECOVERY_MS * 1e6;
        Enumerate();
    }

    // ---- Control transfers ------------------------------------------------------------------------------------------

    // A control transfer: its SETUP packet's 8 values, the data it sends (an OUT's), what to do with the answer (the bytes,
    // null for none; or a STALL, which only a transfer that expects one is given: the others are errors).
    internal void Request(int[] setup, IReadOnlyList<int>? data, Action<List<int>?, bool>? then = null, bool expectStall = false)
    {
        _queue.Add(new Transfer(setup, data, then, expectStall, REQUESTS.GetValueOrDefault(setup[1]) ?? $"request 0x{Hex2(setup[1])}"));
        Later(0);
    }

    private void Later(double nanos)
    {
        _next.Schedule(Math.Max(Math.Max(nanos, _pauseUntil - _io.Now), STEP_US * 1e3));
    }

    private void StartNext()
    {
        if (_transfer is not null || _queue.Count == 0 || _state is not ("default" or "configured"))
        {
            return;
        }

        if (_io.Now < _pauseUntil)
        {
            Later(0);
            return;
        }

        var transfer = _queue[0];
        _queue.RemoveAt(0);
        var setup = transfer.Setup;
        transfer.Length = setup[6] | (setup[7] << 8);
        transfer.ToHost = (setup[0] & 0x80) != 0;
        transfer.Received = [];
        transfer.Sent = 0;
        transfer.Data1 = 1;
        transfer.Stage = transfer.Length == 0 ? "status-in" : transfer.ToHost ? "data-in" : "data-out";
        var answersAt = (int)(_registers.GetValueOrDefault(ADDR_ENDP) & 0x7f);
        if (answersAt != _address)
        {
            Error($"{transfer.Name}: the device answers at address {Int(answersAt)}, the host sends to {Int(_address)}");
        }

        // a SETUP clears endpoint 0's buffers (the device aborts what it had armed: dcd_rp2040.c's reset_ep0)
        _arms["0in"] = [];
        _arms["0out"] = [];
        OutReady.Remove(0);
        _transfer = transfer;
        var generation = _generation;
        transfer.Timer = _io.Alarm(() =>
        {
            if (_transfer == transfer && _generation == generation)
            {
                Error($"{transfer.Name} ({Dump(setup)}): the device did not finish it within {JsText.Number(TRANSFER_LIMIT_MS)} ms " +
                    $"(stage {transfer.Stage})");
                Drop();
            }
        });
        transfer.Timer.Schedule(TRANSFER_LIMIT_MS * 1e6);
        if (setup[1] == 0x22 && (setup[2] & 3) != 0)
        {
            _opened = true; // the port opens: the device may send from the end of its status stage on
        }

        _io.Usb.SendSetupPacket([.. setup.Select(value => unchecked((byte)value))]);
    }

    private void Drop()
    {
        _transfer?.Timer?.Cancel();
        _transfer = null;
        Later(0);
    }

    private void Done(Transfer transfer, List<int>? received, bool stall = false)
    {
        transfer.Timer?.Cancel();
        transfer.Stage = "done";
        if (_transfer == transfer)
        {
            _transfer = null;
        }

        transfer.Then?.Invoke(received, stall);
        Later(0);
    }

    private void InPacket(int endpoint, List<int> bytes)
    {
        if (_state == "detached" || !_options.Host)
        {
            return; // the device went (the touch's reboot) after it made the packet AVAILABLE
        }

        var arm = TakeArm(endpoint, "in");
        if (endpoint != 0)
        {
            BulkIn(endpoint, bytes, arm);
            return;
        }

        var transfer = _transfer;
        if (transfer is null)
        {
            Error($"an IN packet of {Int(bytes.Count)} bytes on endpoint 0 with no transfer under way");
            return;
        }

        var data1 = arm?.Data1 ?? 1;
        if (transfer.Stage == "data-in")
        {
            if (data1 != transfer.Data1)
            {
                Error($"{transfer.Name}: an IN packet of its data stage with DATA{Int(data1)}, DATA{Int(transfer.Data1)} expected");
            }

            transfer.Data1 ^= 1;
            transfer.Received.AddRange(bytes);
            if (bytes.Count > 64)
            {
                Error($"{transfer.Name}: an IN packet of {Int(bytes.Count)} bytes on endpoint 0");
            }

            if (bytes.Count < 64 || transfer.Received.Count >= transfer.Length)
            {
                if (transfer.Received.Count > transfer.Length)
                {
                    Error($"{transfer.Name}: {Int(transfer.Received.Count)} bytes sent, {Int(transfer.Length)} asked for");
                }

                transfer.Stage = "status-out";
                StatusOut();
            }
        }
        else if (transfer.Stage == "status-in")
        {
            if (bytes.Count != 0 || data1 != 1)
            {
                Error($"{transfer.Name}: the status stage's IN had {Int(bytes.Count)} bytes and DATA{Int(data1)}, not 0 and DATA1");
            }

            Done(transfer, null);
        }
        else
        {
            Error($"{transfer.Name}: an IN packet on endpoint 0 in its {transfer.Stage} stage");
        }
    }

    private void OutArmed(int endpoint, int size)
    {
        if (_state == "detached" || !_options.Host)
        {
            return;
        }

        OutReady[endpoint] = size;
        if (endpoint == 0)
        {
            if (_transfer?.Stage == "status-out")
            {
                StatusOut();
            }
            else if (_transfer?.Stage == "data-out")
            {
                DataOut();
            }
        }
        else
        {
            SendConsole();
            _classes.OutArmed(endpoint);
        }
    }

    // The status stage after data to the host: the host's empty OUT, once the device has a buffer for it.
    private void StatusOut()
    {
        var transfer = _transfer!;
        if (!OutReady.ContainsKey(0))
        {
            return;
        }

        OutReady.Remove(0);
        var arm = TakeArm(0, "out");
        if (arm is not null && arm.Data1 != 1)
        {
            Error($"{transfer.Name}: the device takes the status stage's OUT as DATA0, not DATA1");
        }

        transfer.Stage = "status-out-sent";
        _io.Deliver(0, []);
        _io.Alarm(() => Done(transfer, transfer.Received)).Schedule(STEP_US * 1e3);
    }

    private void DataOut()
    {
        var transfer = _transfer!;
        OutReady.Remove(0);
        var arm = TakeArm(0, "out");
        if (arm is not null && arm.Data1 != transfer.Data1)
        {
            Error($"{transfer.Name}: the device takes the data stage's OUT as DATA{Int(arm.Data1)}, not DATA{Int(transfer.Data1)}");
        }

        transfer.Data1 ^= 1;
        var data = transfer.Data!;
        var chunk = data.Skip(transfer.Sent).Take(64).ToList();
        transfer.Sent += chunk.Count;
        if (transfer.Sent >= data.Count)
        {
            transfer.Stage = "status-in";
        }

        _io.Deliver(0, chunk);
    }

    // ---- Enumeration ------------------------------------------------------------------------------------------------

    private void Enumerate()
    {
        void Get(int type, int index, int length, Action<List<int>?, bool> then, bool expectStall = false) =>
            Request([0x80, 6, index, type, 0, 0, length & 0xff, length >> 8], null, then, expectStall);

        Get(1, 0, 64, (bytes, _) =>
        {
            if (bytes!.Count < 8 || bytes[1] != 1)
            {
                Error($"the device descriptor's first bytes are {Dump(bytes)}");
            }
        });
        Request([0x00, 5, DEVICE_ADDRESS, 0, 0, 0, 0, 0], null, (_, _) =>
        {
            _address = DEVICE_ADDRESS;
            _pauseUntil = _io.Now + ADDRESS_RECOVERY_MS * 1e6;
            Print($"USB SET_ADDRESS {Int(DEVICE_ADDRESS)}");
        });
        Get(1, 0, 18, (bytes, _) => DeviceDescriptor(bytes!));
        Get(6, 0, 10, (answer, stall) =>
        {
            if (!stall)
            {
                Error($"GET_DESCRIPTOR of the device qualifier was answered ({Dump(answer!)}), not STALLed: the device is " +
                    "full speed alone (USB 2.0 9.6.2)");
            }
        }, true);
        Get(2, 0, 9, (bytes, _) =>
        {
            if (bytes!.Count != 9 || bytes[1] != 2)
            {
                Error($"the configuration descriptor's first 9 bytes are {Dump(bytes)}");
                return;
            }

            var total = bytes[2] | (bytes[3] << 8);
            _queue.Insert(0, new Transfer([0x80, 6, 0, 2, 0, 0, total & 0xff, total >> 8], null,
                (all, _) => ConfigurationDescriptor(all!, total), false, "GET_DESCRIPTOR"));
        });
        Get(3, 0, 255, (bytes, _) =>
        {
            if (bytes!.Count < 4 || bytes[1] != 3 || (bytes[2] | (bytes[3] << 8)) != 0x0409)
            {
                Error($"string descriptor 0 is {Dump(bytes)}: not US English (0409)");
            }
        });
        foreach (var (index, what) in new[] { (2, "product"), (1, "manufacturer") })
        {
            Get(3, index, 255, (bytes, _) =>
            {
                _strings[what] = Text(bytes);
                if (what == "manufacturer")
                {
                    Print($"USB strings: manufacturer \"{_strings.GetValueOrDefault("manufacturer") ?? "undefined"}\", " +
                        $"product \"{_strings.GetValueOrDefault("product") ?? "undefined"}\"");
                }
            });
        }

        Request([0x00, 9, 1, 0, 0, 0, 0, 0], null, (_, _) =>
        {
            _state = "configured";
            Toggles = [];
            Print("USB SET_CONFIGURATION 1");
            _classes.Configured();
            if (_options.Open is null)
            {
                OpenPort();
            }
        });

        void At(double milliseconds, Action then) => _io.Alarm(then).Schedule(Math.Max(0, milliseconds * 1e6 - _io.Now));

        if (_options.Open is { } open)
        {
            At(open, OpenPort);
        }

        foreach (var (baud, dtr, time) in _options.Ports)
        {
            At(time, () =>
            {
                Print($"USB port: {JsText.Number(baud)} baud, DTR {(dtr ? "on" : "off")}");
                LineCoding(baud, dtr);
            });
        }

        if (_options.Pause is { } pause)
        {
            var (from, to) = pause;
            At(from, () =>
            {
                Print("USB port: the PC stops reading it, open as it is");
                _paused = true;
            });
            if (to is { } until)
            {
                At(until, () =>
                {
                    Print("USB port: the PC reads it again");
                    _paused = false;
                    ReadSoon();
                });
            }
        }

        foreach (var (bytes, time, label) in _options.Sends)
        {
            At(time, () =>
            {
                Print($"input: USB {label}");
                _sendQueue.AddRange(bytes.Select(value => (int)value));
                SendConsole();
            });
        }
    }

    // SET_LINE_CODING (8N1 at baud) and SET_CONTROL_LINE_STATE (DTR and RTS on, or both off), to the ACM interface.
    private void LineCoding(double baud, bool dtr)
    {
        var index = _function?.Acm ?? 0;
        Request([0x21, 0x20, 0, 0, index, 0, 7, 0],
            [Js.ToInt32(baud) & 0xff, (Js.ToInt32(baud) >> 8) & 0xff, (Js.ToInt32(baud) >> 16) & 0xff, (int)(Js.ToUint32(baud) >> 24) & 0xff, 0, 0, 8]);
        Request([0x21, 0x22, dtr ? 0x03 : 0x00, 0, index, 0, 0, 0], null, (_, _) =>
        {
            _open = dtr;
            SendConsole();
            ReadSoon();
        });
    }

    private void OpenPort()
    {
        if (_state != "configured" || _function is null)
        {
            Error("the port cannot be opened: the device is not configured as a CDC ACM function");
            return;
        }

        Print("USB port opened: 115200 baud, DTR on");
        LineCoding(115200, true);
    }

    private void DeviceDescriptor(List<int> bytes)
    {
        if (bytes.Count != 18 || bytes[0] != 18 || bytes[1] != 1)
        {
            Error($"the device descriptor is {Dump(bytes)}");
            return;
        }

        var vendor = bytes[8] | (bytes[9] << 8);
        var product = bytes[10] | (bytes[11] << 8);
        Print($"USB device {Hex4(vendor)}:{Hex4(product)}, USB {Int(bytes[3])}.{Hex2(bytes[2])}, class " +
            $"{Hex2(bytes[4])}/{Hex2(bytes[5])}/{Hex2(bytes[6])}, endpoint 0 of {Int(bytes[7])} bytes");
        if (bytes[7] != 64)
        {
            Error($"bMaxPacketSize0 is {Int(bytes[7])}; the controller's endpoint 0 has 64");
        }
    }

    // The CDC ACM function: the interface association, the communications interface (class 02, subclass 02) with its
    // interrupt IN endpoint, the data interface (class 0A) with a bulk IN and OUT one.
    private void ConfigurationDescriptor(List<int> bytes, int total)
    {
        if (bytes.Count != total)
        {
            Error($"the configuration descriptor has {Int(bytes.Count)} bytes, its wTotalLength says {Int(total)}");
        }

        // a byte past the end reads 0 (JavaScript's undefined, which the bitwise operators take as 0)
        int B(int at) => at < bytes.Count ? bytes[at] : 0;
        int? interfaceClass = null;
        var found = new Found();
        for (var at = 0; at < bytes.Count;)
        {
            var length = bytes[at];
            var type = B(at + 1);
            if (length < 2 || at + length > bytes.Count)
            {
                Error($"a descriptor of {Int(length)} bytes at {Int(at)} of the configuration");
                break;
            }

            if (type == 11 && B(at + 4) == 2 && B(at + 5) == 2)
            {
                found.Association = true;
            }
            else if (type == 4)
            {
                interfaceClass = B(at + 5);
                if (interfaceClass == 2 && B(at + 6) == 2)
                {
                    found.Acm = B(at + 2);
                }
                else if (interfaceClass == 0x0a)
                {
                    found.Data = B(at + 2);
                }
            }
            else if (type == 0x24 && interfaceClass == 2)
            {
                found.Functional++;
            }
            else if (type == 5)
            {
                var address = B(at + 2);
                var kind = B(at + 3) & 3;
                var size = B(at + 4) | (B(at + 5) << 8);
                if (interfaceClass == 2 && kind == 3 && (address & 0x80) != 0)
                {
                    found.Notification = (address, size);
                }
                else if (interfaceClass == 0x0a && kind == 2)
                {
                    if ((address & 0x80) != 0)
                    {
                        found.In = (address, size);
                    }
                    else
                    {
                        found.Out = (address, size);
                    }
                }
            }

            at += length;
        }

        if (found.Acm is null || found.Data is null || found.In is null || found.Out is null || found.Functional < 3)
        {
            Error($"the configuration is not a CDC ACM function: {found.Json()}");
            return;
        }

        var (inAddress, inSize) = found.In.Value;
        var (outAddress, outSize) = found.Out.Value;
        _function = new CdcFunction(found.Acm.Value, inAddress & 0x0f, outAddress & 0x0f, outSize);
        Print($"USB configuration: {Int(B(4))} interfaces, CDC ACM (interface {Int(found.Acm.Value)}, data {Int(found.Data.Value)}" +
            $"{(found.Association ? ", with an interface association" : "")}), notification IN 0x{Hex2(found.Notification?.Address ?? 0)}, " +
            $"bulk IN 0x{Hex2(inAddress)} and OUT 0x{Hex2(outAddress)} of {Int(inSize)} bytes, {Int(B(8) * 2)} mA");
        _classes.Configuration(bytes);
    }

    private string Text(List<int>? bytes)
    {
        if (bytes is null || bytes.Count < 2 || bytes[1] != 3 || bytes[0] != bytes.Count)
        {
            Error($"a string descriptor is {(bytes is not null ? Dump(bytes) : "null")}");
            return "";
        }

        // Buffer's utf16le: the pairs of bytes as UTF-16 code units, an odd last byte left out
        var units = new char[(bytes.Count - 2) / 2];
        for (var i = 0; i < units.Length; i++)
        {
            units[i] = (char)(bytes[2 + 2 * i] | (bytes[3 + 2 * i] << 8));
        }

        return new string(units);
    }

    // ---- The console ------------------------------------------------------------------------------------------------

    private void BulkIn(int endpoint, List<int> bytes, Arm? arm)
    {
        var ofClass = _classes.Has(endpoint, "in");
        if (endpoint != _function?.In && !ofClass)
        {
            Error($"an IN packet of {Int(bytes.Count)} bytes on endpoint {Int(endpoint)}, which the host does not read");
            return;
        }

        var expected = Toggles.GetValueOrDefault($"{Int(endpoint)}in");
        if (arm is not null && arm.Data1 != expected)
        {
            Error($"an IN packet from endpoint {Int(endpoint)} with DATA{Int(arm.Data1)}, the host expects DATA{Int(expected)}: dropped");
            return;
        }

        Toggles[$"{Int(endpoint)}in"] = expected ^ 1;
        if (ofClass)
        {
            _classes.Packet(endpoint, bytes);
            return;
        }

        if (!_opened && bytes.Count > 0)
        {
            Error($"the device sent {Int(bytes.Count)} bytes on its bulk IN endpoint before the port was opened " +
                $"({JsonString(Latin1(bytes))}): its output is dropped until then");
        }

        foreach (var value in bytes)
        {
            ConsoleBytes.Add((byte)value);
            if (value == 0x0a)
            {
                var text = Latin1(_line);
                Print($"USB: {(text.EndsWith('\r') ? text[..^1] : text)}");
                _line = [];
            }
            else
            {
                _line.Add((byte)value);
            }
        }
    }

    // The text typed, a packet at a time, while the port is open and the device has its OUT buffer ready.
    private void SendConsole()
    {
        var endpoint = _function?.Out;
        if (endpoint is null || !_open || _sendQueue.Count == 0 || !OutReady.TryGetValue(endpoint.Value, out var ready))
        {
            return;
        }

        var count = Math.Min(Math.Min(ready, _function!.OutSize), _sendQueue.Count);
        var packet = _sendQueue.GetRange(0, Math.Max(count, 0));
        _sendQueue.RemoveRange(0, packet.Count);
        SendTo(endpoint.Value, packet);
    }

    // A packet to endpoint, whose OUT buffer the device has ready.
    internal void SendTo(int endpoint, IReadOnlyList<int> bytes)
    {
        OutReady.Remove(endpoint);
        var arm = TakeArm(endpoint, "out");
        var toggle = Toggles.GetValueOrDefault($"{Int(endpoint)}out");
        if (arm is not null && arm.Data1 != toggle)
        {
            Error($"the device takes endpoint {Int(endpoint)}'s OUT as DATA{Int(arm.Data1)}, the host sends DATA{Int(toggle)}");
        }

        Toggles[$"{Int(endpoint)}out"] = toggle ^ 1;
        _io.Deliver(endpoint, bytes);
    }

    /// <summary>What the console has not ended with a line ending, and what the classes print at the end of the run.</summary>
    public void Finish()
    {
        _classes.Finish();
        if (_line.Count > 0)
        {
            Print($"USB: {Latin1(_line)} (no line ending)");
            _line = [];
        }
    }

    // ---- Options --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// usb-host.mjs's parseUsbOption: one of <see cref="USB_OPTIONS"/> into <paramref name="usb"/> (value: the next argument,
    /// null for none; unescape and escaped: the runner's, as --send's): null, or why it is wrong.
    /// </summary>
    public static string? ParseUsbOption(string arg, string? value, UsbOptions usb, Func<string, IReadOnlyList<byte>> unescape,
        Func<IReadOnlyList<byte>, string> escaped)
    {
        ArgumentNullException.ThrowIfNull(usb);
        ArgumentNullException.ThrowIfNull(unescape);
        ArgumentNullException.ThrowIfNull(escaped);
        if (arg == "--no-usb-host")
        {
            usb.Host = false;
            return null;
        }

        if (value is null)
        {
            return $"{arg} needs a value.";
        }

        if (UsbClasses.CLASS_OPTIONS.Contains(arg))
        {
            return UsbClasses.ParseClassOption(arg, value, usb);
        }

        if (arg == "--usb-send")
        {
            var match = UsbSendPattern().Match(value);
            var bytes = unescape(match.Groups[1].Value);
            usb.Sends.Add(new UsbSend(bytes, match.Groups[2].Success ? Rp2040Run.JsNumber(match.Groups[2].Value) : 0, $"\"{escaped(bytes)}\""));
        }
        else if (arg == "--usb-file")
        {
            usb.File = value;
        }
        else if (arg == "--usb-pause")
        {
            var match = UsbPausePattern().Match(value);
            if (!match.Success)
            {
                return $"--usb-pause takes a time in milliseconds, or two, e.g. 300-900, not '{value}'.";
            }

            usb.Pause = (Rp2040Run.JsNumber(match.Groups[1].Value), match.Groups[2].Success ? Rp2040Run.JsNumber(match.Groups[2].Value) : null);
        }
        else if (arg is "--usb-open" or "--usb-touch")
        {
            var at = Rp2040Run.JsNumber(value.EndsWith("ms", StringComparison.Ordinal) ? value[..^2] : value);
            if (!double.IsFinite(at) || at < 0)
            {
                return $"{arg} takes a time in milliseconds, not '{value}'.";
            }

            if (arg == "--usb-open")
            {
                usb.Open = at;
            }
            else
            {
                usb.Ports.Add(new UsbPort(1200, true, at));
                usb.Ports.Add(new UsbPort(1200, false, at + 1));
            }
        }
        else
        {
            var match = UsbPortPattern().Match(value);
            if (!match.Success)
            {
                return $"--usb-port takes a speed, DTR on or off and a time, e.g. 1200:off@500ms, not '{value}'.";
            }

            usb.Ports.Add(new UsbPort(Rp2040Run.JsNumber(match.Groups[1].Value), match.Groups[2].Value == "on",
                Rp2040Run.JsNumber(match.Groups[3].Value)));
        }

        return null;
    }

    // ---- Text, as JavaScript writes it ----------------------------------------------------------------------------------

    // String(number) of an integer
    internal static string Int(long value) => value.ToString(CultureInfo.InvariantCulture);

    // hex2: value.toString(16).padStart(2, '0')
    internal static string Hex2(int value) => value.ToString("x", CultureInfo.InvariantCulture).PadLeft(2, '0');

    // hex4: value.toString(16).padStart(4, '0')
    private static string Hex4(int value) => value.ToString("x", CultureInfo.InvariantCulture).PadLeft(4, '0');

    // dump (usb-classes.mjs's hex): the values in hex, two digits at least, a space between
    internal static string Dump(IEnumerable<int> bytes) => string.Join(' ', bytes.Select(Hex2));

    // Buffer.from(bytes).toString('latin1')
    internal static string Latin1(IEnumerable<int> bytes) => new([.. bytes.Select(value => (char)(value & 0xff))]);

    private static string Latin1(List<byte> bytes) => new([.. bytes.Select(value => (char)value)]);

    // JSON.stringify of a string: the quotes, \" \\ \b \f \n \r \t, \u00XX for the other control characters, \uXXXX for a
    // lone surrogate, everything else as it is
    internal static string JsonString(string text)
    {
        var json = new StringBuilder("\"");
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '"':
                    json.Append("\\\"");
                    break;
                case '\\':
                    json.Append("\\\\");
                    break;
                case '\b':
                    json.Append("\\b");
                    break;
                case '\f':
                    json.Append("\\f");
                    break;
                case '\n':
                    json.Append("\\n");
                    break;
                case '\r':
                    json.Append("\\r");
                    break;
                case '\t':
                    json.Append("\\t");
                    break;
                default:
                    if (c < 0x20 || (char.IsSurrogate(c) && !(char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                        && !(char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(text[i - 1]))))
                    {
                        json.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        json.Append(c);
                    }

                    break;
            }
        }

        return json.Append('"').ToString();
    }

    // ---- usb-host.mjs's patterns, as JavaScript reads them ([0-9] for \d, \z for $, [\s\S] for . with the s flag) -------

    [GeneratedRegex(@"^([\s\S]*?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex UsbSendPattern();

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)(?:-([0-9]+(?:\.[0-9]+)?))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex UsbPausePattern();

    [GeneratedRegex(@"^([0-9]+):(on|off)@([0-9]+(?:\.[0-9]+)?)ms\z", RegexOptions.CultureInvariant)]
    private static partial Regex UsbPortPattern();

    // ---- the host's records ----------------------------------------------------------------------------------------------

    // what the device's write of a buffer control made ready: its data toggle and length
    private sealed record Arm(int Data1, int Length);

    // the CDC ACM function: its interface, the bulk endpoints' numbers, the OUT endpoint's packet size
    private sealed record CdcFunction(int Acm, int In, int Out, int OutSize);

    // a control transfer, queued then under way
    private sealed class Transfer(int[] setup, IReadOnlyList<int>? data, Action<List<int>?, bool>? then, bool expectStall, string name)
    {
        public int[] Setup { get; } = setup;

        public IReadOnlyList<int>? Data { get; } = data;

        public Action<List<int>?, bool>? Then { get; } = then;

        public bool ExpectStall { get; } = expectStall;

        public string Name { get; } = name;

        public int Length { get; set; }

        public bool ToHost { get; set; }

        public List<int> Received { get; set; } = [];

        public int Sent { get; set; }

        public int Data1 { get; set; }

        public string Stage { get; set; } = "";

        public bool StatusArmed { get; set; }

        public IAlarm? Timer { get; set; }
    }

    // what configurationDescriptor found of the CDC ACM function (its JSON.stringify for the error)
    private sealed class Found
    {
        public bool Association { get; set; }

        public int? Acm { get; set; }

        public int? Data { get; set; }

        public (int Address, int Size)? Notification { get; set; }

        public (int Address, int Size)? In { get; set; }

        public (int Address, int Size)? Out { get; set; }

        public int Functional { get; set; }

        public string Json()
        {
            static string Number(int? value) => value is { } number ? Int(number) : "null";
            static string Endpoint((int Address, int Size)? endpoint) =>
                endpoint is var (address, size) ? $"{{\"address\":{Int(address)},\"size\":{Int(size)}}}" : "null";
            return $"{{\"association\":{(Association ? "true" : "false")},\"acm\":{Number(Acm)},\"data\":{Number(Data)}," +
                $"\"notification\":{Endpoint(Notification)},\"in\":{Endpoint(In)},\"out\":{Endpoint(Out)},\"functional\":{Int(Functional)}}}";
        }
    }
}
