// ChipSharp runtime for Espressif's chips: the shared peripheral layer's header. The ESP32-C5 and the ESP32-S3 (and,
// later, the C3 and the C6) have the same generation of a few peripherals, register for register: the GPIO block with
// its GPIO matrix and IO MUX (the pads, their pulls, the edge interrupts), SYSTIMER (two 52-bit units, three alarms) and
// the USB Serial/JTAG controller. The layer's files are written once for them:
//
//   espressif_runtime.c       chipsharp_chip_init (no interrupt the boot left, SYSTIMER counting, interrupts on), the
//                             pins (ChipSharp_Runtime_Pin...), the count of SYSTIMER's unit 0, the delays (alarm 0), the
//                             clock and the uptime, the registers
//   espressif_events.c        the timer event (alarm 1) and the pin event (the GPIO block's edge interrupts)
//   espressif_usb_console.c   the console on the USB Serial/JTAG controller, and Console.Read; a chip's UART0 too, where
//                             its header says so (ESP_CONSOLE_UART)
//   espressif_failures.c      what a program does where .NET throws an exception, said on the console
//   espressif_i2c.c           I2c on the I2C controllers (the same generation on both chips, register for register)
//   espressif_spi.c           Spi on the general-purpose SPI controllers (GP-SPI2; the S3's GP-SPI3 too)
//   espressif_pwm.c           Pwm on the LEDC (its channels the same; its timers' fields and its fades the chip's)
//
// Each chip's differences are its data, in its own header (esp32c5_chip.h, esp32s3_chip.h), which espressif_chip.h
// names (the chip's runtime writes that file: EspressifRuntime.ChipHeader). The registers' names are the same in both
// SVDs (GPIO_OUT_W1TS, IO_MUX_GPIO0_FUN_WPU, SYSTIMER_TARGET0_HI, USB_DEVICE_EP1_CONF, ...), their addresses the chip's:
// the code below uses the names, and the chip's registers header has the addresses. What the chip's header defines:
//
//   Pins          ESP_PIN_COUNT (one more than the highest GPIO), esp_is_pin(pin) (whether the chip has GPIO pin),
//                 ESP_GPIO_BANKS (1: GPIO 0-31 in GPIO_OUT and its friends; 2: and GPIO 32 on in GPIO_OUT1 and theirs),
//                 ESP_GPIO_CPU_INT (and ESP_GPIO_CPU_INT1): the register with the pins whose edge interrupt asks the
//                 CPU, ESP_IO_MUX_GPIO (the IO MUX function that is the GPIO matrix), ESP_IN_SEL_MATRIX (the bit of
//                 GPIO_FUNCn_IN_SEL_CFG that takes an input signal from the matrix), and, where it is not 256,
//                 ESP_SIMPLE_GPIO_OUTPUT (the output signal that is the pin's bit of GPIO_OUT: the C6's 128)
//   Time          ESP_TICKS_PER_MICROSECOND (SYSTIMER's count, 16 on both: the crystal over 3 or over 2.5),
//                 esp_systimer_clock_on() (SYSTIMER's clocks on, out of reset: the chip's clock and reset registers)
//   Interrupts    the sources (ESP_SOURCE_SYSTIMER_TARGET0, _TARGET1, ESP_SOURCE_GPIO, ESP_SOURCE_USB_SERIAL_JTAG) and
//                 the CPU interrupt each is routed to (ESP_LINE_DELAY, ESP_LINE_TIMER_EVENT, ESP_LINE_PIN_EVENT,
//                 ESP_LINE_USB_RECEIVE: plain numbers, as chipsharp_isr_irq<n> is named after them; the target's
//                 "interrupts" table has the events' two); esp_route(source, line) (the interrupt matrix's map
//                 register), esp_enable(line) (the CPU takes it), esp_quiet_interrupts() (nothing the boot left routed
//                 or enabled), esp_interrupts_start() (on, for good), esp_interrupts_off() and esp_interrupts_back()
//                 (around what a handler must not see half done), esp_interrupts_are_on()
//   Waiting       esp_sleep(woken) and esp_wake(woken): the core asleep until an interrupt's handler sets the flag,
//                 without the race of "check, then sleep" (the RISC-V and the Xtensa core each have their own way)
//   The console   ESP_CONSOLE_UART: 1 when the console is on UART0 too (the ESP32-S3's), whose functions the chip
//                 has then (chipsharp_esp_uart_console_..., below); ESP_CONSOLE_USB: 0 when the console is not on the
//                 USB Serial/JTAG port at all (the ESP32-C3's "consolePort" "uart0": UART0 alone), 1 where the chip's
//                 header does not say (every other chip)
//   Messages      ESP_CHIP_NAME ("ESP32-C5"), ESP_PINS_TEXT (its GPIOs, "GPIO0 to GPIO28"), as the buses' and the
//                 outputs' failures name them
//   I2C           ESP_I2C_BUSES (how many), ESP_I2C_BASE(bus) (its controller's first register, I2C_SCL_LOW_PERIOD),
//                 ESP_I2C_SIGNAL_SCL(bus) and _SDA(bus) (the GPIO matrix's signals, in and out), ESP_I2C_OPEN_DRAIN
//                 (CTR's SDA_FORCE_OUT and SCL_FORCE_OUT bits that make the pins open-drain), ESP_I2C_CLEAR_BUS (1:
//                 nine SCL pulses after a time-out), esp_i2c_source_hz() (the
//                 controller's clock source, the crystal), esp_i2c_reset(bus) (its clocks on, through a reset) and
//                 esp_i2c_divider(bus, div_num) (its function clock the source over div_num + 1), and the texts
//                 ESP_I2C_BUSES_TEXT ("bus 0 (I2C0)"), ESP_I2C_NAME(n) and ESP_I2C_NUMBER(n) (a bus's name and number in
//                 a message whose n-th number, {n}, is the bus: "I2C0" and "0" with one bus)
//   SPI           ESP_SPI_BUSES, ESP_SPI_BASE(bus), ESP_SPI_SIGNAL_SCK(bus), _MISO(bus), _MOSI(bus), ESP_SPI_FREQUENCY_MAX,
//                 esp_spi_source_hz(), esp_spi_clock(bus) (the controller's clocks on through a reset, its source the
//                 crystal), and the texts ESP_SPI_BUSES_TEXT, ESP_SPI_FREQUENCIES_TEXT, ESP_SPI_NAME(n) (the controller,
//                 "SPI2"; ESP_SPI_CONTROLLER(bus) the number {n} is then), ESP_SPI_BUS_NAME(n) and ESP_SPI_NUMBER(n)
//   PWM           ESP_LEDC_CHANNELS (and its text), ESP_LEDC_SIGNAL0 (channel 0's GPIO matrix signal; channel n's is n
//                 more), ESP_LEDC_MAX_RESOLUTION (SOC_LEDC_TIMER_BIT_WIDTH), ESP_LEDC_FREQUENCY_MIN and _MAX (and their
//                 text), the timer register's fields (ESP_LEDC_TIMER_DUTY_RES_POS, _CLK_DIV_POS, _PAUSE, _RST, _PARA_UP)
//                 and the channel's (ESP_LEDC_SIG_OUT_EN, _IDLE_LV, _PARA_UP, _DUTY_START), esp_ledc_source_hz(),
//                 esp_ledc_start() (the LEDC's clocks on, through a reset, the timers on the source) and
//                 esp_ledc_one_step(channel) (a duty's fade of one step that changes nothing, where the chip keeps it)
//
// Freestanding, like every runtime's C: no C library, no ESP-IDF, no ROM function.

