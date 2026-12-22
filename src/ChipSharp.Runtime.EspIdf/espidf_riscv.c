// ChipSharp runtime of an ESP-IDF build on the RISC-V chips (the runtime "espidf-riscv": the ESP32-C3, C6 and C5 in
// Wi-Fi wave 2's D2): the glue ESP-IDF's GCC builds in the generated project's component, which gives the program's
// objects (clang's: the program and the runtime's portable files) what the freestanding esp32c3, esp32c6 and esp32c5
// runtimes gave them, now that ESP-IDF owns the chip (src/ChipSharp.Abstractions/EspIdfBuild.cs). espidf_xtensa.c is the
// same for the ESP32-S3 and the ESP32; this file is that one on a RISC-V core with one CPU, which the program shares with
// ESP-IDF's Wi-Fi:
//
//   the task           chipsharp_start_task (the generated main.c's app_main calls it) starts the program in a FreeRTOS
//                      task of its own with a static stack, on the one core (CHIPSHARP_TASK_CORE, 0), at
//                      CHIPSHARP_TASK_PRIORITY: below ESP-IDF's own tasks (the Wi-Fi task at 23, esp_timer's at 22, the
//                      event loop's at 20, lwIP's at 18: esp_wifi's, esp_timer's, esp_event's and lwip's Kconfig), so they
//                      take the core whenever they have work, and above the idle task; the task runs chipsharp_chip_init,
//                      the program (chipsharp_entry), then chipsharp_halt
//   the stack checks   __chipsharp_stack_limit, an address STACK_MARGIN above the stack's bottom, which every function
//                      that can recurse compares (ChipSharp.Backend.Llvm's LlvmStackChecks); chipsharp_stack_overflow
//                      below it: the stack pointer back where the task started, then .NET's "Stack overflow."
//   the heap           chipsharp_heap_memory: a static block of CHIPSHARP_HEAP_BYTES (the block's "heap"), one region;
//                      chipsharp_heap_check_thread: only the program's task, never an interrupt, uses it;
//                      chipsharp_scan_stack: the callee-saved registers (s0-s11) on the stack, then the task's stack from
//                      there to its top (riscv32_heap.c's, on the task's stack); chipsharp_heap_lock and _unlock (an event's
//                      add and remove: ChipSharp.Frontend's DelegateFunctions), mstatus.MIE as riscv32_heap.c's
//   try/catch          chipsharp_catch.c's RV32 frame needs nothing of the glue (no register windows): chipsharp_spill_
//                      registers, which its Xtensa frame calls, is here for the glue header's sake and does nothing
//   the console        chipsharp_console_write and chipsharp_failure_write: stdout (ESP-IDF's console, UART0 at 115200
//                      baud, and the USB Serial/JTAG port as its second output: CONFIG_ESP_CONSOLE_UART_DEFAULT,
//                      CONFIG_ESP_CONSOLE_SECONDARY_USB_SERIAL_JTAG, ESP-IDF's defaults on these chips), each "\n" as it is
//                      (sdkconfig.runtime.riscv: CONFIG_LIBC_STDOUT_LINE_ENDING_LF), flushed before it returns; from an
//                      interrupt, or with interrupts off, straight into UART0's TX FIFO and the USB port's, polled (no lock
//                      may be waited for there). ChipSharp_Runtime_ConsoleRead: UART0's RX FIFO and the USB port's OUT
//                      FIFO, the task asleep until either's interrupt. The boards' consoles are the USB port (the SuperMinis
//                      have no other) and UART0 (the C5 DevKitC's bridge, and QEMU's serial port): both, as on the
//                      freestanding S3
//   time               delays (FreeRTOS's vTaskDelay for the whole ticks, CONFIG_FREERTOS_HZ=1000, then esp_timer's count
//                      polled to the microsecond), the clock, Stopwatch, Environment.TickCount64: esp_timer's 64-bit count of
//                      microseconds since boot, from the program's start
//   the events         the timer event on SYSTIMER's alarm 1, compared with esp_timer's own counter (counter 0): alarm 1
//                      is FreeRTOS's tick of a second core (esp_hw_support's esp_private/systimer.h,
//                      SYSTIMER_ALARM_OS_TICK_CORE1), which a chip of one core leaves unused (freertos's port_systick.c
//                      sets the alarm of each core it runs: alarm 0 here), as the freestanding runtimes use it; the pin
//                      event on the GPIO interrupt. Both allocated with esp_intr_alloc at level 1 and not in IRAM: ESP-IDF
//                      holds them off while the flash is written (its spi_flash layer masks every interrupt not allocated
//                      IRAM-safe while the cache is off: components/spi_flash/cache_utils.c), as the program's handlers
//                      run from the flash, and Interrupts.Off holds them off. Each handler runs on the program's task's
//                      stack (run_event), as on the freestanding chips
//   pins, registers    ChipSharp.Hardware.Pin through ESP-IDF's GPIO LL (esp_hal_gpio's hal/gpio_ll.h) and the IO MUX;
//                      Registers as plain 32-bit reads and writes; Interrupts.Off and Restore (mstatus.MIE)
//   the stops          chipsharp_halt (the program has ended: its task suspended, its events running on) and
//                      chipsharp_halt_failure (it failed: its events off, its task suspended; no panic, no reboot),
//                      real functions, where the QEMU harness stops (tests/ChipSharp.Tests/Qemu/EspQemu.cs)
//   the peripherals    the serial port with the uart event, I2C, SPI, PWM, the ADC, the pulse counters and the bit streams
//                      are the Xtensa chips' files with these chips' branches (espidf_uart.c and the rest, with
//                      espidf_peripherals.h and espidf_analog.h), which this file gives chipsharp_espidf_run_event, the
//                      console's UART0 for Uart.Open(0, ...) (chipsharp_espidf_console_uart0_taken,
//                      chipsharp_espidf_console_received), the failure's stop of their events (chipsharp_espidf_events_off)
//                      and of their outputs (chipsharp_espidf_outputs_off)
//   storage, the port  Storage on the partition table's "storage" partition (espidf_storage.c) and ConsolePort, the
//                      console's port as raw bytes (espidf_console_port.c), the Xtensa chips' files
//
// Interrupts.Off on the core the program shares with Wi-Fi: mstatus.MIE cleared holds off every interrupt of the chip
// (the S3's and the ESP32's hold off only the program's core, Wi-Fi going on on the other), Wi-Fi's too, for as long as
// the program says: a long one delays the radio's work, which then catches up. ESP-IDF's own critical sections leave MIE
// as they find it (freertos/FreeRTOS-Kernel/portable/riscv/port.c, xPortSetInterruptMaskFromISR: "RV_SET_CSR(mstatus,
// old_mstatus & MSTATUS_MIE)"), so code the program calls with interrupts off never turns them on again; nothing here
// waits for FreeRTOS then (can_wait), as a yield on this port is an interrupt (vPortYield: "esp_crosscore_int_send_yield"),
// which would never come.
//
// The program's objects define, for the glue: chipsharp_entry; the events' entries the target's "interrupts" table names
// (chipsharp_isr_irq<n>, CHIPSHARP_TIMER_EVENT and CHIPSHARP_PIN_EVENT here, weak references: a program without a handler
// has none), which call the clear functions below first; ChipSharp_Runtime_StackOverflow and
// ChipSharp_Runtime_HeapInInterrupt (espressif_failures.c's messages, then chipsharp_halt_failure).
//
// One file for the three chips: what differs comes from ESP-IDF's own headers for the chip the block names (sdkconfig.h's
// CONFIG_IDF_TARGET_<chip>, soc_caps.h, the chip's hal/gpio_ll.h, uart_ll.h, usb_serial_jtag_ll.h and systimer_ll.h, which
// hold each chip's register layout), never from addresses written here. ESP-IDF's LL headers say "The hal is not public
// api" (hal/gpio_ll.h); this glue is pinned to the version its target file names.

