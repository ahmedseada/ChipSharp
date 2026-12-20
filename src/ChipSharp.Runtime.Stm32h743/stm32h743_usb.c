// ChipSharp runtime for the STM32H743: the console on the chip's own USB port, for a board whose "consolePort" is "usb"
// (the board "weact-h743-usb": the WeAct MiniSTM32H743's USB-C port is wired to PA11 (D-) and PA12 (D+), the chip's
// second USB OTG core with its full-speed PHY, and the board has no USB-serial chip). Stm32h743Runtime builds this file in
// then, and only then. Not yet tried on a real board.
//
// The USB device is chipsharp_usb_cdc.c's CDC ACM function on chipsharp_dwc2_usb.c's driver of the core (Synopsys' DWC2:
// RM0433 Rev 9 chapter 57, "OTG_HS"; this one is OTG_HS2, "incompatible with high speed operation", with 4 KB of FIFO
// RAM and 9 bidirectional endpoints: Table 517; at 0x40080000, ST's SVD's OTG2_HS, Renode's usb2); this file is what is
// the STM32H743's, rp2350_usb.c's part on the ARMv7-M base, with what the ARMv7-M chips' USB files share compiled in its
// object (armv7m_usb.h: the masks, the console's waits, the time, the system reset; armv7m_usb_console.h: the console's
// functions and the program's end):
//
//   stm32h743_usb_start          from chipsharp_chip_init: the USB transceivers' supply (below), the 48 MHz from PLL3
//                                (below), the core's clock (RCC_AHB1ENR.USB2OTGHSEN, RM0433 8.7.41: the SVD's USB2OTGEN)
//                                and not its PHY's in CSleep (below), PA11 and PA12 its pins (AF10, DS12110 Table 10),
//                                the core through its reset, the PHY on with VBUS sensing off (below), the core as a
//                                device (chipsharp_dwc2_usb_start), its interrupt (OTG_FS, IRQ 101) on, the pull-up on D+
//   chipsharp_isr_irq101         the core's interrupt, which also wakes the console's waits
//   chipsharp_console_write,     Console.Write's bytes and the failures' messages (armv7m_console_failures.c), the
//   chipsharp_failure_write      latter sent before they return (armv7m_usb_console.h's)
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char the PC sent
//   stm32h743_usb_before_halt    from chipsharp_before_halt (the program ended, or failed): what the console holds goes
//                                out, then the chip answers the PC for ever, its other interrupts off, SysTick's too
//                                (armv7m_usb_console.h's, on the core's interrupt and the DWC2 driver)
//   chipsharp_isr_hardfault      a fault: the outputs off (a program with PWM or DAC outputs, stm32h743_adc.c's), then
//                                the core polled for ever (no interrupt preempts a HardFault; armv7m_usb_console.h's)
//
// The supply: the transceivers run from VDD33USB, whose level detector must be on before they are used (RM0433 6.4.7,
// "USB regulator": PWR_CR3.USB33DEN, then USB33RDY; 6.8.4). The LQFP100 has no supply pin of its own for USB (DS12110 Rev
// 11, section 2: "Dedicated supply inputs for USB ... are available on all packages except LQFP100"): VDD33USB is the
// chip's VDD, the board's 3.3 V, so the USB regulator stays off (USBREGEN 0). PWR_CR3 is read, changed and written:
// its low byte (SCUEN, LDOEN, BYPASS) is locked since the start-up's write (stm32h743_runtime.c), and keeps its value.
//
// The clock: the core's kernel clock is 48 MHz, which PLL1 does not make (its Q output is SPI1's 100 MHz). PLL3 makes it
// from the 25 MHz crystal, PLLSRC's HSE (RCC_PLLCKSELR, shared by the PLLs, the start-up's): / 5 (DIVM3: 5 MHz, PLL3RGE
// 4-8 MHz), * 96 (DIVN3: the wide VCO at 480 MHz, within 192-960 MHz), / 10 (DIVQ3: 48 MHz), its P and R outputs as
// after reset and off (RM0433 8.7.11, 8.7.12, 8.7.17; RCC_PLL3DIVR holds each factor less 1); then PLL3ON and PLL3RDY
// (8.7.2), and RCC_D2CCIP2R.USBSEL 10, pll3_q_ck (8.7.21; the SVD's USBSRC). Not the HSI48 with the CRS trimming it to
// the PC's SOF packets: on revisions Y and W "the clock recovery system (CRS) synchronization by USB start-of-frame
// signal (SOF) does not work" (ES0392 Rev 16 2.2.3), and the WeAct board's part may be either revision.
//
// The PHY's clock in CSleep: RCC_AHB1LPENR.USB2OTGHSULPILPEN (bit 28) is cleared: "If the application enters Sleep mode,
// this bit must be cleared to avoid USB communication failure" (RM0433 8.7.50); the delays and the console's waits
// sleep (WFI). TinyUSB's dwc2_stm32.h does the same for the H7's full-speed PHY, after ST's community thread on an
// H743 whose USB stopped in WFI. (The SVD's USB2OTGHSULPIEN at bit 18 of RCC_AHB1ENR is an old place of a bit RM0433's
// revision history moved to 28; neither is used here.)
//
// VBUS: the board wires VBUS to no pin of the chip's, so the core's VBUS sensing is off (GCCFG's VBDEN 0) and its
// B-session valid forced (GOTGCTL's BVALOEN and BVALOVAL, RM0433 57.14.1; not in ST's SVD), as TinyUSB's dcd_init and
// ST's USB_DevInit do; the PHY powered (GCCFG's PWRDWN 1, 57.14.15). The core's own pull-up on D+ (57.4.4).
//
// The core's errata (ES0392 Rev 16): 2.25.7, an empty IN packet may go out as another one (every revision): the driver
// arms each as the erratum says (DWC2_ZLP_WORKAROUND) on a chip whose DBGMCU_IDC.DEV_ID is 0x450, the STM32H742, H743,
// H750 and H753 (RM0433 60.5.8), ES0392's devices (its Table 1); a part that reads another ID (Renode's STM32H743, which
// has no DBGMCU and reads 0, and whose model of the core takes no notice of an empty packet armed behind a NAK) is armed
// plainly; 2.25.2, the transmit FIFO corrupted by register accesses in the
// middle of its write, and 2.25.5 and 2.25.6, the hidden and false ID-change interrupts: met by the driver's design
// (chipsharp_dwc2_usb.c); 2.2.13, DP and DM must not be loaded with more than 5 mA: the board's wiring; 2.25.1, the
// pull-up's drift over 10 years of transmitting: no workaround on OTG_HS2.
//
// The 1200-baud touch restarts the program (chipsharp_usb_reboot): the device off the bus (DCTL's SDIS), 10 ms, so that
// the PC sees it go, then a system reset (SCB_AIRCR's SYSRESETREQ, ARMv7-M ARM B3.2.6: armv7m_usb_system_reset). The
// board is flashed through the ST-LINK, which needs no touch; ST's ROM USB DFU (BOOT0) would need dfu-util and a driver:
// not this.

