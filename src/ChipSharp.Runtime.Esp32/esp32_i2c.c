// ChipSharp runtime for the Espressif ESP32: its I2C controllers, ChipSharp.Hardware.I2c, as a controller (master).
//
// Freestanding, like esp32_runtime.c. Bus 0 is I2C0 (0x3ff53000) and bus 1 I2C1 (0x3ff67000) (TRM v5, chapter 21). Their
// pins go through the GPIO matrix (gpio_sig_map.h: I2CEXT0_SCL 29, I2CEXT0_SDA 30, I2CEXT1_SCL 95, I2CEXT1_SDA 96, each an
// output and an input signal), so SDA and SCL can be any two pins that can drive (the board's "i2c" table says which a
// program may use; GPIO21 SDA and GPIO22 SCL are the DevKitC's usual ones).
//
//   ChipSharp_Runtime_I2cOpen     I2c.Open: the controller reset and set up at the clock asked for (from the APB, 1221 to
//                                 1000000 Hz: 100000 is standard mode, 400000 fast mode), SDA and SCL open-drain with
//                                 their pull-ups on
//   ChipSharp_Runtime_I2cWrite    I2c.Write, and WriteRead's write, which ends without a stop
//   ChipSharp_Runtime_I2cRead     I2c.Read, Probe, and WriteRead's read, which starts with a repeated start
//
// How the controller works (TRM 21.3, ESP-IDF's i2c_ll.h for the ESP32, i2c_master.c and the legacy driver/i2c/i2c.c): a
// transfer is a list of up to 16 commands in I2C_COMD0-15, the ESP32's own: RSTART (op_code 0), WRITE n bytes (1, the
// acknowledgement checked), READ n bytes (2, with the acknowledgement to give), STOP (3), END (4: the controller holds SCL
// low and waits for the next list), byte_num bits 0-7, ack_en 8, ack_exp 9, ack_val 10, op_code 11-13 (i2c_ll_hw_cmd_t;
// the later chips' codes differ). CTR's TRANS_START runs the list, INT_RAW says how it ended (polled, no interrupt):
// TRANS_COMPLETE after a STOP, END_DETECT at an END, ACK_ERR when a device did not acknowledge, TIME_OUT when SCL stayed
// low longer than the TO register's APB cycles, ARBITRATION_LOST. The bytes to write go into the 32-byte TX FIFO, the
// first after RSTART the address byte; read bytes come into the 32-byte RX FIFO. A longer transfer is several lists, each
// ending with END, as ESP-IDF fills them (from command 0 again each time); a write without a stop ends with END too, and
// the next transfer's RSTART is then the repeated start.
//
// The ESP32's own quirks, as ESP-IDF works round them:
//   - The FIFO. The TRM (v5.9, 21.3.2) says the controller "only supports NON-FIFO mode" (its RAM at base + 0x100);
//     ESP-IDF uses the FIFO all the same (FIFO_CONF's NONFIFO_EN and FIFO_ADDR_CFG_EN 0: i2c_ll_enable_fifo_mode) with two
//     rules: the TX FIFO is written through its AHB address, 0x6001301c and 0x6002701c (i2c_ll_write_txfifo), and the RX
//     FIFO read through its DPORT address (i2c_ll_read_rxfifo: "Known issue that hardware read fifo will cause data lose,
//     (fifo pointer jump over a random address) use `DPORT_REG_READ` can avoid this issue").
//   - A NACK. With ack_en set, a byte the device does not acknowledge raises ACK_ERR and the controller stops the list
//     (TRM 21.3.5) without a STOP: the bus stays taken. The runtime then sends one itself (COMD0 a STOP, as ESP-IDF's
//     s_i2c_send_commands does "for i2c nack detected") and waits for the bus to be free (SR's BUS_BUSY); the transfer
//     says 0. After ten NACKs in a row the controller is reset as below (ESP-IDF's I2C_ACKERR_CNT_MAX: "Sometimes when the
//     FSM get stuck, the ACK_ERR interrupt will occur endlessly until we reset the FSM and clear bus").
//   - A stuck bus. The ESP32 has no FSM_RST and no hardware bus clear (i2c_ll_master_fsm_rst and i2c_ll_master_clr_bus:
//     "ESP32 do not support"). After a time-out (a device held SCL past TO, or the list did not end within the time the
//     bytes take, twice over, and a millisecond), or when the bus is busy before a transfer that does not continue one,
//     the runtime does what ESP-IDF's i2c_hw_fsm_reset does on the ESP32: the controller reset through DPORT and set up
//     again, and the bus cleared by hand (s_i2c_master_clear_bus; TRM 21.3.5: a device holding SDA low "can simply
//     release it by sending it nine SCL clock signals at the most"): SDA and SCL plain open-drain GPIOs, up to nine clocks
//     of 10 microseconds while SDA reads low, then a STOP (SDA low to high with SCL high), the pins the controller's again.
//   - The SCL stretch timeout is the TO register's 20 bits of APB cycles (i2c_ll_set_tout; not the later chips' 2^n):
//     ten bus clocks here (i2c_ll_master_cal_bus_clk's "default we set the timeout value to 10 bus cycles").
//
// The clock: no divider on the ESP32; the APB (40 MHz here) counts SCL's half periods (i2c_ll_master_cal_bus_clk): SCL is
// low for SCL_LOW_PERIOD + 1 cycles and high for SCL_HIGH_PERIOD + 6 + the SCL filter's threshold (TRM Table 21.3-1, with
// the filter on and a threshold of 7, ESP-IDF's default glitch_ignore_cnt), so a half period of h cycles is LOW h - 1 and
// HIGH h - 13 (i2c_ll_master_set_bus_timing); h is rounded up, so the clock is the nearest at or below the one asked for
// (exact for 100000 and 400000: 200 and 50 cycles). SDA's hold and sample points half of h, the start and stop setups and
// holds h, each at most 1023 cycles, as those registers have 10 bits (the stop hold 14). The SDA filter on too (the same
// threshold).
//
// A bus, pin or frequency the chip does not have, an address of more than 7 bits, or a bus that is not open stop the
// program with a message (chipsharp_hardware_failure, esp32_failures.c).

