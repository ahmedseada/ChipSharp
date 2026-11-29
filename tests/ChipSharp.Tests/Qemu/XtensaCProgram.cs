using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Llvm;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// A program for a QEMU test of the ESP32 or the ESP32-S3, in C, built with esp-clang (--target=xtensa-esp-elf, -mcpu the
/// machine's: the windowed ABI) and linked by ld.lld into IRAM and DRAM, as the ROM would load it: <see cref="StartUp"/>
/// has the window exception vectors (VECBASE), sets the stack and PS (interrupts at level 0, the window exceptions on),
/// calls main, and halts as the hardware contract says (chipsharp_halt: interrupts off, WAITI 15; chipsharp_halt_failure:
/// BREAK 1, 15); main.c includes <see cref="Header"/> (xt.h: the registers, the watchdog off, UART0 both ways).
/// </summary>
internal sealed class XtensaCProgram
{
    public const string StartUp = """
            .section .vectors, "ax"
            .align 1024
            .global _vectors
        _vectors:
            .org 0x00
        _WindowOverflow4:
            s32e a0, a5, -16
            s32e a1, a5, -12
            s32e a2, a5, -8
            s32e a3, a5, -4
            rfwo
            .org 0x40
        _WindowUnderflow4:
            l32e a0, a5, -16
            l32e a1, a5, -12
            l32e a2, a5, -8
            l32e a3, a5, -4
            rfwu
            .org 0x80
        _WindowOverflow8:
            s32e a0, a9, -16
            l32e a0, a1, -12
            s32e a1, a9, -12
            s32e a2, a9, -8
            s32e a3, a9, -4
            s32e a4, a0, -32
            s32e a5, a0, -28
            s32e a6, a0, -24
            s32e a7, a0, -20
            rfwo
            .org 0xC0
        _WindowUnderflow8:
            l32e a1, a9, -12
            l32e a0, a9, -16
            l32e a7, a1, -12
            l32e a2, a9, -8
            l32e a4, a7, -32
            l32e a3, a9, -4
            l32e a5, a7, -28
            l32e a6, a7, -24
            l32e a7, a7, -20
            rfwu
            .org 0x100
        _WindowOverflow12:
            s32e a0, a13, -16
            l32e a0, a1, -12
            s32e a1, a13, -12
            s32e a2, a13, -8
            s32e a3, a13, -4
            s32e a4, a0, -48
            s32e a5, a0, -44
            s32e a6, a0, -40
            s32e a7, a0, -36
            s32e a8, a0, -32
            s32e a9, a0, -28
            s32e a10, a0, -24
            s32e a11, a0, -20
            rfwo
            .org 0x140
        _WindowUnderflow12:
            l32e a1, a13, -12
            l32e a0, a13, -16
            l32e a11, a1, -12
            l32e a2, a13, -8
            l32e a4, a11, -48
            l32e a8, a11, -32
            l32e a3, a13, -4
            l32e a5, a11, -44
            l32e a6, a11, -40
            l32e a7, a11, -36
            l32e a9, a11, -28
            l32e a10, a11, -24
            l32e a11, a11, -20
            rfwu

            .section .text.start, "ax"
            .literal_position
            .literal .Lvectors, _vectors
            .literal .Lstack, __stack_top
            .literal .Lps, 0x00040020
            .literal .Lmain, main
            .align 4
            .global _start
        _start:
            l32r a2, .Lvectors
            wsr a2, vecbase
            movi a2, 0
            wsr a2, windowbase
            movi a2, 1
            wsr a2, windowstart
            rsync
            l32r a1, .Lstack
            l32r a2, .Lps
            wsr a2, ps
            rsync
            l32r a4, .Lmain
            callx4 a4
            .global chipsharp_halt
        chipsharp_halt:
            rsil a2, 15
        1:  waiti 15
            j 1b
            .global chipsharp_halt_failure
        chipsharp_halt_failure:
            break 1, 15
        2:  j 2b
        """;

    /// <summary>xt.h: what the tests' programs share, the machine's addresses by XT_ESP32S3.</summary>
    public const string Header = """
        #include <stdint.h>
        #define REG(address) (*(volatile uint32_t *)(address))
        #ifdef XT_ESP32S3
        #define UART0 0x60000000u
        #define GPIO 0x60004000u
        #define RTC_CNTL 0x60008000u
        #define TIMG0 0x6001F000u
        #define SYSTIMER 0x60023000u
        #define USB_SERIAL_JTAG 0x60038000u
        #else
        #define UART0 0x3FF40000u
        #define GPIO 0x3FF44000u
        #define RTC_CNTL 0x3FF48000u
        #define TIMG0 0x3FF5F000u
        #endif
        /* the FIFO read on the AHB address: the ESP32's DPORT one loses bytes on the chip */
        #define UART0_FIFO_AHB 0x60000000u
        #define WDT_KEY 0x50D83AA1u

        void chipsharp_halt(void) __attribute__((noreturn));
        void chipsharp_halt_failure(void) __attribute__((noreturn));

        /* TIMG0's watchdog off: QEMU's ESP32 starts it at reset, as the chip does when it boots from flash */
        static inline void watchdogs_off(void)
        {
            REG(TIMG0 + 0x64) = WDT_KEY;
            REG(TIMG0 + 0x48) = 0;
            REG(TIMG0 + 0x64) = 0;
        }

        static inline void uart_put(char c)
        {
            while (((REG(UART0 + 0x1C) >> 16) & 0xFF) >= 120) {}
            REG(UART0) = (uint8_t)c;
        }

        static inline void uart_print(const char *text)
        {
            while (*text) uart_put(*text++);
        }

        static inline void uart_hex(uint32_t value)
        {
            for (int shift = 28; shift >= 0; shift -= 4) uart_put("0123456789abcdef"[(value >> shift) & 0xF]);
        }

        /* bytes waiting in UART0's receive FIFO, and the next one */
        static inline int uart_available(void) { return REG(UART0 + 0x1C) & 0xFF; }
        static inline int uart_read(void) { return (uint8_t)REG(UART0_FIFO_AHB); }

        static inline uint32_t ccount(void)
        {
            uint32_t count;
            __asm__ volatile("rsr %0, ccount" : "=r"(count));
            return count;
        }
        """;

