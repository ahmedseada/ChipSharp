namespace ChipSharp.Library;

/// <summary>
/// The functions of a chip's runtime that the substitutes of ChipSharp.Hardware's buses (I2c.cs, Spi.cs), serial ports,
/// analog inputs and PWM outputs (Uart.cs, Adc.cs, Pwm.cs), analog outputs (Dac.cs), of bit streams (Bitstream.cs), of
/// pulse counters (PulseCounter.cs), of I2S audio (I2s.cs), of Wi-Fi (Wifi.cs), of the console's port (ConsolePort.cs), of the storage area
/// (Storage.cs), of the board's external flash (ExternalFlash.cs), of the SD bus (SdBus.cs), of a camera's bus (CameraBus.cs), of Bluetooth LE (Ble.cs, BleSerial.cs), of the network's sockets (Net.cs), of
/// the Wi-Fi access point (WifiAccessPoint.cs), of ESP-NOW (EspNow.cs), of Thread (ThreadNetwork.cs), of Zigbee (Zigbee.cs) and of the console's input (Console.cs) call. As for <see cref="Runtime"/>'s, in a program ChipSharp compiles a call to one of these
/// methods is a call to the runtime function of the same name, e.g. <c>ChipSharp.Runtime.I2cWrite</c>, and the method's
/// own body is left out. Unlike those, only a target that has the hardware has them (the RP2040's rp2040_i2c.c,
/// rp2040_spi.c, rp2040_uart.c, rp2040_adc.c, rp2040_pwm.c and rp2040_bitstream.c; the ATmega328P's atmega328p_i2c.c,
/// ...; the ESP32's esp32_adc.c for its DACs; the PC's chipsharp_wifi.c), and <c>chipsharp check</c> refuses them on any
/// other target; on .NET they throw, as ChipSharp.Hardware does.
/// </summary>
/// <remarks>
/// A span arrives as a reference to its first byte and its number of bytes (an empty one as a reference to a local
/// and 0); a bool as an int. Each function checks its bus, pins and numbers itself, and stops the program with a
/// message on a mistake.
/// </remarks>
internal static class ChipRuntime
{
    /// <summary>I2c.Open.</summary>
    public static void I2cOpen(int bus, int sda, int scl, int frequency) => throw ChipOnly("I2c.Open");

    /// <summary>
    /// Sends <paramref name="count"/> bytes from <paramref name="data"/> on, with a repeated start when the transfer
    /// before was a write without a stop, and with a stop after them when <paramref name="stop"/>.
    /// </summary>
    public static bool I2cWrite(int bus, int address, in byte data, int count, bool stop) => throw ChipOnly("I2c.Write");

    /// <summary>Reads <paramref name="count"/> bytes into <paramref name="data"/> on (a repeated start as for I2cWrite), then stops.</summary>
    public static bool I2cRead(int bus, int address, ref byte data, int count) => throw ChipOnly("I2c.Read");

    /// <summary>Spi.Open.</summary>
    public static void SpiOpen(int bus, int sck, int tx, int rx, int frequency, int mode) => throw ChipOnly("Spi.Open");

    /// <summary>Sends <paramref name="count"/> bytes from <paramref name="data"/> on, and drops what comes back.</summary>
    public static void SpiWrite(int bus, in byte data, int count) => throw ChipOnly("Spi.Write");

    /// <summary>Receives <paramref name="count"/> bytes into <paramref name="data"/> on, sending zeros.</summary>
    public static void SpiRead(int bus, ref byte data, int count) => throw ChipOnly("Spi.Read");

    /// <summary>
    /// Sends <paramref name="writeCount"/> bytes from <paramref name="write"/> on and receives as many into
    /// <paramref name="read"/> on; the program stops when <paramref name="readCount"/> is not the same.
    /// </summary>
    public static void SpiTransfer(int bus, in byte write, int writeCount, ref byte read, int readCount) =>
        throw ChipOnly("Spi.Transfer");

    /// <summary>I2cTarget.Open: the runtime keeps the two buffers until I2cTargetClose.</summary>
    public static void I2cTargetOpen(int bus, int sda, int scl, int address, ref byte received, int receivedCount,
        ref byte reply, int replyCount) => throw ChipOnly("I2cTarget.Open");

    /// <summary>I2cTarget.Read: the write that waits, at most <paramref name="count"/> bytes; how many that is, or 0.</summary>
    public static int I2cTargetRead(int bus, ref byte data, int count) => throw ChipOnly("I2cTarget.Read");

    /// <summary>I2cTarget.IsRequested: a read waits for its first byte.</summary>
    public static bool I2cTargetRequested(int bus) => throw ChipOnly("I2cTarget.IsRequested");

    /// <summary>I2cTarget.Reply: the bytes the controller's reads get; false when they cannot be the answer now.</summary>
    public static bool I2cTargetReply(int bus, in byte data, int count) => throw ChipOnly("I2cTarget.Reply");

    /// <summary>I2cTarget.Close.</summary>
    public static void I2cTargetClose(int bus) => throw ChipOnly("I2cTarget.Close");

    /// <summary>SpiPeripheral.Open: the runtime keeps the two buffers until SpiPeripheralClose.</summary>
    public static void SpiPeripheralOpen(int bus, int sck, int tx, int rx, int select, int mode, ref byte received,
        int receivedCount, ref byte reply, int replyCount) => throw ChipOnly("SpiPeripheral.Open");

    /// <summary>SpiPeripheral.Read: the transfer that waits, at most <paramref name="count"/> bytes; how many that is, or 0.</summary>
    public static int SpiPeripheralRead(int bus, ref byte data, int count) => throw ChipOnly("SpiPeripheral.Read");

    /// <summary>SpiPeripheral.Reply: the bytes the next transfer gets; false when they cannot be that now.</summary>
    public static bool SpiPeripheralReply(int bus, in byte data, int count) => throw ChipOnly("SpiPeripheral.Reply");

    /// <summary>SpiPeripheral.Close.</summary>
    public static void SpiPeripheralClose(int bus) => throw ChipOnly("SpiPeripheral.Close");

    /// <summary>Uart.Open: the port on its TX and RX pins at a speed; it receives into a buffer from then on.</summary>
    public static void UartOpen(int port, int tx, int rx, int baud) => throw ChipOnly("Uart.Open");

    /// <summary>Sends a byte (0 to 255), once the port's send FIFO has room.</summary>
    public static void UartWriteByte(int port, int value) => throw ChipOnly("Uart.WriteByte");

    /// <summary>The next byte received, or -1 when none is waiting.</summary>
    public static int UartReadByte(int port) => throw ChipOnly("Uart.ReadByte");

