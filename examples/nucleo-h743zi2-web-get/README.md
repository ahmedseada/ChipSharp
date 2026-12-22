# nucleo-h743zi2-web-get

The board's Ethernet port, an address from your router's DHCP server, then a web page over it with Net's sockets:
`Ethernet.Connect`, `Net.Resolve`, `Net.Connect`, an HTTP/1.1 GET, the answer until the server closes. Then it watches
the cable. [`nucleo-h743zi2-fixed-address`](../nucleo-h743zi2-fixed-address/README.md) does the same with a fixed address.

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

## Build and flash

Once: `chipsharp setup -t nucleo-h743zi2` (clang, and lwIP 2.1.3, the TCP/IP stack a program that uses Ethernet is built with).
Then, in this folder:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NucleoH743zi2WebGet.dll -t nucleo-h743zi2
```

`build` says what it takes: **73.3 KB** of the 2 MB of flash, **50.9 KB** of the DTCM's 128 KB (lwIP's memory and the
program's 16 KB stack), and the 832 KB heap in the AXI SRAM, SRAM1-SRAM2 and SRAM4 (SRAM3 is the Ethernet DMA's). Then:

1. `chipsharp flash bin\Release\net10.0\NucleoH743zi2WebGet.dll -t nucleo-h743zi2` writes it with ChipSharp's own ST-LINK
   client through the board's STLINK-V3E, checks it and resets the chip, which runs the program;
2. Open the ST-LINK's serial port at 115200 baud, then press the black reset button (B2) to see the first lines.

The firmware has lwIP in it: its BSD licence asks that its notice go with the firmware you give to others
(THIRD-PARTY-NOTICES.txt, entry 28, has it).

## The checklist

1. The console says:

   ```
   ChipSharp on the NUCLEO-H743ZI2: a web page over Ethernet
   Ethernet.Connect: True after 3100 ms, address 192.168.1.42
   Net.Resolve("example.com"): 23.192.228.80 after 40 ms
   Net.Connect: socket 0 to 23.192.228.80:80 after 30 ms
   Status: HTTP/1.1 200 OK
   Read 1559 bytes in 120 ms; the last Read: -1 (Closed)
   Pull the cable out and put it back: each change is printed here
   ```

   (the times and the addresses yours). The jack's link LED is on.
2. Pull the cable out: `The cable is out`. Put it back: `The cable is back: address 192.168.1.42`, by itself, without a
   new `Ethernet.Connect` (the router gives the address again).
3. The same program built for the other STM32H743 Ethernet board (`-t weact-h743-lan8720`) prints the same lines.

lwIP runs only inside the program's calls of Ethernet and Net: the program's loop calls `Ethernet.IsConnected` every
250 ms, which also answers the network (ARP, DHCP's renewals, TCP's timers). A program of your own that waits
elsewhere for long (a `Timing.DelayMilliseconds(10_000)`) should call `Ethernet.IsConnected` now and then instead.

## When it does not work

| The console says | Why, and what to do |
|---|---|
| `Ethernet.Connect: False` at once, with no wait: the PHY did not answer on MDIO, or its 50 MHz clock did not start the MAC: JP6 and SB72 (above) |
| `Ethernet.Connect: False` after the wait | No address in 30 seconds: the cable, its other end, and that the router gives addresses (DHCP is on in nearly every router; a PC's port does not give any) |
| `No address: NotFound` or `Timeout` | The name server did not answer: the router's internet connection |
| `Net.Connect: Unreachable` or `Timeout` | The router gave an address but no way out |
| `Status:` with no status, `Read 0 bytes` | The server did not answer in 10 seconds: try again |
