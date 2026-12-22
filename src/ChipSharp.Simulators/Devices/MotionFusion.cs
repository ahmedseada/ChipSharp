namespace ChipSharp.Simulators.Devices;

/// <summary>
/// AKM's AK8963 magnetometer (MS1356-E-02) on the MPU-9250's auxiliary bus, at 0x0C there, as
/// tools/rp2040-sim/devices/motion-fusion.mjs models it: WIA 0x48; CNTL1 (0x0A) its mode, which it only takes from
/// power-down, 100 us after that at the soonest (6.3), or says so; the corrections ASAX to ASAZ (0x10 to 0x12: 176, 180,
/// 165) only in the fuse ROM mode, else 0; at 100 Hz a measurement every 10 ms, the first after 9 ms, which waits while one
/// is being read (HXL to ST2); DRDY in ST1; BITM in ST2. The field, in the accelerometer's axes: 178 mG, -240 mG, 300 mG.
/// </summary>
internal sealed class Ak8963(SimulatedChip chip, Action<string> log, bool overflow)
{
    private const double Ms = 1e6;

    private readonly byte[] _registers = InitialRegisters();
    private double _offSince; // when it went to power-down
    private double? _since; // when it began to measure continuously
    private double _taken; // measurements put into the registers
    private bool _reading;

    private int Mode => _registers[0x0A] & 15;

    private static byte[] InitialRegisters()
    {
        var registers = new byte[256];
        registers[0x00] = 0x48;
        return registers;
    }

    private void Update()
    {
        if (_since is not { } since || _reading)
        {
            return;
        }

        var count = Math.Floor((chip.Nanoseconds - since - 9 * Ms) / (10 * Ms)) + 1;
        if (count > _taken)
        {
            _taken = count;
            // (the field in the accelerometer's axes: 178, -240, 300 mG; its own X lies along Y, its Y along X, its Z against Z)
            int[] field = [-135, 99, -175];
            for (var i = 0; i < 3; i++)
            {
                _registers[0x03 + 2 * i] = (byte)(field[i] & 0xFF);
                _registers[0x04 + 2 * i] = (byte)((field[i] & 0xFFFF) >> 8);
            }

            _registers[0x02] |= 0x01;
        }
    }

    public void Write(int register, int value)
    {
        if (register == 0x0B && (value & 1) != 0)
        {
            Array.Fill(_registers, (byte)0, 0x02, 0x0E);
            _since = null;
            _offSince = chip.Nanoseconds;
            return;
        }

        if (register != 0x0A)
        {
            _registers[register] = (byte)value;
            return;
        }

        var wanted = value & 15;
        if (wanted != 0 && (Mode != 0 || chip.Nanoseconds - _offSince < 0.1 * Ms))
        {
            log($"AK8963 does not take mode {wanted}: it was not in power-down for 100 us");
            return;
        }

        _registers[0x0A] = (byte)value;
        Array.Fill(_registers, (byte)0, 0x02, 0x08);
        _taken = 0;
        _since = wanted == 6 ? chip.Nanoseconds : null;
        if (wanted == 0)
        {
            _offSince = chip.Nanoseconds;
        }
        else
        {
            log($"AK8963 {(wanted == 15 ? "fuse ROM" : wanted == 6 ? "100 Hz" : $"mode {wanted}")}" +
                $"{(wanted == 15 ? "" : $", {((value & 0x10) != 0 ? 16 : 14)} bits")}");
        }
    }

    /// <summary>A register's value; one past the 256 (the master's slave 0 reads on from 0xFF) reads 0, as JavaScript's undefined.</summary>
    public int Read(int register)
    {
        Update();
        if (register is >= 0x10 and <= 0x12)
        {
            return Mode == 15 ? new[] { 176, 180, 165 }[register - 0x10] : 0;
        }

        var value = register == 0x09 ? (_registers[0x0A] & 0x10) | (overflow && _taken > 0 ? 0x08 : 0)
            : register < 256 ? _registers[register] : 0;
        if (register is >= 0x03 and <= 0x08)
        {
            _reading = true;
            _registers[0x02] = 0;
        }
        else if (register == 0x09)
        {
            _reading = false;
            _registers[0x02] = 0;
        }

        return value;
    }
}