    /// <summary>How many bytes received are waiting.</summary>
    public static int UartAvailable(int port) => throw ChipOnly("Uart.Available");

    /// <summary>Starts the uart event for the port (see ChipSharp.Frontend's Interrupts: it starts the event "uart").</summary>
    public static void UartWatch(int port) => throw ChipOnly("Uart.Watch");

    /// <summary>Stops the uart event for the port.</summary>
    public static void UartUnwatch(int port) => throw ChipOnly("Uart.Unwatch");

    /// <summary>Uart.Close: the port off, its pins inputs, not open any more.</summary>
    public static void UartClose(int port) => throw ChipOnly("Uart.Close");

    /// <summary>
    /// Uart.DetectBaud: the speed of the next character on the open port's RX line, which the port then runs at; 0 when
    /// none comes within <paramref name="timeout"/> microseconds.
    /// </summary>
    public static int UartDetectBaud(int port, int timeout) => throw ChipOnly("Uart.DetectBaud");

    /// <summary>
    /// Uart.Open's frame format, on the port Open has just opened at 8N1: parity (UartParity's value: 0 none, 1 odd, 2
    /// even), data bits (7 or 8) and stop bits (1 or 2).
    /// </summary>
    public static void UartFormat(int port, int parity, int dataBits, int stopBits) => throw ChipOnly("Uart.Open");

    /// <summary>Uart.WaitSent: waits until the last stop bit has gone; the driver-enable pin low then.</summary>
    public static void UartWaitSent(int port) => throw ChipOnly("Uart.WaitSent");

    /// <summary>Uart.Sending: bytes still going out (in the FIFO, or the last one's stop bit).</summary>
    public static bool UartSending(int port) => throw ChipOnly("Uart.Sending");

    /// <summary>Uart.SendBreak: TX low for the break's microseconds, then high for the mark's; it waits.</summary>
    public static void UartSendBreak(int port, int breakTime, int markTime) => throw ChipOnly("Uart.SendBreak");

    /// <summary>Uart.BreakReceived: a break waiting, with the bytes before it read; true once for each.</summary>
    public static bool UartBreakReceived(int port) => throw ChipOnly("Uart.BreakReceived");

    /// <summary>Uart.DriverEnable: the port's RS485 driver-enable pin, high while it sends.</summary>
    public static void UartDriverEnable(int port, int pin) => throw ChipOnly("Uart.DriverEnable");

    /// <summary>The next char of the console's input, waiting for it (see Interrupts: it waits).</summary>
    public static int ConsoleRead() => throw ChipOnly("Console.Read");

    /// <summary>Console.KeyAvailable: whether input waits for ConsoleRead, not waiting itself.</summary>
    public static bool ConsoleKeyAvailable() => throw ChipOnly("Console.KeyAvailable");

    /// <summary>ConsolePort.Open: the console's port set up for bytes (a UART's pins at 115200 baud, receiving).</summary>
    public static void ConsolePortOpen() => throw ChipOnly("ConsolePort.Open");

    /// <summary>
    /// Sends <paramref name="count"/> bytes from <paramref name="data"/> on as they are, waiting while the port has no
    /// room (on a USB port, while a PC is there to take them).
    /// </summary>
    public static void ConsolePortWrite(in byte data, int count) => throw ChipOnly("ConsolePort.Write");

    /// <summary>
    /// Moves the bytes that have arrived, at most <paramref name="count"/>, into <paramref name="data"/> on; how many. It
    /// does not wait.
    /// </summary>
    public static int ConsolePortRead(ref byte data, int count) => throw ChipOnly("ConsolePort.Read");

    /// <summary>How many bytes have arrived and wait.</summary>
    public static int ConsolePortAvailable() => throw ChipOnly("ConsolePort.Available");

    /// <summary>Waits until what was written has left the chip (on a USB port: taken by the PC, the transfer ended).</summary>
    public static void ConsolePortFlush() => throw ChipOnly("ConsolePort.Flush");

    /// <summary>ConsolePort.Connected: a PC at the other end (a CDC port: open; a UART: always).</summary>
    public static bool ConsolePortConnected() => throw ChipOnly("ConsolePort.Connected");

    /// <summary>Adc.Input: makes a pin an analog input.</summary>
    public static void AdcInput(int pin) => throw ChipOnly("Adc.Input");

    /// <summary>One reading of an analog input, in the chip's own range: 0 to 4095 on the RP2040, 0 to 1023 on the ATmega328P.</summary>
    public static int AdcRead(int pin) => throw ChipOnly("Adc.Read");

    /// <summary>The chip's temperature in degrees Celsius, by the chip's datasheet's formula for its sensor's reading.</summary>
    public static double AdcTemperature() => throw ChipOnly("Adc.Temperature");

    /// <summary>The voltage a reading of <see cref="AdcFullScale"/> would be: the board's ADC reference.</summary>
    public static double AdcReference() => throw ChipOnly("Adc.Volts");

    /// <summary>The reading the reference voltage would be, one more than the highest: 4096 (12 bits), 1024 (10 bits).</summary>
    public static int AdcFullScale() => throw ChipOnly("Adc.Volts");

    /// <summary>Pwm.Output: a pin a PWM output at a frequency, low.</summary>
    public static void PwmOutput(int pin, int frequency) => throw ChipOnly("Pwm.Output");

    /// <summary>The part of each period a PWM output is high, 0 to 1.</summary>
    public static void PwmDuty(int pin, double duty) => throw ChipOnly("Pwm.Duty");

    /// <summary>How long a PWM output is high at the start of each period, in microseconds.</summary>
    public static void PwmPulse(int pin, int microseconds) => throw ChipOnly("Pwm.PulseMicroseconds");

    /// <summary>Pwm.Stop.</summary>
    public static void PwmStop(int pin) => throw ChipOnly("Pwm.Stop");

    /// <summary>Dac.Output: a pin a DAC output, at 0 V.</summary>
    public static void DacOutput(int pin) => throw ChipOnly("Dac.Output");

    /// <summary>A DAC output's step, 0 to the DAC's highest: 255 on the ESP32, 4095 on the STM32H743.</summary>
    public static void DacWrite(int pin, int value) => throw ChipOnly("Dac.Write");

    /// <summary>A DAC output's step nearest a voltage, against the DAC's reference.</summary>
    public static void DacVolts(int pin, double volts) => throw ChipOnly("Dac.Volts");

    /// <summary>Dac.Stop: the output to 0 V, then the DAC off and the pin an input.</summary>
    public static void DacStop(int pin) => throw ChipOnly("Dac.Stop");

