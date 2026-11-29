// ChipSharp runtime for Espressif's chips: the I2C controllers, ChipSharp.Hardware.I2c, as controllers (masters), shared
// by the ESP32-C5 and the ESP32-S3.
//
// Freestanding, like the layer's other files. The C5 has one I2C controller for programs, bus 0 (I2C0 at 0x60004000; the
// other, LP_I2C, belongs to the low-power core); the S3 has two, buses 0 and 1 (I2C0 at 0x60013000, I2C1 at 0x60027000:
// soc_caps.h SOC_HP_I2C_NUM). Their pins go through the GPIO matrix, so SDA and SCL can be any two GPIOs (the target's
// "i2c" table, and the board's, say which a program may use).
//
//   ChipSharp_Runtime_I2cOpen     I2c.Open: the controller reset and set up as a controller at the clock asked for (from
//                                 the crystal, 200 to 1000000 Hz), SDA and SCL open-drain with their pull-ups on
//   ChipSharp_Runtime_I2cWrite    I2c.Write, and WriteRead's write, which ends without a stop
//   ChipSharp_Runtime_I2cRead     I2c.Read, Probe, and WriteRead's read, which starts with a repeated start
//
// The two chips' controllers are the same generation, register for register (the two SVDs compared field by field: every
// register the runtime uses at the same offset with the same fields; the C5 adds a slave interrupt): the same code drives
// both, with each chip's differences its data (espressif.h): its buses and their bases, their GPIO matrix signals, where
// their clocks are (the C5's PCR_I2C_CONF and PCR_I2C_SCLK_CONF, the S3's SYSTEM_PERIP_CLK_EN0 and _RST_EN0 and the
// controller's own I2C_CLK_CONF), CTR's open-drain bits (the C5's SDA_FORCE_OUT and SCL_FORCE_OUT are 0 for open-drain, the
// S3's 1: each SVD says so, and ESP-IDF's i2c_ll_enable_pins_open_drain writes !enable_od on the C5 and enable_od on the
// S3), and whether a stuck bus is cleared (below).
//
// How the controller works (the C5's TRM 27, the S3's TRM 27; ESP-IDF's i2c_ll.h and i2c_master.c): a transfer is a list
// of up to 8 commands in I2C_COMD0-7 (RESTART, WRITE n bytes with the acknowledgement checked, READ n bytes with an
// acknowledgement level, STOP, END) and the bytes to write in the 32-byte send FIFO; I2C_CTR's TRANS_START runs the list.
// The controller reports in I2C_INT_RAW (this runtime polls it, no interrupt): TRANS_COMPLETE after a STOP, END_DETECT at
// an END (the controller waits there, the clock held low, for the next list), NACK when a device did not acknowledge,
// TIME_OUT when SCL stayed low longer than I2C_TO says (a device holding the clock). A longer transfer than a FIFO holds
// is several lists, each ending with END; a write without a stop ends with END too, and the next transfer's RESTART is
// then the repeated start. The state machines' own time-outs (SCL_ST_TIME_OUT and SCL_MAIN_ST_TIME_OUT) stay as the reset
// leaves them, 2^16 source clocks; the runtime's own limit for a list (below) comes first.
//
// The clock: the crystal (the C5's 48 MHz, the S3's 40 MHz) over the integer divider I2C_SCLK_DIV_NUM + 1, and a half
// period of that many cycles in the SCL low and high registers, as ESP-IDF's i2c_ll_master_cal_bus_clk works them out
// (the same on both); the frequency is the nearest that division gives: 100000 and 400000 exactly with either crystal
// (the S3's: no divider, 200 source cycles a half period at 100 kHz, 50 at 400 kHz).
//
// A device that did not answer its address or refused a byte: the controller stops the list there and sends a STOP
// itself (both TRMs, 27.4.9: "the master will generate an I2C_NACK_INT interrupt and a STOP condition"), which the runtime
// waits for (SR's BUS_BUSY), as ESP-IDF's s_i2c_send_commands does (i2c_ll_is_bus_busy) without resetting anything;
// should the bus stay busy, a STOP of its own (ESP-IDF's, when a NACK comes with more of a transfer to go); the transfer
// says 0. Nothing is reset for it: ESP-IDF resets the controller (s_i2c_hw_fsm_reset: FSM_RST on the C5; on the S3, whose
// FSM_RST does not do it, soc_caps.h "FSM_RST only resets the FSM, not using it", the whole controller) only after a
// time-out or on a bus still busy. A device that held the clock too long, a controller that did not finish within a time
// limit, or a bus that a STOP did not free: the controller is reset and set up afresh, so that a transfer never waits for
// ever; on the S3 the bus is cleared too, nine SCL pulses (SCL_SP_CONF's SCL_RST_SLV_EN,
// I2C_LL_RESET_SLV_SCL_PULSE_NUM_DEFAULT), which free a device that was left holding SDA low in the middle of a byte
// (ESP-IDF's s_i2c_master_clear_bus, SOC_I2C_SUPPORT_HW_CLR_BUS). A bus, pin or frequency the chip does not have, an
// address of more than 7 bits, or a bus that is not open stop the program with a message (chipsharp_hardware_failure,
// espressif_failures.c).

