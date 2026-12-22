# nucleo-h743zi2-fixed-address

The board's Ethernet port with a **fixed address**, then a web page over it with Net's sockets, as
[`nucleo-h743zi2-web-get`](../nucleo-h743zi2-web-get/README.md) does with an address from the router's DHCP server. For a board that must
always have the same address, or a network with no DHCP server. `Ethernet.Connect(address, subnetMask, gateway,
nameServer)` takes the same arguments in the same order as a W5500's `UseAddress`.

Built, and its Ethernet and Net code run in Renode's STM32H743, two boards on its switch
(`tests/ChipSharp.Tests/Ethernet/Stm32h743EthernetTests.cs`), with lwIP tested on the PC as well; **not yet tried on a
real board**, and this page is the checklist for its first run.

## What you need

- the NUCLEO-H743ZI2 (ST's Nucleo-144 board with the STM32H743ZI);
- a USB cable to its ST-LINK's Micro-B port (CN1): the board's power, the flasher and the console, all three;
- an Ethernet cable to your router (or a switch on it).

## Wiring

Nothing to wire. The board's PHY (U15), its RJ45 jack (CN14) and their pins are the board's own
(`targets/board/nucleo-h743zi2.json`, from ST's UM2407 Rev 6, Table 13); a program never names them. As the board
comes, **JP6 and SB72 are on** and **JP2 is on 1-2** (power from the ST-LINK's USB): UM2407 7.6.7 says JP6 and SB72
must be on for Ethernet, so check JP6 (beside the jack) if a board was changed. PA1, PA2, PA7, PB13, PC1, PC4, PC5,
PG11 and PG13 are the Ethernet port's, so `chipsharp check` keeps a program off them.

The console is the ST-LINK's virtual COM port (USART3 on PD8 and PD9, UM2407 Table 10): it shows as a serial port
on the PC (`COM5`, `/dev/ttyACM0`) at **115200 baud**.

## Your addresses

`Program.cs` has four addresses of a common home network (192.168.1.x, the router at 192.168.1.1): change them to
yours before you build. The board's address must be one the router does not give out (outside its DHCP range; the
router's settings page says which): two devices with one address both stop working. The subnet mask is 255.255.255.0
at most homes; the gateway is the router; the name server is who answers `Net.Resolve`, often the router too.

## Build and flash

Once: `chipsharp setup -t nucleo-h743zi2` (clang, and lwIP 2.1.3, the TCP/IP stack a program that uses Ethernet is built with).
Then, in this folder:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NucleoH743zi2FixedAddress.dll -t nucleo-h743zi2
```

`build` says what it takes: **73.3 KB** of the 2 MB of flash, **50.9 KB** of the DTCM's 128 KB (lwIP's memory and the
program's 16 KB stack), and the 832 KB heap in the AXI SRAM, SRAM1-SRAM2 and SRAM4 (SRAM3 is the Ethernet DMA's). Then:

1. `chipsharp flash bin\Release\net10.0\NucleoH743zi2FixedAddress.dll -t nucleo-h743zi2` writes it with ChipSharp's own ST-LINK
   client through the board's STLINK-V3E, checks it and resets the chip, which runs the program;
2. Open the ST-LINK's serial port at 115200 baud, then press the black reset button (B2) to see the first lines.

The firmware has lwIP in it: its BSD licence asks that its notice go with the firmware you give to others
(THIRD-PARTY-NOTICES.txt, entry 28, has it).

## The checklist

1. The console says:

   ```
   ChipSharp on the NUCLEO-H743ZI2: a web page over Ethernet, with a fixed address
   Ethernet.Connect: True after 2600 ms, address 192.168.1.50
   Net.Resolve("example.com"): 23.192.228.80 after 40 ms
   Net.Connect: socket 0 to 23.192.228.80:80 after 30 ms
   Status: HTTP/1.1 200 OK
   Read 1559 bytes in 120 ms; the last Read: -1 (Closed)
   Pull the cable out and put it back: each change is printed here
   ```

   (the times and the addresses yours). The jack's link LED is on.
2. Pull the cable out: `The cable is out`. Put it back: `The cable is back: address 192.168.1.50`, by itself, without a
   new `Ethernet.Connect`.
3. The same program built for the other STM32H743 Ethernet board (`-t weact-h743-lan8720`) prints the same lines.

lwIP runs only inside the program's calls of Ethernet and Net: the program's loop calls `Ethernet.IsConnected` every
250 ms, which also answers the network (ARP, DHCP's renewals, TCP's timers). A program of your own that waits
elsewhere for long (a `Timing.DelayMilliseconds(10_000)`) should call `Ethernet.IsConnected` now and then instead.

## When it does not work

| The console says | Why, and what to do |
|---|---|
| `Ethernet.Connect: False` at once, with no wait: the PHY did not answer on MDIO, or its 50 MHz clock did not start the MAC: JP6 and SB72 (above) |
| `Ethernet.Connect: False` after the wait | No link in 10 seconds: the cable and its other end |
| `No address: NotFound` or `Timeout` | The name server did not answer: the name server's address in Program.cs, and the router's internet connection |
| `Net.Connect: Unreachable` or `Timeout` | The gateway's address in Program.cs, or an address another device has |
| `Status:` with no status, `Read 0 bytes` | The server did not answer in 10 seconds: try again |
