// ChipSharp runtime for the STM32F411CE: ChipSharp.Hardware.I2c, the chip's I2C1 as bus 0, the controller, SDA on PB7
// (pin 23) and SCL on PB6 (pin 22), their AF4 (DS10314 Table 9; PB9 and PB8 are I2C1's too, not used). The pins are
// alternate-function open-drain outputs, and the chip's pull-ups are left off (40 kilohms, DS10314 Table 53: too weak
// for a bus): the bus needs its pull-up resistors (an I2C module's, most have them).
//
//   ChipSharp_Runtime_I2cOpen    the bus at the nearest clock at or below the one asked for: in standard mode, up to
//                                100 kHz, 48 MHz / (2 * CCR) (5861 Hz at the least, CCR's 12 bits; 100 kHz exactly);
//                                above 100 kHz in fast mode, 48 MHz / (3 * CCR) (DUTY 0: low twice as long as high), up
//                                to 400 kHz (exactly: RM0383 18.6.8)
//   ChipSharp_Runtime_I2cWrite   the bytes to an address, a stop after them or not (then the next transfer starts with a
//                                repeated start: I2c.WriteRead)
//   ChipSharp_Runtime_I2cRead    bytes from an address, then the stop
//
// The controller is ST's I2C of the STM32F1 (RM0383 18; RM0008 26), so the transfers are the Blue Pill's
// (stm32f103_i2c.c), register for register, as RM0383 18.3.3 has them (the controller transmitter and receiver): FREQ
// the bus clock's MHz (PCLK1, 48 MHz; 2 to 50, RM0383 18.6.2), CCR's CCR and F/S, TRISE (RM0383 18.6.9: the most rise
// time in PCLK1's periods + 1, FREQ + 1 for standard mode's 1000 ns, FREQ * 300 ns + 1 for fast mode's 300 ns), then
// PE; each transfer polls the events, the start (SB), the address (ADDR, or AF when nothing answers), each byte (TxE,
// BTF; RxNE), and the end of a read, whose last byte the controller must be told not to acknowledge before it comes (ACK
// off before the address's ADDR is cleared for one byte, with POS for two, at BTF of the last three for more). A
// transfer gives up, 0, when nothing answers its address, a device refuses a byte, or the bus does not move for 1 ms and
// 50 of its clock's periods (a device holds the clock low): the controller is then reset (SWRST) and set up again, the
// bus free for the next one.
//
// The bus's reset also frees a bus a device holds (it was reset in the middle of a byte and pulls SDA low), the bus
// recovery the Blue Pill's runtime does: with the controller off, both pins plain open-drain outputs that go high, SDA
// low, SCL low, SCL high, SDA high (a stop on the wire, each step waited for at most 100 microseconds), then the pins
// the controller's again and SWRST.

#include "stm32f411_chip.h"

#define FREQUENCY_MIN 5861
#define FREQUENCY_MAX 400000
#define STANDARD_MAX 100000u

#define SDA_PIN STM32F411CE_PIN_PB7
#define SCL_PIN STM32F411CE_PIN_PB6

// OAR1's bit 14, which ST's manual says software must keep at 1 (RM0383 18.6.3)
#define OAR1_KEPT 0x4000u

// What wait returns: the events of its mask, or REFUSED (AF), or TIME_UP
#define REFUSED 0x10000u
#define TIME_UP 0u

static u8 open;
static u8 continuing; // the transfer before was a write without a stop: this one starts with a repeated start
static u32 clock_setting; // CCR: CCR, and F/S for fast mode
static u32 rise_setting;  // TRISE
static u32 limit;         // the most microseconds an event may take: 1 ms and 50 of the bus clock's periods

