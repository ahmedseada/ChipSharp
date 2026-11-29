using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// What Espressif's QEMU models of each chip, and what not, as a program sees it: registers written and read back, timers
/// that count or not. The suites' cases that need what QEMU lacks run in chipsim (its Xtensa core); this test says when a
/// QEMU release changes the list.
/// </summary>
/// <remarks>
/// Both machines: the CPU (the core's ISA, CCOUNT and CCOMPARE, the interrupt levels, the window exceptions), the ROM
/// (the chip's own, which boots a flash image), the SPI flash and its cache (ESP32: DPORT's MMU; S3: EXTMEM), PSRAM (-m),
/// eFuses, the interrupt matrix, the timer groups (TIMG0, TIMG1: timers, alarms, the watchdog), RTC_CNTL (resets, the
/// stall, its time), UART0-2 (a byte sent at once, whatever the baud rate; RX with its FIFO and timeout), the RNG, SHA, AES,
/// RSA, TWAI, SD/MMC, the OpenCores Ethernet, a framebuffer. ESP32 only: the FRC timers, I2C0 and I2C1 (a TMP105 at 0x48 on
/// I2C0), SPI0-3, LEDC's registers (no output). S3 only: SYSTIMER, GDMA, HMAC, DS, XTS-AES; its USB Serial/JTAG is a stub
/// that reads 0 (EP1_CONF never says the FIFO has room: a console there would wait for ever), and the rest of its
/// peripherals (I2C, SPI2/3, LEDC, MCPWM, ADC, RMT, USB OTG, LCD/camera) are an I/O space that reads 0 and drops writes.
/// Neither: GPIO (only the strapping register: a pin driven reads back 0, and QEMU shows no level), the IO MUX (an
/// unimplemented device), the ADCs and touch, RMT, PCNT, I2S, the RTC watchdog, the S3's super watchdog. Neither SRAM's
/// two buses alias in QEMU as the chips' do (the ESP32's SRAM1, the S3's SRAM): code written through the data bus is not
/// seen on the instruction bus.
/// </remarks>
public sealed class QemuModelTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [QemuTheory]
    [InlineData("esp32",
        "gpio_out=00000000 gpio_in=00000000 strap=00000012 iomux=00000000 i2c0=00000123 ledc=00000123 timg0=1 ccount=1\r\n")]
    [InlineData("esp32s3",
        "gpio_out=00000000 gpio_in=00000000 strap=00000004 iomux=00000000 i2c0=00000000 ledc=00000000 timg0=1 ccount=1 " +
        "systimer=1 usb_ep1_conf=00000000\r\n")]
    public async Task What_QEMU_models_of_the_chip_and_what_not(string machine, string expected)
    {
        var program = await XtensaCProgram.BuildAsync(QemuMachine.Get(machine), """
            #include "xt.h"
            #ifdef XT_ESP32S3
            #define IO_MUX_GPIO4 0x60009014u
            #define I2C0_SCL_LOW_PERIOD 0x60013000u
            #define LEDC_TIMER0_CONF 0x600190A0u
            #else
            #define IO_MUX_GPIO4 0x3FF49048u
            #define I2C0_SCL_LOW_PERIOD 0x3FF53000u
            #define LEDC_TIMER0_CONF 0x3FF59140u
            #endif

            static void field(const char *name, uint32_t value) { uart_print(name); uart_hex(value); }
            static void counts(const char *name, int counted) { uart_print(name); uart_put(counted ? '1' : '0'); }
            static void spin(void) { for (volatile int i = 0; i < 2000; i++) {} }

            int main(void)
            {
                watchdogs_off();

                /* GPIO4 an output, driven high */
                REG(GPIO + 0x24) = 1u << 4;
                REG(GPIO + 0x08) = 1u << 4;
                field("gpio_out=", REG(GPIO + 0x04));
                field(" gpio_in=", REG(GPIO + 0x3C));
                field(" strap=", REG(GPIO + 0x38));
                REG(IO_MUX_GPIO4) = 0x2A00;
                field(" iomux=", REG(IO_MUX_GPIO4));
                REG(I2C0_SCL_LOW_PERIOD) = 0x123;
                field(" i2c0=", REG(I2C0_SCL_LOW_PERIOD));
                REG(LEDC_TIMER0_CONF) = 0x123;
                field(" ledc=", REG(LEDC_TIMER0_CONF));

                /* TIMG0's timer 0 on, counting up, the APB clock over 2 */
                REG(TIMG0 + 0x00) = (1u << 31) | (1u << 30) | (2u << 13);
                REG(TIMG0 + 0x0C) = 1;
                uint32_t t0 = REG(TIMG0 + 0x04);
                spin();
                REG(TIMG0 + 0x0C) = 1;
                counts(" timg0=", REG(TIMG0 + 0x04) != t0);

                uint32_t c0 = ccount();
                spin();
                counts(" ccount=", ccount() != c0);
            #ifdef XT_ESP32S3
                REG(SYSTIMER + 0x04) = 1u << 30;
                uint32_t s0 = REG(SYSTIMER + 0x44);
                spin();
                REG(SYSTIMER + 0x04) = 1u << 30;
                counts(" systimer=", REG(SYSTIMER + 0x44) != s0);
                field(" usb_ep1_conf=", REG(USB_SERIAL_JTAG + 0x04));
            #endif
                uart_print("\r\n");
                return 0;
            }
            """, Path.Combine(_scratch, machine));

        var run = await program.RunAsync();

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(expected, run.Text);
    }
}
