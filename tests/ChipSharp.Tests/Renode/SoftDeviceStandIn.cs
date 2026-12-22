using System.Diagnostics;
using System.Globalization;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// ChipSharp's own stand-in for what the nRF52840 SuperMini's bootloader keeps below the program, Nordic's MBR at 0x0 and
/// the SoftDevice S140 6.1.1 at 0x1000-0x26000, in Renode (Bluetooth LE step 3; the owner's decision D7: no Nordic binary
/// in the tests or the repository, clause 4 of S140's licence: "must only be used with a Nordic Semiconductor ASA
/// integrated circuit"). Its specification is the first comment of Nrf52840BleRenodeTests.cs (the machine, the log's
/// format, the API rules it enforces); <see cref="RenodeMachine.WithSoftDeviceStandIn"/> puts it under a run. Its parts:
/// <list type="bullet">
/// <item><b>An MBR</b> of a few instructions (<see cref="MbrSource"/>, assembled by the LLVM the build has, cached for the
/// test run): its vector table at 0x0, which the core starts with (the machine's VTOR is 0, as on the board); its reset
/// takes the program's stack pointer and reset handler from 0x26000 and 0x26004, as the bootloader's jump to the program
/// does (Adafruit's bootloader_util_app_start); every other exception goes on to the program's handler in its table at
/// 0x26000 (the exception's number from IPSR, the handler from the table: the forwarding Nordic's MBR and SoftDevice do
/// once the bootloader has set the SoftDevice's table base to 0x26000), or, with no SoftDevice, into the erased flash at
/// 0x1000, as Nordic's MBR forwards to the SoftDevice's table there; and SVCall is its own: it writes the address of the
/// caller's stacked registers (from MSP or PSP, as EXC_RETURN's bit 2 says) into a mailbox, then returns.</item>
/// <item><b>The mailbox</b>: a word of plain memory at <see cref="Mailbox"/> (an ArrayMemory in the overlay, where the
/// nRF52840 has nothing: its peripherals end with SPIM3 at 0x4002F000), so that the write goes through Renode's system bus
/// and the run's script sees it (AddWatchpointHook, as the pins' watches do).</item>
/// <item><b>The SVC handler</b>, in the run's Python (<see cref="Script"/>, IronPython 2.7 in Renode's monitor): at the
/// mailbox's write, before the MBR's return, it reads the caller's r0-r3 and stacked PC from the frame, the SVC's number
/// from the instruction before that PC (SVC's imm8), answers the call as S140 6.1.1's headers say the SoftDevice does
/// (enforcing the API's rules the test file lists), writes the result into the frame's r0 (and what the call gives back
/// through its pointers), and writes the call's line into the run's events file: <c>&lt;ms&gt; sd &lt;svc&gt; &lt;call&gt;
/// [arguments] -&gt; &lt;result&gt;</c>.</item>
/// <item><b>The SoftDevice's information structure</b> at 0x3000 (the test's bytes), the rest of 0x1000-0x26000 erased
/// (0xFF): <see cref="WriteImage"/>, which the run loads at 0x0 before the program's .elf (sysbus LoadBinary).</item>
/// <item><b>The failure stop</b>: a hook at chipsharp_halt_failure writes <c>stop 0 chipsharp_halt_failure</c> into the
/// events, which <see cref="RenodeRun"/> takes as where the program stopped, as a debugger stops at the stop's BKPT
/// (Renode is none: it turns the BKPT into a HardFault, which with no SoftDevice the MBR forwards into the erased flash).</item>
/// <item><b>The GATT server and its events</b> (Bluetooth LE step 4; the specification: the comment on
/// <see cref="SvcScript"/>): the GATT table the program adds (sd_ble_uuid_vs_add, sd_ble_gatts_service_add,
/// sd_ble_gatts_characteristic_add, with the handles it gives), the values (sd_ble_gatts_value_set), the notifications
/// (sd_ble_gatts_hvx, one queued, sent a connection interval later), and the events of a phone that
/// <see cref="Phone"/>'s script plays: each queued and SWI2 (nrf_soc.h's SD_EVT_IRQn) made pending, as the SoftDevice does,
/// for the program to take with sd_ble_evt_get, and the requests it must answer (the system attributes, the ATT MTU, the
/// PHY, the data length, pairing, memory for a long write) checked when it answers.</item>
/// <item><b>What the SoftDevice keeps of the chip</b> (Bluetooth LE step 5; the specification: the comment on
/// <see cref="SvcScript"/>): the flash through sd_flash_write and sd_flash_page_erase (done at once before
/// sd_softdevice_enable, later with their SoC event after it), TEMP through sd_temp_get, POWER's USB events and status
/// through sd_power_usb*, GPREGRET through sd_power_gpregret_*; VBUS, a failing flash operation and the die's temperature
/// from the script; and plain memory where USBD is, whose ENABLE and USBPULLUP writes the run logs.</item>
/// </list>
/// What it is not: a radio. Nothing is sent over the air; the phone is a script.
/// </summary>
/// <param name="Info">The bytes at 0x3000 (the SoftDevice's information structure); null for none, the flash erased.</param>
/// <param name="RamBase">The least APP_RAM_BASE its sd_ble_enable accepts.</param>
internal sealed record SoftDeviceStandIn(byte[]? Info, uint RamBase)
{
    /// <summary>
    /// The phone's script (Bluetooth LE step 4), null for no phone: a step a line, <c>&lt;ms&gt; &lt;step&gt;
    /// [arguments]</c>, its time in milliseconds of virtual time, as the PC stand-in's CHIPSHARP_BLE_SCRIPT has them
    /// (connect, disconnect, subscribe &lt;uuid&gt;, unsubscribe &lt;uuid&gt;, write &lt;uuid&gt; [bytes], read
    /// &lt;uuid&gt;, end; docs/hardware/ble.md), so that one script runs on both, and the SoftDevice's own requests besides
    /// (mtu &lt;n&gt;, phy &lt;1m|2m|coded&gt;, datalength &lt;octets&gt;, pair, prepare &lt;uuid&gt;, timeout), and since step 5
    /// the chip's side (vbus &lt;on|off&gt;, flash error, temperature &lt;celsius&gt;), and the USB console's PC (touch
    /// &lt;baud&gt;: the port opened at that speed and closed). A line that is not a step stops the
    /// run's script with a Python exception that names it.
    /// </summary>
    public string? Phone { get; init; }

    /// <summary>Where the MBR writes the address of an SVC's stacked registers: plain memory nothing of the nRF52840's uses.</summary>
    public const uint Mailbox = 0x4003F000;

    /// <summary>The program's vector table and first address: the SoftDevice's end, 0x26000.</summary>
    public const uint Program = 0x26000;

    /// <summary>Where the SoftDevice's table is, past the MBR: the MBR forwards there when there is no SoftDevice (the flash erased).</summary>
    public const uint SoftDeviceBase = 0x1000;

    /// <summary>The information structure's address (nrf_sdm.h's SOFTDEVICE_INFO_STRUCT_OFFSET 0x2000 + nrf_mbr.h's MBR_SIZE 0x1000).</summary>
    public const uint InfoAddress = 0x3000;

    /// <summary>The offset of the word in the MBR that says where it forwards the exceptions (<see cref="MbrSource"/>'s forward_base).</summary>
    private const int ForwardBase = 0x100;

    /// <summary>
    /// The overlay's addition: the mailbox, a page of plain memory on the system bus; and a page of plain memory where USBD
    /// is (0x40027000), which Renode's nRF52840 does not have, so that the run sees the USB console's driver write it.
    /// </summary>
    public const string Overlay = """
        softDeviceStandIn: Memory.ArrayMemory @ sysbus 0x4003F000
            size: 0x1000

        usbdStandIn: Memory.ArrayMemory @ sysbus 0x40027000
            size: 0x1000
        """;

    /// <summary>
    /// The MBR, in Thumb-2 assembly (ARMv7-M ARM: B1.5.2 the vector table, B1.5.6 the exception entry's frame, B1.5.8
    /// EXC_RETURN, A7.7 the instructions), at fixed offsets so that it needs no linking: the vector table (64 entries, the
    /// core's 16 and the nRF52840's 48), the forwarding base at 0x100, the reset at 0x110, the SVCall handler at 0x130, the
    /// forwarding at 0x150.
    /// </summary>
    public const string MbrSource = """
            .syntax unified
            .cpu cortex-m4
            .thumb
            .text
            .equ RESET, 0x110
            .equ SVCALL, 0x130
            .equ FORWARD, 0x150
        vectors:
            .word 0x20001000          @ 0: the MBR's own stack (it uses none); the reset takes the program's
            .word RESET + 1           @ 1: reset
            .rept 9                   @ 2-10: NMI, HardFault, MemManage, BusFault, UsageFault and the reserved four
            .word FORWARD + 1
            .endr
            .word SVCALL + 1          @ 11: SVCall, the stand-in's own
            .rept 52                  @ 12-15 and the 48 interrupts
            .word FORWARD + 1
            .endr

            .org 0x100
        forward_base:
            .word 0x00026000          @ the table the exceptions go on to: the program's, or 0x1000 with no SoftDevice

            .org RESET                @ as the bootloader starts the program: its stack pointer, then its reset handler
            movw r1, #0x6000
            movt r1, #0x0002
            ldr r0, [r1]
            msr msp, r0
            ldr r0, [r1, #4]
            bx r0

            .org SVCALL               @ the caller's stacked r0-r3, r12, lr, pc, xpsr: where they are, to the mailbox
            tst lr, #4
            ite eq
            mrseq r0, msp
            mrsne r0, psp
            movw r1, #0xF000
            movt r1, #0x4003
            str r0, [r1]              @ the run's script answers the call here, into the frame's r0
            bx lr

            .org FORWARD              @ any other exception: the handler of its number in the table forward_base says
            mrs r0, ipsr
            ldr r1, forward_base
            ldr r0, [r1, r0, lsl #2]
            bx r0
        """;

    private static readonly Lazy<byte[]> Mbr = new(Assemble);

    /// <summary>
    /// The flash below the program, 0x0-0x26000, written to <paramref name="folder"/>: the MBR at 0x0, its forwarding base
    /// the program's table (or 0x1000 with no SoftDevice), the information structure at 0x3000, the rest erased (0xFF).
    /// </summary>
    public string WriteImage(string folder)
    {
        var image = new byte[Program];
        Array.Fill(image, (byte)0xFF);
        var mbr = Mbr.Value;
        mbr.CopyTo(image, 0);
        BitConverter.TryWriteBytes(image.AsSpan(ForwardBase), Info is null ? SoftDeviceBase : Program);
        Info?.CopyTo(image, (int)InfoAddress);
        var path = Path.Combine(folder, "softdevice-stand-in.bin");
        File.WriteAllBytes(path, image);
        return path;
    }

    /// <summary>
    /// The run's Python for the stand-in (after <see cref="RenodeScript.Common"/>): its state, the calls, the hook, the
    /// phone's steps (<see cref="Phone"/>'s lines as a Python list of strings).
    /// </summary>
    public string Script() => SvcScript.Replace("RAM_BASE", string.Create(CultureInfo.InvariantCulture, $"0x{RamBase:X8}"),
        StringComparison.Ordinal).Replace("MAILBOX", string.Create(CultureInfo.InvariantCulture, $"0x{Mailbox:X8}"),
        StringComparison.Ordinal).Replace("PHONE_SCRIPT", PhoneLines(), StringComparison.Ordinal);