#include <stdint.h>
#include <stdio.h>
#include "sdkconfig.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "esp_intr_alloc.h"
#include "esp_timer.h"
#include "esp_heap_caps.h"
#include "esp_private/systimer.h"
#include "soc/soc.h"
#include "soc/soc_caps.h"
#include "soc/interrupts.h"
#include "soc/gpio_sig_map.h"
#include "soc/io_mux_reg.h"
#include "hal/gpio_ll.h"
#include "hal/uart_ll.h"
#include "hal/usb_serial_jtag_ll.h"
#include "hal/systimer_ll.h"
#include "chipsharp_espidf.h"
#include "espidf_riscv_target.h"

#define CHIPSHARP_STRINGIFY(x) #x
#define CHIPSHARP_STRING(x) CHIPSHARP_STRINGIFY(x)

// Room below __chipsharp_stack_limit: a function that checks the stack finds it below the limit with its own frame set
// up there already, and ESP-IDF's interrupt entry saves an interrupted task's 32 registers and more below its stack
// pointer (RV_STK_FRMSZ, freertos/FreeRTOS-Kernel/portable/riscv/include/freertos/portmacro.h's frame) before it moves to
// the interrupt stack, as espidf_xtensa.c keeps
#define STACK_MARGIN 2048

// ---- The task -----------------------------------------------------------------------------------------------------

// the task's stack (StackType_t is a byte in ESP-IDF's FreeRTOS: xTaskCreateStaticPinnedToCore takes its depth in bytes),
// and its control block: static, so the stack checks' limit is a link-time address
StackType_t chipsharp_task_stack[CHIPSHARP_STACK_BYTES] __attribute__((aligned(16)));
static StaticTask_t chipsharp_task_tcb;
static TaskHandle_t chipsharp_task;

// the stack checks compare the stack pointer with this symbol's address
__asm__(".global __chipsharp_stack_limit\n\t.set __chipsharp_stack_limit, chipsharp_task_stack + " CHIPSHARP_STRING(STACK_MARGIN));

// the stack pointer when the task started, below which chipsharp_stack_overflow calls the overflow's message
uintptr_t chipsharp_task_sp;

// mstatus.MIE, every interrupt of the core on (8) or held off (0), is riscv/encoding.h's MSTATUS_MIE (the riscv component's,
// which FreeRTOS's port includes)

static inline unsigned int interrupts_enabled(void)
{
    unsigned int status;
    __asm__ volatile("csrr %0, mstatus" : "=r"(status));
    return status & MSTATUS_MIE;
}

// Every interrupt held off; returns MIE as it was (8 on, 0 off), which interrupts_back takes
static inline unsigned int interrupts_off(void)
{
    unsigned int status;
    __asm__ volatile("csrrci %0, mstatus, 8" : "=r"(status) : : "memory");
    return status & MSTATUS_MIE;
}

static inline void interrupts_back(unsigned int was)
{
    if (was != 0)
    {
        __asm__ volatile("csrsi mstatus, 8" : : : "memory");
    }
}

// True when the code running may wait for FreeRTOS (a lock, a delay, a notification): a task with interrupts on, not an
// interrupt's handler, the scheduler running (espidf_net.c's chipsharp_net_port_can_wait asks the same)
static int can_wait(void)
{
    return !xPortInIsrContext() && interrupts_enabled() != 0 && xTaskGetSchedulerState() == taskSCHEDULER_RUNNING;
}

