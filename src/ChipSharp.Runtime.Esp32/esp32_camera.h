// ChipSharp runtime for the Espressif ESP32: a camera's 8-bit parallel bus (ChipSharp.Hardware.CameraBus), on I2S0 in its
// camera mode, with I2S0's own DMA. The bus alone: what the bytes are is the camera's driver's to know
// (ChipSharp.Components).
//
// Freestanding, like esp32_runtime.c; the registers are the SVD's (esp32_registers.h). The section numbers are those of the
// ESP32 Technical Reference Manual v5.9. "esp32-camera" is Espressif's own driver (github.com/espressif/esp32-camera,
// Apache-2.0, commit 823cf9d4, target/esp32/ll_cam.c), read for what the TRM leaves open; no code is taken from it.
//
//   ChipSharp_Runtime_CameraBusOpen      the checks, the chip's PLL once, I2S0's clock and camera mode, the pins
//   ChipSharp_Runtime_CameraBusCapture   one frame: from the end of the frame before it to its own end
//   ChipSharp_Runtime_CameraBusLength    the bytes of the last capture
//   ChipSharp_Runtime_CameraBusClose     I2S0 stopped, XCLK off
//
// The clocks. An I2S module's clock is 160 MHz over N, N 2 or more, from the chip's PLL alone (22.3; Register 22.31's one
// selection bit): esp32_pll.h starts it, as for I2S audio. The CPU stays on the 40 MHz crystal. The camera's own clock,
// XCLK, is the module's clock itself, put out on GPIO 0 (Table 22.1-1, note 2: "I2Sn_CLK can only be mapped to GPIO0, U0RXD
// (GPIO3) or U0TXD (GPIO1) by selecting GPIO functions CLK_OUT1, CLK_OUT2, or CLK_OUT3"; GPIO 0's function 1 is CLK_OUT1,
// Table 6.10-1; IO_MUX_PIN_CTRL's bits 3-0 are 0 for I2S0_CLK, Register 6.33). GPIO 1 and 3 are the console's, so XCLK is on
// GPIO 0. The LEDC, which other drivers use for XCLK, would take the camera past the TRM's limit here: 28.2.2.1 wants
// CLK_DIV * 2^DUTY_RES >= 8, 5 MHz at most from a 40 MHz APB. The module's clock has a rule for a slave too: "the master
// must use I2Sn_CLK as the master clock and fi2s >= 8 * fBCK" (22.3). The camera does run from I2S0_CLK then, and PCLK, which
// takes BCK's place in this mode, must be XCLK / 8 at most: the camera's driver sees to that. N is kept even: XCLK's duty
// cycle is not in the TRM, and an even division is the one that can be 50%. I2S_CLKM_CONF's bit 20, reserved in the TRM, is
// CLK_EN in the SVD and what turns the module's clock on and off in ESP-IDF v6.1.1 (esp_hal_i2s/esp32 i2s_ll.h).
//
// The camera mode (22.5.2): I2S_LCD_EN, I2S_CAMERA_EN and I2S_RX_SLAVE_MOD 1, I2S_RX_MSB_RIGHT and I2S_RX_RIGHT_FIRST 0,
// I2S_RX_CHAN_MOD and I2S_RX_FIFO_MOD 1; I2S_RX_FIFO_MOD_FORCE_EN 1 ("should always be set to 1", Register 22.9) and
// I2S_DSCR_EN for the DMA. The TRM does not say what I2S_RX_BITS_MOD is for a camera: 0, as esp32-camera has it. And
// I2S_RX_DSYNC_SW 1, "synchronize signals into the receiver in double sync method" (Register 22.8), as esp32-camera has it
// too: PCLK is the camera's, not the module's. esp32-camera takes JPEG with FIFO mode 3, one sample a word, and mode 1 for
// raw pictures at an XCLK of 10 MHz or less; here the TRM's own mode 1 is used for everything, which needs half the RAM. If
// a board shows a byte in two lost or doubled, that is the first thing to change.
//
// The lines, through the GPIO matrix (its signals: Table 6.9-1): PCLK to I2S0I_WS_in (28; 22.5.2: "The PCLK in the Camera
// module connects to I2SnI_WS_in"), D0-D7 to I2S0I_DATA_in0-7 (140-147), HREF to I2S0I_H_SYNC (190). A sample is taken while
// H_SYNC, V_SYNC and H_ENABLE are all high (22.5.2), so I2S0I_V_SYNC (191) and I2S0I_H_ENABLE (192) are held high (the
// matrix's constant 1, 0x38: 6.2.2) and HREF alone says which samples count, whichever way round the camera's VSYNC is.
// I2S0I_DATA_in8-15 (148-155) are held low (0x30), which esp32_camera_frame.h counts on.
//
// A frame, by VSYNC's falling edges, read from the pin: from one to the next there is one whole frame, with its lines
// between them, whether VSYNC is high during a frame or in the pause between two. So the receiver is made ready, the edge
// waited for, and I2S_RX_START set; and at the next one, 20 us for the FIFO's last words, and stopped. An interrupt handler
// that comes at the edge and outlasts the pause between two frames can cost a frame its first bytes, and a driver sees that
// (a JPEG without its start); anywhere else a handler costs nothing.
//
// The DMA. It reaches the internal SRAM alone (3.3.2.6: 0x3FFE0000-0x3FFFFFFF and 0x3FFAE000-0x3FFDFFFF), not the PSRAM. So
// a frame goes whole into 64 KB of the runtime's own in SRAM2, 32 blocks of 2 KB that are used once and not in a circle, and
// is unpacked into the program's buffer, wherever that is, once it is over. The CPU has nothing to keep up with while the
// frame comes. The last block's descriptor has no next one: a frame bigger than the blocks raises I2S_IN_DSCR_EMPTY_INT
// ("no valid receiving linked lists left", 22.6.2). Samples the DMA did not take in time raise I2S_RX_WFULL_INT ("the
// receive FIFO is full", 22.6.1). Both are read from I2S_INT_RAW_REG, with no interrupt enabled, and when both are there
// the frame counts as one that lost samples.
//
// One camera, and I2S0 for nothing else: I2s's bus 0 is refused while the camera's bus is open, and the other way round
// (esp32_i2s.h). Bus 1 is free. The ADC's first power-up pulls GPIO 36 and 39 low for some 80 ns (ESP32 errata, 3.12
// [GPIO-3.11]), which are two of the ESP32-CAM's data lines: in a program with a camera Adc.Input powers it up, and not
// during a capture (esp32_adc.c).
//
// Only a program that uses CameraBus has this file and esp32_camera_frame.h (ICameraBusRuntime): esp32_pwm.c, esp32_i2s.h
// and esp32_adc.c ask whether it is there (__has_include), and a program without it is compiled from what it was before. It
// is compiled in the I2S buses' object, for their PLL and their state. Its names start with camera_ and CAMERA_.
//
// Not yet tried on a real board. QEMU's I2S takes writes and does nothing, and it has no camera.
#ifndef ESP32_CAMERA_H
#define ESP32_CAMERA_H

