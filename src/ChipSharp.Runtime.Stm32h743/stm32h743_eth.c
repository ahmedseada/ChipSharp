// ChipSharp runtime for the STM32H743: its Ethernet MAC (ETH, Synopsys' Ethernet QoS core) with an RMII PHY, the driver
// src/ChipSharp.Runtime.Shared/chipsharp_eth.h asks for, under lwIP (chipsharp_lwip.c, native Ethernet B). Only a program
// that uses Ethernet or Net on a board whose file names its port has it (EthernetRuntime); the board's pins, the PHY's
// address and the DMA's memory are the defines of stm32h743_eth_board.h, which Stm32h743Runtime writes from the board's
// "ethernet" block. Sources: RM0433 Rev 8, 58 "Ethernet (ETH): media access control (MAC) with DMA controller" (the
// registers and their fields are the SVD's, stm32h743vi_registers.h), 12.3.1 (SYSCFG_PMCR's EPIS); DS12110 Table 10
// (the pins' AF11); the order of the start's steps as ST's HAL_ETH_Init and HAL_ETH_Start take them
// (stm32h7xx_hal_eth.c, BSD-3-Clause: read for the order, none of it copied).
//
// Polled, with no interrupt of its own: lwIP runs only inside the program's calls of Ethernet and Net (NO_SYS), so each
// call asks the DMA's descriptors what came and went. The DMA reaches neither the DTCM (the variables': RM0433 2.1,
// Figure 1, the DTCM is the core's and the MDMA's alone) nor may it use what the heap uses, so its four
// receive and four transmit descriptors and their buffers are in the board's SRAM3 (0x30040000, 32 KB, which the board's
// "link.heap" leaves out), at STM32H743_ETH_RAM, as ST's own lwIP article for the H74x places "all data related to
// Ethernet" in the D2 SRAM. The D-cache is off (the chip's file says why), so the CPU and the DMA see the same bytes.
// Each frame is copied in and out: lwIP's buffers stay in the variables' memory.
//
// The PHY: clause 22's registers only (IEEE 802.3 22.2.4: BMCR 0, BMSR 1, PHYID1 2, ANAR 4, ANLPAR 5), as ESP-IDF's
// generic driver reads them, so any RMII PHY of the boards' (the Nucleo-H743ZI2's on board, a LAN8720 module) works.
// Its MDIO address is the board's, or found by asking each of 0-31 for PHYID1 (an address no PHY answers reads all ones).
#include "stm32h743_chip.h"
#include "stm32h743_eth_board.h"
#include "chipsharp_eth.h"

#define DESCRIPTORS 4u    // of each direction
#define BUFFER_SIZE 1536u // a whole frame of 1518 bytes and its VLAN tag, a multiple of 4 (RM0433: RBSZ's buffer size)

// A DMA descriptor: four words (RM0433 58.10.3 and 58.10.4, normal descriptors; DMACCR.DSL 0: one after another)
typedef struct
{
    volatile u32 des0;
    volatile u32 des1;
    volatile u32 des2;
    volatile u32 des3;
} descriptor;

// The DMA's memory in SRAM3: the receive descriptors, the transmit descriptors, then the buffers
#define RX ((descriptor *)STM32H743_ETH_RAM)
#define TX (RX + DESCRIPTORS)
#define RX_BUFFER(i) ((u8 *)STM32H743_ETH_RAM + 2u * DESCRIPTORS * sizeof(descriptor) + (i) * BUFFER_SIZE)
#define TX_BUFFER(i) (RX_BUFFER(DESCRIPTORS) + (i) * BUFFER_SIZE)

// The descriptors' bits (RM0433 58.10.3, Table 516 and Table 517; 58.10.4, Table 524 and Table 525)
#define DES3_OWN (1u << 31)   // the DMA's, until it gives the descriptor back
#define TDES2_IOC (1u << 31)  // an interrupt on completion (masked: only the status is wanted)
#define TDES3_FD (1u << 29)   // the frame's first descriptor
#define TDES3_LD (1u << 28)   // and its last
#define RDES3_IOC (1u << 30)
#define RDES3_BUF1V (1u << 24) // buffer 1's address is valid
#define RDES3_FD (1u << 29)
#define RDES3_LD (1u << 28)
#define RDES3_ES (1u << 15)    // the error summary of a frame received
#define RDES3_PL 0x7fffu       // the frame's length, without its FCS (MACCR's ACS and CST strip it)