    /// <summary><see cref="Phone"/>'s lines as a Python list of string literals (its byte order mark dropped).</summary>
    private string PhoneLines()
    {
        var lines = (Phone ?? "").TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        return "[" + string.Join(", ", lines.Select(line => "'" + line.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal) + "'")) + "]";
    }

    /// <summary>The MBR's bytes: <see cref="MbrSource"/> assembled by clang, its .text alone (llvm-objcopy).</summary>
    private static byte[] Assemble()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "softdevice-stand-in-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var source = Path.Combine(folder, "mbr.S");
            var obj = Path.Combine(folder, "mbr.o");
            var bin = Path.Combine(folder, "mbr.bin");
            File.WriteAllText(source, MbrSource.ReplaceLineEndings("\n") + "\n");
            Run("clang", "--target=thumbv7em-none-eabi", "-mcpu=cortex-m4", "-c", source, "-o", obj);
            Run("llvm-objcopy", "-O", "binary", "--only-section=.text", obj, bin);
            var bytes = File.ReadAllBytes(bin);
            Assert.True(bytes.Length is > 0x150 and < 0x1000, $"the stand-in's MBR is {bytes.Length} bytes");
            return bytes;
        }
        finally
        {
            Support.Scratch.Delete(folder);
        }
    }

    private static void Run(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(PicoTools.LlvmTool(tool))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{tool}: {errors.Result}");
    }

    /// <summary>
    /// The SVC handler (the specification of step 3's calls: Nrf52840BleRenodeTests.cs's first comment) and, for Bluetooth
    /// LE step 4, the GATT server and the phone. The values are S140 6.1.1's API headers': the SVC numbers (nrf_sdm.h
    /// SDM_SVC_BASE 0x10; nrf_soc.h SOC_SVC_BASE_NOT_AVAILABLE 0x2C; ble_ranges.h BLE_SVC_BASE 0x60, BLE_GAP_SVC_BASE 0x6C,
    /// BLE_GATTS_SVC_BASE 0xA8), the results (nrf_error.h, nrf_error_sdm.h, ble_err.h), the structures read and written
    /// (nrf_sdm.h nrf_clock_lf_cfg_t and NRF_CLOCK_LF_ACCURACY_*; ble_types.h ble_data_t, ble_uuid_t, ble_uuid128_t;
    /// ble_gap.h ble_gap_adv_data_t, ble_gap_adv_params_t, ble_gap_conn_sec_mode_t, BLE_GAP_ADV_TYPE_*, ble_gap_phys_t;
    /// ble_gatts.h ble_gatts_char_md_t, ble_gatts_attr_t, ble_gatts_attr_md_t, ble_gatts_char_handles_t,
    /// ble_gatts_value_t, ble_gatts_hvx_params_t; ble.h ble_evt_t and its events), the interrupts and priority levels the
    /// SoftDevice keeps (nrf_nvic.h __NRF_NVIC_SD_IRQS_0, __NRF_NVIC_SD_IRQ_PRIOS), the RAM's end (the nRF52840's 256 KB
    /// from 0x20000000). RAM_BASE, MAILBOX and PHONE_SCRIPT are replaced by the run's.
    /// <para>
    /// STEP 4'S CALLS. Each writes one line into the events, as step 3's do (<c>&lt;ms&gt; sd &lt;svc&gt; &lt;call&gt;
    /// [arguments] -&gt; &lt;result&gt;[, what it gives back]</c>), the SVC's number in decimal. New results named:
    /// NRF_ERROR_NOT_FOUND, NRF_ERROR_INVALID_PARAM, NRF_ERROR_DATA_SIZE, NRF_ERROR_CONN_COUNT, NRF_ERROR_RESOURCES,
    /// BLE_ERROR_INVALID_CONN_HANDLE, BLE_ERROR_INVALID_ATTR_HANDLE, BLE_ERROR_GATTS_SYS_ATTR_MISSING. A UUID is written as
    /// Ble.Characteristic takes it, upper case: "180F", or "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001" (a base's with its
    /// 16-bit part); a permission (ble_gap_conn_sec_mode_t) "open" (sm 1 lv 1), "none" (0 0) or "sm &lt;n&gt; lv &lt;n&gt;";
    /// bytes as step 3's, "none" for no bytes. The GAP's, the GATT server's and the BLE stack's own calls but sd_ble_enable
    /// and sd_ble_cfg_set get NRF_ERROR_INVALID_STATE before sd_ble_enable (step 3's rule, widened to 97, 98 and 102).
    /// <list type="bullet">
    /// <item><c>75 sd_evt_get -&gt; NRF_SUCCESS, NRF_EVT_HFCLKSTARTED</c>, or <c>-&gt; NRF_ERROR_NOT_FOUND</c>: the SoC's
    /// events; sd_clock_hfclk_request queues NRF_EVT_HFCLKSTARTED (the crystal runs already) and makes SWI2 pending.</item>
    /// <item><c>97 sd_ble_evt_get -&gt; NRF_SUCCESS, &lt;event&gt;</c> (below), <c>-&gt; NRF_ERROR_NOT_FOUND</c> when none
    /// waits, <c>-&gt; NRF_ERROR_DATA_SIZE, &lt;n&gt; bytes</c> when *p_len is less than the event (*p_len set to its
    /// length, the event kept), NRF_ERROR_INVALID_ADDR for a buffer of 0 or not 4-byte aligned (BLE_EVT_PTR_ALIGNMENT).</item>
    /// <item><c>98 sd_ble_uuid_vs_add &lt;uuid as given&gt; -&gt; NRF_SUCCESS, type &lt;n&gt;</c>: a base is the UUID but its
    /// bytes 12 and 13; the first base type 2, the same base again the same type; an 11th base NRF_ERROR_NO_MEM
    /// (BLE_UUID_VS_COUNT_DEFAULT 10).</item>
    /// <item><c>168 sd_ble_gatts_service_add primary &lt;uuid&gt; -&gt; NRF_SUCCESS, handle &lt;h&gt;</c>: the handles from
    /// 12 on (the stand-in's choice), one for the service; a UUID type it did not give, or a type other than primary (1)
    /// and secondary (2), NRF_ERROR_INVALID_PARAM.</item>
    /// <item><c>170 sd_ble_gatts_characteristic_add service &lt;h&gt; &lt;uuid&gt; &lt;properties&gt; read &lt;perm&gt; write
    /// &lt;perm&gt; &lt;stack|user&gt; max &lt;n&gt;[ vlen] value &lt;bytes&gt;[ cccd open|cccd default|cccd read &lt;perm&gt;
    /// write &lt;perm&gt; &lt;vloc&gt;] -&gt; NRF_SUCCESS, handles &lt;value&gt; &lt;cccd|-&gt;</c>: the properties
    /// (ble_gatt_char_props_t's bits) by name, comma-separated: broadcast, read, write_wo_resp, write, notify, indicate,
    /// auth_signed_wr; the value's metadata; its first bytes (init_len of p_value); the CCCD's metadata when it notifies or
    /// indicates. Handles: the declaration, the value (one more), the CCCD (one more again) when it notifies. Refused with
    /// NRF_ERROR_INVALID_PARAM: a service that is not the last added ("only sequential population"), a UUID type it did
    /// not give, a value location other than stack or user, max_len over 512 or init_len over max_len, a CCCD whose value
    /// is not the SoftDevice's (vloc stack); NRF_ERROR_INVALID_ADDR: a null pointer, a user value outside the program's
    /// RAM.</item>
    /// <item><c>172 sd_ble_gatts_value_set conn none handle &lt;h&gt; &lt;bytes&gt;[ offset &lt;n&gt;] -&gt; NRF_SUCCESS</c>
    /// ("conn none" for BLE_CONN_HANDLE_INVALID): the value a phone reads from now on. NRF_ERROR_NOT_FOUND for a handle that
    /// is no characteristic's value, NRF_ERROR_DATA_SIZE past its max_len.</item>
    /// <item><c>174 sd_ble_gatts_hvx conn 0 handle &lt;h&gt; notify &lt;bytes&gt; -&gt; NRF_SUCCESS</c>: queued, the value
    /// set, sent a connection interval (7.5 ms) later, when the phone's line <c>phone 0 notified &lt;uuid&gt; &lt;bytes&gt;</c>
    /// and BLE_GATTS_EVT_HVN_TX_COMPLETE (count 1) come. One notification is queued at a time
    /// (BLE_GATTS_HVN_TX_QUEUE_SIZE_DEFAULT): another before it is sent gets NRF_ERROR_RESOURCES. Refused:
    /// BLE_ERROR_INVALID_CONN_HANDLE with no phone or another handle; BLE_ERROR_INVALID_ATTR_HANDLE for a handle that is
    /// no characteristic's value; BLE_ERROR_GATTS_SYS_ATTR_MISSING before sd_ble_gatts_sys_attr_set; NRF_ERROR_INVALID_STATE
    /// when the phone's CCCD has notifications off, for an indication, or while the link is being dropped.</item>
    /// <item><c>177 sd_ble_gatts_sys_attr_set conn 0 null flags 0 -&gt; NRF_SUCCESS</c>: the system attributes known (every
    /// CCCD 0); the CCCD writes that waited for them happen now (their events follow).</item>
    /// <item><c>181 sd_ble_gatts_exchange_mtu_reply conn 0 mtu 23 -&gt; NRF_SUCCESS, att mtu 23</c>: the answer to the
    /// phone's mtu step (the ATT MTU agreed, the smaller); NRF_ERROR_INVALID_STATE with no request waiting,
    /// NRF_ERROR_INVALID_PARAM for a server MTU other than 23 (the connection's, BLE_GATT_ATT_MTU_DEFAULT).</item>
    /// <item><c>143 sd_ble_gap_phy_update conn 0 tx auto rx auto -&gt; NRF_SUCCESS</c> (auto, 1m, 2m, coded):
    /// BLE_GAP_EVT_PHY_UPDATE 1 ms later, auto taking the PHY the phone asked for (1 Mbps without a request).</item>
    /// <item><c>144 sd_ble_gap_data_length_update conn 0 params auto limitation null -&gt; NRF_SUCCESS</c> (or
    /// <c>params tx &lt;n&gt; rx &lt;n&gt; tx_us &lt;n&gt; rx_us &lt;n&gt;</c>): BLE_GAP_EVT_DATA_LENGTH_UPDATE 1 ms later,
    /// 27 octets each way (BLE_GAP_DATA_LENGTH_DEFAULT).</item>
    /// <item><c>127 sd_ble_gap_sec_params_reply conn 0 status 0x85 (pairing not supported) params null keyset null -&gt;
    /// NRF_SUCCESS</c>: the answer to the phone's pair step; NRF_ERROR_INVALID_STATE with none waiting.</item>
    /// <item><c>102 sd_ble_user_mem_reply conn 0 block null -&gt; NRF_SUCCESS</c>: the answer to the phone's prepare step,
    /// then <c>phone 0 prepare &lt;uuid&gt; refused (no memory for queued writes)</c>; NRF_ERROR_INVALID_STATE with none
    /// waiting.</item>
    /// <item><c>118 sd_ble_gap_disconnect conn 0 reason 0x13 -&gt; NRF_SUCCESS</c>: 1 ms later <c>phone 0 dropped</c> and
    /// BLE_GAP_EVT_DISCONNECTED with reason 0x16 (BLE_HCI_LOCAL_HOST_TERMINATED_CONNECTION). NRF_ERROR_INVALID_STATE while
    /// the link is going already, NRF_ERROR_INVALID_PARAM for a reason other than 0x13 and 0x3B.</item>
    /// <item>The replies on the link (177, 181, 143, 144, 127, 102, 118) get BLE_ERROR_INVALID_CONN_HANDLE with no phone or
    /// another handle. And step 3's <c>115 sd_ble_gap_adv_start</c> of a connectable set gets NRF_ERROR_CONN_COUNT while a
    /// phone is connected (or the link is going): the configuration's one peripheral link (sd_ble_cfg_set's
    /// BLE_GAP_CFG_ROLE_COUNT, read for its periph_role_count).</item>
    /// </list>
    /// </para>
    /// <para>
    /// STEP 5'S CALLS (nrf_soc.h; the SoC's calls "available when the SoftDevice is disabled", SOC_SVC_BASE 0x20 to 0x2B,
    /// are not refused before sd_softdevice_enable, every other one is). New results named: NRF_ERROR_FORBIDDEN,
    /// NRF_ERROR_BUSY.
    /// <list type="bullet">
    /// <item><c>40 sd_flash_page_erase page &lt;n&gt; (0x&lt;address&gt;) -&gt; NRF_SUCCESS</c>: before sd_softdevice_enable the
    /// page erased at once (<c>-&gt; NRF_SUCCESS, erased</c>), no event; after it, 85 ms later (the Product Specification's
    /// tERASEPAGE) the line <c>sd 0 flash erased page &lt;n&gt;</c> and NRF_EVT_FLASH_OPERATION_SUCCESS. Refused:
    /// NRF_ERROR_INVALID_ADDR for a page past the flash's 256, NRF_ERROR_FORBIDDEN below 0x26000 (the MBR's and the
    /// SoftDevice's), NRF_ERROR_BUSY while an operation is not done.</item>
    /// <item><c>41 sd_flash_write 0x&lt;address&gt; words &lt;n&gt; &lt;bytes&gt;[ ...] -&gt; NRF_SUCCESS</c> (the first 64 words'
    /// bytes): written a flash's way (each word ANDed into the flash), at once before sd_softdevice_enable (<c>-&gt;
    /// NRF_SUCCESS, written</c>), else 41 microseconds a word later (1 ms at the least) with <c>sd 0 flash written
    /// 0x&lt;address&gt; words &lt;n&gt;</c> and NRF_EVT_FLASH_OPERATION_SUCCESS; <c>sd 0 sd_flash_write source changed before
    /// its event</c> when the program changed the words meanwhile. Refused: NRF_ERROR_INVALID_ADDR for an address or a
    /// source not word-aligned, a null source, or past the flash; NRF_ERROR_INVALID_LENGTH for 0 words or more than a
    /// page's 1024; NRF_ERROR_FORBIDDEN, NRF_ERROR_BUSY as the erase's. A script's <c>flash error</c> makes the next
    /// operation after sd_softdevice_enable end with <c>sd 0 flash error, nothing done</c> and
    /// NRF_EVT_FLASH_OPERATION_ERROR.</item>
    /// <item><c>76 sd_temp_get -&gt; NRF_SUCCESS, 100 (25.00 C)</c>: the die's temperature in 0.25 degrees Celsius, 25.00 C
    /// unless the script's <c>temperature &lt;celsius&gt;</c> said otherwise.</item>
    /// <item><c>77 sd_power_usbpwrrdy_enable 1</c>, <c>78 sd_power_usbdetected_enable 1</c>, <c>79
    /// sd_power_usbremoved_enable 1</c> <c>-&gt; NRF_SUCCESS</c>: the SoC events of VBUS the program wants
    /// (NRF_EVT_POWER_USB_POWER_READY, _DETECTED, _REMOVED); <c>80 sd_power_usbregstatus_get -&gt; NRF_SUCCESS,
    /// vbusdetect outputrdy</c> (or <c>vbusdetect</c>, or <c>none</c>): USBREGSTATUS as the script's VBUS makes it.</item>
    /// <item><c>60 sd_power_gpregret_set id 0 mask 0x57 -&gt; NRF_SUCCESS, gpregret 0x57</c> and <c>61
    /// sd_power_gpregret_clr id 0 mask 0xFF -&gt; NRF_SUCCESS, gpregret 0x00</c>: GPREGRET (id 0) and GPREGRET2 (id 1);
    /// NRF_ERROR_INVALID_PARAM for another id.</item>
    /// <item>The SoC events by their names: <c>75 sd_evt_get -&gt; NRF_SUCCESS, NRF_EVT_FLASH_OPERATION_SUCCESS</c>.</item>
    /// <item>The script's chip side: <c>vbus on</c> (the line <c>usb 0 vbus on</c>, VBUSDETECT and
    /// NRF_EVT_POWER_USB_DETECTED when asked for, then 1 ms later <c>usb 0 vbus ready</c>, OUTPUTRDY and
    /// NRF_EVT_POWER_USB_POWER_READY when asked for), <c>vbus off</c> (<c>usb 0 vbus off</c>, both bits gone,
    /// NRF_EVT_POWER_USB_REMOVED when asked for), <c>flash error</c> (<c>sd 0 flash error next</c>), <c>temperature
    /// &lt;celsius&gt;</c> (<c>sd 0 temperature 31.25 C</c>). They need no phone.</item>
    /// <item>USBD: plain memory (the overlay's, Renode's nRF52840 having none); a write of its ENABLE (0x40027500) or
    /// USBPULLUP (0x40027504) logs <c>usb 0 usbd enable &lt;value&gt;</c> or <c>usb 0 usbd pullup &lt;value&gt;</c>. Its
    /// EVENTCAUSE reads back what the driver wrote, so the driver's wait for READY ends at once.</item>
    /// <item>The USB console's PC, for the 1200-baud touch (docs/targets/nrf52840.md): the script's <c>touch
    /// &lt;baud&gt;</c>, once the device's pull-up is on (<c>usb 0 host touch &lt;baud&gt;</c>), plays a terminal opening the
    /// port at that speed and closing it, as control requests on endpoint 0 the way USBD presents them (PS "USBD", "Control
    /// transfers"; no enumeration: CDC's class requests need none): SET_LINE_CODING (&lt;baud&gt; 8N1, its 7 bytes),
    /// SET_CONTROL_LINE_STATE 3 (DTR and RTS on), SET_CONTROL_LINE_STATE 0 (off), a millisecond apart. Each SETUP's 8 bytes
    /// go into BMREQUESTTYPE to WLENGTHH with EVENTS_EP0SETUP and USBD's interrupt (IRQ 39) pending; TASKS_EP0RCVOUT gets
    /// the data stage (SIZE.EPOUT[0] and EVENTS_EP0DATADONE), TASKS_STARTEPOUT[0] moves it into RAM at EPOUT[0].PTR (at most
    /// MAXCNT bytes, AMOUNT, EVENTS_ENDEPOUT[0] at once); TASKS_EP0STATUS ends the request with the line <c>usb 0 host
    /// &lt;request&gt; -&gt; status</c> (<c>-&gt; data 7, status</c> after a data stage), TASKS_EP0STALL with <c>-&gt;
    /// stall</c>. A write of SCB's AIRCR with SYSRESETREQ (0x05FA0004) logs <c>usb 0 system reset</c>; Renode then
    /// restarts the core at the MBR, and the stand-in its SoftDevice, as disabled, with GPREGRET kept (a retained register)
    /// and VBUS as it was.</item>
    /// </list>
    /// </para>
    /// <para>
    /// THE EVENTS, as sd_ble_evt_get's line names them (ble_evt_t's bytes as the headers lay them out: the header's evt_id
    /// and evt_len, the length with the header; a GAP or common event's conn_handle at 4 and its params at 8; a GATT
    /// server's conn_handle at 4 and its params at 6): <c>BLE_GAP_EVT_CONNECTED conn 0 role periph</c> (a random static
    /// address, a 7.5 ms interval, no latency, a 4 s timeout, the set's handle and its buffers);
    /// <c>BLE_GAP_EVT_DISCONNECTED conn 0 reason 0x13</c> (the phone) or <c>0x16</c> (the chip);
    /// <c>BLE_GATTS_EVT_WRITE conn 0 handle &lt;h&gt; write_req &lt;bytes&gt;</c> (op BLE_GATTS_OP_WRITE_REQ; a CCCD's
    /// with the UUID 2902 and two bytes, 01 00 or 00 00); <c>BLE_GATTS_EVT_SYS_ATTR_MISSING conn 0 hint 0</c>;
    /// <c>BLE_GATTS_EVT_EXCHANGE_MTU_REQUEST conn 0 client_rx_mtu &lt;n&gt;</c>; <c>BLE_GAP_EVT_PHY_UPDATE_REQUEST conn 0 tx
    /// 2m rx 2m</c>, <c>BLE_GAP_EVT_PHY_UPDATE conn 0 tx 2m rx 2m</c>; <c>BLE_GAP_EVT_DATA_LENGTH_UPDATE_REQUEST conn 0 tx
    /// &lt;n&gt; rx &lt;n&gt;</c>, <c>BLE_GAP_EVT_DATA_LENGTH_UPDATE conn 0 tx 27 rx 27</c>; <c>BLE_GAP_EVT_SEC_PARAMS_REQUEST
    /// conn 0 bond</c>; <c>BLE_EVT_USER_MEM_REQUEST conn 0 gatts_queued_writes</c>; <c>BLE_GATTS_EVT_TIMEOUT conn 0 src
    /// protocol</c>; <c>BLE_GATTS_EVT_HVN_TX_COMPLETE conn 0 count 1</c>. Each is queued and SWI2 (IRQ 22) made pending.
    /// </para>
    /// <para>
    /// THE PHONE (<see cref="Phone"/>): its steps at their times (Renode's ScheduleAction; the times are virtual, to about
    /// a millisecond), each writing <c>&lt;ms&gt; phone 0 &lt;step&gt;[ &lt;uuid&gt;][ &lt;bytes&gt;][ &lt;n&gt;]</c> into
    /// the events, the PC stand-in's trace line with "0 " after "phone": connect (once the set advertises connectable and
    /// no phone is connected; until then it waits, and so do the steps after it: BLE_GAP_EVT_CONNECTED, the set stops
    /// advertising); disconnect (BLE_GAP_EVT_DISCONNECTED, reason 0x13; every CCCD back to 0, the system attributes
    /// unknown again, a notification not sent yet lost); subscribe and unsubscribe (the CCCD written, 01 00 or 00 00: with
    /// the system attributes unknown, BLE_GATTS_EVT_SYS_ATTR_MISSING first, once a link, and the write waits for
    /// sd_ble_gatts_sys_attr_set); write (the value, then BLE_GATTS_EVT_WRITE); read (the line ends with the value the
    /// stand-in keeps: the first value, sd_ble_gatts_value_set's, hvx's or the phone's); end (no more steps); and the
    /// SoftDevice's requests: mtu &lt;n&gt;, phy &lt;1m|2m|coded&gt;, datalength &lt;octets&gt;, pair, prepare &lt;uuid&gt;,
    /// timeout (their events above). Refused as the PC's phone refuses, the line ending " refused (&lt;why&gt;)": not
    /// connected, not in the table, not readable (read permission none), not writable (write permission none), no
    /// notifications (no CCCD), too long, max &lt;m&gt;.
    /// </para>
    /// </summary>
    private const string SvcScript = """
        from Antmicro.Renode.Time import TimeInterval
        from System import Action

        chipsharp_sd_names = {
            0x0: 'NRF_SUCCESS', 0x2: 'NRF_ERROR_SOFTDEVICE_NOT_ENABLED', 0x4: 'NRF_ERROR_NO_MEM',
            0x5: 'NRF_ERROR_NOT_FOUND', 0x6: 'NRF_ERROR_NOT_SUPPORTED', 0x7: 'NRF_ERROR_INVALID_PARAM',
            0x8: 'NRF_ERROR_INVALID_STATE', 0x9: 'NRF_ERROR_INVALID_LENGTH', 0xC: 'NRF_ERROR_DATA_SIZE',
            0xF: 'NRF_ERROR_FORBIDDEN', 0x10: 'NRF_ERROR_INVALID_ADDR', 0x11: 'NRF_ERROR_BUSY',
            0x12: 'NRF_ERROR_CONN_COUNT', 0x13: 'NRF_ERROR_RESOURCES',
            0x1001: 'NRF_ERROR_SDM_INCORRECT_INTERRUPT_CONFIGURATION', 0x3002: 'BLE_ERROR_INVALID_CONN_HANDLE',
            0x3004: 'BLE_ERROR_INVALID_ADV_HANDLE', 0x3003: 'BLE_ERROR_INVALID_ATTR_HANDLE',
            0x3401: 'BLE_ERROR_GATTS_SYS_ATTR_MISSING'}
        chipsharp_sd_ppm = [250, 500, 150, 100, 75, 50, 30, 20, 10, 5, 2, 1]
        chipsharp_sd_irqs = [0, 1, 8, 11, 12, 13, 14, 15, 25, 30]
        chipsharp_sd_ram_end = 0x20040000
        chipsharp_sd_swi2 = 22
        chipsharp_sd_first_handle = 12
        chipsharp_sd_interval_ms = 7.5
        chipsharp_sd_soc_names = ['NRF_EVT_HFCLKSTARTED', 'NRF_EVT_POWER_FAILURE_WARNING', 'NRF_EVT_FLASH_OPERATION_SUCCESS',
            'NRF_EVT_FLASH_OPERATION_ERROR', 'NRF_EVT_RADIO_BLOCKED', 'NRF_EVT_RADIO_CANCELED',
            'NRF_EVT_RADIO_SIGNAL_CALLBACK_INVALID_RETURN', 'NRF_EVT_RADIO_SESSION_IDLE', 'NRF_EVT_RADIO_SESSION_CLOSED',
            'NRF_EVT_POWER_USB_POWER_READY', 'NRF_EVT_POWER_USB_DETECTED', 'NRF_EVT_POWER_USB_REMOVED']
        chipsharp_sd_flash_end = 0x100000
        chipsharp_sd_page = 0x1000
        chipsharp_sd_erase_ms = 85.0
        chipsharp_sd_word_ms = 0.041
        chipsharp_sd_write_least_ms = 1.0

        class ChipSharpSoftDevice:
            def __init__(self, ram_base):
                self.ram_base = ram_base
                self.enabled = False
                self.ble_enabled = False
                self.app_ram_base = ram_base
                self.handle = None
                self.configured = False
                self.advertising = False
                self.buffer = None
                self.kept = None
                self.adv_type = None
                self.periph_count = 1
                self.events = []
                self.soc_events = []
                self.bases = []
                self.next_handle = chipsharp_sd_first_handle
                self.last_service = None
                self.characteristics = []
                self.connection = None
                self.link = 0
                self.dropping = False
                self.sys_attr = False
                self.held = []
                self.missing_sent = False
                self.sending = 0
                self.mtu = None
                self.pair = False
                self.prepare = None
                self.phy = None
                self.after = []
                self.flash_busy = False
                self.flash_errors = 0
                self.temperature = 100
                self.usb_status = 0
                self.usb_events = {'detected': False, 'removed': False, 'pwrrdy': False}
                self.gpregret = [0, 0]

        chipsharp_sd = ChipSharpSoftDevice(RAM_BASE)

        def chipsharp_sd_byte(address):
            return chipsharp_bus.ReadByte(address) & 0xFF

        def chipsharp_sd_half(address):
            return chipsharp_sd_byte(address) | (chipsharp_sd_byte(address + 1) << 8)

        def chipsharp_sd_word(address):
            return chipsharp_sd_half(address) | (chipsharp_sd_half(address + 2) << 16)

        def chipsharp_sd_bytes(address, count):
            return [chipsharp_sd_byte(address + i) for i in range(count)]

        def chipsharp_sd_write_half(address, value):
            chipsharp_bus.WriteByte(address, value & 0xFF)
            chipsharp_bus.WriteByte(address + 1, (value >> 8) & 0xFF)

        def chipsharp_sd_hex(values):
            return ' '.join(['%02X' % value for value in values])

        def chipsharp_sd_value_text(values):
            return chipsharp_sd_hex(values) if len(values) > 0 else 'none'

        def chipsharp_sd_result(code, more=''):
            return '%s%s' % (chipsharp_sd_names.get(code, '0x%X' % code), more)

        def chipsharp_sd_in_ram(address, count):
            return address >= chipsharp_sd.app_ram_base and address + count <= chipsharp_sd_ram_end

        def chipsharp_sd_interrupts():
            for irq in range(48):
                if (chipsharp_bus.ReadDoubleWord(0xE000E100 + 4 * (irq // 32)) >> (irq % 32)) & 1:
                    level = ((chipsharp_bus.ReadDoubleWord(0xE000E400 + (irq & ~3)) >> (8 * (irq & 3))) & 0xFF) >> 5
                    if irq in chipsharp_sd_irqs or level in (0, 1, 4):
                        return irq
            return None

        def chipsharp_sd_le16(value):
            return [value & 0xFF, (value >> 8) & 0xFF]

        def chipsharp_sd_le32(value):
            return chipsharp_sd_le16(value & 0xFFFF) + chipsharp_sd_le16((value >> 16) & 0xFFFF)

        def chipsharp_sd_later(milliseconds, action):
            chipsharp_machine.ScheduleAction(TimeInterval.FromMilliseconds(max(milliseconds, 0.01)), Action[TimeInterval](action))

        # ---- UUIDs: a 16-bit UUID's type is 1 (BLE_UUID_TYPE_BLE), a base's 2 and up (BLE_UUID_TYPE_VENDOR_BEGIN), as
        # sd_ble_uuid_vs_add gave it; a UUID's text as Ble.Characteristic takes it, upper case

        def chipsharp_sd_uuid128_text(values):
            text = ''.join(['%02X' % value for value in reversed(values)])
            return '%s-%s-%s-%s-%s' % (text[0:8], text[8:12], text[12:16], text[16:20], text[20:32])

        def chipsharp_sd_uuid_text(uuid, kind):
            if kind == 1:
                return '%04X' % uuid
            if 2 <= kind < 2 + len(chipsharp_sd.bases):
                base = list(chipsharp_sd.bases[kind - 2])
                base[12] = uuid & 0xFF
                base[13] = (uuid >> 8) & 0xFF
                return chipsharp_sd_uuid128_text(base)
            return 'type %d 0x%04X' % (kind, uuid)

        def chipsharp_sd_known_type(kind):
            return kind == 1 or 2 <= kind < 2 + len(chipsharp_sd.bases)

        def chipsharp_sd_permission(mode):
            sm = mode & 0xF
            lv = mode >> 4
            return 'none' if (sm, lv) == (0, 0) else 'open' if (sm, lv) == (1, 1) else 'sm %d lv %d' % (sm, lv)

        # ---- Events: ble_evt_t (ble.h), its header (evt_id, evt_len: the length with the header) and its union at 4; a GAP or
        # common event's conn_handle at 4, its params at 8; a GATTS event's conn_handle at 4, its params at 6. Queued, and SWI2
        # (SD_EVT_IRQn, nrf_soc.h) made pending, as the SoftDevice does when it has an event for the program

        chipsharp_sd_event_names = {
            0x01: 'BLE_EVT_USER_MEM_REQUEST', 0x10: 'BLE_GAP_EVT_CONNECTED', 0x11: 'BLE_GAP_EVT_DISCONNECTED',
            0x13: 'BLE_GAP_EVT_SEC_PARAMS_REQUEST', 0x21: 'BLE_GAP_EVT_PHY_UPDATE_REQUEST', 0x22: 'BLE_GAP_EVT_PHY_UPDATE',
            0x23: 'BLE_GAP_EVT_DATA_LENGTH_UPDATE_REQUEST', 0x24: 'BLE_GAP_EVT_DATA_LENGTH_UPDATE', 0x50: 'BLE_GATTS_EVT_WRITE',
            0x52: 'BLE_GATTS_EVT_SYS_ATTR_MISSING', 0x55: 'BLE_GATTS_EVT_EXCHANGE_MTU_REQUEST', 0x56: 'BLE_GATTS_EVT_TIMEOUT',
            0x57: 'BLE_GATTS_EVT_HVN_TX_COMPLETE'}

        def chipsharp_sd_pend():
            chipsharp_bus.WriteDoubleWord(0xE000E200 + 4 * (chipsharp_sd_swi2 // 32), 1 << (chipsharp_sd_swi2 % 32))

        def chipsharp_sd_event(kind, body, text):
            values = chipsharp_sd_le16(kind) + chipsharp_sd_le16(4 + len(body)) + body
            chipsharp_sd.events.append((values, '%s %s' % (chipsharp_sd_event_names[kind], text)))
            chipsharp_sd_pend()

        def chipsharp_sd_gap_event(kind, connection, params, text):
            chipsharp_sd_event(kind, chipsharp_sd_le16(connection) + [0, 0] + params, 'conn %d%s' % (connection, text))

        def chipsharp_sd_gatts_event(kind, connection, params, text):
            chipsharp_sd_event(kind, chipsharp_sd_le16(connection) + params, 'conn %d%s' % (connection, text))

        def chipsharp_sd_written(c, at, values):
            # ble_gatts_evt_write_t: handle, uuid (ble_uuid_t: uuid, type, a byte of padding), op (BLE_GATTS_OP_WRITE_REQ 1),
            # auth_required, offset, len, data
            uuid, kind = (0x2902, 1) if at == c['cccd'] else (c['uuid'], c['type'])
            params = (chipsharp_sd_le16(at) + chipsharp_sd_le16(uuid) + [kind, 0, 1, 0] + chipsharp_sd_le16(0)
                + chipsharp_sd_le16(len(values)) + values)
            chipsharp_sd_gatts_event(0x50, chipsharp_sd.connection, params, ' handle %d write_req %s'
                % (at, chipsharp_sd_value_text(values)))

        def chipsharp_sd_ended():
            # the link's end: every CCCD back to 0 and the system attributes unknown (nothing is bonded), notifications not sent
            chipsharp_sd.connection = None
            chipsharp_sd.link += 1
            chipsharp_sd.dropping = False
            chipsharp_sd.sys_attr = False
            chipsharp_sd.held = []
            chipsharp_sd.missing_sent = False
            chipsharp_sd.sending = 0
            chipsharp_sd.mtu = None
            chipsharp_sd.pair = False
            chipsharp_sd.prepare = None
            for c in chipsharp_sd.characteristics:
                c['cccd_value'] = 0

        # Each call: its line's text from the arguments (r: r0-r3), then what it does (a function that answers, changing
        # the stand-in's state and what the pointers point at, and returns the result and what the line says after it),
        # which a call the API's state refuses never runs.

        def chipsharp_sd_enable(r):
            if r[0] == 0:
                clock = 'lfclk null (rc ctiv 16 temp_ctiv 2)'
            else:
                source = chipsharp_sd_byte(r[0])
                accuracy = chipsharp_sd_byte(r[0] + 3)
                ppm = '%d ppm' % chipsharp_sd_ppm[accuracy] if accuracy < len(chipsharp_sd_ppm) else 'accuracy %d' % accuracy
                name = {0: 'rc', 1: 'xtal', 2: 'synth'}.get(source, 'source %d' % source)
                clock = 'lfclk %s %s' % (name, ppm)
                if source == 0:
                    clock += ' ctiv %d temp_ctiv %d' % (chipsharp_sd_byte(r[0] + 1), chipsharp_sd_byte(r[0] + 2))
            def act():
                if chipsharp_sd.enabled:
                    return 0x8, ''
                if r[1] == 0:
                    return 0x10, ''
                irq = chipsharp_sd_interrupts()
                if irq is not None:
                    return 0x1001, ' (IRQ %d)' % irq
                chipsharp_sd.enabled = True
                return 0x0, ''
            return 'sd_softdevice_enable ' + clock, act

        def chipsharp_sd_ble_enable(r):
            base = chipsharp_sd_word(r[0]) if r[0] != 0 else 0
            def act():
                if r[0] == 0:
                    return 0x10, ''
                if chipsharp_sd.ble_enabled:
                    return 0x8, ''
                chipsharp_bus.WriteDoubleWord(r[0], chipsharp_sd.ram_base)
                if base < chipsharp_sd.ram_base:
                    return 0x4, ', app_ram_base 0x%08X' % chipsharp_sd.ram_base
                chipsharp_sd.ble_enabled = True
                chipsharp_sd.app_ram_base = base
                return 0x0, ''
            return ('sd_ble_enable app_ram_base 0x%08X' % base) if r[0] != 0 else 'sd_ble_enable app_ram_base null', act

        def chipsharp_sd_cfg_set(r):
            def act():
                if chipsharp_sd.ble_enabled:
                    return 0x8, ''
                if r[0] == 0x40 and r[1] != 0:
                    # BLE_GAP_CFG_ROLE_COUNT: ble_gap_cfg_role_count_t's adv_set_count, then periph_role_count
                    chipsharp_sd.periph_count = chipsharp_sd_byte(r[1] + 1)
                return 0x0, ''
            return 'sd_ble_cfg_set 0x%02X' % r[0], act

        def chipsharp_sd_name(r):
            count = r[2] & 0xFFFF
            name = ''.join([chr(b) if 32 <= b < 127 and b != 34 else '\\x%02X' % b for b in chipsharp_sd_bytes(r[1], count)])
            write = 'null' if r[0] == 0 else chipsharp_sd_permission(chipsharp_sd_byte(r[0]))
            def act():
                if r[0] == 0:
                    return 0x10, ''
                if count > 31:
                    return 0xC, ''
                return 0x0, ''
            return 'sd_ble_gap_device_name_set write %s "%s"' % (write, name), act

        def chipsharp_sd_parameters(p):
            kind = chipsharp_sd_byte(p)
            text = {0x05: 'non-connectable', 0x01: 'connectable'}.get(kind, 'type 0x%02X' % kind)
            ms = chipsharp_sd_word(p + 8) * 0.625
            text += ' every %s ms' % (('%d' % ms) if ms == int(ms) else ('%.3f' % ms).rstrip('0'))
            properties = chipsharp_sd_byte(p + 1)
            bits = chipsharp_sd_byte(p + 23)
            fields = [('anonymous', properties & 1), ('include_tx_power', (properties >> 1) & 1),
                ('duration', chipsharp_sd_half(p + 12)), ('max_adv_evts', chipsharp_sd_byte(p + 14))]
            for name, value in fields:
                if value != 0:
                    text += ' %s %d' % (name, value)
            mask = chipsharp_sd_bytes(p + 15, 5)
            if any(mask):
                text += ' channel_mask %s' % chipsharp_sd_hex(mask)
            if chipsharp_sd_byte(p + 20) != 0:
                text += ' filter_policy %d' % chipsharp_sd_byte(p + 20)
            if chipsharp_sd_byte(p + 21) not in (0, 1):
                text += ' primary_phy %d' % chipsharp_sd_byte(p + 21)
            for name, value in [('secondary_phy', chipsharp_sd_byte(p + 22)), ('set_id', bits & 0xF),
                    ('scan_req_notification', (bits >> 4) & 1)]:
                if value != 0:
                    text += ' %s %d' % (name, value)
            if chipsharp_sd_word(p + 4) != 0:
                text += ' p_peer_addr 0x%08X' % chipsharp_sd_word(p + 4)
            return text

        def chipsharp_sd_configure(r):
            given = chipsharp_sd_byte(r[0]) if r[0] != 0 else None
            text = 'sd_ble_gap_adv_set_configure handle %s ' % ('new' if given == 0xFF else given)
            text += chipsharp_sd_parameters(r[2]) if r[2] != 0 else 'no params'
            kind = chipsharp_sd_byte(r[2]) if r[2] != 0 else None
            data = None
            scan = None
            if r[1] != 0:
                data = (chipsharp_sd_word(r[1]), chipsharp_sd_half(r[1] + 4))
                scan = (chipsharp_sd_word(r[1] + 8), chipsharp_sd_half(r[1] + 12))
                text += ' data %s at 0x%08X' % (chipsharp_sd_hex(chipsharp_sd_bytes(data[0], min(data[1], 255))), data[0])
                if scan[1] > 0:
                    text += ' scan response %s at 0x%08X' % (
                        chipsharp_sd_hex(chipsharp_sd_bytes(scan[0], min(scan[1], 255))), scan[0])
            else:
                text += ' data none'
            def act():
                if r[0] == 0:
                    return 0x10, ''
                if given == 0xFF and chipsharp_sd.handle is not None:
                    return 0x4, ''
                if given != 0xFF and given != chipsharp_sd.handle:
                    return 0x3004, ''
                if r[2] != 0 and chipsharp_sd.advertising:
                    return 0x8, ''
                if r[2] == 0 and not chipsharp_sd.configured:
                    return 0x7, ''
                for buffer in [b for b in (data, scan) if b is not None and (b[0] != 0 or b[1] != 0)]:
                    if buffer[1] > 31:
                        return 0x9, ''
                    if not chipsharp_sd_in_ram(buffer[0], buffer[1]):
                        return 0x10, ''
                    if chipsharp_sd.advertising and chipsharp_sd.buffer is not None and buffer[0] == chipsharp_sd.buffer[0]:
                        return 0x8, ''
                more = ''
                if given == 0xFF:
                    chipsharp_bus.WriteByte(r[0], 0)
                    chipsharp_sd.handle = 0
                    more = ', handle 0'
                chipsharp_sd.configured = True
                if kind is not None:
                    chipsharp_sd.adv_type = kind
                if data is not None:
                    chipsharp_sd.buffer = data
                    chipsharp_sd.kept = chipsharp_sd_bytes(data[0], data[1])
                return 0x0, more
            return text, act

        def chipsharp_sd_start(r):
            def act():
                if chipsharp_sd.handle is None or (r[0] & 0xFF) != chipsharp_sd.handle:
                    return 0x3004, ''
                if chipsharp_sd.advertising or not chipsharp_sd.configured:
                    return 0x8, ''
                if chipsharp_sd.adv_type == 0x01 and (chipsharp_sd.connection is not None or chipsharp_sd.periph_count == 0):
                    # connectable, and the one peripheral link is taken (or there is none): ble_gap.h's NRF_ERROR_CONN_COUNT
                    return 0x12, ''
                chipsharp_sd.advertising = True
                return 0x0, ''
            return 'sd_ble_gap_adv_start handle %d' % (r[0] & 0xFF), act

        def chipsharp_sd_stop(r):
            def act():
                if chipsharp_sd.handle is None or (r[0] & 0xFF) != chipsharp_sd.handle:
                    return 0x3004, ''
                if not chipsharp_sd.advertising:
                    return 0x8, ''
                chipsharp_sd.advertising = False
                return 0x0, ''
            return 'sd_ble_gap_adv_stop handle %d' % (r[0] & 0xFF), act

        def chipsharp_sd_hfclk_request(r):
            def act():
                # nrf_soc.h: NRF_EVT_HFCLKSTARTED once the crystal runs (already, here), a SoC event (sd_evt_get)
                chipsharp_sd.soc_events.append(0)
                chipsharp_sd_pend()
                return 0x0, ''
            return 'sd_clock_hfclk_request', act

        def chipsharp_sd_hfclk_is_running(r):
            def act():
                if r[0] != 0:
                    chipsharp_bus.WriteByte(r[0], 1)
                return 0x0, ', running'
            return 'sd_clock_hfclk_is_running', act

        def chipsharp_sd_soc_event(r):
            def act():
                if r[0] == 0:
                    return 0x10, ''
                if len(chipsharp_sd.soc_events) == 0:
                    return 0x5, ''
                event = chipsharp_sd.soc_events.pop(0)
                chipsharp_bus.WriteDoubleWord(r[0], event)
                return 0x0, ', ' + chipsharp_sd_soc_names[event]
            return 'sd_evt_get', act

        def chipsharp_sd_evt_get(r):
            def act():
                if r[0] == 0 or r[0] % 4 != 0 or r[1] == 0:
                    # BLE_EVT_PTR_ALIGNMENT: "This buffer must be aligned to the extend defined by BLE_EVT_PTR_ALIGNMENT" (4)
                    return 0x10, ''
                if len(chipsharp_sd.events) == 0:
                    return 0x5, ''
                values, text = chipsharp_sd.events[0]
                room = chipsharp_sd_half(r[1])
                chipsharp_sd_write_half(r[1], len(values))
                if room < len(values):
                    return 0xC, ', %d bytes' % len(values)
                for i in range(len(values)):
                    chipsharp_bus.WriteByte(r[0] + i, values[i])
                chipsharp_sd.events.pop(0)
                return 0x0, ', ' + text
            return 'sd_ble_evt_get', act

        def chipsharp_sd_vs_add(r):
            given = chipsharp_sd_bytes(r[0], 16) if r[0] != 0 else None
            def act():
                if r[0] == 0 or r[1] == 0:
                    return 0x10, ''
                base = list(given)
                base[12] = 0
                base[13] = 0
                if base in chipsharp_sd.bases:
                    kind = 2 + chipsharp_sd.bases.index(base)
                elif len(chipsharp_sd.bases) == 10:
                    # BLE_UUID_VS_COUNT_DEFAULT (ble.h): the stand-in's settings are the SoftDevice's defaults
                    return 0x4, ''
                else:
                    chipsharp_sd.bases.append(base)
                    kind = 1 + len(chipsharp_sd.bases)
                chipsharp_bus.WriteByte(r[1], kind)
                return 0x0, ', type %d' % kind
            return 'sd_ble_uuid_vs_add %s' % (chipsharp_sd_uuid128_text(given) if given is not None else 'null'), act

        def chipsharp_sd_service_add(r):
            uuid = chipsharp_sd_half(r[1]) if r[1] != 0 else 0
            kind = chipsharp_sd_byte(r[1] + 2) if r[1] != 0 else 0
            text = 'sd_ble_gatts_service_add %s %s' % ({1: 'primary', 2: 'secondary'}.get(r[0], 'type %d' % r[0]),
                chipsharp_sd_uuid_text(uuid, kind) if r[1] != 0 else 'null')
            def act():
                if r[1] == 0 or r[2] == 0:
                    return 0x10, ''
                if r[0] not in (1, 2) or not chipsharp_sd_known_type(kind):
                    return 0x7, ''
                at = chipsharp_sd.next_handle
                chipsharp_sd.next_handle += 1
                chipsharp_sd.last_service = at
                chipsharp_sd_write_half(r[2], at)
                return 0x0, ', handle %d' % at
            return text, act

        chipsharp_sd_properties = ['broadcast', 'read', 'write_wo_resp', 'write', 'notify', 'indicate', 'auth_signed_wr']

        def chipsharp_sd_characteristic_add(r):
            # ble_gatts_char_md_t (props at 0, cccd_md at 20), ble_gatts_attr_t (p_uuid 0, p_attr_md 4, init_len 8, init_offs 10,
            # max_len 12, p_value 16), ble_gatts_attr_md_t (read_perm, write_perm, then vlen bit 0 and vloc bits 1-2)
            md = r[1]
            attr = r[2]
            if md == 0 or attr == 0 or r[3] == 0 or chipsharp_sd_word(attr) == 0 or chipsharp_sd_word(attr + 4) == 0:
                def refused():
                    return 0x10, ''
                return 'sd_ble_gatts_characteristic_add service %d null' % (r[0] & 0xFFFF), refused
            props = chipsharp_sd_byte(md)
            cccd_md = chipsharp_sd_word(md + 20)
            uuid = chipsharp_sd_half(chipsharp_sd_word(attr))
            kind = chipsharp_sd_byte(chipsharp_sd_word(attr) + 2)
            attr_md = chipsharp_sd_word(attr + 4)
            read = chipsharp_sd_byte(attr_md)
            write = chipsharp_sd_byte(attr_md + 1)
            bits = chipsharp_sd_byte(attr_md + 2)
            vloc = (bits >> 1) & 3
            init_len = chipsharp_sd_half(attr + 8)
            max_len = chipsharp_sd_half(attr + 12)
            pointer = chipsharp_sd_word(attr + 16)
            value = chipsharp_sd_bytes(pointer, min(init_len, 512)) if pointer != 0 else []
            names = [chipsharp_sd_properties[i] for i in range(7) if (props >> i) & 1]
            text = 'sd_ble_gatts_characteristic_add service %d %s %s read %s write %s %s max %d%s value %s' % (
                r[0] & 0xFFFF, chipsharp_sd_uuid_text(uuid, kind), ','.join(names) if names else 'none',
                chipsharp_sd_permission(read), chipsharp_sd_permission(write), {1: 'stack', 2: 'user'}.get(vloc, 'vloc %d' % vloc),
                max_len, ' vlen' if bits & 1 else '', chipsharp_sd_value_text(value))
            notifies = (props & 0x30) != 0
            if notifies:
                if cccd_md == 0:
                    text += ' cccd default'
                else:
                    cccd_vloc = (chipsharp_sd_byte(cccd_md + 2) >> 1) & 3
                    cccd = (chipsharp_sd_byte(cccd_md), chipsharp_sd_byte(cccd_md + 1), cccd_vloc)
                    text += ' cccd open' if cccd == (0x11, 0x11, 1) else ' cccd read %s write %s %s' % (
                        chipsharp_sd_permission(cccd[0]), chipsharp_sd_permission(cccd[1]),
                        {1: 'stack', 2: 'user'}.get(cccd_vloc, 'vloc %d' % cccd_vloc))
            def act():
                if (r[0] & 0xFFFF) != chipsharp_sd.last_service:
                    # "It is currently only possible to add a characteristic to the last added service" (ble_gatts.h)
                    return 0x7, ''
                if not chipsharp_sd_known_type(kind) or vloc not in (1, 2) or max_len > 512 or init_len > max_len:
                    return 0x7, ''
                if vloc == 2 and not chipsharp_sd_in_ram(pointer, max_len):
                    return 0x10, ''
                if notifies and cccd_md != 0 and ((chipsharp_sd_byte(cccd_md + 2) >> 1) & 3) != 1:
                    # the CCCD's value must be the SoftDevice's (BLE_GATTS_VLOC_STACK)
                    return 0x7, ''
                at = chipsharp_sd.next_handle
                cccd_at = at + 2 if notifies else 0
                chipsharp_sd.next_handle = at + (3 if notifies else 2)
                chipsharp_sd.characteristics.append({'uuid': uuid, 'type': kind, 'text': chipsharp_sd_uuid_text(uuid, kind),
                    'props': props, 'read': read, 'write': write, 'max': max_len, 'value': list(value), 'handle': at + 1,
                    'cccd': cccd_at, 'cccd_value': 0})
                # ble_gatts_char_handles_t: value_handle, user_desc_handle, cccd_handle, sccd_handle
                chipsharp_sd_write_half(r[3], at + 1)
                chipsharp_sd_write_half(r[3] + 2, 0)
                chipsharp_sd_write_half(r[3] + 4, cccd_at)
                chipsharp_sd_write_half(r[3] + 6, 0)
                return 0x0, ', handles %d %s' % (at + 1, cccd_at if cccd_at else '-')
            return text, act

        def chipsharp_sd_find(at):
            for c in chipsharp_sd.characteristics:
                if c['handle'] == at:
                    return c
            return None

        def chipsharp_sd_value_set(r):
            count = chipsharp_sd_half(r[2]) if r[2] != 0 else 0
            offset = chipsharp_sd_half(r[2] + 2) if r[2] != 0 else 0
            pointer = chipsharp_sd_word(r[2] + 4) if r[2] != 0 else 0
            values = chipsharp_sd_bytes(pointer, min(count, 512)) if pointer != 0 else []
            connection = r[0] & 0xFFFF
            text = 'sd_ble_gatts_value_set conn %s handle %d %s%s' % ('none' if connection == 0xFFFF else connection,
                r[1] & 0xFFFF, chipsharp_sd_value_text(values), (' offset %d' % offset) if offset else '')
            def act():
                if r[2] == 0 or (count > 0 and pointer == 0):
                    return 0x10, ''
                c = chipsharp_sd_find(r[1] & 0xFFFF)
                if c is None:
                    return 0x5, ''
                if offset + count > c['max']:
                    return 0xC, ''
                c['value'] = (c['value'] + [0] * offset)[:offset] + values
                return 0x0, ''
            return text, act

        def chipsharp_sd_hvx(r):
            p = r[1]
            at = chipsharp_sd_half(p) if p != 0 else 0
            kind = chipsharp_sd_byte(p + 2) if p != 0 else 0
            length_at = chipsharp_sd_word(p + 8) if p != 0 else 0
            pointer = chipsharp_sd_word(p + 12) if p != 0 else 0
            count = chipsharp_sd_half(length_at) if length_at != 0 else 0
            values = chipsharp_sd_bytes(pointer, min(count, 512)) if pointer != 0 else None
            text = 'sd_ble_gatts_hvx conn %d handle %d %s %s' % (r[0] & 0xFFFF, at, {1: 'notify', 2: 'indicate'}.get(kind,
                'type %d' % kind), chipsharp_sd_value_text(values) if values is not None else 'current')
            def act():
                if p == 0 or length_at == 0:
                    return 0x10, ''
                if chipsharp_sd.connection is None or (r[0] & 0xFFFF) != chipsharp_sd.connection:
                    return 0x3002, ''
                c = chipsharp_sd_find(at)
                if c is None:
                    return 0x3003, ''
                if kind not in (1, 2):
                    return 0x7, ''
                if not chipsharp_sd.sys_attr:
                    return 0x3401, ''
                if kind == 2 or (c['cccd_value'] & 1) == 0 or chipsharp_sd.dropping:
                    return 0x8, ''
                sent = values if values is not None else c['value']
                if len(sent) > c['max']:
                    return 0xC, ''
                if chipsharp_sd.sending >= 1:
                    # BLE_GATTS_HVN_TX_QUEUE_SIZE_DEFAULT: one notification queued
                    return 0x13, ''
                c['value'] = list(sent)
                chipsharp_sd.sending += 1
                link = chipsharp_sd.link
                def sent_out(t):
                    if chipsharp_sd.link == link and chipsharp_sd.connection is not None:
                        chipsharp_sd.sending -= 1
                        chipsharp_emit('phone 0 notified %s %s' % (c['text'], chipsharp_sd_value_text(sent)))
                        chipsharp_sd_gatts_event(0x57, chipsharp_sd.connection, [1], ' count 1')
                chipsharp_sd_later(chipsharp_sd_interval_ms, sent_out)
                return 0x0, ''
            return text, act

        def chipsharp_sd_connection_call(name, r, more, check, answer):
            # a reply on the link: the connection's handle (else BLE_ERROR_INVALID_CONN_HANDLE), the state it answers (else
            # NRF_ERROR_INVALID_STATE), then what it does
            def act():
                if chipsharp_sd.connection is None or (r[0] & 0xFFFF) != chipsharp_sd.connection:
                    return 0x3002, ''
                if not check():
                    return 0x8, ''
                return answer()
            return '%s conn %d%s' % (name, r[0] & 0xFFFF, more), act

        def chipsharp_sd_sys_attr_set(r):
            data = chipsharp_sd_bytes(r[1], min(r[2] & 0xFFFF, 64)) if r[1] != 0 else None
            def answer():
                # null: the system attributes of a new phone, every CCCD 0; the CCCD writes that waited for them, done now
                chipsharp_sd.sys_attr = True
                held = chipsharp_sd.held
                chipsharp_sd.held = []
                for c, on in held:
                    c['cccd_value'] = 1 if on else 0
                    chipsharp_sd_written(c, c['cccd'], [1 if on else 0, 0])
                return 0x0, ''
            return chipsharp_sd_connection_call('sd_ble_gatts_sys_attr_set', r, ' %s flags %d' % (
                chipsharp_sd_value_text(data) if data is not None else 'null', r[3]), lambda: True, answer)

        def chipsharp_sd_mtu_reply(r):
            def answer():
                if (r[1] & 0xFFFF) != 23:
                    # 23, BLE_GATT_ATT_MTU_DEFAULT, is the most the stand-in's connection has (its default configuration)
                    return 0x7, ''
                mtu = min(chipsharp_sd.mtu, 23)
                chipsharp_sd.mtu = None
                return 0x0, ', att mtu %d' % mtu
            return chipsharp_sd_connection_call('sd_ble_gatts_exchange_mtu_reply', r, ' mtu %d' % (r[1] & 0xFFFF),
                lambda: chipsharp_sd.mtu is not None, answer)

        chipsharp_sd_phys = {0: 'auto', 1: '1m', 2: '2m', 4: 'coded'}

        def chipsharp_sd_phy_update(r):
            tx = chipsharp_sd_byte(r[1]) if r[1] != 0 else None
            rx = chipsharp_sd_byte(r[1] + 1) if r[1] != 0 else None
            def answer():
                if r[1] == 0:
                    return 0x10, ''
                wish = chipsharp_sd.phy if chipsharp_sd.phy is not None else 1
                chipsharp_sd.phy = None
                chosen = [wish if v == 0 else (v & wish) or 1 for v in (tx, rx)]
                connection = chipsharp_sd.connection
                def updated(t):
                    if chipsharp_sd.connection == connection:
                        chipsharp_sd_gap_event(0x22, connection, [0, chosen[0], chosen[1]], ' tx %s rx %s' % (
                            chipsharp_sd_phys.get(chosen[0], chosen[0]), chipsharp_sd_phys.get(chosen[1], chosen[1])))
                chipsharp_sd_later(1, updated)
                return 0x0, ''
            return chipsharp_sd_connection_call('sd_ble_gap_phy_update', r, ' tx %s rx %s' % (
                chipsharp_sd_phys.get(tx, tx), chipsharp_sd_phys.get(rx, rx)) if r[1] != 0 else ' null', lambda: True, answer)

        def chipsharp_sd_data_length_update(r):
            if r[1] == 0:
                params = 'auto'
            else:
                params = 'tx %d rx %d tx_us %d rx_us %d' % tuple([chipsharp_sd_half(r[1] + 2 * i) for i in range(4)])
            def answer():
                # BLE_GAP_DATA_LENGTH_DEFAULT, 27 octets each way (328 us at 1 Mbps): what the stand-in's connection keeps
                connection = chipsharp_sd.connection
                def updated(t):
                    if chipsharp_sd.connection == connection:
                        chipsharp_sd_gap_event(0x24, connection, chipsharp_sd_le16(27) + chipsharp_sd_le16(27)
                            + chipsharp_sd_le16(328) + chipsharp_sd_le16(328), ' tx 27 rx 27')
                chipsharp_sd_later(1, updated)
                return 0x0, ''
            return chipsharp_sd_connection_call('sd_ble_gap_data_length_update', r, ' params %s limitation %s' % (
                params, 'null' if r[2] == 0 else '0x%08X' % r[2]), lambda: True, answer)

        def chipsharp_sd_sec_params_reply(r):
            def answer():
                chipsharp_sd.pair = False
                return 0x0, ''
            status = r[1] & 0xFF
            return chipsharp_sd_connection_call('sd_ble_gap_sec_params_reply', r, ' status 0x%02X%s params %s keyset %s' % (
                status, ' (pairing not supported)' if status == 0x85 else '', 'null' if r[2] == 0 else '0x%08X' % r[2],
                'null' if r[3] == 0 else '0x%08X' % r[3]), lambda: chipsharp_sd.pair, answer)

        def chipsharp_sd_user_mem_reply(r):
            def answer():
                c = chipsharp_sd.prepare
                chipsharp_sd.prepare = None
                if r[1] == 0:
                    chipsharp_sd.after.append('phone 0 prepare %s refused (no memory for queued writes)' % c['text'])
                return 0x0, ''
            return chipsharp_sd_connection_call('sd_ble_user_mem_reply', r, ' block %s' % (
                'null' if r[1] == 0 else '0x%08X' % r[1]), lambda: chipsharp_sd.prepare is not None, answer)

        def chipsharp_sd_disconnect(r):
            reason = r[1] & 0xFF
            def answer():
                if reason not in (0x13, 0x3B):
                    # BLE_HCI_REMOTE_USER_TERMINATED_CONNECTION or BLE_HCI_CONN_INTERVAL_UNACCEPTABLE (ble_gap.h)
                    return 0x7, ''
                chipsharp_sd.dropping = True
                link = chipsharp_sd.link
                connection = chipsharp_sd.connection
                def gone(t):
                    if chipsharp_sd.link == link:
                        chipsharp_emit('phone 0 dropped')
                        chipsharp_sd_ended()
                        # BLE_HCI_LOCAL_HOST_TERMINATED_CONNECTION: the chip ended the link
                        chipsharp_sd_gap_event(0x11, connection, [0x16], ' reason 0x16')
                chipsharp_sd_later(1, gone)
                return 0x0, ''
            return chipsharp_sd_connection_call('sd_ble_gap_disconnect', r, ' reason 0x%02X' % reason,
                lambda: not chipsharp_sd.dropping, answer)

        # ---- Step 5: what the SoftDevice keeps of the chip, through its calls (nrf_soc.h): the flash (NVMC), TEMP, POWER's USB
        # events and GPREGRET

        def chipsharp_sd_soc(event):
            chipsharp_sd.soc_events.append(event)
            chipsharp_sd_pend()

        def chipsharp_sd_flash_ended(ms, done, text):
            # the operation's end (its time from the Product Specification's tERASEPAGE and tWRITE), its SoC event; or, a
            # 'flash error' step before it, NRF_EVT_FLASH_OPERATION_ERROR and the flash as it was
            def ended(t):
                chipsharp_sd.flash_busy = False
                if chipsharp_sd.flash_errors > 0:
                    chipsharp_sd.flash_errors -= 1
                    chipsharp_emit('sd 0 flash error, nothing done')
                    chipsharp_sd_soc(3)
                    return
                done()
                chipsharp_emit('sd 0 flash %s' % text)
                chipsharp_sd_soc(2)
            chipsharp_sd_later(ms, ended)

        def chipsharp_sd_flash_check(address, count):
            # nrf_soc.h: NRF_ERROR_INVALID_ADDR past the flash, NRF_ERROR_FORBIDDEN outside the application's flash (the MBR's
            # and the SoftDevice's, below the program), NRF_ERROR_BUSY while an operation is not done
            if address + count > chipsharp_sd_flash_end:
                return 0x10
            if address < 0x26000:
                return 0xF
            if chipsharp_sd.flash_busy:
                return 0x11
            return 0

        def chipsharp_sd_page_erase(r):
            page = r[0]
            address = page * chipsharp_sd_page
            def erase():
                for at in range(address, address + chipsharp_sd_page, 4):
                    chipsharp_bus.WriteDoubleWord(at, 0xFFFFFFFF)
            def act():
                code = chipsharp_sd_flash_check(address, chipsharp_sd_page) if page < 256 else 0x10
                if code != 0:
                    return code, ''
                if not chipsharp_sd.enabled:
                    # "If the SoftDevice is not enabled no event will be generated, and this call will return NRF_SUCCESS
                    # when the erase has been completed"
                    erase()
                    return 0x0, ', erased'
                chipsharp_sd.flash_busy = True
                chipsharp_sd_flash_ended(chipsharp_sd_erase_ms, erase, 'erased page %d' % page)
                return 0x0, ''
            return 'sd_flash_page_erase page %d (0x%08X)' % (page, address), act

        def chipsharp_sd_flash_write(r):
            to = r[0]
            source = r[1]
            words = r[2]
            given = chipsharp_sd_bytes(source, 4 * min(words, 64)) if source != 0 and words > 0 else []
            text = 'sd_flash_write 0x%08X words %d %s%s' % (to, words, chipsharp_sd_value_text(given),
                ' ...' if words > 64 else '')
            def write():
                for i in range(words):
                    at = to + 4 * i
                    chipsharp_bus.WriteDoubleWord(at, chipsharp_bus.ReadDoubleWord(at) & chipsharp_sd_word(source + 4 * i))
            def act():
                if to % 4 != 0 or source % 4 != 0 or source == 0:
                    return 0x10, ''
                if words == 0 or words > chipsharp_sd_page // 4:
                    return 0x9, ''
                code = chipsharp_sd_flash_check(to, 4 * words)
                if code != 0:
                    return code, ''
                if not chipsharp_sd.enabled:
                    write()
                    return 0x0, ', written'
                chipsharp_sd.flash_busy = True
                kept = chipsharp_sd_bytes(source, 4 * words)
                def checked():
                    # "The data in the p_src buffer should not be modified before the NRF_EVT_FLASH_OPERATION_SUCCESS or the
                    # NRF_EVT_FLASH_OPERATION_ERROR have been received"
                    if chipsharp_sd_bytes(source, 4 * words) != kept:
                        chipsharp_emit('sd 0 sd_flash_write source changed before its event')
                    write()
                chipsharp_sd_flash_ended(max(chipsharp_sd_word_ms * words, chipsharp_sd_write_least_ms), checked, 'written 0x%08X words %d' % (to, words))
                return 0x0, ''
            return text, act

        def chipsharp_sd_temp_get(r):
            def act():
                if r[0] == 0:
                    return 0x10, ''
                chipsharp_bus.WriteDoubleWord(r[0], chipsharp_sd.temperature & 0xFFFFFFFF)
                return 0x0, ', %d (%.2f C)' % (chipsharp_sd.temperature, chipsharp_sd.temperature * 0.25)
            return 'sd_temp_get', act

        def chipsharp_sd_usb_enable(name, key):
            def call(r):
                def act():
                    chipsharp_sd.usb_events[key] = (r[0] & 0xFF) != 0
                    return 0x0, ''
                return '%s %d' % (name, r[0] & 0xFF), act
            return call

        def chipsharp_sd_usb_text(status):
            names = [name for bit, name in [(1, 'vbusdetect'), (2, 'outputrdy')] if status & bit]
            return ' '.join(names) if names else 'none'

        def chipsharp_sd_usbregstatus_get(r):
            def act():
                if r[0] == 0:
                    return 0x10, ''
                chipsharp_bus.WriteDoubleWord(r[0], chipsharp_sd.usb_status)
                return 0x0, ', ' + chipsharp_sd_usb_text(chipsharp_sd.usb_status)
            return 'sd_power_usbregstatus_get', act

        def chipsharp_sd_gpregret(name, setting):
            def call(r):
                def act():
                    if r[0] > 1:
                        return 0x7, ''
                    if setting:
                        chipsharp_sd.gpregret[r[0]] |= r[1] & 0xFF
                    else:
                        chipsharp_sd.gpregret[r[0]] &= ~r[1] & 0xFF
                    return 0x0, ', gpregret 0x%02X' % chipsharp_sd.gpregret[r[0]]
                return '%s id %d mask 0x%02X' % (name, r[0], r[1] & 0xFF), act
            return call

        chipsharp_sd_calls = {
            16: chipsharp_sd_enable, 66: chipsharp_sd_hfclk_request, 68: chipsharp_sd_hfclk_is_running, 75: chipsharp_sd_soc_event,
            96: chipsharp_sd_ble_enable, 97: chipsharp_sd_evt_get, 98: chipsharp_sd_vs_add, 102: chipsharp_sd_user_mem_reply,
            105: chipsharp_sd_cfg_set, 114: chipsharp_sd_configure, 115: chipsharp_sd_start, 116: chipsharp_sd_stop,
            118: chipsharp_sd_disconnect, 124: chipsharp_sd_name, 127: chipsharp_sd_sec_params_reply,
            143: chipsharp_sd_phy_update, 144: chipsharp_sd_data_length_update, 168: chipsharp_sd_service_add,
            170: chipsharp_sd_characteristic_add, 172: chipsharp_sd_value_set, 174: chipsharp_sd_hvx,
            177: chipsharp_sd_sys_attr_set, 181: chipsharp_sd_mtu_reply,
            40: chipsharp_sd_page_erase, 41: chipsharp_sd_flash_write,
            60: chipsharp_sd_gpregret('sd_power_gpregret_set', True), 61: chipsharp_sd_gpregret('sd_power_gpregret_clr', False),
            76: chipsharp_sd_temp_get, 77: chipsharp_sd_usb_enable('sd_power_usbpwrrdy_enable', 'pwrrdy'),
            78: chipsharp_sd_usb_enable('sd_power_usbdetected_enable', 'detected'),
            79: chipsharp_sd_usb_enable('sd_power_usbremoved_enable', 'removed'), 80: chipsharp_sd_usbregstatus_get}

        # An SVC: the caller's stacked registers at frame (r0-r3, r12, lr, pc, xpsr), its number in the SVC instruction
        # before the stacked pc. First the bytes the SoftDevice advertises from, as given; then the call (refused by the
        # API's state: the SoC's and the BLE stack's calls before sd_softdevice_enable, the GAP's, the GATT server's and the BLE
        # stack's own but sd_ble_enable and sd_ble_cfg_set before sd_ble_enable), its result into the frame's r0, its line.
        def chipsharp_sd_call(cpu, at, width, frame):
            r = [chipsharp_sd_word(frame + 4 * i) for i in range(4)]
            svc = chipsharp_sd_byte(chipsharp_sd_word(frame + 24) - 2)
            if chipsharp_sd.advertising and chipsharp_sd.buffer is not None:
                now = chipsharp_sd_bytes(chipsharp_sd.buffer[0], chipsharp_sd.buffer[1])
                if now != chipsharp_sd.kept:
                    chipsharp_emit('sd 0 sd_advertising_changed %s' % chipsharp_sd_hex(now))
                    chipsharp_sd.kept = now
            if svc not in chipsharp_sd_calls:
                text, code, more = 'sd_unknown', 0x6, ''
            else:
                text, act = chipsharp_sd_calls[svc](r)
                if svc != 16 and not (0x20 <= svc < 0x2C) and not chipsharp_sd.enabled:
                    # nrf_soc.h: SOC_SVC_BASE 0x20, "SVCs that are available when the SoftDevice is disabled", to 0x2B
                    code, more = 0x2, ''
                elif (svc >= 0x6C or svc in (97, 98, 102)) and not chipsharp_sd.ble_enabled:
                    code, more = 0x8, ''
                else:
                    code, more = act()
            chipsharp_bus.WriteDoubleWord(frame, code)
            chipsharp_emit('sd %d %s -> %s' % (svc, text, chipsharp_sd_result(code, more)))
            after = chipsharp_sd.after
            chipsharp_sd.after = []
            for line in after:
                chipsharp_emit(line)

        chipsharp_bus.AddWatchpointHook(MAILBOX, SysbusAccessWidth.DoubleWord, Access.Write, chipsharp_sd_call)

        # The failure stop, as a debugger sees it: its BKPT halts a debugger in chipsharp_halt_failure, and Renode, which is
        # no debugger, turns it into a HardFault as a chip on its own does, which the MBR forwards (into the erased flash,
        # with no SoftDevice: the core stays there). So the run is told where the program stopped (RenodeRun's "stop").
        def chipsharp_sd_failure_stop(cpu, address):
            chipsharp_emit('stop 0 chipsharp_halt_failure')

        try:
            chipsharp_machine['sysbus.cpu'].AddHook(chipsharp_bus.GetSymbolAddress('chipsharp_halt_failure'),
                chipsharp_sd_failure_stop)
        except Exception:
            pass

        # USBD (step 5), plain memory in the overlay, Renode's nRF52840 having none: the USB console's driver turning it on
        # (ENABLE, 0x500) and showing the device to the PC (USBPULLUP, 0x504), as VBUS comes and goes
        def chipsharp_sd_usbd(name):
            def written(cpu, at, width, value):
                chipsharp_emit('usb 0 usbd %s %d' % (name, value))
            return written

        chipsharp_watch(0x40027500, chipsharp_sd_usbd('enable'))
        chipsharp_watch(0x40027504, chipsharp_sd_usbd('pullup'))

        # The USB console's PC (the touch step): control requests on endpoint 0, as USBD presents them to the driver
        chipsharp_usbd = 0x40027000

        class ChipSharpUsbHost:
            def __init__(self):
                self.requests = []
                self.current = None
                self.moved = None

        chipsharp_usb_host = ChipSharpUsbHost()

        def chipsharp_usbd_set(offset, value):
            chipsharp_bus.WriteDoubleWord(chipsharp_usbd + offset, value)

        def chipsharp_usbd_get(offset):
            return chipsharp_bus.ReadDoubleWord(chipsharp_usbd + offset)

        def chipsharp_usbd_interrupt():
            chipsharp_bus.WriteDoubleWord(0xE000E200 + 4 * (39 // 32), 1 << (39 % 32))

        # the next request's SETUP: its 8 bytes, EVENTS_EP0SETUP, the interrupt
        def chipsharp_usb_host_next(t=None):
            host = chipsharp_usb_host
            if len(host.requests) == 0:
                return
            host.current = host.requests.pop(0)
            host.moved = None
            setup = host.current[1]
            for i in range(8):
                chipsharp_usbd_set(0x480 + 4 * i, setup[i])
            chipsharp_usbd_set(0x15C, 1)
            chipsharp_usbd_interrupt()

        def chipsharp_usb_host_ended(answer):
            host = chipsharp_usb_host
            if host.current is None:
                return
            chipsharp_emit('usb 0 host %s -> %s' % (host.current[0], answer))
            host.current = None
            chipsharp_sd_later(1, chipsharp_usb_host_next)

        # TASKS_EP0RCVOUT: the PC's OUT packet of the data stage comes (SIZE.EPOUT[0], EVENTS_EP0DATADONE)
        def chipsharp_usbd_receive(cpu, at, width, value):
            host = chipsharp_usb_host
            if host.current is not None and host.current[2] is not None:
                chipsharp_usbd_set(0x4A0, len(host.current[2]))
                chipsharp_usbd_set(0x128, 1)
                chipsharp_usbd_interrupt()

        # TASKS_STARTEPOUT[0]: EasyDMA moves it into RAM (at most MAXCNT bytes), EVENTS_ENDEPOUT[0] at once
        def chipsharp_usbd_move(cpu, at, width, value):
            host = chipsharp_usb_host
            if host.current is None or host.current[2] is None:
                return
            data = host.current[2]
            count = min(len(data), chipsharp_usbd_get(0x704))
            to = chipsharp_usbd_get(0x700)
            for i in range(count):
                chipsharp_bus.WriteByte(to + i, data[i])
            chipsharp_usbd_set(0x708, count)
            chipsharp_usbd_set(0x130, 1)
            host.moved = count

        def chipsharp_usbd_status(cpu, at, width, value):
            moved = chipsharp_usb_host.moved
            chipsharp_usb_host_ended('status' if moved is None else 'data %d, status' % moved)

        def chipsharp_usbd_stall(cpu, at, width, value):
            chipsharp_usb_host_ended('stall')

        # a system reset restarts the SoftDevice with the chip (Renode restarts the core at the MBR, and the program after
        # it): its state afresh but what a reset leaves, GPREGRET (retained: PS "POWER"), VBUS (the cable's) and the
        # script's die temperature and flash errors; the PC's requests not done are dropped
        def chipsharp_system_reset(cpu, at, width, value):
            global chipsharp_sd
            if (value & 0xFFFF0004) == 0x05FA0004:
                chipsharp_emit('usb 0 system reset')
                old = chipsharp_sd
                chipsharp_sd = ChipSharpSoftDevice(old.ram_base)
                chipsharp_sd.gpregret = old.gpregret
                chipsharp_sd.usb_status = old.usb_status
                chipsharp_sd.temperature = old.temperature
                chipsharp_sd.flash_errors = old.flash_errors
                chipsharp_usb_host.requests = []
                chipsharp_usb_host.current = None

        chipsharp_watch(0x4002704C, chipsharp_usbd_receive)
        chipsharp_watch(0x40027028, chipsharp_usbd_move)
        chipsharp_watch(0x40027050, chipsharp_usbd_status)
        chipsharp_watch(0x40027054, chipsharp_usbd_stall)
        chipsharp_watch(0xE000ED0C, chipsharp_system_reset)

        # ---- The phone (Bluetooth LE step 4): a script's steps at their times in milliseconds of virtual time, each line
        # "<ms> <step> [arguments]" as the PC stand-in's CHIPSHARP_BLE_SCRIPT (connect, disconnect, subscribe <uuid>,
        # unsubscribe <uuid>, write <uuid> [bytes], read <uuid>, end), and the SoftDevice's own requests (mtu <n>, phy
        # <1m|2m|coded>, datalength <octets>, pair, prepare <uuid>, timeout). Each step writes "phone 0 <step>" into the events
        # with what it read, and " refused (<why>)" as the PC's phone does; a connect waits until the chip advertises
        # connectable, and holds back the steps after it.

        class ChipSharpStep:
            def __init__(self, number, ms, name, uuid, values, number_argument):
                self.number = number
                self.ms = ms
                self.name = name
                self.uuid = uuid
                self.values = values
                self.argument = number_argument

        chipsharp_sd_step_names = ['connect', 'disconnect', 'subscribe', 'unsubscribe', 'write', 'read', 'end', 'mtu', 'phy',
            'datalength', 'pair', 'prepare', 'timeout', 'vbus', 'flash', 'temperature', 'touch']

        def chipsharp_sd_steps(lines):
            steps = []
            before = 0
            for number in range(len(lines)):
                line = lines[number].strip()
                if line == '' or line.startswith('#'):
                    continue
                words = line.split()
                where = 'line %d of the Bluetooth LE phone\'s script, "%s"' % (number + 1, line)
                try:
                    ms = float(words[0])
                except ValueError:
                    raise Exception('%s: "%s" is not a time in milliseconds' % (where, words[0]))
                if ms < before:
                    raise Exception('%s: its time is before the step above\'s' % where)
                before = ms
                name = words[1].lower() if len(words) > 1 else ''
                if name not in chipsharp_sd_step_names:
                    raise Exception('%s: there is no step "%s" (the steps are %s)' % (where, name, ', '.join(chipsharp_sd_step_names)))
                uuid = None
                values = []
                argument = None
                rest = words[2:]
                if name in ('subscribe', 'unsubscribe', 'write', 'read', 'prepare'):
                    if len(rest) == 0:
                        raise Exception('%s: %s needs a UUID' % (where, name))
                    uuid = rest[0].upper()
                    rest = rest[1:]
                if name == 'write':
                    for word in rest:
                        if len(word) != 2:
                            raise Exception('%s: "%s" is not a byte (two hex digits)' % (where, word))
                        values.append(int(word, 16))
                    rest = []
                if name in ('mtu', 'datalength', 'touch'):
                    if len(rest) != 1:
                        raise Exception('%s: %s needs a number' % (where, name))
                    argument = int(rest[0])
                    rest = []
                if name == 'phy':
                    if len(rest) != 1 or rest[0].lower() not in ('1m', '2m', 'coded'):
                        raise Exception('%s: phy needs 1m, 2m or coded' % where)
                    argument = {'1m': 1, '2m': 2, 'coded': 4}[rest[0].lower()]
                    rest = []
                if name == 'vbus':
                    if len(rest) != 1 or rest[0].lower() not in ('on', 'off'):
                        raise Exception('%s: vbus needs on or off' % where)
                    argument = rest[0].lower()
                    rest = []
                if name == 'flash':
                    if len(rest) != 1 or rest[0].lower() != 'error':
                        raise Exception('%s: flash needs error' % where)
                    argument = 'error'
                    rest = []
                if name == 'temperature':
                    try:
                        argument = float(rest[0]) if len(rest) == 1 else None
                    except ValueError:
                        argument = None
                    if argument is None:
                        raise Exception('%s: temperature needs degrees Celsius' % where)
                    rest = []
                if len(rest) > 0:
                    raise Exception('%s: "%s" is more than %s takes' % (where, ' '.join(rest), name))
                steps.append(ChipSharpStep(number + 1, ms, name, uuid, values, argument))
            return steps

        class ChipSharpPhone:
            def __init__(self, steps):
                self.steps = steps
                self.at = 0
                self.ended = False

        chipsharp_sd_phone = ChipSharpPhone(chipsharp_sd_steps(PHONE_SCRIPT))

        def chipsharp_sd_phone_line(step, why=None, value=None):
            text = 'phone 0 %s' % step.name
            if step.uuid is not None:
                text += ' %s' % step.uuid
            if step.name == 'write':
                text += ''.join([' %02X' % v for v in step.values])
            if step.argument is not None:
                text += ' %s' % (chipsharp_sd_phys[step.argument] if step.name == 'phy' else step.argument)
            if value is not None:
                text += ''.join([' %02X' % v for v in value])
            if why is not None:
                text += ' refused (%s)' % why
            chipsharp_emit(text)

        def chipsharp_sd_by_uuid(text):
            for c in chipsharp_sd.characteristics:
                if c['text'] == text:
                    return c
            return None

        # Takes a step; False when it waits (a connect while the chip does not advertise connectable, or is still connected).
        def chipsharp_sd_take(step):
            sd = chipsharp_sd
            if step.name == 'vbus':
                # VBUS on the USB connector: USBREGSTATUS's VBUSDETECT, and 1 ms later OUTPUTRDY (the USB regulator ready); off,
                # both gone. Each the SoftDevice's SoC event when the program asked for it (sd_power_usb*_enable)
                if step.argument == 'on':
                    chipsharp_emit('usb 0 vbus on')
                    sd.usb_status = 1
                    if sd.usb_events['detected']:
                        chipsharp_sd_soc(10)
                    def ready(t):
                        if sd.usb_status & 1:
                            sd.usb_status = 3
                            chipsharp_emit('usb 0 vbus ready')
                            if sd.usb_events['pwrrdy']:
                                chipsharp_sd_soc(9)
                    chipsharp_sd_later(1, ready)
                else:
                    chipsharp_emit('usb 0 vbus off')
                    sd.usb_status = 0
                    if sd.usb_events['removed']:
                        chipsharp_sd_soc(11)
                return True
            if step.name == 'touch':
                # the PC opens the USB console's port at the speed and closes it (once the device's pull-up is on): the line
                # coding, then the control line state with DTR and RTS on, then off
                if chipsharp_usbd_get(0x504) == 0:
                    return False
                baud = step.argument
                chipsharp_emit('usb 0 host touch %d' % baud)
                chipsharp_usb_host.requests = [
                    ('SET_LINE_CODING %d' % baud, [0x21, 0x20, 0, 0, 0, 0, 7, 0], chipsharp_sd_le32(baud) + [0, 0, 8]),
                    ('SET_CONTROL_LINE_STATE 3', [0x21, 0x22, 3, 0, 0, 0, 0, 0], None),
                    ('SET_CONTROL_LINE_STATE 0', [0x21, 0x22, 0, 0, 0, 0, 0, 0], None)]
                chipsharp_usb_host_next()
                return True
            if step.name == 'flash':
                # the next flash operation the SoftDevice takes ends with NRF_EVT_FLASH_OPERATION_ERROR, the flash unchanged
                chipsharp_emit('sd 0 flash error next')
                sd.flash_errors += 1
                return True
            if step.name == 'temperature':
                sd.temperature = int(round(step.argument * 4))
                chipsharp_emit('sd 0 temperature %.2f C' % (sd.temperature * 0.25))
                return True
            if step.name == 'end':
                chipsharp_sd_phone_line(step)
                chipsharp_sd_phone.ended = True
                return True
            if step.name == 'connect':
                if not sd.advertising or sd.adv_type != 0x01 or sd.connection is not None:
                    return False
                # one link, handle 0: the set stops advertising (BLE_GAP_EVT_CONNECTED); a random static address, a 7.5 ms
                # interval, no latency, a 4 s supervision timeout; the advertising set's handle and its buffers given back
                sd.advertising = False
                sd.connection = 0
                sd.link += 1
                chipsharp_sd_phone_line(step)
                buffer = sd.buffer if sd.buffer is not None else (0, 0)
                params = ([0x02, 0x11, 0x22, 0x33, 0x44, 0x55, 0xC6, 1] + chipsharp_sd_le16(6) + chipsharp_sd_le16(6)
                    + chipsharp_sd_le16(0) + chipsharp_sd_le16(400) + [sd.handle if sd.handle is not None else 0xFF, 0, 0, 0]
                    + chipsharp_sd_le32(buffer[0]) + chipsharp_sd_le16(buffer[1]) + [0, 0] + chipsharp_sd_le32(0)
                    + chipsharp_sd_le16(0) + [0, 0])
                chipsharp_sd_gap_event(0x10, 0, params, ' role periph')
                return True
            if sd.connection is None or sd.dropping:
                chipsharp_sd_phone_line(step, 'not connected')
                return True
            if step.name == 'disconnect':
                connection = sd.connection
                chipsharp_sd_phone_line(step)
                chipsharp_sd_ended()
                # BLE_HCI_REMOTE_USER_TERMINATED_CONNECTION: the phone ended the link
                chipsharp_sd_gap_event(0x11, connection, [0x13], ' reason 0x13')
                return True
            if step.name == 'mtu':
                chipsharp_sd_phone_line(step)
                sd.mtu = step.argument
                chipsharp_sd_gatts_event(0x55, sd.connection, chipsharp_sd_le16(step.argument), ' client_rx_mtu %d' % step.argument)
                return True
            if step.name == 'phy':
                chipsharp_sd_phone_line(step)
                sd.phy = step.argument
                chipsharp_sd_gap_event(0x21, sd.connection, [step.argument, step.argument], ' tx %s rx %s' % (
                    chipsharp_sd_phys[step.argument], chipsharp_sd_phys[step.argument]))
                return True
            if step.name == 'datalength':
                chipsharp_sd_phone_line(step)
                octets = step.argument
                us = (octets + 14) * 8
                chipsharp_sd_gap_event(0x23, sd.connection, chipsharp_sd_le16(octets) + chipsharp_sd_le16(octets)
                    + chipsharp_sd_le16(us) + chipsharp_sd_le16(us), ' tx %d rx %d' % (octets, octets))
                return True
            if step.name == 'pair':
                chipsharp_sd_phone_line(step)
                sd.pair = True
                # ble_gap_sec_params_t: bond, then io_caps BLE_GAP_IO_CAPS_NONE (3) in bits 4-6; keys of 7 to 16 bytes
                chipsharp_sd_gap_event(0x13, sd.connection, [0x31, 7, 16, 0, 0], ' bond')
                return True
            if step.name == 'timeout':
                chipsharp_sd_phone_line(step)
                chipsharp_sd_gatts_event(0x56, sd.connection, [0], ' src protocol')
                return True
            c = chipsharp_sd_by_uuid(step.uuid)
            if c is None:
                chipsharp_sd_phone_line(step, 'not in the table')
                return True
            if step.name == 'read':
                if c['read'] == 0:
                    chipsharp_sd_phone_line(step, 'not readable')
                else:
                    chipsharp_sd_phone_line(step, value=c['value'])
                return True
            if step.name in ('write', 'prepare'):
                if c['write'] == 0:
                    chipsharp_sd_phone_line(step, 'not writable')
                elif step.name == 'prepare':
                    chipsharp_sd_phone_line(step)
                    sd.prepare = c
                    chipsharp_sd_event(0x01, chipsharp_sd_le16(sd.connection) + [0, 0, 1], 'conn %d gatts_queued_writes' % sd.connection)
                elif len(step.values) > c['max']:
                    chipsharp_sd_phone_line(step, 'too long, max %d' % c['max'])
                else:
                    chipsharp_sd_phone_line(step)
                    c['value'] = list(step.values)
                    chipsharp_sd_written(c, c['handle'], list(step.values))
                return True
            # subscribe, unsubscribe: the CCCD; with the system attributes unknown, BLE_GATTS_EVT_SYS_ATTR_MISSING first and the
            # write held until sd_ble_gatts_sys_attr_set
            if c['cccd'] == 0:
                chipsharp_sd_phone_line(step, 'no notifications')
                return True
            chipsharp_sd_phone_line(step)
            on = step.name == 'subscribe'
            if not sd.sys_attr:
                sd.held.append((c, on))
                if not sd.missing_sent:
                    sd.missing_sent = True
                    chipsharp_sd_gatts_event(0x52, sd.connection, [0], ' hint 0')
                return True
            c['cccd_value'] = 1 if on else 0
            chipsharp_sd_written(c, c['cccd'], [1 if on else 0, 0])
            return True

        def chipsharp_sd_tick(t):
            phone = chipsharp_sd_phone
            while phone.at < len(phone.steps) and not phone.ended:
                step = phone.steps[phone.at]
                if step.ms > chipsharp_now() + 0.000001:
                    chipsharp_sd_later(step.ms - chipsharp_now(), chipsharp_sd_tick)
                    return
                if not chipsharp_sd_take(step):
                    chipsharp_sd_later(1, chipsharp_sd_tick)
                    return
                phone.at += 1

        if len(chipsharp_sd_phone.steps) > 0:
            chipsharp_sd_later(chipsharp_sd_phone.steps[0].ms, chipsharp_sd_tick)


        """;
}