#include "chipsharp_hardware.h"
#include "espressif.h"

#define BUS_COUNT ESP_I2C_BUSES
#define FREQUENCY_MIN 200
#define FREQUENCY_MAX 1000000
#define HIGHEST_ADDRESS 127

// The bus a state or register is of: always 0 on a chip with one (bus is then 0 once it is checked)
#define BUS(bus) (ESP_I2C_BUSES == 1 ? 0 : (int)(bus))

// The bus's register: the same offset from its controller's base as I2C0's from I2C0's
#define I2C(bus, reg) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(ESP_I2C_BASE(BUS(bus)) \
    + ((reg##_ADDRESS) - I2C0_SCL_LOW_PERIOD_ADDRESS)))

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
#define EVENT_END (I2C0_INT_RAW_TRANS_COMPLETE_INT_RAW_MASK | I2C0_INT_RAW_END_DETECT_INT_RAW_MASK)
#define EVENT_ERROR (I2C0_INT_RAW_NACK_INT_RAW_MASK | I2C0_INT_RAW_TIME_OUT_INT_RAW_MASK \
    | I2C0_INT_RAW_ARBITRATION_LOST_INT_RAW_MASK | I2C0_INT_RAW_MST_TXFIFO_UDF_INT_RAW_MASK)
#define ALL_INTERRUPTS 0x7ffffu

static unsigned int frequency_of[BUS_COUNT];  // the bus's clock in hertz once it is open, else 0
static unsigned int period_ticks[BUS_COUNT];  // SYSTIMER ticks (16 a microsecond) of one SCL period at that clock

static unsigned int command_register(chipsharp_i32 bus, unsigned int index)
{
    return ESP_I2C_BASE(BUS(bus)) + (I2C0_COMD0_ADDRESS - I2C0_SCL_LOW_PERIOD_ADDRESS) + 4u * index;
}

static void set_command(chipsharp_i32 bus, unsigned int index, unsigned int command)
{
    *(volatile uint32_t *)(__UINTPTR_TYPE__)command_register(bus, index) = command;
}

// ---- Mistakes in the program ---------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the " ESP_CHIP_NAME " has "
            ESP_I2C_BUSES_TEXT ". (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_pin(chipsharp_i32 bus, chipsharp_i32 pin, int scl)
{
    if (!esp_is_pin(pin))
    {
        chipsharp_hardware_failure(scl
            ? "System.ArgumentException: GPIO {0} is not an SCL pin: " ESP_I2C_NAME(1) " can use " ESP_PINS_TEXT ". "
                "(Parameter 'scl')"
            : "System.ArgumentException: GPIO {0} is not an SDA pin: " ESP_I2C_NAME(1) " can use " ESP_PINS_TEXT ". "
                "(Parameter 'sda')",
            pin, BUS(bus), 0, 0);
    }
}

static void check_open(chipsharp_i32 bus, chipsharp_i32 address)
{
    check_bus(bus);
    if (frequency_of[BUS(bus)] == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: " ESP_I2C_NAME(0) " is not open: call I2c.Open("
            ESP_I2C_NUMBER(0) ", sda, scl, frequency) first.", BUS(bus), 0, 0, 0);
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
    esp_i2c_reset(BUS(bus));

    unsigned int source = esp_i2c_source_hz();
    unsigned int divider = source / (frequency_of[BUS(bus)] * 1024u) + 1u;
    unsigned int clock = source / divider;
    unsigned int half = clock / frequency_of[BUS(bus)] / 2u;
    unsigned int wait_high = frequency_of[BUS(bus)] >= 80000u ? half / 2u - 2u : half / 4u;
    unsigned int high = half - wait_high;
    unsigned int hold = half / 4u;
    unsigned int sample = half / 2u;

    esp_i2c_divider(BUS(bus), divider - 1u); // the crystal over the divider
    I2C(bus, I2C0_SCL_LOW_PERIOD) = half - 1u;
    I2C(bus, I2C0_SCL_HIGH_PERIOD) = high | (wait_high << I2C0_SCL_HIGH_PERIOD_SCL_WAIT_HIGH_PERIOD_POS);
    I2C(bus, I2C0_SDA_HOLD) = hold - 1u;
    I2C(bus, I2C0_SDA_SAMPLE) = sample - 1u;
    I2C(bus, I2C0_SCL_RSTART_SETUP) = half - 1u;
    I2C(bus, I2C0_SCL_STOP_SETUP) = half - 1u;
    I2C(bus, I2C0_SCL_START_HOLD) = half - 1u;
    I2C(bus, I2C0_SCL_STOP_HOLD) = half - 1u;
    // a device may hold the clock for about 10 bus cycles: 2^TIME_OUT_VALUE source cycles, as ESP-IDF sets it
    I2C(bus, I2C0_TO) = (bits_of(5u * half) + 2u) | I2C0_TO_TIME_OUT_EN_MASK;
    // a controller (MS_MODE), open-drain pins (the chip's SDA_FORCE_OUT and SCL_FORCE_OUT), no arbitration, MSB first,
    // the receiver acknowledging when its FIFO is full
    I2C(bus, I2C0_CTR) = I2C0_CTR_MS_MODE_MASK | ESP_I2C_OPEN_DRAIN;
    I2C(bus, I2C0_FIFO_CONF) = I2C0_FIFO_CONF_TX_FIFO_RST_MASK | I2C0_FIFO_CONF_RX_FIFO_RST_MASK;
    I2C(bus, I2C0_FIFO_CONF) = (FIFO_SIZE - 1u) | (0u << 5); // the FIFO's thresholds: not reached before it is full
    I2C(bus, I2C0_INT_ENA) = 0;
    I2C(bus, I2C0_INT_CLR) = ALL_INTERRUPTS;
    I2C(bus, I2C0_CTR) |= I2C0_CTR_CONF_UPGATE_MASK;
}

// The pin is SDA or SCL: the GPIO block's pad with its pull-up on, open-drain, high, and the peripheral's signals.
static void connect(int pin, unsigned int signal)
{
    esp_pad(pin, 1);
    esp_open_drain(pin, 1);
    ESP_GPIO(GPIO_OUT_W1TS, GPIO_OUT1_W1TS, pin) = ESP_GPIO_BIT(pin);
    ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, pin) = ESP_GPIO_BIT(pin);
    esp_connect_output(pin, signal);
    esp_connect_input(pin, signal);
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
        chipsharp_hardware_failure("System.ArgumentException: An I2C clock of {0} Hz is not one the " ESP_CHIP_NAME " makes: "
            "it is from 200 to 1000000 Hz (100000 is standard mode, 400000 fast mode, 1000000 fast mode plus). (Parameter "
            "'frequency')", frequency, 0, 0, 0);
    }

    frequency_of[BUS(bus)] = (unsigned int)frequency;
    period_ticks[BUS(bus)] = ESP_TICKS_PER_MICROSECOND * 1000000u / (unsigned int)frequency;
    start_controller(bus);
    connect(sda, ESP_I2C_SIGNAL_SDA(BUS(bus)));
    connect(scl, ESP_I2C_SIGNAL_SCL(BUS(bus)));
}