// The PHY's registers and bits (IEEE 802.3 22.2.4.1, .2, .3, .5, .6)
#define BMCR 0u
#define BMSR 1u
#define PHYID1 2u
#define ANAR 4u
#define ANLPAR 5u
#define BMCR_RESET (1u << 15)
#define BMCR_AUTONEG (1u << 12)
#define BMCR_RESTART (1u << 9)
#define BMSR_LINK (1u << 2)
#define BMSR_AUTONEG_DONE (1u << 5)
#define ABILITY_100_FULL (1u << 8)
#define ABILITY_100_HALF (1u << 7)
#define ABILITY_10_FULL (1u << 6)

// MACMDIOAR's GOC (RM0433 58.11.4): 01 write, 11 read; CR 0100: the CSR clock (HCLK, 200 MHz) / 102, MDC 1.96 MHz, under
// IEEE 802.3's 2.5 MHz
#define MDIO_WRITE 1u
#define MDIO_READ 3u
#define MDIO_CLOCK_RANGE 4u

// SYSCFG_PMCR's EPIS for RMII (RM0433 12.3.1: 100)
#define EPIS_RMII 4u

// The chip's 96-bit unique ID (RM0433 61.1), the MAC address's source
#define UID0 (*(volatile u32 *)0x1FF1E800u)
#define UID1 (*(volatile u32 *)0x1FF1E804u)
#define UID2 (*(volatile u32 *)0x1FF1E808u)

// How long a step that waits for the MAC or the PHY may take before the start gives up, in microseconds
#define RESET_US 100000u
#define MDIO_US 10000u
#define PHY_RESET_US 500000u

static u32 phy_address;  // the PHY's MDIO address, once the start found it
static u32 next_rx;      // the receive descriptor to look at next
static u32 next_tx;      // the transmit descriptor to fill next
static u32 link_mode;    // the speed and duplex MACCR has now (its FES and DM bits), so a new link changes them once
static unsigned char started;

/// Waits until (ready() is true), at most microseconds: true when it came.
static int wait_for(volatile u32 *reg, u32 mask, u32 value, u32 microseconds)
{
    u64 until = armv7m_microseconds() + microseconds;
    while ((*reg & mask) != value)
    {
        if (armv7m_microseconds() > until)
        {
            return 0;
        }
    }

    return 1;
}

/// A PHY register's value; 0xFFFF when the MDIO bus did not answer in time (as a missing PHY reads).
static u32 mdio_read(u32 address, u32 reg)
{
    if (!wait_for(&Ethernet_MAC_MACMDIOAR, Ethernet_MAC_MACMDIOAR_MB_MASK, 0, MDIO_US))
    {
        return 0xFFFFu;
    }

    Ethernet_MAC_MACMDIOAR = Ethernet_MAC_MACMDIOAR_PA(address) | Ethernet_MAC_MACMDIOAR_RDA(reg)
        | Ethernet_MAC_MACMDIOAR_CR(MDIO_CLOCK_RANGE) | Ethernet_MAC_MACMDIOAR_GOC(MDIO_READ) | Ethernet_MAC_MACMDIOAR_MB_MASK;
    if (!wait_for(&Ethernet_MAC_MACMDIOAR, Ethernet_MAC_MACMDIOAR_MB_MASK, 0, MDIO_US))
    {
        return 0xFFFFu;
    }

    return Ethernet_MAC_MACMDIODR & Ethernet_MAC_MACMDIODR_MD_MASK;
}

