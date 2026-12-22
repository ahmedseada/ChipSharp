// ChipSharp runtime for the Espressif ESP32-C5: ChipSharp.Hardware.Can on its two TWAI controllers, buses 0 and 1, used for
// classic CAN (CAN 2.0B). A build adds it, with chipsharp_can.h, to a program that calls Can only
// (src/ChipSharp.Abstractions/CanRuntime.cs; Esp32c5Runtime's Can).
//
//   ChipSharp_Runtime_CanOpen          Can.Open: the controller's clocks on through a reset, a soft reset, its mode and bit
//                                      timing while disabled, its pins through the GPIO matrix, its interrupt on, enabled
//   ChipSharp_Runtime_CanSend          Can.Send: a frame into TXT buffer 1, once it is free (polled, with a time limit)
//   ChipSharp_Runtime_CanReceive, ...  Can.Receive and Available: the bus's buffer (chipsharp_can.h), which the interrupt
//                                      fills; Filter, AcceptAll: the bus's filters, checked by the interrupt
//   ChipSharp_Runtime_CanState, ...    Can.State, TransmitErrors, ReceiveErrors (EWL_ERP_FAULT_STATE, REC_TEC), Lost
//   ChipSharp_Runtime_CanRecover       Can.Recover: COMMAND's ERCRST, which ends bus-off after 128 times 11 recessive bits
//   ChipSharp_Runtime_CanClose         Can.Close: the controller disabled and its clocks off, the pins inputs
//
// The C5's TWAI is not the SJA1000 of the chips before it (espressif_twai.c) but a CAN FD controller, CTU CAN FD's design
// (ESP-IDF v6.1.1: soc_caps.h SOC_TWAI_FD_SUPPORTED, SOC_TWAI_CONTROLLER_NUM 2; components/soc/esp32c5/register/soc/
// twaifd_reg.h and twaifd_struct.h, the registers; components/esp_hal_twai/esp32c5/include/hal/twaifd_ll.h and
// twai_ll.h, twai_hal_v2.c, how ESP-IDF drives it), at TWAI0 0x6000b000 and TWAI1 0x6000d000 (the SVD).
//
// The clocks (twai_ll.h for the C5): PCR_TWAIn_CONF's CLK_EN (bit 0) and RST_EN (bit 1, set then cleared:
// twai_ll_reset_register), then READY (bit 2) waited for; PCR_TWAIn_FUNC_CLK_CONF's FUNC_CLK_EN (bit 22) with FUNC_CLK_SEL
// (bit 20) 0, the crystal (twai_ll_set_clock_source: TWAI_CLK_SRC_XTAL), TWAI1's registers 8 bytes after TWAI0's. The
// crystal is 48 MHz on the boards here, 40 on some (PCR_SYSCLK_CONF's CLK_XTAL_FREQ: esp32c5_chip.h's c5_xtal_hz); both
// make every standard bitrate: a time quantum is BRP cycles (1 to 255), a bit 1 + PROP + PH1 + PH2 quanta (PROP up to
// 127, PH1 and PH2 up to 63), the jump width SJW (up to 31), each the number itself (BTR, offset 0x24;
// twaifd_ll_set_nominal_bitrate). chipsharp_can.h's seg1 is PROP + PH1: PH1 takes seg2's length (at most seg1 - 1), PROP
// the rest.
//
// The set-up (twai_hal_init, with ESP-IDF's choices where they are not ours): MODE_SETTINGS's RST (a soft reset), then,
// with ENA 0: FDE 0 (classic frames only; ESP-IDF turns it on for FD frames, which a CAN 2.0 bus has none of), RXBAM 1
// (the receive buffer's pointer moves on as RX_DATA is read), TBFBO 1 (bus-off fails the TXT buffers), RTRLE 0 (a frame is
// sent again until it goes), AFM 0 (every frame is stored: the interrupt checks the bus's filters, as on the other ESP32s),
// and the mode: for loopback STM (self test: no acknowledgement needed) and ILBP (internal loop back: the controller
// receives what it sends; twaifd_ll_set_mode's self_test and loopback); for listen only BMM (bus monitoring), with ROM and
// ACF too, as ESP-IDF does against the C5's erratum (twaifd_ll_set_mode; github.com/espressif/esp-idf/issues/17461).
// Then BTR, the interrupts (INT_ENA_SET and INT_MASK_CLR: RBNEI, the receive buffer not empty; DOI, a data overrun), and
// ENA 1, waiting for the fault confinement's change it makes (INT_STAT's FCSI: twaifd_ll_waiting_state_change, once the
// controller has seen 11 recessive bits), at most as long as Send waits (chipsharp_can.h) and 10 ms more: a bus that
// stays dominant does not stop Open, and the controller joins it when it can (Can.State says BusOff until then).
//
// Receiving: the interrupt (TWAI0 source 50, TWAI1 52, both to CLIC id 23, after the runtime's 16 to 21: esp32c5_chip.h)
// reads each frame from RX_DATA while RX_STATUS_RX_SETTINGS's RXFRC says one is there: the format word (DLC bits 3-0, RTR
// bit 5, IDE bit 6, RWCNT bits 15-11: the words after it), the identifier word (a standard id at bits 28-18, an extended
// one bits 28-0), two timestamp words, then the data, the first byte lowest (twaifd_frame_buffer_t; twaifd_ll_get_rx_frame);
// then INT_STAT's RBNEI is cleared ("can only be cleared after reading the frame", twai_hal_read_rx_fifo). A data overrun
// (INT_STAT's DOI) counts one lost, COMMAND's CDO clearing it.
//
// Sending: TXT buffer 1 alone (its memory at offset 0x100: twaifd_dev_t's txt_mem_cell[0]), so that frames go in the
// order they were sent, as the SJA1000's one buffer sends them: the frame's words written there once TX_STATUS's state of
// it (bits 3-0) is one a buffer may be filled in (8 empty, 4 sent, 6 failed, 7 aborted: twaifd_ll.h's TX statuses, the
// reset value 8), then TX_COMMAND_TXTB_INFO's TXCR with TXB1 (twaifd_ll_set_tx_buffer_cmd). Send waits while it is ready
// or being sent, with chipsharp_can.h's time limit, and takes none on bus-off.

