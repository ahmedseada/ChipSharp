// ChipSharp runtime for the Raspberry Pi RP2040: what device mode (ChipSharp.Hardware's I2cTarget and SpiPeripheral)
// needs of this chip, for the two files the RP2040 and the RP2350 share, chipsharp_rp2_i2c_target.c and
// chipsharp_rp2_spi_peripheral.c: the addresses, the interrupts and the pins. The RP2350's is rp2350_device.h. Only a
// program that uses one of the two classes has these files.
//
// Sections are of the RP2040 datasheet, release 14, build 23a2d62c06e7 (datasheets.raspberrypi.com/rp2040).

#ifndef CHIPSHARP_RP2_DEVICE_H
#define CHIPSHARP_RP2_DEVICE_H

#include "chipsharp_hardware.h"

typedef chipsharp_u32 u32;
typedef chipsharp_u8 u8;

#define RP2_CHIP "RP2040"
#define RP2_PIN_COUNT 30

#define REG(address) (*(volatile u32 *)(address))

// Every peripheral register has aliases that change only some bits in one write (2.1.2)
#define ALIAS_SET 0x2000u
#define ALIAS_CLEAR 0x3000u

// The I2C controllers' and the SPI controllers' registers (4.3.17, 4.4.4) and reset bits (2.14.3)
#define RP2_I2C_BASE(bus) (0x40044000u + 0x4000u * (u32)(bus))
#define RP2_SPI_BASE(bus) (0x4003c000u + 0x4000u * (u32)(bus))
#define RP2_I2C_RESET(bus) (1u << (3u + (u32)(bus)))
#define RP2_SPI_RESET(bus) (1u << (16u + (u32)(bus)))
#define RESETS_RESET 0x4000c000u
#define RESETS_RESET_DONE 0x4000c008u

// clk_sys: 125 MHz (rp2040_runtime.c), in cycles a microsecond
#define RP2_CYCLES_A_MICROSECOND 125u

// The interrupts (2.3.2) and the handlers the vector table names for them (armv6m_vectors.c)
#define RP2_IRQ_I2C(bus) (23u + (u32)(bus))
#define RP2_IRQ_SPI(bus) (18u + (u32)(bus))
#define RP2_IRQ_IO_BANK0 13u
#define RP2_I2C0_HANDLER chipsharp_isr_irq23
#define RP2_I2C1_HANDLER chipsharp_isr_irq24
#define RP2_SPI0_HANDLER chipsharp_isr_irq18
#define RP2_SPI1_HANDLER chipsharp_isr_irq19

// The entries of the program's [Interrupt] methods, by the numbers of rp2040.json's "interrupts" table: past the
// vector table's 32, as these files call them, ordinary functions
#define RP2_I2C_TARGET_EVENT chipsharp_isr_irq32
#define RP2_SPI_PERIPHERAL_EVENT chipsharp_isr_irq33

// The vector table: 16 entries of the core's and 32 interrupts, and the register that says where it is
#define RP2_VTOR 0xe000ed08u
#define RP2_VECTOR_COUNT 48u
#define RP2_VECTOR_ALIGNMENT 256

#define NVIC_ISER 0xe000e100u
#define NVIC_ICER 0xe000e180u
#define NVIC_ISPR 0xe000e200u

// The pins: IO_BANK0's function and edge interrupts (2.19.6.1), PADS_BANK0 (2.19.6.3), SIO (2.3.1.12)
#define IO_BANK0_GPIO_CTRL(pin) (0x40014004u + 8u * (u32)(pin))
#define IO_BANK0_INTR(pin) (0x400140f0u + 4u * ((u32)(pin) / 8u))
#define IO_BANK0_PROC0_INTE(pin) (0x40014100u + 4u * ((u32)(pin) / 8u))
#define IO_BANK0_PROC0_INTS(bank) (0x40014120u + 4u * (u32)(bank))
#define RP2_EDGE_BANKS 4u
#define PADS_BANK0_GPIO(pin) (0x4001c004u + 4u * (u32)(pin))
#define PAD_PULL_DOWN (1u << 2)
#define PAD_PULL_UP (1u << 3)
#define PAD_INPUT_ENABLE (1u << 6)
#define PAD_OUTPUT_DISABLE (1u << 7)
#define SIO_GPIO_IN 0xd0000004u
#define SIO_GPIO_OE_CLR 0xd0000028u
#define FUNCTION_SPI 1u
#define FUNCTION_I2C 3u
#define FUNCTION_SIO 5u

// Every interrupt off, and back as it was: all have one priority, so no handler of the program comes in between
static inline u32 rp2_mask(void)
{
    u32 before;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(before) : : "memory");
    return before;
}

static inline void rp2_unmask(u32 before)
{
    __asm__ volatile("msr primask, %0" : : "r"(before) : "memory");
}

static inline void rp2_enable_irq(u32 irq)
{
    REG(NVIC_ISER) = 1u << irq;
}

static inline void rp2_disable_irq(u32 irq)
{
    REG(NVIC_ICER) = 1u << irq;
}

// The interrupt pending, as if its peripheral had asked
static inline void rp2_pend_irq(u32 irq)
{
    REG(NVIC_ISPR) = 1u << irq;
}

static inline void rp2_hold_in_reset(u32 blocks)
{
    REG(RESETS_RESET + ALIAS_SET) = blocks;
}

// Through a reset and out of it again: the block starts afresh, its FIFOs empty
static inline void rp2_reset(u32 blocks)
{
    REG(RESETS_RESET + ALIAS_SET) = blocks;
    REG(RESETS_RESET + ALIAS_CLEAR) = blocks;
    while ((REG(RESETS_RESET_DONE) & blocks) != blocks)
    {
    }
}

// The pin given to a function: its input on, its output not disabled, its pull-up on or no pull
static inline void rp2_connect(chipsharp_i32 pin, u32 function, u32 pull_up)
{
    u32 pad = REG(PADS_BANK0_GPIO(pin)) & ~(PAD_OUTPUT_DISABLE | PAD_PULL_DOWN | PAD_PULL_UP);
    REG(PADS_BANK0_GPIO(pin)) = pad | PAD_INPUT_ENABLE | (pull_up ? PAD_PULL_UP : 0u);
    REG(IO_BANK0_GPIO_CTRL(pin)) = function;
}

// The pin an input of SIO's with no pull, as Pin.Input leaves it
static inline void rp2_release(chipsharp_i32 pin)
{
    REG(SIO_GPIO_OE_CLR) = 1u << pin;
    rp2_connect(pin, FUNCTION_SIO, 0);
}

__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

#endif