#include "chipsharp_hardware.h"
#include "esp32_chip.h"
#include "esp32_bus.h"

#define BUS_COUNT 2
#define FREQUENCY_MIN 1221           // a half period of 16383 APB cycles (14 bits)
#define FREQUENCY_MAX 1000000
#define TIMING_MAX 1023u             // the 10-bit setup, hold and sample fields' most (start_controller)
#define HIGHEST_ADDRESS 127
#define FIFO_SIZE 32u                // SOC_I2C_FIFO_LEN
#define FILTER_THRESHOLD 7u          // i2c_master.c's default glitch_ignore_cnt
#define NACKS_BEFORE_RESET 10u       // I2C_ACKERR_CNT_MAX
#define CLEAR_HALF_PERIOD 5u         // microseconds: s_i2c_master_clear_bus's "use standard 100kHz data rate"
#define CLEAR_CLOCKS 9u

// A bus's registers, from its base (I2C0's and I2C1's have the same layout)
#define I2C_REG(base, offset) (*(volatile uint32_t *)(__UINTPTR_TYPE__)((base) + (offset)))
#define SCL_LOW_PERIOD 0x00u
#define CTR 0x04u
#define SR 0x08u
#define TO 0x0cu
#define FIFO_CONF 0x18u
#define DATA 0x1cu
#define INT_RAW 0x20u
#define INT_CLR 0x24u
#define INT_ENA 0x28u
#define SDA_HOLD 0x30u
#define SDA_SAMPLE 0x34u
#define SCL_HIGH_PERIOD 0x38u
#define SCL_START_HOLD 0x40u
#define SCL_RSTART_SETUP 0x44u
#define SCL_STOP_HOLD 0x48u
#define SCL_STOP_SETUP 0x4cu
#define SCL_FILTER_CFG 0x50u
#define SDA_FILTER_CFG 0x54u
#define COMD0 0x58u

