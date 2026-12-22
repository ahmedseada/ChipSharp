// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 (the runtime "espidf-xtensa"): the I2C controllers,
// ChipSharp.Hardware.I2c, as controllers (masters), in a program that uses Wifi (Wi-Fi wave 2, piece E1). The freestanding
// layer's espressif_i2c.c with the S3's data (esp32s3_chip.h), on ESP-IDF: the same behaviour, clocks, time limits and
// messages; why not ESP-IDF's I2C master driver, and what stays ESP-IDF's: espidf_peripherals.h.
//
//   ChipSharp_Runtime_I2cOpen     I2c.Open: the controller reset and set up as a controller at the clock asked for (from
//                                 the crystal, 200 to 1000000 Hz), SDA and SCL open-drain with their pull-ups on
//   ChipSharp_Runtime_I2cWrite    I2c.Write, and WriteRead's write, which ends without a stop
//   ChipSharp_Runtime_I2cRead     I2c.Read, Probe, and WriteRead's read, which starts with a repeated start
//
// The S3 has two controllers for programs, buses 0 and 1 (I2C0 at 0x60013000, I2C1 at 0x60027000: soc/esp32s3/include/
// soc/soc.h REG_I2C_BASE, soc_caps.h SOC_HP_I2C_NUM 2), their pins through the GPIO matrix (I2CEXT0_SCL 89, I2CEXT0_SDA
// 90, I2CEXT1_SCL 91, I2CEXT1_SDA 92: gpio_sig_map.h), each pin out and in. Their registers are ESP-IDF's i2c_dev_t
// (soc/esp32s3/register/soc/i2c_struct.h), the bits soc/esp32s3/register/soc/i2c_reg.h's; the clocks and reset under
// ESP-IDF's lock (hal/i2c_ll.h i2c_ll_enable_bus_clock and i2c_ll_reset_register in PERIPH_RCC_ATOMIC), the function clock
// the crystal (I2C_CLK_CONF's SCLK_SEL 0, XTAL: i2c_ll_set_source_clk).
//
// How the controller works (the S3's TRM 27; ESP-IDF's i2c_ll.h and i2c_master.c): a transfer is a list of up to 8
// commands in I2C_COMD0-7 (RESTART, WRITE n bytes with the acknowledgement checked, READ n bytes with an acknowledgement
// level, STOP, END) and the bytes to write in the 32-byte send FIFO; I2C_CTR's TRANS_START runs the list. The controller
// reports in I2C_INT_RAW (polled, no interrupt, so a transfer works in a handler and with Interrupts.Off):
// TRANS_COMPLETE after a STOP, END_DETECT at an END (the controller waits there, the clock held low, for the next list),
// NACK when a device did not acknowledge, TIME_OUT when SCL stayed low longer than I2C_TO says. A longer transfer than a
// FIFO holds is several lists, each ending with END; a write without a stop ends with END too, and the next transfer's
// RESTART is then the repeated start.
//
// The clock: the crystal over the integer divider I2C_SCLK_DIV_NUM + 1, and a half period of that many cycles in the SCL
// low and high registers, as ESP-IDF's i2c_ll_master_cal_bus_clk works them out: 100000 and 400000 exactly (no divider,
// 200 source cycles a half period at 100 kHz, 50 at 400 kHz).
//
// A device that did not answer its address or refused a byte: the controller stops the list there and sends a STOP
// itself (the TRM, 27.4.9), which the runtime waits for (SR's BUS_BUSY); should the bus stay busy, a STOP of its own; the
// transfer says 0. A device that held the clock too long, a controller that did not finish within a time limit, or a bus
// that a STOP did not free: the controller is reset and set up afresh, so that a transfer never waits for ever (and in
// Espressif's QEMU, whose esp32s3 machine has no I2C controller, its registers reading 0, a transfer is false within its
// limit), and the bus cleared, nine SCL pulses (SCL_SP_CONF's SCL_RST_SLV_EN, I2C_LL_RESET_SLV_SCL_PULSE_NUM_DEFAULT:
// ESP-IDF's s_i2c_master_clear_bus, SOC_I2C_SUPPORT_HW_CLR_BUS). The time limits are esp_timer's. A bus, pin or frequency
// the chip does not have, an address of more than 7 bits, or a bus that is not open stop the program with the
// freestanding build's message (chipsharp_hardware_failure, espressif_failures.c).
//
// The classic ESP32's I2C (Wi-Fi wave 2, piece E2b) is the freestanding esp32 runtime's esp32_i2c.c on ESP-IDF, under
// CONFIG_IDF_TARGET_ESP32 below (its own section says how); the S3's lines are as they were.
//
// The RISC-V chips (Wi-Fi wave 2's D2: the runtime "espidf-riscv") run the S3's lines with their own data under
// CONFIG_IDF_TARGET_ARCH_RISCV, the freestanding layer's espressif_i2c.c with esp32c3_chip.h's, esp32c6_chip.h's and
// esp32c5_chip.h's: one controller for programs, bus 0 (I2C0: soc_caps.h SOC_HP_I2C_NUM 1; the C6's and the C5's LP_I2C is
// the low-power core's), its pins through the GPIO matrix (I2CEXT0_SCL and I2CEXT0_SDA: gpio_sig_map.h, the C3's 53 and 54,
// the C6's 45 and 46, the C5's 46 and 47), the same commands (hal/i2c_ll.h i2c_ll_hw_cmd_t's op codes: the S3's numbers),
// the crystal (the C5's 48 MHz) over the same divider and half periods. What their register layouts make otherwise goes
// through ESP-IDF's LL: the function clock (the C6's and the C5's in PCR: i2c_ll_set_source_clk, and the divider with the
// timing in i2c_ll_master_set_bus_timing, which writes the freestanding numbers: scl_low - 1, scl_high and wait_high as they
// are, hold, sample, setup and stop - 1, the time-out's exponent), the open-drain pins (CTR's SDA_FORCE_OUT and
// SCL_FORCE_OUT: 1 for open drain on the C3, 0 on the C6 and the C5, the freestanding ESP_I2C_OPEN_DRAIN), the command
// registers' and the FIFO's names (command[] on the three; the C3's FIFO register fifo_data). As the freestanding builds
// (ESP_I2C_CLEAR_BUS 0), a time-out does not clear the bus with nine SCL pulses there.

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_private/periph_ctrl.h"
#include "soc/soc.h"
#include "soc/gpio_sig_map.h"
#include "soc/i2c_reg.h"
#include "soc/i2c_struct.h"
#include "hal/i2c_ll.h"
#include "espidf_peripherals.h"

