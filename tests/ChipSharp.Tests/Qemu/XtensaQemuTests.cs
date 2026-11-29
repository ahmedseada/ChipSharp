using System.Diagnostics;
using System.Text;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// The QEMU runner on both machines, with small C programs (<see cref="XtensaCProgram"/>): what a program prints over
/// UART0 is what comes back, apart from what the ROM prints when it boots a flash image; it stops at the halt's WAITI, at the
/// failure's BREAK, when its time is up, when the chip resets itself, and when the wall clock runs out; a BREAK the CPU
/// passes over is no stop; bytes sent reach UART0's receiver; the same program runs the same instructions every time; and
/// what QEMU models of each chip, and what not (<see cref="QemuModels"/>).
/// </summary>
public sealed class XtensaQemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private Task<XtensaCProgram> BuildAsync(string machine, string name, string main) =>
        XtensaCProgram.BuildAsync(QemuMachine.Get(machine), main, Path.Combine(_scratch, machine + "-" + name));

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_program_prints_over_UART0_and_ends_at_the_WAITI_of_chipsharp_halt(string machine)
    {
        var program = await BuildAsync(machine, "hello", $$"""
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uart_print("Hello from the {{machine}}\r\n");
                return 0;
            }
            """);

        var run = await program.RunAsync();

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal($"Hello from the {machine}\r\n", run.Text);
        Assert.Empty(run.Boot);
        Assert.Equal(new XtensaStop(program.Symbols["chipsharp_halt"] + 3, "waiti", 15, "chipsharp_halt"), run.At);
        Assert.InRange(run.Instructions!.Value, 100, 100_000);
        Assert.Contains("the program has finished: waiti 15", run.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// A halt that leaves the interrupts on (WAITI 0, as the xtensa runtime's, so that events may run on) has finished when
    /// nothing can wake the CPU: no interrupt enabled, or one enabled that nothing raises (a software interrupt), so
    /// that the CPUs sleep there with no timer set.
    /// </summary>
    [QemuTheory]
    [InlineData("esp32", 0u, "no interrupt enabled")]
    [InlineData("esp32s3", 0u, "no interrupt enabled")]
    [InlineData("esp32", 1u << 7, "nothing is left to wake the CPU")]
    [InlineData("esp32s3", 1u << 7, "nothing is left to wake the CPU")]
    public async Task A_halt_with_the_interrupts_on_ends_when_nothing_can_wake_the_CPU(string machine, uint enabled, string why)
    {
        var program = await BuildAsync(machine, "on" + enabled, $$"""
            #include "xt.h"
            __attribute__((noinline, noreturn)) void halt_on(void)
            {
                __asm__ volatile("wsr %0, intenable\n\trsync" :: "r"({{enabled}}u));
                for (;;) __asm__ volatile("waiti 0");
            }
            int main(void)
            {
                watchdogs_off();
                uart_print("on\r\n");
                halt_on();
            }
            """);

        var run = await XtensaQemu.RunAsync(new QemuOptions { Machine = program.Machine, Kernel = program.Elf, HaltFunction = "halt_on" });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("on\r\n", run.Text);
        Assert.Equal("waiti", run.At!.Instruction);
        Assert.Equal(0, run.At.Operand);
        Assert.Contains(why, run.Why, StringComparison.Ordinal);
    }

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_program_that_fails_stops_at_the_BREAK_of_chipsharp_halt_failure(string machine)
    {
        var program = await BuildAsync(machine, "fail", """
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uart_print("about to fail\r\n");
                chipsharp_halt_failure();
            }
            """);

        var run = await program.RunAsync();

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("about to fail\r\n", run.Text);
        Assert.Equal(new XtensaStop(program.Symbols["chipsharp_halt_failure"], "break", 0x1F, "chipsharp_halt_failure"), run.At);
    }

    /// <summary>A BREAK while PS.INTLEVEL masks the debug level does nothing, on the chip and in QEMU: the program runs on.</summary>
    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_BREAK_with_the_interrupts_off_is_no_stop_and_the_program_runs_on(string machine)
    {
        var program = await BuildAsync(machine, "masked", """
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uart_print("masked\r\n");
                __asm__ volatile("rsil a2, 15" ::: "a2");
                chipsharp_halt_failure();
            }
            """);

        var run = await program.RunAsync(milliseconds: 5);

        Assert.True(run.Stop == QemuStop.TimeUp, run.ToString());
        Assert.Equal("masked\r\n", run.Text);
        Assert.Contains("break 31 at 0x", run.Log, StringComparison.Ordinal);
        Assert.Contains("is passed over: PS.INTLEVEL is 15", run.Log, StringComparison.Ordinal);
    }

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_program_still_running_when_its_time_is_up_is_stopped_soon_after(string machine)
    {
        var program = await BuildAsync(machine, "spin", """
            #include "xt.h"
            volatile uint32_t counter;
            int main(void)
            {
                watchdogs_off();
                uart_print("spinning\r\n");
                for (;;) counter++;
            }
            """);

        var wall = Stopwatch.StartNew();
        var run = await program.RunAsync(milliseconds: 30);

        Assert.True(run.Stop == QemuStop.TimeUp, run.ToString());
        Assert.Equal("spinning\r\n", run.Text);
        Assert.Null(run.At);
        Assert.Contains("the time ran out (30 ms)", run.Why, StringComparison.Ordinal);

        // QEMU's time is the instructions' (4 ns each): the runner sees it every 20 ms of the wall clock, so it stops the
        // CPU a little after the limit
        // (the S3's parked APP CPU's one WAITI is in the time, not in the program's instructions)
        Assert.InRange(run.Milliseconds, 30, 2000);
        Assert.InRange(run.Milliseconds * 1e6 / 4 - run.Instructions!.Value, -0.5, 1.5);
        Assert.True(wall.Elapsed < TimeSpan.FromSeconds(60), $"{wall.Elapsed}\n{run}");
    }

    /// <summary>
    /// A CPU in WAITI with nothing to wake it stops QEMU's clock (sleep=off: it skips to the next timer, and there is none):
    /// the instructions stand still, and the run ends at once, however long it had.
    /// </summary>
    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_program_asleep_with_nothing_to_wake_it_ends_the_run_at_once(string machine)
    {
        var program = await BuildAsync(machine, "asleep", """
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uart_print("asleep\r\n");
                for (;;) __asm__ volatile("waiti 0");
            }
            """);

        var wall = Stopwatch.StartNew();
        var run = await program.RunAsync(milliseconds: 600_000);

        Assert.True(run.Stop == QemuStop.TimeUp, run.ToString());
        Assert.Equal("asleep\r\n", run.Text);
        Assert.Contains("the CPUs sleep with nothing to wake them", run.Why, StringComparison.Ordinal);
        Assert.True(wall.Elapsed < TimeSpan.FromSeconds(30), $"{wall.Elapsed}\n{run}");
    }

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task The_wall_clock_ends_a_run_whatever_its_simulated_time(string machine)
    {
        var program = await BuildAsync(machine, "long", """
            #include "xt.h"
            volatile uint32_t counter;
            int main(void)
            {
                watchdogs_off();
                for (;;) counter++;
            }
            """);

        var run = await program.RunAsync(milliseconds: 600_000, wallClock: TimeSpan.FromSeconds(1.5));

        Assert.True(run.Stop == QemuStop.TimeUp, run.ToString());
        Assert.Contains("the wall clock ran out (1.5 s)", run.Why, StringComparison.Ordinal);
        Assert.True(run.Milliseconds < 600_000, run.ToString());
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(run.ProcessId));
    }

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_chip_that_resets_itself_ends_the_run(string machine)
    {
        var program = await BuildAsync(machine, "reset", """
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uart_print("resetting\r\n");
                REG(RTC_CNTL) |= 1u << 31; /* RTC_CNTL_OPTIONS0: SW_SYS_RST */
                for (;;) {}
            }
            """);

        var run = await program.RunAsync();

        Assert.True(run.Stop == QemuStop.Reset, run.ToString());
        Assert.Equal("resetting\r\n", run.Text);
        Assert.Contains("the chip reset itself", run.Why, StringComparison.Ordinal);
    }

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task Bytes_sent_to_UART0_reach_the_program_at_their_time(string machine)
    {
        var program = await BuildAsync(machine, "echo", """
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uart_print("?");
                for (int i = 0; i < 4; i++)
                {
                    while (uart_available() == 0) {}
                    uart_put((char)(uart_read() + 1));
                }
                uart_print("\r\n");
                return 0;
            }
            """);

        var run = await program.RunAsync(milliseconds: 500, sends: [new(0, "ab"u8.ToArray()), new(0, "cd"u8.ToArray(), 20)]);

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("?bcde\r\n", run.Text);

        // the program waited for the second two until they came, 20 ms in
        Assert.InRange(run.Milliseconds, 20, 500);
    }

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task The_same_program_runs_the_same_instructions_every_time(string machine)
    {
        var program = await BuildAsync(machine, "same", """
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uint32_t x = 1;
                for (int i = 0; i < 200000; i++) x = x * 1664525u + 1013904223u;
                uart_hex(x);
                uart_print("\r\n");
                return 0;
            }
            """);

        var runs = await Task.WhenAll(program.RunAsync(), program.RunAsync());

        Assert.All(runs, run => Assert.True(run.Stop == QemuStop.Finished, run.ToString()));
        Assert.Equal(runs[0].Text, runs[1].Text);
        Assert.Equal(runs[0].Instructions, runs[1].Instructions);
        Assert.InRange(runs[0].Instructions!.Value, 200_000 * 3, 200_000 * 10);
    }

    /// <summary>
    /// The ROM boots the program from flash: an ESP image (esptool's) where it loads its second stage from, in a full flash
    /// image (esptool merge-bin's) or alone (the runner makes the flash). What the ROM prints is <see cref="QemuRun.Boot"/>,
    /// up to the program's entry; what the program prints comes after. The ESP32's ROM waits about 300 ms of QEMU's time on
    /// its way, in a loop that runs slowly under -icount, so these runs take 6 ns an instruction (shift 6) of it.
    /// </summary>
    [QemuEsptoolTheory]
    [InlineData("esp32", "rst:0x1 (POWERON_RESET),boot:0x12 (SPI_FAST_FLASH_BOOT)")]
    [InlineData("esp32s3", "rst:0x1 (POWERON),boot:0x4 (SPI_FLASH_BOOT)")]
    public async Task The_ROM_boots_the_program_from_flash_and_its_lines_come_before_the_programs(string machine, string banner)
    {
        var program = await BuildAsync(machine, "boot", $$"""
            #include "xt.h"
            int main(void)
            {
                watchdogs_off();
                uart_print("Booted on the {{machine}}\r\n");
                return 0;
            }
            """);

        foreach (var image in (string[])[program.FlashImage(), program.EspImage()])
        {
            var run = await XtensaQemu.RunAsync(new QemuOptions
            {
                Machine = program.Machine,
                Flash = image,
                Symbols = program.Elf,
                IcountShift = 6,
                Milliseconds = 100,
                Folder = Path.Combine(program.Folder, "qemu-" + Path.GetFileNameWithoutExtension(image)),
            });

            Assert.True(run.Stop == QemuStop.Finished, run.ToString());
            Assert.Equal($"Booted on the {machine}\r\n", run.Text);
            var boot = Encoding.ASCII.GetString(run.Boot);
            Assert.Contains(banner, boot, StringComparison.Ordinal);
            Assert.Contains($"entry 0x{ElfFile.Read(program.Elf).Entry:x8}", boot, StringComparison.Ordinal);
            Assert.True(run.BootInstructions > 0, run.ToString());
        }
    }

    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_program_that_never_starts_is_said_so(string machine)
    {
        var program = await BuildAsync(machine, "garbage", """
            #include "xt.h"
            int main(void) { return 0; }
            """);
        var garbage = Path.Combine(program.Folder, "garbage.bin");
        await File.WriteAllBytesAsync(garbage, new byte[4 << 20]);

        var run = await XtensaQemu.RunAsync(new QemuOptions
        {
            Machine = program.Machine,
            Flash = garbage,
            Symbols = program.Elf,
            IcountShift = 6,
            BootMilliseconds = 400,

            // the ESP32's ROM tries the header again and again ("invalid header: 0x00000000"), slowly under -icount: the
            // wall clock ends it
            WallClock = TimeSpan.FromSeconds(5),
        });

        Assert.True(run.Stop is QemuStop.TimeUp or QemuStop.Reset, run.ToString());
        Assert.False(run.Started, run.ToString());
        Assert.Contains("the program never started", run.Why, StringComparison.Ordinal);
        Assert.Empty(run.Text);
        Assert.Contains("rst:0x1 (POWERON", Encoding.ASCII.GetString(run.Boot), StringComparison.Ordinal);
    }

    /// <summary>The stops are found through the calls of chipsharp_halt when it has none itself, as a runtime's C would.</summary>
    [QemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task A_halt_in_C_that_calls_its_WAITI_is_found_through_the_call(string machine)
    {
        var program = await BuildAsync(machine, "called", """
            #include "xt.h"
            __attribute__((noinline, noreturn)) void sleep_forever(void)
            {
                __asm__ volatile("rsil a2, 15" ::: "a2");
                for (;;) __asm__ volatile("waiti 15");
            }
            __attribute__((noinline)) void flush(void) { uart_print("flushed\r\n"); }
            __attribute__((noreturn)) void my_halt(void) { flush(); sleep_forever(); }
            int main(void)
            {
                watchdogs_off();
                my_halt();
            }
            """);

        var elf = ElfFile.Read(program.Elf);
        var halt = Assert.Single(XtensaStops.Halts(elf, "my_halt"));
        Assert.Equal("sleep_forever", halt.Function);

        var run = await XtensaQemu.RunAsync(new QemuOptions { Machine = program.Machine, Kernel = program.Elf, HaltFunction = "my_halt" });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("flushed\r\n", run.Text);
        Assert.Equal(halt, run.At);
    }

    [Fact]
    public void The_stop_instructions_are_decoded_by_their_fields()
    {
        Assert.True(XtensaStops.IsWaiti([0x00, 0x7F, 0x00], out var level) && level == 15);
        Assert.True(XtensaStops.IsWaiti([0x00, 0x70, 0x00], out level) && level == 0);
        Assert.False(XtensaStops.IsWaiti([0x00, 0x6F, 0x00], out _)); // rsil
        Assert.True(XtensaStops.IsBreak([0xF0, 0x41, 0x00], out var s, out var t) && (s, t) == (1, 15));
        Assert.False(XtensaStops.IsBreak([0xF0, 0x41, 0x10], out _, out _));
        Assert.True(XtensaStops.IsBreakN([0x2D, 0xF1], out var imm) && imm == 1);
        Assert.False(XtensaStops.IsBreakN([0x3D, 0xF0], out _)); // nop.n
        Assert.Equal(3, XtensaStops.Length(0x36)); // entry
        Assert.Equal(2, XtensaStops.Length(0x0C)); // movi.n
        Assert.Equal(2, XtensaStops.Length(0x2D)); // break.n
        Assert.Equal(3, XtensaStops.Length(0x05)); // call0
    }
}
