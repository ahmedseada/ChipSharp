// The ATmega32U4's USB device controller and the PLL that clocks it, modelled far enough to run a CDC serial port end
// to end, and a USB host that drives it: enumeration, the console's bytes, text typed into it, and the 1200-baud touch.
// For the ATmega32U4 chip (run.mjs's --chip atmega32u4).
//
// tools/avr-sim/usb32u4.mjs (ChipSharp's own code) in C#, on AvrCpu's API: the same names (PascalCase), the same order
// of operations, the same timing (BUS_STEP_US, ATTACH_MS, RESET_MS, LOCK_US, ...) and the same printed lines, so that a
// program runs cycle for cycle as in tools/avr-sim. Changed, for C# only: the clock events that are cleared (the bus
// step, the start of frame) and the PLL's are delegates kept in fields, as AvrCpu finds an event by its callback's
// reference; the host's state is the Usb32u4Host class (usb32u4.mjs's plain object), its options the Usb32u4Options
// record; a bank's state is an enum (usb32u4.mjs's strings); a transaction's answer is the InAnswer struct or the
// Handshake enum ('ACK', 'NAK', 'STALL', null in usb32u4.mjs); a descriptor's byte past its end reads as JavaScript's
// undefined does (no match in a comparison, 0 in arithmetic).
//
// ChipSharp's fixes to the model, each in a block marked "ChipSharp's fix", found when Caterina (the Pro Micro's LUFA
// bootloader) was run against it; ChipSharp's own runtime never meets any of them:
//  1. USBINT's VBUSTI is set when USBCON's OTGPADE goes from 0 to 1 while the cable is in (DS 21.13: "Set by hardware
//     when a transition (high to low, low to high) has been detected on the VBUS pad"), and USB_GEN follows it; LUFA
//     starts the PLL only in that interrupt.
//  2. The host learns endpoint 0's size (bMaxPacketSize0) from the device descriptor's first 8 bytes (USB 2.0 9.6.1)
//     and uses it for the IN short-packet test, the IN size check and the OUT chunks, instead of 64; it learns it again
//     at each bus reset. The check that it is 64 is replaced by one against endpoint 0's own size (UECFG1X).
//  3. A stalled SET_CONTROL_LINE_STATE still opens (or closes) the port as its DTR says, as a PC's driver does (Linux's
//     cdc-acm ignores the error); the error line is still printed.
// And two blocks marked "ChipSharp's own", for chipsim's --boot (its chip resets and enumerates again, and its serial port
// on TCP touches the port): OptionsOnce, the options' timed events scheduled at the first enumeration only, and
// ChangeLine, a port change at any time. Neither changes a run without --boot.
//
// The registers and what each bit does are the datasheet's (ATmega16U4/32U4, Atmel-7766J 04/2016: 6.11.5-6.11.6 the PLL,
// 21.13 and 22.18 the USB registers, 22.2-22.17 the device's operation), cross-checked against the code that runs on
// real boards: Arduino's ArduinoCore-avr (cores/arduino/USBCore.cpp, CDC.cpp, USBAPI.h) and LUFA
// (LUFA/Drivers/USB/Core/AVR8: Endpoint_AVR8.h/.c, USBController_AVR8.c, Device_AVR8.h, DeviceStandardReq.c). Where the
// datasheet leaves a behaviour open, the one those stacks rely on is modelled, and named.
//
// The device (DS 22):
//   PLLCSR, PLLFRQ    PLLE starts the PLL, PLOCK comes LOCK_US later; the USB clock is 48 MHz only with PINDIV set (16 MHz
//                     in, divided by 2) and PLLFRQ's PDIV 0100 with PLLUSB 0, or PDIV 1010 (96 MHz) with PLLUSB 1
//   UHWCON, USBCON    UVREGE; USBE (0 resets the controller: every USB register to its reset value), FRZCLK, OTGPADE
//   USBSTA            VBUS, with the VBUS pad on (OTGPADE)
//   USBINT            VBUSTI (ChipSharp's fix 1), cleared by writing 0; with USBCON's VBUSTE, the USB_GEN interrupt
//   UDCON             DETACH (reset 1); attached while USBE, the clock on (FRZCLK 0), the PLL locked, DETACH 0
//   UDINT, UDIEN      SUSPI, SOFI, EORSTI, WAKEUPI, EORSMI, UPRSMI, cleared by writing 0 (writing 1 does nothing): the
//                     USB_GEN interrupt (vector 11, word address 0x14) while one is set with its enable
//   UDADDR            UADD, and ADDEN, which hardware clears; the host talks to address UADD only with ADDEN set.
//                     "ADDEN and UADD shall not be written at the same time" (DS 22.7): a write of both with ADDEN set
//                     while UADD changes is reported
//   UDFNUML, UDFNUMH  the frame number, one more each start of frame
//   UENUM             the endpoint the registers below are (0-6)
//   UERST             EPRSTn empties endpoint n's banks and resets its UEINTX, UESTA0X and UESTA1X (not its data toggle)
//   UECONX            EPEN (0 resets the endpoint and its data toggle), STALLRQ, STALLRQC, RSTDT
//   UECFG0X, UECFG1X  type and direction; size, banks and ALLOC: CFGOK when it fits (endpoint 0: 64 bytes and one bank,
//                     endpoint 1: 256 and two, the others 64 and two; 832 bytes in all). An endpoint allocated while a
//                     higher one is (the memory is allocated from endpoint 0 up: DS 21.9) is reported
//   UESTA0X, UESTA1X  CFGOK, DTSEQ, NBUSYBK; CTRLDIR, CURRBK
//   UEINTX            FIFOCON, NAKINI, RWAL, NAKOUTI, RXSTPI, RXOUTI/KILLBK, STALLEDI, TXINI: a flag is cleared by
//                     writing 0 while it is set (a write is weighed against the flags as they were); FIFOCON written 0
//                     sends an IN bank or frees an OUT one; KILLBK written 1 on an IN endpoint kills the last bank written,
//                     which is reported (a program clears TXINI and FIFOCON on an IN endpoint with bit 2 at 0, as
//                     Arduino's ReleaseTX, 0x3A, does). The control endpoint (DS 22.12): one bank for SETUP, OUT and IN;
//                     RXSTPI when a SETUP is in it (which clears every other flag and the bank, and the stall), RXOUTI
//                     when an OUT is, TXINI while the bank is free; TXINI cleared sends what was written (an empty
//                     packet when nothing was); an OUT in the status stage drops what was written (DS 22.12.2)
//   UEIENX, UEINT     the interrupt enables of each endpoint, and which endpoints ask: USB_COM (vector 12, 0x16)
//   UEDATX, UEBCLX    the bank's bytes, one at a time, and how many there are; a read of an empty bank, or a write into a
//                     full one, is reported
//   data toggles      each bulk and interrupt endpoint's, the device's and the host's: an OUT with the wrong one is
//                     acknowledged and dropped, an IN with the wrong one dropped by the host, both reported
//
// The host: 100 ms after the device attaches, a bus reset (EORSTI), then frames every millisecond (SOFI), and the
// enumeration Windows does: GET_DESCRIPTOR of the device (64 bytes asked), SET_ADDRESS 5, GET_DESCRIPTOR of the device
// (18), of the configuration (9, then its total), of strings 0, 2 and 1, SET_CONFIGURATION 1; then the CDC ACM function
// is found from the descriptors (its interface association, the communications and data interfaces, the bulk IN and OUT
// endpoints) and the port opened as a terminal opens it: SET_LINE_CODING 115200 8N1, SET_CONTROL_LINE_STATE DTR and RTS.
// While the port is open the bulk IN endpoint is read every frame (the console), and text to send goes out over the
// bulk OUT one, 64 bytes a packet, as it is taken. The 1200-baud touch (as PlatformIO's and the Arduino IDE's): the port
// at 1200 baud with DTR on, then DTR off. Control transfers wait for the device (it NAKs until its interrupt has
// answered); each transaction is one bus step, BUS_STEP_US apart.
//
// What it leaves out, which the console and the reset do not need: the bus's electrical side and its timing within a
// frame (one transaction a bus step, never two at once), low speed, suspend and resume (the host never suspends the
// bus), remote wake-up, isochronous endpoints, the interrupt endpoint's notifications (the host never reads endpoint
// 1: the device never sends any), more than one configuration, the bus's bandwidth (a bulk transaction may come each
// bus step), the OTG and host parts of the controller, CRC errors, and the first NAK of the status stage (DS 22.12.2).