#if CONFIG_IDF_TARGET_ESP32

// ---- The ESP32: esp32_i2c.c on ESP-IDF (Wi-Fi wave 2, piece E2b) -------------------------------------------------------
//
// The freestanding esp32 runtime's I2C (that file says how the ESP32's controller works and how its quirks are worked
// round, as ESP-IDF works round them), with its pins, behaviour and messages: buses 0 and 1, I2C0 and I2C1, their pins any
// two that can drive through the GPIO matrix (I2CEXT0_SCL 29, I2CEXT0_SDA 30, I2CEXT1_SCL 95, I2CEXT1_SDA 96:
// soc/esp32/include/soc/gpio_sig_map.h); lists of up to 16 commands with the ESP32's op codes; the TX FIFO written through
// its AHB address (I2C_DATA_APB_REG, soc/esp32/register/soc/i2c_reg.h) and the RX FIFO read through its DPORT address with
// this core's interrupts off; a STOP of the runtime's after a NACK; the bus cleared by hand and the controller reset after
// a time-out or a stuck bus (the ESP32 has no FSM_RST nor hardware bus clear). The registers are i2c_reg.h's; the clock and
// reset under ESP-IDF's lock (i2c_ll_enable_bus_clock and i2c_ll_reset_register in PERIPH_RCC_ATOMIC). The time limits are
// esp_timer's.
//
// The clock is the APB, 80 MHz under ESP-IDF where the freestanding build has the crystal's 40 MHz (espidf_peripherals.h),
// with no divider on the ESP32: SCL is low for SCL_LOW_PERIOD + 1 cycles and high for SCL_HIGH_PERIOD + 6 + the SCL
// filter's threshold (the TRM v5, Table 21.3-1; i2c_ll_master_set_bus_timing), a half period of h cycles LOW h - 1 and HIGH
// h - 13, h rounded up (the nearest clock at or below the one asked for: 100000 and 400000 exactly, 400 and 100 cycles).
// The 14 bits of those fields hold h up to 16384, so the slowest clock is 2442 Hz, not the freestanding build's 1221 (a
// constant below it in a Wifi program is a problem for chipsharp check: EspIdfRules, the block's "i2c" in
// targets/chip/esp32.json); the 10-bit setup, hold and sample fields take at most 1023 cycles, 12.8 us, below 39102 Hz.

#define BUS_COUNT 2
#define FREQUENCY_MIN 2442           // a half period of 16380 APB cycles at 80 MHz (14 bits: 16384 at most)
#define FREQUENCY_MAX 1000000
#define TIMING_MAX 1023u             // the 10-bit setup, hold and sample fields' most
#define HIGHEST_ADDRESS 127
#define FIFO_SIZE 32u                // SOC_I2C_FIFO_LEN
#define FILTER_THRESHOLD 7u          // i2c_master.c's default glitch_ignore_cnt
#define NACKS_BEFORE_RESET 10u       // I2C_ACKERR_CNT_MAX
#define CLEAR_HALF_PERIOD 5u         // microseconds: s_i2c_master_clear_bus's "use standard 100kHz data rate"
#define CLEAR_CLOCKS 9u

// A bus's register (i2c_reg.h's I2C_..._REG(i))
#define I2C(bus, reg) (*(volatile uint32_t *)(uintptr_t)(reg(bus)))

// The commands (i2c_ll_hw_cmd_t, the ESP32's op_codes)
#define OP_RSTART 0u
#define OP_WRITE 1u
#define OP_READ 2u
#define OP_STOP 3u
#define OP_END 4u
#define COMMAND(op, bytes, ack_check, ack_level) \
    (((unsigned int)(bytes) & 0xffu) | ((ack_check) ? 0x100u : 0u) | ((ack_level) ? 0x400u : 0u) | ((op) << 11))

// Bits of INT_RAW that end a list, or say it went wrong
#define EVENT_END (I2C_TRANS_COMPLETE_INT_RAW | I2C_END_DETECT_INT_RAW)
#define EVENT_NACK I2C_ACK_ERR_INT_RAW
#define EVENT_STUCK (I2C_TIME_OUT_INT_RAW | I2C_ARBITRATION_LOST_INT_RAW)
#define ALL_INTERRUPTS 0x1fffu

struct bus_state
{
    unsigned int frequency;   // the bus's clock in hertz once it is open, else 0
    unsigned int half;        // APB cycles of half an SCL period
    signed char sda, scl;
    unsigned char holding;    // the last list ended with END: the bus is held for the next transfer's repeated start
    unsigned char stuck;      // the last transfer timed out: the next one resets the controller first
    unsigned char nacks;      // NACKs in a row
};

static struct bus_state states[BUS_COUNT];

static unsigned int scl_signal(chipsharp_i32 bus)
{
    return bus == 0 ? I2CEXT0_SCL_OUT_IDX : I2CEXT1_SCL_OUT_IDX; // and I2CEXT0_SCL_IN_IDX ...: the same numbers
}

