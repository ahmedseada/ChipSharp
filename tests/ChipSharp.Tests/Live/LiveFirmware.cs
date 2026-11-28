using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Tests.Pico;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Live;

/// <summary>
/// Firmware with the live loader for the loader's tests: a chip's runtime, its live loader
/// (<see cref="ILiveLoaderRuntime.LiveLoader"/>) and <see cref="StandInVm"/>, a VM that runs no bytecode yet (the
/// interpreter's comes with the engine) but treats a program as the real one will: it starts with the loader, prints
/// the program's constant data as a line every 20 ms while it polls the loader, and starts again on what the loader
/// says.
/// </summary>
internal static class LiveFirmware
{
    /// <summary>The stamp the stand-in firmware gives the loader.</summary>
    public const uint Stamp = 0x5EED0001;

    /// <summary>
    /// vm.c: <see cref="Stamp"/>, ABI 2, the externals of ABI index 0 (void (int)) and 3 (void (int, int)), and an image whose flags have
    /// bit 15 refused as needing an opcode the VM does not have (0xEE); <paramref name="builtIn"/> the program built into
    /// the firmware (none: no program until an
    /// upload). Every line it prints is the program's constant data; "no program" when there is none; a byte of the console's
    /// input that is not the loader's it echoes as &lt;byte&gt;.
    /// </summary>
    public static string StandInVm(byte[]? builtIn) => $$"""
        #include "chipsharp_live.h"

        void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds);

        {{(builtIn is null ? "" : $"static const chipsharp_u8 built_in[] = {{ {LiveImages.CArray(builtIn)} }};")}}

        chipsharp_u32 chipsharp_live_abi(void)
        {
            return 2;
        }

        // the externals this firmware has: ABI index 0, ChipSharp_Runtime_PinOutput (void (int)), and 3,
        // ChipSharp_Runtime_PinWrite (void (int, int)), their signatures packed
        chipsharp_u32 chipsharp_live_signature(chipsharp_u16 index)
        {
            return index == 0 ? 8ul : index == 3 ? 72ul : CHIPSHARP_LIVE_NO_EXTERNAL;
        }

        chipsharp_u32 chipsharp_live_accepts(chipsharp_u32 length)
        {
            chipsharp_u8 flags[2];
            (void)length;
            chipsharp_live_read(6, flags, 2);
            return (flags[1] & 0x80u) != 0 ? CHIPSHARP_LIVE_REFUSED_OPCODE | (0xEEul << 16) : 0;
        }

        static chipsharp_u32 get32(const chipsharp_u8 *at)
        {
            return (chipsharp_u32)at[0] | ((chipsharp_u32)at[1] << 8) | ((chipsharp_u32)at[2] << 16) | ((chipsharp_u32)at[3] << 24);
        }

        static chipsharp_u32 field(const chipsharp_u8 *program, chipsharp_u8 narrow, chipsharp_u8 index)
        {
            const chipsharp_u8 *at = program + 20u + index * (narrow ? 2u : 4u);
            return narrow ? (chipsharp_u32)at[0] | ((chipsharp_u32)at[1] << 8) : get32(at);
        }

        static char line_end[2] = {'\r', '\n'};
        static char none[10] = {'n', 'o', ' ', 'p', 'r', 'o', 'g', 'r', 'a', 'm'};

        chipsharp_i32 chipsharp_entry(void)
        {
            chipsharp_u32 length;
            const chipsharp_u8 *program;
            chipsharp_u8 outcome;
            chipsharp_u16 i;
            chipsharp_u8 narrow;
            chipsharp_u32 text;
            chipsharp_u32 size;
            chipsharp_live_start({{(builtIn is null ? "0, 0" : "built_in, sizeof built_in")}}, {{string.Create(CultureInfo.InvariantCulture, $"0x{Stamp:x8}ul")}});
            for (;;)
            {
                program = chipsharp_live_program(&length);
                if (program == 0)
                {
                    chipsharp_console_write(none, sizeof none);
                    chipsharp_console_write(line_end, 2);
                    chipsharp_live_wait();
                    continue;
                }

                // the text: after the info block and the externals, the constant data's size long
                narrow = (program[6] & 0x20u) != 0;
                text = 20u + 15u * (narrow ? 2u : 4u) + 6u * field(program, narrow, 3);
                size = field(program, narrow, 11);
                outcome = CHIPSHARP_LIVE_GO_ON;
                while (outcome == CHIPSHARP_LIVE_GO_ON)
                {
                    chipsharp_console_write((const char *)program + text, (chipsharp_count)size);
                    chipsharp_console_write(line_end, 2);
                    for (i = 0; i < 100 && outcome == CHIPSHARP_LIVE_GO_ON; i++)
                    {
                        // the console's input that is not the loader's: the program's, echoed as <byte>
                        int input = (int)chipsharp_live_console_byte();
                        if (input >= 0)
                        {
                            char echo[3];
                            echo[0] = '<';
                            echo[1] = (char)input;
                            echo[2] = '>';
                            chipsharp_console_write(echo, 3);
                        }

                        outcome = chipsharp_live_poll();
                        ChipSharp_Runtime_DelayMicroseconds(200);
                    }
                }

                if (outcome == CHIPSHARP_LIVE_HALT)
                {
                    chipsharp_live_wait();
                }
            }
        }
        """;

