// ChipSharp runtime of an ESP-IDF build on the Xtensa chips (the runtime "espidf-xtensa"): bit streams,
// ChipSharp.Hardware.Bitstream (and so ChipSharp.Components' Ws2812Pin, plain C# over it), on the RMT, in a program that
// uses Wifi (Wi-Fi wave 2, piece E2b), on the ESP32-S3 and the classic ESP32. The freestanding drivers on ESP-IDF, with
// their behaviour, pins, times and messages: the S3's src/ChipSharp.Runtime.Espressif/espressif_bitstream.h (the RMT's
// later design: TX channels of their own) and the ESP32's src/ChipSharp.Runtime.Esp32/esp32_bitstream.h (its earlier
// design: channels that both send and receive), each under its chip's CONFIG_IDF_TARGET_ below, as each says how it
// works and why. Why ChipSharp's own register code and not ESP-IDF's RMT driver, and what stays ESP-IDF's:
// espidf_peripherals.h (the driver's rmt_transmit queues the transaction and its encoder runs in the RMT's interrupt,
// rmt_tx_wait_all_done waits on a FreeRTOS queue: esp_driver_rmt/src/rmt_tx.c; its channels come from ESP-IDF's heap).
//
//   ChipSharp_Runtime_BitstreamOpen   a channel for the pin, its ticks for the times, the pin its output, low
//   ChipSharp_Runtime_BitstreamWrite  the bits, a word each, refilled as they go; then the reset time
//
// What ESP-IDF owns stays its own: the RMT's clock and reset bits change under ESP-IDF's lock (rmt_ll_enable_bus_clock and
// rmt_ll_reset_register in PERIPH_RCC_ATOMIC: SYSTEM_PERIP_CLK_EN0's RMT_CLK_EN on the S3, DPORT_PERIP_CLK_EN's bit 9 on
// the ESP32). The registers are ESP-IDF's names (soc/<chip>/register/soc/rmt_reg.h), the RAM RMTMEM (ESP-IDF's
// soc/<chip>/ld/<chip>.peripherals.ld: PROVIDE ( RMTMEM = 0x3ff56800 ) on the ESP32, 0x60016800 on the S3).
//
// The ticks: 25 ns, as in the freestanding builds, whatever the CPU's clock. The S3's channels count the 40 MHz crystal
// (RMT_SYS_CONF's SCLK_SEL 3, undivided: esp32s3_chip.h's esp_rmt_start). The ESP32's count the APB (CONF1's
// REF_ALWAYS_ON), which ESP-IDF runs at 80 MHz, not the freestanding build's 40: so CONF0's DIV_CNT is twice the
// freestanding build's divider (2 for a 25 ns tick, 4 for the 50 ns of a part over 819 us). A WS2812's 300, 625 and 1250
// ns are 12, 25 and 50 ticks on both chips, exactly. The S3's shortest part stays the freestanding build's 11 cycles of
// the crystal, 275 ns ("5 x Tapb_clk + 6 x Trmt_sclk", the C3 TRM 33.3.2, at the slowest APB a runtime runs, the
// crystal's: ESP-IDF's 80 MHz APB would take 8.5), so a time it takes is one the freestanding build takes too.
//
// The refills are polled with this core's interrupts off, as in the freestanding builds (a handler that ran meanwhile
// would let the RMT send old words), from IRAM (IRAM_ATTR, ESP-IDF's esp_attr.h), not from the flash through the cache,
// so that a refill is never late for a cache miss; this core's level-1 to level-3 interrupts (the program's events,
// FreeRTOS's tick here) wait while the bits go, about 30 us an LED; core 0, where Wi-Fi runs, goes on.
//
// Every wait for the RMT has a time limit, twice the frame's bits' time and a millisecond (the freestanding builds have
// none): on the chips the RMT always ends a frame, but Espressif's QEMU has no RMT on either machine (an unimplemented
// device, which reads 0 and drops writes: hw/xtensa/esp32.c, esp32_soc_add_unimp_device(sys_mem, "esp32.rmt", ...);
// hw/xtensa/esp32s3.c, esp32s3_soc_add_unimp_device(sys_mem, "esp32s3.rmt", ...); hw/misc/unimp.c), whose INT_RAW never
// says a frame ended, and nothing would end a wait there (the task watchdog does not watch core 1: sdkconfig.runtime).
// A frame given up has its channel's memory filled with end markers (so a transmitter that is running stops at its next
// word) and returns.
//
// A pin the chip does not have (on the ESP32, one that cannot drive), times out of order or that the RMT cannot make, a
// pin more than the channels, a write before Bitstream.Open, and (the ESP32) a refill that came late stop the program with
// the freestanding build's message (chipsharp_hardware_failure, espressif_failures.c).

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_attr.h"
#include "esp_private/periph_ctrl.h"
#include "soc/soc.h"
#include "soc/gpio_sig_map.h"
#include "soc/rmt_reg.h"
#include "hal/rmt_ll.h"
#include "espidf_peripherals.h"