static unsigned int sda_signal(chipsharp_i32 bus)
{
    return bus == 0 ? I2CEXT0_SDA_OUT_IDX : I2CEXT1_SDA_OUT_IDX;
}

// ---- Mistakes in the program ---------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the ESP32 has bus 0 (I2C0) and "
            "bus 1 (I2C1). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_pin(chipsharp_i32 pin, int scl)
{
    if (!espidf_is_output_pin(pin))
    {
        chipsharp_hardware_failure(scl
            ? "System.ArgumentException: GPIO {0} is not an SCL pin: SCL is any pin that can drive, GPIO 0-19, 21-23, 25-27, "
              "32 or 33. (Parameter 'scl')"
            : "System.ArgumentException: GPIO {0} is not an SDA pin: SDA is any pin that can drive, GPIO 0-19, 21-23, 25-27, "
              "32 or 33. (Parameter 'sda')", pin, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus, chipsharp_i32 address)
{
    check_bus(bus);
    if (states[bus].frequency == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C{0} is not open: call I2c.Open({0}, sda, scl, "
            "frequency) first.", bus, 0, 0, 0);
    }

    if (address < 0 || address > HIGHEST_ADDRESS)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C address {0} does not exist: a 7-bit address is from 0 to "
            "127 (0x7F). (Parameter 'address')", address, 0, 0, 0);
    }
}

// ---- The controller ---------------------------------------------------------------------------------------------------

// The controller reset and set up as a controller at the bus's clock (esp32_i2c.c's start_controller: open-drain outputs,
// MSB first, the FIFO mode, the FIFOs empty, no interrupt).
__attribute__((noinline)) static void start_controller(chipsharp_i32 bus)
{
    struct bus_state *state = &states[bus];
    unsigned int half = state->half;
    PERIPH_RCC_ATOMIC()
    {
        i2c_ll_enable_bus_clock(bus, true);
        i2c_ll_reset_register(bus);
    }

    I2C(bus, I2C_CTR_REG) = I2C_MS_MODE | I2C_SDA_FORCE_OUT | I2C_SCL_FORCE_OUT;
    I2C(bus, I2C_SCL_FILTER_CFG_REG) = I2C_SCL_FILTER_EN | FILTER_THRESHOLD;
    I2C(bus, I2C_SDA_FILTER_CFG_REG) = I2C_SDA_FILTER_EN | FILTER_THRESHOLD;
    I2C(bus, I2C_SCL_LOW_PERIOD_REG) = half - 1u;
    I2C(bus, I2C_SCL_HIGH_PERIOD_REG) = half - (6u + FILTER_THRESHOLD);
    I2C(bus, I2C_SDA_HOLD_REG) = half / 2u > TIMING_MAX ? TIMING_MAX : half / 2u;
    I2C(bus, I2C_SDA_SAMPLE_REG) = half / 2u > TIMING_MAX ? TIMING_MAX : half / 2u;
    I2C(bus, I2C_SCL_RSTART_SETUP_REG) = half > TIMING_MAX ? TIMING_MAX : half;
    I2C(bus, I2C_SCL_STOP_SETUP_REG) = half > TIMING_MAX ? TIMING_MAX : half;
    I2C(bus, I2C_SCL_START_HOLD_REG) = half > TIMING_MAX ? TIMING_MAX : half;
    I2C(bus, I2C_SCL_STOP_HOLD_REG) = half;
    I2C(bus, I2C_TO_REG) = half * 20u; // ten bus clocks
    I2C(bus, I2C_FIFO_CONF_REG) = I2C_TX_FIFO_RST | I2C_RX_FIFO_RST;
    I2C(bus, I2C_FIFO_CONF_REG) = (FIFO_SIZE - 1u) << I2C_RXFIFO_FULL_THRHD_S;
    I2C(bus, I2C_INT_ENA_REG) = 0;
    I2C(bus, I2C_INT_CLR_REG) = ALL_INTERRUPTS;
    state->holding = 0;
    state->stuck = 0;
    state->nacks = 0;
}

// The pin is SDA or SCL: the GPIO matrix's pad with its pull-up on, open-drain, high, the signal driven and read (with
// interrupts off: GPIO_PINn has the pin event's interrupt type too).
static void connect(int pin, unsigned int signal)
{
    unsigned int ps = espidf_interrupts_off();
    espidf_pad(pin, 1);
    espidf_open_drain(pin, 1);
    gpio_ll_set_level(&GPIO, (uint32_t)pin, 1);
    espidf_connect_output(pin, signal);
    gpio_ll_output_enable(&GPIO, (uint32_t)pin);
    espidf_connect_input(pin, signal);
    espidf_interrupts_back(ps);
}

static void connect_pins(chipsharp_i32 bus)
{
    connect(states[bus].sda, sda_signal(bus));
    connect(states[bus].scl, scl_signal(bus));
}

// Waits microseconds, polling esp_timer (a few: no sleep, so with interrupts off too).
static void spin_microseconds(unsigned int microseconds)
{
    unsigned long long until = espidf_ticks() + (unsigned long long)microseconds * ESPIDF_TICKS_PER_MICROSECOND;
    while (espidf_ticks() < until)
    {
    }
}

