// ChipSharp runtime for the Espressif ESP32: the heap in the board's PSRAM (the AI-Thinker ESP32-CAM's 4 MB), for a
// board whose "link.heap" is a memory region at 0x3f800000, the window the cache maps external RAM to (TRM Table 3.3-4:
// 0x3f80_0000-0x3fbf_ffff, 4 MB). Esp32Runtime adds this file to such a board's programs that use the heap; no other
// board's program has it, and a program that makes no object never brings the PSRAM up.
//
//   chipsharp_heap_memory   brings the PSRAM up (below), then gives the linker script's heap region
//                           (__chipsharp_heap_start to _end, in the window). It takes the place of the Xtensa runtime's,
//                           which gives the region alone: xtensa_heap.c leaves its own out of a build that has
//                           xtensa_heap_memory.h, which Esp32Runtime adds with this file. chipsharp_heap_initialize calls
//                           it first thing in a program that makes objects, after chipsharp_chip_init has put the CPU and
//                           APB on the 40 MHz crystal and the console on UART0. The garbage collector's mark stack and
//                           bitmaps and all the objects are then in the PSRAM; the static fields and the stack stay in DRAM.
//   chipsharp_heap_optional in its place, for a board whose module may have no PSRAM (the ESP32-DevKitC, its "link.heap"
//                           DRAM, then the PSRAM): the same bring-up, and the PSRAM joins the heap only when it answers
//                           (at the end of this file).
//
// Sources: the ESP32 TRM (v5.9: 3.3.4 Cache; 4.3.2, the MMU's External RAM, Tables 4.3-14 to 4.3-18; the SPI and DPORT
// registers), ESP-IDF's quad PSRAM driver and its mapping (release v6.1: esp_psram/esp32/esp_psram_impl_quad.c,
// esp_psram/system_layer/esp_psram.c, hal/esp32 mmu_ll.h and cache_ll.h), whose steps are taken here again at the speed
// this runtime runs at (none of its code), and the PSRAMs' commands (ESP-PSRAM32 and -64, and the AP Memory and IPUS parts
// the ESP32-CAMs carry): 0x9F, read ID (the manufacturer, then 0x5D, "known good die", then the EID byte, whose bits 7-5
// are the size: 0 16 Mbit, 1 32 Mbit, 2 64 Mbit); 0x35, enter QPI (everything on four lines from then on); 0xF5, exit
// QPI (sent on four lines); 0xEB, quad read, 6 wait cycles; 0x38, quad write. ESP-IDF's ESP32 driver sends no reset
// (0x66, 0x99), and neither does this file.
//
// The bring-up, with the interrupts masked (a few microseconds), from IRAM like the rest of the program:
//   1. The chip. The PSRAM's pins are the ESP32-D0WD's (eFuse CHIP_PACKAGE 0, D0WDQ6, or 1, D0WDQ5): CS on GPIO16, CLK on
//      GPIO17 (ESP-IDF's CONFIG_D0WD_PSRAM_CS_IO and _CLK_IO defaults; the ESP32-CAM's schematic, the WROVER's). Its four
//      data lines are the flash's, SD_DATA0-3 on GPIO 7-10, when the flash is on the chip's own pins (eFuse
//      SPI_PAD_CONFIG's CLK, Q, D and CS0 all 0). Another package, or the flash on other pins: the program stops, saying so.
//   2. SPI1 (0x3ff42000), which sends the PSRAM's commands, and SPI0 (0x3ff43000), the cache's: both at 40 MHz, the APB's
//      40 MHz undivided (CLOCK's CLK_EQU_SYSCLK; ESP-IDF runs them at 40 MHz too, its APB's 80 over 2), mode 0, MSB first,
//      SPI1 a master; SPI0 holds while SPI1 talks (EXT3's INT_HOLD_ENA 1); SPI0's DATE bits 31 and 30 clear (one clock
//      for the flash and the PSRAM: ESP-IDF's 40/40 setting; the TRM leaves them undocumented).
//   3. The pins through the GPIO matrix (ESP-IDF's psram_gpio_config): SPI0/1's CS0 (signal 5) on GPIO11, the flash's;
//      CS1 (6) on GPIO16; Q, D, HD and WP (1-4, both ways) on GPIO 7, 8, 9 and 10; the flash's clock stays on GPIO6's IO
//      MUX function 1 (SPICLK). The PSRAM's clock goes first through two loops of the matrix: SPICLK (signal 0) out on
//      GPIO28, its input to signal 224, 224 out on GPIO29, its input to 225, and 225 out on GPIO17 (28 and 29 are pads no
//      package brings out). ESP-IDF calls that the "DCLK" mode: the clock comes later, so that a PSRAM of the first 32
//      Mbit version (EID 0x20) answers too, and every command starts with two clocks of nothing. The data lines' delay
//      through the matrix at 40 MHz takes one more dummy cycle (ESP-IDF's ESP_ROM_SPIFLASH_DUMMY_LEN_PLUS_40M). The
//      clock pads' drive strength 2.
//   4. The PSRAM out of QPI, should it still be in it (a reset of the chip does not reset it): 0xF5 on four lines. Its ID:
//      0x9F on one line, once more when the second byte is not 0x5D (ESP-IDF: a 16 Mbit part's first answer may be
//      wrong). No 0x5D, or a size it does not know: the program stops, saying what the ID read; a PSRAM smaller than the
//      heap: the same. Any PSRAM but the first 32 Mbit version then has its clock straight from SPICLK on GPIO17 (the
//      "NORM" mode, without the two clocks; GPIO28 and 29 back to plain outputs) and CS held for one setup and one hold
//      time. Then 0x35: QPI.
//   5. SPI0's commands for the cache (CACHE_SCTRL, SRAM_DRD_CMD, SRAM_DWR_CMD): 0xEB to read and 0x38 to write, on four
//      lines (16 bits with the two clocks first in DCLK mode), a 24-bit address, 6 + 1 dummy cycles before the data
//      comes; and CS1 on (PIN's CS1_DIS clear).
//   6. The PRO CPU's cache (DPORT): off while its MMU changes, once it is idle (DCACHE_DBUG0's CACHE_STATE 1). The 128
//      entries of the window for PID 0 and 1, the MMU table's 1152-1279 (0x3ff11200, TRM Table 4.3-18): entry n maps 32 KB
//      page n of the window to page n of the PSRAM (bits 0-7 the page, bit 8 clear) for the heap's pages, the others
//      invalid (bit 8 set). "Normal" mode (CACHE_CTRL's DRAM_HL and DRAM_SPLIT clear: the PRO CPU's own entries for all 4
//      MB; the APP CPU stays in reset), DRAM1 unmasked (CACHE_CTRL1's MASK_DRAM1 and MASK_OPSDRAM clear), 32 KB pages
//      (CMMU_SRAM_PAGE_MODE 0), the cache flushed (FLUSH_ENA cleared, set, FLUSH_DONE awaited), then on. The cache takes
//      POOL0 of SRAM0, 0x40070000-0x40077fff (CACHE_MUX_MODE 0, as the chip resets), below the program's IRAM.
//   7. A check that the PSRAM keeps what is written to it: four words 16 KB apart, which fall in one set of the cache's
//      two 16 KB ways, so the last two push the first two out to the PSRAM, and each read back comes from it. A
//      difference: the program stops, saying where.
//
// Not done: 80 MHz (the CPU and APB stay on the crystal: Esp32Runtime.CheckClock); an 8 MB PSRAM's upper 4 MB (the
// window is 4 MB; ESP-IDF's himem bank switching) and its 2T mode; VDD_SDIO's 1.8 V boost (the ESP32-CAM's flash and
// PSRAM are 3.3 V parts, which GPIO12 low at reset gives them); other packages' pins (the D2WD's, the PICO's). The cache
// bug of ESP32 revisions 0 to 2 (a store to the PSRAM lost when an interrupt comes at the wrong time) is the compiler's
// to avoid: the board builds everything with -mfix-esp32-psram-cache-issue, as ESP-IDF does for those revisions
// (Esp32Runtime refuses a board whose heap is here without it). DMA cannot reach the PSRAM, and nothing in this runtime
// gives memory to DMA: the SPI buses, the UARTs and I2C move their bytes with the CPU. Whatever turns the cache off later
// (a write to the flash) must first push the PSRAM's dirty lines out (a flush drops them: TRM 3.3.4), and no object may
// be read or written while it is off.

