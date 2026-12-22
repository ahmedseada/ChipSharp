using System.Text;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Qemu;

/// <summary>How a run in QEMU ended.</summary>
internal enum QemuStop
{
    /// <summary>
    /// The program ended: the CPU reached a WAITI of chipsharp_halt with nothing to wake it: its level masks the
    /// interrupts, or none is enabled, or (events running on) the CPUs then sleep there with no timer set.
    /// </summary>
    Finished,

    /// <summary>The program failed: the CPU reached a BREAK of chipsharp_halt_failure at a level that takes it.</summary>
    Failed,

    /// <summary>The time ran out with the program still running (or the program never started).</summary>
    TimeUp,

    /// <summary>The chip reset itself (a watchdog, a software reset): QEMU, run with -no-reboot, ended the run.</summary>
    Reset,

    /// <summary>UART0 said one of the texts the run waited for (<see cref="QemuOptions.Until"/>).</summary>
    Said,
}

/// <summary>Bytes sent to a UART's receiver: when the program starts, or once that many simulated milliseconds have passed.</summary>
internal sealed record QemuSend(int Uart, byte[] Bytes, double? AtMilliseconds = null);

/// <summary>What to run in QEMU, and how.</summary>
internal sealed record QemuOptions
{
    /// <summary>The shift of -icount: 2^shift ns an instruction, 4 ns at 2 (the pace of a 240 MHz core).</summary>
    public const int DefaultShift = 2;

    public required QemuMachine Machine { get; init; }

    /// <summary>An ELF QEMU loads into the chip's RAM itself (-kernel), the ROM left out: the CPU starts at its entry.</summary>
    public string? Kernel { get; init; }

    /// <summary>
    /// A flash image the ROM boots (-drive if=mtd): a full one (2, 4, 8 or 16 MB, as esptool merge-bin makes it), or an ESP
    /// image, which the runner puts where the ROM loads its second stage from (<see cref="QemuMachine.BootOffset"/>).
    /// </summary>
    public string? Flash { get; init; }

    /// <summary>
    /// The program's ELF, for its entry and its stops: <see cref="Kernel"/> by default. A flash image may come without
    /// (a second stage and an app of ESP-IDF's): the run then sees no entry and no stop, and UART0 is all the program's.
    /// </summary>
    public string? Symbols { get; init; }

    /// <summary>
    /// The PSRAM the machine has, in megabytes (QEMU's -m: 2 or 4 on the esp32 machine, which then answers the ESP32's
    /// quad PSRAM commands on SPI1's CS1 and maps it at 0x3f800000 once the cache is on with DRAM1 unmasked); null for
    /// none, as on a board without one.
    /// </summary>
    public int? PsramMegabytes { get; init; }

    /// <summary>
    /// Whether that PSRAM is octal (QEMU's ssi_psram device's is_octal, set with -global): it then answers the ESP32-S3R8's
    /// 16-bit commands on SPI1's CS1 (its mode registers 0x4040 and 0xC0C0, its memory 0x0000 and 0x8080) and has their
    /// mode registers (MR2's density from -m), and the esp32s3 machine maps it through the MMU's PSRAM entries; quad
    /// otherwise, as on the esp32 machine.
    /// </summary>
    public bool PsramOctal { get; init; }

    /// <summary>
    /// The chip's eFuses (the esp32 machine's nvram.esp32.efuse, from a file given with -drive): null for QEMU's own, all
    /// zero, which with APB_CTRL_DATE's bit 31 set makes an ESP32 of revision 0 (ESP-IDF's efuse_hal_get_major_chip_version);
    /// <see cref="Esp32Revision3Efuse"/> for revision 3.
    /// </summary>
    public byte[]? Efuse { get; init; }