using System.Text;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>Text typed into the USB console (run.mjs's --usb-send): its bytes, the time they start going out, its label.</summary>
/// <param name="Bytes">The bytes (the text's UTF-8, with its escapes as bytes).</param>
/// <param name="At">When they are typed, in simulated milliseconds.</param>
/// <param name="Label">How the "input: USB ..." line names them (run.mjs's quoted, escaped text).</param>
public sealed record Usb32u4Send(IReadOnlyList<byte> Bytes, double At, string Label);

/// <summary>SET_LINE_CODING and SET_CONTROL_LINE_STATE at a time (run.mjs's --usb-port; --usb-touch is two of them).</summary>
/// <param name="Baud">The speed SET_LINE_CODING sends.</param>
/// <param name="Dtr">DTR (and RTS) on or off.</param>
/// <param name="At">When, in simulated milliseconds.</param>
public sealed record Usb32u4Port(long Baud, bool Dtr, double At);

/// <summary>The host's options (usb32u4.mjs's options).</summary>
/// <param name="Host">Whether a host is on the USB port (false: run.mjs's --no-usb-host, no cable).</param>
/// <param name="Open">When the port is opened, in simulated milliseconds; null: once the device is configured.</param>
/// <param name="Sends">Text typed into the console.</param>
/// <param name="Ports">SET_LINE_CODING and SET_CONTROL_LINE_STATE at a time.</param>
public sealed record Usb32u4Options(bool Host = true, double? Open = null, IReadOnlyList<Usb32u4Send>? Sends = null,
    IReadOnlyList<Usb32u4Port>? Ports = null);

/// <summary>The USB host's state (usb32u4.mjs's host).</summary>
public sealed class Usb32u4Host
{
    /// <summary>"detached", "attached", "reset" (the bus reset), "default" (after it) or "configured".</summary>
    public string State { get; internal set; } = "detached";

    /// <summary>The address the host talks to: 0, then 5 after SET_ADDRESS.</summary>
    public int Address { get; internal set; }

    /// <summary>Whether the port is open (DTR on): the console's IN endpoint is read and text is sent.</summary>
    public bool Open { get; internal set; }

    /// <summary>
    /// The bytes still to send over the bulk OUT endpoint, a packet at a time; text typed into the console goes here.
    /// </summary>
    public List<byte> SendQueue { get; } = [];

    /// <summary>The device's vendor and product IDs, from its device descriptor.</summary>
    public (int Vendor, int Product)? Device { get; internal set; }

    /// <summary>The device's manufacturer string (string 1).</summary>
    public string? Manufacturer { get; internal set; }

    /// <summary>The device's product string (string 2).</summary>
    public string? Product { get; internal set; }

    internal int Generation { get; set; }

    internal Dictionary<int, int> Toggles { get; } = [];

    internal List<Usb32u4Request> Queue { get; } = [];

    internal Usb32u4Transfer? Transfer { get; set; }

    internal long? PauseUntil { get; set; }

    internal int? Acm { get; set; }

    internal int? DataIn { get; set; }

    internal int? DataOut { get; set; }

    internal int OutSize { get; set; }

    internal bool Turn { get; set; }

    internal bool StalledIn { get; set; }

    // ChipSharp's fix 2: endpoint 0's size as the device descriptor gives it (bMaxPacketSize0), null until it is learnt
    internal int? Ep0 { get; set; }
}

/// <summary>A control transfer the host has queued: its SETUP, the data it sends (or null), what is done with the answer.</summary>
internal sealed record Usb32u4Request(byte[] Setup, byte[]? Data, Action<List<byte>?> Then);

/// <summary>The control transfer under way: its request, its stage ("setup", "data", "status"), what it has moved.</summary>
internal sealed class Usb32u4Transfer(Usb32u4Request request, long started)
{
    public byte[] Setup { get; } = request.Setup;

    public byte[]? Data { get; } = request.Data;

    public Action<List<byte>?> Then { get; } = request.Then;

    public string Stage { get; set; } = "setup";

    public List<byte> Received { get; } = [];

    public int Sent { get; set; }

    public long Started { get; } = started;

    public bool Unanswered { get; set; }
}

/// <summary>
/// The ATmega32U4's USB device controller and PLL on <see cref="AvrCpu"/>'s I/O registers, and the USB host that drives
/// it (tools/avr-sim/usb32u4.mjs). A chip makes one after its other peripherals, with its clock, a print callback (each
/// line without its time stamp: the chip puts the time in front, as run.mjs's print does) and the host's options; at the
/// end of the run it calls <see cref="Finish"/>, writes <see cref="ConsoleBytes"/> to --usb-file and exits with 3 when
/// <see cref="Errors"/> is not 0.
/// </summary>
public sealed class Usb32u4
{
    // the PLL's lock time here (DS 6.11.5: "about several ms" on the chip; any wait for PLOCK works)
    private const int LOCK_US = 100;
    private const int BUS_STEP_US = 20; // a transaction every 20 microseconds
    private const int ATTACH_MS = 100; // the host's wait after the attach (USB 2.0 7.1.7.3: at least 100 ms)
    private const int RESET_MS = 10; // the bus reset (USB 2.0 7.1.7.5: at least 10 ms)
    private const int RESET_RECOVERY_MS = 10; // after the bus reset (USB 2.0 7.1.7.5: TRSTRCY)
    private const int ADDRESS_RECOVERY_MS = 2; // after SET_ADDRESS (USB 2.0 9.2.6.3)
    private const int TRANSFER_LIMIT_MS = 500; // a control transfer that takes longer is an error
    private const int DEVICE_ADDRESS = 5;

    // Registers (data addresses).
    private const int PLLCSR = 0x49;
    private const int PLLFRQ = 0x52;
    private const int UHWCON = 0xd7;
    private const int USBCON = 0xd8;
    private const int USBSTA = 0xd9;
    private const int USBINT = 0xda;
    private const int UDCON = 0xe0;
    private const int UDINT = 0xe1;
    private const int UDIEN = 0xe2;
    private const int UDADDR = 0xe3;
    private const int UDFNUML = 0xe4;
    private const int UDFNUMH = 0xe5;
    private const int UDMFN = 0xe6;
    private const int UEINTX = 0xe8;
    private const int UENUM = 0xe9;
    private const int UERST = 0xea;
    private const int UECONX = 0xeb;
    private const int UECFG0X = 0xec;
    private const int UECFG1X = 0xed;
    private const int UESTA0X = 0xee;
    private const int UESTA1X = 0xef;
    private const int UEIENX = 0xf0;
    private const int UEDATX = 0xf1;
    private const int UEBCLX = 0xf2;
    private const int UEBCHX = 0xf3;
    private const int UEINT = 0xf4;

    // Bits.
    private const int PLOCK = 0x01;
    private const int PLLE = 0x02;
    private const int PINDIV = 0x10;
    private const int USBE = 0x80;
    private const int FRZCLK = 0x20;
    private const int OTGPADE = 0x10;
    private const int UVREGE = 0x01;
    private const int DETACH = 0x01;
    private const int LSM = 0x04;
    private const int SOFI = 0x04;
    private const int EORSTI = 0x08;
    private const int ADDEN = 0x80;
    private const int FIFOCON = 0x80;
    private const int NAKINI = 0x40;
    private const int RWAL = 0x20;
    private const int NAKOUTI = 0x10;
    private const int RXSTPI = 0x08;
    private const int RXOUTI = 0x04;
    private const int STALLEDI = 0x02;
    private const int TXINI = 0x01;
    private const int TXINE = 0x01;
    private const int STALLEDE = 0x02;
    private const int RXOUTE = 0x04;
    private const int RXSTPE = 0x08;
    private const int NAKOUTE = 0x10;
    private const int NAKINE = 0x40;
    private const int STALLRQ = 0x20;
    private const int STALLRQC = 0x10;
    private const int RSTDT = 0x08;
    private const int EPEN = 0x01;
    private const int ALLOC = 0x02;
    private const int CFGOK = 0x80;
    private const int VBUSTI = 0x01; // USBINT (DS 21.13.4); ChipSharp's fix 1 sets it

    private const int ENDPOINTS = 7;
    private const int DPRAM = 832;

    private static readonly Dictionary<int, string> REQUESTS = new()
    {
        [0] = "GET_STATUS", [1] = "CLEAR_FEATURE", [3] = "SET_FEATURE", [5] = "SET_ADDRESS", [6] = "GET_DESCRIPTOR",
        [8] = "GET_CONFIGURATION", [9] = "SET_CONFIGURATION", [10] = "GET_INTERFACE", [11] = "SET_INTERFACE",
        [0x20] = "SET_LINE_CODING", [0x21] = "GET_LINE_CODING", [0x22] = "SET_CONTROL_LINE_STATE", [0x23] = "SEND_BREAK",
    };

    private readonly AvrCpu _cpu;
    private readonly double _clockHz;
    private readonly AvrInterruptConfig USB_GEN;
    private readonly AvrInterruptConfig USB_COM;
    private readonly Endpoint[] _endpoints;
    private readonly List<byte> _consoleLine = [];
    private readonly Action _step;
    private readonly Action _frame;
    private readonly Action _pllUpdate;
    private long? _pllLockAt;
    private int _frameNumber;
    private bool _ctrlDirIn;
    private bool? _wasAttached;

    /// <summary>
    /// The USB controller of <paramref name="cpu"/>, clocked at <paramref name="clockHz"/>: <paramref name="print"/> gets
    /// each line (without its time), a fault as "USB error: ..."; <paramref name="options"/> are the host's.
    /// </summary>
    public Usb32u4(AvrCpu cpu, double clockHz, Action<string> print, Usb32u4Options options)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(print);
        ArgumentNullException.ThrowIfNull(options);
        _cpu = cpu;
        _clockHz = clockHz;
        Print = print;
        Options = options;
        Errors = 0;
        USB_GEN = new AvrInterruptConfig(Address: 0x14, FlagRegister: UDINT, FlagMask: 0, EnableRegister: UDIEN,
            EnableMask: 0, Constant: true);
        USB_COM = new AvrInterruptConfig(Address: 0x16, FlagRegister: UEINT, FlagMask: 0, EnableRegister: UEINT,
            EnableMask: 0, Constant: true);
        _endpoints = new Endpoint[ENDPOINTS];
        for (var n = 0; n < ENDPOINTS; n++)
        {
            _endpoints[n] = new Endpoint(n);
        }

        _pllLockAt = null;
        ResetController();
        cpu.Data[USBCON] = FRZCLK;
        cpu.Data[PLLFRQ] = 0x04;
        Host = new Usb32u4Host();
        _pllUpdate = Update;
        Hook();
        _step = BusStep;
        _frame = StartOfFrame;
        cpu.AddClockEvent(_step, Cycles(BUS_STEP_US));
    }

    /// <summary>Where each line goes (without its time): the chip's print.</summary>
    public Action<string> Print { get; }

    /// <summary>The host's options.</summary>
    public Usb32u4Options Options { get; }

    /// <summary>How many "USB error: ..." lines were printed.</summary>
    public int Errors { get; private set; }

    /// <summary>The console's bytes, as read from its bulk IN endpoint (run.mjs's --usb-file).</summary>
    public List<byte> ConsoleBytes { get; } = [];

    /// <summary>The USB host.</summary>
    public Usb32u4Host Host { get; }

    // ChipSharp's own, not usb32u4.mjs's (chipsim's --boot and its serial port on TCP)
    /// <summary>
    /// Whether the options' timed events (--usb-open, --usb-port, --usb-touch, --usb-send) are scheduled at the first
    /// enumeration only (a --boot run, where the chip resets and its bootloader and program each enumerate), not again at
    /// each: usb32u4.mjs schedules them at each, and a run of it never enumerates twice.
    /// </summary>
    public bool OptionsOnce { get; set; }

    private bool _optionsScheduled;

    /// <summary>SET_LINE_CODING and SET_CONTROL_LINE_STATE now, as --usb-port does at its time (the touch of chipsim's --serial-touch).</summary>
    public void ChangeLine(long baud, bool dtr)
    {
        Print($"USB port: {baud} baud, DTR {(dtr ? "on" : "off")}");
        LineCoding(baud, dtr);
    }
    // end of ChipSharp's own

    private long Cycles(double microseconds) => (long)Math.Max(1, JsText.Round(microseconds * _clockHz / 1e6));

    private void Error(string text)
    {
        Errors++;
        Print($"USB error: {text}");
    }

    // USBE cleared, or start-up: every USB device register to its reset value (DS 22.2).
    private void ResetController()
    {
        var data = _cpu.Data;
        data[UDCON] = DETACH;
        data[UDINT] = 0;
        data[UDIEN] = 0;
        data[UDADDR] = 0;
        data[UDFNUML] = 0;
        data[UDFNUMH] = 0;
        data[UENUM] = 0;
        foreach (var endpoint in _endpoints)
        {
            endpoint.Cfg0 = 0;
            endpoint.Cfg1 = 0;
            endpoint.Enabled = false;
            endpoint.Allocated = false;
            endpoint.Cfgok = false;
            endpoint.Ienx = 0;
            endpoint.Stall = false;
            endpoint.Toggle = 0;
            endpoint.Reset();
        }

        _frameNumber = 0;
    }

    private Endpoint Selected
    {
        get
        {
            var number = _cpu.Data[UENUM] & 7;
            return number < ENDPOINTS ? _endpoints[number] : _endpoints[0];
        }
    }

    private bool PllLocked => (_cpu.Data[PLLCSR] & PLLE) != 0 && _pllLockAt is { } lockAt && _cpu.Cycles >= lockAt;

    // 48 MHz for the controller: PINDIV with a 16 MHz clock, and PLLFRQ's PDIV 0100 (48 MHz, PLLUSB 0) or 1010 (96 MHz,
    // PLLUSB 1) (DS 6.11.6).
    private bool UsbClockOk
    {
        get
        {
            var frq = _cpu.Data[PLLFRQ];
            var pdiv = frq & 0x0f;
            var pllusb = (frq & 0x40) != 0;
            var input = (_cpu.Data[PLLCSR] & PINDIV) != 0 ? _clockHz / 2.0 : _clockHz;
            return input == 8e6 && (frq & 0x80) == 0 && ((pdiv == 4 && !pllusb) || (pdiv == 10 && pllusb));
        }
    }

    private bool Attached
    {
        get
        {
            var data = _cpu.Data;
            return (data[USBCON] & USBE) != 0 && (data[USBCON] & FRZCLK) == 0 && PllLocked && UsbClockOk
                && (data[UDCON] & DETACH) == 0;
        }
    }

    // ---- The registers ---------------------------------------------------------------------------------------------

    private void Hook()
    {
        var cpu = _cpu;
        void Write(int address, Action<int> handler)
        {
            cpu.WriteHooks[address] = (value, _, _, _) =>
            {
                handler(value & 0xff);
                Update();
                return true;
            };
        }

        void Read(int address, Func<int> handler)
        {
            cpu.ReadHooks[address] = _ => (byte)handler();
        }

        Write(PLLCSR, value =>
        {
            var before = cpu.Data[PLLCSR];
            cpu.Data[PLLCSR] = (byte)(value & (PINDIV | PLLE));
            if ((value & PLLE) != 0 && (before & PLLE) == 0)
            {
                _pllLockAt = cpu.Cycles + Cycles(LOCK_US);
                cpu.AddClockEvent(_pllUpdate, Cycles(LOCK_US) + 1);
            }
            else if ((value & PLLE) == 0)
            {
                _pllLockAt = null;
            }
        });
        Read(PLLCSR, () => (cpu.Data[PLLCSR] & (PINDIV | PLLE)) | (PllLocked ? PLOCK : 0));
        Write(PLLFRQ, value =>
        {
            cpu.Data[PLLFRQ] = (byte)value;
        });
        Write(UHWCON, value =>
        {
            cpu.Data[UHWCON] = (byte)(value & UVREGE);
        });
        Write(USBCON, value =>
        {
            var before = cpu.Data[USBCON];
            cpu.Data[USBCON] = (byte)(value & (USBE | FRZCLK | OTGPADE | 0x01));
            if ((value & USBE) == 0)
            {
                if ((before & USBE) != 0)
                {
                    ResetController();
                }
            }

            // ChipSharp's fix 1: VBUSTI. The VBUS pad turned on (OTGPADE from 0 to 1) with the cable in is a transition
            // on it, which sets USBINT's VBUSTI (DS 21.13: "Set by hardware when a transition (high to low, low to high)
            // has been detected on the VBUS pad"); Update, after this handler, raises USB_GEN when VBUSTE is set. LUFA
            // (Caterina) starts the PLL only in that interrupt; Arduino's core starts it itself.
            if ((value & OTGPADE) != 0 && (before & OTGPADE) == 0 && Options.Host)
            {
                cpu.Data[USBINT] |= VBUSTI;
            }
        });
        Read(USBSTA, () => ((cpu.Data[USBCON] & OTGPADE) != 0 && Options.Host ? 0x01 : 0) | 0x02);
        Write(USBSTA, _ => { });
        Write(USBINT, value =>
        {
            cpu.Data[USBINT] &= (byte)value;
        });
        Write(UDCON, value =>
        {
            if ((cpu.Data[USBCON] & USBE) == 0)
            {
                return;
            }

            if ((value & LSM) != 0)
            {
                Error("UDCON: LSM set, low speed; the host is a full-speed one");
            }

            cpu.Data[UDCON] = (byte)((cpu.Data[UDCON] & 0x02) | (value & 0x0d) | (value & 0x02));
        });
        Write(UDINT, value =>
        {
            if ((value & 0x82) != 0)
            {
                Error($"UDINT written 0x{JsText.Hex(value)}: bits 7 and 1 are reserved (\"do not set\")");
            }

            cpu.Data[UDINT] &= (byte)(value | 0x82);
        });
        Write(UDIEN, value =>
        {
            cpu.Data[UDIEN] = (byte)(value & 0x7d);
        });
        Write(UDADDR, value =>
        {
            var before = cpu.Data[UDADDR];
            if ((value & ADDEN) != 0 && (value & 0x7f) != (before & 0x7f))
            {
                Error($"UDADDR written 0x{JsText.Hex(value)}: UADD and ADDEN at once (\"ADDEN and UADD shall not be written at " +
                    "the same time\", DS 22.7)");
            }

            // ADDEN: set by software, cleared by hardware only (DS 22.18.1)
            cpu.Data[UDADDR] = (byte)((value & 0x7f) | ((value | before) & ADDEN));
        });
        Read(UDFNUML, () => _frameNumber & 0xff);
        Read(UDFNUMH, () => (_frameNumber >> 8) & 0x07);
        Read(UDMFN, () => 0);
        Write(UENUM, value =>
        {
            if ((value & 7) == 7)
            {
                Error("UENUM written 7, which is forbidden");
            }

            cpu.Data[UENUM] = (byte)(value & 7);
        });
        Write(UERST, value =>
        {
            for (var n = 0; n < ENDPOINTS; n++)
            {
                if ((value & (1 << n)) != 0)
                {
                    var endpoint = _endpoints[n];
                    endpoint.Reset();
                    if (endpoint.Allocated)
                    {
                        endpoint.MakeBanks();
                    }
                }
            }

            cpu.Data[UERST] = (byte)(value & 0x7f);
        });
        Write(UECONX, value =>
        {
            var endpoint = Selected;
            if ((value & STALLRQC) != 0)
            {
                endpoint.Stall = false;
            }

            if ((value & STALLRQ) != 0)
            {
                endpoint.Stall = true;
            }

            if ((value & RSTDT) != 0)
            {
                endpoint.Toggle = 0;
            }

            var enable = (value & EPEN) != 0;
            if (!enable && endpoint.Enabled)
            {
                endpoint.Toggle = 0; // "A clear of EPEN acts as an endpoint reset ... It resets the data toggle field" (DS 22.6)
                endpoint.Reset();
            }

            endpoint.Enabled = enable;
        });
        Read(UECONX, () => (Selected.Enabled ? EPEN : 0) | (Selected.Stall ? STALLRQ : 0));
        Write(UECFG0X, value =>
        {
            Selected.Cfg0 = value & 0xc1;
        });
        Read(UECFG0X, () => Selected.Cfg0);
        Write(UECFG1X, value => Configure(Selected, value & 0x7e));
        Read(UECFG1X, () => Selected.Cfg1);
        Read(UESTA0X, () =>
        {
            var endpoint = Selected;
            var busy = endpoint.Banks.Count(bank => endpoint.IsIn ? bank.State == BankState.Host : bank.State == BankState.Cpu);
            return (endpoint.Cfgok ? CFGOK : 0) | ((endpoint.Toggle & 1) << 2) | busy;
        });
        Write(UESTA0X, _ => { });
        Read(UESTA1X, () =>
        {
            var endpoint = Selected;
            return (endpoint.Number == 0 && _ctrlDirIn ? 0x04 : 0) | (endpoint.CpuBank & 3);
        });
        Write(UEIENX, value =>
        {
            Selected.Ienx = value & 0xdf;
        });
        Read(UEIENX, () => Selected.Ienx);
        Read(UEINTX, () => Ueintx(Selected));
        Write(UEINTX, value => WriteUeintx(Selected, value));
        Read(UEDATX, () => ReadData(Selected));
        Write(UEDATX, value => WriteData(Selected, value));
        Read(UEBCLX, () => ByteCount(Selected) & 0xff);
        Read(UEBCHX, () => (ByteCount(Selected) >> 8) & 0x07);
        Read(UEINT, Ueint);
    }

    // UECFG1X with ALLOC: the endpoint's memory, CFGOK when it fits (DS 21.9, 22.6, 22.18.2).
    private void Configure(Endpoint endpoint, int value)
    {
        endpoint.Cfg1 = value;
        if ((value & ALLOC) == 0)
        {
            endpoint.Allocated = false;
            endpoint.Cfgok = false;
            return;
        }

        var higher = Array.Find(_endpoints, other => other.Number > endpoint.Number && other.Allocated);
        if (higher is not null && !endpoint.Allocated)
        {
            Error($"endpoint {endpoint.Number} allocated after endpoint {higher.Number}: the memory is allocated from " +
                "endpoint 0 up (DS 21.9), so the higher one's moves");
        }

        var size = endpoint.Size;
        var banks = endpoint.BankCount;
        var most = endpoint.Number == 0 ? 64 : endpoint.Number == 1 ? 256 : 64;
        var others = _endpoints.Where(other => other != endpoint && other.Allocated)
            .Aggregate(0, (sum, other) => sum + (other.Size * other.BankCount));
        endpoint.Allocated = true;
        endpoint.Cfgok = size <= most && banks <= (endpoint.Number == 0 ? 1 : 2) && ((value >> 2) & 3) < 2
            && others + (size * banks) <= DPRAM;
        if (!endpoint.Cfgok)
        {
            Error($"endpoint {endpoint.Number}: {size} bytes in {banks} banks do not fit (CFGOK 0)");
        }

        if (endpoint.Type == 0)
        {
            endpoint.Control = new Bank(BankState.Free);
        }
        else
        {
            endpoint.MakeBanks();
        }
    }

    // UEINTX as the CPU reads it.
    private static int Ueintx(Endpoint endpoint)
    {
        if (endpoint.Type == 0)
        {
            var state = endpoint.Control.State;
            return (endpoint.Flags & (RXSTPI | RXOUTI | NAKINI | NAKOUTI | STALLEDI)) | (state == BankState.Free ? TXINI : 0);
        }

        var bank = endpoint.CpuBankOrNull;
        if (bank is null)
        {
            return endpoint.Flags & (NAKINI | NAKOUTI | STALLEDI);
        }

        var mine = bank.State == BankState.Cpu;
        var rwal = !endpoint.Stall && (endpoint.IsIn ? mine && bank.Bytes.Count < endpoint.Size
            : mine && bank.Read < bank.Bytes.Count);
        return endpoint.Flags | (mine ? FIFOCON : 0) | (rwal ? RWAL : 0);
    }

    // UEINTX written: each flag set before and written 0 is cleared, and does what clearing it does.
    private void WriteUeintx(Endpoint endpoint, int value)
    {
        var before = Ueintx(endpoint);
        var cleared = before & ~value;
        endpoint.Flags &= ~(cleared & (NAKINI | NAKOUTI | STALLEDI));
        if (endpoint.Type == 0)
        {
            var control = endpoint.Control;
            if ((cleared & RXSTPI) != 0)
            {
                endpoint.Flags &= ~RXSTPI;
                if (control.State == BankState.Setup)
                {
                    control.State = BankState.Free;
                    control.Bytes = [];
                    control.Read = 0;
                }
            }

            if ((cleared & RXOUTI) != 0)
            {
                endpoint.Flags &= ~RXOUTI;
                if (control.State == BankState.Out)
                {
                    control.State = BankState.Free;
                    control.Bytes = [];
                    control.Read = 0;
                }
            }

            if ((cleared & TXINI) != 0 && control.State == BankState.Free)
            {
                control.State = BankState.In; // what was written goes at the next IN (an empty packet when nothing was)
            }

            return;
        }

        if (endpoint.IsIn)
        {
            if ((value & RXOUTI) != 0)
            {
                // bit 2 is KILLBK on an IN endpoint: a 1 kills the last bank written (DS 22.18.2)
                Error($"UEINTX written 0x{JsText.Hex(value)} on IN endpoint {endpoint.Number}: KILLBK (bit 2) set, which kills " +
                    "the last bank written");
                var killed = endpoint.LastWritten;
                if (killed is not null && killed.State == BankState.Host)
                {
                    killed.State = BankState.Cpu;
                    killed.Bytes = [];
                }
            }

            endpoint.Flags &= ~(cleared & TXINI);
            if ((cleared & FIFOCON) != 0)
            {
                var bank = endpoint.Banks[endpoint.CpuBank];
                bank.State = BankState.Host;
                endpoint.LastWritten = bank;
                endpoint.CpuBank = (endpoint.CpuBank + 1) % endpoint.Banks.Count;
                if (endpoint.Banks[endpoint.CpuBank].State == BankState.Cpu)
                {
                    endpoint.Flags |= TXINI;
                }
            }

            return;
        }

        endpoint.Flags &= ~(cleared & RXOUTI);
        if ((cleared & FIFOCON) != 0)
        {
            var bank = endpoint.Banks[endpoint.CpuBank];
            bank.State = BankState.Host;
            bank.Bytes = [];
            bank.Read = 0;
            endpoint.CpuBank = (endpoint.CpuBank + 1) % endpoint.Banks.Count;
            if (endpoint.Banks[endpoint.CpuBank].State == BankState.Cpu)
            {
                endpoint.Flags |= RXOUTI;
            }
        }
    }

    private int ReadData(Endpoint endpoint)
    {
        var bank = endpoint.Type == 0 ? endpoint.Control : endpoint.CpuBankOrNull;
        var readable = endpoint.Type == 0 ? bank!.State is BankState.Setup or BankState.Out
            : bank is not null && bank.State == BankState.Cpu && !endpoint.IsIn;
        if (!readable || bank!.Read >= bank.Bytes.Count)
        {
            Error($"UEDATX read on endpoint {endpoint.Number} with no byte in its bank");
            return 0;
        }

        return bank.Bytes[bank.Read++];
    }

    private void WriteData(Endpoint endpoint, int value)
    {
        var bank = endpoint.Type == 0 ? endpoint.Control : endpoint.CpuBankOrNull;
        var writable = endpoint.Type == 0 ? bank!.State == BankState.Free
            : bank is not null && bank.State == BankState.Cpu && endpoint.IsIn && bank.Bytes.Count < endpoint.Size;
        if (!writable || bank!.Bytes.Count >= endpoint.Size)
        {
            Error($"UEDATX written on endpoint {endpoint.Number} with no room in its bank");
            return;
        }

        bank.Bytes.Add((byte)value);
    }

    private static int ByteCount(Endpoint endpoint)
    {
        var bank = endpoint.Type == 0 ? endpoint.Control : endpoint.CpuBankOrNull;
        if (bank is null)
        {
            return 0;
        }

        return endpoint.IsIn || (endpoint.Type == 0 && bank.State == BankState.Free) ? bank.Bytes.Count
            : bank.Bytes.Count - bank.Read;
    }

    // Which endpoints ask for an interrupt (UEINT): a flag with its enable.
    private int Ueint()
    {
        var bits = 0;
        foreach (var endpoint in _endpoints)
        {
            var flags = Ueintx(endpoint);
            var ienx = endpoint.Ienx;
            if (((flags & TXINI) != 0 && (ienx & TXINE) != 0) || ((flags & RXOUTI) != 0 && (ienx & RXOUTE) != 0)
                || ((flags & RXSTPI) != 0 && (ienx & RXSTPE) != 0) || ((flags & STALLEDI) != 0 && (ienx & STALLEDE) != 0)
                || ((flags & NAKOUTI) != 0 && (ienx & NAKOUTE) != 0) || ((flags & NAKINI) != 0 && (ienx & NAKINE) != 0))
            {
                bits |= 1 << endpoint.Number;
            }
        }

        return bits;
    }

    /// <summary>The two interrupts follow their flags: pending while one is set with its enable, until the program clears it.</summary>
    public void Update()
    {
        var cpu = _cpu;
        var general = (cpu.Data[UDINT] & cpu.Data[UDIEN]) != 0 || ((cpu.Data[USBINT] & 1) != 0 && (cpu.Data[USBCON] & 1) != 0);
        if (general)
        {
            cpu.QueueInterrupt(USB_GEN);
        }
        else
        {
            cpu.ClearInterrupt(USB_GEN, clearFlag: false);
        }

        if (Ueint() != 0)
        {
            cpu.QueueInterrupt(USB_COM);
        }
        else
        {
            cpu.ClearInterrupt(USB_COM, clearFlag: false);
        }

        var attached = Attached;
        if (attached != _wasAttached)
        {
            _wasAttached = attached;
            AttachChanged(attached);
        }
    }

    private void SetGeneral(int bits)
    {
        _cpu.Data[UDINT] |= (byte)bits;
        Update();
    }

    // ---- Transactions: the device's side of each -------------------------------------------------------------------

    // The device answers at the address the host sends to: UADD with ADDEN, else 0.
    private bool Answers(int address)
    {
        var udaddr = _cpu.Data[UDADDR];
        return address == ((udaddr & ADDEN) != 0 ? udaddr & 0x7f : 0);
    }

    private static bool Usable(Endpoint endpoint) => endpoint.Enabled && endpoint.Allocated && endpoint.Cfgok;

    // A SETUP packet to endpoint 0: always acknowledged; the bank holds it, every other flag and the stall cleared (DS
    // 22.11.1, 22.12). Ack, or None when the endpoint does not answer.
    private Handshake Setup(byte[] bytes)
    {
        var endpoint = _endpoints[0];
        if (!Usable(endpoint) || endpoint.Type != 0)
        {
            return Handshake.None;
        }

        endpoint.Stall = false;
        endpoint.Flags = RXSTPI;
        endpoint.Control = new Bank(BankState.Setup, [.. bytes]);
        _ctrlDirIn = (bytes[0] & 0x80) != 0;
        Update();
        return Handshake.Ack;
    }

    // An IN to an endpoint: Data when a bank was ready, Nak, Stall, or None when it does not answer.
    private InAnswer In(int number)
    {
        var endpoint = _endpoints[number];
        if (!Usable(endpoint) || (endpoint.Type != 0 && !endpoint.IsIn))
        {
            return new InAnswer(Handshake.None);
        }

        InAnswer result;
        if (endpoint.Stall)
        {
            endpoint.Flags |= STALLEDI;
            result = new InAnswer(Handshake.Stall);
        }
        else if (endpoint.Type == 0)
        {
            var control = endpoint.Control;
            if (control.State == BankState.In)
            {
                result = new InAnswer(Handshake.Data, control.Bytes, null);
                endpoint.Control = new Bank(BankState.Free);
            }
            else
            {
                endpoint.Flags |= NAKINI;
                result = new InAnswer(Handshake.Nak);
            }
        }
        else
        {
            var bank = endpoint.Banks[endpoint.HostBank];
            if (bank.State == BankState.Host)
            {
                result = new InAnswer(Handshake.Data, bank.Bytes, endpoint.Toggle);
                endpoint.Toggle ^= 1;
                bank.State = BankState.Cpu;
                bank.Bytes = [];
                endpoint.HostBank = (endpoint.HostBank + 1) % endpoint.Banks.Count;
                if (bank == endpoint.Banks[endpoint.CpuBank])
                {
                    endpoint.Flags |= TXINI;
                }
            }
            else
            {
                endpoint.Flags |= NAKINI;
                result = new InAnswer(Handshake.Nak);
            }
        }

        Update();
        return result;
    }

    // An OUT to an endpoint: Ack, Nak, Stall, or None when it does not answer.
    private Handshake Out(int number, List<byte> bytes, int? toggle)
    {
        var endpoint = _endpoints[number];
        if (!Usable(endpoint) || (endpoint.Type != 0 && endpoint.IsIn))
        {
            return Handshake.None;
        }

        Handshake result;
        if (endpoint.Stall)
        {
            endpoint.Flags |= STALLEDI;
            result = Handshake.Stall;
        }
        else if (endpoint.Type == 0)
        {
            var control = endpoint.Control;
            if (control.State == BankState.In && bytes.Count == 0)
            {
                control.State = BankState.Free; // the status stage: what was written is dropped (DS 22.12.2)
                control.Bytes = [];
            }

            if (control.State == BankState.Free)
            {
                endpoint.Control = new Bank(bytes.Count == 0 ? BankState.Free : BankState.Out, [.. bytes]);
                endpoint.Flags |= RXOUTI;
                result = Handshake.Ack;
            }
            else
            {
                endpoint.Flags |= NAKOUTI;
                result = Handshake.Nak;
            }
        }
        else if (bytes.Count > endpoint.Size)
        {
            Error($"OUT of {bytes.Count} bytes to endpoint {number}, whose size is {endpoint.Size}");
            result = Handshake.Ack;
        }
        else
        {
            var bank = endpoint.Banks[endpoint.HostBank];
            if (bank.State == BankState.Host)
            {
                if (toggle != endpoint.Toggle)
                {
                    Error($"OUT to endpoint {number} with DATA{toggle}, the device expects DATA{endpoint.Toggle}: " +
                        "acknowledged and dropped (the data toggles disagree)");
                    result = Handshake.Ack;
                }
                else
                {
                    endpoint.Toggle ^= 1;
                    bank.State = BankState.Cpu;
                    bank.Bytes = [.. bytes];
                    bank.Read = 0;
                    endpoint.HostBank = (endpoint.HostBank + 1) % endpoint.Banks.Count;
                    if (bank == endpoint.Banks[endpoint.CpuBank])
                    {
                        endpoint.Flags |= RXOUTI;
                    }

                    result = Handshake.Ack;
                }
            }
            else
            {
                endpoint.Flags |= NAKOUTI;
                result = Handshake.Nak;
            }
        }

        Update();
        return result;
    }

    // ---- The host ----------------------------------------------------------------------------------------------------

    private void AttachChanged(bool attached)
    {
        var host = Host;
        if (!Options.Host)
        {
            return;
        }

        if (attached)
        {
            Print("USB attached, full speed");
            host.State = "attached";
            host.Generation++;
            var generation = host.Generation;
            _cpu.AddClockEvent(() =>
            {
                if (host.Generation == generation && Attached)
                {
                    BusReset();
                }
            }, Cycles(ATTACH_MS * 1000));
        }
        else if (host.State != "detached")
        {
            Print("USB detached");
            host.State = "detached";
            host.Generation++;
            host.Transfer = null;
            host.Queue.Clear();
            host.Open = false;
            _cpu.ClearClockEvent(_frame);
        }
    }

    // The bus reset: when it ends, EORSTI; the device's address 0, its endpoints but 0 disabled (DS 22.4).
    private void BusReset()
    {
        var host = Host;

        // ChipSharp's fix 2: endpoint 0's size, learnt again from the device descriptor after each bus reset (a new
        // device, or the same one again)
        host.Ep0 = null;

        host.State = "reset";
        Print("USB bus reset");
        var generation = host.Generation;
        _cpu.AddClockEvent(() =>
        {
            if (host.Generation != generation)
            {
                return;
            }

            _cpu.Data[UDADDR] = 0;
            foreach (var endpoint in _endpoints.Skip(1))
            {
                endpoint.Enabled = false;
                endpoint.Toggle = 0;
                endpoint.Reset();
            }

            host.State = "default";
            host.Address = 0;
            host.Toggles.Clear();
            host.PauseUntil = _cpu.Cycles + Cycles(RESET_RECOVERY_MS * 1000);
            SetGeneral(EORSTI);
            _cpu.ClearClockEvent(_frame);
            _cpu.AddClockEvent(_frame, Cycles(1000));
            Enumerate();
        }, Cycles(RESET_MS * 1000));
    }

    private void StartOfFrame()
    {
        if (Host.State == "detached")
        {
            return;
        }

        _frameNumber = (_frameNumber + 1) & 0x7ff;
        SetGeneral(SOFI);
        _cpu.AddClockEvent(_frame, Cycles(1000));
    }

    // The enumeration, as Windows does it, then the port opened.
    private void Enumerate()
    {
        var host = Host;
        void Queue(byte[] setup, byte[]? data, Action<List<byte>?> then) => host.Queue.Add(new Usb32u4Request(setup, data, then));
        void Get(int type, int index, int length, Action<List<byte>> then) =>
            Queue([0x80, 6, (byte)index, (byte)type, 0, 0, (byte)(length & 0xff), (byte)(length >> 8)], null, bytes => then(bytes!));
        Get(1, 0, 64, bytes =>
        {
            if (bytes.Count < 8 || bytes[1] != 1)
            {
                Error($"the device descriptor's first bytes are {Dump(bytes)}");
            }
        });
        Queue([0x00, 5, DEVICE_ADDRESS, 0, 0, 0, 0, 0], null, _ =>
        {
            host.Address = DEVICE_ADDRESS;
            host.PauseUntil = _cpu.Cycles + Cycles(ADDRESS_RECOVERY_MS * 1000);
            Print($"USB SET_ADDRESS {DEVICE_ADDRESS}");
        });
        Get(1, 0, 18, DeviceDescriptor);
        Get(2, 0, 9, bytes =>
        {
            var total = (ByteAt(bytes, 2) ?? 0) | ((ByteAt(bytes, 3) ?? 0) << 8);
            if (bytes.Count != 9 || bytes[1] != 2)
            {
                Error($"the configuration descriptor's first 9 bytes are {Dump(bytes)}");
                return;
            }

            host.Queue.Insert(0, new Usb32u4Request([0x80, 6, 0, 2, 0, 0, (byte)(total & 0xff), (byte)(total >> 8)], null,
                all => ConfigurationDescriptor(all!, total)));
        });
        Get(3, 0, 255, bytes =>
        {
            if (bytes.Count < 4 || bytes[1] != 3 || (bytes[2] | (bytes[3] << 8)) != 0x0409)
            {
                Error($"string descriptor 0 is {Dump(bytes)}: not US English (0409)");
            }
        });
        foreach (var (index, what) in new[] { (2, "product"), (1, "manufacturer") })
        {
            Get(3, index, 255, bytes =>
            {
                var text = Text(bytes);
                if (what == "product")
                {
                    host.Product = text;
                }
                else
                {
                    host.Manufacturer = text;
                }

                if (what == "manufacturer")
                {
                    Print($"USB strings: manufacturer \"{host.Manufacturer ?? "undefined"}\", " +
                        $"product \"{host.Product ?? "undefined"}\"");
                }
            });
        }

        Queue([0x00, 9, 1, 0, 0, 0, 0, 0], null, _ =>
        {
            host.State = "configured";
            host.Toggles.Clear();
            Print("USB SET_CONFIGURATION 1");
            if (Options.Open is null)
            {
                OpenPort(115200, true);
            }
        });

        // ChipSharp's own, not usb32u4.mjs's (chipsim's --boot): with OptionsOnce, the options' timed events are scheduled
        // at the first enumeration only, as a chip that resets enumerates again
        if (OptionsOnce && _optionsScheduled)
        {
            return;
        }

        _optionsScheduled = true;
        // end of ChipSharp's own

        if (Options.Open is { } open)
        {
            _cpu.AddClockEvent(() => OpenPort(115200, true), Math.Max(1, Cycles(open * 1000) - _cpu.Cycles));
        }

        foreach (var (baud, dtr, at) in Options.Ports ?? [])
        {
            _cpu.AddClockEvent(() =>
            {
                Print($"USB port: {baud} baud, DTR {(dtr ? "on" : "off")}");
                LineCoding(baud, dtr);
            }, Math.Max(1, Cycles(at * 1000) - _cpu.Cycles));
        }

        foreach (var (bytes, at, label) in Options.Sends ?? [])
        {
            _cpu.AddClockEvent(() =>
            {
                Print($"input: USB {label}");
                host.SendQueue.AddRange(bytes);
            }, Math.Max(1, Cycles(at * 1000) - _cpu.Cycles));
        }
    }

    // SET_LINE_CODING (115200 8N1 or the speed given) and SET_CONTROL_LINE_STATE (DTR and RTS on or off).
    private void LineCoding(long baud, bool dtr)
    {
        var host = Host;
        var index = (byte)(host.Acm ?? 0);
        var speed = unchecked((uint)baud); // JavaScript's & and >>> take the number's low 32 bits
        host.Queue.Add(new Usb32u4Request([0x21, 0x20, 0, 0, index, 0, 7, 0],
            [(byte)speed, (byte)(speed >> 8), (byte)(speed >> 16), (byte)(speed >> 24), 0, 0, 8], _ => { }));
        host.Queue.Add(new Usb32u4Request([0x21, 0x22, (byte)(dtr ? 0x03 : 0x00), 0, index, 0, 0, 0], null, _ =>
        {
            host.Open = dtr;
        }));
    }

    private void OpenPort(long baud, bool dtr)
    {
        if (Host.State != "configured" || Host.DataIn is null)
        {
            Error("the port cannot be opened: the device is not configured as a CDC ACM function");
            return;
        }

        Print($"USB port opened: {baud} baud, DTR {(dtr ? "on" : "off")}");
        LineCoding(baud, dtr);
    }

    private void DeviceDescriptor(List<byte> bytes)
    {
        if (bytes.Count != 18 || bytes[0] != 18 || bytes[1] != 1)
        {
            Error($"the device descriptor is {Dump(bytes)}");
            return;
        }

        var vendor = bytes[8] | (bytes[9] << 8);
        var product = bytes[10] | (bytes[11] << 8);
        Host.Device = (vendor, product);
        Print($"USB device {JsText.Hex(vendor, 4)}:{JsText.Hex(product, 4)}, USB {bytes[3]}.{JsText.Hex(bytes[2])}, class " +
            $"{JsText.Hex(bytes[4])}/{JsText.Hex(bytes[5])}/{JsText.Hex(bytes[6])}, endpoint 0 of {bytes[7]} bytes");

        // ChipSharp's fix 2: endpoint 0 may have 8, 16, 32 or 64 bytes (USB 2.0 9.6.1), and the host takes the device's
        // (usb32u4.mjs reported any size but 64); what must hold is that it is the size the program gave endpoint 0
        if (bytes[7] != _endpoints[0].Size)
        {
            Error($"bMaxPacketSize0 is {bytes[7]}; the program gave endpoint 0 {_endpoints[0].Size} bytes (UECFG1X)");
        }
    }

    // The CDC ACM function from the configuration descriptor: the interface association, the communications interface
    // (class 02, subclass 02) with its interrupt IN endpoint, the data interface (class 0A) with a bulk IN and OUT one.
    private void ConfigurationDescriptor(List<byte> bytes, int total)
    {
        if (bytes.Count != total)
        {
            Error($"the configuration descriptor has {bytes.Count} bytes, its wTotalLength says {total}");
        }

        var host = Host;
        int? interfaceClass = null;
        var found = new Found();
        for (var at = 0; at < bytes.Count;)
        {
            var length = bytes[at];
            var type = ByteAt(bytes, at + 1);
            if (length < 2 || at + length > bytes.Count)
            {
                Error($"a descriptor of {length} bytes at {at} of the configuration");
                break;
            }

            if (type == 11 && ByteAt(bytes, at + 4) == 2 && ByteAt(bytes, at + 5) == 2)
            {
                found.Association = true;
            }
            else if (type == 4)
            {
                interfaceClass = ByteAt(bytes, at + 5);
                if (interfaceClass == 2 && ByteAt(bytes, at + 6) == 2)
                {
                    found.Acm = ByteAt(bytes, at + 2);
                }
                else if (interfaceClass == 0x0a)
                {
                    found.Data = ByteAt(bytes, at + 2);
                }
            }
            else if (type == 0x24)
            {
                found.Functional++;
            }
            else if (type == 5)
            {
                var address = ByteAt(bytes, at + 2) ?? 0;
                var kind = (ByteAt(bytes, at + 3) ?? 0) & 3;
                var size = (ByteAt(bytes, at + 4) ?? 0) | ((ByteAt(bytes, at + 5) ?? 0) << 8);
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

        host.Acm = found.Acm;
        host.DataIn = found.In.Value.Address & 0x0f;
        host.DataOut = found.Out.Value.Address & 0x0f;
        host.OutSize = found.Out.Value.Size;
        var interfaces = ByteAt(bytes, 4)?.ToString() ?? "undefined";
        var milliamps = ByteAt(bytes, 8) is { } power ? (power * 2).ToString() : "NaN";
        Print($"USB configuration: {interfaces} interfaces, CDC ACM (interface {found.Acm}, data {found.Data}" +
            $"{(found.Association ? ", with an interface association" : "")}), " +
            $"notification IN 0x{JsText.Hex(found.Notification?.Address ?? 0)}, " +
            $"bulk IN 0x{JsText.Hex(found.In.Value.Address)} and OUT 0x{JsText.Hex(found.Out.Value.Address)} " +
            $"of {found.In.Value.Size} bytes, {milliamps} mA");
    }

    private string Text(List<byte> bytes)
    {
        if (bytes.Count < 2 || bytes[1] != 3 || bytes[0] != bytes.Count)
        {
            Error($"a string descriptor is {Dump(bytes)}");
            return "";
        }

        // Node's utf16le: the code units, a last odd byte dropped
        return Encoding.Unicode.GetString([.. bytes.Skip(2).Take((bytes.Count - 2) & ~1)]);
    }

    private static string Dump(IEnumerable<byte> bytes) => JsText.Bytes(bytes);

    // A byte of a descriptor, or null past its end (JavaScript's undefined: no match in a comparison, 0 in arithmetic).
    private static int? ByteAt(List<byte> bytes, int index) => index < bytes.Count ? bytes[index] : null;

    // One transaction a bus step: the control transfer under way, else the console's IN and OUT endpoints.
    private void BusStep()
    {
        _cpu.AddClockEvent(_step, Cycles(BUS_STEP_US));
        var host = Host;
        if (host.State is not ("default" or "configured") || (host.PauseUntil is { } pauseUntil && _cpu.Cycles < pauseUntil))
        {
            return;
        }

        if (host.Transfer is null && host.Queue.Count > 0)
        {
            var next = host.Queue[0];
            host.Queue.RemoveAt(0);
            host.Transfer = new Usb32u4Transfer(next, _cpu.Cycles);
        }

        if (host.Transfer is not null)
        {
            ControlStep(host.Transfer);
            return;
        }

        // while the port is open, a read of the console's IN endpoint is always pending, as a PC's serial driver keeps one
        // (usbser.sys): the host tries it each bus step, NAKed until the device has a bank ready; text to send takes turns
        if (host.State == "configured" && host.Open && host.DataIn is not null)
        {
            host.Turn = !host.Turn;
            if (host.Turn && host.SendQueue.Count > 0)
            {
                SendConsole();
            }
            else
            {
                ReadConsole();
            }
        }
    }

    // A step of a control transfer: the SETUP, the data stage's packets, the status stage (USB 2.0 8.5.3).
    private void ControlStep(Usb32u4Transfer transfer)
    {
        var host = Host;
        var setup = transfer.Setup;
        var name = REQUESTS.TryGetValue(setup[1], out var known) ? known : $"request 0x{JsText.Hex(setup[1])}";
        if (_cpu.Cycles - transfer.Started > Cycles(TRANSFER_LIMIT_MS * 1000))
        {
            Error($"{name}: the device did not finish it within {TRANSFER_LIMIT_MS} ms (stage {transfer.Stage}" +
                $"{(transfer.Unanswered ? ", endpoint 0 not enabled or not configured" : "")})");
            host.Transfer = null;
            return;
        }

        if (!Answers(host.Address))
        {
            Error($"{name}: the device does not answer at address {host.Address} (UDADDR 0x{JsText.Hex(_cpu.Data[UDADDR])})");
            host.Transfer = null;
            return;
        }

        var length = setup[6] | (setup[7] << 8);
        var toHost = (setup[0] & 0x80) != 0;
        void Done(List<byte>? data)
        {
            host.Transfer = null;
            transfer.Then(data);
        }

        void Stalled()
        {
            Error($"{name} ({Dump(setup)}) was stalled");
            host.Transfer = null;

            // ChipSharp's fix 3: a stalled SET_CONTROL_LINE_STATE still opens (or closes) the port as its DTR says, as a
            // PC's driver does (Linux's cdc-acm ignores the error); LUFA's Caterina stalls it, answering the line coding
            // requests only
            if (setup[0] == 0x21 && setup[1] == 0x22)
            {
                host.Open = (setup[2] & 1) != 0;
            }
        }

        if (transfer.Stage == "setup")
        {
            if (Setup(setup) == Handshake.None)
            {
                transfer.Unanswered = true; // no handshake: the host tries again, until the transfer's time is up
                return;
            }

            transfer.Stage = length == 0 ? "status" : "data";
            return;
        }

        if (transfer.Stage == "data" && toHost)
        {
            var answer = In(0);
            if (answer.Kind == Handshake.Stall)
            {
                Stalled();
            }
            else if (answer.Kind == Handshake.Data)
            {
                var data = answer.Data!;
                transfer.Received.AddRange(data);

                // ChipSharp's fix 2: endpoint 0's size, from the device descriptor's first 8 bytes (bMaxPacketSize0, USB
                // 2.0 9.6.1), for the short-packet test, the size check and the OUT chunks; 64 until it is known
                if (host.Ep0 is null && setup[0] == 0x80 && setup[1] == 6 && setup[3] == 1 && transfer.Received.Count >= 8
                    && transfer.Received[1] == 1 && transfer.Received[7] is 8 or 16 or 32 or 64)
                {
                    host.Ep0 = transfer.Received[7];
                }

                var ep0 = host.Ep0 ?? 64;
                if (data.Count > ep0)
                {
                    Error($"{name}: an IN packet of {data.Count} bytes on endpoint 0");
                }

                if (data.Count < ep0 || transfer.Received.Count >= length)
                {
                    if (transfer.Received.Count > length)
                    {
                        Error($"{name}: {transfer.Received.Count} bytes sent, {length} asked for");
                    }

                    transfer.Stage = "status";
                }
            }

            return;
        }

        if (transfer.Stage == "data")
        {
            var sendData = transfer.Data!;
            var chunk = sendData.Skip(transfer.Sent).Take(host.Ep0 ?? 64).ToList(); // ChipSharp's fix 2: endpoint 0's size
            var answer = Out(0, chunk, null);
            if (answer == Handshake.Stall)
            {
                Stalled();
            }
            else if (answer == Handshake.Ack)
            {
                transfer.Sent += chunk.Count;
                if (transfer.Sent >= sendData.Length)
                {
                    transfer.Stage = "status";
                }
            }

            return;
        }

        // the status stage: an empty OUT after a read, an empty IN after a write or no data
        if (toHost)
        {
            var answer = Out(0, [], null);
            if (answer == Handshake.Stall)
            {
                Stalled();
            }
            else if (answer == Handshake.Ack)
            {
                Done(transfer.Received);
            }
        }
        else
        {
            var answer = In(0);
            if (answer.Kind == Handshake.Stall)
            {
                Stalled();
            }
            else if (answer.Kind == Handshake.Data)
            {
                if (answer.Data!.Count != 0)
                {
                    Error($"{name}: the status stage's IN had {answer.Data.Count} bytes, not 0");
                }

                Done(null);
            }
        }
    }

    // The console's IN endpoint: a packet, when the device has one ready.
    private void ReadConsole()
    {
        var host = Host;
        var dataIn = host.DataIn!.Value;
        var answer = In(dataIn);
        if (answer.Kind is Handshake.Nak or Handshake.None)
        {
            return;
        }

        if (answer.Kind == Handshake.Stall)
        {
            if (!host.StalledIn)
            {
                Error($"the bulk IN endpoint {dataIn} is stalled");
            }

            host.StalledIn = true;
            return;
        }

        var expected = host.Toggles.GetValueOrDefault(dataIn);
        if (answer.Toggle != expected)
        {
            Error($"an IN from endpoint {dataIn} with DATA{answer.Toggle}, the host expects DATA{expected}: dropped");
            return;
        }

        host.Toggles[dataIn] = expected ^ 1;
        foreach (var value in answer.Data!)
        {
            ConsoleBytes.Add(value);
            if (value == 0x0a)
            {
                var line = Encoding.Latin1.GetString([.. _consoleLine]);
                Print($"USB: {(line.EndsWith('\r') ? line[..^1] : line)}");
                _consoleLine.Clear();
            }
            else
            {
                _consoleLine.Add(value);
            }
        }
    }

    // The text to send, a packet of up to the OUT endpoint's size a step, sent again when the device NAKs it.
    private void SendConsole()
    {
        var host = Host;
        var dataOut = host.DataOut!.Value;
        var packet = host.SendQueue.Take(host.OutSize).ToList();
        var toggle = host.Toggles.GetValueOrDefault(dataOut);
        var answer = Out(dataOut, packet, toggle);
        if (answer == Handshake.Ack)
        {
            host.Toggles[dataOut] = toggle ^ 1;
            host.SendQueue.RemoveRange(0, packet.Count);
        }
        else if (answer == Handshake.Stall)
        {
            Error($"the bulk OUT endpoint {dataOut} is stalled");
            host.SendQueue.Clear();
        }
    }

    /// <summary>What the console has not ended with a line ending.</summary>
    public void Finish()
    {
        if (_consoleLine.Count > 0)
        {
            Print($"USB: {Encoding.Latin1.GetString([.. _consoleLine])} (no line ending)");
            _consoleLine.Clear();
        }
    }

    // A transaction's handshake (usb32u4.mjs's 'ACK', 'NAK', 'STALL'; None for its null, no answer), or Data for an IN's
    // packet.
    private enum Handshake
    {
        None,
        Ack,
        Nak,
        Stall,
        Data,
    }

    // A bank's state: the control endpoint's one bank is Free, Setup (a SETUP to read), Out (an OUT to read) or In (an IN
    // to send); a bulk or interrupt endpoint's IN bank is Cpu (being filled) or Host (sent, waiting for the host), its OUT
    // bank Host (empty, the host's) or Cpu (full, to read).
    private enum BankState
    {
        Free,
        Setup,
        Out,
        In,
        Cpu,
        Host,
    }

    // An IN's answer: its handshake, and with Data the packet and its data toggle (null on the control endpoint).
    private readonly record struct InAnswer(Handshake Kind, List<byte>? Data = null, int? Toggle = null);

    // A bank: its state, its bytes and how many of them were read.
    private sealed class Bank(BankState state, List<byte>? bytes = null)
    {
        public BankState State { get; set; } = state;

        public List<byte> Bytes { get; set; } = bytes ?? [];

        public int Read { get; set; }
    }

    // What the configuration descriptor holds of a CDC ACM function.
    private sealed class Found
    {
        public bool Association { get; set; }

        public int? Acm { get; set; }

        public int? Data { get; set; }

        public (int Address, int Size)? Notification { get; set; }

        public (int Address, int Size)? In { get; set; }

        public (int Address, int Size)? Out { get; set; }

        public int Functional { get; set; }

        // as JSON.stringify writes it
        public string Json()
        {
            static string Number(int? value) => value?.ToString() ?? "null";
            static string EndpointJson((int Address, int Size)? value) =>
                value is { } endpoint ? $"{{\"address\":{endpoint.Address},\"size\":{endpoint.Size}}}" : "null";
            return $"{{\"association\":{(Association ? "true" : "false")},\"acm\":{Number(Acm)},\"data\":{Number(Data)}," +
                $"\"notification\":{EndpointJson(Notification)},\"in\":{EndpointJson(In)},\"out\":{EndpointJson(Out)}," +
                $"\"functional\":{Functional}}}";
        }
    }

    // One endpoint of the device: its configuration, its banks, its flags.
    private sealed class Endpoint
    {
        public Endpoint(int number)
        {
            Number = number;
            Reset();
        }

        public int Number { get; }

        public int Cfg0 { get; set; }

        public int Cfg1 { get; set; }

        public bool Enabled { get; set; }

        public bool Allocated { get; set; }

        public bool Cfgok { get; set; }

        public int Ienx { get; set; }

        public bool Stall { get; set; }

        // the control endpoint's one bank
        public Bank Control { get; set; } = new(BankState.Free);

        // a bulk or interrupt endpoint's banks
        public List<Bank> Banks { get; set; } = [];

        public int CpuBank { get; set; }

        public int HostBank { get; set; }

        public int Flags { get; set; } // TXINI, RXOUTI, RXSTPI, NAKINI, NAKOUTI, STALLEDI as the hardware set them

        public Bank? LastWritten { get; set; } // the IN bank written last, for KILLBK

        public int Toggle { get; set; }

        public int Type => Cfg0 >> 6; // 0 control, 1 isochronous, 2 bulk, 3 interrupt

        public bool IsIn => Type != 0 && (Cfg0 & 1) != 0;

        public int Size => 8 << ((Cfg1 >> 4) & 7);

        public int BankCount => ((Cfg1 >> 2) & 3) + 1;

        // the CPU's bank, or null when there is none (usb32u4.mjs's undefined)
        public Bank? CpuBankOrNull => CpuBank < Banks.Count ? Banks[CpuBank] : null;

        // Empties the banks and resets the flags (an endpoint reset, DS 22.3): the data toggle stays.
        public void Reset()
        {
            Control = new Bank(BankState.Free);
            Banks = [];
            CpuBank = 0;
            HostBank = 0;
            Flags = 0;
            LastWritten = null;
        }

        // The banks as the configuration has them, each empty, the first the CPU's.
        public void MakeBanks()
        {
            Banks = [.. Enumerable.Range(0, BankCount).Select(_ => new Bank(IsIn ? BankState.Cpu : BankState.Host))];
            CpuBank = 0;
            HostBank = 0;
            Flags = IsIn ? TXINI : 0;
        }
    }
}