static void check_number(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the STM32F411CE has bus 0 (SDA "
            "23, PB7; SCL 22, PB6). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

// Both pins the controller's: AF4, open-drain, at medium speed.
static void pins_to_controller(void)
{
    stm32_alternate(SDA_PIN, STM32F411_AF_I2C1, 1, STM32_SPEED_MEDIUM);
    stm32_alternate(SCL_PIN, STM32F411_AF_I2C1, 1, STM32_SPEED_MEDIUM);
}

// Both pins plain open-drain outputs, let go (high) first.
static void pins_to_gpio(void)
{
    u32 mask = armv7m_mask();
    STM32_BSRR(SDA_PIN) = STM32_MASK(SDA_PIN) | STM32_MASK(SCL_PIN); // the same port, B
    STM32_OTYPER(SDA_PIN) |= STM32_MASK(SDA_PIN) | STM32_MASK(SCL_PIN);
    u32 both = (3u << (2u * STM32_BIT(SDA_PIN))) | (3u << (2u * STM32_BIT(SCL_PIN)));
    STM32_MODER(SDA_PIN) = (STM32_MODER(SDA_PIN) & ~both) | (STM32_MODE_OUTPUT << (2u * STM32_BIT(SDA_PIN)))
        | (STM32_MODE_OUTPUT << (2u * STM32_BIT(SCL_PIN)));
    armv7m_unmask(mask);
}

// A pin driven (low) or let go (high), as a plain open-drain output, then waited for to read so, 100 us at most.
static void drive(chipsharp_i32 pin, u32 high)
{
    STM32_BSRR(pin) = high != 0 ? STM32_MASK(pin) : STM32_RESET(pin);
    u64 from = armv7m_microseconds();
    while (((STM32_IDR(pin) & STM32_MASK(pin)) != 0) != (high != 0) && armv7m_microseconds() - from < 100u)
    {
    }
}

// The controller set up (again) at the clock Open chose: FREQ, CCR, TRISE, then on.
static void set_up(void)
{
    I2C1_CR1 = 0;
    I2C1_CR2 = I2C1_CR2_FREQ(STM32_PCLK1_HZ / 1000000u);
    I2C1_CCR = clock_setting;
    I2C1_TRISE = rise_setting;
    I2C1_OAR1 = OAR1_KEPT;
    I2C1_CR1 = I2C1_CR1_PE_MASK;
}

// The controller starts again, its bus free: a device held the clock low, the bus would not come free, or BUSY stayed
// set (the bus recovery above).
static void reset_bus(void)
{
    I2C1_CR1 = 0;
    pins_to_gpio();
    drive(SDA_PIN, 1);
    drive(SCL_PIN, 1);
    drive(SDA_PIN, 0);
    drive(SCL_PIN, 0);
    drive(SCL_PIN, 1);
    drive(SDA_PIN, 1);
    pins_to_controller();
    I2C1_CR1 = I2C1_CR1_SWRST_MASK;
    I2C1_CR1 = 0;
    set_up();
    continuing = 0;
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 hertz)
{
    check_number(bus);
    if (sda != SDA_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SDA: on the STM32F411CE it is pin 23 "
            "(PB7). (Parameter 'sda')", sda, 0, 0, 0);
    }

    if (scl != SCL_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SCL: on the STM32F411CE it is pin 22 "
            "(PB6). (Parameter 'scl')", scl, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C0 makes 5861 Hz to 400 kHz, not {0} Hz. "
            "(Parameter 'frequency')", hertz, 0, 0, 0);
    }

    u32 f = (u32)hertz;
    u32 mhz = STM32_PCLK1_HZ / 1000000u;
    clock_setting = f <= STANDARD_MAX
        ? (STM32_PCLK1_HZ + 2u * f - 1u) / (2u * f)                              // CCR 240 to 4095
        : ((STM32_PCLK1_HZ + 3u * f - 1u) / (3u * f)) | I2C1_CCR_F_S_MASK;       // CCR 40 to 160, DUTY 0
    rise_setting = f <= STANDARD_MAX ? mhz + 1u : mhz * 300u / 1000u + 1u;      // 1000 ns, 300 ns of rise
    limit = 1000u + 50000000u / f;

    stm32_clock_on(&RCC_APB1ENR, RCC_APB1ENR_I2C1EN_MASK);
    open = 1;
    reset_bus();
}

static void check_bus(chipsharp_i32 bus, chipsharp_i32 address)
{
    check_number(bus);
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C0 is not open: call I2c.Open(0, 23, 22, "
            "frequency) first.", 0, 0, 0, 0);
    }

    if (address < 0 || address > 0x7f)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C address {0} is not one of 7 bits (0 to 127). "
            "(Parameter 'address')", address, 0, 0, 0);
    }
}

// Whether the time since from (the base's microseconds) is past the limit.
static u32 too_long(u64 from)
{
    return armv7m_microseconds() - from > limit;
}