    /// <summary>
    /// Bitstream.Open: a pin a bit stream output, low, its bits <paramref name="period"/> nanoseconds each, high for
    /// <paramref name="zeroHigh"/> of them for a 0 and <paramref name="oneHigh"/> for a 1; low for
    /// <paramref name="reset"/> nanoseconds after the last bit of a write.
    /// </summary>
    public static void BitstreamOpen(int pin, int zeroHigh, int oneHigh, int period, int reset) =>
        throw ChipOnly("Bitstream.Open");

    /// <summary>
    /// Bitstream.Write: sends <paramref name="count"/> bytes from <paramref name="data"/> on, the most significant bit
    /// first, and returns once the line has been low for the reset time after the last.
    /// </summary>
    public static void BitstreamWrite(int pin, in byte data, int count) => throw ChipOnly("Bitstream.Write");

    /// <summary>PulseCounter.Open: a pin an input, its rising edges counted from 0.</summary>
    public static void PulseCounterOpen(int pin) => throw ChipOnly("PulseCounter.Open");

    /// <summary>PulseCounter.Read: the rising edges counted since Open or Clear, as a uint.</summary>
    public static uint PulseCounterRead(int pin) => throw ChipOnly("PulseCounter.Read");

    /// <summary>PulseCounter.Clear: the count back to 0.</summary>
    public static void PulseCounterClear(int pin) => throw ChipOnly("PulseCounter.Clear");

    /// <summary>PulseCounter.Measure: the rising edges in exactly <paramref name="microseconds"/>, which it waits.</summary>
    public static int PulseCounterMeasure(int pin, int microseconds) => throw ChipOnly("PulseCounter.Measure");

    /// <summary>
    /// PulseCounter.Gate: <paramref name="output"/> high from a falling edge of <paramref name="pin"/> until
    /// <paramref name="periods"/> more; false when the signal stops for <paramref name="timeout"/> microseconds.
    /// </summary>
    public static bool PulseCounterGate(int pin, int output, int periods, int timeout) => throw ChipOnly("PulseCounter.Gate");

    /// <summary>PulseCounter.Close: the pin's counter free again.</summary>
    public static void PulseCounterClose(int pin) => throw ChipOnly("PulseCounter.Close");

    /// <summary>
    /// I2s.Open: the bus the controller on its SCK and WS pins, receiving on <paramref name="dataIn"/> and sending on
    /// <paramref name="dataOut"/> (-1 for none), at <paramref name="sampleRate"/> frames a second in slots of
    /// <paramref name="bits"/>, the program's samples in the slots <paramref name="channels"/> (I2sChannels) says.
    /// </summary>
    public static void I2sOpen(int bus, int sck, int ws, int dataIn, int dataOut, int sampleRate, int bits, int channels) =>
        throw ChipOnly("I2s.Open");

    /// <summary>
    /// I2s.Read: <paramref name="count"/> samples into <paramref name="data"/> on, each <paramref name="width"/> bytes (2
    /// a short, 4 an int), waiting until that many have arrived.
    /// </summary>
    public static void I2sRead(int bus, ref byte data, int count, int width) => throw ChipOnly("I2s.Read");

    /// <summary>
    /// I2s.Write: <paramref name="count"/> samples from <paramref name="data"/> on, each <paramref name="width"/> bytes,
    /// into the ring to be sent, waiting while it is full.
    /// </summary>
    public static void I2sWrite(int bus, in byte data, int count, int width) => throw ChipOnly("I2s.Write");

    /// <summary>I2s.Available: the samples that have arrived and wait.</summary>
    public static int I2sAvailable(int bus) => throw ChipOnly("I2s.Available");

    /// <summary>I2s.Close: the bus stopped, its pins inputs.</summary>
    public static void I2sClose(int bus) => throw ChipOnly("I2s.Close");

    /// <summary>
    /// Wifi.Connect: joins the network whose name is the <paramref name="nameCount"/> bytes of UTF-8 from
    /// <paramref name="name"/> on, with the <paramref name="passwordCount"/> bytes from <paramref name="password"/> on,
    /// and waits for an address, at most <paramref name="timeout"/> milliseconds (above 0). True once it has one.
    /// </summary>
    public static bool WifiConnect(in byte name, int nameCount, in byte password, int passwordCount, int timeout) =>
        throw ChipOnly("Wifi.Connect");

    /// <summary>Wifi.IsConnected: joined, with an address.</summary>
    public static bool WifiConnected() => throw ChipOnly("Wifi.IsConnected");

    /// <summary>Wifi.Address: the IPv4 address, the first byte in the highest 8 bits; 0 while not connected.</summary>
    public static uint WifiAddress() => throw ChipOnly("Wifi.Address");

    /// <summary>Wifi.Disconnect: leaves the network.</summary>
    public static void WifiDisconnect() => throw ChipOnly("Wifi.Disconnect");

    /// <summary>
    /// Ethernet.Connect: starts the board's Ethernet port and waits for the link and a DHCP address, at most
    /// <paramref name="timeout"/> milliseconds (above 0). True once it has one.
    /// </summary>
    public static bool EthernetConnect(int timeout) => throw ChipOnly("Ethernet.Connect");

    /// <summary>
    /// Ethernet.Connect with a fixed <paramref name="address"/> (not 0), <paramref name="subnetMask"/>,
    /// <paramref name="gateway"/> and <paramref name="nameServer"/> (each the first byte in the highest 8 bits; 0 for
    /// none): waits for the link, at most <paramref name="timeout"/> milliseconds (above 0). True once it is up.
    /// </summary>
    public static bool EthernetUseAddress(uint address, uint subnetMask, uint gateway, uint nameServer, int timeout) =>
        throw ChipOnly("Ethernet.Connect");

    /// <summary>Ethernet.IsConnected: the link up and the address held, after a Connect that returned true.</summary>
    public static bool EthernetConnected() => throw ChipOnly("Ethernet.IsConnected");

    /// <summary>Ethernet.Address: the IPv4 address, the first byte in the highest 8 bits; 0 while not connected.</summary>
    public static uint EthernetAddress() => throw ChipOnly("Ethernet.Address");

    /// <summary>Ethernet.Disconnect: stops the port.</summary>
    public static void EthernetDisconnect() => throw ChipOnly("Ethernet.Disconnect");

    /// <summary>Storage.Size: the bytes of the storage area, a multiple of its erase size.</summary>
    public static int StorageSize() => throw ChipOnly("Storage.Size");

    /// <summary>Storage.EraseSize: the bytes an erase works in, a power of two (1 on an EEPROM).</summary>
    public static int StorageEraseSize() => throw ChipOnly("Storage.EraseSize");

    /// <summary>Storage.WriteSize: the bytes a write works in, a power of two.</summary>
    public static int StorageWriteSize() => throw ChipOnly("Storage.WriteSize");

