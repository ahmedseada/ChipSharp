// ChipSharp runtime for the STM32H743: what this chip needs on top of the ARMv7-M base, the part every program has: its
// supply and voltage scale, its clock at 400 MHz, the I-cache, SysTick counting the core's clock, the alarm on TIM5, and
// what runs before the program stops. The delays, the clock (DateTime.Now, Stopwatch) and the timer event are the
// base's (armv7m_time.c), on SysTick's microseconds and this alarm.
//
// Freestanding: no C library, and no header but ChipSharp's hardware contract, the base's armv7m.h, and the chip's
// registers, interrupts and pins as ChipSharp.Chips writes them from ST's SVD and chips/stm32h743vi.json;
// stm32h743_chip.h has what the files share. The facts and their sources are in targets/chip/stm32h743vi.json.
//
//   chipsharp_chip_init     start-up (the base's chipsharp_start runs it before the program, VTOR and the FPU already
//                           set): ES0392 2.2.10's AXI SRAM workaround on revision Y; the supply from the LDO (RM0433
//                           6.4.1: PWR_CR3 once, then ACTVOSRDY); voltage scale 1 (PWR_D3CR.VOS, then VOSRDY); the HSE;
//                           PLL1 at 400 MHz (P), 100 MHz (Q); the flash's wait states before the clock goes up (RM0433
//                           4.3.8); the dividers; SW PLL1 and SWS; the ports' and SYSCFG's clocks; PC2_C's and PC3_C's
//                           switches closed (digital pins); the CPU's clock kept running in CSleep (DBGMCU_CR's
//                           DBGSLEEP_D1: SysTick goes on counting, a probe reaches a sleeping program); the I-cache
//                           (PM0253 4.8.5); SysTick counting the core's 400 MHz (the base's microseconds); TIM5 counting
//                           microseconds for the alarm
//   chipsharp_heap_regions_on  the heap's regions after the AXI SRAM turned on (chipsharp_heap.c, a heap in several
//                           regions): SRAM1-SRAM3's clocks (RCC_AHB2ENR's SRAM1EN, SRAM2EN, SRAM3EN, off after a reset:
//                           RM0433 8.7.42; 8.5, "Memory handling": to use the D2 domain's SRAM1-SRAM3 the CPU "has to
//                           enable them"); SRAM4, like the AXI SRAM, is the CPU's with no enable bit (the same). Only a
//                           program with objects has it (the linker drops it otherwise)
//   chipsharp_alarm_set     the base's alarm: TIM5's channel 1 compares its count with the microsecond asked for, at most
//                           50 ms ahead, as the Blue Pill's TIM4 is (TIM5 itself counts 32 bits, 71 minutes a round); a
//                           time that has passed makes TIM5's interrupt pending, so that its handler comes at once
//   chipsharp_isr_irq50     TIM5's interrupt: the compare's flag cleared, then the base's armv7m_alarm (the timer event
//                           when its time has come, a delay woken, the alarm armed again)
//   chipsharp_before_halt   what runs before the program stops (it ended, or failed): what USART1 still sends goes out;
//                           the base then turns every interrupt off (chipsharp_halt)
//
// TIM5 (RM0433's general-purpose timers TIM2-TIM5): PSC 199 (200 MHz / 200, 1 MHz), ARR 0xFFFFFFFF, counting up and
// round; channel 1 an output compare in its frozen mode (CCMR1's OC1M 0000: the compare sets CC1IF and drives no pin,
// CCER's CC1E 0), its interrupt (DIER's CC1IE) on only while a deadline waits. TIM5's pins (PA0-PA3) stay plain pins,
// and TIM2's PWM pins.

#include "stm32h743_chip.h"

#if defined(STM32H743_USB_CONSOLE)
// the board's console is its USB port ("consolePort": "usb", stm32h743_usb.c): started with the chip, and answering the
// PC after the program's end, so that the PC can still open and close the port
void stm32h743_usb_start(void);
void stm32h743_usb_before_halt(void);
#endif

// The furthest ahead the alarm is armed, in microseconds
#define AHEAD_MAX 50000u

// ---- Start-up ----------------------------------------------------------------------------------------------------

