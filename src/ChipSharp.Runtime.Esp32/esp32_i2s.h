// ChipSharp runtime for the Espressif ESP32: I2S audio (ChipSharp.Hardware.I2s), on I2S0 and I2S1 with their own DMA.
//
// Freestanding, like esp32_runtime.c; the registers are the SVD's (esp32_registers.h). The way they are set is ESP-IDF
// v6.1.1's for the standard (Philips) mode on this chip's I2S (SOC_I2S_HW_VERSION_1): its HAL
// (esp_hal_i2s/esp32/include/hal/i2s_ll.h; esp_hal_i2s/i2s_hal.c, i2s_hal_std_set_tx_slot and _rx_slot; its driver's
// esp_driver_i2s/i2s_common.c, i2s_std.c and include/driver/i2s_std.h's I2S_STD_PHILIPS_SLOT_DEFAULT_CONFIG for the
// ESP32), with the TRM's chapter 12 (ESP32 TRM v5, I2S).
//
// The format (I2S_CONF): data one SCK after WS changes (TX_MSB_SHIFT, RX_MSB_SHIFT: Philips), WS as wide as a slot
// (SHORT_SYNC 0), the left slot first with WS low (RIGHT_FIRST 0), and MSB_RIGHT set for 16-bit slots only, as ESP-IDF
// sets it for this chip ("msb_right = bits <= 16", whose comment says the TRM has TX's the other way round): so the
// memory holds left, right, left, ..., each slot 2 bytes (16-bit) or 4 (32-bit), a short or an int, the program's
// own samples. FIFO_CONF: the DMA's (DSCR_EN), 16-bit stereo (FIFO_MOD 0) or 32-bit stereo (2), the modes forced
// (FIFO_MOD_FORCE_EN); SAMPLE_RATE_CONF's BITS_MOD the slot's bits; CONF_CHAN both channels (CHAN_MOD 0); CONF2 and
// PDM_CONF 0, the plain I2S mode (i2s_ll_tx_enable_std).
//
// The clock (TRM 12.3): PLL_D2_CLK, 160 MHz (CLKM_CONF's CLKA_ENA 0: not the APLL), divided by N + b/a (CLKM_DIV_NUM,
// DIV_B, DIV_A: one divider for TX and RX on this chip) to MCLK, 256 times the sample rate (ESP-IDF's default
// I2S_MCLK_MULTIPLE_256), then by 256 / (2 * bits) to SCK (TX_BCK_DIV_NUM, RX_BCK_DIV_NUM). PLL_D2_CLK needs the BBPLL
// at 320 MHz, which ESP-IDF's bootloader starts but the ROM, which starts a program flashed at 0x1000 (this runtime's
// usual image), may not: the first Open brings it up as ESP-IDF's rtc_clk_bbpll_enable and rtc_clk_bbpll_configure(40,
// 320) do (esp_hw_support/port/esp32/rtc_clk.c; esp_hal_clock/esp32/include/hal/clk_tree_ll.h, clk_ll_i2c_pu,
// clk_ll_bbpll_enable and clk_ll_bbpll_set_config for a 40 MHz crystal): the analog I2C bus and the BBPLL powered
// (RTC_CNTL_OPTIONS0's BIAS_I2C_FORCE_PD, BB_I2C_FORCE_PD, BBPLL_FORCE_PD and BBPLL_I2C_FORCE_PD cleared), the bus's
// access to the BBPLL on (ANA_CONFIG_REG 0x6000e044's bit 17 cleared: regi2c_ctrl_ll_i2c_bbpll_enable, soc/esp32
// regi2c_defs.h), then its registers through the ROM's regi2c write (_regi2c_impl_write at 0x400041a4:
// esp_hal_regi2c/esp32/rom.regi2c.ld; block I2C_BBPLL 0x66, host 4: soc/esp32 regi2c_bbpll.h): the calibration's reset
// values (IR_CAL_DELAY 0x18, IR_CAL_EXT_CAP 0x20, OC_ENB_FCAL 0x9a, OC_ENB_VCON 0, BBADC_CAL_7_0 0), then 320 MHz
// (ENDIV5 0x43, BBADC_DSMP 0x84, OC_LREF 0, OC_DIV_7_0 32, OC_DCUR 0xc6), then 160 us for it to lock
// (SOC_DELAY_PLL_ENABLE_WITH_32K, the longer of the two). The core's voltage needs no change: 320 MHz takes
// DIG_DBIAS_80M_160M, which is RTC_CNTL_DBIAS_1V10, the crystal's (esp32_runtime.c). The CPU stays on the crystal.
//
// Both ways on one bus: TX the controller, RX its slave on TX's SCK and WS inside the chip (SIG_LOOPBACK, RX_SLAVE_MOD:
// ESP-IDF's full duplex, i2s_ll_share_bck_ws, its later channel the slave); one way, that side the controller. The
// GPIO matrix's signals (soc/esp32 gpio_sig_map.h, esp_hal_i2s/esp32/i2s_periph.c): I2S0O_BCK_OUT 23, I2S0O_WS_OUT 25,
// I2S0I_BCK_OUT 27, I2S0I_WS_OUT 28, I2S0O_DATA_OUT23 163, I2S0I_DATA_IN15 155; I2S1's 24, 26, 164, 165, 189 and 181.
//
// The rings: the I2S's own DMA (TRM 12.4.3) through circles of descriptors (lldesc_t: dw0's SIZE 11-0, LENGTH 23-12,
// EOF 30, OWNER 31; the buffer; the next), as ESP-IDF's i2s_alloc_dma_desc makes them (OWNER and EOF set, no owner
// check, LC_CONF's CHECK_OWNER 0). RX: 12 blocks of 512 bytes, its EOF each block (RXEOF_NUM the block in words, as
// i2s_ll_rx_set_eof_num counts on this chip), so IN_EOF_DES_ADDR says the last block filled; TX: 8 blocks, an EOF
// each, so OUT_EOF_DES_ADDR says the last block sent. No interrupt: the calls read those registers. What a block holds,
// and what a program that stops sending without calling I2s hears, are as on the ESP32-S3 (esp32s3_i2s.h): written
// blocks sent once, then silence while the program keeps calling I2s; Close stops the rest.
//
//   ChipSharp_Runtime_I2sOpen       the checks, the BBPLL once, the bus's clock, format and pins, the rings, both started
//   ChipSharp_Runtime_I2sRead       slots from the blocks the DMA has filled
//   ChipSharp_Runtime_I2sWrite      slots into the blocks ahead of the DMA, waiting while none is free
//   ChipSharp_Runtime_I2sAvailable  the samples of the blocks filled that Read has not taken
//   ChipSharp_Runtime_I2sClose      both stopped, the DMA's links stopped, the pins plain inputs
//
// A bus, pin, rate, width or channels the chip cannot take, a bus not open, and a read or write of a direction it does
// not have stop the program with a message (chipsharp_hardware_failure, esp32_failures.c).

