using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Runtime.Esp8266;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// Programs built for the ESP8266's core to run in QEMU's LX106 (<see cref="Qemu.Lx106Qemu"/>), which has none of the
/// chip's peripherals: the D1 Mini's target and its code generator, the xtensa-call0 runtime (the reset handler, the
/// vectors and their entry, the helpers, the heap) with the chip's failure messages (esp32_failures.c, chip-free C) and
/// the console's text (chipsharp_console.c), but not the ESP8266's runtime, whose start-up stops a watchdog and calls the
/// ROM QEMU does not have: in its place <see cref="Semihosting"/>, the console on QEMU's semihosting. So the code
/// generator's code, the call0 start-up, the helpers and the heap run as on the chip, at its addresses (IRAM, DRAM, the
/// flash's map), and print through the PC.
/// </summary>
internal static class Esp8266Programs
{
    /// <summary>
    /// The console on semihosting (SIMCALL: SYS_write 4 to fd 1, SYS_exit 1), and the end of the program: its exit code
    /// through SYS_exit when Main returns (--wrap=chipsharp_entry), 134 at the failure stop (--wrap=chipsharp_before_halt,
    /// which the failure stop calls before its BREAK), as .NET ends a program that failed (its exit code is not 0).
    /// </summary>
    public static GeneratedFile Semihosting { get; } = new("lx106_semihosting.c", """
        // The tests' console and end for QEMU's LX106: semihosting's SYS_write and SYS_exit (target/xtensa/xtensa-semi.c).
        static int simcall(int call, int a, int b, int c)
        {
            register int a2 __asm__("a2") = call;
            register int a3 __asm__("a3") = a;
            register int a4 __asm__("a4") = b;
            register int a5 __asm__("a5") = c;
            __asm__ volatile("simcall" : "+r"(a2), "+r"(a3) : "r"(a4), "r"(a5) : "memory");
            return a2;
        }

        void chipsharp_console_write(const char *bytes, unsigned int count)
        {
            while (count != 0)
            {
                int written = simcall(4, 1, (int)bytes, (int)count);
                if (written <= 0)
                {
                    return;
                }

                bytes += written;
                count -= (unsigned int)written;
            }
        }

        void chipsharp_failure_write(const char *text, unsigned int count)
        {
            chipsharp_console_write(text, count);
        }

        int __real_chipsharp_entry(void);

        int __wrap_chipsharp_entry(void)
        {
            int code = __real_chipsharp_entry();
            simcall(1, code, 0, 0);
            for (;;)
            {
            }
        }

        void __wrap_chipsharp_before_halt(void)
        {
            simcall(1, 134, 0, 0);
        }
        """);

    /// <summary>The link flags of <see cref="Semihosting"/>'s wrappers.</summary>
    public static IReadOnlyList<string> SemihostingLinkFlags { get; } = ["--wrap=chipsharp_entry", "--wrap=chipsharp_before_halt"];

    /// <summary>
    /// <paramref name="source"/> (C# with ChipSharp.Hardware) built for QEMU's LX106 into <paramref name="folder"/>: its .elf, or
    /// the error that says why the D1 Mini's target does not take it.
    /// </summary>
    public static string BuildForQemu(string source, string name, string folder) =>
        BuildForQemu(CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name), name, folder);

    public static string BuildForQemu(byte[] assembly, string name, string folder)
    {
        var target = XtensaBuild.WithConsole("d1-mini", linkFlags: SemihostingLinkFlags);
        var analysis = WholeProgramPass.Check(IlAssembly.Load(assembly, name + ".dll"), target);
        if (!analysis.IsSupported)
        {
            throw new ChipSharpException(analysis.Summary);
        }

        var module = IlToTir.Lower(WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target));
        target = module.UsesHeap ? target : target.WithoutHeap();
        var runtime = new XtensaCall0Runtime();
        var startup = runtime.Startup(target).Files;
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. startup,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
            Esp8266Runtime.Source(Esp8266Runtime.FailuresFileName),
            Esp8266Runtime.Source(Esp8266Runtime.ConsoleTextFileName),
            .. startup.Any(f => f.FileName == Esp8266Runtime.FloatTextFileName) ? [] : new[] { Esp8266Runtime.Source(Esp8266Runtime.FloatTextFileName) },
            Semihosting,
        ]);
        return new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name }).Build(code, target).Path;
    }
}