#include "stm32h743_chip.h"

// The core (RM0433 57.3, 57.13.1): its registers at 0x40080000 (ST's SVD: OTG2_HS_GLOBAL), 4 KB of FIFO RAM
#define USB_BASE OTG2_HS_GLOBAL_OTG_HS_GOTGCTL_ADDRESS
#define USB_FIFO_BYTES 4096u

// PA11 and PA12's alternate function OTG_FS_DM and OTG_FS_DP (DS12110 Table 10; ST's HAL: GPIO_AF10_OTG1_FS)
#define AF_OTG_FS 10u

// GOTGCTL's B-session valid override (RM0433 57.14.1: BVALOEN bit 6, BVALOVAL bit 7; not in ST's SVD)
#define GOTGCTL_BVALOEN (1u << 6)
#define GOTGCTL_BVALOVAL (1u << 7)

// chipsharp_dwc2_usb_start's options: the turnaround time for an AHB clock of 30 MHz and more, 9 (RM0433 57.14.4, Table
// 528: HCLK is 200 MHz), and ES0392 2.25.7's empty IN packets
#define DWC2_TRDT(value) ((value) << 10)
#define DWC2_ZLP_WORKAROUND (1u << 0)
#define USB_TRDT 9u

// DBGMCU_IDC's DEV_ID (bits 11:0) of the devices of ES0392 (RM0433 60.5.8: "0x450: STM32H742, STM32H743/753 and
// STM32H750")
#define DEV_ID_MASK 0xfffu
#define DEV_ID_ES0392 0x450u

// PLL3 (above): the factors, and USBSEL's pll3_q_ck
#define PLL3_M 5u
#define PLL3_N 96u
#define PLL3_Q 10u
#define PLL3_P_R 2u
#define USBSEL_PLL3_Q 2u

// The longest the start waits for the supply and PLL3, in microseconds: a board without them goes on without USB
#define READY_LIMIT 10000u

// The touch's time off the bus before the reset
#define DISCONNECT_US 10000u

// chipsharp_dwc2_usb.c
void chipsharp_dwc2_usb_reset(u32 base);
void chipsharp_dwc2_usb_start(u32 base, u32 fifo_bytes, u32 options);
void chipsharp_dwc2_usb_connect(void);
void chipsharp_dwc2_usb_disconnect(void);
void chipsharp_dwc2_usb_interrupt(void);
int chipsharp_dwc2_usb_started(void);

// armv7m_usb.h's, below
u32 chipsharp_usb_microseconds(void);

// ---- Start-up ------------------------------------------------------------------------------------------------------