static void mdio_write(u32 address, u32 reg, u32 value)
{
    if (!wait_for(&Ethernet_MAC_MACMDIOAR, Ethernet_MAC_MACMDIOAR_MB_MASK, 0, MDIO_US))
    {
        return;
    }

    Ethernet_MAC_MACMDIODR = value & Ethernet_MAC_MACMDIODR_MD_MASK;
    Ethernet_MAC_MACMDIOAR = Ethernet_MAC_MACMDIOAR_PA(address) | Ethernet_MAC_MACMDIOAR_RDA(reg)
        | Ethernet_MAC_MACMDIOAR_CR(MDIO_CLOCK_RANGE) | Ethernet_MAC_MACMDIOAR_GOC(MDIO_WRITE) | Ethernet_MAC_MACMDIOAR_MB_MASK;
    wait_for(&Ethernet_MAC_MACMDIOAR, Ethernet_MAC_MACMDIOAR_MB_MASK, 0, MDIO_US);
}

/// The PHY's address: the board's, or the first of 0-31 whose PHYID1 is neither all ones nor 0. 32 when none answered.
static u32 find_phy(void)
{
    if (STM32H743_ETH_PHY_ADDRESS >= 0)
    {
        u32 id = mdio_read((u32)STM32H743_ETH_PHY_ADDRESS, PHYID1);
        return id != 0xFFFFu && id != 0 ? (u32)STM32H743_ETH_PHY_ADDRESS : 32u;
    }

    for (u32 address = 0; address < 32u; address++)
    {
        u32 id = mdio_read(address, PHYID1);
        if (id != 0xFFFFu && id != 0)
        {
            return address;
        }
    }

    return 32u;
}

/// The pins: each RMII line and MDC/MDIO on its alternate function 11 (DS12110 Table 10), at the highest speed (the
/// 50 MHz reference clock and the data on it)
static void pins(void)
{
    static const chipsharp_i32 lines[] = {
        STM32H743_ETH_MDC, STM32H743_ETH_MDIO, STM32H743_ETH_REF_CLK, STM32H743_ETH_CRS_DV, STM32H743_ETH_RXD0,
        STM32H743_ETH_RXD1, STM32H743_ETH_TX_EN, STM32H743_ETH_TXD0, STM32H743_ETH_TXD1,
    };
    for (u32 i = 0; i < sizeof lines / sizeof lines[0]; i++)
    {
        stm32_alternate(lines[i], 11u, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);
    }
}

/// The descriptors, each receive one the DMA's with its buffer, each transmit one the CPU's, and the DMA's registers
/// pointed at them (RM0433 58.9.1, steps 6-9: the lists' addresses, their lengths, the tail pointers)
static void descriptors(void)
{
    for (u32 i = 0; i < DESCRIPTORS; i++)
    {
        RX[i].des0 = (u32)RX_BUFFER(i);
        RX[i].des1 = 0;
        RX[i].des2 = 0;
        RX[i].des3 = DES3_OWN | RDES3_IOC | RDES3_BUF1V;
        TX[i].des0 = 0;
        TX[i].des1 = 0;
        TX[i].des2 = 0;
        TX[i].des3 = 0;
    }

    // the descriptors in RAM before the DMA's registers point it at them: the RAM's stores and the registers' are not
    // ordered (Normal and Device memory; the store buffer), and Arm asks for a DMB before a DMA is started (AN321, 4.18;
    // docs/hardware/registers.md)
    __asm__ volatile("dmb 0xf" ::: "memory");
    next_rx = 0;
    next_tx = 0;
    Ethernet_DMA_DMACTxDLAR = (u32)TX;
    Ethernet_DMA_DMACTxRLR = Ethernet_DMA_DMACTxRLR_TDRL(DESCRIPTORS - 1u);
    Ethernet_DMA_DMACTxDTPR = (u32)TX; // nothing to send: the tail is the head
    Ethernet_DMA_DMACRxDLAR = (u32)RX;
    Ethernet_DMA_DMACRxRLR = Ethernet_DMA_DMACRxRLR_RDRL(DESCRIPTORS - 1u);
    // the receive tail past the ring's last descriptor: the DMA never stops at it, and goes by each descriptor's OWN
    Ethernet_DMA_DMACRxDTPR = (u32)(RX + DESCRIPTORS);
}

