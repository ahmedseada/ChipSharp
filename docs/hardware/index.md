# Hardware

Two libraries, as .NET IoT has System.Device.Gpio and Iot.Device.Bindings: **`ChipSharp.Hardware`** is what the chip
has (pins, timing, the clock, registers, interrupts, serial ports, analog inputs, PWM, the I2C and SPI buses), which
the chip's runtime does; **`ChipSharp.Components`** is the parts you connect to it (a character LCD, a 7-segment
display, a real-time clock, I2C sensors, shift registers, an ADC, I/O expanders, an EEPROM, a servo board, an OLED,
LED matrices, a 4-digit display, colour TFTs, an SD card and its FAT file system, settings and a FAT volume in the chip's
own flash (`Settings`, `StorageBlocks`: [Storage](storage.md#settings-and-storageblocks)), a button, a rotary encoder, a relay,
a buzzer, a servo, a DC motor, two kinds of stepper driver, a GPS receiver, an RFID reader, a 2.4 GHz radio, a Wi-Fi modem, an ultrasonic distance
sensor, DHT temperature and humidity sensors, a 1-Wire bus and its DS18B20 thermometers, a load-cell amplifier, an
IR remote's receiver and a keypad, below),
drivers in plain C# over `ChipSharp.Hardware`, which ChipSharp compiles with the program like any class library it
references (only what the program calls). A program references either or both.

`ChipSharp.Hardware` is what a program references to use the chip: `Pin`, `Timing`, `Registers` and `[Interrupt]`
(above), `Clock` (see [Date and time](../language/date-and-time.md)), `Interrupts` and the open-drain pins and pulses (see
[below](interrupts-open-drain-pulses.md)), the serial ports, analog inputs, PWM outputs and buses below, the analog
outputs of the chips with a DAC (`Dac`: [Analog outputs](dac.md)), the chip as a device on another board's I2C or SPI
bus (`I2cTarget`, `SpiPeripheral`: [I2C target](i2c-target.md), [SPI peripheral](spi-peripheral.md)), the bit
streams, pins the chip times itself (`Bitstream`, for WS2812 LEDs: [Bit streams](bitstream.md)), the pulse counters, a pin's edges counted in hardware
(`PulseCounter`: [Pulse counters](pulse-counter.md)), the console's own port as raw bytes (`ConsolePort`, for a
binary link with a PC: [The console's port](console-port.md)), and the flash the program leaves free or the data
EEPROM, for data that stays without power (`Storage`: [Storage](storage.md)), and the board's own flash chip that the
chip maps into memory (`ExternalFlash`, the WeAct STM32H743's 8 MB: [External flash](external-flash.md)), the
4-bit SD bus of the chips with an SD host controller (`SdBus`, under `SdCardSdio`: [SD bus](sd-bus.md)), the parallel bus
of a camera on the ESP32-CAM (`CameraBus`, under `Ov2640`: [Camera bus](camera-bus.md)), and
Bluetooth LE on the chip's own radio, a beacon or a GATT peripheral and the Nordic UART Service (`Ble`, `BleSerial`:
[Bluetooth LE](ble.md); on the PC's stand-in, and on the nRF52840 SuperMini through its SoftDevice: beacons, the GATT peripheral and BleSerial), and the
board as a USB keyboard, mouse, gamepad, MIDI device or drive beside a console on the chip's own USB port
(`UsbKeyboard`, `UsbMouse`, `UsbGamepad`, `UsbMidi`, `UsbDisk`: [USB devices](usb-devices.md)), the CAN controllers of the chips that have one (`Can`: [CAN bus](can.md)), the network's sockets (`Net`, `IpEndPoint`, `NetError`: [Networking](net.md)), the Wi-Fi radio as an access point (`WifiAccessPoint`: [Wi-Fi access point](wifi-access-point.md)) and ESP-NOW between ESP32s (`EspNow`, `MacAddress`: [ESP-NOW](esp-now.md)), these three on the PC (the last two as stand-ins) and on the ESP32-S3 and ESP32 boards, and a Thread network (`ThreadNetwork`, `Ipv6Address`: [Thread](thread.md)) and a Zigbee one (`Zigbee`, `ZigbeeAddress`: [Zigbee](zigbee.md)), so far as stand-ins on the PC. Every method is static and takes numbers and
spans, so nothing allocates and a chip without a heap has them all; those that do not wait can be called from an
interrupt handler. Each is set up before it is used, as a pin is with `Pin.Output`: `Uart.Open`, `Adc.Input`,
`Pwm.Output`, a bus's `Open`. A port, pin, clock or mode the chip does not have is a mistake in the program:
`chipsharp check -t <target>` names it where the value is a constant (the target file's `"pinFunctions"`, `"i2c"` and
`"spi"` list the pins and clocks), and on the chip the program stops with a message that says what is wrong
(`GPIO 6 is not an SDA pin of I2C0: its SDA pins are GPIO 0, 4, 8, 12, 16, 20, 24 and 28.`):

```
GPIO 6 cannot be UART1's TX on the target 'pico': 1 place in the top-level statements (IL_0009). UART1's TX can be GPIO 4, 8, 20 or 24.
```

A target without the capability (`"uart"`, `"adc"`, `"pwm"`, `"consoleInput"`, `"i2c"`, `"spi"`; the PC has none of
them) refuses the class altogether: `ChipSharp.Hardware.Adc needs analog inputs (an ADC), and the target 'host' has
none`. So does one without `"bitstream"`, which the RP2040, the RP2350, the ESP32, ESP32-S3, C3, C5 and C6, and the
AVRs have: `ChipSharp.Hardware.Bitstream needs a pin the chip times itself, and the target 'bluepill' has none`; one
without `"dac"`, which only the ESP32 and the
STM32H743 have: `ChipSharp.Hardware.Dac needs analog outputs (a DAC), and the target 'pico' has none`; one without
`"i2cTarget"` or `"spiPeripheral"`, which the RP2040, the RP2350, the ATmega328P, the STM32F103, the STM32F411 and the
ESP32-S3 have (the ESP32 the second alone):
`ChipSharp.Hardware.I2cTarget makes the chip a device on another chip's I2C bus, which ChipSharp does not do on the target
'esp32-devkitc'`; one without
`"pulseCounter"`: `ChipSharp.Hardware.PulseCounter needs a counter of a pin's edges in hardware, and the target 'uno'
has none`; one without a console (the PFS154) refuses `ConsolePort`; one without `"storage"` (the PFS154, the PC)
refuses `Storage`; and one without `"externalFlash"` (every board but the WeAct STM32H743) refuses `ExternalFlash`;
one without `"sdBus"` refuses `SdBus` and `SdCardSdio` ([the boards that have it](sd-bus.md#which-boards-have-it));
one without `"camera"` (every board but the ESP32-CAM) refuses `CameraBus` and `Ov2640`.
One without `"usbClasses"` (every board but the six whose console is the chip's own USB port) refuses the USB classes:
`ChipSharp.Hardware.UsbKeyboard needs a USB port whose device classes ChipSharp runs, and the target 'uno' has none`.
Every chip's file says `"ble": false` (the PC runs them on its stand-in, and the nRF52840 SuperMini runs every member of `Ble` and `BleSerial` in a build for its SoftDevice, on both its boards); elsewhere: `ChipSharp.Hardware.Ble needs
Bluetooth LE, and the target 'uno' has no Bluetooth radio`, or, on the ESP32s and the Pico W, that
ChipSharp does not drive their radio yet.

**On the PC** (`host`, `host-c`, `host-vm`), `Timing.DelayMilliseconds`, `DelayMicroseconds` and `Delay(TimeSpan)` wait
as on a chip, at least the time given and microseconds more (by the performance counter: Windows' `Sleep` for all but
the last 16 ms of a long one, so it uses no processor time then), and 0 or less returns at once. A PC has no pins and
no chip's registers: `chipsharp check -t host` refuses `Pin`'s `Output`, `Input`, `Write`, `Toggle`, `Read`, `Low` and
`Release` and `Registers.Read` and `Write` (`ChipSharp.Hardware.Pin needs a chip's pins, and the target 'host' has
none`), as it refuses interrupt handlers there (before, such a program passed the check and failed to link).

See also: [What C# compiles today](../language/what-compiles.md) and [Interrupts](../language/interrupts.md) for `Pin`, `Timing`, `Registers` and `[Interrupt]`; [Registers](registers.md) for a DMA's buffer and the order of memory and registers; each class of `ChipSharp.Hardware` and each part of `ChipSharp.Components` has a page, listed in [the index](../index.md#hardware).