//
// Compiled in esp32_pwm.c's object, not one of its own, as esp32_pulse_counter.h and esp32_bitstream.h are: the ESP image
// carries the SHA-256 of the whole ELF file (esp_app_desc_t's app_elf_sha256), and an object more puts its file's name in
// the ELF file's symbol table even when the linker keeps none of its code. So a program that never uses I2s has the
// image it had before. Its names start with i2s_ and I2S_, away from the other files' in that object.
#ifndef ESP32_I2S_H
#define ESP32_I2S_H

#include "esp32_bus.h"

#define I2S_BUSES 2
#define I2S_BLOCK_BYTES 512u
#define I2S_RX_BLOCKS 12u
#define I2S_TX_BLOCKS 8u
#define I2S_SAMPLE_RATE_MIN 8000
#define I2S_SAMPLE_RATE_MAX 96000
#define I2S_SOURCE_HZ 160000000u   // PLL_D2_CLK
#define I2S_MCLK_MULTIPLE 256u

// A register of bus's I2S: I2S0's, or I2S1's at its own base (the same layout)
#define I2S_BUS_REG(i2s_bus, i2s0_address) (*(volatile uint32_t *)((i2s0_address) + ((i2s_bus) == 0 ? 0u : (I2S1_CONF_ADDRESS - I2S0_CONF_ADDRESS))))

// The GPIO matrix's signals (gpio_sig_map.h; i2s_periph.c's choices for the data lines)
#define I2S_SIGNAL_TX_BCK(i2s_bus) ((i2s_bus) == 0 ? 23u : 24u)
#define I2S_SIGNAL_TX_WS(i2s_bus) ((i2s_bus) == 0 ? 25u : 26u)
#define I2S_SIGNAL_RX_BCK(i2s_bus) ((i2s_bus) == 0 ? 27u : 164u)
#define I2S_SIGNAL_RX_WS(i2s_bus) ((i2s_bus) == 0 ? 28u : 165u)
#define I2S_SIGNAL_DATA_OUT(i2s_bus) ((i2s_bus) == 0 ? 163u : 189u)
#define I2S_SIGNAL_DATA_IN(i2s_bus) ((i2s_bus) == 0 ? 155u : 181u)

// The BBPLL through the analog I2C bus (above)
#define I2S_ANA_CONFIG_REG (*(volatile uint32_t *)0x6000e044u)
#define I2S_ANA_CONFIG_I2C_BBPLL (1u << 17)
typedef void (*i2s_rom_regi2c_write)(unsigned char block, unsigned char host, unsigned char reg, unsigned char data);
#define I2S_ROM_REGI2C_WRITE ((i2s_rom_regi2c_write)0x400041a4u)
#define I2S_I2C_BBPLL 0x66u
#define I2S_I2C_BBPLL_HOST 4u

