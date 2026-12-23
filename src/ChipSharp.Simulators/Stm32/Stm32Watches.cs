using System.Globalization;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Peripherals.GPIOPort;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// What an STM32 chip's run watches, and the events file it writes: ChipSharp's watches of its Renode machines
/// (tests/ChipSharp.Tests/Renode/RenodeScript.cs, the machine's .py file of tests/scenarios/armv7m/machines), ported
/// from Python to C# line for line. A line a change: the machine's time in milliseconds with six decimals, then
/// <c>pin &lt;n&gt; &lt;state&gt;</c> (a pin's state as the GPIO's registers make it), <c>edge &lt;n&gt; &lt;0 or 1&gt;</c>
/// (a peripheral's level on a pin in alternate mode) or <c>baud &lt;port&gt; &lt;speed&gt;</c> (a UART's speed register
/// written). The watches are part of the machine, not only of its record: they also drive an input that nothing outside
/// drives to the level of its pull (Renode's GPIO models have none), and the pins driven from outside (a run's inputs).
/// <para>
/// A watch is a hook on a register's address, as Renode's <c>sysbus AddWatchpointHook</c> with the width DoubleWord and
/// the access Write: only the CPU's writes reach it (Renode runs the hooks in its CPU's access path, not in the bus), its
/// action runs for a write of 32 bits before the write is done, and any write the CPU makes at that address cuts the CPU's
/// run of instructions there (Stm32Chip's time).
/// </para>
/// </summary>
public sealed class Stm32Watches
{
    private readonly Stm32Chip _chip;
    private readonly TextWriter? _events;
    private readonly Dictionary<uint, List<(int Widths, Action<uint> Written)>> _hooks = [];
    private readonly List<IPinWatch> _ports = [];

    internal Stm32Watches(Stm32Chip chip, TextWriter? events)
    {
        _chip = chip;
        _events = events;
    }

    /// <summary>Whether a CPU write at <paramref name="address"/> meets a watch.</summary>
    internal bool IsWatched(uint address) => _hooks.ContainsKey(address);

    /// <summary>The actions of the watches at <paramref name="address"/> for a write of <paramref name="width"/> bytes, in the order they were set.</summary>
    internal void Written(uint address, uint value, int width)
    {
        foreach (var (widths, written) in _hooks[address])
        {
            if ((widths & width) != 0)
            {
                written(value);
            }
        }
    }

    /// <summary>Writes a line of the events file, at the machine's time (RenodeScript's chipsharp_emit: '%.6f %s\n').</summary>
    public void Emit(string text)
    {
        if (_events is null)
        {
            return;
        }

        var ns = _chip.Now;
        _events.Write(string.Create(CultureInfo.InvariantCulture, $"{ns / 1_000_000}.{ns % 1_000_000:D6} {text}\n"));
    }

    /// <summary>
    /// A watch on <paramref name="address"/> (chipsharp_watch): <paramref name="written"/> gets each value the CPU writes
    /// there with one of <paramref name="widths"/> (bytes: 1, 2 or 4, or several ORed together, as Renode's
    /// SysbusAccessWidth; 32 bits unless given). A write of any width at the address cuts the CPU's run (Stm32Chip).
    /// </summary>
    public void Watch(uint address, Action<uint> written, int widths = 4)
    {
        ArgumentNullException.ThrowIfNull(written);
        if (!_hooks.TryGetValue(address, out var hooks))
        {
            hooks = _hooks[address] = [];
        }

        hooks.Add((widths, written));
    }

    /// <summary>
    /// An SPI controller's transmit register (RenodeScript's chipsharp_watch_spi, a hook for each width): each write of 8,
    /// 16 or 32 bits there is a line <c>spi &lt;bus&gt; &lt;byte&gt;</c>, the write's low 8 bits in two hexadecimal digits.
    /// </summary>
    public void Spi(int bus, uint address)
    {
        foreach (var width in new[] { 1, 2, 4 })
        {
            Watch(address, value => Emit(string.Create(CultureInfo.InvariantCulture, $"spi {bus} {value & 0xFF:x2}")), width);
        }
    }

    /// <summary>
    /// A UART's speed register: each value but 0 written there is a line <c>baud &lt;port&gt; &lt;clock / value&gt;</c>,
    /// rounded half away from zero as IronPython's round (chipsharp_watch_baud).
    /// </summary>
    public void Baud(int port, uint address, long clockHz) => Watch(address, value =>
    {
        if (value != 0)
        {
            Emit(string.Create(CultureInfo.InvariantCulture,
                $"baud {port} {(long)Math.Round((double)clockHz / value, MidpointRounding.AwayFromZero)}"));
        }
    });