#include "chipsharp_hardware.h"
#include "espressif.h"

#define CAN_CHIP_NAME ESP_CHIP_NAME
#define CAN_BUSES_TEXT "two CAN buses, bus 0 (TWAI0) and bus 1 (TWAI1)"
#define CAN_BITRATES_TEXT "10000, 20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000"
#include "chipsharp_can.h"

#define BUSES 2

// A controller's register (twaifd_reg.h's offsets): TWAI1's base 0x2000 after TWAI0's (the SVD)
#define TWAI(bus, offset) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(TWAI0_DEVICE_ID_VERSION_ADDRESS \
    + 0x2000u * (unsigned int)(bus) + (offset)))
#define MODE_SETTINGS 0x04u
#define COMMAND 0x0cu
#define INT_STAT 0x10u
#define INT_ENA_SET 0x14u
#define INT_ENA_CLR 0x18u
#define INT_MASK_CLR 0x20u
#define BTR 0x24u
#define FAULT_STATE 0x2cu   // EWL_ERP_FAULT_STATE
#define REC_TEC 0x30u
#define RX_STATUS 0x68u     // RX_STATUS_RX_SETTINGS
#define RX_DATA 0x6cu
#define TX_STATUS 0x70u
#define TX_COMMAND 0x74u    // TX_COMMAND_TXTB_INFO
#define TXT_BUFFER 0x100u   // TXT buffer 1's memory

// MODE_SETTINGS
#define MODE_RST (1u << 0)
#define MODE_BMM (1u << 1)
#define MODE_STM (1u << 2)
#define MODE_ROM (1u << 6)
#define MODE_ACF (1u << 7)
#define MODE_RXBAM (1u << 9)
#define MODE_ILBP (1u << 21)
#define MODE_ENA (1u << 22)
#define MODE_TBFBO (1u << 25)

// COMMAND
#define COMMAND_CDO (1u << 3)
#define COMMAND_ERCRST (1u << 4)

// INT_STAT, INT_ENA_SET/CLR, INT_MASK_CLR
#define INT_DOI (1u << 3)
#define INT_FCSI (1u << 4)
#define INT_RBNEI (1u << 10)
#define INT_ALL 0xfffu