#define BITSTREAM_PERIOD_MAX 1000000            // the longest bit taken, 1 ms
#define BITSTREAM_DURATION_MAX 32767u           // an entry's duration, 15 bits
#define BITSTREAM_POLLS 64u                     // looks at INT_RAW between two looks at the time

// The RMT's RAM (ld/<chip>.peripherals.ld)
extern volatile uint32_t RMTMEM[];

// The time by which a frame of count bytes of period ns a bit has gone out: twice its bits and a millisecond, in ticks
// (16 a microsecond: espidf_peripherals.h)
static unsigned long long bitstream_deadline(chipsharp_i32 count, int period)
{
    unsigned long long bits = 8ull * (unsigned long long)(unsigned int)count + 1u;
    return espidf_ticks() + 2ull * bits * (unsigned long long)(unsigned int)period * ESPIDF_TICKS_PER_MICROSECOND / 1000u
        + 1000ull * ESPIDF_TICKS_PER_MICROSECOND;
}

// Waits until INT_RAW has one of bits: INT_RAW then, or 0 when the deadline came first. Interrupts are off.
static IRAM_ATTR uint32_t bitstream_wait(uint32_t bits, unsigned long long deadline)
{
    for (;;)
    {
        for (unsigned int i = 0; i < BITSTREAM_POLLS; i++)
        {
            uint32_t raw = REG_READ(RMT_INT_RAW_REG);
            if ((raw & bits) != 0)
            {
                return raw;
            }
        }

        if (espidf_ticks() > deadline)
        {
            return 0;
        }
    }
}

#if CONFIG_IDF_TARGET_ESP32

// ---- The ESP32: esp32_bitstream.h on ESP-IDF ------------------------------------------------------------------------
//
// Eight channels, channel n's block of 64 words at RMTMEM + 64n (soc_caps.h SOC_RMT_MEM_WORDS_PER_CHANNEL 64), and a
// channel takes every block from its own to the last while it writes (CONF0's MEM_SIZE 8 - n); APB_CONF's FIFO_MASK (the
// RAM the CPU's) and MEM_TX_WRAP_EN (all channels at once); INT_RAW's TX_END 3n and TX_THR_EVENT 24 + n (rmt_ll.h's
// RMT_LL_EVENT_TX_DONE and RMT_LL_EVENT_TX_THRES); the outputs RMT_SIG_OUT0_IDX-RMT_SIG_OUT7_IDX, 87-94.

#define STREAM_CHANNELS 8
#define STREAM_BLOCK_WORDS 64u          // SOC_RMT_MEM_WORDS_PER_CHANNEL
// the freestanding build's tick, 25 ns: the APB over STREAM_APB_DIVIDER (2 at ESP-IDF's 80 MHz) times its divider
#define STREAM_TICK_MHZ 40u
#define STREAM_APB_DIVIDER (ESPIDF_APB_HZ / (STREAM_TICK_MHZ * 1000000u))
#define STREAM_DIVIDER_MAX (255u / STREAM_APB_DIVIDER)

// Channel n's registers: CONF0 and CONF1 8 apart, TX_LIM 4 apart (rmt_reg.h)
#define STREAM_CONF0(ch) (*(volatile uint32_t *)(RMT_CH0CONF0_REG + 8u * (unsigned int)(ch)))
#define STREAM_CONF1(ch) (*(volatile uint32_t *)(RMT_CH0CONF1_REG + 8u * (unsigned int)(ch)))
#define STREAM_LIMIT(ch) (*(volatile uint32_t *)(RMT_CH0_TX_LIM_REG + 4u * (unsigned int)(ch)))
#define STREAM_DIV_CNT(divider) (((uint32_t)(divider) & RMT_DIV_CNT_CH0) << RMT_DIV_CNT_CH0_S)
#define STREAM_MEM_SIZE(blocks) ((uint32_t)(blocks) << RMT_MEM_SIZE_CH0_S)
#define STREAM_WORD(index) (RMTMEM[(index)])

