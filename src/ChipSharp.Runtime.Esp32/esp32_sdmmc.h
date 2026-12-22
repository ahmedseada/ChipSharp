// ChipSharp runtime for the Espressif ESP32: ChipSharp.Hardware.SdBus, the 4-bit SD bus of the chip's SD/MMC host (SDHOST),
// for SD cards. Only a program that uses SdBus has this file (Esp32Runtime's ISdBusRuntime).
//
// Freestanding, like esp32_runtime.c; the registers are the SVD's (esp32_registers.h). The section numbers are those of the
// ESP32 Technical Reference Manual, version 5.9 ("the TRM"); "ESP-IDF" is version 6.1.1. The host is the same part as the
// ESP32-S3's (the same version in VERID, the same registers): espressif_sdmmc.h has it, with how a block goes and when a
// write counts as done, and espressif_sdmmc_bus.h the bus's functions. Here is what this chip has of its own.
//
//   ChipSharp_Runtime_SdBusOpen    the pins checked, the chip's PLL once, the host's clock, the slot's pads
//   ChipSharp_Runtime_SdBusClose   the pins inputs, the host reset and its clock off
//
// The clock. The host's comes from the chip's PLL, PLL_F160M_CLK, 160 MHz, and from nothing else, not the crystal and not the
// APB. The TRM's Table 7.2-3 says otherwise, APB_CLK alone. What speaks for the PLL:
//   - ESP-IDF has one source for it (soc/esp32 clk_tree_defs.h: SOC_SDMMC_CLKS is SOC_MOD_CLK_PLL_F160M), its register header
//     says of CLK_EDGE_SEL's dividers "it will be (div_factor_h + 1) / 160MHz" (sdmmc_struct.h), and its driver has made
//     every card's clock from 160 MHz with the same register values since version 3.3 at least (sdmmc_host.c);
//   - the datasheet (v5.3, 4.8.10) lets the host put out up to 80 MHz, and the TRM's own Table 27.10-1 has timing for it. The
//     host's first divider is at least 2 (CLK_EDGE_SEL's low level "should be larger" than its high one, Register 27.34), and
//     the APB is 80 MHz at most (Table 7.2-4): it could give 40;
//   - the same table gives the I2S modules APB_CLK too, which run from PLL_F160M_CLK or APLL_CLK only (22.3): every line of it
//     has APB_CLK, the clock of the registers.
// ESP-IDF turns on nothing else for it on this chip (sdmmc_ll_select_clk_source is empty, and esp_clk_tree_enable_src has no
// gate for PLL_F160M), so the PLL's start-up that I2S audio and the camera have, esp32_pll.h's, is enough. The CPU and the APB
// stay on the 40 MHz crystal: PLL_F160M_CLK is "divided from PLL_CLK" and "always 160 MHz" (7.2.4.5), whatever the CPU runs
// from. That start-up has not run on a real board yet, and this bus rests on it. What a program sees when it fails: the
// host's own side needs its clock to take a command, so every command gives SdBusResult.Controller. And were the APB the source
// after all, a card would get a quarter of the clock SdBus.Clock says, too slow and never too fast.
//
// Over 8 in the edge divider it is the host's 20 MHz, as on the ESP32-S3, and the card's clock is that, or that over 2 to 510
// (CLKDIV): 20 MHz at most, inside the default speed's 25 MHz, down to 39216 Hz. The dividers are ESP-IDF's for this chip
// (sdmmc_ll_set_clock_div: EDGE_H and EDGE_N the division less 1, EDGE_L half of it less 1), which is the order of the values
// the register has after a reset (EDGE_H and EDGE_N 1, EDGE_L 0). The TRM's words for the fields have H and L the other way
// round, which is the same clock upside down. Bits 21 to 31, which the TRM has as reserved and the SVD in part as enables
// (CCLK_EN, set at reset), are left as they are, as ESP-IDF does.
//
// The registers and the DMA run on the APB (27.14; 3.3.5.3: "DMA uses the APB_CLK to access memory"), 40 MHz here and 80 in
// ESP-IDF. Two times the host's 20 MHz, as ESP-IDF's 80 are of its 40 in high speed, and a word of memory a clock is 160 MB/s
// against the 10 the bus moves.
//
// Phases: the command and data lines change half a clock of the host's after its edge (DRV_SEL 4, 180 degrees, and USE_HOLE in
// every command), 25 ns, and the sampling as ESP-IDF sets it for this chip (SAM_SEL 4, SLF_SEL 0: sdmmc_ll_init_phase_delay).
//
// The pins. This host does not go through the GPIO matrix (its signals are not in Table 6.9-1): each slot has its own pads by
// the IO MUX (Table 6.10-1, function 3). The second slot, card number 1, HS2_..., is GPIO 14 (CLK), 15 (CMD), 2, 4, 12 and 13
// (DATA0 to 3), and the one here. The first, HS1_..., is GPIO 6 to 11, the SPI flash's, which the program comes from: refused.
// The slot's card detect and write protect inputs do go through the matrix (98 and 100); nothing is connected to them, and
// they are 0 then (Table 6.9-1): a card that is there and not protected.
//
// The command and data lines get the pads' pull-ups; the six are RTC pads, whose pulls are RTCIO's (errata, GPIO-3.6). Three
// are strapping pins, read at reset: GPIO 12 (MTDI) high then gives the flash 1.8 V, and a board with a 3.3 V flash does not
// start (datasheet, 3.2). So data line 2 cannot have a pull-up of its own on such a board, and gets the chip's, here, once the
// program runs.
//
// The DMA reaches the internal SRAM alone (3.3.2.6: 0x3FFE0000-0x3FFFFFFF and 0x3FFAE000-0x3FFDFFFF), not the PSRAM, where the
// ESP32-CAM's heap is: a block goes through the runtime's own buffer, which is in the SRAM with the other variables, and the
// CPU copies it.
//
// No interrupt: none of the CPU's is free under esp32_chip.h's rule, and the flags are read. IDINTEN's bits are set for the
// flags' sake: the TRM has IDSTS tell the end of a transfer "if it has already been enabled" (27.9.2, 27.9.3). None reaches the
// CPU: CTRL's INT_ENABLE stays 0, and the source is routed to no interrupt (esp32_runtime.c's quiet_interrupts).
//
// Compiled in esp32_pwm.c's object with the I2S buses, for esp32_pll.h's i2s_pll_started: the PLL is started once, by the first
// of I2S, the camera and this bus that needs it, and never set again under one that runs. Nothing stops it.
//
// Not yet tried on a real board. QEMU has the host and a card, but no clock, no pads and no PLL.
#ifndef ESP32_SDMMC_H
#define ESP32_SDMMC_H

