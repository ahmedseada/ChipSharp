using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The nRF52840 SuperMini's GATT peripheral (Bluetooth LE step 4: every member of Ble on the SoftDevice S140 6.1.1) in
/// Renode's nRF52840, with ChipSharp's own SoftDevice stand-in below the program and a phone from a script
/// (<see cref="SoftDeviceStandIn.Phone"/>: the PC stand-in's steps and the SoftDevice's own, mtu, phy, datalength, pair,
/// prepare, timeout; the stand-in's log format: the comment on SoftDeviceStandIn's SvcScript). Each scenario
/// is one of step 4's own runs by hand (its report's test-coverage list): the LED example with its button, Stop with a
/// phone connected, notifications that fill the SoftDevice's queue (with interrupts on and off), a peripheral without
/// characteristics, more UUID bases than the SoftDevice holds, the same program and script on the PC's stand-in, and a
/// script line that is no step.
/// <para>
/// The lines compared are the stand-in's ("sd") and the phone's ("phone 0 ..." as "phone ..."), but the polls that find
/// nothing (sd_ble_evt_get and sd_evt_get answering NRF_ERROR_NOT_FOUND: how many depends on the program's loop), the SoC
/// events (sd_evt_get: the clock's start, step 5's flash) and sd_ble_cfg_set (Nrf52840BleRenodeTests checks where it
/// is); each advertising buffer's address is a letter, A for the first one met (in the program's RAM). Steps 5 and 6
/// (on main since their merge) left these runs as they were: the same lines on step 4's branch and on theirs.
/// </para>
/// </summary>
public sealed partial class Nrf52840GattRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 15;

    private const string LedButtonButton = "00001524-1212-EFDE-1523-785FEABCD123";

    private const string LedButtonLed = "00001525-1212-EFDE-1523-785FEABCD123";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static string Start(uint ramStart) =>
        string.Create(CultureInfo.InvariantCulture, $"sd_ble_enable app_ram_base 0x{ramStart:X8} -> NRF_SUCCESS");

    private const string Enable = "sd_softdevice_enable lfclk xtal 250 ppm -> NRF_SUCCESS";

    private const string Hfclk = "sd_clock_hfclk_request -> NRF_SUCCESS";

    private const string Connected = "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_CONNECTED conn 0 role periph";

    private const string TxComplete = "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_HVN_TX_COMPLETE conn 0 count 1";

    private const string SysAttrMissing = "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_SYS_ATTR_MISSING conn 0 hint 0";

    private const string SysAttrSet = "sd_ble_gatts_sys_attr_set conn 0 null flags 0 -> NRF_SUCCESS";

    private const string AdvStart = "sd_ble_gap_adv_start handle 0 -> NRF_SUCCESS";

    /// <summary>
    /// The LED example (examples/nrf52840-ble-led: Nordic's LED Button Service) with a phone that connects, asks for a
    /// bigger MTU, data length and the 2 Mbps PHY, subscribes to the button, turns the LED on and off, goes and comes
    /// back; the button (P0.22) pressed at 350 ms and released at 450 ms. The table is built at Start (service 12, the
    /// button's value 14 and CCCD 15, the LED's 17), advertising is connectable, each request is answered as the port
    /// says (ATT MTU 23, data length and PHY auto, the system attributes none), the phone's writes reach the LED (P0.15
    /// high at about 250 ms, low at about 400 ms) and the button's changes reach the phone a connection interval after
    /// each notification; a disconnect (0x13) advertises again.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_LED_example_answers_a_phone_lights_its_LED_and_notifies_its_button()
    {
        var built = await Nrf52840ExampleTests.BuildAsync("nrf52840-ble-led", _scratch, keepElf: true);
        output.WriteLine(built.ToString());
        var ramStart = Nrf52840BleRenodeTests.RamStart(built.Elf!);
        var run = await RunAsync(built.Elf!, "led", 800, ramStart, Script(
            "100 connect", "150 mtu 247", "160 datalength 251", "170 phy 2m", $"200 subscribe {LedButtonButton}",
            $"250 write {LedButtonLed} 01", $"300 read {LedButtonLed}", $"400 write {LedButtonLed} 00", "500 disconnect",
            "600 connect", $"650 read {LedButtonButton}", $"660 read {LedButtonLed}", "700 end"),
            [new RenodeInput(22, false, 350), new RenodeInput(22, true, 450)]);

        Assert.Equal("ChipSharp LED: connect to \"ChipSharp LED\" in nRF Connect\r\na phone connected\r\nLED on\r\nLED off\r\n" +
            "the phone went: advertising again\r\na phone connected\r\n", run.Text());
        Assert.Equal(RenodeStop.TimeUp, run.Stop);
        Assert.Equal(
        [
            Enable, Hfclk, Start(ramStart),
            "sd_ble_uuid_vs_add 00000000-1212-EFDE-1523-785FEABCD123 -> NRF_SUCCESS, type 2",
            "sd_ble_gatts_service_add primary 00001523-1212-EFDE-1523-785FEABCD123 -> NRF_SUCCESS, handle 12",
            "sd_ble_uuid_vs_add 00000000-1212-EFDE-1523-785FEABCD123 -> NRF_SUCCESS, type 2",
            "sd_ble_gatts_characteristic_add service 12 00001524-1212-EFDE-1523-785FEABCD123 read,notify read open write none " +
                "stack max 1 vlen value 00 cccd open -> NRF_SUCCESS, handles 14 15",
            "sd_ble_uuid_vs_add 00000000-1212-EFDE-1523-785FEABCD123 -> NRF_SUCCESS, type 2",
            "sd_ble_gatts_characteristic_add service 12 00001525-1212-EFDE-1523-785FEABCD123 read,write_wo_resp,write read open " +
                "write open stack max 1 vlen value 00 -> NRF_SUCCESS, handles 17 -",
            "sd_ble_gap_device_name_set write none \"ChipSharp LED\" -> NRF_SUCCESS",
            "sd_ble_gap_adv_set_configure handle new connectable every 100 ms data 02 01 06 0E 09 43 68 69 70 53 68 61 72 70 20 4C " +
                "45 44 at A -> NRF_SUCCESS, handle 0",
            AdvStart,
            "phone connect", Connected,
            "phone mtu 247",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_EXCHANGE_MTU_REQUEST conn 0 client_rx_mtu 247",
            "sd_ble_gatts_exchange_mtu_reply conn 0 mtu 23 -> NRF_SUCCESS, att mtu 23",
            "phone datalength 251",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_DATA_LENGTH_UPDATE_REQUEST conn 0 tx 251 rx 251",
            "sd_ble_gap_data_length_update conn 0 params auto limitation null -> NRF_SUCCESS",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_DATA_LENGTH_UPDATE conn 0 tx 27 rx 27",
            "phone phy 2m",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_PHY_UPDATE_REQUEST conn 0 tx 2m rx 2m",
            "sd_ble_gap_phy_update conn 0 tx auto rx auto -> NRF_SUCCESS",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_PHY_UPDATE conn 0 tx 2m rx 2m",
            $"phone subscribe {LedButtonButton}", SysAttrMissing, SysAttrSet,
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 15 write_req 01 00",
            $"phone write {LedButtonLed} 01",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 17 write_req 01",
            $"phone read {LedButtonLed} 01",
            "sd_ble_gatts_value_set conn none handle 14 01 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 01 -> NRF_SUCCESS",
            $"phone notified {LedButtonButton} 01", TxComplete,
            $"phone write {LedButtonLed} 00",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 17 write_req 00",
            "sd_ble_gatts_value_set conn none handle 14 00 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 00 -> NRF_SUCCESS",
            $"phone notified {LedButtonButton} 00", TxComplete,
            "phone disconnect",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_DISCONNECTED conn 0 reason 0x13",
            AdvStart,
            "phone connect", Connected,
            $"phone read {LedButtonButton} 00",
            $"phone read {LedButtonLed} 00",
            "phone end",
        ], Lines(run, ramStart));

        // the LED follows the phone's writes (at 250 and 400 ms, a loop of 10 ms later at most)
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], levels.Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds, 250, 262);
        Assert.InRange(levels[2].Milliseconds, 400, 412);

        // each notification reaches the phone a connection interval (7 ms) later, with the SoftDevice's TX complete
        var timed = Timed(run);
        Assert.All(timed.Select((line, index) => (line, index)).Where(item => item.line.Text.StartsWith("sd_ble_gatts_hvx ",
                StringComparison.Ordinal)), item =>
        {
            var notified = timed.Skip(item.index).First(line => line.Text.StartsWith("phone notified ", StringComparison.Ordinal));
            Assert.InRange(notified.Milliseconds - item.line.Milliseconds, 6.9, 7.2);
        });
    }

    /// <summary>
    /// The stop probe: a battery level by the SIG's names and a 128-bit characteristic; pairing refused (0x85, pairing not
    /// supported) with the link kept; three notifications into the SoftDevice's queue of one, the second and third each
    /// NRF_ERROR_RESOURCES and sent again after the TX complete; Stop with the phone connected (disconnect 0x13, the phone
    /// dropped, its disconnected event 0x16) and IsConnected false at once; Start again from the other advertising buffer;
    /// the phone's refusals (not connected, not writable, no notifications, not readable, too long, not in the table); a
    /// queued write refused (no memory for it); an ATT timeout, which disconnects and advertises again; and a new
    /// connection's first write, which gets the system attributes first.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task Stop_with_a_phone_connected_drops_it_and_the_queue_pairing_and_the_phones_refusals_are_answered()
    {
        var (run, ramStart) = await BuildAndRunAsync(StopProbe, "Stop", 400, Script(
            "10 connect", "20 pair", "30 subscribe 2A19", "80 write 6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001 68 69", "90 read 2A19",
            "200 connect", "220 read 2A19", "230 write 2A19 01", "240 subscribe 6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001",
            "250 read 6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001",
            "260 write 6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 11 12 13 14",
            "265 read 180F", "270 prepare 6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", "280 timeout", "300 connect",
            "320 unsubscribe 2A19", "350 end"));

        Assert.Equal("started\r\nsubscribed\r\nthree sent\r\nwritten hi\r\nstopped\r\nagain\r\nconnected\r\ndisconnected\r\n" +
            "connected\r\n", run.Text());
        Assert.Equal(RenodeStop.TimeUp, run.Stop);
        const string Custom = "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001";
        Assert.Equal(
        [
            Enable, Hfclk, Start(ramStart),
            "sd_ble_gatts_service_add primary 180F -> NRF_SUCCESS, handle 12",
            "sd_ble_gatts_characteristic_add service 12 2A19 read,notify read open write none stack max 1 vlen value 57 cccd " +
                "open -> NRF_SUCCESS, handles 14 15",
            "sd_ble_uuid_vs_add 6E7C0000-2B5E-4C1A-9C33-5E1D0B7A0001 -> NRF_SUCCESS, type 2",
            "sd_ble_gatts_service_add primary 6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001 -> NRF_SUCCESS, handle 16",
            "sd_ble_uuid_vs_add 6E7C0000-2B5E-4C1A-9C33-5E1D0B7A0001 -> NRF_SUCCESS, type 2",
            $"sd_ble_gatts_characteristic_add service 16 {Custom} write_wo_resp,write read none write open stack max 20 vlen " +
                "value none -> NRF_SUCCESS, handles 18 -",
            "sd_ble_gap_device_name_set write none \"ChipSharp\" -> NRF_SUCCESS",
            "sd_ble_gap_adv_set_configure handle new connectable every 100 ms data 02 01 06 0A 09 43 68 69 70 53 68 61 72 70 at A " +
                "-> NRF_SUCCESS, handle 0",
            AdvStart,
            "phone connect", Connected,
            "phone pair",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_SEC_PARAMS_REQUEST conn 0 bond",
            "sd_ble_gap_sec_params_reply conn 0 status 0x85 (pairing not supported) params null keyset null -> NRF_SUCCESS",
            "phone subscribe 2A19", SysAttrMissing, SysAttrSet,
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 15 write_req 01 00",
            "sd_ble_gatts_value_set conn none handle 14 56 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 56 -> NRF_SUCCESS",
            "sd_ble_gatts_value_set conn none handle 14 55 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 55 -> NRF_ERROR_RESOURCES",
            "phone notified 2A19 56", TxComplete,
            "sd_ble_gatts_hvx conn 0 handle 14 notify 55 -> NRF_SUCCESS",
            "sd_ble_gatts_value_set conn none handle 14 54 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 54 -> NRF_ERROR_RESOURCES",
            "phone notified 2A19 55", TxComplete,
            "sd_ble_gatts_hvx conn 0 handle 14 notify 54 -> NRF_SUCCESS",
            "phone notified 2A19 54", TxComplete,
            $"phone write {Custom} 68 69",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 18 write_req 68 69",
            "sd_ble_gap_disconnect conn 0 reason 0x13 -> NRF_SUCCESS",
            "phone dropped",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_DISCONNECTED conn 0 reason 0x16",
            "phone read 2A19 refused (not connected)",
            "sd_ble_gap_device_name_set write none \"ChipSharp\" -> NRF_SUCCESS",
            "sd_ble_gap_adv_set_configure handle 0 connectable every 100 ms data 02 01 06 0A 09 43 68 69 70 53 68 61 72 70 at B " +
                "-> NRF_SUCCESS",
            AdvStart,
            "phone connect", Connected,
            "phone read 2A19 54",
            "phone write 2A19 01 refused (not writable)",
            $"phone subscribe {Custom} refused (no notifications)",
            $"phone read {Custom} refused (not readable)",
            $"phone write {Custom} 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 11 12 13 14 refused (too long, max 20)",
            "phone read 180F refused (not in the table)",
            $"phone prepare {Custom}",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_EVT_USER_MEM_REQUEST conn 0 gatts_queued_writes",
            "sd_ble_user_mem_reply conn 0 block null -> NRF_SUCCESS",
            $"phone prepare {Custom} refused (no memory for queued writes)",
            "phone timeout",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_TIMEOUT conn 0 src protocol",
            "sd_ble_gap_disconnect conn 0 reason 0x13 -> NRF_SUCCESS",
            "phone dropped",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_DISCONNECTED conn 0 reason 0x16",
            AdvStart,
            "phone connect", Connected,
            "phone unsubscribe 2A19", SysAttrMissing, SysAttrSet,
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 15 write_req 00 00",
            "phone end",
        ], Lines(run, ramStart));

        // Stop's disconnect, and Start's 50 ms after
        var timed = Timed(run);
        var stop = timed.First(line => line.Text.StartsWith("sd_ble_gap_disconnect ", StringComparison.Ordinal)).Milliseconds;
        var again = timed.First(line => line.Text.StartsWith("sd_ble_gap_adv_set_configure handle 0 ", StringComparison.Ordinal)).Milliseconds;
        Assert.InRange(again - stop, 50, 60);
    }

    /// <summary>
    /// The masked probe: three notifications with the runtime's interrupts off (Interrupts.Off). The SoftDevice's events
    /// cannot reach the program's SWI2 handler then, so Ble.Write takes them itself while the queue is full: each
    /// NRF_ERROR_RESOURCES is sent again after its TX complete, as with interrupts on.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task With_interrupts_off_Write_takes_the_SoftDevices_events_itself_until_the_queue_has_room()
    {
        var (run, ramStart) = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    var level = Ble.Characteristic("180F", "2A19", BleAccess.Read | BleAccess.Notify, 1);
                    Ble.Start("Masked");
                    while (!Ble.IsSubscribed(level))
                    {
                    }

                    Span<byte> value = stackalloc byte[1];
                    var state = Interrupts.Off();
                    for (var i = 1; i <= 3; i++)
                    {
                        value[0] = (byte)i;
                        Ble.Write(level, value);
                    }

                    Interrupts.Restore(state);
                    Console.WriteLine("three sent with interrupts off");
                    Timing.DelayMilliseconds(30);
                }
            }
            """, "Masked", 100, Script("10 connect", "20 subscribe 2A19"));

        Assert.Equal("three sent with interrupts off\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
        Assert.Equal(
        [
            "phone connect", Connected, "phone subscribe 2A19", SysAttrMissing, SysAttrSet,
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 15 write_req 01 00",
            "sd_ble_gatts_value_set conn none handle 14 01 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 01 -> NRF_SUCCESS",
            "sd_ble_gatts_value_set conn none handle 14 02 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 02 -> NRF_ERROR_RESOURCES",
            "phone notified 2A19 01", TxComplete,
            "sd_ble_gatts_hvx conn 0 handle 14 notify 02 -> NRF_SUCCESS",
            "sd_ble_gatts_value_set conn none handle 14 03 -> NRF_SUCCESS",
            "sd_ble_gatts_hvx conn 0 handle 14 notify 03 -> NRF_ERROR_RESOURCES",
            "phone notified 2A19 02", TxComplete,
            "sd_ble_gatts_hvx conn 0 handle 14 notify 03 -> NRF_SUCCESS",
            "phone notified 2A19 03", TxComplete,
        ], Lines(run, ramStart).SkipWhile(line => line != "phone connect"));
    }

    /// <summary>
    /// The bare probe: a peripheral with no characteristics (no table to build) answers the phone and advertises again
    /// after its disconnect without polling at all (the SWI2 pump does it); its first poll, after the phone connected,
    /// sees the phone, and the next, after the disconnect, sees none.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task A_peripheral_without_characteristics_answers_the_phone_and_advertises_again_without_polling()
    {
        var (run, ramStart) = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Ble.Start("Bare");
                    Console.WriteLine("started");
                    Timing.DelayMilliseconds(150);
                    Console.WriteLine(Ble.IsConnected ? "connected at 150 ms" : "not connected at 150 ms");
                    Timing.DelayMilliseconds(100);
                    Console.WriteLine(Ble.IsConnected ? "connected at 250 ms" : "not connected at 250 ms");
                    while (true)
                    {
                        Timing.DelayMilliseconds(10);
                    }
                }
            }
            """, "Bare", 400, Script("50 connect", "60 mtu 185", "200 disconnect", "300 connect"));

        Assert.Equal("started\r\nconnected at 150 ms\r\nnot connected at 250 ms\r\n", run.Text());
        Assert.Equal(
        [
            Enable, Hfclk, Start(ramStart),
            "sd_ble_gap_device_name_set write none \"Bare\" -> NRF_SUCCESS",
            "sd_ble_gap_adv_set_configure handle new connectable every 100 ms data 02 01 06 05 09 42 61 72 65 at A -> " +
                "NRF_SUCCESS, handle 0",
            AdvStart,
            "phone connect", Connected,
            "phone mtu 185",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_EXCHANGE_MTU_REQUEST conn 0 client_rx_mtu 185",
            "sd_ble_gatts_exchange_mtu_reply conn 0 mtu 23 -> NRF_SUCCESS, att mtu 23",
            "phone disconnect",
            "sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_DISCONNECTED conn 0 reason 0x13",
            AdvStart,
            "phone connect", Connected,
        ], Lines(run, ramStart));
    }

    /// <summary>
    /// The bases probe: twelve 128-bit UUIDs of eleven bases (a base is the UUID but its 5th to 8th hex digits) for a
    /// SoftDevice that holds 10: the 11th sd_ble_uuid_vs_add is NRF_ERROR_NO_MEM, and the program stops at the failure
    /// stop saying so and what to do.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task More_UUID_bases_than_the_SoftDevice_holds_stop_the_program_saying_so()
    {
        var characteristics = string.Concat(((string[])["FB", "FC", "FD", "FE", "FF", "00"]).Select(last =>
            $"        Ble.Characteristic(\"10000001-0000-1000-8000-00805F9B34{last}\", \"20000001-0000-1000-8000-00805F9B34{last}\", " +
            "BleAccess.Read, 1);\n"));
        var (run, _) = await BuildAndRunAsync($$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
            {{characteristics}}
                    Console.WriteLine("six added");
                    Ble.Start("Bases");
                    Console.WriteLine("started");
                }
            }
            """, "Bases", 100, phone: null);

        Assert.Equal("six added\r\nBluetooth LE: Nordic's SoftDevice S140 6.1.1 holds 10 bases of 128-bit UUIDs, and the " +
            "program's services and characteristics have more. A UUID's base is all of it but its 5th to 8th hex digits, its " +
            "16-bit part: give the UUIDs of your own one base and their own 16-bit parts (6E7C0001-2B5E-..., 6E7C0002-2B5E-...).\r\n",
            run.Text());
        Assert.Equal(RenodeStop.Failed, run.Stop);
        Assert.Equal("chipsharp_halt_failure", run.StoppedIn);
        var adds = Timed(run).Select(line => line.Text).Where(line => line.StartsWith("sd_ble_uuid_vs_add ", StringComparison.Ordinal)).ToList();
        Assert.Equal(11, adds.Count);
        Assert.All(adds.Take(10), add => Assert.Contains("-> NRF_SUCCESS, type ", add, StringComparison.Ordinal));
        Assert.Equal("sd_ble_uuid_vs_add 10000000-0000-1000-8000-00805F9B3400 -> NRF_ERROR_NO_MEM", adds[^1]);
        Assert.Equal(adds[^1], Timed(run).Last().Text);
    }

    /// <summary>
    /// One program and one script on the PC's stand-in (-t host) and in Renode with the SoftDevice's stand-in: the phone's
    /// lines are the same ("phone X" on the PC, "phone 0 X" in Renode), each of the PC's "notify U B" is Renode's "phone 0
    /// notified U B", and the console says the same.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task One_program_and_script_give_the_same_phone_lines_and_console_on_the_PC_and_on_the_nRF52840()
    {
        const string Echo = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    const string Service = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";
                    var command = Ble.Characteristic(Service, "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, 20);
                    var echo = Ble.Characteristic(Service, "6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Read | BleAccess.Notify, 20);
                    var level = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read, 1);
                    Span<byte> value = stackalloc byte[20];
                    value[0] = 100;
                    Ble.Write(level, value[..1]);
                    Ble.Start("ChipSharp echo");
                    var was = false;
                    while (true)
                    {
                        if (Ble.IsConnected != was)
                        {
                            was = !was;
                            Console.WriteLine(was ? "connected" : "disconnected");
                        }

                        var count = Ble.Read(command, value);
                        if (count > 0)
                        {
                            Ble.Write(echo, value[..count]);
                            Console.WriteLine("echoed");
                        }
                    }
                }
            }
            """;
        var script = Script("100 connect", "150 subscribe 6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001",
            "200 write 6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001 68 69", "250 read 6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001",
            "300 read 2A19", "350 write 2A19 01", "400 disconnect", "500 connect", "550 read 6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001",
            "600 end");

        var (renode, _) = await BuildAndRunAsync(Echo, "Echo", 650, script);
        var (exitCode, text, trace) = await RunOnThePcAsync(Echo, "Echo", script);

        Assert.Equal(0, exitCode);
        Assert.Equal("connected\r\nechoed\r\ndisconnected\r\nconnected\r\n", text);
        Assert.Equal(text, renode.Text());
        var phone = Timed(renode).Select(line => line.Text).Where(line => line.StartsWith("phone ", StringComparison.Ordinal)).ToList();
        var pc = trace.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[(line.IndexOf(' ') + 1)..]).ToList();
        Assert.Equal(pc.Where(line => line.StartsWith("phone ", StringComparison.Ordinal)),
            phone.Where(line => !line.StartsWith("phone notified ", StringComparison.Ordinal) && line != "phone end"));
        Assert.Equal(pc.Where(line => line.StartsWith("notify ", StringComparison.Ordinal)).Select(line => "phone notified " + line["notify ".Length..]),
            phone.Where(line => line.StartsWith("phone notified ", StringComparison.Ordinal)));
        Assert.Equal(["phone notified 6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001 68 69"],
            phone.Where(line => line.StartsWith("phone notified ", StringComparison.Ordinal)));
        Assert.Contains("phone write 2A19 01 refused (not writable)", phone);
    }

    /// <summary>A line of the phone's script that is no step fails the run where the stand-in reads it, naming the line.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task A_script_line_that_is_no_step_fails_the_run_naming_the_line()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAndRunAsync(StopProbe, "BadScript", 100,
            Script("10 connect", "20 wave 2A19")));

        Assert.Contains("line 2 of the Bluetooth LE phone's script, \"20 wave 2A19\": there is no step \"wave\"", error.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Step 4's stop probe: the SIG's names, a queue that fills, Stop with a phone connected, Start again, and a loop that
    /// says each change of IsConnected.
    /// </summary>
    private const string StopProbe = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                var battery = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read | BleAccess.Notify, 1);
                var data = Ble.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, 20);
                Span<byte> level = stackalloc byte[1];
                level[0] = 87;
                Ble.Write(battery, level);
                Ble.Start("ChipSharp");
                Console.WriteLine("started");
                while (!Ble.IsSubscribed(battery))
                {
                }

                Console.WriteLine("subscribed");
                level[0] = 86;
                Ble.Write(battery, level);
                level[0] = 85;
                Ble.Write(battery, level);
                level[0] = 84;
                Ble.Write(battery, level);
                Console.WriteLine("three sent");
                Span<byte> got = stackalloc byte[20];
                int count;
                while ((count = Ble.Read(data, got)) == 0)
                {
                }

                Console.WriteLine(count == 2 && got[0] == 104 ? "written hi" : "written something else");
                Ble.Stop();
                Console.WriteLine(Ble.IsConnected ? "still connected" : "stopped");
                Timing.DelayMilliseconds(50);
                Ble.Start("ChipSharp");
                Console.WriteLine("again");
                var was = false;
                while (true)
                {
                    if (Ble.IsConnected != was)
                    {
                        was = !was;
                        Console.WriteLine(was ? "connected" : "disconnected");
                    }

                    Timing.DelayMilliseconds(1);
                }
            }
        }
        """;

    /// <summary>A phone's script of <paramref name="steps"/>, a line each.</summary>
    private static string Script(params string[] steps) => string.Concat(steps.Select(step => step + "\n"));

    /// <summary>
    /// Builds <paramref name="source"/> for nrf52840-supermini as chipsharp build does (with --keep's .elf) and runs it with
    /// the stand-in, S140 6.1.1's information structure and <paramref name="phone"/>'s script.
    /// </summary>
    private async Task<(RenodeResult Run, uint RamStart)> BuildAndRunAsync(string source, string name, double milliseconds,
        string? phone)
    {
        var dll = Path.Combine(_scratch, name, name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nrf52840-supermini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name, "out"),
            KeepIntermediates = true,
        });
        output.WriteLine(result.Memory.ToString());
        var elf = Assert.Single(result.IntermediatePaths, path => path.EndsWith(".elf", StringComparison.Ordinal));
        var ramStart = Nrf52840BleRenodeTests.RamStart(elf);
        return (await RunAsync(elf, name, milliseconds, ramStart, phone, []), ramStart);
    }

    private async Task<RenodeResult> RunAsync(string elf, string name, double milliseconds, uint ramStart, string? phone,
        IReadOnlyList<RenodeInput> inputs)
    {
        var machine = RenodeMachine.Nrf52840SuperMini.WithSoftDeviceStandIn(Nrf52840BleRenodeTests.Info(), ramStart, phone);
        var run = await RenodeRun.RunAsync(new RenodeOptions(machine, elf, milliseconds) { Inputs = inputs },
            Path.Combine(_scratch, name, "renode"));
        output.WriteLine(run.ToString());
        return run;
    }

    /// <summary>
    /// Builds <paramref name="source"/> for the PC (-t host, its stand-in) and runs it with <paramref name="script"/> as
    /// the phone's (CHIPSHARP_BLE_SCRIPT) and a trace (CHIPSHARP_BLE_TRACE): its exit code, console and trace.
    /// </summary>
    private async Task<(int ExitCode, string Text, string Trace)> RunOnThePcAsync(string source, string name, string script)
    {
        var folder = Path.Combine(_scratch, name + "-host");
        var dll = Path.Combine(folder, name + ".dll");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "host",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });
        var scriptPath = Path.Combine(folder, "phone.txt");
        var tracePath = Path.Combine(folder, "trace.txt");
        await File.WriteAllTextAsync(scriptPath, script);
        var start = new ProcessStartInfo(ProgramStore.Runnable(result.OutputPath))
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["CHIPSHARP_BLE_SCRIPT"] = scriptPath;
        start.Environment["CHIPSHARP_BLE_TRACE"] = tracePath;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"'{result.OutputPath}' did not start.");
        using var text = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(text);
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(timeout.Token);
        await copy;
        output.WriteLine(await errors);
        return (process.ExitCode, Encoding.UTF8.GetString(text.ToArray()), await File.ReadAllTextAsync(tracePath));
    }

    /// <summary>The stand-in's lines and the phone's ("phone X"), with their times, in the order of the events file.</summary>
    private static List<(double Milliseconds, string Text)> Timed(RenodeResult run) =>
    [
        .. run.Events.Where(e => e.Kind is "sd" or "phone")
            .Select(e => (e.Milliseconds, e.Kind == "phone" ? "phone " + e.Value : e.Value)),
    ];

    /// <summary>
    /// The lines the tests compare (the class's comment): without the polls that found nothing, the SoC events and
    /// sd_ble_cfg_set; each advertising buffer's address a letter, checked to be in the program's RAM.
    /// </summary>
    private static List<string> Lines(RenodeResult run, uint ramStart)
    {
        var buffers = new List<uint>();
        return
        [
            .. Timed(run).Select(line => line.Text)
                .Where(line => !line.EndsWith("-> NRF_ERROR_NOT_FOUND", StringComparison.Ordinal)
                    && !line.StartsWith("sd_evt_get ", StringComparison.Ordinal)
                    && !line.StartsWith("sd_ble_cfg_set ", StringComparison.Ordinal))
                .Select(line => BufferAddress().Replace(line, match =>
                {
                    var address = uint.Parse(match.Groups["address"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    Assert.InRange(address, ramStart, Nrf52840Build.RamEnd - 31);
                    if (!buffers.Contains(address))
                    {
                        buffers.Add(address);
                    }

                    return "at " + (char)('A' + buffers.IndexOf(address));
                })),
        ];
    }

    /// <summary>The levels <paramref name="pin"/> was driven to, each change once.</summary>
    private static List<(double Milliseconds, string State)> Levels(RenodeResult run, int pin)
    {
        var levels = new List<(double Milliseconds, string State)>();
        foreach (var (ms, _, state) in run.Pins.Where(p => p.Pin == pin && p.State is "low" or "high"))
        {
            if (levels.Count == 0 || levels[^1].State != state)
            {
                levels.Add((ms, state));
            }
        }

        return levels;
    }

    /// <summary>A buffer's address in a line of the stand-in's: "at 0x2000ABCD".</summary>
    [GeneratedRegex("at 0x(?<address>[0-9A-F]{8})")]
    private static partial Regex BufferAddress();
}
