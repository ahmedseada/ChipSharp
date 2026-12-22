// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 and the ESP32 (the runtime "espidf-xtensa"): what its analog
// parts' files share (espidf_pwm.c, espidf_adc.c, espidf_dac.c: PWM, the ADC with the temperature sensor, and the DAC in
// a program that uses Wifi, Wi-Fi wave 2's piece E2a). Each is the freestanding build's driver (the S3's
// espressif_pwm.c and esp32s3_adc.c, the ESP32's esp32_pwm.c and esp32_adc.c) with the same behaviour, pins, ranges and
// messages, its registers reached through ESP-IDF's headers (the LL layer, hal/*_ll.h, and the register structures,
// soc/*_struct.h), not ESP-IDF's drivers, for the reasons espidf_peripherals.h gives for E1's (a program's [Interrupt]
// handler and code with Interrupts.Off may call Pwm, Adc and Dac; ESP-IDF's drivers take their state from ESP-IDF's heap:
// ESP-IDF v6.1.1's esp_driver_ledc/src/ledc.c line 420, esp_adc/adc_oneshot.c line 95, esp_driver_dac/dac_oneshot.c line
// 27; adc_oneshot_read takes a newlib lock first, adc_lock_try_acquire, adc_oneshot.c line 228).
//
// What the analog parts share with ESP-IDF, which runs Wi-Fi on core 0, goes through ESP-IDF's own sharing, never around
// it (each a spinlock, so callable from an interrupt and with this core's interrupts off, as ESP-IDF's
// adc_oneshot_read_isr calls them):
//   - the LEDC's clock and reset bits, beside the other peripherals' in SYSTEM_PERIP_CLK_EN0 (DPORT_PERIP_CLK_EN on the
//     ESP32): under PERIPH_RCC_ATOMIC (esp_hw_support/include/esp_private/periph_ctrl.h), as E1's are;
//   - the SAR ADCs' power, which the Wi-Fi PHY takes and gives back too (esp_phy/src/phy_override.c,
//     sar_periph_ctrl_pwdet_power_acquire and _release): a count, sar_periph_ctrl_adc_oneshot_power_acquire
//     (esp_hw_support/port/<chip>/sar_periph_ctrl.c), so that the PHY's release never powers the program's ADC down;
//   - the SAR's registers (SENS, RTCIO's DAC pads): under ESP-IDF's rtc_spinlock, as adc_oneshot_read and the DAC driver
//     hold it;
//   - the analog I2C bus of the S3's SAR block (its reference, initial codes and the temperature sensor's range): ESP-IDF's
//     REGI2C_WRITE_MASK and REGI2C_READ_MASK (esp_hw_support's regi2c_ctrl.c, a spinlock of its own around the ROM's
//     functions), never the bus master's registers written here, which the PHY's calibration uses from core 0;
//   - the S3's temperature sensor, which the PHY reads too (phy_override.c, phy_set_tsens_power and phy_get_tsens_value):
//     its power a count, temperature_sensor_power_acquire (esp_hw_support/sar_tsens_ctrl.c).
// ADC2 is the radio's while Wi-Fi is on (the S3's datasheet v2.2, 4.2.2.1 "SAR ADC"; ESP-IDF v6.1.1's adc_oneshot.rst,
// "Hardware Limitations"), and every program built with ESP-IDF uses Wifi: Adc reads ADC1 only there, chipsharp check
// refuses a constant pin of ADC2 (src/ChipSharp.Frontend/Analysis/EspIdfRules.cs) and the runtime any other.
//
// The RISC-V chips (Wi-Fi wave 2's D2: the runtime "espidf-riscv", espidf_riscv.c) under CONFIG_IDF_TARGET_ARCH_RISCV
// below and in espidf_pwm.c and espidf_adc.c, the S3's and the ESP32's lines as they were: their chip's name, and "held
// off" as mstatus.MIE (espidf_riscv.c's interrupts_off), on the one core they share with Wi-Fi.
//
// When the program fails, its PWM outputs go low and its DAC outputs to 0 V and off, as the freestanding build's failure
// stop does (chipsharp_outputs_off): the glue's chipsharp_halt_failure calls chipsharp_espidf_outputs_off, which the
// first Pwm.Output or Dac.Output sets (the glue's component is the same for every program of a board, so it cannot ask
// for chipsharp_outputs_off.h as the freestanding build does).

#ifndef ESPIDF_ANALOG_H
#define ESPIDF_ANALOG_H

#include <stdint.h>
#include "sdkconfig.h"
#include "freertos/FreeRTOS.h"
#include "esp_rom_sys.h"
#include "soc/io_mux_reg.h"
#include "hal/gpio_ll.h"
#include "hal/gpio_types.h"
#if CONFIG_IDF_TARGET_ESP32
#include "hal/rtc_io_ll.h"
#endif
#include "chipsharp_espidf.h"

