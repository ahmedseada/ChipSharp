// ChipSharp runtime for the Espressif ESP32-S3: I2S audio (ChipSharp.Hardware.I2s), on I2S0 and I2S1 with GDMA.
//
// Freestanding, like the shared layer's files: no ESP-IDF, no ROM function. The registers are the SVD's
// (esp32s3_registers.h); the way they are set is ESP-IDF v6.1.1's for the standard (Philips) mode, its HAL
// (esp_hal_i2s/esp32s3/include/hal/i2s_ll.h, esp_hal_i2s/i2s_hal.c's i2s_hal_std_set_tx_slot and _rx_slot,
// esp_driver_i2s/i2s_std.c, include/driver/i2s_std.h's I2S_STD_PHILIPS_SLOT_DEFAULT_CONFIG for the S3) and the GDMA's
// (esp_hal_dma/esp32s3/include/hal/gdma_ll.h), with the TRM's chapters (ESP32-S3 TRM v1.x: 28 I2S, 3 GDMA).
//
// The bus. The chip is the controller: the S3's I2S makes the standard format with its TDM logic, two slots a frame
// (TX_TDM_EN, TX_TDM_TOT_CHAN_NUM 1, channels 0 and 1 on), each slot `bits` wide with `bits` of data (TX_BITS_MOD,
// TX_TDM_CHAN_BITS and TX_HALF_SAMPLE_BITS bits - 1), WS low for the left slot (TX_WS_IDLE_POL 0) as wide as a slot
// (TX_TDM_WS_WIDTH bits - 1), the data one SCK after WS changes (TX_MSB_SHIFT: Philips), most significant bit first
// (TX_BIT_ORDER 0), left-aligned in memory, little-endian (TX_LEFT_ALIGN 1, TX_BIG_ENDIAN 0); the RX side the same. So
// a slot is 2 bytes (16-bit) or 4 (32-bit) in memory, left then right, as a short or an int: the program's own
// samples, which Read and Write copy. The clock (28.6): PLL_F160M_CLK (TX_CLK_SEL 2, as ESP-IDF's default source:
// the PLL runs whoever booted, esp32s3_boot.c), divided to MCLK, 256 times the sample rate (ESP-IDF's default
// I2S_MCLK_MULTIPLE_256), by N + b/a (TX_CLKM_DIV_NUM, and the fraction as TX_CLKM_DIV_CONF's X, Y, Z and YN1:
// i2s_ll_tx_set_mclk), then SCK = MCLK / (256 / (2 * bits)) (TX_BCK_DIV_NUM, 4 or 8, less 1). 8 to 96 kHz: N 6 to 78.
//
// Both ways on one bus: TX is the controller and RX, a slave, takes its SCK and WS inside the chip (TX_CONF's
// SIG_LOOPBACK, RX_SLAVE_MOD: ESP-IDF's full duplex, i2s_ll_share_bck_ws; its RX slave needs MCLK / SCK of 4 or more,
// which 256 / 64 is); only TX's SCK and WS go to the pins. One way, that side is the controller and its own SCK and
// WS go to the pins. The GPIO matrix's signals (soc/esp32s3 gpio_sig_map.h): I2S0O_BCK_OUT 22, I2S0O_WS_OUT 24,
// I2S0O_SD_OUT and I2S0I_SD_IN 25, I2S0I_BCK_OUT 26, I2S0I_WS_OUT 27; I2S1's 28, 29, 30, 31 and 32.
//
// The rings. GDMA channel 4 for I2S0, 3 for I2S1, its RX half (IN) receiving and its TX half (OUT) sending
// (IN_PERI_SEL and OUT_PERI_SEL 3 for I2S0, 4 for I2S1: TRM 3.4.9), each through a circle of descriptors (TRM 3.4.5:
// dw0 the buffer's size in bits 11-0, its length 23-12, SUC_EOF 30 and OWNER 31; the buffer; the next), as ESP-IDF's
// i2s_alloc_dma_desc makes them: OWNER and SUC_EOF set, length and size the block's, no owner check. RX: 12 blocks of
// 512 bytes, its EOF each block (RXEOF_NUM the block's bytes, as i2s_common.c sets it), so IN_SUC_EOF_DES_ADDR says the
// last block filled. TX: 8 blocks, an EOF at each (SUC_EOF), so OUT_EOF_DES_ADDR says the last block sent. No
// interrupt: the program's calls read those two registers.
//
// What a block holds. Write fills the blocks ahead of the one playing and the one the GDMA may have fetched next, in
// turn; each call first makes silence of the blocks the GDMA has sent since the last (zeros), so what was written is
// sent once and then silence follows, the clocks running, while the program keeps calling I2s. A program that sends
// nothing for longer than the ring (8 blocks: 21 ms of 32-bit stereo at 48 kHz) without calling I2s at all hears its
// last blocks again; I2s.Close stops them (docs/hardware/i2s.md). Read takes the slots of the blocks filled; a program
// that reads less often than the ring lasts (12 blocks: 32 ms of 32-bit stereo at 48 kHz) loses the oldest.
//
//   ChipSharp_Runtime_I2sOpen       the checks, the bus's clock, format and pins, the descriptors, both started
//   ChipSharp_Runtime_I2sRead       slots from the blocks the GDMA has filled
//   ChipSharp_Runtime_I2sWrite      slots into the blocks ahead of the GDMA, waiting while none is free
//   ChipSharp_Runtime_I2sAvailable  the samples of the blocks filled that Read has not taken
//   ChipSharp_Runtime_I2sClose      both stopped, the GDMA channel reset, the pins plain inputs
//
// A bus, pin, rate, width or channels the chip cannot take, a bus not open, and a read or write of a direction it does
// not have stop the program with a message (chipsharp_hardware_failure, espressif_failures.c).