static void chipsharp_task_main(void *argument)
{
    (void)argument;
    uintptr_t sp;
    __asm__ volatile("mv %0, sp" : "=r"(sp));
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

// chipsharp_stack_overflow: a function that checks the stack found it below __chipsharp_stack_limit and called here,
// never to come back (LlvmStackChecks declares it noreturn). The stack pointer back where the task started
// (chipsharp_task_sp: what is above it stays as it is), the interrupts as they were (on, or off by Interrupts.Off, or an
// event's handler's), then ChipSharp_Runtime_StackOverflow (espressif_failures.c: "Stack overflow.", then
// chipsharp_halt_failure). The new stack pointer is inside the task's stack, so ESP-IDF's hardware stack guard, which
// watches the task's bounds (CONFIG_ESP_SYSTEM_HW_STACK_GUARD), stays quiet.
__asm__(
    "    .section .text.chipsharp_stack_overflow, \"ax\", @progbits\n"
    "    .global chipsharp_stack_overflow\n"
    "    .type chipsharp_stack_overflow, @function\n"
    "    .p2align 2\n"
    "chipsharp_stack_overflow:\n"
    "    lui t0, %hi(chipsharp_task_sp)\n"
    "    lw sp, %lo(chipsharp_task_sp)(t0)\n"
    "    li ra, 0\n"
    "    call ChipSharp_Runtime_StackOverflow\n"
    "1:  j 1b\n"
    "    .size chipsharp_stack_overflow, . - chipsharp_stack_overflow\n");

#if CONFIG_ESP_SYSTEM_HW_STACK_GUARD
// ESP-IDF's hardware stack guard (esp_system's debug_assist.c; declared in its private esp_private/hw_stack_guard.h, which
// is not on the include path of other components): the assist-debug block's stack pointer monitor, which ESP-IDF's
// interrupt entry points at the interrupt stack (freertos/FreeRTOS-Kernel/portable/riscv/portasm.S, rtos_int_enter:
// esp_hw_stack_guard_set_bounds(xIsrStackBottom, xIsrStackTop)) and a context switch at the next task's stack. "The
// functions below are designed to be used in interrupt/panic handler" (the header): run_event calls them in one.
void esp_hw_stack_guard_monitor_start(void);
void esp_hw_stack_guard_monitor_stop(void);
void esp_hw_stack_guard_set_bounds(uint32_t sp_min, uint32_t sp_max);
void esp_hw_stack_guard_get_bounds(uint32_t core_id, uint32_t *sp_min, uint32_t *sp_max);
#define GUARD_START "    call esp_hw_stack_guard_monitor_start\n"
#define GUARD_STOP "    call esp_hw_stack_guard_monitor_stop\n"
#else
#define GUARD_START ""
#define GUARD_STOP ""
#endif

// chipsharp_call_on_stack(function, sp): runs function (void, no arguments) with the stack pointer at sp, then comes back
// on its own stack: its return address and stack pointer kept in its frame and in s0 and s1 (callee-saved, so function
// keeps them). With the hardware stack guard on, its monitor runs while the stack pointer is the new one (run_event has
// set the bounds to that stack, with the monitor stopped) and stops again before the stack pointer comes back.
__asm__(
    "    .section .text.chipsharp_call_on_stack, \"ax\", @progbits\n"
    "    .global chipsharp_call_on_stack\n"
    "    .type chipsharp_call_on_stack, @function\n"
    "    .p2align 2\n"
    "chipsharp_call_on_stack:\n"
    "    addi sp, sp, -16\n"
    "    sw ra, 12(sp)\n"
    "    sw s0, 8(sp)\n"
    "    sw s1, 4(sp)\n"
    "    mv s0, sp\n"
    "    mv s1, a0\n"
    "    mv sp, a1\n"
    GUARD_START
    "    jalr s1\n"
    GUARD_STOP
    "    mv sp, s0\n"
    "    lw s1, 4(sp)\n"
    "    lw s0, 8(sp)\n"
    "    lw ra, 12(sp)\n"
    "    addi sp, sp, 16\n"
    "    ret\n"
    "    .size chipsharp_call_on_stack, . - chipsharp_call_on_stack\n");

void chipsharp_call_on_stack(void (*function)(void), uintptr_t sp);

// The bytes left between the program's task's stack pointer and an event's handler's frames
#define EVENT_GAP 64

// Runs an event's entry (the program's chipsharp_isr_irq<n>) from its interrupt's handler on the program's task's stack,
// below what the task uses (pxTopOfStack, the first word of its control block: FreeRTOS's tasks.c, "THIS MUST BE THE FIRST
// MEMBER OF THE TCB STRUCT", which ESP-IDF's interrupt entry sets to the interrupted task's stack pointer, rtos_int_enter's
// "pxCurrentTCBs[0] = sp", and a context switch to a waiting task's), as a freestanding chip runs it on its one stack: so
// the stack checks of the functions it calls compare its stack pointer with the program's limit, and not ESP-IDF's
// interrupt stack. The hardware stack guard's bounds are the task's stack meanwhile, then the interrupt stack's again.
// Events do not nest (all at level 1, and ESP-IDF's interrupts of one level do not interrupt each other).
static void run_event(void (*entry)(void))
{
    uintptr_t used = (uintptr_t)*(StackType_t *volatile *)&chipsharp_task_tcb;
    uintptr_t sp = (used - EVENT_GAP) & ~(uintptr_t)15;
#if CONFIG_ESP_SYSTEM_HW_STACK_GUARD
    uint32_t low;
    uint32_t high;
    esp_hw_stack_guard_get_bounds(0, &low, &high);
    esp_hw_stack_guard_monitor_stop();
    esp_hw_stack_guard_set_bounds((uint32_t)(uintptr_t)chipsharp_task_stack,
        (uint32_t)(uintptr_t)(chipsharp_task_stack + CHIPSHARP_STACK_BYTES));
    chipsharp_call_on_stack(entry, sp);
    esp_hw_stack_guard_set_bounds(low, high);
    esp_hw_stack_guard_monitor_start();
#else
    chipsharp_call_on_stack(entry, sp);
#endif
}

// The uart event's interrupts (espidf_uart.c: declared in espidf_peripherals.h) run the program's entry the same way
void chipsharp_espidf_run_event(void (*entry)(void))
{
    run_event(entry);
}

// RV32's try blocks keep ra, sp and s0-s11 themselves (chipsharp_catch.c): nothing to spill
__attribute__((noinline)) void chipsharp_spill_registers(void)
{
}

// ---- The heap -----------------------------------------------------------------------------------------------------

#if CHIPSHARP_HEAP_BYTES > 0
static char chipsharp_heap_block[CHIPSHARP_HEAP_BYTES] __attribute__((aligned(16)));
#endif

void chipsharp_heap_memory(char **start, char **end)
{
#if CHIPSHARP_HEAP_BYTES > 0
    *start = chipsharp_heap_block;
    *end = chipsharp_heap_block + CHIPSHARP_HEAP_BYTES;
#else
    *start = 0;
    *end = 0;
#endif
}

// The heap may be in the middle of an allocation or a collection when an interrupt comes, so only the program's task
// uses it, and never from an event's handler
void chipsharp_heap_check_thread(void)
{
    if (xPortInIsrContext() || xTaskGetCurrentTaskHandle() != chipsharp_task)
    {
        ChipSharp_Runtime_HeapInInterrupt();
    }
}

// The callee-saved registers (s0-s11), where a caller's references may live, stored on the stack, then the scan from
// there to the stack's top: the program's task's stack is the only one that holds the program's references (an event's
// handler runs on it too), as riscv32_heap.c's on the freestanding chips
__attribute__((noinline)) void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to))
{
    uintptr_t registers[12];
    __asm__ volatile(
        "sw s0, 0(%0)\n\t"
        "sw s1, 4(%0)\n\t"
        "sw s2, 8(%0)\n\t"
        "sw s3, 12(%0)\n\t"
        "sw s4, 16(%0)\n\t"
        "sw s5, 20(%0)\n\t"
        "sw s6, 24(%0)\n\t"
        "sw s7, 28(%0)\n\t"
        "sw s8, 32(%0)\n\t"
        "sw s9, 36(%0)\n\t"
        "sw s10, 40(%0)\n\t"
        "sw s11, 44(%0)"
        :
        : "r"(registers)
        : "memory");
    scan(registers, (uintptr_t *)(chipsharp_task_stack + CHIPSHARP_STACK_BYTES));
}

