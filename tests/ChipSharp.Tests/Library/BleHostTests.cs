// THE PC STAND-IN'S PHONE SCRIPT AND TRACE (Bluetooth LE step 2; docs/hardware/ble.md, "Step 2: the phone's script
// and the trace"). The tests below hold the stand-in to this; it is written before the stand-in exists.
//
// Two environment variables, read when the program first calls a member of Ble or BleSerial:
//   CHIPSHARP_BLE_SCRIPT  the path of a text file, the phone's script. Not set: no phone. Ble.Start advertises to nobody
//                         and Ble.IsConnected stays false, as Wifi on the PC joins nothing.
//   CHIPSHARP_BLE_TRACE   the path of a text file that the stand-in writes (made anew, or emptied first): one line for
//                         each thing the radio or the phone does. Not set: no trace, and no file anywhere.
//
// THE CLOCK. The stand-in has a clock of its own, in milliseconds, at 0 when the program starts. Each call of a member
// that asks without waiting (Ble.IsConnected, Ble.Read, Ble.IsSubscribed; BleSerial.Read, ReadByte, Available and
// Connected: a "poll") first moves it 1 ms on, then lets the phone take every step whose time has come, then answers.
// So the 100th poll is at 100 ms, and it already sees a step scripted for 100. Nothing else moves the clock: not the
// PC's own clock, not the other members (Advertise, Characteristic, Start, Stop, Write; BleSerial.Open, Write,
// WriteByte, Flush), whose trace lines carry the time of the poll before them. The same program with the same script
// gives the same trace, however busy the PC is.
//
// THE SCRIPT. One step a line, "<ms> <step> [arguments]", the words split by spaces. Lines end in LF or CR LF; an
// empty line, or one that starts with #, is skipped. The times are whole milliseconds of that clock, from 1, each at
// least the one before. A UUID is written as Ble.Characteristic takes it (4 hex digits, or 32 in the form 8-4-4-4-12;
// any case), a byte as two hex digits (any case). The steps go in order: each at its time or after it. A step that has
// to wait (connect) holds back the steps after it.
//   <ms> connect                 the phone connects once the chip advertises connectable (after Ble.Start or
//                                BleSerial.Open, and again after each disconnect; not while a phone is connected, and
//                                never to a beacon of Ble.Advertise): until then the step waits
//   <ms> disconnect              the phone goes; the chip advertises again on its own; its subscriptions end
//   <ms> subscribe <uuid>        the phone turns the characteristic's notifications on: Ble.IsSubscribed is true, and
//                                for BleSerial's TX, BleSerial.Connected
//   <ms> unsubscribe <uuid>      it turns them off
//   <ms> write <uuid> [bytes]    the phone writes the bytes (none is a write of no bytes): from then on the value the
//                                phone reads, and one more for Ble.Read (a write of no bytes is not queued); to
//                                BleSerial's RX, bytes for BleSerial.Read
//   <ms> read <uuid>             the phone reads the characteristic's value
//   <ms> end                     the program ends there with exit code 0, as when its Main returns (a script runs
//                                programs that loop forever, as the examples do, to an end)
// A step the phone cannot take is refused, and the trace says why, at the end of its line: "refused (not connected)"
// for a step other than connect and end with no phone connected; "refused (not in the table)" for a UUID that no
// characteristic of the table has; "refused (not readable)", "refused (not writable)" and "refused (no notifications)"
// for read, write and subscribe or unsubscribe without BleAccess.Read, Write or Notify; "refused (too long, max <m>)"
// for a write of more bytes than the characteristic's maxLength. A line that is not a step stops the program when the
// script is read: "Unhandled exception. System.FormatException: Line <n> of the Bluetooth LE phone's script ..." with
// the line as it is, and exit code 1.
//
// THE TRACE. One line for each event, "<ms> <event>", in the order they happen, each written as it happens (a program
// that stops leaves the trace of what it did), UTF-8, each line ending in LF. A UUID is written in upper case, 4 hex
// digits or 8-4-4-4-12 as Bluetooth has it ("180F", "6E400001-B5A3-F393-E0A9-E50E24DCCA9E"), a byte as two hex digits
// in upper case, a space between two.
//   What the chip does:
//   <ms> service <uuid>                              each time the radio starts with the GATT table (Ble.Start and
//   <ms> characteristic <n> <uuid> <access> max <m>  BleSerial.Open, and Ble.Start again after Ble.Stop): each service
//                                                    in the order the program first named it, its characteristics under
//                                                    it in the order they were added; n the number Ble.Characteristic
//                                                    returned; access read, write and notify, those it has, in that
//                                                    order, joined by commas; m its maxLength. BleSerial's service comes
//                                                    last: "characteristic rx <uuid> write max 20" and
//                                                    "characteristic tx <uuid> notify max 20"
//   <ms> advertise beacon "<name>" <bytes>           Ble.Advertise, each call
//   <ms> advertise connectable "<name>" <bytes>      Ble.Start and BleSerial.Open (after the table), and again after each
//                                                    disconnect. The bytes are the advertising data as the radio sends
//                                                    them: the flags (02 01 06), the complete local name (its length + 1,
//                                                    09, the name's UTF-8), and for a beacon with manufacturer data that
//                                                    (its length + 1, FF, the data); 31 bytes at most
//   <ms> value <uuid> [bytes]                        Ble.Write: the value the phone reads from now on
//   <ms> notify <uuid> <bytes>                       a notification the phone gets: Ble.Write's while the phone is
//                                                    subscribed (after its value line); BleSerial.Write's and
//                                                    WriteByte's on TX while the phone is subscribed to it, 20 bytes at
//                                                    most each (otherwise they are dropped, with no line)
//   <ms> stop                                        Ble.Stop with the radio on (it drops the phone, and advertising
//                                                    stops until Ble.Start)
//   <ms> end                                         the script's end: the program ends
//   What the phone does, its script's steps as they happen:
//   <ms> phone connect, phone disconnect, phone subscribe <uuid>, phone unsubscribe <uuid>,
//   <ms> phone write <uuid> [bytes], phone read <uuid> [bytes] (the value it got),
//        each with " refused (<why>)" at the end when it was refused
//
// SIZES ON THE PC: the table holds 8 characteristics of the program's own (BleSerial's RX and TX are besides them); 4
// writes of the phone wait for Ble.Read in each characteristic (a fifth drops the oldest); 256 bytes wait for
// BleSerial.Read (those that come while it is full are lost).

using System.Diagnostics;
using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Library;

/// <summary>
/// Bluetooth LE on the PC (ChipSharp.Hardware.Ble and BleSerial, the target "host" with <c>"ble": true</c>): the
/// stand-in of step 2, the Windows runtime's Bluetooth file over the shared core that the nRF52840 and the ESP32s will
/// use too, with a phone that a script plays and a trace of what the radio and the phone did (the formats: the comment
/// at the top of this file). Programs are built for <c>host</c> and <c>host-c</c>, run with a script and compared, as
/// <see cref="WifiHostTests"/> are: a beacon's advertising data; the GATT table, and the phone held to each
/// characteristic's access and maxLength; Write, Read, notifications and subscriptions; the phone's writes queued;
/// advertising again after a disconnect, and Stop; BleSerial (the Nordic UART Service) echoing, splitting its writes and
/// keeping 256 bytes; no script; the runtime's messages for what check cannot see; nothing of it in a program that does
/// not use it; no heap needed.
/// <para>
/// Written before the stand-in existed (and skipped until it did); the stand-in is
/// src/ChipSharp.Runtime.Windows/chipsharp_ble_windows.c, over the core of src/ChipSharp.Runtime.Shared/chipsharp_ble.c.
/// </para>
/// </summary>
public sealed class BleHostTests : IDisposable
{
    /// <summary>The environment variable that names the phone's script.</summary>
    private const string ScriptVariable = "CHIPSHARP_BLE_SCRIPT";

