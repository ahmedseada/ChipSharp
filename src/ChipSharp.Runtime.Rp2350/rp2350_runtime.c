// ChipSharp runtime for the Raspberry Pi RP2350 (its Arm cores, the Cortex-M33s): what this chip needs on top of the
// ARMv7-M base, the part every program has: its clocks at 150 MHz, the time on TIMER0, its alarm, the stack's limit, and
// what runs before the program stops. The delays, the clock (DateTime.Now, Stopwatch) and the timer event are the
// base's (armv7m_time.c), on TIMER0's microseconds and this alarm.
//
// The time is TIMER0's, not SysTick's (the base's armv7m_systick.c, which this runtime leaves out, as the nRF52840's
// does): SysTick is the core's, and "while in a WFE (or WFI) sleep state, the processor shuts off its internal clock
// gates" (datasheet 3.3; 3.7.2: "architectural clock gating ... disabling the clock to parts of the processor core"),
// so a SysTick counting the core's clock may stand still while the delays sleep. TIMER0 counts microseconds from the
// TICKS block, which "should continue to count once per microsecond even as the system clock varies according to
// processor demand" (8.5), in 64 bits: the clock needs no rounds, and the alarm compares the very count the time is.
//
// Freestanding: no C library, no pico-sdk, and no header but ChipSharp's hardware contract, the base's armv7m.h and
// rp2350_chip.h (the registers, by hand). The facts and their sources are in targets/chip/rp2350.json.
//
//   chipsharp_chip_init     start-up (the base's chipsharp_start runs it before the program), pico-sdk 2.2.0's
//                           runtime_init_clocks step for step (rp2040_runtime.c's, with the RP2350's dividers): the clock
//                           detector off (CLK_SYS_RESUS_CTRL), the crystal (XOSC, 12 MHz) started and waited for, clk_sys
//                           and clk_ref moved to their plain sources (clk_ref, the ring oscillator) before the PLL is
//                           touched, PLL_SYS at 12 MHz * 125 = 1500 MHz / 5 / 2 = 150 MHz, clk_ref the crystal, clk_sys
//                           PLL_SYS through its aux mux, clk_peri clk_sys; TIMER0's tick generator (TICKS, new on the
//                           RP2350) at 12 cycles of clk_ref, so TIMER0 counts microseconds; IO_BANK0, PADS_BANK0 and
//                           TIMER0 through a reset, so that it counts from 0 now (the base's microseconds); TIMER0's
//                           alarm 0 for the base's alarm; the stack's limit (MSPLIM); and the interrupts as the program
//                           needs them, whatever the bootrom left: every one off and not pending in the NVIC, then
//                           PRIMASK and BASEPRI clear
//   armv7m_microseconds     the base's time: TIMER0's 64-bit count of microseconds since start-up (in place of
//                           armv7m_systick.c's)
//   chipsharp_alarm_set     the base's alarm: TIMER0's alarm 0, armed with the microsecond asked for, at most 2^30
//                           microseconds ahead; a time that has passed makes TIMER0_IRQ_0 pending, so that its handler
//                           comes at once
//   chipsharp_isr_irq0      TIMER0_IRQ_0: the alarm's flag cleared, then the base's armv7m_alarm (the timer event when
//                           its time has come, a delay woken, the alarm armed again)
//   chipsharp_isr_hardfault the stack's limit: ARMv8-M's MSPLIM (ARMv8-M ARM B3.6) holds the main stack above
//                           __chipsharp_stack_bottom, so a stack that runs past it (in code the code generator's own
//                           checks do not see: the runtime's C, deep calls of a function without a check) faults rather
//                           than writing over the variables or the heap. The fault (UsageFault's STKOF, a HardFault as
//                           UsageFault is not enabled) goes where the code generator's check goes: chipsharp_stack_overflow
//                           (armv6m_failures.c: "Stack overflow." on the console, the failure stop), the limit taken off
//                           first; any other HardFault is the base's unhandled exception (WFI forever)
//   chipsharp_before_halt   what runs before the program stops (it ended, or failed): what UART0 still sends goes out;
//                           the base then turns every interrupt off (chipsharp_halt)
//
// The bootrom has run before chipsharp_reset (datasheet 5.2.7, flash boot): it found the image's IMAGE_DEF in the first
// 4 KB of flash (rp2350_image_def.c), set up XIP in the fastest of its 16 read modes that read the flash, and entered the
// vector table at the start of the image, through its initial stack pointer and reset handler (5.9.5.1). The program runs
// from flash in that mode, its SCK clk_sys over the divisor the bootrom settled on (3 to 24, Table 463: 50 MHz or less at
// 150 MHz), as pico-sdk's programs do unless they embed an XIP setup function of their own (PICO_EMBED_XIP_SETUP; 5.2.7:
// "a flash-resident program can continue executing in this state"). The core is in Secure state, as at reset
// (3.7.4.1.1), and stays there: the runtime uses no TrustZone.

#include "rp2350_chip.h"

