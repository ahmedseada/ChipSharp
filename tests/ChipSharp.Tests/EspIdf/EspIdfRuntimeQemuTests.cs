using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Catch;
using ChipSharp.Tests.Collections;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The runtime of an ESP-IDF build, "espidf-xtensa" (src/ChipSharp.Runtime.EspIdf: Wi-Fi wave 1's piece B, the handoff
/// of 2026-12-20, section 4 B and 8.2), in Espressif's QEMU: C# programs built for a board that inherits esp32s3-devkitc
/// with no network ("espIdf": { "network": "none" }), each reaching Wifi (a read of Wifi.IsConnected, false there), so
/// that the build is an ESP-IDF app (EspIdfBuild.UsedBy), booted from their merged flash image in the esp32s3 machine.
/// What each must do is what the freestanding S3 does: the console both ways with one CR LF a line (never the CR CR LF of
/// ESP-IDF's default line ending, CONFIG_LIBC_STDOUT_LINE_ENDING_CRLF, which the prototype's uart0.log shows as blank
/// lines), Console.Read from UART0 with no line-ending translation, a delay of 1 ms that takes 1 ms (FreeRTOS's tick at
/// 1 kHz, CONFIG_FREERTOS_HZ, not its default 100 Hz) and never less than asked, the clock and Stopwatch, the timer event
/// on the program's core (so Interrupts.Off holds it off), the pin event routed to that core, a C# busy loop that the
/// task watchdog leaves alone (CONFIG_ESP_TASK_WDT_CHECK_IDLE_TASK_CPU1=n), failures with .NET's messages and the stop at
/// chipsharp_halt_failure (no panic, no reboot), a stack overflow caught by the stack check, the collector keeping what
/// the stack holds while ESP-IDF's tasks and the timer event run, try/catch (taken, rethrown, nested, uncaught) and its
/// guard around WINDOWSTART (chipsharp_catch.c's chipsharp_try_resume, under CHIPSHARP_ESP_IDF). The samples and the
/// other corpora are EspIdfConformanceTests' (wave 2's piece F).
/// <para>
/// Built and booted through piece A's pipeline and QEMU helper (<see cref="EspIdfTestBuild"/>: its test boards inherit
/// esp32s3-devkitc and say "wifi": true, so a program that reads Wifi passes the check whatever the DevKitC's own file
/// says, and "espIdf.network"), skipped where ESP-IDF or QEMU is missing ([EspIdfFact], [EspIdfTheory]). What each program
/// prints is matched from its first line on, ESP-IDF's own log lines left out (<see cref="Printed"/>).
/// </para>
/// </para>
/// </summary>
public sealed class EspIdfRuntimeQemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [EspIdfFact]
    public async Task Console_WriteLine_ends_each_line_with_one_CR_LF_and_Console_Write_sends_its_bytes_as_they_are()
    {
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Console.WriteLine("one");
            Console.Write("two\nthree\r\n");
            Console.Write('x');
            Console.WriteLine();
            Console.WriteLine(42);
            Console.WriteLine("é ☕");
            Console.WriteLine("end");
            """, "ConsoleOut");

        // the program's own CR LF once (chipsharp_console.c), its "\n" as it is: no translation either way
        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var printed = Printed(run, "start");
        Assert.Equal("start\r\none\r\ntwo\nthree\r\nx\r\n42\r\né ☕\r\nend\r\n", printed);
        Assert.DoesNotContain("\r\r\n", printed, StringComparison.Ordinal);
    }

    /// <summary>
    /// Wave 2's gaps in an ESP-IDF app: Console.KeyAvailable is false before the keys come and true while each of "a",
    /// "b", "é" (two bytes of UTF-8) and "c" waits, then false; Memory's numbers are those of the glue's heap block, and
    /// SystemFree ESP-IDF's own free internal RAM, more than none.
    /// </summary>
    [EspIdfFact]
    public async Task Console_KeyAvailable_says_whether_a_key_waits_and_Memory_has_ESP_IDFs_free_RAM_too()
    {
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("ready " + Console.KeyAvailable);
            var size = Memory.HeapSize;
            Console.WriteLine("heap " + (size > 0 && size <= 65536) + " " + (Memory.HeapFree <= size) + " system " + (Memory.SystemFree > 0));
            while (!Console.KeyAvailable)
            {
                Timing.DelayMilliseconds(1);
            }

            Timing.DelayMilliseconds(10);
            var keys = 0;
            while (Console.KeyAvailable)
            {
                Console.WriteLine(Console.Read());
                keys++;
            }

            Console.WriteLine(keys + " " + Console.KeyAvailable);
            """, "KeyAvailable", new IdfBoot
        {
            Sends = [new QemuSend(0, [97, 98, 0xC3, 0xA9, 99], 1500)],
            Milliseconds = 10_000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("ready False\r\nheap True True system True\r\n97\r\n98\r\n233\r\n99\r\n4 False\r\n", Printed(run, "ready False"));
    }

    /// <summary>
    /// Wave 2's gaps: an interrupt handler of an ESP-IDF app prints Wifi.Address, the IpAddress the join gave (slirp's
    /// 10.0.2.15), with no heap of its own; after the join ESP-IDF's free internal RAM is more than none.
    /// </summary>
    [EspIdfFact]
    public async Task A_handler_prints_the_address_the_join_gave_and_SystemFree_is_ESP_IDFs_free_RAM()
    {
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Console.WriteLine(Wifi.Connect("MyNetwork", "password", 15_000));
            Console.WriteLine("system " + (Memory.SystemFree > 0));
            Timing.EveryMilliseconds(100);
            while (Handlers.Ticks < 2)
            {
            }

            Timing.Stop();
            Console.WriteLine("done");

            static class Handlers
            {
                public static volatile int Ticks;

                [Interrupt(Event.Timer)]
                private static void Tick()
                {
                    Console.WriteLine(Wifi.Address);
                    Ticks++;
                }
            }
            """, "HandlerAddress", new IdfBoot { Network = "openeth", Nic = true, Milliseconds = 20_000 });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nTrue\r\nsystem True\r\n10.0.2.15\r\n10.0.2.15\r\ndone\r\n", Printed(run, "start"));
    }

    [EspIdfFact]
    public async Task Console_ReadLine_and_Read_take_what_the_terminal_sends_UART0_byte_for_byte()
    {
        // the line comes while ReadLine waits; its CR LF is one line's end (ChipSharp.Library's Console), so the next
        // Read is 'a': no CR to LF translation of ESP-IDF's stdin (CONFIG_LIBC_STDIN_LINE_ENDING_*) on the way
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("ready");
            var line = Console.ReadLine();
            Console.WriteLine("got: " + line);
            Console.WriteLine(Console.Read() + " " + Console.Read());
            """, "ConsoleIn", new IdfBoot
        {
            Sends = [new QemuSend(0, Encoding.UTF8.GetBytes("héllo\r\nab"), 1500)],
            Milliseconds = 10_000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("ready\r\ngot: héllo\r\n97 98\r\n", Printed(run, "ready"));
    }

    [EspIdfFact]
    public async Task A_delay_of_1_ms_takes_1_ms_not_a_10_ms_tick_and_no_delay_is_shorter_than_asked()
    {
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            var t0 = Stopwatch.GetTimestamp();
            for (var i = 0; i < 100; i++)
            {
                Timing.DelayMilliseconds(1);
            }

            var t1 = Stopwatch.GetTimestamp();
            var shortest = long.MaxValue;
            for (var i = 0; i < 20; i++)
            {
                var s = Stopwatch.GetTimestamp();
                Timing.DelayMilliseconds(1);
                var e = Stopwatch.GetTimestamp() - s;
                if (e < shortest)
                {
                    shortest = e;
                }
            }

            var t2 = Stopwatch.GetTimestamp();
            Timing.DelayMicroseconds(250);
            var t3 = Stopwatch.GetTimestamp();
            Timing.DelayMilliseconds(200);
            var t4 = Stopwatch.GetTimestamp();
            Timing.Delay(TimeSpan.FromMilliseconds(50));
            var t5 = Stopwatch.GetTimestamp();
            Console.WriteLine("frequency " + Stopwatch.Frequency);
            Console.WriteLine("100 x 1 ms " + (t1 - t0));
            Console.WriteLine("shortest 1 ms " + shortest);
            Console.WriteLine("250 us " + (t3 - t2));
            Console.WriteLine("200 ms " + (t4 - t3));
            Console.WriteLine("50 ms " + (t5 - t4));
            """, "Delays");

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        Assert.Equal("frequency 1000000", lines[1]);                    // Stopwatch counts microseconds, as on every ESP32
        // a hundred 1 ms delays: about 100 ms with FreeRTOS at 1 kHz, about 1 s at its default 100 Hz (vTaskDelay(1) is
        // a tick: the handoff, 4 B, CONFIG_FREERTOS_HZ=1000)
        Assert.InRange(Microseconds(lines[2], "100 x 1 ms "), 100_000, 200_000);
        // never less than asked: vTaskDelay(n) alone waits n - 1 to n ticks
        Assert.InRange(Microseconds(lines[3], "shortest 1 ms "), 1_000, 2_000);
        Assert.InRange(Microseconds(lines[4], "250 us "), 250, 999);  // not rounded up to a tick
        Assert.InRange(Microseconds(lines[5], "200 ms "), 200_000, 205_000);
        Assert.InRange(Microseconds(lines[6], "50 ms "), 50_000, 55_000);
    }

    [EspIdfFact]
    public async Task The_clock_starts_at_2000_Clock_Start_sets_it_and_Stopwatch_and_TickCount64_count_the_same_time()
    {
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Console.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {DateTime.Now.Kind} {DateTime.UtcNow.Kind}");
            Clock.Start(new DateTime(2026, 11, 27, 18, 0, 0));
            var ticks = Environment.TickCount64;
            Timing.DelayMilliseconds(1500);
            Console.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Console.WriteLine(Environment.TickCount64 - ticks);
            Console.WriteLine(Math.Abs((DateTime.Now - DateTime.UtcNow).TotalSeconds) < 1);
            var watch = Stopwatch.StartNew();
            Timing.DelayMilliseconds(250);
            watch.Stop();
            Console.WriteLine(watch.ElapsedMilliseconds + " " + watch.IsRunning);
            """, "Clock");

        // a chip has no time zones (Time zones: Now is UtcNow, Kind Local), and the clock counts from start-up until
        // Clock.Start (ChipSharp.Hardware's Clock)
        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        Assert.Matches(@"^2000-01-01 00:00:0\d Local Utc$", lines[1]);
        Assert.Equal("2026-11-27 18:00:01", lines[2]);
        Assert.InRange(long.Parse(lines[3], CultureInfo.InvariantCulture), 1500, 1510);
        Assert.Equal("True", lines[4]);
        Assert.Matches(@"^25[0-4] False$", lines[5]);
    }

    [EspIdfFact]
    public async Task The_timer_event_runs_on_the_programs_core_so_Interrupts_Off_holds_it_off_until_Restore()
    {
        // the timer's interrupt allocated from the program's task, on core 1 (esp_timer's ISR is on core 0 by default:
        // the handoff, 4 B): with it on core 0, the count would go on while core 1's interrupts are off
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Timing.EveryMilliseconds(20);
            Timing.DelayMilliseconds(205);
            Timing.Stop();
            Console.WriteLine("ticks: " + Ticks.Count);

            Ticks.Count = 0;
            Timing.AfterMilliseconds(30);
            Timing.DelayMilliseconds(100);
            Console.WriteLine("once: " + Ticks.Count);

            Ticks.Count = 0;
            Timing.EveryMilliseconds(1);
            Timing.DelayMilliseconds(10);
            var state = Interrupts.Off();
            var held = Ticks.Count;
            var t = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() - t < 20_000)
            {
            }

            var still = Ticks.Count;
            Interrupts.Restore(state);
            Timing.DelayMilliseconds(10);
            Timing.Stop();
            Console.WriteLine("held: " + (held > 0 && held == still) + ", again: " + (Ticks.Count > still));

            static class Ticks
            {
                public static volatile int Count;

                [Interrupt(Event.Timer)]
                static void Tick() => Count++;
            }
            """, "TimerEvent");

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nticks: 10\r\nonce: 1\r\nheld: True, again: True\r\n", Printed(run, "start"));
    }

    [EspIdfFact]
    public async Task A_timer_handler_calls_recursive_functions_and_computes_with_floats_on_the_programs_stack()
    {
        // ESP-IDF runs a level-1 handler on its interrupt stack (port_IntStack, in .dram1 below the program's static
        // stack), where every stack check of a recursive function would say the stack overflowed; the glue runs the
        // program's handlers on the program's own stack (espidf_xtensa.c's run_event), as the freestanding chips do, and
        // floats in them take the FPU (CONFIG_FREERTOS_FPU_IN_ISR, sdkconfig.runtime)
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    _ = Wifi.IsConnected;
                    Console.WriteLine("start");
                    Timing.EveryMilliseconds(5);
                    Timing.DelayMilliseconds(60);
                    Timing.Stop();
                    Console.WriteLine("fib " + Ticks.Fib + ", half " + (Ticks.Half > 0.49f && Ticks.Half < 0.51f) +
                        ", ticks " + (Ticks.Count >= 5));
                }
            }

            static class Ticks
            {
                public static volatile int Count;
                public static volatile int Fib;
                public static volatile float Half;

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    Count++;
                    Fib = Fibonacci(15);
                    Half = Count / (2.0f * Count);
                }

                static int Fibonacci(int n) => n < 2 ? n : Fibonacci(n - 1) + Fibonacci(n - 2);
            }
            """, "HandlerStack");

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nfib 610, half True, ticks True\r\n", Printed(run, "start"));
    }

    [EspIdfFact]
    public async Task The_pin_event_is_routed_to_the_programs_core_in_its_interrupt_matrix_as_QEMUs_trace_shows()
    {
        // QEMU's esp32s3 machine does not drive GPIO inputs, so the event is seen set up rather than run: the pin's
        // interrupt enabled in GPIO_PIN5_REG (0x60004088, INT_ENA at bit 13: ESP-IDF v6.1.1's esp32s3 gpio_reg.h and
        // gpio_ll.h, GPIO_LL_INTR_ENA = BIT(0)), and the GPIO's source (ETS_GPIO_INTR_SOURCE, 16: soc/esp32s3/interrupts.h)
        // routed to a CPU interrupt in core 1's matrix (INTERRUPT_CORE1_GPIO_INTERRUPT_PRO_MAP_REG, 0x600C2840:
        // interrupt_core1_reg.h with DR_REG_INTERRUPT_BASE 0x600C2000), never in core 0's (0x600C2040), which keeps
        // ETS_INVALID_INUM, 6 (soc.h; cpu_start.c's core_intr_matrix_clear writes it for every source at start-up)
        var folder = Path.Combine(_scratch, "qemu");
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Pin.Output(4);
            Pin.Write(4, true);
            Pin.Input(5, Pull.Up);
            Pin.WatchRising(5);
            Console.WriteLine("watching");
            Timing.DelayMilliseconds(20);
            Pin.Unwatch(5);
            Console.WriteLine("done");

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(4);
            """, "PinEvent", new IdfBoot { Trace = ["memory_region_ops_write"], Folder = folder });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nwatching\r\ndone\r\n", Printed(run, "start"));
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == 0x60004088 && (w.Value & (1u << 13)) != 0);
        Assert.Contains(writes, w => w.Address == 0x600C2840 && w.Value is not 6 and < 32);
        Assert.All(writes.Where(w => w.Address == 0x600C2040), w => Assert.Equal(6u, w.Value));
    }

    [EspIdfFact]
    [RunsLong]
    public async Task A_busy_loop_longer_than_the_task_watchdogs_5_seconds_runs_on_undisturbed()
    {
        // a C# loop on core 1 that never yields starves IDLE1; the task watchdog must not watch it (the handoff, 4 B:
        // CONFIG_ESP_TASK_WDT_CHECK_IDLE_TASK_CPU1=n; its timeout is 5 s by default, CONFIG_ESP_TASK_WDT_TIMEOUT_S)
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            var t = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() - t < 6_000_000)
            {
            }

            Console.WriteLine("still running");
            """, "BusyLoop", new IdfBoot { Milliseconds = 20_000 });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nstill running\r\n", Printed(run, "start"));
        Assert.DoesNotContain("task_wdt", All(run), StringComparison.Ordinal);
    }

    /// <summary>
    /// Each failure's program (each reaching Wifi in its Main), what it prints first, and .NET's words for the failure,
    /// as the freestanding Xtensa boards say them (espressif_failures.c; <see cref="Xtensa.XtensaFailureTests"/>).
    /// </summary>
    private static readonly Dictionary<string, (string Source, string Printed, string Message)> Failures =
        new(StringComparer.Ordinal)
    {
        ["index"] = ("""
            using System;
            class Program
            {
                static int[] values = { 1, 2, 3 };
                static int At(int i) => values[i];
                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(At(2));
                    Console.WriteLine(At(3));
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n3\r\n", "Unhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array."),
        ["null"] = ("""
            using System;
            class Node
            {
                public int Value;
            }

            class Program
            {
                static Node empty;
                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(empty.Value);
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n", "Unhandled exception. System.NullReferenceException: Object reference not set to an instance of an object."),
        ["divide"] = ("""
            using System;
            class Program
            {
                static int zero;
                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(7 / zero);
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n", "Unhandled exception. System.DivideByZeroException: Attempted to divide by zero."),
        ["throw"] = ("""
            using System;
            class Program
            {
                static void Check(int value)
                {
                    if (value > 2) throw new InvalidOperationException("too big: " + value);
                    Console.WriteLine(value);
                }

                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    for (int i = 0; i < 5; i++) Check(i);
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n0\r\n1\r\n2\r\n", "Unhandled exception. System.InvalidOperationException: too big: 3"),
        // the stack check of a function that calls itself (LlvmStackChecks, __chipsharp_stack_limit inside the task's
        // static stack): caught before FreeRTOS's own stack check or a crash, with the message of the freestanding build
        ["stack"] = ("""
            using System;
            class Program
            {
                static int Down(int n)
                {
                    if (n == 0) return 0;
                    int r = Down(n - 1);
                    return r * r % 7 + n;
                }

                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(Down(10));
                    Console.WriteLine(Down(1_000_000_000));
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n12\r\n", "Stack overflow."),
    };

    [EspIdfTheory]
    [InlineData("index")]
    [InlineData("null")]
    [InlineData("divide")]
    [InlineData("throw")]
    [InlineData("stack")]
    public async Task A_failure_says_dotnets_words_and_stops_the_program_at_its_failure_stop_with_no_panic_and_no_reboot(
        string failure)
    {
        var (source, printed, message) = Failures[failure];

        var run = await RunAsync(source, "Failure_" + failure);

        // chipsharp_halt_failure (B's, a real named function: EspQemu stops there), not ESP-IDF's panic handler, which
        // prints a Guru Meditation and a backtrace and, by default, reboots (CONFIG_ESP_SYSTEM_PANIC_PRINT_REBOOT)
        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal(printed + message + "\r\n", Printed(run, "before"));
        var all = All(run);
        Assert.DoesNotContain("Guru Meditation", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Backtrace:", all, StringComparison.Ordinal);
        Assert.DoesNotContain("abort()", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Rebooting", all, StringComparison.Ordinal);
    }

    [EspIdfFact]
    public async Task The_collector_keeps_what_the_stack_holds_across_collections_while_ESP_IDFs_tasks_and_the_timer_event_run()
    {
        // the prototype's churn (wifi-prototype/program/Program.cs: 14 collections around Wifi.Connect), with twenty
        // collections more, the timer event every millisecond, and a Connect on no network (ESP-IDF's code runs) between:
        // the stack scan (xthal_window_spill, sp - 16 to the stack's top: the Wi-Fi study, 2.4) must find keep's strings
        var run = await RunAsync("""
            using System;
            using System.Collections.Generic;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Timing.EveryMilliseconds(1);
            var keep = new List<string>();
            for (var i = 0; i < 20; i++)
            {
                keep.Add("keep " + i);
            }

            var churn = Churn(3000);
            Console.WriteLine("churned " + churn + ", keep[7] = " + keep[7] + ", keep[19] = " + keep[19]);
            for (var i = 0; i < 20; i++)
            {
                GC.Collect();
                Timing.DelayMilliseconds(1);
            }

            var connected = Wifi.Connect("ChipSharpNet", "password123", 500);
            churn = Churn(3000);
            var sum = 0;
            foreach (var s in keep)
            {
                sum += s.Length;
            }

            Timing.Stop();
            Console.WriteLine("after: churned " + churn + ", keep total length " + sum + ", connected " + connected +
                ", ticks " + (Ticks.Count > 20));

            static int Churn(int rounds)
            {
                var total = 0;
                for (var i = 0; i < rounds; i++)
                {
                    var text = "round " + i + " of " + rounds;
                    var parts = new List<string> { text, text + "!", i.ToString() };
                    total += parts[1].Length;
                }

                return total;
            }

            static class Ticks
            {
                public static volatile int Count;

                [Interrupt(Event.Timer)]
                static void Tick() => Count++;
            }
            """, "Churn", new IdfBoot { Milliseconds = 30_000 });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nchurned 55890, keep[7] = keep 7, keep[19] = keep 19\r\n" +
            "after: churned 55890, keep total length 130, connected False, ticks True\r\n", Printed(run, "start"));
    }

    [EspIdfTheory]
    [MemberData(nameof(CatchPrograms.Names), MemberType = typeof(CatchPrograms))]
    public async Task Each_catch_program_prints_what_dotnet_prints(string name)
    {
        var source = CatchPrograms.Source(name);
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, Path.Combine(_scratch, "dotnet"));

        var run = await RunAsync(ReachingWifi(source), "Catch_" + name);

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(dotnet.Text, Printed(run, FirstLine(dotnet.Text)));
    }

    [EspIdfTheory]
    [MemberData(nameof(CatchPrograms.UncaughtNames), MemberType = typeof(CatchPrograms))]
    public async Task An_exception_no_catch_takes_stops_the_program_as_without_a_catch(string name)
    {
        // "start", then .NET's words up to its stack trace, and the failure stop with no finally run (CatchSimulatorTests)
        var source = CatchPrograms.Uncaught.Single(program => program.Name == name).Source;
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, Path.Combine(_scratch, "dotnet"),
            failing: true);

        var run = await RunAsync(ReachingWifi(source), "Uncaught_" + name);

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("start\r\n" + CollectionProgramTests.WithoutStackTrace(dotnet.Errors), Printed(run, "start"));
    }

    [EspIdfFact]
    [RunsLong]
    public async Task Thousands_of_catches_from_deep_calls_with_the_timer_event_every_100_us_all_land_where_they_should()
    {
        // chipsharp_try_resume writes WINDOWSTART with the interrupts on (chipsharp_catch.c); under FreeRTOS an interrupt
        // there can leave WINDOWBASE and WINDOWSTART apart (ESP-IDF's esp_rom_longjmp.S sets PS.EXCM around the same
        // write): B's guard (the handoff, section 1). Deep calls make the windows spill; the event comes all the time
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    _ = Wifi.IsConnected;
                    Console.WriteLine("start");
                    Timing.EveryMicroseconds(100);
                    var caught = 0;
                    var sum = 0;
                    for (var i = 0; i < 5000; i++)
                    {
                        try
                        {
                            Deep(12, i);
                            Console.WriteLine("not here");
                        }
                        catch (InvalidOperationException e)
                        {
                            caught++;
                            sum += e.Message.Length;
                        }
                    }

                    Timing.Stop();
                    Console.WriteLine("caught " + caught + ", sum " + sum + ", ticks " + (Ticks.Count > 100));
                }

                static int Deep(int n, int i)
                {
                    if (n == 0)
                    {
                        throw new InvalidOperationException(i % 2 == 0 ? "even" : "odd");
                    }

                    return Deep(n - 1, i) + 1;
                }
            }

            static class Ticks
            {
                public static volatile int Count;

                [Interrupt(Event.Timer)]
                static void Tick() => Count++;
            }
            """, "CatchGuard", new IdfBoot { Milliseconds = 60_000 });

        // 2500 "even" and 2500 "odd": 17500 chars
        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\ncaught 5000, sum 17500, ticks True\r\n", Printed(run, "start"));
    }

    // the samples, and every other program of the corpora, on ESP-IDF builds: EspIdfConformanceTests (wave 2's piece F)

    // ---- building and booting --------------------------------------------------------------------------------------

    /// <summary>How a test program is booted: its board's network, what UART0 receives, how long, QEMU's trace.</summary>
    private sealed record IdfBoot
    {
        /// <summary>The board's "espIdf.network": "none" (no network: Connect is false), "openeth" or "wifi".</summary>
        public string Network { get; init; } = "none";

        /// <summary>QEMU's open_eth NIC (-nic user,model=open_eth) when true; no NIC (-nic none) otherwise.</summary>
        public bool Nic { get; init; }

        /// <summary>Bytes UART0 receives (QemuOptions.Sends).</summary>
        public IReadOnlyList<QemuSend> Sends { get; init; } = [];

        /// <summary>How long the program may run, in QEMU's milliseconds (QemuOptions.Milliseconds).</summary>
        public double Milliseconds { get; init; } = 10_000;

        /// <summary>QEMU's trace events to log into the folder's qemu.log (QemuOptions.Trace).</summary>
        public IReadOnlyList<string> Trace { get; init; } = [];

        /// <summary>Where the run's files go (QemuOptions.Folder); a temporary folder by default.</summary>
        public string? Folder { get; init; }
    }

    /// <summary><paramref name="source"/> built (<see cref="Build"/>) and booted (<see cref="BootAsync"/>).</summary>
    private async Task<QemuRun> RunAsync(string source, string name, IdfBoot? boot = null)
    {
        boot ??= new IdfBoot();
        return await BootAsync(Build(source, name, boot.Network), boot);
    }

    /// <summary>
    /// <paramref name="source"/> (C# with ChipSharp.Hardware) built as chipsharp build builds it, for piece A's test board
    /// of <paramref name="network"/> (<see cref="EspIdfTestBuild.Board"/>: it inherits esp32s3-devkitc and says
    /// <c>"espIdf": { "network": network }</c>, the handoff, 2.6): a program that reaches Wifi is an ESP-IDF app
    /// (ChipSharpBuilder's switch).
    /// </summary>
    private BuildResult Build(string source, string name, string network) =>
        EspIdfTestBuild.Build(source, Path.Combine(_scratch, name), network, name);

    /// <summary>
    /// Boots what <see cref="Build"/> made in QEMU's esp32s3 machine through piece A's helper
    /// (<see cref="EspIdfTestBuild.Options"/>): the merged flash image (the bootloader at 0x0, the partition table at
    /// 0x8000, the app at 0x10000), the ELF's chipsharp_halt and chipsharp_halt_failure as the stops
    /// (<see cref="QemuStop.Finished"/>, <see cref="QemuStop.Failed"/>), UART0 both ways with <paramref name="boot"/>'s
    /// Sends, its NIC, its time, its trace.
    /// </summary>
    private static Task<QemuRun> BootAsync(BuildResult build, IdfBoot boot) =>
        EspQemu.RunAsync(EspIdfTestBuild.Options(build, boot.Nic, boot.Milliseconds) with
        {
            Sends = boot.Sends,
            Trace = boot.Trace,
            Folder = boot.Folder,
        });

    // ---- what the program printed ----------------------------------------------------------------------------------

    /// <summary>
    /// What the program printed: UART0's bytes from the first whole line that is <paramref name="first"/> on (the boot's
    /// and the program's together: where an ESP-IDF image's program starts is the QEMU helper's to say; a whole line, as
    /// a sample's first line, "1" or "0", is in the ROM's own lines too: "ESP-ROM:esp32s3-20210327"), without ESP-IDF's
    /// own log lines ("W (123) tag: ...", the boot's at warnings; "E (...) esp_eth: ..." of open_eth's at each start and
    /// stop: the handoff, 8.2).
    /// </summary>
    private static string Printed(QemuRun run, string first)
    {
        var all = All(run);
        var line = Regex.Match(all, "(?m)^" + Regex.Escape(first) + "\\r?$");
        Assert.True(line.Success, $"No line '{first}' is on UART0:\n{run}");
        return IdfLogLine.Replace(all[line.Index..], "");
    }

    /// <summary>Everything UART0 sent, the boot's and the program's.</summary>
    private static string All(QemuRun run) => Encoding.UTF8.GetString(run.Boot.Concat(run.Uart0).ToArray());

    /// <summary>An ESP-IDF log line (esp_log's "L (time) tag: text"), colours and all, with its line end.</summary>
    private static readonly Regex IdfLogLine = new(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) [^\n]*\n", RegexOptions.Multiline);

    /// <summary>The lines of <paramref name="printed"/>, each without its CR LF.</summary>
    private static string[] Lines(string printed) => printed.Split("\r\n");

    /// <summary>The first line of <paramref name="text"/>, without its line end.</summary>
    private static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    /// <summary>The number after <paramref name="label"/> in <paramref name="line"/>: microseconds of Stopwatch's.</summary>
    private static long Microseconds(string line, string label)
    {
        Assert.StartsWith(label, line, StringComparison.Ordinal);
        return long.Parse(line[label.Length..], CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// <paramref name="source"/> with a read of Wifi.IsConnected first in its Main: a program that reaches Wifi (so an
    /// ESP-IDF app; false on the board's no network), and otherwise the program it was.
    /// </summary>
    private static string ReachingWifi(string source)
    {
        var main = MainStart.Match(source);
        Assert.True(main.Success, "the program has no static void Main()");
        return source.Insert(main.Index + main.Length, " _ = ChipSharp.Hardware.Wifi.IsConnected;");
    }

    private static readonly Regex MainStart = new(@"static void Main\(\)\s*\{");

    /// <summary>The 32-bit writes of QEMU's trace (memory_region_ops_write) in the folder's qemu.log, as Esp32RuntimeQemuTests reads them.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine.Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    private static readonly Regex WriteLine = new(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b");
}