// INT_RAW's (and INT_CLR's) bits of channel n
#define STREAM_END(ch) (1u << (3u * (unsigned int)(ch)))
#define STREAM_THRESHOLD(ch) (1u << (24u + (unsigned int)(ch)))

// CONF1 as a transmitter keeps it: the APB, the line low while idle, MEM_OWNER 0 (the transmitter's), no continuous mode
#define STREAM_CONF1_IDLE (RMT_REF_ALWAYS_ON_CH0 | RMT_IDLE_OUT_EN_CH0)

// An entry's level (bit 15) and the word of a bit: high for `high` ticks, then low for `low`
#define STREAM_BIT_WORD(high, low) (0x8000u | (uint32_t)(high) | ((uint32_t)(low) << 16))

struct esp32_stream
{
    unsigned int pin;               // the GPIO + 1; 0 while the channel is free
    int zero_high, one_high, period; // the times Open was given
    uint32_t zero, one;             // the words of a 0 and a 1
    unsigned int reset;             // microseconds the line stays low after a write, rounded up
};

static struct esp32_stream stream_channels[STREAM_CHANNELS];
static unsigned int stream_started; // the RMT's clock is on and it is set up

struct esp32_stream_fill
{
    const unsigned char *data, *end; // the next byte, and the end of the bytes
    uint32_t zero, one;
    int ended;                       // the end word is in the RAM
};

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

// A time in ticks of 25 ns times divider, the nearest.
static unsigned int stream_ticks(int nanoseconds, unsigned int divider)
{
    return ((unsigned int)nanoseconds * STREAM_TICK_MHZ + 500u * divider) / (1000u * divider);
}

// The pin given to the channel's output signal through the GPIO matrix (the pad the matrix's, push-pull, its
// GPIO_ENABLE bit set as esp32_bus.h's esp32_connect_output leaves it), with interrupts off: GPIO_PINn has the pin event's
// interrupt type too.
static void stream_connect(chipsharp_i32 pin, unsigned int channel)
{
    unsigned int ps = espidf_interrupts_off();
    espidf_pad(pin, 0);
    espidf_open_drain(pin, 0);
    espidf_connect_output(pin, RMT_SIG_OUT0_IDX + channel);
    gpio_ll_output_enable(&GPIO, (uint32_t)pin);
    espidf_interrupts_back(ps);
}

