// THE SOFTDEVICE STAND-IN IN RENODE (Bluetooth LE step 3: the nRF52840 beacon on the resident SoftDevice S140 6.1.1;
// docs/hardware/ble.md, "Step 3: the SoftDevice stand-in"). The tests below hold the stand-in and the nRF52840's BLE build
// to this; it is written before either exists. No Nordic binary is used anywhere (the owner's decision D7, and clause 4
// of S140's licence): the stand-in is ChipSharp's own, and answers the SVC calls a beacon makes as S140 6.1.1's API
// headers say the SoftDevice does (nrf_sdm.h, nrf_soc.h, ble.h, ble_gap.h of s140_nrf52_6.1.1_API, as TinyGo's bluetooth
// repository carries them: softdevice/s140_nrf52_6.1.1/).
//
// THE MACHINE. RenodeMachine.Nrf52840SuperMini.WithSoftDeviceStandIn(byte[]? info, uint ramBase) is the SuperMini with
// what its bootloader keeps below the program, as a run loads it before the program's .elf:
//   - at 0x0, an MBR of the stand-in's: its vector table is the one the core starts with (VTOR 0, as on the board: the
//     machine's VectorTable is 0, not 0x26000). Its reset goes to the program's reset handler (0x26004's word), as the
//     bootloader's jump does; each interrupt and fault goes on to the program's handler in its table at 0x26000 (the
//     forwarding the real MBR and SoftDevice do once the bootloader has set the SoftDevice's table base to 0x26000);
//     SVCall is the stand-in's own: it answers the SoftDevice's calls below.
//   - at 0x3000 (nrf_sdm.h's SOFTDEVICE_INFO_STRUCT_OFFSET 0x2000 past nrf_mbr.h's MBR_SIZE 0x1000), info's bytes, the
//     SoftDevice's information structure; the rest of 0x1000-0x26000 the stand-in's own (or erased). null: no
//     SoftDevice, the flash from 0x1000 to 0x26000 erased (0xFF), the MBR alone, as on a board whose SoftDevice a chip
//     erase removed. The bytes S140 6.1.1 has there (read from Nordic's s140_nrf52_6.1.1_softdevice.hex by the study's
//     scratchpad scripts\sdinfo.py; the offsets are nrf_sdm.h's):
//         0x00  2C FF FF FF   the structure's size, 44 bytes (SD_INFO_STRUCT_SIZE_GET reads the first byte)
//         0x04  0x51B1E5DB    the magic number: what Adafruit's bootloader compares before it reads the rest
//                             (lib/sdk11/components/libraries/bootloader_dfu/dfu_types.h: SD_MAGIC_NUMBER 0x51B1E5DB,
//                             is_sd_existed() reads SOFTDEVICE_INFO_STRUCT_ADDRESS + 4; INFO_UF2.TXT's "SoftDevice: not
//                             found" when it differs). nrf_sdm.h 6.1.1 does not name it
//         0x08  0x00026000    the SoftDevice's end, the program's first address (SD_SIZE_GET)
//         0x0C  0x00B6 FF FF  the firmware id (SD_FWID_GET, 16 bits)
//         0x10  140           the SoftDevice's id, S140 (SD_ID_GET)
//         0x14  6001001       its version, major * 1000000 + minor * 1000 + bugfix: 6.1.1 (SD_VERSION_GET)
//         0x18  20 bytes      a unique string (SD_UNIQUE_STR): the stand-in's own, zeros here (no byte of Nordic's)
//     The tests' Info(...) makes such a structure, with other values where a test needs them.
//   - ramBase: the least APP_RAM_BASE the stand-in's sd_ble_enable accepts (the RAM a real SoftDevice says it needs for
//     the settings it was given). The tests give the program's own RAM start (enough) or more (short).
//
// THE PROGRAM'S SIDE, which the tests check through the stand-in: the BLE build's start-up reads the information
// structure at 0x3000 before anything else of its own runs (and before any interrupt is on: with no SoftDevice the MBR
// forwards them into erased flash): the magic, the id 140, the version 6001001, the end 0x26000. Any of them different,
// the console says so in one line and the program stops at the failure stop (chipsharp_halt_failure), before Main and
// before any SVC:
//   Bluetooth LE needs Nordic's SoftDevice S140 6.1.1 in the flash at 0x1000-0x26000, and this board has <found>. Its
//   bootloader's drive says which one it has (INFO_UF2.TXT's "SoftDevice:" line); docs/hardware/ble.md says how to put
//   S140 6.1.1 on it, or build the program without Ble.
// where <found> is "none there" when the magic differs, else "S<id> <major>.<minor>.<bugfix> at 0x1000-0x<end>" (the end
// in upper-case hex, no leading zeros: "S140 7.3.0 at 0x1000-0x27000"). Then, at the program's first Ble.Advertise, the
// port (decision 5 of step 3; step 2's notes) calls sd_softdevice_enable with the SuperMini's 32.768 kHz crystal as the
// low-frequency clock (NRF_CLOCK_LF_SRC_XTAL, NRF_CLOCK_LF_ACCURACY_250_PPM, as TinyGo's nrf528xx.go), then
// sd_clock_hfclk_request (so that TIMER1 and UARTE0 stay on the 32 MHz crystal once the SoftDevice runs the clocks),
// then sd_ble_enable with the program's RAM start (any sd_ble_cfg_set calls go between sd_softdevice_enable and
// sd_ble_enable, which ble.h says is the only place for them); NRF_ERROR_NO_MEM from it gives one line and the failure
// stop:
//   Bluetooth LE: Nordic's SoftDevice S140 6.1.1 needs the RAM below 0x<need> for ChipSharp's settings, and the
//   program's RAM starts at 0x<start>. Make the "ramStart" of "ble" in targets/chip/nrf52840.json 0x<need> and build
//   again.
// (both as 8 upper-case hex digits). Then each Advertise: sd_ble_gap_device_name_set with the name, write access none
// (BLE_GAP_CONN_SEC_MODE_SET_NO_ACCESS: the name is the program's, no phone renames it), then
// sd_ble_gap_adv_set_configure with the advertising bytes copied into the first of the port's two static buffers in the
// program's RAM, non-connectable (BLE_GAP_ADV_TYPE_NONCONNECTABLE_NONSCANNABLE_UNDIRECTED, 0x05 in 6.x) every 100 ms
// (interval 160 * 0.625 ms), and sd_ble_gap_adv_start; again while advertising, the name, then
// sd_ble_gap_adv_set_configure with no parameters and the bytes in the other buffer (ble_gap.h: "In order to update
// advertising data while advertising, new advertising buffers must be provided"); after Ble.Stop
// (sd_ble_gap_adv_stop), the name, sd_ble_gap_adv_set_configure with parameters (either buffer), sd_ble_gap_adv_start:
// the SoftDevice is enabled once. Ble.Stop with nothing on calls nothing. The program's end calls nothing either (the
// halt turns every interrupt off, the SoftDevice's too: advertising stops with it).
//
// THE LOG. The stand-in writes one line for each SVC it answers into the run's events file (RenodeScript's, which
// RenodeRun reads into RenodeResult.Events), as the pins' watches write theirs:
//     <ms> sd <svc> <call> [arguments] -> <result>
// <ms> the virtual time in milliseconds, as the other events; "sd" the kind; <svc> the SVC's number in decimal (the
// headers' enums: 16 sd_softdevice_enable, 66 sd_clock_hfclk_request, 68 sd_clock_hfclk_is_running, 96 sd_ble_enable,
// 105 sd_ble_cfg_set, 114 sd_ble_gap_adv_set_configure, 115 sd_ble_gap_adv_start, 116 sd_ble_gap_adv_stop, 124
// sd_ble_gap_device_name_set); <result> the value it returns, by nrf_error.h's or ble_err.h's name (NRF_SUCCESS,
// NRF_ERROR_NO_MEM, NRF_ERROR_INVALID_STATE, NRF_ERROR_INVALID_ADDR, NRF_ERROR_INVALID_LENGTH,
// NRF_ERROR_SOFTDEVICE_NOT_ENABLED, NRF_ERROR_NOT_SUPPORTED, NRF_ERROR_SDM_INCORRECT_INTERRUPT_CONFIGURATION,
// BLE_ERROR_INVALID_ADV_HANDLE; another as 0x<hex>). Bytes are two upper-case hex digits, a space between two; an
// address 0x and 8 upper-case hex digits. The calls and their arguments:
//     sd_softdevice_enable lfclk <rc|xtal|synth> <ppm> ppm[ ctiv <n> temp_ctiv <n>] -> NRF_SUCCESS
//         the clock configuration p_clock_lf_cfg points at (the ppm from NRF_CLOCK_LF_ACCURACY_*'s table; ctiv for rc
//         only). NRF_ERROR_INVALID_STATE when enabled already; NRF_ERROR_SDM_INCORRECT_INTERRUPT_CONFIGURATION, with
//         " (IRQ <n>)" after it, when an enabled NVIC interrupt is one of the SoftDevice's (nrf_nvic.h's
//         __NRF_NVIC_SD_IRQS_0: POWER_CLOCK 0, RADIO 1, TIMER0 8, RTC0 11, TEMP 12, RNG 13, ECB 14, CCM_AAR 15, SWI5 25,
//         NVMC 30) or has a priority of 0, 1 or 4 (its __NRF_NVIC_SD_IRQ_PRIOS); NRF_ERROR_INVALID_ADDR for a fault
//         handler of 0
//     sd_clock_hfclk_request -> NRF_SUCCESS
//     sd_clock_hfclk_is_running -> NRF_SUCCESS, running
//     sd_ble_cfg_set 0x<cfg_id> -> NRF_SUCCESS
//     sd_ble_enable app_ram_base 0x<base> -> NRF_SUCCESS
//     sd_ble_enable app_ram_base 0x<base> -> NRF_ERROR_NO_MEM, app_ram_base 0x<ramBase>
//         base below the run's ramBase: the stand-in writes ramBase to *p_app_ram_base (on success too, as ble.h says
//         the SoftDevice does) and returns NRF_ERROR_NO_MEM. NRF_ERROR_INVALID_STATE when enabled already
//     sd_ble_gap_device_name_set write <none|open|sm <n> lv <n>> "<name>" -> NRF_SUCCESS
//         the write permission (sm 0 lv 0 is "none", 1 1 "open") and the name's bytes as UTF-8
//     sd_ble_gap_adv_set_configure handle <new|n> <parameters> data <bytes> at 0x<address>[ scan response <bytes> at
//         0x<address>] -> NRF_SUCCESS[, handle <n>]
//         handle "new" for BLE_GAP_ADV_SET_HANDLE_NOT_SET (0xFF), then ", handle 0" after the result (the handle it
//         gives). <parameters> "no params" for NULL, else the type ("non-connectable" for 0x05, "connectable" for 0x01,
//         else "type 0x<hex>"), then "every <ms> ms" (interval * 0.625), then whatever is not a plain advertiser's
//         default, each as "<field> <value>": duration, max_adv_evts, channel_mask, filter_policy, primary_phy (other
//         than 0 and 1), secondary_phy, set_id, scan_req_notification, p_peer_addr. The stand-in keeps the bytes of
//         the buffer it advertises from. NRF_ERROR_INVALID_STATE for parameters while advertising, or the buffer it
//         advertises from given again while advertising; NRF_ERROR_INVALID_ADDR for a buffer outside the program's RAM
//         (from APP_RAM_BASE to 0x20040000: ble_gap.h's "The memory shall reside in application RAM");
//         NRF_ERROR_INVALID_LENGTH for more than 31 bytes; BLE_ERROR_INVALID_ADV_HANDLE for a handle it did not give
//     sd_ble_gap_adv_start handle <n> -> NRF_SUCCESS          NRF_ERROR_INVALID_STATE while advertising
//     sd_ble_gap_adv_stop handle <n> -> NRF_SUCCESS           NRF_ERROR_INVALID_STATE while not
//     sd_unknown -> NRF_ERROR_NOT_SUPPORTED                    any other SVC (its number is the line's <svc>)
// A call of sd_ble_* before sd_softdevice_enable gets NRF_ERROR_SOFTDEVICE_NOT_ENABLED, and of sd_ble_gap_* before
// sd_ble_enable NRF_ERROR_INVALID_STATE. And at each SVC, before its own line, the stand-in compares the buffer it
// advertises from with the bytes it was given; when they differ (the port changed or reused it while the SoftDevice
// reads it), a line
//     <ms> sd 0 sd_advertising_changed <bytes now>
// The tests replace each buffer's address by a letter, A for the first one met, B for the second, after checking that
// each is in the program's RAM; they leave out the lines of sd_ble_cfg_set and sd_clock_hfclk_is_running (the port may
// make them or not) after checking where they are.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The nRF52840 SuperMini's Bluetooth LE beacon (step 3) in Renode's nRF52840, with ChipSharp's own SoftDevice stand-in
/// below the program (the formats: the comment at the top of this file): the beacon example's calls in order with its
/// advertising bytes, and its delays and LED, which show the program's interrupts reaching it through the MBR's table;
/// Stop, and Advertise after it; Advertise again while advertising, from the other buffer; a board without the
/// SoftDevice, or with another one, stopping at the start with one line and no call; the SoftDevice asking for more RAM.
/// <para>
/// Written before the stand-in and the BLE build exist, so every test is skipped (<see cref="BleNrf52840CheckTests.NotYet"/>).
/// They compile today: the stand-in's machine is reached by name (<see cref="StandIn"/>; call
/// RenodeMachine.WithSoftDeviceStandIn directly once it is there), the example by its folder. Un-skipping:
/// <c>[Fact(Skip = NotYet)]</c> becomes <c>[RenodeFact]</c>, the Renode tests' own (RenodeTools.cs), keeping
/// <c>[RunsLong]</c>; plain facts while skipped, as Renode has no theory attribute (and a whole-skipped theory of the own
/// collection's discoverer, two in a class, stops the run, as QemuTheory's do).
/// </para>
/// <para>
/// Existing assertions that change: Nrf52840ExampleTests' list of examples gains "nrf52840-ble-beacon" (its README says
/// "chipsharp build", "-t nrf52840-supermini", "chipsharp flash" and "not yet tried on a real board", as the others).
/// </para>
/// </summary>
public sealed partial class Nrf52840BleRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const string NotYet = BleNrf52840CheckTests.NotYet;

    private const int Led = 15;

    /// <summary>The magic number at 0x3004 of an S140 6.1.1 (and of every SoftDevice Adafruit's bootloader recognises).</summary>
    private const uint Magic = 0x51B1E5DB;

    /// <summary>The first 24 bytes of the information structure of S140 6.1.1, as Nordic's hex has them at 0x3000.</summary>
    private static readonly byte[] S140v611 =
    [
        0x2C, 0xFF, 0xFF, 0xFF, 0xDB, 0xE5, 0xB1, 0x51, 0x00, 0x60, 0x02, 0x00, 0xB6, 0x00, 0xFF, 0xFF, 0x8C, 0x00, 0x00, 0x00,
        0x69, 0x91, 0x5B, 0x00,
    ];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the lines a beacon's calls give (the top of this file) ---------------------------------------------------------

    private const string Enable = "sd_softdevice_enable lfclk xtal 250 ppm -> NRF_SUCCESS";

    private const string Hfclk = "sd_clock_hfclk_request -> NRF_SUCCESS";

    private const string Start = "sd_ble_gap_adv_start handle 0 -> NRF_SUCCESS";

    private const string Stop = "sd_ble_gap_adv_stop handle 0 -> NRF_SUCCESS";

    private static string BleEnable(uint ramStart) =>
        string.Create(CultureInfo.InvariantCulture, $"sd_ble_enable app_ram_base 0x{ramStart:X8} -> NRF_SUCCESS");

    private static string Name(string name) => $"sd_ble_gap_device_name_set write none \"{name}\" -> NRF_SUCCESS";

    /// <summary>The first configuration: a new set, non-connectable every 100 ms, from buffer <paramref name="buffer"/>.</summary>
    private static string Configure(string data, char buffer) =>
        $"sd_ble_gap_adv_set_configure handle new non-connectable every 100 ms data {data} at {buffer} -> NRF_SUCCESS, handle 0";

    /// <summary>The set configured again while it is not advertising (after Stop), with its parameters.</summary>
    private static string Reconfigure(string data, char buffer) =>
        $"sd_ble_gap_adv_set_configure handle 0 non-connectable every 100 ms data {data} at {buffer} -> NRF_SUCCESS";

    /// <summary>New data while advertising: no parameters, the other buffer.</summary>
    private static string Update(string data, char buffer) =>
        $"sd_ble_gap_adv_set_configure handle 0 no params data {data} at {buffer} -> NRF_SUCCESS";

    /// <summary>
    /// The beacon example (examples/nrf52840-ble-beacon, step 3's; the owner's first board run): its Program.cs is
    /// <code>
    /// using System;
    /// using ChipSharp.Hardware;
    ///
    /// // A Bluetooth LE beacon: nRF Connect's scan lists "ChipSharp", with manufacturer data FF FF (the company id the
    /// // Bluetooth SIG keeps for tests) and a count that goes up once a second; the LED (P0.15) toggles with each.
    /// const int Led = 15;
    /// Console.WriteLine("ChipSharp beacon: look for \"ChipSharp\" in nRF Connect's scan");
    /// Pin.Output(Led);
    /// Span&lt;byte&gt; data = stackalloc byte[] { 0xFF, 0xFF, 0 };
    /// while (true)
    /// {
    ///     Ble.Advertise("ChipSharp", data);
    ///     Pin.Toggle(Led);
    ///     Timing.DelayMilliseconds(1000);
    ///     data[2]++;
    /// }
    /// </code>
    /// In 2.6 s: the start-up's check passes, the SoftDevice is enabled with the crystal, the name and the bytes with
    /// count 0 are configured and advertised, then count 1 from the other buffer a second later and count 2 from the first
    /// again; the delays (TIMER1's interrupt, through the MBR's table) and the LED keep their second.
    /// </summary>
    [Fact(Skip = NotYet)]
    [RunsLong]
    public async Task The_beacon_example_enables_the_SoftDevice_and_advertises_its_count_each_second_from_two_buffers()
    {
        Assert.Equal(S140v611, Info()[..24]);
        var built = await Nrf52840ExampleTests.BuildAsync("nrf52840-ble-beacon", _scratch, keepElf: true);
        output.WriteLine(built.ToString());
        var ramStart = RamStart(built.Elf!);
        var run = await RunInRenodeAsync(built.Elf!, "example", 2600, Info(), ramStart);

        Assert.Equal("ChipSharp beacon: look for \"ChipSharp\" in nRF Connect's scan\r\n", run.Text());
        Assert.Equal(RenodeStop.TimeUp, run.Stop);
        Assert.Equal(
        [
            Enable, Hfclk, BleEnable(ramStart),
            Name("ChipSharp"), Configure(Ad("ChipSharp", 0xFF, 0xFF, 0x00), 'A'), Start,
            Name("ChipSharp"), Update(Ad("ChipSharp", 0xFF, 0xFF, 0x01), 'B'),
            Name("ChipSharp"), Update(Ad("ChipSharp", 0xFF, 0xFF, 0x02), 'A'),
        ], Calls(run, ramStart));
        Assert.Equal("02 01 06 0A 09 43 68 69 70 53 68 61 72 70 04 FF FF FF 00", Ad("ChipSharp", 0xFF, 0xFF, 0x00));

        // a second between the configurations: the delay's alarm (TIMER1, IRQ 9) reached the program through the MBR's table
        var configured = Timed(run).Where(call => call.Call.StartsWith("sd_ble_gap_adv_set_configure", StringComparison.Ordinal))
            .Select(call => call.Milliseconds).ToList();
        Assert.Equal(3, configured.Count);
        Assert.InRange(configured[0], 0, 50);
        Assert.InRange(configured[1] - configured[0], 999.9, 1002);
        Assert.InRange(configured[2] - configured[1], 999.9, 1002);
        Assert.Equal(["low", "high", "low", "high"], Levels(run, Led).Select(level => level.State));
    }

    [Fact(Skip = NotYet)]
    [RunsLong]
    public async Task Stop_stops_advertising_and_Advertise_after_it_advertises_again_with_the_SoftDevice_enabled_once()
    {
        var (run, ramStart) = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Ble.Stop();                       // nothing is on: no call
                    Console.WriteLine("first");
                    Ble.Advertise("ChipSharp");
                    Timing.DelayMilliseconds(100);
                    Ble.Stop();
                    Ble.Stop();                       // again: nothing
                    Console.WriteLine("stopped");
                    Timing.DelayMilliseconds(100);
                    Ble.Advertise("Again");           // the same set, configured with its parameters, started again
                    Console.WriteLine("again");
                }
            }
            """, "Stop", 500);

        Assert.Equal("first\r\nstopped\r\nagain\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
        var calls = Calls(run, ramStart);
        Assert.Equal(
        [
            Enable, Hfclk, BleEnable(ramStart), Name("ChipSharp"), Configure(Ad("ChipSharp"), 'A'), Start, Stop, Name("Again"),
        ], calls.Take(8));
        Assert.Contains(calls[8], (string[])[Reconfigure(Ad("Again"), 'A'), Reconfigure(Ad("Again"), 'B')]);
        Assert.Equal([Start], calls.Skip(9)); // and nothing at the program's end

        var timed = Timed(run);
        var started = timed.First(call => call.Call == Start).Milliseconds;
        Assert.InRange(timed.Single(call => call.Call == Stop).Milliseconds - started, 99.9, 101);
    }

    [Fact(Skip = NotYet)]
    [RunsLong]
    public async Task Advertise_again_while_advertising_updates_the_data_from_the_other_buffer_each_time()
    {
        var (run, ramStart) = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Span<byte> data = stackalloc byte[] { 0xFF, 0xFF, 0x01 };
                    Ble.Advertise("ChipSharp", data);
                    data[2] = 0x02;                   // lent for the call: the SoftDevice still sends 01 until the next one
                    Timing.DelayMilliseconds(10);
                    Ble.Advertise("ChipSharp", data);
                    data[2] = 0x03;
                    Timing.DelayMilliseconds(10);
                    Ble.Advertise("Other", data);
                    Timing.DelayMilliseconds(10);
                    Ble.Advertise("xxxxxxxxxxxxxxxxxxxxxxxxxx"); // the longest name: 31 bytes of advertising data
                    Timing.DelayMilliseconds(10);
                    Console.WriteLine("done");
                }
            }
            """, "Update", 500);

        Assert.Equal("done\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
        // two buffers in turn, never the one the SoftDevice reads, and the bytes it reads never changed under it (no
        // sd_advertising_changed line)
        Assert.Equal(
        [
            Enable, Hfclk, BleEnable(ramStart),
            Name("ChipSharp"), Configure(Ad("ChipSharp", 0xFF, 0xFF, 0x01), 'A'), Start,
            Name("ChipSharp"), Update(Ad("ChipSharp", 0xFF, 0xFF, 0x02), 'B'),
            Name("Other"), Update(Ad("Other", 0xFF, 0xFF, 0x03), 'A'),
            Name(new string('x', 26)), Update(Ad(new string('x', 26)), 'B'),
        ], Calls(run, ramStart));
        Assert.Equal(31, Ad(new string('x', 26)).Split(' ').Length);
    }

    /// <summary>
    /// Decision 4 of step 3: the runtime checks the SoftDevice itself at the start, so that nobody has to by hand. With
    /// none at 0x1000 (the flash erased, or a structure without the magic), the console's one line, before Main (which
    /// would print first), and the failure stop; no SVC at all.
    /// </summary>
    [Fact(Skip = NotYet)]
    [RunsLong]
    public async Task A_board_without_the_SoftDevice_stops_at_the_start_saying_so_before_any_SoftDevice_call()
    {
        foreach (var (info, name) in (ValueTuple<byte[]?, string>[])[(null, "erased"), (Info(magic: 0x00000000), "no-magic")])
        {
            var (run, _) = await BuildAndRunWithAsync(Before, name, 300, info);

            Assert.Equal(SoftDeviceMessage("none there"), run.Text());
            Assert.Equal(RenodeStop.Failed, run.Stop);
            Assert.Equal("chipsharp_halt_failure", run.StoppedIn);
            Assert.DoesNotContain(run.Events, e => e.Kind == "sd");
        }
    }

    [Fact(Skip = NotYet)]
    [RunsLong]
    public async Task A_board_with_another_SoftDevice_stops_at_the_start_naming_what_it_has()
    {
        // S140 7.3.0 (Adafruit's newer nRF52840 builds; it ends at 0x27000, over the program), and S132 6.1.1 (the nRF52832's)
        foreach (var (info, name, found) in (ValueTuple<byte[], string, string>[])
            [
                (Info(version: 7003000, end: 0x27000), "s140v7", "S140 7.3.0 at 0x1000-0x27000"),
                (Info(id: 132), "s132", "S132 6.1.1 at 0x1000-0x26000"),
            ])
        {
            var (run, _) = await BuildAndRunWithAsync(Before, name, 300, info);

            Assert.Equal(SoftDeviceMessage(found), run.Text());
            Assert.Equal(RenodeStop.Failed, run.Stop);
            Assert.DoesNotContain(run.Events, e => e.Kind == "sd");
        }
    }

    /// <summary>
    /// sd_ble_enable short of RAM (the study's step 3: "printing the RAM base it wants when short"): the RAM base it asks
    /// for, where the program's starts, which setting to change; nothing more of the SoftDevice's, and the failure stop.
    /// </summary>
    [Fact(Skip = NotYet)]
    [RunsLong]
    public async Task When_the_SoftDevice_needs_more_RAM_the_program_stops_saying_where_its_RAM_has_to_start()
    {
        var (run, ramStart) = await BuildAndRunAsync(Before, "ram", 300, start => start + 0xA10);
        var need = ramStart + 0xA10;

        Assert.Equal("Main ran\r\n" + string.Create(CultureInfo.InvariantCulture,
            $"Bluetooth LE: Nordic's SoftDevice S140 6.1.1 needs the RAM below 0x{need:X8} for ChipSharp's settings, and the " +
            $"program's RAM starts at 0x{ramStart:X8}. Make the \"ramStart\" of \"ble\" in targets/chip/nrf52840.json " +
            $"0x{need:X8} and build again.\r\n"), run.Text());
        Assert.Equal(RenodeStop.Failed, run.Stop);
        Assert.Equal(
        [
            Enable, Hfclk,
            string.Create(CultureInfo.InvariantCulture,
                $"sd_ble_enable app_ram_base 0x{ramStart:X8} -> NRF_ERROR_NO_MEM, app_ram_base 0x{need:X8}"),
        ], Calls(run, ramStart));
    }

    /// <summary>A program that prints, then advertises: what runs of it says how far it got.</summary>
    private const string Before = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Console.WriteLine("Main ran");
                Ble.Advertise("ChipSharp");
                Console.WriteLine("advertising");
            }
        }
        """;

    /// <summary>The console's line for a board without S140 6.1.1 at 0x1000 (the top of this file).</summary>
    private static string SoftDeviceMessage(string found) =>
        $"Bluetooth LE needs Nordic's SoftDevice S140 6.1.1 in the flash at 0x1000-0x26000, and this board has {found}. Its " +
        "bootloader's drive says which one it has (INFO_UF2.TXT's \"SoftDevice:\" line); docs/hardware/ble.md says how to put " +
        "S140 6.1.1 on it, or build the program without Ble.\r\n";

    /// <summary>
    /// A SoftDevice information structure (the top of this file): S140 6.1.1's, with the values given instead; the unique
    /// string zeros.
    /// </summary>
    private static byte[] Info(uint magic = Magic, uint id = 140, uint version = 6001001, uint end = 0x26000)
    {
        var info = new byte[0x2C];
        info[0] = 0x2C;
        info[1] = info[2] = info[3] = 0xFF;
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(0x04), magic);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(0x08), end);
        BinaryPrimitives.WriteUInt16LittleEndian(info.AsSpan(0x0C), 0x00B6);
        info[0x0E] = info[0x0F] = 0xFF;
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(0x10), id);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(0x14), version);
        return info;
    }

    /// <summary>
    /// The advertising data of a beacon (chipsharp_ble.c's builder): the flags, the complete local name, and manufacturer
    /// data when there is any, as the log writes bytes.
    /// </summary>
    private static string Ad(string name, params byte[] data)
    {
        var text = Encoding.UTF8.GetBytes(name);
        byte[] bytes =
        [
            0x02, 0x01, 0x06, (byte)(text.Length + 1), 0x09, .. text,
            .. data.Length > 0 ? (byte[])[(byte)(data.Length + 1), 0xFF, .. data] : [],
        ];
        return string.Join(' ', bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The SuperMini with the SoftDevice stand-in below the program (the top of this file): reached by name, as it is step
    /// 3's to write; call RenodeMachine.WithSoftDeviceStandIn(info, ramBase) once it is there.
    /// </summary>
    private static RenodeMachine StandIn(byte[]? info, uint ramBase)
    {
        var with = typeof(RenodeMachine).GetMethod("WithSoftDeviceStandIn", [typeof(byte[]), typeof(uint)])
            ?? throw new InvalidOperationException("RenodeMachine.WithSoftDeviceStandIn(byte[]? info, uint ramBase) is not " +
                "written yet: Bluetooth LE step 3's (tests/ChipSharp.Tests/Renode/Nrf52840BleRenodeTests.cs, its first comment).");
        return (RenodeMachine)with.Invoke(RenodeMachine.Nrf52840SuperMini, [info, ramBase])!;
    }

    /// <summary>
    /// Builds <paramref name="source"/> for nrf52840-supermini as chipsharp build does (with --keep's .elf) and runs it with
    /// the stand-in and S140 6.1.1's structure; the stand-in's ramBase the program's RAM start, or
    /// <paramref name="ramBase"/> of it.
    /// </summary>
    private Task<(RenodeResult Run, uint RamStart)> BuildAndRunAsync(string source, string name, double milliseconds,
        Func<uint, uint>? ramBase = null) =>
        BuildAndRunWithAsync(source, name, milliseconds, Info(), ramBase);

    /// <summary>The same with <paramref name="info"/> at 0x3000 (null: no SoftDevice, its flash erased).</summary>
    private async Task<(RenodeResult Run, uint RamStart)> BuildAndRunWithAsync(string source, string name, double milliseconds,
        byte[]? info, Func<uint, uint>? ramBase = null)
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
        var ramStart = RamStart(elf);
        var run = await RunInRenodeAsync(elf, name, milliseconds, info, ramBase?.Invoke(ramStart) ?? ramStart);
        return (run, ramStart);
    }

    private async Task<RenodeResult> RunInRenodeAsync(string elf, string name, double milliseconds, byte[]? info, uint ramBase)
    {
        var run = await RenodeRun.RunAsync(new RenodeOptions(StandIn(info, ramBase), elf, milliseconds),
            Path.Combine(_scratch, name, "renode"));
        output.WriteLine(run.ToString());
        return run;
    }

    /// <summary>Where the program's RAM starts: its .data's first address (the BLE build's "ble.ramStart").</summary>
    private static uint RamStart(string elf) => ElfFile.Read(elf).Symbols[LinkerScript.DataStart];

    /// <summary>The stand-in's lines, with their times, as the events file has them.</summary>
    private static List<(double Milliseconds, string Call)> Timed(RenodeResult run) =>
        [.. run.Events.Where(e => e.Kind == "sd").Select(e => (e.Milliseconds, e.Value))];

    /// <summary>
    /// The stand-in's lines as the tests compare them: each buffer's address a letter (A the first met, B the second),
    /// checked to be in the program's RAM; without sd_ble_cfg_set's lines (checked to be between sd_softdevice_enable's
    /// and sd_ble_enable's) and sd_clock_hfclk_is_running's (checked to be after sd_clock_hfclk_request's).
    /// </summary>
    private static List<string> Calls(RenodeResult run, uint ramStart)
    {
        var buffers = new List<uint>();
        var lines = Timed(run).Select(call => BufferAddress().Replace(call.Call, match =>
        {
            var address = uint.Parse(match.Groups["address"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            Assert.InRange(address, ramStart, Nrf52840Build.RamEnd - 31);
            if (!buffers.Contains(address))
            {
                buffers.Add(address);
            }

            return "at " + (char)('A' + buffers.IndexOf(address));
        })).ToList();
        Assert.True(buffers.Count <= 2, $"{buffers.Count} advertising buffers: {string.Join(", ", lines)}");

        int Index(string start) => lines.FindIndex(line => line.StartsWith(start, StringComparison.Ordinal));
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].StartsWith("sd_ble_cfg_set ", StringComparison.Ordinal))
            {
                Assert.InRange(i, Index("sd_softdevice_enable ") + 1, Index("sd_ble_enable ") - 1);
            }
            else if (lines[i].StartsWith("sd_clock_hfclk_is_running ", StringComparison.Ordinal))
            {
                Assert.InRange(i, Index("sd_clock_hfclk_request ") + 1, lines.Count);
            }
        }

        return [.. lines.Where(line => !line.StartsWith("sd_ble_cfg_set ", StringComparison.Ordinal)
            && !line.StartsWith("sd_clock_hfclk_is_running ", StringComparison.Ordinal))];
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