// The commands (i2c_ll_hw_cmd_t, the ESP32's op_codes)
#define OP_RSTART 0u
#define OP_WRITE 1u
#define OP_READ 2u
#define OP_STOP 3u
#define OP_END 4u
#define COMMAND(op, bytes, ack_check, ack_level) \
    (((unsigned int)(bytes) & 0xffu) | ((ack_check) ? 0x100u : 0u) | ((ack_level) ? 0x400u : 0u) | ((op) << 11))

// Bits of INT_RAW that end a list, or say it went wrong
#define EVENT_END (I2C0_INT_RAW_TRANS_COMPLETE_INT_RAW_MASK | I2C0_INT_RAW_END_DETECT_INT_RAW_MASK)
#define EVENT_NACK I2C0_INT_RAW_ACK_ERR_INT_RAW_MASK
#define EVENT_STUCK (I2C0_INT_RAW_TIME_OUT_INT_RAW_MASK | I2C0_INT_RAW_ARBITRATION_LOST_INT_RAW_MASK)
#define ALL_INTERRUPTS 0x1fffu

struct i2c
{
    uint32_t base;
    uint32_t clock;          // DPORT_PERIP_CLK_EN's (and _RST_EN's) bit
    unsigned char scl_signal, sda_signal;
};

static const struct i2c buses[BUS_COUNT] =
{
    { I2C0_SCL_LOW_PERIOD_ADDRESS, DPORT_PERIP_CLK_EN_I2C0_EXT0_CLK_EN_MASK, 29, 30 },
    { I2C1_SCL_LOW_PERIOD_ADDRESS, DPORT_PERIP_CLK_EN_I2C_EXT1_CLK_EN_MASK, 95, 96 },
};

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
    if (!esp32_output_pin(pin))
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

// The controller reset and set up as a controller at the bus's clock (ESP-IDF's i2c_hal_master_init,
// i2c_ll_master_set_bus_timing and i2c_ll_master_set_filter): open-drain outputs (CTR's SDA_FORCE_OUT and SCL_FORCE_OUT:
// i2c_ll_enable_pins_open_drain), MSB first, the FIFO mode, the FIFOs empty, no interrupt.
static void start_controller(chipsharp_i32 bus)
{
    const struct i2c *i2c = &buses[bus];
    struct bus_state *state = &states[bus];
    uint32_t base = i2c->base;
    unsigned int half = state->half;
    esp32_peripheral_reset(i2c->clock);
    I2C_REG(base, CTR) = I2C0_CTR_MS_MODE_MASK | I2C0_CTR_SDA_FORCE_OUT_MASK | I2C0_CTR_SCL_FORCE_OUT_MASK;
    I2C_REG(base, SCL_FILTER_CFG) = I2C0_SCL_FILTER_CFG_SCL_FILTER_EN_MASK | FILTER_THRESHOLD;
    I2C_REG(base, SDA_FILTER_CFG) = I2C0_SCL_FILTER_CFG_SCL_FILTER_EN_MASK | FILTER_THRESHOLD;
    I2C_REG(base, SCL_LOW_PERIOD) = half - 1u;
    I2C_REG(base, SCL_HIGH_PERIOD) = half - (6u + FILTER_THRESHOLD);
    // SDA_HOLD, SDA_SAMPLE, SCL_RSTART_SETUP, SCL_STOP_SETUP and SCL_START_HOLD have 10 bits (the SVD; ESP-IDF's
    // i2c_struct.h for the ESP32, time:10), SCL_STOP_HOLD 14: below 19551 Hz half a clock is more than 1023 cycles, which
    // those fields would wrap to a few, so they take 1023 (25.6 us, past I2C's 4.7 us setup and 4 us hold times at any
    // speed, and inside the half clock, so SDA is still sampled while SCL is high)
    I2C_REG(base, SDA_HOLD) = half / 2u > TIMING_MAX ? TIMING_MAX : half / 2u;
    I2C_REG(base, SDA_SAMPLE) = half / 2u > TIMING_MAX ? TIMING_MAX : half / 2u;
    I2C_REG(base, SCL_RSTART_SETUP) = half > TIMING_MAX ? TIMING_MAX : half;
    I2C_REG(base, SCL_STOP_SETUP) = half > TIMING_MAX ? TIMING_MAX : half;
    I2C_REG(base, SCL_START_HOLD) = half > TIMING_MAX ? TIMING_MAX : half;
    I2C_REG(base, SCL_STOP_HOLD) = half;
    I2C_REG(base, TO) = half * 20u; // ten bus clocks
    I2C_REG(base, FIFO_CONF) = I2C0_FIFO_CONF_TX_FIFO_RST_MASK | I2C0_FIFO_CONF_RX_FIFO_RST_MASK;
    I2C_REG(base, FIFO_CONF) = I2C0_FIFO_CONF_RXFIFO_FULL_THRHD(FIFO_SIZE - 1u);
    I2C_REG(base, INT_ENA) = 0;
    I2C_REG(base, INT_CLR) = ALL_INTERRUPTS;
    state->holding = 0;
    state->stuck = 0;
    state->nacks = 0;
}