void ChipSharp_Runtime_BitstreamOpen(chipsharp_i32 pin, chipsharp_i32 zero_high, chipsharp_i32 one_high, chipsharp_i32 period,
    chipsharp_i32 reset)
{
    if (!espidf_is_output_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be a bit stream: the ESP32's outputs are "
            ESPIDF_OUTPUTS_TEXT " (34-39 are inputs only). (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (zero_high <= 0 || one_high <= zero_high || period <= one_high || period > BITSTREAM_PERIOD_MAX || reset < 0)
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
        if (bit - high0 <= BITSTREAM_DURATION_MAX && high1 <= BITSTREAM_DURATION_MAX)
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

    if (!stream_started)
    {
        // the RMT's clock on and the RMT reset, under ESP-IDF's lock; its RAM the CPU's to write, the transmitters wrapping
        PERIPH_RCC_ATOMIC()
        {
            rmt_ll_enable_bus_clock(0, true);
            rmt_ll_reset_register(0);
        }
    }

    unsigned int ps = espidf_interrupts_off();
    if (!stream_started)
    {
        REG_WRITE(RMT_APB_CONF_REG, RMT_APB_FIFO_MASK | RMT_MEM_TX_WRAP_EN);
        stream_started = 1;
    }

    // the line low while idle and the clock the APB first, then the divider (restarted), no carrier, the RAM powered
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    STREAM_CONF0(channel) = STREAM_DIV_CNT(divider * STREAM_APB_DIVIDER) | STREAM_MEM_SIZE(1);
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE | RMT_REF_CNT_RST_CH0;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    REG_WRITE(RMT_INT_CLR_REG, STREAM_END(channel) | STREAM_THRESHOLD(channel));
    stream->zero = STREAM_BIT_WORD(high0, bit - high0);
    stream->one = STREAM_BIT_WORD(high1, bit - high1);
    stream->zero_high = zero_high;
    stream->one_high = one_high;
    stream->period = period;
    stream->pin = (unsigned int)pin + 1u;
    espidf_interrupts_back(ps);
    stream_connect(pin, channel);
}

// Writes the next bytes into the RAM from word `at`, a word a bit, as many as `words` hold, and the end word after the
// last byte when there is room for it (esp32_bitstream.h's stream_fill: a plain pointer, one MEMW after them all).
static IRAM_ATTR void stream_fill(struct esp32_stream_fill *fill, unsigned int at, unsigned int words)
{
    uint32_t *word = (uint32_t *)&RMTMEM[at];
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

// The channel's memory all end words: a transmitter that runs stops at its next word (rmt_tx.c's rmt_tx_disable for a chip
// without RMT_LL_SUPPORT(ASYNC_STOP)).
static IRAM_ATTR void stream_stop(unsigned int first, unsigned int words)
{
    for (unsigned int i = 0; i < words; i++)
    {
        STREAM_WORD(first + i) = 0;
    }
}

// The frame: 1 sent; 0 given up at its deadline; -1 a refill came late (the RMT stopped). Interrupts are off from the
// start while halves are still to be refilled.
static IRAM_ATTR int stream_send(unsigned int channel, struct esp32_stream_fill *fill, unsigned int first,
    unsigned int words, unsigned long long deadline)
{
    unsigned int half = words / 2u;
    unsigned int next = first;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE | RMT_TX_START_CH0;
    while (!fill->ended)
    {
        if (bitstream_wait(STREAM_THRESHOLD(channel), deadline) == 0)
        {
            stream_stop(first, words);
            return 0;
        }

        REG_WRITE(RMT_INT_CLR_REG, STREAM_THRESHOLD(channel));
        stream_fill(fill, next, half);
        next = next == first ? first + half : first;
        if ((REG_READ(RMT_INT_RAW_REG) & STREAM_THRESHOLD(channel)) != 0)
        {
            // the other half was sent before this one was written: the RMT stopped at its next word
            stream_stop(first, words);
            (void)bitstream_wait(STREAM_END(channel), deadline);
            return -1;
        }
    }

    return 1;
}

void ChipSharp_Runtime_BitstreamWrite(chipsharp_i32 pin, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct esp32_stream *stream = pin >= 0 && pin < SOC_GPIO_PIN_COUNT ? stream_find(pin) : 0;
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
    unsigned int first = STREAM_BLOCK_WORDS * channel;
    struct esp32_stream_fill fill = { data, data + count, stream->zero, stream->one, 0 };
    unsigned long long deadline = bitstream_deadline(count, stream->period);

    // the memory and the threshold, the read address back to the first word (rmt_ll_tx_reset_pointer), the RAM filled,
    // the events of before cleared (rmt_tx.c: "Threshold interrupt may be generated by accident")
    STREAM_CONF0(channel) = (STREAM_CONF0(channel) & (RMT_DIV_CNT_CH0 << RMT_DIV_CNT_CH0_S))
        | STREAM_MEM_SIZE(STREAM_CHANNELS - channel);
    STREAM_LIMIT(channel) = words / 2u;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE | RMT_MEM_RD_RST_CH0 | RMT_APB_MEM_RST_CH0;
    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    stream_fill(&fill, first, words);
    REG_WRITE(RMT_INT_CLR_REG, STREAM_END(channel) | STREAM_THRESHOLD(channel));

    // sent: with interrupts off while halves are still to be refilled (each the one just sent, the first first)
    int masked = !fill.ended;
    unsigned int ps = masked ? espidf_interrupts_off() : 0u;
    int sent = stream_send(channel, &fill, first, words, deadline);
    if (sent < 0)
    {
        STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
        REG_WRITE(RMT_INT_CLR_REG, STREAM_END(channel) | STREAM_THRESHOLD(channel));
        espidf_interrupts_back(ps);
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0}'s bits of {1} ns went out faster than "
            "the CPU could write the next ones into the RMT's memory: write {2} bytes at most at once with bits so "
            "short.", pin, stream->period, (chipsharp_i32)((words - 1u) / 8u), 0);
    }

    if (masked)
    {
        espidf_interrupts_back(ps);
    }

    // the end word reached: the last bit's low has gone out, the line idles low; TX_START cleared, the events cleared
    if (sent > 0 && bitstream_wait(STREAM_END(channel), deadline) == 0)
    {
        stream_stop(first, words);
        sent = 0;
    }

    STREAM_CONF1(channel) = STREAM_CONF1_IDLE;
    REG_WRITE(RMT_INT_CLR_REG, STREAM_END(channel) | STREAM_THRESHOLD(channel));
    if (sent > 0)
    {
        ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)stream->reset);
    }
}

