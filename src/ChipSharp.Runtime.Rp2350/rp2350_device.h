// ChipSharp runtime for the Raspberry Pi RP2350 (its Arm cores): what device mode (ChipSharp.Hardware's I2cTarget and
// SpiPeripheral) needs of this chip, for the two files the RP2040 and the RP2350 share, chipsharp_rp2_i2c_target.c and
// chipsharp_rp2_spi_peripheral.c: rp2350_chip.h's addresses and functions under the names those files use. The RP2040's
// is rp2040_device.h. Only a program that uses one of the two classes has these files.
//
// Sections are of the RP2350 datasheet, build f6dffdf503a8, as rp2350_chip.h's. None of its errata (appendix D of the
// datasheet, RP2350-E1 to E31) concerns the I2C or SPI controllers.

#ifndef CHIPSHARP_RP2_DEVICE_H
#define CHIPSHARP_RP2_DEVICE_H

#include "rp2350_chip.h"

#define RP2_CHIP "RP2350"
#define RP2_PIN_COUNT RP2350_PIN_COUNT

#define RP2_I2C_BASE(bus) RP2350_I2C_BASE(bus)
#define RP2_SPI_BASE(bus) RP2350_SPI_BASE(bus)
#define RP2_I2C_RESET(bus) (RESET_I2C0 << (u32)(bus))
#define RP2_SPI_RESET(bus) (RESET_SPI0 << (u32)(bus))

// clk_sys: 150 MHz (rp2350_runtime.c), in cycles a microsecond
#define RP2_CYCLES_A_MICROSECOND (RP2350_CLK_SYS_HZ / 1000000u)

// The interrupts (3.2, Table 95) and the handlers the vector table names for them (armv7m_vectors.c)
#define RP2_IRQ_I2C(bus) (36u + (u32)(bus))
#define RP2_IRQ_SPI(bus) (31u + (u32)(bus))
#define RP2_IRQ_IO_BANK0 RP2350_IRQ_IO_IRQ_BANK0
#define RP2_I2C0_HANDLER chipsharp_isr_irq36
#define RP2_I2C1_HANDLER chipsharp_isr_irq37
#define RP2_SPI0_HANDLER chipsharp_isr_irq31
#define RP2_SPI1_HANDLER chipsharp_isr_irq32

// The entries of the program's [Interrupt] methods, by the numbers of rp2350.json's "interrupts" table: past the NVIC's
// 52 and the runtime's other events
#define RP2_I2C_TARGET_EVENT chipsharp_isr_irq55
#define RP2_SPI_PERIPHERAL_EVENT chipsharp_isr_irq56

// The vector table: 16 entries of the core's and 52 interrupts, and the register that says where it is (aligned to the
// next power of two of its 272 bytes: ARMv8-M ARM, VTOR)
#define RP2_VTOR 0xe000ed08u
#define RP2_VECTOR_COUNT 68u
#define RP2_VECTOR_ALIGNMENT 512

// IO_BANK0's edge interrupts, 4 bits a pin, 8 pins a register (9.11.1)
#define IO_BANK0_INTR(pin) (IO_BANK0_INTR0 + 4u * ((u32)(pin) / 8u))
#define IO_BANK0_PROC0_INTE(pin) (IO_BANK0_PROC0_INTE0 + 4u * ((u32)(pin) / 8u))
#define IO_BANK0_PROC0_INTS(bank) (IO_BANK0_PROC0_INTS0 + 4u * (u32)(bank))
#define RP2_EDGE_BANKS 6u

static inline u32 rp2_mask(void)
{
    return armv7m_mask();
}

static inline void rp2_unmask(u32 before)
{
    armv7m_unmask(before);
}

static inline void rp2_enable_irq(u32 irq)
{
    armv7m_enable_irq(irq);
}

static inline void rp2_disable_irq(u32 irq)
{
    armv7m_disable_irq(irq);
}

static inline void rp2_pend_irq(u32 irq)
{
    armv7m_pend_irq(irq);
}

static inline void rp2_hold_in_reset(u32 blocks)
{
    REG(RESETS_RESET + ALIAS_SET) = blocks;
}

static inline void rp2_reset(u32 blocks)
{
    rp2350_reset(blocks);
}

// The pin given to a function: its input on, its output not disabled, not isolated, its pull-up on or no pull
static inline void rp2_connect(chipsharp_i32 pin, u32 function, u32 pull_up)
{
    u32 pad = REG(PADS_BANK0_GPIO(pin)) & ~(PAD_PULL_DOWN | PAD_PULL_UP);
    REG(PADS_BANK0_GPIO(pin)) = pad | (pull_up ? PAD_PULL_UP : 0u);
    rp2350_select_function(pin, function);
}

// The pin an input of SIO's with no pull, as Pin.Input leaves it
static inline void rp2_release(chipsharp_i32 pin)
{
    REG(SIO_GPIO_OE_CLR) = 1u << pin;
    rp2_connect(pin, FUNCTION_SIO, 0);
}

#endif