// EWL_ERP_FAULT_STATE: ERP, BOF; REC_TEC: REC bits 8-0, TEC bits 24-16
#define FAULT_ERP (1u << 17)
#define FAULT_BOF (1u << 18)

// RX_STATUS_RX_SETTINGS's RXFRC: the frames in the receive buffer
#define RX_FRAMES_POS 4u
#define RX_FRAMES 0x7ffu

// TXT buffer 1's state, and the command to make it ready
#define TX_STATE 0xfu
#define TX_READY 1u
#define TX_SENDING 2u
#define TX_ABORTING 3u
#define TX_COMMAND_READY ((1u << 1) | (1u << 8)) // TXCR, TXB1

// The format word and the identifier word of a frame
#define FORMAT_DLC 0xfu
#define FORMAT_RTR (1u << 5)
#define FORMAT_IDE (1u << 6)
#define FORMAT_RWCNT_POS 11u
#define FORMAT_RWCNT 0x1fu
#define IDENTIFIER_BASE_POS 18u

// The CLIC id the controllers' sources go to (above), and their sources
#define TWAI_ID 23u
#define TWAI_SOURCE(bus) ((bus) == 0 ? ESP32C5_IRQ_TWAI0 : ESP32C5_IRQ_TWAI1)
#define TWAI_SIGNAL(bus) ((bus) == 0 ? 66u : 70u) // TWAI0_TX_IDX/RX_IDX, TWAI1's (gpio_sig_map.h)
#define CONST_ONE 0x40u                            // GPIO_MATRIX_CONST_ONE_INPUT (soc/gpio_pins.h)

// A controller's two PCR registers: TWAI1's 8 bytes after TWAI0's
#define PCR_CONF(bus) (*(volatile uint32_t *)(PCR_TWAI0_CONF_ADDRESS + 8u * (unsigned int)(bus)))
#define PCR_FUNC_CLK(bus) (*(volatile uint32_t *)(PCR_TWAI0_FUNC_CLK_CONF_ADDRESS + 8u * (unsigned int)(bus)))

// How long a controller may take to come out of reset and to enable, in microseconds
#define START_WAIT_US 10000u

static struct chipsharp_can_bus buses[BUSES];
static signed char tx_pins[BUSES];
static signed char rx_pins[BUSES];

static const struct chipsharp_can_limits limits = { 1u, 255u, 1u, 190u, 63u, 31u };

// ---- Mistakes in the program -------------------------------------------------------------------------------------

static struct chipsharp_can_bus *open_bus(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, BUSES);
    chipsharp_can_check_open(&buses[bus], bus);
    return &buses[bus];
}

static void check_pins(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    if (!esp_is_pin(tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be CAN bus {1}'s TX: it is any of "
            ESP_PINS_TEXT ". (Parameter 'tx')", tx, bus, 0, 0);
    }

    if (!loopback && (!esp_is_pin(rx) || rx == tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be CAN bus {1}'s RX: it is any pin of the "
            ESP_CHIP_NAME "'s but its TX (in CanMode.Loopback the RX pin is not used). (Parameter 'rx')", rx, bus, 0, 0);
    }
}

// Waits until what the mask says of the register is so, at most microseconds; false when it did not come.
static int wait_for(volatile uint32_t *reg, uint32_t mask, unsigned int microseconds)
{
    unsigned long long from = chipsharp_esp_ticks();
    while ((*reg & mask) == 0)
    {
        if (chipsharp_esp_ticks() - from > (unsigned long long)microseconds * ESP_TICKS_PER_MICROSECOND)
        {
            return 0;
        }
    }

    return 1;
}

// ---- The controller ----------------------------------------------------------------------------------------------