/// <summary>
/// InvenSense's MPU-9250 (RM-MPU-9250A-00 rev. 1.4, PS-MPU-9250A-01 rev. 1.0), at 0x68 or 0x69, with the AK8963 on its
/// auxiliary bus, as tools/rp2040-sim/devices/motion-fusion.mjs models it, lying still. It answers 100 ms after power-up.
/// WHO_AM_I (0x75) 0x71; PWR_MGMT_1 (0x6B: bit 7 resets every register, in 1 ms here); a sample every 1 ms x (1 +
/// SMPLRT_DIV) with the low-pass on, INT_STATUS (0x3A) bit 0 set by each and cleared by reading it; the acceleration from
/// the first sample on (0.1 g, -0.2 g, 0.974 g), the rotation 46 ms after the clock starts (10, -20, 5 degrees a second),
/// the temperature 25.00 C (1335). The I2C master (USER_CTRL, 0x6A, bit 5) runs with the samples: slave 4 (0x31 to 0x35)
/// one byte, I2C_MST_STATUS (0x36) bit 6 done, bit 4 not answered, cleared by reading; slave 0 (0x25 to 0x27) up to 15
/// bytes into EXT_SENS_DATA (0x49). mpu9250@6500: an MPU-6500, WHO_AM_I 0x70 and nothing on the auxiliary bus;
/// mpu9250@overflow: HOFL in ST2. It prints "MPU9250 0x68 200 Hz, +-2 g, +-250 degrees/s", "AK8963 100 Hz, 16 bits".
/// </summary>
public sealed class Mpu9250 : RegisterDevice
{
    private const double Ms = 1e6;

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly byte _who;
    private readonly Ak8963? _magnetometer;
    private double _from; // when its clock started
    private double _sampled; // up to when its samples are done
    private string? _shown;

    public Mpu9250(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("MPU9250")
    {
        _chip = chip;
        _log = text => log($"MPU9250 0x{JsText.Hex(address, 1)} {text}");
        _who = (byte)(at == "6500" ? 0x70 : 0x71);
        _magnetometer = at == "6500" ? null : new Ak8963(chip, log, at == "overflow");
        Reset(0);
    }

    private void Reset(double at)
    {
        Array.Clear(Registers);
        Registers[0x6B] = 0x01;
        Registers[0x75] = _who;
        _from = at;
        _sampled = at;
        _shown = null;
    }

    public override bool Start(bool read)
    {
        if (_chip.Nanoseconds < 100 * Ms || _chip.Nanoseconds < _from)
        {
            return false;
        }

        Update();
        return base.Start(read);
    }

    // Every sample whose time has come.
    private void Update()
    {
        var period = Registers[0x1A] % 8 is >= 1 and <= 6 ? (1 + Registers[0x19]) * Ms : Ms / 8;
        var due = Math.Floor((_chip.Nanoseconds - _sampled) / period);
        if (due <= 0)
        {
            return;
        }

        _sampled += due * period;
        Registers[0x3A] |= 0x01;
        int Range(int register) => (Registers[register] >> 3) & 3;
        int[] acceleration = [1638, -3277, 15958];
        for (var i = 0; i < 3; i++)
        {
            SetBigEndian(Registers, 0x3B + 2 * i, (acceleration[i] >> Range(0x1C)) & 0xFFFF);
        }

        SetBigEndian(Registers, 0x41, 1335);
        if (_sampled - _from >= 46 * Ms)
        {
            int[] rotation = [1310, -2620, 655];
            for (var i = 0; i < 3; i++)
            {
                SetBigEndian(Registers, 0x43 + 2 * i, (rotation[i] >> Range(0x1B)) & 0xFFFF);
            }
        }

        if ((Registers[0x6A] & 0x20) != 0)
        {
            Master();
        }
    }

    // What the I2C master does with a sample.
    private void Master()
    {
        Ak8963? Device(int address) => (address & 0x7F) == 0x0C ? _magnetometer : null;
        if ((Registers[0x34] & 0x80) != 0)
        {
            var device = Device(Registers[0x31]);
            if (device is null)
            {
                Registers[0x36] |= 0x10;
            }
            else if ((Registers[0x31] & 0x80) != 0)
            {
                Registers[0x35] = (byte)device.Read(Registers[0x32]);
            }
            else
            {
                device.Write(Registers[0x32], Registers[0x33]);
            }

            Registers[0x36] |= 0x40;
            Registers[0x34] &= 0x7F;
        }

        if ((Registers[0x27] & 0x80) != 0)
        {
            var device = Device(Registers[0x25]);
            if (device is null)
            {
                Registers[0x36] |= 0x01;
                return;
            }

            for (var i = 0; i < (Registers[0x27] & 15); i++)
            {
                Registers[0x49 + i] = (byte)device.Read(Registers[0x26] + i);
            }
        }
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0x6B && (value & 0x80) != 0)
        {
            Reset(_chip.Nanoseconds + Ms);
            _log("reset");
        }
    }