    /// <summary>
    /// The ESP32's 124 bytes of eFuses (block 0's seven words, then blocks 1-3's eight each) with CHIP_VER_REV1 (word 3, bit
    /// 15) and CHIP_VER_REV2 (word 5, bit 20) set: with APB_CTRL_DATE's bit 31, revision 3, the ESP32-D0WD-V3's.
    /// </summary>
    public static byte[] Esp32Revision3Efuse
    {
        get
        {
            var efuse = new byte[124];
            efuse[3 * 4 + 1] = 0x80;
            efuse[5 * 4 + 2] = 0x10;
            return efuse;
        }
    }

    /// <summary>
    /// Texts that end the run as soon as a whole line of the console (UART0; the C6's USB Serial/JTAG port,
    /// <see cref="QemuMachine.ConsoleSerial"/>) has said one of them (<see cref="QemuStop.Said"/>).
    /// </summary>
    public IReadOnlyList<string> Until { get; init; } = [];

    /// <summary>How long the program may run, in simulated milliseconds from its entry.</summary>
    public double Milliseconds { get; init; } = 1000;

    /// <summary>How long the ROM (and a second stage) may take to reach the program's entry, in simulated milliseconds.</summary>
    public double BootMilliseconds { get; init; } = 2000;

    /// <summary>
    /// -icount's shift: the CPUs run 2^shift ns an instruction of QEMU's virtual time, the same every run (sleep=off: a CPU
    /// in WAITI skips to the next timer), and the limits count instructions; null runs QEMU without -icount, its time the
    /// PC's, the limits the wall clock's.
    /// </summary>
    public int? IcountShift { get; init; } = DefaultShift;

    /// <summary>How long the run may take on the wall clock, whatever the simulated time.</summary>
    public TimeSpan WallClock { get; init; } = TimeSpan.FromMinutes(3);

    public IReadOnlyList<QemuSend> Sends { get; init; } = [];

    /// <summary>The functions the stops are in: the hardware contract's.</summary>
    public string HaltFunction { get; init; } = "chipsharp_halt";

    public string FailureFunction { get; init; } = "chipsharp_halt_failure";

    /// <summary>Where the run's files go (the UARTs' bytes, QEMU's log, the flash image); a temporary folder by default.</summary>
    public string? Folder { get; init; }

    /// <summary>
    /// QEMU's OpenCores Ethernet MAC on user-mode networking (<c>-nic user,model=open_eth</c>; slirp's DHCP server gives the
    /// address 10.0.2.15): the network an ESP-IDF build's test board takes ("espIdf.network": "openeth", the Wi-Fi study,
    /// section 2.8). Without it the machine has no network card (-nodefaults).
    /// </summary>
    public bool Nic { get; init; }

    /// <summary>
    /// With <see cref="Nic"/>: the PC's TCP ports that slirp forwards to the guest's, each "host-port to guest-port"
    /// (<c>hostfwd=tcp:127.0.0.1:H-:G</c> on the NIC, the PC's loopback only), so a test on the PC reaches a server in the
    /// program (docs/hardware/net.md, "On the ESP32-S3 and ESP32": the listener reached through QEMU's hostfwd).
    /// </summary>
    public IReadOnlyList<(int Host, int Guest)> NicForwards { get; init; } = [];

    /// <summary>
    /// An SD card: the path of its disk image (<c>-drive if=sd,format=raw,file=...</c>), which QEMU's SD card model (hw/sd/sd.c)
    /// serves behind the machine's SD/MMC host, writing to the file as the card is written; its size a power of 2. Null for
    /// none, the slot empty.
    /// </summary>
    public string? SdCard { get; init; }

    /// <summary>
    /// An ESP-IDF app (src/ChipSharp.Abstractions/EspIdfBuild.cs: a program that uses Wifi): both CPUs run (ESP-IDF starts
    /// the APP CPU, and the program's task is on it), so neither is parked; and the run ends where the program's glue
    /// reaches <see cref="HaltFunction"/> (Finished) or <see cref="FailureFunction"/> (Failed), at the functions' first
    /// instruction, whatever they then do (the glue's stops are FreeRTOS's, not a WAITI or a BREAK). The run's output
    /// starts at the app's entry (ESP-IDF's call_start_cpu0): what ESP-IDF's start-up writes is in it.
    /// </summary>
    public bool EspIdf { get; init; }

