// ChipSharp runtime for the nRF52840: what this chip needs on top of the ARMv7-M base, the part every program has: its
// start-up (Nordic's workarounds for its revision, the 32 MHz crystal), the microseconds since start-up and the alarm
// on TIMER1, and what runs before the program stops. The delays, the clock (DateTime.Now, Stopwatch) and the timer
// event are the base's (armv7m_time.c), on these microseconds and this alarm.
//
// Freestanding: no C library, and no header but ChipSharp's hardware contract, the base's armv7m.h, and the chip's
// registers, interrupts and pins as ChipSharp.Chips writes them from Nordic's SVD and chips/nrf52840.json;
// nrf52840_chip.h has what the files share. The facts and their sources are in targets/chip/nrf52840.json.
//
//   chipsharp_chip_init     start-up (the base's chipsharp_start runs it before the program, VTOR already at the
//                           program's table): the workarounds of Nordic's SystemInit for this chip's revision; which
//                           pins UICR leaves the program; every interrupt off and none pending (a bootloader that
//                           started the program may have left one); the 32 MHz crystal started (HFXO: TASKS_HFCLKSTART,
//                           then EVENTS_HFCLKSTARTED), so that HFCLK, the peripherals' 16 MHz, is the crystal's; TIMER1
//                           counting microseconds; in a program linked for the SoftDevice (a program that uses Ble:
//                           nrf52840_ble.c, only in such a build), the SoftDevice below the program checked before any
//                           interrupt is on; on a board whose console is the USB port, USB started last
//                           (nrf52840_usb_start)
//   armv7m_microseconds     the microseconds since start-up, 64 bits: TIMER1's count (its CAPTURE[0] task copies it
//                           into CC[0]) and its rounds; it replaces the base's armv7m_systick.c, which this runtime
//                           does not build: "The SysTick's clock will only tick when the CPU is running or when the
//                           system is in debug interface mode" (PS "CPU"), and the delays sleep (WFI)
//   chipsharp_alarm_set     the base's alarm: TIMER1's CC[1] compares its count with the microsecond asked for, at most
//                           2^30 microseconds ahead; a time that has passed makes TIMER1's interrupt pending, so that
//                           its handler comes at once
//   chipsharp_isr_irq9      TIMER1's interrupt: a round counted (CC[2]), the alarm's flag cleared, then the base's
//                           armv7m_alarm (the timer event when its time has come, a delay woken, the alarm armed again)
//   chipsharp_before_halt   what runs before the program stops (it ended, or failed): what UARTE0 still sends goes out;
//                           the base then turns every interrupt off (chipsharp_halt). On a board whose console is the
//                           USB port (nrf52840_usb.c, only in such a build) what that console holds goes out, and the
//                           chip answers the PC for ever instead
//
// TIMER1 (PS "TIMER"): MODE Timer, BITMODE 32 bits, PRESCALER 4 (16 MHz / 2^4: 1 MHz), started once and never stopped:
// its count is the microseconds' low 32 bits. The CAPTURE[0] task copies the count into CC[0], which the clock reads;
// CC[1] is the alarm, its COMPARE[1] interrupt on only while a deadline waits; CC[2] is 0, so that COMPARE[2] comes as
// the count goes round (every 2^32 microseconds, 71.6 minutes), and its interrupt reads the time, which counts the
// round. TIMER1 counts HFCLK, which runs while the core sleeps (a running TIMER asks for it), so the time goes on
// through the delays' WFI.

#include "nrf52840_chip.h"

#if __has_include("nrf52840_usb_console.h")
// the board's console is its USB port ("consolePort": "usb", nrf52840_usb.c): started with the chip, and answering the
// PC after the program's end, so that the PC can always reboot the chip into its bootloader
#define NRF52840_USB_CONSOLE 1 // the build's marker of the USB console (Nrf52840Runtime adds it for such a board alone)
void nrf52840_usb_start(void);
void nrf52840_usb_before_halt(void);
#endif

#if __has_include("nrf52840_ble.h")
// a program that uses Ble, linked for the SoftDevice S140 6.1.1 below it (nrf52840_ble.c): the start-up checks that the
// board has it, before it turns any interrupt on (with no SoftDevice, the MBR forwards them into erased flash)
#include "nrf52840_ble.h"
#endif

// The furthest ahead the alarm is armed, in microseconds: well within the 32-bit count's round, so that a compare is
// never a round late
#define AHEAD_MAX 0x40000000u

// TIMER1's interrupts: COMPARE[1] (bit 17 of INTENSET), the alarm; COMPARE[2] (bit 18), the count's round
#define ALARM TIMER1_INTENSET_COMPARE1_MASK
#define ROUND TIMER1_INTENSET_COMPARE2_MASK

u64 nrf_usable_pins;

// ---- Nordic's workarounds
// --------------------------------------------------------------------------------------------

// The words of FICR nrf52_erratas.h reads: the part (8 on an nRF52840) and its revision (0, the first, up)
#define FICR_WORD(address) (*(volatile u32 *)(address))
#define PART FICR_WORD(NRF52840_FICR_VARIANT_ADDRESS)
#define REVISION FICR_WORD(NRF52840_FICR_REVISION_ADDRESS)