// ---- Running a list of commands ------------------------------------------------------------------------------------

// The most a list of the given bytes may take, in SYSTIMER ticks: each byte is 9 clocks, a start and a stop 2 more, a
// stretching device may add as much again, and a millisecond for the rest.
static unsigned long long limit_for(chipsharp_i32 bus, unsigned int bytes)
{
    return (unsigned long long)period_ticks[BUS(bus)] * (2u * (bytes + 2u) * 9u) + 1000u * ESP_TICKS_PER_MICROSECOND;
}

// Loads a list into the controller and runs it: INT_RAW cleared, then the controller's registers taken over
// (CONF_UPGATE) and the list started. Returns the INT_RAW bits that ended it: EVENT_END's or EVENT_ERROR's, or 0 when
// the controller did not finish in time.
static unsigned int run(chipsharp_i32 bus, unsigned int bytes)
{
    I2C(bus, I2C0_INT_CLR) = ALL_INTERRUPTS;
    I2C(bus, I2C0_CTR) |= I2C0_CTR_CONF_UPGATE_MASK;
    I2C(bus, I2C0_CTR) |= I2C0_CTR_TRANS_START_MASK;
    unsigned long long deadline = chipsharp_esp_ticks() + limit_for(bus, bytes);
    for (;;)
    {
        unsigned int raw = I2C(bus, I2C0_INT_RAW);
        if ((raw & (EVENT_END | EVENT_ERROR)) != 0)
        {
            return raw & (EVENT_END | EVENT_ERROR);
        }

        if (chipsharp_esp_ticks() > deadline)
        {
            return 0;
        }
    }
}