    /// <summary>
    /// QEMU's trace events to log too, by name (e.g. memory_region_ops_write: every write of a peripheral's register, its
    /// address and value), into QEMU's log, the folder's qemu.log.
    /// </summary>
    public IReadOnlyList<string> Trace { get; init; } = [];
}

/// <summary>What a run in QEMU did.</summary>
internal sealed class QemuRun
{
    public required QemuStop Stop { get; init; }

    /// <summary>Why it stopped, in words.</summary>
    public required string Why { get; init; }

    /// <summary>Whether the CPU reached the program's entry.</summary>
    public required bool Started { get; init; }

    /// <summary>What UART0 sent before the program started: the ROM's lines (and a second stage's) on a flash boot.</summary>
    public required byte[] Boot { get; init; }

    /// <summary>What each UART sent from the program's start on, by number (0-2).</summary>
    public required IReadOnlyDictionary<int, byte[]> Uarts { get; init; }

    /// <summary>The instructions run from the program's entry to its stop (with -icount; else null).</summary>
    public long? Instructions { get; init; }

    /// <summary>The instructions run before the entry (the ROM's, with -icount; else null).</summary>
    public long? BootInstructions { get; init; }

    /// <summary>The simulated milliseconds from the program's entry to its stop (the wall clock's without -icount).</summary>
    public double Milliseconds { get; init; }

    /// <summary>The stop instruction the CPU stopped at; null for the other ends.</summary>
    public CpuStop? At { get; init; }

    /// <summary>The runner's notes, QEMU's log (-d guest_errors,unimp: what the program did that QEMU does not model) and its errors.</summary>
    public required string Log { get; init; }

    /// <summary>The QEMU process's id (it has ended by the time the run is returned).</summary>
    public int ProcessId { get; init; }

    /// <summary>What UART0 sent from the program's start on.</summary>
    public byte[] Uart0 => UartOf(0);

    public byte[] UartOf(int uart) => Uarts.TryGetValue(uart, out var bytes) ? bytes : [];

    /// <summary>UART0's bytes from the program's start on, as UTF-8.</summary>
    public string Text => Encoding.UTF8.GetString(Uart0);

    public override string ToString() =>
        $"{Stop}: {Why}\n--- UART0 ---\n{Encoding.UTF8.GetString(Boot)}{Text}\n" +
        string.Concat(Uarts.Where(uart => uart.Key != 0 && uart.Value.Length > 0)
            .Select(uart => $"--- serial {uart.Key} ---\n{Encoding.UTF8.GetString(uart.Value)}\n")) +
        $"--- QEMU ---\n{Log}";
}

/// <summary>
/// Runs a program in Espressif's QEMU (qemu-system-xtensa -machine esp32 or esp32s3; qemu-system-riscv32 -machine esp32c6),
/// the independent simulator of the chips' CPU, ROM, boot and console: from an ELF it loads itself or from a flash image its ROM boots, with the
/// three UARTs on sockets (both ways; QEMU also logs what each sends to a file as it sends it), its gdbstub and its QMP on
/// sockets too, all of them QEMU's connections to listeners of the runner's (no port to race for). The CPU starts stopped
/// (-S); a breakpoint at the program's entry marks where its output starts (what UART0 sent before, the files' lengths
/// then say, is the ROM's); then breakpoints at its stops (<see cref="XtensaStops"/>, <see cref="RiscVStops"/>) end the run:
/// Finished at a WAITI with nothing to wake the CPU (its level masks the interrupts, INTENABLE is 0, or the CPUs sleep there
/// with no timer set), or a RISC-V core asleep at its wfi with no timer set; Failed at a BREAK the CPU takes (PS.INTLEVEL
/// below the debug level) or an ebreak, and the chip resetting itself
/// ends QEMU (-no-reboot). The time is -icount's (see <see cref="QemuOptions.IcountShift"/>), read through QMP every 20 ms
/// of the wall clock: the limit stops the CPU (GDB's interrupt) a little after it, and an instruction count that stands
/// still (the CPUs in WAITI with no timer to wake them) ends the run at once. QEMU is quit, else killed, when the run is
/// over, and is in a job that kills it should the tests' process end first (<see cref="KillOnClose"/>).
/// </summary>
internal static partial class EspQemu
{
    /// <summary>The UARTs each machine has: QEMU's -serial 0-2.</summary>
    public const int UartCount = 3;