// The pin is SDA or SCL: the GPIO matrix's pad with its pull-up on, open-drain, the signal driven and read.
static void connect(int pin, unsigned int signal)
{
    unsigned int ps = esp32_interrupts_off();
    esp32_select(chipsharp_esp32_pad(pin), ESP32_IO_MUX_GPIO, 1);
    esp32_open_drain(pin, 1);
    ESP32_GPIO_OUT_SET(ESP32_BANK(pin)) = ESP32_BIT(pin);
    esp32_connect_output(pin, signal);
    esp32_connect_input(pin, signal);
    esp32_interrupts_back(ps);
}

static void connect_pins(chipsharp_i32 bus)
{
    connect(states[bus].sda, buses[bus].sda_signal);
    connect(states[bus].scl, buses[bus].scl_signal);
}

// A plain open-drain GPIO line of the bus, for the bus clear: released (high) or pulled low.
static void line(int pin, int high)
{
    if (high)
    {
        ESP32_GPIO_OUT_SET(ESP32_BANK(pin)) = ESP32_BIT(pin);
    }
    else
    {
        ESP32_GPIO_OUT_CLEAR(ESP32_BANK(pin)) = ESP32_BIT(pin);
    }
}

// The bus cleared by hand, then the controller reset and set up again (ESP-IDF's i2c_hw_fsm_reset on a chip without
// SOC_I2C_SUPPORT_HW_FSM_RST, and s_i2c_master_clear_bus): a device that holds SDA low (it was sending when a transfer
// was cut) lets go at the end of its byte, within nine clocks; the STOP ends what it thinks is going on.
static void recover(chipsharp_i32 bus)
{
    struct bus_state *state = &states[bus];
    int sda = state->sda;
    int scl = state->scl;
    unsigned int ps = esp32_interrupts_off();
    ESP32_GPIO_OUT_SEL(sda) = ESP32_SIMPLE_GPIO_OUTPUT;
    ESP32_GPIO_OUT_SEL(scl) = ESP32_SIMPLE_GPIO_OUTPUT;
    esp32_interrupts_back(ps);
    line(scl, 0);
    line(sda, 1);
    esp32_spin_microseconds(CLEAR_HALF_PERIOD);
    for (unsigned int clocks = 0; clocks < CLEAR_CLOCKS && (ESP32_GPIO_IN(ESP32_BANK(sda)) & ESP32_BIT(sda)) == 0; clocks++)
    {
        line(scl, 1);
        esp32_spin_microseconds(CLEAR_HALF_PERIOD);
        line(scl, 0);
        esp32_spin_microseconds(CLEAR_HALF_PERIOD);
    }

    line(sda, 0); // set up for the STOP
    line(scl, 1);
    esp32_spin_microseconds(CLEAR_HALF_PERIOD);
    line(sda, 1); // the STOP: SDA low to high with SCL high
    esp32_spin_microseconds(CLEAR_HALF_PERIOD);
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
            "from 1221 to 1000000 Hz (100000 is standard mode, 400000 fast mode). (Parameter 'frequency')",
            frequency, 0, 0, 0);
    }

    struct bus_state *state = &states[bus];
    if (state->frequency != 0 && (state->sda != sda || state->scl != scl))
    {
        // the pins it was open on before are no longer the bus's
        ESP32_GPIO_OUT_SEL(state->sda) = ESP32_SIMPLE_GPIO_OUTPUT;
        ESP32_GPIO_OUT_SEL(state->scl) = ESP32_SIMPLE_GPIO_OUTPUT;
        ChipSharp_Runtime_PinInput(state->sda);
        ChipSharp_Runtime_PinInput(state->scl);
    }

    state->frequency = (unsigned int)frequency;
    state->half = (ESP32_APB_HZ + 2u * (unsigned int)frequency - 1u) / (2u * (unsigned int)frequency);
    state->sda = (signed char)sda;
    state->scl = (signed char)scl;
    start_controller(bus);
    connect_pins(bus);
}