#include "esp32_bus.h"
#include "esp32_camera_frame.h"

#define CAMERA_BLOCKS 32u
#define CAMERA_BLOCK_WORDS 512u // 2 KB: a descriptor's SIZE is 12 bits, a multiple of 4 (2.3.2)
#define CAMERA_WORDS (CAMERA_BLOCKS * CAMERA_BLOCK_WORDS)
#define CAMERA_XCLK_PIN 0
#define CAMERA_CLOCK_MIN 1000000
#define CAMERA_CLOCK_MAX 40000000
#define CAMERA_FIFO_DRAIN 20u // microseconds: the FIFO's 64 words (22.1) are the DMA's in far less

// The pins, in CameraBus.Open's order
#define CAMERA_XCLK 0
#define CAMERA_PCLK 1
#define CAMERA_VSYNC 2
#define CAMERA_HREF 3
#define CAMERA_DATA 4
#define CAMERA_PINS 12

// The GPIO matrix's input signals (Table 6.9-1; soc/esp32 gpio_sig_map.h), and its two constants
#define CAMERA_SIGNAL_PCLK 28u       // I2S0I_WS_in
#define CAMERA_SIGNAL_DATA 140u      // I2S0I_DATA_in0
#define CAMERA_SIGNAL_H_SYNC 190u    // I2S0I_H_SYNC
#define CAMERA_SIGNAL_V_SYNC 191u    // I2S0I_V_SYNC
#define CAMERA_SIGNAL_H_ENABLE 192u  // I2S0I_H_ENABLE
#define CAMERA_ALWAYS_HIGH 0x38
#define CAMERA_ALWAYS_LOW 0x30