    /// <summary>The stand-in firmware for the Pico, as a .uf2 (and its .elf) in <paramref name="folder"/>.</summary>
    public static PicoProgram Pico(string folder, byte[]? builtIn = null)
    {
        var target = PicoBuild.Pico.WithoutHeap();
        var runtime = new Rp2040Runtime();
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = "live", UseCache = false })
            .Build(Code(runtime, runtime, target, builtIn), target);
        var uf2 = Path.ChangeExtension(binary.Path, ".uf2");
        using (var output = File.Create(uf2))
        {
            new Uf2ImageFormat().Package(binary, target, output);
        }

        return new PicoProgram(binary.Path, uf2);
    }

    /// <summary>The stand-in firmware for the Uno, as a .hex in <paramref name="folder"/>.</summary>
    public static string Uno(string folder, byte[]? builtIn = null)
    {
        var target = Avr.UnoBuild.Target.WithoutHeap();
        var runtime = new ChipSharp.Runtime.Atmega328p.Atmega328pRuntime();
        var binary = new ClangToolchain(new ClangToolchainOptions
        {
            Driver = ClangDriver.Zig, OutputFolder = folder, ProgramName = "live", UseCache = false,
        }).Build(Code(runtime, runtime, target, builtIn), target);
        var hex = Path.ChangeExtension(binary.Path, ".hex");
        using (var output = File.Create(hex))
        {
            new ChipSharp.Image.Hex.IntelHexImageFormat().Package(binary, target, output);
        }

        return hex;
    }

    /// <summary>
    /// The stand-in firmware for a board chipsim simulates (ch32v003-evt, esp32c5-devkitc, stm8s103-board), in
    /// <paramref name="folder"/>: the linked program, which chipsim loads (an .elf, SDCC's .ihx).
    /// </summary>
    public static string ForChipsim(string board, string folder, byte[]? builtIn = null)
    {
        var target = new ChipSharp.Targets.TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load(board).WithoutHeap();
        IArchRuntime runtime = board switch
        {
            "ch32v003-evt" => new ChipSharp.Runtime.Ch32v003.Ch32v003Runtime(),
            "esp32c5-devkitc" => new ChipSharp.Runtime.Esp32c5.Esp32c5Runtime(),
            _ => new ChipSharp.Runtime.Stm8s103.Stm8s103Runtime(),
        };
        var code = Code(runtime, (ILiveLoaderRuntime)runtime, target, builtIn);
        IToolchain toolchain = board == "stm8s103-board"
            ? new ChipSharp.Toolchain.Sdcc.SdccToolchain(new ChipSharp.Toolchain.Sdcc.SdccToolchainOptions
            {
                OutputFolder = folder, ProgramName = "live", UseCache = false,
            })
            : new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = "live", UseCache = false });
        return toolchain.Build(code, target).Path;
    }

    /// <summary>The firmware's files: vm.c, the runtime's, its live loader's.</summary>
    public static GeneratedCode Code(IArchRuntime runtime, ILiveLoaderRuntime live, TargetDescription target, byte[]? builtIn) =>
        new(
        [
            new GeneratedFile("vm.c", StandInVm(builtIn)),
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
            .. live.LiveLoader(target).Files,
        ]);
}