// Waits for one of the SR1 events of mask, or a refusal (AF, cleared: rc_w0); TIME_UP when the time runs out, the
// bus reset.
static u32 wait(u32 mask)
{
    u64 from = armv7m_microseconds();
    for (;;)
    {
        u32 status = I2C1_SR1;
        if ((status & mask) != 0)
        {
            return status & mask;
        }

        if ((status & I2C1_SR1_AF_MASK) != 0)
        {
            I2C1_SR1 = 0xffffu & ~I2C1_SR1_AF_MASK; // rc_w0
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
    I2C1_CR1 |= I2C1_CR1_STOP_MASK;
    u64 from = armv7m_microseconds();
    while ((I2C1_CR1 & I2C1_CR1_STOP_MASK) != 0 && !too_long(from))
    {
    }

    I2C1_CR1 &= ~(I2C1_CR1_POS_MASK | I2C1_CR1_ACK_MASK);
    continuing = 0;
    return result;
}

// A start (repeated when the write before kept the bus) and the address with the direction; 1 once it answered
// (ADDR, not yet cleared), 0 when it did not (the stop is made) or the time ran out.
static chipsharp_i32 begin(chipsharp_i32 address, u32 read)
{
    if (!continuing)
    {
        u64 from = armv7m_microseconds();
        while ((I2C1_SR2 & I2C1_SR2_BUSY_MASK) != 0)
        {
            if (too_long(from))
            {
                reset_bus();
                break;
            }
        }
    }

    continuing = 0;
    I2C1_CR1 |= I2C1_CR1_START_MASK;
    if (wait(I2C1_SR1_SB_MASK) == TIME_UP)
    {
        return 0;
    }

    I2C1_DR = ((u32)address << 1) | read; // after reading SR1: clears SB
    u32 answer = wait(I2C1_SR1_ADDR_MASK);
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

    (void)I2C1_SR2; // after SR1: clears ADDR
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        u32 event = wait(I2C1_SR1_TxE_MASK);
        if (event == TIME_UP)
        {
            return 0;
        }

        if (event == REFUSED)
        {
            return stop(0);
        }

        I2C1_DR = data[i];
    }

    // the last byte out (none: the address alone, I2c.Probe of a write)
    u32 done = count > 0 ? wait(I2C1_SR1_BTF_MASK) : I2C1_SR1_BTF_MASK;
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
    I2C1_CR1 = (I2C1_CR1 & ~(I2C1_CR1_POS_MASK | I2C1_CR1_ACK_MASK))
        | (count == 2 ? I2C1_CR1_POS_MASK | I2C1_CR1_ACK_MASK : count > 2 ? I2C1_CR1_ACK_MASK : 0u);
    if (!begin(address, 1))
    {
        return 0;
    }

    if (count <= 1)
    {
        // no acknowledgement for the one byte (none is asked for: one is read all the same), and the stop after it
        u32 enabled = armv7m_mask();
        (void)I2C1_SR2;
        I2C1_CR1 |= I2C1_CR1_STOP_MASK;
        armv7m_unmask(enabled);
        if (wait(I2C1_SR1_RxNE_MASK) == TIME_UP)
        {
            return 0;
        }

        u8 value = (u8)I2C1_DR;
        if (count == 1)
        {
            data[0] = value;
        }

        return stop(1);
    }

    (void)I2C1_SR2;
    if (count == 2)
    {
        I2C1_CR1 &= ~I2C1_CR1_ACK_MASK; // with POS: the second byte's
        if (wait(I2C1_SR1_BTF_MASK) == TIME_UP)
        {
            return 0;
        }

        u32 enabled = armv7m_mask();
        I2C1_CR1 |= I2C1_CR1_STOP_MASK;
        data[0] = (u8)I2C1_DR;
        data[1] = (u8)I2C1_DR;
        armv7m_unmask(enabled);
        return stop(1);
    }

    chipsharp_i32 i = 0;
    for (; i < count - 3; i++)
    {
        if (wait(I2C1_SR1_RxNE_MASK) == TIME_UP)
        {
            return 0;
        }

        data[i] = (u8)I2C1_DR;
    }

    // the last three: byte n-2 in DR and n-1 behind it (BTF); no acknowledgement for byte n, then the stop
    if (wait(I2C1_SR1_BTF_MASK) == TIME_UP)
    {
        return 0;
    }

    I2C1_CR1 &= ~I2C1_CR1_ACK_MASK;
    u32 enabled = armv7m_mask();
    data[i] = (u8)I2C1_DR;
    I2C1_CR1 |= I2C1_CR1_STOP_MASK;
    data[i + 1] = (u8)I2C1_DR;
    armv7m_unmask(enabled);
    if (wait(I2C1_SR1_RxNE_MASK) == TIME_UP)
    {
        return 0;
    }

    data[i + 2] = (u8)I2C1_DR;
    return stop(1);
}