// Around the compare and store of an event's add and remove (Interlocked.CompareExchange: DelegateFunctions), as
// riscv32_heap.c's: every interrupt held off (mstatus.MIE), then back as it was
unsigned int chipsharp_heap_lock(void)
{
    return interrupts_off();
}

void chipsharp_heap_unlock(unsigned int enabled)
{
    interrupts_back(enabled);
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
// given one, and the uptime then (espressif_runtime.c's, the same). Read and written with interrupts off, so that a
// handler that starts the clock never leaves half of it for the program to read.
static long long clock_ticks = 630822816000000000LL;
static uint64_t clock_microseconds;

chipsharp_i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    unsigned int was = interrupts_off();
    long long ticks = clock_ticks;
    uint64_t since = uptime_microseconds() - clock_microseconds;
    interrupts_back(was);
    return ticks + (long long)since * 10;
}

// DateTime.Now: the chip has no time zones, so the same
chipsharp_i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

void ChipSharp_Runtime_ClockStart(chipsharp_i64 ticks)
{
    unsigned int was = interrupts_off();
    clock_ticks = ticks;
    clock_microseconds = uptime_microseconds();
    interrupts_back(was);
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

// Interrupts.Off: every interrupt of the core held off (mstatus.MIE), the program's events and ESP-IDF's (FreeRTOS's tick,
// Wi-Fi's) alike: the core is the program's and Wi-Fi's; returns MIE as it was, which Restore writes back
chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return (chipsharp_i32)interrupts_off();
}

