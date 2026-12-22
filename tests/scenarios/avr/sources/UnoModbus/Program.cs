// A Modbus RTU master on the Uno's one port, 8E1 at 19200 baud: read and write unit 17.
using ChipSharp.Components;
using ChipSharp.Hardware;

var bus = new ModbusMaster(0, 1, 0, 19_200);
bus.Timeout(100);
Span<ushort> registers = stackalloc ushort[3];
var ok1 = bus.ReadRegisters(17, 107, registers);
var e1 = (int)bus.Error;
var ok2 = bus.WriteRegister(17, 1, 3);
var e2 = (int)bus.Error;
var r3 = bus.ReadInputRegister(17, 8);
Console.WriteLine($"modbus {ok1} {e1} {registers[0]} {registers[2]} {ok2} {e2} {r3}");