// The bus cleared by hand, then the controller reset and set up again (esp32_i2c.c's recover; ESP-IDF's i2c_hw_fsm_reset
// on a chip without SOC_I2C_SUPPORT_HW_FSM_RST, and s_i2c_master_clear_bus): SDA and SCL plain open-drain GPIOs, up to nine
// clocks while SDA reads low, then a STOP.
static void recover(chipsharp_i32 bus)
{
    struct bus_state *state = &states[bus];
    int sda = state->sda;
    int scl = state->scl;
    unsigned int ps = espidf_interrupts_off();
    GPIO.func_out_sel_cfg[sda].val = SIG_GPIO_OUT_IDX;
    GPIO.func_out_sel_cfg[scl].val = SIG_GPIO_OUT_IDX;
    espidf_interrupts_back(ps);
    gpio_ll_set_level(&GPIO, (uint32_t)scl, 0);
    gpio_ll_set_level(&GPIO, (uint32_t)sda, 1);
    spin_microseconds(CLEAR_HALF_PERIOD);
    for (unsigned int clocks = 0; clocks < CLEAR_CLOCKS && gpio_ll_get_level(&GPIO, (uint32_t)sda) == 0; clocks++)
    {
        gpio_ll_set_level(&GPIO, (uint32_t)scl, 1);
        spin_microseconds(CLEAR_HALF_PERIOD);
        gpio_ll_set_level(&GPIO, (uint32_t)scl, 0);
        spin_microseconds(CLEAR_HALF_PERIOD);
    }

    gpio_ll_set_level(&GPIO, (uint32_t)sda, 0); // set up for the STOP
    gpio_ll_set_level(&GPIO, (uint32_t)scl, 1);
    spin_microseconds(CLEAR_HALF_PERIOD);
    gpio_ll_set_level(&GPIO, (uint32_t)sda, 1); // the STOP: SDA low to high with SCL high
    spin_microseconds(CLEAR_HALF_PERIOD);
    start_controller(bus);
    connect_pins(bus);
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 frequency)
{
    check_bus(bus);
    check_pin(sda, 0);
    check_pin(scl, 1);
    if (sda == scl)
    {
        chipsharp_hardware_failure("System.ArgumentException: SDA and SCL cannot be the same pin, GPIO {0}. (Parameter "
            "'scl')", sda, 0, 0, 0);
    }

    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: An I2C clock of {0} Hz is not one the ESP32 makes: it is "
            "from 2442 to 1000000 Hz (100000 is standard mode, 400000 fast mode). (Parameter 'frequency')",
            frequency, 0, 0, 0);
    }

    struct bus_state *state = &states[bus];
    if (state->frequency != 0 && (state->sda != sda || state->scl != scl))
    {
        // the pins it was open on before are no longer the bus's
        GPIO.func_out_sel_cfg[state->sda].val = SIG_GPIO_OUT_IDX;
        GPIO.func_out_sel_cfg[state->scl].val = SIG_GPIO_OUT_IDX;
        ChipSharp_Runtime_PinInput(state->sda);
        ChipSharp_Runtime_PinInput(state->scl);
    }

    state->frequency = (unsigned int)frequency;
    state->half = (ESPIDF_APB_HZ + 2u * (unsigned int)frequency - 1u) / (2u * (unsigned int)frequency);
    state->sda = (signed char)sda;
    state->scl = (signed char)scl;
    start_controller(bus);
    connect_pins(bus);
}

// ---- Running a list of commands ------------------------------------------------------------------------------------

static void set_command(chipsharp_i32 bus, unsigned int index, unsigned int command)
{
    *(volatile uint32_t *)(uintptr_t)(I2C_COMD0_REG(bus) + 4u * index) = command;
}

// A byte into the TX FIFO, through its AHB address (errata CPU-3.3: i2c_ll_write_txfifo)
static void fifo_write(chipsharp_i32 bus, unsigned int value)
{
    *(volatile uint32_t *)(uintptr_t)I2C_DATA_APB_REG(bus) = value;
}

// The most a list of the given bytes may take, in ticks (16 a microsecond): each byte is 9 clocks, a start and a stop 2
// more, a stretching device may add as much again, and a millisecond for the rest.
static unsigned long long limit_for(const struct bus_state *state, unsigned int bytes)
{
    unsigned long long clock_ticks = (unsigned long long)state->half * 2u * ESPIDF_TICKS_PER_MICROSECOND
        / (ESPIDF_APB_HZ / 1000000u);
    return clock_ticks * (2u * (bytes + 2u) * 9u) + 1000u * ESPIDF_TICKS_PER_MICROSECOND;
}

// Runs the list loaded: INT_RAW cleared, TRANS_START, then INT_RAW polled. Returns the bits that ended it, or 0 when the
// controller did not end it in time.
static unsigned int run(chipsharp_i32 bus, unsigned int bytes)
{
    I2C(bus, I2C_INT_CLR_REG) = ALL_INTERRUPTS;
    I2C(bus, I2C_CTR_REG) |= I2C_TRANS_START;
    unsigned long long deadline = espidf_ticks() + limit_for(&states[bus], bytes);
    for (;;)
    {
        unsigned int raw = I2C(bus, I2C_INT_RAW_REG) & (EVENT_END | EVENT_NACK | EVENT_STUCK);
        if (raw != 0)
        {
            return raw;
        }

        if (espidf_ticks() > deadline)
        {
            return 0;
        }
    }
}

// What an ended list says about the transfer: 1 to go on, else the transfer's result, 0 (esp32_i2c.c's after).
static int after(chipsharp_i32 bus, unsigned int events, int ends_with_end)
{
    struct bus_state *state = &states[bus];
    if (events == 0 || (events & EVENT_STUCK) != 0)
    {
        state->stuck = 1;
        return 0;
    }

    if ((events & EVENT_NACK) != 0)
    {
        state->holding = 0;
        set_command(bus, 0, COMMAND(OP_STOP, 0, 0, 0));
        unsigned int stop = run(bus, 0);
        unsigned long long deadline = espidf_ticks() + limit_for(state, 0);
        while ((I2C(bus, I2C_SR_REG) & I2C_BUS_BUSY) != 0 && espidf_ticks() <= deadline)
        {
        }

        if ((stop & I2C_TRANS_COMPLETE_INT_RAW) == 0 || (I2C(bus, I2C_SR_REG) & I2C_BUS_BUSY) != 0
            || ++state->nacks >= NACKS_BEFORE_RESET)
        {
            state->stuck = 1;
        }

        return 0;
    }

    state->holding = (unsigned char)ends_with_end;
    return 1;
}