// ---- Running a list of commands ------------------------------------------------------------------------------------

static void set_command(uint32_t base, unsigned int index, unsigned int command)
{
    I2C_REG(base, COMD0 + 4u * index) = command;
}

// A byte into the TX FIFO, through its AHB address (above).
static void fifo_write(uint32_t base, unsigned int value)
{
    *(volatile uint32_t *)(__UINTPTR_TYPE__)ESP32_AHB(base + DATA) = value;
}

// The most a list of the given bytes may take, in TIMG0's ticks: each byte is 9 clocks, a start and a stop 2 more, a
// stretching device may add as much again, and a millisecond for the rest.
static unsigned long long limit_for(const struct bus_state *state, unsigned int bytes)
{
    unsigned long long clock_ticks = (unsigned long long)state->half * 2u * ESP32_TICKS_PER_MICROSECOND
        / (ESP32_APB_HZ / 1000000u);
    return clock_ticks * (2u * (bytes + 2u) * 9u) + 1000u * ESP32_TICKS_PER_MICROSECOND;
}

// Runs the list loaded: INT_RAW cleared, TRANS_START, then INT_RAW polled. Returns the bits that ended it (EVENT_END's,
// EVENT_NACK, EVENT_STUCK's), or 0 when the controller did not end it in time.
static unsigned int run(chipsharp_i32 bus, unsigned int bytes)
{
    uint32_t base = buses[bus].base;
    I2C_REG(base, INT_CLR) = ALL_INTERRUPTS;
    I2C_REG(base, CTR) |= I2C0_CTR_TRANS_START_MASK;
    unsigned long long deadline = esp32_ticks() + limit_for(&states[bus], bytes);
    for (;;)
    {
        unsigned int raw = I2C_REG(base, INT_RAW) & (EVENT_END | EVENT_NACK | EVENT_STUCK);
        if (raw != 0)
        {
            return raw;
        }

        if (esp32_ticks() > deadline)
        {
            return 0;
        }
    }
}