chipsharp_i32 chipsharp_eth_start(chipsharp_u8 *mac)
{
    chipsharp_eth_stop();

    // RMII, then the MAC's three clocks, as HAL_ETH_Init has them before the MAC's software reset
    SYSCFG_PMCR = (SYSCFG_PMCR & ~SYSCFG_PMCR_EPIS_MASK) | SYSCFG_PMCR_EPIS(EPIS_RMII);
    RCC_AHB1ENR |= RCC_AHB1ENR_ETH1MACEN_MASK | RCC_AHB1ENR_ETH1TXEN_MASK | RCC_AHB1ENR_ETH1RXEN_MASK;
    (void)RCC_AHB1ENR;
    // SRAM3's clock, where the descriptors are (on with SRAM1 and SRAM2 for the heap; again here, for a program with none)
    RCC_AHB2ENR |= RCC_AHB2ENR_SRAM3EN_MASK;
    (void)RCC_AHB2ENR;
    pins();

    // the software reset, which needs the PHY's 50 MHz reference clock: without it (no PHY, no module) it never ends
    Ethernet_DMA_DMAMR |= Ethernet_DMA_DMAMR_SWR_MASK;
    if (!wait_for(&Ethernet_DMA_DMAMR, Ethernet_DMA_DMAMR_SWR_MASK, 0, RESET_US))
    {
        return 0;
    }

    phy_address = find_phy();
    if (phy_address >= 32u)
    {
        return 0;
    }

    // the PHY reset, then autonegotiation of every mode it has (its ANAR as it comes out of reset)
    mdio_write(phy_address, BMCR, BMCR_RESET);
    u64 until = armv7m_microseconds() + PHY_RESET_US;
    while ((mdio_read(phy_address, BMCR) & BMCR_RESET) != 0 && armv7m_microseconds() < until)
    {
    }

    mdio_write(phy_address, BMCR, BMCR_AUTONEG | BMCR_RESTART);

    // the MAC address: a locally administered unicast one (the first byte's bits 1 and 0: 1 and 0) from the unique ID
    u32 hash = UID0 ^ (UID1 * 2654435761u) ^ (UID2 * 40503u);
    u32 more = UID1 ^ (UID2 >> 7) ^ (UID0 << 9);
    mac[0] = 0x02u;
    mac[1] = (chipsharp_u8)(more >> 8);
    mac[2] = (chipsharp_u8)(hash >> 24);
    mac[3] = (chipsharp_u8)(hash >> 16);
    mac[4] = (chipsharp_u8)(hash >> 8);
    mac[5] = (chipsharp_u8)hash;
    Ethernet_MAC_MACA0HR = (u32)mac[4] | (u32)mac[5] << 8;
    Ethernet_MAC_MACA0LR = (u32)mac[0] | (u32)mac[1] << 8 | (u32)mac[2] << 16 | (u32)mac[3] << 24;

    // the bus: address-aligned beats (RM0433 58.11.2, DMASBMR.AAL); the queues store and forward whole frames (MTLTxQOMR
    // TSF, the queue on; MTLRxQOMR RSF)
    Ethernet_DMA_DMASBMR |= Ethernet_DMA_DMASBMR_AAL_MASK;
    Ethernet_MTL_MTLTxQOMR = (Ethernet_MTL_MTLTxQOMR & ~Ethernet_MTL_MTLTxQOMR_TXQEN_MASK) | Ethernet_MTL_MTLTxQOMR_TSF_MASK
        | Ethernet_MTL_MTLTxQOMR_TXQEN(2u);
    Ethernet_MTL_MTLRxQOMR |= Ethernet_MTL_MTLRxQOMR_RSF_MASK;
    // the DMA's bursts of 32 beats, a receive buffer's size; the frames' FCS and padding stripped as they come (MACCR
    // ACS and CST), 10 Mbit/s half duplex until a link says otherwise
    Ethernet_DMA_DMACCR = 0;
    Ethernet_DMA_DMACTxCR = Ethernet_DMA_DMACTxCR_TXPBL(32u);
    Ethernet_DMA_DMACRxCR = Ethernet_DMA_DMACRxCR_RXPBL(32u) | Ethernet_DMA_DMACRxCR_RBSZ(BUFFER_SIZE);
    Ethernet_MAC_MACCR = Ethernet_MAC_MACCR_ACS_MASK | Ethernet_MAC_MACCR_CST_MASK;
    link_mode = 0;
    Ethernet_MAC_MACPFR = 0; // the frames to this address and to every one (broadcast), as DHCP and ARP need
    descriptors();

    // start (RM0433 58.9.2): the DMA's transmit and receive, then the MAC's
    Ethernet_DMA_DMACSR = ~0u;
    Ethernet_DMA_DMACTxCR |= Ethernet_DMA_DMACTxCR_ST_MASK;
    Ethernet_DMA_DMACRxCR |= Ethernet_DMA_DMACRxCR_SR_MASK;
    Ethernet_MAC_MACCR |= Ethernet_MAC_MACCR_TE_MASK | Ethernet_MAC_MACCR_RE_MASK;
    started = 1;
    return 1;
}

