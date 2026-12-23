// What nrfx's register layer asks of its host: the names are those that nrfx's own template lists
// (nrfx/templates/nrfx_glue.h, BSD-3-Clause), each on CMSIS's function for it. The nrfx_glue.h in dependencies/ is
// licensed for Nordic's chips only and is neither used nor copied
#pragma once
#include <stdbool.h>
#include <stdint.h>
#include <nrf.h>
#include <soc/nrfx_irqs.h>
#define NRFX_ASSERT(expression) ((void)0)
#define NRFX_STATIC_ASSERT(expression) _Static_assert(expression, "nrfx")
#define NRFX_IRQ_PRIORITY_SET(irq, priority) NVIC_SetPriority(irq, priority)
#define NRFX_IRQ_ENABLE(irq) NVIC_EnableIRQ(irq)
#define NRFX_IRQ_DISABLE(irq) NVIC_DisableIRQ(irq)
#define NRFX_IRQ_PENDING_SET(irq) NVIC_SetPendingIRQ(irq)
#define NRFX_IRQ_PENDING_CLEAR(irq) NVIC_ClearPendingIRQ(irq)
// NRFX_IRQ_IS_ENABLED and NRFX_IRQ_IS_PENDING are left out: nothing in this build asks
#define NRFX_CUSTOM_ERROR_CODES 0
#define NRFX_DELAY_DWT_BASED 0
void chipsharp_ot_delay_us(uint32_t us);
#define NRFX_DELAY_US(us) chipsharp_ot_delay_us(us)