#include "esp32_chip.h"
#include "esp32_bus.h"

extern char __chipsharp_heap_start[];
extern char __chipsharp_heap_end[];

// esp32_failures.c: a fatal error's whole line on the console, then the failure stop
__attribute__((noreturn)) void chipsharp_fatal(const char *message);

#if __has_include("chipsharp_code_in_flash.h")
// esp32_flash.c (a program whose code runs from the flash): SPI0's dummy cycles for the clock it has
void esp32_flash_timing(void);
#endif

// The external RAM's window and its MMU's 32 KB pages; the PRO CPU's entries for PID 0 and 1, from entry 1152 of its
// table at 0x3ff10000 (TRM Table 4.3-18), bit 8 set for an entry that maps nothing
#define WINDOW 0x3f800000u
#define WINDOW_SIZE 0x400000u
#define PAGE 0x8000u
#define PAGES (WINDOW_SIZE / PAGE)
#define MMU_ENTRY(n) (*(volatile uint32_t *)(0x3ff10000u + 4u * (1152u + (unsigned int)(n))))
#define MMU_INVALID 0x100u

// The flash's pins, which the PSRAM shares (the chip's own SPI pins: ESP-IDF's spi_pins.h), and the PSRAM's (the D0WD's)
#define FLASH_CLK 6
#define FLASH_Q 7
#define FLASH_D 8
#define FLASH_HD 9
#define FLASH_WP 10
#define FLASH_CS 11
#define PSRAM_CS 16
#define PSRAM_CLK 17

// Pads no package brings out, whose logic is in the chip: the clock's two loops through the matrix (step 3)
#define LOOP_A 28
#define LOOP_B 29

