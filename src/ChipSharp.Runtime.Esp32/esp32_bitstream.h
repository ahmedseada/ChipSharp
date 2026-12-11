// ChipSharp runtime for the Espressif ESP32: bit streams, ChipSharp.Hardware.Bitstream, on the RMT. Not yet tried on a
// real board: chipsim's model of the RMT (src/ChipSharp.Simulators/Esp32/EspRmt.cs) is all it has run on.
//
// Freestanding, like esp32_runtime.c. A bit stream is a pin an RMT channel drives, bit by bit, for parts that take their
// data as pulses on one wire (WS2812, SK6812 and their kin): each bit a high, then a low, period nanoseconds in all, high
// for zero_high of them for a 0 and one_high for a 1, each byte's most significant bit first.
//
// The RMT (0x3ff56000; TRM v5.9, chapter 30 "Remote Control Peripheral"; ESP-IDF v6.0's soc/esp32 rmt_reg.h and
// rmt_struct.h, and esp_hal_rmt's esp32 hal/rmt_ll.h) has eight channels and 512 words of RAM at 0x3ff56800, eight
// blocks of 64 (30.2.2). A channel's transmitter reads the RAM from its own block on (channel n's is block n), a word at a
// time, and sends the word's two entries, the low 16 bits first: each a level (bit 15) for a period of 1 to 32767 ticks
// of the channel's clock (bits 14-0); an entry of period 0 ends the transmission (30.2.2, 30.2.4; rmt_struct.h's
// rmt_item32_t, ESP-IDF's rmt_symbol_word_t). Here a word is a bit: high for the 0's or the 1's high ticks, then low
// for the rest of the bit. A channel's clock is the APB (CONF1's REF_ALWAYS_ON 1, ESP-IDF's rmt_ll_set_group_clock_src)
// divided by CONF0's DIV_CNT, 1 to 255 (0 is 256; rmt_ll_tx_set_channel_clock_div; TRM 30.2.3): ChipSharp runs the APB at
// the crystal's 40 MHz (esp32_bus.h's ESP32_APB_HZ), so DIV_CNT 1 is a tick of 25 ns, and up to 819 us an entry. Each
// time is made the nearest tick to it: the 0's high, the 1's high and the bit, each edge rounded, the lows what is left
// (300, 625 and 1250 ns are 12, 25 and 50 ticks exactly; 400, 800 and 1250 16, 32 and 50). A part longer than 32767
// ticks takes DIV_CNT 2 (50 ns ticks: a bit may be up to 1 ms, Bitstream's longest).
//
//   ChipSharp_Runtime_BitstreamOpen    Bitstream.Open: the pin a channel's, low: channels 0 to 7 in the order the pins
//                                      open (8 pins at once). The RMT's clock on and the RMT reset when the first pin
//                                      opens (DPORT_PERIP_CLK_EN's and _RST_EN's RMT bit, 9: rmt_ll_enable_bus_clock,
//                                      rmt_ll_reset_register), its RAM written directly, not through the FIFO
//                                      (APB_CONF's APB_FIFO_MASK, rmt_ll_enable_mem_access_nonfifo), the transmitters
//                                      wrapping around their memory (APB_CONF's MEM_TX_WRAP_EN, which the ESP32 has for
//                                      all channels at once: rmt_ll_tx_enable_wrap). The channel: CONF0 its divider, no
//                                      carrier (CARRIER_EN is 1 at reset), MEM_PD 0 (rmt_ll_mem_power_by_pmu); CONF1 the
//                                      APB, the RAM the transmitter's (MEM_OWNER 0: TRM 30.2.2, it is 1 at reset) and the
//                                      line low while idle (IDLE_OUT_EN 1, IDLE_OUT_LV 0: rmt_ll_tx_fix_idle_level; TRM
//                                      30.2.4), its divider restarted (REF_CNT_RST); then the pin given to the channel's
//                                      output signal through the GPIO matrix (gpio_sig_map.h: RMT_SIG_OUT0_IDX 87 to
//                                      RMT_SIG_OUT7_IDX 94). The same pin and times again change nothing but the reset,
//                                      the pin given back to the channel should Pin or Pwm have taken it meanwhile.
//   ChipSharp_Runtime_BitstreamWrite   Bitstream.Write: the bytes into the channel's RAM, a word a bit, an end word (period
//                                      0) after the last, the transmitter started (CONF1's TX_START: rmt_ll_tx_start),
//                                      the RAM refilled as it sends (below), then TX_END waited for (INT_RAW bit 3n:
//                                      RMT_LL_EVENT_TX_DONE): the last bit's low has gone out and the line is low; then
//                                      the reset slept through (ChipSharp_Runtime_DelayMicroseconds).
//
// The memory. Write runs alone (a handler never calls it) and the RMT sends nothing but during a Write, so every block
// is free while it runs: the channel takes all the blocks from its own to the last (CONF0's MEM_SIZE, 8 - n: TRM
// 30.2.2, "setting this to >1 will prompt the channel to use the memory of subsequent channels as well"; ESP-IDF's
// mem_block_symbols), so channel 0 has 512 words, channel 7 64; the other channels' blocks hold nothing of theirs, and
// they keep driving their pins low meanwhile (IDLE_OUT_EN). A write of up to (words - 1) / 8 bytes (63 on channel 0, 7
// on channel 7) is in the RAM, with its end word, before the transmitter starts. A longer one is refilled as ESP-IDF's
// rmt_tx.c refills it ("ping-pong"): the memory in two halves, TX_LIM half its words (rmt_ll_tx_set_limit:
// ping_pong_symbols, mem_block_num * 64 / 2), and each time the transmitter has sent that many more it sets INT_RAW's
// TX_THR_EVENT bit (24 + n: RMT_LL_EVENT_TX_THRES; TRM 30.2.6), the half it has just sent is written with the next bytes
// while it sends the other, and it wraps from the memory's last word to its first (30.2.4: "the already sent data should
// be replaced by subsequent events, so that when the wraparound happens the transmitter will seamlessly continue"). The
// bit is polled, with interrupts masked from the start until the end word is in the RAM, so that no handler makes a
// refill late: a late one would send words of the half before again. That costs the program's handlers that time: for
// a WS2812 (24 bits of 1.25 us, 30 us an LED), about 30 us for each LED past what the memory holds at the start (21 on
// channel 0, 2 on channel 7). No interrupt handler does it: the dispatch names every CPU interrupt's handler in every
// program (xtensa_dispatch.c), so a handler of the RMT's would be in every program that never sends a bit. A refill that
// still comes late (bits so short that the CPU cannot write half the memory while the RMT sends the other half: in
// chipsim, bits under about 350 ns) is seen, the next TX_THR_EVENT set before the half is written: the RMT is stopped
// as ESP-IDF stops an ESP32's (every word of its memory an end word: rmt_tx.c's rmt_tx_disable without
// RMT_LL_SUPPORT(ASYNC_STOP)) and the program with it, saying how many bytes fit without a refill.
//
// A pin the chip does not have or that cannot drive (GPIO 34-39), times out of order or that the RMT cannot make, a
// ninth pin, a pin written before Bitstream.Open, and a refill that came late stop the program with a message
// (chipsharp_hardware_failure, esp32_failures.c).
//
// Compiled in esp32_pwm.c's object, not one of its own, for esp32_pulse_counter.h's reason (an ESP image carries the
// SHA-256 of the whole ELF file, and an object more puts its file's name in its symbol table), its variables each in a
// section of their own (as espressif_pulse_counter.h's: LLVM merges only variables of one section), so that a program that
// never sends a bit has the image it had before.