    private static readonly TimeSpan Reply = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);

    /// <summary>
    /// The QEMUs the tests' process runs at once: each takes a core while it runs (and memory), and the runs' wall clocks
    /// should not count the others'.
    /// </summary>
    private static readonly SemaphoreSlim Running = new(Math.Max(2, Environment.ProcessorCount / 2));

    public static async Task<QemuRun> RunAsync(QemuOptions options)
    {
        await Running.WaitAsync();
        try
        {
            return await RunOneAsync(options);
        }
        finally
        {
            Running.Release();
        }
    }

    private static async Task<QemuRun> RunOneAsync(QemuOptions options)
    {
        if (QemuTools.MissingFor(options.Machine) is { } missing)
        {
            throw new InvalidOperationException(missing);
        }

        if ((options.Kernel is null) == (options.Flash is null))
        {
            throw new ArgumentException("A run in QEMU takes a Kernel (an ELF) or a Flash image: one of them.");
        }

        var symbols = options.Symbols ?? options.Kernel;
        var owned = options.Folder is null;
        var folder = options.Folder ?? Path.Combine(Path.GetTempPath(), "chipsharp-tests", "qemu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            await using var session = new Session(options, symbols is null ? null : ElfFile.Read(symbols), folder);
            return await session.RunAsync();
        }
        finally
        {
            if (owned)
            {
                Scratch.Delete(folder);
            }
        }
    }

    /// <summary>
    /// The image QEMU's flash is made of, in <paramref name="folder"/> (QEMU writes to its flash file, so it is a copy): a
    /// full one as it is, an ESP image at the machine's <see cref="QemuMachine.BootOffset"/> in a flash of the size its
    /// header says (the board's), or the smallest it fits. An image for flash offset 0 that is not full and whose ESP image
    /// starts at the boot offset (an ESP-IDF build's Name.merged.bin on the ESP32, the bootloader at 0x1000 and 0xFF before
    /// it: src/ChipSharp.Toolchain.EspIdf/EspIdfImageFormat.cs) goes at 0, in a flash of the size that header says.
    /// </summary>
    public static string FlashImage(string image, QemuMachine machine, string folder)
    {
        var bytes = File.ReadAllBytes(image);
        var path = Path.Combine(folder, "flash.bin");
        if (QemuMachine.FlashSizes.Contains(bytes.Length))
        {
            File.WriteAllBytes(path, bytes);
            return path;
        }

        // where the ESP image's header is: first, or at the boot offset of an image for offset 0 (0xFF before it)
        var header = 0;
        var at = (int)machine.BootOffset;
        if (bytes.Length > 0 && bytes[0] != 0xE9 && machine.BootOffset > 0 && bytes.Length > machine.BootOffset
            && bytes[(int)machine.BootOffset] == 0xE9 && bytes.AsSpan(0, (int)machine.BootOffset).IndexOfAnyExcept((byte)0xFF) < 0)
        {
            header = (int)machine.BootOffset;
            at = 0;
        }

        if (bytes.Length == 0 || bytes[header] != 0xE9)
        {
            throw new ArgumentException($"'{image}' is neither a full flash image (2, 4, 8 or 16 MB) nor an ESP image (0xE9 first, " +
                $"or at 0x{machine.BootOffset:x} after 0xFF).");
        }

        // as big as the image's header says (byte 3's high nibble: the board's flash, where Storage's area ends), at least
        // big enough for it
        var declared = bytes.Length > header + 3 ? (1 << 20) << (bytes[header + 3] >> 4) : 0;
        var size = QemuMachine.FlashSizes.FirstOrDefault(size => size >= at + bytes.Length && size >= declared);
        if (size == 0)
        {
            throw new ArgumentException($"'{image}' does not fit QEMU's largest flash, 16 MB.");
        }

        var flash = new byte[size];
        Array.Fill(flash, (byte)0xFF);
        bytes.CopyTo(flash, at);
        File.WriteAllBytes(path, flash);
        return path;
    }

    /// <summary>
    /// How to run what a build made for <paramref name="machine"/> (<paramref name="image"/>: the .elf, or an image next to
    /// it): its ELF loaded by QEMU itself when every segment is in the chip's internal RAM, which is quick (no ROM: the
    /// ESP32's waits about 300 ms of QEMU's time, slowly under -icount); else, or when the program calls the ROM
    /// (<see cref="CallsRom"/>: QEMU loads no ROM with -kernel), the ROM boots the flash, the ROM-direct ESP image
    /// (Name.rom.bin, or one made from the ELF) at its boot offset, or <paramref name="image"/> itself when it is a flash
    /// image.
    /// </summary>
    public static QemuOptions OptionsFor(QemuMachine machine, string image)
    {
        var elf = image.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) ? image : Path.ChangeExtension(image, ".elf");
        if (!File.Exists(elf))
        {
            throw new ArgumentException($"'{image}' has no ELF next to it ('{elf}'): QEMU's runs need its entry and its stops.");
        }

        var file = ElfFile.Read(elf);
        var callsRom = CallsRom(machine, file);
        if (!callsRom && file.Segments.All(segment => machine.InRam(segment.VirtualAddress,
            segment.VirtualAddress + (uint)Math.Max(segment.Data.Length, segment.MemorySize))))
        {
            return new QemuOptions { Machine = machine, Kernel = elf };
        }

        var rom = Path.ChangeExtension(elf, ".rom.bin");
        if (callsRom && !File.Exists(rom))
        {
            // an ELF the tests linked themselves: its ROM-direct image, as chipsharp build writes it
            var target = new ChipSharp.Targets.TargetLoader(machine.TargetsFolder).Load(machine.BuildTarget);
            rom = Path.ChangeExtension(elf, ".qemu-rom.bin");
            File.WriteAllBytes(rom, ChipSharp.Image.Esp.EspImageFormat.Make(file, target, elf, app: false).Write());
        }

        var flash = File.Exists(rom) ? rom
            : image.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) ? Path.ChangeExtension(elf, ".bin")
            : image;
        return new QemuOptions { Machine = machine, Flash = flash, Symbols = elf };
    }

    /// <summary>
    /// Whether the program calls the chip's ROM, which QEMU does not load when it loads an ELF itself (-kernel), so the ROM
    /// must boot it: on the ESP32-S3, a program with objects for a board whose module may have an octal PSRAM (the DevKitC's
    /// probe, chipsharp_heap_optional, calls the ROM's cache and octal SPI functions). The ESP32's probe calls none.
    /// </summary>
    public static bool CallsRom(QemuMachine machine, ElfFile elf)
    {
        ArgumentNullException.ThrowIfNull(elf);
        return machine == QemuMachine.Esp32s3 && elf.Symbols.ContainsKey("chipsharp_heap_optional");
    }

    /// <summary>A path in one of QEMU's options, its commas doubled.</summary>
    private static string Option(string path) => path.Replace(",", ",,", StringComparison.Ordinal);
}
