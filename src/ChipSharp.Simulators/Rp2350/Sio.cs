// Ported to C# from c1570/rp2350js src/sio_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: C# names and types (offsets and the GPIO registers uints; a written value a
// long, the JavaScript number as the chip gives it: the core's uint32, or the int32 a byte or halfword write makes; a
// read gives the uint32 the core's register keeps of the number; mtime's base, nanoseconds and tick length doubles, as
// JavaScript's numbers); MtimecmpAlarmCallback's fire is an Action given to the alarm; the class implements IM33Sio, the
// coprocessors' seam (P3's), whose writes are uint32s. No save-state code (transferState). Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// rp2350js's SIO (datasheet 3.1): the GPIO outputs and output enables (GPIO 0 to 31, and GPIO 32 to 47 with the QSPI
/// pins in the HI registers), the spinlocks, the RISC-V platform timer (mtime and each core's mtimecmp), and each core's
/// divider, interpolators and inter-core FIFO ends (<see cref="RPSIOCore"/>).
/// </summary>
public sealed class RP2350SIO : IM33Sio
{
    private const uint CPUID = 0x000;

    // RISC-V platform timer (mtime/mtimecmp), memory-mapped via SIO. mtime is
    // shared between cores; mtimecmp/mtimecmph are core-local (RP2350 datasheet
    // / hardware_regs/sio.h). The interrupt (SIO_IRQ_MTIMECMP) is asserted
    // whenever mtime >= mtimecmp, and is what tud_task()'s scheduling loop (and
    // other periodic bare-metal polling) relies on to wake from `wfi`.
    private const uint MTIME_CTRL = 0x1a4;
    private const uint MTIME = 0x1b0;
    private const uint MTIMEH = 0x1b4;
    private const uint MTIMECMP = 0x1b8;
    private const uint MTIMECMPH = 0x1bc;
    private const uint MTIME_CTRL_EN = 1 << 0;
    private const uint MTIME_CTRL_FULLSPEED = 1 << 1;
    private const double MTIME_FREQUENCY = 1_000_000; // 1 MHz tick rate (functional approximation)
    private const double MTIME_NANOS_PER_TICK = 1e9 / MTIME_FREQUENCY;
    private const double TWO32 = 0x100000000;

    // Beyond this many ticks a compare value is unreachable in practice (and no longer exact as a double).
    private const double MTIME_MAX_SCHEDULABLE_TICKS = 9007199254740992; // 2**53

    // GPIO
    private const uint GPIO_IN = 0x004; // Input value for GPIO pins
    private const uint GPIO_HI_IN = 0x008; // Input value for QSPI pins

    private const uint GPIO_OUT = 0x010; // GPIO output value
    private const uint GPIO_OUT_SET = 0x018; // GPIO output value set
    private const uint GPIO_OUT_CLR = 0x020; // GPIO output value clear
    private const uint GPIO_OUT_XOR = 0x028; // GPIO output value XOR
    private const uint GPIO_OE = 0x030; // GPIO output enable
    private const uint GPIO_OE_SET = 0x038; // GPIO output enable set
    private const uint GPIO_OE_CLR = 0x040; // GPIO output enable clear
    private const uint GPIO_OE_XOR = 0x048; // GPIO output enable XOR

    private const uint GPIO_HI_OUT = 0x014; // GPIO32..47, QSPI, USB output value
    private const uint GPIO_HI_OUT_SET = 0x01c; // GPIO32..47, QSPI, USB output value set
    private const uint GPIO_HI_OUT_CLR = 0x024; // GPIO32..47, QSPI, USB output value clear
    private const uint GPIO_HI_OUT_XOR = 0x02c; // GPIO32..47, QSPI, USB output value XOR
    private const uint GPIO_HI_OE = 0x034; // GPIO32..47, QSPI, USB output enable
    private const uint GPIO_HI_OE_SET = 0x03c; // GPIO32..47, QSPI, USB output enable set
    private const uint GPIO_HI_OE_CLR = 0x044; // GPIO32..47, QSPI, USB output enable clear
    private const uint GPIO_HI_OE_XOR = 0x04c; // GPIO32..47, QSPI, USB output enable XOR

    private const long GPIO_MASK = 0x3fffffff;

    //SPINLOCK
    private const uint SPINLOCK_ST = 0x5c;
    private const uint SPINLOCK0 = 0x100;
    private const uint SPINLOCK31 = 0x17c;

    private readonly RP2350 _rpchip;

    // mtime: shared free-running 64-bit counter, derived from the simulation clock:
    // mtime = mtimeBaseValue + whole ticks since mtimeBaseNanos (while enabled).
    // mtimecmp/mtimecmph are core-local per the datasheet.
    private double _mtimeBaseValue;
    private double _mtimeBaseNanos;
    private bool _mtimeEnabled = true;

