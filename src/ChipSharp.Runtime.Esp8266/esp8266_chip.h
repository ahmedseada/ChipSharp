// ChipSharp runtime for the Espressif ESP8266: what the runtime's files share, the chip's registers (by hand: Espressif
// publishes no SVD of the ESP8266, so these are the SDKs' headers', each named), the CPU interrupts it uses, the count of
// time, and the helpers every file uses. Only the runtime's own files include it.
//
// Sources: the ESP8266 RTOS SDK (github.com/espressif/ESP8266_RTOS_SDK, components/esp8266/include/esp8266):
// eagle_soc.h (the WDT, DPORT's EDGE_INT_ENABLE and CTL registers, the RTC's GPIO16 registers), gpio_register.h and
// gpio_struct.h (GPIO), pin_mux_register.h (the IO MUX), uart_register.h (UART0), timer_register.h and timer_struct.h
// (FRC1), include/rom/ets_sys.h (the CPU interrupts' numbers); the NONOS SDK's include/ets_sys.h has the same numbers.
// The core's registers (CCOUNT, CCOMPARE0, INTENABLE, INTCLEAR, PS) are the Xtensa ISA's, its interrupts QEMU's
// core-lx106/core-isa.h's.

#ifndef ESP8266_CHIP_H
#define ESP8266_CHIP_H

#include "chipsharp_hardware.h"

typedef __UINT32_TYPE__ uint32_t;

#define ESP8266_REG(address) (*(volatile uint32_t *)(address))

// ---- The clock --------------------------------------------------------------------------------------------------
//
// The CPU and the bus run at twice the 26 MHz crystal, as the ROM leaves them (targets/chip/esp8266.json: the board's
// "clockHz", 52000000, which Esp8266Runtime.CheckClock holds the build to). CCOUNT counts the CPU's cycles.
#define ESP8266_CPU_HZ 52000000u
#define ESP8266_TICKS_PER_MICROSECOND 52u

// ---- CPU interrupts (rom/ets_sys.h: ETS_GPIO_INUM 4, ETS_UART_INUM 5, ETS_FRC_TIMER1_INUM 9; core-isa.h: 6 is CCOMPARE0's)
//
// Every one is level 1. 10, 11 and 12 are edge lines the runtime never enables: the events' entries ("interrupts" in
// targets/chip/esp8266.json), which the runtime's own handlers below call.
#define ESP8266_CPU_GPIO 4u
#define ESP8266_CPU_UART 5u
#define ESP8266_CPU_CLOCK 6u
#define ESP8266_CPU_FRC1 9u

// ---- The watchdog (eagle_soc.h: PERIPHS_WDT_BASEADDR 0x60000900, WDT_CTL_ADDRESS 0, WDT_CTL_EN_MASK 1) ------------
#define ESP8266_WDT_CTL ESP8266_REG(0x60000900u)

// ---- DPORT (eagle_soc.h) ------------------------------------------------------------------------------------------
// EDGE_INT_ENABLE_REG: bit 1 lets FRC1's interrupt through to CPU interrupt 9 (TM1_EDGE_INT_ENABLE)
#define ESP8266_EDGE_INT_ENABLE ESP8266_REG(0x3ff00004u)
#define ESP8266_EDGE_INT_FRC1 (1u << 1)

// ---- GPIO (gpio_register.h: PERIPHS_GPIO_BASEADDR 0x60000300) -------------------------------------------------------
#define ESP8266_GPIO_OUT ESP8266_REG(0x60000300u)
#define ESP8266_GPIO_OUT_W1TS ESP8266_REG(0x60000304u)
#define ESP8266_GPIO_OUT_W1TC ESP8266_REG(0x60000308u)
#define ESP8266_GPIO_ENABLE ESP8266_REG(0x6000030cu)
#define ESP8266_GPIO_ENABLE_W1TS ESP8266_REG(0x60000310u)
#define ESP8266_GPIO_ENABLE_W1TC ESP8266_REG(0x60000314u)
#define ESP8266_GPIO_IN ESP8266_REG(0x60000318u)
#define ESP8266_GPIO_STATUS ESP8266_REG(0x6000031cu)
#define ESP8266_GPIO_STATUS_W1TC ESP8266_REG(0x60000324u)
// GPIO_PINn (GPIO_PIN0_ADDRESS 0x28): SOURCE bit 0 (0 the GPIO's data), PAD_DRIVER bit 2 (1 open drain), INT_TYPE bits
// 7-9 (gpio_struct.h; the RTOS SDK's gpio_int_type_t: 1 rising, 2 falling, 3 both)
#define ESP8266_GPIO_PIN(n) ESP8266_REG(0x60000328u + 4u * (unsigned int)(n))
#define ESP8266_GPIO_PIN_DRIVER (1u << 2)
#define ESP8266_GPIO_PIN_INT_TYPE_SHIFT 7u
#define ESP8266_GPIO_PIN_INT_TYPE_MASK (7u << 7)