// GPIO 0's IO MUX function CLK_OUT1
#define CAMERA_CLK_OUT1 1u

static struct i2s_descriptor camera_descriptors[CAMERA_BLOCKS];
static uint32_t camera_words[CAMERA_WORDS];
static signed char camera_vsync;
static unsigned char camera_opened;
static int camera_length;

// A frame is being received: Adc.Input must not power the ADC up now (esp32_adc.c)
volatile unsigned char chipsharp_esp32_camera_capturing;

static void camera_check_open(void)
{
    if (!camera_opened)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: The camera's bus is not open: call CameraBus.Open "
            "first.", 0, 0, 0, 0);
    }
}

static void camera_check_pins(const int *pins)
{
    if (pins[CAMERA_XCLK] != CAMERA_XCLK_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot give the camera its clock: on the ESP32 it "
            "comes out on GPIO 0 only. (Parameter 'xclk')", pins[CAMERA_XCLK], 0, 0, 0);
    }

    for (unsigned int i = 0; i < CAMERA_PINS; i++)
    {
        if (chipsharp_esp32_pad(pins[i]) == 0)
        {
            chipsharp_hardware_failure("System.ArgumentException: GPIO {0} does not exist: a camera's lines are pins of "
                "GPIO 0-19, 21-23, 25-27 and 32-39.", pins[i], 0, 0, 0);
        }

        for (unsigned int other = 0; other < i; other++)
        {
            if (pins[i] == pins[other])
            {
                chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is given for two of the camera's lines: "
                    "each needs a pin of its own.", pins[i], 0, 0, 0);
            }
        }
    }
}

// The receiver, its FIFO and its DMA reset
static void camera_reset(void)
{
    I2S0_CONF &= ~I2S0_CONF_RX_START_MASK;
    I2S0_CONF |= I2S0_CONF_RX_RESET_MASK;
    I2S0_CONF &= ~I2S0_CONF_RX_RESET_MASK;
    I2S0_CONF |= I2S0_CONF_RX_FIFO_RESET_MASK;
    I2S0_CONF &= ~I2S0_CONF_RX_FIFO_RESET_MASK;
    I2S0_LC_CONF |= I2S0_LC_CONF_IN_RST_MASK;
    I2S0_LC_CONF &= ~I2S0_LC_CONF_IN_RST_MASK;
    I2S0_LC_CONF |= I2S0_LC_CONF_AHBM_FIFO_RST_MASK;
    I2S0_LC_CONF &= ~I2S0_LC_CONF_AHBM_FIFO_RST_MASK;
    I2S0_LC_CONF |= I2S0_LC_CONF_AHBM_RST_MASK;
    I2S0_LC_CONF &= ~I2S0_LC_CONF_AHBM_RST_MASK;
}

void ChipSharp_Runtime_CameraBusClose(void)
{
    if (!camera_opened)
    {
        return;
    }

    I2S0_CONF &= ~I2S0_CONF_RX_START_MASK;
    I2S0_IN_LINK = I2S0_IN_LINK_INLINK_STOP_MASK;
    i2s_release(CAMERA_XCLK_PIN);
    I2S0_CLKM_CONF &= ~I2S0_CLKM_CONF_CLK_EN_MASK;
    camera_opened = 0;
}