#if !CONFIG_IDF_TARGET_ESP32S3 && !CONFIG_IDF_TARGET_ESP32 && !CONFIG_IDF_TARGET_ARCH_RISCV
#error "espidf_analog.h: PWM, the ADC and the DAC in an ESP-IDF build are the ESP32-S3's and the ESP32's (Wi-Fi wave 2, piece E2a)"
#endif

#if __has_include("esp_timer.h")
#include "esp_timer.h"
#else
// esp_timer's count of microseconds since boot, callable from an interrupt (components/esp_timer/include/esp_timer.h): in
// every ESP-IDF app, its header on the include path only of a component that requires esp_timer (espidf_xtensa.c, the same)
int64_t esp_timer_get_time(void);
#endif

// How the messages name the chip (the freestanding runtimes' ESP_CHIP_NAME, esp32s3_chip.h; the ESP32's texts say "ESP32")
#if CONFIG_IDF_TARGET_ESP32
#define ESPIDF_ANALOG_CHIP_NAME "ESP32"
#elif CONFIG_IDF_TARGET_ESP32C3
#define ESPIDF_ANALOG_CHIP_NAME "ESP32-C3"
#elif CONFIG_IDF_TARGET_ESP32C6
#define ESPIDF_ANALOG_CHIP_NAME "ESP32-C6"
#elif CONFIG_IDF_TARGET_ESP32C5
#define ESPIDF_ANALOG_CHIP_NAME "ESP32-C5"
#else
#define ESPIDF_ANALOG_CHIP_NAME "ESP32-S3"
#endif

// ESP-IDF's lock of the RTC's registers (esp_hw_support/rtc_module.c defines it; adc_oneshot.c and sar_periph_ctrl.c
// take it around the SAR's): taken with portENTER_CRITICAL_SAFE, which raises this core's PS.INTLEVEL to 3 as Interrupts.Off
// does and spins for core 0, from a task or an interrupt alike
extern portMUX_TYPE rtc_spinlock;

#if CONFIG_IDF_TARGET_ARCH_RISCV
// mstatus.MIE cleared: every interrupt of the one core held off (espidf_riscv.c's interrupts_off, the same); MIE back as
// it was (8 on, 0 off)
static inline unsigned int espidf_analog_interrupts_off(void)
{
    unsigned int status;
    __asm__ volatile("csrrci %0, mstatus, 8" : "=r"(status) : : "memory");
    return status & 8u;
}

static inline void espidf_analog_interrupts_back(unsigned int was)
{
    if (was != 0)
    {
        __asm__ volatile("csrsi mstatus, 8" : : : "memory");
    }
}
#else
// PS.INTLEVEL raised to 3 (XCHAL_EXCM_LEVEL, core-isa.h): this core's level-1 to level-3 interrupts held off, around what a
// handler on this core must not see half done (espidf_xtensa.c's interrupts_off, the same); PS back as it was
static inline unsigned int espidf_analog_interrupts_off(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 3" : "=r"(ps) : : "memory");
    return ps;
}

static inline void espidf_analog_interrupts_back(unsigned int ps)
{
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
}
#endif

// esp_timer's microseconds since boot, for the time limits (the freestanding drivers' are their timers' ticks)
static inline unsigned long long espidf_analog_microseconds(void)
{
    return (unsigned long long)esp_timer_get_time();
}

// The pad on the GPIO matrix (IO MUX function PIN_FUNC_GPIO) with its input on and both pulls off, as the freestanding
// layer's esp_pad(pin, 0) (espressif.h) and the ESP32's esp32_select(pad, ESP32_IO_MUX_GPIO, 0) (esp32_bus.h) leave it;
// on the ESP32 an RTC pad given to the IO MUX first (RTCIO's MUX_SEL cleared) with its RTCIO pulls off too (errata
// GPIO-3.6: the glue's select_gpio and set_pull, espidf_xtensa.c)
static inline void espidf_analog_pad(int pin)
{
#if CONFIG_IDF_TARGET_ESP32
    int rtc = rtc_io_num_map[pin];
    if (rtc >= 0)
    {
        rtcio_ll_function_select(rtc, RTCIO_LL_FUNC_DIGITAL);
        rtcio_ll_pullup_disable(rtc);
        rtcio_ll_pulldown_disable(rtc);
    }
#endif
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, PIN_FUNC_GPIO);
    gpio_ll_input_enable(&GPIO, (uint32_t)pin);
    gpio_ll_pullup_dis(&GPIO, (uint32_t)pin);
    gpio_ll_pulldown_dis(&GPIO, (uint32_t)pin);
}

// ---- The failure stop's: every PWM output low, then every DAC output at 0 V and off ----------------------------------

// The glue's (espidf_xtensa.c): what chipsharp_halt_failure runs first, with this core's interrupts off; null until set
extern void (*chipsharp_espidf_outputs_off)(void);

// The DAC's part (espidf_dac.c, the ESP32's only), which the PWM's part runs after its own (espidf_pwm.c defines it, so
// that it is there on both chips); null while no DAC output was made
extern void (*espidf_dac_outputs_off)(void);

#endif