#else

// ---- The ESP32-S3: espressif_bitstream.h on ESP-IDF -----------------------------------------------------------------
//
// Four TX channels, 0-3 (rmt_ll.h RMT_LL_TX_CANDIDATES_PER_INST), each its own block of 48 words (soc_caps.h
// SOC_RMT_MEM_WORDS_PER_CHANNEL 48) at RMTMEM + 48n, refilled half a block at a time at each TX_THR_EVENT; CHn_TX_CONF0
// 4 apart from RMT_CH0CONF0_REG, CHn_TX_LIM 4 apart from RMT_CH0_TX_LIM_REG; INT_RAW's TX_END n, TX_ERR 4 + n,
// TX_THR_EVENT 8 + n, TX_LOOP 12 + n (rmt_ll.h RMT_LL_EVENT_TX_*); the outputs RMT_SIG_OUT0_IDX + n, 81-84; the channels'
// clock the crystal (RMT_SYS_CONF: SCLK_SEL 3, SCLK_DIV_NUM 0, DIV_A 0, DIV_B 1, SCLK_ACTIVE; then APB_FIFO_MASK,
// MEM_CLK_FORCE_ON and CLK_EN, as the freestanding build sets them).

#if CONFIG_IDF_TARGET_ARCH_RISCV
// The RISC-V chips (Wi-Fi wave 2's D2: the runtime "espidf-riscv"): the S3's lines with their data, the freestanding
// espressif_bitstream.h with esp32c3_chip.h's, esp32c6_chip.h's and esp32c5_chip.h's. Two TX channels, 0 and 1 (rmt_ll.h
// RMT_LL_TX_CANDIDATES_PER_INST 2; 2 and 3 receive), each its block of 48 words at RMTMEM + 48n, the same registers and
// INT_RAW bits as the S3's (rmt_reg.h); the outputs RMT_SIG_OUT0_IDX + n (the C3's 51 and 52, the C6's 71 and 72, the C5's
// 64 and 65); the crystal undivided, 40 MHz (the C5's 48: 20.8 ns a tick, and an entry longer than 12 of its cycles, 250
// ns, as its APB may be 40 MHz: esp32c5_chip.h). The C3's clock is RMT_SYS_CONF's, as the S3's; the C6's and the C5's
// PCR's (rmt_ll_set_group_clock_src, rmt_ll_enable_group_clock) with the RAM's power the PMU's (rmt_ll_mem_power_by_pmu:
// PCR_RMT_PD_CTRL on the C5, RMT_SYS_CONF's MEM_FORCE_PD and _PU on the C6, both cleared), as their freestanding
// esp_rmt_start writes them.
#define BITSTREAM_TX_CHANNELS 2
#define BITSTREAM_TX_CHANNELS_TEXT "2"
#define BITSTREAM_BLOCK_WORDS 48u               // SOC_RMT_MEM_WORDS_PER_CHANNEL
#define BITSTREAM_HALF_WORDS 24u                // TX_LIM: half a block, refilled at each TX_THR_EVENT
#define BITSTREAM_DIVIDER_MAX 256u              // DIV_CNT: 1 to 255, and 0 for 256
#if CONFIG_IDF_TARGET_ESP32C5
#define BITSTREAM_SHORTEST_CYCLES 12u           // an entry must be longer: 5 APB (40 MHz) and 6 RMT clock cycles
#define BITSTREAM_SOURCE_MHZ 48u                // the C5's crystal
#define BITSTREAM_CLOCK_TEXT "48 MHz (20.8 ns a tick)"
#define BITSTREAM_SHORTEST_TEXT "12 cycles of the crystal, 250 ns"
#else
#define BITSTREAM_SHORTEST_CYCLES 11u           // an entry must be longer: 5 APB and 6 RMT clock cycles (above)
#define BITSTREAM_SOURCE_MHZ 40u                // the crystal
#define BITSTREAM_CLOCK_TEXT "40 MHz (25 ns a tick)"
#define BITSTREAM_SHORTEST_TEXT "11 cycles of the crystal, 275 ns"
#endif
#else
#define BITSTREAM_TX_CHANNELS 4
#define BITSTREAM_TX_CHANNELS_TEXT "4"
#define BITSTREAM_BLOCK_WORDS 48u               // SOC_RMT_MEM_WORDS_PER_CHANNEL
#define BITSTREAM_HALF_WORDS 24u                // TX_LIM: half a block, refilled at each TX_THR_EVENT
#define BITSTREAM_DIVIDER_MAX 256u              // DIV_CNT: 1 to 255, and 0 for 256
#define BITSTREAM_SHORTEST_CYCLES 11u           // an entry must be longer: 5 APB and 6 RMT clock cycles (above)
#define BITSTREAM_SOURCE_MHZ 40u                // the crystal
#define BITSTREAM_CLOCK_TEXT "40 MHz (25 ns a tick)"
#define BITSTREAM_SHORTEST_TEXT "11 cycles of the crystal, 275 ns"
#endif