    // Length of one mtime tick, in nanoseconds: 1000 at 1 MHz, or 1e9/clkSys
    // when MTIME_CTRL.FULLSPEED runs the timer directly from the system clock.
    private double _mtimeNanosPerTick = MTIME_NANOS_PER_TICK;
    private uint _mtimeCtrl = 0x0000000d; // reset value: DBGPAUSE_CORE1/0=1, FULLSPEED=0, EN=1
    private readonly IAlarm _mtimecmpAlarm0;
    private readonly IAlarm _mtimecmpAlarm1;
    private readonly uint[] _mtimecmpLow = [0xffffffff, 0xffffffff];

    // The datasheet resets mtimecmph to 0xffffffff too; 0 keeps lo-only writes working and
    // the compare value (0xffffffff ticks, ~71 minutes) is just as unreachable in practice.
    private readonly uint[] _mtimecmpHigh = [0, 0];

    // Fields rather than constructor locals so transferState() can save each FIFO
    // exactly once: both cores share them (one core's rx is the other's tx).
    private readonly FIFO _rxFIFO = new(8);
    private readonly FIFO _txFIFO = new(8);

    public RP2350SIO(RP2350 rpchip, int sioProc0Irq, int sioProc1Irq, int? sioMtimecmpIrq = null)
    {
        ArgumentNullException.ThrowIfNull(rpchip);
        _rpchip = rpchip;
        Sio_proc0_irq = sioProc0Irq;
        Sio_proc1_irq = sioProc1Irq;
        Sio_mtimecmp_irq = sioMtimecmpIrq ?? sioProc0Irq;
        SioCore =
        [
            new RPSIOCore(rpchip, _rxFIFO, _txFIFO, sioProc0Irq, sioProc1Irq, 0, 1),
            new RPSIOCore(rpchip, _txFIFO, _rxFIFO, sioProc1Irq, sioProc0Irq, 1, 0),
        ];

        _mtimecmpAlarm0 = rpchip.Clock.CreateAlarm(() => MtimecmpReached(0));
        _mtimecmpAlarm1 = rpchip.Clock.CreateAlarm(() => MtimecmpReached(1));
    }

    public int Sio_proc0_irq { get; }

    public int Sio_proc1_irq { get; }

    public int Sio_mtimecmp_irq { get; }

    public uint GpioValue { get; set; }

    public uint GpioOutputEnable { get; set; }

    public uint GpioHiValue { get; set; }

    public uint GpioHiOutputEnable { get; set; }

    public uint SpinLock { get; set; }

    public RPSIOCore[] SioCore { get; }

    private IAlarm MtimecmpAlarm(int cpuCore) => cpuCore == 0 ? _mtimecmpAlarm0 : _mtimecmpAlarm1;

    private double MtimeNow()
    {
        if (!_mtimeEnabled)
        {
            return _mtimeBaseValue;
        }

        var elapsed = _rpchip.Clock.Nanos - _mtimeBaseNanos;
        return _mtimeBaseValue + Math.Floor(elapsed / _mtimeNanosPerTick);
    }

    private void SetMtime(double value)
    {
        _mtimeBaseValue = value;
        _mtimeBaseNanos = _rpchip.Clock.Nanos;
        UpdateMtimecmp(0);
        UpdateMtimecmp(1);
    }

    private double MtimecmpValue(int cpuCore) =>
        // The explicit >>> 0 keeps the halves unsigned even if a caller/transpile
        // path narrows them to int32_t.
        (double)_mtimecmpHigh[cpuCore] * TWO32 + _mtimecmpLow[cpuCore];

    /// <summary>Alarm callback: mtime has reached this core's mtimecmp.</summary>
    public void MtimecmpReached(int cpuCore)
    {
        _rpchip.SetInterruptCore(Sio_mtimecmp_irq, true, cpuCore);
        _rpchip.Core[cpuCore].SetTimerInterrupt(true);
    }

    /// <summary>
    /// Re-evaluates the level-sensitive mtime >= mtimecmp condition for a core and schedules the crossing. Called
    /// whenever mtime, mtimecmp or MTIME_CTRL change (writing mtimecmp is how firmware acknowledges and reschedules the
    /// tick).
    /// </summary>
    private void UpdateMtimecmp(int cpuCore)
    {
        var alarm = MtimecmpAlarm(cpuCore);
        alarm.Cancel();
        var compare = MtimecmpValue(cpuCore);
        var reached = MtimeNow() >= compare;
        _rpchip.SetInterruptCore(Sio_mtimecmp_irq, reached, cpuCore);
        _rpchip.Core[cpuCore].SetTimerInterrupt(reached);
        if (
            !reached &&
            _mtimeEnabled &&
            compare - _mtimeBaseValue < MTIME_MAX_SCHEDULABLE_TICKS)
        {
            var sinceBase = _rpchip.Clock.Nanos - _mtimeBaseNanos;
            var delta = (compare - _mtimeBaseValue) * _mtimeNanosPerTick - sinceBase;
            alarm.Schedule(delta);
        }
    }

