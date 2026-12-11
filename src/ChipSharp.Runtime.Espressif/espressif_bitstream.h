// ChipSharp runtime for Espressif's chips: bit streams, ChipSharp.Hardware.Bitstream, on the RMT (the remote control
// peripheral), shared by the chips whose RMT is its later design: the ESP32-S3, the ESP32-C3, the ESP32-C5 and the
// ESP32-C6 (the ESP32's RMT is the earlier one, with channels that both send and receive).
//
// Freestanding, like the layer's other files. Not yet tried on a real board: chipsim's RMT model (EspRmt2.cs) runs it.
//
// The RMT (ESP32-C3 TRM v1.4, chapter 33; ESP32-S3 TRM pre-release v0.5, chapter 33, the S3's that could be read; the
// C5's and C6's chapters are the same design by ESP-IDF v6.1.1's rmt_ll.h and rmt_struct.h for each, and were not read)
// sends pulse codes from its RAM: each 32-bit word two entries, an entry a level (bit 15) and a duration in ticks of
// the channel's clock (bits 14-0), the first entry in bits 15-0, the second in bits 31-16 (ESP-IDF's
// rmt_symbol_word_t; C3 TRM 33.3.2, Figure 33.3-2); a duration of 0 is the end-marker, where the transmitter stops,
// goes back to idle and raises the channel's TX_END interrupt bit (33.3.4.1). Its TX channels have separate registers
// from its RX channels: CHn_TX_CONF0, CHn_TX_LIM, the shared INT_RAW and INT_CLR (TX_END at bit n, the error at 4 + n,
// TX_THR_EVENT at 8 + n on all four chips: their SVDs), and SYS_CONF.
//
// One bit, one word: a 0 is high for the 0's ticks and low for the rest of the bit, a 1 likewise with its own (each
// byte's most significant bit first). The chip's data, in its header (esp32s3_chip.h, esp32c3_chip.h, ...):
//
//   ESP_RMT_TX_CHANNELS          the TX channels, one pin each (the S3's 4, the C3's, C5's and C6's 2: rmt_ll.h's
//                                RMT_LL_TX_CANDIDATES_PER_INST); ESP_RMT_TX_CHANNELS_TEXT for the messages
//   ESP_RMT_SIGNAL0              channel 0's output in the GPIO matrix (gpio_sig_map.h RMT_SIG_OUT0_IDX; channel n's
//                                is n more)
//   ESP_RMT_TX_CONF0_ADDRESS     channel 0's CHn_TX_CONF0 (channel n's 4n on; the C5's SVD calls it TX_CH0CONF0)
//   ESP_RMT_RAM                  the RAM (RMTMEM in ESP-IDF's <chip>.peripherals.ld), 48 words a channel
//                                (soc_caps.h SOC_RMT_MEM_WORDS_PER_CHANNEL), TX channel n's block at 48n words
//   ESP_RMT_SOURCE_MHZ           the clock the channels count (the crystal's, undivided: 40 MHz, the C5's 48), and
//                                ESP_RMT_CLOCK_TEXT, ESP_RMT_SHORTEST_TEXT for the messages
//   esp_rmt_start()              the RMT's clocks on, through a reset, its clock source the crystal (the chip's own
//                                registers: SYSTEM_PERIP_CLK_EN0 and RMT_SYS_CONF on the S3 and the C3, PCR on the C5
//                                and the C6)
//
//   ChipSharp_Runtime_BitstreamOpen   a TX channel for the pin, its ticks for the times, the pin its output, low
//   ChipSharp_Runtime_BitstreamWrite  the bits, a word each, refilled as they go; then the reset time
//
// The ticks. The channels count the crystal (40 MHz on the S3, the C3 and the C6, 48 MHz on the C5), not APB, which
// follows the CPU's clock, through SYS_CONF's (or PCR's) divider at 1 and the channel's DIV_CNT: 25 ns a tick (the C5's
// 20.8). A time is ticks of the nearest (a 0's high, a 1's high, the bit, each rounded on its own; a low is the bit less
// its high, so both bits are as long), at DIV_CNT 1 unless a part is longer than an entry's 15 bits take (32767 ticks,
// 819 us at 40 MHz): then the smallest DIV_CNT whose parts fit (2 for the longest bit Bitstream takes, 1 ms). A
// WS2812's times are whole ticks at 40 MHz (300, 625 and 1250 ns: 12, 25 and 50), the nearest at 48 (14, 30, 60: 292,
// 625 and 1250 ns). The RMT cannot send an entry shorter than 5 APB cycles and 6 of its own clock (C3 TRM 33.3.2,
// equation 33.1: "5 x Tapb_clk + 6 x Trmt_sclk < period x Tclk_div"; the S3's pre-release TRM says 3 and 5 there), 11
// cycles of the crystal at the slowest APB a runtime runs (the crystal's): each part must be longer, 275 ns at 40 MHz.
// A chip whose APB can be slower than its crystal says how many (ESP_RMT_SHORTEST_CYCLES: the C5's 12, 250 ns).
//
// The RAM: each TX channel has its own block (CONF0's MEM_SIZE 1, as after reset), so every TX channel can send at once;
// the RX channels' blocks (the S3's 4 to 7, the others' 2 and 3) are left alone, no channel taking them with a larger
// MEM_SIZE. A frame is longer than a block holds (48 words: two LEDs), so the block wraps (MEM_TX_WRAP_EN: "the
// transmitter sends the data from RAM in loops till an end-marker is encountered", C3 TRM 33.3.4.2) and is refilled as
// it goes, as ESP-IDF's rmt_tx.c does it: the block filled first; TX_LIM 24, half the block, so that TX_THR_EVENT comes
// each time the transmitter has sent 24 words ("When an RMT_CHn_TX_THR_EVENT_INT interrupt is detected by software, the
// already used RAM region can be updated with new pulse codes", 33.3.4.2; rmt_isr_handle_tx_threshold refills the half
// just sent at each); the end-marker after the last bit. The event is polled, not taken as an interrupt: a handler would
// be in every program's dispatch. A refill has 24 bits' time (30 us of a WS2812's 1.25 us bits) before the transmitter
// comes back to it, so interrupts are held off while the RMT sends (esp_interrupts_off): a handler that ran longer
// would let it send old words. That is about 30 us an LED (24 bits); 60 LEDs hold them off 1.8 ms. Then TX_END, and
// the reset time, slept with interrupts on (ChipSharp_Runtime_DelayMicroseconds): the line low from the end of the
// last bit on.
//
// The registers as ESP-IDF's rmt_ll.h sets them for a TX channel (rmt_tx.c's rmt_new_tx_channel and
// rmt_tx_do_transaction): the RAM written by the CPU directly (SYS_CONF's APB_FIFO_MASK 1, "NONFIFO mode", 33.3.2;
// rmt_hal_init's rmt_ll_enable_mem_access_nonfifo), the register and memory clocks kept on (SYS_CONF's CLK_EN and
// MEM_CLK_FORCE_ON: ESP-IDF v4.4's rmt_ll_enable_drive_clock), no interrupt enabled; CONF0 with DIV_CNT, MEM_SIZE 1,
// MEM_TX_WRAP_EN, IDLE_OUT_EN with IDLE_OUT_LV 0 (the line idles low: the level "is determined by ... the content of
// RMT_IDLE_OUT_LV_CHn, depending on the configuration of RMT_IDLE_OUT_EN_CHn", 33.3.4.1) and the carrier off (its reset
// value has CARRIER_EN 1); TX_LIM's TX_LIM 24; then CONF_UPDATE, which these take effect at (33.3.6, Table 33.3-1:
// DIV_CNT, the idle level, the carrier, TX_LIM; and wrap and MEM_SIZE, 33.3.4.2). Each write: the read pointer reset
// (MEM_RD_RST, APB_MEM_RST: rmt_ll_tx_reset_pointer, "reset pointer for new transaction"), the channel's interrupt bits
// cleared, the block filled, then CONF_UPDATE and TX_START (rmt_ll_tx_start: "update other configuration registers
// before start transmitting").
//
// The pin: the channel's output signal through the GPIO matrix (OEN_SEL 0: the RMT's outputs are always enabled, "1'd1"
// in the C3 TRM's Table 5.11-1), the pad the matrix's, push-pull, as Pwm's are. The same pin and times again change
// nothing but the reset time, and give the pin back to the RMT should Pin have taken it meanwhile.
//
// Compiled in espressif_pwm.c's object (where the chip's header defines ESP_RMT_TX_CHANNELS), not one of its own, as
// espressif_pulse_counter.h is: an ESP image carries the SHA-256 of the whole ELF file, and an object more puts its
// file's name in the ELF file's symbol table. Its variable is in a section of its own (as the pulse counters' are: LLVM
// merges a file's static variables of one section, which would move the PWM's in every program that uses PWM).
//
// A pin the chip does not have, times out of order or that the RMT cannot make, a pin more than the TX channels, and a
// write before Bitstream.Open stop the program with a message (chipsharp_hardware_failure, espressif_failures.c).