    /// <summary>
    /// Copies <paramref name="count"/> bytes from the storage area at <paramref name="offset"/> into
    /// <paramref name="data"/> on (Storage checked the range); false when the memory did not answer.
    /// </summary>
    public static bool StorageRead(int offset, ref byte data, int count) => throw ChipOnly("Storage.Read");

    /// <summary>
    /// Writes <paramref name="count"/> bytes from <paramref name="data"/> on at <paramref name="offset"/> (whole write
    /// units: Storage checked them), on flash only where every byte reads 0xFF, and reads them back; false when it wrote
    /// nothing for that or a byte did not read back.
    /// </summary>
    public static bool StorageWrite(int offset, in byte data, int count) => throw ChipOnly("Storage.Write");

    /// <summary>
    /// Erases <paramref name="length"/> bytes at <paramref name="offset"/> (whole erase units: Storage checked them) to
    /// 0xFF; false when a byte did not read 0xFF after.
    /// </summary>
    public static bool StorageErase(int offset, int length) => throw ChipOnly("Storage.Erase");

    /// <summary>ExternalFlash.Size: the board's flash's bytes, as its ID says; 0 when no flash answers.</summary>
    public static int ExternalFlashSize() => throw ChipOnly("ExternalFlash.Size");

    /// <summary>ExternalFlash.Address: where the flash reads like memory between calls; 0 when no flash answers.</summary>
    public static uint ExternalFlashAddress() => throw ChipOnly("ExternalFlash.Address");

    /// <summary>
    /// Copies <paramref name="count"/> bytes of the board's flash at <paramref name="offset"/> into
    /// <paramref name="data"/> on (ExternalFlash checked the range); false when no flash answers.
    /// </summary>
    public static bool ExternalFlashRead(int offset, ref byte data, int count) => throw ChipOnly("ExternalFlash.Read");

    /// <summary>
    /// Writes <paramref name="count"/> bytes from <paramref name="data"/> on at <paramref name="offset"/>, only where
    /// every byte reads 0xFF, and reads them back; false when it wrote nothing for that or a byte did not read back.
    /// </summary>
    public static bool ExternalFlashWrite(int offset, in byte data, int count) => throw ChipOnly("ExternalFlash.Write");

    /// <summary>
    /// Erases <paramref name="length"/> bytes at <paramref name="offset"/> (whole sectors: ExternalFlash checked them)
    /// to 0xFF; false when a byte did not read 0xFF after.
    /// </summary>
    public static bool ExternalFlashErase(int offset, int length) => throw ChipOnly("ExternalFlash.Erase");

    /// <summary>SdBus.Open: the SD bus on its six pins, one data line, its clock at 400 kHz or less.</summary>
    public static void SdBusOpen(int clock, int command, int data0, int data1, int data2, int data3) =>
        throw ChipOnly("SdBus.Open");

    /// <summary>SdBus.Close: the SD bus's controller and clock off, its pins inputs.</summary>
    public static void SdBusClose() => throw ChipOnly("SdBus.Close");

    /// <summary>SdBus.Clock: the fastest clock the chip makes at or below <paramref name="hertz"/>; its rate.</summary>
    public static int SdBusClock(int hertz) => throw ChipOnly("SdBus.Clock");

    /// <summary>SdBus.Width: <paramref name="lines"/> data lines, 1 or 4 (SdBus checked it).</summary>
    public static void SdBusWidth(int lines) => throw ChipOnly("SdBus.Width");

    /// <summary>
    /// SdBus.Command: sends a command and takes its answer, of the kind <paramref name="response"/> (SdResponse's number);
    /// SdBusResult's number.
    /// </summary>
    public static int SdBusCommand(int index, uint argument, int response) => throw ChipOnly("SdBus.Command");

    /// <summary>SdBus.Response: word <paramref name="word"/> (0 to 3) of the last answer.</summary>
    public static uint SdBusResponse(int word) => throw ChipOnly("SdBus.Response");

    /// <summary>
    /// SdBus.Read: a command, its short answer, and the block that follows, <paramref name="count"/> bytes (512) into
    /// <paramref name="data"/> on; SdBusResult's number.
    /// </summary>
    public static int SdBusRead(int index, uint argument, ref byte data, int count) => throw ChipOnly("SdBus.Read");

    /// <summary>
    /// SdBus.Write: a command, its short answer, <paramref name="count"/> bytes (512) from <paramref name="data"/> on, and
    /// the wait until the device has finished with them; SdBusResult's number.
    /// </summary>
    public static int SdBusWrite(int index, uint argument, in byte data, int count) => throw ChipOnly("SdBus.Write");

    /// <summary>CameraBus.Open: the camera's bus on its twelve pins, XCLK at or below <paramref name="frequency"/>; its rate.</summary>
    public static int CameraBusOpen(int xclk, int pclk, int vsync, int href, int data0, int data1, int data2, int data3,
        int data4, int data5, int data6, int data7, int frequency) => throw ChipOnly("CameraBus.Open");

    /// <summary>CameraBus.Close: the receiver and XCLK off.</summary>
    public static void CameraBusClose() => throw ChipOnly("CameraBus.Close");

    /// <summary>
    /// CameraBus.Capture: the next frame, <paramref name="count"/> bytes at most into <paramref name="data"/> on, waiting
    /// <paramref name="timeout"/> milliseconds at most for each of its two ends; CameraBusResult's number.
    /// </summary>
    public static int CameraBusCapture(ref byte data, int count, int timeout) => throw ChipOnly("CameraBus.Capture");

    /// <summary>CameraBus.Capture's length: the bytes the last frame had.</summary>
    public static int CameraBusLength() => throw ChipOnly("CameraBus.Capture");

    /// <summary>
    /// Ble.Advertise: advertises the <paramref name="nameCount"/> bytes of UTF-8 from <paramref name="name"/> on, and the
    /// <paramref name="dataCount"/> bytes of manufacturer data from <paramref name="data"/> on (0 for none), as a beacon;
    /// the first call brings the radio up.
    /// </summary>
    public static void BleAdvertise(in byte name, int nameCount, in byte data, int dataCount) =>
        throw ChipOnly("Ble.Advertise");

    /// <summary>
    /// Ble.Characteristic: adds a characteristic to the table, in its service (made on first use); the service's UUID and
    /// its own are <paramref name="serviceCount"/> and <paramref name="uuidCount"/> bytes (2 or 16), as Bluetooth sends
    /// them, the least significant byte first. Its number.
    /// </summary>
    public static int BleCharacteristic(in byte service, int serviceCount, in byte uuid, int uuidCount, int access,
        int maxLength) => throw ChipOnly("Ble.Characteristic");