#ifndef ESPRESSIF_H
#define ESPRESSIF_H

#include "chipsharp_hardware.h"
#include "espressif_chip.h"

// ---- The GPIO block ----------------------------------------------------------------------------------------------
//
// GPIO_OUT, GPIO_ENABLE, GPIO_IN and GPIO_STATUS (and their W1TS and W1TC) have a bit per pin of GPIO 0-31; a chip with
// more pins has GPIO_OUT1 and friends for GPIO 32 on, bit n - 32. ESP_GPIO(reg0, reg1, pin) is the register of pin's
// bank, ESP_GPIO_BIT(pin) its bit in it. With one bank they are reg0 and 1 << pin, as if there were no banks.
#if ESP_GPIO_BANKS == 1
#define ESP_GPIO(reg0, reg1, pin) (reg0)
#define ESP_GPIO_SHIFT(pin) ((unsigned int)(pin))
#else
#define ESP_GPIO(reg0, reg1, pin) (*((unsigned int)(pin) >= 32u ? &(reg1) : &(reg0)))
#define ESP_GPIO_SHIFT(pin) ((unsigned int)(pin) & 31u)
#endif
#define ESP_GPIO_BIT(pin) (1u << ESP_GPIO_SHIFT(pin))

// The pins' registers, by GPIO number: the IO MUX's, the GPIO matrix's output selection and the pin's configuration
// (every pin's registers are the first pin's, 4 bytes apart); and an input signal's selection, by signal
#define ESP_IO_MUX(pin) (*(volatile uint32_t *)(IO_MUX_GPIO0_ADDRESS + 4u * (unsigned int)(pin)))
#define ESP_GPIO_OUT_SEL(pin) (*(volatile uint32_t *)(GPIO_FUNC0_OUT_SEL_CFG_ADDRESS + 4u * (unsigned int)(pin)))
#define ESP_GPIO_PIN(pin) (*(volatile uint32_t *)(GPIO_PIN0_ADDRESS + 4u * (unsigned int)(pin)))
#define ESP_IN_SEL(signal) (*(volatile uint32_t *)(GPIO_FUNC0_IN_SEL_CFG_ADDRESS + 4u * (unsigned int)(signal)))