chipsharp_i32 ChipSharp_Runtime_CameraBusOpen(chipsharp_i32 xclk, chipsharp_i32 pclk, chipsharp_i32 vsync,
    chipsharp_i32 href, chipsharp_i32 data0, chipsharp_i32 data1, chipsharp_i32 data2, chipsharp_i32 data3,
    chipsharp_i32 data4, chipsharp_i32 data5, chipsharp_i32 data6, chipsharp_i32 data7, chipsharp_i32 frequency)
{
    const int pins[CAMERA_PINS] = { xclk, pclk, vsync, href, data0, data1, data2, data3, data4, data5, data6, data7 };
    camera_check_pins(pins);
    if (frequency < CAMERA_CLOCK_MIN || frequency > CAMERA_CLOCK_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A camera's clock on the ESP32 is 1000000 to 40000000 "
            "Hz, not {0}. (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    if (i2s_buses[0].open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: The camera's bus is the ESP32's I2S bus 0, which I2s "
            "has open: close it, or use I2S bus 1 beside a camera.", 0, 0, 0, 0);
    }

    ChipSharp_Runtime_CameraBusClose();
    if (!i2s_pll_started)
    {
        i2s_start_pll();
    }

    // I2S0's clock on, through a reset; no interrupt of its is used
    esp32_peripheral_reset(DPORT_PERIP_CLK_EN_I2S0_CLK_EN_MASK);
    I2S0_INT_ENA = 0;

    // 160 MHz over N + 0/1, N the least even one that does not go above the frequency asked for
    unsigned int n = (I2S_SOURCE_HZ + (unsigned int)frequency - 1u) / (unsigned int)frequency;
    n += n & 1u;
    I2S0_CLKM_CONF = I2S0_CLKM_CONF_CLKM_DIV_NUM(n) | I2S0_CLKM_CONF_CLKM_DIV_B(0) | I2S0_CLKM_CONF_CLKM_DIV_A(1)
        | I2S0_CLKM_CONF_CLK_EN_MASK;

    // the camera mode (above)
    I2S0_CONF = I2S0_CONF_RX_SLAVE_MOD_MASK;
    I2S0_CONF1 |= I2S0_CONF1_RX_PCM_BYPASS_MASK;
    I2S0_CONF2 = I2S0_CONF2_LCD_EN_MASK | I2S0_CONF2_CAMERA_EN_MASK;
    I2S0_PDM_CONF &= ~(I2S0_PDM_CONF_TX_PDM_EN_MASK | I2S0_PDM_CONF_RX_PDM_EN_MASK | I2S0_PDM_CONF_PCM2PDM_CONV_EN_MASK
        | I2S0_PDM_CONF_PDM2PCM_CONV_EN_MASK);
    I2S0_SAMPLE_RATE_CONF &= ~I2S0_SAMPLE_RATE_CONF_RX_BITS_MOD_MASK;
    I2S0_CONF_CHAN = I2S0_CONF_CHAN_RX_CHAN_MOD(1);
    I2S0_FIFO_CONF = (I2S0_FIFO_CONF & (I2S0_FIFO_CONF_RX_DATA_NUM_MASK | I2S0_FIFO_CONF_TX_DATA_NUM_MASK))
        | I2S0_FIFO_CONF_DSCR_EN_MASK | I2S0_FIFO_CONF_RX_FIFO_MOD(1) | I2S0_FIFO_CONF_RX_FIFO_MOD_FORCE_EN_MASK
        | I2S0_FIFO_CONF_TX_FIFO_MOD_FORCE_EN_MASK;
    I2S0_TIMING = I2S0_TIMING_RX_DSYNC_SW_MASK;
    I2S0_LC_CONF &= ~I2S0_LC_CONF_CHECK_OWNER_MASK;

    // the lines from the camera: inputs, with no pull, none driven
    for (unsigned int i = CAMERA_PCLK; i < CAMERA_PINS; i++)
    {
        ESP32_GPIO_ENABLE_CLEAR(ESP32_BANK(pins[i])) = ESP32_BIT(pins[i]);
        esp32_select(chipsharp_esp32_pad(pins[i]), ESP32_IO_MUX_GPIO, 0);
    }

    esp32_connect_input(pins[CAMERA_PCLK], CAMERA_SIGNAL_PCLK);
    esp32_connect_input(pins[CAMERA_HREF], CAMERA_SIGNAL_H_SYNC);
    esp32_connect_input(CAMERA_ALWAYS_HIGH, CAMERA_SIGNAL_V_SYNC);
    esp32_connect_input(CAMERA_ALWAYS_HIGH, CAMERA_SIGNAL_H_ENABLE);
    for (unsigned int i = 0; i < 8u; i++)
    {
        esp32_connect_input(pins[CAMERA_DATA + i], CAMERA_SIGNAL_DATA + i);
        esp32_connect_input(CAMERA_ALWAYS_LOW, CAMERA_SIGNAL_DATA + 8u + i);
    }

    // XCLK: I2S0_CLK on CLK_OUT1, GPIO 0's own IO MUX function
    unsigned int ps = esp32_interrupts_off();
    IO_MUX_PIN_CTRL &= ~IO_MUX_PIN_CTRL_CLK1_MASK;
    esp32_interrupts_back(ps);
    esp32_select(chipsharp_esp32_pad(CAMERA_XCLK_PIN), CAMERA_CLK_OUT1, 0);

    // the blocks, each once: the last has no next one
    for (unsigned int i = 0; i < CAMERA_BLOCKS; i++)
    {
        camera_descriptors[i].buffer = &camera_words[i * CAMERA_BLOCK_WORDS];
        camera_descriptors[i].next = i + 1u < CAMERA_BLOCKS ? &camera_descriptors[i + 1u] : 0;
    }

    camera_vsync = (signed char)pins[CAMERA_VSYNC];
    camera_length = 0;
    camera_opened = 1;
    return (chipsharp_i32)(I2S_SOURCE_HZ / n);
}