#if __has_include("rp2350_usb_console.h")
// the board's console is its USB port ("consolePort": "usb", rp2350_usb.c): started with the chip, and answering the PC
// after the program's end and its faults, so that the PC can always reboot the chip into BOOTSEL
#define RP2350_USB_CONSOLE 1 // the build's marker of the USB console (Rp2350Runtime adds it for such a board alone)
void rp2350_usb_start(void);
void rp2350_usb_before_halt(void);
#define RP2350_FAULT_STOP "rp2350_usb_fault"
#else
#define RP2350_FAULT_STOP "chipsharp_unhandled_exception"
#endif

// The furthest ahead the alarm is armed, in microseconds: under half of TIMER0's 32 bits, so that a time compares by the
// sign of its difference
#define AHEAD_MAX 0x40000000u

// The bottom of the stack, from the linker script: the start of its region (with a heap), or the end of the variables
extern char __chipsharp_stack_bottom[];

// ---- Start-up ----------------------------------------------------------------------------------------------------

static void start_crystal(void)
{
    REG(XOSC_CTRL) = XOSC_FREQ_RANGE_1_15MHZ;
    REG(XOSC_STARTUP) = XOSC_STARTUP_DELAY;
    REG(XOSC_CTRL + ALIAS_SET) = XOSC_ENABLE;
    while ((REG(XOSC_STATUS) & XOSC_STABLE) == 0)
    {
    }
}

// 12 MHz / 1 * 125 = 1500 MHz for the VCO, / 5 / 2 = 150 MHz (pico-sdk's pll_init).
static void start_system_pll(void)
{
    rp2350_reset(RESET_PLL_SYS);
    REG(PLL_SYS_CS) = 1u; // REFDIV
    REG(PLL_SYS_FBDIV_INT) = 125u;
    REG(PLL_SYS_PWR + ALIAS_CLEAR) = PLL_PWR_PD | PLL_PWR_VCOPD;
    while ((REG(PLL_SYS_CS) & PLL_LOCK) == 0)
    {
    }

    REG(PLL_SYS_PRIM) = PLL_POSTDIVS(5u, 2u);
    REG(PLL_SYS_PWR + ALIAS_CLEAR) = PLL_PWR_POSTDIVPD;
}

static void start_clocks(void)
{
    REG(CLOCKS_CLK_SYS_RESUS_CTRL) = 0;
    start_crystal();

    // clk_sys and clk_ref to their plain sources (clk_ref; the ring oscillator) before the PLL is touched
    REG(CLOCKS_CLK_SYS_CTRL + ALIAS_CLEAR) = 1u;
    while (REG(CLOCKS_CLK_SYS_SELECTED) != 1u)
    {
    }

    REG(CLOCKS_CLK_REF_CTRL + ALIAS_CLEAR) = 3u;
    while (REG(CLOCKS_CLK_REF_SELECTED) != 1u)
    {
    }

    start_system_pll();

    // clk_ref: the crystal, 12 MHz
    REG(CLOCKS_CLK_REF_DIV) = CLK_DIV_1;
    REG(CLOCKS_CLK_REF_CTRL) = CLK_REF_SRC_XOSC;
    while ((REG(CLOCKS_CLK_REF_SELECTED) & (1u << CLK_REF_SRC_XOSC)) == 0)
    {
    }

    // clk_sys: PLL_SYS through the aux mux, 150 MHz (the aux mux changes only while clk_ref is selected)
    REG(CLOCKS_CLK_SYS_DIV) = CLK_DIV_1;
    REG(CLOCKS_CLK_SYS_CTRL) = CLK_SYS_AUXSRC_PLL_SYS;
    REG(CLOCKS_CLK_SYS_CTRL) = CLK_SYS_AUXSRC_PLL_SYS | CLK_SYS_SRC_AUX;
    while ((REG(CLOCKS_CLK_SYS_SELECTED) & (1u << CLK_SYS_SRC_AUX)) == 0)
    {
    }

    // clk_peri (the UARTs, SPI): clk_sys, stopped while its source changes
    REG(CLOCKS_CLK_PERI_CTRL) = CLK_PERI_AUXSRC_CLK_SYS;
    REG(CLOCKS_CLK_PERI_DIV) = CLK_DIV_1;
    REG(CLOCKS_CLK_PERI_CTRL) = CLK_PERI_AUXSRC_CLK_SYS | CLK_ENABLE;

    // TIMER0's ticks: one every 12 cycles of clk_ref, a microsecond (pico-sdk's tick_start, once clk_ref runs)
    REG(TICKS_TIMER0_CYCLES) = RP2350_XOSC_HZ / 1000000u;
    REG(TICKS_TIMER0_CTRL) = TICKS_ENABLE;
}