    /// <summary>The environment variable that names the trace file.</summary>
    private const string TraceVariable = "CHIPSHARP_BLE_TRACE";

    /// <summary>The Nordic UART Service and its two characteristics: the phone writes RX, the chip notifies TX.</summary>
    private const string Nus = "6E400001-B5A3-F393-E0A9-E50E24DCCA9E";

    private const string Rx = "6E400002-B5A3-F393-E0A9-E50E24DCCA9E";

    private const string Tx = "6E400003-B5A3-F393-E0A9-E50E24DCCA9E";

    /// <summary>The LED example's service and characteristics (docs/hardware/ble.md).</summary>
    private const string Leds = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";

    private const string Led = "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001";

    private const string Button = "6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001";

    private const string Box = "6E7C0004-2B5E-4C1A-9C33-5E1D0B7A0001";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_beacon_advertises_its_name_and_manufacturer_data_in_one_packet_and_takes_no_phone(string target)
    {
        const string Cafe = "Caf\u00E9";
        var run = await BuildAndRunAsync($$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Ble.Advertise("ChipSharp");
                    Span<byte> company = stackalloc byte[] { 0xFF, 0xFF, 0x2A };
                    Ble.Advertise("ChipSharp", company);              // again: the new name and data instead
                    Ble.Advertise(new string('x', 26));               // the longest name: 31 bytes in all
                    Span<byte> reading = stackalloc byte[] { 0xFF, 0xFF, 0x01, 0x02 };
                    Ble.Advertise("12345678901234567890", reading);   // 20 + 4, the most together: 31 bytes
                    Ble.Advertise("{{Cafe}}");                        // 5 bytes of UTF-8
                    var connected = false;
                    for (var i = 0; i < 300; i++)
                    {
                        connected |= Ble.IsConnected;                 // the phone tries at 100: a beacon takes none
                    }

                    Console.WriteLine(connected);
                }
            }
            """, "Beacon", Targets.Load(target), Script("100 connect"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False\r\n", run.Text);
        Assert.Equal(Trace(
            "0 advertise beacon \"ChipSharp\" 02 01 06 0A 09 43 68 69 70 53 68 61 72 70",
            "0 advertise beacon \"ChipSharp\" 02 01 06 0A 09 43 68 69 70 53 68 61 72 70 04 FF FF FF 2A",
            $"0 advertise beacon \"{new string('x', 26)}\" {Ad(new string('x', 26))}",
            $"0 advertise beacon \"12345678901234567890\" {Ad("12345678901234567890", 0xFF, 0xFF, 0x01, 0x02)}",
            $"0 advertise beacon \"{Cafe}\" 02 01 06 06 09 43 61 66 C3 A9"), run.Trace);
        Assert.Equal(31, Ad(new string('x', 26)).Split(' ').Length);
        Assert.Equal(31, Ad("12345678901234567890", 0xFF, 0xFF, 0x01, 0x02).Split(' ').Length);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Start_traces_the_table_service_by_service_and_the_phone_is_held_to_each_characteristics_access_and_maxLength(
        string target)
    {
        // the characteristics of two services, added in turns: the table has them by service, each with its number;
        // "180f" and "180F" are the one service (a UUID is its bytes)
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                const string Leds = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";

                static void Main()
                {
                    var level = Ble.Characteristic("180F", "2A19", BleAccess.Read | BleAccess.Notify, 1);
                    var led = Ble.Characteristic(Leds, "6e7c0002-2b5e-4c1a-9c33-5e1d0b7a0001", BleAccess.Write, maxLength: 1);
                    var state = Ble.Characteristic("180f", "2a1a", BleAccess.Read | BleAccess.Write, 20);
                    var all = Ble.Characteristic(Leds, "6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001",
                        BleAccess.Read | BleAccess.Write | BleAccess.Notify);
                    Console.WriteLine(level);
                    Console.WriteLine(led);
                    Console.WriteLine(state);
                    Console.WriteLine(all);
                    Ble.Start("ChipSharp table");
                    Ble.Start("ChipSharp table");                     // again: nothing
                    Span<byte> value = stackalloc byte[20];
                    while (true)                                      // until the script's end, at 220
                    {
                        if (Ble.Read(led, value) > 0)
                        {
                            Console.Write("led ");
                            Console.WriteLine(value[0]);
                        }
                    }
                }
            }
            """, "Table", Targets.Load(target), Script(
            "100 connect",
            "110 read 2A19",
            "120 write 2A19 01",
            $"130 subscribe {Led}",
            $"140 read {Led}",
            $"150 write {Led} 01 02",
            $"160 write {Led} 01",
            "170 read 2A1B",
            "180 subscribe 2A19",
            "190 write 2A1A 4F 4B",
            "200 read 2a1a",
            $"210 subscribe {Button}",
            "220 end"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("0\r\n1\r\n2\r\n3\r\nled 1\r\n", run.Text);
        Assert.Equal(Trace(
            "0 service 180F",
            "0 characteristic 0 2A19 read,notify max 1",
            "0 characteristic 2 2A1A read,write max 20",
            $"0 service {Leds}",
            $"0 characteristic 1 {Led} write max 1",
            $"0 characteristic 3 {Button} read,write,notify max 20",
            $"0 advertise connectable \"ChipSharp table\" {Ad("ChipSharp table")}",
            "100 phone connect",
            "110 phone read 2A19",                                         // nothing written yet: no bytes
            "120 phone write 2A19 01 refused (not writable)",
            $"130 phone subscribe {Led} refused (no notifications)",
            $"140 phone read {Led} refused (not readable)",
            $"150 phone write {Led} 01 02 refused (too long, max 1)",
            $"160 phone write {Led} 01",
            "170 phone read 2A1B refused (not in the table)",
            "180 phone subscribe 2A19",
            "190 phone write 2A1A 4F 4B",
            "200 phone read 2A1A 4F 4B",                                   // what the phone wrote is the value
            $"210 phone subscribe {Button}",
            "220 end"), run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Write_sets_what_the_phone_reads_and_notifies_only_while_it_is_subscribed(string target)
    {
        // each comment says at what time of the stand-in's clock the line runs: each poll is 1 ms
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                const string Service = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";

                static void Main()
                {
                    var led = Ble.Characteristic(Service, "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, maxLength: 1);
                    var button = Ble.Characteristic(Service, "6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001",
                        BleAccess.Read | BleAccess.Notify, 1);
                    Span<byte> value = stackalloc byte[1];
                    value[0] = 7;
                    Ble.Write(button, value);                    // 0, before Start: the first value a phone reads
                    Ble.Start("ChipSharp LED");
                    while (!Ble.IsConnected)                     // 1 to 100: the phone connects at 100
                    {
                    }

                    Console.Write("connected, subscribed ");
                    Console.WriteLine(Ble.IsSubscribed(button)); // 101
                    value[0] = 1;
                    Ble.Write(button, value);                    // 101: the value only
                    while (!Ble.IsSubscribed(button))            // 102 to 200: the phone reads at 150, subscribes at 200
                    {
                    }

                    Console.Write("subscribed, led ");
                    Console.WriteLine(Ble.IsSubscribed(led));    // 201: no Notify, never subscribed
                    value[0] = 2;
                    Ble.Write(button, value);                    // 201: the value and a notification
                    value[0] = 3;
                    Ble.Write(button, value);                    // 201: and another
                    while (Ble.IsSubscribed(button))             // 202 to 300: unsubscribes at 300
                    {
                    }

                    value[0] = 4;
                    Ble.Write(button, value);                    // 300: the value only
                    while (!Ble.IsSubscribed(button))            // 301 to 400: subscribes again at 400
                    {
                    }

                    while (Ble.IsConnected)                      // 401 to 500: goes at 500, still subscribed
                    {
                    }

                    Console.Write("gone, subscribed ");
                    Console.WriteLine(Ble.IsSubscribed(button)); // 501: no phone
                    while (!Ble.IsConnected)                     // 502 to 600: connects again at 600
                    {
                    }

                    Console.Write("again, subscribed ");
                    Console.WriteLine(Ble.IsSubscribed(button)); // 601: a new connection starts with notifications off
                    value[0] = 5;
                    Ble.Write(button, value);                    // 601: the value only
                    while (true)                                 // 602 on: the phone reads at 650, the script ends at 700
                    {
                        if (Ble.IsSubscribed(button))
                        {
                            Console.WriteLine("subscribed?");
                        }
                    }
                }
            }
            """, "Notify", Targets.Load(target), Script(
            "100 connect",
            $"150 read {Button}",
            $"200 subscribe {Button}",
            $"300 unsubscribe {Button}",
            $"400 subscribe {Button}",
            "500 disconnect",
            "600 connect",
            $"650 read {Button}",
            "700 end"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("connected, subscribed False\r\nsubscribed, led False\r\ngone, subscribed False\r\n" +
            "again, subscribed False\r\n", run.Text);
        var advertise = $"advertise connectable \"ChipSharp LED\" {Ad("ChipSharp LED")}";
        Assert.Equal(Trace(
            $"0 value {Button} 07",
            $"0 service {Leds}",
            $"0 characteristic 0 {Led} write max 1",
            $"0 characteristic 1 {Button} read,notify max 1",
            $"0 {advertise}",
            "100 phone connect",
            $"101 value {Button} 01",
            $"150 phone read {Button} 01",
            $"200 phone subscribe {Button}",
            $"201 value {Button} 02",
            $"201 notify {Button} 02",
            $"201 value {Button} 03",
            $"201 notify {Button} 03",
            $"300 phone unsubscribe {Button}",
            $"300 value {Button} 04",
            $"400 phone subscribe {Button}",
            "500 phone disconnect",
            $"500 {advertise}",
            "600 phone connect",
            $"601 value {Button} 05",
            $"650 phone read {Button} 05",
            "700 end"), run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task The_phones_writes_wait_four_deep_for_Read_the_oldest_dropped_and_each_becomes_the_value_it_reads(
        string target)
    {
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    var box = Ble.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "6E7C0004-2B5E-4C1A-9C33-5E1D0B7A0001",
                        BleAccess.Read | BleAccess.Write, maxLength: 4);
                    Ble.Start("ChipSharp box");
                    Span<byte> value = stackalloc byte[4];
                    while (!Ble.IsConnected)                     // 1 to 100
                    {
                    }

                    var got = 0;
                    while (got < 4)                              // 101 on: at 200 the phone writes six times at once
                    {
                        var count = Ble.Read(box, value);        // 200, 201, 202 and 203 get one each
                        if (count > 0)
                        {
                            Console.Write(count);
                            Console.Write(":");
                            for (var i = 0; i < count; i++)
                            {
                                Console.Write(" ");
                                Console.Write(value[i]);
                            }

                            Console.WriteLine();
                            got++;
                        }
                    }

                    Console.WriteLine(Ble.Read(box, value));     // 204: none waits
                    while (true)                                 // 205 on: the phone reads at 250 and 270, ends at 300
                    {
                        if (Ble.Read(box, value) > 0)
                        {
                            Console.WriteLine("more");
                        }
                    }
                }
            }
            """, "Queue", Targets.Load(target), Script(
            "100 connect",
            $"200 write {Box} 01",
            $"200 write {Box} 02 02",
            $"200 write {Box} 03 03 03",
            $"200 write {Box}",
            $"200 write {Box} 04 04 04 04",
            $"200 write {Box} 05",
            $"250 read {Box}",
            $"260 write {Box} 06 06 06 06 06",
            $"270 read {Box}",
            "300 end"));

        // five writes with bytes, four wait: the first went; the write of no bytes is not queued
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("2: 2 2\r\n3: 3 3 3\r\n4: 4 4 4 4\r\n1: 5\r\n0\r\n", run.Text);
        Assert.Equal(Trace(
            $"0 service {Leds}",
            $"0 characteristic 0 {Box} read,write max 4",
            $"0 advertise connectable \"ChipSharp box\" {Ad("ChipSharp box")}",
            "100 phone connect",
            $"200 phone write {Box} 01",
            $"200 phone write {Box} 02 02",
            $"200 phone write {Box} 03 03 03",
            $"200 phone write {Box}",
            $"200 phone write {Box} 04 04 04 04",
            $"200 phone write {Box} 05",
            $"250 phone read {Box} 05",
            $"260 phone write {Box} 06 06 06 06 06 refused (too long, max 4)",
            $"270 phone read {Box} 05",
            "300 end"), run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task After_a_disconnect_the_chip_advertises_again_and_Stop_ends_that_until_Start(string target)
    {
        // the program counts its polls: they are the stand-in's clock, so it sees each step at the step's own time
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static int polls;

                static bool Connected()
                {
                    polls++;
                    return Ble.IsConnected;
                }

                static void Main()
                {
                    Ble.Start("ChipSharp");
                    var was = false;
                    var changes = 0;
                    while (changes < 5)
                    {
                        var now = Connected();
                        if (now != was)
                        {
                            was = now;
                            changes++;
                            Console.Write(now ? "connected at " : "disconnected at ");
                            Console.WriteLine(polls);
                        }
                    }

                    Ble.Stop();                                      // 700: drops the phone, stops advertising
                    Console.WriteLine(Connected());                  // 701
                    var seen = false;
                    for (var i = 0; i < 300; i++)
                    {
                        seen |= Connected();                         // 702 to 1001: the connect of 800 finds nothing
                    }

                    Console.WriteLine(seen);
                    Ble.Start("ChipSharp");                          // 1001: up again
                    Console.WriteLine(Connected());                  // 1002: the waiting connect is taken
                    Console.WriteLine(polls);
                }
            }
            """, "Again", Targets.Load(target), Script(
            "100 connect",
            "250 disconnect",
            "400 connect",
            "600 disconnect",
            "700 connect",
            "800 connect"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("connected at 100\r\ndisconnected at 250\r\nconnected at 400\r\ndisconnected at 600\r\n" +
            "connected at 700\r\nFalse\r\nFalse\r\nTrue\r\n1002\r\n", run.Text);
        var advertise = $"advertise connectable \"ChipSharp\" {Ad("ChipSharp")}";
        Assert.Equal(Trace(                                                // no characteristics: no table lines
            $"0 {advertise}",
            "100 phone connect",
            "250 phone disconnect",
            $"250 {advertise}",
            "400 phone connect",
            "600 phone disconnect",
            $"600 {advertise}",
            "700 phone connect",
            "700 stop",
            $"1001 {advertise}",
            "1002 phone connect"), run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task BleSerial_echoes_what_the_phone_writes_to_RX_as_notifications_of_TX_once_it_subscribed(string target)
    {
        // docs/hardware/ble.md's example as it is; the script ends it. "A" comes before the phone subscribed to TX:
        // its echo is dropped. The script's lines end in CR LF here, with a comment and an empty line.
        var sentence = Hex(Encoding.ASCII.GetBytes("ChipSharp over BLE!\n"));
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            BleSerial.Open("ChipSharp");
            Span<byte> bytes = stackalloc byte[64];
            while (true)
            {
                var count = BleSerial.Read(bytes);       // what the phone sent, at once
                BleSerial.Write(bytes[..count]);         // back as it came
            }
            """, "Echo", Targets.Load(target), Script(
            "# the phone: Serial Bluetooth Terminal, say",
            "",
            "100 connect",
            $"120 write {Rx} 41",
            $"150 subscribe {Tx}",
            $"200 write {Rx} 68 69 0D 0A",
            $"300 write {Rx.ToLowerInvariant()} {sentence.ToLowerInvariant()}",
            "400 end").ReplaceLineEndings("\r\n"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("", run.Text);
        Assert.Equal(20, sentence.Split(' ').Length);
        Assert.Equal(Trace(
            $"0 service {Nus}",
            $"0 characteristic rx {Rx} write max 20",
            $"0 characteristic tx {Tx} notify max 20",
            "0 advertise connectable \"ChipSharp\" 02 01 06 0A 09 43 68 69 70 53 68 61 72 70",
            "100 phone connect",
            $"120 phone write {Rx} 41",
            $"150 phone subscribe {Tx}",
            $"200 phone write {Rx} 68 69 0D 0A",
            $"200 notify {Tx} 68 69 0D 0A",
            $"300 phone write {Rx} {sentence}",
            $"300 notify {Tx} {sentence}",
            "400 end"), run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task BleSerial_sends_in_notifications_of_20_bytes_reads_as_ConsolePort_does_and_sits_beside_the_programs_own_characteristics(
        string target)
    {
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    var level = Ble.Characteristic("180F", "2A19", BleAccess.Read, 1);   // in the table before the UART's
                    BleSerial.Open("ChipSharp UART");
                    BleSerial.Open("ChipSharp UART");                 // again: nothing
                    BleSerial.Write("lost"u8);                        // 0: no phone, dropped
                    while (!Ble.IsConnected)                          // 1 to 100
                    {
                    }

                    Console.WriteLine(BleSerial.Connected());         // 101: connected, not subscribed to TX
                    BleSerial.WriteByte((byte)'?');                   // 101: dropped too
                    while (!BleSerial.Connected())                    // 102 to 200: subscribes to TX at 200
                    {
                    }

                    Span<byte> text = stackalloc byte[45];
                    for (var i = 0; i < text.Length; i++)
                    {
                        text[i] = (byte)('A' + i % 26);
                    }

                    BleSerial.Write(text);                            // 200: 20, 20 and 5 bytes
                    BleSerial.WriteByte((byte)'!');                   // 200: one more
                    BleSerial.Flush();                                // at once: nothing waits on the PC
                    Span<byte> value = stackalloc byte[1];
                    value[0] = 42;
                    Ble.Write(level, value);                          // 200: the program's own characteristic
                    while (BleSerial.Available() < 3)                 // 201 to 300: the phone sends xyz at 300
                    {
                    }

                    Console.WriteLine(BleSerial.ReadByte());          // 301: x
                    Console.WriteLine(BleSerial.Available());         // 302
                    Span<byte> one = stackalloc byte[1];
                    Console.WriteLine(BleSerial.Read(one));           // 303: as many as the buffer holds
                    Console.WriteLine(one[0]);                        // y
                    Console.WriteLine(BleSerial.ReadByte());          // 304: z
                    Console.WriteLine(BleSerial.ReadByte());          // 305: none
                    Console.WriteLine(BleSerial.Read(one));           // 306: none
                    while (BleSerial.Connected())                     // 307 to 400: the phone goes at 400
                    {
                    }

                    BleSerial.Write("gone"u8);                        // 400: dropped
                    Console.WriteLine(Ble.IsConnected);               // 401
                }
            }
            """, "Serial", Targets.Load(target), Script(
            "100 connect",
            "150 read 2A19",
            $"200 subscribe {Tx}",
            $"300 write {Rx} 78 79 7A",
            "350 read 2A19",
            "400 disconnect"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False\r\n120\r\n2\r\n1\r\n121\r\n122\r\n-1\r\n0\r\nFalse\r\n", run.Text);
        var text = Enumerable.Range(0, 45).Select(i => (byte)('A' + i % 26)).ToArray();
        var advertise = $"advertise connectable \"ChipSharp UART\" {Ad("ChipSharp UART")}";
        Assert.Equal(Trace(
            "0 service 180F",
            "0 characteristic 0 2A19 read max 1",
            $"0 service {Nus}",
            $"0 characteristic rx {Rx} write max 20",
            $"0 characteristic tx {Tx} notify max 20",
            $"0 {advertise}",
            "100 phone connect",
            "150 phone read 2A19",
            $"200 phone subscribe {Tx}",
            $"200 notify {Tx} {Hex(text[..20])}",
            $"200 notify {Tx} {Hex(text[20..40])}",
            $"200 notify {Tx} {Hex(text[40..])}",
            $"200 notify {Tx} 21",
            "200 value 2A19 2A",
            $"300 phone write {Rx} 78 79 7A",
            "350 phone read 2A19 2A",
            "400 phone disconnect",
            $"400 {advertise}"), run.Trace);
    }

    [HostFact]
    public async Task BleSerial_keeps_256_bytes_for_Read_and_loses_those_that_come_while_it_is_full()
    {
        // 300 bytes at once, 0 to 255 then 0 to 43, in 15 writes of 20: the first 256 wait, the last 44 are lost
        var steps = new List<string> { "100 connect" };
        for (var write = 0; write < 15; write++)
        {
            steps.Add($"200 write {Rx} {Hex([.. Enumerable.Range(write * 20, 20).Select(i => (byte)i)])}");
        }

        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            BleSerial.Open("ChipSharp");
            while (BleSerial.Available() == 0)                // 1 to 200
            {
            }

            Console.WriteLine(BleSerial.Available());         // 201
            Span<byte> all = stackalloc byte[300];
            Console.WriteLine(BleSerial.Read(all));           // 202
            Console.WriteLine(all[0]);
            Console.WriteLine(all[255]);
            Console.WriteLine(BleSerial.Available());         // 203
            """, "Ring", Targets.Load("host"), Script([.. steps]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("256\r\n256\r\n0\r\n255\r\n0\r\n", run.Text);
        Assert.Equal(15, run.Trace!.Split('\n').Count(line => line.StartsWith($"200 phone write {Rx} ", StringComparison.Ordinal)));
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Without_a_script_Start_advertises_to_nobody_and_IsConnected_stays_false(string target)
    {
        var program = Build("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    var level = Ble.Characteristic("180F", "2A19", BleAccess.Read | BleAccess.Notify, 1);
                    Ble.Start("ChipSharp");
                    var connected = false;
                    for (var i = 0; i < 1000; i++)
                    {
                        connected |= Ble.IsConnected;               // 1 to 1000: no phone
                    }

                    Span<byte> value = stackalloc byte[1];
                    value[0] = 42;
                    Ble.Write(level, value);                        // 1000: the value only
                    Console.WriteLine(connected);
                    Console.WriteLine(Ble.IsSubscribed(level));     // 1001
                    Console.WriteLine(Ble.Read(level, value));      // 1002: nothing written
                    Ble.Stop();                                     // 1002
                    Ble.Stop();                                     // off already: nothing
                    Console.WriteLine(Ble.IsConnected);             // 1003
                }
            }
            """, "Nobody", Targets.Load(target));

        // with a trace and no script; then with neither, which writes no file
        var traced = await RunAsync(program, "Nobody", script: null, trace: true);
        var bare = await RunAsync(program, "Nobody", script: null, trace: false);

        Assert.True(traced.ExitCode == 0, traced.ToString());
        Assert.Equal("False\r\nFalse\r\n0\r\nFalse\r\n", traced.Text);
        Assert.Equal(Trace(
            "0 service 180F",
            "0 characteristic 0 2A19 read,notify max 1",
            $"0 advertise connectable \"ChipSharp\" {Ad("ChipSharp")}",
            "1000 value 2A19 2A",
            "1002 stop"), traced.Trace);
        Assert.True(bare.ExitCode == 0, bare.ToString());
        Assert.Equal(traced.Text, bare.Text);
        Assert.Empty(Directory.GetFileSystemEntries(bare.Folder));
    }

    [HostFact]
    public async Task A_line_of_the_script_that_is_not_a_step_stops_the_program_saying_which()
    {
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("before");
            Ble.Start("ChipSharp");                         // the first call reads the script
            Console.WriteLine("after");
            """, "BadScript", Targets.Load("host"), Script(
            "# a typo on line 3",
            "100 connect",
            "150 subscrbe 2A19"));

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("before\r\n", run.Text);
        Assert.StartsWith("Unhandled exception. System.FormatException: Line 3 of the Bluetooth LE phone's script",
            run.Errors);
        Assert.Contains("150 subscrbe 2A19", run.Errors);
    }

    /// <summary>The message of a name ChipSharp.Library refuses: none, or more than 26 bytes of UTF-8.</summary>
    private const string BadName = "System.ArgumentException: A Bluetooth LE name has 1 to 26 bytes of UTF-8: an advertisement " +
        "holds 31, less 3 for its flags and 2 for the name's header. (Parameter 'name')";

    /// <summary>The message of a UUID ChipSharp.Library refuses, without its parameter.</summary>
    private const string BadUuid = "System.ArgumentException: A Bluetooth LE UUID is 4 hex digits (\"180F\") or 32 in the form " +
        "8-4-4-4-12 (\"6E400001-B5A3-F393-E0A9-E50E24DCCA9E\").";

    private const string BadAccess = "System.ArgumentOutOfRangeException: A characteristic's access is BleAccess.Read, Write " +
        "or Notify, or several of them combined with |. (Parameter 'access')\r\nActual value was ";

    private const string BadMaxLength = "System.ArgumentOutOfRangeException: A characteristic's maxLength is 1 to 20 bytes: one " +
        "packet of the default MTU (23) less the 3 of its header. (Parameter 'maxLength')\r\nActual value was ";

    /// <summary>The runtime's message (the shared core's): a characteristic added after the table was built.</summary>
    private const string TableBuilt = "System.InvalidOperationException: Ble.Characteristic comes before Ble.Start and " +
        "BleSerial.Open: they build the GATT table, which then stays as it is.";

    /// <summary>The runtime's message: the program's ninth characteristic, on the PC (8 in the table).</summary>
    private const string TableFull = "System.InvalidOperationException: The radio's GATT table holds 8 characteristics, and " +
        "this would be the 9th.";

    private const string Characteristics9 = "Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read); " +
        "Ble.Characteristic(\"180F\", \"2A1A\", BleAccess.Read); Ble.Characteristic(\"180F\", \"2A1B\", BleAccess.Read); " +
        "Ble.Characteristic(\"180F\", \"2A1C\", BleAccess.Read); Ble.Characteristic(\"180F\", \"2A1D\", BleAccess.Read); " +
        "Ble.Characteristic(\"180F\", \"2A1E\", BleAccess.Read); Ble.Characteristic(\"180F\", \"2A1F\", BleAccess.Read); " +
        "Ble.Characteristic(\"180F\", \"2A20\", BleAccess.Read); Ble.Characteristic(\"180F\", \"2A21\", BleAccess.Read);";

    private const string NotANumber = "System.ArgumentOutOfRangeException: The program's characteristics are numbered 0 to " +
        "1, as Ble.Characteristic returned them. (Parameter 'characteristic')\r\nActual value was ";

    [HostTheory]
    // ChipSharp.Library's own checks, of values check does not see as constants
    [InlineData("Ble.Advertise(new string('x', 27));", BadName)]
    [InlineData("Ble.Start(Text(\"\"));", BadName)]
    [InlineData("BleSerial.Open(null!);", "System.ArgumentNullException: Value cannot be null. (Parameter 'name')")]
    [InlineData("Ble.Characteristic(Text(\"180G\"), \"2A19\", BleAccess.Read);", BadUuid + " (Parameter 'service')")]
    [InlineData("Ble.Characteristic(\"180F\", Text(\"6E400002-B5A3-F393-E0A9-E50E24DCCA9\"), BleAccess.Read);",
        BadUuid + " (Parameter 'uuid')")]
    [InlineData("Ble.Characteristic(\"180F\", \"2A19\", (BleAccess)0);", BadAccess + "0.")]
    [InlineData("Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read | (BleAccess)8);", BadAccess + "9.")]
    [InlineData("Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read, Number(21));", BadMaxLength + "21.")]
    [InlineData("Span<byte> data = stackalloc byte[] { 0xFF }; Ble.Advertise(\"ChipSharp\", data);",
        "System.ArgumentException: Manufacturer data starts with the company's 16-bit identifier: it has at least 2 " +
        "bytes. (Parameter 'manufacturerData')")]
    [InlineData("Span<byte> data = stackalloc byte[] { 0xFF, 0xFF, 1, 2 }; Ble.Advertise(\"123456789012345678901\", data);",
        "System.ArgumentException: A Bluetooth LE name and its manufacturer data have at most 24 bytes together: an " +
        "advertisement holds 31, less 3 for its flags and 2 for each one's header. (Parameter 'manufacturerData')")]
    // the runtime's: what only it knows
    [InlineData("Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read); Ble.Start(\"ChipSharp\"); " +
        "Ble.Characteristic(\"180F\", \"2A1A\", BleAccess.Read);", TableBuilt)]
    [InlineData("BleSerial.Open(\"ChipSharp\"); Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read);", TableBuilt)]
    [InlineData(Characteristics9, TableFull)]
    [InlineData("Ble.Start(\"ChipSharp\"); Ble.Advertise(\"ChipSharp\");",
        "System.InvalidOperationException: Ble.Advertise makes the program a beacon, and it is a peripheral already " +
        "(Ble.Start or BleSerial.Open): a program is one or the other.")]
    [InlineData("Ble.Advertise(\"ChipSharp\"); Ble.Start(\"ChipSharp\");",
        "System.InvalidOperationException: Ble.Start makes the program a peripheral, and it is a beacon already " +
        "(Ble.Advertise): a program is one or the other.")]
    [InlineData("Ble.Advertise(\"ChipSharp\"); BleSerial.Open(\"ChipSharp\");",
        "System.InvalidOperationException: BleSerial.Open makes the program a peripheral, and it is a beacon already " +
        "(Ble.Advertise): a program is one or the other.")]
    [InlineData("Ble.Start(\"ChipSharp\"); BleSerial.Open(\"ChipSharp\");",
        "System.InvalidOperationException: BleSerial.Open starts the radio as Ble.Start does, and Ble.Start came first: a " +
        "program calls one of them (BleSerial.Open keeps the characteristics added before it).")]
    [InlineData("var c = Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read, 2); Span<byte> v = stackalloc byte[3]; " +
        "Ble.Write(c, v);",
        "System.ArgumentException: Characteristic 0 takes at most 2 bytes (its maxLength), and the value has 3. " +
        "(Parameter 'value')")]
    [InlineData("Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read); Ble.Characteristic(\"180F\", \"2A1A\", " +
        "BleAccess.Read); Span<byte> v = stackalloc byte[1]; Ble.Write(2, v);", NotANumber + "2.")]
    [InlineData("Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Read); Ble.Characteristic(\"180F\", \"2A1A\", " +
        "BleAccess.Read); Span<byte> v = stackalloc byte[1]; Ble.Read(-1, v);", NotANumber + "-1.")]
    public async Task The_program_stops_with_an_exceptions_message_for_what_check_cannot_see(string body, string exception)
    {
        var run = await BuildAndRunAsync($$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static string Text(string value) => value;      // a value check does not see as a constant
                static int Number(int value) => value;

                static void Main()
                {
                    Console.WriteLine("before");
                    {{body}}
                    Console.WriteLine("after");
                }
            }
            """, "BleArguments", Targets.Load("host"), script: null);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("before\r\n", run.Text);
        Assert.Equal($"Unhandled exception. {exception}", run.Errors.TrimEnd());
    }

    [HostFact]
    public void A_program_that_does_not_use_Ble_carries_none_of_the_stand_in()
    {
        var host = Targets.Load("host");
        var plain = Build("""
            using System;

            Console.WriteLine("no radio");
            """, "NoBle", host);
        var beacon = Build("""
            using ChipSharp.Hardware;

            Ble.Advertise("ChipSharp");
            """, "UsesBle", host);

        foreach (var variable in (string[])[ScriptVariable, TraceVariable])
        {
            Assert.False(Mentions(plain, variable), variable);
            Assert.True(Mentions(beacon, variable), variable);
        }
    }

    [HostFact]
    public async Task A_peripheral_runs_on_a_PC_without_a_heap()
    {
        // the target without its heap links no allocator: a program whose Bluetooth made an object would not link
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                const string Service = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";

                static void Main()
                {
                    var led = Ble.Characteristic(Service, "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, maxLength: 1);
                    var button = Ble.Characteristic(Service, "6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001",
                        BleAccess.Read | BleAccess.Notify, 1);
                    Ble.Start("ChipSharp LED");
                    Span<byte> value = stackalloc byte[1];
                    while (!Ble.IsSubscribed(button))       // 1 to 200
                    {
                    }

                    while (Ble.Read(led, value) == 0)       // 201 to 300
                    {
                    }

                    Console.WriteLine(value[0]);
                    Ble.Write(button, value);               // 300: notified
                }
            }
            """, "NoHeap", Targets.Load("host").WithoutHeap(), Script(
            "100 connect",
            $"200 subscribe {Button}",
            $"300 write {Led} 01"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("1\r\n", run.Text);
        Assert.Equal(Trace(
            $"0 service {Leds}",
            $"0 characteristic 0 {Led} write max 1",
            $"0 characteristic 1 {Button} read,notify max 1",
            $"0 advertise connectable \"ChipSharp LED\" {Ad("ChipSharp LED")}",
            "100 phone connect",
            $"200 phone subscribe {Button}",
            $"300 phone write {Led} 01",
            $"300 value {Button} 01",
            $"300 notify {Button} 01"), run.Trace);
    }

    // ---- Added with the stand-in: what step 2 decided that the documents did not say, and what the tests above miss ----

    /// <summary>The runtime's message for a number that is none of the program's characteristics, with none added.</summary>
    private const string NoCharacteristics = "System.ArgumentOutOfRangeException: The program has no characteristics: " +
        "Ble.Characteristic adds them, numbered from 0. (Parameter 'characteristic')\r\nActual value was ";

    [HostTheory]
    // Ble.Start after BleSerial.Open: refused as BleSerial.Open after Ble.Start is (a program calls one of them)
    [InlineData("BleSerial.Open(\"ChipSharp\"); Ble.Start(\"ChipSharp\");",
        "System.InvalidOperationException: Ble.Start starts the radio as BleSerial.Open does, and BleSerial.Open came " +
        "first: a program calls one of them (BleSerial.Open keeps the characteristics added before it).")]
    // and after a Stop too: BleSerial.Open is what starts such a program again
    [InlineData("BleSerial.Open(\"ChipSharp\"); Ble.Stop(); Ble.Start(\"ChipSharp\");",
        "System.InvalidOperationException: Ble.Start starts the radio as BleSerial.Open does, and BleSerial.Open came " +
        "first: a program calls one of them (BleSerial.Open keeps the characteristics added before it).")]
    // IsSubscribed of a number that is none of the program's characteristics: as Read's and Write's
    [InlineData("Ble.Characteristic(\"180F\", \"2A19\", BleAccess.Notify); Ble.Characteristic(\"180F\", \"2A1A\", " +
        "BleAccess.Notify); Console.WriteLine(Ble.IsSubscribed(Number(2)));", NotANumber + "2.")]
    [InlineData("Console.WriteLine(Ble.IsSubscribed(0));", NoCharacteristics + "0.")]
    [InlineData("Span<byte> v = stackalloc byte[1]; Ble.Write(-3, v);", NoCharacteristics + "-3.")]
    public async Task What_step_2_decided_stops_the_program_with_an_exceptions_message_too(string body, string exception)
    {
        var run = await BuildAndRunAsync($$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static int Number(int value) => value;

                static void Main()
                {
                    Console.WriteLine("before");
                    {{body}}
                    Console.WriteLine("after");
                }
            }
            """, "BleDecided", Targets.Load("host"), script: null);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("before\r\n", run.Text);
        Assert.Equal($"Unhandled exception. {exception}", run.Errors.TrimEnd());
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Read_into_a_shorter_buffer_copies_what_fits_and_returns_that_many_as_Stream_Read_does(string target)
    {
        // a write is one value: the bytes past the buffer go with it; a buffer of no bytes takes nothing
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    var box = Ble.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "6E7C0004-2B5E-4C1A-9C33-5E1D0B7A0001",
                        BleAccess.Read | BleAccess.Write, maxLength: 4);
                    Ble.Start("ChipSharp box");
                    for (var i = 0; i < 160; i++)                // 1 to 160: the phone writes twice at 150
                    {
                        _ = Ble.IsConnected;
                    }

                    Span<byte> two = stackalloc byte[2];
                    Console.WriteLine(Ble.Read(box, two[..0]));  // 161: nothing taken
                    Console.WriteLine(Ble.Read(box, two));       // 162: 01 02 of 01 02 03 04
                    Console.WriteLine(two[0]);
                    Console.WriteLine(two[1]);
                    Span<byte> four = stackalloc byte[4];
                    Console.WriteLine(Ble.Read(box, four));      // 163: the next write, whole
                    Console.WriteLine(four[2]);
                    Console.WriteLine(Ble.Read(box, four));      // 164: none waits
                }
            }
            """, "ShortRead", Targets.Load(target), Script(
            "100 connect",
            $"150 write {Box} 01 02 03 04",
            $"150 write {Box} 05 06 07",
            $"200 read {Box}"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("0\r\n2\r\n1\r\n2\r\n3\r\n7\r\n0\r\n", run.Text);
        Assert.Equal(Trace(
            $"0 service {Leds}",
            $"0 characteristic 0 {Box} read,write max 4",
            $"0 advertise connectable \"ChipSharp box\" {Ad("ChipSharp box")}",
            "100 phone connect",
            $"150 phone write {Box} 01 02 03 04",
            $"150 phone write {Box} 05 06 07"), run.Trace);           // the program ended before 200
    }

    [HostFact]
    public async Task The_phone_refuses_steps_without_a_connection_and_holds_BleSerials_RX_and_TX_to_their_access()
    {
        var tooLong = string.Join(' ', Enumerable.Repeat("41", 21));
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            BleSerial.Open("ChipSharp");
            while (true)
            {
                if (BleSerial.Available() > 0)
                {
                    Console.WriteLine(BleSerial.ReadByte());
                }
            }
            """, "Refusals", Targets.Load("host"), Script(
            $"50 read {Tx}",
            "60 disconnect",
            $"70 write {Rx} 41",
            "100 connect",
            $"110 subscribe {Rx}",
            $"120 read {Tx}",
            $"130 write {Tx} 01",
            $"140 write {Rx} {tooLong}",
            $"150 write {Rx}",
            $"160 unsubscribe {Tx}",
            "170 write 180F 01",
            "200 end"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("", run.Text);                                          // nothing reached BleSerial.Read
        Assert.Equal(Trace(
            $"0 service {Nus}",
            $"0 characteristic rx {Rx} write max 20",
            $"0 characteristic tx {Tx} notify max 20",
            $"0 advertise connectable \"ChipSharp\" {Ad("ChipSharp")}",
            $"50 phone read {Tx} refused (not connected)",
            "60 phone disconnect refused (not connected)",
            $"70 phone write {Rx} 41 refused (not connected)",
            "100 phone connect",
            $"110 phone subscribe {Rx} refused (no notifications)",
            $"120 phone read {Tx} refused (not readable)",
            $"130 phone write {Tx} 01 refused (not writable)",
            $"140 phone write {Rx} {tooLong} refused (too long, max 20)",
            $"150 phone write {Rx}",
            $"160 phone unsubscribe {Tx}",
            "170 phone write 180F 01 refused (not in the table)",
            "200 end"), run.Trace);
    }

    [HostFact]
    public async Task After_Stop_the_call_that_started_the_radio_starts_it_again_with_the_whole_table_and_a_beacon_again_too()
    {
        var peripheral = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            Ble.Characteristic("180F", "2A19", BleAccess.Read, 1);
            BleSerial.Open("ChipSharp");
            while (!Ble.IsConnected)                         // 1 to 100
            {
            }

            Ble.Stop();                                      // 100
            Console.WriteLine(BleSerial.Connected());        // 101
            BleSerial.Open("ChipSharp");                     // 101: up again, its table again
            while (!Ble.IsConnected)                         // 102 to 200
            {
            }

            Console.WriteLine("again");
            """, "Restart", Targets.Load("host"), Script("100 connect", "200 connect"));
        var beacon = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            Ble.Advertise("ChipSharp");
            Ble.Stop();
            Ble.Stop();                                      // off already: nothing
            Span<byte> data = stackalloc byte[] { 0xFF, 0xFF, 7 };
            Ble.Advertise("ChipSharp", data);                // up again
            Console.WriteLine(Ble.IsConnected);
            """, "BeaconAgain", Targets.Load("host"), Script("1 connect"));

        Assert.True(peripheral.ExitCode == 0, peripheral.ToString());
        Assert.Equal("False\r\nagain\r\n", peripheral.Text);
        string[] table =
        [
            "service 180F",
            "characteristic 0 2A19 read max 1",
            $"service {Nus}",
            $"characteristic rx {Rx} write max 20",
            $"characteristic tx {Tx} notify max 20",
            $"advertise connectable \"ChipSharp\" {Ad("ChipSharp")}",
        ];
        Assert.Equal(Trace(
            [.. table.Select(line => "0 " + line), "100 phone connect", "100 stop", .. table.Select(line => "101 " + line),
                "200 phone connect"]), peripheral.Trace);
        Assert.True(beacon.ExitCode == 0, beacon.ToString());
        Assert.Equal("False\r\n", beacon.Text);
        Assert.Equal(Trace(
            $"0 advertise beacon \"ChipSharp\" {Ad("ChipSharp")}",
            "0 stop",
            $"0 advertise beacon \"ChipSharp\" {Ad("ChipSharp", 0xFF, 0xFF, 7)}"), beacon.Trace);
    }

    [HostFact]
    public async Task A_catch_takes_the_runtimes_Bluetooth_exceptions_as_it_takes_NET_ones()
    {
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            try
            {
                Ble.Start("ChipSharp");
                Ble.Characteristic("180F", "2A19", BleAccess.Read);
            }
            catch (InvalidOperationException e)
            {
                Console.WriteLine(e.Message);
            }

            try
            {
                Console.WriteLine(Ble.IsSubscribed(4));
            }
            catch (ArgumentOutOfRangeException e)
            {
                Console.WriteLine(e.ParamName);
            }

            Console.WriteLine("after");
            """, "BleCatch", Targets.Load("host"), script: null);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("Ble.Characteristic comes before Ble.Start and BleSerial.Open: they build the GATT table, which then " +
            "stays as it is.\r\ncharacteristic\r\nafter\r\n", run.Text);
    }

    [HostTheory]
    [InlineData("100 connect\n50 disconnect", 2, "its time is before the step above's: the steps go in order")]
    [InlineData("0 connect", 1, "its time is not a whole number of milliseconds from 1")]
    [InlineData("connect", 1, "it does not start with a time, a whole number of milliseconds from 1")]
    [InlineData("# the phone\n\n100", 3, "it has a time and no step")]
    [InlineData("100 connect now", 1, "connect takes nothing after it")]
    [InlineData("100 read 2A1G", 1, "read takes a UUID: 4 hex digits, or 32 in the form 8-4-4-4-12")]
    [InlineData("100 read 2A19 2A1A", 1, "read takes nothing after its UUID")]
    [InlineData("100 write 2A19 01 1", 1, "\"1\" is not a byte: a byte is two hex digits")]
    [InlineData("100 write 2A19 0x01", 1, "\"0x01\" is not a byte: a byte is two hex digits")]
    public async Task Each_kind_of_line_that_is_not_a_step_says_what_is_wrong(string script, int line, string why)
    {
        var run = await BuildAndRunAsync("""
            using ChipSharp.Hardware;

            Ble.Start("ChipSharp");
            """, "BadLines", Targets.Load("host"), script.Replace("\n", "\r\n", StringComparison.Ordinal));

        var text = script.Split('\n')[line - 1];
        Assert.Equal(1, run.ExitCode);
        Assert.Equal($"Unhandled exception. System.FormatException: Line {line} of the Bluetooth LE phone's script " +
            $"(CHIPSHARP_BLE_SCRIPT), \"{text}\", is not a step: {why}.", run.Errors.TrimEnd());
    }

    [HostFact]
    public async Task A_script_that_cannot_be_read_stops_the_program_saying_which_file()
    {
        var missing = Path.Combine(_scratch, "no such folder", "phone.txt");
        var run = await RunAsync(Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("before");
            Console.WriteLine(Ble.IsConnected);
            """, "NoScript", Targets.Load("host")), "NoScript", script: null, trace: false, scriptPath: missing);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("before\r\n", run.Text);
        Assert.Equal("Unhandled exception. System.IO.IOException: The Bluetooth LE phone's script (CHIPSHARP_BLE_SCRIPT), " +
            $"'{missing}', cannot be read.", run.Errors.TrimEnd());
    }

    /// <summary>What a run gave: its exit code, its output and errors, the trace (null when none was asked for), and the folder it ran in.</summary>
    private sealed record BleRun(int ExitCode, string Text, string Errors, string? Trace, string Folder)
    {
        public override string ToString() => $"exit code {ExitCode}\n{Text}\n{Errors}\n--- trace ---\n{Trace}";
    }

    /// <summary>The script of <paramref name="steps"/>, a line each, each ending in LF.</summary>
    private static string Script(params string[] steps) => string.Concat(steps.Select(step => step + "\n"));

    /// <summary>The trace of <paramref name="lines"/>, a line each, each ending in LF.</summary>
    private static string Trace(params string[] lines) => string.Concat(lines.Select(line => line + "\n"));

    /// <summary><paramref name="bytes"/> as the trace writes them: two hex digits in upper case each, a space between two.</summary>
    private static string Hex(ReadOnlySpan<byte> bytes) =>
        string.Join(' ', bytes.ToArray().Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>
    /// The advertising data of <paramref name="name"/> and <paramref name="data"/> as the trace writes it: the flags
    /// (02 01 06: LE General Discoverable, no BR/EDR), the complete local name (its length + 1, 09, its UTF-8), and
    /// manufacturer-specific data when there is some (its length + 1, FF, the bytes).
    /// </summary>
    private static string Ad(string name, params byte[] data)
    {
        var text = Encoding.UTF8.GetBytes(name);
        var bytes = new List<byte> { 0x02, 0x01, 0x06, (byte)(text.Length + 1), 0x09 };
        bytes.AddRange(text);
        if (data.Length > 0)
        {
            bytes.Add((byte)(data.Length + 1));
            bytes.Add(0xFF);
            bytes.AddRange(data);
        }

        return Hex(bytes.ToArray());
    }

    /// <summary>The program built for <paramref name="target"/>, run with <paramref name="script"/> as the phone's (null: none) and a trace.</summary>
    private async Task<BleRun> BuildAndRunAsync(string source, string name, TargetDescription target, string? script) =>
        await RunAsync(Build(source, name, target), name, script, trace: true);

    /// <summary>
    /// Runs <paramref name="program"/> in a new folder of the test's own, with CHIPSHARP_BLE_SCRIPT naming a file of
    /// <paramref name="script"/> (not set when null; <paramref name="scriptPath"/> as it is, when given) and
    /// CHIPSHARP_BLE_TRACE a trace file (when <paramref name="trace"/>): whatever the test run's own environment has of
    /// either is not passed on.
    /// </summary>
    private async Task<BleRun> RunAsync(string program, string name, string? script, bool trace, string? scriptPath = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, $"{name}-{Guid.NewGuid():N}")).FullName;
        var files = Directory.CreateDirectory(Path.Combine(_scratch, $"{name}-files-{Guid.NewGuid():N}")).FullName;
        var start = new ProcessStartInfo(ProgramStore.Runnable(program))
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment.Remove(ScriptVariable);
        start.Environment.Remove(TraceVariable);
        if (script is not null)
        {
            var path = Path.Combine(files, "phone.txt");
            await File.WriteAllTextAsync(path, script);
            start.Environment[ScriptVariable] = path;
        }
        else if (scriptPath is not null)
        {
            start.Environment[ScriptVariable] = scriptPath;
        }

        var tracePath = Path.Combine(files, "trace.txt");
        if (trace)
        {
            start.Environment[TraceVariable] = tracePath;
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"'{program}' did not start.");
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"'{program}' still ran after a minute: a script step that waits for ever (a " +
                "connect while the program does not advertise connectable), or no end step for a program that loops?");
        }

        await copy;
        return new BleRun(process.ExitCode, Encoding.UTF8.GetString(output.ToArray()), await errors,
            trace && File.Exists(tracePath) ? await File.ReadAllTextAsync(tracePath) : null, folder);
    }

    /// <summary>
    /// The program of <paramref name="source"/>, as the whole-program pass finds it for <paramref name="target"/>,
    /// built with the target's code generator and the windows-x64 runtime: the program's path.
    /// </summary>
    private string Build(string source, string name, TargetDescription target)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name);
        var analysis = WholeProgramPass.Check(IlAssembly.Load(bytes, name + ".dll"), target);
        Assert.True(analysis.IsSupported, analysis.Summary);
        var module = Lowered.Lower(analysis.ToProgram());
        ICodeGenerator generator = target.Backend == "c" ? new ChipSharp.Backend.C.CCodeGenerator() : new LlvmCodeGenerator();
        IArchRuntime runtime = new WindowsX64Runtime();
        var code = new GeneratedCode([.. generator.Generate(module, target).Files, .. runtime.Startup(target).Files]);
        var folder = Path.Combine(_scratch, name + "-" + target.Name);
        return new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder }).Build(code, target).Path;
    }

    /// <summary>True when the program's file has <paramref name="text"/> in it, in ASCII or in UTF-16 (a wide string of Windows').</summary>
    private static bool Mentions(string program, string text)
    {
        var bytes = File.ReadAllBytes(program).AsSpan();
        return bytes.IndexOf(Encoding.ASCII.GetBytes(text)) >= 0 || bytes.IndexOf(Encoding.Unicode.GetBytes(text)) >= 0;
    }
}
