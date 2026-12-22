// ChipSharp runtime of an ESP-IDF build on the Xtensa chips with register windows (the runtime "espidf-xtensa": the
// ESP32-S3 in Wi-Fi wave 1, the ESP32 in wave 2's D1): the glue ESP-IDF's GCC builds in the generated project's
// component, which gives the program's objects (esp-clang's: the program and the runtime's portable files) what the
// freestanding esp32s3 and esp32 runtimes gave them, now that ESP-IDF owns the chip (src/ChipSharp.Abstractions/
// EspIdfBuild.cs; the Wi-Fi study, D:/Projects/Embedded/ChipSharp-research/wifi-study-2026-11-29.md, section 2; the
// wave-1 handoff of 2026-12-20, sections 2.5 and 4 B). Version 0 was the Wi-Fi prototype's chipsharp_idf.c; this is it
// completed.
//
//   the task           chipsharp_start_task (the generated main.c's app_main calls it) starts the program in a FreeRTOS
//                      task of its own with a static stack, pinned to CHIPSHARP_TASK_CORE (core 1: ESP-IDF's Wi-Fi task
//                      is pinned to core 0, CONFIG_ESP_WIFI_TASK_PINNED_TO_CORE_0), at CHIPSHARP_TASK_PRIORITY; the task
//                      runs chipsharp_chip_init, the program (chipsharp_entry), then chipsharp_halt
//   the stack checks   __chipsharp_stack_limit, an address STACK_MARGIN above the stack's bottom, which every function
//                      that can recurse compares (ChipSharp.Backend.Llvm's LlvmStackChecks); chipsharp_stack_overflow
//                      below it: the stack pointer back where the task started, then .NET's "Stack overflow."
//   the heap           chipsharp_heap_memory: a static block of CHIPSHARP_HEAP_BYTES (the block's "heap"), one region
//                      (on a board whose block names a PSRAM, a block of the PSRAM instead: espidf_psram.c, Wi-Fi wave 2 E3);
//                      chipsharp_heap_check_thread: only the program's task, never an interrupt, uses it;
//                      chipsharp_scan_stack: every register window spilled (ESP-IDF's xthal_window_spill), then the
//                      task's stack from the stack pointer less 16 to its top; chipsharp_heap_lock and _unlock (an
//                      event's add and remove: ChipSharp.Frontend's DelegateFunctions)
//   try/catch          chipsharp_spill_registers: the register windows onto the stack (chipsharp_catch.c's try_enter);
//                      chipsharp_catch.c guards its WINDOWSTART write itself, under CHIPSHARP_ESP_IDF
//   the console        chipsharp_console_write and chipsharp_failure_write: stdout (ESP-IDF's console, UART0 at 115200
//                      baud, and the S3's USB Serial/JTAG port as its secondary output: CONFIG_ESP_CONSOLE_UART_DEFAULT,
//                      CONFIG_ESP_CONSOLE_SECONDARY_USB_SERIAL_JTAG), each "\n" as it is (sdkconfig.runtime:
//                      CONFIG_LIBC_STDOUT_LINE_ENDING_LF), flushed before it returns; from an interrupt, or with
//                      interrupts off, straight into UART0's TX FIFO, polled (no lock may be waited for there);
//                      ChipSharp_Runtime_ConsoleRead: UART0's RX FIFO, the task asleep until its receive interrupt
//   time               delays (FreeRTOS's vTaskDelay for the whole ticks, CONFIG_FREERTOS_HZ=1000, then esp_timer's
//                      count polled to the microsecond), the clock, Stopwatch, Environment.TickCount64: esp_timer's
//                      64-bit count of microseconds since boot, from the program's start
//   the events         the timer event on core 1's own CCOMPARE0 (the Xtensa core's timer 0, its interrupt core-local),
//                      the pin event on the GPIO interrupt routed to core 1: both allocated with esp_intr_alloc from
//                      the program's task (ESP-IDF allocates an interrupt on the core that asks: intr_alloc.c), so a
//                      handler runs on the program's core, and Interrupts.Off (PS.INTLEVEL raised to 3 there) holds it
//                      off; each handler runs on the program's task's stack (run_event), as on the freestanding chips
//   pins, registers    ChipSharp.Hardware.Pin through ESP-IDF's GPIO LL (esp_hal_gpio's hal/gpio_ll.h) and the IO MUX;
//                      Registers as plain 32-bit reads and writes; Interrupts.Off and Restore (PS.INTLEVEL)
//   the stops          chipsharp_halt (the program has ended: its task suspended, its events running on) and
//                      chipsharp_halt_failure (it failed: its events off, its task suspended; no panic, no reboot),
//                      real functions, where the QEMU harness stops (tests/ChipSharp.Tests/Qemu/EspQemu.cs)
//   the peripherals    the ESP32-S3's serial ports with the uart event, I2C and SPI are files of their own (espidf_uart.c,
//                      espidf_i2c.c, espidf_spi.c, espidf_peripherals.h: Wi-Fi wave 2 E1), which this file gives
//                      chipsharp_espidf_run_event, the console's UART0 for Uart.Open(0, ...)
//                      (chipsharp_espidf_console_uart0_taken, chipsharp_espidf_console_received) and the failure's stop
//                      of their events (chipsharp_espidf_events_off)
//   analog parts       PWM, the ADC with the S3's temperature sensor, and the ESP32's DAC are files of their own too
//                      (espidf_pwm.c, espidf_adc.c, espidf_dac.c, espidf_analog.h: Wi-Fi wave 2 E2a), whose outputs this
//                      file's failure stop turns off first (chipsharp_espidf_outputs_off)
//   storage, the port  Storage on the partition table's "storage" partition (espidf_storage.c) and ConsolePort, the
//                      console's port as raw bytes (espidf_console_port.c), files of their own too (Wi-Fi wave 2, piece E3)
//
// The program's objects define, for the glue: chipsharp_entry; the events' entries the target's "interrupts" table
// names (chipsharp_isr_irq<n>, CHIPSHARP_TIMER_EVENT and CHIPSHARP_PIN_EVENT here, weak references: a program without a
// handler has none), which call the clear functions below first; ChipSharp_Runtime_StackOverflow and
// ChipSharp_Runtime_HeapInInterrupt (espressif_failures.c's messages, then chipsharp_halt_failure).
//
// Only the headers of the components every ESP-IDF component requires (ESP-IDF v6.1.1's tools/cmake/build.cmake,
// requires_common: freertos, esp_hw_support, hal, soc, esp_rom, esp_system, esp_libc, esp_stdio, ..., and the
// architecture's xtensa) and what they publicly require (esp_hw_support's esp_hal_gpio and esp_hal_uart) are included,
// so the glue builds in a component that requires only the features' components (EspIdfFeature.Components). ESP-IDF's
// LL headers say "The hal is not public api" (hal/gpio_ll.h); this glue is pinned to the version its target file names.
//
// One file for both chips: what differs comes from the target (the program's core, CHIPSHARP_TASK_CORE, from the chip
// file's "espIdf" block through espidf_xtensa_target.h) and from ESP-IDF's own headers for the chip the block names
// (sdkconfig.h's CONFIG_IDF_TARGET_<chip>, soc_caps.h, the chip's hal/gpio_ll.h, uart_ll.h and rtc_io_ll.h, which hold
// each chip's register layout), never from addresses written here. On the ESP32 (the ESP32 TRM's chapters "IO_MUX and
// GPIO Matrix" and "Interrupt Matrix"; the ESP32 errata as the freestanding esp32 runtime cites them):
//   - the program's core is the APP CPU, whose GPIO interrupt and status are its own (PIN_INTERRUPT_ENABLE below);
//   - a pad that has an RTC function takes its pulls in RTCIO (errata GPIO-3.6: set_pull below);
//   - edge interrupts in one group of pins can be lost (errata GPIO-3.14): the pin event uses level interrupts there, as
//     the freestanding esp32 runtime does (esp32_interrupts.c);
//   - FreeRTOS's tick is a core timer, which sdkconfig.esp32 moves to timer 1 (interrupt 15), so that core 1's
//     CCOMPARE0 is the timer event's as on the S3; TIMG0 is ESP-IDF's (esp_timer's LAC timer, the task watchdog's MWDT0)
//     and the glue never touches it;
//   - UART0's RX FIFO and its counts are read with this core's interrupts off (errata CPU-3.21, UART-3.17: uart_receive).

