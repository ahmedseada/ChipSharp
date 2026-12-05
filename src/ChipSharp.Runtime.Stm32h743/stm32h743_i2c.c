// ChipSharp runtime for the STM32H743: ChipSharp.Hardware.I2c, the chip's I2C1 as bus 0, the controller, SDA on PB7
// (pin 23) and SCL on PB6 (pin 22), alternate function 4 (DS12110 Table 10; PB9 and PB8 are its other pair). The pins
// are alternate-function open-drain outputs with no pull: the bus needs its pull-up resistors (an I2C module's, most
// have them). I2C1's kernel clock is rcc_pclk1, 100 MHz (RCC_D2CCIP2R's I2C123SEL at its reset value: stm32h743_chip.h),
// far above the least DS12110 Table 192 (rev V; Table 94, rev Y) asks of it: 2 MHz in standard mode, 8 MHz in fast mode
// with the analog filter on.
//
//   ChipSharp_Runtime_I2cOpen    the bus at the nearest clock at or below the one asked for, 20 kHz to 400 kHz: up to
//                                100 kHz in standard mode, above it in fast mode, TIMINGR worked out for the frequency
//                                (below; 100 kHz is 0x70F33843, 400 kHz 0x40750E22)
//   ChipSharp_Runtime_I2cWrite   the bytes to an address, a stop after them or not (then the next transfer starts with a
//                                repeated start: I2c.WriteRead); none, the address alone
//   ChipSharp_Runtime_I2cRead    bytes from an address, then the stop; none, one read and dropped (a read cannot end at
//                                its address: the device drives SDA once it has answered), as the Blue Pill's does
//
// The controller is ST's second I2C (RM0433 47; the STM32F0's, F7's and L4's too), not the Blue Pill's: it makes a whole
// transfer by itself once CR2 says what it is, the address and the direction (SADD, RD_WRN), the number of bytes (NBYTES,
// 255 at most), whether the stop follows them (AUTOEND), then START (RM0433 47, "I2C master mode"; ST's HAL does the same
// in HAL_I2C_Master_Transmit and HAL_I2C_Master_Receive, polled). Each byte written waits for TXIS, each byte read for
// RXNE. The address and every byte written are answered with an ACK or a NACK (NACKF), after which the controller makes
// the stop itself (RM0433 47's "Master transmitter"; ES0392 2.19.1 says so of the address). A read's last byte is not
// acknowledged, the controller's own doing (CR2's NACK bit, the SVD's text). A transfer with AUTOEND ends at STOPF; a
// write without it ends at TC, the controller holding SCL low until the next transfer's START, which is then a repeated
// start. More than 255 bytes go in pieces with RELOAD: each piece's end (TCR) holds SCL low until NBYTES is written again,
// the last piece without RELOAD (HAL's Master_Transmit and Master_Receive).
//
// A transfer gives up, 0, when nothing answers its address or a device refuses a byte (the controller's stop waited
// for, NACKF and STOPF cleared, TXDR emptied, as HAL's I2C_IsErrorOccurred and I2C_Flush_TXDR do), when the arbitration
// is lost, or when the bus does not move for 1 ms and 50 of its clock's periods (a device holds the clock low): the bus
// is then reset (below), free for the next one, as on the Blue Pill.
//
// TIMINGR (RM0433 47, "I2C timings" and "Master clock generation"; the formulas are those of ST's other reference manuals
// for this I2C, NOT CONFIRMED against RM0433's own text, which could not be read). The prescaler's period t is
// (PRESC + 1) kernel clocks (10 ns each); SCL is held low for (SCLL + 1) t and let go high for (SCLH + 1) t, each counted
// from the controller seeing the line low or high, so the bus's period is those and the edges' time (t_SYNC1 + t_SYNC2:
// the fall and the rise, the analog filter's 50 to 80 ns, DS12110 Table 193 (rev V; Table 95, rev Y), 2 or 3 kernel
// clocks each); SDA changes SDADEL t after SCL falls (the data's hold), SCL rises (SCLDEL + 1) t after that (its setup).
// With the analog filter on and no digital filter (CR1's ANFOFF 0, DNF 0), and the I2C-bus specification's limits (NXP
// UM10204, Table 10; standard mode, then fast mode: tLOW 4.7 us, 1.3 us; tHIGH 4 us, 0.6 us; tSU;DAT 250 ns, 100 ns;
// tHD;DAT at most 3.45 us, 0.9 us; a rise of up to 1000 ns, 300 ns; a fall of up to 300 ns), a setting must have
//
//   (SCLDEL + 1) t >= rise + tSU;DAT                                         1250 ns, 400 ns
//   SDADEL t >= fall + tHD;DAT(least, 0) - tAF(least) - 3 kernel clocks       220 ns, 220 ns
//   SDADEL t <= tHD;DAT(most) - rise - tAF(most) - 4 kernel clocks            2330 ns, 480 ns
//   (SCLL + 1) t >= tLOW and (SCLH + 1) t >= tHIGH
//   (SCLL + SCLH + 2) t >= 1 / frequency                                     a clock at or below the one asked for
//
// Open tries the 16 prescalers and takes the one whose period (SCLL + SCLH + 2) t is the least at or above 1 / frequency
// (of two the same, the smaller prescaler: the finer steps), with the least SCLDEL and SDADEL that do, SCLH + 1 the
// period's share that tHIGH is of tLOW + tHIGH (rounded down) and SCLL + 1 the rest, every field within its bits (SCLL and
// SCLH 8, SCLDEL and SDADEL 4); each frequency from 20 kHz (PRESC 11) to 400 kHz has one. 100 kHz: PRESC 7 (t 80 ns),
// SCLDEL 15 (1.28 us), SDADEL 3 (240 ns), SCLH 56 (4.56 us), SCLL 67 (5.44 us), 0x70F33843; 400 kHz: PRESC 4 (50 ns),
// SCLDEL 7 (400 ns), SDADEL 5 (250 ns), SCLH 14 (0.75 us), SCLL 34 (1.75 us), 0x40750E22. Both count the whole period,
// so the bus runs a little slower than asked, by the edges' time: near 97 kHz and 360 kHz with fast pull-ups (a 100 ns
// rise), less with slow ones. The research notes' 0x90C53131 (100 kHz: PRESC 9, SCLDEL 12, SDADEL 5, 5 us and 5 us) has
// the same 10 us counted, split evenly, and a hold and setup copied from ST's 16 MHz examples; their 0x40950F1B (400
// kHz: PRESC 4, SCLDEL 9, SDADEL 5, 1.4 us and 0.8 us) counts 2.2 us, leaving 300 ns of the period to the edges, and so
// goes above 400 kHz on a bus whose edges take less.
//
// Errata (ES0392 Rev 16). 2.19.4: a spurious BERR in controller mode is cleared and the transfer goes on. 2.19.5 (rev Y):
// a read's last byte of a RELOAD piece may be lost, so a read's pieces before its last are of one byte (NBYTES 1, its
// first workaround). 2.19.1: after a NACK the controller makes the stop; the reset here is its workaround's, PE 0 for 3
// APB cycles and more, then 1. 2.19.3 (a setup shorter than a kernel clock) and 2.19.9 (a stall when the APB's clock is
// 1.5 to 3 times the kernel clock) do not apply: the kernel clock is 100 MHz, the APB's too. 2.19.6 (an own address
// matched) cannot happen: OAR1 and OAR2 stay off.
//
// The bus's reset, when a transfer's time runs out or the bus stays busy, as the Blue Pill's (ES096's sequence there),
// adapted: with the controller off (PE 0, which lets go of both lines), both pins plain open-drain outputs that go high;
// SCL pulsed up to 9 times while a device holds SDA low (the I2C-bus specification's bus clear, UM10204 3.1.16), then
// SDA low, SCL low, SCL high, SDA high (a start and a stop on the wire), each step waited for at most 100 microseconds
// and held 5 (half a 100 kHz clock); then the pins the controller's again, and the controller set up afresh.