#ifndef ESPRESSIF_BITSTREAM_H
#define ESPRESSIF_BITSTREAM_H

#include "chipsharp_hardware.h"
#include "espressif.h"

#define BITSTREAM_BLOCK_WORDS 48u               // a channel's block (SOC_RMT_MEM_WORDS_PER_CHANNEL)
#define BITSTREAM_HALF_WORDS 24u                // TX_LIM: half a block, refilled at each TX_THR_EVENT
#define BITSTREAM_DURATION_MAX 32767u           // an entry's duration, 15 bits
#define BITSTREAM_DIVIDER_MAX 256u              // DIV_CNT: 1 to 255, and 0 for 256 (C3 TRM 33.3.3)
#ifndef ESP_RMT_SHORTEST_CYCLES
#define ESP_RMT_SHORTEST_CYCLES 11u             // an entry must be longer: 5 APB and 6 RMT clock cycles (above)
#endif
#define BITSTREAM_SHORTEST_CYCLES ESP_RMT_SHORTEST_CYCLES
#define BITSTREAM_PERIOD_MAX 1000000            // the longest bit taken, 1 ms

// CHn_TX_CONF0's fields, the same on the four chips (their SVDs): TX_START (0), MEM_RD_RST (1), APB_MEM_RST (2),
// MEM_TX_WRAP_EN (4), IDLE_OUT_LV (5), IDLE_OUT_EN (6), DIV_CNT (15-8), MEM_SIZE (19-16), CONF_UPDATE (24); the carrier's
// CARRIER_EFF_EN (20), CARRIER_EN (21) and CARRIER_OUT_LV (22) and TX_CONTI_MODE (3) left at 0
#define BITSTREAM_TX_START (1u << 0)
#define BITSTREAM_MEM_RD_RST (1u << 1)
#define BITSTREAM_APB_MEM_RST (1u << 2)
#define BITSTREAM_MEM_TX_WRAP_EN (1u << 4)
#define BITSTREAM_IDLE_OUT_EN (1u << 6)
#define BITSTREAM_DIV_CNT(divider) (((unsigned int)(divider) & 0xffu) << 8)
#define BITSTREAM_MEM_SIZE(blocks) ((unsigned int)(blocks) << 16)
#define BITSTREAM_CONF_UPDATE (1u << 24)