// Before a transfer: a bus left stuck, or busy with nothing of ours going on, is recovered first (ESP-IDF's
// s_i2c_transaction_start: "if status == TIMEOUT || i2c_ll_is_bus_busy: s_i2c_hw_fsm_reset").
static void ready(chipsharp_i32 bus)
{
    struct bus_state *state = &states[bus];
    if (state->stuck || (!state->holding && (I2C(bus, I2C_SR_REG) & I2C_BUS_BUSY) != 0))
    {
        recover(bus);
    }

    I2C(bus, I2C_FIFO_CONF_REG) |= I2C_TX_FIFO_RST | I2C_RX_FIFO_RST;
    I2C(bus, I2C_FIFO_CONF_REG) &= ~(I2C_TX_FIFO_RST | I2C_RX_FIFO_RST);
}

chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 stop)
{
    check_open(bus, address);
    if (count <= 0)
    {
        return 0;
    }

    ready(bus);
    chipsharp_i32 sent = 0;
    int first = 1;
    while (sent < count)
    {
        unsigned int room = FIFO_SIZE - (first ? 1u : 0u);
        unsigned int chunk = (unsigned int)(count - sent) < room ? (unsigned int)(count - sent) : room;
        int last = sent + (chipsharp_i32)chunk == count;
        unsigned int command = 0;
        if (first)
        {
            set_command(bus, command++, COMMAND(OP_RSTART, 0, 0, 0));
            fifo_write(bus, ((unsigned int)address << 1) | 0u);
        }

        for (unsigned int i = 0; i < chunk; i++)
        {
            fifo_write(bus, data[sent + (chipsharp_i32)i]);
        }

        int ends_with_end = !(last && stop);
        set_command(bus, command++, COMMAND(OP_WRITE, chunk + (first ? 1u : 0u), 1, 0));
        set_command(bus, command, ends_with_end ? COMMAND(OP_END, 0, 0, 0) : COMMAND(OP_STOP, 0, 0, 0));
        if (!after(bus, run(bus, chunk + 1u), ends_with_end))
        {
            return 0;
        }

        sent += (chipsharp_i32)chunk;
        first = 0;
    }

    states[bus].nacks = 0;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus, address);
    if (count <= 0)
    {
        return 0;
    }

    ready(bus);
    chipsharp_i32 got = 0;
    int first = 1;
    while (got < count)
    {
        unsigned int chunk = (unsigned int)(count - got) < FIFO_SIZE ? (unsigned int)(count - got) : FIFO_SIZE;
        int last = got + (chipsharp_i32)chunk == count;
        unsigned int command = 0;
        if (first)
        {
            set_command(bus, command++, COMMAND(OP_RSTART, 0, 0, 0));
            set_command(bus, command++, COMMAND(OP_WRITE, 1, 1, 0));
            fifo_write(bus, ((unsigned int)address << 1) | 1u);
        }

        // every byte is acknowledged but the last of the whole read, which the controller leaves unacknowledged
        if (last)
        {
            if (chunk > 1)
            {
                set_command(bus, command++, COMMAND(OP_READ, chunk - 1u, 0, 0));
            }

            set_command(bus, command++, COMMAND(OP_READ, 1, 0, 1));
            set_command(bus, command, COMMAND(OP_STOP, 0, 0, 0));
        }
        else
        {
            set_command(bus, command++, COMMAND(OP_READ, chunk, 0, 0));
            set_command(bus, command, COMMAND(OP_END, 0, 0, 0));
        }

        if (!after(bus, run(bus, chunk + 1u), !last))
        {
            return 0;
        }

        // the RX FIFO through its DPORT address, with interrupts off (i2c_ll_read_rxfifo: "use `DPORT_REG_READ` can avoid
        // this issue")
        unsigned int ps = espidf_interrupts_off();
        for (unsigned int i = 0; i < chunk; i++)
        {
            data[got + (chipsharp_i32)i] = (chipsharp_u8)(I2C(bus, I2C_DATA_REG) & I2C_FIFO_RDATA);
        }

        espidf_interrupts_back(ps);
        got += (chipsharp_i32)chunk;
        first = 0;
    }

    states[bus].nacks = 0;
    return 1;
}

#else

#define FREQUENCY_MIN 200
#define FREQUENCY_MAX 1000000
#define HIGHEST_ADDRESS 127

#if CONFIG_IDF_TARGET_ARCH_RISCV
// The RISC-V chips' one controller, and the texts of the freestanding builds' messages (esp32c3_chip.h, esp32c6_chip.h,
// esp32c5_chip.h: ESP_I2C_BUSES_TEXT, ESP_I2C_NAME, ESP_I2C_NUMBER)
#define BUS_COUNT 1
#define I2C_BUSES_TEXT "bus 0 (I2C0)"
#define I2C_NAME(n) "I2C0"
#define I2C_NUMBER(n) "0"
#define SDA_SIGNAL(bus) I2CEXT0_SDA_OUT_IDX
#define SCL_SIGNAL(bus) I2CEXT0_SCL_OUT_IDX
// the command registers (i2c_struct.h: command[]), and the FIFO's register (the C3's fifo_data, the C6's and C5's data)
#define I2C_COMMAND(i2c, n) ((i2c)->command[n])
#if CONFIG_IDF_TARGET_ESP32C3
#define I2C_FIFO(i2c) ((i2c)->fifo_data)
#else
#define I2C_FIFO(i2c) ((i2c)->data)
#endif
#else
#define BUS_COUNT 2