// Waits until the bits of the register at address are set, at most READY_LIMIT.
static void wait_ready(u32 address, u32 bits)
{
    u32 since = chipsharp_usb_microseconds();
    while ((*(volatile u32 *)address & bits) != bits && chipsharp_usb_microseconds() - since <= READY_LIMIT)
    {
    }
}

void stm32h743_usb_start(void)
{
    PWR_CR3 |= PWR_CR3_USB33DEN_MASK;
    wait_ready(PWR_CR3_ADDRESS, PWR_CR3_USB33RDY_MASK);

    RCC_PLLCKSELR = (RCC_PLLCKSELR & ~RCC_PLLCKSELR_DIVM3_MASK) | RCC_PLLCKSELR_DIVM3(PLL3_M);
    RCC_PLL3DIVR = RCC_PLL3DIVR_DIVN3(PLL3_N - 1u) | RCC_PLL3DIVR_DIVP3(PLL3_P_R - 1u) | RCC_PLL3DIVR_DIVQ3(PLL3_Q - 1u)
        | RCC_PLL3DIVR_DIVR3(PLL3_P_R - 1u);
    RCC_PLLCFGR = (RCC_PLLCFGR & ~(RCC_PLLCFGR_PLL3RGE_MASK | RCC_PLLCFGR_PLL3VCOSEL_MASK | RCC_PLLCFGR_PLL3FRACEN_MASK))
        | RCC_PLLCFGR_PLL3RGE(STM32H743_PLLRGE_4_8MHZ) | RCC_PLLCFGR_DIVQ3EN_MASK;
    RCC_CR |= RCC_CR_PLL3ON_MASK;
    wait_ready(RCC_CR_ADDRESS, RCC_CR_PLL3RDY_MASK);
    RCC_D2CCIP2R = (RCC_D2CCIP2R & ~RCC_D2CCIP2R_USBSRC_MASK) | RCC_D2CCIP2R_USBSRC(USBSEL_PLL3_Q);

    RCC_AHB1ENR |= RCC_AHB1ENR_USB2OTGEN_MASK;
    (void)RCC_AHB1ENR;
    RCC_AHB1LPENR &= ~RCC_AHB1LPENR_USB2OTGHSULPILPEN_MASK;
    stm32_alternate(STM32H743VI_PIN_PA11, AF_OTG_FS, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);
    stm32_alternate(STM32H743VI_PIN_PA12, AF_OTG_FS, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);

    chipsharp_dwc2_usb_reset(USB_BASE);
    OTG2_HS_GLOBAL_OTG_HS_GCCFG = OTG2_HS_GLOBAL_OTG_HS_GCCFG_PWRDWN_MASK;
    OTG2_HS_GLOBAL_OTG_HS_GOTGCTL |= GOTGCTL_BVALOEN | GOTGCTL_BVALOVAL;
    u32 erratum = (DBGMCU_IDC & DEV_ID_MASK) == DEV_ID_ES0392 ? DWC2_ZLP_WORKAROUND : 0u;
    chipsharp_dwc2_usb_start(USB_BASE, USB_FIFO_BYTES, DWC2_TRDT(USB_TRDT) | erratum);
    armv7m_enable_irq(STM32H743VI_IRQ_OTG_FS);
    chipsharp_dwc2_usb_connect();
}

void chipsharp_isr_irq101(void)
{
    chipsharp_dwc2_usb_interrupt();
    armv7m_wake();
}

// ---- What the shared USB code asks of the chip -----------------------------------------------------------------------

// The masks, the console's waits and the time: the ARMv7-M base's
#include "armv7m_usb.h"

// The 1200-baud touch: the program starts again (the PC sees the device go and come back).
__attribute__((noreturn)) void chipsharp_usb_reboot(void)
{
    chipsharp_dwc2_usb_disconnect();
    u32 since = chipsharp_usb_microseconds();
    while (chipsharp_usb_microseconds() - since < DISCONNECT_US)
    {
    }

    armv7m_usb_system_reset();
}

// ---- The console's functions of the hardware contract, the program's end -----------------------------------------------

// armv7m_usb_console.h's, on the core's interrupt (OTG_FS, IRQ 101) and the DWC2 driver; SysTick's interrupt off at the
// end (SysTick counts the time), and PRIMASK set before the PWM and DAC outputs go off at a fault
#define ARMV7M_USB_IRQ STM32H743VI_IRQ_OTG_FS
#define ARMV7M_USB_POLL() chipsharp_dwc2_usb_interrupt()
#define ARMV7M_USB_STARTED() chipsharp_dwc2_usb_started()
#define ARMV7M_USB_BEFORE_HALT stm32h743_usb_before_halt
#define ARMV7M_USB_QUIET_SYSTICK 1
#define ARMV7M_USB_FAULT_PRIMASK 1
#include "armv7m_usb_console.h"
