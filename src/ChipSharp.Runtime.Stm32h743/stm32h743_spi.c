// ChipSharp runtime for the STM32H743: ChipSharp.Hardware.Spi, the chip's SPI1 as bus 0, SCK on PB3 (pin 19), TX (MOSI)
// on PD7 (55), RX (MISO) on PB4 (20), and its SPI4 as bus 1, SCK on PE12 (76), TX on PE14 (78), RX on PE13 (77), all on
// alternate function 5 (DS12110 Table 10), either of TX and RX -1 for none (a 74HC595 sends nothing back, nor does an
// LCD). As controller, 8 bits a word, most significant bit first; modes 0 to 3; at the bus's kernel clock, 100 MHz,
// / 2, 4, ..., 256 (CFG1's MBR: 50 MHz, SPI4's most and below SPI1's, DS12110 Table 195 (rev V; Table 96, rev Y), to
// 390625 Hz), the fastest at or below the frequency asked for. SPI1's kernel clock is pll1_q_ck and SPI4's rcc_pclk2,
// both 100 MHz (RCC_D2CCIP1R's SPI123SEL and SPI45SEL at their reset values: stm32h743_chip.h). A chip select is the
// program's own pin: the controller's SS is managed in software (CFG2's SSM, with CR1's SSI high, so that it never sees
// a mode fault), so PA4 and PE11, the NSS pins, stay the program's. PB3 and PB4 are JTAG's JTDO and NJTRST after reset:
// bus 0 takes them (SWD, on PA13 and PA14, goes on working).
//
// The controller is the H7's own SPI (RM0433 50), not the Blue Pill's: set up in CFG1 (MBR, DSIZE 7 for 8 bits, FTHLV 0
// for a packet of one frame, CRCSIZE kept at its reset value 7: ES0392 2.22.5) and CFG2 (MASTER, CPOL, CPHA, SSM; COMM 00,
// full duplex; AFCNTR, so that SCK and TX stay driven at their idle levels while the SPI is off, as ES0392 2.22.6
// describes it), both written only while SPE is 0 (HAL's stm32h7xx_ll_spi.h says so of each field; RM0433's own
// rule NOT CONFIRMED, as it could not be read). It runs a transfer of TSIZE frames (CR2, 16 bits): TSIZE written with SPE
// 0 (the order of HAL_SPI_TransmitReceive; RM0433's rule NOT CONFIRMED), SPE, then CSTART; then each byte goes into the
// TX FIFO while it has room (TXP) and comes back from the RX FIFO (RXP), a byte at a time (an 8-bit access of TXDR and
// RXDR: a 32-bit one would pack four frames), never more than 4 bytes sent ahead of those back, so that the RX FIFO
// never overflows (SPI1's FIFO holds 16 bytes and SPI4's 8: NOT CONFIRMED, and 4 is below either); then EOT, once the
// last bit is sampled; EOT and TXTF cleared (IFCR), and SPE 0 again (HAL's SPI_CloseTransfer). A transfer of more than
// 65535 bytes is several of these in a row. A transfer returns once the last bit has gone, so the program's chip select
// may go up at once. No interrupts (IER 0, so ES0392 2.22.4's while the SPI is off cannot come).
//
// Errata (ES0392 Rev 16). 2.22.2: CSTART set within an SCK period of EOT may stall the controller; turning the SPI off
// and on again after each EOT is its first workaround, which every transfer does. 2.22.6: turning the SPI off at once
// after EOT may cut the last SCK pulse short when the APB's clock is much faster than SCK; so an SCK period passes first,
// counted as reads of SR (each takes at least one cycle of the APB's 100 MHz, a kernel clock's time: as many reads as
// MBR's divider). 2.22.5: CRCSIZE stays 7 (CRC off, TSIZE above 0).
//
// SCK and TX are alternate-function push-pull outputs at very high speed (DS12110 Table 195's conditions, OSPEEDR 11),
// RX an input; none has a pull. The SPI is set up before its pins are given to it, so that SCK goes straight to its
// idle level (AFCNTR).

#include "stm32h743_chip.h"

#define BUS_COUNT 2
#define FREQUENCY_MIN 390625      // 100 MHz / 256
#define FREQUENCY_MAX 50000000    // 100 MHz / 2
#define NO_PIN (-1)
#define AF_SPI 5u                 // SPI1's and SPI4's pins' alternate function (DS12110 Table 10)
#define TSIZE_MAX 0xffffu         // CR2's TSIZE, 16 bits (0 is a transfer without end: never written)
#define AHEAD 4u                  // the most bytes sent and not yet back