void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state)
{
    interrupts_back((unsigned int)state & MSTATUS_MIE);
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

// The USB Serial/JTAG port, written straight, polled (where stdout may not be: an interrupt's handler, interrupts off):
// the freestanding runtimes' writes (src/ChipSharp.Runtime.Espressif/espressif_usb_console.c, through ESP-IDF's LL here).
// A PC is there while its start-of-frame packets come (SOF_INT_RAW, at most USB_HOST_GONE microseconds apart); without
// one the bytes are dropped at once, so that a board on a charger, or QEMU's stub of the port, never waits.
#define USB_HOST_GONE 3000u   // microseconds without a SOF: no PC
#define USB_PACKET_BYTES 64u  // EP1's FIFOs

static unsigned int usb_sof_seen;     // a SOF has come since start-up
static unsigned long long usb_sof_at; // when the last one was seen, in esp_timer's microseconds

// also ConsolePort's (espidf_riscv_console_port.c), so that the two keep one SOF's time
int chipsharp_espidf_usb_host_there(void);

int chipsharp_espidf_usb_host_there(void)
{
    unsigned long long now = (unsigned long long)now_microseconds();
    if ((usb_serial_jtag_ll_get_intraw_mask() & USB_SERIAL_JTAG_INTR_SOF) != 0)
    {
        usb_serial_jtag_ll_clr_intsts_mask(USB_SERIAL_JTAG_INTR_SOF);
        usb_sof_seen = 1;
        usb_sof_at = now;
        return 1;
    }

    return usb_sof_seen && now - usb_sof_at < (unsigned long long)USB_HOST_GONE;
}

static void usb_send(const char *bytes, unsigned int count)
{
    unsigned int pending = 0;
    for (unsigned int i = 0; i < count; i++)
    {
        while (!usb_serial_jtag_ll_txfifo_writable())
        {
            if (!chipsharp_espidf_usb_host_there())
            {
                return;
            }
        }

        usb_serial_jtag_ll_write_txfifo((const uint8_t *)&bytes[i], 1);
        if (++pending == USB_PACKET_BYTES)
        {
            pending = 0; // the controller sends a full FIFO itself
        }
    }

    // what the FIFO holds goes out as a packet (WR_DONE), the empty-FIFO flag cleared first
    usb_serial_jtag_ll_clr_intsts_mask(USB_SERIAL_JTAG_INTR_SERIAL_IN_EMPTY);
    usb_serial_jtag_ll_txfifo_flush();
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
        usb_send(bytes, count);
    }
}

// Weak: a program that owns the console's port (ChipSharp.Hardware.ConsolePort) has its own, which writes nothing
// (espidf_program.c, compiled with the program), as the freestanding builds' writes nothing there
__attribute__((weak)) void chipsharp_failure_write(const char *text, chipsharp_count count)
{
    chipsharp_console_write(text, count);
}

// UART0's receive interrupts: more than RECEIVE_THRESHOLD bytes in the RX FIFO, or the line quiet for
// RECEIVE_TIMEOUT_BITS bits' time with bytes in it (a single key typed), as espidf_xtensa.c sets them; and the USB port's
// "a packet came" (SERIAL_OUT_RECV_PKT). ESP-IDF's console reads no input itself, and neither port's driver is installed
// (the USB port's second output only writes, polled: esp_driver_usb_serial_jtag's usb_serial_jtag_vfs.c without its
// driver), so nothing else takes their interrupts.
#define RECEIVE_THRESHOLD 1
#define RECEIVE_TIMEOUT_BITS 10
#define RECEIVE_INTERRUPTS (UART_INTR_RXFIFO_FULL | UART_INTR_RXFIFO_TOUT)
#define USB_RECEIVE_INTERRUPTS USB_SERIAL_JTAG_INTR_SERIAL_OUT_RECV_PKT

static intr_handle_t uart_interrupt;
static intr_handle_t usb_interrupt;

// Set by Uart.Open(0, ...) (espidf_uart.c), which takes UART0 for the program as on the S3: the next byte of the program's
// port 0 buffer, or -1. That port's interrupt then fills the buffer and wakes the program's task
// (chipsharp_espidf_console_received), and Console.Read reads the buffer.
static chipsharp_i32 (*uart0_take)(void);

// A byte came on one of the ports: its receive interrupts off again (the bytes stay in the FIFO, and a level interrupt
// would come again and again until Read takes them), and the program's task, waiting in Console.Read, wakes
static void uart_received(void *argument)
{
    (void)argument;
    uart_ll_disable_intr_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
    uart_ll_clr_intsts_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
    BaseType_t woken = pdFALSE;
    vTaskNotifyGiveFromISR(chipsharp_task, &woken);
    portYIELD_FROM_ISR(woken);
}

static void usb_received(void *argument)
{
    (void)argument;
    usb_serial_jtag_ll_disable_intr_mask(USB_RECEIVE_INTERRUPTS);
    usb_serial_jtag_ll_clr_intsts_mask(USB_RECEIVE_INTERRUPTS);
    BaseType_t woken = pdFALSE;
    vTaskNotifyGiveFromISR(chipsharp_task, &woken);
    portYIELD_FROM_ISR(woken);
}

// The next byte the console has: the USB port's OUT FIFO first, then UART0's RX FIFO (or, once the program has UART0, its
// port 0 buffer); -1 for none
static int console_receive(void)
{
    uint8_t byte;
    if (usb_serial_jtag_ll_rxfifo_data_available())
    {
        usb_serial_jtag_ll_read_rxfifo(&byte, 1);
        return byte;
    }

    if (uart0_take != NULL)
    {
        return uart0_take();
    }

    unsigned int was = interrupts_off();
    int received = -1;
    if (uart_ll_get_rxfifo_len(CONSOLE_UART) != 0)
    {
        uart_ll_read_rxfifo(CONSOLE_UART, &byte, 1);
        received = byte;
    }

    interrupts_back(was);
    return received;
}

