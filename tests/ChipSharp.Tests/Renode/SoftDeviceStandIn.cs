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
/// </list>
/// What it is not: a radio. Nothing is sent; no event comes back (step 4's stand-in raises SWI2 with scripted events).
/// </summary>
/// <param name="Info">The bytes at 0x3000 (the SoftDevice's information structure); null for none, the flash erased.</param>
/// <param name="RamBase">The least APP_RAM_BASE its sd_ble_enable accepts.</param>
internal sealed record SoftDeviceStandIn(byte[]? Info, uint RamBase)
{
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

    /// <summary>The overlay's addition: the mailbox, a page of plain memory on the system bus.</summary>
    public const string Overlay = """
        softDeviceStandIn: Memory.ArrayMemory @ sysbus 0x4003F000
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

    /// <summary>The run's Python for the stand-in (after <see cref="RenodeScript.Common"/>): its state, the calls, the hook.</summary>
    public string Script() => SvcScript.Replace("RAM_BASE", string.Create(CultureInfo.InvariantCulture, $"0x{RamBase:X8}"),
        StringComparison.Ordinal).Replace("MAILBOX", string.Create(CultureInfo.InvariantCulture, $"0x{Mailbox:X8}"),
        StringComparison.Ordinal);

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
    /// The SVC handler (the specification: Nrf52840BleRenodeTests.cs's first comment). The values are S140 6.1.1's API
    /// headers': the SVC numbers (nrf_sdm.h SDM_SVC_BASE 0x10; nrf_soc.h SOC_SVC_BASE_NOT_AVAILABLE 0x2C; ble_ranges.h
    /// BLE_SVC_BASE 0x60, BLE_GAP_SVC_BASE 0x6C), the results (nrf_error.h, nrf_error_sdm.h, ble_err.h), the structures
    /// read (nrf_sdm.h nrf_clock_lf_cfg_t and NRF_CLOCK_LF_ACCURACY_*; ble_types.h ble_data_t; ble_gap.h
    /// ble_gap_adv_data_t, ble_gap_adv_params_t, ble_gap_conn_sec_mode_t, BLE_GAP_ADV_TYPE_*), the interrupts and priority
    /// levels the SoftDevice keeps (nrf_nvic.h __NRF_NVIC_SD_IRQS_0, __NRF_NVIC_SD_IRQ_PRIOS), the RAM's end (the nRF52840's
    /// 256 KB from 0x20000000). RAM_BASE and MAILBOX are replaced by the run's.
    /// </summary>
    private const string SvcScript = """
        chipsharp_sd_names = {
            0x0: 'NRF_SUCCESS', 0x2: 'NRF_ERROR_SOFTDEVICE_NOT_ENABLED', 0x4: 'NRF_ERROR_NO_MEM',
            0x6: 'NRF_ERROR_NOT_SUPPORTED', 0x8: 'NRF_ERROR_INVALID_STATE', 0x9: 'NRF_ERROR_INVALID_LENGTH',
            0x10: 'NRF_ERROR_INVALID_ADDR', 0x1001: 'NRF_ERROR_SDM_INCORRECT_INTERRUPT_CONFIGURATION',
            0x3004: 'BLE_ERROR_INVALID_ADV_HANDLE'}
        chipsharp_sd_ppm = [250, 500, 150, 100, 75, 50, 30, 20, 10, 5, 2, 1]
        chipsharp_sd_irqs = [0, 1, 8, 11, 12, 13, 14, 15, 25, 30]
        chipsharp_sd_ram_end = 0x20040000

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

        chipsharp_sd = ChipSharpSoftDevice(RAM_BASE)

        def chipsharp_sd_byte(address):
            return chipsharp_bus.ReadByte(address) & 0xFF

        def chipsharp_sd_half(address):
            return chipsharp_sd_byte(address) | (chipsharp_sd_byte(address + 1) << 8)

        def chipsharp_sd_word(address):
            return chipsharp_sd_half(address) | (chipsharp_sd_half(address + 2) << 16)

        def chipsharp_sd_bytes(address, count):
            return [chipsharp_sd_byte(address + i) for i in range(count)]

        def chipsharp_sd_hex(values):
            return ' '.join(['%02X' % value for value in values])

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
                return (0x8 if chipsharp_sd.ble_enabled else 0x0), ''
            return 'sd_ble_cfg_set 0x%02X' % r[0], act

        def chipsharp_sd_name(r):
            count = r[2] & 0xFFFF
            name = ''.join([chr(b) if 32 <= b < 127 and b != 34 else '\\x%02X' % b for b in chipsharp_sd_bytes(r[1], count)])
            if r[0] == 0:
                write = 'null'
            else:
                mode = chipsharp_sd_byte(r[0])
                sm = mode & 0xF
                lv = mode >> 4
                write = 'none' if (sm, lv) == (0, 0) else 'open' if (sm, lv) == (1, 1) else 'sm %d lv %d' % (sm, lv)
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
            return 'sd_clock_hfclk_request', lambda: (0x0, '')

        def chipsharp_sd_hfclk_is_running(r):
            def act():
                if r[0] != 0:
                    chipsharp_bus.WriteByte(r[0], 1)
                return 0x0, ', running'
            return 'sd_clock_hfclk_is_running', act

        chipsharp_sd_calls = {
            16: chipsharp_sd_enable, 66: chipsharp_sd_hfclk_request, 68: chipsharp_sd_hfclk_is_running,
            96: chipsharp_sd_ble_enable, 105: chipsharp_sd_cfg_set, 114: chipsharp_sd_configure, 115: chipsharp_sd_start,
            116: chipsharp_sd_stop, 124: chipsharp_sd_name}

        # An SVC: the caller's stacked registers at frame (r0-r3, r12, lr, pc, xpsr), its number in the SVC instruction
        # before the stacked pc. First the bytes the SoftDevice advertises from, as given; then the call (refused by the
        # API's state: the SoC's and the BLE stack's calls before sd_softdevice_enable, the GAP's before sd_ble_enable),
        # its result into the frame's r0, its line.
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
                if svc != 16 and not chipsharp_sd.enabled:
                    code, more = 0x2, ''
                elif svc >= 0x6C and not chipsharp_sd.ble_enabled:
                    code, more = 0x8, ''
                else:
                    code, more = act()
            chipsharp_bus.WriteDoubleWord(frame, code)
            chipsharp_emit('sd %d %s -> %s' % (svc, text, chipsharp_sd_result(code, more)))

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


        """;
}