// The controller did not finish in time, or a device held the clock: starts afresh (and, on a chip that clears the bus,
// clocks out what a device was still sending, nine SCL pulses, then lets the bus go).
static int timed_out(chipsharp_i32 bus)
{
    start_controller(bus);
#if ESP_I2C_CLEAR_BUS
    I2C(bus, I2C0_SCL_SP_CONF) = I2C0_SCL_SP_CONF_SCL_RST_SLV_EN_MASK | I2C0_SCL_SP_CONF_SCL_RST_SLV_NUM(9u);
    I2C(bus, I2C0_CTR) |= I2C0_CTR_CONF_UPGATE_MASK;
    unsigned long long until = chipsharp_esp_ticks() + (unsigned long long)period_ticks[BUS(bus)] * 10u;
    while (chipsharp_esp_ticks() < until)
    {
    }

    I2C(bus, I2C0_SCL_SP_CONF) = 0;
    I2C(bus, I2C0_CTR) |= I2C0_CTR_CONF_UPGATE_MASK;
#endif
    return 0;
}

// Waits until the bus is free (SR's BUS_BUSY clear), at most as long as a list of no bytes may take: whether it is.
__attribute__((noinline)) static int bus_free(chipsharp_i32 bus)
{
    unsigned long long deadline = chipsharp_esp_ticks() + limit_for(bus, 0);
    while ((I2C(bus, I2C0_SR) & I2C0_SR_BUS_BUSY_MASK) != 0)
    {
        if (chipsharp_esp_ticks() > deadline)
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
    if (!bus_free(bus))
    {
        set_command(bus, 0, COMMAND(OP_STOP, 0, 0, 0));
        unsigned int events = run(bus, 0);
        if ((events & I2C0_INT_RAW_TRANS_COMPLETE_INT_RAW_MASK) == 0 || !bus_free(bus))
        {
            return timed_out(bus);
        }
    }

    I2C(bus, I2C0_FIFO_CONF) |= I2C0_FIFO_CONF_TX_FIFO_RST_MASK | I2C0_FIFO_CONF_RX_FIFO_RST_MASK;
    I2C(bus, I2C0_FIFO_CONF) &= ~(I2C0_FIFO_CONF_TX_FIFO_RST_MASK | I2C0_FIFO_CONF_RX_FIFO_RST_MASK);
    return 0;
}

// What an ended list says about the transfer: 1 to go on, else the transfer's result (0).
static int after(chipsharp_i32 bus, unsigned int events)
{
    if (events == 0 || (events & I2C0_INT_RAW_TIME_OUT_INT_RAW_MASK) != 0)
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
            set_command(bus, command++, COMMAND(OP_RESTART, 0, 0, 0));
            I2C(bus, I2C0_DATA) = ((unsigned int)address << 1) | 0u;
        }

        set_command(bus, command++, COMMAND(OP_WRITE, chunk + (first ? 1u : 0u), 1, 0));
        set_command(bus, command, last && stop ? COMMAND(OP_STOP, 0, 0, 0) : COMMAND(OP_END, 0, 0, 0));
        for (unsigned int i = 0; i < chunk; i++)
        {
            I2C(bus, I2C0_DATA) = data[sent + (chipsharp_i32)i];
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

    chipsharp_i32 got = 0;
    int first = 1;
    while (got < count)
    {
        unsigned int chunk = (unsigned int)(count - got) < FIFO_SIZE ? (unsigned int)(count - got) : FIFO_SIZE;
        int last = got + (chipsharp_i32)chunk == count;
        unsigned int command = 0;
        if (first)
        {
            set_command(bus, command++, COMMAND(OP_RESTART, 0, 0, 0));
            set_command(bus, command++, COMMAND(OP_WRITE, 1, 1, 0));
            I2C(bus, I2C0_DATA) = ((unsigned int)address << 1) | 1u;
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

        if (!after(bus, run(bus, chunk + 1u)))
        {
            return 0;
        }

        for (unsigned int i = 0; i < chunk; i++)
        {
            data[got + (chipsharp_i32)i] = (chipsharp_u8)(I2C(bus, I2C0_DATA) & I2C0_DATA_FIFO_RDATA_MASK);
        }

        got += (chipsharp_i32)chunk;
        first = 0;
    }

    return 1;
}