#ifndef ESP32_BITSTREAM_H
#define ESP32_BITSTREAM_H

#include "chipsharp_hardware.h"
#include "esp32_chip.h"
#include "esp32_bus.h"

#define STREAM_CHANNELS 8
#define STREAM_BLOCK_WORDS 64u          // a block of the RAM: 64 words (TRM 30.2.2; SOC_RMT_MEM_WORDS_PER_CHANNEL)
#define STREAM_PERIOD_MAX 1000000       // the longest bit taken, 1 ms
#define STREAM_DURATION_MAX 32767u      // an entry's period: 15 bits
#define STREAM_DIVIDER_MAX 255u
#define STREAM_APB_MHZ (ESP32_APB_HZ / 1000000u)

// The RAM, channel n's first word at block n (TRM 30.2.2: start_addr_chn = 0x3FF56800 + 64 * 4 * n)
#define STREAM_RAM 0x3ff56800u
#define STREAM_WORD(index) (*(volatile uint32_t *)(STREAM_RAM + 4u * (unsigned int)(index)))

// Channel n's registers: CONF0 and CONF1 8 apart, TX_LIM 4 apart (TRM 30.3; rmt_struct.h's conf_ch[8], tx_lim_ch[8])
#define STREAM_CONF0(ch) (*(volatile uint32_t *)(RMT_CH0CONF0_ADDRESS + 8u * (unsigned int)(ch)))
#define STREAM_CONF1(ch) (*(volatile uint32_t *)(RMT_CH0CONF1_ADDRESS + 8u * (unsigned int)(ch)))
#define STREAM_LIMIT(ch) (*(volatile uint32_t *)(RMT_CH0_TX_LIM_ADDRESS + 4u * (unsigned int)(ch)))