// A descriptor (lldesc_t): dw0 SIZE 11-0, LENGTH 23-12, EOF 30, OWNER 31 (1: the DMA's)
struct i2s_descriptor
{
    volatile uint32_t dw0;
    void *volatile buffer;
    struct i2s_descriptor *volatile next;
};
#define I2S_DW0(bytes) ((uint32_t)(bytes) | ((uint32_t)(bytes) << 12) | (1u << 30) | (1u << 31))

// The program's memory accesses done before what comes after (the DMA reads and writes the rings behind the compiler's
// back; DRAM has no cache in the way)
#define I2S_BARRIER() __asm volatile("memw" ::: "memory")

static struct i2s_descriptor i2s_rx_descriptors[I2S_BUSES][I2S_RX_BLOCKS];
static struct i2s_descriptor i2s_tx_descriptors[I2S_BUSES][I2S_TX_BLOCKS];
static uint32_t i2s_rx_ring[I2S_BUSES][I2S_RX_BLOCKS * I2S_BLOCK_BYTES / 4u];
static uint32_t i2s_tx_ring[I2S_BUSES][I2S_TX_BLOCKS * I2S_BLOCK_BYTES / 4u];
static unsigned char i2s_pll_started;

// I2sChannels
#define I2S_CHANNELS_STEREO 0u
#define I2S_CHANNELS_LEFT 1u
#define I2S_CHANNELS_RIGHT 2u

static struct i2s_bus
{
    unsigned char open, receive, transmit, channels, bits;
    signed char pins[4];             // SCK, WS, data in, data out (-1 for none)
    unsigned int rx_block, rx_at;    // the block Read takes from, and the byte in it
    uint32_t rx_eof_at_open;         // IN_EOF_DES_ADDR when the bus opened (a block of an earlier opening's)
    unsigned char rx_started;        // an EOF of this opening seen
    unsigned int tx_block, tx_at;    // the block Write fills, and the byte in it
    unsigned int tx_done;            // the last block the DMA has sent, as the last call saw it
    uint32_t tx_eof_at_open;
    unsigned char tx_started;
    unsigned char filled[I2S_TX_BLOCKS]; // a block written and not yet sent
} i2s_buses[I2S_BUSES];

// The BBPLL powered and at 320 MHz, so that PLL_D2_CLK is 160 MHz (above)
static void i2s_start_pll(void)
{
    unsigned int ps = esp32_interrupts_off();
    RTC_CNTL_OPTIONS0 &= ~(RTC_CNTL_OPTIONS0_BIAS_I2C_FORCE_PD_MASK | RTC_CNTL_OPTIONS0_BB_I2C_FORCE_PD_MASK
        | RTC_CNTL_OPTIONS0_BBPLL_FORCE_PD_MASK | RTC_CNTL_OPTIONS0_BBPLL_I2C_FORCE_PD_MASK);
    I2S_ANA_CONFIG_REG &= ~I2S_ANA_CONFIG_I2C_BBPLL;
    static const unsigned char writes[][2] =
    {
        { 0, 0x18 },   // I2C_BBPLL_IR_CAL_DELAY
        { 1, 0x20 },   // I2C_BBPLL_IR_CAL_EXT_CAP
        { 4, 0x9a },   // I2C_BBPLL_OC_ENB_FCAL
        { 10, 0x00 },  // I2C_BBPLL_OC_ENB_VCON
        { 12, 0x00 },  // I2C_BBPLL_BBADC_CAL_7_0
        { 11, 0x43 },  // I2C_BBPLL_ENDIV5: 320 MHz
        { 9, 0x84 },   // I2C_BBPLL_BBADC_DSMP: 320 MHz
        { 2, 0x00 },   // I2C_BBPLL_OC_LREF: lref 0, div10_8 0, div_ref 0 (40 MHz crystal)
        { 3, 32 },     // I2C_BBPLL_OC_DIV_7_0
        { 5, 0xc6 },   // I2C_BBPLL_OC_DCUR: bw 3, dcur 6
    };
    for (unsigned int i = 0; i < sizeof writes / sizeof writes[0]; i++)
    {
        I2S_ROM_REGI2C_WRITE(I2S_I2C_BBPLL, I2S_I2C_BBPLL_HOST, writes[i][0], writes[i][1]);
    }

    esp32_interrupts_back(ps);
    esp32_spin_microseconds(160);
    i2s_pll_started = 1;
}

static void i2s_check_bus(int number)
{
    if (number < 0 || number >= I2S_BUSES)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: I2S bus {0} does not exist: the ESP32 has buses 0 "
            "(I2S0) and 1 (I2S1). (Parameter 'bus')", number, 0, 0, 0);
    }
}