#include "esp32_bus.h"

// The host's bits in DPORT_WIFI_CLK_EN and DPORT_CORE_RST_EN, which the SVD does not name (Registers 12.21 and 12.22,
// DPORT_WIFI_CLK_SDIO_HOST_EN and DPORT_SDIO_HOST_RST; ESP-IDF's dport_reg.h: bits 13 and 6)
#define SD_CLOCK_ENABLE (1u << 13)
#define SD_RESET (1u << 6)

// The IO MUX's function of the slot's pads (Table 6.10-1; ESP-IDF's io_mux_reg.h, FUNC_MTMS_HS2_CLK and the others: 3)
#define SD_IO_MUX 3u

// PLL_F160M_CLK over this is the host's clock
#define SD_EDGE_DIVIDER 8u

// What espressif_sdmmc.h asks for
#define SD_CHIP "ESP32"
#define SD_HOST_HZ (160000000u / SD_EDGE_DIVIDER)
#define SD_CARD 1u
#define SD_CLKDIV(divider) SDHOST_CLKDIV_CLK_DIVIDER1(divider)
#define SD_DMA_STATUS (SDHOST_IDINTEN_TI_MASK | SDHOST_IDINTEN_RI_MASK | SDHOST_IDINTEN_FBE_MASK | SDHOST_IDINTEN_NI_MASK \
    | SDHOST_IDINTEN_AI_MASK)
#define SD_WAIT_COMMAND_DONE 1
#define SD_TICKS() esp32_ticks()
#define SD_TICKS_PER_MICROSECOND ESP32_TICKS_PER_MICROSECOND

