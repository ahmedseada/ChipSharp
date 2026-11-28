// ChipSharp runtime for the WCH CH32V003: ChipSharp.Hardware.I2c, the chip's I2C1 as bus 0, the controller, SDA on PC1
// (pin 17) and SCL on PC2 (pin 18), the pins of its default mapping (AFIO_PCFR1's I2C1_RM and I2C1REMAP1 0: DS Table
// 2-2). Its remaps put the bus on PD0 and PD1 (SWIO, the debug wire) or on PC6 and PC5 (SPI1's MOSI and SCK), so the
// runtime keeps the default. The pins are alternate-function open-drain outputs, and the chip pulls up only an input:
// the bus needs its pull-up resistors (an I2C module's, most have them).
//
//   ChipSharp_Runtime_I2cOpen    the bus at the nearest clock at or below the one asked for: in standard mode, up to
//                                100 kHz, 48 MHz / (2 * CCR) (5861 Hz at the least, CCR's 12 bits; 100 kHz exactly);
//                                above 100 kHz in fast mode, 48 MHz / (3 * CCR) (DUTY 0: low twice as long as high), up
//                                to 400 kHz (exactly)
//   ChipSharp_Runtime_I2cWrite   the bytes to an address, a stop after them or not (then the next transfer starts with a
//                                repeated start: I2c.WriteRead)
//   ChipSharp_Runtime_I2cRead    bytes from an address, then the stop
//
// The controller is the one of ST's STM32F1 and STM8 (RM 14: the same registers by other names, CTLR1 for CR1, STAR1
// for SR1, ...; no rise-time register), so the transfers follow the STM8S103's runtime (stm8s103f3_i2c.c), as WCH's
// I2C examples (EVT/EXAM/I2C) and its I2C_Init do: FREQ the bus clock's MHz (PCLK1 is HCLK, 48 MHz), CKCFGR's CCR and
// F/S, then PE; each transfer polls the events, the start (SB), the address (ADDR, or AF when nothing answers), each
// byte (TxE, BTF; RxNE), and the end of a read, whose last byte the controller must be told not to acknowledge before
// it comes (ACK off before the address's ADDR is cleared for one byte, with POS for two, at BTF of the last three for
// more). A transfer gives up, 0, when nothing answers its address, a device refuses a byte, or the bus does not move for
// 1 ms and 50 of its clock's periods (a device holds the clock low): the controller is then reset (SWRST) and set up
// again, the bus free for the next one. The times are SysTick's counts, 6 a microsecond (ch32v003_chip.h).

#include "chipsharp_hardware.h"
#include "ch32v003_chip.h"

#define PCLK_HZ 48000000u
#define FREQUENCY_MIN 5861
#define FREQUENCY_MAX 400000
#define STANDARD_MAX 100000u

#define SDA_PIN CH32V003_I2C1_SDA_PIN
#define SCL_PIN CH32V003_I2C1_SCL_PIN

// CFGLR's bits of an alternate-function open-drain output (CNF 11) at up to 10 MHz (MODE 01)
#define CFG_OPEN_DRAIN 0xdu

// OADDR1's bit 14, which WCH's I2C_Init writes 1 (I2C_AcknowledgedAddress_7bit), as ST's manuals say it must be
#define OADDR1_KEPT 0x4000u

// What wait returns: the events of its mask, or REFUSED (AF), or TIME_UP
#define REFUSED 0x10000u
#define TIME_UP 0u

static u8 open;
static u8 continuing; // the transfer before was a write without a stop: this one starts with a repeated start
static u32 clock_setting; // CKCFGR: CCR, and F/S for fast mode
static u32 limit;         // the most SysTick counts an event may take: 1 ms and 50 of the bus clock's periods

