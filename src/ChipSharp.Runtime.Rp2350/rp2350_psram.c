// ChipSharp runtime for the Raspberry Pi RP2350: the heap in the board's PSRAM on the QMI's chip select 1 (the Pimoroni
// Pico Plus 2's 8 MB APS6404L, CS1 on GPIO47), for a board whose "link.heap" starts with a memory region at 0x11000000,
// window 1 of the QMI in the cached XIP mirror (datasheet 12.14.1: "chip select 1, which is available as an alternate
// GPIO function, starts from 0x11000000"). Rp2350Runtime adds this file and rp2350_psram.h to such a board's programs
// that use the heap; no other board's program has them, and a program that makes no object never brings the PSRAM up.
//
//   chipsharp_heap_memory   brings the PSRAM up (below), then gives the linker script's first heap region
//                           (__chipsharp_heap_start to _end, in the window). It takes the place of the ARMv7-M base's,
//                           which gives the region alone: armv7m_heap.c leaves its own out of a build that has
//                           armv7m_heap_memory.h, which Rp2350Runtime adds with this file. chipsharp_heap_initialize calls
//                           it first thing in a program that makes objects, after chipsharp_chip_init has put clk_sys at
//                           150 MHz. The garbage collector's mark stack and bitmaps, and the objects that do not fit in the
//                           heap's second region (SRAM), are then in the PSRAM; the static fields and the stack stay in SRAM.
//
// Sources: the RP2350 datasheet (build f6dffdf503a8: 12.14, the QMI, its direct mode 12.14.5 and its registers 12.14.6,
// Tables 1403, 1404, 1411-1415; 4.4 and 4.4.1, the XIP windows and the cache; 9.4 Table 677, GPIO47's function 9, QMI
// CS1n), AP Memory's APS6404L-3SQR datasheet (Rev. 2.3, 30 April 2020: 7 the power-up and its reset, 8.2 the 1 KB page,
// 8.5 the commands, 10.4 the read ID, 14.6 Table 10 the timing), and the steps and timing of the implementations that
// run this PSRAM on these boards, taken again here (none of their code): MicroPython v1.27.0's ports/rp2/rp2_psram.c
// (psram_detect lines 40-108, psram_init lines 110-196, the timing lines 136-163), CircuitPython 10.0.0's
// ports/raspberrypi/supervisor/port.c (setup_psram lines 110-248: the reset before QPI, lines 175-192; the check
// through the uncached window, lines 240-247). pico-sdk 2.2.0 has no PSRAM driver.
//
// The PSRAM's commands (APS6404L 8.5): 0xF5 exit QPI (sent on four lines), 0x66 and 0x99 reset enable and reset, 0x9F
// read ID (SPI only, 33 MHz at most: after its 24 address bits the maker, 0x0D for AP Memory, the "known good die" byte,
// 0x5D for a good one, then the EID, whose bits 7-5 are the size: 0 16 Mbit, 1 32 Mbit, 2 64 Mbit), 0x35 enter QPI (SPI
// only); in QPI 0xEB, quad read, 6 wait cycles, and 0x38, quad write.
//
// The bring-up, with the interrupts masked (a few hundred microseconds), from RAM (section .data, which the start-up copies
// there: while the QMI is in direct mode "the XIP window becomes inaccessible. Attempting to access it generates a bus
// fault", datasheet 12.14.5, and the program runs from flash):
//   1. GPIO47: its pad's input on and output not disabled, its pulls off (the board pulls CS up with 100k, R12), function
//      9, QMI CS1n, then its isolation off (rp2350_select_function, as pico-sdk's gpio_set_function).
//   2. Direct mode: DIRECT_CSR's EN, the clock clk_sys / 30 (5 MHz, under the read ID's 33 MHz), and BUSY awaited (a
//      memory-mapped transfer still in its cooldown finishes first, Table 1403). Each command is a frame of its own, CS1
//      asserted by ASSERT_CS1N around it, the frames apart by more than tCPH (18 ns).
//   3. 0xF5 on four lines, should the PSRAM still be in QPI (a reset of the chip does not reset it); then 0x66, 0x99, the
//      reset the APS6404L's power-up asks for (its 7: "150us and user-issued RESET Operation ... to complete its self-
//      initialization"), which leaves it in SPI mode; then 50 ns (tRST) and more.
//   4. Its ID: 0x9F, three bytes of address, then the maker, KGD and EID, one byte a push and a pop (the RX FIFO stalls
//      the interface when full, 12.14.5). Not AP Memory's 0x0D and 0x5D, a size it does not know, or less than the heap
//      needs of it: direct mode off, and the program stops with a fatal error that says what the ID read (below).
//   5. 0x35: QPI.
//   6. Window 1 (M1_TIMING, Table 1411), from clk_sys at 150 MHz (6.67 ns a cycle) and the APS6404L's Table 10:
//        CLKDIV 2        SCK 75 MHz: the first divisor at or under 84 MHz, the APS6404L's lowest limit (linear bursts
//                        across a page; 109 MHz at 3.3 V, 133 MHz at 3.0 V for 32-byte wrapped ones), as MicroPython's
//                        divisor is at 150 MHz (its 133 MHz limit, also 2)
//        RXDELAY 2       the sample one clk_sys cycle after SCK's rising edge (in half cycles; MicroPython's RXDELAY =
//                        CLKDIV): data launched at SCK's falling edge (6.67 ns) arrives at most 2.5 + 5.5 + 1.5 ns later
//                        (datasheet Table 1401, QSPI output and input; APS6404L tACLK 5.5 ns), 16.2 ns after the rising
//                        edge, and holds past the next falling edge (20 ns, plus tKOH 1.5 ns): sampled at 13.3 + 6.7 = 20 ns
//        MAX_SELECT 17   CS1 low for 17 x 64 cycles at most, 7.25 us, plus the transfer under way when it is reached
//                        (Table 1411: "this additional time must be accounted for"; at most a 0xEB read of one cache line,
//                        2 + 6 + 6 + 16 SCK, 60 cycles, 0.4 us): 7.7 us, under tCEM's 8 us (standard grade) in which the
//                        PSRAM must be deselected to refresh. MicroPython's 18 leaves that transfer out (8.08 us)
//        MIN_DESELECT 2  CS1 high for half an SCK (1 cycle) plus 2 cycles, 20 ns, over tCPH's 18 ns (MicroPython's
//                        formula: ceil(18 ns / 6.67 ns) - ceil(CLKDIV / 2))
//        PAGEBREAK 1024  no burst crosses the PSRAM's 1 KB page (APS6404L 8.2)
//        COOLDOWN 1      CS1 kept low for 64 cycles after a transfer, so a sequential one chains on (12.14.2.1)
//      and its formats (Tables 1412-1415): reads 0xEB, prefix, address, dummy and data all on four lines, 24 dummy bits
//      (6 cycles); writes 0x38 on four lines, no dummy.
//   7. Direct mode off, and XIP_CTRL's WRITABLE_M1: writes to window 1 allowed (Table 1414).
//   8. A check that the PSRAM keeps what is written: three words, at the start, the middle and the end of its size,
//      written and read back through the uncached mirror (0x15000000, datasheet 4.4.1: "0x14... : Uncached XIP access"),
//      so each one goes to the PSRAM and back, and a smaller PSRAM that showed one size too many would read the middle's
//      for the start's. A difference: the program stops, saying where.
//
// Cached, not uncached: the heap is the cached window, 0x11000000. The XIP cache (16 KB, two ways, 8-byte lines, 1-cycle
// hits, write-back: 4.4.1, 4.4.1.2) keeps recent objects on the chip; uncached, every load and store would be a QSPI
// transfer of its own (a word: 2 + 6 + 6 + 8 SCK, about 0.3 us). The cache is shared with the program's code in flash,
// which both slow down a little. No DMA in ChipSharp: nothing else reads the PSRAM behind the cache. A flash write
// (Storage) must clean the cache first and keep window 1 (rp2350_psram.h, rp2350_storage.c).
//
// No PSRAM: the program stops (step 4), as on the ESP32-CAM, rather than running with SRAM's 480 KB alone: the link put
// the collector's marks and all but 480 KB of the heap in the PSRAM, and a heap a twentieth of what the board says would
// fail later, anywhere, as OutOfMemory. Not done: the PSRAM's other speeds (clk_sys is 150 MHz), the 16-bit DTR or wrapped
// bursts, the APS6404L's extended grade (tCEM 4 us), the B's GPIO 30-47 for programs.

