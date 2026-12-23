# Samples and examples

**`samples/`** holds small programs, one per feature, each with the output .NET gives (`<Name>.expected.txt`, made by
`samples\update-expected.ps1`). The tests run each one on the PC and on the simulated Pico and compare. Flash and RAM on
the Pico:

| Sample | Shows | Pico |
|---|---|---|
| `Square`, `Arithmetic`, `BitOps`, `Comparisons`, `Unsigned`, `IfElse`, `ForLoops`, `WhileSum`, `ShortCircuit`, `Primes`, `Gcd`, `Fibonacci`, `FactorialLong` | The basics: arithmetic, loops, recursion | 1.6 to 3.6 KB, 16 bytes of RAM |
| `FloatMath`, `Logit`, `Projectile` | `float` and `double` bit for bit like .NET; structs of floats with operators | 3.5 to 8.7 KB |
| `MathFunctions` | `Math` and `MathF`: a projectile (trigonometry, `Pow`), a pendulum (`Sqrt`, `Exp`, `Log`), a thermistor (`Log`, `Pow`, `Clamp`), decibels (`Log10`) and a compass (`MathF.Atan2`), rounded for a display by every `MidpointRounding` | 43.6 KB, no heap |
| `Structs`, `VendingMachine`, `StaticFields` | Structs, enums, `ref` and `out`; a state machine; static fields and constructors | 2.9 to 3.2 KB |
| `Arrays`, `LookupTables`, `Spans` | Arrays on the stack; a 7-segment table in flash and a buffer in RAM; a sensor's packet read with spans, `BinaryPrimitives` and `MemoryMarshal` | 3.5 to 7.7 KB |
| `TrafficLights`, `PrintedText`, `TimeSpans`, `Generics` | Fixed text; text built and printed with no string made; `TimeSpan`; generics over values and generic math | 4.6 to 8.5 KB, no heap |
| `Classes`, `HeapArrays`, `Shapes` | Objects, a list and a tree; arrays on the heap; virtual methods, interfaces and type tests | 11.6 to 13.4 KB + heap |
| `Text`, `Records`, `Boxing` | Commands read as text from a serial line; records and a `StringBuilder` report; values as objects | 17.5 to 23.4 KB + heap |
| `Tuples` | A crossroads' readings as tuples: the busiest lane and a summary returned together, a light switched on `(light, waiting)`, a grid keyed by `(row, column)`, collection expressions of lanes and of their names | 28.1 KB + heap |
| `GenericClasses`, `Delegates`, `ArrayMethods`, `Collections` | Generic classes; callbacks, closures and events; `Array.Copy`, `Sort`, `Resize`; `List`, `Dictionary`, `Queue`, `Stack` | 13.8 to 36.6 KB + heap |