    /// <summary>Ble.Start: builds the table and advertises the name, connectable, again after each disconnect.</summary>
    public static void BleStart(in byte name, int nameCount) => throw ChipOnly("Ble.Start");

    /// <summary>Ble.Stop: no advertising, no phone, the radio off.</summary>
    public static void BleStop() => throw ChipOnly("Ble.Stop");

    /// <summary>Ble.IsConnected: a phone is connected.</summary>
    public static bool BleConnected() => throw ChipOnly("Ble.IsConnected");

    /// <summary>
    /// Ble.Write: the characteristic's value, <paramref name="count"/> bytes from <paramref name="data"/> on, notified to a
    /// phone that subscribed.
    /// </summary>
    public static void BleWrite(int characteristic, in byte data, int count) => throw ChipOnly("Ble.Write");

    /// <summary>
    /// Ble.Read: the oldest write the phone made to the characteristic, at most <paramref name="count"/> bytes into
    /// <paramref name="data"/> on; its length, 0 when none waits.
    /// </summary>
    public static int BleRead(int characteristic, ref byte data, int count) => throw ChipOnly("Ble.Read");

    /// <summary>Ble.IsSubscribed: the phone has the characteristic's notifications on.</summary>
    public static bool BleSubscribed(int characteristic) => throw ChipOnly("Ble.IsSubscribed");

    /// <summary>BleSerial.Open: the Nordic UART Service added to the table, then started as BleStart with the name.</summary>
    public static void BleSerialOpen(in byte name, int nameCount) => throw ChipOnly("BleSerial.Open");

    /// <summary>
    /// BleSerial.Write: <paramref name="count"/> bytes from <paramref name="data"/> on as TX's notifications, waiting
    /// while the radio's queue is full; dropped with no phone subscribed.
    /// </summary>
    public static void BleSerialWrite(in byte data, int count) => throw ChipOnly("BleSerial.Write");

    /// <summary>BleSerial.Read: the bytes that arrived on RX, at most <paramref name="count"/>; how many. It does not wait.</summary>
    public static int BleSerialRead(ref byte data, int count) => throw ChipOnly("BleSerial.Read");

    /// <summary>BleSerial.Available: how many bytes have arrived and wait.</summary>
    public static int BleSerialAvailable() => throw ChipOnly("BleSerial.Available");

    /// <summary>BleSerial.Flush: waits until what was written has gone to the phone's link.</summary>
    public static void BleSerialFlush() => throw ChipOnly("BleSerial.Flush");

    /// <summary>BleSerial.Connected: a phone is connected and subscribed to TX.</summary>
    public static bool BleSerialConnected() => throw ChipOnly("BleSerial.Connected");

    /// <summary>
    /// UsbKeyboard.Press and Release: the key whose usage number is <paramref name="usage"/> (4 to 115, 224 to 231) held
    /// or not, once the change before it has gone.
    /// </summary>
    public static void UsbKeyboardKey(int usage, bool down) => throw ChipOnly("UsbKeyboard.Press");

    /// <summary>UsbKeyboard.Tap and Type: the key pressed, with the left Shift when asked, then both as they were.</summary>
    public static void UsbKeyboardTap(int usage, bool shift) => throw ChipOnly("UsbKeyboard.Tap");

    /// <summary>UsbKeyboard.ReleaseAll: no key held.</summary>
    public static void UsbKeyboardRelease() => throw ChipOnly("UsbKeyboard.ReleaseAll");

    /// <summary>UsbKeyboard.NumLock and the others: the lights the PC has set, 1 Num Lock, 2 Caps Lock, 4 Scroll Lock.</summary>
    public static int UsbKeyboardLights() => throw ChipOnly("UsbKeyboard.CapsLock");

    /// <summary>UsbKeyboard.IsConnected: a PC has configured the USB device.</summary>
    public static bool UsbKeyboardConnected() => throw ChipOnly("UsbKeyboard.IsConnected");

    /// <summary>UsbMouse.Move and Scroll: a movement, once the change before it has gone.</summary>
    public static void UsbMouseMove(int x, int y, int wheel) => throw ChipOnly("UsbMouse.Move");

    /// <summary>UsbMouse.Press, Release and Click: button <paramref name="button"/>, 0 to 4, held or not.</summary>
    public static void UsbMouseButton(int button, bool down) => throw ChipOnly("UsbMouse.Press");

    /// <summary>UsbMouse.IsConnected: a PC has configured the USB device.</summary>
    public static bool UsbMouseConnected() => throw ChipOnly("UsbMouse.IsConnected");

    /// <summary>UsbGamepad.Press and Release: button <paramref name="button"/>, 0 to 15, held or not.</summary>
    public static void UsbGamepadButton(int button, bool down) => throw ChipOnly("UsbGamepad.Press");

    /// <summary>UsbGamepad.LeftStick (0) and RightStick (1): where it is, -127 to 127 each way.</summary>
    public static void UsbGamepadStick(int stick, int x, int y) => throw ChipOnly("UsbGamepad.LeftStick");

    /// <summary>UsbGamepad.DirectionPad: 0 for none, 1 up, then clockwise to 8.</summary>
    public static void UsbGamepadHat(int direction) => throw ChipOnly("UsbGamepad.DirectionPad");

    /// <summary>UsbGamepad.IsConnected: a PC has configured the USB device.</summary>
    public static bool UsbGamepadConnected() => throw ChipOnly("UsbGamepad.IsConnected");

    /// <summary>
    /// UsbMidi.NoteOn and the others: a channel message, its status byte in the lowest 8 bits and its two data bytes above
    /// it, sent once there is room for it.
    /// </summary>
    public static void UsbMidiSend(int message) => throw ChipOnly("UsbMidi.NoteOn");

    /// <summary>UsbMidi.TryRead: the next channel message the PC sent, as UsbMidiSend takes it; -1 when there is none.</summary>
    public static int UsbMidiRead() => throw ChipOnly("UsbMidi.TryRead");

    /// <summary>UsbMidi.IsConnected: a PC has configured the USB device.</summary>
    public static bool UsbMidiConnected() => throw ChipOnly("UsbMidi.IsConnected");

    /// <summary>UsbDisk.Open: the PC sees a medium of <paramref name="blocks"/> blocks of 512 bytes, 1 or more.</summary>
    public static void UsbDiskOpen(int blocks, bool writable) => throw ChipOnly("UsbDisk.Open");

    /// <summary>UsbDisk.Close: the PC sees no medium.</summary>
    public static void UsbDiskClose() => throw ChipOnly("UsbDisk.Close");