//
// Compiled in esp32s3_adc.c's object, not one of its own, as the shared layer's pulse counters and bit streams are in
// espressif_pwm.c's: the ESP image carries the SHA-256 of the whole ELF file (esp_app_desc_t's app_elf_sha256), and an
// object more puts its file's name in the ELF file's symbol table even when the linker keeps none of its code. So a
// program that never uses I2s has the image it had before. Its names start with i2s_ and I2S_, away from the ADC's.
#ifndef ESP32S3_I2S_H
#define ESP32S3_I2S_H

#include "espressif.h"

#define I2S_BUSES 2
#define I2S_BLOCK_BYTES 512u
#define I2S_RX_BLOCKS 12u
#define I2S_TX_BLOCKS 8u
#define I2S_SAMPLE_RATE_MIN 8000
#define I2S_SAMPLE_RATE_MAX 96000
#define I2S_SOURCE_HZ 160000000u   // PLL_F160M_CLK
#define I2S_MCLK_MULTIPLE 256u

// A register of bus's I2S: I2S0's, or I2S1's at its own base (the same layout: the SVD derives I2S1 from I2S0)
#define I2S_BUS_REG(i2s_bus, i2s0_address) (*(volatile uint32_t *)((i2s0_address) + ((i2s_bus) == 0 ? 0u : (I2S1_TX_CONF_ADDRESS - I2S0_TX_CONF_ADDRESS))))
// A register of a GDMA channel: channel 0's, 0xc0 a channel on (TRM 3.6)
#define I2S_DMA_CHANNEL_STRIDE (DMA_IN_CONF0_CH1_ADDRESS - DMA_IN_CONF0_CH0_ADDRESS)
#define I2S_DMA_REG(channel, ch0_address) (*(volatile uint32_t *)((ch0_address) + I2S_DMA_CHANNEL_STRIDE * (unsigned int)(channel)))
#define I2S_DMA_CHANNEL(i2s_bus) (4u - (unsigned int)(i2s_bus))
#define I2S_DMA_PERIPHERAL(i2s_bus) (3u + (unsigned int)(i2s_bus))   // PERI_IN_SEL and PERI_OUT_SEL: 3 I2S0, 4 I2S1

