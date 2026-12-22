using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Bus;

namespace ChipSharp.Simulators.Stm32.Peripherals;

/// <summary>
/// The STM32F103's flash interface (the FPEC, at 0x40022000 on the Blue Pill), as ChipSharp's overlay of Renode's
/// STM32F103 platform answers it: Renode has no flash interface for the STM32F1, and the overlay puts a Python
/// peripheral there (tests/ChipSharp.Tests/Renode/RenodeMachine.cs, BluePill: <c>flashController:
/// Python.PythonPeripheral @ sysbus 0x40022000</c>, <c>size: 0x400</c>, <c>initable: true</c>). ChipSharp's own code: the
/// overlay's script ported line for line, with Renode's PythonPeripheral around it (renode-infrastructure
/// src/Emulator/Main/Peripherals/Python/PythonPeripheral.cs at commit 137582ff0564c25f0bf3ea24870018c87a66f88c: every
/// access width reaches the script with its offset as it is and the value as written, a read gives the script's value
/// cut to the access's width, and a reset runs the script's initialisation again).
/// <para>
/// The script keeps a table of values by offset, CR (offset 0x10) holding LOCK (bit 7) from the start, and a key state:
/// </para>
/// <list type="bullet">
/// <item>KEYR (0x04): KEY1 (0x45670123) arms the key state; KEY2 (0xCDEF89AB) after KEY1 clears CR's LOCK; any other value
/// disarms it. KEYR keeps nothing, so it reads 0.</item>
/// <item>SR (0x0C): a write clears the bits of EOP, WRPRTERR and PGERR (bits 5, 4 and 2) it has set, and changes nothing
/// else.</item>
/// <item>CR (0x10): with LOCK clear before the write, a value with PER and STRT (bits 1 and 6) erases the 1 KB page AR
/// (offset 0x14) is in, its low 10 bits dropped: each of its 256 words written 0xFFFFFFFF through the system bus
/// (<see cref="IStm32F103FlashBus"/>), SR's EOP set and STRT dropped from the value. CR then takes the value, with LOCK
/// kept when it was set (a write sets LOCK, never clears it).</item>
/// <item>Any other offset (ACR at 0x00, OPTKEYR, AR, OBR, WRPR, the rest of the 1 KB): the value written is kept, and read
/// back; an offset never written reads 0.</item>
/// </list>
/// <para>
/// Nothing is timed: the erase is done within the write, and SR's BSY is never set. A half-word programmed goes straight
/// into the flash's memory (RenodeMachine.cs: "a half-word programmed goes straight into the flash's memory"): the flash is
/// plain memory there, which the CPU writes whatever CR's PG says, so the chip's flash must take the CPU's writes as
/// memory does.
/// </para>
/// </summary>
// Kept from ChipSharp's Renode overlay, where it differs from the chip (ST's PM0075 Rev 2, the STM32F10xxx flash
// programming manual, which RM0008 3.3.3 refers to): ACR reads 0 after reset, not 0x30 with PRFTBE and PRFTBS (PM0075
// 3.1), and PRFTBS does not follow PRFTBE; a wrong key does not lock the interface until the next reset, and returns no
// bus error (2.3.2); KEYR's keys are compared whatever the access's width (3.2: 32-bit accesses only, see the note under
// table 10); BSY is never set (3.4), and the erase and the programming take no time (the datasheet's tERASE, tPROG); PG has
// no effect: the flash takes any write of any width at any time, and PGERR (a half-word not erased) and WRPRTERR are never
// set (2.3.3, 3.4); MER (the mass erase) and the option bytes (OPTKEYR, OPTWRE, OPTPG, OPTER) do nothing (2.3.4, 2.3.5);
// OBR and WRPR read what was written, 0 until then, not the option bytes (0x03FFFFFC and 0xFFFFFFFF at reset: 3.7, 3.8);
// AR keeps the value written, its offset within the page too, and is not updated by the flash's own operations (3.6);
// an erase writes the page through the bus at whatever address AR names, inside the flash or not.
public sealed class Stm32F103FlashInterface : IBytePeripheral, IWordPeripheral, IDoubleWordPeripheral, IQuadWordPeripheral, IKnownSize
{
    // the register offsets and bits the script names (RenodeMachine.cs; PM0075 3.9's register map)
    private const long Keys = 0x04;
    private const long Status = 0x0C;
    private const long Control = 0x10;
    private const long Address = 0x14;
    private const ulong Key1 = 0x45670123;
    private const ulong Key2 = 0xCDEF89AB;
    private const ulong ClearableStatus = 0x34; // EOP, WRPRTERR, PGERR
    private const ulong EndOfOperation = 0x20;  // SR's EOP
    private const ulong Lock = 0x80;            // CR's LOCK
    private const ulong PageEraseStart = 0x42;  // CR's PER and STRT
    private const ulong Start = 0x40;           // CR's STRT
    private const ulong PageOffset = 0x3FF;     // a page is 1 KB (the Blue Pill's medium-density flash: RM0008 3.3.3)
    private const ulong PageBytes = 0x400;

    private readonly IStm32F103FlashBus _bus;

    // the script's regs and keys: a value by offset, and whether KEY1 came last
    private readonly Dictionary<long, ulong> _registers = [];
    private bool _keyArmed;

    /// <summary>The flash interface, which erases through <paramref name="bus"/>.</summary>
    public Stm32F103FlashInterface(IStm32F103FlashBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        Reset();
    }

    /// <summary>The overlay's <c>size: 0x400</c>.</summary>
    public long Size => 0x400;

    /// <summary>The script's initialisation (<c>request.IsInit</c>): CR is LOCK alone, the key state disarmed, nothing else kept.</summary>
    public void Reset()
    {
        _registers.Clear();
        _registers[Control] = Lock;
        _keyArmed = false;
    }

    public byte ReadByte(long offset) => unchecked((byte)Read(offset));

    public ushort ReadWord(long offset) => unchecked((ushort)Read(offset));

    public uint ReadDoubleWord(long offset) => unchecked((uint)Read(offset));

    public ulong ReadQuadWord(long offset) => Read(offset);

    public void WriteByte(long offset, byte value) => Write(offset, value);

    public void WriteWord(long offset, ushort value) => Write(offset, value);

    public void WriteDoubleWord(long offset, uint value) => Write(offset, value);

    public void WriteQuadWord(long offset, ulong value) => Write(offset, value);

    // request.Value = regs.get(request.Offset, 0)
    private ulong Read(long offset) => Get(offset);

    private ulong Get(long offset) => _registers.TryGetValue(offset, out var value) ? value : 0;

    private void Write(long offset, ulong value)
    {
        if (offset == Keys)
        {
            if (value == Key1)
            {
                _keyArmed = true;
            }
            else if (value == Key2 && _keyArmed)
            {
                _registers[Control] = Get(Control) & ~Lock;
                _keyArmed = false;
            }
            else
            {
                _keyArmed = false;
            }
        }
        else if (offset == Status)
        {
            _registers[Status] = Get(Status) & ~(value & ClearableStatus);
        }
        else if (offset == Control)
        {
            if ((Get(Control) & Lock) == 0 && (value & PageEraseStart) == PageEraseStart)
            {
                var page = Get(Address) & ~PageOffset;
                for (var address = page; address < page + PageBytes; address += 4)
                {
                    _bus.WriteDoubleWord(address, 0xFFFFFFFF);
                }

                _registers[Status] = Get(Status) | EndOfOperation;
                value &= ~Start;
            }

            _registers[Control] = value | (Get(Control) & Lock);
        }
        else
        {
            _registers[offset] = value;
        }
    }
}