// SPI0/1's signals in the GPIO matrix (ESP-IDF's soc/esp32 gpio_sig_map.h; Q, D, HD and WP are an output and an input
// of the same number), and the two inputs that are outputs of the matrix too (SIG_IN_FUNC224, _225)
#define SIGNAL_SPICLK 0u
#define SIGNAL_SPIQ 1u
#define SIGNAL_SPID 2u
#define SIGNAL_SPIHD 3u
#define SIGNAL_SPIWP 4u
#define SIGNAL_SPICS0 5u
#define SIGNAL_SPICS1 6u
#define SIGNAL_LOOP_A 224u
#define SIGNAL_LOOP_B 225u

// IO MUX function 1 of GPIO6, SPICLK (ESP-IDF's MSPI_FUNC_NUM), and the drive strength of the clocks' pads
#define IO_MUX_SPI 1u
#define CLOCK_DRIVE 2u

// The packages whose PSRAM pins these are (eFuse CHIP_PACKAGE: ESP-IDF's efuse_defs.h, ESP32D0WDQ6 0 and ESP32D0WDQ5 1)
#define PACKAGE_D0WDQ6 0u
#define PACKAGE_D0WDQ5 1u

// The PSRAM's commands and answers
#define READ_ID 0x9fu
#define ENTER_QPI 0x35u
#define EXIT_QPI 0xf5u
#define QUAD_READ 0xebu
#define QUAD_WRITE 0x38u
#define QUAD_READ_WAIT 6u // the quad read's wait cycles
#define MATRIX_WAIT 1u    // one more for the data lines' delay through the GPIO matrix at 40 MHz
#define KNOWN_GOOD_DIE 0x5du
#define FIRST_32MBIT 0x20u // the EID of the first 32 Mbit version, which takes the delayed clock
#define TRIAL_64MBIT 0x26u // ESP-IDF's "64 Mbit trial" EID, whose size bits say 32 Mbit

// DPORT_HOST_INF_SEL's bit 14 (of LINK_DEVICE_SEL, which the TRM leaves undocumented): set while SPI1 talks to the
// PSRAM, as ESP-IDF's psram_cmd_recv_start does
#define LINK_SPI1 (1u << 14)

// SPI0's DATE register's bits 31 and 30: the flash's and the PSRAM's clocks divided apart (ESP-IDF's psram_cache_init:
// both clear when both run at 40 MHz)
#define SPLIT_CLOCKS 0xc0000000u

// SPI_SLAVE's interrupt enable of TRANS_DONE (INT_EN's bit for it: TRANS_DONE's bit, 4, moved up 5)
#define TRANS_DONE_INTERRUPT (SPI1_SLAVE_TRANS_DONE_MASK << 5)

// What stopped the bring-up, and the number the message says
enum
{
    PSRAM_READY,
    PSRAM_NOT_D0WD,
    PSRAM_FLASH_PINS,
    PSRAM_NO_ANSWER,
    PSRAM_TOO_SMALL,
    PSRAM_NOT_KEPT,
};

// One command to the PSRAM, through SPI1 on CS1 (ESP-IDF's psram_cmd_config, _recv_start and _end): a command phase of
// command_bits (none for 0) with value command, an address phase of address_bits (sent from bit 31 down), out_bits of
// W0's bytes (byte 0 first), dummy cycles, then in_bits into W0; on four lines (qpi) or one. Returns W0. SPI0 is idle
// first (EXT2's state 0): the cache does not use the lines while SPI1 does.
static uint32_t command(unsigned int command_bits, unsigned int command, unsigned int address_bits, uint32_t address,
    unsigned int out_bits, uint32_t out, unsigned int dummy, unsigned int in_bits, int qpi)
{
    uint32_t user = SPI1_USER & ~(SPI1_USER_USR_COMMAND_MASK | SPI1_USER_USR_ADDR_MASK | SPI1_USER_USR_DUMMY_MASK
        | SPI1_USER_USR_MISO_MASK | SPI1_USER_USR_MOSI_MASK | SPI1_USER_FWRITE_QIO_MASK | SPI1_USER_FWRITE_DIO_MASK
        | SPI1_USER_FWRITE_QUAD_MASK | SPI1_USER_FWRITE_DUAL_MASK);
    uint32_t control = SPI1_CTRL & ~(SPI1_CTRL_FREAD_QIO_MASK | SPI1_CTRL_FREAD_DIO_MASK | SPI1_CTRL_FREAD_QUAD_MASK
        | SPI1_CTRL_FREAD_DUAL_MASK);
    uint32_t user1 = 0;
    uint32_t user2 = 0;
    if (command_bits != 0)
    {
        user |= SPI1_USER_USR_COMMAND_MASK;
        user2 = SPI1_USER2_USR_COMMAND_BITLEN(command_bits - 1u) | SPI1_USER2_USR_COMMAND_VALUE(command);
    }

    if (address_bits != 0)
    {
        user |= SPI1_USER_USR_ADDR_MASK;
        user1 |= SPI1_USER1_USR_ADDR_BITLEN(address_bits - 1u);
    }

    if (dummy != 0)
    {
        user |= SPI1_USER_USR_DUMMY_MASK;
        user1 |= SPI1_USER1_USR_DUMMY_CYCLELEN(dummy - 1u);
    }

    if (out_bits != 0)
    {
        user |= SPI1_USER_USR_MOSI_MASK;
    }

    if (in_bits != 0)
    {
        user |= SPI1_USER_USR_MISO_MASK;
    }

    if (qpi)
    {
        user |= SPI1_USER_FWRITE_QIO_MASK;
        control |= SPI1_CTRL_FREAD_QIO_MASK;
    }

    SPI1_USER = user;
    SPI1_USER1 = user1;
    SPI1_USER2 = user2;
    SPI1_CTRL = control;
    SPI1_ADDR = address;
    SPI1_W0 = out;
    SPI1_MOSI_DLEN = out_bits != 0 ? SPI1_MOSI_DLEN_USR_MOSI_DBITLEN(out_bits - 1u) : 0u;
    SPI1_MISO_DLEN = in_bits != 0 ? SPI1_MISO_DLEN_USR_MISO_DBITLEN(in_bits - 1u) : 0u;

    // CS1, the PSRAM's, instead of CS0, the flash's
    SPI1_PIN = (SPI1_PIN & ~SPI1_PIN_CS1_DIS_MASK) | SPI1_PIN_CS0_DIS_MASK;
    while ((SPI0_EXT2 & SPI0_EXT2_ST_MASK) != 0)
    {
    }

    DPORT_HOST_INF_SEL |= LINK_SPI1;
    SPI1_CMD = SPI1_CMD_USR_MASK;
    while ((SPI1_CMD & SPI1_CMD_USR_MASK) != 0)
    {
    }

    DPORT_HOST_INF_SEL &= ~LINK_SPI1;
    SPI1_PIN = (SPI1_PIN | SPI1_PIN_CS1_DIS_MASK) & ~SPI1_PIN_CS0_DIS_MASK;
    return SPI1_W0;
}