// The supply and the voltage scale (RM0433 6.4.1, 6.8; ST's HAL_PWREx_ConfigSupply(PWR_LDO_SUPPLY) and
// __HAL_PWR_VOLTAGESCALING_CONFIG). PWR_CR3's LDOEN, BYPASS and SCUEN take one write after a power-on reset, then lock
// (SCUEN reads 0) until the next one: after any other reset they are what the first program wrote, which is checked,
// not written again. BYPASS is never set: on a board without an outside VCORE it would leave the core without power, the
// chip then needing its power removed to start again.
static void supply_and_scale(void)
{
    if ((PWR_CR3 & PWR_CR3_SCUEN_MASK) != 0)
    {
        PWR_CR3 = (PWR_CR3 & ~(PWR_CR3_SCUEN_MASK | PWR_CR3_LDOEN_MASK | PWR_CR3_BYPASS_MASK)) | PWR_CR3_LDOEN_MASK;
    }

    while ((PWR_CSR1 & PWR_CSR1_ACTVOSRDY_MASK) == 0)
    {
    }

    // scale 1 (VCORE 1.15-1.26 V) before the clock goes past scale 3's 200 MHz (DS12110 Table 112)
    PWR_D3CR = (PWR_D3CR & ~PWR_D3CR_VOS_MASK) | PWR_D3CR_VOS(STM32H743_VOS_SCALE1);
    while ((PWR_D3CR & PWR_D3CR_VOSRDY_MASK) == 0)
    {
    }
}

// PLL1 from the HSE and the system clock on it (RM0433 8.5.5, 8.7; the order of ST's HAL_RCC_OscConfig and
// HAL_RCC_ClockConfig): the 25 MHz crystal / 5 (5 MHz, PLL1RGE 4-8 MHz, the wide VCO) * 160 = 800 MHz, P / 2 = 400 MHz,
// Q / 8 = 100 MHz, R / 2; the flash's wait states raised and read back before the clock goes up; the CPU / 1, HCLK / 2,
// every APB / 2; then SW 011 (PLL1) and SWS. RCC_PLLCKSELR's DIVM2 and DIVM3 keep their reset values.
static void clock(void)
{
    // the HSE (the board's crystal, not an outside clock: HSEBYP 0) on, and its start waited for; on a board whose HSE
    // is a clock from outside (stm32h743_board.h's STM32H743_HSE_BYPASS: the Nucleo's 8 MHz from its ST-LINK's MCO),
    // HSEBYP first, while the HSE is off (RM0433 8.7.2: "HSEBYP can be written only if the HSE oscillator is disabled")
#if defined(STM32H743_HSE_BYPASS)
    RCC_CR |= RCC_CR_HSEBYP_MASK;
#endif
    RCC_CR |= RCC_CR_HSEON_MASK;
    while ((RCC_CR & RCC_CR_HSERDY_MASK) == 0)
    {
    }

    RCC_PLLCKSELR = (RCC_PLLCKSELR & ~(RCC_PLLCKSELR_DIVM1_MASK | RCC_PLLCKSELR_PLLSRC_MASK))
        | RCC_PLLCKSELR_DIVM1(STM32H743_PLL_M) | RCC_PLLCKSELR_PLLSRC(STM32H743_PLLSRC_HSE);
    RCC_PLL1DIVR = RCC_PLL1DIVR_DIVN1(STM32H743_PLL_N - 1u) | RCC_PLL1DIVR_DIVP1(STM32H743_PLL_P - 1u)
        | RCC_PLL1DIVR_DIVQ1(STM32H743_PLL_Q - 1u) | RCC_PLL1DIVR_DIVR1(STM32H743_PLL_R - 1u);
    RCC_PLLCFGR = (RCC_PLLCFGR & ~(RCC_PLLCFGR_PLL1RGE_MASK | RCC_PLLCFGR_PLL1VCOSEL_MASK | RCC_PLLCFGR_PLL1FRACEN_MASK))
        | RCC_PLLCFGR_PLL1RGE(STM32H743_PLLRGE_4_8MHZ) | RCC_PLLCFGR_DIVP1EN_MASK | RCC_PLLCFGR_DIVQ1EN_MASK
        | RCC_PLLCFGR_DIVR1EN_MASK;
    RCC_CR |= RCC_CR_PLL1ON_MASK;
    while ((RCC_CR & RCC_CR_PLL1RDY_MASK) == 0)
    {
    }

    // two wait states and the programming delay 10 for a 200 MHz AXI clock at scale 1, read back before the clock goes
    // up (RM0433 4.3.8, Table 17)
    u32 acr = Flash_ACR_LATENCY(STM32H743_FLASH_LATENCY) | Flash_ACR_WRHIGHFREQ(STM32H743_FLASH_WRHIGHFREQ);
    Flash_ACR = (Flash_ACR & ~(Flash_ACR_LATENCY_MASK | Flash_ACR_WRHIGHFREQ_MASK)) | acr;
    while ((Flash_ACR & (Flash_ACR_LATENCY_MASK | Flash_ACR_WRHIGHFREQ_MASK)) != acr)
    {
    }

    // D1CPRE / 1 (the CPU at 400 MHz), HPRE / 2 (HCLK 200 MHz, scale 1's most), the four APBs / 2 (100 MHz, their most)
    RCC_D1CFGR = RCC_D1CFGR_HPRE(STM32H743_HPRE_DIV2) | RCC_D1CFGR_D1PPRE(STM32H743_PPRE_DIV2);
    RCC_D2CFGR = RCC_D2CFGR_D2PPRE1(STM32H743_PPRE_DIV2) | RCC_D2CFGR_D2PPRE2(STM32H743_PPRE_DIV2);
    RCC_D3CFGR = RCC_D3CFGR_D3PPRE(STM32H743_PPRE_DIV2);

    RCC_CFGR = (RCC_CFGR & ~RCC_CFGR_SW_MASK) | RCC_CFGR_SW(STM32H743_SW_PLL1);
    while ((RCC_CFGR & RCC_CFGR_SWS_MASK) != RCC_CFGR_SWS(STM32H743_SW_PLL1))
    {
    }
}