// INT_RAW's and INT_CLR's bits of TX channel n: TX_END n, the error (TX_ERR) 4 + n, TX_THR_EVENT 8 + n, TX_LOOP 12 + n
#define BITSTREAM_TX_END(channel) (1u << (unsigned int)(channel))
#define BITSTREAM_TX_ERR(channel) (1u << (4u + (unsigned int)(channel)))
#define BITSTREAM_TX_THR(channel) (1u << (8u + (unsigned int)(channel)))
#define BITSTREAM_TX_ALL(channel) (0x1111u << (unsigned int)(channel))

// Channel n's registers (4 bytes apart) and block
#define BITSTREAM_CONF0(channel) (*(volatile uint32_t *)(ESP_RMT_TX_CONF0_ADDRESS + 4u * (unsigned int)(channel)))
#define BITSTREAM_LIM(channel) (*(volatile uint32_t *)(RMT_CH0_TX_LIM_ADDRESS + 4u * (unsigned int)(channel)))
#define BITSTREAM_RAM(channel) ((volatile uint32_t *)(ESP_RMT_RAM + 4u * BITSTREAM_BLOCK_WORDS * (unsigned int)(channel)))

// An entry: its level in bit 15, its duration below; a word the high entry first, then the low one
#define BITSTREAM_WORD(high, low) ((uint32_t)(high) | 0x8000u | ((uint32_t)(low) << 16))

// A TX channel's pin and what it sends.
struct bitstream_channel
{
    unsigned int pin;              // the GPIO + 1; 0 while the channel is free
    int zero_high, one_high, period;
    uint32_t conf0;                // CHn_TX_CONF0 without its one-shot bits
    uint32_t zero, one;            // the words of a 0 and a 1
    unsigned int reset;            // microseconds the line stays low after a write, rounded up
};

// The RMT's clocks on, and the channels: in a section of their own (above)
static struct
{
    unsigned int started;
    struct bitstream_channel channels[ESP_RMT_TX_CHANNELS];
} bitstream_state __attribute__((section(".bss.chipsharp_bitstream_state")));

// Where a write is: the next byte, the mask of its next bit, the end; ended once the end-marker is in the RAM.
struct bitstream_cursor
{
    const unsigned char *data;
    const unsigned char *end;
    unsigned int mask;
    int ended;
};

