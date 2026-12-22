// ChipSharp runtime for the STM32F103C8: what device mode (ChipSharp.Hardware's I2cTarget and SpiPeripheral) needs of
// this chip, for the two files it shares with the STM32F411, chipsharp_stm32_i2c_target.c and
// chipsharp_stm32_spi_peripheral.c: the pins, the DMA channels and the interrupts. The STM32F411's is stm32f411_device.h.
// Only a program that uses one of the two classes has these files; stm32f103_pins.c looks for this header to know it.
//
// Sections are of ST's RM0008 (Rev 21); the pins DS5319's (Rev 20) Table 5.

#ifndef CHIPSHARP_STM32_DEVICE_H
#define CHIPSHARP_STM32_DEVICE_H

#include "stm32f103_chip.h"

#define STM32_CHIP "STM32F103C8"
#define STM32_ON_CHIP "on the STM32F103C8"

// The entries of the program's [Interrupt] methods, by the numbers of stm32f103c8.json's "interrupts" table
#define STM32_I2C_TARGET_EVENT chipsharp_isr_irq46
#define STM32_SPI_PERIPHERAL_EVENT chipsharp_isr_irq47

// The transmit DMA channel's interrupt (Table 63: DMA1_Channel3) and its handler in the vector table
#define STM32_IRQ_SPI_DMA STM32F103C8_IRQ_DMA1_Channel3
#define STM32_SPI_DMA_HANDLER chipsharp_isr_irq13

// I2C1's pins, open-drain (Table 27): the chip pulls up only an input, so the bus needs its own resistors
static inline void stm32_i2c_pins(chipsharp_i32 sda, chipsharp_i32 scl)
{
    stm32_configure(sda, STM32_CFG_ALTERNATE_OPEN_DRAIN);
    stm32_configure(scl, STM32_CFG_ALTERNATE_OPEN_DRAIN);
}

// SPI1's as a slave (Table 25): the clock and the data in are inputs, the data out push-pull; the select pulled up, so
// that nothing is selected while no controller is there
static inline void stm32_spi_pins(chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 select)
{
    STM32_BSRR(select) = STM32_MASK(select);
    stm32_configure(select, STM32_CFG_PULL);
    stm32_configure(sck, STM32_CFG_FLOATING);
    stm32_configure(rx, STM32_CFG_FLOATING);
    stm32_configure(tx, STM32_CFG_ALTERNATE_FAST);
}

static inline void stm32_i2c_clock_on(void)
{
    RCC_APB1ENR |= RCC_APB1ENR_I2C1EN_MASK;
}

static inline void stm32_spi_clocks_on(void)
{
    RCC_APB2ENR |= RCC_APB2ENR_SPI1EN_MASK;
    RCC_AHBENR |= RCC_AHBENR_DMA1EN_MASK;
}

// SPI1's DMA requests: DMA1's channel 2 receives, channel 3 sends (Table 78). A channel is set up while it is off
// (13.3.3), and a write of 0 to CCR turns it off at once.
#define SPI1_DATA_ADDRESS SPI1_DR_ADDRESS

static inline void stm32_spi_dma_stop(void)
{
    DMA1_CCR2 = 0;
    DMA1_CCR3 = 0;
    DMA1_IFCR = DMA1_IFCR_CGIF2_MASK | DMA1_IFCR_CGIF3_MASK;
}

static inline void stm32_spi_dma_receive(u8 *to, u32 count)
{
    DMA1_CPAR2 = SPI1_DATA_ADDRESS;
    DMA1_CMAR2 = (u32)to;
    DMA1_CNDTR2 = count;
    DMA1_CCR2 = DMA1_CCR2_PL_MASK | DMA1_CCR2_MINC_MASK | DMA1_CCR2_EN_MASK;
}

static inline u32 stm32_spi_dma_receive_left(void)
{
    return DMA1_CNDTR2;
}

// The bytes from an address on, then the channel's interrupt; or the one byte there, again and again
static inline void stm32_spi_dma_send(const u8 *from, u32 count)
{
    DMA1_CPAR3 = SPI1_DATA_ADDRESS;
    DMA1_CMAR3 = (u32)from;
    DMA1_CNDTR3 = count;
    DMA1_CCR3 = DMA1_CCR3_PL_MASK | DMA1_CCR3_MINC_MASK | DMA1_CCR3_DIR_MASK | DMA1_CCR3_TCIE_MASK | DMA1_CCR3_EN_MASK;
}

static inline void stm32_spi_dma_repeat(const u8 *byte)
{
    DMA1_CCR3 = 0;
    DMA1_IFCR = DMA1_IFCR_CGIF3_MASK;
    DMA1_CPAR3 = SPI1_DATA_ADDRESS;
    DMA1_CMAR3 = (u32)byte;
    DMA1_CNDTR3 = 16; // any number: it starts over (13.3.3, the circular mode)
    DMA1_CCR3 = DMA1_CCR3_PL_MASK | DMA1_CCR3_CIRC_MASK | DMA1_CCR3_DIR_MASK | DMA1_CCR3_EN_MASK;
}

static inline u32 stm32_spi_dma_sent(void)
{
    return (DMA1_ISR & DMA1_ISR_TCIF3_MASK) != 0;
}

#endif