void chipsharp_eth_stop(void)
{
    if (!started)
    {
        return;
    }

    // stop (RM0433 58.9.3): the DMA's transmit, the MAC's receive and transmit, the DMA's receive
    Ethernet_DMA_DMACTxCR &= ~Ethernet_DMA_DMACTxCR_ST_MASK;
    Ethernet_MAC_MACCR &= ~(Ethernet_MAC_MACCR_RE_MASK | Ethernet_MAC_MACCR_TE_MASK);
    Ethernet_DMA_DMACRxCR &= ~Ethernet_DMA_DMACRxCR_SR_MASK;
    started = 0;
}

chipsharp_i32 chipsharp_eth_link_up(void)
{
    if (!started)
    {
        return 0;
    }

    // BMSR's link bit latches a loss until it is read: the second read is now's (IEEE 802.3 22.2.4.2.13)
    (void)mdio_read(phy_address, BMSR);
    u32 status = mdio_read(phy_address, BMSR);
    if (status == 0xFFFFu || (status & BMSR_LINK) == 0 || (status & BMSR_AUTONEG_DONE) == 0)
    {
        return 0;
    }

    // the link's mode: the best both ends offered (ANAR and ANLPAR, 28B.3's priority), into MACCR's FES and DM
    u32 common = mdio_read(phy_address, ANAR) & mdio_read(phy_address, ANLPAR);
    u32 mode = (common & ABILITY_100_FULL) != 0 ? Ethernet_MAC_MACCR_FES_MASK | Ethernet_MAC_MACCR_DM_MASK
        : (common & ABILITY_100_HALF) != 0 ? Ethernet_MAC_MACCR_FES_MASK
        : (common & ABILITY_10_FULL) != 0 ? Ethernet_MAC_MACCR_DM_MASK
        : 0u;
    if (mode != link_mode)
    {
        Ethernet_MAC_MACCR = (Ethernet_MAC_MACCR & ~(Ethernet_MAC_MACCR_FES_MASK | Ethernet_MAC_MACCR_DM_MASK)) | mode;
        link_mode = mode;
    }

    return 1;
}

chipsharp_i32 chipsharp_eth_send(const chipsharp_u8 *frame, chipsharp_i32 count)
{
    descriptor *d = &TX[next_tx];
    if (!started || count <= 0 || (u32)count > BUFFER_SIZE || (d->des3 & DES3_OWN) != 0)
    {
        return 0;
    }

    u8 *buffer = TX_BUFFER(next_tx);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        buffer[i] = frame[i];
    }

    // one buffer, the whole frame: its length in TDES2's buffer 1 length and TDES3's frame length; the MAC adds the
    // padding and the FCS (TDES3's CPC 00)
    d->des0 = (u32)buffer;
    d->des1 = 0;
    d->des2 = (u32)count & 0x3fffu;
    __asm__ volatile("dsb 0xf" ::: "memory"); // the buffer and the first words written before the DMA may own it
    d->des3 = DES3_OWN | TDES3_FD | TDES3_LD | ((u32)count & 0x7fffu);
    __asm__ volatile("dsb 0xf" ::: "memory");
    next_tx = (next_tx + 1u) % DESCRIPTORS;
    // the tail pointer past this descriptor: the DMA sends up to it (writing it wakes a suspended DMA)
    Ethernet_DMA_DMACTxDTPR = (u32)&TX[next_tx];
    return 1;
}