// The I-cache on (PM0253 4.8.5): invalidated, then CCR.IC, each step after a DSB and ISB. The D-cache stays off
// (targets/chip/stm32h743vi.json says why).
static void icache(void)
{
    __asm__ volatile("dsb 0xf\n\tisb 0xf" ::: "memory");
    SCB_ICIALLU = 0;
    __asm__ volatile("dsb 0xf\n\tisb 0xf" ::: "memory");
    SCB_CCR |= SCB_CCR_IC_MASK;
    __asm__ volatile("dsb 0xf\n\tisb 0xf" ::: "memory");
}

void chipsharp_chip_init(void)
{
    // ES0392 2.2.10: on revision Y, reads of the AXI SRAM (the heap) may be corrupted unless the AXI's target 7 has its
    // read issuing capability overridden, as CMSIS's SystemInit does there
    if (STM32_REVISION() < STM32H743_REV_ID_V)
    {
        AXI_AXI_TARG7_FN_MOD |= AXI_AXI_TARG7_FN_MOD_READ_ISS_OVERRIDE_MASK;
    }

    supply_and_scale();
    clock();

    // the ports' clocks (A-E, and H for completeness) and SYSCFG's (the pin event's EXTICR, the analog switches); read
    // back, so that the clocks are on before their registers are written
    RCC_AHB4ENR |= RCC_AHB4ENR_GPIOAEN_MASK | RCC_AHB4ENR_GPIOBEN_MASK | RCC_AHB4ENR_GPIOCEN_MASK
        | RCC_AHB4ENR_GPIODEN_MASK | RCC_AHB4ENR_GPIOEEN_MASK | RCC_AHB4ENR_GPIOHEN_MASK;
#if defined(STM32H743_GPIO_FG)
    // ports F and G too, on a board of the LQFP144 (stm32h743_board.h)
    RCC_AHB4ENR |= RCC_AHB4ENR_GPIOFEN_MASK | RCC_AHB4ENR_GPIOGEN_MASK;
#endif
    RCC_APB4ENR |= RCC_APB4ENR_SYSCFGEN_MASK;
    (void)RCC_APB4ENR;

    // PC2_C and PC3_C (the package's pins 17 and 18) joined to PC2's and PC3's digital functions: their analog switches
    // closed (DS12110 Table 9, notes 3 and 4), whatever the reset value is on this package
    SYSCFG_PMCR &= ~(SYSCFG_PMCR_PC2SO_MASK | SYSCFG_PMCR_PC3SO_MASK);

    // the CPU's clock keeps running while it sleeps (RM0433 60.5.8): the delays sleep (WFI), SysTick goes on counting,
    // and a probe reaches a sleeping program through SWD
    DBGMCU_CR |= DBGMCU_CR_DBGSLEEP_D1;

    icache();
    armv7m_systick_start(STM32_SYSCLK_HZ);

    RCC_APB1LENR |= RCC_APB1LENR_TIM5EN_MASK;
    (void)RCC_APB1LENR;
    TIM5_CR1 = 0;
    TIM5_DIER = 0;
    TIM5_CCMR1_Output = 0; // channel 1 an output compare, frozen
    TIM5_CCER = 0;
    TIM5_PSC = STM32_TIMER_HZ / 1000000u - 1u;
    TIM5_ARR = 0xffffffffu;
    TIM5_EGR = TIM5_EGR_UG_MASK; // loads PSC, the count from 0
    TIM5_SR = 0;
    TIM5_CR1 = TIM5_CR1_CEN_MASK;
    armv7m_enable_irq(STM32H743VI_IRQ_TIM5);
#if defined(STM32H743_USB_CONSOLE)
    stm32h743_usb_start(); // the console on the USB port: the PC sees the device from now on
#endif
}

