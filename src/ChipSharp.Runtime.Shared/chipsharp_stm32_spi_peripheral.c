// ChipSharp runtime for the STM32F103 and the STM32F411: ChipSharp.Hardware.SpiPeripheral, the chip as a device (a
// peripheral, "slave" in the manuals) on an SPI bus, on SPI1, the same controller in both chips. What differs between
// them (the pins, the DMA) is in stm32f103_device.h and stm32f411_device.h. Only a program that uses SpiPeripheral has
// this file (ChipSharp.Abstractions' DeviceModeRuntime).
//
//   ChipSharp_Runtime_SpiPeripheralOpen    the controller set up as a peripheral with the program's two buffers
//   ChipSharp_Runtime_SpiPeripheralRead    the transfer that waits
//   ChipSharp_Runtime_SpiPeripheralReply   what the next transfer gets
//   ChipSharp_Runtime_SpiPeripheralClose   off the bus
//
// DMA moves the bytes both ways: a byte is wanted and another comes every 8 clocks, whatever the program is doing, and
// the controller holds one of each only. The received bytes go into the program's buffer until it is full: the DMA's
// count stops it there, so the ones after it are dropped, never written. The reply's bytes go out, and then a byte of
// filler again and again.
//
// Three interrupts do the rest. The select pin's rising edge (EXTI4) ends the transfer and gets the controller ready for
// the next, and the sending DMA's says the reply has gone, and changes it to filler; both have the highest priority, as
// they have a time to keep. They run none of the program's code: the third, SPI2's, a controller ChipSharp does not use,
// is made pending, has every other event's priority and calls the program's [Interrupt(Event.SpiPeripheral)] method
// (STM32_SPI_PERIPHERAL_EVENT; a weak one that does nothing without it).
//
// How the controller behaves (RM0008 Rev 21, 25.3; RM0383 Rev 4, 20.3, the same text):
//
//   - With NSS in hardware (SSM 0) "the slave is selected when NSS is low and deselected when NSS high" (25.3.1), for as
//     many bytes as the controller of the bus sends, in all four modes. Deselected, it lets go of its data pin (DS5319
//     Table 43 and DS10314 Table 60, tdis(SO)), so that several devices can share the bus.
//   - The data register is written a byte ahead, and what is in it cannot be taken back: a reply the controller did not
//     read to its end leaves one there, so each transfer ends with a reset of the block (RCC), which takes less than a
//     microsecond.
//   - The clock: the last reply byte is with the DMA two bytes before filler is due, which is the time its interrupt has.
//     At 4 MHz that is 4 us, well more than the runtime's highest priority ever waits (the I2C target's, a microsecond or
//     two). DS5319 allows 18 MHz (Table 43), DS10314 25 MHz and more (Table 60); a transfer no longer than its reply does
//     not need the interrupt, and may go that fast.
//   - BSY is not used: ES0287 (Rev 6) 2.11.1 and 2.11.5 say it may stay high on the STM32F411's slave. The select's edge
//     says that the transfer is over, "the NSS signal is provided by the master". ES096 (Rev 15) has nothing of the
//     STM32F103's SPI as a slave but its CRC, which is off.
//
// Built and checked against a model of these registers, not yet tried on a real board.

#if __has_include("stm32f103_device.h")
#include "stm32f103_device.h"
#else
#include "stm32f411_device.h"
#endif

#define SELECT_PIN 4 // PA4, NSS, whose EXTI line is 4
#define SCK_PIN 5    // PA5
#define TX_PIN 6     // PA6, MISO: this side sends on it
#define RX_PIN 7     // PA7, MOSI
#define SELECT_LINE (1u << SELECT_PIN)

// The interrupts, the same in both chips (RM0008 Table 63, RM0383 Table 37): EXTI4, and SPI2's, for the method
#define IRQ_SELECT 10u
#define IRQ_METHOD 36u

#define DMA_MOST 65535u // its count has 16 bits
#define FILLER 0xffu

// The program's buffers, from Open to Close; received is 0 while the bus is not open
static u8 *volatile received;
static u8 *reply;
static u32 received_size;
static u32 reply_size;
static u32 control; // CR1 without SPE: the mode

static volatile u32 count;       // the transfer's bytes in received
static volatile u32 reply_count; // the reply's bytes in reply, for the next transfer
static u8 receiving;             // the DMA puts this transfer's bytes in received: no transfer waits there
static volatile u8 waits;        // a transfer is over, and waits for Read; the next one's bytes are dropped
static volatile u8 spoiled;      // the transfer began before the controller was ready: not one for the program

