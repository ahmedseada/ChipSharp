// ChipSharp runtime for the STM32F103C8: what this chip needs on top of the ARMv7-M base, the part every program has:
// its clock at 72 MHz, SysTick counting it, the alarm on TIM4, and what runs before the program stops. The delays, the
// clock (DateTime.Now, Stopwatch) and the timer event are the base's (armv7m_time.c), on SysTick's microseconds and this
// alarm.
//
// Freestanding: no C library, and no header but ChipSharp's hardware contract, the base's armv7m.h, and the chip's
// registers, interrupts and pins as ChipSharp.Chips writes them from ST's SVD and chips/stm32f103c8.json;
// stm32f103_chip.h has what the files share. The facts and their sources are in targets/chip/stm32f103c8.json.
//
//   chipsharp_chip_init     start-up (the base's chipsharp_start runs it before the program): the clock from the HSE
//                           through the PLL at 72 MHz (RM0008 7.2, 7.3; ST's SetSysClockTo72: HSEON and HSERDY, the
//                           flash's two wait states and prefetch, the buses' dividers, PLLSRC HSE and PLLMUL 9, PLLON and
//                           PLLRDY, SW and SWS PLL); the clocks of AFIO and the ports A-D (RCC_APB2ENR: a peripheral's
//                           registers do nothing while its clock is off); JTAG off and SWD on (AFIO_MAPR's SWJ_CFG 010:
//                           PA15, PB3 and PB4 the program's, PA13 and PA14 still the ST-LINK's); HCLK on while the core
//                           sleeps (DBGMCU_CR's DBG_SLEEP), so that the ST-LINK reaches a sleeping program; SysTick
//                           counting the core's 72 MHz (the base's microseconds); TIM4 counting microseconds for the alarm
//   chipsharp_alarm_set     the base's alarm: TIM4's channel 1 compares its count with the microsecond asked for, at most
//                           50 ms ahead (TIM4 counts 16 bits, 65.5 ms a round); a time that has passed makes TIM4's
//                           interrupt pending, so that its handler comes at once
//   chipsharp_isr_irq30     TIM4's interrupt: the compare's flag cleared, then the base's armv7m_alarm (the timer event
//                           when its time has come, a delay woken, the alarm armed again)
//   chipsharp_before_halt   what runs before the program stops (it ended, or failed): what USART1 still sends goes out;
//                           the base then turns every interrupt off (chipsharp_halt)
//
// On a board whose console is the USB port (bluepill-usb: the build has stm32f103_usb_console.h), chipsharp_chip_init
// starts the USB port last (stm32f103_usb.c), and chipsharp_before_halt sends what the USB console holds, then answers the
// PC for ever (it never returns, once the port has started).
//
// TIM4 (RM0008 15.4): PSC 71 (72 MHz / 72, 1 MHz), ARR 0xFFFF, counting up and round; channel 1 an output compare in its
// frozen mode (CCMR1's OC1M 000: the compare sets CC1IF and drives no pin, CCER's CC1E 0), its interrupt (DIER's CC1IE)
// on only while a deadline waits. TIM4's pins (PB6-PB9) stay plain pins, and PB6 and PB7 I2C1's.

#include "stm32f103_chip.h"

#if defined(STM32F103_USB_CONSOLE)
// the board's console is its USB port ("consolePort": "usb", stm32f103_usb.c): started with the chip, and answering the
// PC after the program's end, so that the PC can always open the port, and touch it at 1200 baud to restart the program
void stm32f103_usb_start(void);
void stm32f103_usb_before_halt(void);
#endif

// The furthest ahead the alarm is armed, in microseconds: under TIM4's 65536, so that a compare is never a round late
#define AHEAD_MAX 50000u

// ---- Start-up ----------------------------------------------------------------------------------------------------