// The divider of the 160 MHz source to MCLK, N + b/a, a up to 63 (CLKM_DIV_A's 6 bits)
static void i2s_divider(unsigned int mclk, unsigned int *n, unsigned int *a, unsigned int *b)
{
    *n = I2S_SOURCE_HZ / mclk;
    unsigned int rest = I2S_SOURCE_HZ % mclk;
    unsigned int best_a = 1, best_b = 0, best_error = rest;
    for (unsigned int k = 2; k <= 63u && best_error != 0; k++)
    {
        unsigned int m = (rest * k + mclk / 2u) / mclk;
        unsigned int product = m * mclk;
        unsigned int error = product > rest * k ? product - rest * k : rest * k - product;
        if (m < k && (unsigned long long)error * best_a < (unsigned long long)best_error * k)
        {
            best_a = k;
            best_b = m;
            best_error = error;
        }
    }

    *a = best_a;
    *b = best_b;
}

// The pin a plain input again: the simple GPIO output selected, not driven
static void i2s_release(int pin)
{
    ESP32_GPIO_ENABLE_CLEAR(ESP32_BANK(pin)) = ESP32_BIT(pin);
    ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
    chipsharp_esp32_pad_input(chipsharp_esp32_pad(pin));
}

void ChipSharp_Runtime_I2sClose(int number)
{
    if (number < 0 || number >= I2S_BUSES || !i2s_buses[number].open)
    {
        return;
    }

    struct i2s_bus *i2s_bus = &i2s_buses[number];
    I2S_BUS_REG(number, I2S0_CONF_ADDRESS) &= ~(I2S0_CONF_TX_START_MASK | I2S0_CONF_RX_START_MASK);
    I2S_BUS_REG(number, I2S0_OUT_LINK_ADDRESS) = I2S0_OUT_LINK_OUTLINK_STOP_MASK;
    I2S_BUS_REG(number, I2S0_IN_LINK_ADDRESS) = I2S0_IN_LINK_INLINK_STOP_MASK;
    for (unsigned int i = 0; i < 4u; i++)
    {
        if (i2s_bus->pins[i] >= 0)
        {
            i2s_release(i2s_bus->pins[i]);
        }
    }

    i2s_bus->open = 0;
}