// The texts of the freestanding S3's messages (esp32s3_chip.h: ESP_I2C_BUSES_TEXT, ESP_I2C_NAME, ESP_I2C_NUMBER)
#define I2C_BUSES_TEXT "buses 0 and 1 (I2C0 and I2C1)"
#define I2C_NAME(n) "I2C{" #n "}"
#define I2C_NUMBER(n) "{" #n "}"
// each bus's GPIO matrix signals (and I2CEXT0_SDA_IN_IDX ...: the same numbers), its command registers and its FIFO
#define SDA_SIGNAL(bus) ((bus) == 0 ? I2CEXT0_SDA_OUT_IDX : I2CEXT1_SDA_OUT_IDX)
#define SCL_SIGNAL(bus) ((bus) == 0 ? I2CEXT0_SCL_OUT_IDX : I2CEXT1_SCL_OUT_IDX)
#define I2C_COMMAND(i2c, n) ((i2c)->comd[n])
#define I2C_FIFO(i2c) ((i2c)->data)
#endif

// The send and receive FIFOs hold 32 bytes each (SOC_I2C_FIFO_LEN)
#define FIFO_SIZE 32u

// The commands (i2c_ll_hw_cmd_t): byte_num 0-7, ack_en 8, ack_exp 9, ack_val 10, op_code 11-13
#define OP_WRITE 1u
#define OP_STOP 2u
#define OP_READ 3u
#define OP_END 4u
#define OP_RESTART 6u
#define COMMAND(op, bytes, ack_check, ack_level) \
    (((unsigned int)(bytes) & 0xffu) | ((ack_check) ? 0x100u : 0u) | ((ack_level) ? 0x400u : 0u) | ((op) << 11))

// Bits of INT_RAW that end a list, or say it went wrong
#define EVENT_END (I2C_TRANS_COMPLETE_INT_RAW | I2C_END_DETECT_INT_RAW)
#define EVENT_ERROR (I2C_NACK_INT_RAW | I2C_TIME_OUT_INT_RAW | I2C_ARBITRATION_LOST_INT_RAW | I2C_MST_TXFIFO_UDF_INT_RAW)
#define ALL_INTERRUPTS 0x7ffffu

static unsigned int frequency_of[BUS_COUNT]; // the bus's clock in hertz once it is open, else 0
static unsigned int period_ticks[BUS_COUNT]; // ticks (16 a microsecond) of one SCL period at that clock

static i2c_dev_t *i2c_of(chipsharp_i32 bus)
{
    return I2C_LL_GET_HW(bus);
}

// ---- Mistakes in the program ---------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the " ESPIDF_CHIP_NAME " has "
            I2C_BUSES_TEXT ". (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_pin(chipsharp_i32 bus, chipsharp_i32 pin, int scl)
{
    if (!espidf_is_pin(pin))
    {
        chipsharp_hardware_failure(scl
            ? "System.ArgumentException: GPIO {0} is not an SCL pin: " I2C_NAME(1) " can use " ESPIDF_PINS_TEXT ". "
                "(Parameter 'scl')"
            : "System.ArgumentException: GPIO {0} is not an SDA pin: " I2C_NAME(1) " can use " ESPIDF_PINS_TEXT ". "
                "(Parameter 'sda')",
            pin, bus, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus, chipsharp_i32 address)
{
    check_bus(bus);
    if (frequency_of[bus] == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: " I2C_NAME(0) " is not open: call I2c.Open("
            I2C_NUMBER(0) ", sda, scl, frequency) first.", bus, 0, 0, 0);
    }

    if (address < 0 || address > HIGHEST_ADDRESS)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C address {0} does not exist: a 7-bit address is from 0 to "
            "127 (0x7F). (Parameter 'address')", address, 0, 0, 0);
    }
}

// ---- The controller ---------------------------------------------------------------------------------------------------

static unsigned int bits_of(unsigned int value)
{
    unsigned int bits = 0;
    while (value != 0)
    {
        bits++;
        value >>= 1;
    }

    return bits;
}