// The next byte wakes the program's task: both ports' receive interrupts, allocated the first time. The caller looks at
// the FIFOs again after this: a byte that came before the clear is there, one after it raises the interrupt.
static void console_listen(void)
{
    if (uart_interrupt == NULL && uart0_take == NULL)
    {
        uart_ll_set_rxfifo_full_thr(CONSOLE_UART, RECEIVE_THRESHOLD);
        uart_ll_set_rx_tout(CONSOLE_UART, RECEIVE_TIMEOUT_BITS);
        uart_ll_disable_intr_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
        if (esp_intr_alloc(ETS_UART0_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1, uart_received, NULL, &uart_interrupt) != ESP_OK)
        {
            uart_interrupt = NULL;
        }
    }

    if (usb_interrupt == NULL)
    {
        usb_serial_jtag_ll_disable_intr_mask(USB_RECEIVE_INTERRUPTS);
        if (esp_intr_alloc(ETS_USB_SERIAL_JTAG_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1, usb_received, NULL, &usb_interrupt) != ESP_OK)
        {
            usb_interrupt = NULL;
        }
    }

    unsigned int was = interrupts_off();
    if (uart_interrupt != NULL)
    {
        uart_ll_clr_intsts_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
        uart_ll_ena_intr_mask(CONSOLE_UART, RECEIVE_INTERRUPTS);
    }

    if (usb_interrupt != NULL)
    {
        usb_serial_jtag_ll_clr_intsts_mask(USB_RECEIVE_INTERRUPTS);
        usb_serial_jtag_ll_ena_intr_mask(USB_RECEIVE_INTERRUPTS);
    }

    interrupts_back(was);
}

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none
static int console_next = -1;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none
static unsigned int console_low_surrogate;

// The next byte of the console's input, the task asleep until one comes (with interrupts off, or before the scheduler
// runs, the FIFOs polled)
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
        int received = console_receive();
        if (received >= 0)
        {
            return (unsigned int)received;
        }

        if (!can_wait())
        {
            continue;
        }

        console_listen();
        received = console_receive();
        if (received >= 0)
        {
            return (unsigned int)received;
        }

        if (uart_interrupt != NULL || usb_interrupt != NULL || uart0_take != NULL)
        {
            ulTaskNotifyTake(pdTRUE, portMAX_DELAY);
        }
    }
}

// Uart.Open(0, ...) takes UART0 (espidf_uart.c, before it allocates the port's interrupt): the console's own receive
// interrupt, if Console.Read had allocated it, off and freed (a source has one interrupt: the interrupt matrix's map
// register), and from now on Console.Read reads take's bytes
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