// A register of a bus by its name in SPI1's (SPI4's are the same, 0x400 above: CMSIS's SPI_TypeDef), and TXDR and RXDR
// a byte at a time
#define SPI_OFFSET(name) ((u32)(SPI1_##name##_ADDRESS - SPI1_CR1_ADDRESS))
#define SPI_REG(base, name) (*(volatile u32 *)((base) + SPI_OFFSET(name)))
#define SPI_BYTE(base, name) (*(volatile u8 *)((base) + SPI_OFFSET(name)))

// CR1 while the SPI is off: SSI high, the controller's own SS inactive (SSM)
#define CR1_OFF SPI1_CR1_SSI_MASK

// Every flag of IFCR
#define CLEAR_ALL (SPI1_IFCR_EOTC_MASK | SPI1_IFCR_TXTFC_MASK | SPI1_IFCR_UDRC_MASK | SPI1_IFCR_OVRC_MASK \
    | SPI1_IFCR_CRCEC_MASK | SPI1_IFCR_TIFREC_MASK | SPI1_IFCR_MODFC_MASK | SPI1_IFCR_TSERFC_MASK | SPI1_IFCR_SUSPC_MASK)

struct bus
{
    u32 base;                 // its CR1's address
    u32 enable;               // its clock's bit in RCC_APB2ENR
    u32 kernel_hz;
    chipsharp_i32 sck, tx, rx;
    const char *wrong_sck;    // the failures of a pin that is not the bus's
    const char *wrong_tx;
    const char *wrong_rx;
};

static const struct bus buses[BUS_COUNT] =
{
    {
        (u32)SPI1_CR1_ADDRESS, RCC_APB2ENR_SPI1EN_MASK, STM32_SPI1_KERNEL_HZ,
        STM32H743VI_PIN_PB3, STM32H743VI_PIN_PD7, STM32H743VI_PIN_PB4,
        "System.ArgumentException: Pin {0} is not the SCK pin of SPI0: on the STM32H743VI it is pin 19 (PB3). "
            "(Parameter 'sck')",
        "System.ArgumentException: Pin {0} is not the TX pin of SPI0: on the STM32H743VI it is pin 55 (PD7, MOSI), or -1 "
            "for none. (Parameter 'tx')",
        "System.ArgumentException: Pin {0} is not the RX pin of SPI0: on the STM32H743VI it is pin 20 (PB4, MISO), or -1 "
            "for none. (Parameter 'rx')",
    },
    {
        (u32)SPI4_CR1_ADDRESS, RCC_APB2ENR_SPI4EN_MASK, STM32_SPI4_KERNEL_HZ,
        STM32H743VI_PIN_PE12, STM32H743VI_PIN_PE14, STM32H743VI_PIN_PE13,
        "System.ArgumentException: Pin {0} is not the SCK pin of SPI1: on the STM32H743VI it is pin 76 (PE12). "
            "(Parameter 'sck')",
        "System.ArgumentException: Pin {0} is not the TX pin of SPI1: on the STM32H743VI it is pin 78 (PE14, MOSI), or -1 "
            "for none. (Parameter 'tx')",
        "System.ArgumentException: Pin {0} is not the RX pin of SPI1: on the STM32H743VI it is pin 77 (PE13, MISO), or -1 "
            "for none. (Parameter 'rx')",
    },
};