#include "rp2350_psram.h"

extern char __chipsharp_heap_start[];
extern char __chipsharp_heap_end[];

// armv7m_console_failures.c: a fatal error's whole line on the console, then the failure stop
__attribute__((noreturn)) void chipsharp_fatal(const char *message);

// The PSRAM's chip select: GPIO47's function 9, QMI CS1n (datasheet 9.4, Table 677; pico-sdk's io_bank0.h
// IO_BANK0_GPIO47_CTRL_FUNCSEL_VALUE_XIP_SS_N_1), its registers where rp2350_chip.h's pin formulas put them
#define PSRAM_CS 47
#define FUNCTION_QMI_CS1 9u
_Static_assert(IO_BANK0_GPIO_CTRL(PSRAM_CS) == IO_BANK0_GPIO47_CTRL, "GPIO47's CTRL");
_Static_assert(PADS_BANK0_GPIO(PSRAM_CS) == PADS_BANK0_GPIO47, "GPIO47's pad");

// Window 1, cached and uncached (datasheet 4.4.1, 12.14.1)
#define WINDOW 0x11000000u
#define UNCACHED 0x15000000u

// The PSRAM's commands and answers (APS6404L 8.5, 10.4)
#define EXIT_QPI 0xf5u
#define RESET_ENABLE 0x66u
#define RESET 0x99u
#define READ_ID 0x9fu
#define ENTER_QPI 0x35u
#define QUAD_READ 0xebu
#define QUAD_WRITE 0x38u
#define QUAD_READ_WAIT 6u
#define AP_MEMORY 0x0du
#define KNOWN_GOOD_DIE 0x5du
#define TRIAL_64MBIT 0x26u // MicroPython's and ESP-IDF's 64 Mbit EID whose size bits say 32 Mbit