// CS held one clock before and after a command (NORM), or not (DCLK: the two clocks of nothing do it), on SPI0 and SPI1
// (ESP-IDF's psram_set_cs_timing: SETUP_TIME and HOLD_TIME 0 at 40 MHz)
static void cs_timing(int delayed)
{
    if (delayed)
    {
        SPI1_USER &= ~(SPI1_USER_CS_HOLD_MASK | SPI1_USER_CS_SETUP_MASK);
        SPI0_USER &= ~(SPI0_USER_CS_HOLD_MASK | SPI0_USER_CS_SETUP_MASK);
    }
    else
    {
        SPI1_USER |= SPI1_USER_CS_HOLD_MASK | SPI1_USER_CS_SETUP_MASK;
        SPI1_CTRL2 &= ~(SPI1_CTRL2_HOLD_TIME_MASK | SPI1_CTRL2_SETUP_TIME_MASK);
        SPI0_USER |= SPI0_USER_CS_HOLD_MASK | SPI0_USER_CS_SETUP_MASK;
        SPI0_CTRL2 &= ~(SPI0_CTRL2_HOLD_TIME_MASK | SPI0_CTRL2_SETUP_TIME_MASK);
    }
}

// The pad's IO MUX function, its input on (the data lines are read too); its other bits (drive, pulls) as they were
static void select_pad(int pin, unsigned int function)
{
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    ESP32_IO_MUX(pad->iomux) = (ESP32_IO_MUX(pad->iomux) & ~IO_MUX_GPIO0_MCU_SEL_MASK) | IO_MUX_GPIO0_MCU_SEL(function)
        | IO_MUX_GPIO0_FUN_IE_MASK;
}

static void drive_pad(int pin, unsigned int strength)
{
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    ESP32_IO_MUX(pad->iomux) = (ESP32_IO_MUX(pad->iomux) & ~IO_MUX_GPIO0_FUN_DRV_MASK) | IO_MUX_GPIO0_FUN_DRV(strength);
}

// The PSRAM's size in bytes from its ID's EID byte (bits 7-5), or 0 for a size this runtime does not know
static uint32_t psram_size(uint32_t eid)
{
    if (eid == TRIAL_64MBIT)
    {
        return 8u << 20;
    }

    uint32_t size = (eid >> 5) & 7u;
    return size <= 2u ? (2u << 20) << size : 0u;
}