#include <stdint.h>
#include <stdio.h>
#include "sdkconfig.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "esp_intr_alloc.h"
#include "xtensa/hal.h"
#include "soc/soc.h"
#include "soc/interrupts.h"
#include "soc/gpio_reg.h"
#include "soc/gpio_sig_map.h"
#include "soc/io_mux_reg.h"
#include "hal/gpio_ll.h"
#include "hal/uart_ll.h"
#if CONFIG_IDF_TARGET_ESP32
#include "hal/rtc_io_ll.h"
#endif
#include "chipsharp_espidf.h"
#include "espidf_xtensa_target.h"

#if __has_include("esp_timer.h")
#include "esp_timer.h"
#else
// esp_timer (components/esp_timer/include/esp_timer.h: "int64_t esp_timer_get_time(void)", the microseconds since
// boot, callable from an interrupt): in every ESP-IDF app (esp_system requires it), but its header is on the include
// path only of a component that requires esp_timer, which the features' components do not publicly
int64_t esp_timer_get_time(void);
#endif

#define CHIPSHARP_STRINGIFY(x) #x
#define CHIPSHARP_STRING(x) CHIPSHARP_STRINGIFY(x)

// Room below __chipsharp_stack_limit: a function that checks the stack finds it below the limit with its own frame set
// up there already, and ESP-IDF's interrupt entry saves an interrupted task's registers below its stack pointer
// (XT_STK_FRMSZ, xtensa_context.h) before it moves to the interrupt stack; the freestanding Xtensa boards keep a quarter
// of the stack, at most 1 KB (ChipSharp.Toolchain.Clang's LinkerScript.StackMargin), and this has the interrupt frame more
// (the Wi-Fi prototype kept 1536 bytes)
#define STACK_MARGIN 2048

// PS.INTLEVEL raised to XCHAL_EXCM_LEVEL (3, core-isa.h): every level-1 to level-3 interrupt of this core held off, as
// FreeRTOS's portSET_INTERRUPT_MASK_FROM_ISR does (the Wi-Fi study, section 2.4)
#define MASKED_LEVEL 3

// ---- The task -----------------------------------------------------------------------------------------------------

// the task's stack (StackType_t is a byte in ESP-IDF's FreeRTOS: xTaskCreateStaticPinnedToCore takes its depth in bytes,
// ESP-IDF's FreeRTOS "Kernel" docs), and its control block: static, so the stack checks' limit is a link-time address
StackType_t chipsharp_task_stack[CHIPSHARP_STACK_BYTES] __attribute__((aligned(16)));
static StaticTask_t chipsharp_task_tcb;
static TaskHandle_t chipsharp_task;

// the stack checks compare the stack pointer with this symbol's address
__asm__(".global __chipsharp_stack_limit\n\t.set __chipsharp_stack_limit, chipsharp_task_stack + " CHIPSHARP_STRING(STACK_MARGIN));

// the stack pointer when the task started, below which chipsharp_stack_overflow calls the overflow's message
uintptr_t chipsharp_task_sp;

// ESP-IDF's PS.INTLEVEL of the code running on this core (0 in a task with interrupts on)
static inline unsigned int interrupt_level(void)
{
    unsigned int ps;
    __asm__ volatile("rsr %0, PS" : "=r"(ps));
    return ps & 0xfu;
}

static inline unsigned int interrupts_off(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, " CHIPSHARP_STRING(MASKED_LEVEL) : "=r"(ps) : : "memory");
    return ps;
}

static inline void interrupts_back(unsigned int ps)
{
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
}

// True when the code running may wait for FreeRTOS (a lock, a delay, a notification): the program's task (or any task)
// with interrupts on, not an interrupt's handler, the scheduler running
static int can_wait(void)
{
    return !xPortInIsrContext() && interrupt_level() == 0 && xTaskGetSchedulerState() == taskSCHEDULER_RUNNING;
}

static void chipsharp_task_main(void *argument)
{
    (void)argument;
    uintptr_t sp;
    __asm__ volatile("mov %0, a1" : "=r"(sp));
    chipsharp_task_sp = sp & ~(uintptr_t)15;
    chipsharp_chip_init();
    (void)chipsharp_entry();
    chipsharp_halt();
}

void chipsharp_start_task(void)
{
    chipsharp_task = xTaskCreateStaticPinnedToCore(chipsharp_task_main, "chipsharp", CHIPSHARP_STACK_BYTES, NULL,
        CHIPSHARP_TASK_PRIORITY, chipsharp_task_stack, &chipsharp_task_tcb, CHIPSHARP_TASK_CORE);
}

// ---- The stack, and the stack overflow ----------------------------------------------------------------------------

// chipsharp_stack_overflow: a function that checks the stack found it below __chipsharp_stack_limit and called here with
// call8, never to come back (LlvmStackChecks declares it noreturn). As the freestanding one (xtensa_startup.S): no ENTRY
// (it runs in its caller's window); every interrupt masked and the window exceptions off (PS 0x0f: INTLEVEL 15, WOE 0)
// while this window is made the only one (WINDOWSTART its WINDOWBASE's bit alone: the frames' spills would write below
// the stack), done in a critical section as ESP-IDF's own longjmp does it ("after a FreeRTOS context switch in IDF, the
// values of WINDOWBASE and WINDOWSTART are not guaranteed to be the same": components/esp_rom/patches/
// esp_rom_longjmp.S); the stack pointer back where the task started (chipsharp_task_sp: what is above it, ESP-IDF's
// coprocessor and thread-local areas at the stack's top, stays as it is); PS back as it was (the program's interrupts
// as they were: on, or off by Interrupts.Off, or an event's handler's level); then ChipSharp_Runtime_StackOverflow
// (espressif_failures.c: "Stack overflow.", then chipsharp_halt_failure), called through a register, as it may be
// farther than CALL4 reaches.
__asm__(
    "    .section .text.chipsharp_stack_overflow, \"ax\"\n"
    "    .literal_position\n"
    "    .global chipsharp_stack_overflow\n"
    "    .type chipsharp_stack_overflow, @function\n"
    "    .align 4\n"
    "chipsharp_stack_overflow:\n"
    "    rsr a3, PS\n"
    "    movi a2, 0x0f\n"
    "    wsr a2, PS\n"
    "    rsync\n"
    "    rsr a2, WINDOWBASE\n"
    "    ssl a2\n"
    "    movi a4, 1\n"
    "    sll a4, a4\n"
    "    wsr a4, WINDOWSTART\n"
    "    rsync\n"
    "    movi a2, chipsharp_task_sp\n"
    "    l32i a1, a2, 0\n"
    "    wsr a3, PS\n"
    "    rsync\n"
    "    movi a0, 0\n"
    "    movi a6, ChipSharp_Runtime_StackOverflow\n"
    "    callx4 a6\n"
    "1:  j 1b\n"
    "    .size chipsharp_stack_overflow, . - chipsharp_stack_overflow\n");

