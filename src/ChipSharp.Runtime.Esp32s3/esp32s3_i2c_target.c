// ChipSharp runtime for the Espressif ESP32-S3: ChipSharp.Hardware.I2cTarget, the chip as a device (a target, "slave" in
// the manual) on an I2C bus, on I2C0 and I2C1, buses 0 and 1 as I2c's. Only a program that uses I2cTarget has this file
// (ChipSharp.Abstractions' DeviceModeRuntime). Sections are of the ESP32-S3 Technical Reference Manual, version 1.8.
//
//   ChipSharp_Runtime_I2cTargetOpen        the controller set up as a target with the program's two buffers
//   ChipSharp_Runtime_I2cTargetRead        the write that waits
//   ChipSharp_Runtime_I2cTargetRequested   a read waits for its first byte
//   ChipSharp_Runtime_I2cTargetReply       what reads get
//   ChipSharp_Runtime_I2cTargetClose       off the bus
//
// The interrupt does the work, whether the program has an [Interrupt(Event.I2cTarget)] method or asks in Main: the
// functions above only change the state below, with interrupts off, and raise the interrupt again (FROM_CPU_INTR1). It
// moves the bytes, and calls the method (I2C_TARGET_EVENT; a weak one that does nothing without it) after each write and
// at the start of each read. Every interrupt of the runtime has level 1, so nothing comes in between; one that comes late,
// behind another handler, loses nothing, because of how the clock is held:
//
//   - Clock stretching (27.4.3; SCL_STRETCH_CONF, register 27.18). The controller holds SCL low at each of four events,
//     raises SLAVE_STRETCH and goes on when SLAVE_SCL_STRETCH_CLR is written; SR's STRETCH_CAUSE says which it is.
//   - Of a write, every byte is held at its acknowledgement (SLAVE_BYTE_ACK_CTL_EN: "the slave pulls SCL low when sending
//     an ACK bit. At this stage, software validates data"), as the ATmega328P does it. The receive FIFO has no mark
//     between two messages, so this is what keeps them apart: there is one byte in it at the most, and a start or a stop
//     seen with that byte came before it. It is also how the first byte of a write waits while the write before it is not
//     read yet. It costs an interrupt a byte. The register list gives STRETCH_CAUSE no value for it (0 to 2 are the other
//     three; ESP-IDF's i2c_ll.h for this chip says 3), so this file goes by SR's SLAVE_RW: a write held is held for a byte.
//   - Of a read, the address is held until the program has answered, and after it an empty transmit FIFO: this file fills
//     the FIFO's 32 bytes each time, the reply and then filler. What the reader leaves in it is thrown away.
//   - The acknowledgement is always given (SLAVE_BYTE_ACK_LVL and RX_FULL_ACK_LEVEL 0; the latter "must be cleared" with
//     stretching on): bytes past the program's buffer are dropped, as on every chip.
//
//   - The controller gives a message up by itself: "When SCL_MAIN_FSM remains unchanged for more than" 2^N cycles of its
//     clock it "goes to idle state" (27.4.8), and that cannot be turned off. N is 22 here, the most the section allows:
//     105 ms, with the clock held here or by the controller of the bus. The message is lost then, whole (its controller sees
//     no acknowledgement, or reads 255s), and this file sets the controller up afresh. No I2C controller ChipSharp has
//     waits that long.
//   - SLV_TX_AUTO_START_EN is set: without it software must set TRANS_START before the next address (27.4.14), and ESP-IDF's
//     driver sets it on this chip as a "Workaround for hardware bug in ESP32S3 and ESP32C3" (esp_driver_i2c/i2c_slave.c).
//   - The general call is not answered (ADDR_BROADCASTING_EN 0): the program did not ask for it.
//
// The ESP32's I2C controller has none of this: its register list (ESP32 TRM v5.9, 21.4) has no stretching, its SCL "becomes
// an input signal" in slave mode (21.3.3), and ESP-IDF's documentation says that it "does not support clock stretching when
// operating as a slave" (v6.1.1, api-reference/peripherals/i2c). So ChipSharp has no I2cTarget there.
//
// Built, and run against a model of these registers written from the same manual; not yet tried on a real board.

#include "chipsharp_hardware.h"
#include "espressif.h"

typedef unsigned char u8;
typedef unsigned int u32;

// The program's [Interrupt(Event.I2cTarget)] method, by the number of esp32s3.json's "interrupts" table: past the core's 32
// interrupts, so no interrupt runs it but this file's
#define I2C_TARGET_EVENT chipsharp_isr_irq32