// Steps 1-7 (above), for a heap of heap_bytes from the window's start. Returns PSRAM_READY, or what stopped it, with the
// number its message says in *detail.
static unsigned int bring_up(uint32_t heap_bytes, uint32_t *detail)
{
    // 1. the chip
    uint32_t package = (EFUSE_BLK0_RDATA3 & EFUSE_BLK0_RDATA3_RD_CHIP_PACKAGE_MASK) >> EFUSE_BLK0_RDATA3_RD_CHIP_PACKAGE_POS;
    if ((EFUSE_BLK0_RDATA3 & EFUSE_BLK0_RDATA3_RD_CHIP_PACKAGE_4BIT_MASK) != 0
        || (package != PACKAGE_D0WDQ6 && package != PACKAGE_D0WDQ5))
    {
        *detail = package;
        return PSRAM_NOT_D0WD;
    }

    uint32_t flash_pins = EFUSE_BLK0_RDATA5 & (EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_CLK_MASK
        | EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_Q_MASK | EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_D_MASK
        | EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_CS0_MASK);
    if (flash_pins != 0)
    {
        *detail = flash_pins;
        return PSRAM_FLASH_PINS;
    }

    // 2. SPI1 and SPI0
    SPI0_EXT3 = SPI0_EXT3_INT_HOLD_ENA(1u);
    SPI1_SLAVE &= ~(SPI1_SLAVE_MODE_MASK | TRANS_DONE_INTERRUPT);
    SPI1_PIN &= ~SPI1_PIN_CK_IDLE_EDGE_MASK;
    SPI1_USER &= ~(SPI1_USER_CK_OUT_EDGE_MASK | SPI1_USER_DOUTDIN_MASK | SPI1_USER_USR_PREP_HOLD_MASK);
    SPI1_CTRL &= ~(SPI1_CTRL_WR_BIT_ORDER_MASK | SPI1_CTRL_RD_BIT_ORDER_MASK);
    SPI1_CLOCK = SPI1_CLOCK_CLK_EQU_SYSCLK_MASK;
    SPI0_CLOCK = SPI0_CLOCK_CLK_EQU_SYSCLK_MASK;
    SPI0_DATE &= ~SPLIT_CLOCKS;
    int delayed = 1;
    cs_timing(delayed);

    // 3. the pins: the clock through the two loops first
    esp32_connect_output(LOOP_A, SIGNAL_SPICLK);
    esp32_connect_input(LOOP_A, SIGNAL_LOOP_A);
    esp32_connect_output(LOOP_B, SIGNAL_LOOP_A);
    esp32_connect_input(LOOP_B, SIGNAL_LOOP_B);
    esp32_connect_output(PSRAM_CLK, SIGNAL_LOOP_B);
    drive_pad(FLASH_CLK, CLOCK_DRIVE);
    drive_pad(PSRAM_CLK, CLOCK_DRIVE);
    esp32_connect_output(FLASH_CS, SIGNAL_SPICS0);
    esp32_connect_output(PSRAM_CS, SIGNAL_SPICS1);
    esp32_connect_output(FLASH_Q, SIGNAL_SPIQ);
    esp32_connect_input(FLASH_Q, SIGNAL_SPIQ);
    esp32_connect_output(FLASH_D, SIGNAL_SPID);
    esp32_connect_input(FLASH_D, SIGNAL_SPID);
    esp32_connect_output(FLASH_HD, SIGNAL_SPIHD);
    esp32_connect_input(FLASH_HD, SIGNAL_SPIHD);
    esp32_connect_output(FLASH_WP, SIGNAL_SPIWP);
    esp32_connect_input(FLASH_WP, SIGNAL_SPIWP);
    select_pad(FLASH_CLK, IO_MUX_SPI);
    select_pad(FLASH_CS, ESP32_IO_MUX_GPIO);
    select_pad(PSRAM_CS, ESP32_IO_MUX_GPIO);
    select_pad(PSRAM_CLK, ESP32_IO_MUX_GPIO);
    select_pad(FLASH_Q, ESP32_IO_MUX_GPIO);
    select_pad(FLASH_D, ESP32_IO_MUX_GPIO);
    select_pad(FLASH_HD, ESP32_IO_MUX_GPIO);
    select_pad(FLASH_WP, ESP32_IO_MUX_GPIO);

    // 4. out of QPI (two clocks of nothing, the 0x00, then 0xF5), the ID (two clocks of nothing, then 0x9F as the
    // address's first byte, 24 bits of address 0)
    command(0, 0, 0, 0, 16, EXIT_QPI << 8, 0, 0, 1);
    uint32_t id = command(2, 0, 32, READ_ID << 24, 0, 0, MATRIX_WAIT, 32, 0);
    if (((id >> 8) & 0xffu) != KNOWN_GOOD_DIE)
    {
        id = command(2, 0, 32, READ_ID << 24, 0, 0, MATRIX_WAIT, 32, 0);
    }

    uint32_t eid = (id >> 16) & 0xffu;
    uint32_t size = psram_size(eid);
    if (((id >> 8) & 0xffu) != KNOWN_GOOD_DIE || size == 0)
    {
        // its first three bytes in the order they came (W0's byte 0 first)
        *detail = ((id & 0xffu) << 16) | (id & 0xff00u) | ((id >> 16) & 0xffu);
        return PSRAM_NO_ANSWER;
    }

    if (size < heap_bytes)
    {
        *detail = size;
        return PSRAM_TOO_SMALL;
    }

    if (eid != FIRST_32MBIT)
    {
        delayed = 0;
        esp32_connect_output(LOOP_A, ESP32_SIMPLE_GPIO_OUTPUT);
        esp32_connect_output(LOOP_B, ESP32_SIMPLE_GPIO_OUTPUT);
        esp32_connect_output(PSRAM_CLK, SIGNAL_SPICLK);
    }

    cs_timing(delayed);
    command(delayed ? 2u : 0u, 0, 8, ENTER_QPI << 24, 0, 0, 0, 0, 0);

    // 5. SPI0's commands for the cache
    SPI0_CACHE_SCTRL = (SPI0_CACHE_SCTRL & ~(SPI0_CACHE_SCTRL_USR_SRAM_DIO_MASK | SPI0_CACHE_SCTRL_SRAM_ADDR_BITLEN_MASK
        | SPI0_CACHE_SCTRL_SRAM_DUMMY_CYCLELEN_MASK)) | SPI0_CACHE_SCTRL_USR_SRAM_QIO_MASK
        | SPI0_CACHE_SCTRL_CACHE_SRAM_USR_RCMD_MASK | SPI0_CACHE_SCTRL_CACHE_SRAM_USR_WCMD_MASK
        | SPI0_CACHE_SCTRL_SRAM_ADDR_BITLEN(23u) | SPI0_CACHE_SCTRL_USR_RD_SRAM_DUMMY_MASK
        | SPI0_CACHE_SCTRL_SRAM_DUMMY_CYCLELEN(QUAD_READ_WAIT - 1u + MATRIX_WAIT);
    SPI0_SRAM_DRD_CMD = delayed
        ? SPI0_SRAM_DRD_CMD_CACHE_SRAM_USR_RD_CMD_BITLEN(15u) | SPI0_SRAM_DRD_CMD_CACHE_SRAM_USR_RD_CMD_VALUE(QUAD_READ << 8)
        : SPI0_SRAM_DRD_CMD_CACHE_SRAM_USR_RD_CMD_BITLEN(7u) | SPI0_SRAM_DRD_CMD_CACHE_SRAM_USR_RD_CMD_VALUE(QUAD_READ);
    SPI0_SRAM_DWR_CMD = delayed
        ? SPI0_SRAM_DWR_CMD_CACHE_SRAM_USR_WR_CMD_BITLEN(15u) | SPI0_SRAM_DWR_CMD_CACHE_SRAM_USR_WR_CMD_VALUE(QUAD_WRITE << 8)
        : SPI0_SRAM_DWR_CMD_CACHE_SRAM_USR_WR_CMD_BITLEN(7u) | SPI0_SRAM_DWR_CMD_CACHE_SRAM_USR_WR_CMD_VALUE(QUAD_WRITE);
    SPI0_PIN &= ~SPI0_PIN_CS1_DIS_MASK;

    // 6. the PRO CPU's cache: off once idle, the window's entries, its modes, flushed, on
    if ((DPORT_PRO_CACHE_CTRL & DPORT_PRO_CACHE_CTRL_PRO_CACHE_ENABLE_MASK) != 0)
    {
        while (((DPORT_PRO_DCACHE_DBUG0 & DPORT_PRO_DCACHE_DBUG0_PRO_CACHE_STATE_MASK)
            >> DPORT_PRO_DCACHE_DBUG0_PRO_CACHE_STATE_POS) != 1u)
        {
        }

        DPORT_PRO_CACHE_CTRL &= ~DPORT_PRO_CACHE_CTRL_PRO_CACHE_ENABLE_MASK;
    }

    uint32_t pages = (heap_bytes + PAGE - 1u) / PAGE;
    for (uint32_t page = 0; page < PAGES; page++)
    {
        MMU_ENTRY(page) = page < pages ? page : MMU_INVALID;
    }

    DPORT_PRO_CACHE_CTRL &= ~(DPORT_PRO_CACHE_CTRL_PRO_DRAM_HL_MASK | DPORT_PRO_CACHE_CTRL_PRO_DRAM_SPLIT_MASK);
    DPORT_PRO_CACHE_CTRL1 &= ~(DPORT_PRO_CACHE_CTRL1_PRO_CACHE_MASK_DRAM1_MASK | DPORT_PRO_CACHE_CTRL1_PRO_CACHE_MASK_OPSDRAM_MASK
        | DPORT_PRO_CACHE_CTRL1_PRO_CMMU_SRAM_PAGE_MODE_MASK);
    DPORT_PRO_CACHE_CTRL &= ~DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_ENA_MASK;
    DPORT_PRO_CACHE_CTRL |= DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_ENA_MASK;
    while ((DPORT_PRO_CACHE_CTRL & DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_DONE_MASK) == 0)
    {
    }

    DPORT_PRO_CACHE_CTRL &= ~DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_ENA_MASK;
#if __has_include("chipsharp_code_in_flash.h")
    // a program whose code runs from the flash: SPI0's dummy cycles for its flash reads at the 40 MHz of step 2
    // (esp32_flash.c), before the cache reads the flash again
    esp32_flash_timing();
#endif
    DPORT_PRO_CACHE_CTRL |= DPORT_PRO_CACHE_CTRL_PRO_CACHE_ENABLE_MASK;

    // 7. four words 16 KB apart, through the PSRAM and back
    volatile uint32_t *window = (volatile uint32_t *)WINDOW;
    for (uint32_t i = 0; i < 4u; i++)
    {
        window[i * 4096u] = 0x5aa5c33cu ^ (i * 0x01010101u);
    }

    for (uint32_t i = 0; i < 4u; i++)
    {
        if (window[i * 4096u] != (0x5aa5c33cu ^ (i * 0x01010101u)))
        {
            *detail = WINDOW + i * 0x4000u;
            return PSRAM_NOT_KEPT;
        }
    }

    return PSRAM_READY;
}

