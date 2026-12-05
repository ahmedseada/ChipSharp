// ChipSharp runtime for ARMv7-M chips: the time since start-up, counted on SysTick (ARMv7-M ARM B3.3), which every
// Cortex-M3, M4, M7 and M33 has, for the clock (DateTime.Now, Stopwatch, Environment.TickCount64), the delays and the
// timer event (armv7m_time.c).
//
//   armv7m_systick_start   SysTick counting the core's clock (CLKSOURCE 1) from now on, down from the reload, its
//                          interrupt at the end of each round; the chip runtime's chipsharp_chip_init calls it once the
//                          core runs at its speed
//   armv7m_microseconds    the microseconds since then, 64 bits
//   chipsharp_isr_systick  SysTick's interrupt (exception 15): counts the round that has just ended, unless a read of
//                          the time since its last run counted it already
//
// A round is the core's megahertz times a power of two, 2^shift microseconds, as many as fit in SysTick's 24 bits (at
// 72 MHz, 72 * 2^17 counts, 131 ms): the time is then the rounds, shifted, and the counts of this round divided by the
// megahertz, exactly. The count goes down; its position in the round goes up, and a position below the last one read
// means a round has passed: each read counts it, so the time needs no look at SysTick's pending bit. The interrupt comes
// once a round, as the count goes from 1 to 0 (ARMv7-M ARM B3.3.1), and counts that round when no read since its last
// run has: its own read alone cannot tell, as it comes the same few cycles after the reload each round, so with nothing
// else reading the clock between two runs (a program asleep in Console.Read, or a wait whose alarm is armed more than a
// round ahead) its position is no lower than the one before, and the round would be lost. With the runtime's interrupts
// masked longer than a round, and nothing reading the clock meanwhile, a round is still lost (the delays read it all the
// time they poll).

#include "armv7m.h"

static u32 per_microsecond; // SysTick's counts a microsecond: the core's megahertz
static u32 shift;           // a round is 2^shift microseconds
static u32 reload;          // the round's counts, less 1: SysTick's reload
static u32 rounds;          // the rounds since start-up (2^32 of them are 17 years at 72 MHz)
static u32 last;            // the position in the round when the count was last read
static u32 counted;         // a read since the interrupt's last run counted a round: the one the next run is for

void armv7m_systick_start(u32 core_hz)
{
    per_microsecond = core_hz / 1000000u;
    shift = 0;
    while ((per_microsecond << (shift + 1u)) <= 0x1000000u)
    {
        shift++;
    }

    reload = (per_microsecond << shift) - 1u;
    rounds = 0;
    last = 0;
    counted = 0;
    ARMV7M_SYST_CSR = 0;
    ARMV7M_SYST_RVR = reload;
    ARMV7M_SYST_CVR = 0; // the count starts again at the reload, at the next tick
    ARMV7M_SYST_CSR = ARMV7M_SYST_CSR_CLKSOURCE | ARMV7M_SYST_CSR_TICKINT | ARMV7M_SYST_CSR_ENABLE;

    // the count is 0 until SysTick loads the reload, at its next tick: read at 0, the round's end, the first position
    // would be the round's last and the next one a new round's, the clock a round ahead from the start. A few tries, so
    // that a SysTick that never loads (a simulator's) does not stop the start-up
    for (u32 tries = 0; tries < 64u && ARMV7M_SYST_CVR == 0; tries++)
    {
    }

    last = reload - ARMV7M_SYST_CVR;
    if (last == reload)
    {
        last = 0;
    }
}

u64 armv7m_microseconds(void)
{
    u32 mask = armv7m_mask();
    u32 position = reload - ARMV7M_SYST_CVR;
    if (position < last)
    {
        rounds++;
        counted = 1;
    }

    last = position;
    u64 microseconds = ((u64)rounds << shift) + position / per_microsecond;
    armv7m_unmask(mask);
    return microseconds;
}

// SysTick's interrupt: the round that has just ended counted, unless a read since the last run counted it already
// (one that came after the reload, with this interrupt held back meanwhile). The count read here is at the new round's
// start; one still at 0 (an emulator that runs the interrupt before the reload) is that start too, not the end of the
// round just counted.
void chipsharp_isr_systick(void)
{
    u32 mask = armv7m_mask();
    u32 position = reload - ARMV7M_SYST_CVR;
    if (counted == 0)
    {
        rounds++;
    }

    counted = 0;
    last = position == reload ? 0 : position;
    armv7m_unmask(mask);
}