    /// <summary>
    /// An STM32F1 GPIO port (RenodeScript's Stm32f1Gpio): its pins numbered from <paramref name="firstPin"/>, its registers at
    /// <paramref name="address"/>; CRL and CRH as the watch has them start at their reset value, 0x44444444, and ODR at 0.
    /// </summary>
    public void F1Port(STM32F1GPIOPort port, uint address, int firstPin, int count = 16) =>
        _ports.Add(new F1PinWatch(this, port, address, firstPin, count));

    /// <summary>
    /// An STM32F2+ GPIO port (RenodeScript's Stm32Gpio): MODER, OTYPER, PUPDR and ODR start as the port's registers read
    /// when the watch is set (after the program is loaded, before it runs).
    /// </summary>
    public void Port(STM32_GPIOPort port, uint address, int firstPin, int count = 16) =>
        _ports.Add(new F2PinWatch(this, _chip, port, address, firstPin, count));

    /// <summary>
    /// Drives pin <paramref name="pin"/> (ChipSharp's numbering: the port times 16 plus the bit) from outside
    /// (chipsharp_drive); false when no watched port has it.
    /// </summary>
    public bool Drive(int pin, bool high)
    {
        foreach (var port in _ports.Where(port => pin >= port.First && pin < port.First + port.Count))
        {
            port.Drive(pin - port.First, high);
            return true;
        }

        return false;
    }

    /// <summary>Whether a watched port has pin <paramref name="pin"/>.</summary>
    public bool HasPin(int pin) => _ports.Any(port => pin >= port.First && pin < port.First + port.Count);

    private interface IPinWatch
    {
        int First { get; }

        int Count { get; }

        void Drive(int bit, bool high);
    }

    // ChipSharpEdges: a peripheral's level on a pin, written while the watch has the pin in alternate mode
    private sealed class Edges(Stm32Watches watches, Func<int, bool> alternate, int first, int bit) : IGPIOReceiver
    {
        public void OnGPIO(int number, bool value)
        {
            if (alternate(bit))
            {
                watches.Emit(string.Create(CultureInfo.InvariantCulture, $"edge {first + bit} {(value ? 1 : 0)}"));
            }
        }

        public void Reset()
        {
        }
    }

    // RenodeScript's Stm32f1Gpio
    private sealed class F1PinWatch : IPinWatch
    {
        private readonly Stm32Watches _watches;
        private readonly STM32F1GPIOPort _port;
        private readonly uint _base;
        private readonly uint[] _cr = [0x44444444, 0x44444444];
        private readonly string?[] _state;
        private readonly Dictionary<int, bool> _driven = [];
        private readonly Dictionary<int, bool> _pulled = [];
        private uint _odr;

        public F1PinWatch(Stm32Watches watches, STM32F1GPIOPort port, uint address, int first, int count)
        {
            (_watches, _port, _base, First, Count) = (watches, port, address, first, count);
            _state = new string?[count];
            foreach (var offset in new uint[] { 0x0, 0x4, 0xC, 0x10, 0x14 })
            {
                watches.Watch(address + offset, value => Written(address + offset, value));
            }

            for (var bit = 0; bit < count; bit++)
            {
                port.Connections[bit].Connect(new Edges(watches, Alternate, first, bit), 0);
            }
        }

        public int First { get; }

        public int Count { get; }

        public void Drive(int bit, bool high)
        {
            _driven[bit] = high;
            _port.OnGPIO(bit, high);
        }

        private uint Config(int bit) => (_cr[bit >> 3] >> (4 * (bit & 7))) & 0xF;

        private bool Alternate(int bit)
        {
            var config = Config(bit);
            return (config & 3) != 0 && (config & 8) != 0;
        }

        private void Written(uint address, uint value)
        {
            switch (address - _base)
            {
            case 0x0:
                _cr[0] = value;
                break;
            case 0x4:
                _cr[1] = value;
                break;
            case 0xC:
                _odr = value & 0xFFFF;
                break;
            case 0x10:
                _odr = (_odr & ~((value >> 16) & 0xFFFF)) | (value & 0xFFFF);
                break;
            case 0x14:
                _odr &= ~(value & 0xFFFF);
                break;
            }

            Update();
        }

