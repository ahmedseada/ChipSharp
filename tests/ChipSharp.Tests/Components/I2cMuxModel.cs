using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A model, on .NET, of an I2C multiplexer at its address, as TI's and NXP's datasheets have them: one control register,
/// written as the one byte after the address with no register number, the last byte of a write kept (TCA9548A, SCPS207H,
/// 7.5.3 and 7.5.4; NXP's 6.2), and read back as one byte. The switches (TCA9548A and PCA9548A, PCA9546A, PCA9545A) take
/// a bit for each bus, several at once; the multiplexers (PCA9544A, PCA9542A, PCA9547) a channel number and an enable bit,
/// one bus at a time. The bits a datasheet marks X read back as noise here (1s), so that a driver must mask them, and the
/// interrupt bits (PCA9544A, PCA9545A: bits 7 to 4; PCA9542A: bits 5 and 4) read the interrupt inputs that are low
/// (<see cref="InterruptInputs"/>). At power-up, and after RESET has been held low at least 1 us (trst is at most
/// 500 ns), every bus is disconnected; on a PCA9547 bus 0 is connected (PCA9547 6.3, 6.4).
/// </summary>
/// <remarks>
/// It records every call in <see cref="Log"/> ("write 05", "read 1", "reset low", "reset high", "wait 1") and every
/// write's bytes in <see cref="Writes"/>. While RESET is low, or when <see cref="Answers"/> is false, a transfer is not
/// acknowledged and says false.
/// </remarks>
internal sealed class I2cMuxModel(I2cMuxChip chip)
{
    private int _register = PowerUp(chip);
    private int _heldLow = -1;                            // microseconds RESET has been low; -1 while high

    public I2cMuxChip Chip { get; } = chip;

    /// <summary>Whether the chip acknowledges its address (true by default).</summary>
    public bool Answers { get; set; } = true;

    /// <summary>The interrupt inputs that are low: bit n for INTn (a device on bus n asks for attention).</summary>
    public int InterruptInputs { get; set; }

    /// <summary>Every call, in order.</summary>
    public List<string> Log { get; } = [];

    /// <summary>Every write's bytes, in order.</summary>
    public List<byte[]> Writes { get; } = [];

    /// <summary>The resets that took: RESET low at least 1 us, then high.</summary>
    public int Resets { get; private set; }

    /// <summary>The control register's bits that the chip keeps: those that pick the buses.</summary>
    public int Register => _register;

    /// <summary>The buses the chip connects now, bit n for bus n, as its datasheet's Table 4 (Table 7-2) reads the register.</summary>
    public int Connected => Chip switch
    {
        I2cMuxChip.Tca9548a => _register & 0xFF,
        I2cMuxChip.Pca9546a or I2cMuxChip.Pca9545a => _register & 0x0F,
        I2cMuxChip.Pca9544a => (_register & 0x04) != 0 ? 1 << (_register & 0x03) : 0,
        I2cMuxChip.Pca9542a => (_register & 0x06) == 0x04 ? 1 << (_register & 0x01) : 0,
        I2cMuxChip.Pca9547 => (_register & 0x08) != 0 ? 1 << (_register & 0x07) : 0,
        _ => 0,
    };

    public bool Write(ReadOnlySpan<byte> bytes)
    {
        Log.Add("write " + Convert.ToHexString(bytes));
        if (!Answers || _heldLow >= 0 || bytes.IsEmpty)
        {
            return false;
        }

        Writes.Add(bytes.ToArray());
        _register = Stored(bytes[^1]);
        return true;
    }

    public bool Read(Span<byte> bytes)
    {
        Log.Add($"read {bytes.Length}");
        if (!Answers || _heldLow >= 0 || bytes.IsEmpty)
        {
            return false;
        }

        bytes.Fill(ReadBack());
        return true;
    }

    public void Enable(bool high)
    {
        Log.Add(high ? "reset high" : "reset low");
        if (!high)
        {
            _heldLow = _heldLow < 0 ? 0 : _heldLow;
            return;
        }

        if (_heldLow >= 1)
        {
            _register = PowerUp(Chip);
            Resets++;
        }

        _heldLow = -1;
    }

    public void Wait(int microseconds)
    {
        Log.Add($"wait {microseconds}");
        if (_heldLow >= 0 && microseconds > 0)
        {
            _heldLow += microseconds;
        }
    }

    /// <summary>The register at power-up and after a reset: 0 (no bus); the PCA9547's 0x08 (bus 0, Table 4).</summary>
    private static int PowerUp(I2cMuxChip chip) => chip == I2cMuxChip.Pca9547 ? 0x08 : 0x00;

    /// <summary>The bits of a byte written that the chip keeps.</summary>
    private int Stored(byte value) => Chip switch
    {
        I2cMuxChip.Tca9548a => value,
        I2cMuxChip.Pca9546a or I2cMuxChip.Pca9545a or I2cMuxChip.Pca9547 => value & 0x0F,
        I2cMuxChip.Pca9544a => value & 0x07,
        I2cMuxChip.Pca9542a => value & 0x07,
        _ => 0,
    };

    /// <summary>The byte a read gives: the register, the interrupt bits, and 1s for the bits marked X.</summary>
    private byte ReadBack() => (byte)(Chip switch
    {
        I2cMuxChip.Tca9548a => _register,
        I2cMuxChip.Pca9546a => 0xF0 | _register,                                    // D7 to D4: X
        I2cMuxChip.Pca9545a => (InterruptInputs & 0x0F) << 4 | _register,           // INT3 to INT0
        I2cMuxChip.Pca9544a => (InterruptInputs & 0x0F) << 4 | 0x08 | _register,    // INT3 to INT0, D3: X
        I2cMuxChip.Pca9542a => (InterruptInputs & 0x03) << 4 | 0x08 | _register,    // D7, D6 read 0; INT1, INT0; D3: X
        I2cMuxChip.Pca9547 => 0xF0 | _register,                                     // D7 to D4: X
        _ => 0,
    });
}

/// <summary>
/// The <see cref="II2cDevice"/> an <see cref="I2cMuxCore{TDevice}"/> runs over on .NET: a struct (as the core's
/// constraint wants) that hands every transfer, RESET change and wait to the model, a class, so that every copy reaches
/// the same chip.
/// </summary>
internal readonly struct FakeI2cDevice(I2cMuxModel model) : II2cDevice
{
    public bool Write(ReadOnlySpan<byte> bytes) => model.Write(bytes);

    public bool Read(Span<byte> bytes) => model.Read(bytes);

    public void Enable(bool high) => model.Enable(high);

    public void Wait(int microseconds) => model.Wait(microseconds);
}