#include "stm32h743_chip.h"

#define FREQUENCY_MIN 20000
#define FREQUENCY_MAX 400000
#define STANDARD_MAX 100000u

#define SDA_PIN STM32H743VI_PIN_PB7
#define SCL_PIN STM32H743VI_PIN_PB6
#define AF_I2C1 4u

// NBYTES's most, 8 bits
#define NBYTES_MAX 255u

// The bus's reset: the most microseconds a line takes to follow, and the time each level is held
#define FOLLOW_US 100u
#define HOLD_US 5u

// The I2C-bus specification's limits (UM10204 Table 10), in nanoseconds: standard mode (SM), fast mode (FM), both
#define SM_LOW 4700u
#define SM_HIGH 4000u
#define SM_SETUP 250u
#define SM_HOLD_MAX 3450u
#define SM_RISE 1000u
#define FM_LOW 1300u
#define FM_HIGH 600u
#define FM_SETUP 100u
#define FM_HOLD_MAX 900u
#define FM_RISE 300u
#define FALL 300u
// The analog filter's spikes, the least and the most it takes out (DS12110 Table 193, rev V; Table 95, rev Y)
#define FILTER_MIN 50u
#define FILTER_MAX 80u

#define KERNEL_MHZ (STM32_I2C1_KERNEL_HZ / 1000000u)