// The host reset, and its clock on or off. The registers are other peripherals' too: changed with the interrupts masked.
static void host_reset(int on)
{
    unsigned int ps = esp32_interrupts_off();
    DPORT_WIFI_CLK_EN |= SD_CLOCK_ENABLE;
    DPORT_CORE_RST_EN |= SD_RESET;
    DPORT_CORE_RST_EN &= ~SD_RESET;
    if (!on)
    {
        DPORT_WIFI_CLK_EN &= ~SD_CLOCK_ENABLE;
    }

    esp32_interrupts_back(ps);
}

static inline void host_on(void)
{
    // the register clock on, everything reset (ESP-IDF's sdmmc_ll_enable_bus_clock, sdmmc_ll_reset_register)
    host_reset(1);

    // the host's clock: the PLL's 160 MHz over 8, and the phases (above); ESP-IDF gives it 10 us to get there
    const uint32_t fields = SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_N_MASK | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_L_MASK
        | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_H_MASK | SDHOST_CLK_EDGE_SEL_CCLKIN_EDGE_SLF_SEL_MASK
        | SDHOST_CLK_EDGE_SEL_CCLKIN_EDGE_SAM_SEL_MASK | SDHOST_CLK_EDGE_SEL_CCLKIN_EDGE_DRV_SEL_MASK;
    SDHOST_CLK_EDGE_SEL = (SDHOST_CLK_EDGE_SEL & ~fields)
        | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_N(SD_EDGE_DIVIDER - 1u)
        | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_L(SD_EDGE_DIVIDER / 2u - 1u)
        | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_H(SD_EDGE_DIVIDER - 1u)
        | SDHOST_CLK_EDGE_SEL_CCLKIN_EDGE_SAM_SEL(4) | SDHOST_CLK_EDGE_SEL_CCLKIN_EDGE_DRV_SEL(4);
    ChipSharp_Runtime_DelayMicroseconds(10);
}

#include "espressif_sdmmc.h"

#define NOT_THE_PIN(what, parameter) "System.ArgumentException: GPIO {0} cannot be the SD bus's " what ": on the ESP32 the bus " \
    "is GPIO 14 (clock), 15 (command), 2, 4, 12 and 13 (data 0 to 3), and no other pins. (Parameter '" parameter "')"

void ChipSharp_Runtime_SdBusOpen(chipsharp_i32 clock, chipsharp_i32 command, chipsharp_i32 data0, chipsharp_i32 data1,
    chipsharp_i32 data2, chipsharp_i32 data3)
{
    static const char *const wrong[PIN_COUNT] =
    {
        NOT_THE_PIN("clock", "clock"), NOT_THE_PIN("command line", "command"), NOT_THE_PIN("data line 0", "data0"),
        NOT_THE_PIN("data line 1", "data1"), NOT_THE_PIN("data line 2", "data2"), NOT_THE_PIN("data line 3", "data3"),
    };
    static const unsigned char slot[PIN_COUNT] = { 14, 15, 2, 4, 12, 13 };

    const int given[PIN_COUNT] = { clock, command, data0, data1, data2, data3 };
    for (int i = 0; i < PIN_COUNT; i++)
    {
        if (given[i] != slot[i])
        {
            chipsharp_hardware_failure(wrong[i], given[i], 0, 0, 0);
        }
    }

    ChipSharp_Runtime_SdBusClose();
    for (int i = 0; i < PIN_COUNT; i++)
    {
        pins[i] = given[i];
    }

    width = 0;                                  // one line
    divide(START_HZ);
    answer[0] = answer[1] = answer[2] = answer[3] = 0;
    if (!i2s_pll_started)
    {
        i2s_start_pll();
    }

    // the host first, so that its outputs are at rest when they reach the pins; the lines, then the clock
    start();
    for (int i = PIN_COUNT - 1; i >= 0; i--)
    {
        esp32_open_drain(pins[i], 0);
        esp32_select(chipsharp_esp32_pad(pins[i]), SD_IO_MUX, i != 0);
    }

    wait_clocks(80);
    is_open = 1;
}

void ChipSharp_Runtime_SdBusClose(void)
{
    if (!is_open)
    {
        return;
    }

    is_open = 0;
    for (int i = 0; i < PIN_COUNT; i++)
    {
        ChipSharp_Runtime_PinInput(pins[i]);
    }

    host_reset(0);
}

#include "espressif_sdmmc_bus.h"

#endif