// The time in ticks of the crystal over divider: ns * MHz / (1000 * divider), rounded (below 2^32: 10^6 ns at 48 MHz).
static unsigned int bitstream_ticks(int ns, unsigned int divider)
{
    return ((unsigned int)ns * ESP_RMT_SOURCE_MHZ + 500u * divider) / (1000u * divider);
}

// The channel that sends on pin; null when none does.
static struct bitstream_channel *bitstream_find(int pin)
{
    for (unsigned int i = 0; i < ESP_RMT_TX_CHANNELS; i++)
    {
        if (bitstream_state.channels[i].pin == (unsigned int)pin + 1u)
        {
            return &bitstream_state.channels[i];
        }
    }

    return 0;
}

// Up to count words of the RAM from words on: a word for each bit, then the end-marker (a word of 0: both durations 0);
// nothing after it.
static void bitstream_fill(volatile uint32_t *words, unsigned int count, struct bitstream_cursor *cursor, uint32_t zero,
    uint32_t one)
{
    const unsigned char *data = cursor->data;
    unsigned int mask = cursor->mask;
    for (unsigned int i = 0; i < count; i++)
    {
        if (data == cursor->end)
        {
            words[i] = 0;
            cursor->ended = 1;
            break;
        }

        words[i] = (*data & mask) != 0 ? one : zero;
        mask >>= 1;
        if (mask == 0)
        {
            mask = 0x80u;
            data++;
        }
    }

    cursor->data = data;
    cursor->mask = mask;
}

void ChipSharp_Runtime_BitstreamOpen(chipsharp_i32 pin, chipsharp_i32 zero_high, chipsharp_i32 one_high,
    chipsharp_i32 period, chipsharp_i32 reset)
{
    if (!esp_is_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} does not exist: a bit stream's pin on the "
            ESP_CHIP_NAME " is " ESP_PINS_TEXT ". (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (zero_high <= 0 || one_high <= zero_high || period <= one_high || period > BITSTREAM_PERIOD_MAX || reset < 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period "
            "<= 1000000 ns and a reset of 0 ns or more: not {0}, {1}, {2} and {3}. (Parameter 'period')",
            zero_high, one_high, period, reset);
    }

    struct bitstream_channel *channel = bitstream_state.started ? bitstream_find(pin) : 0;
    for (unsigned int i = 0; channel == 0 && i < ESP_RMT_TX_CHANNELS; i++)
    {
        channel = bitstream_state.channels[i].pin == 0 ? &bitstream_state.channels[i] : 0;
    }

    if (channel == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot be a bit stream: the " ESP_CHIP_NAME
            "'s RMT has " ESP_RMT_TX_CHANNELS_TEXT " TX channels, and they drive " ESP_RMT_TX_CHANNELS_TEXT " other pins "
            "already.", pin, 0, 0, 0);
    }

    unsigned int index = (unsigned int)(channel - bitstream_state.channels);
    channel->reset = ((unsigned int)reset + 999u) / 1000u;
    if (channel->pin != 0 && channel->zero_high == zero_high && channel->one_high == one_high
        && channel->period == period)
    {
        // the same pin at the same times: as it is, the pin given back to the RMT should Pin have taken it meanwhile
        esp_connect_output(pin, ESP_RMT_SIGNAL0 + index);
        return;
    }

    // the ticks: the smallest divider whose longest part (a 0's low, or a 1's high) fits an entry
    unsigned int divider = 1;
    unsigned int high0, high1, bit;
    for (;;)
    {
        high0 = bitstream_ticks(zero_high, divider);
        high1 = bitstream_ticks(one_high, divider);
        bit = bitstream_ticks(period, divider);
        if ((bit - high0 <= BITSTREAM_DURATION_MAX && high1 <= BITSTREAM_DURATION_MAX) || divider == BITSTREAM_DIVIDER_MAX)
        {
            break;
        }

        divider++;
    }

    // every part longer than the RMT's shortest entry, the two highs apart, a 1's low left
    unsigned int shortest = high0 < bit - high1 ? high0 : bit - high1;
    if (high1 <= high0 || bit <= high1 || shortest * divider <= BITSTREAM_SHORTEST_CYCLES)
    {
        chipsharp_hardware_failure("System.ArgumentException: The " ESP_CHIP_NAME "'s RMT cannot make bits of {2} ns high "
            "for {0} or {1} ns: at " ESP_RMT_CLOCK_TEXT " each part (a 0's and a 1's high and low) must be longer than "
            ESP_RMT_SHORTEST_TEXT ", and a 0's high a tick shorter than a 1's. (Parameter 'period')", zero_high, one_high,
            period, 0);
    }

    unsigned int enabled = esp_interrupts_off();
    if (!bitstream_state.started)
    {
        // the RMT's clocks on, through a reset (every channel idle, no interrupt enabled: their reset values), its clock
        // the crystal (the chip's); the RAM the CPU's to write, the register and memory clocks kept on
        esp_rmt_start();
        RMT_SYS_CONF |= RMT_SYS_CONF_APB_FIFO_MASK_MASK | RMT_SYS_CONF_MEM_CLK_FORCE_ON_MASK | RMT_SYS_CONF_CLK_EN_MASK;
        bitstream_state.started = 1;
    }

    // the channel: its divider, its own block wrapping, idle low, no carrier; TX_LIM half the block; taken at CONF_UPDATE
    channel->conf0 = BITSTREAM_DIV_CNT(divider) | BITSTREAM_MEM_SIZE(1) | BITSTREAM_MEM_TX_WRAP_EN | BITSTREAM_IDLE_OUT_EN;
    channel->zero = BITSTREAM_WORD(high0, bit - high0);
    channel->one = BITSTREAM_WORD(high1, bit - high1);
    BITSTREAM_LIM(index) = BITSTREAM_HALF_WORDS;
    BITSTREAM_CONF0(index) = channel->conf0;
    BITSTREAM_CONF0(index) = channel->conf0 | BITSTREAM_CONF_UPDATE;
    RMT_REF_CNT_RST = 1u << index;
    RMT_INT_CLR = BITSTREAM_TX_ALL(index);
    esp_interrupts_back(enabled);

    // the pin the channel's output, low (the channel idles low), push-pull
    esp_pad(pin, 0);
    esp_open_drain(pin, 0);
    esp_connect_output(pin, ESP_RMT_SIGNAL0 + index);

    channel->zero_high = zero_high;
    channel->one_high = one_high;
    channel->period = period;
    channel->pin = (unsigned int)pin + 1u;
}

