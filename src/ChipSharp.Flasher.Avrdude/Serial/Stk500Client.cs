using System.Globalization;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Avrdude.Serial;

/// <summary>An AVR bootloader or programmer answered wrongly, or not at all (<see cref="NoAnswer"/>).</summary>
public sealed class AvrSerialException(string message, bool noAnswer = false) : Exception(message)
{
    /// <summary>True when nothing answered: no bootloader or programmer listens on the port.</summary>
    public bool NoAnswer { get; } = noAnswer;
}

/// <summary>
/// ChipSharp's own client of the STK500 version 1 protocol (Atmel's AVR061 application note, "STK500 Communication
/// Protocol"), which an Arduino's bootloader speaks (Optiboot on the Uno and the Nano, ATmegaBOOT on older Nanos: avrdude's
/// programmer "arduino") and so does an Arduino running the ArduinoISP sketch (avrdude's "stk500v1"). Every command is
/// its byte, its arguments and Sync_CRC_EOP (20); the answer is Resp_STK_INSYNC (14), what the command returns and
/// Resp_STK_OK (10). The order of the commands, the reset of an Arduino through DTR and RTS and the retries of the sync
/// are avrdude's (arduino.c's arduino_open, stk500.c's stk500_getsync, stk500_initialize, stk500_paged_write and
/// stk500_paged_load), which these bootloaders are made for.
/// </summary>
public sealed class Stk500Client
{
    private const byte GetSync = 0x30, GetParameter = 0x41, SetDevice = 0x42, SetDeviceExt = 0x45, EnterProgmode = 0x50,
        LeaveProgmode = 0x51, LoadAddress = 0x55, UniversalCommand = 0x56, ProgPage = 0x64, ReadPageCommand = 0x74,
        ReadSign = 0x75, CrcEop = 0x20, InSync = 0x14, Ok = 0x10, Failed = 0x11, NoSync = 0x15;

    /// <summary>Parm_STK_HW_VER, Parm_STK_SW_MAJOR, Parm_STK_SW_MINOR.</summary>
    public const byte HardwareVersion = 0x80, SoftwareMajor = 0x81, SoftwareMinor = 0x82;

    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(2);
    private readonly ISerialLink _link;
    private readonly byte[] _one = new byte[1];

    public Stk500Client(ISerialLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        _link = link;
    }

    /// <summary>
    /// Resets an Arduino into its bootloader, as avrdude's arduino_open does: DTR and RTS off for 250 ms (the reset
    /// capacitor discharges), then on (the falling edge resets the chip through the capacitor), 50 ms; then what came
    /// before is dropped. Nothing through a link without the lines (a TCP serial port: a simulated board resets when the
    /// connection opens).
    /// </summary>
    public void ResetIntoBootloader()
    {
        if (!_link.HasResetLines)
        {
            return;
        }

        _link.SetLines(dtr: false, rts: false);
        Thread.Sleep(250);
        _link.SetLines(dtr: true, rts: true);
        Thread.Sleep(50);
        _link.DiscardInput();
    }