void ChipSharp_Runtime_I2sOpen(int number, int sck, int ws, int data_in, int data_out, int sample_rate, int bits,
    int channels)
{
    i2s_check_bus(number);
    if (!esp32_output_pin(sck) || !esp32_output_pin(ws) || (data_out != -1 && !esp32_output_pin(data_out)))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0}, {1} or {2} cannot drive: SCK, WS and the data out "
            "are pins of GPIO 0-19, 21-23, 25-27 and 32-33 (GPIO 34-39 are inputs only). (Parameter 'sck')", sck, ws,
            data_out, 0);
    }

    if (data_in != -1 && chipsharp_esp32_pad(data_in) == 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} does not exist: the data in is a pin of GPIO 0-19, "
            "21-23, 25-27 and 32-39 (-1 for none). (Parameter 'dataIn')", data_in, 0, 0, 0);
    }

    if (data_in == -1 && data_out == -1)
    {
        chipsharp_hardware_failure("System.ArgumentException: An I2S bus needs a data pin: dataIn, dataOut or both (-1 "
            "is for the one it does not use). (Parameter 'dataIn')", 0, 0, 0, 0);
    }

    if (sck == ws || data_in == sck || data_in == ws || data_out == sck || data_out == ws
        || (data_in >= 0 && data_in == data_out))
    {
        chipsharp_hardware_failure("System.ArgumentException: SCK, WS and each data line need a pin of their own: GPIO "
            "{0}, {1}, {2} and {3}. (Parameter 'dataIn')", sck, ws, data_in, data_out);
    }

    if (sample_rate < I2S_SAMPLE_RATE_MIN || sample_rate > I2S_SAMPLE_RATE_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An I2S sample rate on the ESP32 is 8000 to 96000 "
            "Hz, not {0}. (Parameter 'sampleRate')", sample_rate, 0, 0, 0);
    }

    if (bits != 16 && bits != 32)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An I2S slot is 16 or 32 bits, not {0}: a 24-bit "
            "part (an INMP441) sends its samples in 32-bit slots. (Parameter 'bits')", bits, 0, 0, 0);
    }

    if (channels < 0 || channels > 3)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: I2S channels are an I2sChannels, 0 to 3 "
            "(Stereo, Left, Right, Mono), not {0}. (Parameter 'channels')", channels, 0, 0, 0);
    }

    ChipSharp_Runtime_I2sClose(number);
    if (!i2s_pll_started)
    {
        i2s_start_pll();
    }

    struct i2s_bus *i2s_bus = &i2s_buses[number];
    i2s_bus->receive = data_in >= 0;
    i2s_bus->transmit = data_out >= 0;
    i2s_bus->channels = (unsigned char)channels;
    i2s_bus->bits = (unsigned char)bits;
    i2s_bus->pins[0] = (signed char)sck;
    i2s_bus->pins[1] = (signed char)ws;
    i2s_bus->pins[2] = (signed char)data_in;
    i2s_bus->pins[3] = (signed char)data_out;
    int duplex = i2s_bus->receive && i2s_bus->transmit;

    // the I2S's clock on, through a reset; its interrupts off (none is used)
    esp32_peripheral_reset(number == 0 ? DPORT_PERIP_CLK_EN_I2S0_CLK_EN_MASK : DPORT_PERIP_CLK_EN_I2S1_CLK_EN_MASK);
    I2S_BUS_REG(number, I2S0_INT_ENA_ADDRESS) = 0;

    // MCLK and SCK (i2s_std_calculate_clock, i2s_hal_set_tx_clock): N + b/a, then 256 / (2 * bits); the module's clock on
    unsigned int n, a, b;
    i2s_divider(I2S_MCLK_MULTIPLE * (unsigned int)sample_rate, &n, &a, &b);
    unsigned int bck = I2S_MCLK_MULTIPLE / (2u * (unsigned int)bits);
    I2S_BUS_REG(number, I2S0_CLKM_CONF_ADDRESS) = I2S0_CLKM_CONF_CLKM_DIV_NUM(n) | I2S0_CLKM_CONF_CLKM_DIV_B(b)
        | I2S0_CLKM_CONF_CLKM_DIV_A(a) | I2S0_CLKM_CONF_CLK_EN_MASK;
    I2S_BUS_REG(number, I2S0_SAMPLE_RATE_CONF_ADDRESS) = I2S0_SAMPLE_RATE_CONF_TX_BCK_DIV_NUM(bck)
        | I2S0_SAMPLE_RATE_CONF_RX_BCK_DIV_NUM(bck) | I2S0_SAMPLE_RATE_CONF_TX_BITS_MOD(bits)
        | I2S0_SAMPLE_RATE_CONF_RX_BITS_MOD(bits);

    // the format (above): the plain I2S mode, Philips, both channels, the FIFO's modes forced and the DMA's
    I2S_BUS_REG(number, I2S0_CONF2_ADDRESS) = 0;
    I2S_BUS_REG(number, I2S0_PDM_CONF_ADDRESS) &= ~(I2S0_PDM_CONF_TX_PDM_EN_MASK | I2S0_PDM_CONF_RX_PDM_EN_MASK
        | I2S0_PDM_CONF_PCM2PDM_CONV_EN_MASK | I2S0_PDM_CONF_PDM2PCM_CONV_EN_MASK);
    uint32_t msb_right = bits == 16 ? I2S0_CONF_TX_MSB_RIGHT_MASK | I2S0_CONF_RX_MSB_RIGHT_MASK : 0u;
    I2S_BUS_REG(number, I2S0_CONF_ADDRESS) = I2S0_CONF_TX_MSB_SHIFT_MASK | I2S0_CONF_RX_MSB_SHIFT_MASK | msb_right
        | (duplex ? I2S0_CONF_SIG_LOOPBACK_MASK | I2S0_CONF_RX_SLAVE_MOD_MASK : 0u);
    I2S_BUS_REG(number, I2S0_CONF_CHAN_ADDRESS) = I2S0_CONF_CHAN_TX_CHAN_MOD(0) | I2S0_CONF_CHAN_RX_CHAN_MOD(0);
    unsigned int fifo_mod = bits == 16 ? 0u : 2u;
    uint32_t fifo = I2S_BUS_REG(number, I2S0_FIFO_CONF_ADDRESS) & (I2S0_FIFO_CONF_RX_DATA_NUM_MASK | I2S0_FIFO_CONF_TX_DATA_NUM_MASK);
    I2S_BUS_REG(number, I2S0_FIFO_CONF_ADDRESS) = fifo | I2S0_FIFO_CONF_DSCR_EN_MASK | I2S0_FIFO_CONF_TX_FIFO_MOD(fifo_mod)
        | I2S0_FIFO_CONF_RX_FIFO_MOD(fifo_mod) | I2S0_FIFO_CONF_TX_FIFO_MOD_FORCE_EN_MASK
        | I2S0_FIFO_CONF_RX_FIFO_MOD_FORCE_EN_MASK;
    I2S_BUS_REG(number, I2S0_LC_CONF_ADDRESS) &= ~I2S0_LC_CONF_CHECK_OWNER_MASK;
    I2S_BUS_REG(number, I2S0_RXEOF_NUM_ADDRESS) = I2S_BLOCK_BYTES / 4u;

    // the pins: SCK and WS the controller's, the data lines
    esp32_select(chipsharp_esp32_pad(sck), ESP32_IO_MUX_GPIO, 0);
    esp32_open_drain(sck, 0);
    esp32_connect_output(sck, i2s_bus->transmit ? I2S_SIGNAL_TX_BCK(number) : I2S_SIGNAL_RX_BCK(number));
    esp32_select(chipsharp_esp32_pad(ws), ESP32_IO_MUX_GPIO, 0);
    esp32_open_drain(ws, 0);
    esp32_connect_output(ws, i2s_bus->transmit ? I2S_SIGNAL_TX_WS(number) : I2S_SIGNAL_RX_WS(number));
    if (i2s_bus->transmit)
    {
        esp32_select(chipsharp_esp32_pad(data_out), ESP32_IO_MUX_GPIO, 0);
        esp32_open_drain(data_out, 0);
        esp32_connect_output(data_out, I2S_SIGNAL_DATA_OUT(number));
    }

    if (i2s_bus->receive)
    {
        esp32_select(chipsharp_esp32_pad(data_in), ESP32_IO_MUX_GPIO, 0);
        esp32_connect_input(data_in, I2S_SIGNAL_DATA_IN(number));
    }

    // the rings and their descriptors; each side reset, its DMA and FIFO reset, its link started, then the side (RX
    // first): i2s_rx_channel_start and i2s_tx_channel_start
    if (i2s_bus->receive)
    {
        for (unsigned int i = 0; i < I2S_RX_BLOCKS; i++)
        {
            i2s_rx_descriptors[number][i].dw0 = I2S_DW0(I2S_BLOCK_BYTES);
            i2s_rx_descriptors[number][i].buffer = &i2s_rx_ring[number][i * I2S_BLOCK_BYTES / 4u];
            i2s_rx_descriptors[number][i].next = &i2s_rx_descriptors[number][(i + 1u) % I2S_RX_BLOCKS];
        }

        i2s_bus->rx_block = 0;
        i2s_bus->rx_at = 0;
        i2s_bus->rx_started = 0;
        i2s_bus->rx_eof_at_open = I2S_BUS_REG(number, I2S0_IN_EOF_DES_ADDR_ADDRESS);
        I2S_BARRIER();
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) |= I2S0_CONF_RX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) &= ~I2S0_CONF_RX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_LC_CONF_ADDRESS) |= I2S0_LC_CONF_IN_RST_MASK;
        I2S_BUS_REG(number, I2S0_LC_CONF_ADDRESS) &= ~I2S0_LC_CONF_IN_RST_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) |= I2S0_CONF_RX_FIFO_RESET_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) &= ~I2S0_CONF_RX_FIFO_RESET_MASK;
        I2S_BUS_REG(number, I2S0_IN_LINK_ADDRESS) = ((uint32_t)&i2s_rx_descriptors[number][0] & I2S0_IN_LINK_INLINK_ADDR_MASK)
            | I2S0_IN_LINK_INLINK_START_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) |= I2S0_CONF_RX_START_MASK;
    }

    if (i2s_bus->transmit)
    {
        for (unsigned int i = 0; i < I2S_TX_BLOCKS; i++)
        {
            i2s_tx_descriptors[number][i].dw0 = I2S_DW0(I2S_BLOCK_BYTES);
            i2s_tx_descriptors[number][i].buffer = &i2s_tx_ring[number][i * I2S_BLOCK_BYTES / 4u];
            i2s_tx_descriptors[number][i].next = &i2s_tx_descriptors[number][(i + 1u) % I2S_TX_BLOCKS];
            i2s_bus->filled[i] = 0;
        }

        for (unsigned int i = 0; i < I2S_TX_BLOCKS * I2S_BLOCK_BYTES / 4u; i++)
        {
            i2s_tx_ring[number][i] = 0;
        }

        i2s_bus->tx_block = 2;
        i2s_bus->tx_at = 0;
        i2s_bus->tx_done = I2S_TX_BLOCKS - 1u; // before block 0
        i2s_bus->tx_started = 0;
        i2s_bus->tx_eof_at_open = I2S_BUS_REG(number, I2S0_OUT_EOF_DES_ADDR_ADDRESS);
        I2S_BARRIER();
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) |= I2S0_CONF_TX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) &= ~I2S0_CONF_TX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_LC_CONF_ADDRESS) |= I2S0_LC_CONF_OUT_RST_MASK;
        I2S_BUS_REG(number, I2S0_LC_CONF_ADDRESS) &= ~I2S0_LC_CONF_OUT_RST_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) |= I2S0_CONF_TX_FIFO_RESET_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) &= ~I2S0_CONF_TX_FIFO_RESET_MASK;
        I2S_BUS_REG(number, I2S0_OUT_LINK_ADDRESS) = ((uint32_t)&i2s_tx_descriptors[number][0] & I2S0_OUT_LINK_OUTLINK_ADDR_MASK)
            | I2S0_OUT_LINK_OUTLINK_START_MASK;
        I2S_BUS_REG(number, I2S0_CONF_ADDRESS) |= I2S0_CONF_TX_START_MASK;
    }

    i2s_bus->open = 1;
}