// GPIO_FUNCn_OUT_SEL_CFG's selection of the simple GPIO output: bit n of GPIO_OUT, driven where GPIO_ENABLE's bit n is set
// (SIG_GPIO_OUT_IDX, 256 on the C5 and the S3: ESP-IDF's gpio_sig_map.h); a chip whose matrix has fewer output signals
// defines its own first (the C6's 128)
#ifndef ESP_SIMPLE_GPIO_OUTPUT
#define ESP_SIMPLE_GPIO_OUTPUT 256u
#endif

// ---- The GPIO matrix, for the buses and the analog parts ---------------------------------------------------------
//
// A peripheral's output signal n goes to a pin when GPIO_FUNC<pin>_OUT_SEL_CFG holds n (OEN_SEL 0: the peripheral says
// when the pin is driven); its input signal n comes from a pin when GPIO_FUNC<n>_IN_SEL_CFG holds the pin and the
// chip's ESP_IN_SEL_MATRIX bit (the matrix, not the IO MUX's own function: SIG_IN_SEL, bit 8, on the C5; SEL, bit 7, on
// the S3). The pad's input is on (IO MUX FUN_IE) for an input signal, and the pad is the GPIO matrix's (IO MUX function
// ESP_IO_MUX_GPIO) for both (the C5's TRM 8.3, ESP-IDF's esp_rom_gpio_connect_out_signal and _in_signal).

// The pad becomes the GPIO matrix's, its input on and its pulls off; with pull_up, the pull-up on.
static inline void esp_pad(int pin, int pull_up)
{
    uint32_t mux = ESP_IO_MUX(pin) & ~(IO_MUX_GPIO0_MCU_SEL_MASK | IO_MUX_GPIO0_FUN_WPU_MASK | IO_MUX_GPIO0_FUN_WPD_MASK);
    ESP_IO_MUX(pin) = mux | IO_MUX_GPIO0_MCU_SEL(ESP_IO_MUX_GPIO) | IO_MUX_GPIO0_FUN_IE_MASK
        | (pull_up ? IO_MUX_GPIO0_FUN_WPU_MASK : 0u);
}

// The pin drives the peripheral's output signal.
static inline void esp_connect_output(int pin, unsigned int signal)
{
    ESP_GPIO_OUT_SEL(pin) = signal;
}

// The peripheral's input signal reads the pin.
static inline void esp_connect_input(int pin, unsigned int signal)
{
    ESP_IN_SEL(signal) = (unsigned int)pin | ESP_IN_SEL_MATRIX;
}