// CHn_TX_CONF0's fields (rmt_reg.h, channel 0's names: every TX channel's are at the same bits)
#define BITSTREAM_DIV_CNT(divider) (((unsigned int)(divider) & 0xffu) << RMT_DIV_CNT_CH0_S)
#define BITSTREAM_MEM_SIZE(blocks) ((unsigned int)(blocks) << RMT_MEM_SIZE_CH0_S)

// INT_RAW's and INT_CLR's bits of TX channel n
#define BITSTREAM_TX_END(channel) (1u << (unsigned int)(channel))
#define BITSTREAM_TX_ERR(channel) (1u << (4u + (unsigned int)(channel)))
#define BITSTREAM_TX_THR(channel) (1u << (8u + (unsigned int)(channel)))
#define BITSTREAM_TX_ALL(channel) (0x1111u << (unsigned int)(channel))

// Channel n's registers (4 bytes apart) and block
#define BITSTREAM_CONF0(channel) (*(volatile uint32_t *)(RMT_CH0CONF0_REG + 4u * (unsigned int)(channel)))
#define BITSTREAM_LIM(channel) (*(volatile uint32_t *)(RMT_CH0_TX_LIM_REG + 4u * (unsigned int)(channel)))
#define BITSTREAM_RAM(channel) (&RMTMEM[BITSTREAM_BLOCK_WORDS * (unsigned int)(channel)])

// An entry: its level in bit 15, its duration below; a word the high entry first, then the low one
#define BITSTREAM_WORD(high, low) ((uint32_t)(high) | 0x8000u | ((uint32_t)(low) << 16))

struct bitstream_channel
{
    unsigned int pin;              // the GPIO + 1; 0 while the channel is free
    int zero_high, one_high, period;
    uint32_t conf0;                // CHn_TX_CONF0 without its one-shot bits
    uint32_t zero, one;            // the words of a 0 and a 1
    unsigned int reset;            // microseconds the line stays low after a write, rounded up
};

static struct
{
    unsigned int started;
    struct bitstream_channel channels[BITSTREAM_TX_CHANNELS];
} bitstream_state;

// Where a write is: the next byte, the mask of its next bit, the end; ended once the end-marker is in the RAM.
struct bitstream_cursor
{
    const unsigned char *data;
    const unsigned char *end;
    unsigned int mask;
    int ended;
};

// The time in ticks of the crystal over divider: ns * MHz / (1000 * divider), rounded.
static unsigned int bitstream_ticks(int ns, unsigned int divider)
{
    return ((unsigned int)ns * BITSTREAM_SOURCE_MHZ + 500u * divider) / (1000u * divider);
}

