// ChipSharp runtime for the STM32F411CE: what this chip needs on top of the ARMv7-M base, the part every program has:
// its clock at 96 MHz, SysTick counting it, the alarm on TIM5, and what runs before the program stops. The delays, the
// clock (DateTime.Now, Stopwatch) and the timer event are the base's (armv7m_time.c), on SysTick's microseconds and this
// alarm.
//
// Freestanding: no C library, and no header but ChipSharp's hardware contract, the base's armv7m.h, and the chip's
// registers, interrupts and pins as ChipSharp.Chips writes them from ST's SVD and chips/stm32f411ce.json;
// stm32f411_chip.h has what the files share. The facts and their sources are in targets/chip/stm32f411ce.json.
//
//   chipsharp_chip_init     start-up (the base's chipsharp_start runs it before the program): the regulator's scale 1
//                           (PWR_CR's VOS 11, written while the PLL is off: RM0383 5.4.1), the HSE (HSEON, HSERDY), the
//                           PLL from it at 96 MHz (RCC_PLLCFGR's PLLM 25, PLLN 192, PLLP 2, PLLQ 4, PLLSRC HSE: RM0383
//                           6.2.3, 6.3.2; PLLON, PLLRDY), VOSRDY (RM0383 5.4.2), the flash's three wait states with its
//                           prefetch and caches (RM0383 3.4.1, Table 5), the buses' dividers (APB1 / 2), SW and SWS PLL
//                           (RM0383 6.3.3): the steps of ST's SetSysClock for the STM32F411, and VOSRDY; the clocks of
//                           the ports A, B, C, H (RCC_AHB1ENR) and SYSCFG (RCC_APB2ENR, the pin event's EXTICR): a
//                           peripheral's registers do nothing while its clock is off; HCLK on while the core sleeps
//                           (DBGMCU_CR's DBG_SLEEP), so that the ST-LINK reaches a sleeping program; SysTick counting the
//                           core's 96 MHz (the base's microseconds); TIM5 counting microseconds for the alarm
//   chipsharp_alarm_set     the base's alarm: TIM5's channel 1 compares its count with the microsecond asked for, at most
//                           50 ms ahead (AHEAD_MAX; TIM5 counts 32 bits, 71.6 minutes a round); a time that has passed
//                           makes TIM5's interrupt pending, so that its handler comes at once
//   chipsharp_isr_irq50     TIM5's interrupt: the compare's flag cleared, then the base's armv7m_alarm (the timer event
//                           when its time has come, a delay woken, the alarm armed again)
//   chipsharp_before_halt   what runs before the program stops (it ended, or failed): what USART1 still sends goes out;
//                           the base then turns every interrupt off (chipsharp_halt)
//
// TIM5 (RM0383 13: a general-purpose timer of 32 bits, on APB1, 96 MHz): PSC 95 (96 MHz / 96, 1 MHz), ARR 0xFFFFFFFF,
// counting up and round; channel 1 an output compare in its frozen mode (CCMR1's OC1M 000: the compare sets CC1IF and
// drives no pin, CCER's CC1E 0: RM0383 13.3.8), its interrupt (DIER's CC1IE) on only while a deadline waits. TIM5's
// pins (PA0-PA3) stay plain pins, and TIM2's PWM.
//
// The flash's prefetch stays on: ES0287 2.2.3 ("Debugging Sleep/Stop mode with WFE/WFI entry": with DBG_SLEEP set, the
// prefetch off, wait states, and a WFI the linker put at a 4-byte aligned address, the core may run instructions it
// should not after waking) needs all three, and the prefetch is the one ChipSharp keeps from happening.

#include "stm32f411_chip.h"

#if defined(STM32F411_USB_CONSOLE)
// the board's console is its USB port ("consolePort": "usb", stm32f411_usb.c): started with the chip, and answering the
// PC after the program's end, so that the PC can still open and close the port
void stm32f411_usb_start(void);
void stm32f411_usb_before_halt(void);
#endif

// The furthest ahead the alarm is armed, in microseconds: 50 ms, as the Blue Pill's TIM4, though TIM5 counts 32 bits, so
// that while a deadline waits the alarm's interrupt reads the clock at least every 50 ms, under SysTick's round of
// 131 ms: the base counts a round when a read finds the count back in a round's start, and a SysTick interrupt that
// reads the count before SysTick has reloaded it (Renode's does) counts none; a longer wait wakes every 50 ms, and the
// base arms the alarm again
#define AHEAD_MAX 50000u

