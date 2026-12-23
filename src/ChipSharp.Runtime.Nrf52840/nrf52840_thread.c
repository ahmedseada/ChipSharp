// ChipSharp.Hardware's ThreadNetwork on the nRF52840: what the port over OpenThread
// (src/ChipSharp.Runtime.Shared/chipsharp_thread_openthread.c, whose top says what each function here is for) needs of the
// chip: its IEEE 802.15.4 radio with OpenThread on it, started, locked and waited for. Only a program that uses
// ThreadNetwork has it (Nrf52840Thread.cs), with these sources, none of them in ChipSharp's repository:
//   - OpenThread (BSD-3-Clause) and mbedTLS (Apache-2.0);
//   - of github.com/openthread/ot-nrf528xx: its platform files (src/src: radio.c, alarm.c, entropy.c, temp.c, flash.c,
//     flash_nosd.c, misc.c), and Nordic's nRF IEEE 802.15.4 radio driver and nrfx's register layer, BSD-3-Clause too. What
//     that repository has of Nordic's SDK under Nordic's own licence (dependencies/, libraries/, config/, softdevice/ and
//     the drivers beside the radio's) is not used: this file and the headers in thread/ take its place.
//
// ---- Who runs when ----------------------------------------------------------------------------------------------------
//
// The chip has no operating system here, so OpenThread's loop runs in an interrupt nothing else uses, the software
// interrupt SWI0/EGU0 (IRQ 20), at the lowest of the NVIC's 8 levels. Whatever gives OpenThread work makes it pending:
//
//   0  RADIO, and the driver's timers (its own choice: a frame's acknowledgment is due 192 us after the frame)
//   5  RTC2 (OpenThread's alarm) and RNG (its random numbers)
//   6  ChipSharp's own interrupts and the program's handlers: one level above where they are in every other program
//      (the target's copy says it: "eventPriority")
//   7  OpenThread's loop
//      Main
//
// So a program that never waits does not hold the network up, and OpenThread's long sums (a joining code's take up to two
// seconds) hold up Main, not the program's handlers and not its clock. The program's lock is that interrupt held back: the
// radio goes on receiving into the driver's buffers meanwhile. Interrupts.Off (BASEPRI at level 6) holds the loop back too.
//
// ---- What it takes of the chip ------------------------------------------------------------------------------------------
//
// RADIO, RTC2, RNG, TEMP (every 30 seconds, for the radio's threshold), ECB (the driver's encryption), TIMER0, TIMER3 and
// TIMER4, SWI0/EGU0 and SWI3/EGU3, PPI channels 6 to 14, and the low-frequency clock on the board's 32.768 kHz crystal.
// ChipSharp's runtime has TIMER1 and TIMER2, GPIOTE and the serial peripherals, and no PPI. TEMP and the flash controller
// are shared: Adc.Temperature measures with the loop held back (nrf52840_saadc.c), Storage writes so (nrf52840_storage.c).
//
// The 32 MHz crystal, which the radio needs, runs from the start-up on (nrf52840_runtime.c) and is never stopped.
//
// The keys: ThreadNetwork.Create's come from the chip's random number generator (nRF52840 product specification, "RNG":
// "true non-deterministic random numbers based on internal thermal noise"), with its bias correction on (entropy.c).
//
// What the board keeps (the network's credentials) is in the flash's four pages at 0xF0000, below the bootloader, not
// encrypted: "thread.settings" in targets/chip/nrf52840.json.

#include <nrf.h>

#include <nrf_802154.h>
#include <nrf_802154_clock.h>
#include <openthread/instance.h>
#include <openthread/tasklet.h>

#include "openthread-system.h"
#include "platform-fem.h"
#include "platform-nrf5.h"

// ChipSharp's runtime (chipsharp_hardware.h, armv6m_failures.c).
void ChipSharp_Runtime_DelayMilliseconds(__INT32_TYPE__ milliseconds);
__attribute__((noreturn)) void chipsharp_fail(const char *message);

// The port's (see its top).
otInstance *chipsharp_openthread_begin(void);
void chipsharp_openthread_lock(void);
void chipsharp_openthread_unlock(void);
void chipsharp_openthread_wait(void);

// The driver's and the platform's handlers, by their names in Nordic's vector table.
void RADIO_IRQHandler(void);
void RNG_IRQHandler(void);
void RTC2_IRQHandler(void);

#define LOOP_IRQ SWI0_EGU0_IRQn
#define LOOP_PRIORITY 7

// how long a wait lets OpenThread's loop run
#define WAIT_MS 5

// how long the 32.768 kHz crystal may take to start: a good one is there within half a second (the product specification's
// LFXO: 0.25 s is typical)
#define CRYSTAL_MS 3000

static otInstance *instance;
static volatile unsigned held; // how often the program has the lock

// ---- The interrupts, by ChipSharp's names of the vector table's entries --------------------------------------------------

void chipsharp_isr_irq1(void)
{
    RADIO_IRQHandler();
}

void chipsharp_isr_irq13(void)
{
    RNG_IRQHandler();
}

void chipsharp_isr_irq36(void)
{
    RTC2_IRQHandler();
}