static struct i2s_bus *i2s_open_bus(int number)
{
    i2s_check_bus(number);
    if (!i2s_buses[number].open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2S bus {0} is not open: call I2s.Open first.",
            number, 0, 0, 0);
    }

    return &i2s_buses[number];
}

// The bytes of the blocks the DMA has filled that Read has not taken: up to the block of the last EOF, once this
// opening has seen one
static unsigned int i2s_rx_ready(int number, struct i2s_bus *i2s_bus)
{
    uint32_t eof = I2S_BUS_REG(number, I2S0_IN_EOF_DES_ADDR_ADDRESS);
    uint32_t first = (uint32_t)&i2s_rx_descriptors[number][0];
    if (!i2s_bus->rx_started)
    {
        if (eof == i2s_bus->rx_eof_at_open)
        {
            return 0;
        }

        i2s_bus->rx_started = 1;
    }

    if (eof < first || eof >= first + sizeof i2s_rx_descriptors[0])
    {
        return 0;
    }

    unsigned int done = (eof - first) / sizeof(struct i2s_descriptor);
    unsigned int blocks = (done + 1u + I2S_RX_BLOCKS - i2s_bus->rx_block) % I2S_RX_BLOCKS;
    I2S_BARRIER();
    return blocks * I2S_BLOCK_BYTES - i2s_bus->rx_at;
}

