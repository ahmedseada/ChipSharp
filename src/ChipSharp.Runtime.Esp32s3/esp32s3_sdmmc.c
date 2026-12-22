// ChipSharp runtime for the Espressif ESP32-S3: ChipSharp.Hardware.SdBus, the 4-bit SD bus of the chip's SD/MMC host
// (SDHOST; ESP32-S3 Technical Reference Manual, version 1.8, chapter 34, "the TRM" below). Only a program that uses SdBus
// has this file (Esp32s3Runtime's ISdBusRuntime).
//
// Pins: any six, through the GPIO matrix ("all SD/MMC module interface signals only connect to GPIO pad by GPIO matrix",
// 34.1); a board's file says which a program may use. The host has two card slots; this is the first, card number 0,
// whose signals are cclk_out_1 172, ccmd_1 178 and cdata_10 to cdata_13 180 to 183 (the TRM's table of the matrix's
// signals; ESP-IDF v6.1.1's sdmmc_periph.c gives slot 0 these). The command and data lines get the pads' pull-ups. The
// matrix gives the slot's card detect and write protect inputs, which nothing is connected to, a 0: a card that is there
// and not protected; the host does not act on them anyway.
//
// Clock: the 40 MHz crystal (CLK_EDGE_SEL's bit 23 clear: "Set to 0 to use 40M XTAL clock"; the SVD's name for the bit,
// CCLK_EN, says something else), not the 160 MHz PLL ESP-IDF uses, as this runtime leaves the PLL to whoever started the
// program. Over 2 in the edge divider (EDGE_L and EDGE_N 1, EDGE_H 0: ESP-IDF's sdmmc_ll_set_clock_div), it is the host's
// 20 MHz, and the card's clock is that, or that over 2 to 510 (CLKDIV): 20 MHz at most here, inside the default speed's
// 25 MHz, down to 39216 Hz.
//
// Phases: the command and data lines change half a clock of the host's after its edge (DRV_SEL 4, 180 degrees, and
// USE_HOLE in every command), 25 ns, so the card has 25 ns of setup and of hold at 20 MHz (it needs 5 of each). ESP-IDF
// takes 90 degrees, which an edge divider of 2 does not have (34.2's note: at 160 MHz over 2 "only phase 0 and 180 are
// supported"). The card's lines are sampled on the clock's edge (SAM_SEL 0), as ESP-IDF does.
//
// The host itself is the ESP32's too: espressif_sdmmc.h has it, with how a block goes and when a write counts as done, and
// espressif_sdmmc_bus.h the bus's functions. After an error the host is reset by SYSTEM_PERIP_RST_EN1, and the waits are in
// SYSTIMER's clock. A program's block may be in the PSRAM behind the data cache: it goes through a buffer in the SRAM.
//
// Espressif's list of the chip's errata (docs.espressif.com, "ESP32-S3 Series SoC Errata", read in December 2026) has none
// for the SD/MMC host.

#include "chipsharp_hardware.h"
#include "espressif.h"

#define SIGNAL_CLOCK 172u

// What espressif_sdmmc.h asks for
#define SD_CHIP "ESP32-S3"
#define SD_HOST_HZ (S3_XTAL_HZ / 2u)
#define SD_CARD 0u
#define SD_CLKDIV(divider) SDHOST_CLKDIV_CLK_DIVIDER0(divider)
// IDINTEN's bits are set for the flags' sake, as on the ESP32: the TRM has IDSTS tell the end of a transfer "if it has already
// been enabled" (34.9.2, 34.9.3), and ESP-IDF's sdmmc_ll.h enables them. None reaches the CPU: the host's interrupt source goes
// to none of its lines (esp32s3_chip.h).
#define SD_DMA_STATUS (SDHOST_IDINTEN_TI_MASK | SDHOST_IDINTEN_RI_MASK | SDHOST_IDINTEN_FBE_MASK | SDHOST_IDINTEN_NI_MASK \
    | SDHOST_IDINTEN_AI_MASK)