**`examples/`** holds projects for the Pico (`pico-*`), the Arduino Uno (`uno-*`), the Arduino Nano (`nano-*`), the
Padauk chips (`padauk-*`, one set for all six), the STM8S103 board (`stm8-*`), the ESP32-C5 (`esp32c5-*`), the CH32V003
(`ch32v003-*`), the ESP32 (`esp32-*`) and the ESP32-S3 (`esp32s3-*`), each a `.csproj` that references
`ChipSharp.Hardware`, built with `dotnet build -c Release` and then
`chipsharp build bin\Release\net10.0\<Name>.dll -t pico` (or `-t uno`, `-t nano`, `-t pfs154-bare` or another Padauk
chip's board, `-t stm8s103-board`, `-t esp32c5-devkitc`, `-t ch32v003-evt` or `-t ch32v003-core`, `-t esp32-devkitc`, `-t esp32s3-devkitc`)
in its folder. The Pico's:

| Example | What it does | Pico |
|---|---|---|
| `pico-blink` | Blinks the LED with a delay loop | 1.2 KB, 8 bytes of RAM |
| `pico-timer-blink` | Blinks the LED from a timer interrupt, while `Main` does nothing | 1.3 KB, 16 bytes of RAM |
| `pico-button` | A button on GPIO 15 toggles the LED through a pin interrupt | 1.3 KB, 8 bytes of RAM |
| `pico-traffic-light` | Two lanes of traffic lights (GPIO 16 to 21), a step countdown on a 7-segment display (GPIO 2 to 8), the lane's turn on another (GPIO 9 to 15), and a button on GPIO 22 that cuts a green short; the countdown over UART0. No heap: static methods, arrays passed down, a `ref` parameter, a `volatile` flag set by the interrupt | 5.2 KB, 20 bytes of RAM |
| `pico-traffic-light-m3` | The same lights, displays, button and output, written with classes (`Lane`, `SevenSegment`, `Crossing`), a `List<Lane>`, an enum, a table of steps and an event | 17.2 KB, 1.1 KB of RAM + heap |
| `pico-i2c-mpu6050` | Reads an MPU-6050 accelerometer and gyroscope over I2C (GPIO 4 and 5): its `WHO_AM_I` (`I2c.ReadByte`), then its acceleration, rotation and temperature twice a second (`I2c.ReadRegisters`), taken apart with `BinaryPrimitives`, over UART0. No heap | 8.4 KB, 40 bytes of RAM |
| `pico-spi-shift-register` | Counts on a 7-segment digit through a 74HC595 shift register over SPI: three pins (GPIO 17, 18, 19) for eight segments. No heap | 5.5 KB, 24 bytes of RAM |
| `pico-i2c-lcd1602` | A title and a count, once a second, on a 16x2 character LCD on an I2C backpack (I2C1, GPIO 26 and 27) with `ChipSharp.Components`' `Lcd`. No heap | 7.6 KB, 60 bytes of RAM |
| `pico-seven-segment` | Counts from 0 to 9, once a second, on a 7-segment display on GPIO 2 to 8 with `ChipSharp.Components`' `SevenSegment`, and over UART0. No heap | 2.9 KB, 16 bytes of RAM |
| `pico-clock` | The date and the time on a 16x2 LCD, once a second, set from a DS1307 real-time clock at start-up (or from a date when there is none) and kept by the Pico's clock: `Clock.Start`, `DateTime.Now`, `TryFormat` into a span for `Lcd.Line`; both on I2C1 (GPIO 26 and 27). No heap | 19.2 KB, 88 bytes of RAM |
| `pico-compass` | The direction of north from a GY-273 module, whichever chip it carries (`Qmc5883l`, `Hmc5883l`), while an ADXL345 (`Adxl345`) says it is held flat; on I2C0 (GPIO 4 and 5). No heap | 8.3 KB, 40 bytes of RAM |
| `pico-environment` | Temperature, humidity and pressure every two seconds from whichever of four sensors are there: `Sht4x`, `Bmp180`, `Mcp9808`, `Lm75`. No heap | 9.7 KB, 40 bytes of RAM |
| `pico-distance-light` | How far a thing is (`Vl53l0x`), its colour (`Tcs34725`, on I2C1) and which way a hand passes (`Apds9960`); the LED below 20 cm. No heap | 12.1 KB, 40 bytes of RAM |
| `pico-battery-clock` | The date and time a PCF8563 kept (`Pcf8563`), how full a LiPo cell is (`Max17048`) and what a load takes (`Ina226`), once a second. No heap | 9.7 KB, 48 bytes of RAM |
| `pico-pulse` | A finger's pulse on the LED and a minute's count on the console, from a MAX30102 (`Max30102`, `HeartBeat`). Not a medical device. No heap | 7.6 KB, 40 bytes of RAM |
| `pico-touch-pads` | Twelve touch pads (`Mpr121`) that light LEDs (`Pcf8575`) and set a voltage (`Mcp4725`). No heap | 7.4 KB, 40 bytes of RAM |
| `pico-air-quality` | The air of a room every 5 seconds from whichever of four sensors are there: CO2 (`Scd4x`), volatile organic compounds (`Ens160`, `Sgp30`) and dust (`Pms5003`, on UART1); the LED from 1000 ppm of CO2 on. Hobby sensors, not a safety alarm. No heap | 13.6 KB, 960 bytes of RAM |
| `pico-light-heat` | Lux (`Veml7700`), the UV index (`Ltr390`) and the temperature of a thing without touching it (`Mlx90614`, not a medical thermometer), every two seconds. No heap | 9.5 KB, 40 bytes of RAM |
| `pico-orientation` | How a board lies in the room, five times a second: heading, roll and pitch from a BNO055 (`Bno055`), or what an MPU-9250 measures (`Mpu9250`). No heap | 10.2 KB, 40 bytes of RAM |
| `pico-nfc-reader` | The id of each NFC card held to a PN532 (`Pn532`) and the link or text a tag carries (`Ndef`). An id is no key. No heap | 11.4 KB, 40 bytes of RAM |
| `pico-uart-echo` | A command prompt on the console: `led on`, `led off` and `status` read with `Console.ReadLine` and a `switch` on the line, anything else answered with what was typed | 16.1 KB, 1.2 KB of RAM + heap |
| `pico-dmx-sender` | DMX512 through an RS485 transceiver: 24 slots, all 0 until a button raises slot 1, 40 frames a second. No heap | 7.6 KB, 960 bytes of RAM |
| `pico-lin` | A LIN bus of two Picos with a transceiver each: the button on one switches the LED of the other. The same program on both, a pin says which is the commander. No heap | 9.5 KB, 968 bytes of RAM |
| `pico-adc-pwm` | A potentiometer on GPIO 26 sets the brightness of an LED on GPIO 15 through 1 kHz PWM, and each change of 0.1 V goes to the console. No heap | 10.8 KB, 128 bytes of RAM |
| `pico-servo` | A servo on GPIO 22 sweeps from 0 to 180 degrees and back with 50 Hz pulses of 1 to 2 ms. No heap | 5.9 KB, 116 bytes of RAM |
| `pico-sd-log` | A data logger: once a second a potentiometer's reading on GPIO 26 appended to `LOG.TXT` on an SD card on SPI0 (GPIO 16 to 19) with `ChipSharp.Components`' `SdCard` and `Fat`, the file closed after each line; its README has the wiring, and its `diagram.json` a `wokwi-microsd-card`, not tried in Wokwi. No heap | 20.9 KB, 40 bytes of RAM |
| `pico-storage` | A boot count kept with `Settings` in the flash after the program, printed on UART0 at each start-up | 10.1 KB, 640 bytes of RAM |
| `pico-usb-keyboard` | A USB keyboard: a button on GPIO 15 types a line on the PC (US layout), and nothing before it is pressed. Board `pico-usb`. No heap | 13.2 KB, 656 bytes of RAM |
| `pico-usb-midi` | A USB MIDI instrument: the button plays middle C, and the PC's notes light the LED. Board `pico-usb`. No heap | 7.9 KB, 768 bytes of RAM |
| `pico-usb-drive` | A USB drive of 32 KB in the Pico's RAM, which appears once the button is pressed; the program reads the `NOTE.TXT` the PC saved after an eject. Board `pico-usb` | 26.2 KB, 33.2 KB of RAM |
| `pico-thermocouple` | Two thermocouples once a second, on a MAX31855 (GPIO 17) and a MAX6675 (GPIO 20) on SPI0 with `ChipSharp.Components`' `Max31855` and `Max6675`: the temperatures, the chip's own, and what is wrong with the wires; the LED above 60 °C. No heap | 6.9 KB, 24 bytes of RAM |
| `pico-touch-paint` | Painting with a finger on an ILI9341 TFT with a touch screen, on SPI0 and SPI1 with `Tft` and `Xpt2046`, after three presses that calibrate it. No heap | 10.9 KB, 24 bytes of RAM |
| `pico-displays` | Three displays on SPI0 with `Pcd8544`, `Gc9a01` and `Ssd1680`: the Nokia 5110's LCD, a round TFT with a clock's hand, and a 2.13-inch e-paper panel drawn in bands. No heap | 14.7 KB, 28 bytes of RAM |
| `pico-music-box` | A music box: a button plays a tune on a DFPlayer Mini (`DfPlayer`, UART1) and turns a stepper motor behind a TMC2209 (`Tmc2209`, UART0, with `StepDir`) until it ends. Board `pico-usb`. No heap | 15.9 KB, 1.8 KB of RAM |
| `pico-modbus-can` | A gateway: once a button has started it, three registers of a Modbus RTU meter on RS485 (`ModbusMaster`, UART1) sent once a second on a CAN bus (`Mcp2515`, SPI0), and a CAN frame switches the meter's relay. No heap | 17.3 KB, 960 bytes of RAM |
| `pico-ethernet-page` | A web page on a wired network, from a W5500 module (`W5500`, SPI0): its address from the router (DHCP), kept renewed, and a page that counts its visits. No heap | 25.9 KB, 100 bytes of RAM |
| `pico-lora-button` | Two boards over LoRa: a button sends a numbered packet with an RFM95W (`Sx1276`, SPI0), at most 1% of the time, and what comes is printed. It stops with a message until you have set a frequency your country allows. No heap | 10.5 KB, 24 bytes of RAM |
| `pico-led-keys` | A TM1638 LED and key board (`Tm1638`) counts its buttons' presses and lights its LEDs, and two HT16K33 backpacks on I2C0 (`Ht16k33`) show the time with a blinking colon and a beating heart. No heap | 9.1 KB, 40 bytes of RAM |
| `pico-apa102` | A rainbow turning round 30 APA102 (or SK9822) LEDs on SPI0 (`Apa102`), dimmed with the LEDs' own brightness; a button freezes it in white. No heap | 6.0 KB, 24 bytes of RAM |
| `pico-oleds` | Two OLEDs on I2C0: a 128x64 SSD1309 (`Ssd1309`) with text and a bar, and a 128x128 greyscale SSD1327 (`Ssd1327`) with 16 grey bars, a picture and text in three greys. No heap | 15.9 KB, 48 bytes of RAM |
| `pico-hc12-radio` | Two boards through HC-12 433 MHz modules (`Hc12`, UART1, its SET on GPIO 6): a button sends a numbered line, and what comes is printed. It stops with a message until you have set a channel your country allows. No heap | 8.7 KB with a channel set |
| `pico-espat-web` | The web on a chip with no Wi-Fi: an ESP-01S with Espressif's AT firmware on UART1 (`EspAt`, `EspAtNet`) joins your network, the program reads a page with `HttpClient` and serves one of its own, whose link switches the LED. It says what to fill in until you have. No heap | 23.3 KB, 960 bytes of RAM (2.1 KB with nothing filled in) |
| `pico-large-tft` | The chip's temperature as large digits and a graph of seven minutes on a 480x320 TFT on SPI0 (`St7796`, or `Ili9488` with one word changed). No heap | 12.0 KB, 28 bytes of RAM |
| `pico-tft-3wire` | A knob's position as a bar and a number on an ILI9341 TFT by its 3-wire interface, with no DC pin, on SPI0 (`Tft3Wire`). No heap | 9.3 KB, 32 bytes of RAM |
| `pico-lora-sx1262` | `pico-lora-button` with an SX1262 (`Sx1262`, SPI1), on the pins of Waveshare's Pico-LoRa-SX1262: the two examples hear each other. It stops with a message until you have set a frequency your country allows. No heap | 10.5 KB, 24 bytes of RAM |

The Arduino Uno's twelve (the blink, the button, the serial port, a traffic light with an LCD, a clock, a servo, a PWM
fade, a boot count kept in the EEPROM and more, each with its README) are
in [Examples for the Uno](../targets/uno.md#examples-for-the-uno), the Arduino Nano's ten (the Uno's, the same C#, and
`nano-analog`, which reads A6 and A7) in
[Examples for the Nano](../targets/nano.md#examples-for-the-nano), the bare ATmega328P's two (`atmega328p-blink` and
`-serial`, at 8 or 16 MHz) in [the ATmega328P page](../targets/atmega328p.md), the Pro Micro's (`promicro-*`) in
[the ATmega32U4 page](../targets/atmega32u4.md), the ATtiny85's and Digispark's (`attiny85-*`, `digispark-button`) in
[the ATtiny85 page](../targets/attiny85.md), the Padauk chips' (`padauk-*`: the blinks, the button, a PWM
fade, a traffic light, each for every Padauk chip it fits) in [Examples for the PFS154](../targets/pfs154.md#examples-for-the-pfs154), the STM8S103 board's (`stm8-*`: the
blink, a serial prompt, a traffic light, an LCD, a PWM fade) in
[Examples for the STM8S103 board](../targets/stm8s103.md#examples-for-the-stm8s103-board). The ESP32-C5's eleven (`esp32c5-*`: the blink, a button on the
pin event, a serial prompt, a timer blink, a traffic light with classes, the Pico's LCD traffic light unchanged, a
servo, a DS1307 and LCD clock, a knob that dims an LED, a 74HC595 counting on a 7-segment digit and a boot count kept
in the flash; `esp32c5mini-blink` for the Mini's own LED) are in [Examples for the ESP32-C5](../targets/esp32c5.md#examples-for-the-esp32-c5), the CH32V003's nine
(`ch32v003-blink`, `-button` on the pin event, `-timer-blink`, `-serial`, a prompt, `-clock`, `-traffic-light`,
`-lcd` with a knob, `-servo` and `-lcd-clock` with a DS1307; 1.7 to 10.0 KB of flash, 44 to 100 bytes of SRAM) in
[Examples for the CH32V003](../targets/ch32v003.md#examples-for-the-ch32v003), the ESP32's fifteen (`esp32-blink`, `-button` on the pin event,
`-serial`, a prompt, `-timer-blink`, `-classes`, a traffic light with classes, `-traffic-light`, LEDs only and no heap,
`-servo`, `-lcd-clock` with a DS1307, `-lcd-traffic-light`, the Pico's LCD traffic light unchanged, `-dac-triangle`,
`-adc-pwm`, a knob that dims an LED, `-spi-shift-register`, a 74HC595 counting on a 7-segment digit, `-storage`, a boot
count kept with `Settings`, and the ESP-IDF apps `-wifi` and `-ble-serial`; 3.7 to 28.1 KB of IRAM for the freestanding
ones) in [Examples for the ESP32](../targets/esp32.md#examples-for-the-esp32), and twelve for the ESP32-S3
(`esp32s3-*`: the same freestanding ones but the DAC's, on its pins and both its console ports; 3.8 to 28.5 KB of code) in
[Examples for the ESP32-S3](../targets/esp32s3.md#examples-for-the-esp32-s3), with the first Wi-Fi example,
`esp32s3-wifi` (an ESP-IDF app; its README is the checklist for the first join on a real board), and the networking ones:
`esp32s3-web-get` (a page fetched), `esp32s3-access-point` (a page on a network of the board's own),
`esp32s3-espnow-pair` (two boards over ESP-NOW), `esp32s3-clock-sync` (the time from a server) and `esp32s3-mqtt` (an LED
and a counter over MQTT). The D1 Mini's nine (`d1mini-blink`, `-button`, `-serial`, `-timer-blink`, `-classes`,
`-pwm-fade`, `-lcd-clock`, `-spi-shift-register` and `-storage`) are in
[Examples for the ESP8266](../targets/esp8266.md#examples-for-the-esp8266).

The samples that need neither a heap nor a `double` also build for the PFS154 and the STM8S103 when they fit, and
`chipsim` runs them (the backend conformance suite checks each against .NET's output); those that need no heap build
for the CH32V003 too, but `samples/MathFunctions` (44.0 KB of its 16), and run in `chipsim ch32v003` the same way.

The traffic lights, the bus examples, the 7-segment counter, the clock, the command prompt, the knob and the servo have a
`diagram.json` for Wokwi with the whole circuit, wired directly (Wokwi needs no resistors): common-cathode displays,
the button between GPIO 22 and 3V3, the potentiometer between 3V3 and GND, the servo on VBUS, the LCD in I2C mode and the DS1307 on
3V3, UART0 on the serial monitor (where the prompt's commands are typed); so do the Uno's. With the button pressed at
2.5 s, both traffic lights print, and so does the Uno's (`examples/uno-traffic-light`, line for line):

```
road : 1
    green 4
    green 3
    green 2
lane : 1 interrupted, move to lane 2
    yellow 1
    red 2
    red 1
road : 2
    green 4
    ...
```