// Direct mode's clock divisor: 150 MHz / 30, 5 MHz
#define DIRECT_DIVISOR 30u

// Window 1's timing (step 6), from clk_sys and the APS6404L's limits
#define SYS_MHZ (RP2350_CLK_SYS_HZ / 1000000u)
#define SCK_MAX_HZ 84000000u
#define CLKDIV ((RP2350_CLK_SYS_HZ + SCK_MAX_HZ - 1u) / SCK_MAX_HZ)
#define RXDELAY CLKDIV
#define CEM_CYCLES (8u * SYS_MHZ)        // tCEM, 8 us
#define LONGEST_TRANSFER_SCK 32u         // a cache line's 0xEB read, 30 SCK, and the last half SCK and hold, rounded up
#define MAX_SELECT ((CEM_CYCLES - LONGEST_TRANSFER_SCK * CLKDIV) / 64u)
#define CPH_CYCLES ((18u * SYS_MHZ + 999u) / 1000u) // tCPH, 18 ns, rounded up to cycles
#define MIN_DESELECT (CPH_CYCLES - (CLKDIV + 1u) / 2u)
#define COOLDOWN 1u
#define PAGEBREAK_1024 2u
#define M1_TIMING_VALUE ((COOLDOWN << 30) | (PAGEBREAK_1024 << 28) | (MAX_SELECT << 17) | (MIN_DESELECT << 12) \
    | (RXDELAY << 8) | CLKDIV)