// The GPIO matrix's signals (gpio_sig_map.h)
#define I2S_SIGNAL_TX_BCK(i2s_bus) ((i2s_bus) == 0 ? 22u : 28u)
#define I2S_SIGNAL_TX_WS(i2s_bus) ((i2s_bus) == 0 ? 24u : 29u)
#define I2S_SIGNAL_SD(i2s_bus) ((i2s_bus) == 0 ? 25u : 30u)
#define I2S_SIGNAL_RX_BCK(i2s_bus) ((i2s_bus) == 0 ? 26u : 31u)
#define I2S_SIGNAL_RX_WS(i2s_bus) ((i2s_bus) == 0 ? 27u : 32u)

// A descriptor (TRM 3.4.5; ESP-IDF's dma_descriptor_t): dw0 SIZE 11-0, LENGTH 23-12, SUC_EOF 30, OWNER 31 (1: the DMA's)
struct i2s_descriptor
{
    volatile uint32_t dw0;
    void *volatile buffer;
    struct i2s_descriptor *volatile next;
};
#define I2S_DW0(bytes) ((uint32_t)(bytes) | ((uint32_t)(bytes) << 12) | (1u << 30) | (1u << 31))

// The program's memory accesses done before what comes after (the GDMA reads and writes the rings behind the
// compiler's back; the S3's internal SRAM has no cache in the way, so the compiler's order is all it takes)
#define I2S_BARRIER() __asm volatile("memw" ::: "memory")

static struct i2s_descriptor i2s_rx_descriptors[I2S_BUSES][I2S_RX_BLOCKS];
static struct i2s_descriptor i2s_tx_descriptors[I2S_BUSES][I2S_TX_BLOCKS];
static uint32_t i2s_rx_ring[I2S_BUSES][I2S_RX_BLOCKS * I2S_BLOCK_BYTES / 4u];
static uint32_t i2s_tx_ring[I2S_BUSES][I2S_TX_BLOCKS * I2S_BLOCK_BYTES / 4u];

// I2sChannels
#define I2S_CHANNELS_STEREO 0u
#define I2S_CHANNELS_LEFT 1u
#define I2S_CHANNELS_RIGHT 2u

static struct i2s_bus
{
    unsigned char open, receive, transmit, channels, bits;
    signed char pins[4];             // SCK, WS, data in, data out (-1 for none)
    unsigned int rx_block, rx_at;    // the block Read takes from, and the byte in it
    uint32_t rx_eof_at_open;         // IN_SUC_EOF_DES_ADDR when the bus opened (a block before this one's)
    unsigned char rx_started;        // an EOF of this opening seen
    unsigned int tx_block, tx_at;    // the block Write fills, and the byte in it
    unsigned int tx_done;            // the last block the GDMA has sent, as the last call saw it
    uint32_t tx_eof_at_open;
    unsigned char tx_started;
    unsigned char filled[I2S_TX_BLOCKS]; // a block written and not yet sent
} i2s_buses[I2S_BUSES];

static void i2s_check_bus(int number)
{
    if (number < 0 || number >= I2S_BUSES)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: I2S bus {0} does not exist: the " ESP_CHIP_NAME
            " has buses 0 (I2S0) and 1 (I2S1). (Parameter 'bus')", number, 0, 0, 0);
    }
}

static void i2s_check_pin(int pin, int none_allowed)
{
    if (!esp_is_pin(pin) && !(none_allowed && pin == -1))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} does not exist: an I2S pin on the "
            ESP_CHIP_NAME " is " ESP_PINS_TEXT " (-1 for no data pin). (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The divider of the 160 MHz source to MCLK, N + b/a, a up to 63: N, and the fraction as TX_CLKM_DIV_CONF's fields
