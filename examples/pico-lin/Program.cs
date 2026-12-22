// A LIN bus of two Raspberry Pi Picos, each with a LIN transceiver: the button on one switches the LED of the other. Both
// run this program; the one whose GPIO 14 is wired to GND is the responder, the other the commander.
//
// The commander sends frame 16, one byte (the lamp: 0 or 1), and asks for frame 17, three bytes, some eighty times a
// second, and says on the console when what comes back changes. Its button is on GPIO 15 to GND. Frame 17 is: the lamp as
// the responder has it, whether a frame went wrong since its last answer (LIN's response_error), and the frames 16 it has
// taken (0 to 255).
//
// The responder looks at the port in the timer event, every 200 us, so it answers in time whatever Main does. It does not
// watch the port (Uart.Watch): an RP2040 tells of a header in that event 32 bits late, and a response of three bytes must
// begin within 16 (docs/components/dmx-lin.md).
//
// Bench use only, with a 12 V supply of its own: a second commander on a car's bus disturbs the car. README.md has the
// wiring and the parts.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;
const int Role = 14;

Pin.Output(Led);
Pin.Input(Role, Pull.Up);
Uart.Open(1, tx: 4, rx: 5, Lin.Baud);
Timing.DelayMilliseconds(10);                  // the pull-up has settled, and both transceivers are awake
if (Pin.Read(Role))
{
    Command();
}
else
{
    Respond();
}

static void Command()
{
    Console.WriteLine("LIN commander, 19200 baud");
    var button = new Button(pin: 15);
    var bus = new LinCommander(port: 1);
    byte lamp = 0;
    var before = LinStatus.Refused;            // (which no frame of these is)
    var lit = -1;
    Span<byte> state = stackalloc byte[3];
    while (true)
    {
        button.Update();
        if (button.Pressed)
        {
            lamp ^= 1;
        }

        var status = bus.Send(Frame.Lamp, lamp);
        if (status == LinStatus.Ok)
        {
            status = bus.Request(Frame.State, state);
        }

        if (status != before || (status == LinStatus.Ok && state[0] != lit))
        {
            before = status;
            lit = state[0];
            Console.WriteLine(status switch
            {
                LinStatus.Ok => lit == 1 ? "the responder's lamp is on" : "the responder's lamp is off",
                LinStatus.NoResponse => "no responder answers",
                LinStatus.Silent => "the bus is silent: the transceiver's supply, its wake-up, the wiring",
                LinStatus.Disturbed => "something else is talking on the bus",
                _ => "a damaged answer",
            });
        }

        Timing.DelayMilliseconds(5);
    }
}

static void Respond()
{
    Console.WriteLine("LIN responder, 19200 baud");
    Timing.EveryMicroseconds(200);             // Node.Poll: under 4 of the 16 bits that an answer may begin late
    var seen = 0;
    var quiet = 0;
    while (true)
    {
        // no command for a second: the lamp off, whatever it was
        quiet = Node.Commands == seen ? Math.Min(quiet + 1, 100) : 0;
        seen = Node.Commands;
        if (quiet == 100)
        {
            var on = Interrupts.Off();         // no command comes between the look and the write
            if (Node.Commands == seen)
            {
                Node.Lamp = 0;
            }

            Interrupts.Restore(on);
        }

        Pin.Write(Led, Node.Lamp != 0);
        Timing.DelayMilliseconds(10);
    }
}

// The frames' identifiers, which both ends agree on
static class Frame
{
    public const int Lamp = 16;
    public const int State = 17;
}

static class Node
{
    // the handler's alone; what it shares with Main is volatile
    private static LinResponder _node = new LinResponder(port: 1);
    private static bool _wrong;
    public static volatile int Lamp;
    public static volatile int Commands;

    [Interrupt(Event.Timer)]
    private static void Poll()
    {
        while (true)
        {
            switch (_node.Update())
            {
                case LinEvent.None:
                    return;
                case LinEvent.Header when _node.Id == Frame.Lamp:
                    _node.Receive(length: 1);
                    break;
                case LinEvent.Header when _node.Id == Frame.State:
                    _node.Respond((byte)Lamp, (byte)(_wrong ? 1 : 0), (byte)Commands);
                    break;
                case LinEvent.Received:
                    Lamp = _node[0] & 1;
                    Commands++;
                    break;
                case LinEvent.Sent:
                    _wrong = false;            // the commander has been told
                    break;
                case LinEvent.Error:
                    _wrong = true;
                    break;
            }
        }
    }
}