    public uint ReadUint32(uint offset, int cpuCore)
    {
        if (offset >= SPINLOCK0 && offset <= SPINLOCK31)
        {
            var bitIndexMask = 1u << (int)((offset - SPINLOCK0) / 4);
            if ((SpinLock & bitIndexMask) != 0)
            {
                return 0;
            }

            SpinLock |= bitIndexMask;
            return bitIndexMask;
        }

        switch (offset)
        {
            case GPIO_IN:
                return _rpchip.GpioValues(0);
            case GPIO_HI_IN:
            {
                // RP2350: QSPI pins at bits 31:26, GPIO32+ at bits 25:0.
                // QSPI_SCLK=bit31, QSPI_SS=bit27, QSPI_SD0=bit28, QSPI_SD1=bit29.
                var qspi = _rpchip.Qspi;
                var result = 0u;
                for (var qspiIndex = 0; qspiIndex < qspi.Length; qspiIndex++)
                {
                    if (qspi[qspiIndex].InputValue)
                    {
                        result |= 1u << qspiIndex;
                    }
                }

                result <<= 26;
                result |= _rpchip.GpioValues(32);
                return result;
            }

            case GPIO_OUT:
                return GpioValue;
            case GPIO_OE:
                return GpioOutputEnable;
            case GPIO_HI_OUT:
                return GpioHiValue;
            case GPIO_HI_OE:
                return GpioHiOutputEnable;
            case GPIO_OUT_SET:
            case GPIO_OUT_CLR:
            case GPIO_OUT_XOR:
            case GPIO_OE_SET:
            case GPIO_OE_CLR:
            case GPIO_OE_XOR:
            case GPIO_HI_OUT_SET:
            case GPIO_HI_OUT_CLR:
            case GPIO_HI_OUT_XOR:
            case GPIO_HI_OE_SET:
            case GPIO_HI_OE_CLR:
            case GPIO_HI_OE_XOR:
                return 0; // TODO verify with silicone
            case CPUID:
                return (uint)cpuCore;
            case SPINLOCK_ST:
                return SpinLock;
            case MTIME_CTRL:
                return _mtimeCtrl;
            case MTIME:
                return Js.ToUint32(Math.Floor(MtimeNow()) % TWO32);
            case MTIMEH:
                return Js.ToUint32(Math.Floor(MtimeNow() / TWO32));
            case MTIMECMP:
                return _mtimecmpLow[cpuCore];
            case MTIMECMPH:
                return _mtimecmpHigh[cpuCore];
        }

        // Divider, Interpolator, FIFO get handled per core in sio-core
        return SioCore[cpuCore].ReadUint32(offset);
    }

    void IM33Sio.WriteUint32(uint offset, uint value, int core) => WriteUint32(offset, value, core);