// The messages are short (16 KB of flash), .NET's exceptions all the same.
static void check_number(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the CH32V003 has bus 0 (SDA 17, "
            "PC1; SCL 18, PC2). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

// The controller set up (again) at the clock Open chose: FREQ, CKCFGR, then on.
static void set_up(void)
{
    I2C1_CTLR1 = 0;
    I2C1_CTLR2 = I2C1_CTLR2_FREQ(PCLK_HZ / 1000000u);
    I2C1_CKCFGR = clock_setting;
    I2C1_OADDR1 = OADDR1_KEPT;
    I2C1_CTLR1 = I2C1_CTLR1_PE_MASK;
}

// The controller starts again, its bus free: a device held the clock low, or the bus would not come free.
static void reset_bus(void)
{
    I2C1_CTLR1 = I2C1_CTLR1_SWRST_MASK;
    I2C1_CTLR1 = 0;
    set_up();
    continuing = 0;
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 hertz)
{
    check_number(bus);
    if (sda != SDA_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SDA: on the CH32V003 it is pin 17 "
            "(PC1). (Parameter 'sda')", sda, 0, 0, 0);
    }

    if (scl != SCL_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SCL: on the CH32V003 it is pin 18 "
            "(PC2). (Parameter 'scl')", scl, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C0 makes 5861 Hz to 400 kHz, not {0} Hz. "
            "(Parameter 'frequency')", hertz, 0, 0, 0);
    }

    u32 f = (u32)hertz;
    clock_setting = f <= STANDARD_MAX
        ? (PCLK_HZ + 2u * f - 1u) / (2u * f)                              // CCR 240 to 4095
        : ((PCLK_HZ + 3u * f - 1u) / (3u * f)) | I2C1_CKCFGR_F_S_MASK;   // CCR 40 to 160, DUTY 0
    limit = CH32_TICKS_PER_MICROSECOND * (1000u + 50000000u / f);

    u32 enabled = ch32_interrupts_off();
    RCC_APB1PCENR |= RCC_APB1PCENR_I2C1EN_MASK;
    u32 sda_shift = 4u * (SDA_PIN & 7u);
    u32 scl_shift = 4u * (SCL_PIN & 7u);
    CH32_CFGLR(SDA_PIN) = (CH32_CFGLR(SDA_PIN) & ~((0xfu << sda_shift) | (0xfu << scl_shift)))
        | (CFG_OPEN_DRAIN << sda_shift) | (CFG_OPEN_DRAIN << scl_shift); // the same port, C
    ch32_interrupts_back(enabled);
    open = 1;
    reset_bus();
}

static void check_bus(chipsharp_i32 bus, chipsharp_i32 address)
{
    check_number(bus);
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C0 is not open: call I2c.Open(0, 17, 18, "
            "frequency) first.", 0, 0, 0, 0);
    }

    if (address < 0 || address > 0x7f)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C address {0} is not one of 7 bits (0 to 127). "
            "(Parameter 'address')", address, 0, 0, 0);
    }
}

// Whether the time since from (SysTick's count) is past the limit.
static u32 too_long(u32 from)
{
    return PFIC_STK_CNTL - from > limit;
}

// Waits for one of the STAR1 events of mask, or a refusal (AF, cleared: rc_w0); TIME_UP when the time runs out, the
// bus reset.
static u32 wait(u32 mask)
{
    u32 from = PFIC_STK_CNTL;
    for (;;)
    {
        u32 status = I2C1_STAR1;
        if ((status & mask) != 0)
        {
            return status & mask;
        }

        if ((status & I2C1_STAR1_AF_MASK) != 0)
        {
            I2C1_STAR1 = 0xffffu & ~I2C1_STAR1_AF_MASK;
            return REFUSED;
        }

        if (too_long(from))
        {
            reset_bus();
            return TIME_UP;
        }
    }
}

// The stop after the last byte, and its end (STOP clears once the controller has made it).
static chipsharp_i32 stop(chipsharp_i32 result)
{
    I2C1_CTLR1 |= I2C1_CTLR1_STOP_MASK;
    u32 from = PFIC_STK_CNTL;
    while ((I2C1_CTLR1 & I2C1_CTLR1_STOP_MASK) != 0 && !too_long(from))
    {
    }

    I2C1_CTLR1 &= ~(I2C1_CTLR1_POS_MASK | I2C1_CTLR1_ACK_MASK);
    continuing = 0;
    return result;
}