void chipsharp_chip_init(void)
{
    // the NVIC as the program needs it, whatever the bootrom left in it: every interrupt off and not pending
    for (u32 word = 0; word < (CHIPSHARP_ARMV7M_VECTORS + 31u) / 32u; word++)
    {
        ARMV7M_NVIC_ICER[word] = 0xffffffffu;
        ARMV7M_NVIC_ICPR[word] = 0xffffffffu;
    }

    start_clocks();
    rp2350_unreset(RESET_IO_BANK0 | RESET_PADS_BANK0);
    rp2350_reset(RESET_TIMER0); // the bootrom may have used it: from 0, the time since start-up

    REG(TIMER0_INTR) = TIMER_ALARM0_BIT; // write 1 to clear
    REG(TIMER0_INTE + ALIAS_SET) = TIMER_ALARM0_BIT;
    armv7m_enable_irq(RP2350_IRQ_TIMER0_IRQ_0);

    // the main stack's limit (ARMv8-M: bits 2-0 ignored), rounded up to 8 bytes so that it never lets the stack below
    // its bottom
    u32 limit = ((u32)(__UINTPTR_TYPE__)__chipsharp_stack_bottom + 7u) & ~7u;
    __asm__ volatile("msr msplim, %0\n\tisb" : : "r"(limit) : "memory");

    // interrupts on, nothing masked (the bootrom may enter the image with PRIMASK set)
    __asm__ volatile("msr basepri, %0\n\tcpsie i" : : "r"(0u) : "memory");
#if defined(RP2350_USB_CONSOLE)
    rp2350_usb_start(); // the console on the USB port: the PC sees the device from now on
#endif
}

// ---- The alarm ---------------------------------------------------------------------------------------------------

// TIMER0's count of microseconds, all 64 bits: the high word read again after the low one, until the low one did not wrap
// in between (TIMERAWH and TIMERAWL read the count without latching it, so a handler may read it too; rp2040_runtime.c's
// timer_microseconds).
u64 armv7m_microseconds(void)
{
    u32 high = REG(TIMER0_TIMERAWH);
    for (;;)
    {
        u32 low = REG(TIMER0_TIMERAWL);
        u32 again = REG(TIMER0_TIMERAWH);
        if (again == high)
        {
            return ((u64)high << 32) | low;
        }

        high = again;
    }
}

// The runtime's interrupts are masked (the base calls this from its arm). Alarm 0 fires when TIMER0's low 32 bits, the
// low word of the very count the base's time is, equal ALARM0 (datasheet 12.8.3, 12.8.5): one armed for a time that has
// passed would fire only when the count wraps, 71 minutes later, so that one is disarmed and its interrupt made pending
// instead.
void chipsharp_alarm_set(u64 at)
{
    if (at == ARMV7M_NEVER)
    {
        REG(TIMER0_ARMED) = TIMER_ALARM0_BIT; // write 1 to disarm
        return;
    }

    u64 now = armv7m_microseconds();
    if (at <= now)
    {
        armv7m_pend_irq(RP2350_IRQ_TIMER0_IRQ_0);
        return;
    }

    u64 ahead = at - now;
    u32 target = (u32)now + (u32)(ahead > AHEAD_MAX ? AHEAD_MAX : ahead);
    REG(TIMER0_ALARM0) = target; // arms it
    if ((int)(rp2350_timer_low() - target) >= 0 && (REG(TIMER0_ARMED) & TIMER_ALARM0_BIT) != 0)
    {
        REG(TIMER0_ARMED) = TIMER_ALARM0_BIT;
        armv7m_pend_irq(RP2350_IRQ_TIMER0_IRQ_0);
    }
}

// TIMER0_IRQ_0: alarm 0 (or a pending made by the alarm), then the base's alarm.
void chipsharp_isr_irq0(void)
{
    REG(TIMER0_INTR) = TIMER_ALARM0_BIT; // write 1 to clear
    armv7m_alarm();
}

// ---- The stack's limit -------------------------------------------------------------------------------------------

// The HardFault's handler: a stack that ran past MSPLIM (CFSR's UFSR.STKOF, bit 20 of 0xE000ED28: ARMv8-M ARM B3.2.15)
// is a stack overflow, reported as the code generator's check reports one; anything else stops in the base's unhandled
// exception. Naked: the stack is at its limit, so nothing is pushed before the limit is gone.
void chipsharp_unhandled_exception(void);
__attribute__((noreturn)) void chipsharp_stack_overflow(void);

__attribute__((naked)) void chipsharp_isr_hardfault(void)
{
    __asm__ volatile(
        "movw r0, #0xed28\n\t"
        "movt r0, #0xe000\n\t"
        "ldr r0, [r0]\n\t"
        "tst r0, #0x100000\n\t"
        "beq 1f\n\t"
        "movs r0, #0\n\t"
        "msr msplim, r0\n\t"
        "b chipsharp_stack_overflow\n"
        "1:\n\t"
        "b " RP2350_FAULT_STOP);
}

// ---- The program's end -------------------------------------------------------------------------------------------

// Polling UART0 (interrupts may be masked already): the last byte has gone out once it is no longer busy. Its registers
// only once it runs (it reads nothing in reset).
void chipsharp_before_halt(void)
{
#if defined(RP2350_USB_CONSOLE)
    rp2350_usb_before_halt(); // returns only when the USB port never started
#endif
    if (rp2350_uart0_started)
    {
        while ((REG(UART0_UARTDR + 0x18u) & (1u << 3)) != 0) // UARTFR.BUSY
        {
        }
    }
}