// Takes the controller through a reset and sets it up as a controller at frequency_of: the clock, the timing, open-drain
// pins, the FIFOs empty, no interrupt (ESP-IDF's i2c_hal_master_init and i2c_ll_master_set_bus_timing). Never inlined:
// it is called from three places, and is large.
__attribute__((noinline)) static void start_controller(chipsharp_i32 bus)
{
    PERIPH_RCC_ATOMIC()
    {
        i2c_ll_enable_bus_clock(bus, true);
        i2c_ll_reset_register(bus);
    }

    i2c_dev_t *i2c = i2c_of(bus);
    unsigned int frequency = frequency_of[bus];
    unsigned int divider = ESPIDF_XTAL_HZ / (frequency * 1024u) + 1u;
    unsigned int clock = ESPIDF_XTAL_HZ / divider;
    unsigned int half = clock / frequency / 2u;
    unsigned int wait_high = frequency >= 80000u ? half / 2u - 2u : half / 4u;
    unsigned int high = half - wait_high;
    unsigned int hold = half / 4u;
    unsigned int sample = half / 2u;

#if CONFIG_IDF_TARGET_ARCH_RISCV
    // the crystal over the divider and the timing, through the LL (the C6's and the C5's function clock is PCR's): the
    // freestanding numbers (above); a device may hold the clock for about 10 bus cycles, 2^TIME_OUT_VALUE source cycles
    i2c_ll_set_source_clk(i2c, I2C_CLK_SRC_XTAL);
    i2c_ll_enable_controller_clock(i2c, true);
    i2c_hal_clk_config_t timing = {
        .clkm_div = (uint16_t)divider, .scl_low = (uint16_t)half, .scl_high = (uint16_t)high,
        .scl_wait_high = (uint16_t)wait_high, .sda_hold = (uint16_t)hold, .sda_sample = (uint16_t)sample,
        .setup = (uint16_t)half, .hold = (uint16_t)half, .tout = (uint16_t)(bits_of(5u * half) + 2u),
    };
    i2c_ll_master_set_bus_timing(i2c, &timing);
    // a controller (MS_MODE), open-drain pins (the C3's SDA_FORCE_OUT and SCL_FORCE_OUT 1, the C6's and C5's 0: "0: open
    // drain output"), no arbitration, MSB first, the receiver acknowledging when its FIFO is full
#if CONFIG_IDF_TARGET_ESP32C3
    i2c->ctr.val = I2C_MS_MODE | I2C_SDA_FORCE_OUT | I2C_SCL_FORCE_OUT;
#else
    i2c->ctr.val = I2C_MS_MODE;
#endif
#else
    // the crystal (SCLK_SEL 0) over the divider, the function clock on (SCLK_ACTIVE)
    i2c->clk_conf.val = ((divider - 1u) << I2C_SCLK_DIV_NUM_S) | I2C_SCLK_ACTIVE;
    i2c->scl_low_period.val = half - 1u;
    i2c->scl_high_period.val = high | (wait_high << I2C_SCL_WAIT_HIGH_PERIOD_S);
    i2c->sda_hold.val = hold - 1u;
    i2c->sda_sample.val = sample - 1u;
    i2c->scl_rstart_setup.val = half - 1u;
    i2c->scl_stop_setup.val = half - 1u;
    i2c->scl_start_hold.val = half - 1u;
    i2c->scl_stop_hold.val = half - 1u;
    // a device may hold the clock for about 10 bus cycles: 2^TIME_OUT_VALUE source cycles, as ESP-IDF sets it
    i2c->to.val = (bits_of(5u * half) + 2u) | I2C_TIME_OUT_EN;
    // a controller (MS_MODE), open-drain pins (SDA_FORCE_OUT and SCL_FORCE_OUT 1 on the S3: i2c_reg.h, "1: open drain
    // output"; i2c_ll_enable_pins_open_drain), no arbitration, MSB first, the receiver acknowledging when its FIFO is full
    i2c->ctr.val = I2C_MS_MODE | I2C_SDA_FORCE_OUT | I2C_SCL_FORCE_OUT;
#endif
    i2c->fifo_conf.val = I2C_TX_FIFO_RST | I2C_RX_FIFO_RST;
    i2c->fifo_conf.val = (FIFO_SIZE - 1u) | (0u << 5); // the FIFO's thresholds: not reached before it is full
    i2c->int_ena.val = 0;
    i2c->int_clr.val = ALL_INTERRUPTS;
    i2c->ctr.val |= I2C_CONF_UPGATE;
}

// The pin is SDA or SCL: the GPIO block's pad with its pull-up on, open-drain, high, and the peripheral's signals.
static void connect(int pin, unsigned int signal)
{
    espidf_pad(pin, 1);
    espidf_open_drain(pin, 1);
    gpio_ll_set_level(&GPIO, (uint32_t)pin, 1);
    gpio_ll_output_enable(&GPIO, (uint32_t)pin);
    espidf_connect_output(pin, signal);
    espidf_connect_input(pin, signal);
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 frequency)
{
    check_bus(bus);
    check_pin(bus, sda, 0);
    check_pin(bus, scl, 1);
    if (sda == scl)
    {
        chipsharp_hardware_failure("System.ArgumentException: SDA and SCL cannot be the same pin, GPIO {0}. (Parameter "
            "'scl')", sda, 0, 0, 0);
    }

    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: An I2C clock of {0} Hz is not one the " ESPIDF_CHIP_NAME " makes: "
            "it is from 200 to 1000000 Hz (100000 is standard mode, 400000 fast mode, 1000000 fast mode plus). (Parameter "
            "'frequency')", frequency, 0, 0, 0);
    }

    frequency_of[bus] = (unsigned int)frequency;
    period_ticks[bus] = ESPIDF_TICKS_PER_MICROSECOND * 1000000u / (unsigned int)frequency;
    start_controller(bus);
    connect(sda, SDA_SIGNAL(bus)); // and I2CEXT0_SDA_IN_IDX ...: the same numbers
    connect(scl, SCL_SIGNAL(bus));
}

// ---- Running a list of commands ------------------------------------------------------------------------------------

// The most a list of the given bytes may take, in ticks: each byte is 9 clocks, a start and a stop 2 more, a stretching
// device may add as much again, and a millisecond for the rest.
static unsigned long long limit_for(chipsharp_i32 bus, unsigned int bytes)
{
    return (unsigned long long)period_ticks[bus] * (2u * (bytes + 2u) * 9u) + 1000u * ESPIDF_TICKS_PER_MICROSECOND;
}

// Loads a list into the controller and runs it: INT_RAW cleared, then the controller's registers taken over
// (CONF_UPGATE) and the list started. Returns the INT_RAW bits that ended it: EVENT_END's or EVENT_ERROR's, or 0 when
// the controller did not finish in time.
static unsigned int run(chipsharp_i32 bus, unsigned int bytes)
{
    i2c_dev_t *i2c = i2c_of(bus);
    i2c->int_clr.val = ALL_INTERRUPTS;
    i2c->ctr.val |= I2C_CONF_UPGATE;
    i2c->ctr.val |= I2C_TRANS_START;
    unsigned long long deadline = espidf_ticks() + limit_for(bus, bytes);
    for (;;)
    {
        unsigned int raw = i2c->int_raw.val;
        if ((raw & (EVENT_END | EVENT_ERROR)) != 0)
        {
            return raw & (EVENT_END | EVENT_ERROR);
        }

        if (espidf_ticks() > deadline)
        {
            return 0;
        }
    }
}

