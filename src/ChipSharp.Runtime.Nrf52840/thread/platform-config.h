// The settings of ot-nrf528xx's platform files, in place of its src/nrf52840/platform-config.h.
#ifndef PLATFORM_CONFIG_H_
#define PLATFORM_CONFIG_H_

#include "nrf.h"
#include "nrf_drv_clock.h"
#include "nrf_peripherals.h"
#include "hal/nrf_radio.h"
#include "openthread-core-config.h"
#include <openthread/config.h>
#include "nrf52840_radio_config.h"

// alarm.c's counter, above ChipSharp's own interrupts (level 6): the radio's timed steps wait for it
#define RTC_INSTANCE NRF_RTC2
#define RTC_IRQ_HANDLER RTC2_IRQHandler
#define RTC_IRQN RTC2_IRQn
#define RTC_IRQ_PRIORITY 5

// entropy.c's random numbers, made ahead
#define RNG_BUFFER_SIZE 128
#define RNG_IRQ_PRIORITY 5

// flash.c's area: four pages, "thread.settings" to where Storage's area ends without Thread (targets/chip/nrf52840.json)
#define PLATFORM_FLASH_PAGE_NUM 4

#define PLATFORM_FEM_ENABLE_DEFAULT_CONFIG 0

// temp.c: the seconds from one measurement to the next
#define TEMP_MEASUREMENT_INTERVAL 30

// a few instructions with every interrupt held back
#define CRITICAL_REGION_ENTER() \
    { \
        uint32_t chipsharp_before = __get_PRIMASK(); \
        __disable_irq();
#define CRITICAL_REGION_EXIT() \
        __set_PRIMASK(chipsharp_before); \
    }

#endif