// The registers SystemInit writes that the SVD does not name, by their addresses (system_nrf52.c)
#define REG(address) (*(volatile u32 *)(address))

// What the MDK's SystemInit (system_nrf52.c, nrfx v4.7.1) does for an nRF52840, as nrf52_erratas.h says which anomaly
// each revision has: 36, 66 and 136 on all of them; 98, 103, 115 and 120 on the first (revision 0, engineering A);
// configuration 249 (the APPROTECT register loaded from UICR) from revision 5 on. A chip that is not an nRF52840 (a
// simulator's, whose FICR reads 0) gets none.
static void workarounds(void)
{
    if (PART != NRF52840_ERRATA_PART)
    {
        return;
    }

    u32 revision = REVISION;

    // anomaly 36, "CLOCK: Some registers are not reset when expected"
    NRF_CLEAR(CLOCK_EVENTS_DONE);
    NRF_CLEAR(CLOCK_EVENTS_CTTO);
    CLOCK_CTIV = 0;

    // anomaly 66, "TEMP: Linearity specification not met with default settings": FICR's calibration into TEMP
    TEMP_A0 = FICR_TEMP_A0;
    TEMP_A1 = FICR_TEMP_A1;
    TEMP_A2 = FICR_TEMP_A2;
    TEMP_A3 = FICR_TEMP_A3;
    TEMP_A4 = FICR_TEMP_A4;
    TEMP_A5 = FICR_TEMP_A5;
    TEMP_B0 = FICR_TEMP_B0;
    TEMP_B1 = FICR_TEMP_B1;
    TEMP_B2 = FICR_TEMP_B2;
    TEMP_B3 = FICR_TEMP_B3;
    TEMP_B4 = FICR_TEMP_B4;
    TEMP_B5 = FICR_TEMP_B5;
    TEMP_T0 = FICR_TEMP_T0;
    TEMP_T1 = FICR_TEMP_T1;
    TEMP_T2 = FICR_TEMP_T2;
    TEMP_T3 = FICR_TEMP_T3;
    TEMP_T4 = FICR_TEMP_T4;

    if (revision == 0)
    {
        // anomaly 98, "NFCT: Not able to communicate with the peer"
        REG(0x4000568Cu) = 0x00038148u;
        // anomaly 103, "CCM: Wrong reset value of CCM MAXPACKETSIZE"
        CCM_MAXPACKETSIZE = 0xFBu;
        // anomaly 115, "RAM: RAM content cannot be trusted upon waking up from System ON Idle or System OFF mode"
        REG(0x40000EE4u) = (REG(0x40000EE4u) & 0xFFFFFFF0u) | (FICR_WORD(0x10000258u) & 0x0000000Fu);
        // anomaly 120, "QSPI: Data read or written is corrupted"
        REG(0x40029640u) = 0x200u;
    }

    // anomaly 136, "System: Bits in RESETREAS are set when they should not be": the other bits cleared after a pin
    // reset
    if ((POWER_RESETREAS & POWER_RESETREAS_RESETPIN_MASK) != 0)
    {
        POWER_RESETREAS = ~POWER_RESETREAS_RESETPIN_MASK;
    }

    // configuration 249 (system_nrf52_approtect.h): the APPROTECT register's software branch loaded from UICR, so that
    // a chip whose UICR opens the debug port (HwDisabled) keeps it open after a reset
    if (revision >= 5)
    {
        APPROTECT_DISABLE = UICR_APPROTECT;
    }
}

// The pins UICR leaves the program (PS "UICR"): every one but P0.18 when PSELRESET[0] makes it the reset pin (PIN 18,
// PORT 0, CONNECT 0), and P0.09 and P0.10 while NFCPINS' PROTECT keeps them the NFC antenna's.
static void find_usable_pins(void)
{
    u64 pins = NRF52840_PINS;
    if ((UICR_PSELRESET0 & (UICR_PSELRESET0_CONNECT_MASK | UICR_PSELRESET0_PORT_MASK | UICR_PSELRESET0_PIN_MASK))
        == NRF52840_PIN_P0_18)
    {
        pins &= ~(1ull << NRF52840_PIN_P0_18);
    }

    if ((UICR_NFCPINS & UICR_NFCPINS_PROTECT_MASK) == UICR_NFCPINS_PROTECT_NFC)
    {
        pins &= ~((1ull << NRF52840_PIN_P0_09) | (1ull << NRF52840_PIN_P0_10));
    }

    nrf_usable_pins = pins;
}

// ---- Start-up
// --------------------------------------------------------------------------------------------------------

// The NVIC's registers of a bit an interrupt: one word for each 32
#define NVIC_WORDS ((CHIPSHARP_ARMV7M_VECTORS + 31u) / 32u)