    public override void Stop()
    {
        var shown = $"{JsText.Number(1000.0 / (1 + Registers[0x19]))} Hz, +-{2 << ((Registers[0x1C] >> 3) & 3)} g, " +
            $"+-{250 << ((Registers[0x1B] >> 3) & 3)} degrees/s";
        if (Registers[0x1A] != 0 && shown != _shown)
        {
            _log(shown);
            _shown = shown;
        }
    }

    protected override byte Value(int register)
    {
        var value = Registers[register];
        if (register is 0x3A or 0x36)
        {
            Registers[register] = 0;
        }

        return value;
    }
}

/// <summary>
/// Bosch's BNO055 (BST-BNO055-DS000-18, rev. 1.8), at 0x28 or 0x29, the registers of page 0, as
/// tools/rp2040-sim/devices/motion-fusion.mjs models it, lying still. It answers 520 ms after power-up. ST_RESULT (0x36)
/// 0x0F. OPR_MODE (0x3D), 0 at power-up: 19 ms into the configuration mode, 7 ms into another (table 3-6), and a write that
/// comes sooner is lost, or says so. The data are zeros in the configuration mode and until the fusion has run for 30 ms,
/// when SYS_STATUS (0x39) says 5. A heading of 123.4 degrees, flat but for a roll of 1.5 and a pitch of -2, still, 24 C;
/// CALIB_STAT (0x35) 0x30, and 0xFF after 1 s. The calibration profile (0x55 to 0x6A) is there in the configuration mode,
/// and is taken in no other. bno055@running: in the NDOF mode since before the program started, calibrated;
/// bno055@failed: its magnetometer failed the test at power-up (ST_RESULT 0x0D); bno055@reset: its power dips 1.5 s after
/// the start. It prints "BNO055 0x28 mode 12".
/// </summary>
public sealed class Bno055 : RegisterDevice
{
    private const double Ms = 1e6;

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly byte[] _profile = new byte[22];
    private string? _option;
    private double _answersAt;
    private double _switchingUntil;
    private double? _fusionSince;