// The core's interrupt of I2C_EXT0 and I2C_EXT1 (42 and 43) and FROM_CPU_INTR1 (80): level 1, level-triggered (Table 9.3-2)
#define LINE_I2C_TARGET 13

#define FIFO_SIZE 32u // 27.4.10
#define LOWEST_ADDRESS 8
#define HIGHEST_ADDRESS 119
#define FILLER 0xffu

// The bus's register: the same offset from its controller's base as I2C0's from I2C0's (espressif_i2c.c)
#define I2C(bus, reg) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(ESP_I2C_BASE(bus) + ((reg##_ADDRESS) - I2C0_SCL_LOW_PERIOD_ADDRESS)))

// The timing, in cycles of the controller's clock, the 40 MHz crystal undivided (25 ns). A bit it sends changes 300 ns after
// SCL falls, as the controller's side has it on the other chips (27.4.7: tHD;DAT is SDA_HOLD_TIME + 1 cycles; limit 2 asks
// for 7 or more at an APB of 40 MHz); SDA is read 250 ns after SCL rises. A clock let go rises 2 us after the bit is on SDA
// (STRETCH_PROTECT_NUM, "larger than the SDA setup time": the I2C specification, UM10204 Rev 7.0, table 10, note 4, wants
// 1250 ns, the slowest rise and the set-up). Pulses under 50 ns are noise (its table 9, tSP).
#define HOLD_CYCLES 11u
#define SAMPLE_CYCLES 10u
#define PROTECT_CYCLES 80u
#define FILTER_CYCLES 2u
#define GIVES_UP 22u // 2^22 cycles

#define STRETCH_CONF (I2C0_SCL_STRETCH_CONF_STRETCH_PROTECT_NUM(PROTECT_CYCLES) \
    | I2C0_SCL_STRETCH_CONF_SLAVE_SCL_STRETCH_EN_MASK | I2C0_SCL_STRETCH_CONF_SLAVE_BYTE_ACK_CTL_EN_MASK)

// The events, bits of INT_RAW, INT_ENA and INT_CLR alike
#define EVENT_STRETCH I2C0_INT_RAW_SLAVE_STRETCH_INT_RAW_MASK
#define EVENT_STOP I2C0_INT_RAW_TRANS_COMPLETE_INT_RAW_MASK
#define EVENT_START I2C0_INT_RAW_DET_START_INT_RAW_MASK
#define EVENT_NACK I2C0_INT_RAW_NACK_INT_RAW_MASK
#define EVENT_GAVE_UP (I2C0_INT_RAW_SCL_ST_TO_INT_RAW_MASK | I2C0_INT_RAW_SCL_MAIN_ST_TO_INT_RAW_MASK)
#define EVENTS (EVENT_STRETCH | EVENT_STOP | EVENT_START | EVENT_NACK | EVENT_GAVE_UP)
#define ALL_INTERRUPTS 0x3ffffu

// SR's STRETCH_CAUSE for a read: before its first byte, and when it has had every byte of the FIFO
#define CAUSE_READ I2C0_SR_STRETCH_CAUSE(0)
#define CAUSE_EMPTY I2C0_SR_STRETCH_CAUSE(1)

// What SCL is held for
#define NOT_HELD 0u
#define HELD_BYTE 1u  // a byte of a write, before its acknowledgement
#define HELD_READ 2u  // a read's first byte
#define HELD_EMPTY 3u // a read's next ones

struct target
{
    // the program's buffers, from Open to Close; received is 0 on a bus that is not open
    u8 *volatile received;
    u8 *reply;
    u32 received_size;
    u32 reply_size;
    int address;
    int sda;
    int scl;

    u32 count;             // the write's bytes in received
    u32 reply_count;       // the reply's bytes in reply
    u32 sent;              // how many of them this read has had
    u8 held;               // what the clock is held for now
    u8 writing;            // a write has begun (count may stay at the buffer's size)
    u8 waits;              // the write is whole, and waits for Read
    u8 owed;               // Read has taken a write, and neither Reply nor another Read has come since: a read is held
    volatile u8 requested; // a read waits for its first byte, and the program has been told
    u8 reading;            // a read has had its first byte
};

static struct target targets[ESP_I2C_BUSES];

// The program's [Interrupt(Event.I2cTarget)] method takes this one's place.
void I2C_TARGET_EVENT(void);

__attribute__((weak)) void I2C_TARGET_EVENT(void)
{
}

// ---- The controller ----------------------------------------------------------------------------------------------

