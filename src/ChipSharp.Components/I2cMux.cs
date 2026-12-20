namespace ChipSharp.Components;

/// <summary>The I2C multiplexers <see cref="I2cMux"/> drives. Not written yet.</summary>
public enum I2cMuxChip
{
    /// <summary>TI's TCA9548A and NXP's PCA9548A: 8 buses, any set at once.</summary>
    Tca9548a,

    /// <summary>NXP's PCA9546A: 4 buses, any set at once.</summary>
    Pca9546a,

    /// <summary>NXP's PCA9545A: 4 buses, any set at once, with interrupt inputs.</summary>
    Pca9545a,

    /// <summary>NXP's PCA9544A: 4 buses, one at a time, with interrupt inputs.</summary>
    Pca9544a,

    /// <summary>NXP's PCA9542A: 2 buses, one at a time, with interrupt inputs.</summary>
    Pca9542a,

    /// <summary>NXP's PCA9547: 8 buses, one at a time.</summary>
    Pca9547,
}

/// <summary>An I2C multiplexer (TCA9548A family). Not written yet.</summary>
public readonly struct I2cMux
{
    private readonly I2cMuxCore<I2cDevice> _core;

    /// <summary>Not written yet.</summary>
    public I2cMux(int bus, int address = 0x70, I2cMuxChip chip = I2cMuxChip.Tca9548a, int reset = -1)
    {
        _core = default;
        throw new NotImplementedException();
    }

    /// <summary>Not written yet.</summary>
    public int Address => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public I2cMuxChip Chip => _core.Chip;

    /// <summary>Not written yet.</summary>
    public int Channels => _core.Channels;

    /// <summary>Not written yet.</summary>
    public bool Select(int channel) => _core.Select(channel);

    /// <summary>Not written yet.</summary>
    public bool Connect(int mask) => _core.Connect(mask);

    /// <summary>Not written yet.</summary>
    public bool Disconnect() => _core.Disconnect();

    /// <summary>Not written yet.</summary>
    public int Connected() => _core.Connected();

    /// <summary>Not written yet.</summary>
    public int Interrupts() => _core.Interrupts();

    /// <summary>Not written yet.</summary>
    public bool Reset() => _core.Reset();

    /// <summary>Not written yet.</summary>
    public static int Command(I2cMuxChip chip, int mask) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public static int Buses(I2cMuxChip chip, int control) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public static int Interrupts(I2cMuxChip chip, int control) => throw new NotImplementedException();
}

/// <summary>The logic of <see cref="I2cMux"/>, over any device. Not written yet.</summary>
/// <typeparam name="TDevice">The chip: <see cref="I2cDevice"/> on a board, a fake in tests.</typeparam>
public readonly struct I2cMuxCore<TDevice> where TDevice : struct, II2cDevice
{
    /// <summary>Not written yet.</summary>
    public I2cMuxCore(TDevice device, I2cMuxChip chip, bool reset = false) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public I2cMuxChip Chip => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public int Channels => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Select(int channel) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Connect(int mask) => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Disconnect() => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public int Connected() => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public int Interrupts() => throw new NotImplementedException();

    /// <summary>Not written yet.</summary>
    public bool Reset() => throw new NotImplementedException();
}