    public Bno055(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("BNO055")
    {
        _chip = chip;
        _log = text => log($"BNO055 0x{JsText.Hex(address, 1)} {text}");
        _option = at;
        _answersAt = at == "running" ? 0 : 520 * Ms;
        PowerUp();
        if (at == "running")
        {
            Registers[0x3D] = 0x0C;
            _fusionSince = -10e9;
        }
    }

    private void PowerUp()
    {
        Array.Clear(Registers);
        byte[] ids = [0xA0, 0xFB, 0x32, 0x0F, 0x11, 0x03, 0x15, 0x00];
        ids.CopyTo(Registers, 0x00);
        Registers[0x36] = (byte)(_option == "failed" ? 0x0D : 0x0F);
        Registers[0x3B] = 0x80;
        Registers[0x55 + 20] = 0xE0; // MAG_RADIUS 480 at power-up (section 4.2.1)
        Registers[0x55 + 21] = 0x01;
        Array.Copy(Registers, 0x55, _profile, 0, 22);
        _switchingUntil = 0;
        _fusionSince = null;
    }

    public override bool Start(bool read)
    {
        if (_option == "reset" && _chip.Nanoseconds >= 1500 * Ms)
        {
            _option = null;
            _answersAt = 2020 * Ms;
            PowerUp();
            _log("lost its power for a moment");
        }

        return _chip.Nanoseconds >= _answersAt && base.Start(read);
    }

    public override bool Write(byte value)
    {
        // (the register it writes may be past 0xFF: motion-fusion.mjs moves on without wrapping when it loses a write)
        if (Chosen && _chip.Nanoseconds < _switchingUntil)
        {
            _log($"loses a write to 0x{JsText.Hex(Pointer, 1)}: it is changing its mode");
            Pointer++;
            return true;
        }

        var configuring = (Registers[0x3D] & 15) == 0;
        if (Chosen && !configuring && Pointer != 0x3D && Pointer != 0x07)
        {
            _log($"does not take a write to 0x{JsText.Hex(Pointer, 1)} in mode {Registers[0x3D] & 15}");
            Pointer++;
            return true;
        }

        if (Chosen && Pointer > 0xFF)
        {
            Pointer = (Pointer + 1) & 0xFF; // a register the chip has not: the write goes nowhere
            return true;
        }

        return base.Write(value);
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0x3D)
        {
            var mode = value & 15;
            _switchingUntil = _chip.Nanoseconds + (mode == 0 ? 19 : 7) * Ms;
            _fusionSince = mode >= 8 ? _switchingUntil : null;
            _log($"mode {mode}");
        }
        else if (register == 0x6A)
        {
            Array.Copy(Registers, 0x55, _profile, 0, 22);
            _log($"calibration {string.Concat(_profile.Select(b => JsText.Hex(b)))}");
        }
    }

    protected override byte Value(int register)
    {
        var fusion = _fusionSince is { } since && _chip.Nanoseconds - since >= 30 * Ms;
        if (register == 0x39)
        {
            return (byte)(fusion ? 5 : 0);
        }

        if (register == 0x35)
        {
            return (byte)(!fusion ? 0 : _chip.Nanoseconds - _fusionSince!.Value < 1000 * Ms ? 0x30 : 0xFF);
        }

        if (register is >= 0x14 and <= 0x34)
        {
            if (!fusion)
            {
                return 0;
            }

            // rotation; heading, roll, pitch in sixteenths of a degree; the quaternion (a turn of 123.4 degrees about Z); the
            // linear acceleration; gravity (mg, or hundredths of m/s2 with UNIT_SEL's bit 0 clear); the temperature
            int G(int milli) => (Registers[0x3B] & 1) != 0 ? milli : (int)JsText.Round(milli * 0.980665);
            int[] words = [2, -1, 0, 1974, 24, -32, 7767, 0, 0, 14426, G(3), G(-2), G(1), G(35), G(26), G(999)];
            var word = register == 0x34 ? 24 : words[(register - 0x14) >> 1];
            return (byte)(register == 0x34 || register % 2 == 0 ? word & 0xFF : (word >> 8) & 0xFF);
        }

        return register < 256 ? Registers[register] : (byte)0; // past 0xFF: undefined, which the bus reads as 0
    }
}

/// <summary>The two motion sensors of tools/rp2040-sim/devices/motion-fusion.mjs: <see cref="Mpu9250"/>, <see cref="Bno055"/>.</summary>
public static class MotionFusion
{
    /// <summary>What may follow '@' for each (motion-fusion.mjs's FUSION_OPTIONS).</summary>
    public static IReadOnlyDictionary<string, string[]> Options { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["mpu9250"] = ["6500", "overflow"],
        ["bno055"] = ["running", "failed", "reset"],
    };
}