// ---- The IO MUX (pin_mux_register.h: PERIPHS_IO_MUX 0x60000800) ------------------------------------------------------
//
// Each pad's register, by GPIO number (PERIPHS_IO_MUX_GPIO0_U 0x34, _U0TXD_U 0x18 (GPIO1), _GPIO2_U 0x38, _U0RXD_U 0x14
// (GPIO3), _GPIO4_U 0x3c, _GPIO5_U 0x40, _SD_CLK_U 0x1c ... _SD_CMD_U 0x30 (GPIO6-11), _MTDI_U 0x04 (GPIO12), _MTCK_U 0x08,
// _MTMS_U 0x0c, _MTDO_U 0x10 (GPIO15)); its function in bits 4, 5 and 8 (PIN_FUNC_SELECT: (FUNC & 3) << 4, (FUNC & 4) << 6),
// the GPIO's function 0 on GPIO0, 2, 4 and 5 and 3 on the others (FUNC_GPIO0 0, FUNC_GPIO1 3, ...), UART0's 0 on GPIO1 and
// 3 (FUNC_U0TXD, FUNC_U0RXD); the pull-up bit 7 (PERIPHS_IO_MUX_PULLUP).
#define ESP8266_IO_MUX(offset) ESP8266_REG(0x60000800u + (offset))
#define ESP8266_IO_MUX_FUNCTION_MASK ((3u << 4) | (1u << 8))
#define ESP8266_IO_MUX_FUNCTION(function) ((((function) & 3u) << 4) | (((function) & 4u) << 6))
#define ESP8266_IO_MUX_PULLUP (1u << 7)

// ---- GPIO16, the RTC's pad (eagle_soc.h; the RTOS SDK's driver/gpio.c) ----------------------------------------------
// PAD_XPD_DCDC_CONF's bits 0, 1 and 6 select the pad's use (1: the RTC's GPIO), bit 3 its pull-down (gpio_struct.h's
// rtc_pin); RTC_GPIO_CONF's bit 0 cleared, RTC_GPIO_ENABLE's bit 0 its output, RTC_GPIO_OUT and _IN_DATA its levels
#define ESP8266_RTC_GPIO_OUT ESP8266_REG(0x60000768u)
#define ESP8266_RTC_GPIO_ENABLE ESP8266_REG(0x60000774u)
#define ESP8266_RTC_GPIO_IN ESP8266_REG(0x6000078cu)
#define ESP8266_RTC_GPIO_CONF ESP8266_REG(0x60000790u)
#define ESP8266_PAD_XPD_DCDC_CONF ESP8266_REG(0x600007a0u)
#define ESP8266_RTC_PAD_MUX_MASK 0x43u
#define ESP8266_RTC_PAD_PULLDOWN (1u << 3)

// ---- UART0 (uart_register.h: REG_UART_BASE(0) 0x60000000) -------------------------------------------------------------
#define ESP8266_UART0_FIFO ESP8266_REG(0x60000000u)
#define ESP8266_UART0_INT_RAW ESP8266_REG(0x60000004u)
#define ESP8266_UART0_INT_ST ESP8266_REG(0x60000008u)
#define ESP8266_UART0_INT_ENA ESP8266_REG(0x6000000cu)
#define ESP8266_UART0_INT_CLR ESP8266_REG(0x60000010u)
#define ESP8266_UART0_CLKDIV ESP8266_REG(0x60000014u)
#define ESP8266_UART0_STATUS ESP8266_REG(0x6000001cu)
#define ESP8266_UART0_CONF0 ESP8266_REG(0x60000020u)
#define ESP8266_UART0_CONF1 ESP8266_REG(0x60000024u)
// INT_* bits: RXFIFO_FULL 0, RXFIFO_TOUT 8; STATUS: RXFIFO_CNT bits 0-7, TXFIFO_CNT bits 16-23; CONF0: PARITY_EN 1,
// BIT_NUM bits 2-3 (3: 8 bits), STOP_BIT_NUM bits 4-5 (1: one), RXFIFO_RST 17, TXFIFO_RST 18; CONF1: RXFIFO_FULL_THRHD bits
// 0-6, RX_TOUT_THRHD bits 24-30, RX_TOUT_EN 31; CLKDIV bits 0-19 (UART_CLKDIV_CNT 0xfffff)
#define ESP8266_UART_RXFIFO_FULL (1u << 0)
#define ESP8266_UART_RXFIFO_TOUT (1u << 8)
#define ESP8266_UART_RX_COUNT(status) ((status) & 0xffu)
#define ESP8266_UART_TX_COUNT(status) (((status) >> 16) & 0xffu)
#define ESP8266_UART_8N1 ((3u << 2) | (1u << 4))
#define ESP8266_UART_RXFIFO_RST (1u << 17)
#define ESP8266_UART_TXFIFO_RST (1u << 18)
#define ESP8266_UART_RX_TOUT_EN (1u << 31)
#define ESP8266_UART_FIFO_BYTES 128u