        private void Update()
        {
            for (var bit = 0; bit < Count; bit++)
            {
                var config = Config(bit);
                var mode = config & 3;
                var cnf = config >> 2;
                var level = (_odr >> bit) & 1;
                string state;
                if (mode != 0)
                {
                    state = cnf >= 2 ? "alternate" : cnf == 1 ? (level != 0 ? "input" : "low") : (level != 0 ? "high" : "low");
                }
                else
                {
                    state = cnf == 2 ? (level != 0 ? "input pull-up" : "input pull-down") : cnf == 0 ? "input analog" : "input";
                }

                if (_state[bit] != state)
                {
                    _state[bit] = state;
                    _watches.Emit(string.Create(CultureInfo.InvariantCulture, $"pin {First + bit} {state}"));
                }

                if (mode == 0 && !_driven.ContainsKey(bit))
                {
                    var pull = cnf == 2 && level == 1;
                    if (_pulled.GetValueOrDefault(bit) != pull)
                    {
                        _pulled[bit] = pull;
                        _port.OnGPIO(bit, pull);
                    }
                }
            }
        }
    }

    // RenodeScript's Stm32Gpio
    private sealed class F2PinWatch : IPinWatch
    {
        private readonly Stm32Watches _watches;
        private readonly STM32_GPIOPort _port;
        private readonly uint _base;
        private readonly string?[] _state;
        private readonly Dictionary<int, bool> _driven = [];
        private readonly Dictionary<int, bool> _pulled = [];
        private uint _moder, _otyper, _pupdr, _odr;

        public F2PinWatch(Stm32Watches watches, Stm32Chip chip, STM32_GPIOPort port, uint address, int first, int count)
        {
            (_watches, _port, _base, First, Count) = (watches, port, address, first, count);
            _state = new string?[count];
            var bus = chip.Machine.Bus;
            _moder = bus.ReadDoubleWord(address + 0x00);
            _otyper = bus.ReadDoubleWord(address + 0x04);
            _pupdr = bus.ReadDoubleWord(address + 0x0C);
            _odr = bus.ReadDoubleWord(address + 0x14) & 0xFFFF;
            foreach (var offset in new uint[] { 0x00, 0x04, 0x0C, 0x14, 0x18 })
            {
                watches.Watch(address + offset, value => Written(address + offset, value));
            }

            for (var bit = 0; bit < count; bit++)
            {
                port.Connections[bit].Connect(new Edges(watches, Alternate, first, bit), 0);
            }
        }

        public int First { get; }

        public int Count { get; }

        public void Drive(int bit, bool high)
        {
            _driven[bit] = high;
            _port.OnGPIO(bit, high);
        }

        private bool Alternate(int bit) => ((_moder >> (2 * bit)) & 3) == 2;

        private void Written(uint address, uint value)
        {
            switch (address - _base)
            {
            case 0x00:
                _moder = value;
                break;
            case 0x04:
                _otyper = value;
                break;
            case 0x0C:
                _pupdr = value;
                break;
            case 0x14:
                _odr = value & 0xFFFF;
                break;
            case 0x18:
                _odr = (_odr & ~((value >> 16) & 0xFFFF)) | (value & 0xFFFF);
                break;
            }

            Update();
        }

        private void Update()
        {
            for (var bit = 0; bit < Count; bit++)
            {
                var mode = (_moder >> (2 * bit)) & 3;
                var pull = (_pupdr >> (2 * bit)) & 3;
                var level = (_odr >> bit) & 1;
                var state = mode switch
                {
                    1 when ((_otyper >> bit) & 1) != 0 => level != 0 ? "input" : "low",
                    1 => level != 0 ? "high" : "low",
                    2 => "alternate",
                    3 => "input analog",
                    _ => pull == 1 ? "input pull-up" : pull == 2 ? "input pull-down" : "input",
                };
                if (_state[bit] != state)
                {
                    _state[bit] = state;
                    _watches.Emit(string.Create(CultureInfo.InvariantCulture, $"pin {First + bit} {state}"));
                }

                if (mode == 0 && !_driven.ContainsKey(bit))
                {
                    var up = pull == 1;
                    if (_pulled.GetValueOrDefault(bit) != up)
                    {
                        _pulled[bit] = up;
                        _port.OnGPIO(bit, up);
                    }
                }
            }
        }
    }
}
