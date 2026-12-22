using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A camera on its board as its driver (<see cref="Ov2640Core{TModule}"/>) reaches it: the power and the clock, the
/// registers over I2C, the frames on the parallel bus, and a wait. <see cref="CameraModule"/> is the chip's own; on .NET
/// (in tests) a struct that answers as a camera does. A struct implements it, and code over it takes it as a type argument
/// (<c>where TModule : struct, ICameraModule</c>), so ChipSharp calls the struct's methods directly, with no heap.
/// </summary>
public interface ICameraModule
{
    /// <summary>
    /// Powers the camera and starts its clock, at the fastest rate the chip makes at or below <paramref name="frequency"/>,
    /// and the bus of its registers; false when it has no pins (made with <c>default</c>).
    /// </summary>
    bool Open(int frequency);

    /// <summary>Stops the clock and takes the camera's power away.</summary>
    void Close();

    /// <summary>Writes a register of the camera at the I2C <paramref name="address"/>; true when it answered.</summary>
    bool Write(int address, byte register, byte value);

    /// <summary>Reads a register of the camera at the I2C <paramref name="address"/>: 0 to 255, or -1 when it did not answer.</summary>
    int Read(int address, byte register);

    /// <summary>As <see cref="CameraBus.Capture"/>: the next whole frame's bytes.</summary>
    CameraBusResult Capture(Span<byte> frame, out int length, int timeoutMilliseconds);

    /// <summary>Waits at least <paramref name="milliseconds"/>.</summary>
    void Delay(int milliseconds);
}

/// <summary>
/// The pins a board's camera is wired to, and the camera reached through them: ChipSharp.Hardware's
/// <see cref="CameraBus"/>, <see cref="I2c"/> and <see cref="Pin"/>. <see cref="Esp32Cam"/> has the AI-Thinker ESP32-CAM's.
/// </summary>
/// <remarks>
/// A readonly struct of 16 bytes: each pin + 1, and the I2C bus. Making one touches no pin. The camera's registers take one
/// of the chip's I2C buses for themselves, <c>i2cBus</c>: a program with other I2C parts opens the other bus for them. Its
/// pins are checked when it is opened (a pin the chip cannot use stops the program with a message), and a constant one by
/// <c>chipsharp check</c>.
/// </remarks>
public readonly struct CameraModule : ICameraModule
{
    private const int RegisterClock = 100_000;    // the camera's registers take up to 400 kHz (OV2640 datasheet, table 9)

    // each pin + 1, so that 0 (made with default) is none
    private readonly byte _xclk, _pclk, _vsync, _href, _data0, _data1, _data2, _data3, _data4, _data5, _data6, _data7;
    private readonly byte _sda, _scl, _power, _i2cBus;

    /// <summary>
    /// A camera on these pins: its clock in (<paramref name="xclk"/>), its pixel clock, syncs and eight data lines out, its
    /// register bus (<paramref name="sda"/> and <paramref name="scl"/>, SIOD and SIOC on a camera) on the chip's I2C bus
    /// <paramref name="i2cBus"/>, and the switch of its power, on while the pin is low (<paramref name="power"/>; -1 when it
    /// has none).
    /// </summary>
    public CameraModule(int xclk, int pclk, int vsync, int href, int data0, int data1, int data2, int data3, int data4,
        int data5, int data6, int data7, int sda, int scl, int power = -1, int i2cBus = 1)
    {
        _xclk = Stored(xclk);
        _pclk = Stored(pclk);
        _vsync = Stored(vsync);
        _href = Stored(href);
        _data0 = Stored(data0);
        _data1 = Stored(data1);
        _data2 = Stored(data2);
        _data3 = Stored(data3);
        _data4 = Stored(data4);
        _data5 = Stored(data5);
        _data6 = Stored(data6);
        _data7 = Stored(data7);
        _sda = Stored(sda);
        _scl = Stored(scl);
        _power = Stored(power);
        _i2cBus = (byte)i2cBus;
    }

    /// <summary>
    /// The AI-Thinker ESP32-CAM's camera, its registers on I2C bus 1 (its pins: AI-Thinker's schematic ESP32_CAM_V1.6, and
    /// Espressif's camera_pins.h, CAMERA_MODEL_AI_THINKER).
    /// </summary>
    public static CameraModule Esp32Cam => new(xclk: 0, pclk: 22, vsync: 25, href: 23, data0: 5, data1: 18, data2: 19,
        data3: 21, data4: 36, data5: 39, data6: 34, data7: 35, sda: 26, scl: 27, power: 32);

    /// <inheritdoc/>
    public bool Open(int frequency)
    {
        if (_xclk == 0 || _sda == 0)
        {
            return false;
        }

        if (_power != 0)
        {
            Pin.Write(_power - 1, false);
            Pin.Output(_power - 1);
        }

        CameraBus.Open(_xclk - 1, _pclk - 1, _vsync - 1, _href - 1, _data0 - 1, _data1 - 1, _data2 - 1, _data3 - 1,
            _data4 - 1, _data5 - 1, _data6 - 1, _data7 - 1, frequency);
        I2c.Open(_i2cBus, _sda - 1, _scl - 1, RegisterClock);
        return true;
    }

    /// <inheritdoc/>
    public void Close()
    {
        if (_xclk == 0 || _sda == 0)
        {
            return;
        }

        CameraBus.Close();
        if (_power != 0)
        {
            Pin.Write(_power - 1, true);
        }
    }

    /// <inheritdoc/>
    public bool Write(int address, byte register, byte value) => I2c.Write(_i2cBus, address, register, value);

    /// <summary>
    /// Reads a register, in two transfers with a stop between them, as a camera's register bus has it (SCCB: a two-phase
    /// write, then a two-phase read), not I2C's repeated start.
    /// </summary>
    public int Read(int address, byte register)
    {
        Span<byte> value = stackalloc byte[1];
        return I2c.Write(_i2cBus, address, register) && I2c.Read(_i2cBus, address, value) ? value[0] : -1;
    }

    /// <inheritdoc/>
    public CameraBusResult Capture(Span<byte> frame, out int length, int timeoutMilliseconds) =>
        CameraBus.Capture(frame, out length, timeoutMilliseconds);

    /// <inheritdoc/>
    public void Delay(int milliseconds) => Timing.DelayMilliseconds(milliseconds);

    /// <summary>A pin as the fields keep it: its number + 1; 0 for one that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