// ---- FRC1 (timer_register.h: PERIPHS_TIMER_BASEDDR 0x60000600; timer_struct.h) -------------------------------------
// LOAD (23 bits) and COUNT count down; CTRL: the divider in bits 0-5 (0 by 1, 4 by 16, 8 by 256: hw_timer.c's
// TIMER_CLKDIV_*), RELOAD bit 6, EN bit 7, INTR_TYPE bit 8 (0 edge); INT bit 0 clears its interrupt
#define ESP8266_FRC1_LOAD ESP8266_REG(0x60000600u)
#define ESP8266_FRC1_COUNT ESP8266_REG(0x60000604u)
#define ESP8266_FRC1_CTRL ESP8266_REG(0x60000608u)
#define ESP8266_FRC1_INT ESP8266_REG(0x6000060cu)
#define ESP8266_FRC1_DIVIDE_BY_16 4u
#define ESP8266_FRC1_ENABLE (1u << 7)
#define ESP8266_FRC1_MAX 0x7fffffu

// ---- Pins ---------------------------------------------------------------------------------------------------------

// GPIO0-15 and GPIO16, the RTC's; GPIO6-11 are the module's flash (a board leaves them out; the runtime takes them).
#define ESP8266_PIN_LIMIT 17
#define ESP8266_RTC_PIN 16

// A pad's IO MUX register, by GPIO number 0-15 (esp8266_runtime.c).
unsigned int chipsharp_esp8266_iomux(chipsharp_i32 pin);

// The pad given to the GPIO, push-pull: its IO MUX function the GPIO's, GPIO_PINn's driver push-pull and source the
// GPIO's (esp8266_runtime.c). GPIO0-15 only.
void chipsharp_esp8266_select_gpio(chipsharp_i32 pin);

// ---- Interrupts -------------------------------------------------------------------------------------------------

// The level-1 interrupts masked (PS.INTLEVEL 1, XCHAL_EXCM_LEVEL: every interrupt the runtime uses), PS as it was returned.
static inline unsigned int esp8266_interrupts_off(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 1" : "=r"(ps) : : "memory");
    return ps;
}

static inline void esp8266_interrupts_back(unsigned int ps)
{
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
}

// True when the level-1 interrupts can come (PS.INTLEVEL 0: the program's own code once chipsharp_chip_init is done).
static inline int esp8266_interrupts_on(void)
{
    unsigned int ps;
    __asm__ volatile("rsr %0, PS" : "=r"(ps));
    return (ps & 0xfu) == 0;
}

// Sleeps until an interrupt, unless *woken is set: the check with the interrupts masked, then WAITI 0, which unmasks them
// and waits in one instruction. Only with the interrupts on (esp8266_interrupts_on), or nothing wakes it.
static inline void esp8266_sleep(volatile unsigned int *woken)
{
    unsigned int ps = esp8266_interrupts_off();
    if (*woken == 0)
    {
        __asm__ volatile("waiti 0" : : : "memory");
    }

    esp8266_interrupts_back(ps);
}

// A CPU interrupt on or off in INTENABLE (a read and a write of the core's register, so with the interrupts masked).
static inline void esp8266_cpu_interrupt(unsigned int cpu, int on)
{
    unsigned int ps = esp8266_interrupts_off();
    unsigned int enabled;
    __asm__ volatile("rsr %0, INTENABLE" : "=r"(enabled));
    enabled = on ? enabled | (1u << cpu) : enabled & ~(1u << cpu);
    __asm__ volatile("wsr %0, INTENABLE\n\trsync" : : "r"(enabled) : "memory");
    esp8266_interrupts_back(ps);
}

// An edge-triggered CPU interrupt's latch cleared (INTCLEAR: the edge lines 8-13 stay pending until it is written).
static inline void esp8266_clear_cpu_interrupt(unsigned int cpu)
{
    __asm__ volatile("wsr %0, INTCLEAR\n\trsync" : : "r"(1u << cpu) : "memory");
}

static inline uint32_t esp8266_ccount(void)
{
    uint32_t count;
    __asm__ volatile("rsr %0, CCOUNT" : "=r"(count));
    return count;
}

// ---- Time (esp8266_runtime.c) ---------------------------------------------------------------------------------------

// CCOUNT made 64 bits: the CPU's cycles since start-up, ESP8266_TICKS_PER_MICROSECOND a microsecond.
unsigned long long chipsharp_esp8266_count(void);

// CCOMPARE0 set for the soonest of the clock's next check, a delay's end and the timer event's next time (with the
// interrupts masked). The timer event's time (esp8266_events.c): 0 for none.
void chipsharp_esp8266_arm(void);
extern unsigned long long chipsharp_esp8266_timer_next;

// esp8266_events.c: the timer event's time came (called by CCOMPARE0's handler, the interrupts masked).
void chipsharp_esp8266_timer_due(void);

// esp8266_console.c: UART0's input taken into the receive buffer (Uart.Open(0, ...) and Console.Read share it), and the
// uart event's handler's call; and whether the input is on, for chipsharp_before_halt
void chipsharp_esp8266_uart_receive(void);
extern unsigned int chipsharp_esp8266_uart_watched;

// esp8266_events.c: whether a pin is watched, for chipsharp_before_halt
extern unsigned int chipsharp_esp8266_pins_watched;

#endif
