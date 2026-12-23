// The three clock calls of OpenThread's nRF platform (src/src/alarm.c), on the chip's CLOCK registers. Nordic's own
// nrf_drv_clock.h is licensed for Nordic's chips only and is not used
#pragma once
#include <stdbool.h>
#include <nrf.h>
static inline void nrf_drv_clock_lfclk_request(void *handler)
{
    (void)handler;
    if ((NRF_CLOCK->LFCLKSTAT & CLOCK_LFCLKSTAT_STATE_Msk) == 0)
    {
        // the board's 32.768 kHz crystal (P0.00, P0.01)
        NRF_CLOCK->LFCLKSRC = CLOCK_LFCLKSRC_SRC_Xtal << CLOCK_LFCLKSRC_SRC_Pos;
        NRF_CLOCK->EVENTS_LFCLKSTARTED = 0;
        NRF_CLOCK->TASKS_LFCLKSTART = 1;
    }
}
static inline bool nrf_drv_clock_lfclk_is_running(void)
{
    return (NRF_CLOCK->LFCLKSTAT & CLOCK_LFCLKSTAT_STATE_Msk) != 0;
}
static inline void nrf_drv_clock_lfclk_release(void)
{
}