// Through a reset (which lets go of the lines) and set up as a target at its address, no message under way.
static void start(int bus)
{
    struct target *target = &targets[bus];
    target->held = NOT_HELD;
    target->writing = 0;
    target->requested = 0;
    target->reading = 0;

    esp_i2c_reset(bus);
    esp_i2c_divider(bus, 0);
    I2C(bus, I2C0_CTR) = ESP_I2C_OPEN_DRAIN | I2C0_CTR_SLV_TX_AUTO_START_EN_MASK; // MS_MODE 0: a target
    I2C(bus, I2C0_SLAVE_ADDR) = I2C0_SLAVE_ADDR_SLAVE_ADDR((u32)target->address);
    I2C(bus, I2C0_SDA_HOLD) = HOLD_CYCLES;
    I2C(bus, I2C0_SDA_SAMPLE) = SAMPLE_CYCLES;
    I2C(bus, I2C0_FILTER_CFG) = I2C0_FILTER_CFG_SCL_FILTER_THRES(FILTER_CYCLES) | I2C0_FILTER_CFG_SDA_FILTER_THRES(FILTER_CYCLES)
        | I2C0_FILTER_CFG_SCL_FILTER_EN_MASK | I2C0_FILTER_CFG_SDA_FILTER_EN_MASK;
    I2C(bus, I2C0_TO) = 0; // no time-out of a clock held or a bus at rest (TIME_OUT_EN)
    I2C(bus, I2C0_SCL_ST_TIME_OUT) = I2C0_SCL_ST_TIME_OUT_SCL_ST_TO_I2C(GIVES_UP);
    I2C(bus, I2C0_SCL_MAIN_ST_TIME_OUT) = I2C0_SCL_MAIN_ST_TIME_OUT_SCL_MAIN_ST_TO_I2C(GIVES_UP);

    // the FIFOs empty, their pointers' events on (FIFO_PRT_EN, as after reset)
    I2C(bus, I2C0_FIFO_CONF) = I2C0_FIFO_CONF_FIFO_PRT_EN_MASK | I2C0_FIFO_CONF_TX_FIFO_RST_MASK | I2C0_FIFO_CONF_RX_FIFO_RST_MASK;
    I2C(bus, I2C0_FIFO_CONF) = I2C0_FIFO_CONF_FIFO_PRT_EN_MASK;
    I2C(bus, I2C0_SCL_STRETCH_CONF) = STRETCH_CONF | I2C0_SCL_STRETCH_CONF_SLAVE_SCL_STRETCH_CLR_MASK;
    I2C(bus, I2C0_INT_CLR) = ALL_INTERRUPTS;
    I2C(bus, I2C0_INT_ENA) = EVENT_STRETCH | EVENT_STOP | EVENT_NACK;
    I2C(bus, I2C0_CTR) |= I2C0_CTR_CONF_UPGATE_MASK; // into the controller's clock domain (27.4.5)
}

static u32 under_way(const struct target *target)
{
    return target->held != NOT_HELD || target->writing || target->reading;
}

static void let_go(int bus)
{
    targets[bus].held = NOT_HELD;
    I2C(bus, I2C0_SCL_STRETCH_CONF) = STRETCH_CONF | I2C0_SCL_STRETCH_CONF_SLAVE_SCL_STRETCH_CLR_MASK;
}

static void empty_transmit_fifo(int bus)
{
    I2C(bus, I2C0_FIFO_CONF) = I2C0_FIFO_CONF_FIFO_PRT_EN_MASK | I2C0_FIFO_CONF_TX_FIFO_RST_MASK;
    I2C(bus, I2C0_FIFO_CONF) = I2C0_FIFO_CONF_FIFO_PRT_EN_MASK;
}

// The receive FIFO's bytes into the received buffer, to its end; the rest are dropped.
static void take_bytes(struct target *target, int bus)
{
    u32 bytes = (I2C(bus, I2C0_SR) & I2C0_SR_RXFIFO_CNT_MASK) >> I2C0_SR_RXFIFO_CNT_POS;
    for (; bytes != 0; bytes--)
    {
        u8 byte = (u8)I2C(bus, I2C0_DATA);
        if (!target->writing)
        {
            target->writing = 1;
            target->count = 0;
        }

        if (target->count < target->received_size)
        {
            target->received[target->count++] = byte;
        }
    }
}

// The read's next bytes: what is left of the reply, then filler, to the FIFO's end.
static void give_bytes(struct target *target, int bus)
{
    for (u32 i = 0; i < FIFO_SIZE; i++)
    {
        I2C(bus, I2C0_DATA) = target->sent < target->reply_count ? target->reply[target->sent++] : FILLER;
    }
}

