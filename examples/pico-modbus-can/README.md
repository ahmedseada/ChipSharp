# pico-modbus-can

A gateway between two buses on the Raspberry Pi Pico. Once a second it reads three registers of a Modbus RTU meter on an RS485 bus (`ModbusMaster`) and sends them as one frame on a CAN bus (`Mcp2515`, as the Pico has no CAN controller). A CAN frame that comes the other way switches a relay of the meter. It sends nothing on either bus until the button is pressed, and stops at the next press.

**Not yet tried on real buses.** It is built, and run in the simulator, on the PC only.

## Wiring

| Pico | To |
|---|---|
| GPIO 15 | one leg of a push button, its other leg to GND |
| GPIO 4 (UART1's TX) | the RS485 module's DI |
| GPIO 5 (UART1's RX) | the RS485 module's RO |
| GPIO 6 | the RS485 module's DE and /RE, tied together |
| GPIO 18, 19, 17 | the MCP2515 module's SCK, SI and CS |
| GPIO 16 | the MCP2515 module's SO, **through a divider** (10 kOhm from SO, 20 kOhm to GND): the module runs at 5 V |
| 3V3 | the RS485 module's VCC, a MAX3485: a MAX485 needs 5 V, and then a divider on RO |
| VBUS (5 V) | the MCP2515 module's VCC |
| GND | both modules' GND, and the buses' common ground |
| GPIO 0 (UART0's TX) | a 3.3 V USB-to-serial adapter's RX, for the console (115200 baud) |

The meter's A and B go to the RS485 module's A and B (swap them when it does not answer), the CAN bus to the MCP2515 module's CANH and CANL, with 120 Ohm at each end of the bus (the module's jumper J1 is one).

## Set it to your meter

In `Program.cs`: `Unit` (the meter's address), `FirstRegister` (counted from 0: 107 is what a manual may call 108 or 40108) and `Relay`; the baud rate; the CAN ids and bitrate; and the crystal on the MCP2515 module, whose metal can says 8.000 or 16.000.

`ModbusMaster` opens the port as Modbus has it, 8E1. For a meter set to 8N1, open it yourself:

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600);
Uart.DriverEnable(1, 6);
var meter = new ModbusMaster(port: 1, baud: 9600);
```

On a chip with a CAN controller of its own (an ESP32, a Blue Pill), `Can.Open(...)` and `new CanBus(0)` take the MCP2515's place, and the rest stays.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoModbusCan.dll -t pico
chipsharp flash bin\Release\net10.0\PicoModbusCan.dll -t pico
```

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a meter and another CAN node, the button pressed at 200 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoModbusCan.uf2 --ms 1000 --uart-timing --serial 1=modbus --spi 0=mcp2515@17=8,500000 --input 15=high --input 15=low@200ms --input 15=high@260ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoModbusCan.uf2 --ms 1000 --uart-timing --serial 1=modbus --spi 0=mcp2515@17=8,500000 --input 15=high --input 15=low@200ms --input 15=high@260ms
```

It prints the request and the meter's answer, GPIO 6 going low with the request's last stop bit, `UART0: 555 0 100 sent`, the CAN frame `std 291`, and `UART0: Relay on`: the simulated node answers each frame under the next id, which is the one that switches the relay.

More: [Serial and bus parts](../../docs/components/serial-bus-parts.md), [CAN bus](../../docs/hardware/can.md).