// chipsharp_call_on_stack(function, sp): runs function (void, no arguments) with the stack pointer at sp, then comes back
// on its own stack. The register windows of the callers are spilled to their save areas first (ESP-IDF's
// xthal_window_spill, as ESP-IDF's esp_shared_stack_invoke_function moves a task to another stack), so that none is live
// in the register file while a1 points elsewhere; the function is called with CALLX4, so that this frame is a 4-register
// one meanwhile, whose a0-a3 a window overflow keeps below the function's stack pointer, on the new stack (a frame that
// called with CALL8 would have its a4-a7 kept where the word 12 bytes below its own stack pointer says: a call8 frame's
// overflow, the Xtensa ISA's window vectors); its own stack pointer waits in a2 meanwhile, and a1 is put back before the
// RETW that brings the caller's window back from where it was spilled.
__asm__(
    "    .section .text.chipsharp_call_on_stack, \"ax\"\n"
    "    .literal_position\n"
    "    .global chipsharp_call_on_stack\n"
    "    .type chipsharp_call_on_stack, @function\n"
    "    .align 4\n"
    "chipsharp_call_on_stack:\n"
    "    entry a1, 32\n"
    "    movi a8, xthal_window_spill\n"
    "    callx8 a8\n"
    "    mov a8, a2\n"
    "    mov a2, a1\n"
    "    mov a1, a3\n"
    "    callx4 a8\n"
    "    mov a1, a2\n"
    "    retw\n"
    "    .size chipsharp_call_on_stack, . - chipsharp_call_on_stack\n");

void chipsharp_call_on_stack(void (*function)(void), uintptr_t sp);

// The bytes left between the program's task's stack pointer and an event's handler's frames
#define EVENT_GAP 64

// Runs an event's entry (the program's chipsharp_isr_irq<n>) from its interrupt's handler on the program's task's stack,
// below what the task uses (pxTopOfStack, the first word of its control block: FreeRTOS's tasks.c, "THIS MUST BE THE FIRST
// MEMBER OF THE TCB STRUCT", which ESP-IDF's interrupt entry sets to the interrupted task's stack pointer, and a context
// switch to a waiting task's: portasm.S, _frxt_int_enter), as a freestanding chip runs it on its one stack: so the stack
// checks of the functions it calls compare its stack pointer with the program's limit, and not ESP-IDF's interrupt stack
// (port_IntStack, in .dram1 below the program's stack: any check there would say the stack overflowed). Events do not
// nest (all at level 1, and ESP-IDF's level-1 interrupts do not interrupt each other).
static void run_event(void (*entry)(void))
{
    uintptr_t used = (uintptr_t)*(StackType_t *volatile *)&chipsharp_task_tcb;
    chipsharp_call_on_stack(entry, (used - EVENT_GAP) & ~(uintptr_t)15);
}

// The uart event's interrupts (espidf_uart.c, Wi-Fi wave 2 E1: declared in espidf_peripherals.h) run the program's entry
// the same way
void chipsharp_espidf_run_event(void (*entry)(void))
{
    run_event(entry);
}

__attribute__((noinline)) void chipsharp_spill_registers(void)
{
    xthal_window_spill();
}

// ---- The heap -----------------------------------------------------------------------------------------------------

#if CHIPSHARP_HEAP_PSRAM
// the heap in the board's PSRAM, a block of it ESP-IDF's heap gives (espidf_psram.c: Wi-Fi wave 2, piece E3)
void chipsharp_espidf_psram_heap(char **start, char **end);
#elif CHIPSHARP_HEAP_BYTES > 0
static char chipsharp_heap_block[CHIPSHARP_HEAP_BYTES] __attribute__((aligned(16)));
#endif

void chipsharp_heap_memory(char **start, char **end)
{
#if CHIPSHARP_HEAP_PSRAM
    chipsharp_espidf_psram_heap(start, end);
#elif CHIPSHARP_HEAP_BYTES > 0
    *start = chipsharp_heap_block;
    *end = chipsharp_heap_block + CHIPSHARP_HEAP_BYTES;
#else
    *start = 0;
    *end = 0;
#endif
}

// The heap may be in the middle of an allocation or a collection when an interrupt comes, so only the program's task
// uses it, and never from an event's handler (the heap's lock masks this core only: the Wi-Fi study, section 2.4)
void chipsharp_heap_check_thread(void)
{
    if (xPortInIsrContext() || xTaskGetCurrentTaskHandle() != chipsharp_task)
    {
        ChipSharp_Runtime_HeapInInterrupt();
    }
}

// Every register window on the stack (a caller's values live in its window of the register file until something spills
// them), then the scan from this function's stack pointer less 16 (its caller's a0-a3 are there) to the stack's top: the
// program's task's stack is the only one that holds the program's references (an event's handler runs on it too)
__attribute__((noinline)) void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to))
{
    xthal_window_spill();
    uintptr_t *sp;
    __asm__ volatile("mov %0, a1" : "=r"(sp) : : "memory");
    scan(sp - 4, (uintptr_t *)(chipsharp_task_stack + CHIPSHARP_STACK_BYTES));
}

// Around the compare and store of an event's add and remove (Interlocked.CompareExchange: DelegateFunctions), as
// xtensa_heap.c's: this core's level-1 to level-3 interrupts masked, then PS back
unsigned int chipsharp_heap_lock(void)
{
    return interrupts_off();
}

void chipsharp_heap_unlock(unsigned int ps)
{
    interrupts_back(ps);
}

// ---- Time ---------------------------------------------------------------------------------------------------------

static int64_t start_microseconds; // esp_timer's count when the program started

static inline int64_t now_microseconds(void)
{
    return esp_timer_get_time();
}

static uint64_t uptime_microseconds(void)
{
    return (uint64_t)(now_microseconds() - start_microseconds);
}

// Waits until esp_timer's count reaches target: asleep in FreeRTOS for the whole ticks before it (vTaskDelay(n) wakes
// at the n-th tick interrupt from now, so after n - 1 to n ticks: never past the target), then polling; only polling from
// an event's handler or with interrupts off
static void sleep_until(int64_t target)
{
    if (can_wait())
    {
        int64_t left = target - now_microseconds();
        int64_t tick = 1000000 / configTICK_RATE_HZ;
        if (left >= tick)
        {
            vTaskDelay((TickType_t)(left / tick));
        }
    }

    while (now_microseconds() < target)
    {
    }
}

void ChipSharp_Runtime_DelayMilliseconds(chipsharp_i32 milliseconds)
{
    if (milliseconds > 0)
    {
        sleep_until(now_microseconds() + (int64_t)milliseconds * 1000);
    }
}

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds)
{
    if (microseconds > 0)
    {
        sleep_until(now_microseconds() + microseconds);
    }
}

// The software clock, in DateTime's ticks of 100 ns: the date it was given (Clock.Start), or 1 January 2000 until it is
// given one, and the uptime then (espressif_runtime.c's, the same). Read and written with this core's interrupts off,
// so that a handler that starts the clock never leaves half of it for the program to read (only this core uses it).
static long long clock_ticks = 630822816000000000LL;
static uint64_t clock_microseconds;

chipsharp_i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    unsigned int ps = interrupts_off();
    long long ticks = clock_ticks;
    uint64_t since = uptime_microseconds() - clock_microseconds;
    interrupts_back(ps);
    return ticks + (long long)since * 10;
}

// DateTime.Now: the chip has no time zones, so the same
chipsharp_i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

void ChipSharp_Runtime_ClockStart(chipsharp_i64 ticks)
{
    unsigned int ps = interrupts_off();
    clock_ticks = ticks;
    clock_microseconds = uptime_microseconds();
    interrupts_back(ps);
}

// Stopwatch.GetTimestamp, in microseconds since the program started; Stopwatch.Frequency is 1,000,000
chipsharp_i64 ChipSharp_Runtime_ClockTimestamp(void)
{
    return (chipsharp_i64)uptime_microseconds();
}

chipsharp_i64 ChipSharp_Runtime_ClockFrequency(void)
{
    return 1000000;
}

chipsharp_i64 ChipSharp_Runtime_ClockElapsedTicks(chipsharp_i64 start, chipsharp_i64 end)
{
    return (end - start) * 10;
}

chipsharp_i64 ChipSharp_Runtime_ClockTickCount64(void)
{
    return (chipsharp_i64)(uptime_microseconds() / 1000u);
}