// RCC_PLLCFGR's fields (RM0383 6.3.2; the SVD splits them into bits, PLLM0-PLLM5 and so on: these are their values'
// places), and the bits the register keeps as they were (bits 31:28 and 23, 21:18, 15 reserved: "must be kept at
// reset value", which has bit 29 set)
#define PLLCFGR_FIELDS (0x3fu << RCC_PLLCFGR_PLLM0_POS | 0x1ffu << RCC_PLLCFGR_PLLN0_POS | 3u << RCC_PLLCFGR_PLLP0_POS \
    | RCC_PLLCFGR_PLLSRC_MASK | 0xfu << RCC_PLLCFGR_PLLQ0_POS)

// RCC_CFGR's SW and SWS, two bits each (RM0383 6.3.3; SW0 and SW1, SWS0 and SWS1 in the SVD)
#define CFGR_SW_MASK (RCC_CFGR_SW0_MASK | RCC_CFGR_SW1_MASK)
#define CFGR_SWS_MASK (RCC_CFGR_SWS0_MASK | RCC_CFGR_SWS1_MASK)

// ---- Start-up ----------------------------------------------------------------------------------------------------

void chipsharp_chip_init(void)
{
    // the regulator's scale 1, up to 100 MHz (the reset's scale 2 stops at 84): PWR's clock first, and VOS only while
    // the PLL is off; it takes effect once the PLL runs (RM0383 5.4.1)
    stm32_clock_on(&RCC_APB1ENR, RCC_APB1ENR_PWREN_MASK);
    PWR_CR = (PWR_CR & ~PWR_CR_VOS_MASK) | PWR_CR_VOS(STM32F411_VOS_SCALE1);

    // the HSE (the board's 25 MHz crystal) on, and its start waited for: a board whose crystal does not start stays here
    RCC_CR |= RCC_CR_HSEON_MASK;
    while ((RCC_CR & RCC_CR_HSERDY_MASK) == 0)
    {
    }

    // the PLL from the HSE: / 25 (1 MHz), * 192 (the VCO at 192 MHz), / 2 (96 MHz, SYSCLK), / 4 (48 MHz, USB's)
    RCC_PLLCFGR = (RCC_PLLCFGR & ~PLLCFGR_FIELDS) | STM32F411_PLLM << RCC_PLLCFGR_PLLM0_POS
        | STM32F411_PLLN << RCC_PLLCFGR_PLLN0_POS | STM32F411_PLLP_DIV2 << RCC_PLLCFGR_PLLP0_POS | RCC_PLLCFGR_PLLSRC_MASK
        | STM32F411_PLLQ << RCC_PLLCFGR_PLLQ0_POS;
    RCC_CR |= RCC_CR_PLLON_MASK;
    while ((RCC_CR & RCC_CR_PLLRDY_MASK) == 0)
    {
    }

    // the regulator at scale 1 (RM0383 5.4.2), before the clock goes up
    while ((PWR_CSR & PWR_CSR_VOSRDY_MASK) == 0)
    {
    }

    // three wait states, the prefetch and both caches for 90-100 MHz at 2.7-3.6 V, read back before the clock goes up
    // (RM0383 3.4.1: Table 5, and "Increasing the CPU frequency", steps 1 and 2)
    FLASH_ACR = FLASH_ACR_PRFTEN_MASK | FLASH_ACR_ICEN_MASK | FLASH_ACR_DCEN_MASK
        | FLASH_ACR_LATENCY(STM32F411_FLASH_LATENCY_96MHZ);
    while ((FLASH_ACR & FLASH_ACR_LATENCY_MASK) != STM32F411_FLASH_LATENCY_96MHZ)
    {
    }

    // HCLK = SYSCLK (HPRE 0), APB1 / 2 (48 MHz, its most being 50), APB2 / 1 (96 MHz); then SW = PLL, and SWS waited for
    RCC_CFGR = RCC_CFGR_PPRE1(STM32F411_PPRE_DIV2);
    RCC_CFGR = (RCC_CFGR & ~CFGR_SW_MASK) | (STM32F411_SW_PLL << RCC_CFGR_SW0_POS);
    while ((RCC_CFGR & CFGR_SWS_MASK) != (STM32F411_SW_PLL << RCC_CFGR_SWS0_POS))
    {
    }

    stm32_clock_on(&RCC_AHB1ENR, RCC_AHB1ENR_GPIOAEN_MASK | RCC_AHB1ENR_GPIOBEN_MASK | RCC_AHB1ENR_GPIOCEN_MASK
        | RCC_AHB1ENR_GPIOHEN_MASK);
    stm32_clock_on(&RCC_APB2ENR, RCC_APB2ENR_SYSCFGEN_MASK);

    // HCLK keeps running while the core sleeps (DBGMCU_CR's DBG_SLEEP, RM0383 23.16.1, 23.16.3): the delays sleep (WFI),
    // and with HCLK stopped an ST-LINK could not reach the chip through SWD without the reset pin, which the Black
    // Pill's 4-pin header does not have
    DBG_DBGMCU_CR |= DBG_DBGMCU_CR_DBG_SLEEP_MASK;

    armv7m_systick_start(STM32_HCLK_HZ);

    stm32_clock_on(&RCC_APB1ENR, RCC_APB1ENR_TIM5EN_MASK);
    TIM5_CR1 = 0;
    TIM5_DIER = 0;
    TIM5_CCMR1_Output = 0; // channel 1 an output compare, frozen
    TIM5_CCER = 0;
    TIM5_PSC = STM32_TIMER_HZ / 1000000u - 1u;
    TIM5_ARR = 0xffffffffu;
    TIM5_EGR = TIM5_EGR_UG_MASK; // loads PSC, the count from 0
    TIM5_SR = 0;
    TIM5_CR1 = TIM5_CR1_CEN_MASK;
    armv7m_enable_irq(STM32F411CE_IRQ_TIM5);
#if defined(STM32F411_USB_CONSOLE)
    stm32f411_usb_start(); // the console on the USB port: the PC sees the device from now on
#endif
}