// One frame out of the receive buffer, into the bus's buffer when its filters let it through. In the handler.
static void take_frame(chipsharp_i32 bus)
{
    uint32_t format = TWAI(bus, RX_DATA);
    uint32_t words = (format >> FORMAT_RWCNT_POS) & FORMAT_RWCNT;
    uint32_t identifier = words >= 1u ? TWAI(bus, RX_DATA) : 0u;
    uint32_t data[2] = { 0, 0 };
    for (uint32_t word = 2; word <= words; word++) // the two timestamp words, then the data
    {
        uint32_t value = TWAI(bus, RX_DATA);
        if (word >= 4u && word < 6u)
        {
            data[word - 4u] = value;
        }
    }

    TWAI(bus, INT_STAT) = INT_RBNEI;
    unsigned int frame = (format & FORMAT_IDE) ? (identifier & CAN_MAX_EXTENDED) | CAN_EXTENDED
        : (identifier >> IDENTIFIER_BASE_POS) & CAN_MAX_STANDARD;
    if (format & FORMAT_RTR)
    {
        frame |= CAN_REMOTE;
    }

    unsigned int length = format & FORMAT_DLC;
    unsigned char bytes[CAN_MAX_LENGTH];
    for (unsigned int i = 0; i < 4u; i++)
    {
        bytes[i] = (unsigned char)(data[0] >> (8u * i));
        bytes[4u + i] = (unsigned char)(data[1] >> (8u * i));
    }

    if (buses[bus].open && chipsharp_can_accepts(&buses[bus], frame))
    {
        chipsharp_can_put(&buses[bus], frame, length > CAN_MAX_LENGTH ? CAN_MAX_LENGTH : length, bytes);
    }
}

static void serve(chipsharp_i32 bus)
{
    if (!buses[bus].open)
    {
        return;
    }

    while (((TWAI(bus, RX_STATUS) >> RX_FRAMES_POS) & RX_FRAMES) != 0)
    {
        take_frame(bus);
    }

    TWAI(bus, INT_STAT) = INT_RBNEI;
    if (TWAI(bus, INT_STAT) & INT_DOI)
    {
        buses[bus].lost++;
        TWAI(bus, COMMAND) = COMMAND_CDO;
        TWAI(bus, INT_STAT) = INT_DOI;
    }
}

// The controllers' interrupt (CLIC id 23)
void chipsharp_isr_irq23(void)
{
    serve(0);
    serve(1);
}

// ---- Open and Close ----------------------------------------------------------------------------------------------

// The controller disabled and its clocks off, its pins inputs, its source routed to none. Interrupts are off.
static void stop(chipsharp_i32 bus)
{
    if (!buses[bus].open)
    {
        return;
    }

    esp_route(TWAI_SOURCE(bus), 0);
    TWAI(bus, INT_ENA_CLR) = INT_ALL;
    TWAI(bus, MODE_SETTINGS) &= ~MODE_ENA;
    ESP_IN_SEL(TWAI_SIGNAL(bus)) = CONST_ONE | ESP_IN_SEL_MATRIX;
    ChipSharp_Runtime_PinInput(tx_pins[bus]);
    if (buses[bus].mode != CAN_MODE_LOOPBACK)
    {
        ChipSharp_Runtime_PinInput(rx_pins[bus]);
    }

    PCR_FUNC_CLK(bus) &= ~PCR_TWAI0_FUNC_CLK_CONF_TWAI0_FUNC_CLK_EN_MASK;
    PCR_CONF(bus) &= ~PCR_TWAI0_CONF_TWAI0_CLK_EN_MASK;
    buses[bus].open = 0;
    buses[bus].head = 0;
    buses[bus].tail = 0;
}

