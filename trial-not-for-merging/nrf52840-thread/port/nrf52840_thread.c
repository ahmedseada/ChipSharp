// The nRF52840's part under chipsharp_thread_openthread.c (trial): OpenThread's loop runs in EGU0's software interrupt at
// the lowest priority (7), below ChipSharp's own interrupts (6 in this build) and the radio's (0) and its clock's (5), so a
// busy program does not hold the network up and OpenThread's long sums do not hold the program's interrupts up. The
// program's lock is that interrupt held back
#include <nrf.h>
#include <nrf_802154.h>
#include <nrf_802154_clock.h>
#include <openthread/instance.h>
#include <openthread/tasklet.h>
#include "openthread-system.h"
#include "platform-fem.h"
#include "platform-nrf5.h"
typedef unsigned long long u64;
u64 armv7m_microseconds(void);
void RADIO_IRQHandler(void);
void RTC2_IRQHandler(void);
void RNG_IRQHandler(void);
#define LOOP_IRQ SWI0_EGU0_IRQn
static otInstance *instance;
static unsigned held;

void otSysEventSignalPending(void) { NVIC_SetPendingIRQ(LOOP_IRQ); }
void otTaskletsSignalPending(otInstance *any) { (void)any; NVIC_SetPendingIRQ(LOOP_IRQ); }
void chipsharp_isr_irq1(void) { RADIO_IRQHandler(); }
void chipsharp_isr_irq36(void) { RTC2_IRQHandler(); }
void chipsharp_isr_irq13(void) { RNG_IRQHandler(); }
unsigned chipsharp_ot_longest;   // the longest run of the loop, in microseconds (measured, for the trial)
#ifdef TRIAL_COMMISSIONER
// the trial's own: once this board leads, it lets any board in that has the code J01NME (OpenThread's own example code)
#include <openthread/commissioner.h>
#include <openthread/thread.h>
static void commissioner(void)
{
    static int step;
    if (step == 0 && otThreadGetDeviceRole(instance) == OT_DEVICE_ROLE_LEADER && otCommissionerStart(instance, 0, 0, 0) == OT_ERROR_NONE) step = 1;
    if (step == 1 && otCommissionerGetState(instance) == OT_COMMISSIONER_STATE_ACTIVE && otCommissionerAddJoiner(instance, 0, "J01NME", 600) == OT_ERROR_NONE) step = 2;
}
#else
static void commissioner(void) { }
#endif
void chipsharp_isr_irq20(void)
{
    u64 began = armv7m_microseconds();
    commissioner();
    do
    {
        otTaskletsProcess(instance);
        nrf5RadioProcess(instance);
        nrf5TempProcess();
        nrf5AlarmProcess(instance);
    } while (otTaskletsArePending(instance));
    unsigned took = (unsigned)(armv7m_microseconds() - began);
    if (took > chipsharp_ot_longest) chipsharp_ot_longest = took;
}

// the 32 MHz crystal runs from the start-up on and is never stopped (nrf52840_runtime.c)
void nrf_802154_clock_init(void) { }
void nrf_802154_clock_deinit(void) { }
void nrf_802154_clock_hfclk_start(void) { nrf_802154_clock_hfclk_ready(); }
void nrf_802154_clock_hfclk_stop(void) { }
bool nrf_802154_clock_hfclk_is_running(void) { return true; }
void nrf5FemEnable(void) { }
void nrf5FemDisable(void) { }
bool nrf5TransportPseudoResetRequired(void) { return false; }
void chipsharp_ot_delay_us(uint32_t us) { u64 end = armv7m_microseconds() + us; while (armv7m_microseconds() < end) { } }

void chipsharp_openthread_lock(void)
{
    NVIC_DisableIRQ(LOOP_IRQ);
    __DSB();
    __ISB();
    held++;
}
void chipsharp_openthread_unlock(void)
{
    if (--held == 0) NVIC_EnableIRQ(LOOP_IRQ);
}
void chipsharp_openthread_wait(void) { chipsharp_ot_delay_us(5000); }

otInstance *chipsharp_openthread_begin(void)
{
    NVIC_SetPriority(LOOP_IRQ, 7);
    nrf5AlarmInit();
    nrf5RandomInit();
    nrf5MiscInit();
    nrf5RadioInit();
    nrf5TempInit();
    instance = otInstanceInitSingle();
    NVIC_EnableIRQ(LOOP_IRQ);
    return instance;
}