void chipsharp_chip_init(void)
{
    // the HSE (the board's 8 MHz crystal) on, and its start waited for: a board whose crystal does not start stays here
    RCC_CR |= RCC_CR_HSEON_MASK;
    while ((RCC_CR & RCC_CR_HSERDY_MASK) == 0)
    {
    }

    // two wait states and the prefetch buffer for 48-72 MHz, before the clock goes up (RM0008 3.3.3)
    FLASH_ACR = FLASH_ACR_PRFTBE_MASK | FLASH_ACR_LATENCY(STM32F103_FLASH_LATENCY_72MHZ);

    // HCLK = SYSCLK (HPRE 0), APB1 / 2 (36 MHz, its most), APB2 / 1, the ADC's clock PCLK2 / 6 (12 MHz), the PLL from the
    // HSE undivided (PLLSRC 1, PLLXTPRE 0) times 9, USB's clock the PLL / 1.5 (48 MHz; USBPRE, the SVD's OTGFSPRE, 0)
    RCC_CFGR = RCC_CFGR_PPRE1(STM32F103_PPRE_DIV2) | RCC_CFGR_ADCPRE(STM32F103_ADCPRE_DIV6) | RCC_CFGR_PLLSRC_MASK
        | RCC_CFGR_PLLMUL(STM32F103_PLLMUL_9);
    RCC_CR |= RCC_CR_PLLON_MASK;
    while ((RCC_CR & RCC_CR_PLLRDY_MASK) == 0)
    {
    }

    RCC_CFGR = (RCC_CFGR & ~RCC_CFGR_SW_MASK) | RCC_CFGR_SW(STM32F103_SW_PLL);
    while ((RCC_CFGR & RCC_CFGR_SWS_MASK) != RCC_CFGR_SWS(STM32F103_SW_PLL))
    {
    }

    RCC_APB2ENR |= RCC_APB2ENR_AFIOEN_MASK | RCC_APB2ENR_IOPAEN_MASK | RCC_APB2ENR_IOPBEN_MASK | RCC_APB2ENR_IOPCEN_MASK
        | RCC_APB2ENR_IOPDEN_MASK;

    // SWJ_CFG is write-only (RM0008 9.4.2): the register is written whole, nothing else of it remapped
    AFIO_MAPR = AFIO_MAPR_SWJ_CFG(STM32F103_SWJ_SWD_ONLY);

    // HCLK keeps running while the core sleeps (DBGMCU_CR's DBG_SLEEP, RM0008 31.16.3): the delays sleep (WFI), and with
    // HCLK stopped an ST-LINK could not reach the chip through SWD without the reset pin, which the Blue Pill's 4-pin
    // header does not have
    DBG_CR |= DBG_CR_DBG_SLEEP_MASK;

    armv7m_systick_start(STM32_HCLK_HZ);

    RCC_APB1ENR |= RCC_APB1ENR_TIM4EN_MASK;
    TIM4_CR1 = 0;
    TIM4_DIER = 0;
    TIM4_CCMR1_Output = 0; // channel 1 an output compare, frozen
    TIM4_CCER = 0;
    TIM4_PSC = STM32_TIMER_HZ / 1000000u - 1u;
    TIM4_ARR = 0xffffu;
    TIM4_EGR = TIM4_EGR_UG_MASK; // loads PSC, the count from 0
    TIM4_SR = 0;
    TIM4_CR1 = TIM4_CR1_CEN_MASK;
    armv7m_enable_irq(STM32F103C8_IRQ_TIM4);
#if defined(STM32F103_USB_CONSOLE)
    stm32f103_usb_start(); // the console on the USB port: the PC sees the device anew from now on
#endif
}

// ---- The alarm ---------------------------------------------------------------------------------------------------

// The runtime's interrupts are masked (the base calls this from its arm). TIM4's count and the base's microseconds both
// count the core's clock, so the compare comes when the microseconds reach at, give or take one: one early, the base
// sees its time has not come and arms the alarm again.
void chipsharp_alarm_set(u64 at)
{
    if (at == ARMV7M_NEVER)
    {
        TIM4_DIER = 0;
        return;
    }

    u64 now = armv7m_microseconds();
    u32 count = TIM4_CNT;
    if (at <= now)
    {
        armv7m_pend_irq(STM32F103C8_IRQ_TIM4);
        return;
    }

    u64 ahead = at - now;
    TIM4_CCR1 = (count + (u32)(ahead > AHEAD_MAX ? AHEAD_MAX : ahead)) & 0xffffu;
    TIM4_SR = ~TIM4_SR_CC1IF_MASK & 0xffffu; // rc_w0: a 0 clears the flag, a 1 leaves the others
    TIM4_DIER = TIM4_DIER_CC1IE_MASK;

    // the count may have passed the compare while it was written: then the interrupt now
    if (armv7m_microseconds() >= at)
    {
        armv7m_pend_irq(STM32F103C8_IRQ_TIM4);
    }
}

// TIM4's interrupt (IRQ 30): the compare (or a pending made by the alarm), then the base's alarm.
void chipsharp_isr_irq30(void)
{
    TIM4_SR = ~TIM4_SR_CC1IF_MASK & 0xffffu;
    armv7m_alarm();
}

// ---- The program's end -------------------------------------------------------------------------------------------

// Polling USART1 (interrupts may be masked already): the last byte has gone out once TC is set (1 after reset, too). Its
// registers only once its clock is on (they read nothing before).
void chipsharp_before_halt(void)
{
#if defined(STM32F103_USB_CONSOLE)
    stm32f103_usb_before_halt(); // returns only when the USB port never started
#endif
    if (STM32_USART_STARTED())
    {
        while ((USART1_SR & USART1_SR_TC_MASK) == 0)
        {
        }
    }
}