void ChipSharp_Runtime_BitstreamWrite(chipsharp_i32 pin, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct bitstream_channel *channel = bitstream_state.started && pin >= 0 ? bitstream_find(pin) : 0;
    if (channel == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a bit stream: call "
            "Bitstream.Open({0}, zeroHigh, oneHigh, period, reset) first.", pin, 0, 0, 0);
    }

    if (count <= 0)
    {
        return;
    }

    unsigned int index = (unsigned int)(channel - bitstream_state.channels);
    volatile uint32_t *ram = BITSTREAM_RAM(index);
    uint32_t done = BITSTREAM_TX_END(index) | BITSTREAM_TX_ERR(index);
    struct bitstream_cursor cursor = { data, data + count, 0x80u, 0 };

    // the whole frame with interrupts held off, so that each refill comes in time (above)
    unsigned int enabled = esp_interrupts_off();
    BITSTREAM_CONF0(index) = channel->conf0 | BITSTREAM_MEM_RD_RST | BITSTREAM_APB_MEM_RST;
    BITSTREAM_CONF0(index) = channel->conf0;
    RMT_INT_CLR = BITSTREAM_TX_ALL(index);
    bitstream_fill(ram, BITSTREAM_BLOCK_WORDS, &cursor, channel->zero, channel->one);
    BITSTREAM_CONF0(index) = channel->conf0 | BITSTREAM_CONF_UPDATE;
    BITSTREAM_CONF0(index) = channel->conf0 | BITSTREAM_TX_START;

    // each time the transmitter has sent half the block, that half refilled, until the end-marker is in
    unsigned int half = 0;
    while (!cursor.ended)
    {
        uint32_t raw;
        while (((raw = RMT_INT_RAW) & (BITSTREAM_TX_THR(index) | done)) == 0)
        {
        }

        if ((raw & done) != 0)
        {
            break;
        }

        RMT_INT_CLR = BITSTREAM_TX_THR(index);
        bitstream_fill(ram + half * BITSTREAM_HALF_WORDS, BITSTREAM_HALF_WORDS, &cursor, channel->zero, channel->one);
        half ^= 1u;
    }

    while ((RMT_INT_RAW & done) == 0)
    {
    }

    RMT_INT_CLR = BITSTREAM_TX_ALL(index);
    esp_interrupts_back(enabled);

    // the line low from the end of the last bit on: the reset
    ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)channel->reset);
}

#endif