void chipsharp_chip_init(void)
{
    workarounds();
    find_usable_pins();

    // a bootloader turns its interrupts off before it starts the program (Adafruit's bootloader_app_start); a program
    // started otherwise (a debugger's reset) has none on: either way, none on and none pending from here
    for (u32 word = 0; word < NVIC_WORDS; word++)
    {
        ARMV7M_NVIC_ICER[word] = 0xffffffffu;
        ARMV7M_NVIC_ICPR[word] = 0xffffffffu;
    }

    // the 32 MHz crystal: HFCLK from it from now on (PS "CLOCK": HFXO started by TASKS_HFCLKSTART, ready at
    // EVENTS_HFCLKSTARTED); a board whose crystal does not start stays here
    NRF_CLEAR(CLOCK_EVENTS_HFCLKSTARTED);
    NRF_TRIGGER(CLOCK_TASKS_HFCLKSTART);
    while (CLOCK_EVENTS_HFCLKSTARTED == 0)
    {
    }

    NRF_CLEAR(CLOCK_EVENTS_HFCLKSTARTED);

    // TIMER1: the microseconds, from 0
    NRF_TRIGGER(TIMER1_TASKS_STOP);
    TIMER1_INTENCLR = 0xffffffffu;
    TIMER1_SHORTS = 0;
    TIMER1_MODE = TIMER1_MODE_MODE_Timer;
    TIMER1_BITMODE = TIMER1_BITMODE_BITMODE__32Bit;
    TIMER1_PRESCALER = NRF52840_TIMER_PRESCALER_1MHZ;
    NRF_TRIGGER(TIMER1_TASKS_CLEAR);
    TIMER1_CC2 = 0;
    NRF_CLEAR(TIMER1_EVENTS_COMPARE1);
    NRF_CLEAR(TIMER1_EVENTS_COMPARE2);
    TIMER1_INTENSET = ROUND;
    NRF_TRIGGER(TIMER1_TASKS_START);
#if defined(NRF52840_BLE)
    // the SoftDevice's information structure, or the console's one line and the failure stop (which needs TIMER1's
    // count, for the last byte's time, and no interrupt)
    nrf52840_ble_check_softdevice();
#endif
    armv7m_enable_irq(NRF52840_IRQ_TIMER1);
#if defined(NRF52840_USB_CONSOLE)
    nrf52840_usb_start(); // the console on the USB port: the PC sees the device once VBUS is there
#endif
}

// ---- The time
// --------------------------------------------------------------------------------------------------------

static u32 rounds; // the count's rounds since start-up
static u32 last;   // the count when it was last read

// The count (CAPTURE[0] into CC[0]) and the rounds: a count below the last one read means the count went round, and
// COMPARE[2]'s interrupt reads it once a round at least. With the runtime's interrupts masked, so that a handler's read
// does not come between the capture and its CC[0].
u64 armv7m_microseconds(void)
{
    u32 mask = armv7m_mask();
    NRF_TRIGGER(TIMER1_TASKS_CAPTURE0);
    u32 count = TIMER1_CC0;
    if (count < last)
    {
        rounds++;
    }

    last = count;
    u64 microseconds = ((u64)rounds << 32) | count;
    armv7m_unmask(mask);
    return microseconds;
}

// ---- The alarm
// -------------------------------------------------------------------------------------------------------

// The runtime's interrupts are masked (the base calls this from its arm). TIMER1's count is the microseconds' low 32
// bits, so the compare comes when the microseconds reach at; one that has come already makes the interrupt pending.
void chipsharp_alarm_set(u64 at)
{
    if (at == ARMV7M_NEVER)
    {
        TIMER1_INTENCLR = ALARM;
        return;
    }

    u64 now = armv7m_microseconds();
    if (at <= now)
    {
        armv7m_pend_irq(NRF52840_IRQ_TIMER1);
        return;
    }

    u64 ahead = at - now;
    TIMER1_CC1 = (u32)now + (u32)(ahead > AHEAD_MAX ? AHEAD_MAX : ahead);
    NRF_CLEAR(TIMER1_EVENTS_COMPARE1);
    TIMER1_INTENSET = ALARM;

    // the count may have passed the compare while it was written: then the interrupt now
    if (armv7m_microseconds() >= at)
    {
        armv7m_pend_irq(NRF52840_IRQ_TIMER1);
    }
}

// TIMER1's interrupt (IRQ 9): the count's round (COMPARE[2]: the time read, which counts it), the alarm's compare (or a
// pending made by the alarm), then the base's alarm.
void chipsharp_isr_irq9(void)
{
    if (TIMER1_EVENTS_COMPARE2 != 0)
    {
        NRF_CLEAR(TIMER1_EVENTS_COMPARE2);
        (void)armv7m_microseconds();
    }

    NRF_CLEAR(TIMER1_EVENTS_COMPARE1);
    armv7m_alarm();
}

// ---- The program's end
// -----------------------------------------------------------------------------------------------

void chipsharp_before_halt(void)
{
    nrf_uarte_finish();
#if defined(NRF52840_USB_CONSOLE)
    nrf52840_usb_before_halt(); // what the USB console holds, then the PC answered for ever
#endif
}