    /// <summary>UsbDisk.NextRequest: what the PC wants of the program (UsbDiskRequest's values), 0 for nothing.</summary>
    public static int UsbDiskRequest() => throw ChipOnly("UsbDisk.NextRequest");

    /// <summary>The block that request is about, on the medium.</summary>
    public static int UsbDiskBlock() => throw ChipOnly("UsbDisk.NextRequest");

    /// <summary>UsbDisk.TakeBlock: the 512 bytes to write, into <paramref name="data"/> on; false when the PC gave the request up.</summary>
    public static bool UsbDiskTake(ref byte data) => throw ChipOnly("UsbDisk.TakeBlock");

    /// <summary>UsbDisk.GiveBlock: the 512 bytes read, from <paramref name="data"/> on; false when the PC gave the request up.</summary>
    public static bool UsbDiskGive(in byte data) => throw ChipOnly("UsbDisk.GiveBlock");

    /// <summary>UsbDisk.Complete: the request is done, or has failed.</summary>
    public static void UsbDiskComplete(bool done) => throw ChipOnly("UsbDisk.Complete");

    /// <summary>UsbDisk.IsConnected: a PC has configured the USB device.</summary>
    public static bool UsbDiskConnected() => throw ChipOnly("UsbDisk.IsConnected");
    /// Net.Resolve: the first IPv4 address of the <paramref name="hostCount"/> bytes of UTF-8 from <paramref name="host"/>
    /// on, a name or a dotted address (read with no network call), waiting at most <paramref name="timeout"/>
    /// milliseconds (above 0); 0 when it has none.
    /// </summary>
    public static uint NetResolve(in byte host, int hostCount, int timeout) => throw ChipOnly("Net.Resolve");

    /// <summary>Net.Connect: a TCP connection to <paramref name="address"/>:<paramref name="port"/> within <paramref name="timeout"/> milliseconds (above 0); its socket, or -1.</summary>
    public static int NetConnect(uint address, int port, int timeout) => throw ChipOnly("Net.Connect");

    /// <summary>Net.Listen: a TCP listener on <paramref name="port"/>; its socket, or -1.</summary>
    public static int NetListen(int port) => throw ChipOnly("Net.Listen");

    /// <summary>Net.Accept: the next connection to <paramref name="listener"/>, waiting at most <paramref name="timeout"/> milliseconds; its socket, or -1.</summary>
    public static int NetAccept(int listener, int timeout) => throw ChipOnly("Net.Accept");

    /// <summary>
    /// Net.Write: <paramref name="count"/> bytes from <paramref name="data"/> on handed to the stack, waiting while its
    /// buffer is full, at most <paramref name="timeout"/> milliseconds; how many it took.
    /// </summary>
    public static int NetWrite(int socket, in byte data, int count, int timeout) => throw ChipOnly("Net.Write");

    /// <summary>
    /// Net.Read: the bytes that came, at most <paramref name="count"/>, into <paramref name="data"/> on, waiting at most
    /// <paramref name="timeout"/> milliseconds for the first; how many, 0 when none came, -1 when nothing more will.
    /// </summary>
    public static int NetRead(int socket, ref byte data, int count, int timeout) => throw ChipOnly("Net.Read");

    /// <summary>Net.Available: the bytes a read gives now.</summary>
    public static int NetAvailable(int socket) => throw ChipOnly("Net.Available");

    /// <summary>Net.IsConnected: more may still come on the TCP socket.</summary>
    public static bool NetConnected(int socket) => throw ChipOnly("Net.IsConnected");

    /// <summary>Net.Remote's address: the peer's, or a UDP socket's last sender's; 0 for none.</summary>
    public static uint NetRemoteAddress(int socket) => throw ChipOnly("Net.Remote");

    /// <summary>Net.Remote's port: the peer's, or a UDP socket's last sender's; 0 for none.</summary>
    public static int NetRemotePort(int socket) => throw ChipOnly("Net.Remote");

    /// <summary>Net.OpenUdp: a UDP socket on <paramref name="localPort"/> (0: any); its socket, or -1.</summary>
    public static int NetOpenUdp(int localPort) => throw ChipOnly("Net.OpenUdp");

    /// <summary>Net.Send: one datagram of <paramref name="count"/> bytes from <paramref name="data"/> on to <paramref name="address"/>:<paramref name="port"/>; true when the stack took it.</summary>
    public static bool NetSend(int socket, uint address, int port, in byte data, int count) => throw ChipOnly("Net.Send");

    /// <summary>
    /// Net.Receive: the oldest datagram, cut to <paramref name="count"/> bytes, into <paramref name="data"/> on, waiting
    /// at most <paramref name="timeout"/> milliseconds; its length, 0 when none came. Its sender: NetRemoteAddress and
    /// NetRemotePort after it.
    /// </summary>
    public static int NetReceive(int socket, ref byte data, int count, int timeout) => throw ChipOnly("Net.Receive");

    /// <summary>Net.Close: the socket closed (a TCP connection with a FIN), its number free; nothing for -1 or one closed.</summary>
    public static void NetClose(int socket) => throw ChipOnly("Net.Close");

    /// <summary>Net.Error: why the last call failed, NetError's number; 0 after one that did what it was asked.</summary>
    public static int NetError() => throw ChipOnly("Net.Error");

    /// <summary>Net.MaxSockets: how many sockets may be open at once.</summary>
    public static int NetSockets() => throw ChipOnly("Net.MaxSockets");

    /// <summary>
    /// WifiAccessPoint.Start: the access point named by the <paramref name="nameCount"/> bytes of UTF-8 from
    /// <paramref name="name"/> on (1 to 32), with the <paramref name="passwordCount"/> bytes from <paramref name="password"/>
    /// on (none for an open network, else 8 to 63), on <paramref name="channel"/> for <paramref name="maxStations"/>
    /// stations; true once it is up.
    /// </summary>
    public static bool AccessPointStart(in byte name, int nameCount, in byte password, int passwordCount, int channel,
        int maxStations) => throw ChipOnly("WifiAccessPoint.Start");

    /// <summary>WifiAccessPoint.Stop: the access point down, its stations dropped.</summary>
    public static void AccessPointStop() => throw ChipOnly("WifiAccessPoint.Stop");

    /// <summary>WifiAccessPoint.IsStarted: the access point is up.</summary>
    public static bool AccessPointStarted() => throw ChipOnly("WifiAccessPoint.IsStarted");

    /// <summary>WifiAccessPoint.Address: its own IPv4 address, the first byte in the highest 8 bits; 0 when not started.</summary>
    public static uint AccessPointAddress() => throw ChipOnly("WifiAccessPoint.Address");

    /// <summary>WifiAccessPoint.Stations: the stations joined now.</summary>
    public static int AccessPointStations() => throw ChipOnly("WifiAccessPoint.Stations");