static void i2s_tx_update(int number, struct i2s_bus *i2s_bus);

// The samples waiting: slots with both channels, frames with one
static unsigned int i2s_samples_waiting(struct i2s_bus *i2s_bus, unsigned int bytes)
{
    unsigned int slots = bytes / (i2s_bus->bits / 8u);
    return i2s_bus->channels == I2S_CHANNELS_STEREO ? slots : slots / 2u;
}

int ChipSharp_Runtime_I2sAvailable(int number)
{
    struct i2s_bus *i2s_bus = i2s_open_bus(number);
    if (i2s_bus->transmit)
    {
        i2s_tx_update(number, i2s_bus); // the blocks sent since the last call made silence
    }

    return i2s_bus->receive ? (int)i2s_samples_waiting(i2s_bus, i2s_rx_ready(number, i2s_bus)) : 0;
}

// The slot at the read position (a 16-bit slot to the top of an int, as Read gives it), and the position past it
static uint32_t i2s_rx_take(int number, struct i2s_bus *i2s_bus)
{
    const unsigned char *block = (const unsigned char *)&i2s_rx_ring[number][i2s_bus->rx_block * I2S_BLOCK_BYTES / 4u];
    uint32_t slot = i2s_bus->bits == 16u ? (uint32_t)*(const uint16_t *)(block + i2s_bus->rx_at) << 16
        : *(const uint32_t *)(block + i2s_bus->rx_at);
    i2s_bus->rx_at += i2s_bus->bits / 8u;
    if (i2s_bus->rx_at == I2S_BLOCK_BYTES)
    {
        i2s_bus->rx_at = 0;
        i2s_bus->rx_block = (i2s_bus->rx_block + 1u) % I2S_RX_BLOCKS;
    }

    return slot;
}

void ChipSharp_Runtime_I2sRead(int number, unsigned char *data, int count, int width)
{
    struct i2s_bus *i2s_bus = i2s_open_bus(number);
    if (!i2s_bus->receive)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2S bus {0} does not receive: open it with a dataIn "
            "pin.", number, 0, 0, 0);
    }

    int done = 0;
    while (done < count)
    {
        if (i2s_bus->transmit)
        {
            i2s_tx_update(number, i2s_bus); // the blocks sent since the last call made silence
        }

        unsigned int ready = i2s_samples_waiting(i2s_bus, i2s_rx_ready(number, i2s_bus));
        while (ready > 0u && done < count)
        {
            uint32_t sample;
            if (i2s_bus->channels == I2S_CHANNELS_STEREO)
            {
                sample = i2s_rx_take(number, i2s_bus);
            }
            else
            {
                uint32_t left = i2s_rx_take(number, i2s_bus);
                uint32_t right = i2s_rx_take(number, i2s_bus);
                sample = i2s_bus->channels == I2S_CHANNELS_RIGHT ? right : left;
            }

            if (width == 2)
            {
                ((short *)data)[done] = (short)(sample >> 16);
            }
            else
            {
                ((int *)data)[done] = (int)sample;
            }

            done++;
            ready--;
        }
    }
}