// A chip keeps no time zone: its local time is UTC, an offset of 0 ticks
chipsharp_i64 ChipSharp_Runtime_LocalUtcOffset(void)
{
    return 0;
}

// ---- Interrupts off and registers ---------------------------------------------------------------------------------

// Interrupts.Off: this core's level-1 to level-3 interrupts (the program's events, and FreeRTOS's tick of this core)
// held off; returns PS as it was, which Restore writes back. Core 0, where ESP-IDF's Wi-Fi runs, goes on.
chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return (chipsharp_i32)interrupts_off();
}

void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state)
{
    interrupts_back((unsigned int)state);
}

chipsharp_u32 ChipSharp_Runtime_RegisterRead(chipsharp_u32 address)
{
    return *(volatile chipsharp_u32 *)(uintptr_t)address;
}

void ChipSharp_Runtime_RegisterWrite(chipsharp_u32 address, chipsharp_u32 value)
{
    *(volatile chipsharp_u32 *)(uintptr_t)address = value;
}

// ---- The console --------------------------------------------------------------------------------------------------

// UART0, ESP-IDF's console port (CONFIG_ESP_CONSOLE_UART_NUM 0), already at 115200 baud when the program starts
#define CONSOLE_UART (&UART0)

// Bytes into UART0's TX FIFO once it has room, polled: what any code may do, an interrupt's handler too
static void uart_send(const char *bytes, unsigned int count)
{
    for (unsigned int i = 0; i < count; i++)
    {
        while (uart_ll_get_txfifo_len(CONSOLE_UART) == 0)
        {
        }

        uart_ll_write_txfifo(CONSOLE_UART, (const uint8_t *)&bytes[i], 1);
    }
}

void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    if (can_wait())
    {
        fwrite(bytes, 1, count, stdout);
        fflush(stdout);
    }
    else
    {
        uart_send(bytes, count);
    }
}

// Weak: a program that owns the console's port (ChipSharp.Hardware.ConsolePort) has its own, which writes nothing
// (espidf_program.c, compiled with the program: Wi-Fi wave 2, piece E3), as the freestanding builds' writes nothing there
__attribute__((weak)) void chipsharp_failure_write(const char *text, chipsharp_count count)
{
    chipsharp_console_write(text, count);
}

// UART0's receive interrupts: more than RECEIVE_THRESHOLD bytes in the RX FIFO, or the line quiet for
// RECEIVE_TIMEOUT_BITS bits' time with bytes in it (a single key typed), as the freestanding S3's esp32s3_uart.c sets them
#define RECEIVE_THRESHOLD 1
#define RECEIVE_TIMEOUT_BITS 10
#define RECEIVE_INTERRUPTS (UART_INTR_RXFIFO_FULL | UART_INTR_RXFIFO_TOUT)

static intr_handle_t uart_interrupt;

// Set by Uart.Open(0, ...) (espidf_uart.c, Wi-Fi wave 2 E1), which takes UART0 for the program as the freestanding S3's
// Uart does (esp32s3_serial.c): the next byte of the program's port 0 buffer, or -1. That port's interrupt then fills the
// buffer and wakes the program's task (chipsharp_espidf_console_received), and Console.Read reads the buffer.
static chipsharp_i32 (*uart0_take)(void);

// A byte came: the receive interrupts off again (the bytes stay in the FIFO, 128 of them, and a level interrupt would
// come again and again until Read takes them), and the program's task, waiting in Console.Read, wakes
static void uart_received(void *argument)
{
    (void)argument;
    uart_ll_disable_intr_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
    uart_ll_clr_intsts_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
    BaseType_t woken = pdFALSE;
    vTaskNotifyGiveFromISR(chipsharp_task, &woken);
    portYIELD_FROM_ISR(woken);
}

// The next byte of UART0's RX FIFO, or -1. Its count and the FIFO are read with this core's interrupts off: on the ESP32
// a FIFO read that an interrupt cuts short halts the APB peripherals and a count read so cut counts a byte too few (the
// errata the freestanding esp32 runtime cites, CPU-3.21 and UART-3.17: src/ChipSharp.Runtime.Esp32/esp32_uart.c, which
// reads both with its interrupts masked; ESP-IDF's own UART driver reads the FIFO in its interrupt handler); ESP-IDF's
// esp32 uart_ll.h reads the FIFO through its DPORT address, as the errata say (uart_ll_read_rxfifo, "we use APB address")
static int uart_receive(void)
{
    if (uart0_take != NULL)
    {
        return uart0_take();
    }

    unsigned int ps = interrupts_off();
    int received = -1;
    if (uart_ll_get_rxfifo_len(CONSOLE_UART) != 0)
    {
        uint8_t byte;
        uart_ll_read_rxfifo(CONSOLE_UART, &byte, 1);
        received = byte;
    }

    interrupts_back(ps);
    return received;
}

// The next byte wakes the program's task: UART0's receive interrupt, allocated on this core the first time (ESP-IDF's
// console reads no input itself, and its UART driver is not installed, so nothing else takes UART0's interrupt). The
// caller looks at the FIFO again after this: a byte that came before the clear is there, one after it raises the interrupt.
static void uart_listen(void)
{
    if (uart0_take != NULL)
    {
        return; // the program's port 0 interrupt wakes the task
    }

    if (uart_interrupt == NULL)
    {
        uart_ll_set_rxfifo_full_thr(CONSOLE_UART, RECEIVE_THRESHOLD);
        uart_ll_set_rx_tout(CONSOLE_UART, RECEIVE_TIMEOUT_BITS);
        uart_ll_disable_intr_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
        if (esp_intr_alloc(ETS_UART0_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1, uart_received, NULL, &uart_interrupt) != ESP_OK)
        {
            uart_interrupt = NULL;
            return;
        }
    }

    unsigned int ps = interrupts_off();
    uart_ll_clr_intsts_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
    uart_ll_ena_intr_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
    interrupts_back(ps);
}

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none
static int console_next = -1;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none
static unsigned int console_low_surrogate;

// The next byte of UART0's input, the task asleep until one comes (with interrupts off, or before the scheduler runs, the
// FIFO polled)
static unsigned int console_byte(void)
{
    if (console_next >= 0)
    {
        unsigned int value = (unsigned int)console_next;
        console_next = -1;
        return value;
    }

    for (;;)
    {
        int received = uart_receive();
        if (received >= 0)
        {
            return (unsigned int)received;
        }

        if (!can_wait())
        {
            continue;
        }

        uart_listen();
        received = uart_receive();
        if (received >= 0)
        {
            return (unsigned int)received;
        }

        if (uart_interrupt != NULL || uart0_take != NULL)
        {
            ulTaskNotifyTake(pdTRUE, portMAX_DELAY);
        }
    }
}

// Uart.Open(0, ...) takes UART0 (espidf_uart.c, before it allocates the port's interrupt on this core): the console's own
// receive interrupt, if Console.Read had allocated it, off and freed (a source has one interrupt of a core: the interrupt
// matrix's map register), and from now on Console.Read reads take's bytes
void chipsharp_espidf_console_uart0_taken(chipsharp_i32 (*take)(void))
{
    if (uart_interrupt != NULL)
    {
        uart_ll_disable_intr_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
        esp_intr_free(uart_interrupt);
        uart_interrupt = NULL;
    }

    uart0_take = take;
}

