namespace ChipSharp.Simulators.Devices;

/// <summary>A touch on an XPT2046's panel: up, or pressed at X and Y (0 to 4095 along each) through a contact of some ohms.</summary>
public sealed record Xpt2046Touch(bool Up, double X = 0, double Y = 0, double Ohms = 0);

/// <summary>
/// An XPT2046 resistive touch controller on an SPI bus, its chip select and maybe its PENIRQ on pins of the program's:
/// --spi 0=xpt2046@PB2,PD2=up,1200/3000/400@100ms,up@300ms (<see cref="SpiParts"/>), as its datasheet ("XPT2046 Data
/// Sheet", 2007.5) describes it and tools/rp2040-sim/devices/xpt2046.mjs models it, with a panel of two resistor plates
/// pressed at a place (0 to 4095 along each) through a contact of some ohms:
/// <list type="bullet">
/// <item>a byte with bit 7 set, when no conversion's bits are left to send, is a control byte (tables 6 and 7): bits 6-4
/// what is measured, bit 3 8 bits, bit 2 single-ended, bits 1 and 0 the power-down bits. The next 16 clocks bring a 0,
/// the 12 bits, most significant first, and three 0s (figure 12)</item>
/// <item>X is the place along X, Y along Y (table 5). For Z1 and Z2 the supply is across Y+ and X-, so the current goes
/// through the Y plate from Y+ to the contact, the contact, and the X plate from there to X-: Z1 is what X+ sees, the X
/// plate's side of the contact, Z2 what Y- sees, the Y plate's (figure 11). With nothing pressed Z1 is 0 and Z2 4095, and
/// X and Y read whatever is on the floating plate (123 and 3210 here)</item>
/// <item>the first conversion after the plates that are driven change reads a sixteenth low, as on a panel with filter
/// capacitors (Touch Screen Settling); a conversion with PD0 0 turns the panel off after it</item>
/// <item>PENIRQ is low while the panel is pressed and the chip asleep (after a conversion with PD0 0), low during X, Y and
/// Z measurements, and off, pulled up, after one with PD0 1 (PENIRQ Output, table 8). Before the first control byte it is
/// taken as off: the sheet does not say</item>
/// <item>SPI mode 0 (or 3), up to 2 MHz at 2.7 V</item>
/// </list>
/// The plates' resistances are this model's, 300 ohms for X and 500 for Y. Each select is a line, its measurements in
/// order (+ after one that leaves the panel on):
/// <code>
/// SPI0 XPT2046 Z1 802+ 856+, Z2 2112, X 1125+ 1200+ 1200+ 1200+, Y ...
/// </code>
/// </summary>
public sealed class Xpt2046 : ISpiDevice
{
    private const double XPlate = 300, YPlate = 500;

    private static readonly Dictionary<int, string> Names = new()
    {
        [1] = "Y",
        [3] = "Z1",
        [4] = "Z2",
        [5] = "X",
    };

    private readonly IReadOnlyList<(double At, Xpt2046Touch Value)> _changes;
    private readonly (GpioPort Port, int Bit)? _irq;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly Queue<byte> _queue = new(); // the bytes still to send of the conversion under way
    private readonly List<(string Name, int Value, bool Stay)> _done = []; // this select's measurements
    private readonly HashSet<string> _said = [];
    private string? _on; // the plates driven since the last conversion that left them on
    private bool _asleep; // PENIRQ is on

    public Xpt2046(IReadOnlyList<(double At, Xpt2046Touch Value)> changes, (GpioPort Port, int Bit)? irq, SimulatedChip chip,
        Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(chip);
        _changes = changes;
        _irq = irq;
        _chip = chip;
        _report = report;
        if (irq is not null)
        {
            Drive();
            foreach (var (at, _) in changes.Where(change => change.At > 0))
            {
                chip.CreateAlarm(() => Drive()).Schedule(at - chip.Nanoseconds);
            }
        }
    }

    public string Name => "XPT2046";

    /// <summary>"1200/3000/400", the place and the contact's ohms, or "up"; null when it is neither.</summary>
    public static Xpt2046Touch? ParseTouch(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text == "up")
        {
            return new Xpt2046Touch(true);
        }

        var parts = text.Split('/').Select(Timeline.ParseNumber).ToArray();
        return parts.Length is 3 && parts[0] is >= 0 and <= 4095 && parts[1] is >= 0 and <= 4095 && parts[2] >= 0
            ? new Xpt2046Touch(false, parts[0], parts[1], parts[2])
            : null;
    }

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 2e6)
        {
            Once($"clock {hertz} Hz, above its 2 MHz at 2.7 V");
        }

        var answer = _queue.Count > 0 ? _queue.Dequeue() : (byte)0;
        // 15 or 16 clocks a conversion: a control byte may come while the last bits go
        if ((value & 0x80) != 0 && _queue.Count == 0)
        {
            Convert(value);
        }

        return answer;
    }

    public void Deselect()
    {
        _queue.Clear();
        var groups = new List<(string Name, List<string> Values)>();
        foreach (var (name, value, stay) in _done)
        {
            if (groups.Count == 0 || groups[^1].Name != name)
            {
                groups.Add((name, []));
            }

            groups[^1].Values.Add($"{value}{(stay ? "+" : "")}");
        }

        if (groups.Count > 0)
        {
            _report($"XPT2046 {string.Join(", ", groups.Select(group => $"{group.Name} {string.Join(' ', group.Values)}"))}" +
                (_asleep ? "" : ": left on, PENIRQ off"));
        }

        _done.Clear();
        Drive();
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report($"XPT2046 {text}");
        }
    }

    // PENIRQ: low while pressed and asleep (or when told low), else off, pulled up
    private void Drive(bool? low = null)
    {
        if (_irq is { } irq)
        {
            var isLow = low ?? (_asleep && !Timeline.ValueAt(_changes, _chip.Nanoseconds).Up);
            SpiParts.Drive(irq, !isLow);
        }
    }

    private void Convert(byte control)
    {
        if (!Names.TryGetValue((control >> 4) & 7, out var name) || (control & 0x0C) != 0)
        {
            Once($"control byte {control:x}: not modelled (12 bits, differential, X, Y, Z1 or Z2 are)");
            _queue.Clear();
            _queue.Enqueue(0);
            _queue.Enqueue(0);
            return;
        }

        var touch = Timeline.ValueAt(_changes, _chip.Nanoseconds);
        var value = name switch
        {
            "X" => 123.0,
            "Y" => 3210,
            "Z1" => 0,
            _ => 4095,
        };
        if (!touch.Up)
        {
            var below = XPlate * touch.X / 4096; // the X plate from the contact to X-
            var above = YPlate * (1 - (touch.Y / 4096)); // the Y plate from Y+ to the contact
            var whole = below + touch.Ohms + above;
            value = name switch
            {
                "X" => touch.X,
                "Y" => touch.Y,
                "Z1" => 4096 * below / whole,
                _ => 4096 * (below + touch.Ohms) / whole,
            };
        }

        var plates = name == "Z2" ? "Z1" : name;
        if (_on != plates)
        {
            value -= value / 16;
        }

        var measured = (int)Math.Min(4095, Math.Floor(value));
        var stay = (control & 1) != 0;
        _on = stay ? plates : null;
        _asleep = !stay;
        _queue.Clear();
        _queue.Enqueue((byte)(measured >> 5));
        _queue.Enqueue((byte)((measured << 3) & 0xFF));
        _done.Add((name, measured, stay));
        Drive(true);
    }
}