_Static_assert(M1_TIMING_VALUE == 0x60222202u, "window 1 at 150 MHz: CLKDIV 2, RXDELAY 2, MIN_DESELECT 2, MAX_SELECT 17, "
    "PAGEBREAK 1024, COOLDOWN 1");

// Window 1's formats: every phase quad (width 2: the prefix's bits 1:0, the address's 3:2, the suffix's 5:4, the
// dummy's 7:6, the data's 9:8), an 8-bit prefix (PREFIX_LEN, bit 12), and for reads 24 dummy bits (DUMMY_LEN 6, bits
// 18:16), 6 cycles on four lines
#define QUAD_PHASES (2u | (2u << 2) | (2u << 4) | (2u << 6) | (2u << 8) | (1u << 12))
#define M1_RFMT_VALUE (QUAD_PHASES | (QUAD_READ_WAIT << 16))
#define M1_WFMT_VALUE QUAD_PHASES

// What stopped the bring-up, and the number its message says
enum
{
    PSRAM_READY,
    PSRAM_NO_ANSWER,
    PSRAM_TOO_SMALL,
    PSRAM_NOT_KEPT,
};

// A short wait from RAM: at least 100 ns at 150 MHz (tCPH 18 ns between frames, tRST 50 ns after the reset)
#define PAUSE()                                       \
    do                                                \
    {                                                 \
        for (unsigned int pause = 0; pause < 16u; pause++) \
        {                                             \
            __asm__ volatile("nop");                  \
        }                                             \
    } while (0)

// Until the direct interface has sent what it was given
#define WAIT_IDLE()                                              \
    do                                                           \
    {                                                            \
        while ((REG(QMI_DIRECT_CSR) & QMI_DIRECT_BUSY) != 0)     \
        {                                                        \
        }                                                        \
    } while (0)

// One command alone in its frame, nothing read back: CS1 asserted, the byte sent (on four lines when tx says), CS1
// released
#define COMMAND(tx)                                              \
    do                                                           \
    {                                                            \
        REG(QMI_DIRECT_CSR) |= QMI_DIRECT_ASSERT_CS1N;           \
        REG(QMI_DIRECT_TX) = QMI_TX_NOPUSH | (tx);               \
        WAIT_IDLE();                                             \
        REG(QMI_DIRECT_CSR) &= ~QMI_DIRECT_ASSERT_CS1N;          \
        PAUSE();                                                 \
    } while (0)