// From the program's UART0 interrupt (espidf_uart.c): bytes came, and the program's task, waiting in Console.Read, wakes (a
// task that is not waiting finds the notification at its next wait, looks at the buffer, and waits again)
void chipsharp_espidf_console_received(void)
{
    BaseType_t woken = pdFALSE;
    vTaskNotifyGiveFromISR(chipsharp_task, &woken);
    portYIELD_FROM_ISR(woken);
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8 (the freestanding Espressif runtime's
// espressif_usb_console.c, the same): a char of one to three bytes, or the two halves of one of four bytes (a surrogate
// pair), and U+FFFD for each byte that is not part of a well-formed one. No line ending is translated (ESP-IDF's
// CONFIG_LIBC_STDIN_LINE_ENDING_* is for stdin, which this does not read). It never ends: a serial line has no end of
// input.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (console_low_surrogate != 0)
    {
        unsigned int low = console_low_surrogate;
        console_low_surrogate = 0;
        return (chipsharp_i32)low;
    }

    unsigned int first = console_byte();
    unsigned int count;
    unsigned int value;
    unsigned int low = 0x80u; // the range the next byte must be in (the second one's is narrower after some firsts)
    unsigned int high = 0xbfu;
    if (first < 0x80u)
    {
        return (chipsharp_i32)first;
    }
    else if (first >= 0xc2u && first <= 0xdfu)
    {
        count = 1;
        value = first & 0x1fu;
    }
    else if (first >= 0xe0u && first <= 0xefu)
    {
        count = 2;
        value = first & 0x0fu;
        low = first == 0xe0u ? 0xa0u : low;   // not an overlong form
        high = first == 0xedu ? 0x9fu : high; // not a surrogate
    }
    else if (first >= 0xf0u && first <= 0xf4u)
    {
        count = 3;
        value = first & 0x07u;
        low = first == 0xf0u ? 0x90u : low;   // not an overlong form
        high = first == 0xf4u ? 0x8fu : high; // not above U+10FFFF
    }
    else
    {
        return 0xfffd;
    }

    for (unsigned int i = 0; i < count; i++)
    {
        unsigned int next = console_byte();
        if (next < low || next > high)
        {
            console_next = (int)next;
            return 0xfffd;
        }

        value = (value << 6) | (next & 0x3fu);
        low = 0x80u;
        high = 0xbfu;
    }

    if (value >= 0x10000u)
    {
        value -= 0x10000u;
        console_low_surrogate = 0xdc00u | (value & 0x3ffu);
        return (chipsharp_i32)(0xd800u | (value >> 10));
    }

    return (chipsharp_i32)value;
}

// ---- Pins ---------------------------------------------------------------------------------------------------------

// The pins the chip has (soc_caps.h SOC_GPIO_VALID_GPIO_MASK, through hal/gpio_types.h GPIO_IS_VALID_GPIO: the S3's GPIO
// 0-21 and 26-48; the ESP32's 0-39 but 24 and 28-31, "0~39 valid except 24, 28~31"); other numbers are ignored, as on
// every chip
static int is_pin(chipsharp_i32 pin)
{
    return GPIO_IS_VALID_GPIO(pin);
}

// The pins with an output driver (soc_caps.h SOC_GPIO_VALID_OUTPUT_GPIO_MASK: every pin of the S3; the ESP32's but GPIO
// 34-39, "GPIO >= 34 are input only"); Pin.Output and Pin.Low ignore the others, as the freestanding esp32 runtime does
// (esp32_runtime.c: "GPIO 34-39 have no output driver: ignored")
static int is_output_pin(chipsharp_i32 pin)
{
    return GPIO_IS_VALID_OUTPUT_GPIO(pin);
}

// A pad's pull-up (up) or pull-down (!up) on or off. On the ESP32 a pad that also has an RTC function takes its pulls in
// RTCIO (its RUE and RDE), not IO_MUX: ESP32 errata GPIO-3.6, "For Pads With Both GPIO and RTC_GPIO Functionality, the
// GPIO Pull-up and Pull-down Configuration Register Fields Are Nonfunctional" (the freestanding esp32 runtime's
// esp32_runtime.c, select_gpio); ESP-IDF v6.1.1's esp_driver_gpio/src/gpio.c, "On ESP32, those PADs which have RTC
// functions must set pullup/down/drv capability via RTC register" (GPIO_RTCIO_ARE_INDEPENDENT 0 for
// CONFIG_IDF_TARGET_ESP32: its gpio_pullup_en takes rtc_gpio_pullup_en for them). rtc_io_num_map is the pad's RTC GPIO
// number, -1 for none (hal/rtc_io_periph.h; GPIO 34-39's have no pulls, rtc_io_desc's 0, which rtcio_ll leaves alone).
// Every other pad, and every pad of the S3, has them in IO_MUX (FUN_WPU, FUN_WPD: gpio_ll).
static void set_pull(int pin, int up, int on)
{
#if CONFIG_IDF_TARGET_ESP32
    int rtc = rtc_io_num_map[pin];
    if (rtc >= 0)
    {
        if (up)
        {
            on ? rtcio_ll_pullup_enable(rtc) : rtcio_ll_pullup_disable(rtc);
        }
        else
        {
            on ? rtcio_ll_pulldown_enable(rtc) : rtcio_ll_pulldown_disable(rtc);
        }

        return;
    }
#endif
    if (up)
    {
        on ? gpio_ll_pullup_en(&GPIO, (uint32_t)pin) : gpio_ll_pullup_dis(&GPIO, (uint32_t)pin);
    }
    else
    {
        on ? gpio_ll_pulldown_en(&GPIO, (uint32_t)pin) : gpio_ll_pulldown_dis(&GPIO, (uint32_t)pin);
    }
}

// The pad on the GPIO matrix (IO MUX function PIN_FUNC_GPIO) with its input on, and the matrix's output the pin's bit of
// GPIO_OUT (SIG_GPIO_OUT_IDX, its enable GPIO_ENABLE's bit), as espressif_runtime.c's select_gpio. On the ESP32 an RTC
// pad is given to the IO MUX first (RTCIO's MUX_SEL cleared: ESP-IDF's gpio_config does it with rtc_gpio_deinit, and
// rtcio_ll_function_select's RTCIO_LL_FUNC_DIGITAL, "0: GPIO connected to digital GPIO module"), as esp32_runtime.c does.
static void select_gpio(int pin)
{
#if CONFIG_IDF_TARGET_ESP32
    if (rtc_io_num_map[pin] >= 0)
    {
        rtcio_ll_function_select(rtc_io_num_map[pin], RTCIO_LL_FUNC_DIGITAL);
    }
#endif
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, PIN_FUNC_GPIO);
    gpio_ll_input_enable(&GPIO, (uint32_t)pin);
    GPIO.func_out_sel_cfg[pin].val = SIG_GPIO_OUT_IDX;
}

// Pin.Output: the pin driven at its GPIO_OUT bit's level, which this leaves as it is (a Write before Output sets the
// level it starts at), as ESP-IDF's gpio_set_direction
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    if (is_output_pin(pin))
    {
        select_gpio(pin);
        gpio_ll_output_enable(&GPIO, (uint32_t)pin);
    }
}

// Pin.Input: not driven, no pull (whatever the reset left)
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    if (is_pin(pin))
    {
        gpio_ll_output_disable(&GPIO, (uint32_t)pin);
        select_gpio(pin);
        set_pull(pin, 1, 0);
        set_pull(pin, 0, 0);
    }
}

// Pin.Input(pin, pull): 1 up, 2 down; any other number leaves no pull
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    ChipSharp_Runtime_PinInput(pin);
    if (!is_pin(pin))
    {
        return;
    }

    if (pull == 1)
    {
        set_pull(pin, 1, 1);
    }
    else if (pull == 2)
    {
        set_pull(pin, 0, 1);
    }
}

void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (is_pin(pin))
    {
        gpio_ll_set_level(&GPIO, (uint32_t)pin, high != 0);
    }
}

// Pin.Toggle: GPIO_OUT's bit read, then the other level set through W1TS or W1TC, so that no other bit of GPIO_OUT is
// written (core 0 may drive other pins meanwhile), with this core's interrupts off (a handler may toggle it too)
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (!is_pin(pin))
    {
        return;
    }

    unsigned int ps = interrupts_off();
    uint32_t out = pin < 32 ? GPIO.out >> pin : GPIO.out1.val >> (pin - 32);
    gpio_ll_set_level(&GPIO, (uint32_t)pin, (out & 1u) == 0);
    interrupts_back(ps);
}

chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    return is_pin(pin) ? gpio_ll_get_level(&GPIO, (uint32_t)pin) : 0;
}

// Pin.Low: the latch low first, the pad the GPIO matrix's with its pull-up (as Release leaves it), then driven: low,
// never high on the way
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if (is_output_pin(pin))
    {
        gpio_ll_set_level(&GPIO, (uint32_t)pin, 0);
        select_gpio(pin);
        set_pull(pin, 1, 1);
        gpio_ll_output_enable(&GPIO, (uint32_t)pin);
    }
}

// Pin.Release: not driven first, then the pad the GPIO matrix's with its pull-up
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    if (is_pin(pin))
    {
        gpio_ll_output_disable(&GPIO, (uint32_t)pin);
        select_gpio(pin);
        set_pull(pin, 1, 1);
    }
}

// Waits until the pin reads wanted (1 or 0): 1, and esp_timer's count then in *at; 0 when the count reached end first
static int wait_for(int pin, int wanted, int64_t end, int64_t *at)
{
    for (;;)
    {
        for (unsigned int i = 0; i < 16u; i++)
        {
            if (gpio_ll_get_level(&GPIO, (uint32_t)pin) == wanted)
            {
                *at = now_microseconds();
                return 1;
            }
        }

        if (now_microseconds() >= end)
        {
            return 0;
        }
    }
}

// Pin.PulseIn: the pin leaves the level, reaches it, leaves it again, each edge's time read as soon as it is seen; GPIO_IN
// polled, so it works with interrupts off
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if (!is_pin(pin) || timeout <= 0)
    {
        return 0;
    }

    int level = high != 0;
    int64_t end = now_microseconds() + timeout;
    int64_t start;
    int64_t stop;
    if (!wait_for(pin, !level, end, &start) || !wait_for(pin, level, end, &start) || !wait_for(pin, !level, end, &stop))
    {
        return 0;
    }

    return (chipsharp_i32)(stop - start);
}

// ---- The timer event: core 1's CCOMPARE0 --------------------------------------------------------------------------
//
// The Xtensa core's timer 0 (CCOMPARE0 against CCOUNT, the CPU's clock count: its interrupt, internal interrupt 6 at
// level 1, is the core's own, so it comes on the program's core; ESP-IDF's FreeRTOS tick on the S3 is SYSTIMER's,
// CONFIG_FREERTOS_SYSTICK_USES_SYSTIMER, and leaves it free: freertos/port_systick.c; on the ESP32, which has no SYSTIMER,
// the tick is a core timer, timer 0 by default, which reserves interrupt 6 on both cores (esp_hw_support/port/esp32/
// esp_cpu_intr.c: "[6] = ... ESP_CPU_INTR_DESC_FLAG_RESVD" under CONFIG_FREERTOS_CORETIMER_0), so the runtime's
// sdkconfig.esp32 moves it to timer 1, CONFIG_FREERTOS_CORETIMER_1, "Timer 1 (int 15, level 3)": freertos/Kconfig).
// The ESP32's TIMG0 is not used: esp_timer's LAC timer and the task watchdog's MWDT0 are there. The times are kept in
// esp_timer's microseconds, as the freestanding runtime keeps them in SYSTIMER's ticks; the comparator is only the
// alarm, armed for at most ARM_MOST_MICROSECONDS ahead (CCOUNT is 32 bits) and checked against esp_timer when it rings,
// so a CCOUNT that runs another speed than measured makes it ring early (it is armed again) or a little late. A write of
// CCOMPARE0 clears its interrupt (the Xtensa ISA, the Timer Interrupt Option).

#define MAX_MILLISECONDS 2147483 // the longest time, as on the other chips (chipsharp_hardware.h)
#define ARM_MOST_MICROSECONDS 10000000
#define ARM_LEAST_CYCLES 256u

static intr_handle_t timer_interrupt;
static uint32_t cycles_per_microsecond = 160; // measured at the start (chipsharp_chip_init)
static int64_t timer_next;                     // esp_timer's count the event comes at
static int64_t timer_period;                   // microseconds from one time to the next; 0 for once (After)
static volatile int timer_running;

extern void CHIPSHARP_TIMER_EVENT(void) __attribute__((weak));

static inline uint32_t cycle_count(void)
{
    uint32_t count;
    __asm__ volatile("rsr %0, CCOUNT" : "=r"(count));
    return count;
}

static inline void set_comparator(uint32_t value)
{
    __asm__ volatile("wsr %0, CCOMPARE0\n\trsync" : : "r"(value) : "memory");
}

// CCOMPARE0 for timer_next: at once (ARM_LEAST_CYCLES from now) when it has come; this core's interrupts are off, or this
// is the timer's handler
static void arm_timer(void)
{
    int64_t left = timer_next - now_microseconds();
    uint32_t cycles = ARM_LEAST_CYCLES;
    if (left > ARM_MOST_MICROSECONDS)
    {
        cycles = ARM_MOST_MICROSECONDS * cycles_per_microsecond;
    }
    else if (left > 0)
    {
        cycles = (uint32_t)left * cycles_per_microsecond;
    }

    if (cycles < ARM_LEAST_CYCLES)
    {
        cycles = ARM_LEAST_CYCLES;
    }

    // a target CCOUNT passed before the write took effect would ring only after CCOUNT went round (26 s at 160 MHz)
    for (;;)
    {
        uint32_t target = cycle_count() + cycles;
        set_comparator(target);
        if ((int32_t)(cycle_count() - target) < 0)
        {
            return;
        }

        cycles *= 2;
    }
}

// CCOMPARE0 rang: the program's handler when the time has come (its entry calls chipsharp_clear_timer_event first),
// else the alarm armed again
static void timer_rang(void *argument)
{
    (void)argument;
    if (!timer_running)
    {
        set_comparator(cycle_count() - 1u);
        return;
    }

    if (now_microseconds() < timer_next)
    {
        arm_timer();
        return;
    }

    run_event(CHIPSHARP_TIMER_EVENT);
}

static void stop_timer(void)
{
    timer_running = 0;
    if (timer_interrupt != NULL)
    {
        esp_intr_disable(timer_interrupt);
    }

    set_comparator(cycle_count() - 1u);
}

// The interrupt entry calls this before the handler. A time missed while a handler ran too long comes at once (its time
// is already past), so that Every runs the handler as many times as the time says.
void chipsharp_clear_timer_event(void)
{
    if (timer_period != 0)
    {
        timer_next += timer_period;
        arm_timer();
    }
    else
    {
        stop_timer();
    }
}

// The event comes first after microseconds, then every period (0: only once)
static void start_timer(int64_t microseconds, int64_t period)
{
    if (timer_interrupt == NULL)
    {
        return;
    }

    unsigned int ps = interrupts_off();
    timer_period = period;
    timer_next = now_microseconds() + microseconds;
    timer_running = 1;
    arm_timer();
    esp_intr_enable(timer_interrupt);
    interrupts_back(ps);
}

static int64_t milliseconds_as_microseconds(chipsharp_i32 milliseconds)
{
    if (milliseconds <= 0)
    {
        return 0;
    }

    return (int64_t)(milliseconds > MAX_MILLISECONDS ? MAX_MILLISECONDS : milliseconds) * 1000;
}

static void every(int64_t microseconds)
{
    if (microseconds == 0)
    {
        unsigned int ps = interrupts_off();
        stop_timer();
        interrupts_back(ps);
    }
    else
    {
        start_timer(microseconds, microseconds);
    }
}

void ChipSharp_Runtime_TimerEveryMilliseconds(chipsharp_i32 milliseconds)
{
    every(milliseconds_as_microseconds(milliseconds));
}

void ChipSharp_Runtime_TimerEveryMicroseconds(chipsharp_i32 microseconds)
{
    every(microseconds > 0 ? microseconds : 0);
}

void ChipSharp_Runtime_TimerAfterMilliseconds(chipsharp_i32 milliseconds)
{
    start_timer(milliseconds_as_microseconds(milliseconds), 0);
}