// The controller did not finish in time, or a device held the clock: starts afresh, clocks out what a device was still
// sending, nine SCL pulses, then lets the bus go.
static int timed_out(chipsharp_i32 bus)
{
    start_controller(bus);
#if !CONFIG_IDF_TARGET_ARCH_RISCV
    i2c_dev_t *i2c = i2c_of(bus);
    i2c->scl_sp_conf.val = I2C_SCL_RST_SLV_EN | (9u << I2C_SCL_RST_SLV_NUM_S);
    i2c->ctr.val |= I2C_CONF_UPGATE;
    unsigned long long until = espidf_ticks() + (unsigned long long)period_ticks[bus] * 10u;
    while (espidf_ticks() < until)
    {
    }

    i2c->scl_sp_conf.val = 0;
    i2c->ctr.val |= I2C_CONF_UPGATE;
#endif
    return 0;
}

// Waits until the bus is free (SR's BUS_BUSY clear), at most as long as a list of no bytes may take: whether it is.
__attribute__((noinline)) static int bus_free(chipsharp_i32 bus)
{
    i2c_dev_t *i2c = i2c_of(bus);
    unsigned long long deadline = espidf_ticks() + limit_for(bus, 0);
    while ((i2c->sr.val & I2C_BUS_BUSY) != 0)
    {
        if (espidf_ticks() > deadline)
        {
            return 0;
        }
    }

    return 1;
}

// A device did not answer or refused a byte: the controller's own STOP frees the bus (or, should it not, a STOP of the
// runtime's), then the FIFOs are emptied of what the list left. A bus that stays busy is stuck: recovered as after a
// time-out.
static int refused(chipsharp_i32 bus)
{
    i2c_dev_t *i2c = i2c_of(bus);
    if (!bus_free(bus))
    {
        I2C_COMMAND(i2c, 0).val = COMMAND(OP_STOP, 0, 0, 0);
        unsigned int events = run(bus, 0);
        if ((events & I2C_TRANS_COMPLETE_INT_RAW) == 0 || !bus_free(bus))
        {
            return timed_out(bus);
        }
    }

    i2c->fifo_conf.val |= I2C_TX_FIFO_RST | I2C_RX_FIFO_RST;
    i2c->fifo_conf.val &= ~(I2C_TX_FIFO_RST | I2C_RX_FIFO_RST);
    return 0;
}

// What an ended list says about the transfer: 1 to go on, else the transfer's result (0).
static int after(chipsharp_i32 bus, unsigned int events)
{
    if (events == 0 || (events & I2C_TIME_OUT_INT_RAW) != 0)
    {
        return timed_out(bus);
    }

    if ((events & EVENT_ERROR) != 0)
    {
        return refused(bus);
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 stop)
{
    check_open(bus, address);
    if (count <= 0)
    {
        return 0;
    }

    i2c_dev_t *i2c = i2c_of(bus);
    chipsharp_i32 sent = 0;
    int first = 1;
    while (sent < count)
    {
        unsigned int room = FIFO_SIZE - (first ? 1u : 0u);
        unsigned int chunk = (unsigned int)(count - sent) < room ? (unsigned int)(count - sent) : room;
        int last = sent + (chipsharp_i32)chunk == count;
        unsigned int command = 0;
        if (first)
        {
            I2C_COMMAND(i2c, command++).val = COMMAND(OP_RESTART, 0, 0, 0);
            I2C_FIFO(i2c).val = ((unsigned int)address << 1) | 0u;
        }

        I2C_COMMAND(i2c, command++).val = COMMAND(OP_WRITE, chunk + (first ? 1u : 0u), 1, 0);
        I2C_COMMAND(i2c, command).val = last && stop ? COMMAND(OP_STOP, 0, 0, 0) : COMMAND(OP_END, 0, 0, 0);
        for (unsigned int i = 0; i < chunk; i++)
        {
            I2C_FIFO(i2c).val = data[sent + (chipsharp_i32)i];
        }

        if (!after(bus, run(bus, chunk + 1u)))
        {
            return 0;
        }

        sent += (chipsharp_i32)chunk;
        first = 0;
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus, address);
    if (count <= 0)
    {
        return 0;
    }

    i2c_dev_t *i2c = i2c_of(bus);
    chipsharp_i32 got = 0;
    int first = 1;
    while (got < count)
    {
        unsigned int chunk = (unsigned int)(count - got) < FIFO_SIZE ? (unsigned int)(count - got) : FIFO_SIZE;
        int last = got + (chipsharp_i32)chunk == count;
        unsigned int command = 0;
        if (first)
        {
            I2C_COMMAND(i2c, command++).val = COMMAND(OP_RESTART, 0, 0, 0);
            I2C_COMMAND(i2c, command++).val = COMMAND(OP_WRITE, 1, 1, 0);
            I2C_FIFO(i2c).val = ((unsigned int)address << 1) | 1u;
        }

        // every byte is acknowledged but the last of the whole read, which the controller leaves unacknowledged
        if (last)
        {
            if (chunk > 1)
            {
                I2C_COMMAND(i2c, command++).val = COMMAND(OP_READ, chunk - 1u, 0, 0);
            }

            I2C_COMMAND(i2c, command++).val = COMMAND(OP_READ, 1, 0, 1);
            I2C_COMMAND(i2c, command).val = COMMAND(OP_STOP, 0, 0, 0);
        }
        else
        {
            I2C_COMMAND(i2c, command++).val = COMMAND(OP_READ, chunk, 0, 0);
            I2C_COMMAND(i2c, command).val = COMMAND(OP_END, 0, 0, 0);
        }

        if (!after(bus, run(bus, chunk + 1u)))
        {
            return 0;
        }

        for (unsigned int i = 0; i < chunk; i++)
        {
            data[got + (chipsharp_i32)i] = (chipsharp_u8)(I2C_FIFO(i2c).val & I2C_FIFO_RDATA);
        }

        got += (chipsharp_i32)chunk;
        first = 0;
    }

    return 1;
}

#endif