// A start (repeated when the write before kept the bus) and the address with the direction; 1 once it answered
// (ADDR, not yet cleared), 0 when it did not (the stop is made) or the time ran out.
static chipsharp_i32 begin(chipsharp_i32 address, u32 read)
{
    if (!continuing)
    {
        u32 from = PFIC_STK_CNTL;
        while ((I2C1_STAR2 & I2C1_STAR2_BUSY_MASK) != 0)
        {
            if (too_long(from))
            {
                reset_bus();
                break;
            }
        }
    }

    continuing = 0;
    I2C1_CTLR1 |= I2C1_CTLR1_START_MASK;
    if (wait(I2C1_STAR1_SB_MASK) == TIME_UP)
    {
        return 0;
    }

    I2C1_DATAR = ((u32)address << 1) | read; // after reading STAR1: clears SB
    u32 answer = wait(I2C1_STAR1_ADDR_MASK);
    if (answer == TIME_UP)
    {
        return 0;
    }

    if (answer == REFUSED)
    {
        return stop(0);
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 with_stop)
{
    check_bus(bus, address);
    if (!begin(address, 0))
    {
        return 0;
    }

    (void)I2C1_STAR2; // after STAR1: clears ADDR
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        u32 event = wait(I2C1_STAR1_TxE_MASK);
        if (event == TIME_UP)
        {
            return 0;
        }

        if (event == REFUSED)
        {
            return stop(0);
        }

        I2C1_DATAR = data[i];
    }

    // the last byte out (none: the address alone, I2c.Probe of a write)
    u32 done = count > 0 ? wait(I2C1_STAR1_BTF_MASK) : I2C1_STAR1_BTF_MASK;
    if (done == TIME_UP)
    {
        return 0;
    }

    if (done == REFUSED)
    {
        return stop(0);
    }

    if (with_stop)
    {
        return stop(1);
    }

    continuing = 1;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_bus(bus, address);
    // two bytes: the controller acknowledges the first and not the second, which POS makes ACK's bit say; more: each but
    // the last
    I2C1_CTLR1 = (I2C1_CTLR1 & ~(I2C1_CTLR1_POS_MASK | I2C1_CTLR1_ACK_MASK))
        | (count == 2 ? I2C1_CTLR1_POS_MASK | I2C1_CTLR1_ACK_MASK : count > 2 ? I2C1_CTLR1_ACK_MASK : 0u);
    if (!begin(address, 1))
    {
        return 0;
    }

    if (count <= 1)
    {
        // no acknowledgement for the one byte (none is asked for: one is read all the same), and the stop after it
        u32 enabled = ch32_interrupts_off();
        (void)I2C1_STAR2;
        I2C1_CTLR1 |= I2C1_CTLR1_STOP_MASK;
        ch32_interrupts_back(enabled);
        if (wait(I2C1_STAR1_RxNE_MASK) == TIME_UP)
        {
            return 0;
        }

        u8 value = (u8)I2C1_DATAR;
        if (count == 1)
        {
            data[0] = value;
        }

        return stop(1);
    }

    (void)I2C1_STAR2;
    if (count == 2)
    {
        I2C1_CTLR1 &= ~I2C1_CTLR1_ACK_MASK; // with POS: the second byte's
        if (wait(I2C1_STAR1_BTF_MASK) == TIME_UP)
        {
            return 0;
        }

        u32 enabled = ch32_interrupts_off();
        I2C1_CTLR1 |= I2C1_CTLR1_STOP_MASK;
        data[0] = (u8)I2C1_DATAR;
        data[1] = (u8)I2C1_DATAR;
        ch32_interrupts_back(enabled);
        return stop(1);
    }

    chipsharp_i32 i = 0;
    for (; i < count - 3; i++)
    {
        if (wait(I2C1_STAR1_RxNE_MASK) == TIME_UP)
        {
            return 0;
        }

        data[i] = (u8)I2C1_DATAR;
    }

    // the last three: byte n-2 in DATAR and n-1 behind it (BTF); no acknowledgement for byte n, then the stop
    if (wait(I2C1_STAR1_BTF_MASK) == TIME_UP)
    {
        return 0;
    }

    I2C1_CTLR1 &= ~I2C1_CTLR1_ACK_MASK;
    u32 enabled = ch32_interrupts_off();
    data[i] = (u8)I2C1_DATAR;
    I2C1_CTLR1 |= I2C1_CTLR1_STOP_MASK;
    data[i + 1] = (u8)I2C1_DATAR;
    ch32_interrupts_back(enabled);
    if (wait(I2C1_STAR1_RxNE_MASK) == TIME_UP)
    {
        return 0;
    }

    data[i + 2] = (u8)I2C1_DATAR;
    return stop(1);
}