#if __has_include("chipsharp_heap_optional.h")
// A board whose module may have no PSRAM (the ESP32-DevKitC: a WROOM-32 has none, a WROVER 4 or 8 MB on GPIO16 and 17):
// its "link.heap" lists the PSRAM after DRAM, Esp32Runtime adds chipsharp_heap_optional.h, and the heap (chipsharp_heap.c)
// calls this for that region, start to end, in the window. The PSRAM joins the heap when it answers, as much of it as
// the region takes (a 2 MB one, its ID's size less than the region: the bring-up again for that size); else the heap is
// DRAM alone, without an error. Before the bring-up:
//   - the chip's revision (ESP-IDF's efuse_hal_get_major_chip_version: eFuse CHIP_VER_REV1, CHIP_VER_REV2 and
//     APB_CTRL_DATE's bit 31, all three set for revision 3): revisions 0 to 2 have the PSRAM cache bug, which only code
//     built with -mfix-esp32-psram-cache-issue keeps clear of. A board that builds without it (the DevKitC: every image
//     of it would change) takes the PSRAM on revision 3 alone (the ESP32-D0WD-V3 of the WROVER-E): CHIPSHARP_PSRAM_ANY_REVISION
//     0 in the header; 1 when the board builds with the fix;
//   - every register the bring-up changes before it knows (SPI0's and SPI1's, the GPIO matrix's selections and enables,
//     the IO MUX of the flash's pins and of GPIO16 and 17, the PRO CPU's cache): kept, and put back as they were when no
//     PSRAM joins, so that the flash is on its own pins again for the ROM's flash functions and GPIO16 and 17 are free.
// chipsharp_psram_joined says which, for the flash storage (espressif_storage.c), which then switches the cache off
// around the ROM's calls only when the PSRAM is in the heap.
#include "chipsharp_heap_optional.h"

