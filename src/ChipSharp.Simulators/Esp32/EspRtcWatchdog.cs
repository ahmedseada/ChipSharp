using System.Globalization;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The RTC watchdog (RWDT) in RTC_CNTL of the ESP32 (TRM v5, 19.3; WDTCONFIG0 at 0x8C) and the ESP32-S3 (TRM 12.3;
/// WDTCONFIG0 at 0x98), and the S3's super watchdog (SWD), registers by the SVDs. RWDT has four stages (WDTCONFIG1-4, in
/// RTC_SLOW_CLK cycles: the ESP32's 150 kHz RC oscillator, the S3's 136 kHz; the S3's stage 0 timeout counts twice, as
/// its eFuse's WDT_DELAY_SEL 0 has it) with their actions (WDTCONFIG0's STG0-3, 3 bits: none, an interrupt, a CPU, core
/// or system reset); WDTFEED's bit 31 starts stage 0 again; the registers change only while WDTWPROTECT holds
/// 0x50D83AA1. The ROM leaves it in flash boot mode (WDT_FLASHBOOT_MOD_EN): stage 0 is a system reset, 128 000 cycles
/// (0.85 s) after the start on the ESP32, 400 000 (2.9 s) on the S3. The S3's SWD resets the chip a second (here 900 ms)
/// after its last feed unless SWD_CONF's SWD_AUTO_FEED_EN or SWD_DISABLE is set (SWD_FEED feeds it), while SWD_WPROTECT
/// holds 0x8F1D312A; it asks to be fed 100 ms before (SWD_FEED_INT). A reset stops the run as a failure. RWDT's
/// interrupt (and the SWD's) is RTC_CNTL's INT_RAW bit 3 (with INT_ENA, INT_ST, INT_CLR), the source RTC_CORE.
/// </summary>
internal sealed class EspRtcWatchdog
{
    private const uint SwdKey = 0x8F1D_312A;
    private const long SuperTimeout = SimulatedChip.TicksPerSecond * 9 / 10, SuperWarning = SimulatedChip.TicksPerSecond / 10;

    private readonly SimulatedChip _chip;
    private readonly bool _s3;
    private readonly Action<string> _reset;
    private readonly uint[] _config;
    private readonly uint _base;
    private readonly uint _swdConf, _swdProtect;
    private readonly double _ticksPerSlowCycle;
    private uint _key = EspXtensaMap.WatchdogKey;
    private uint _swdConfig = 0x04B0_0000;
    private uint _swdKey = SwdKey;
    private int _stage;
    private long _stageStart;
    private long _swdFed;
    private bool _swdWarned;

    /// <summary>
    /// The watchdogs of <paramref name="chip"/>'s RTC_CNTL: the ESP32's, or with <paramref name="s3"/> the S3's (and its
    /// super watchdog), WDTCONFIG0 at <paramref name="config0"/> when given (the ESP32-C3's, the S3's registers at 0x90:
    /// WDTWPROTECT 0xA8, SWD_CONF 0xAC, SWD_WPROTECT 0xB0), else at the chip's own.
    /// </summary>
    public EspRtcWatchdog(SimulatedChip chip, bool s3, Action<string> reset, uint? config0 = null)
    {
        _chip = chip;
        _s3 = s3;
        _reset = reset;
        _base = config0 ?? (s3 ? 0x98u : 0x8Cu);
        (_swdConf, _swdProtect) = (_base + 0x1C, _base + 0x20);
        _config = s3 ? [0x13214, 0x30D40, 0x13880, 0xFFF, 0xFFF] : [0x4C80, 0x1F400, 0x13880, 0xFFF, 0xFFF];
        _ticksPerSlowCycle = (double)SimulatedChip.TicksPerSecond / (s3 ? 136_000 : 150_000);
    }

    /// <summary>RTC_CNTL's INT_RAW bit 3 (WDT_INT_RAW): RWDT's interrupt stage came (or the S3's SWD asks to be fed).</summary>
    public bool InterruptRaised { get; set; }

    /// <summary>Whether <paramref name="offset"/> in RTC_CNTL is one of the watchdogs' registers.</summary>
    public bool Owns(uint offset) => offset - _base <= 0x18 || (_s3 && (offset == _swdConf || offset == _swdProtect));

    private bool Flashboot => (_config[0] & (1u << (_s3 ? 12 : 10))) != 0;

    private bool Running => (_config[0] & (1u << 31)) != 0 || Flashboot;

    private bool SuperRunning => _s3 && (_swdConfig & ((1u << 31) | (1u << 30))) == 0;

    private int Action(int stage) => stage == 0 && Flashboot && (_config[0] & (1u << 31)) == 0
        ? 4
        : (int)(_config[0] >> (28 - 3 * stage)) & 7;

    private long StageEnd
    {
        get
        {
            var hold = (double)_config[1 + _stage] * (_s3 && _stage == 0 ? 2 : 1);
            return _stageStart + Math.Max(1, (long)Math.Ceiling(Math.Max(hold, 1) * _ticksPerSlowCycle));
        }
    }

    public long NextEvent => Math.Min(Running ? StageEnd : long.MaxValue,
        SuperRunning ? _swdFed + (_swdWarned ? SuperTimeout : SuperTimeout - SuperWarning) : long.MaxValue);

    public void Advance()
    {
        while (Running && StageEnd <= _chip.Ticks)
        {
            var at = StageEnd;
            var action = Action(_stage);
            if (action == 1)
            {
                InterruptRaised = true;
            }
            else if (action >= 2)
            {
                var hint = _stage == 0 && Flashboot && (_config[0] & (1u << 31)) == 0
                    ? string.Create(CultureInfo.InvariantCulture,
                        $"; the ROM leaves its flash boot protection on: clear WDT_FLASHBOOT_MOD_EN (RTC_CNTL_WDTCONFIG0 bit {(_s3 ? 12 : 10)})")
                    : "";
                var what = action switch { 2 => "CPU reset", 3 => "core reset", _ => "system reset" };
                _reset($"the RTC watchdog (RWDT) reset the chip (stage {_stage}: {what}): the program did not feed it or turn it off{hint}");
                return;
            }

            _stage = (_stage + 1) & 3;
            _stageStart = at;
        }

        if (!SuperRunning)
        {
            return;
        }

        if (!_swdWarned && _swdFed + SuperTimeout - SuperWarning <= _chip.Ticks)
        {
            _swdWarned = true;
            _swdConfig |= 2; // SWD_FEED_INT
        }

        if (_swdFed + SuperTimeout <= _chip.Ticks)
        {
            _reset("the super watchdog (SWD) reset the chip: the program did not feed it (RTC_CNTL_SWD_FEED), let the hardware " +
                "feed it (RTC_CNTL_SWD_AUTO_FEED_EN) or turn it off (RTC_CNTL_SWD_DISABLE) within 900 ms");
        }
    }

    public uint Read(uint offset)
    {
        if ((offset == _swdConf || offset == _swdProtect) && _s3)
        {
            return offset == _swdConf ? _swdConfig & ~(1u << 29) : _swdKey;
        }

        var index = (int)(offset - _base) / 4;
        return index switch
        {
            <= 4 => _config[index],
            6 => _key,
            _ => 0,
        };
    }

    public void Write(uint offset, uint value)
    {
        if ((offset == _swdConf || offset == _swdProtect) && _s3)
        {
            if (offset == _swdProtect)
            {
                _swdKey = value;
            }
            else if (_swdKey == SwdKey)
            {
                var wasRunning = SuperRunning;
                _swdConfig = value & ~(1u << 29);
                if ((value & (1u << 29)) != 0 || (!wasRunning && SuperRunning))
                {
                    _swdFed = _chip.Ticks;
                    _swdWarned = false;
                    _swdConfig &= ~2u;
                }
            }

            return;
        }

        var index = (int)(offset - _base) / 4;
        switch (index)
        {
            case <= 4:
                if (_key == EspXtensaMap.WatchdogKey)
                {
                    var wasRunning = Running;
                    _config[index] = value;
                    if (!wasRunning && Running)
                    {
                        _stage = 0;
                        _stageStart = _chip.Ticks;
                    }
                }

                break;
            case 5:
                if (_key == EspXtensaMap.WatchdogKey && (value & (1u << 31)) != 0)
                {
                    _stage = 0;
                    _stageStart = _chip.Ticks;
                }

                break;
            case 6:
                _key = value;
                break;
        }
    }
}