void ChipSharp_Runtime_CanOpen(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 bitrate, chipsharp_i32 mode)
{
    chipsharp_can_check_bus(bus, BUSES);
    chipsharp_can_check_mode(mode);
    check_pins(bus, tx, rx, mode == CAN_MODE_LOOPBACK);
    struct chipsharp_can_timing timing;
    if (!chipsharp_can_timing(c5_xtal_hz(), bitrate, &limits, &timing))
    {
        chipsharp_can_bad_bitrate(bitrate);
    }

    unsigned int enabled = esp_interrupts_off();
    stop(bus);
    chipsharp_can_start(&buses[bus], (unsigned int)mode, (unsigned int)bitrate);

    // the clocks: the bus clock on through a reset, READY waited for, the function clock the crystal
    PCR_CONF(bus) |= PCR_TWAI0_CONF_TWAI0_CLK_EN_MASK;
    PCR_CONF(bus) |= PCR_TWAI0_CONF_TWAI0_RST_EN_MASK;
    PCR_CONF(bus) &= ~PCR_TWAI0_CONF_TWAI0_RST_EN_MASK;
    PCR_FUNC_CLK(bus) = (PCR_FUNC_CLK(bus) & ~PCR_TWAI0_FUNC_CLK_CONF_TWAI0_FUNC_CLK_SEL_MASK)
        | PCR_TWAI0_FUNC_CLK_CONF_TWAI0_FUNC_CLK_EN_MASK;
    if (!wait_for(&PCR_CONF(bus), PCR_TWAI0_CONF_TWAI0_READY_MASK, START_WAIT_US))
    {
        chipsharp_hardware_failure("System.InvalidOperationException: CAN bus {0}'s TWAI did not come out of its reset.",
            bus, 0, 0, 0);
    }

    // the controller: a soft reset, then its mode and timing while it is disabled
    TWAI(bus, MODE_SETTINGS) = MODE_RST;
    unsigned int settings = MODE_RXBAM | MODE_TBFBO
        | (mode == CAN_MODE_LOOPBACK ? MODE_STM | MODE_ILBP : 0u)
        | (mode == CAN_MODE_LISTEN_ONLY ? MODE_BMM | MODE_ROM | MODE_ACF : 0u);
    TWAI(bus, MODE_SETTINGS) = settings;
    unsigned int ph1 = timing.seg2 < timing.seg1 ? timing.seg2 : timing.seg1 - 1u;
    unsigned int prop = timing.seg1 - ph1;
    TWAI(bus, BTR) = prop | (ph1 << 7) | (timing.seg2 << 13) | (timing.prescaler << 19) | (timing.sjw << 27);
    TWAI(bus, INT_STAT) = INT_ALL;
    TWAI(bus, INT_ENA_CLR) = INT_ALL;
    TWAI(bus, INT_ENA_SET) = INT_RBNEI | INT_DOI;
    TWAI(bus, INT_MASK_CLR) = INT_RBNEI | INT_DOI;

    // the pins (TX recessive, high, while the controller is disabled), then the controller on
    if (mode != CAN_MODE_LOOPBACK)
    {
        esp_pad(rx, 1);
    }

    esp_pad(tx, 0);
    esp_open_drain(tx, 0);
    ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, tx) = ESP_GPIO_BIT(tx);
    esp_connect_output(tx, TWAI_SIGNAL(bus));
    esp_connect_input(mode == CAN_MODE_LOOPBACK ? tx : rx, TWAI_SIGNAL(bus));
    tx_pins[bus] = (signed char)tx;
    rx_pins[bus] = (signed char)rx;
    TWAI(bus, MODE_SETTINGS) = settings | MODE_ENA;
    (void)wait_for(&TWAI(bus, INT_STAT), INT_FCSI, START_WAIT_US + chipsharp_can_send_wait(&buses[bus]));
    TWAI(bus, INT_STAT) = INT_FCSI;
    buses[bus].open = 1;
    esp_route(TWAI_SOURCE(bus), TWAI_ID);
    esp_enable(TWAI_ID);
    esp_interrupts_back(enabled);
}

void ChipSharp_Runtime_CanClose(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, BUSES);
    unsigned int enabled = esp_interrupts_off();
    stop(bus);
    esp_interrupts_back(enabled);
}

// ---- Sending and receiving ---------------------------------------------------------------------------------------