static u8 filler = FILLER; // in RAM, where the DMA reads it whatever the flash is doing

// The program's [Interrupt(Event.SpiPeripheral)] method takes this one's place.
__attribute__((weak)) void STM32_SPI_PERIPHERAL_EVENT(void)
{
}

static u32 all_off(void)
{
    u32 before;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(before) : : "memory");
    return before;
}

static void all_back(u32 before)
{
    __asm__ volatile("msr primask, %0" : : "r"(before) : "memory");
}

// ---- The transfers -----------------------------------------------------------------------------------------------

// A transfer is under way, or is over with its interrupt still to come.
static u32 busy(void)
{
    return (STM32_IDR(SELECT_PIN) & STM32_MASK(SELECT_PIN)) == 0 || (EXTI_PR & SELECT_LINE) != 0;
}

static void reset_controller(void)
{
    stm32_spi_dma_stop();
    RCC_APB2RSTR |= RCC_APB2RSTR_SPI1RST_MASK;
    RCC_APB2RSTR &= ~RCC_APB2RSTR_SPI1RST_MASK;
}

// The controller afresh, with the reply (or filler) to send, and the received buffer to fill when no transfer waits in
// it. A transfer that began meanwhile is spoiled. Every interrupt is off, or this is one of the highest priority.
static void get_ready(void)
{
    reset_controller();
    receiving = !waits;
    SPI1_CR1 = control;
    if (receiving)
    {
        stm32_spi_dma_receive(received, received_size);
        SPI1_CR2 = SPI1_CR2_RXDMAEN_MASK;
    }

    if (reply_count != 0)
    {
        stm32_spi_dma_send(reply, reply_count);
    }
    else
    {
        stm32_spi_dma_repeat(&filler);
    }

    SPI1_CR1 = control | SPI1_CR1_SPE_MASK;
    SPI1_CR2 |= SPI1_CR2_TXDMAEN_MASK; // the first byte goes into the data register now
    spoiled = (u8)busy();
}

// The sending DMA has given the reply's last byte.
void STM32_SPI_DMA_HANDLER(void);

void STM32_SPI_DMA_HANDLER(void)
{
    if (stm32_spi_dma_sent()) // else get_ready came first
    {
        stm32_spi_dma_repeat(&filler);
    }
}

// The select pin went high: the transfer is over. The chip's pins file calls it from EXTI4's handler, before the pin
// event, which it is not for (1) while the bus is open.
u32 stm32_select_rose(void);

u32 stm32_select_rose(void)
{
    if (received == 0)
    {
        return 0;
    }

    if ((EXTI_PR & SELECT_LINE) == 0)
    {
        return 1;
    }

    EXTI_PR = SELECT_LINE; // write 1 to clear
    u32 came = 0;
    if (receiving)
    {
        // the last byte is on its way from the controller to the buffer, a few cycles
        for (u32 turn = 0; turn < 16u && (SPI1_SR & SPI1_SR_RXNE_MASK) != 0 && stm32_spi_dma_receive_left() != 0; turn++)
        {
        }

        came = received_size - stm32_spi_dma_receive_left();
    }

    if (busy())
    {
        spoiled = 1; // the next one has begun before this one was dealt with: whose bytes they are is lost
    }

    if (came != 0 || spoiled)
    {
        reply_count = 0; // sent once
    }

    if (came != 0 && !spoiled)
    {
        count = came;
        waits = 1;
        armv7m_pend_irq(IRQ_METHOD);
    }

    get_ready();
    return 1;
}

void chipsharp_isr_irq36(void);

void chipsharp_isr_irq36(void)
{
    STM32_SPI_PERIPHERAL_EVENT();
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the " STM32_CHIP " has bus 0 (SPI1, "
            "on PA4 to PA7). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (received == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI0 is not open as a peripheral: call "
            "SpiPeripheral.Open(0, 5, 6, 7, 4, mode, received, reply) first.", 0, 0, 0, 0);
    }
}