static u8 open;
static u8 continuing; // the transfer before was a write without a stop (TC): this one starts with a repeated start
static u32 timing;    // TIMINGR for the clock Open chose
static u32 limit;     // the most microseconds an event may take: 1 ms and 50 of the bus clock's periods

static void check_number(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the STM32H743VI has bus 0 (SDA "
            "23, PB7; SCL 22, PB6). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

// Nanoseconds as kernel clocks, rounded up or down.
static u32 clocks_up(u32 nanoseconds)
{
    return (nanoseconds * KERNEL_MHZ + 999u) / 1000u;
}

static u32 clocks_down(u32 nanoseconds)
{
    return nanoseconds * KERNEL_MHZ / 1000u;
}

// TIMINGR for a frequency (FREQUENCY_MIN to FREQUENCY_MAX), as the header says.
static u32 timing_for(u32 hertz)
{
    u32 fast = hertz > STANDARD_MAX;
    u32 rise = fast ? FM_RISE : SM_RISE;
    u32 low = clocks_up(fast ? FM_LOW : SM_LOW);
    u32 high = clocks_up(fast ? FM_HIGH : SM_HIGH);
    u32 setup = clocks_up(rise + (fast ? FM_SETUP : SM_SETUP));
    u32 hold_least = clocks_up(FALL - FILTER_MIN) - 3u;
    u32 hold_most = clocks_down((fast ? FM_HOLD_MAX : SM_HOLD_MAX) - rise - FILTER_MAX) - 4u;
    u32 period = (STM32_I2C1_KERNEL_HZ + hertz - 1u) / hertz; // kernel clocks, at least
    u32 best = 0;
    u32 best_clocks = 0xffffffffu;
    for (u32 step = 1; step <= 16u; step++) // t in kernel clocks: PRESC + 1
    {
        u32 setup_steps = (setup + step - 1u) / step;      // SCLDEL + 1
        u32 hold_steps = (hold_least + step - 1u) / step;  // SDADEL
        u32 steps = (period + step - 1u) / step;           // SCLL + 1 + SCLH + 1
        u32 high_steps = steps * high / (low + high);      // SCLH + 1
        if (high_steps * step < high)
        {
            high_steps = (high + step - 1u) / step;
        }

        u32 low_steps = steps - high_steps;                 // SCLL + 1
        if (setup_steps > 16u || hold_steps > 15u || hold_steps * step > hold_most || high_steps >= steps
            || low_steps * step < low || low_steps > 256u || high_steps > 256u || steps * step >= best_clocks)
        {
            continue;
        }

        best_clocks = steps * step;
        best = I2C1_TIMINGR_PRESC(step - 1u) | I2C1_TIMINGR_SCLDEL(setup_steps - 1u) | I2C1_TIMINGR_SDADEL(hold_steps)
            | I2C1_TIMINGR_SCLH(high_steps - 1u) | I2C1_TIMINGR_SCLL(low_steps - 1u);
    }

    return best;
}

// A pin's level: 1 high, 0 low.
static u32 level(chipsharp_i32 pin)
{
    return (STM32_IDR(pin) & STM32_MASK(pin)) != 0;
}

// A pin driven (low) or let go (high), as a plain open-drain output, then waited for to read so, FOLLOW_US at most (a
// device may hold SCL low), and held HOLD_US.
static void drive(chipsharp_i32 pin, u32 high)
{
    STM32_BSRR(pin) = high != 0 ? STM32_MASK(pin) : STM32_MASK(pin) << 16;
    u64 from = armv7m_microseconds();
    while (level(pin) != high && armv7m_microseconds() - from < FOLLOW_US)
    {
    }

    from = armv7m_microseconds();
    while (armv7m_microseconds() - from < HOLD_US)
    {
    }
}

// The controller set up (again) at the clock Open chose: PE 0 for 3 APB cycles and more (the SVD's I2C_CR1.PE; each read
// of CR1 takes at least one of the APB's cycles), which puts its state and flags back to their reset values; TIMINGR,
// written only while PE is 0; CR1's filters as after reset (the analog one on, no digital one), clock stretching on
// (NOSTRETCH 0, as a controller must), no interrupts; then PE.
static void set_up(void)
{
    I2C1_CR1 = 0;
    for (u32 i = 0; i < 3u; i++)
    {
        (void)I2C1_CR1;
    }

    I2C1_TIMINGR = timing;
    I2C1_CR2 = 0;
    I2C1_CR1 = I2C1_CR1_PE_MASK;
}

// The bus free again and the controller set up afresh: a device held the clock low, the bus would not come free, or
// the arbitration was lost (the sequence in the header).
static void reset_bus(void)
{
    I2C1_CR1 = 0;
    STM32_BSRR(SDA_PIN) = STM32_MASK(SDA_PIN) | STM32_MASK(SCL_PIN); // let go (port B both), before they are outputs
    stm32_mode(SDA_PIN, STM32_MODE_OUTPUT);
    stm32_mode(SCL_PIN, STM32_MODE_OUTPUT);
    drive(SDA_PIN, 1);
    drive(SCL_PIN, 1);
    for (u32 i = 0; i < 9u && level(SDA_PIN) == 0; i++)
    {
        drive(SCL_PIN, 0);
        drive(SCL_PIN, 1);
    }

    drive(SDA_PIN, 0);
    drive(SCL_PIN, 0);
    drive(SCL_PIN, 1);
    drive(SDA_PIN, 1);
    stm32_mode(SDA_PIN, STM32_MODE_ALTERNATE);
    stm32_mode(SCL_PIN, STM32_MODE_ALTERNATE);
    set_up();
    continuing = 0;
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 hertz)
{
    check_number(bus);
    if (sda != SDA_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SDA: on the STM32H743VI it is pin 23 "
            "(PB7). (Parameter 'sda')", sda, 0, 0, 0);
    }

    if (scl != SCL_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SCL: on the STM32H743VI it is pin 22 "
            "(PB6). (Parameter 'scl')", scl, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C0 makes 20 kHz to 400 kHz, not {0} Hz. "
            "(Parameter 'frequency')", hertz, 0, 0, 0);
    }

    timing = timing_for((u32)hertz);
    limit = 1000u + 50000000u / (u32)hertz;

    // the controller's clock on, and read back: on before its registers are written
    u32 mask = armv7m_mask();
    RCC_APB1LENR |= RCC_APB1LENR_I2C1EN_MASK;
    armv7m_unmask(mask);
    (void)RCC_APB1LENR;

    stm32_alternate(SDA_PIN, AF_I2C1, 1, STM32_SPEED_LOW, STM32_PULL_NONE);
    stm32_alternate(SCL_PIN, AF_I2C1, 1, STM32_SPEED_LOW, STM32_PULL_NONE);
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

// After a NACK: the stop the controller makes by itself waited for (the bus reset when it does not come), then NACKF and
// STOPF cleared, and TXDR emptied of a byte still waiting there (TXIS answered with a byte, then TXE written 1, which
// flushes it: HAL's I2C_Flush_TXDR).
static void refused(void)
{
    u64 from = armv7m_microseconds();
    while ((I2C1_ISR & I2C1_ISR_STOPF_MASK) == 0)
    {
        if (too_long(from))
        {
            reset_bus();
            return;
        }
    }

    if ((I2C1_ISR & I2C1_ISR_TXIS_MASK) != 0)
    {
        I2C1_TXDR = 0;
    }

    I2C1_ISR = I2C1_ISR_TXE_MASK;
    I2C1_ICR = I2C1_ICR_NACKCF_MASK | I2C1_ICR_STOPCF_MASK;
    I2C1_CR2 = 0;
}

// Waits for one of the ISR events of mask: those events, or 0 when the transfer ended without them, a NACK (nothing
// answered the address, or a device refused a byte: refused) or the arbitration lost or the time up (the bus reset). A
// BERR is cleared and the wait goes on (ES0392 2.19.4).
static u32 wait(u32 mask)
{
    u64 from = armv7m_microseconds();
    for (;;)
    {
        u32 status = I2C1_ISR;
        if ((status & I2C1_ISR_NACKF_MASK) != 0)
        {
            refused();
            return 0;
        }

        if ((status & mask) != 0)
        {
            return status & mask;
        }

        if ((status & I2C1_ISR_BERR_MASK) != 0)
        {
            I2C1_ICR = I2C1_ICR_BERRCF_MASK;
        }

        if ((status & I2C1_ISR_ARLO_MASK) != 0 || too_long(from))
        {
            reset_bus();
            return 0;
        }
    }
}

// CR2's NBYTES, RELOAD and AUTOEND for the next piece of a transfer with rest bytes to go, and its size: the rest when
// NBYTES holds it (then AUTOEND for a stop after it, else none: TC), else 255 with RELOAD (a read's 1: ES0392 2.19.5).
static u32 piece(u32 rest, u32 read, chipsharp_i32 with_stop, u32 *size)
{
    if (rest <= NBYTES_MAX)
    {
        *size = rest;
        return I2C1_CR2_NBYTES(rest) | (with_stop != 0 ? I2C1_CR2_AUTOEND_MASK : 0u);
    }

    *size = read != 0 ? 1u : NBYTES_MAX;
    return I2C1_CR2_NBYTES(*size) | I2C1_CR2_RELOAD_MASK;
}

// The start, with CR2's address, direction and first piece: once the bus is free (BUSY clear; the bus reset when it
// stays busy), or at once, a repeated start, when the write before kept the bus (TC).
static void begin(u32 settings)
{
    if (!continuing)
    {
        u64 from = armv7m_microseconds();
        while ((I2C1_ISR & I2C1_ISR_BUSY_MASK) != 0)
        {
            if (too_long(from))
            {
                reset_bus();
                break;
            }
        }
    }

    continuing = 0;
    I2C1_CR2 = settings | I2C1_CR2_START_MASK;
}

// The next piece once the one before has ended (TCR, the clock held low until NBYTES is written again, which clears
// it); 0 when the transfer ended instead.
static u32 next_piece(u32 head, u32 rest, u32 read, chipsharp_i32 with_stop, u32 *size)
{
    if (wait(I2C1_ISR_TCR_MASK) == 0)
    {
        return 0;
    }

    I2C1_CR2 = head | piece(rest, read, with_stop, size);
    return 1;
}

// The stop the controller makes after the last byte (AUTOEND): STOPF, cleared; 1 when it came, 0 when a NACK or the
// time came first.
static chipsharp_i32 stopped(void)
{
    if (wait(I2C1_ISR_STOPF_MASK) == 0)
    {
        return 0;
    }

    I2C1_ICR = I2C1_ICR_STOPCF_MASK;
    I2C1_CR2 = 0;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 with_stop)
{
    check_bus(bus, address);
    u32 total = count > 0 ? (u32)count : 0u; // none: the address alone (NBYTES 0, as HAL_I2C_IsDeviceReady)
    u32 head = (u32)address << 1;
    u32 size;
    begin(head | piece(total, 0, with_stop, &size));
    for (u32 i = 0; i < total; i++)
    {
        if (size == 0 && !next_piece(head, total - i, 0, with_stop, &size))
        {
            return 0;
        }

        if (wait(I2C1_ISR_TXIS_MASK) == 0)
        {
            return 0;
        }

        I2C1_TXDR = data[i];
        size--;
    }

    if (with_stop)
    {
        return stopped();
    }

    // no stop: the last byte taken (TC; for none, the address answered: TC with NBYTES 0, NOT CONFIRMED in RM0433's
    // text, and should it not come the time runs out, 0), the bus kept for the next transfer's repeated start
    if (wait(I2C1_ISR_TC_MASK) == 0)
    {
        return 0;
    }

    continuing = 1;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_bus(bus, address);
    u32 total = count > 0 ? (u32)count : 1u; // none: one read all the same, and dropped
    u32 head = ((u32)address << 1) | I2C1_CR2_RD_WRN_MASK;
    u32 size;
    begin(head | piece(total, 1, 1, &size));
    for (u32 i = 0; i < total; i++)
    {
        if (size == 0 && !next_piece(head, total - i, 1, 1, &size))
        {
            return 0;
        }

        if (wait(I2C1_ISR_RXNE_MASK) == 0)
        {
            return 0;
        }

        u8 value = (u8)I2C1_RXDR;
        if (count > 0)
        {
            data[i] = value;
        }

        size--;
    }

    return stopped();
}