chipsharp_i32 chipsharp_eth_receive(chipsharp_u8 *frame, chipsharp_i32 capacity)
{
    if (!started)
    {
        return 0;
    }

    for (;;)
    {
        descriptor *d = &RX[next_rx];
        u32 status = d->des3;
        if ((status & DES3_OWN) != 0)
        {
            return 0; // still the DMA's: nothing more has come
        }

        // its OWN read before the frame's bytes and its other words: without the barrier the core may read the buffer
        // before the descriptor that says the DMA has finished it (DDI 0403E.e, A3.7.3; AN321, 4.18)
        __asm__ volatile("dmb 0xf" ::: "memory");

        chipsharp_i32 length = (chipsharp_i32)(status & RDES3_PL);
        int whole = (status & (RDES3_FD | RDES3_LD)) == (RDES3_FD | RDES3_LD) && (status & RDES3_ES) == 0
            && length > 0 && length <= capacity;
        if (whole)
        {
            const u8 *buffer = RX_BUFFER(next_rx);
            for (chipsharp_i32 i = 0; i < length; i++)
            {
                frame[i] = buffer[i];
            }
        }

        // the descriptor back to the DMA, its buffer's address again (the write-back took its words)
        d->des0 = (u32)RX_BUFFER(next_rx);
        d->des1 = 0;
        d->des2 = 0;
        __asm__ volatile("dsb 0xf" ::: "memory");
        d->des3 = DES3_OWN | RDES3_IOC | RDES3_BUF1V;
        __asm__ volatile("dsb 0xf" ::: "memory");
        Ethernet_DMA_DMACRxDTPR = (u32)(RX + DESCRIPTORS); // a write wakes a DMA that stopped for want of a descriptor
        next_rx = (next_rx + 1u) % DESCRIPTORS;
        if (whole)
        {
            return length;
        }
        // a frame cut over buffers, received with an error or longer than lwIP's buffer: dropped, and the next looked at
    }
}

// lwIP's random numbers (chipsharp_lwip_arch.h's LWIP_RAND: DHCP's transaction IDs, TCP's initial sequence numbers, the
// local ports, DNS's IDs and source ports) from the chip's true random number generator (RM0433 36): its kernel clock the
// HSI48 (RCC_D2CCIP2R's RNGSEL 00, its reset value), on at the first; each value once DRDY says it is new. A seed or
// clock error (SECS, CECS) is answered as RM0433 36.3.7 says, RNGEN off and on again, and the value then waited for; if
// none comes in a millisecond, the time's microseconds stand in (lwIP keeps working, its numbers then guessable)
chipsharp_u32 chipsharp_lwip_random(void)
{
    static unsigned char on;
    if (!on)
    {
        RCC_CR |= RCC_CR_RC48ON_MASK;
        wait_for(&RCC_CR, RCC_CR_RC48RDY_MASK, RCC_CR_RC48RDY_MASK, 1000u);
        RCC_AHB2ENR |= RCC_AHB2ENR_RNGEN_MASK;
        (void)RCC_AHB2ENR;
        RNG_CR = RNG_CR_RNGEN_MASK;
        on = 1;
    }

    if ((RNG_SR & (RNG_SR_SECS_MASK | RNG_SR_CECS_MASK)) != 0)
    {
        RNG_CR = 0;
        RNG_CR = RNG_CR_RNGEN_MASK;
    }

    if (!wait_for(&RNG_SR, RNG_SR_DRDY_MASK, RNG_SR_DRDY_MASK, 1000u))
    {
        return (chipsharp_u32)armv7m_microseconds();
    }

    return RNG_DR;
}

chipsharp_u32 chipsharp_eth_milliseconds(void)
{
    return (chipsharp_u32)(armv7m_microseconds() / 1000u);
}

chipsharp_i32 chipsharp_eth_can_wait(void)
{
    return armv7m_masked() ? 0 : 1;
}