volatile unsigned char chipsharp_psram_joined;

// the PSRAM's place in "link.heap", for the heap (chipsharp_heap.c)
const unsigned char chipsharp_heap_optional_region = CHIPSHARP_HEAP_OPTIONAL;

// the registers kept, and their values
static volatile uint32_t *kept_at[56];
static uint32_t kept[56];
static unsigned int kept_count;

static void keep(volatile uint32_t *reg)
{
    kept_at[kept_count] = reg;
    kept[kept_count] = *reg;
    kept_count++;
}

static void keep_pad(int pin)
{
    keep(&ESP32_IO_MUX(chipsharp_esp32_pad(pin)->iomux));
}

static void keep_all(void)
{
    static const unsigned char outputs[] = {FLASH_Q, FLASH_D, FLASH_HD, FLASH_WP, FLASH_CS, PSRAM_CS, PSRAM_CLK, LOOP_A,
        LOOP_B};
    static const unsigned char inputs[] = {SIGNAL_SPIQ, SIGNAL_SPID, SIGNAL_SPIHD, SIGNAL_SPIWP, SIGNAL_LOOP_A,
        SIGNAL_LOOP_B};
    static const unsigned char pads[] = {FLASH_CLK, FLASH_Q, FLASH_D, FLASH_HD, FLASH_WP, FLASH_CS, PSRAM_CS, PSRAM_CLK};
    kept_count = 0;
    keep(&SPI0_EXT3);
    keep(&SPI0_CLOCK);
    keep(&SPI0_DATE);
    keep(&SPI0_USER);
    // the flash reads' dummy cycles, which a program whose code runs from the flash has set again for 40 MHz once the
    // bring-up got as far as the cache (esp32_flash_timing) before its PSRAM did not keep what was written
    keep(&SPI0_USER1);
    keep(&SPI0_CTRL2);
    keep(&SPI0_PIN);
    keep(&SPI0_CACHE_SCTRL);
    keep(&SPI0_SRAM_DRD_CMD);
    keep(&SPI0_SRAM_DWR_CMD);
    keep(&SPI1_SLAVE);
    keep(&SPI1_PIN);
    keep(&SPI1_USER);
    keep(&SPI1_USER1);
    keep(&SPI1_USER2);
    keep(&SPI1_CTRL);
    keep(&SPI1_CTRL2);
    keep(&SPI1_CLOCK);
    keep(&SPI1_ADDR);
    keep(&SPI1_W0);
    keep(&SPI1_MOSI_DLEN);
    keep(&SPI1_MISO_DLEN);
    keep(&GPIO_ENABLE);
    for (unsigned int i = 0; i < sizeof outputs; i++)
    {
        keep(&ESP32_GPIO_OUT_SEL(outputs[i]));
    }

    for (unsigned int i = 0; i < sizeof inputs; i++)
    {
        keep(&ESP32_IN_SEL(inputs[i]));
    }

    for (unsigned int i = 0; i < sizeof pads; i++)
    {
        keep_pad(pads[i]);
    }

    keep(&DPORT_PRO_CACHE_CTRL1);
    keep(&DPORT_PRO_CACHE_CTRL);
}