// INT_RAW's (and INT_CLR's) bits of channel n: TX_END 3n, TX_THR_EVENT 24 + n (rmt_ll.h's RMT_LL_EVENT_TX_DONE and
// RMT_LL_EVENT_TX_THRES; the SVD's dimIncrement 3 and 1)
#define STREAM_END(ch) (1u << (3u * (unsigned int)(ch)))
#define STREAM_THRESHOLD(ch) (1u << (24u + (unsigned int)(ch)))

// CONF1 as a transmitter keeps it: the APB, the line low while idle, MEM_OWNER 0 (the transmitter's), no continuous mode
#define STREAM_CONF1_IDLE (RMT_CH0CONF1_REF_ALWAYS_ON_MASK | RMT_CH0CONF1_IDLE_OUT_EN_MASK)

// An entry's level (bit 15) and the word of a bit: high for `high` ticks, then low for `low`
#define STREAM_LEVEL_HIGH 0x8000u
#define STREAM_BIT_WORD(high, low) (STREAM_LEVEL_HIGH | (uint32_t)(high) | ((uint32_t)(low) << 16))

// The output signal of channel 0 in the GPIO matrix (gpio_sig_map.h: RMT_SIG_OUT0_IDX); channel n's is 87 + n
#define STREAM_SIGNAL0 87u

// Each variable in a section of its own (see the top): not merged with the PWM's or the pulse counters'.
#define STREAM_VARIABLE(name) __attribute__((section(".bss.chipsharp_bitstream_" #name)))

// A pin a channel drives: the channel is the stream's place in stream_channels.
struct esp32_stream
{
    unsigned int pin;               // the GPIO + 1; 0 while the channel is free
    int zero_high, one_high, period; // the times Open was given
    uint32_t zero, one;             // the words of a 0 and a 1
    unsigned int reset;             // microseconds the line stays low after a write, rounded up
};

static struct esp32_stream stream_channels[STREAM_CHANNELS] STREAM_VARIABLE(channels);
static unsigned int stream_started STREAM_VARIABLE(started); // the RMT's clock is on and it is set up

// A write's state: where the next bytes go and what is left of them.
struct esp32_stream_fill
{
    const unsigned char *data, *end; // the next byte, and the end of the bytes
    uint32_t zero, one;
    int ended;                       // the end word is in the RAM
};

// The stream on the pin; null when it has none.
static struct esp32_stream *stream_find(chipsharp_i32 pin)
{
    for (unsigned int i = 0; i < STREAM_CHANNELS; i++)
    {
        if (stream_channels[i].pin == (unsigned int)pin + 1u)
        {
            return &stream_channels[i];
        }
    }

    return 0;
}

// A time in ticks of the channel's clock (APB / divider), the nearest.
static unsigned int stream_ticks(int nanoseconds, unsigned int divider)
{
    return ((unsigned int)nanoseconds * STREAM_APB_MHZ + 500u * divider) / (1000u * divider);
}

// The pin given to the channel's output signal through the GPIO matrix (the pad the matrix's, push-pull).
static void stream_connect(chipsharp_i32 pin, unsigned int channel)
{
    unsigned int ps = esp32_interrupts_off();
    esp32_select(chipsharp_esp32_pad(pin), ESP32_IO_MUX_GPIO, 0);
    esp32_open_drain(pin, 0);
    esp32_connect_output(pin, STREAM_SIGNAL0 + channel);
    esp32_interrupts_back(ps);
}