// OpenThread's loop: what the radio, the alarm and the program left for it, until nothing is.
void chipsharp_isr_irq20(void)
{
    do
    {
        otTaskletsProcess(instance);
        nrf5RadioProcess(instance);
        nrf5TempProcess();
        nrf5AlarmProcess(instance);
    }
    while (otTaskletsArePending(instance));
}

// The platform's files and OpenThread each say here that there is something to do.
void otSysEventSignalPending(void)
{
    NVIC_SetPendingIRQ(LOOP_IRQ);
}

void otTaskletsSignalPending(otInstance *any)
{
    (void)any;
    NVIC_SetPendingIRQ(LOOP_IRQ);
}

// ---- The lock ----------------------------------------------------------------------------------------------------------

// The loop cannot run while the program holds the interrupts off, so what waits for it would wait for ever: the program
// stops with a message instead, as on the ESP32-C6 (espidf_thread.c). A handler does not come here (chipsharp check refuses
// it), but OpenThread's own calls do, from the loop.
static void may_wait(void)
{
    if (__get_IPSR() == 0 && (__get_BASEPRI() != 0 || __get_PRIMASK() != 0))
    {
        chipsharp_fail("System.InvalidOperationException: ThreadNetwork waits for Thread's software, which it cannot do while "
                       "Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.");
    }
}

void chipsharp_openthread_lock(void)
{
    may_wait();
    held++;
    NVIC_DisableIRQ(LOOP_IRQ);
    __DSB(); // the loop is not entered from here on (ARMv7-M ARM B3.4.5: a disable needs both)
    __ISB();
}

void chipsharp_openthread_unlock(void)
{
    if (--held == 0)
    {
        NVIC_EnableIRQ(LOOP_IRQ);
    }
}

void chipsharp_openthread_wait(void)
{
    may_wait();
    ChipSharp_Runtime_DelayMilliseconds(WAIT_MS);
}

// ---- The start -----------------------------------------------------------------------------------------------------------

// The low-frequency clock on the 32.768 kHz crystal (product specification, "CLOCK": LFCLKSRC may only be written while the
// clock is stopped, and a bootloader may have left it running on the chip's own RC oscillator, which is too far off). The
// platform's nrf5AlarmInit would wait for it for ever, so a crystal that does not start is said here.
static void start_crystal(void)
{
    const unsigned running = CLOCK_LFCLKSTAT_STATE_Msk | (CLOCK_LFCLKSTAT_SRC_Xtal << CLOCK_LFCLKSTAT_SRC_Pos);
    const unsigned mask = CLOCK_LFCLKSTAT_STATE_Msk | CLOCK_LFCLKSTAT_SRC_Msk;
    if ((NRF_CLOCK->LFCLKSTAT & mask) == running)
    {
        return;
    }

    NRF_CLOCK->TASKS_LFCLKSTOP = 1;
    for (int i = 0; (NRF_CLOCK->LFCLKSTAT & CLOCK_LFCLKSTAT_STATE_Msk) != 0 && i < CRYSTAL_MS; i++)
    {
        ChipSharp_Runtime_DelayMilliseconds(1);
    }

    NRF_CLOCK->LFCLKSRC = CLOCK_LFCLKSRC_SRC_Xtal << CLOCK_LFCLKSRC_SRC_Pos;
    NRF_CLOCK->EVENTS_LFCLKSTARTED = 0;
    NRF_CLOCK->TASKS_LFCLKSTART = 1;
    for (int i = 0; (NRF_CLOCK->LFCLKSTAT & mask) != running; i++)
    {
        if (i == CRYSTAL_MS)
        {
            chipsharp_fail("System.InvalidOperationException: the board's 32.768 kHz crystal (P0.00 and P0.01) does not start, "
                           "and ThreadNetwork needs it: the radio's times are counted on it.");
        }

        ChipSharp_Runtime_DelayMilliseconds(1);
    }
}

otInstance *chipsharp_openthread_begin(void)
{
    may_wait();
    start_crystal();
    NVIC_SetPriority(LOOP_IRQ, LOOP_PRIORITY);
    nrf5AlarmInit();
    nrf5RandomInit();
    nrf5MiscInit();
    nrf5RadioInit();
    nrf5TempInit();
    instance = otInstanceInitSingle();
    NVIC_EnableIRQ(LOOP_IRQ);
    return instance;
}

// ---- What the driver and the platform's files ask of the rest of Nordic's SDK ----------------------------------------------

// The 32 MHz crystal: always there (see the top). The driver waits for hfclk_ready after a start.
void nrf_802154_clock_init(void)
{
}

void nrf_802154_clock_deinit(void)
{
}

void nrf_802154_clock_hfclk_start(void)
{
    nrf_802154_clock_hfclk_ready();
}

void nrf_802154_clock_hfclk_stop(void)
{
}

bool nrf_802154_clock_hfclk_is_running(void)
{
    return true;
}

// No amplifier in front of the radio.
void nrf5FemEnable(void)
{
}

void nrf5FemDisable(void)
{
}

// No serial transport: a reset is a reset.
bool nrf5TransportPseudoResetRequired(void)
{
    return false;
}