// Every register kept back as it was, the last kept first (the cache's), the cache idle first if the bring-up had it on
static void put_back(void)
{
    if ((DPORT_PRO_CACHE_CTRL & DPORT_PRO_CACHE_CTRL_PRO_CACHE_ENABLE_MASK) != 0)
    {
        while (((DPORT_PRO_DCACHE_DBUG0 & DPORT_PRO_DCACHE_DBUG0_PRO_CACHE_STATE_MASK)
            >> DPORT_PRO_DCACHE_DBUG0_PRO_CACHE_STATE_POS) != 1u)
        {
        }
    }

    for (unsigned int i = kept_count; i-- > 0;)
    {
        *kept_at[i] = kept[i];
    }
}

#if !CHIPSHARP_PSRAM_ANY_REVISION
// The chip's major revision: 0 to 3 (efuse_hal_get_major_chip_version; any other combination 0)
static unsigned int revision(void)
{
    unsigned int bits = ((EFUSE_BLK0_RDATA3 & EFUSE_BLK0_RDATA3_RD_CHIP_VER_REV1_MASK) != 0 ? 1u : 0u)
        | ((EFUSE_BLK0_RDATA5 & EFUSE_BLK0_RDATA5_RD_CHIP_VER_REV2_MASK) != 0 ? 2u : 0u)
        | ((APB_CTRL_DATE >> 31) != 0 ? 4u : 0u);
    return bits == 7u ? 3u : bits == 3u ? 2u : bits == 1u ? 1u : 0u;
}
#endif

char *chipsharp_heap_optional(char *start, char *end)
{
#if !CHIPSHARP_PSRAM_ANY_REVISION
    if (revision() < 3u)
    {
        return start;
    }
#endif

    uint32_t bytes = (uint32_t)(end - start);
    uint32_t detail = 0;
    unsigned int ps = esp32_interrupts_off();
    keep_all();
    unsigned int outcome = bring_up(bytes, &detail);
    if (outcome == PSRAM_TOO_SMALL)
    {
        bytes = detail;
        outcome = bring_up(bytes, &detail);
    }

    if (outcome != PSRAM_READY)
    {
        put_back();
    }

    esp32_interrupts_back(ps);
    chipsharp_psram_joined = outcome == PSRAM_READY;
    return outcome == PSRAM_READY ? start + bytes : start;
}
#else
// Stops the program with a fatal error: before, number (in hex with digits digits, else in decimal), after, on one line
// (chipsharp_fatal: the console, then the failure stop)
__attribute__((noreturn)) static void fail(const char *before, uint32_t number, unsigned int digits, const char *after)
{
    char line[320];
    unsigned int count = 0;
    while (*before != 0 && count < 200u)
    {
        line[count++] = *before++;
    }

    if (digits != 0)
    {
        line[count++] = '0';
        line[count++] = 'x';
        for (unsigned int shift = 4u * digits; shift != 0; shift -= 4u)
        {
            line[count++] = "0123456789abcdef"[(number >> (shift - 4u)) & 15u];
        }
    }
    else
    {
        char decimal[10];
        unsigned int length = 0;
        do
        {
            decimal[length++] = (char)('0' + number % 10u);
            number /= 10u;
        } while (number != 0);

        while (length != 0)
        {
            line[count++] = decimal[--length];
        }
    }

    while (*after != 0 && count < sizeof line - 1u)
    {
        line[count++] = *after++;
    }

    line[count] = 0;
    chipsharp_fatal(line);
}

void chipsharp_heap_memory(char **start, char **end)
{
    uint32_t heap_bytes = (uint32_t)(__chipsharp_heap_end - (char *)WINDOW);
    uint32_t detail = 0;
    unsigned int ps = esp32_interrupts_off();
    unsigned int outcome = bring_up(heap_bytes, &detail);
    esp32_interrupts_back(ps);
    switch (outcome)
    {
    case PSRAM_NOT_D0WD:
        fail("Fatal error. The heap is in the board's PSRAM, but this ESP32 is not an ESP32-D0WD (eFuse CHIP_PACKAGE ",
            detail, 0, "): the runtime knows the D0WD's PSRAM pins alone, CS on GPIO16 and CLK on GPIO17.");
    case PSRAM_FLASH_PINS:
        fail("Fatal error. The heap is in the board's PSRAM, but the flash is not on the chip's own pins (eFuse "
            "SPI_PAD_CONFIG ", detail, 5, "), whose data lines (GPIO 7-10) the PSRAM shares.");
    case PSRAM_NO_ANSWER:
        fail("Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: its ID read ", detail, 6,
            " (a PSRAM's is its maker, 0x5d, then its size). Is there one, CS on GPIO16 and CLK on GPIO17?");
    case PSRAM_TOO_SMALL:
        fail("Fatal error. The board's heap needs more PSRAM than there is: the PSRAM has ", detail >> 20, 0,
            " MB.");
    case PSRAM_NOT_KEPT:
        fail("Fatal error. The board's PSRAM answered, but did not keep what was written at ", detail, 8,
            ": the heap cannot be there.");
    default:
        break;
    }

    *start = __chipsharp_heap_start;
    *end = __chipsharp_heap_end;
}
#endif