    private XtensaCProgram(QemuMachine machine, string elf, string folder)
    {
        Machine = machine;
        Elf = elf;
        Folder = folder;
        Symbols = ElfFile.Read(elf).Symbols;
    }

    public QemuMachine Machine { get; }

    /// <summary>The ELF file.</summary>
    public string Elf { get; }

    public string Folder { get; }

    public IReadOnlyDictionary<string, uint> Symbols { get; }

    /// <summary>The machine's memory for the program: IRAM, DRAM (the S3's apart in its SRAM, whose buses alias).</summary>
    public static string LinkerScript(QemuMachine machine)
    {
        var (iram, iramLength, dram, dramLength) = machine == QemuMachine.Esp32s3
            ? ("0x40380000", "0x10000", "0x3FCA0000", "0x20000")
            : ("0x40080000", "0x20000", "0x3FFB0000", "0x30000");
        return $$"""
            MEMORY { iram (rwx) : ORIGIN = {{iram}}, LENGTH = {{iramLength}}
                     dram (rw) : ORIGIN = {{dram}}, LENGTH = {{dramLength}} }
            ENTRY(_start)
            SECTIONS
            {
              .vectors : { *(.vectors) } > iram
              .text : { *(.literal.start) *(.text.start) *(.literal .text .literal.* .text.*) } > iram
              .rodata : { *(.rodata*) } > dram
              .data : { *(.data*) } > dram
              .bss (NOLOAD) : { *(.bss*) *(COMMON) } > dram
              __stack_top = ORIGIN(dram) + LENGTH(dram);
            }
            """;
    }

    /// <summary>Builds main.c (<paramref name="source"/>) with the start-up for <paramref name="machine"/> in <paramref name="folder"/>.</summary>
    public static async Task<XtensaCProgram> BuildAsync(QemuMachine machine, string source, string folder)
    {
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "start.S"), StartUp);
        await File.WriteAllTextAsync(Path.Combine(folder, "xt.h"), Header);
        await File.WriteAllTextAsync(Path.Combine(folder, "main.c"), source);
        await File.WriteAllTextAsync(Path.Combine(folder, "link.ld"), LinkerScript(machine));
        string[] flags =
        [
            "--target=xtensa-esp-elf", $"-mcpu={machine.Name}", "-O2", "-ffreestanding", "-nostdlib", "-fwrapv",
            .. machine == QemuMachine.Esp32s3 ? ["-DXT_ESP32S3"] : Array.Empty<string>(),
        ];
        foreach (var file in (string[])["start.S", "main.c"])
        {
            var compiled = await LlvmTools.RunAsync(QemuTools.EspClang!, [.. flags, "-c", file, "-o", file + ".o"], folder);
            Assert.True(compiled.ExitCode == 0, $"esp-clang {file} failed:\n{compiled}");
        }

        var linked = await LlvmTools.RunAsync(QemuTools.EspLld, ["-T", "link.ld", "start.S.o", "main.c.o", "-o", "program.elf"],
            folder);
        Assert.True(linked.ExitCode == 0, $"ld.lld failed:\n{linked}");
        return new XtensaCProgram(machine, Path.Combine(folder, "program.elf"), folder);
    }

    /// <summary>Runs the ELF in QEMU (loaded by QEMU, the ROM left out).</summary>
    public Task<QemuRun> RunAsync(double milliseconds = 200, IReadOnlyList<QemuSend>? sends = null,
        int? shift = QemuOptions.DefaultShift, TimeSpan? wallClock = null) =>
        XtensaQemu.RunAsync(new QemuOptions
        {
            Machine = Machine,
            Kernel = Elf,
            Milliseconds = milliseconds,
            Sends = sends ?? [],
            IcountShift = shift,
            WallClock = wallClock ?? TimeSpan.FromMinutes(3),
            Folder = Path.Combine(Folder, "qemu-" + Guid.NewGuid().ToString("N")[..8]),
        });

    /// <summary>The program as esptool makes an ESP image of it (elf2image), the ROM's to load: its path.</summary>
    public string EspImage()
    {
        var image = Path.Combine(Folder, "program.bin");
        QemuTools.RunEsptool(Folder, "--chip", Machine.Name, "elf2image", "--flash-mode", "dio", "--flash-freq", "40m",
            "--flash-size", "4MB", "-o", image, Elf);
        return image;
    }

    /// <summary>A full 4 MB flash image as esptool merge-bin makes it: the ESP image where the ROM loads its second stage.</summary>
    public string FlashImage()
    {
        var flash = Path.Combine(Folder, "flash.bin");
        QemuTools.RunEsptool(Folder, "--chip", Machine.Name, "merge-bin", "-o", flash, "--fill-flash-size", "4MB",
            $"0x{Machine.BootOffset:x}", EspImage());
        return flash;
    }
}