// What an ended list says about the transfer: 1 to go on, else the transfer's result, 0. A device that refused (NACK):
// a STOP sent and the bus waited for; one that held the clock, or a controller that did not end in time: the bus
// recovered before the next transfer.
static int after(chipsharp_i32 bus, unsigned int events, int ends_with_end)
{
    struct bus_state *state = &states[bus];
    uint32_t base = buses[bus].base;
    if (events == 0 || (events & EVENT_STUCK) != 0)
    {
        state->stuck = 1;
        return 0;
    }

    if ((events & EVENT_NACK) != 0)
    {
        state->holding = 0;
        set_command(base, 0, COMMAND(OP_STOP, 0, 0, 0));
        unsigned int stop = run(bus, 0);
        unsigned long long deadline = esp32_ticks() + limit_for(state, 0);
        while ((I2C_REG(base, SR) & I2C0_SR_BUS_BUSY_MASK) != 0 && esp32_ticks() <= deadline)
        {
        }

        if ((stop & I2C0_INT_RAW_TRANS_COMPLETE_INT_RAW_MASK) == 0 || (I2C_REG(base, SR) & I2C0_SR_BUS_BUSY_MASK) != 0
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
    if (state->stuck || (!state->holding && (I2C_REG(buses[bus].base, SR) & I2C0_SR_BUS_BUSY_MASK) != 0))
    {
        recover(bus);
    }

    uint32_t base = buses[bus].base;
    I2C_REG(base, FIFO_CONF) |= I2C0_FIFO_CONF_TX_FIFO_RST_MASK | I2C0_FIFO_CONF_RX_FIFO_RST_MASK;
    I2C_REG(base, FIFO_CONF) &= ~(I2C0_FIFO_CONF_TX_FIFO_RST_MASK | I2C0_FIFO_CONF_RX_FIFO_RST_MASK);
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
    uint32_t base = buses[bus].base;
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
            set_command(base, command++, COMMAND(OP_RSTART, 0, 0, 0));
            fifo_write(base, ((unsigned int)address << 1) | 0u);
        }

        for (unsigned int i = 0; i < chunk; i++)
        {
            fifo_write(base, data[sent + (chipsharp_i32)i]);
        }

        int ends_with_end = !(last && stop);
        set_command(base, command++, COMMAND(OP_WRITE, chunk + (first ? 1u : 0u), 1, 0));
        set_command(base, command, ends_with_end ? COMMAND(OP_END, 0, 0, 0) : COMMAND(OP_STOP, 0, 0, 0));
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
    uint32_t base = buses[bus].base;
    chipsharp_i32 got = 0;
    int first = 1;
    while (got < count)
    {
        unsigned int chunk = (unsigned int)(count - got) < FIFO_SIZE ? (unsigned int)(count - got) : FIFO_SIZE;
        int last = got + (chipsharp_i32)chunk == count;
        unsigned int command = 0;
        if (first)
        {
            set_command(base, command++, COMMAND(OP_RSTART, 0, 0, 0));
            set_command(base, command++, COMMAND(OP_WRITE, 1, 1, 0));
            fifo_write(base, ((unsigned int)address << 1) | 1u);
        }

        // every byte is acknowledged but the last of the whole read, which the controller leaves unacknowledged
        if (last)
        {
            if (chunk > 1)
            {
                set_command(base, command++, COMMAND(OP_READ, chunk - 1u, 0, 0));
            }

            set_command(base, command++, COMMAND(OP_READ, 1, 0, 1));
            set_command(base, command, COMMAND(OP_STOP, 0, 0, 0));
        }
        else
        {
            set_command(base, command++, COMMAND(OP_READ, chunk, 0, 0));
            set_command(base, command, COMMAND(OP_END, 0, 0, 0));
        }

        if (!after(bus, run(bus, chunk + 1u), !last))
        {
            return 0;
        }

        // the RX FIFO through its DPORT address, the interrupts masked (above)
        unsigned int ps = esp32_interrupts_off();
        for (unsigned int i = 0; i < chunk; i++)
        {
            data[got + (chipsharp_i32)i] = (chipsharp_u8)(I2C_REG(base, DATA) & I2C0_DATA_FIFO_RDATA_MASK);
        }

        esp32_interrupts_back(ps);
        got += (chipsharp_i32)chunk;
        first = 0;
    }

    states[bus].nacks = 0;
    return 1;
}