static struct bitstream_channel *bitstream_find(int pin)
{
    for (unsigned int i = 0; i < BITSTREAM_TX_CHANNELS; i++)
    {
        if (bitstream_state.channels[i].pin == (unsigned int)pin + 1u)
        {
            return &bitstream_state.channels[i];
        }
    }

    return 0;
}

// Up to count words of the RAM from words on: a word for each bit, then the end-marker (a word of 0); nothing after it.
static IRAM_ATTR void bitstream_fill(volatile uint32_t *words, unsigned int count, struct bitstream_cursor *cursor,
    uint32_t zero, uint32_t one)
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
    if (!espidf_is_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} does not exist: a bit stream's pin on the "
            ESPIDF_CHIP_NAME " is " ESPIDF_PINS_TEXT ". (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (zero_high <= 0 || one_high <= zero_high || period <= one_high || period > BITSTREAM_PERIOD_MAX || reset < 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period "
            "<= 1000000 ns and a reset of 0 ns or more: not {0}, {1}, {2} and {3}. (Parameter 'period')",
            zero_high, one_high, period, reset);
    }

    struct bitstream_channel *channel = bitstream_state.started ? bitstream_find(pin) : 0;
    for (unsigned int i = 0; channel == 0 && i < BITSTREAM_TX_CHANNELS; i++)
    {
        channel = bitstream_state.channels[i].pin == 0 ? &bitstream_state.channels[i] : 0;
    }

    if (channel == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot be a bit stream: the " ESPIDF_CHIP_NAME
            "'s RMT has " BITSTREAM_TX_CHANNELS_TEXT " TX channels, and they drive " BITSTREAM_TX_CHANNELS_TEXT " other "
            "pins already.", pin, 0, 0, 0);
    }

    unsigned int index = (unsigned int)(channel - bitstream_state.channels);
    channel->reset = ((unsigned int)reset + 999u) / 1000u;
    if (channel->pin != 0 && channel->zero_high == zero_high && channel->one_high == one_high
        && channel->period == period)
    {
        // the same pin at the same times: as it is, the pin given back to the RMT should Pin have taken it meanwhile
        espidf_connect_output(pin, RMT_SIG_OUT0_IDX + index);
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
        chipsharp_hardware_failure("System.ArgumentException: The " ESPIDF_CHIP_NAME "'s RMT cannot make bits of {2} ns "
            "high for {0} or {1} ns: at " BITSTREAM_CLOCK_TEXT " each part (a 0's and a 1's high and low) must be longer "
            "than " BITSTREAM_SHORTEST_TEXT ", and a 0's high a tick shorter than a 1's. (Parameter 'period')", zero_high,
            one_high, period, 0);
    }

    if (!bitstream_state.started)
    {
        // the RMT's clocks on, through a reset (every channel idle, no interrupt enabled: their reset values), under
        // ESP-IDF's lock
        PERIPH_RCC_ATOMIC()
        {
            rmt_ll_enable_bus_clock(0, true);
            rmt_ll_reset_register(0);
#if CONFIG_IDF_TARGET_ESP32C6 || CONFIG_IDF_TARGET_ESP32C5
            // the C6's and the C5's channels' clock: PCR's, the crystal, undivided (D2)
            rmt_ll_set_group_clock_src(&RMT, 0, RMT_CLK_SRC_XTAL, 1, 1, 0);
            rmt_ll_enable_group_clock(&RMT, true);
#endif
        }
    }

    unsigned int ps = espidf_interrupts_off();
    if (!bitstream_state.started)
    {
#if CONFIG_IDF_TARGET_ESP32C6 || CONFIG_IDF_TARGET_ESP32C5
        // the RAM powered by the PMU, the CPU's to write, the register and memory clocks kept on (D2)
        rmt_ll_mem_power_by_pmu(&RMT);
#else
        // the channels' clock the crystal, undivided; the RAM the CPU's to write, the register and memory clocks kept on
        REG_WRITE(RMT_SYS_CONF_REG, (3u << RMT_SCLK_SEL_S) | (1u << RMT_SCLK_DIV_B_S) | RMT_SCLK_ACTIVE);
#endif
        REG_WRITE(RMT_SYS_CONF_REG, REG_READ(RMT_SYS_CONF_REG) | RMT_APB_FIFO_MASK | RMT_MEM_CLK_FORCE_ON | RMT_CLK_EN);
        bitstream_state.started = 1;
    }

    // the channel: its divider, its own block wrapping, idle low, no carrier; TX_LIM half the block; taken at CONF_UPDATE
    channel->conf0 = BITSTREAM_DIV_CNT(divider) | BITSTREAM_MEM_SIZE(1) | RMT_MEM_TX_WRAP_EN_CH0 | RMT_IDLE_OUT_EN_CH0;
    channel->zero = BITSTREAM_WORD(high0, bit - high0);
    channel->one = BITSTREAM_WORD(high1, bit - high1);
    BITSTREAM_LIM(index) = BITSTREAM_HALF_WORDS;
    BITSTREAM_CONF0(index) = channel->conf0;
    BITSTREAM_CONF0(index) = channel->conf0 | RMT_CONF_UPDATE_CH0;
    REG_WRITE(RMT_REF_CNT_RST_REG, 1u << index);
    REG_WRITE(RMT_INT_CLR_REG, BITSTREAM_TX_ALL(index));
    espidf_interrupts_back(ps);

    // the pin the channel's output, low (the channel idles low), push-pull
    espidf_pad(pin, 0);
    espidf_open_drain(pin, 0);
    espidf_connect_output(pin, RMT_SIG_OUT0_IDX + index);

    channel->zero_high = zero_high;
    channel->one_high = one_high;
    channel->period = period;
    channel->pin = (unsigned int)pin + 1u;
}

