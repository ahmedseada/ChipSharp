// The platform files' settings, in place of ot-nrf528xx's src/nrf52840/platform-config.h
#pragma once
#include "nrf.h"
#include "nrf_drv_clock.h"
#include "nrf_peripherals.h"
#include "hal/nrf_radio.h"
#include "openthread-core-config.h"
#include <openthread/config.h>
#include "chipsharp_radio_config.h"
#define RTC_INSTANCE NRF_RTC2
#define RTC_IRQ_HANDLER RTC2_IRQHandler
#define RTC_IRQN RTC2_IRQn
#define RTC_IRQ_PRIORITY 5        // above ChipSharp's own interrupts (6): the radio's timed steps
#define RNG_BUFFER_SIZE 128
#define RNG_IRQ_PRIORITY 5
#define PLATFORM_FLASH_PAGE_NUM 4
#define PLATFORM_FEM_ENABLE_DEFAULT_CONFIG 0
#define TEMP_MEASUREMENT_INTERVAL 30
// Nordic's app_util_platform.h has these under its own licence; here on the core's PRIMASK
#define CRITICAL_REGION_ENTER() { uint32_t chipsharp_before = __get_PRIMASK(); __disable_irq();
#define CRITICAL_REGION_EXIT() __set_PRIMASK(chipsharp_before); }