#define SD_WAIT_COMMAND_DONE 0
#define SD_TICKS() chipsharp_esp_ticks()
#define SD_TICKS_PER_MICROSECOND ESP_TICKS_PER_MICROSECOND

static inline void host_on(void)
{
    // the register clock on, everything reset (ESP-IDF's sdmmc_ll_enable_bus_clock, sdmmc_ll_reset_register)
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN1, &SYSTEM_PERIP_RST_EN1, SYSTEM_PERIP_CLK_EN1_SDIO_HOST_CLK_EN_MASK);

    // the host's clock: the crystal over 2, its outputs half a clock later; ESP-IDF gives it 10 us to get there
    SDHOST_CLK_EDGE_SEL = SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_N(1) | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_L(1)
        | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_H(0) | SDHOST_CLK_EDGE_SEL_CCLKIN_EDGE_DRV_SEL(4);
    ChipSharp_Runtime_DelayMicroseconds(10);
}

#include "espressif_sdmmc.h"

#define NOT_A_PIN(what, parameter) "System.ArgumentException: GPIO {0} cannot be the SD bus's " what ": it takes " \
    ESP_PINS_TEXT ". (Parameter '" parameter "')"

void ChipSharp_Runtime_SdBusOpen(chipsharp_i32 clock, chipsharp_i32 command, chipsharp_i32 data0, chipsharp_i32 data1,
    chipsharp_i32 data2, chipsharp_i32 data3)
{
    static const char *const wrong[PIN_COUNT] =
    {
        NOT_A_PIN("clock", "clock"), NOT_A_PIN("command line", "command"), NOT_A_PIN("data line 0", "data0"),
        NOT_A_PIN("data line 1", "data1"), NOT_A_PIN("data line 2", "data2"), NOT_A_PIN("data line 3", "data3"),
    };

    const int given[PIN_COUNT] = { clock, command, data0, data1, data2, data3 };
    for (int i = 0; i < PIN_COUNT; i++)
    {
        if (!esp_is_pin(given[i]))
        {
            chipsharp_hardware_failure(wrong[i], given[i], 0, 0, 0);
        }

        for (int j = 0; j < i; j++)
        {
            if (given[j] == given[i])
            {
                chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is given for two of the SD bus's lines: each "
                    "takes a pin of its own.", given[i], 0, 0, 0);
            }
        }
    }

    ChipSharp_Runtime_SdBusClose();             // other pins, when it was open on some
    for (int i = 0; i < PIN_COUNT; i++)
    {
        pins[i] = given[i];
    }

    width = 0;                                  // one line
    divide(START_HZ);
    answer[0] = answer[1] = answer[2] = answer[3] = 0;

    // the host first, so that its outputs are at rest when they reach the pins; the lines, then the clock
    start();
    static const unsigned char signals[PIN_COUNT] = { SIGNAL_CLOCK, 178, 180, 181, 182, 183 };
    for (int i = PIN_COUNT - 1; i >= 0; i--)
    {
        esp_pad(pins[i], i != 0);
        esp_open_drain(pins[i], 0);
        if (i != 0)
        {
            esp_connect_input(pins[i], signals[i]);
        }

        esp_connect_output(pins[i], signals[i]);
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

    unsigned int enabled = esp_interrupts_off();
    SYSTEM_PERIP_RST_EN1 |= SYSTEM_PERIP_RST_EN1_SDIO_HOST_RST_MASK;
    SYSTEM_PERIP_RST_EN1 &= ~SYSTEM_PERIP_RST_EN1_SDIO_HOST_RST_MASK;
    SYSTEM_PERIP_CLK_EN1 &= ~SYSTEM_PERIP_CLK_EN1_SDIO_HOST_CLK_EN_MASK;
    esp_interrupts_back(enabled);
}

#include "espressif_sdmmc_bus.h"