// The kernel clocks of an SCK period (MBR's divider, 2 to 256) once a bus is open, else 0
static u32 divider_of[BUS_COUNT];

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the STM32H743VI has bus 0 "
            "(SPI1: SCK 19, PB3; TX 55, PD7; RX 20, PB4) and bus 1 (SPI4: SCK 76, PE12; TX 78, PE14; RX 77, PE13). "
            "(Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (divider_of[bus] == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI{0} is not open: call Spi.Open({0}, {1}, {2}, "
            "{3}, frequency, mode) first.", bus, buses[bus].sck, buses[bus].tx, buses[bus].rx);
    }
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 hertz, chipsharp_i32 mode)
{
    check_bus(bus);
    const struct bus *b = &buses[bus];
    if (sck != b->sck)
    {
        chipsharp_hardware_failure(b->wrong_sck, sck, 0, 0, 0);
    }

    if (tx != b->tx && tx != NO_PIN)
    {
        chipsharp_hardware_failure(b->wrong_tx, tx, 0, 0, 0);
    }

    if (rx != b->rx && rx != NO_PIN)
    {
        chipsharp_hardware_failure(b->wrong_rx, rx, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the STM32H743VI makes: it "
            "makes 100 MHz / 2 to 256, 50 MHz to 390625 Hz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // MBR: the kernel clock / 2^(MBR + 1), the first at or below the frequency, from MBR 0 (50 MHz) on
    u32 rate = 0;
    while (rate < 7u && (b->kernel_hz >> (rate + 1u)) > (u32)hertz)
    {
        rate++;
    }

    // the bus's clock on, and read back: on before its registers are written
    u32 mask = armv7m_mask();
    RCC_APB2ENR |= b->enable;
    armv7m_unmask(mask);
    (void)RCC_APB2ENR;

    // SPE 0 (it is between transfers too), then SSI, CFG1 and CFG2 (HAL_SPI_Init's order), no interrupts, no flags
    u32 base = b->base;
    SPI_REG(base, CR1) = 0;
    SPI_REG(base, CR1) = CR1_OFF;
    SPI_REG(base, IER) = 0;
    SPI_REG(base, CFG1) = SPI1_CFG1_MBR(rate) | SPI1_CFG1_CRCSIZE(7u) | SPI1_CFG1_DSIZE(7u);
    SPI_REG(base, CFG2) = SPI1_CFG2_AFCNTR_MASK | SPI1_CFG2_SSM_MASK | SPI1_CFG2_MASTER_MASK
        | ((mode & 2) != 0 ? SPI1_CFG2_CPOL_MASK : 0u) | ((mode & 1) != 0 ? SPI1_CFG2_CPHA_MASK : 0u);
    SPI_REG(base, IFCR) = CLEAR_ALL;

    stm32_alternate(b->sck, AF_SPI, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);
    if (tx != NO_PIN)
    {
        stm32_alternate(b->tx, AF_SPI, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);
    }

    if (rx != NO_PIN)
    {
        stm32_alternate(b->rx, AF_SPI, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);
    }

    divider_of[bus] = 2u << rate;
}

// One transfer of size bytes (1 to TSIZE_MAX) each way: out's (zeros when it is null) sent, what comes back put in in
// (dropped when it is null), as the header says.
static void transfer_piece(u32 base, u32 divider, const u8 *out, u8 *in, u32 size)
{
    // TSIZE while SPE is 0, then SPE, then CSTART (which the SVD calls read-only: it is set by software and cleared by
    // the SPI at EOT, as HAL's SET_BIT of it has it)
    SPI_REG(base, CR2) = SPI1_CR2_TSIZE(size);
    SPI_REG(base, CR1) = CR1_OFF | SPI1_CR1_SPE_MASK;
    SPI_REG(base, CR1) = CR1_OFF | SPI1_CR1_SPE_MASK | SPI1_CR1_CSTART_MASK;
    u32 sent = 0;
    u32 received = 0;
    while (received < size)
    {
        u32 status = SPI_REG(base, SR);
        if (sent < size && sent - received < AHEAD && (status & SPI1_SR_TXP_MASK) != 0)
        {
            SPI_BYTE(base, TXDR) = out != 0 ? out[sent] : 0u;
            sent++;
        }

        if ((status & SPI1_SR_RXP_MASK) != 0)
        {
            u8 value = SPI_BYTE(base, RXDR);
            if (in != 0)
            {
                in[received] = value; // out[received] has gone: out and in may be one span
            }

            received++;
        }
    }

    while ((SPI_REG(base, SR) & SPI1_SR_EOT_MASK) == 0)
    {
    }

    // ES0392 2.22.6: an SCK period before the SPI is turned off
    for (u32 i = 0; i < divider; i++)
    {
        (void)SPI_REG(base, SR);
    }

    SPI_REG(base, IFCR) = CLEAR_ALL;
    SPI_REG(base, CR1) = CR1_OFF; // SPE 0 (ES0392 2.22.2: off and on again between transfers)
}

// count bytes each way, in transfers of at most TSIZE_MAX; none, nothing.
static void transfer(chipsharp_i32 bus, const u8 *out, u8 *in, chipsharp_i32 count)
{
    u32 total = count > 0 ? (u32)count : 0u;
    for (u32 done = 0; done < total;)
    {
        u32 size = total - done > TSIZE_MAX ? TSIZE_MAX : total - done;
        transfer_piece(buses[bus].base, divider_of[bus], out != 0 ? out + done : 0, in != 0 ? in + done : 0, size);
        done += size;
    }
}

void ChipSharp_Runtime_SpiWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    transfer(bus, data, 0, count);
}

void ChipSharp_Runtime_SpiRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    transfer(bus, 0, data, count);
}

void ChipSharp_Runtime_SpiTransfer(chipsharp_i32 bus, const chipsharp_u8 *write, chipsharp_i32 write_count,
    chipsharp_u8 *read, chipsharp_i32 read_count)
{
    check_open(bus);
    if (write_count != read_count)
    {
        chipsharp_hardware_failure("System.ArgumentException: Spi.Transfer receives a byte for each byte it sends: it "
            "sends {0} and has room for {1}. Give it spans of the same length. (Parameter 'read')", write_count,
            read_count, 0, 0);
    }

    transfer(bus, write, read, write_count);
}