    /// <summary>
    /// Gets in sync, as stk500_getsync does: GET_SYNC up to <paramref name="attempts"/> times, each answered within
    /// <paramref name="wait"/>, an Arduino reset again before each new attempt when <paramref name="resetBetween"/>
    /// (a bootloader listens only for a moment after a reset); then once more, so that a late answer to an earlier one is
    /// not taken for the next command's. A <see cref="AvrSerialException"/> with NoAnswer when none comes.
    /// </summary>
    public void Sync(int attempts, TimeSpan wait, bool resetBetween)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0 && resetBetween && _link.HasResetLines)
            {
                // avrdude's: on for at most 100 us, then off, 20 ms
                _link.SetLines(dtr: true, rts: true);
                _link.SetLines(dtr: false, rts: false);
                Thread.Sleep(20);
            }

            _link.DiscardInput();
            _link.Write([GetSync, CrcEop]);
            if (ReadByte(wait) == InSync && ReadByte(wait) == Ok)
            {
                Thread.Sleep(20);
                _link.DiscardInput();
                Command([GetSync, CrcEop], 0);
                return;
            }
        }

        throw new AvrSerialException(string.Create(CultureInfo.InvariantCulture,
            $"{_link.Name}: nothing answered STK500's GET_SYNC ({attempts} tries)."), noAnswer: true);
    }

    /// <summary>GET_PARAMETER: one of <see cref="HardwareVersion"/>, <see cref="SoftwareMajor"/>, <see cref="SoftwareMinor"/>.</summary>
    public byte Parameter(byte parameter) => Command([GetParameter, parameter, CrcEop], 1)[0];

    /// <summary>
    /// SET_DEVICE and SET_DEVICE_EXT, with the chip's page size, EEPROM and flash sizes, as stk500_initialize sends them
    /// (a bootloader ignores them; ArduinoISP writes pages of the size it is told).
    /// </summary>
    public void Describe(AvrChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var page = chip.PageBytes;
        var eeprom = chip.EepromBytes;
        var flash = chip.FlashBytes;
        Command(
        [
            SetDevice, chip.Stk500DeviceCode, 0, 0, 1, 1, 1, 1, 3, 0xFF, 0xFF, 0xFF, 0xFF, (byte)(page >> 8), (byte)page,
            (byte)(eeprom >> 8), (byte)eeprom, (byte)(flash >> 24), (byte)(flash >> 16), (byte)(flash >> 8), (byte)flash,
            CrcEop,
        ], 0);
        // the extended parameters: their count + 1, the EEPROM's page size, PAGEL, BS2, the reset's kind
        Command([SetDeviceExt, 5, 4, 0xD7, 0xC2, 0, CrcEop], 0);
    }

    /// <summary>ENTER_PROGMODE: ArduinoISP holds the chip in reset and sends it Programming Enable.</summary>
    public void EnterProgramming() => Command([EnterProgmode, CrcEop], 0);

    /// <summary>LEAVE_PROGMODE: a bootloader then starts the program (Optiboot through a 16 ms watchdog reset); ArduinoISP lets the chip run.</summary>
    public void LeaveProgramming() => Command([LeaveProgmode, CrcEop], 0);

    /// <summary>READ_SIGN: the chip's three signature bytes (a bootloader's own, built in; ArduinoISP's read from the chip).</summary>
    public byte[] Signature() => Command([ReadSign, CrcEop], 3);

    /// <summary>UNIVERSAL: four bytes of the chip's serial programming instructions, sent through ArduinoISP; the last byte back.</summary>
    public byte Universal(byte a, byte b, byte c, byte d) => Command([UniversalCommand, a, b, c, d, CrcEop], 1)[0];

    /// <summary>Chip Erase (AC 80 00 00) through UNIVERSAL, then the chip's erase time.</summary>
    public void ChipErase(AvrChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        Universal(0xAC, 0x80, 0x00, 0x00);
        Thread.Sleep(chip.ChipErase + TimeSpan.FromMilliseconds(10));
    }

    /// <summary>LOAD_ADDRESS and PROG_PAGE: <paramref name="data"/> into the flash at <paramref name="address"/> (a byte address, even).</summary>
    public void WritePage(int address, ReadOnlySpan<byte> data)
    {
        Address(address);
        var command = new byte[data.Length + 5];
        command[0] = ProgPage;
        command[1] = (byte)(data.Length >> 8);
        command[2] = (byte)data.Length;
        command[3] = (byte)'F';
        data.CopyTo(command.AsSpan(4));
        command[^1] = CrcEop;
        Command(command, 0);
    }

    /// <summary>LOAD_ADDRESS and READ_PAGE: <paramref name="count"/> bytes of the flash from <paramref name="address"/>.</summary>
    public byte[] ReadPage(int address, int count)
    {
        Address(address);
        return Command([ReadPageCommand, (byte)(count >> 8), (byte)count, (byte)'F', CrcEop], count);
    }

    /// <summary>LOAD_ADDRESS takes the flash's word address, low byte first.</summary>
    private void Address(int address)
    {
        var word = address / 2;
        Command([LoadAddress, (byte)word, (byte)(word >> 8), CrcEop], 0);
    }

    /// <summary>Sends <paramref name="command"/>; INSYNC, <paramref name="count"/> bytes and OK back.</summary>
    private byte[] Command(ReadOnlySpan<byte> command, int count)
    {
        _link.Write(command);
        var first = ReadByte(Answer);
        if (first != InSync)
        {
            throw new AvrSerialException(first switch
            {
                -1 => $"{_link.Name}: no answer to STK500's command {command[0]:X2}.",
                NoSync => $"{_link.Name}: the bootloader or programmer is out of sync (NOSYNC to command {command[0]:X2}).",
                _ => $"{_link.Name}: {first:X2} in answer to STK500's command {command[0]:X2}, not INSYNC (14).",
            }, noAnswer: first == -1);
        }

        var data = new byte[count];
        for (var i = 0; i < count; i++)
        {
            var value = ReadByte(Answer);
            data[i] = value >= 0
                ? (byte)value
                : throw new AvrSerialException(string.Create(CultureInfo.InvariantCulture,
                    $"{_link.Name}: the answer to STK500's command {command[0]:X2} stopped after {i} of {count} bytes."));
        }

        var last = ReadByte(Answer);
        return last == Ok
            ? data
            : throw new AvrSerialException(last switch
            {
                Failed => $"{_link.Name}: STK500's command {command[0]:X2} failed (FAILED).",
                -1 => $"{_link.Name}: the answer to STK500's command {command[0]:X2} did not end.",
                _ => $"{_link.Name}: {last:X2} at the end of the answer to STK500's command {command[0]:X2}, not OK (10).",
            });
    }

    private int ReadByte(TimeSpan timeout) => _link.Read(_one, timeout) == 1 ? _one[0] : -1;
}
