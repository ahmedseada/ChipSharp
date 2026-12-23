// What nrfx's register layer asks of its host: the names nrfx's own template lists (nrfx/templates/nrfx_glue.h,
// BSD-3-Clause), each on CMSIS's function for it. The file of this name in ot-nrf528xx's dependencies/ is licensed for
// Nordic's chips only: it is neither used nor copied.
#ifndef NRFX_GLUE_H__
#define NRFX_GLUE_H__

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
#define NRFX_CUSTOM_ERROR_CODES 0

// nrfx's own loop of instructions, which needs no timer and is right at any priority level
#define NRFX_DELAY_DWT_BASED 0
#include <soc/nrfx_coredep.h>
#define NRFX_DELAY_US(us) nrfx_coredep_delay_us(us)

#endif