// Steps 2-8 (above), for heap_bytes of the window. Returns PSRAM_READY, or what stopped it with the number its message
// says in *detail. In RAM, and all it does is inline: no XIP access while direct mode is on.
__attribute__((noinline, section(".data.chipsharp_psram"))) static unsigned int bring_up(u32 heap_bytes, u32 *detail)
{
    // 2. direct mode
    REG(QMI_DIRECT_CSR) = QMI_DIRECT_CLKDIV(DIRECT_DIVISOR) | QMI_DIRECT_EN;
    WAIT_IDLE();

    // 3. out of QPI, then the reset
    COMMAND(QMI_TX_OE | QMI_TX_QUAD | EXIT_QPI);
    COMMAND(RESET_ENABLE);
    COMMAND(RESET);

    // 4. the ID: 0x9F, the address's three bytes, then the maker, KGD and EID
    u32 id = 0;
    REG(QMI_DIRECT_CSR) |= QMI_DIRECT_ASSERT_CS1N;
    for (u32 i = 0; i < 7u; i++)
    {
        REG(QMI_DIRECT_TX) = i == 0 ? READ_ID : 0xffu;
        while ((REG(QMI_DIRECT_CSR) & QMI_DIRECT_TXEMPTY) == 0)
        {
        }

        WAIT_IDLE();
        u32 answer = REG(QMI_DIRECT_RX) & 0xffu;
        if (i >= 4u)
        {
            id = (id << 8) | answer;
        }
    }

    REG(QMI_DIRECT_CSR) &= ~QMI_DIRECT_ASSERT_CS1N;
    PAUSE();

    u32 eid = id & 0xffu;
    u32 size = eid == TRIAL_64MBIT ? 8u << 20 : ((eid >> 5) & 7u) <= 2u ? (2u << 20) << ((eid >> 5) & 7u) : 0u;
    if ((id >> 16) != AP_MEMORY || ((id >> 8) & 0xffu) != KNOWN_GOOD_DIE || size == 0)
    {
        REG(QMI_DIRECT_CSR) = 0;
        *detail = id;
        return PSRAM_NO_ANSWER;
    }

    if (size < heap_bytes)
    {
        REG(QMI_DIRECT_CSR) = 0;
        *detail = size;
        return PSRAM_TOO_SMALL;
    }

    // 5. QPI
    COMMAND(ENTER_QPI);

    // 6. window 1: its timing, and its read and write formats
    REG(QMI_M1_TIMING) = M1_TIMING_VALUE;
    REG(QMI_M1_RFMT) = M1_RFMT_VALUE;
    REG(QMI_M1_RCMD) = QUAD_READ;
    REG(QMI_M1_WFMT) = M1_WFMT_VALUE;
    REG(QMI_M1_WCMD) = QUAD_WRITE;

    // 7. direct mode off; window 1 writable
    REG(QMI_DIRECT_CSR) = 0;
    REG(XIP_CTRL_CTRL + ALIAS_SET) = XIP_CTRL_WRITABLE_M1;

    // 8. three words through the uncached window: the start, the middle and the end of the PSRAM
    volatile u32 *uncached = (volatile u32 *)UNCACHED;
    u32 at[3] = { 0u, size / 8u, size / 4u - 1u };
    for (u32 i = 0; i < 3u; i++)
    {
        uncached[at[i]] = 0x5aa5c33cu ^ (i * 0x01010101u);
    }

    for (u32 i = 0; i < 3u; i++)
    {
        if (uncached[at[i]] != (0x5aa5c33cu ^ (i * 0x01010101u)))
        {
            *detail = UNCACHED + 4u * at[i];
            return PSRAM_NOT_KEPT;
        }
    }

    return PSRAM_READY;
}

// Stops the program with a fatal error: before, number (in hex with digits digits, else in decimal), after, on one line
// (chipsharp_fatal: the console, then the failure stop)
__attribute__((noreturn)) static void fail(const char *before, u32 number, unsigned int digits, const char *after)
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
    // 1. GPIO47, the QMI's CS1: no pulls (the board's own pull-up), then the function
    REG(PADS_BANK0_GPIO47 + ALIAS_CLEAR) = PAD_PULL_DOWN | PAD_PULL_UP;
    rp2350_select_function(PSRAM_CS, FUNCTION_QMI_CS1);

    // 2-8, from RAM (called through a pointer: RAM is beyond a BL's reach from flash), the interrupts masked (every
    // handler is in flash)
    unsigned int (*volatile up)(u32, u32 *) = bring_up;
    u32 heap_bytes = (u32)(__chipsharp_heap_end - (char *)WINDOW);
    u32 detail = 0;
    u32 primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask)::"memory");
    unsigned int outcome = up(heap_bytes, &detail);
    __asm__ volatile("dsb\n\tisb\n\tmsr primask, %0" ::"r"(primask) : "memory");
    if (outcome == PSRAM_NO_ANSWER)
    {
        fail("Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: its ID read ", detail, 6,
            " (an APS6404L's is 0x0d, 0x5d, then its size). Is there one, its CS on GPIO47?");
    }

    if (outcome == PSRAM_TOO_SMALL)
    {
        fail("Fatal error. The board's heap needs more PSRAM than there is: the PSRAM has ", detail >> 20, 0, " MB.");
    }

    if (outcome == PSRAM_NOT_KEPT)
    {
        fail("Fatal error. The board's PSRAM answered, but did not keep what was written at ", detail, 8,
            ": the heap cannot be there.");
    }

    *start = __chipsharp_heap_start;
    *end = __chipsharp_heap_end;
}