    /// <summary>EspNow.Start: the radio up for ESP-NOW on <paramref name="channel"/> (0: the station's); true once it is.</summary>
    public static bool EspNowStart(int channel) => throw ChipOnly("EspNow.Start");

    /// <summary>EspNow.Stop: ESP-NOW stopped, the messages waiting dropped.</summary>
    public static void EspNowStop() => throw ChipOnly("EspNow.Stop");

    /// <summary>
    /// EspNow.Send: <paramref name="count"/> bytes from <paramref name="data"/> on to the peer whose MAC address's first two
    /// bytes are <paramref name="peerHigh"/>'s low 16 bits and last four <paramref name="peerLow"/>, waiting at most
    /// <paramref name="timeout"/> milliseconds for its acknowledgement; true once it came (a broadcast: once sent).
    /// </summary>
    public static bool EspNowSend(int peerHigh, uint peerLow, in byte data, int count, int timeout) =>
        throw ChipOnly("EspNow.Send");

    /// <summary>
    /// EspNow.Receive: the oldest message, cut to <paramref name="count"/> bytes, into <paramref name="data"/> on, gone
    /// from the queue; its length, 0 when none waits. Its sender: EspNowSenderHigh and EspNowSenderLow after it.
    /// </summary>
    public static int EspNowReceive(ref byte data, int count) => throw ChipOnly("EspNow.Receive");

    /// <summary>The first two bytes of the last message's sender, the first in bits 8-15.</summary>
    public static int EspNowSenderHigh() => throw ChipOnly("EspNow.Receive");

    /// <summary>The last four bytes of the last message's sender, the third in the highest 8 bits.</summary>
    public static uint EspNowSenderLow() => throw ChipOnly("EspNow.Receive");

    /// <summary>EspNow.Available: the messages waiting.</summary>
    public static int EspNowAvailable() => throw ChipOnly("EspNow.Available");

    /// <summary>EspNow.Address's first two bytes: this chip's station MAC, the first in bits 8-15.</summary>
    public static int EspNowAddressHigh() => throw ChipOnly("EspNow.Address");

    /// <summary>EspNow.Address's last four bytes, the third in the highest 8 bits.</summary>
    public static uint EspNowAddressLow() => throw ChipOnly("EspNow.Address");

    /// <summary>
    /// ThreadNetwork.Create: a new network named by the <paramref name="nameCount"/> bytes of UTF-8 from
    /// <paramref name="name"/> on (1 to 16), kept and started; true once it runs.
    /// </summary>
    public static bool ThreadCreate(in byte name, int nameCount, int timeout) => throw ChipOnly("ThreadNetwork.Create");

    /// <summary>ThreadNetwork.Join: the network the board keeps, in <paramref name="role"/> (ThreadRole's number); true once in it.</summary>
    public static bool ThreadJoin(int role, int timeout) => throw ChipOnly("ThreadNetwork.Join");

    /// <summary>
    /// ThreadNetwork.JoinWithCode: a network that lets the board in by the <paramref name="codeCount"/> characters from
    /// <paramref name="code"/> on (upper case; 0 for text that is no code), then joined; true once in it.
    /// </summary>
    public static bool ThreadJoinWithCode(in byte code, int codeCount, int role, int timeout) =>
        throw ChipOnly("ThreadNetwork.JoinWithCode");

    /// <summary>
    /// ThreadNetwork.AddWithCode: a board that joins by the <paramref name="codeCount"/> characters from <paramref name="code"/>
    /// on (upper case; 0 for text that is no code) let into the network this board is in; true once it has its credentials.
    /// </summary>
    public static bool ThreadAddWithCode(in byte code, int codeCount, int timeout) =>
        throw ChipOnly("ThreadNetwork.AddWithCode");

    /// <summary>ThreadNetwork.HasNetwork: the board keeps a network's credentials.</summary>
    public static bool ThreadHasNetwork() => throw ChipOnly("ThreadNetwork.HasNetwork");

    /// <summary>
    /// ThreadNetwork.Import: the credentials, <paramref name="count"/> bytes from <paramref name="credentials"/> on (0 for
    /// text that is none), kept; true once they are.
    /// </summary>
    public static bool ThreadImport(in byte credentials, int count) => throw ChipOnly("ThreadNetwork.Import");

    /// <summary>ThreadNetwork.Export: the credentials into <paramref name="credentials"/> on (254 bytes of room); how many bytes, or 0.</summary>
    public static int ThreadExport(ref byte credentials, int count) => throw ChipOnly("ThreadNetwork.Export");

    /// <summary>ThreadNetwork.Forget: out of the network, its credentials erased.</summary>
    public static void ThreadForget() => throw ChipOnly("ThreadNetwork.Forget");

    /// <summary>ThreadNetwork.Leave: out of the network, the radio off.</summary>
    public static void ThreadLeave() => throw ChipOnly("ThreadNetwork.Leave");

    /// <summary>ThreadNetwork.State: ThreadNetworkState's number.</summary>
    public static int ThreadState() => throw ChipOnly("ThreadNetwork.State");

    /// <summary>ThreadNetwork.Address: its four bytes number <paramref name="part"/> (0 to 3), the first in the highest 8 bits.</summary>
    public static uint ThreadAddress(int part) => throw ChipOnly("ThreadNetwork.Address");

    /// <summary>ThreadNetwork.Open: the UDP port opened; false when Thread itself uses it.</summary>
    public static bool ThreadOpen(int port) => throw ChipOnly("ThreadNetwork.Open");

    /// <summary>ThreadNetwork.Close: the UDP port closed, the messages waiting dropped.</summary>
    public static void ThreadClose() => throw ChipOnly("ThreadNetwork.Close");

    /// <summary>
    /// ThreadNetwork.Send: <paramref name="count"/> bytes from <paramref name="data"/> on to the address whose four parts are
    /// <paramref name="to0"/> to <paramref name="to3"/> and its <paramref name="port"/>; true once on their way.
    /// </summary>
    public static bool ThreadSend(uint to0, uint to1, uint to2, uint to3, int port, in byte data, int count) =>
        throw ChipOnly("ThreadNetwork.Send");

    /// <summary>
    /// ThreadNetwork.Receive: the oldest message, cut to <paramref name="count"/> bytes, into <paramref name="data"/> on, gone
    /// from the queue; its length, -1 when none waits. Its sender: ThreadSender and ThreadSenderPort after it.
    /// </summary>
    public static int ThreadReceive(ref byte data, int count) => throw ChipOnly("ThreadNetwork.Receive");

