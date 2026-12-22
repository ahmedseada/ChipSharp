// ChipSharp runtime for the STM32F411CE: what device mode (ChipSharp.Hardware's I2cTarget and SpiPeripheral) needs of
// this chip, for the two files it shares with the STM32F103, chipsharp_stm32_i2c_target.c and
// chipsharp_stm32_spi_peripheral.c: the pins, the DMA streams and the interrupts. The STM32F103's is stm32f103_device.h.
// Only a program that uses one of the two classes has these files; stm32f411_pins.c looks for this header to know it.
//
// Sections are of ST's RM0383 (Rev 4); the pins' functions DS10314's (Rev 8) Table 9.

#ifndef CHIPSHARP_STM32_DEVICE_H
#define CHIPSHARP_STM32_DEVICE_H

#include "stm32f411_chip.h"

#define STM32_CHIP "STM32F411CE"
#define STM32_ON_CHIP "on the STM32F411CE"

// The entries of the program's [Interrupt] methods, by the numbers of stm32f411ce.json's "interrupts" table
#define STM32_I2C_TARGET_EVENT chipsharp_isr_irq89
#define STM32_SPI_PERIPHERAL_EVENT chipsharp_isr_irq90

// The transmit DMA stream's interrupt (Table 37: DMA2_Stream3) and its handler in the vector table
#define STM32_IRQ_SPI_DMA STM32F411CE_IRQ_DMA2_Stream3
#define STM32_SPI_DMA_HANDLER chipsharp_isr_irq59

// I2C1's pins, open-drain, the chip's weak pull-ups off, as I2c.Open has them: the bus needs its own resistors
static inline void stm32_i2c_pins(chipsharp_i32 sda, chipsharp_i32 scl)
{
    stm32_alternate(sda, STM32F411_AF_I2C1, 1, STM32_SPEED_MEDIUM);
    stm32_alternate(scl, STM32F411_AF_I2C1, 1, STM32_SPEED_MEDIUM);
}

// SPI1's, its AF5; the select pulled up, so that nothing is selected while no controller is there
static inline void stm32_spi_pins(chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 select)
{
    stm32_alternate(select, STM32F411_AF_SPI1, 0, STM32_SPEED_LOW);
    stm32_pull(select, STM32_PULL_UP);
    stm32_alternate(sck, STM32F411_AF_SPI1, 0, STM32_SPEED_LOW);
    stm32_alternate(rx, STM32F411_AF_SPI1, 0, STM32_SPEED_LOW);
    stm32_alternate(tx, STM32F411_AF_SPI1, 0, STM32_SPEED_HIGH);
}

static inline void stm32_i2c_clock_on(void)
{
    stm32_clock_on(&RCC_APB1ENR, RCC_APB1ENR_I2C1EN_MASK);
}

static inline void stm32_spi_clocks_on(void)
{
    stm32_clock_on(&RCC_APB2ENR, RCC_APB2ENR_SPI1EN_MASK);
    stm32_clock_on(&RCC_AHB1ENR, RCC_AHB1ENR_DMA2EN_MASK);
}

// SPI1's DMA requests: DMA2's channel 3, on stream 0 to receive and stream 3 to send (Table 28), in direct mode (the
// FIFO off, as after reset), a byte a request. A stream is set up while it is off, its flags cleared (9.3.17): EN reads
// 1 until the byte under way is through.
#define SPI1_DATA_ADDRESS SPI1_DR_ADDRESS
#define STREAM0_FLAGS (DMA2_LIFCR_CTCIF0_MASK | DMA2_LIFCR_CHTIF0_MASK | DMA2_LIFCR_CTEIF0_MASK | DMA2_LIFCR_CDMEIF0_MASK \
    | DMA2_LIFCR_CFEIF0_MASK)
#define STREAM3_FLAGS (DMA2_LIFCR_CTCIF3_MASK | DMA2_LIFCR_CHTIF3_MASK | DMA2_LIFCR_CTEIF3_MASK | DMA2_LIFCR_CDMEIF3_MASK \
    | DMA2_LIFCR_CFEIF3_MASK)
#define STREAM_SPI1 (DMA2_S3CR_CHSEL(3) | DMA2_S3CR_PL(3)) // the same bits in every stream's CR

static inline void stm32_spi_dma_stop(void)
{
    DMA2_S0CR = 0;
    DMA2_S3CR = 0;
    while ((DMA2_S0CR & DMA2_S3CR_EN_MASK) != 0 || (DMA2_S3CR & DMA2_S3CR_EN_MASK) != 0)
    {
    }

    DMA2_LIFCR = STREAM0_FLAGS | STREAM3_FLAGS;
}

static inline void stm32_spi_dma_receive(u8 *to, u32 count)
{
    DMA2_S0PAR = SPI1_DATA_ADDRESS;
    DMA2_S0M0AR = (u32)to;
    DMA2_S0NDTR = count;
    DMA2_S0CR = STREAM_SPI1 | DMA2_S3CR_MINC_MASK | DMA2_S3CR_EN_MASK;
}

static inline u32 stm32_spi_dma_receive_left(void)
{
    return DMA2_S0NDTR;
}

// The bytes from an address on, then the stream's interrupt; or the one byte there, again and again
static inline void stm32_spi_dma_send(const u8 *from, u32 count)
{
    DMA2_S3PAR = SPI1_DATA_ADDRESS;
    DMA2_S3M0AR = (u32)from;
    DMA2_S3NDTR = count;
    DMA2_S3CR = STREAM_SPI1 | DMA2_S3CR_MINC_MASK | DMA2_S3CR_DIR(1) | DMA2_S3CR_TCIE_MASK | DMA2_S3CR_EN_MASK;
}

static inline void stm32_spi_dma_repeat(const u8 *byte)
{
    DMA2_S3CR = 0;
    while ((DMA2_S3CR & DMA2_S3CR_EN_MASK) != 0)
    {
    }

    DMA2_LIFCR = STREAM3_FLAGS;
    DMA2_S3PAR = SPI1_DATA_ADDRESS;
    DMA2_S3M0AR = (u32)byte;
    DMA2_S3NDTR = 16; // any number: it starts over (9.3.8)
    DMA2_S3CR = STREAM_SPI1 | DMA2_S3CR_CIRC_MASK | DMA2_S3CR_DIR(1) | DMA2_S3CR_EN_MASK;
}

static inline u32 stm32_spi_dma_sent(void)
{
    return (DMA2_LISR & DMA2_LISR_TCIF3_MASK) != 0;
}

#endif