// The blocks the DMA has sent since the last call made silence, and no longer waiting (OUT_EOF_DES_ADDR: the last block
// sent, once this opening has seen one)
static void i2s_tx_update(int number, struct i2s_bus *i2s_bus)
{
    uint32_t eof = I2S_BUS_REG(number, I2S0_OUT_EOF_DES_ADDR_ADDRESS);
    uint32_t first = (uint32_t)&i2s_tx_descriptors[number][0];
    if (!i2s_bus->tx_started)
    {
        if (eof == i2s_bus->tx_eof_at_open)
        {
            return;
        }

        i2s_bus->tx_started = 1;
    }

    if (eof < first || eof >= first + sizeof i2s_tx_descriptors[0])
    {
        return;
    }

    unsigned int done = (eof - first) / sizeof(struct i2s_descriptor);
    while (i2s_bus->tx_done != done)
    {
        i2s_bus->tx_done = (i2s_bus->tx_done + 1u) % I2S_TX_BLOCKS;
        unsigned int b = i2s_bus->tx_done;
        if (i2s_bus->filled[b])
        {
            uint32_t *block = &i2s_tx_ring[number][b * I2S_BLOCK_BYTES / 4u];
            for (unsigned int i = 0; i < I2S_BLOCK_BYTES / 4u; i++)
            {
                block[i] = 0;
            }

            i2s_bus->filled[b] = 0;
        }
    }

    I2S_BARRIER();
}

// Block b may be written: not waiting to be sent, and neither the block after the last sent (playing) nor the one after
// that (which the DMA may have fetched)
static int i2s_tx_free(struct i2s_bus *i2s_bus, unsigned int b)
{
    return !i2s_bus->filled[b] && b != (i2s_bus->tx_done + 1u) % I2S_TX_BLOCKS && b != (i2s_bus->tx_done + 2u) % I2S_TX_BLOCKS;
}

static void i2s_tx_put(int number, struct i2s_bus *i2s_bus, uint32_t slot)
{
    if (i2s_bus->tx_at == 0u)
    {
        i2s_tx_update(number, i2s_bus);
        unsigned int waiting = 0;
        for (unsigned int i = 0; i < I2S_TX_BLOCKS; i++)
        {
            waiting |= i2s_bus->filled[i];
        }

        if (!waiting)
        {
            // nothing waits (the start, or the program fell behind): the soonest block that is free
            i2s_bus->tx_block = (i2s_bus->tx_done + 3u) % I2S_TX_BLOCKS;
        }

        while (!i2s_tx_free(i2s_bus, i2s_bus->tx_block))
        {
            i2s_tx_update(number, i2s_bus);
        }
    }

    unsigned char *block = (unsigned char *)&i2s_tx_ring[number][i2s_bus->tx_block * I2S_BLOCK_BYTES / 4u];
    if (i2s_bus->bits == 16u)
    {
        *(uint16_t *)(block + i2s_bus->tx_at) = (uint16_t)(slot >> 16);
    }
    else
    {
        *(uint32_t *)(block + i2s_bus->tx_at) = slot;
    }

    i2s_bus->tx_at += i2s_bus->bits / 8u;
    if (i2s_bus->tx_at == I2S_BLOCK_BYTES)
    {
        I2S_BARRIER();
        i2s_bus->filled[i2s_bus->tx_block] = 1;
        i2s_bus->tx_block = (i2s_bus->tx_block + 1u) % I2S_TX_BLOCKS;
        i2s_bus->tx_at = 0;
    }
}

void ChipSharp_Runtime_I2sWrite(int number, const unsigned char *data, int count, int width)
{
    struct i2s_bus *i2s_bus = i2s_open_bus(number);
    if (!i2s_bus->transmit)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2S bus {0} does not send: open it with a dataOut "
            "pin.", number, 0, 0, 0);
    }

    for (int i = 0; i < count; i++)
    {
        uint32_t sample = width == 2 ? (uint32_t)((const short *)data)[i] << 16 : (uint32_t)((const int *)data)[i];
        switch (i2s_bus->channels)
        {
        case I2S_CHANNELS_STEREO:
            i2s_tx_put(number, i2s_bus, sample);
            break;
        case I2S_CHANNELS_LEFT:
            i2s_tx_put(number, i2s_bus, sample);
            i2s_tx_put(number, i2s_bus, 0);
            break;
        case I2S_CHANNELS_RIGHT:
            i2s_tx_put(number, i2s_bus, 0);
            i2s_tx_put(number, i2s_bus, sample);
            break;
        default:
            i2s_tx_put(number, i2s_bus, sample);
            i2s_tx_put(number, i2s_bus, sample);
            break;
        }
    }
}

#endif