void ChipSharp_Runtime_BitstreamOpen(chipsharp_i32 pin, chipsharp_i32 zero_high, chipsharp_i32 one_high, chipsharp_i32 period,
    chipsharp_i32 reset)
{
    if (!esp32_output_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be a bit stream: the ESP32's outputs are "
            "GPIO 0-19, 21-23, 25-27, 32 and 33 (34-39 are inputs only). (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (zero_high <= 0 || one_high <= zero_high || period <= one_high || period > STREAM_PERIOD_MAX || reset < 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period "
            "<= 1000000 ns and a reset of 0 ns or more: not {0}, {1}, {2} and {3}. (Parameter 'period')",
            zero_high, one_high, period, reset);
    }

    struct esp32_stream *stream = stream_find(pin);
    for (unsigned int i = 0; stream == 0 && i < STREAM_CHANNELS; i++)
    {
        stream = stream_channels[i].pin == 0 ? &stream_channels[i] : 0;
    }

    if (stream == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot be a bit stream: the RMT's 8 "
            "channels drive 8 other pins already.", pin, 0, 0, 0);
    }

    unsigned int channel = (unsigned int)(stream - stream_channels);
    stream->reset = ((unsigned int)reset + 999u) / 1000u;
    if (stream->pin != 0 && stream->zero_high == zero_high && stream->one_high == one_high && stream->period == period)
    {
        stream_connect(pin, channel); // the same pin at the same times: as it is
        return;
    }

    // the smallest divider whose ticks hold every part in an entry's 15 bits: 1, or 2 for a part over 819 us
    unsigned int divider = 1, high0 = 0, high1 = 0, bit = 0;
    for (; divider <= STREAM_DIVIDER_MAX; divider++)
    {
        high0 = stream_ticks(zero_high, divider);
        high1 = stream_ticks(one_high, divider);
        bit = stream_ticks(period, divider);
        if (bit - high0 <= STREAM_DURATION_MAX && high1 <= STREAM_DURATION_MAX)
        {
            break;
        }
    }

    if (high0 == 0 || high1 <= high0 || bit <= high1)
    {
        chipsharp_hardware_failure("System.ArgumentException: The ESP32's RMT cannot make bits of {2} ns high for {0} or "
            "{1} ns: in ticks of 25 ns (50 ns for a part over 819 us), the nearest to each time, the 0's high must be a "
            "tick or more, the 1's high longer and the bit longer still. (Parameter 'period')", zero_high, one_high, period, 0);
    }

    unsigned int ps = esp32_interrupts_off();
    if (!stream_started)
    {
        // the RMT's clock on and the RMT reset; its RAM the CPU's to write, the transmitters wrapping around
        esp32_peripheral_reset(DPORT_PERIP_CLK_EN_RMT_CLK_EN_MASK);
        RMT_APB_CONF = RMT_APB_CONF_APB_FIFO_MASK_MASK | RMT_APB_CONF_MEM_TX_WRAP_EN_MASK;
        stream_started = 1;
    }

    // the line low while idle and the clock the APB first, then the divider (restarted), no carrier, the RAM powered
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    STREAM_CONF0(channel) = RMT_CH0CONF0_DIV_CNT(divider) | RMT_CH0CONF0_MEM_SIZE(1);
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE | RMT_CH0CONF1_REF_CNT_RST_MASK;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    RMT_INT_CLR = STREAM_END(channel) | STREAM_THRESHOLD(channel);
    stream->zero = STREAM_BIT_WORD(high0, bit - high0);
    stream->one = STREAM_BIT_WORD(high1, bit - high1);
    stream->zero_high = zero_high;
    stream->one_high = one_high;
    stream->period = period;
    stream->pin = (unsigned int)pin + 1u;
    esp32_interrupts_back(ps);
    stream_connect(pin, channel);
}

// Writes the next bytes into the RAM from word `at`, a word a bit, as many as `words` hold, and the end word after the
// last byte when there is room for it. `words` is a multiple of 8: a byte never straddles two halves. The stores go
// through a plain pointer, not a volatile one, so that they are not each a MEMW apart (clang puts one before every
// volatile access on Xtensa): this loop is what a refill costs, a few cycles a bit. One MEMW after them all makes them
// done before the transmitter is started or the next event looked at.
static void stream_fill(struct esp32_stream_fill *fill, unsigned int at, unsigned int words)
{
    uint32_t *word = (uint32_t *)(STREAM_RAM + 4u * at);
    uint32_t *last = word + words;
    const unsigned char *data = fill->data;
    const unsigned char *end = fill->end;
    uint32_t zero = fill->zero;
    uint32_t one = fill->one;
    for (; data < end && word < last; data++, word += 8)
    {
        unsigned int byte = *data;
        word[0] = (byte & 0x80u) != 0 ? one : zero;
        word[1] = (byte & 0x40u) != 0 ? one : zero;
        word[2] = (byte & 0x20u) != 0 ? one : zero;
        word[3] = (byte & 0x10u) != 0 ? one : zero;
        word[4] = (byte & 0x08u) != 0 ? one : zero;
        word[5] = (byte & 0x04u) != 0 ? one : zero;
        word[6] = (byte & 0x02u) != 0 ? one : zero;
        word[7] = (byte & 0x01u) != 0 ? one : zero;
    }

    fill->data = data;
    if (data == end && word < last)
    {
        *word = 0; // the end word: a period of 0, the line low
        fill->ended = 1;
    }

    __asm__ volatile("memw" : : : "memory");
}