void ChipSharp_Runtime_SpiPeripheralOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 select, chipsharp_i32 mode, chipsharp_u8 *into, chipsharp_i32 into_count, chipsharp_u8 *from,
    chipsharp_i32 from_count)
{
    check_bus(bus);
    if (sck != SCK_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the SCK pin of SPI0: " STM32_ON_CHIP " it is pin 5 "
            "(PA5). (Parameter 'sck')", sck, 0, 0, 0);
    }

    if (tx != TX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the TX pin of SPI0 as a peripheral: "
            STM32_ON_CHIP " it is pin 6 (PA6, MISO). (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != RX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the RX pin of SPI0 as a peripheral: "
            STM32_ON_CHIP " it is pin 7 (PA7, MOSI). (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (select != SELECT_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the select pin of SPI0: " STM32_ON_CHIP " it is "
            "pin 4 (PA4, NSS). (Parameter 'select')", select, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    if (into_count <= 0 || from_count <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SpiPeripheral.Open's received and reply buffers need a byte or "
            "more each: they have {0} and {1}.", into_count, from_count, 0, 0);
    }

    ChipSharp_Runtime_SpiPeripheralClose(bus); // open already: afresh
    stm32_spi_pins(sck, tx, rx, select);
    ChipSharp_Runtime_PinWatchRising(select); // its EXTI line, or the failure that says which pin has it
    u32 before = all_off();
    stm32_spi_clocks_on();
    reply = from;
    reply_size = (u32)from_count < DMA_MOST ? (u32)from_count : DMA_MOST;
    received_size = (u32)into_count < DMA_MOST ? (u32)into_count : DMA_MOST;
    control = ((mode & 2) != 0 ? SPI1_CR1_CPOL_MASK : 0u) | ((mode & 1) != 0 ? SPI1_CR1_CPHA_MASK : 0u);
    count = 0;
    reply_count = 0;
    waits = 0;
    received = into;

    ARMV7M_NVIC_IPR[IRQ_SELECT] = 0;
    ARMV7M_NVIC_IPR[STM32_IRQ_SPI_DMA] = 0;
    armv7m_enable_irq(STM32_IRQ_SPI_DMA);
    armv7m_enable_irq(IRQ_METHOD);
    get_ready();
    all_back(before);
}

chipsharp_i32 ChipSharp_Runtime_SpiPeripheralRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 size)
{
    check_open(bus);
    u32 mask = armv7m_mask(); // no handler of the program's in between
    u32 given = 0;
    if (waits)
    {
        // nothing writes into the buffer while the transfer waits
        while (given < count && (chipsharp_i32)given < size)
        {
            data[given] = received[given];
            given++;
        }

        u32 before = all_off();
        count = 0;
        waits = 0;
        if (busy())
        {
            spoiled = 1; // another is under way, whose bytes were dropped so far: lost whole
        }
        else
        {
            get_ready();
        }

        all_back(before);
    }

    armv7m_unmask(mask);
    return (chipsharp_i32)given;
}

chipsharp_i32 ChipSharp_Runtime_SpiPeripheralReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 size)
{
    check_open(bus);
    if (size < 0 || (u32)size > reply_size)
    {
        chipsharp_hardware_failure("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer "
            "SpiPeripheral.Open was given ({1} bytes). (Parameter 'data')", size, (chipsharp_i32)reply_size, 0, 0);
    }

    // between two transfers only, and never while the DMA may be sending from the buffer: a reply that has not gone yet
    // is taken back first
    u32 mask = armv7m_mask();
    u32 before = all_off();
    u32 taken = !waits && !busy();
    if (taken && reply_count != 0)
    {
        reply_count = 0;
        get_ready();
    }

    all_back(before);
    if (taken)
    {
        for (u32 i = 0; i < (u32)size; i++)
        {
            reply[i] = data[i];
        }

        before = all_off();
        taken = !waits && !busy(); // a transfer may have come while they were copied
        if (taken)
        {
            reply_count = (u32)size;
            get_ready();
            taken = !spoiled;
        }

        all_back(before);
    }

    armv7m_unmask(mask);
    return (chipsharp_i32)taken;
}

void ChipSharp_Runtime_SpiPeripheralClose(chipsharp_i32 bus)
{
    check_bus(bus);
    u32 before = all_off();
    if (received != 0)
    {
        ChipSharp_Runtime_PinUnwatch(SELECT_PIN);
        ARMV7M_NVIC_IPR[IRQ_SELECT] = (u8)ARMV7M_EVENT_PRIORITY;
        reset_controller();
        armv7m_disable_irq(STM32_IRQ_SPI_DMA);
        armv7m_disable_irq(IRQ_METHOD);
        ARMV7M_NVIC_ICPR[IRQ_METHOD >> 5] = 1u << (IRQ_METHOD & 31u);
        ChipSharp_Runtime_PinInput(SELECT_PIN);
        ChipSharp_Runtime_PinInput(SCK_PIN);
        ChipSharp_Runtime_PinInput(TX_PIN);
        ChipSharp_Runtime_PinInput(RX_PIN);
        received = 0;
    }

    all_back(before);
}