// ---- The alarm ---------------------------------------------------------------------------------------------------

// The runtime's interrupts are masked (the base calls this from its arm). TIM5's count and the base's microseconds both
// count the core's clock, so the compare comes when the microseconds reach at, give or take one: one early, the base
// sees its time has not come and arms the alarm again.
void chipsharp_alarm_set(u64 at)
{
    if (at == ARMV7M_NEVER)
    {
        TIM5_DIER = 0;
        return;
    }

    u64 now = armv7m_microseconds();
    u32 count = TIM5_CNT;
    if (at <= now)
    {
        armv7m_pend_irq(STM32F411CE_IRQ_TIM5);
        return;
    }

    u64 ahead = at - now;
    TIM5_CCR1 = count + (u32)(ahead > AHEAD_MAX ? AHEAD_MAX : ahead);
    TIM5_SR = ~TIM5_SR_CC1IF_MASK & 0xffffu; // rc_w0: a 0 clears the flag, a 1 leaves the others
    TIM5_DIER = TIM5_DIER_CC1IE_MASK;

    // the count may have passed the compare while it was written: then the interrupt now
    if (armv7m_microseconds() >= at)
    {
        armv7m_pend_irq(STM32F411CE_IRQ_TIM5);
    }
}

// TIM5's interrupt (IRQ 50): the compare (or a pending made by the alarm), then the base's alarm.
void chipsharp_isr_irq50(void)
{
    TIM5_SR = ~TIM5_SR_CC1IF_MASK & 0xffffu;
    armv7m_alarm();
}

// ---- The program's end -------------------------------------------------------------------------------------------

// Polling USART1 (interrupts may be masked already): the last byte has gone out once TC is set (1 after reset, too). Its
// registers only once its clock is on (they read nothing before). On the USB port, the console's bytes go out first,
// then the chip answers the PC for ever (stm32f411_usb_before_halt returns only when the port never started).
void chipsharp_before_halt(void)
{
#if defined(STM32F411_USB_CONSOLE)
    stm32f411_usb_before_halt();
#endif
    if (STM32_USART_STARTED())
    {
        while ((USART1_SR & USART1_SR_TC_MASK) == 0)
        {
        }
    }
}