void ChipSharp_Runtime_BitstreamWrite(chipsharp_i32 pin, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct esp32_stream *stream = pin >= 0 && pin < ESP32_PIN_LIMIT ? stream_find(pin) : 0;
    if (stream == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a bit stream: call "
            "Bitstream.Open({0}, zeroHigh, oneHigh, period, reset) first.", pin, 0, 0, 0);
    }

    if (count <= 0)
    {
        return;
    }

    // every block from the channel's own to the last, its first and second halves
    unsigned int channel = (unsigned int)(stream - stream_channels);
    unsigned int words = STREAM_BLOCK_WORDS * (STREAM_CHANNELS - channel);
    unsigned int half = words / 2u;
    unsigned int first = STREAM_BLOCK_WORDS * channel;
    struct esp32_stream_fill fill = { data, data + count, stream->zero, stream->one, 0 };

    // the memory and the threshold, the read address back to the first word (rmt_ll_tx_reset_pointer), the RAM filled,
    // the events of before cleared (rmt_tx.c: "Threshold interrupt may be generated by accident")
    STREAM_CONF0(channel) = (STREAM_CONF0(channel) & RMT_CH0CONF0_DIV_CNT_MASK)
        | RMT_CH0CONF0_MEM_SIZE(STREAM_CHANNELS - channel);
    STREAM_LIMIT(channel) = half;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE | RMT_CH0CONF1_MEM_RD_RST_MASK | RMT_CH0CONF1_APB_MEM_RST_MASK;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    stream_fill(&fill, first, words);
    RMT_INT_CLR = STREAM_END(channel) | STREAM_THRESHOLD(channel);

    // sent: with interrupts masked while halves are still to be refilled (each the one just sent, the first first)
    int masked = !fill.ended;
    unsigned int ps = masked ? esp32_interrupts_off() : 0u;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE | RMT_CH0CONF1_TX_START_MASK;
    unsigned int next = first;
    while (!fill.ended)
    {
        while ((RMT_INT_RAW & STREAM_THRESHOLD(channel)) == 0)
        {
        }

        RMT_INT_CLR = STREAM_THRESHOLD(channel);
        stream_fill(&fill, next, half);
        next = next == first ? first + half : first;
        if ((RMT_INT_RAW & STREAM_THRESHOLD(channel)) != 0)
        {
            // the other half was sent before this one was written: the RMT stopped at its next word, then the program
            for (unsigned int i = 0; i < words; i++)
            {
                STREAM_WORD(first + i) = 0;
            }

            while ((RMT_INT_RAW & STREAM_END(channel)) == 0)
            {
            }

            STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
            RMT_INT_CLR = STREAM_END(channel) | STREAM_THRESHOLD(channel);
            esp32_interrupts_back(ps);
            chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0}'s bits of {1} ns went out faster than "
                "the CPU could write the next ones into the RMT's memory: write {2} bytes at most at once with bits so "
                "short.", pin, stream->period, (chipsharp_i32)((words - 1u) / 8u), 0);
        }
    }

    if (masked)
    {
        esp32_interrupts_back(ps);
    }

    // the end word reached: the last bit's low has gone out, the line idles low; TX_START cleared (as ESP-IDF v4's
    // rmt_ll_tx_stop for the ESP32 left it), the events cleared
    while ((RMT_INT_RAW & STREAM_END(channel)) == 0)
    {
    }

    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    RMT_INT_CLR = STREAM_END(channel) | STREAM_THRESHOLD(channel);
    ChipSharp_Runtime_DelayMicroseconds((int)stream->reset);
}

#endif