// From the program's UART0 interrupt (espidf_uart.c): bytes came, and the program's task, waiting in Console.Read, wakes
void chipsharp_espidf_console_received(void)
{
    BaseType_t woken = pdFALSE;
    vTaskNotifyGiveFromISR(chipsharp_task, &woken);
    portYIELD_FROM_ISR(woken);
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8 (espidf_xtensa.c's, the same): a char of one to
// three bytes, or the two halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a
// well-formed one. No line ending is translated. It never ends: a serial line has no end of input.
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

// Console.KeyAvailable: 1 when Console.Read has input waiting, else 0; never waits. Input waits as the second half of a
// char Console.Read began or a byte it read too far, as a byte in the USB port's OUT FIFO, or as one in UART0's RX FIFO
// (counted whether the ports' receive interrupts are on or not). A number read at once: a handler may read it too.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (console_low_surrogate != 0 || console_next >= 0)
    {
        return 1;
    }

    if (usb_serial_jtag_ll_rxfifo_data_available())
    {
        return 1;
    }

    if (uart0_take != NULL)
    {
        console_next = uart0_take();
        return console_next >= 0;
    }

    unsigned int was = interrupts_off();
    chipsharp_i32 waiting = uart_ll_get_rxfifo_len(CONSOLE_UART) != 0;
    interrupts_back(was);
    return waiting;
}

// ---- Pins ---------------------------------------------------------------------------------------------------------

// The pins the chip has (soc_caps.h SOC_GPIO_VALID_GPIO_MASK, through hal/gpio_types.h GPIO_IS_VALID_GPIO: the C3's GPIO
// 0-21, the C6's 0-30, the C5's 0-28); other numbers are ignored, as on every chip. Every one has an output driver
// (SOC_GPIO_VALID_OUTPUT_GPIO_MASK is the same mask on the three).
static int is_pin(chipsharp_i32 pin)
{
    return GPIO_IS_VALID_GPIO(pin);
}

static int is_output_pin(chipsharp_i32 pin)
{
    return GPIO_IS_VALID_OUTPUT_GPIO(pin);
}

// A pad's pull-up (up) or pull-down (!up) on or off, in IO_MUX (FUN_WPU, FUN_WPD: gpio_ll)
static void set_pull(int pin, int up, int on)
{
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
// GPIO_OUT (SIG_GPIO_OUT_IDX, its enable GPIO_ENABLE's bit), as espressif_runtime.c's select_gpio and espidf_xtensa.c's
// (the C6's and C5's func_out_sel_cfg fields are named apart from the S3's, so through gpio_ll's own functions). The C3's
// gpio_ll_func_sel turns the USB Serial/JTAG port's pads off for GPIO 18 and 19, its D- and D+, as the freestanding C3's
// pins do: the boards keep those pins out of a program's (the board files' "pins").
static void select_gpio(int pin)
{
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, PIN_FUNC_GPIO);
    gpio_ll_input_enable(&GPIO, (uint32_t)pin);
    gpio_ll_set_output_signal_matrix_source(&GPIO, (uint32_t)pin, SIG_GPIO_OUT_IDX, false);
    gpio_ll_set_output_enable_ctrl(&GPIO, (uint8_t)pin, false, false);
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
// written, with interrupts off (a handler may toggle it too)
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (!is_pin(pin))
    {
        return;
    }

    unsigned int was = interrupts_off();
    uint32_t out = GPIO.out.val >> pin;
    gpio_ll_set_level(&GPIO, (uint32_t)pin, (out & 1u) == 0);
    interrupts_back(was);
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

// ---- The timer event: SYSTIMER's alarm 1 ---------------------------------------------------------------------------
//
// SYSTIMER's alarm 1 (SYSTIMER_ALARM_OS_TICK_CORE1, a second core's tick: none on these chips), on SYSTIMER's counter 0,
// esp_timer's own (SYSTIMER_COUNTER_ESPTIMER), which counts from boot and never stops: esp_timer_get_time is that count in
// microseconds. The times are kept in esp_timer's microseconds; the alarm only rings, armed for at most
// ARM_MOST_MICROSECONDS ahead in counter 0's ticks (ticks_per_microsecond: measured at the start, 16 on these chips'
// 16 MHz SYSTIMER clock) and checked against esp_timer when it rings, as espidf_xtensa.c's CCOMPARE0. SYSTIMER's registers
// that hold every alarm's bits (CONF's enables, INT_ENA) are changed with interrupts off here, and in ESP-IDF inside its
// critical sections, which hold this level-1 interrupt off: on one core neither half-done change sees the other's.

#define MAX_MILLISECONDS 2147483 // the longest time, as on the other chips (chipsharp_hardware.h)
#define TIMER_ALARM SYSTIMER_ALARM_OS_TICK_CORE1
#define TIMER_COUNTER SYSTIMER_COUNTER_ESPTIMER
#define ARM_MOST_MICROSECONDS 10000000
#define ARM_LEAST_TICKS 16u

static intr_handle_t timer_interrupt;
static uint32_t ticks_per_microsecond = 16; // measured at the start (chipsharp_chip_init)
static int64_t timer_next;                  // esp_timer's count the event comes at
static int64_t timer_period;                // microseconds from one time to the next; 0 for once (After)
static volatile int timer_running;

extern void CHIPSHARP_TIMER_EVENT(void) __attribute__((weak));

// Counter 0's count: a snapshot taken, then read once it is valid (systimer_hal_get_counter_value's way)
static uint64_t counter_ticks(void)
{
    systimer_ll_counter_snapshot(&SYSTIMER, TIMER_COUNTER);
    while (!systimer_ll_is_counter_value_valid(&SYSTIMER, TIMER_COUNTER))
    {
    }

    uint32_t low = systimer_ll_get_counter_value_low(&SYSTIMER, TIMER_COUNTER);
    uint32_t high = systimer_ll_get_counter_value_high(&SYSTIMER, TIMER_COUNTER);
    return ((uint64_t)high << 32) | low;
}

// The alarm at counter 0's count target, once (its target applied, then on)
static void set_alarm(uint64_t target)
{
    systimer_ll_enable_alarm(&SYSTIMER, TIMER_ALARM, false);
    systimer_ll_set_alarm_target(&SYSTIMER, TIMER_ALARM, target);
    systimer_ll_apply_alarm_value(&SYSTIMER, TIMER_ALARM);
    systimer_ll_enable_alarm(&SYSTIMER, TIMER_ALARM, true);
}

// The alarm for timer_next: at once (ARM_LEAST_TICKS from now) when it has come; interrupts are off, or this is the
// timer's handler. A target the counter passed before the alarm took it would never ring (the alarm compares for
// equality from its target on only while it is on): it is set again further ahead until the counter is still before it,
// or its interrupt has come (systimer_hal_set_alarm_target's way)
static void arm_timer(void)
{
    int64_t left = timer_next - now_microseconds();
    uint64_t ticks = ARM_LEAST_TICKS;
    if (left > ARM_MOST_MICROSECONDS)
    {
        ticks = (uint64_t)ARM_MOST_MICROSECONDS * ticks_per_microsecond;
    }
    else if (left > 0)
    {
        ticks = (uint64_t)left * ticks_per_microsecond;
    }

    if (ticks < ARM_LEAST_TICKS)
    {
        ticks = ARM_LEAST_TICKS;
    }

    for (;;)
    {
        uint64_t target = counter_ticks() + ticks;
        set_alarm(target);
        if (counter_ticks() < target || systimer_ll_is_alarm_int_fired(&SYSTIMER, TIMER_ALARM))
        {
            return;
        }

        ticks *= 2;
    }
}

// The alarm rang: the program's handler when the time has come (its entry calls chipsharp_clear_timer_event first),
// else the alarm armed again
static void timer_rang(void *argument)
{
    (void)argument;
    systimer_ll_clear_alarm_int(&SYSTIMER, TIMER_ALARM);
    if (!timer_running)
    {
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

    systimer_ll_enable_alarm(&SYSTIMER, TIMER_ALARM, false);
    systimer_ll_clear_alarm_int(&SYSTIMER, TIMER_ALARM);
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

    unsigned int was = interrupts_off();
    timer_period = period;
    timer_next = now_microseconds() + microseconds;
    timer_running = 1;
    arm_timer();
    esp_intr_enable(timer_interrupt);
    interrupts_back(was);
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
        unsigned int was = interrupts_off();
        stop_timer();
        interrupts_back(was);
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

// ---- The pin event: the GPIO interrupt -----------------------------------------------------------------------------

static intr_handle_t pin_interrupt;

extern void CHIPSHARP_PIN_EVENT(void) __attribute__((weak));

// The pins whose interrupt is on and has come (GPIO_STATUS: hal/gpio_ll.h gpio_ll_get_intr_status; GPIO 32 and up are
// none of these chips', whose _high reads 0)
static uint32_t pin_status(void)
{
    uint32_t status;
    gpio_ll_get_intr_status(&GPIO, CHIPSHARP_TASK_CORE, &status);
    return status;
}

// A watched pin changed: the program's handler (its entry calls chipsharp_clear_pin_event first)
static void pin_changed(void *argument)
{
    (void)argument;
    if (pin_status() != 0)
    {
        run_event(CHIPSHARP_PIN_EVENT);
    }
}

// The interrupt entry calls this before the handler: the status bits of the edges that made the interrupt come cleared;
// an edge after this runs the handler again
void chipsharp_clear_pin_event(void)
{
    gpio_ll_clear_intr_status(&GPIO, pin_status());
}

// From now on the pin's changes (type: 1 rising, 2 falling, 3 both, 0 none: gpio_int_type_t's GPIO_INTR_POSEDGE,
// _NEGEDGE, _ANYEDGE) run the handler; changes from before are forgotten. GPIO_PINn's INT_TYPE and INT_ENA, with
// interrupts off.
static void watch(chipsharp_i32 pin, uint32_t type)
{
    if (!is_pin(pin) || pin_interrupt == NULL)
    {
        return;
    }

    unsigned int was = interrupts_off();
    if (type != 0)
    {
        gpio_ll_input_enable(&GPIO, (uint32_t)pin);
        gpio_ll_set_intr_type(&GPIO, (uint32_t)pin, (gpio_int_type_t)type);
        gpio_ll_intr_enable_on_core(&GPIO, CHIPSHARP_TASK_CORE, (uint32_t)pin);
    }
    else
    {
        gpio_ll_intr_disable(&GPIO, (uint32_t)pin);
        gpio_ll_set_intr_type(&GPIO, (uint32_t)pin, GPIO_INTR_DISABLE);
    }

    gpio_ll_clear_intr_status(&GPIO, 1u << pin);
    if (type != 0)
    {
        esp_intr_enable(pin_interrupt);
    }

    interrupts_back(was);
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

// The uart event (its clear function, chipsharp_clear_uart_event, the target's "interrupts" table names) is espidf_uart.c's,
// with the serial port

// What turns off the interrupts of the events a peripheral's file allocates (espidf_uart.c's uart event: declared in
// espidf_peripherals.h), set by it; null while there are none
void (*chipsharp_espidf_events_off)(void);

// What turns the program's PWM outputs off when it fails (PWM low: espidf_pwm.c's, declared in espidf_analog.h), set by the
// first Pwm.Output; null while there are none (the Xtensa glue's, the same)
void (*chipsharp_espidf_outputs_off)(void);

// ---- Start-up -----------------------------------------------------------------------------------------------------

// Counter 0's ticks a microsecond, measured against esp_timer over MEASURE_MICROSECONDS (on the chip SYSTIMER's 16 MHz; in
// an emulator, whatever its counter counts at)
#define MEASURE_MICROSECONDS 1000

static void measure_ticks(void)
{
    int64_t start = now_microseconds();
    uint64_t first = counter_ticks();
    while (now_microseconds() < start + MEASURE_MICROSECONDS)
    {
    }

    uint64_t ticks = (counter_ticks() - first + MEASURE_MICROSECONDS / 2) / MEASURE_MICROSECONDS;
    ticks_per_microsecond = ticks > 0 ? (uint32_t)ticks : 1;
}

// Before the program, in its task: the clock from now, and the events' interrupts allocated, each off until the program
// starts its event, for a program that has a handler of it. SYSTIMER's alarm 1 on counter 0, off, its interrupt on in
// SYSTIMER (esp_intr_enable gates it at the core). SYSTIMER's interrupts are level ones (systimer_ll.h
// SYSTIMER_LL_INT_LEVEL 1), GPIO's too (soc/interrupts.h: "interrupt of GPIO, level").
void chipsharp_chip_init(void)
{
    start_microseconds = now_microseconds();
    if (CHIPSHARP_TIMER_EVENT != NULL)
    {
        measure_ticks();
        unsigned int was = interrupts_off();
        systimer_ll_enable_alarm(&SYSTIMER, TIMER_ALARM, false);
        systimer_ll_connect_alarm_counter(&SYSTIMER, TIMER_ALARM, TIMER_COUNTER);
        systimer_ll_enable_alarm_oneshot(&SYSTIMER, TIMER_ALARM);
        systimer_ll_clear_alarm_int(&SYSTIMER, TIMER_ALARM);
        systimer_ll_enable_alarm_int(&SYSTIMER, TIMER_ALARM, true);
        interrupts_back(was);
        if (esp_intr_alloc(ETS_SYSTIMER_TARGET1_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1 | ESP_INTR_FLAG_INTRDISABLED, timer_rang,
                NULL, &timer_interrupt) != ESP_OK)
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
// from an event's handler, or with interrupts off, where it cannot be suspended, every interrupt held off and the core
// kept here (ESP-IDF's panic handler is not called: no Guru Meditation, no reboot, as the freestanding build's failure
// stop). A program's PWM outputs go off first, with interrupts off, as the freestanding build's stop turns them off before
// its console's last bytes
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
    unsigned int was = interrupts_off();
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
        interrupts_back(was);
        for (;;)
        {
            vTaskSuspend(NULL);
        }
    }

    for (;;)
    {
    }
}

// ---- ChipSharp.Hardware's Memory.SystemFree -------------------------------------------------------------------------
//
// ESP-IDF's own heap's free internal RAM that takes byte-addressed data (heap_caps_get_free_size(MALLOC_CAP_INTERNAL |
// MALLOC_CAP_8BIT)), as espidf_xtensa.c's: what Wi-Fi, lwIP and FreeRTOS have left beside the program's static heap block
// and its task's stack. A number read at once: an interrupt handler may read it too.
long long ChipSharp_Runtime_SystemFreeMemory(void)
{
    return (long long)heap_caps_get_free_size(MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT);
}