// The pin's output is open-drain (it only pulls low: GPIO_PINn's PAD_DRIVER), or push-pull.
static inline void esp_open_drain(int pin, int open_drain)
{
    if (open_drain)
    {
        ESP_GPIO_PIN(pin) |= GPIO_PIN0_PAD_DRIVER_MASK;
    }
    else
    {
        ESP_GPIO_PIN(pin) &= ~GPIO_PIN0_PAD_DRIVER_MASK;
    }
}

// ---- SYSTIMER ----------------------------------------------------------------------------------------------------

// SYSTIMER_CONF sets the bits that let an alarm's comparator work (TARGETn_WORK_EN, once and for all: a comparator that
// starts to work takes the target it has), with interrupts off: the register is shared by the alarms and unit 0.
static inline void esp_alarm_working(unsigned int mask)
{
    unsigned int enabled = esp_interrupts_off();
    SYSTIMER_CONF |= mask;
    esp_interrupts_back(enabled);
}

// espressif_runtime.c: SYSTIMER's unit 0, microseconds' worth of ESP_TICKS_PER_MICROSECOND ticks, since the chip was
// reset (all 52 bits, read with interrupts off)
unsigned long long chipsharp_esp_ticks(void);

// ---- Interrupts --------------------------------------------------------------------------------------------------

// The handler of CPU interrupt line: the dispatch's chipsharp_isr_irq<line> (the RISC-V runtime's for a CLIC id, the
// Xtensa runtime's for a core interrupt), which this layer's files define for the lines they use.
#define ESP_HANDLER(line) ESP_HANDLER_NAME(line)
#define ESP_HANDLER_NAME(line) chipsharp_isr_irq##line

// ---- The console -------------------------------------------------------------------------------------------------

// The console is on the USB Serial/JTAG port unless the chip's header says it is not (ESP_CONSOLE_USB 0, which takes
// ESP_CONSOLE_UART 1: the console must be somewhere)
#ifndef ESP_CONSOLE_USB
#define ESP_CONSOLE_USB 1
#endif
#if !ESP_CONSOLE_USB && !ESP_CONSOLE_UART
#error "The console is on neither the USB Serial/JTAG port nor UART0: set ESP_CONSOLE_USB or ESP_CONSOLE_UART."
#endif

// espressif_usb_console.c: the console's bytes on the USB Serial/JTAG port, sent in packets
void chipsharp_esp_usb_write(const char *bytes, unsigned int count);

#if ESP_CONSOLE_UART
// The chip's UART0, the console's second port (ESP-IDF's default on the ESP32-S3: UART0 the console, the USB
// Serial/JTAG port its secondary output; here both are read too). What the chip's file of it has:
//   chipsharp_esp_uart_console_write    the bytes, sent before it returns (once the FIFO has room)
//   chipsharp_esp_uart_console_receive  the next byte received, or -1; never waits
//   chipsharp_esp_uart_console_listen   a byte that comes from now on wakes the console's wait (its interrupt ends
//                                       esp_sleep(&chipsharp_esp_console_woken))
//   chipsharp_esp_uart_console_drain    waits until what it was given has gone out on the line
void chipsharp_esp_uart_console_write(const char *bytes, unsigned int count);
chipsharp_i32 chipsharp_esp_uart_console_receive(void);
void chipsharp_esp_uart_console_listen(void);
void chipsharp_esp_uart_console_drain(void);

// The chip's Uart file: a port's next received byte, or -1, and how many wait, as the receive interrupt has brought them,
// for the console (not what is still in the FIFO, which Uart.ReadByte and Available take too). A program that does not
// receive with Uart has no others, and these under Uart's names (chipsharp_uart_console.h says why).
#if __has_include("chipsharp_uart_console.h")
#define chipsharp_esp_uart_received ChipSharp_Runtime_UartReadByte
#define chipsharp_esp_uart_waiting ChipSharp_Runtime_UartAvailable
#endif
chipsharp_i32 chipsharp_esp_uart_received(chipsharp_i32 port);
chipsharp_i32 chipsharp_esp_uart_waiting(chipsharp_i32 port);
#endif

// espressif_usb_console.c: the flag that ends the console's wait for input (Console.Read), which a port's receive
// interrupt sets with esp_wake
extern volatile unsigned int chipsharp_esp_console_woken;

#endif