// (i2s_ll_tx_set_mclk: YN1 when b > a / 2, Z the smaller of b and a - b, X a / Z - 1, Y a % Z; all 0 without one)
static void i2s_divider(unsigned int mclk, unsigned int *n, uint32_t *conf)
{
    *n = I2S_SOURCE_HZ / mclk;
    unsigned int rest = I2S_SOURCE_HZ % mclk;
    unsigned int best_a = 1, best_b = 0, best_error = rest; // b/a against rest/mclk: |b * mclk - rest * a| / a
    for (unsigned int a = 2; a <= 63u && best_error != 0; a++)
    {
        unsigned int b = (rest * a + mclk / 2u) / mclk;
        unsigned int product = b * mclk;
        unsigned int error = product > rest * a ? product - rest * a : rest * a - product;
        if (b < a && (unsigned long long)error * best_a < (unsigned long long)best_error * a)
        {
            best_a = a;
            best_b = b;
            best_error = error;
        }
    }

    *conf = 0;
    if (best_b != 0)
    {
        unsigned int yn1 = best_b * 2u > best_a;
        unsigned int z = yn1 ? best_a - best_b : best_b;
        *conf = I2S0_TX_CLKM_DIV_CONF_TX_CLKM_DIV_Z(z) | I2S0_TX_CLKM_DIV_CONF_TX_CLKM_DIV_Y(best_a % z)
            | I2S0_TX_CLKM_DIV_CONF_TX_CLKM_DIV_X(best_a / z - 1u) | (yn1 ? I2S0_TX_CLKM_DIV_CONF_TX_CLKM_DIV_YN1_MASK : 0u);
    }
}

// The pin a plain input again: the simple GPIO output selected, not driven, the pad the GPIO matrix's
static void i2s_release(int pin)
{
    ESP_GPIO(GPIO_ENABLE_W1TC, GPIO_ENABLE1_W1TC, pin) = ESP_GPIO_BIT(pin);
    esp_connect_output(pin, ESP_SIMPLE_GPIO_OUTPUT);
    esp_pad(pin, 0);
}

