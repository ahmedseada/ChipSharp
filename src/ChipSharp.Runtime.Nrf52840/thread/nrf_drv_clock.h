// The three calls ot-nrf528xx's alarm.c makes of a clock driver, on the chip's CLOCK registers. Nordic's own file of this
// name is licensed for Nordic's chips only: it is neither used nor copied.
#ifndef NRF_DRV_CLOCK_H__
#define NRF_DRV_CLOCK_H__

#include <stdbool.h>
#include <nrf.h>

// nrf52840_thread.c has started it on the crystal before alarm.c asks.
static inline void nrf_drv_clock_lfclk_request(void *handler)
{
    (void)handler;
}

static inline bool nrf_drv_clock_lfclk_is_running(void)
{
    return (NRF_CLOCK->LFCLKSTAT & CLOCK_LFCLKSTAT_STATE_Msk) != 0;
}

// It runs on: nothing here ever stops OpenThread for good.
static inline void nrf_drv_clock_lfclk_release(void)
{
}

#endif