// The frame from its first fill on: 1 sent, 0 given up at its deadline. Interrupts are off.
static IRAM_ATTR int bitstream_send(unsigned int index, struct bitstream_channel *channel, struct bitstream_cursor *cursor,
    unsigned long long deadline)
{
    volatile uint32_t *ram = BITSTREAM_RAM(index);
    uint32_t done = BITSTREAM_TX_END(index) | BITSTREAM_TX_ERR(index);
    BITSTREAM_CONF0(index) = channel->conf0 | RMT_MEM_RD_RST_CH0 | RMT_APB_MEM_RST_CH0;
    BITSTREAM_CONF0(index) = channel->conf0;
    REG_WRITE(RMT_INT_CLR_REG, BITSTREAM_TX_ALL(index));
    bitstream_fill(ram, BITSTREAM_BLOCK_WORDS, cursor, channel->zero, channel->one);
    BITSTREAM_CONF0(index) = channel->conf0 | RMT_CONF_UPDATE_CH0;
    BITSTREAM_CONF0(index) = channel->conf0 | RMT_TX_START_CH0;

    // each time the transmitter has sent half the block, that half refilled, until the end-marker is in
    unsigned int half = 0;
    while (!cursor->ended)
    {
        uint32_t raw = bitstream_wait(BITSTREAM_TX_THR(index) | done, deadline);
        if (raw == 0)
        {
            return 0;
        }

        if ((raw & done) != 0)
        {
            break;
        }

        REG_WRITE(RMT_INT_CLR_REG, BITSTREAM_TX_THR(index));
        bitstream_fill(ram + half * BITSTREAM_HALF_WORDS, BITSTREAM_HALF_WORDS, cursor, channel->zero, channel->one);
        half ^= 1u;
    }

    return bitstream_wait(done, deadline) != 0;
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
    struct bitstream_cursor cursor = { data, data + count, 0x80u, 0 };
    unsigned long long deadline = bitstream_deadline(count, channel->period);

    // the whole frame with interrupts off, so that each refill comes in time (above)
    unsigned int ps = espidf_interrupts_off();
    int sent = bitstream_send(index, channel, &cursor, deadline);
    if (!sent)
    {
        // given up (no RMT answered: QEMU): end markers in the block, so that a transmitter that runs stops
        volatile uint32_t *ram = BITSTREAM_RAM(index);
        for (unsigned int i = 0; i < BITSTREAM_BLOCK_WORDS; i++)
        {
            ram[i] = 0;
        }

        BITSTREAM_CONF0(index) = channel->conf0;
    }

    REG_WRITE(RMT_INT_CLR_REG, BITSTREAM_TX_ALL(index));
    espidf_interrupts_back(ps);

    // the line low from the end of the last bit on: the reset
    if (sent)
    {
        ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)channel->reset);
    }
}

#endif