    /// <summary>The last message's sender: its address's four bytes number <paramref name="part"/> (0 to 3).</summary>
    public static uint ThreadSender(int part) => throw ChipOnly("ThreadNetwork.Receive");

    /// <summary>The UDP port the last message was sent from.</summary>
    public static int ThreadSenderPort() => throw ChipOnly("ThreadNetwork.Receive");

    /// <summary>ThreadNetwork.Error: why the last call that can fail did, ThreadError's number.</summary>
    public static int ThreadError() => throw ChipOnly("ThreadNetwork.Error");

    /// <summary>Zigbee.AddDevice: one more device, of this kind (ZigbeeDevice's number); its number, 1 to 8.</summary>
    public static int ZigbeeAddDevice(int kind) => throw ChipOnly("Zigbee.AddDevice");

    /// <summary>Zigbee.HasNetwork: the board keeps a network.</summary>
    public static bool ZigbeeHasNetwork() => throw ChipOnly("Zigbee.HasNetwork");

    /// <summary>
    /// Zigbee.Join: the network the board keeps, or an open one when it keeps none, in <paramref name="role"/> (ZigbeeRole's
    /// number); true once in it.
    /// </summary>
    public static bool ZigbeeJoin(int role, int timeout) => throw ChipOnly("Zigbee.Join");

    /// <summary>
    /// Zigbee.JoinWithCode: a network that knows the install code of <paramref name="codeCount"/> bytes from
    /// <paramref name="code"/> on, its checksum in it (0 for text that is no code); true once in it.
    /// </summary>
    public static bool ZigbeeJoinWithCode(in byte code, int codeCount, int role, int timeout) =>
        throw ChipOnly("Zigbee.JoinWithCode");

    /// <summary>Zigbee.CreateCode: a new install code into <paramref name="code"/> on (18 bytes of room); how many bytes.</summary>
    public static int ZigbeeCreateCode(ref byte code, int count) => throw ChipOnly("Zigbee.CreateCode");

    /// <summary>Zigbee.Address: its four bytes number <paramref name="part"/> (0 or 1), the first in the highest 8 bits.</summary>
    public static uint ZigbeeAddress(int part) => throw ChipOnly("Zigbee.Address");

    /// <summary>Zigbee.Forget: out of the network, and nothing of it kept.</summary>
    public static void ZigbeeForget() => throw ChipOnly("Zigbee.Forget");

    /// <summary>Zigbee.Leave: the radio off, the network kept.</summary>
    public static void ZigbeeLeave() => throw ChipOnly("Zigbee.Leave");

    /// <summary>Zigbee.State: ZigbeeState's number.</summary>
    public static int ZigbeeState() => throw ChipOnly("Zigbee.State");

    /// <summary>
    /// Zigbee.Report: the <paramref name="attribute"/> (ZigbeeAttribute's number) of <paramref name="device"/> is
    /// <paramref name="value"/> now; true once the news is on its way.
    /// </summary>
    public static bool ZigbeeReport(int device, int attribute, int value) => throw ChipOnly("Zigbee.Report");

    /// <summary>
    /// Zigbee.TryReadChange: the next value the network changed, the device's number times 256 and ZigbeeAttribute's number; 0
    /// when there is none. The value itself: ZigbeeChangeValue after it.
    /// </summary>
    public static int ZigbeeReadChange() => throw ChipOnly("Zigbee.TryReadChange");

    /// <summary>The value ZigbeeReadChange told of last.</summary>
    public static int ZigbeeChangeValue() => throw ChipOnly("Zigbee.TryReadChange");

    /// <summary>Zigbee.Error: why the last call that can fail did, ZigbeeError's number.</summary>
    public static int ZigbeeError() => throw ChipOnly("Zigbee.Error");

    /// <summary>Can.Open: the bus on its TX and RX pins at a bitrate, in a mode (0 normal, 1 loopback, 2 listen only), receiving from then on.</summary>
    public static void CanOpen(int bus, int tx, int rx, int bitrate, int mode) => throw ChipOnly("Can.Open");

    /// <summary>
    /// Can.Send: a frame of <paramref name="id"/>, its flags (1 extended, 2 remote) and <paramref name="count"/> bytes
    /// from <paramref name="data"/> on (a remote frame's length, no bytes), into a free transmit buffer; false when none
    /// came free in time, or the bus is off or listens only.
    /// </summary>
    public static bool CanSend(int bus, int id, int flags, in byte data, int count) => throw ChipOnly("Can.Send");

    /// <summary>
    /// Can.Receive: the oldest frame received, its data into <paramref name="data"/> on (<paramref name="count"/> bytes
    /// of room); -1 when none, else its id (bits 0-28), extended (bit 29), remote (bit 30) and length (bits 32-35).
    /// </summary>
    public static long CanReceive(int bus, ref byte data, int count) => throw ChipOnly("Can.Receive");

    /// <summary>Can.Available: how many frames received wait.</summary>
    public static int CanAvailable(int bus) => throw ChipOnly("Can.Available");

    /// <summary>Can.Filter and FilterExtended: filter 0 to 7 lets the ids through whose bits in the mask are the id's.</summary>
    public static void CanFilter(int bus, int filter, int id, int mask, bool extended) => throw ChipOnly("Can.Filter");

    /// <summary>Can.AcceptAll: no filter, every frame arrives.</summary>
    public static void CanAcceptAll(int bus) => throw ChipOnly("Can.AcceptAll");

    /// <summary>Can.State: 0 error-active, 1 warning, 2 error-passive, 3 bus-off.</summary>
    public static int CanState(int bus) => throw ChipOnly("Can.State");

    /// <summary>Can.TransmitErrors: the transmit error counter.</summary>
    public static int CanTransmitErrors(int bus) => throw ChipOnly("Can.TransmitErrors");

    /// <summary>Can.ReceiveErrors: the receive error counter.</summary>
    public static int CanReceiveErrors(int bus) => throw ChipOnly("Can.ReceiveErrors");

    /// <summary>Can.Lost: the frames lost since Open, the buffers being full.</summary>
    public static int CanLost(int bus) => throw ChipOnly("Can.Lost");

    /// <summary>Can.Recover: a bus that is off joins the bus again once it has seen it quiet; it does not wait.</summary>
    public static void CanRecover(int bus) => throw ChipOnly("Can.Recover");

    /// <summary>Can.Close: the bus off, its pins inputs, not open any more.</summary>
    public static void CanClose(int bus) => throw ChipOnly("Can.Close");

    private static PlatformNotSupportedException ChipOnly(string method) => new(
        $"ChipSharp.Hardware.{method} runs on a chip, not on .NET: build this program with ChipSharp for a target " +
        "such as 'pico' and run it there (or in the rp2040js simulator).");
}