// ---- The interrupt -----------------------------------------------------------------------------------------------

static void serve(int bus)
{
    struct target *target = &targets[bus];
    while (target->received != 0)
    {
        u32 raised = I2C(bus, I2C0_INT_RAW) & EVENTS;
        I2C(bus, I2C0_INT_CLR) = raised;
        if ((raised & EVENT_GAVE_UP) != 0 && under_way(target))
        {
            start(bus); // the message is lost; with none under way it was the time between two, and nothing
            continue;
        }

        if ((raised & EVENT_STRETCH) != 0)
        {
            u32 status = I2C(bus, I2C0_SR);
            u32 cause = status & I2C0_SR_STRETCH_CAUSE_MASK;
            if ((status & I2C0_SR_SLAVE_RW_MASK) == 0)
            {
                target->held = HELD_BYTE;
            }
            else if (cause == CAUSE_READ || cause == CAUSE_EMPTY)
            {
                target->held = cause == CAUSE_READ ? HELD_READ : HELD_EMPTY;
            }
            else
            {
                let_go(bus); // nothing to say about a read's address
            }
        }

        // the end of a message: a stop, another start, a reader's last byte (not acknowledged). A byte held now came after
        // it. A start with no message under way is the start of the one that comes
        if ((raised & (EVENT_STOP | EVENT_START | EVENT_NACK)) != 0)
        {
            if (target->held != HELD_BYTE && !target->waits)
            {
                take_bytes(target, bus); // none, as each was held; should one not have been, it is of this message
            }

            if (target->reading)
            {
                target->reading = 0;
                empty_transmit_fifo(bus);
            }

            if (target->writing)
            {
                target->writing = 0;
                target->waits = 1;
                I2C_TARGET_EVENT();
                continue;
            }
        }

        // a write's byte, once the write before it has been read
        if (target->held == HELD_BYTE && !target->waits)
        {
            take_bytes(target, bus);
            let_go(bus);
            continue;
        }

        // a read's first byte, once every write before it has been read, and the last of them answered
        if (target->held == HELD_READ && !target->waits)
        {
            if (!target->requested)
            {
                target->requested = 1;
                target->sent = 0;
                I2C_TARGET_EVENT();
                continue;
            }

            if (!target->owed)
            {
                target->requested = 0;
                target->reading = 1;
                empty_transmit_fifo(bus);
                give_bytes(target, bus);
                let_go(bus);
                continue;
            }
        }

        if (target->held == HELD_EMPTY)
        {
            give_bytes(target, bus);
            let_go(bus);
            continue;
        }

        break;
    }

    if (target->received == 0)
    {
        return; // the method has closed it
    }

    // a clock held is the program's to let go, by Read and Reply: a stretch already seen does not make the interrupt come
    // again. A start ends the message under way, and so does the controller giving it up
    I2C(bus, I2C0_INT_ENA) = EVENT_STOP | EVENT_NACK | (target->held == NOT_HELD ? EVENT_STRETCH : 0u)
        | (under_way(target) ? EVENT_START | EVENT_GAVE_UP : 0u);
}

void ESP_HANDLER(LINE_I2C_TARGET)(void);

void ESP_HANDLER(LINE_I2C_TARGET)(void)
{
    SYSTEM_CPU_INTR_FROM_CPU_1 = 0;
    for (int bus = 0; bus < ESP_I2C_BUSES; bus++)
    {
        serve(bus);
    }
}

// The interrupt comes (again) as soon as it may: it goes on with what it held.
static void raise(void)
{
    SYSTEM_CPU_INTR_FROM_CPU_1 = SYSTEM_CPU_INTR_FROM_CPU_1_CPU_INTR_FROM_CPU_1_MASK;
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= ESP_I2C_BUSES)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the " ESP_CHIP_NAME " has "
            ESP_I2C_BUSES_TEXT ". (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static struct target *opened(chipsharp_i32 bus)
{
    check_bus(bus);
    if (targets[bus].received == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C{0} is not open as a target: call I2cTarget.Open("
            "{0}, sda, scl, address, received, reply) first.", bus, 0, 0, 0);
    }

    return &targets[bus];
}

// The pad with its pull-up on, open-drain, let go, and the controller's signals (espressif_i2c.c's connect).
static void connect(int pin, unsigned int signal)
{
    esp_pad(pin, 1);
    esp_open_drain(pin, 1);
    ESP_GPIO(GPIO_OUT_W1TS, GPIO_OUT1_W1TS, pin) = ESP_GPIO_BIT(pin);
    ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, pin) = ESP_GPIO_BIT(pin);
    esp_connect_output(pin, signal);
    esp_connect_input(pin, signal);
}

