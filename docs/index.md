# ChipSharp documentation

What ChipSharp is, its chips and boards and the quick start are in the [README](../README.md); the status of each chip
in full is in [Status by chip](targets/index.md#status-by-chip).

## Start

- [Quick start](../README.md#quick-start): what you need, installing ChipSharp from nuget.org (or building it), a first program on the PC, a Pico and an Arduino Uno or Nano
- [Chips and boards](../README.md#chips-and-boards): every board target, by backend and architecture, with its status
- [How it works, in short](../README.md#how-it-works): from C# to the image a board takes

## Targets

- [Targets: what a chip has](targets/index.md): the target files, every board and chip, and their capabilities, the [status by chip](targets/index.md#status-by-chip), and the Pico's console on its own USB port (`pico-usb`)
- [Raspberry Pi Pico and Pico W (RP2040)](targets/pico.md) (`pico`, `pico-w`): what the chip has, build, simulate and flash, the pins, the console, the runtime, the Pico W's Wi-Fi chip, limits
- [RP2040 + W25Q128](targets/rp2040-w25q128.md) (`rp2040-w25q128`, `rp2040-w25q128-usb`): a bare RP2040 board on Raspberry Pi's reference design, 16 MB of flash, no LED, every GPIO free
- [Arduino Uno](targets/uno.md) (`uno`): setting up, build, simulate and flash, the pins, timers, clock and buses, what runs, limits, how it works on an AVR, examples
- [Arduino Nano](targets/nano.md) (`nano`, `nano-old-bootloader`): what differs from the Uno, the two bootloaders, examples, limits
- [ATmega328P on its own](targets/atmega328p.md) (`atmega328p-bare`, `atmega328p-bare-16mhz`): the Uno's chip on a breadboard at 8 or 16 MHz, flashing through ISP (USBASP or Uno), the fuses, pins on the DIP-28, the console through a USB-UART adapter, limits
- [ATmega32U4](targets/atmega32u4.md) (`promicro`): the Pro Micro, its USB console and 1200-baud reset, pins, the simulator's USB model, limits
- [ATtiny85](targets/attiny85.md) (`attiny85`, `digispark`): the chip on its own through an Uno as ISP or a USBASP and the Digispark through micronucleus, the fuses, the Digispark bootloader on a bare ATtiny85, the console sent bit by bit, pins, the simulator's model, limits
- [PFS154 and STM8S103 (through C and SDCC)](targets/pfs154-stm8s103.md): what the two chips share: the C code generator, SDCC, floats, limits, flashing
- [PFS154](targets/pfs154.md) (`pfs154-bare`): the runtime every Padauk chip shares, its console on PA7, the 8 MHz boards (`<chip>-bare-8mhz`), and the Padauk examples (`examples/padauk-*`, one set for all eight chips, `padauk-hello` for easypdkprog's run mode); not yet tried on a real board
- [Padauk cores: PDK13, PDK14 and PDK15](targets/padauk-cores.md): the cores the Padauk runtime builds for, what it does differently on each, the chip data (port B, PWM outputs, PADIER) and the address checks
- [PFS172](targets/pfs172.md) (`pfs172-bare`): the PFS154's runtime as data, its own register map and pinouts, wiring it to the programmer; discontinued by Padauk; not yet tried on a real board
- [PFS122](targets/pfs122.md) (`pfs122-bare`): the PFS172's replacement, what is assumed from the PFS172, flashing it as `PFS172`; not yet tried on a real board
- [PMS154C](targets/pms154c.md) (`pms154c-bare`): the PFS154's one-time programmable twin, packages and pins, flashing it once; not yet tried on a real board
- [PMS171B](targets/pms171b.md) (`pms171b-bare`): one-time programmable, 1.5K words and 96 bytes, its moved registers, PB0 open drain; not yet tried on a real board
- [PMS152](targets/pms152.md) (`pms152-bare`): one-time programmable, 1.25K words and 80 bytes, no TM3; not yet tried on a real board
- [PMS150C](targets/pms150c.md) (`pms150c-bare`): the PDK13 chip, one-time programmable, 1K words and 64 bytes, no port B, its 36 bytes of stack measured, wiring the SOP8/DIP8 and SOT23-6 to the programmer; not yet tried on a real board
- [PFS173](targets/pfs173.md) (`pfs173-bare`): the PDK15 chip, 3K words of flash and 256 bytes, its register map above 0x3f, Pin.Toggle without xor io, a; discontinued by Padauk; not yet tried on a real board
- [STM8S103](targets/stm8s103.md) (`stm8s103-board`): the board and the examples
- [ESP32-C5](targets/esp32c5.md) (`esp32c5-devkitc`, `esp32c5-mini`): the chip, its examples and limits; a program that uses Wi-Fi: the ESP-IDF build
- [ESP32-C6](targets/esp32c6.md) (`esp32c6-supermini`): the chip, its examples and limits; not yet tried on a real board; a program that uses Wi-Fi: the ESP-IDF build
- [ESP32-C3](targets/esp32c3.md) (`esp32c3-supermini`): the chip, its examples and limits; not yet tried on a real board; a program that uses Wi-Fi: the ESP-IDF build
- [ESP32 and ESP32-S3 (Xtensa)](targets/esp32-esp32s3.md): what the two chips share: setting up, build, simulate and flash, the two images, Xtensa, what runs, chipsim, limits
- [ESP32](targets/esp32.md) (`esp32-devkitc`): the runtime, the peripherals and the examples
- [AI-Thinker ESP32-CAM](targets/esp32-cam.md) (`esp32-cam`): the ESP32 board with a camera and a microSD slot, its pins and its example; not yet tried on a real board
- [ESP32-S3](targets/esp32s3.md) (`esp32s3-devkitc`, `esp32s3-n16r8`): the runtime, the peripherals and the examples; the N16R8's heap in its octal PSRAM
- [ESP8266](targets/esp8266.md) (`d1-mini`): the D1 Mini, the call0 runtime, the flash image, the 52 MHz clock, the pins, what runs in QEMU's LX106 and chipsim, limits
- [CH32V003](targets/ch32v003.md) (`ch32v003-evt`, `ch32v003-core`): what runs, examples, flashing, chipsim, limits
- [Blue Pill (STM32F103C8)](targets/bluepill.md) (`bluepill`, `bluepill-usb`): the ARMv7-M base, the runtime, flashing with probe-rs, the console on USB (`bluepill-usb`), Renode, examples, limits
- [Black Pill (STM32F411CE)](targets/blackpill.md) (`blackpill-f411`, `blackpill-f411-usb`): the Cortex-M4F on the ARMv7-M base, the console on the USB port (`blackpill-f411-usb`), the runtime, flashing with probe-rs (and USB DFU by hand), Renode, examples, limits
- [nRF52840 SuperMini (nRF52840)](targets/nrf52840.md) (`nrf52840-supermini`, `nrf52840-supermini-usb`): the console on USB (`nrf52840-supermini-usb`), the memory under the UF2 bootloader, the runtime (TIMER1's time, EasyDMA), flashing the .uf2, Renode, examples, limits, Bluetooth LE beacons (the build for the SoftDevice), Thread (the build with OpenThread)
- [RP2350 (Arm)](targets/rp2350.md) (`rp2350-zero`): the IMAGE_DEF boot, the runtime on the ARMv7-M base with its time on TIMER0, UF2 to the RP2350 drive, rp2350js and what the harness answers, the WS2812 on GPIO 16, the console on USB (`rp2350-zero-usb`), examples, limits
- [Pimoroni Pico Plus 2](targets/pico-plus2.md) (`pico-plus2`): the RP2350B with 16 MB of flash and 8 MB of PSRAM as the heap
- [WeAct MiniSTM32H743 (STM32H743)](targets/h743.md) (`weact-h743`, `weact-h743-usb`): the Cortex-M7 on the ARMv7-M base, the console on the USB port (`weact-h743-usb`), the LDO and 400 MHz, the heap in the AXI SRAM, flashing with probe-rs, Renode, examples, limits
- [A chip page's template](targets/_template.md): the headings a new chip's page starts from

## Language

- [What C# compiles today](language/what-compiles.md): on every chip, on the small chips, on a chip with a heap, stack buffers, and when `chipsharp check` says no
- [Known differences from .NET and gaps](language/differences-and-gaps.md): where a program behaves differently, what does not compile yet, what does not fit, each chip's gaps
- [Memory](language/memory.md): the heap and its collector, and how much is free (Memory.HeapFree, HeapSize, SystemFree)
- [Interrupts](language/interrupts.md)
- [Date and time](language/date-and-time.md)

## Hardware

- [Hardware](hardware/index.md): `ChipSharp.Hardware` and `ChipSharp.Components`, and what a program references
- [Pins](hardware/pins.md)
- [Registers](hardware/registers.md): any register by address, and a DMA's buffer
- [Ethernet](hardware/ethernet.md): the board's own port on the ESP32's MAC (WT32-ETH01, Olimex ESP32-POE) and the STM32H743's under lwIP (NUCLEO-H743ZI2, WeAct H743 with a LAN8720 module), DHCP or a fixed address, Net over it
- [Networking](hardware/net.md): Net (TCP, UDP, names), IpEndPoint, NetError; INetwork and NetStack for code written once for any network part: on the PC (Winsock) so far; the ESP32-S3 and ESP32 next
- [Wi-Fi access point](hardware/wifi-access-point.md): `WifiAccessPoint` and `IWifiAccessPoint`: a Wi-Fi network of the board's own on the ESP32-S3 and ESP32 (through ESP-IDF, not yet tried on a real board), and a stand-in on the PC
- [ESP-NOW](hardware/esp-now.md): `EspNow` and `MacAddress`, messages between ESP32s: on the ESP32-S3 and ESP32 (through ESP-IDF, not yet tried on a real board), and a stand-in on the PC with scripted peers and a trace
- [USB devices](hardware/usb-devices.md): `UsbKeyboard`, `UsbMouse`, `UsbGamepad`, `UsbMidi`, `UsbDisk` and `UsbDrive`, which boards have them, and the USB ids
- [I2S audio](hardware/i2s.md): digital audio from microphones and to amplifiers, the chip the bus's controller, with DMA (the RP2040's and the RP2350's PIO, the ESP32's and the ESP32-S3's I2S)
- [Names, not numbers](hardware/names.md): I2C register values and SPI bytes with no buffer, Bits, every I2C part's address by name, colours (Color, Rgb, Hsv), Bluetooth's assigned numbers (BleCompany, BleService, BleCharacteristic), named flags, and check's hints, the bytes themselves (params), pictures drawn as text (Picture.Row)
- [Interrupts off, open-drain lines and pulses](hardware/interrupts-open-drain-pulses.md)
- [Serial ports (UART)](hardware/uart.md): the serial ports and the console's input (Console.Read, ReadLine, KeyAvailable); frame formats (8E1, 8N2, 7E1, ...), WaitSent, breaks sent and received, an RS485 driver-enable pin, for Modbus RTU, DMX512 and LIN
- [The console's port](hardware/console-port.md): the console's own port as raw bytes, for a binary link with a PC, with no runtime text on it
- [Analog inputs (ADC)](hardware/adc.md)
- [PWM outputs](hardware/pwm.md)
- [Analog outputs (DAC)](hardware/dac.md): the ESP32's and the STM32H743's DACs
- [Bit streams](hardware/bitstream.md): pins the chip times itself, for WS2812 LEDs (the RP2040's and the RP2350's PIO, the ESP32s' RMT, and the AVRs' loop counted in cycles)
- [Storage](hardware/storage.md): the flash the program leaves free, or the data EEPROM, for data that stays without power
- [External flash](hardware/external-flash.md): the WeAct H743 board's 8 MB QSPI flash, mapped into the chip's memory and written through `ExternalFlash`
- [Pulse counters](hardware/pulse-counter.md): a pin's edges counted in hardware, a frequency measured, a pin held high for an exact number of periods
- [I2C](hardware/i2c.md)
- [SPI](hardware/spi.md): the bus, and frames of 1 to 16 bits (`Spi.WriteFrames`, `Spi.TransferFrames`, `SpiFrames`)
- [I2C target](hardware/i2c-target.md): the chip as a device at an address on another board's bus, and wiring two boards
- [SPI peripheral](hardware/spi-peripheral.md): the chip as a device behind a select pin on another board's bus
- [SD bus](hardware/sd-bus.md): the 4-bit SD bus of the STM32H743, the STM32F411, the ESP32 and the ESP32-S3, under `SdCardSdio`
- [CAN bus](hardware/can.md): the chips' own CAN controllers (the ESP32 family's TWAI, the Blue Pill's bxCAN, the STM32H743's FDCAN), standard bitrates, filters, loopback, a transceiver's wiring, ICanBus
- [Camera bus](hardware/camera-bus.md): the parallel bus of the ESP32-CAM's camera, under `Ov2640`
- [Wi-Fi](hardware/wifi.md): `Wifi` on the PC and the ESP32-S3, ESP32, ESP32-C3, C6 and C5 boards; any chip through an ESP-AT modem; `IWifi` for code written once for any Wi-Fi part
- [A program that uses Wi-Fi: the ESP-IDF build](targets/esp-idf.md): on the ESP32-S3 and ESP32 boards a program that calls Wifi is built as an ESP-IDF v6.1.1 app; what it needs (chipsharp setup --with-wifi), its images, the flash of three files, sizes; since wave 2 E1, the serial ports, I2C and SPI in a Wi-Fi program on the S3; since E2a, PWM, the ADC (ADC1 while Wi-Fi is on) and the ESP32's DAC on both chips; since E2b, the pulse counters and bit streams on both chips and the serial ports, I2C and SPI on the ESP32; since E3, Storage, ConsolePort and the heap in the PSRAM (targets/esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program); since Bluetooth LE step 7 a program that calls Ble or BleSerial too (step 7; on the C3, C6 and C5 since step 8) (targets/esp-idf.md#bluetooth-le-in-the-esp-idf-build); since wave 2 D2 the RISC-V chips, the ESP32-C3, C6 and C5, with Wifi, Net and the peripherals ([the RISC-V chips](targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5))
- [Bluetooth LE](hardware/ble.md): Ble and BleSerial (Nordic UART Service): the API, its check, a stand-in on the PC (-t host), the nRF52840 SuperMini through its SoftDevice S140 6.1.1 (Renode stand-in), and the ESP32-S3 and ESP32 (step 7) and ESP32-C3, C6 and C5 (step 8) through ESP-IDF's NimBLE (built, not run; examples esp32s3-ble-serial, esp32c3/c6/c5-ble-serial)
- [Thread](hardware/thread.md): ThreadNetwork and Ipv6Address: a mesh network over IEEE 802.15.4 on the ESP32-C6 through ESP-IDF's OpenThread and on the nRF52840 SuperMini with OpenThread built in (neither yet tried on a real board), and a stand-in on the PC
- [Zigbee](hardware/zigbee.md): the board as a device of a Zigbee network (a light, an outlet, a sensor), on the ESP32-C6 through Espressif's Zigbee stack (not yet tried on a real board), and a stand-in on the PC
- [Hardware in the simulators](hardware/simulator.md): buses (an ADS1115 and an MCP4822 among the devices), serial ports, analog inputs and PWM in the simulator, DAC outputs, a Padauk chip in a programmer's socket (--padauk), serial line control (formats, breaks, --uart-timing, --break), MAX6675 and MAX31855 thermocouples, the XPT2046 touch screen, thermocouple converters, a touch controller and three displays whose pictures go to PNG files, a TM1638 board on three pins (--tm1638), the HT16K33, the SSD1309 and SSD1327 OLEDs (PNG), APA102 strips and the HC-12 radio, the AVR chips in chipsim (chipsim atmega328p, atmega32u4, attiny85; a board's real bootloader with --boot and --serial-tcp), and the RP2040 and RP2350 in chipsim (chipsim rp2040, rp2350, two-chips; the RP2350's boot ROM, the exit codes)

## Components

- [Audio parts](components/audio.md): INMP441 I2S microphone, MAX98357A I2S amplifier
- [LCD, on an I2C backpack or straight on six pins](components/lcd.md)
- [7-segment display](components/seven-segment.md): one digit on its own pins, and 2 to 8 digits lit one at a time (SevenSegmentDigits)
- [Real-time clocks (DS1307, PCF8563)](components/ds1307.md)
- [Real-time clock on three pins (DS1302)](components/ds1302.md)
- [I2C sensors](components/i2c-sensors.md): BMP280 and BME280, MPU-6050, AHT20, SHT31, BH1750, INA219, ADS1115, AS5600, and QMC5883L and HMC5883L compasses, ADXL345, SHT4x, BMP180, MCP9808, LM75, VL53L0X, TCS34725, APDS-9960, MAX30102 (not a medical device), INA226, MAX17048, and SCD4x (CO2), SGP30 and ENS160 (air quality), MLX90614 (not a medical thermometer), VEML7700, LTR-390UV, MPU-9250, BNO055
- [I2C and SPI parts](components/i2c-spi-parts.md): what the parts take of the flash, 74HC595, 74HC165, MCP3008, MCP4822, DS3231, AT24C, PCF8574, MCP23017, PCA9685, PCF8575, MPR121, MCP4725
- [SD card, W25Q flash, FAT and exFAT file systems](components/sd-card-fat.md)
- [Camera](components/camera.md): the OV2640, JPEG pictures of up to 400 x 296
- [External memory](components/external-memory.md): which memory chip for what, SPI SRAM (23K256, 23LC1024), SPI PSRAM (APS6404L), FRAM (MB85RS, MB85RC), SPI EEPROM (25LC), files on FRAM and EEPROM
- [OLED, LED and TFT displays](components/displays.md): the 5x7 font, SSD1306 and SH1106, MAX7219, bare 8x8 LED matrices (1088AS, 1088BS), TM1637, ST7735, ST7789 and ILI9341 (by 4 or 3 wires, `Tft3Wire`), WS2812B and SK6812 RGB LEDs, over SPI or on a pin timed by PIO, the RMT or an AVR's counted loop, the Nokia 5110's PCD8544, SSD1680 e-paper, the round GC9A01 TFT, ILI9488 and ST7796 TFTs of 320x480 pixels, SSD1309, the SSD1327 greyscale OLED, TM1638 LED and key boards, HT16K33 matrix and 7-segment backpacks, APA102 and SK9822 LEDs
- [Pin, PWM and serial parts](components/pin-pwm-serial-parts.md): button, rotary encoder, relay, buzzer, servo, DC motor (L298N, TB6612FNG, DRV8833, "L298N mini"), stepper motor, step/direction driver, GPS receiver
- [Radio parts](components/radio-parts.md): RFID reader (RC522, NFC reader (PN532) and NDEF messages), 2.4 GHz radio (nRF24L01+), Wi-Fi modem (ESP-AT), one Wi-Fi interface for any part (IWifi, WifiRadio), Bluetooth interfaces for any part (IBlePeripheral, BleRadio, BleSerialPort); Wi-Fi modem (ESP-AT) with TCP, UDP, HTTP, MQTT and SNTP over it (example pico-espat-web); 433 MHz serial radio (HC-12)
- [Serial and bus parts](components/serial-bus-parts.md): MP3 player (DFPlayer Mini), stepper driver settings (TMC2209), CAN over SPI (MCP2515), LoRa radios (SX1276, RFM95W, SX1262), RS485 with Modbus RTU, dust (PMS5003) and CO2 (MH-Z19) sensors
- [HTTP, MQTT and SNTP](components/network-protocols.md): a web server's pages, MQTT messages, and the clock from a time server, with no heap, over any network part
- [Ethernet](components/ethernet.md): a W5500 module on any chip's SPI bus (`W5500`; native port: [Ethernet](hardware/ethernet.md)): TCP, UDP, DHCP and DNS, under the HTTP, MQTT and SNTP clients; not yet tried with a real module
- [DMX512 and LIN](components/dmx-lin.md): stage lighting, sent and received through an RS485 transceiver; the commander and responders of a LIN bus
- [Bluetooth modules](components/bluetooth-modules.md): HM-10 and its clones (CC41-A, BT05, MLT-BT05, AT-09, JDY-08), HC-05, HC-06, as serial links to a phone
- [Multiplexers](components/multiplexers.md): select-pin analog muxes (74HC4051, CD74HC4067, CD4051B, CD4067B, 4052, 4053) and I2C muxes (TCA9548A, PCA9548A, PCA9546A, PCA9545A, PCA9544A, PCA9542A, PCA9547)
- [Timing-protocol parts](components/timing-protocol-parts.md): HC-SR04, DHT22 and DHT11, 1-Wire and DS18B20, HX711, infrared remote (NEC), keypad

## Tools

- [The chipsharp command](tools/chipsharp-command.md)
- [Setting up the tools: `chipsharp setup`](tools/setup.md): a new PC in three steps, the options, `--check`, where the tools go, how each download is checked, the drivers it does not install, what each board needs and downloads, and how ChipSharp finds a tool (your own copies first)
- [The tools `chipsharp setup` installs](tools/setup-tools.md): each tool's version, download and SHA-256, where each hash comes from, the list's format, and how to update an entry
- [esp-rom: ChipSharp's own ESP flasher](tools/esp-rom.md): the Espressif boards written over the ROM's serial protocol by ChipSharp itself, without esptool (which stays registered)
- [avr-serial: ChipSharp's own AVR flasher](tools/avr-serial.md): the Uno, Nano and Pro Micro bootloaders (STK500, AVR109) and ArduinoISP, written by ChipSharp itself, without avrdude (which stays registered); tried against the real bootloaders in chipsim, and how to do it by hand
- [easypdk-client: ChipSharp's own Padauk flasher](tools/easypdk-client.md): every Padauk chip written, calibrated and run (chipsharp start) through the PdkSharp programmer by ChipSharp itself, without easypdkprog (which stays registered)
- ChipSharp's own USB flashers, each with its outside tool as `--flasher <tool>`: stlink (the STM32 boards; probe-rs), cmsis-dap (the STM32 boards through a CMSIS-DAP v2 probe, by `--flasher cmsis-dap`), stlink-swim (stm8s103-board; stm8flash), wch-link (the CH32V003; wlink), micronucleus-usb (the Digispark; micronucleus), usbasp (`--programmer usbasp` on attiny85 and atmega328p-bare; avrdude): see [the chipsharp command](tools/chipsharp-command.md)
- [Interpreter mode (experimental)](tools/interpreter-mode.md)
- [Samples and examples](tools/samples-and-examples.md)

## Contributing

- [A new chip: one contract, one suite, chips as data](contributing/new-chip.md)
- [Tests](contributing/tests.md): `tools\test.ps1`, the AVR scenarios chipsim is checked against, Espressif's QEMU, measurements
- [How it works](contributing/how-it-works.md): the layout, the whole program, text, arrays and spans, math, narrowing, generics, objects, exceptions and collections, bytecode, the heap and the collector
- [Roadmap](contributing/roadmap.md)
- [Releasing](contributing/releasing.md): the version, the three NuGet packages, publishing them from a PC or through GitHub; and [the changes](../CHANGELOG.md) of each version