void ChipSharp_Runtime_TimerAfterMicroseconds(chipsharp_i32 microseconds)
{
    start_timer(microseconds > 0 ? microseconds : 0, 0);
}

void ChipSharp_Runtime_TimerStop(void)
{
    every(0);
}

// ---- The pin event: the GPIO interrupt on core 1 ------------------------------------------------------------------

static intr_handle_t pin_interrupt;

extern void CHIPSHARP_PIN_EVENT(void) __attribute__((weak));

// INT_ENA's bit of the interrupt for the program's core (GPIO_PINn's INT_ENA field, the register's bits 13-17,
// GPIO_PIN0_INT_ENA_S). On the ESP32 each CPU has its own: bit 0 the APP CPU's, bit 2 the PRO CPU's (ESP-IDF v6.1.1's
// esp32 hal/gpio_ll.h, GPIO_LL_APP_CPU_INTR_ENA BIT(0) and GPIO_LL_PRO_CPU_INTR_ENA BIT(2), which its
// gpio_ll_intr_enable_on_core sets for core 1 and core 0; the ESP32 TRM v5's GPIO_PINn_REG, "bit0: APP CPU interrupt
// enable ... bit3: PRO CPU interrupt enable", numbers the field's third bit 3: ESP-IDF's BIT(2) is the one the
// freestanding esp32 runtime sets too, esp32_interrupts.c PRO_CPU_INTERRUPT 4), and the program's core 1 is the APP CPU.
// On the S3 one bit serves both cores (its gpio_ll.h: "pro cpu and app cpu shares the same interrupt enable bit",
// GPIO_LL_INTR_ENA BIT(0)), and the GPIO source reaches core 1 alone because it is routed in core 1's interrupt matrix
// only. On both, esp_intr_alloc from the program's task routes the source in its core's matrix (chipsharp_chip_init: on
// the ESP32 DPORT's APP_GPIO_INTERRUPT_MAP, the ESP32 TRM's chapter "Interrupt Matrix", APP_<source>_MAP for the APP
// CPU and PRO_<source>_MAP for the PRO CPU), never the other core's.
#if defined(GPIO_LL_APP_CPU_INTR_ENA)
#define PIN_INTERRUPT_ENABLE (CHIPSHARP_TASK_CORE == 0 ? GPIO_LL_PRO_CPU_INTR_ENA : GPIO_LL_APP_CPU_INTR_ENA)
#else
#define PIN_INTERRUPT_ENABLE GPIO_LL_INTR_ENA
#endif

// The pins whose interrupt for the program's core is on and has come: GPIO's status for that core (the ESP32's
// GPIO_ACPU_INT and _ACPU_INT1 for the APP CPU; the S3's GPIO_PCPU_INT and _INT1, "interrupt status on both cores":
// hal/gpio_ll.h, gpio_ll_get_intr_status and _high)
static void pin_status(uint32_t *low, uint32_t *high)
{
    gpio_ll_get_intr_status(&GPIO, CHIPSHARP_TASK_CORE, low);
    gpio_ll_get_intr_status_high(&GPIO, CHIPSHARP_TASK_CORE, high);
}

#if CONFIG_IDF_TARGET_ESP32
// On the ESP32 the pins' changes come as level interrupts, not edge ones: an edge interrupt can be lost when the status
// of another pin of its group (GPIO 0-31, GPIO 32-39) is cleared (ESP32 errata GPIO-3.14, every revision, "Within the
// Same Group of GPIO Pins, Edge Interrupts Cannot Be Used Together With Other Interrupts"), so a program that watches two
// pins could miss a press. The errata's workaround, the freestanding esp32 runtime's (esp32_interrupts.c): a watched
// pin's interrupt is the level it is not at (GPIO_PINn's INT_TYPE 5, high, while it is low; 4, low, while it is high);
// when it comes the pin has changed, and the handler of the interrupt turns the type to the other level (the next
// change) and clears the status after it (a level that still holds sets it again). The change was a rising one when the
// type was high, a falling one when it was low; one the program watches (pin_watched: 1 rising, 2 falling, 3 both) runs
// its handler, once for the changes of every pin that came together.
#define LEVEL_INTERRUPTS 1
#define LOW_LEVEL 4u
#define HIGH_LEVEL 5u

static uint8_t pin_watched[SOC_GPIO_PIN_COUNT];

// GPIO_PINn's INT_TYPE, the rest of the register as it is
static void set_interrupt_type(int pin, uint32_t type)
{
    GPIO.pin[pin].val = (GPIO.pin[pin].val & ~GPIO_PIN0_INT_TYPE_M) | (type << GPIO_PIN0_INT_TYPE_S);
}

// The pins of one group whose level interrupt came (status, from bit first on): each type turned to the other level;
// true when one of their changes is one the program watches
static int pins_changed(uint32_t status, int first)
{
    int watched = 0;
    while (status != 0)
    {
        int bit = __builtin_ctz(status);
        status &= status - 1u;
        int pin = first + bit;
        uint32_t type = (GPIO.pin[pin].val & GPIO_PIN0_INT_TYPE_M) >> GPIO_PIN0_INT_TYPE_S;
        uint32_t change = type == HIGH_LEVEL ? 1u : 2u;
        set_interrupt_type(pin, type == HIGH_LEVEL ? LOW_LEVEL : HIGH_LEVEL);
        if ((pin_watched[pin] & change) != 0)
        {
            watched = 1;
        }
    }

    return watched;
}
#endif

// A watched pin changed: the program's handler (its entry calls chipsharp_clear_pin_event first). On the ESP32 the level
// interrupts are turned and cleared here first, and a change the program does not watch only waits for the next
static void pin_changed(void *argument)
{
    (void)argument;
    uint32_t low;
    uint32_t high;
    pin_status(&low, &high);
    if (low == 0 && high == 0)
    {
        return;
    }

#if LEVEL_INTERRUPTS
    int watched = pins_changed(low, 0) | pins_changed(high, 32);
    gpio_ll_clear_intr_status(&GPIO, low);
    gpio_ll_clear_intr_status_high(&GPIO, high);
    if (!watched)
    {
        return;
    }
#endif

    run_event(CHIPSHARP_PIN_EVENT);
}

// The interrupt entry calls this before the handler: the status bits of the edges that made the interrupt come cleared;
// an edge after this runs the handler again. On the ESP32, nothing: pin_changed has done it
void chipsharp_clear_pin_event(void)
{
#if !LEVEL_INTERRUPTS
    uint32_t low;
    uint32_t high;
    pin_status(&low, &high);
    gpio_ll_clear_intr_status(&GPIO, low);
    gpio_ll_clear_intr_status_high(&GPIO, high);
#endif
}

// From now on the pin's changes (type: 1 rising, 2 falling, 3 both, 0 none) run the handler; changes from before are
// forgotten. GPIO_PINn's INT_TYPE (1 rising, 2 falling, 3 both edges; on the ESP32 the level it waits for, above) and
// INT_ENA (PIN_INTERRUPT_ENABLE: the program's core's interrupt). The whole register is written at once.
static void watch(chipsharp_i32 pin, uint32_t type)
{
    if (!is_pin(pin) || pin_interrupt == NULL)
    {
        return;
    }

    unsigned int ps = interrupts_off();
    uint32_t config = GPIO.pin[pin].val & ~(GPIO_PIN0_INT_TYPE_M | GPIO_PIN0_INT_ENA_M);
    if (type != 0)
    {
        gpio_ll_input_enable(&GPIO, (uint32_t)pin);
        uint32_t interrupt = type;
#if LEVEL_INTERRUPTS
        interrupt = gpio_ll_get_level(&GPIO, (uint32_t)pin) ? LOW_LEVEL : HIGH_LEVEL;
#endif
        config |= (interrupt << GPIO_PIN0_INT_TYPE_S) | ((uint32_t)PIN_INTERRUPT_ENABLE << GPIO_PIN0_INT_ENA_S);
    }

#if LEVEL_INTERRUPTS
    pin_watched[pin] = (uint8_t)type;
#endif
    GPIO.pin[pin].val = config;
    if (pin < 32)
    {
        gpio_ll_clear_intr_status(&GPIO, 1u << pin);
    }
    else
    {
        gpio_ll_clear_intr_status_high(&GPIO, 1u << (pin - 32));
    }

    if (type != 0)
    {
        esp_intr_enable(pin_interrupt);
    }

    interrupts_back(ps);
}