static void release(int pin)
{
    ChipSharp_Runtime_PinInput(pin);
    esp_open_drain(pin, 0);
}

void ChipSharp_Runtime_I2cTargetOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 address,
    chipsharp_u8 *received, chipsharp_i32 received_count, chipsharp_u8 *reply, chipsharp_i32 reply_count)
{
    check_bus(bus);
    if (!esp_is_pin(sda))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SDA pin: I2C{1} can use " ESP_PINS_TEXT ". "
            "(Parameter 'sda')", sda, bus, 0, 0);
    }

    if (!esp_is_pin(scl) || scl == sda)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SCL pin: I2C{1} can use " ESP_PINS_TEXT ", "
            "but SDA's. (Parameter 'scl')", scl, bus, 0, 0);
    }

    if (address < LOWEST_ADDRESS || address > HIGHEST_ADDRESS)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: {0} is not an address an I2C target can have: they "
            "are 8 to 119; the I2C bus reserves the others. (Parameter 'address')", address, 0, 0, 0);
    }

    if (received_count <= 0 || reply_count <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2cTarget.Open's received and reply buffers need a byte or "
            "more each: they have {0} and {1}.", received_count, reply_count, 0, 0);
    }

    ChipSharp_Runtime_I2cTargetClose(bus); // open already: afresh
    unsigned int before = esp_interrupts_off();
    struct target *target = &targets[bus];
    target->received = received;
    target->reply = reply;
    target->received_size = (u32)received_count;
    target->reply_size = (u32)reply_count;
    target->address = address;
    target->sda = sda;
    target->scl = scl;
    target->count = 0;
    target->reply_count = 0;
    target->sent = 0;
    target->waits = 0;
    target->owed = 0;
    connect(sda, ESP_I2C_SIGNAL_SDA(bus));
    connect(scl, ESP_I2C_SIGNAL_SCL(bus));
    start(bus);
    esp_route(bus == 0 ? ESP32S3_IRQ_I2C_EXT0 : ESP32S3_IRQ_I2C_EXT1, LINE_I2C_TARGET);
    esp_route(ESP32S3_IRQ_FROM_CPU_INTR1, LINE_I2C_TARGET);
    esp_enable(LINE_I2C_TARGET);
    esp_interrupts_back(before);
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    struct target *target = opened(bus);
    unsigned int before = esp_interrupts_off();
    u32 given = 0;
    if (target->waits)
    {
        while (given < target->count && (chipsharp_i32)given < count)
        {
            data[given] = target->received[given];
            given++;
        }

        // the reply before it was for the messages before: a read is held until the program answers this one
        target->count = 0;
        target->waits = 0;
        target->reply_count = 0;
        target->owed = 1;
        raise();
    }
    else if (target->owed)
    {
        target->owed = 0; // asked for the next write with no answer to the last: a read gets filler
        raise();
    }

    esp_interrupts_back(before);
    return (chipsharp_i32)given;
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetRequested(chipsharp_i32 bus)
{
    return opened(bus)->requested;
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct target *target = opened(bus);
    if (count < 0 || (u32)count > target->reply_size)
    {
        chipsharp_hardware_failure("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer I2cTarget"
            ".Open was given ({1} bytes). (Parameter 'data')", count, (chipsharp_i32)target->reply_size, 0, 0);
    }

    unsigned int before = esp_interrupts_off();
    u32 taken = !target->waits && !target->reading;
    if (taken)
    {
        for (chipsharp_i32 i = 0; i < count; i++)
        {
            target->reply[i] = data[i];
        }

        target->reply_count = (u32)count;
        target->owed = 0;
        raise();
    }

    esp_interrupts_back(before);
    return (chipsharp_i32)taken;
}

void ChipSharp_Runtime_I2cTargetClose(chipsharp_i32 bus)
{
    check_bus(bus);
    unsigned int before = esp_interrupts_off();
    struct target *target = &targets[bus];
    if (target->received != 0)
    {
        target->received = 0;
        esp_route(bus == 0 ? ESP32S3_IRQ_I2C_EXT0 : ESP32S3_IRQ_I2C_EXT1, S3_LINE_NONE);
        esp_i2c_reset(bus); // which lets go of a clock it holds
        release(target->sda);
        release(target->scl);
    }

    esp_interrupts_back(before);
}