chipsharp_i32 ChipSharp_Runtime_CanSend(chipsharp_i32 bus, chipsharp_i32 id, chipsharp_i32 flags, const chipsharp_u8 *data,
    chipsharp_i32 count)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    unsigned int frame = chipsharp_can_check_frame(id, flags, count);
    if (state->mode == CAN_MODE_LISTEN_ONLY)
    {
        return 0;
    }

    uint32_t format = (uint32_t)count | ((frame & CAN_EXTENDED) ? FORMAT_IDE : 0u) | ((frame & CAN_REMOTE) ? FORMAT_RTR : 0u);
    uint32_t identifier = (frame & CAN_EXTENDED) ? frame & CAN_ID_MASK : (frame & CAN_ID_MASK) << IDENTIFIER_BASE_POS;
    uint32_t words[2] = { 0, 0 };
    for (unsigned int i = 0; (frame & CAN_REMOTE) == 0 && i < (unsigned int)count; i++)
    {
        words[i / 4u] |= (uint32_t)data[i] << (8u * (i % 4u));
    }

    unsigned long long from = chipsharp_esp_ticks();
    unsigned long long wait = (unsigned long long)chipsharp_can_send_wait(state) * ESP_TICKS_PER_MICROSECOND;
    for (;;)
    {
        unsigned int enabled = esp_interrupts_off();
        if (TWAI(bus, FAULT_STATE) & FAULT_BOF)
        {
            esp_interrupts_back(enabled);
            return 0;
        }

        uint32_t buffer = TWAI(bus, TX_STATUS) & TX_STATE;
        if (buffer != TX_READY && buffer != TX_SENDING && buffer != TX_ABORTING)
        {
            TWAI(bus, TXT_BUFFER + 0x00u) = format;
            TWAI(bus, TXT_BUFFER + 0x04u) = identifier;
            TWAI(bus, TXT_BUFFER + 0x08u) = 0; // the timestamp: send at once (no time-triggered sending)
            TWAI(bus, TXT_BUFFER + 0x0cu) = 0;
            TWAI(bus, TXT_BUFFER + 0x10u) = words[0];
            TWAI(bus, TXT_BUFFER + 0x14u) = words[1];
            TWAI(bus, TX_COMMAND) = TX_COMMAND_READY;
            esp_interrupts_back(enabled);
            return 1;
        }

        esp_interrupts_back(enabled);
        if (chipsharp_esp_ticks() - from > wait)
        {
            return 0;
        }
    }
}

chipsharp_i64 ChipSharp_Runtime_CanReceive(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    unsigned int enabled = esp_interrupts_off();
    chipsharp_i64 frame = chipsharp_can_take(state, data, count);
    esp_interrupts_back(enabled);
    return frame;
}

chipsharp_i32 ChipSharp_Runtime_CanAvailable(chipsharp_i32 bus)
{
    return chipsharp_can_available(open_bus(bus));
}

void ChipSharp_Runtime_CanFilter(chipsharp_i32 bus, chipsharp_i32 filter, chipsharp_i32 id, chipsharp_i32 mask,
    chipsharp_i32 extended)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    chipsharp_can_check_filter(filter, id, mask, extended);
    unsigned int enabled = esp_interrupts_off();
    chipsharp_can_set_filter(state, (unsigned int)filter, (unsigned int)id, (unsigned int)mask, extended != 0);
    esp_interrupts_back(enabled);
}

void ChipSharp_Runtime_CanAcceptAll(chipsharp_i32 bus)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    unsigned int enabled = esp_interrupts_off();
    chipsharp_can_clear_filters(state);
    esp_interrupts_back(enabled);
}

// ---- The bus's state ---------------------------------------------------------------------------------------------

chipsharp_i32 ChipSharp_Runtime_CanState(chipsharp_i32 bus)
{
    open_bus(bus);
    uint32_t counters = TWAI(bus, REC_TEC);
    return chipsharp_can_state((counters >> 16) & 0x1ffu, counters & 0x1ffu, (TWAI(bus, FAULT_STATE) & FAULT_BOF) != 0);
}

chipsharp_i32 ChipSharp_Runtime_CanTransmitErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)((TWAI(bus, REC_TEC) >> 16) & 0x1ffu);
}

chipsharp_i32 ChipSharp_Runtime_CanReceiveErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)(TWAI(bus, REC_TEC) & 0x1ffu);
}

chipsharp_i32 ChipSharp_Runtime_CanLost(chipsharp_i32 bus)
{
    return (chipsharp_i32)open_bus(bus)->lost;
}

// Bus-off (twai_hal_start_bus_recovery: TWAIFD_LL_HW_CMD_RST_ERR_CNT): COMMAND's ERCRST erases the counters once the
// controller has seen 128 times 11 recessive bits; TBFBO has failed what TXT buffer 1 held.
void ChipSharp_Runtime_CanRecover(chipsharp_i32 bus)
{
    open_bus(bus);
    if (TWAI(bus, FAULT_STATE) & FAULT_BOF)
    {
        TWAI(bus, COMMAND) = COMMAND_ERCRST;
    }
}