    public void WriteUint32(uint offset, long value, int cpuCore)
    {
        if (offset >= SPINLOCK0 && offset <= SPINLOCK31)
        {
            var bitIndexMask = ~(1u << (int)((offset - SPINLOCK0) / 4));
            SpinLock &= bitIndexMask;
            return;
        }

        var prevGpioValue = GpioValue;
        var prevGpioOutputEnable = GpioOutputEnable;
        var prevGpioHiValue = GpioHiValue;
        var prevGpioHiOutputEnable = GpioHiOutputEnable;
        switch (offset)
        {
            case GPIO_OUT:
                GpioValue = (uint)(value & GPIO_MASK);
                break;
            case GPIO_OUT_SET:
                GpioValue |= (uint)(value & GPIO_MASK);
                break;
            case GPIO_OUT_CLR:
                GpioValue &= ~Js.ToUint32(value);
                break;
            case GPIO_OUT_XOR:
                GpioValue ^= (uint)(value & GPIO_MASK);
                break;
            case GPIO_OE:
                GpioOutputEnable = (uint)(value & GPIO_MASK);
                break;
            case GPIO_OE_SET:
                GpioOutputEnable |= (uint)(value & GPIO_MASK);
                break;
            case GPIO_OE_CLR:
                GpioOutputEnable &= ~Js.ToUint32(value);
                break;
            case GPIO_OE_XOR:
                GpioOutputEnable ^= (uint)(value & GPIO_MASK);
                break;
            case GPIO_HI_OUT:
                GpioHiValue = (uint)(value & GPIO_MASK);
                break;
            case GPIO_HI_OUT_SET:
                GpioHiValue |= (uint)(value & GPIO_MASK);
                break;
            case GPIO_HI_OUT_CLR:
                GpioHiValue &= ~Js.ToUint32(value);
                break;
            case GPIO_HI_OUT_XOR:
                GpioHiValue ^= (uint)(value & GPIO_MASK);
                break;
            case GPIO_HI_OE:
                GpioHiOutputEnable = (uint)(value & GPIO_MASK);
                break;
            case GPIO_HI_OE_SET:
                GpioHiOutputEnable |= (uint)(value & GPIO_MASK);
                break;
            case GPIO_HI_OE_CLR:
                GpioHiOutputEnable &= ~Js.ToUint32(value);
                break;
            case GPIO_HI_OE_XOR:
                GpioHiOutputEnable ^= (uint)(value & GPIO_MASK);
                break;
            case MTIME_CTRL:
            {
                const uint timingMask = MTIME_CTRL_EN | MTIME_CTRL_FULLSPEED;
                var bits = Js.ToUint32(value);
                var timingChanged = (bits & timingMask) != (_mtimeCtrl & timingMask);
                _mtimeCtrl = bits;
                // Redundant writes (or DBGPAUSE-only changes) must not cancel and
                // reschedule both mtimecmp alarms — some firmware does this in a loop.
                if (!timingChanged)
                {
                    break;
                }

                var enable = (bits & MTIME_CTRL_EN) != 0;
                // Rebase so the count is continuous across the enable change.
                _mtimeBaseValue = MtimeNow();
                _mtimeBaseNanos = _rpchip.Clock.Nanos;
                _mtimeEnabled = enable;
                // FULLSPEED runs mtime from the system clock instead of the 1 MHz
                // system-level timer tick. The rebase above captured the count at the
                // old rate, so changing the tick length here leaves mtime continuous.
                _mtimeNanosPerTick =
                    (bits & MTIME_CTRL_FULLSPEED) != 0 ? 1e9 / _rpchip.ClkSys : MTIME_NANOS_PER_TICK;
                UpdateMtimecmp(0);
                UpdateMtimecmp(1);
                break;
            }

            case MTIME:
                SetMtime(Math.Floor(MtimeNow() / TWO32) * TWO32 + Js.ToUint32(value));
                break;
            case MTIMEH:
                SetMtime(Js.ToUint32(value) * TWO32 + (Math.Floor(MtimeNow()) % TWO32));
                break;
            case MTIMECMPH:
                _mtimecmpHigh[cpuCore] = Js.ToUint32(value);
                UpdateMtimecmp(cpuCore);
                break;
            case MTIMECMP:
                _mtimecmpLow[cpuCore] = Js.ToUint32(value);
                UpdateMtimecmp(cpuCore);
                break;
            default:
                // Divider, Interpolator, FIFO get handled per core in sio-core
                SioCore[cpuCore].WriteUint32(offset, value);
                break;
        }

        var pinsToUpdate = (GpioValue ^ prevGpioValue) | (GpioOutputEnable ^ prevGpioOutputEnable);
        var gpio = _rpchip.Gpio;
        if (pinsToUpdate != 0)
        {
            for (var gpioIndex = 0; gpioIndex < 32; gpioIndex++)
            {
                if ((pinsToUpdate & (1u << gpioIndex)) != 0)
                {
                    gpio[gpioIndex].CheckForUpdates();
                }
            }
        }

        pinsToUpdate = (GpioHiValue ^ prevGpioHiValue) | (GpioHiOutputEnable ^ prevGpioHiOutputEnable);
        if (pinsToUpdate != 0)
        {
            for (var gpioIndex = 32; gpioIndex < gpio.Length; gpioIndex++)
            {
                if ((pinsToUpdate & (1u << (gpioIndex - 32))) != 0)
                {
                    gpio[gpioIndex].CheckForUpdates();
                }
            }
        }

        //TODO qspi pins
        // kept from rp2350js: GPIO_HI_OUT's and GPIO_HI_OE's QSPI bits (31:26) drive no pin; on the silicon they drive
        // the QSPI pins whose function is SIO
    }

    public bool GetPinValue(int index)
    {
        if (index < 32)
        {
            return (GpioValue & (1u << index)) != 0;
        }
        else if (index < 48)
        {
            return (GpioHiValue & (1u << (index - 32))) != 0;
        }

        //TODO qspi pins
        return false;
    }

    public bool GetOutputEnabled(int index)
    {
        if (index < 32)
        {
            return (GpioOutputEnable & (1u << index)) != 0;
        }
        else if (index < 48)
        {
            return (GpioHiOutputEnable & (1u << (index - 32))) != 0;
        }

        //TODO qspi pins
        return false;
    }
}