// ---- The heap's other regions ------------------------------------------------------------------------------------

// SRAM1-SRAM3, in the D2 domain, before the heap uses them: their clocks on, read back so that they are on before the
// first access
void chipsharp_heap_regions_on(void)
{
    RCC_AHB2ENR |= RCC_AHB2ENR_SRAM1EN_MASK | RCC_AHB2ENR_SRAM2EN_MASK | RCC_AHB2ENR_SRAM3EN_MASK;
    (void)RCC_AHB2ENR;
}

// ---- The alarm ---------------------------------------------------------------------------------------------------

// The runtime's interrupts are masked (the base calls this from its arm). TIM5's count and the base's microseconds both
// count the crystal's time, so the compare comes when the microseconds reach at, give or take one: one early, the base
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
        armv7m_pend_irq(STM32H743VI_IRQ_TIM5);
        return;
    }

    u64 ahead = at - now;
    TIM5_CCR1 = count + (u32)(ahead > AHEAD_MAX ? AHEAD_MAX : ahead); // 32 bits: round past 0xFFFFFFFF as the count does
    TIM5_SR = ~TIM5_SR_CC1IF_MASK; // rc_w0: a 0 clears the flag, a 1 leaves the others
    TIM5_DIER = TIM5_DIER_CC1IE_MASK;

    // the count may have passed the compare while it was written: then the interrupt now
    if (armv7m_microseconds() >= at)
    {
        armv7m_pend_irq(STM32H743VI_IRQ_TIM5);
    }
}

// TIM5's interrupt (IRQ 50): the compare (or a pending made by the alarm), then the base's alarm.
void chipsharp_isr_irq50(void)
{
    TIM5_SR = ~TIM5_SR_CC1IF_MASK;
    armv7m_alarm();
}

// ---- The program's end -------------------------------------------------------------------------------------------

// Polling USART1 (interrupts may be masked already): the last byte has gone out once TC is set (1 after reset, too). Its
// registers only once its clock is on (they read nothing before). On the USB port, the console's bytes go out first,
// then the chip answers the PC for ever (stm32h743_usb_before_halt returns only when the port never started).
void chipsharp_before_halt(void)
{
#if defined(STM32H743_USB_CONSOLE)
    stm32h743_usb_before_halt();
#endif
    if (STM32_USART_STARTED())
    {
        // serial port 0's ISR: USART1's, or USART3's on a board whose stm32h743_board.h says so (the same bit)
#if defined(STM32H743_UART0_USART3)
        while ((USART3_ISR & USART1_ISR_TC_MASK) == 0)
#else
        while ((USART1_ISR & USART1_ISR_TC_MASK) == 0)
#endif
        {
        }
    }
}