void ChipSharp_Runtime_I2sClose(int number)
{
    if (number < 0 || number >= I2S_BUSES || !i2s_buses[number].open)
    {
        return;
    }

    struct i2s_bus *i2s_bus = &i2s_buses[number];
    unsigned int channel = I2S_DMA_CHANNEL(number);
    I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) &= ~I2S0_TX_CONF_TX_START_MASK;
    I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) &= ~I2S0_RX_CONF_RX_START_MASK;
    I2S_DMA_REG(channel, DMA_OUT_LINK_CH0_ADDRESS) = DMA_OUT_LINK_CH0_OUTLINK_STOP_MASK;
    I2S_DMA_REG(channel, DMA_IN_LINK_CH0_ADDRESS) = DMA_IN_LINK_CH0_INLINK_STOP_MASK;
    I2S_DMA_REG(channel, DMA_OUT_PERI_SEL_CH0_ADDRESS) = 0x3fu; // none (gdma_ll_tx_disconnect_all)
    I2S_DMA_REG(channel, DMA_IN_PERI_SEL_CH0_ADDRESS) = 0x3fu;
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
    i2s_check_pin(sck, 0);
    i2s_check_pin(ws, 0);
    i2s_check_pin(data_in, 1);
    i2s_check_pin(data_out, 1);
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
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An I2S sample rate on the " ESP_CHIP_NAME " is "
            "8000 to 96000 Hz, not {0}. (Parameter 'sampleRate')", sample_rate, 0, 0, 0);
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

    // the clocks: the I2S's own (on, through a reset), and the GDMA's, on and out of reset the first time only (its other
    // channels may be another user's)
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0,
        number == 0 ? SYSTEM_PERIP_CLK_EN0_I2S0_CLK_EN_MASK : SYSTEM_PERIP_CLK_EN0_I2S1_CLK_EN_MASK);
    if ((SYSTEM_PERIP_CLK_EN1 & SYSTEM_PERIP_CLK_EN1_DMA_CLK_EN_MASK) == 0)
    {
        s3_peripheral_on(&SYSTEM_PERIP_CLK_EN1, &SYSTEM_PERIP_RST_EN1, SYSTEM_PERIP_CLK_EN1_DMA_CLK_EN_MASK);
    }

    DMA_MISC_CONF |= DMA_MISC_CONF_CLK_EN_MASK; // the registers' clock on (gdma_ll_force_enable_reg_clock)

    // MCLK and SCK (i2s_std_calculate_clock, i2s_hal_set_tx_clock): N + b/a, then 256 / (2 * bits)
    unsigned int n;
    uint32_t fraction;
    i2s_divider(I2S_MCLK_MULTIPLE * (unsigned int)sample_rate, &n, &fraction);
    unsigned int bck = I2S_MCLK_MULTIPLE / (2u * (unsigned int)bits);
    unsigned int width = (unsigned int)bits - 1u;
    uint32_t conf1 = I2S0_TX_CONF1_TX_TDM_WS_WIDTH(width) | I2S0_TX_CONF1_TX_BCK_DIV_NUM(bck - 1u)
        | I2S0_TX_CONF1_TX_BITS_MOD(width) | I2S0_TX_CONF1_TX_HALF_SAMPLE_BITS(width)
        | I2S0_TX_CONF1_TX_TDM_CHAN_BITS(width) | I2S0_TX_CONF1_TX_MSB_SHIFT_MASK;
    uint32_t tdm = I2S0_TX_TDM_CTRL_TX_TDM_TOT_CHAN_NUM(1) | I2S0_TX_TDM_CTRL_TX_TDM_CHAN0_EN_MASK
        | I2S0_TX_TDM_CTRL_TX_TDM_CHAN1_EN_MASK;
    // the source, the module's clock on, the integer part after the double division's workaround (i2s_ll_tx_set_raw_clk_div)
    uint32_t clkm = I2S0_TX_CLKM_CONF_TX_CLK_ACTIVE_MASK | I2S0_TX_CLKM_CONF_TX_CLK_SEL(2) | I2S0_TX_CLKM_CONF_CLK_EN_MASK;
    I2S_BUS_REG(number, I2S0_TX_CLKM_CONF_ADDRESS) = clkm | I2S0_TX_CLKM_CONF_TX_CLKM_DIV_NUM(2);
    I2S_BUS_REG(number, I2S0_TX_CLKM_DIV_CONF_ADDRESS) = I2S0_TX_CLKM_DIV_CONF_TX_CLKM_DIV_Y(1);
    I2S_BUS_REG(number, I2S0_TX_CLKM_DIV_CONF_ADDRESS) = fraction;
    I2S_BUS_REG(number, I2S0_TX_CLKM_CONF_ADDRESS) = clkm | I2S0_TX_CLKM_CONF_TX_CLKM_DIV_NUM(n);
    uint32_t rx_clkm = I2S0_RX_CLKM_CONF_RX_CLK_ACTIVE_MASK | I2S0_RX_CLKM_CONF_RX_CLK_SEL(2);
    I2S_BUS_REG(number, I2S0_RX_CLKM_CONF_ADDRESS) = rx_clkm | I2S0_RX_CLKM_CONF_RX_CLKM_DIV_NUM(2);
    I2S_BUS_REG(number, I2S0_RX_CLKM_DIV_CONF_ADDRESS) = I2S0_RX_CLKM_DIV_CONF_RX_CLKM_DIV_Y(1);
    I2S_BUS_REG(number, I2S0_RX_CLKM_DIV_CONF_ADDRESS) = fraction;
    I2S_BUS_REG(number, I2S0_RX_CLKM_CONF_ADDRESS) = rx_clkm | I2S0_RX_CLKM_CONF_RX_CLKM_DIV_NUM(n);

    // the format: TDM's standard mode, Philips (the reset's PCM bypass, mono first-valid and left alignment kept); TX the
    // controller, stopping its clocks only when its FIFO runs dry (Close); RX its slave when both, else the controller
    I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) = I2S0_TX_CONF_TX_MONO_FST_VLD_MASK | I2S0_TX_CONF_TX_PCM_BYPASS_MASK
        | I2S0_TX_CONF_TX_STOP_EN_MASK | I2S0_TX_CONF_TX_LEFT_ALIGN_MASK | I2S0_TX_CONF_TX_TDM_EN_MASK
        | (duplex ? I2S0_TX_CONF_SIG_LOOPBACK_MASK : 0u);
    I2S_BUS_REG(number, I2S0_TX_CONF1_ADDRESS) = conf1 | I2S0_TX_CONF1_TX_BCK_NO_DLY_MASK;
    I2S_BUS_REG(number, I2S0_TX_TDM_CTRL_ADDRESS) = tdm;
    I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) = I2S0_RX_CONF_RX_MONO_FST_VLD_MASK | I2S0_RX_CONF_RX_PCM_BYPASS_MASK
        | I2S0_RX_CONF_RX_LEFT_ALIGN_MASK | I2S0_RX_CONF_RX_TDM_EN_MASK | (duplex ? I2S0_RX_CONF_RX_SLAVE_MOD_MASK : 0u);
    I2S_BUS_REG(number, I2S0_RX_CONF1_ADDRESS) = conf1;   // the same fields at the same places
    I2S_BUS_REG(number, I2S0_RX_TDM_CTRL_ADDRESS) = tdm;
    I2S_BUS_REG(number, I2S0_RXEOF_NUM_ADDRESS) = I2S_BLOCK_BYTES;

    // the pins: SCK and WS the controller's, the data lines
    unsigned int controller_tx = i2s_bus->transmit;
    esp_pad(sck, 0);
    esp_open_drain(sck, 0);
    esp_connect_output(sck, controller_tx ? I2S_SIGNAL_TX_BCK(number) : I2S_SIGNAL_RX_BCK(number));
    esp_pad(ws, 0);
    esp_open_drain(ws, 0);
    esp_connect_output(ws, controller_tx ? I2S_SIGNAL_TX_WS(number) : I2S_SIGNAL_RX_WS(number));
    if (i2s_bus->transmit)
    {
        esp_pad(data_out, 0);
        esp_open_drain(data_out, 0);
        esp_connect_output(data_out, I2S_SIGNAL_SD(number));
    }

    if (i2s_bus->receive)
    {
        esp_pad(data_in, 0);
        esp_connect_input(data_in, I2S_SIGNAL_SD(number));
    }

    // the rings and their descriptors, then the GDMA's halves (reset, no owner check, the I2S chosen, the link started)
    // and the I2S's sides (reset, their FIFOs reset, the registers moved to the I2S's clock domain, started), RX first
    unsigned int channel = I2S_DMA_CHANNEL(number);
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
        i2s_bus->rx_eof_at_open = I2S_DMA_REG(channel, DMA_IN_SUC_EOF_DES_ADDR_CH0_ADDRESS);
        I2S_BARRIER();
        I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) |= I2S0_RX_CONF_RX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) &= ~I2S0_RX_CONF_RX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) |= I2S0_RX_CONF_RX_FIFO_RESET_MASK;
        I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) &= ~I2S0_RX_CONF_RX_FIFO_RESET_MASK;
        I2S_DMA_REG(channel, DMA_IN_CONF0_CH0_ADDRESS) = DMA_IN_CONF0_CH0_IN_RST_MASK;
        I2S_DMA_REG(channel, DMA_IN_CONF0_CH0_ADDRESS) = 0;
        I2S_DMA_REG(channel, DMA_IN_CONF1_CH0_ADDRESS) &= ~DMA_IN_CONF1_CH0_IN_CHECK_OWNER_MASK;
        I2S_DMA_REG(channel, DMA_IN_PERI_SEL_CH0_ADDRESS) = I2S_DMA_PERIPHERAL(number);
        I2S_DMA_REG(channel, DMA_IN_LINK_CH0_ADDRESS) = ((uint32_t)&i2s_rx_descriptors[number][0] & DMA_IN_LINK_CH0_INLINK_ADDR_MASK)
            | DMA_IN_LINK_CH0_INLINK_START_MASK;
        I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) |= I2S0_RX_CONF_RX_UPDATE_MASK;
        while (I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) & I2S0_RX_CONF_RX_UPDATE_MASK)
        {
        }

        I2S_BUS_REG(number, I2S0_RX_CONF_ADDRESS) |= I2S0_RX_CONF_RX_START_MASK;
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
        i2s_bus->tx_eof_at_open = I2S_DMA_REG(channel, DMA_OUT_EOF_DES_ADDR_CH0_ADDRESS);
        I2S_BARRIER();
        I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) |= I2S0_TX_CONF_TX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) &= ~I2S0_TX_CONF_TX_RESET_MASK;
        I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) |= I2S0_TX_CONF_TX_FIFO_RESET_MASK;
        I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) &= ~I2S0_TX_CONF_TX_FIFO_RESET_MASK;
        I2S_DMA_REG(channel, DMA_OUT_CONF0_CH0_ADDRESS) = DMA_OUT_CONF0_CH0_OUT_RST_MASK | DMA_OUT_CONF0_CH0_OUT_EOF_MODE_MASK;
        I2S_DMA_REG(channel, DMA_OUT_CONF0_CH0_ADDRESS) = DMA_OUT_CONF0_CH0_OUT_EOF_MODE_MASK;
        I2S_DMA_REG(channel, DMA_OUT_CONF1_CH0_ADDRESS) &= ~DMA_OUT_CONF1_CH0_OUT_CHECK_OWNER_MASK;
        I2S_DMA_REG(channel, DMA_OUT_PERI_SEL_CH0_ADDRESS) = I2S_DMA_PERIPHERAL(number);
        I2S_DMA_REG(channel, DMA_OUT_LINK_CH0_ADDRESS) = ((uint32_t)&i2s_tx_descriptors[number][0] & DMA_OUT_LINK_CH0_OUTLINK_ADDR_MASK)
            | DMA_OUT_LINK_CH0_OUTLINK_START_MASK;
        I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) |= I2S0_TX_CONF_TX_UPDATE_MASK;
        while (I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) & I2S0_TX_CONF_TX_UPDATE_MASK)
        {
        }

        I2S_BUS_REG(number, I2S0_TX_CONF_ADDRESS) |= I2S0_TX_CONF_TX_START_MASK;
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

// The bytes of the blocks the GDMA has filled that Read has not taken: up to the block of the last EOF, once this
// opening has seen one (IN_SUC_EOF_DES_ADDR holds a block of an earlier opening until then)
static unsigned int i2s_rx_ready(int number, struct i2s_bus *i2s_bus)
{
    uint32_t eof = I2S_DMA_REG(I2S_DMA_CHANNEL(number), DMA_IN_SUC_EOF_DES_ADDR_CH0_ADDRESS);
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

// The blocks the GDMA has sent since the last call made silence, and no longer waiting (OUT_EOF_DES_ADDR: the last
// block sent, once this opening has seen one)
static void i2s_tx_update(int number, struct i2s_bus *i2s_bus)
{
    uint32_t eof = I2S_DMA_REG(I2S_DMA_CHANNEL(number), DMA_OUT_EOF_DES_ADDR_CH0_ADDRESS);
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
// that (which the GDMA may have fetched)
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