void ChipSharp_Runtime_PinWatch(chipsharp_i32 pin)
{
    watch(pin, 3);
}

void ChipSharp_Runtime_PinWatchRising(chipsharp_i32 pin)
{
    watch(pin, 1);
}

void ChipSharp_Runtime_PinWatchFalling(chipsharp_i32 pin)
{
    watch(pin, 2);
}

void ChipSharp_Runtime_PinUnwatch(chipsharp_i32 pin)
{
    watch(pin, 0);
}

// The uart event (its clear function, chipsharp_clear_uart_event, the target's "interrupts" table names) is espidf_uart.c's
// (Wi-Fi wave 2 E1), with the serial ports

// What turns off the interrupts of the events a peripheral's file allocates (espidf_uart.c's uart event: declared in
// espidf_peripherals.h), set by it; null while there are none
void (*chipsharp_espidf_events_off)(void);

// What turns the program's PWM and DAC outputs off when it fails (PWM low, DAC at 0 V and off: espidf_pwm.c's and
// espidf_dac.c's, declared in espidf_analog.h, Wi-Fi wave 2 E2a), set by the first Pwm.Output or Dac.Output; null while
// there are none. The freestanding build's failure stop calls chipsharp_outputs_off in a program that uses them
// (xtensa_failures.c); this glue is the same for every program of a board, so a pointer says it instead
void (*chipsharp_espidf_outputs_off)(void);

// ---- Start-up -----------------------------------------------------------------------------------------------------

// CCOUNT's cycles a microsecond, measured against esp_timer over MEASURE_MICROSECONDS (on the board, the CPU's clock,
// CONFIG_ESP_DEFAULT_CPU_FREQ_MHZ; in an emulator, whatever its CCOUNT counts at)
#define MEASURE_MICROSECONDS 1000

static void measure_cycles(void)
{
    int64_t start = now_microseconds();
    uint32_t first = cycle_count();
    while (now_microseconds() < start + MEASURE_MICROSECONDS)
    {
    }

    uint32_t cycles = (cycle_count() - first + MEASURE_MICROSECONDS / 2) / MEASURE_MICROSECONDS;
    cycles_per_microsecond = cycles > 0 ? cycles : 1;
}

// Before the program, in its task, on its core: the clock from now, and the events' interrupts allocated on this core
// (ESP-IDF's esp_intr_alloc takes the core that calls it), each off until the program starts its event, for a program
// that has a handler of it
void chipsharp_chip_init(void)
{
    start_microseconds = now_microseconds();
    if (CHIPSHARP_TIMER_EVENT != NULL)
    {
        measure_cycles();
        set_comparator(cycle_count() - 1u);
        if (esp_intr_alloc(ETS_INTERNAL_TIMER0_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1 | ESP_INTR_FLAG_INTRDISABLED,
                timer_rang, NULL, &timer_interrupt) != ESP_OK)
        {
            timer_interrupt = NULL;
        }
    }

    if (CHIPSHARP_PIN_EVENT != NULL)
    {
        if (esp_intr_alloc(ETS_GPIO_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1 | ESP_INTR_FLAG_INTRDISABLED, pin_changed, NULL,
                &pin_interrupt) != ESP_OK)
        {
            pin_interrupt = NULL;
        }
    }
}

// ---- The stops ----------------------------------------------------------------------------------------------------

// What the console still holds goes out: stdout flushed (when this may wait), then UART0's last byte on the line
void chipsharp_before_halt(void)
{
    if (can_wait())
    {
        fflush(stdout);
    }

    while (!uart_ll_is_tx_idle(CONSOLE_UART))
    {
    }
}

// The program has ended: its task suspended for good (its events may run on, as on the freestanding chips)
__attribute__((noinline, noreturn)) void chipsharp_halt(void)
{
    chipsharp_before_halt();
    for (;;)
    {
        vTaskSuspend(NULL);
    }
}

// The program failed (its message written): nothing of it runs again. Its events off, then its task suspended for good;
// from an event's handler, or with interrupts off, where it cannot be suspended, this core's interrupts masked and the
// core kept here (ESP-IDF's panic handler is not called: no Guru Meditation, no reboot, as the freestanding build's
// failure stop). A program's PWM and DAC outputs go off first, with this core's interrupts off, as the freestanding
// build's stop turns them off before its console's last bytes (xtensa_failures.c)
__attribute__((noinline, noreturn)) void chipsharp_halt_failure(void)
{
    if (chipsharp_espidf_outputs_off != NULL)
    {
        unsigned int masked = interrupts_off();
        chipsharp_espidf_outputs_off();
        interrupts_back(masked);
    }

    chipsharp_before_halt();
    int waits = can_wait();
    unsigned int ps = interrupts_off();
    timer_running = 0;
    if (timer_interrupt != NULL)
    {
        esp_intr_disable(timer_interrupt);
    }

    if (pin_interrupt != NULL)
    {
        esp_intr_disable(pin_interrupt);
    }

    if (chipsharp_espidf_events_off != NULL)
    {
        chipsharp_espidf_events_off();
    }

    if (waits)
    {
        interrupts_back(ps);
        for (;;)
        {
            vTaskSuspend(NULL);
        }
    }

    for (;;)
    {
    }
}

// ---- Console.KeyAvailable -------------------------------------------------------------------------------------------
//
// 1 when Console.Read has input waiting, else 0; never waits. Input waits as the second half of a char Console.Read began
// or a byte it read too far, as a byte in UART0's RX FIFO (uart_ll_get_rxfifo_len, which counts what UART0 has received
// whether its receive interrupt is on or not), or, once Uart.Open(0, ...) has taken UART0 (uart0_take), as a byte in the
// program's port 0 buffer, which is read ahead here and which Console.Read then takes first. A number read at once: an
// interrupt handler may read it too.

chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (console_low_surrogate != 0 || console_next >= 0)
    {
        return 1;
    }

    if (uart0_take != NULL)
    {
        console_next = uart0_take();
        return console_next >= 0;
    }

    // the count read with this core's interrupts off, as uart_receive reads it (the ESP32's errata CPU-3.21, UART-3.17)
    unsigned int ps = interrupts_off();
    chipsharp_i32 waiting = uart_ll_get_rxfifo_len(CONSOLE_UART) != 0;
    interrupts_back(ps);
    return waiting;
}

// ---- ChipSharp.Hardware's Memory.SystemFree -------------------------------------------------------------------------
//
// ESP-IDF's own heap's free internal RAM that takes byte-addressed data (heap_caps_get_free_size(MALLOC_CAP_INTERNAL |
// MALLOC_CAP_8BIT): components/heap/include/esp_heap_caps.h, whose heap component every ESP-IDF component requires,
// tools/cmake/build.cmake's requires_common): what Wi-Fi, lwIP and FreeRTOS have left beside the program's static heap
// block and its task's stack. esp_get_free_internal_heap_size (esp_system/port/esp_system_chip.c) asks DMA too; this
// counts every internal byte-addressable region. The portable chipsharp_heap.c leaves its own (0) out of an ESP-IDF
// build (CHIPSHARP_ESP_IDF), so this is the one linked. A number read at once: an interrupt handler may read it too.

#include "esp_heap_caps.h"

long long ChipSharp_Runtime_SystemFreeMemory(void)
{
    return (long long)heap_caps_get_free_size(MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT);
}