static int camera_vsync_high(void)
{
    return (ESP32_GPIO_IN(ESP32_BANK(camera_vsync)) & ESP32_BIT(camera_vsync)) != 0;
}

// Waits for VSYNC's next falling edge; 0 when `ticks` went by without one.
static int camera_wait_edge(unsigned long long ticks)
{
    unsigned long long until = esp32_ticks() + ticks;
    while (!camera_vsync_high())
    {
        if (esp32_ticks() >= until)
        {
            return 0;
        }
    }

    while (camera_vsync_high())
    {
        if (esp32_ticks() >= until)
        {
            return 0;
        }
    }

    return 1;
}

// How a frame that is coming ends (esp32_camera_frame.h's CAMERA_ENDED_...); samples lost before anything else.
static unsigned int camera_event(void)
{
    uint32_t raw = I2S0_INT_RAW;
    return (raw & I2S0_INT_RAW_RX_WFULL_INT_RAW_MASK) != 0 ? CAMERA_ENDED_OVERRUN
        : (raw & I2S0_INT_RAW_IN_DSCR_ERR_INT_RAW_MASK) != 0 ? CAMERA_ENDED_ERROR
        : (raw & I2S0_INT_RAW_IN_DSCR_EMPTY_INT_RAW_MASK) != 0 ? CAMERA_ENDED_FULL
        : CAMERA_ENDED_VSYNC;
}

static unsigned int camera_receive(unsigned long long ticks)
{
    if (!camera_wait_edge(ticks))
    {
        return CAMERA_ENDED_TIMEOUT;
    }

    I2S0_CONF |= I2S0_CONF_RX_START_MASK;
    unsigned long long until = esp32_ticks() + ticks;
    int high = 0;
    for (;;)
    {
        unsigned int event = camera_event();
        if (event != CAMERA_ENDED_VSYNC)
        {
            return event;
        }

        int level = camera_vsync_high();
        if (high && !level)
        {
            esp32_spin_microseconds(CAMERA_FIFO_DRAIN);
            return camera_event();
        }

        high |= level;
        if (esp32_ticks() >= until)
        {
            return CAMERA_ENDED_TIMEOUT;
        }
    }
}

chipsharp_i32 ChipSharp_Runtime_CameraBusCapture(chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 timeout)
{
    camera_check_open();
    camera_reset(); // first, so that nothing of a capture before is written to the words any more
    camera_frame_clear(camera_words, CAMERA_WORDS);
    for (unsigned int i = 0; i < CAMERA_BLOCKS; i++)
    {
        camera_descriptors[i].dw0 = I2S_DW0(CAMERA_BLOCK_WORDS * 4u);
    }

    I2S_BARRIER();
    I2S0_INT_CLR = I2S0_INT_CLR_RX_WFULL_INT_CLR_MASK | I2S0_INT_CLR_IN_DSCR_ERR_INT_CLR_MASK
        | I2S0_INT_CLR_IN_DSCR_EMPTY_INT_CLR_MASK;
    I2S0_RXEOF_NUM = CAMERA_BLOCK_WORDS;
    I2S0_IN_LINK = ((uint32_t)&camera_descriptors[0] & I2S0_IN_LINK_INLINK_ADDR_MASK) | I2S0_IN_LINK_INLINK_START_MASK;

    chipsharp_esp32_camera_capturing = 1;
    unsigned int ended = camera_receive((unsigned long long)(unsigned int)timeout * 1000u * ESP32_TICKS_PER_MICROSECOND);
    chipsharp_esp32_camera_capturing = 0;

    I2S0_CONF &= ~I2S0_CONF_RX_START_MASK;
    I2S0_IN_LINK = I2S0_IN_LINK_INLINK_STOP_MASK;
    I2S_BARRIER();
    return camera_frame_take(ended, camera_words, CAMERA_WORDS, data, (unsigned int)count, &camera_length);
}

chipsharp_i32 ChipSharp_Runtime_CameraBusLength(void)
{
    return camera_length;
}

#endif
