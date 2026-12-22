// A gateway between two buses: once a second the Pico reads three registers of a Modbus RTU meter on an RS485 bus and
// sends them as one frame on a CAN bus; a frame that comes the other way switches a relay (a coil) of the meter. It sends
// nothing on either bus until the button is pressed, and stops at the next press. Not yet tried on real buses.
//
// The RS485 transceiver is on UART1, its driver-enable pin on GPIO 6, which the port switches by itself. The Pico has no
// CAN controller, so an MCP2515 module on SPI0 is one; Forward takes any ICanBus, so on a chip with a controller of its
// own (an ESP32, a Blue Pill) the same code runs with "Can.Open(...); var can = new CanBus(0);". README.md has the wiring.
// No heap.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Button = 15;
const int Led = 25;                  // lit while it runs
const int Unit = 17;                 // the meter's Modbus address
const int FirstRegister = 107;       // three holding registers from here on, counted from 0
const int Relay = 0;                 // the coil a CAN frame switches
const int ReadingId = 291;           // the CAN id the registers go out under
const int SwitchId = 292;            // the CAN id whose first byte switches the relay: 0 is off

Pin.Input(Button, Pull.Up);          // to GND: high until pressed
Pin.Output(Led);

// Modbus's own 8E1; many meters come set to 8N1: README.md says how to open the port for them
var meter = new ModbusMaster(port: 1, tx: 4, rx: 5, baud: 19_200, driverEnable: 6);

Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var can = new Mcp2515(bus: 0, cs: 17);
if (!can.Open(bitrate: 500_000, crystal: 8_000_000))   // the number on the module's metal can: 8.000 or 16.000
{
    Console.WriteLine("No MCP2515 answers");
    return;
}

can.Filter(0, SwitchId, CanFrame.MaxStandardId);
Console.WriteLine("Ready: press the button to start");
while (true)
{
    Press();
    Pin.Write(Led, true);
    Console.WriteLine("Running");
    while (Pin.Read(Button))
    {
        Forward(ref meter, ref can);
        for (var i = 0; i < 100 && Pin.Read(Button); i++)
        {
            Switch(ref meter, ref can);
            Timing.DelayMilliseconds(10);
        }
    }

    Pin.Write(Led, false);
    Console.WriteLine("Stopped");
}

// The meter's registers, high byte first, in one CAN frame.
static void Forward<TBus>(ref ModbusMaster meter, ref TBus can) where TBus : struct, ICanBus
{
    Span<ushort> values = stackalloc ushort[3];
    if (!meter.ReadRegisters(Unit, FirstRegister, values))
    {
        Console.WriteLine($"The meter does not answer: {meter.Error}");
        return;
    }

    var frame = new CanFrame { Id = ReadingId, Length = 6 };
    for (var i = 0; i < values.Length; i++)
    {
        frame.Data[2 * i] = Bits.HighByte(values[i]);
        frame.Data[2 * i + 1] = Bits.LowByte(values[i]);
    }

    if (can.Send(frame))
    {
        Console.WriteLine($"{values[0]} {values[1]} {values[2]} sent");
    }
    else
    {
        Console.WriteLine($"The CAN bus takes no frame: {can.State}");
    }
}

// A frame with the relay's id: its first byte switches the meter's coil.
static void Switch<TBus>(ref ModbusMaster meter, ref TBus can) where TBus : struct, ICanBus
{
    while (can.Receive(out var frame))
    {
        if (frame.Length > 0 && !frame.Remote)
        {
            var on = frame.Data[0] != 0;
            if (meter.WriteCoil(Unit, Relay, on))
            {
                Console.WriteLine(on ? "Relay on" : "Relay off");
            }
            else
            {
                Console.WriteLine($"The relay does not switch: {meter.Error}");
            }
        }
    }
}

// Waits until the button is up, then for its next press.
static void Press()
{
    Timing.DelayMilliseconds(20);    // the contacts bounce
    while (!Pin.Read(Button))
    {
    }

    Timing.DelayMilliseconds(20);
    while (Pin.Read(Button))
    {
    }

    Timing.DelayMilliseconds(20);
    while (!Pin.Read(Button))
    {
    }

    Timing.DelayMilliseconds(20);
}
