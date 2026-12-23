// ChipSharp's hardware contract: every function a chip's runtime provides, the same on every chip. What a C# program
// calls in ChipSharp.Hardware (Pin, Timing, Registers, the [Interrupt] events, Clock, Uart, I2c, Spi, Adc, Pwm) and
// Console.Read become calls of the ChipSharp_Runtime_ functions below; the shared runtime code (chipsharp_console.c,
// an architecture's failures and start-up) calls the chipsharp_ hooks. A chip's runtime defines each function its
// target's file says it has (the guard of its section), includes this file, and so the compiler checks every
// definition against it. ChipSharp.Abstractions' HardwareContract is the same list in C#, which the frontend maps the
// library's calls with; a test keeps the two, and every runtime, in step.
//
// Freestanding: no other header, no C library. Clang, GCC (Arm, RISC-V, AVR) and SDCC (Padauk, STM8) compile it.
//
// Types. A C# int is 32 bits on every chip (C's int has 16 on the 8-bit ones), so the contract says what it means:
// chipsharp_i32 is a C# int (and a char, its UTF-16 code unit, and a bool, 0 or 1, as C# passes them), chipsharp_u32 a
// uint, chipsharp_i64 a long, chipsharp_f64 a double (IEEE's 64 bits), chipsharp_u8 a byte. A span arrives as a
// pointer to its first byte and its number of bytes (an empty one as a pointer to a local and 0). chipsharp_count is
// the size of a piece of the runtime's own text: C's unsigned int, as wide as the chip's int.
//
// Guards. Each section says which part of the target file a chip needs for its functions: "chip" (every chip), a
// capability ("clock": true, "uart": a number of ports above 0, ...) or an event of the "interrupts" table. chipsharp
// check refuses a program that calls a function its target does not have, so a runtime defines only what its target
// says; and every function it defines checks its numbers itself (a pin, port, bus, frequency or mode the chip does not
// have stops the program with a message, chipsharp_hardware_failure; Pin ignores a pin number no pin has, and a pull the
// chip does not have).
//
// Interrupt handlers. A function marked CHIPSHARP_REENTRANT may be called from a program's [Interrupt] method while
// the program's Main is inside it too: on SDCC's Padauk ports, whose functions keep their parameters at fixed
// addresses, it must be __reentrant (CHIPSHARP_REENTRANT says so); elsewhere it only must not keep state it would lose.
// The others wait (for time, for input) and are never called from a handler: the interrupt that ends the wait cannot
// come while one runs.

#ifndef CHIPSHARP_HARDWARE_H
#define CHIPSHARP_HARDWARE_H

#if defined(__SDCC)
typedef unsigned char chipsharp_u8;
typedef long chipsharp_i32;
typedef unsigned long chipsharp_u32;
typedef long long chipsharp_i64;
typedef unsigned int chipsharp_count;
#define CHIPSHARP_NORETURN _Noreturn
// SDCC's double is its float, 32 bits: C#'s double has no C type there (the target's "double64": false), and the
// functions that take or give one are not in the contract of such a chip
#define CHIPSHARP_DOUBLE64 0
#else
typedef __UINT8_TYPE__ chipsharp_u8;
typedef __INT32_TYPE__ chipsharp_i32;
typedef __UINT32_TYPE__ chipsharp_u32;
typedef __INT64_TYPE__ chipsharp_i64;
typedef unsigned int chipsharp_count;
#define CHIPSHARP_NORETURN __attribute__((noreturn))
#define CHIPSHARP_DOUBLE64 (__SIZEOF_DOUBLE__ == 8)
#endif

#if CHIPSHARP_DOUBLE64
typedef double chipsharp_f64;
#endif

#if defined(__SDCC_pdk13) || defined(__SDCC_pdk14) || defined(__SDCC_pdk15)
#define CHIPSHARP_REENTRANT __reentrant
#else
#define CHIPSHARP_REENTRANT
#endif

// The text of a runtime's own message: in program memory where the chip reads it with other instructions than RAM
// (an AVR's __flash, LPM), else ordinary constant chars.
#if defined(__AVR__)
#define CHIPSHARP_MESSAGE_CHAR const __flash char
#else
#define CHIPSHARP_MESSAGE_CHAR const char
#endif

// ---- Start-up and the program (chip) --------------------------------------------------------------------------------
//
// The architecture's reset handler sets up the stack, the variables (.data, .bss) and calls chipsharp_chip_init, then
// the program, chipsharp_entry, then chipsharp_halt. The program's [Interrupt] methods are the code generator's too:
// each event of the target's "interrupts" table ("timer", "pin", "uart") has an entry, void chipsharp_isr_irq<n>(void)
// with n its "irq", which calls the event's "clear" function first (when the table names one: the RP2040's
// chipsharp_clear_timer_event and chipsharp_clear_pin_event), then the method. The runtime gives each entry a weak
// default and calls it: from the vector table (the RP2040's IRQ 1 and 13), or from its own handler of the chip's
// interrupt once it found the event happened (every event of the ATmega328P, numbered past its vector table). A chip
// whose interrupts all share a vector (the PFS154's) has one handler that finds which.

// The chip's own set-up, before the program, with interrupts off: its clocks, the timer that counts time (the clock,
// the delays), peripherals taken out of reset. The architecture's runtime has an empty weak one.
void chipsharp_chip_init(void);

// The program: its Main, which returns its exit code (0 for a void Main). Written by the code generator.
chipsharp_i32 chipsharp_entry(void);

// ---- Pins: ChipSharp.Hardware.Pin (chip) ----------------------------------------------------------------------------
//
// Pins by the target's numbers (the Pico's GPIO 0-29; the Uno's 0-13 are D0-D13, 14-19 A0-A5; the Padauk and STM8
// chips' port * 8 + bit). A number no pin has is ignored, and reads as low.

// Pin.Output: the chip drives the pin at the level of its output latch, which Output leaves as it is: an output keeps
// its level (it is never let go nor driven the other way on the way), and a pin made one drives the level last written
// (low from start-up), so a PinWrite before PinOutput sets the level it starts at. On the chips whose latch is also an
// input's pull (the ATmega328P's PORTx, the CH32V003's OUTDR) a pin with its pull-up on (PinInputPull 1, PinRelease)
// becomes an output driving high; on the PFS154 a write to another pin of the port sets an input's latch to the level it
// reads. PinLow drives low whatever the latch held.
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// Pin.Input: the chip stops driving the pin and puts no pull on it, the same on every chip (whatever the chip's reset
// left on it); PinRead reads it.
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// Pin.Input(pin, pull): as PinInput, then the pull: 0 none (PinInput itself), 1 up, 2 down. A function of its own, so that
// a program that never asks for a pull links no code for one. Every chip has the pull-up; the pull-down is the target's
// "pullDown": true, which chipsharp check checks for a constant Pull.Down; a pull the chip does not have, or a number
// above 2, leaves the pin with no pull, as Pin ignores a pin number no pin has (so Pin never links the failure text).
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull) CHIPSHARP_REENTRANT;

// Pin.Write: the output latch high (any high but 0) or low: an output drives the level at once, a pin that is not one
// from PinOutput on.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high) CHIPSHARP_REENTRANT;

// Pin.Toggle: drives an output to the other level.
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// Pin.Read: 1 when the pin is high, else 0.
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// ---- Open drain: Pin.Low and Pin.Release (chip) ---------------------------------------------------------------------
//
// For a line a resistor pulls up and each chip on it pulls low (a 1-Wire bus, a DHT sensor's data), whose slots are a
// few microseconds: the same pins as above, but each function in a few instructions (on the 8-bit chips the port and
// the bit of a pin from a table, not worked out), so that a slot fits there too. Each in a place of its own (a section,
// a module), so that a program that never calls one links none of it.

// Pin.Low: the pin drives low, as PinWrite low then PinOutput (the latch low first, so it never drives high on its way).
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// Pin.Release: the pin stops driving and has the chip's pull-up, as PinInputPull with 1.
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// ---- Pulses: Pin.PulseIn (pulseIn) ----------------------------------------------------------------------------------

// Pin.PulseIn: waits while the pin is at the level (high: 1, else 0), then until it is, then times it until it is not:
// the microseconds it was, or 0 when timeout microseconds from the call pass first (0 at once for 0 or less). A loop on
// the pin's port and bit and the chip's timer, polled: it works with interrupts off. It waits, so a handler never calls
// it.
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout);

// ---- Delays: ChipSharp.Hardware.Timing.Delay... (chip) --------------------------------------------------------------
//
// Each waits at least the time given (0 or less returns at once), and not much more: a few microseconds, what the chip
// takes to read its timer. They wait, so a handler never calls them.

void ChipSharp_Runtime_DelayMilliseconds(chipsharp_i32 milliseconds);

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds);

// ---- Registers: ChipSharp.Hardware.Registers (chip) -----------------------------------------------------------------
//
// A read or write of the chip's register at an address, as wide as the chip's registers are (32 bits on the RP2040,
// 8 on the 8-bit chips: the value's low bits); on a chip with an I/O space of its own (the Padauk's), its addresses.

chipsharp_u32 ChipSharp_Runtime_RegisterRead(chipsharp_u32 address) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_RegisterWrite(chipsharp_u32 address, chipsharp_u32 value) CHIPSHARP_REENTRANT;

// ---- Interrupts off: ChipSharp.Hardware.Interrupts (chip) -----------------------------------------------------------
//
// Every interrupt of the chip held back for a moment the program says must not be cut (a 1-Wire slot), with the
// runtime's own critical section: the RP2040's PRIMASK, the AVR's SREG, the RISC-V's mstatus.MIE, the Xtensa's
// PS.INTLEVEL, the STM8's CC, the Padauk's engint and disgint. What comes meanwhile runs once they are back. The delays,
// the clock and the console's output go on working with interrupts off (each polls its timer or its port while they
// are); what waits for an interrupt (the console's input) does not.

// Interrupts.Off: interrupts off; returns how they were, the chip's own value, for InterruptsRestore.
chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void) CHIPSHARP_REENTRANT;

// Interrupts.Restore: interrupts as state, what InterruptsOff returned, says (on only when they were on).
void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state) CHIPSHARP_REENTRANT;

// ---- The timer event: Timing.Every..., After..., Stop (interrupts.timer) --------------------------------------------
//
// Run the program's [Interrupt(Event.Timer)] method every so long (the first time that long from now), or once, until
// TimerStop or another call; 0 or less: Every stops the timer, After runs it at once. Milliseconds above 2147483 count
// as 2147483. A time missed while a handler ran too long comes at once, so Every runs it as many times as the time says.

void ChipSharp_Runtime_TimerEveryMilliseconds(chipsharp_i32 milliseconds) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_TimerEveryMicroseconds(chipsharp_i32 microseconds) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_TimerAfterMilliseconds(chipsharp_i32 milliseconds) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_TimerAfterMicroseconds(chipsharp_i32 microseconds) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_TimerStop(void) CHIPSHARP_REENTRANT;

// ---- The pin event: Pin.Watch... (interrupts.pin) -------------------------------------------------------------------
//
// From now on the pin's changes (both edges, rising, falling; Unwatch: none) run the program's [Interrupt(Event.Pin)]
// method; changes from before are forgotten. One method handles every pin watched. A pin the chip cannot watch is a
// mistake (the PFS154 watches PA0 and PB0 only).

void ChipSharp_Runtime_PinWatch(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_PinWatchRising(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_PinWatchFalling(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_PinUnwatch(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// ---- The clock: DateTime.Now, Clock.Start, Stopwatch, Environment.TickCount (clock) ---------------------------------
//
// From the chip's timer: a counter of microseconds since start-up (64 bits, so it never goes round), and a software
// clock of DateTime's ticks of 100 ns, 1 January 2000 until Clock.Start gives it a date. A chip keeps no time zone: its
// local time is UTC. Read and set with interrupts off, so a handler never sees half of one.

// DateTime.UtcNow's ticks.
chipsharp_i64 ChipSharp_Runtime_ClockUtcTicks(void) CHIPSHARP_REENTRANT;

// DateTime.Now's ticks: the same.
chipsharp_i64 ChipSharp_Runtime_ClockLocalTicks(void) CHIPSHARP_REENTRANT;

// Clock.Start: the clock counts from these ticks from now on.
void ChipSharp_Runtime_ClockStart(chipsharp_i64 ticks) CHIPSHARP_REENTRANT;

// Stopwatch.GetTimestamp: microseconds since start-up.
chipsharp_i64 ChipSharp_Runtime_ClockTimestamp(void) CHIPSHARP_REENTRANT;

// Stopwatch.Frequency: 1000000.
chipsharp_i64 ChipSharp_Runtime_ClockFrequency(void) CHIPSHARP_REENTRANT;

// Stopwatch.GetElapsedTime's ticks from one timestamp to another: (end - start) * 10.
chipsharp_i64 ChipSharp_Runtime_ClockElapsedTicks(chipsharp_i64 start, chipsharp_i64 end) CHIPSHARP_REENTRANT;

// Environment.TickCount64: milliseconds since start-up.
chipsharp_i64 ChipSharp_Runtime_ClockTickCount64(void) CHIPSHARP_REENTRANT;

// ---- Time zones (chip) ----------------------------------------------------------------------------------------------

// The offset of local time from UTC, in ticks, which a date's z and K formats write: 0 (the architecture's runtime
// has it, weak).
chipsharp_i64 ChipSharp_Runtime_LocalUtcOffset(void) CHIPSHARP_REENTRANT;

// ---- The console: Console.Write and Console.WriteLine (console) -----------------------------------------------------

// Where the program's text goes (chipsharp_console.c makes it: UTF-8, lines ending with "\r\n"): count bytes, sent
// before it returns (polling: it may run with interrupts off), set up on the first call (the Pico's UART0 and the
// Uno's USART0 at 115200 baud). On an AVR an address with bit 15 set is 0x8000 plus a flash address.
void chipsharp_console_write(const char *bytes, chipsharp_count count) CHIPSHARP_REENTRANT;

// ---- The console's input: Console.Read and Console.KeyAvailable (consoleInput) ----------------------------------------

// The next char of the console's input (UTF-8 in, UTF-16 out, as .NET's), waiting for it; -1 never comes.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void);

// Console.KeyAvailable: 1 when ConsoleRead has input waiting (a byte received, or the rest of a char it has begun), else
// 0, never waiting (a handler may call it). It sets the input up as ConsoleRead does on its first call: bytes come then.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void) CHIPSHARP_REENTRANT;

// ---- The console's port: ChipSharp.Hardware.ConsolePort (console) --------------------------------------------------
//
// The console's own port as raw bytes, both ways, every value 0 to 255 as it is (none of chipsharp_console.c's UTF-8 or
// line endings): the UART the console writes to (at 115200 baud, 8N1), the chip's USB port (a CDC serial port, the ESP32
// family's USB Serial/JTAG), the PC's standard output and input. Each function sets the port up first when Open has not.
// A program that calls them owns the port: its build has chipsharp_console_port.h (ChipSharp.Abstractions'
// ConsolePortRuntime), and the runtime writes none of its own text on the console then (chipsharp_failure_write writes
// nothing). Received bytes wait in a buffer: on a USB port the PC is told to wait (NAK) while it is full, so none is
// lost; on a UART those that come while it is full are dropped.

// ConsolePort.Open: the port set up for bytes: a UART's pins at 115200 baud, receiving into the buffer from now on.
void ChipSharp_Runtime_ConsolePortOpen(void) CHIPSHARP_REENTRANT;

// Sends count bytes from data on as they are, waiting while the port has no room: a UART until its FIFO takes each, a
// USB port while a PC is there to take them (with none, they are dropped).
void ChipSharp_Runtime_ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// Moves the bytes received, at most count, into data on; how many (0 when none). Never waits.
chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// How many bytes received wait.
chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void) CHIPSHARP_REENTRANT;

// Waits until what was written has left the chip: a UART's last stop bit; a USB port's last packet taken by the PC, the
// transfer ended (a zero-length packet after a full one). At once when no PC is there.
void ChipSharp_Runtime_ConsolePortFlush(void);

// 1 while a PC is at the other end: a CDC port open (DTR or RTS on), USB Serial/JTAG's frames coming; a UART always.
chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void) CHIPSHARP_REENTRANT;

// ---- Serial ports: ChipSharp.Hardware.Uart (uart) -------------------------------------------------------------------
//
// Ports by number from 0 (the target's "uart" is how many); port 0 may be the console's too. Received bytes go to a
// buffer from UartOpen on, filled by the port's interrupt.

// Uart.Open: the port on its TX and RX pins (the target's "pinFunctions" uart<n>.tx and .rx) at a speed, 8N1.
void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud) CHIPSHARP_REENTRANT;

// Sends a byte (0 to 255) once the port has room for it.
void ChipSharp_Runtime_UartWriteByte(chipsharp_i32 port, chipsharp_i32 value) CHIPSHARP_REENTRANT;

// The next byte received, or -1 when none is waiting.
chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port) CHIPSHARP_REENTRANT;

// How many bytes received are waiting.
chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port) CHIPSHARP_REENTRANT;

// Uart.Watch: from now on bytes arriving on the port run the program's [Interrupt(Event.Uart)] method (the target's
// interrupts.uart), once they are in its buffer. Unwatch stops it.
void ChipSharp_Runtime_UartWatch(chipsharp_i32 port) CHIPSHARP_REENTRANT;

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port) CHIPSHARP_REENTRANT;

// ---- Serial port control: ChipSharp.Hardware.Uart's Close and DetectBaud (uartControl) ------------------------------
//
// A chip whose runtime has them says "uartControl": true. Only the build of a program that calls one has them (its
// build has chipsharp_uart_control.h, ChipSharp.Abstractions' UartControlRuntime); every other program is compiled
// without them.

// Uart.Close: an open port stopped: what it was sending goes out first, then its interrupt off, its buffer emptied, no
// longer watched, the UART off, its TX and RX pins inputs with no pull (as PinInput leaves a pin); the port is not open
// then (as before UartOpen), and a console on it starts it again as at start-up. A port that is not open is left as it is.
void ChipSharp_Runtime_UartClose(chipsharp_i32 port) CHIPSHARP_REENTRANT;

// Uart.DetectBaud: on an open port, waits for its RX line to go low (a start bit), times the character's edges (or lets
// the UART's own autobaud hardware do it), and sets the port to the speed measured as soon as the character has ended,
// its buffer emptied (the character's garbage dropped); returns the speed, the standard one when it is within 3 percent
// (chipsharp_uart_control.h's chipsharp_uart_standard), else as measured. 0 when timeout microseconds pass first (or it
// is 0 or less): the port keeps its speed then.
chipsharp_i32 ChipSharp_Runtime_UartDetectBaud(chipsharp_i32 port, chipsharp_i32 timeout);

// ---- Serial line control: Uart's frame formats, breaks, WaitSent and the driver-enable pin (uartLine) ----------------
//
// ChipSharp.Hardware.Uart's Open with a format, WaitSent, Sending, SendBreak, BreakReceived and DriverEnable. A chip whose
// runtime has them says "uartLine": true, and lists its frame formats in "uart.formats". Only the build of a program that
// calls one has them (its build has chipsharp_uart_line.h, ChipSharp.Abstractions' UartLineRuntime, which says whether
// the program uses breaks received and driver-enable pins); every other program is compiled without them.

// Uart.Open's frame format, on the port UartOpen has just opened at 8N1: parity 0 none, 1 odd, 2 even (UartParity's
// values); 7 or 8 data bits; 1 or 2 stop bits. A format the chip does not have stops the program with a message. The
// next UartOpen of the port is 8N1 again.
void ChipSharp_Runtime_UartFormat(chipsharp_i32 port, chipsharp_i32 parity, chipsharp_i32 data_bits, chipsharp_i32 stop_bits) CHIPSHARP_REENTRANT;

// Uart.WaitSent: waits until the send FIFO is empty and the last byte's stop bit has left the TX pin; then the port's
// driver-enable pin, if it has one, is low.
void ChipSharp_Runtime_UartWaitSent(chipsharp_i32 port);

// Uart.Sending: 1 while bytes are in the send FIFO or the last one's stop bit has not gone, else 0.
chipsharp_i32 ChipSharp_Runtime_UartSending(chipsharp_i32 port) CHIPSHARP_REENTRANT;

// Uart.SendBreak: once what is being sent has gone, the TX line low for at least break_time microseconds, then high for
// at least mark_time (0 or less: none), the driver-enable pin high throughout and left high (the bytes after the break
// turn it off after their last stop bit). Timed without interrupts, so a handler may call it.
void ChipSharp_Runtime_UartSendBreak(chipsharp_i32 port, chipsharp_i32 break_time, chipsharp_i32 mark_time);

// Uart.BreakReceived: 1 once for each break received (the RX line low past a whole character), when every byte before it
// has been read; else 0. From a break on, UartReadByte and UartAvailable stop at it until this has returned 1.
chipsharp_i32 ChipSharp_Runtime_UartBreakReceived(chipsharp_i32 port) CHIPSHARP_REENTRANT;

// Uart.DriverEnable: the port's RS485 driver-enable pin, low at once, then high while the port sends and low once the
// last stop bit has gone (by the UART itself where it can, else the runtime's interrupt). Until the next UartOpen.
void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// ---- The I2C buses: ChipSharp.Hardware.I2c (i2c) --------------------------------------------------------------------
//
// Buses by number from 0, on the pins and clocks of the target's "i2c" table. A transfer gives up (and returns 0)
// when nothing answers its address, or a device holds the clock low for longer than the bytes would take.

// I2c.Open: the bus as controller on its SDA and SCL pins (their pull-ups on) at the nearest frequency at or below.
void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 frequency) CHIPSHARP_REENTRANT;

// Sends count bytes from data on to the 7-bit address, with a repeated start when the transfer before was a write
// without a stop, and a stop after them when stop is not 0. 1 when every byte was taken, else 0.
chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 stop) CHIPSHARP_REENTRANT;

// Reads count bytes into data on from the address (a repeated start as for I2cWrite), then stops. 1 when it answered.
chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// ---- The SPI buses: ChipSharp.Hardware.Spi (spi) --------------------------------------------------------------------
//
// Buses by number from 0, on the pins and clocks of the target's "spi" table, as controller, 8 bits a word, most
// significant bit first; a chip select is the program's own pin.

// Spi.Open: the bus on its SCK, TX (MOSI) and RX (MISO) pins at the nearest frequency at or below, in mode 0 to 3.
void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 frequency, chipsharp_i32 mode) CHIPSHARP_REENTRANT;

// Sends count bytes from data on, and drops what comes back.
void ChipSharp_Runtime_SpiWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// Receives count bytes into data on, sending zeros.
void ChipSharp_Runtime_SpiRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// Sends write_count bytes and receives as many; the program stops when read_count is not the same.
void ChipSharp_Runtime_SpiTransfer(chipsharp_i32 bus, const chipsharp_u8 *write, chipsharp_i32 write_count, chipsharp_u8 *read, chipsharp_i32 read_count) CHIPSHARP_REENTRANT;

// ---- The I2C target: ChipSharp.Hardware.I2cTarget (i2cTarget) -------------------------------------------------------
//
// The chip as a device at an address on an I2C bus, by the numbers and pins of the "i2c" table. The runtime's interrupt
// moves the bytes, and calls the program's [Interrupt(Event.I2cTarget)] method (the target's "interrupts" table), if it
// has one, after a write and at the start of a read. None of these waits. Only a program that calls them has their files.

// I2cTarget.Open: the bus as the target at the address (8 to 119). The runtime writes the controller's bytes into
// received, never past received_count, and keeps a reply in reply, both until I2cTargetClose; both 1 byte at least.
void ChipSharp_Runtime_I2cTargetOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 address, chipsharp_u8 *received, chipsharp_i32 received_count, chipsharp_u8 *reply, chipsharp_i32 reply_count) CHIPSHARP_REENTRANT;

// The write that waits into data, at most count bytes (the rest is dropped); how many that is, 0 when none waits. The reply
// that stood is gone after it, and a read waits for the next one, or for this function called again (no answer: 255s).
chipsharp_i32 ChipSharp_Runtime_I2cTargetRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// 1 while the controller reads and waits for the first byte of a reply, else 0.
chipsharp_i32 ChipSharp_Runtime_I2cTargetRequested(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// The bytes the controller's reads get until its next write is read, then 255s. 0, and nothing changed, while a write waits
// to be read or a reply is being read; the program stops when they are more than the reply buffer holds.
chipsharp_i32 ChipSharp_Runtime_I2cTargetReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// I2cTarget.Close: off the bus, its pins inputs; nothing for a bus that is not open.
void ChipSharp_Runtime_I2cTargetClose(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// ---- The SPI peripheral: ChipSharp.Hardware.SpiPeripheral (spiPeripheral) -------------------------------------------
//
// The chip as a device on an SPI bus, by the numbers, pins and modes of the "spiPeripheral" table, 8 bits a word, most
// significant bit first; a transfer is from the select pin going low to it going high. The runtime moves the bytes, and
// calls the program's [Interrupt(Event.SpiPeripheral)] method, if it has one, after each transfer. None of these waits.
// Only a program that calls them has their files.

// SpiPeripheral.Open: the bus on this chip's pins (tx sends, rx receives) in mode 0 to 3. The buffers as I2cTargetOpen's.
void ChipSharp_Runtime_SpiPeripheralOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 select, chipsharp_i32 mode, chipsharp_u8 *received, chipsharp_i32 received_count, chipsharp_u8 *reply, chipsharp_i32 reply_count) CHIPSHARP_REENTRANT;

// The bytes of the transfer that waits into data, at most count (the rest is dropped); how many that is, 0 when none waits.
chipsharp_i32 ChipSharp_Runtime_SpiPeripheralRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// The bytes the next transfer gets, once, then 255s. 0, and nothing changed, while a transfer waits to be read or is under
// way; the program stops when they are more than the reply buffer holds.
chipsharp_i32 ChipSharp_Runtime_SpiPeripheralReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// SpiPeripheral.Close: off the bus, its pins inputs; nothing for a bus that is not open.
void ChipSharp_Runtime_SpiPeripheralClose(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// ---- Analog inputs: ChipSharp.Hardware.Adc (adc) --------------------------------------------------------------------
//
// The pins of the target's "pinFunctions" adc, each made an input first; readings in the chip's own range, 0 to
// AdcFullScale() - 1. The double ones are not on a chip without a 64-bit double.

// Adc.Input: the pin an analog input (its digital input off).
void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// One reading of an analog input.
chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

#if CHIPSHARP_DOUBLE64
// Adc.Temperature: the chip's temperature in degrees Celsius, by its datasheet's formula.
chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void) CHIPSHARP_REENTRANT;

// The volts a reading of AdcFullScale() would be: the board's reference.
chipsharp_f64 ChipSharp_Runtime_AdcReference(void) CHIPSHARP_REENTRANT;
#endif

// One more than the highest reading: 4096 for 12 bits, 1024 for 10.
chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void) CHIPSHARP_REENTRANT;

// ---- PWM outputs: ChipSharp.Hardware.Pwm (pwm) ----------------------------------------------------------------------
//
// The pins of the target's "pinFunctions" pwm. An output's period starts high; a new duty or pulse takes effect at the
// next period, so no period is cut short.

// Pwm.Output: the pin a PWM output at the nearest frequency the chip makes, low (duty 0).
void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 frequency) CHIPSHARP_REENTRANT;

#if CHIPSHARP_DOUBLE64
// Pwm.Duty: the part of each period the output is high, 0 to 1.
void ChipSharp_Runtime_PwmDuty(chipsharp_i32 pin, chipsharp_f64 duty) CHIPSHARP_REENTRANT;
#endif

// Pwm.PulseMicroseconds: how long the output is high at the start of each period.
void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds) CHIPSHARP_REENTRANT;

// Pwm.Stop: the pin no longer driven, as after start-up (an input); its timer is free again once nothing uses it.
void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// ---- Analog outputs: ChipSharp.Hardware.Dac (dac) -------------------------------------------------------------------
//
// The pins of the target's "pinFunctions" dac, each a DAC channel of its own. A value is a step of the DAC, 0 to its
// highest (255 for 8 bits, 4095 for 12); a new one takes the output straight from the old voltage to the new one, the
// DAC never off or at 0 on the way. Only a chip with a DAC has these (the ESP32's, the STM32H743's); a program that
// never uses Dac links none of it. A pin that is not a DAC pin, a value outside the steps, or a pin not yet an output
// stops the program with a message.

// Dac.Output: the pin a DAC output at step 0 (0 V), set before the DAC is switched on; on an output already, back to 0.
void ChipSharp_Runtime_DacOutput(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// Dac.Write: the output's step, 0 to the DAC's highest, in one write.
void ChipSharp_Runtime_DacWrite(chipsharp_i32 pin, chipsharp_i32 value) CHIPSHARP_REENTRANT;

#if CHIPSHARP_DOUBLE64
// Dac.Volts: the step nearest volts against the DAC's reference, a half step up; below 0 V step 0, above the highest
// step's voltage the highest; NaN stops the program.
void ChipSharp_Runtime_DacVolts(chipsharp_i32 pin, chipsharp_f64 volts) CHIPSHARP_REENTRANT;
#endif

// Dac.Stop: the output to step 0, held there a few microseconds, then the DAC off and the pin an input, as after
// start-up (not driven, no pull); a DAC pin that is not an output is made an input all the same.
void ChipSharp_Runtime_DacStop(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// ---- Bit streams: ChipSharp.Hardware.Bitstream (bitstream) ----------------------------------------------------------
//
// A pin the chip times itself, bit by bit, for parts that take their data as pulses on one wire (WS2812, SK6812 and
// their kin: "NRZ"): each bit a high then a low, period nanoseconds in all, high for zero_high of them for a 0 and
// one_high for a 1, the most significant bit of each byte first; the line low between bits streams. Only a chip that
// times a pin has these (the RP2040's and RP2350's PIO, the ESP32s' RMT, the AVRs' counted loop); a program that never
// uses Bitstream links none of it. Write waits, so a handler never calls it.

// Bitstream.Open: makes the pin a bit stream output, low, at the times given (0 < zero_high < one_high < period, in
// nanoseconds, the nearest the chip makes), which Write keeps the line low for reset nanoseconds after the last bit of;
// the same pin and times again change nothing (another reset is taken). A pin or times the chip cannot make, or no
// output left, stops the program with a message.
void ChipSharp_Runtime_BitstreamOpen(chipsharp_i32 pin, chipsharp_i32 zero_high, chipsharp_i32 one_high, chipsharp_i32 period, chipsharp_i32 reset) CHIPSHARP_REENTRANT;

// Bitstream.Write: sends count bytes from data on, then returns once the last bit has left and the line has been low
// for the reset time of BitstreamOpen (none at all for no bytes). A pin that is not open stops the program.
void ChipSharp_Runtime_BitstreamWrite(chipsharp_i32 pin, const chipsharp_u8 *data, chipsharp_i32 count);

// ---- Pulse counters: ChipSharp.Hardware.PulseCounter (pulseCounter) -------------------------------------------------
//
// The rising edges of a signal on a pin, counted by the chip's hardware while the program runs (the ESP32s' PCNT, the
// RP2040's and RP2350's PIO), on the pins of the target's "pinFunctions" pulseCounter, as many at once as its
// capability "pulseCounter" says. Only a chip that counts edges in hardware has these; a program that never uses
// PulseCounter links none of it. Measure and Gate wait, so a handler never calls them. A pin that is not open, a pin
// or number the chip cannot take, or no counter left stops the program with a message.

// PulseCounter.Open: the pin an input (its pull as it was), its rising edges counted from 0 (again from 0 when it counts
// already).
void ChipSharp_Runtime_PulseCounterOpen(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// PulseCounter.Read: the rising edges since Open or Clear, modulo 2^32; it does not wait.
chipsharp_u32 ChipSharp_Runtime_PulseCounterRead(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// PulseCounter.Clear: the count back to 0.
void ChipSharp_Runtime_PulseCounterClear(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// PulseCounter.Measure: waits microseconds (above 0) and returns the rising edges in exactly that time, the window timed
// by the chip's own timer; Read's count goes on meanwhile.
chipsharp_i32 ChipSharp_Runtime_PulseCounterMeasure(chipsharp_i32 pin, chipsharp_i32 microseconds);

// PulseCounter.Gate: makes output a plain output, low; waits for a falling edge of pin, drives output high, and low again
// right after periods (above 0) more falling edges; 1 then. 0, output low, when pin had no edge for timeout microseconds
// (above 0).
chipsharp_i32 ChipSharp_Runtime_PulseCounterGate(chipsharp_i32 pin, chipsharp_i32 output, chipsharp_i32 periods, chipsharp_i32 timeout);

// PulseCounter.Close: the pin's counter free again, the pin an input; nothing for a pin that does not count.
void ChipSharp_Runtime_PulseCounterClose(chipsharp_i32 pin) CHIPSHARP_REENTRANT;

// ---- I2S audio: ChipSharp.Hardware.I2s (i2s) ------------------------------------------------------------------------
//
// Digital audio on an I2S bus whose controller the chip is: it drives SCK and WS, one frame of two slots (left with WS
// low, then right) a sample period, in the Philips format (WS changes one SCK before a slot's first bit, the most
// significant), and moves the slots between the pins and a ring of buffers in the runtime's memory with DMA, so that it
// keeps receiving and sending while the program runs. A sample is signed and left-aligned: data of width 2 is a slot's
// top 16 bits (a short), of width 4 its 32 (an int; a 16-bit slot's sample in the top 16 bits). channels is I2sChannels:
// 0 both slots (left, right, ...), 1 the left only, 2 the right only (the other slot dropped when received, silent when
// sent), 3 one sample sent in both slots, received from the left. Only a chip with I2S has these (the ESP32s' I2S
// peripherals, the RP2040's and RP2350's PIO with DMA); a program that never uses I2s links none of it. Read and Write
// wait, so a handler never calls them. A bus, pin, rate or width the chip cannot take, a bus not open, a read of a bus
// that does not receive and a write of one that does not send stop the program with a message.

// I2s.Open: the bus the controller on sck and ws, receiving on data_in and sending on data_out (-1 for none, one at
// least), at sample_rate frames a second, each slot bits wide (16 or 32); the rings empty, what is sent silent. Open
// again changes it.
void ChipSharp_Runtime_I2sOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 ws, chipsharp_i32 data_in, chipsharp_i32 data_out, chipsharp_i32 sample_rate, chipsharp_i32 bits, chipsharp_i32 channels) CHIPSHARP_REENTRANT;

// I2s.Read: count samples of width bytes (2 or 4) into data on, the oldest first, waiting until that many have arrived.
void ChipSharp_Runtime_I2sRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 width);

// I2s.Write: count samples of width bytes (2 or 4) from data on into the ring to be sent, waiting while it is full.
void ChipSharp_Runtime_I2sWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 width);

// I2s.Available: the samples that have arrived and wait to be read (two a frame with both slots); it does not wait.
chipsharp_i32 ChipSharp_Runtime_I2sAvailable(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// I2s.Close: the bus stopped (SCK and WS too), the rings dropped, the pins inputs; nothing for a bus not open.
void ChipSharp_Runtime_I2sClose(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// ---- Wi-Fi: ChipSharp.Hardware.Wifi (wifi) --------------------------------------------------------------------------
//
// The target's radio as a station: it joins a network (open, or with a password) and gets an IPv4 address from its
// DHCP server. Connect and address only: no data goes over it. An address is a chipsharp_u32, its first byte in the
// highest 8 bits (192.168.1.42 is 0xC0A8012A); 0 is none. No chip has these yet ("wifi": false in every chip's file),
// only the PC; a program that never uses Wifi links none of them. Connect and Disconnect wait, so a handler never
// calls them.

// Wifi.Connect: joins the network whose name is name_count bytes of UTF-8 (0 to 32) with password_count bytes of
// password (0 to 64: none for an open network; ChipSharp.Library checks both and the timeout), leaving the network it
// is on first, and waits until it has an address, at most timeout milliseconds (above 0). 1 once it has one; 0 when the
// time ran out first, and then it is not connected (it stops trying).
chipsharp_i32 ChipSharp_Runtime_WifiConnect(const chipsharp_u8 *name, chipsharp_i32 name_count, const chipsharp_u8 *password, chipsharp_i32 password_count, chipsharp_i32 timeout);

// Wifi.IsConnected: 1 from a Connect that gave 1 until WifiDisconnect, or until the connection is lost (not joined
// again on its own); else 0.
chipsharp_i32 ChipSharp_Runtime_WifiConnected(void) CHIPSHARP_REENTRANT;

// Wifi.Address: the address the network gave while connected; else 0.
chipsharp_u32 ChipSharp_Runtime_WifiAddress(void) CHIPSHARP_REENTRANT;

// Wifi.Disconnect: leaves the network; nothing when not connected.
void ChipSharp_Runtime_WifiDisconnect(void);

// ---- Ethernet: ChipSharp.Hardware.Ethernet (ethernet) ---------------------------------------------------------------
//
// The board's own Ethernet port (native Ethernet A): the ESP32's EMAC and the board's PHY, in an ESP-IDF build of a board
// whose file names it ("espIdf.ethernet"); no other target has these, and a program that never uses Ethernet links none
// of them. An address is a chipsharp_u32 as Wi-Fi's, its first byte in the highest 8 bits; 0 is none. The Connects and
// Disconnect wait, so a handler never calls them.

// Ethernet.Connect: starts the port (the PHY powered and started at the first), leaving first when started, and waits
// until the link is up and DHCP gave an address, at most timeout milliseconds (above 0: ChipSharp.Library checks it). 1
// once it has one; 0 when the time ran out first, and then it is stopped.
chipsharp_i32 ChipSharp_Runtime_EthernetConnect(chipsharp_i32 timeout);

// Ethernet.Connect with a fixed address (not 0: ChipSharp.Library checks it), subnet mask, gateway and name server (0:
// none): as EthernetConnect, without DHCP, waiting for the link only.
chipsharp_i32 ChipSharp_Runtime_EthernetUseAddress(chipsharp_u32 address, chipsharp_u32 subnet_mask, chipsharp_u32 gateway, chipsharp_u32 name_server, chipsharp_i32 timeout);

// Ethernet.IsConnected: 1 after a Connect that gave 1, until EthernetDisconnect, while the link is up and the address
// held (a cable back makes it 1 again by itself); else 0.
chipsharp_i32 ChipSharp_Runtime_EthernetConnected(void) CHIPSHARP_REENTRANT;

// Ethernet.Address: the board's address while connected; else 0.
chipsharp_u32 ChipSharp_Runtime_EthernetAddress(void) CHIPSHARP_REENTRANT;

// Ethernet.Disconnect: stops the port and waits until it has; nothing when not started.
void ChipSharp_Runtime_EthernetDisconnect(void);

// ---- Storage: ChipSharp.Hardware.Storage (storage) ------------------------------------------------------------------
//
// The chip's own memory that keeps its bytes without power: the flash after the program, from the first erase unit it
// leaves free to the end of the chip's flash (the linker script's __chipsharp_storage_start and _end where the flash is
// in the address map; the ESP32 family's runtime finds its image in its SPI flash), or the whole data EEPROM (the AVRs,
// the STM8S103). Offsets count from the area's start. ChipSharp.Library checks every argument first (the range inside
// the area, a write's offset and count in whole write units, an erase's in whole erase units, a count above 0), so these
// only do the work. Only a program that uses Storage has them: its build adds the chip's storage file (IStorageRuntime),
// and a program without them is built as before. Read, Write and Erase wait, so a handler never calls them; each
// chip's file says what runs meanwhile (interrupts held off, code stalled) and for how long.

// Storage.Size: the area's bytes, a multiple of the erase size; 0 when there is none (the program fills the flash).
chipsharp_i32 ChipSharp_Runtime_StorageSize(void) CHIPSHARP_REENTRANT;

// Storage.EraseSize: the bytes an erase works in, a power of two: 4096 for an SPI flash; 1 for an EEPROM.
chipsharp_i32 ChipSharp_Runtime_StorageEraseSize(void) CHIPSHARP_REENTRANT;

// Storage.WriteSize: the bytes a write works in, a power of two: 1 for an SPI flash or an EEPROM.
chipsharp_i32 ChipSharp_Runtime_StorageWriteSize(void) CHIPSHARP_REENTRANT;

// Storage.Read: count bytes of the area from offset into data on. 1; 0 only when the memory did not answer.
chipsharp_i32 ChipSharp_Runtime_StorageRead(chipsharp_i32 offset, chipsharp_u8 *data, chipsharp_i32 count);

// Storage.Write: count bytes from data on (in RAM or in flash) into the area at offset, then read back. On flash every
// byte there must read 0xFF first: when one does not, it writes nothing and gives 0. 1 when every byte reads back as
// written; 0 otherwise. On an EEPROM a byte that already holds its value is not written again.
chipsharp_i32 ChipSharp_Runtime_StorageWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count);

// Storage.Erase: length bytes of the area from offset to 0xFF, whole erase units, then read back. 1 when every byte
// reads 0xFF; 0 otherwise.
chipsharp_i32 ChipSharp_Runtime_StorageErase(chipsharp_i32 offset, chipsharp_i32 length);

// ---- External flash: ChipSharp.Hardware.ExternalFlash (externalFlash) -----------------------------------------------
//
// The board's own flash chip beside the microcontroller, mapped into the address map (the WeAct MiniSTM32H743's W25Q64 on
// QUADSPI, at 0x90000000). Offsets count from its start; it erases in 4096-byte sectors and writes any byte that reads
// 0xFF. ChipSharp.Library checks every argument first (the range inside the flash, an erase's offset and length in whole
// sectors, a count above 0), so these only do the work. The first call of any of them brings the flash up (its pins,
// the controller, its ID), and between calls the flash reads at its address like memory. Only a program that uses
// ExternalFlash has them: its build adds the chip's file (IExternalFlashRuntime), and a program without them is built as
// before. All of them may wait (the first brings the flash up; Write and Erase wait for it), so a handler never calls them.

// ExternalFlash.Size: the flash's bytes, as its ID says; 0 when no flash answers.
chipsharp_i32 ChipSharp_Runtime_ExternalFlashSize(void);

// ExternalFlash.Address: where the flash reads like memory between calls; 0 when no flash answers.
chipsharp_u32 ChipSharp_Runtime_ExternalFlashAddress(void);

// ExternalFlash.Read: count bytes of the flash from offset into data on. 1; 0 when no flash answers.
chipsharp_i32 ChipSharp_Runtime_ExternalFlashRead(chipsharp_i32 offset, chipsharp_u8 *data, chipsharp_i32 count);

// ExternalFlash.Write: count bytes from data on into the flash at offset, then read back. Every byte there must read 0xFF
// first: when one does not, it writes nothing and gives 0. 1 when every byte reads back as written; 0 otherwise.
chipsharp_i32 ChipSharp_Runtime_ExternalFlashWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count);

// ExternalFlash.Erase: length bytes from offset to 0xFF, whole 4096-byte sectors, then read back. 1 when every byte reads
// 0xFF; 0 otherwise.
chipsharp_i32 ChipSharp_Runtime_ExternalFlashErase(chipsharp_i32 offset, chipsharp_i32 length);

// ---- SD bus: ChipSharp.Hardware.SdBus (sdBus) -----------------------------------------------------------------------
//
// The 4-bit SD bus of a chip with an SD host controller (the STM32F411's SDIO, the STM32H743's SDMMC1, the
// SD/MMC host of the ESP32 and the ESP32-S3): commands with their answers, and blocks of 512 bytes. The bus
// alone, no card's protocol.
// ChipSharp.Library checks a command's number (0 to 63), the answer's kind, the lines (1 or 4), the word (0 to 3) and
// the block's length (512); these check the pins and the clock, and stop a program that has not opened the bus. What
// Command, Read and Write give is SdBusResult's number: 0 done, 1 no answer, 2 the answer's CRC (or it was another
// command's), 3 no block in time, 4 the block's CRC, 5 still busy, 6 the controller's own failure. Every wait in them has
// an end, and after an error the controller is as after Open but for its clock and lines, which stay. Only a program that
// uses SdBus has them: its build adds the chip's file (ISdBusRuntime), and a program without them is built as before. All
// of them may wait, so a handler never calls them.

// SdBus.Open: the bus on its six pins, one data line, its clock running at 400 kHz or less.
void ChipSharp_Runtime_SdBusOpen(chipsharp_i32 clock, chipsharp_i32 command, chipsharp_i32 data0, chipsharp_i32 data1,
    chipsharp_i32 data2, chipsharp_i32 data3);

// SdBus.Close: the clock and the controller off, the pins inputs.
void ChipSharp_Runtime_SdBusClose(void);

// SdBus.Clock: the fastest clock the chip makes at or below hertz; gives its hertz.
chipsharp_i32 ChipSharp_Runtime_SdBusClock(chipsharp_i32 hertz);

// SdBus.Width: 1 or 4 data lines.
void ChipSharp_Runtime_SdBusWidth(chipsharp_i32 lines);

// SdBus.Command: a command and the answer it has (SdResponse: 0 none, 1 short, 2 short then busy, 3 short with no CRC,
// 4 long).
chipsharp_i32 ChipSharp_Runtime_SdBusCommand(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_i32 response);

// SdBus.Response: a word of the last answer, 0 its lowest 32 bits, 3 a long one's highest.
chipsharp_u32 ChipSharp_Runtime_SdBusResponse(chipsharp_i32 word);

// SdBus.Read: a command with a short answer, then the block the device sends, count bytes into data on.
chipsharp_i32 ChipSharp_Runtime_SdBusRead(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_u8 *data,
    chipsharp_i32 count);

// SdBus.Write: a command with a short answer, then count bytes from data on, and the wait until the device lets go of
// data line 0. 0 only when it said the block's CRC was right and is not busy any more.
chipsharp_i32 ChipSharp_Runtime_SdBusWrite(chipsharp_i32 index, chipsharp_u32 argument, const chipsharp_u8 *data,
    chipsharp_i32 count);

// ---- Camera bus: ChipSharp.Hardware.CameraBus (camera) --------------------------------------------------------------
//
// The 8-bit parallel bus of a camera sensor: the chip gives it its clock (XCLK), and the camera sends a byte on D0-D7 with
// each PCLK while HREF is high, VSYNC changing between frames. The bus alone, no camera's protocol. ChipSharp.Library
// checks the timeout; these check the pins and the clock, and stop a program that has not opened the bus. Only a program
// that uses CameraBus has them: its build adds the chip's files (ICameraBusRuntime), and a program without them is built as
// before. All but the last may wait, so a handler never calls them.

// CameraBus.Open: the bus on its twelve pins, XCLK running at the fastest rate the chip makes at or below frequency; gives
// that rate in hertz.
chipsharp_i32 ChipSharp_Runtime_CameraBusOpen(chipsharp_i32 xclk, chipsharp_i32 pclk, chipsharp_i32 vsync, chipsharp_i32 href, chipsharp_i32 data0, chipsharp_i32 data1, chipsharp_i32 data2, chipsharp_i32 data3, chipsharp_i32 data4, chipsharp_i32 data5, chipsharp_i32 data6, chipsharp_i32 data7, chipsharp_i32 frequency);

// CameraBus.Close: the receiver and XCLK off.
void ChipSharp_Runtime_CameraBusClose(void);

// CameraBus.Capture: the next whole frame's bytes into data on, count at most, waiting at most timeout milliseconds for it
// to begin and again for it to end. CameraBusResult's number: 0 done, 1 no frame (VSYNC did not change in time), 2 no byte
// came with it, 3 more bytes than count or than the chip's own buffer holds (data has the first of them), 4 bytes were lost
// on the chip's side, 5 the chip's side failed. After 1, 2, 4 and 5 data is as it was.
chipsharp_i32 ChipSharp_Runtime_CameraBusCapture(chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 timeout);

// CameraBus.Capture's length: the bytes the last frame had, or the chip's buffer's when it was bigger; 0 after a failure.
chipsharp_i32 ChipSharp_Runtime_CameraBusLength(void) CHIPSHARP_REENTRANT;

// ---- Bluetooth LE: ChipSharp.Hardware.Ble (ble) ---------------------------------------------------------------------
//
// The chip's own Bluetooth LE radio as a peripheral: a beacon that phones in reach see (Advertise), or a GATT table
// of characteristics in services (Characteristic, before Start) that one phone at a time connects to, reads, writes and
// subscribes to. Polled: the radio's events only change state these keep (the connection, values, the phone's writes,
// subscriptions), which the program asks for; none runs the program's code, and none touches the managed heap. Open:
// no pairing, no encryption. A name is name_count bytes of UTF-8, 1 to 26 (31 in an advertisement less its flags and
// the name's header); a UUID is service_count or uuid_count bytes, 2 or 16, as Bluetooth sends it (the least
// significant byte first). ChipSharp.Library checks the names, the UUIDs, access (BleAccess: 1 read, 2 write, 4 notify)
// and max_length (1 to 20); these check what only the runtime knows: a characteristic's number, a value's length
// against its max_length, the table's room, Characteristic after Start, Advertise beside Start, and stop the program
// with a message. The PC has them (its stand-in, "ble": true in host.json: chipsharp_ble.c, the core every radio
// shares, over chipsharp_ble_windows.c); no chip yet ("ble": false in every chip's file). Advertise, Start and Stop
// wait for the radio, Write while its queue is full, so a handler never calls them.

// Ble.Advertise: advertises the name and data_count bytes of manufacturer data (0 for none; else the company's 16-bit
// identifier first, and name_count + data_count at most 24) every 100 ms, not connectable: a beacon. Again sends the new
// ones. The first call brings the radio up.
void ChipSharp_Runtime_BleAdvertise(const chipsharp_u8 *name, chipsharp_i32 name_count, const chipsharp_u8 *data, chipsharp_i32 data_count);

// Ble.Characteristic: adds a characteristic with the UUID uuid to the service with the UUID service (made on first
// use), access and max_length as given, its value empty. Its number: 0 for the first, then 1, 2, ...
chipsharp_i32 ChipSharp_Runtime_BleCharacteristic(const chipsharp_u8 *service, chipsharp_i32 service_count, const chipsharp_u8 *uuid, chipsharp_i32 uuid_count, chipsharp_i32 access, chipsharp_i32 max_length) CHIPSHARP_REENTRANT;

// Ble.Start: builds the table and advertises the name, connectable, every 100 ms; one phone at a time, advertising again
// after each disconnect. Again changes nothing; after Stop it starts again, with the same table. The first call brings
// the radio up.
void ChipSharp_Runtime_BleStart(const chipsharp_u8 *name, chipsharp_i32 name_count);

// Ble.Stop: stops advertising, drops the phone, turns the radio off; nothing when it is off.
void ChipSharp_Runtime_BleStop(void);

// Ble.IsConnected: 1 while a phone is connected; else 0.
chipsharp_i32 ChipSharp_Runtime_BleConnected(void) CHIPSHARP_REENTRANT;

// Ble.Write: count bytes from data on (at most the characteristic's max_length) the characteristic's value, which the
// phone reads from now on; a notification of it when the phone subscribed, waiting while the radio's queue is full.
void ChipSharp_Runtime_BleWrite(chipsharp_i32 characteristic, const chipsharp_u8 *data, chipsharp_i32 count);

// Ble.Read: the oldest write the phone made to the characteristic, not read yet, into data on, at most count bytes (the
// rest of it lost), and gone from its queue; how many bytes it copied, 0 when none waits (and for count 0, which takes
// nothing). A few wait for each characteristic, the oldest dropped for a new one when its queue is full; a write of no
// bytes is not queued.
chipsharp_i32 ChipSharp_Runtime_BleRead(chipsharp_i32 characteristic, chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// Ble.IsSubscribed: 1 while the connected phone has the characteristic's notifications on; else 0.
chipsharp_i32 ChipSharp_Runtime_BleSubscribed(chipsharp_i32 characteristic) CHIPSHARP_REENTRANT;

// ---- Bluetooth LE serial: ChipSharp.Hardware.BleSerial (ble) --------------------------------------------------------
//
// The Nordic UART Service (6E400001-B5A3-F393-E0A9-E50E24DCCA9E) on the same radio, as a byte stream in
// ConsolePort's shape: the phone writes RX (6E400002-...), the chip notifies TX (6E400003-...), 20 bytes at most a
// notification. Bytes that arrive wait in a buffer until read; those that come while it is full are lost. Open waits
// for the radio, Write and Flush for its queue, so a handler never calls them.

// BleSerial.Open: adds the service to Ble's table and starts as ChipSharp_Runtime_BleStart does with the name. Again
// changes nothing.
void ChipSharp_Runtime_BleSerialOpen(const chipsharp_u8 *name, chipsharp_i32 name_count);

// BleSerial.Write: count bytes from data on as TX's notifications, waiting while the radio's queue is full; dropped
// while no phone is connected and subscribed to TX, or before Open.
void ChipSharp_Runtime_BleSerialWrite(const chipsharp_u8 *data, chipsharp_i32 count);

// BleSerial.Read: the bytes that arrived, at most count, into data on; how many (0 when none). It does not wait.
chipsharp_i32 ChipSharp_Runtime_BleSerialRead(chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// BleSerial.Available: how many bytes have arrived and wait.
chipsharp_i32 ChipSharp_Runtime_BleSerialAvailable(void) CHIPSHARP_REENTRANT;

// BleSerial.Flush: waits until every byte written has been handed to the phone's link; at once with no phone.
void ChipSharp_Runtime_BleSerialFlush(void);

// BleSerial.Connected: 1 while a phone is connected and subscribed to TX; else 0.
chipsharp_i32 ChipSharp_Runtime_BleSerialConnected(void) CHIPSHARP_REENTRANT;

// ---- USB HID: ChipSharp.Hardware.UsbKeyboard, UsbMouse and UsbGamepad (usbClasses) ----------------------------------
//
// A keyboard, a mouse and a gamepad beside the console on the chip's own USB port, reports of one HID interface
// (chipsharp_usb_hid.c, the same on every chip that has them). ChipSharp.Library checks every argument first. Each
// function that changes something waits until the change before it has gone to the PC, 0.1 s at most when the PC takes
// nothing, so a handler never calls it; before a PC has configured the device it changes nothing. Only a program that uses
// one has them: its build adds the files (IUsbClassRuntime), and a program without them is built as before.

// UsbKeyboard.Press, Release: the key with the usage number usage (HID Usage Tables 1.5, section 10: 4 to 115, and the
// modifiers, 224 to 231) held (any down but 0) or not. A seventh key at once, beside the modifiers, is left out.
void ChipSharp_Runtime_UsbKeyboardKey(chipsharp_i32 usage, chipsharp_i32 down);

// UsbKeyboard.Tap, Type: the key pressed, with the left Shift (any shift but 0), then let go; the keys held stay held.
void ChipSharp_Runtime_UsbKeyboardTap(chipsharp_i32 usage, chipsharp_i32 shift);

// UsbKeyboard.ReleaseAll: no key held.
void ChipSharp_Runtime_UsbKeyboardRelease(void);

// UsbKeyboard.NumLock, CapsLock, ScrollLock: the lights the PC has set, bits 0, 1 and 2.
chipsharp_i32 ChipSharp_Runtime_UsbKeyboardLights(void) CHIPSHARP_REENTRANT;

// UsbKeyboard.IsConnected: 1 while a PC has configured the USB device; else 0.
chipsharp_i32 ChipSharp_Runtime_UsbKeyboardConnected(void) CHIPSHARP_REENTRANT;

// UsbMouse.Move, Scroll: a movement of x to the right and y down (-32767 to 32767), and of the wheel, up (-127 to 127).
void ChipSharp_Runtime_UsbMouseMove(chipsharp_i32 x, chipsharp_i32 y, chipsharp_i32 wheel);

// UsbMouse.Press, Release, Click: button 0 to 4 held (any down but 0) or not.
void ChipSharp_Runtime_UsbMouseButton(chipsharp_i32 button, chipsharp_i32 down);

// UsbMouse.IsConnected: as UsbKeyboardConnected.
chipsharp_i32 ChipSharp_Runtime_UsbMouseConnected(void) CHIPSHARP_REENTRANT;

// UsbGamepad.Press, Release: button 0 to 15 held (any down but 0) or not.
void ChipSharp_Runtime_UsbGamepadButton(chipsharp_i32 button, chipsharp_i32 down);

// UsbGamepad.LeftStick (stick 0), RightStick (1): where it is, -127 to 127 each way, down positive.
void ChipSharp_Runtime_UsbGamepadStick(chipsharp_i32 stick, chipsharp_i32 x, chipsharp_i32 y);

// UsbGamepad.DirectionPad: 0 not pressed, 1 up, then clockwise to 8, up and left.
void ChipSharp_Runtime_UsbGamepadHat(chipsharp_i32 direction);

// UsbGamepad.IsConnected: as UsbKeyboardConnected.
chipsharp_i32 ChipSharp_Runtime_UsbGamepadConnected(void) CHIPSHARP_REENTRANT;

// ---- USB MIDI: ChipSharp.Hardware.UsbMidi (usbClasses) --------------------------------------------------------------
//
// A MIDI cable each way beside the console on the chip's own USB port (chipsharp_usb_midi.c, the same on every chip that
// has it), in the build of a program that uses it only. A message is one int: its status byte (128 to 239, a channel
// message) in bits 0-7, its data bytes (0 to 127) in bits 8-15 and 16-23. ChipSharp.Library checks what the program
// sends, chipsharp_usb_midi.c what the PC does.

// UsbMidi.NoteOn, NoteOff and the others: message sent after those before it; it waits for room, 0.1 s at most, and is
// dropped when the PC takes nothing. Before a PC has configured the device it does nothing.
void ChipSharp_Runtime_UsbMidiSend(chipsharp_i32 message);

// UsbMidi.TryRead: the next message the PC sent; -1 when there is none. It does not wait.
chipsharp_i32 ChipSharp_Runtime_UsbMidiRead(void) CHIPSHARP_REENTRANT;

// UsbMidi.IsConnected: as UsbKeyboardConnected.
chipsharp_i32 ChipSharp_Runtime_UsbMidiConnected(void) CHIPSHARP_REENTRANT;

// ---- USB disk: ChipSharp.Hardware.UsbDisk (usbClasses) --------------------------------------------------------------
//
// A USB drive beside the console on the chip's own USB port (chipsharp_usb_disk.c, the same on every chip that has it),
// in the build of a program that uses it only. That file answers the PC's commands and checks every length and block
// number in them; the program is asked for whole blocks of 512 bytes, always on the medium it opened, and no function
// here waits. A request the PC gives up (a reset, the cable pulled) is over: Take, Give and Complete then do nothing.

// UsbDisk.Open: the PC sees a medium of blocks blocks (1 or more), read-only unless writable; one there before is gone.
void ChipSharp_Runtime_UsbDiskOpen(chipsharp_i32 blocks, chipsharp_i32 writable) CHIPSHARP_REENTRANT;

// UsbDisk.Close: the PC sees no medium; a request under way fails.
void ChipSharp_Runtime_UsbDiskClose(void) CHIPSHARP_REENTRANT;

// UsbDisk.NextRequest: what the PC waits for: 0 nothing, 1 a block to read (Give), 2 one to write (Take, then
// Complete), 3 what the program holds back to be stored (Complete), 4 the same, then the medium ejected (Complete).
chipsharp_i32 ChipSharp_Runtime_UsbDiskRequest(void) CHIPSHARP_REENTRANT;

// The block that request is about: 0 to blocks - 1.
chipsharp_i32 ChipSharp_Runtime_UsbDiskBlock(void) CHIPSHARP_REENTRANT;

// UsbDisk.TakeBlock: the 512 bytes to write into data on: 1; 0 when there is no such request any more.
chipsharp_i32 ChipSharp_Runtime_UsbDiskTake(chipsharp_u8 *data) CHIPSHARP_REENTRANT;

// UsbDisk.GiveBlock: the 512 bytes read, from data on, which ends the request: 1; 0 when there is none any more.
chipsharp_i32 ChipSharp_Runtime_UsbDiskGive(const chipsharp_u8 *data) CHIPSHARP_REENTRANT;

// UsbDisk.Complete: the request is done (any done but 0), or failed: the PC is told a medium error.
void ChipSharp_Runtime_UsbDiskComplete(chipsharp_i32 done) CHIPSHARP_REENTRANT;

// UsbDisk.IsConnected: as UsbKeyboardConnected.
chipsharp_i32 ChipSharp_Runtime_UsbDiskConnected(void) CHIPSHARP_REENTRANT;
// ---- Networking: ChipSharp.Hardware.Net (net) -----------------------------------------------------------------------
//
// The network's sockets on the target's own IP stack: TCP connections both ways, UDP datagrams, names. A socket is a
// number, 0 to ChipSharp_Runtime_NetSockets() - 1; -1 is none, and ChipSharp_Runtime_NetError says why. An address is a
// chipsharp_u32, its first byte in the highest 8 bits (10.0.2.2 is 0x0A000202), 0 none; a port is 0 to 65535; a timeout
// is in milliseconds. NetError's numbers: 0 None, 1 Timeout, 2 NotFound, 3 Refused, 4 Unreachable, 5 Closed,
// 6 NoNetwork, 7 NoSocket, 8 InUse, 9 NotSupported, 10 Failed; each function but Available, Connected, the remote's
// reads, Close, Error and Sockets sets it, 0 when it did what it was asked. ChipSharp.Library checks the host (1 to 253
// bytes of UTF-8), the ports (1 to 65535, a UDP socket's own 0 to 65535), the timeouts (above 0 for Resolve and Connect,
// not negative elsewhere) and a datagram's length (at most 1472); these check a socket's number and kind and stop the
// program with a message for one that is not open or not of the kind the function takes. Every function waits for the
// stack or reads its state under the stack's lock, so a handler never calls one; one called while the program holds
// the interrupts off (Interrupts.Off) stops the program with a message. chipsharp_net.c, the core every IP stack
// shares, defines them over each runtime's port: the PC's (host.json's "net": Winsock, chipsharp_net_windows.c) and the
// ESP32-S3's and ESP32's ESP-IDF builds' (lwIP, espidf_net.c). A program that never uses Net links none of them.

// Net.Resolve: the first IPv4 address of the host, host_count bytes of UTF-8: a dotted address ("10.0.2.2") read with no
// network call, else a name asked of the name server, waiting at most timeout milliseconds; 0 when there is none
// (NotFound, Timeout, NoNetwork).
chipsharp_u32 ChipSharp_Runtime_NetResolve(const chipsharp_u8 *host, chipsharp_i32 host_count, chipsharp_i32 timeout);

// Net.Connect: a TCP connection to address:port, made within timeout milliseconds: its socket; -1 when it is not
// (Timeout, Refused, Unreachable, NoNetwork, NoSocket).
chipsharp_i32 ChipSharp_Runtime_NetConnect(chipsharp_u32 address, chipsharp_i32 port, chipsharp_i32 timeout);

// Net.Listen: a listener for TCP connections on port (every interface on a chip; 127.0.0.1 on the PC unless
// CHIPSHARP_NET_LISTEN is "any"), one socket: its number; -1 (InUse, NoSocket).
chipsharp_i32 ChipSharp_Runtime_NetListen(chipsharp_i32 port);

// Net.Accept: the next connection waiting on the listener, as a new socket, waiting at most timeout milliseconds (0:
// only one already waiting); -1 when none came (Timeout; the listener stays) or no socket is free (NoSocket; the
// connection waits in the backlog).
chipsharp_i32 ChipSharp_Runtime_NetAccept(chipsharp_i32 listener, chipsharp_i32 timeout);

// Net.Write: count bytes from data on handed to the stack's send buffer of the TCP socket, waiting while it is full, at
// most timeout milliseconds: how many it took, all unless the time ran out (Timeout) or the connection ended (Closed).
// Taken is not delivered: the peer's acknowledgement is not awaited.
chipsharp_i32 ChipSharp_Runtime_NetWrite(chipsharp_i32 socket, const chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 timeout);

// Net.Read: the bytes that came on the TCP socket, at most count, into data on, waiting at most timeout milliseconds for
// the first: how many (above 0); 0 when none came in time (Timeout, also for a timeout of 0; for count 0, None); -1
// when nothing more will come: the peer closed and every byte it sent was read, or a reset (Closed), and from then on.
chipsharp_i32 ChipSharp_Runtime_NetRead(chipsharp_i32 socket, chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 timeout);

// Net.Available: the bytes a read gives now without waiting; for a UDP socket, those of every datagram waiting.
chipsharp_i32 ChipSharp_Runtime_NetAvailable(chipsharp_i32 socket);

// Net.IsConnected: 1 while more may come on the TCP socket (bytes still waiting after the peer closed count); 0 once
// nothing more will, and for a listener, a UDP socket or a number that is not open (after Close).
chipsharp_i32 ChipSharp_Runtime_NetConnected(chipsharp_i32 socket);

// Net.Remote's address: the TCP socket's peer; a UDP socket's sender of the last datagram ChipSharp_Runtime_NetReceive
// gave; 0 for a listener, or a UDP socket that has received none.
chipsharp_u32 ChipSharp_Runtime_NetRemoteAddress(chipsharp_i32 socket);

// Net.Remote's port, as ChipSharp_Runtime_NetRemoteAddress: 0 for none.
chipsharp_i32 ChipSharp_Runtime_NetRemotePort(chipsharp_i32 socket);

// Net.OpenUdp: a UDP socket on local_port (0: any free port; on the PC one on a port of its own is on 127.0.0.1 unless
// CHIPSHARP_NET_LISTEN is "any", as a listener is): its number; -1 (InUse, NoSocket).
chipsharp_i32 ChipSharp_Runtime_NetOpenUdp(chipsharp_i32 local_port);

// Net.Send: one datagram of count bytes from data on (at most 1472) to address:port on the UDP socket: 1 when the stack
// took it (UDP has no delivery); 0 (NoNetwork, Failed).
chipsharp_i32 ChipSharp_Runtime_NetSend(chipsharp_i32 socket, chipsharp_u32 address, chipsharp_i32 port, const chipsharp_u8 *data, chipsharp_i32 count);

// Net.Receive: the oldest datagram waiting on the UDP socket, waiting at most timeout milliseconds for one, into data on,
// cut to count bytes (the rest dropped): its length; 0 when none came (Timeout). Its sender is
// ChipSharp_Runtime_NetRemoteAddress and NetRemotePort after it.
chipsharp_i32 ChipSharp_Runtime_NetReceive(chipsharp_i32 socket, chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 timeout);

// Net.Close: the socket closed, its number free again; a TCP connection ends with a FIN (the bytes already taken are
// still sent). Nothing for -1, or a number already closed.
void ChipSharp_Runtime_NetClose(chipsharp_i32 socket);

// Net.Error: why the last call failed, NetError's number; 0 after one that did what it was asked.
chipsharp_i32 ChipSharp_Runtime_NetError(void);

// Net.MaxSockets: how many sockets may be open at once, listeners and UDP sockets too (8 on the PC and on ESP-IDF).
chipsharp_i32 ChipSharp_Runtime_NetSockets(void);

// ---- Wi-Fi access point: ChipSharp.Hardware.WifiAccessPoint (wifiAccessPoint) ---------------------------------------
//
// The target's Wi-Fi radio as an access point: a network of its own that stations join, the chip giving them addresses
// (ESP-IDF's at 192.168.4.1). Its functions are AccessPoint..., not Wifi..., so that the ESP-IDF build's Wifi feature,
// whose functions are those named ChipSharp_Runtime_Wifi..., does not need them. ChipSharp.Library checks the name
// (1 to 32 bytes of UTF-8), the password (none, or 8 to 63 bytes), the channel (1 to 13) and the stations (1 to 15).
// Start and Stop wait for the radio, so a handler never calls them; the reads give static state. The PC has a stand-in
// (host.json: "wifiAccessPoint": true), the ESP32-S3's and ESP32's ESP-IDF builds the radio's; a program without WifiAccessPoint links none.

// WifiAccessPoint.Start: the access point named by name_count bytes of UTF-8, with password_count bytes of password (none
// for an open network), on channel, for at most max_stations stations at a time: 1 once it is up; 0 when the radio did
// not start it. Again starts it with the new settings.
chipsharp_i32 ChipSharp_Runtime_AccessPointStart(const chipsharp_u8 *name, chipsharp_i32 name_count, const chipsharp_u8 *password, chipsharp_i32 password_count, chipsharp_i32 channel, chipsharp_i32 max_stations);

// WifiAccessPoint.Stop: the access point down, its stations dropped (the station's network stays); nothing when it is
// not started.
void ChipSharp_Runtime_AccessPointStop(void);

// WifiAccessPoint.IsStarted: 1 from a Start that gave 1 until Stop; else 0.
chipsharp_i32 ChipSharp_Runtime_AccessPointStarted(void) CHIPSHARP_REENTRANT;

// WifiAccessPoint.Address: the access point's own address while started; else 0.
chipsharp_u32 ChipSharp_Runtime_AccessPointAddress(void) CHIPSHARP_REENTRANT;

// WifiAccessPoint.Stations: the stations joined now; 0 when not started.
chipsharp_i32 ChipSharp_Runtime_AccessPointStations(void) CHIPSHARP_REENTRANT;

// ---- ESP-NOW: ChipSharp.Hardware.EspNow (espNow) --------------------------------------------------------------------
//
// Espressif's ESP-NOW on the target's Wi-Fi radio: messages of 1 to 250 bytes straight to another ESP32 by MAC address,
// acknowledged by its radio, or to ff:ff:ff:ff:ff:ff, every one in reach, unacknowledged. A MAC address goes over as two
// numbers: high, its first two bytes (the first in bits 8 to 15), and low, its last four (the third in the highest 8
// bits). Messages that come wait in a queue (8) until read; one that comes while it is full is dropped.
// ChipSharp.Library checks the channel (0 to 13), a message's length and the timeout (above 0). Start and Stop wait for
// the radio and Send for the acknowledgement, so a handler never calls them; Receive, Available and the reads take the
// queue under a spinlock, which a handler may. The PC has a stand-in (host.json: "espNow": true), the ESP32-S3's and ESP32's ESP-IDF builds
// ESP-IDF's ESP-NOW; a program that never uses EspNow links none of them.

// EspNow.Start: the radio up for ESP-NOW on channel (1 to 13; 0: the station's while it is joined, else 1): 1 once it is;
// 0 when the radio did not start. Again changes the channel.
chipsharp_i32 ChipSharp_Runtime_EspNowStart(chipsharp_i32 channel);

// EspNow.Stop: ESP-NOW stopped, the messages waiting dropped (the station stays); nothing when it is not started.
void ChipSharp_Runtime_EspNowStop(void);

// EspNow.Send: count bytes from data on to the peer, waiting at most timeout milliseconds for its radio's
// acknowledgement: 1 once it came (to the broadcast address: once sent); else 0. Before Start it stops the program with a
// message.
chipsharp_i32 ChipSharp_Runtime_EspNowSend(chipsharp_i32 peer_high, chipsharp_u32 peer_low, const chipsharp_u8 *data, chipsharp_i32 count, chipsharp_i32 timeout);

// EspNow.Receive: the oldest message waiting into data on, cut to count bytes (the rest dropped), and gone from the
// queue: its length; 0 when none waits. Its sender is ChipSharp_Runtime_EspNowSenderHigh and SenderLow after it.
chipsharp_i32 ChipSharp_Runtime_EspNowReceive(chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// The first two bytes of the sender of the last message ChipSharp_Runtime_EspNowReceive gave; 0 before one.
chipsharp_i32 ChipSharp_Runtime_EspNowSenderHigh(void) CHIPSHARP_REENTRANT;

// The last four bytes of that sender; 0 before one.
chipsharp_u32 ChipSharp_Runtime_EspNowSenderLow(void) CHIPSHARP_REENTRANT;

// EspNow.Available: the messages waiting to be read.
chipsharp_i32 ChipSharp_Runtime_EspNowAvailable(void) CHIPSHARP_REENTRANT;

// EspNow.Address: the first two bytes of this chip's station MAC address.
chipsharp_i32 ChipSharp_Runtime_EspNowAddressHigh(void) CHIPSHARP_REENTRANT;

// EspNow.Address: the last four bytes of this chip's station MAC address.
chipsharp_u32 ChipSharp_Runtime_EspNowAddressLow(void) CHIPSHARP_REENTRANT;

// ---- Thread: ChipSharp.Hardware.ThreadNetwork (thread) ---------------------------------------------------------------
//
// A Thread mesh network over the target's IEEE 802.15.4 radio: one network, whose credentials the board keeps, and one UDP
// port over IPv6. An address goes over as four numbers of four bytes each, the first byte in the highest 8 bits. The core is
// shared (chipsharp_thread.c, src/ChipSharp.Runtime.Shared, whose top says what each radio gives it); ChipSharp.Library
// checks names, timeouts (above 0), roles (0 a sleepy end device, 1 an end device, 2 a router), ports (1 to 65535) and
// lengths. Every function waits for Thread's software or takes its lock, so a handler calls none. A function that gives 1 or
// 0 says why it gave 0 in ChipSharp_Runtime_ThreadError. The PC has a stand-in (host.json: "thread": true); a program that
// never uses ThreadNetwork links none of it.

// ThreadNetwork.Create: a new network with this name (1 to 16 bytes of UTF-8) and keys of its own, kept and started, this
// board leading; 1 once it runs, 0 when the board keeps one already or it does not run within timeout milliseconds.
chipsharp_i32 ChipSharp_Runtime_ThreadCreate(const chipsharp_u8 *name, chipsharp_i32 name_count, chipsharp_i32 timeout);

// ThreadNetwork.Join: the network the board keeps, in this role; 1 once in it, 0 when it keeps none or the time is over (it
// goes on looking).
chipsharp_i32 ChipSharp_Runtime_ThreadJoin(chipsharp_i32 role, chipsharp_i32 timeout);

// ThreadNetwork.JoinWithCode: a network that lets the board in by this code (6 to 32 upper-case letters and digits; none for
// text that is no code), then joined in this role; 1 once in it.
chipsharp_i32 ChipSharp_Runtime_ThreadJoinWithCode(const chipsharp_u8 *code, chipsharp_i32 code_count, chipsharp_i32 role, chipsharp_i32 timeout);

// ThreadNetwork.AddWithCode: a board that joins by this code (as above) let into the network this board is in, one, within
// timeout milliseconds; 1 once it has the network's credentials.
chipsharp_i32 ChipSharp_Runtime_ThreadAddWithCode(const chipsharp_u8 *code, chipsharp_i32 code_count, chipsharp_i32 timeout);

// ThreadNetwork.HasNetwork: 1 when the board keeps a network's credentials.
chipsharp_i32 ChipSharp_Runtime_ThreadHasNetwork(void);

// ThreadNetwork.Import: the credentials, count bytes (an active operational dataset's TLVs; none for text that is no
// credentials), kept; 1 once they are, 0 when the board keeps a network already or they are not a network's.
chipsharp_i32 ChipSharp_Runtime_ThreadImport(const chipsharp_u8 *credentials, chipsharp_i32 count);

// ThreadNetwork.Export: the credentials the board keeps into credentials, count bytes of room (254): how many bytes they
// have, 0 when it keeps none.
chipsharp_i32 ChipSharp_Runtime_ThreadExport(chipsharp_u8 *credentials, chipsharp_i32 count);

// ThreadNetwork.Forget: out of the network, and its credentials erased.
void ChipSharp_Runtime_ThreadForget(void);

// ThreadNetwork.Leave: out of the network, the radio off; its credentials stay.
void ChipSharp_Runtime_ThreadLeave(void);

// ThreadNetwork.State and IsConnected: 0 off, 1 searching, 2 a child, 3 a router, 4 the leader.
chipsharp_i32 ChipSharp_Runtime_ThreadState(void);

// ThreadNetwork.Address: part 0 to 3 of the board's own address in the network; 0 while it is not connected. Part 0 first:
// the others are of the address it had then.
chipsharp_u32 ChipSharp_Runtime_ThreadAddress(chipsharp_i32 part);

// ThreadNetwork.Open: the UDP port opened, instead of one open before (its messages dropped); 0 when Thread itself uses it.
chipsharp_i32 ChipSharp_Runtime_ThreadOpen(chipsharp_i32 port);

// ThreadNetwork.Close: the port closed, the messages waiting dropped; nothing when none is open.
void ChipSharp_Runtime_ThreadClose(void);

// ThreadNetwork.Send: count bytes (0 to 1224) from data on to that address and port, from the open port; 1 once on their
// way, 0 when the board is not connected or has no memory for them now. Before Open it stops the program with a message.
chipsharp_i32 ChipSharp_Runtime_ThreadSend(chipsharp_u32 to0, chipsharp_u32 to1, chipsharp_u32 to2, chipsharp_u32 to3, chipsharp_i32 port, const chipsharp_u8 *data, chipsharp_i32 count);

// ThreadNetwork.Receive: the oldest message waiting into data on, cut to count bytes (the rest dropped), and gone from the
// queue: its length, which may be 0; -1 when none waits. Its sender: ThreadSender and ThreadSenderPort after it.
chipsharp_i32 ChipSharp_Runtime_ThreadReceive(chipsharp_u8 *data, chipsharp_i32 count);

// Part 0 to 3 of the address of the last message ChipSharp_Runtime_ThreadReceive gave; 0 before one.
chipsharp_u32 ChipSharp_Runtime_ThreadSender(chipsharp_i32 part);

// The UDP port that message was sent from; 0 before one.
chipsharp_i32 ChipSharp_Runtime_ThreadSenderPort(void);

// ThreadNetwork.Error: why the last call that can fail did, ThreadError's number; 0 after one that did what it was asked.
chipsharp_i32 ChipSharp_Runtime_ThreadError(void);

// ---- Zigbee: ChipSharp.Hardware.Zigbee (zigbee) -----------------------------------------------------------------------
//
// The board as 1 to 8 devices of a Zigbee network, over the target's IEEE 802.15.4 radio: one network, which the board keeps.
// The core is shared (chipsharp_zigbee.c, src/ChipSharp.Runtime.Shared, whose top says what each radio gives it);
// ChipSharp.Library checks kinds, roles (0 a sleepy end device, 1 an end device, 2 a router), timeouts (above 0) and values.
// Every function waits for Zigbee's software or takes its lock, so a handler calls none. A function that gives 1 or 0 says why
// it gave 0 in ChipSharp_Runtime_ZigbeeError. The PC has a stand-in (host.json: "zigbee": true); a program that never uses
// Zigbee links none of it.

// Zigbee.AddDevice: one more device of this kind (0 an on/off light, 1 a dimmable light, 2 an outlet, 3 a temperature
// sensor): its number, from 1. After the first Join, and for a ninth, it stops the program with a message.
chipsharp_i32 ChipSharp_Runtime_ZigbeeAddDevice(chipsharp_i32 kind);

// Zigbee.HasNetwork: 1 when the board keeps a network.
chipsharp_i32 ChipSharp_Runtime_ZigbeeHasNetwork(void);

// Zigbee.Join: the network the board keeps, or one that is open to new devices when it keeps none, in this role; 1 once in
// it, 0 when the time is over (the board goes on looking for one it keeps). With no device it stops the program.
chipsharp_i32 ChipSharp_Runtime_ZigbeeJoin(chipsharp_i32 role, chipsharp_i32 timeout);

// Zigbee.JoinWithCode: a network that knows this install code (8, 10, 14 or 18 bytes, the last two the checksum; none for
// text that is no code), joined in this role; 1 once in it, 0 when the board keeps a network already.
chipsharp_i32 ChipSharp_Runtime_ZigbeeJoinWithCode(const chipsharp_u8 *code, chipsharp_i32 code_count, chipsharp_i32 role, chipsharp_i32 timeout);

// Zigbee.CreateCode: a new install code, 16 random bytes and their checksum, into code, count bytes of room (18): how many.
chipsharp_i32 ChipSharp_Runtime_ZigbeeCreateCode(chipsharp_u8 *code, chipsharp_i32 count);

// Zigbee.Address: part 0 or 1, four bytes each, of the board's own address, the first byte in the highest 8 bits.
chipsharp_u32 ChipSharp_Runtime_ZigbeeAddress(chipsharp_i32 part);

// Zigbee.Forget: out of the network, and nothing of it kept.
void ChipSharp_Runtime_ZigbeeForget(void);

// Zigbee.Leave: the radio off; the board keeps the network.
void ChipSharp_Runtime_ZigbeeLeave(void);

// Zigbee.State and IsConnected: 0 off, 1 searching, 2 connected.
chipsharp_i32 ChipSharp_Runtime_ZigbeeState(void);

// Zigbee.Report: this attribute (0 on/off, 1 level, 2 temperature) of the device is value now; 1 once the news is on its way,
// 0 when the board is not connected or has no memory for it now (the device has the value all the same). A device or an
// attribute it does not have stops the program with a message.
chipsharp_i32 ChipSharp_Runtime_ZigbeeReport(chipsharp_i32 device, chipsharp_i32 attribute, chipsharp_i32 value);

// Zigbee.TryReadChange: the next value the network changed: its device's number times 256 and its attribute; 0 when there is
// none. The value: ZigbeeChangeValue after it.
chipsharp_i32 ChipSharp_Runtime_ZigbeeReadChange(void);

// The value of the change ChipSharp_Runtime_ZigbeeReadChange gave last; 0 before one.
chipsharp_i32 ChipSharp_Runtime_ZigbeeChangeValue(void);

// Zigbee.Error: why the last call that can fail did, ZigbeeError's number; 0 after one that did what it was asked.
chipsharp_i32 ChipSharp_Runtime_ZigbeeError(void);

// ---- CAN: ChipSharp.Hardware.Can (can) ------------------------------------------------------------------------------
//
// The chip's own CAN controllers, CAN 2.0 (classic): bus 0 to "can" - 1, a TX and an RX pin each, to a transceiver. From
// Open on, the controller's receive interrupt moves each frame that arrives and passes the bus's filters into a buffer
// of 16 frames (chipsharp_can.h, src/ChipSharp.Runtime.Shared, which every chip's CAN file shares), so Receive and
// Available never wait; a frame that comes while it is full is lost, and counted. Send waits, polling the controller,
// while every transmit buffer is full, at most as long as 16 frames of 160 bits take at the bitrate. A chip compiles
// these only for a program that calls them (src/ChipSharp.Abstractions/CanRuntime.cs). A bus, a pin, a bitrate, a mode,
// a filter, an id or a length the chip does not have, or a bus used before Open, stops the program with a message.

// Can.Open: the bus on tx and rx at bitrate bits per second (the standard ones the chip's clock makes exactly), in mode
// 0 (normal), 1 (loopback: the controller hears its own frames, no acknowledgement needed) or 2 (listen only); every
// frame accepted, the buffer empty. Again starts it afresh.
void ChipSharp_Runtime_CanOpen(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 bitrate, chipsharp_i32 mode) CHIPSHARP_REENTRANT;

// Can.Send: a frame with id (0-2047, or 0-536870911 with flags' bit 0, extended), a remote frame with flags' bit 1, and
// count data bytes from data on (0 to 8; a remote frame's length, its bytes not read) into a free transmit buffer: 1 once
// it waits there; 0 when none came free in time, the bus is off, or it listens only.
chipsharp_i32 ChipSharp_Runtime_CanSend(chipsharp_i32 bus, chipsharp_i32 id, chipsharp_i32 flags, const chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// Can.Receive: the oldest frame in the buffer, taken out: its data bytes into data on (count bytes of room, 8; the rest
// of the room 0), and the id | extended << 29 | remote << 30 | length << 32; -1 when none waits.
chipsharp_i64 ChipSharp_Runtime_CanReceive(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count) CHIPSHARP_REENTRANT;

// Can.Available: how many frames wait in the buffer.
chipsharp_i32 ChipSharp_Runtime_CanAvailable(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// Can.Filter and FilterExtended: filter 0 to 7 lets the frames of its kind (extended 1: 29-bit ids) through whose id has
// the bits of id where mask has a 1; once a filter is set, only the frames some filter lets through arrive.
void ChipSharp_Runtime_CanFilter(chipsharp_i32 bus, chipsharp_i32 filter, chipsharp_i32 id, chipsharp_i32 mask, chipsharp_i32 extended) CHIPSHARP_REENTRANT;

// Can.AcceptAll: every filter off; every frame arrives.
void ChipSharp_Runtime_CanAcceptAll(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// Can.State: 0 error-active, 1 error-active with a counter at 96 or more (warning), 2 error-passive, 3 bus-off.
chipsharp_i32 ChipSharp_Runtime_CanState(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// Can.TransmitErrors and ReceiveErrors: the controller's error counters (TEC, REC).
chipsharp_i32 ChipSharp_Runtime_CanTransmitErrors(chipsharp_i32 bus) CHIPSHARP_REENTRANT;
chipsharp_i32 ChipSharp_Runtime_CanReceiveErrors(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// Can.Lost: the frames lost since Open, the buffer (or the controller's own) being full.
chipsharp_i32 ChipSharp_Runtime_CanLost(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// Can.Recover: a bus that is off starts its recovery (128 times 11 recessive bits), the frames waiting to be sent dropped;
// nothing for a bus that is not off. It does not wait.
void ChipSharp_Runtime_CanRecover(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// Can.Close: the controller off, its pins inputs without a pull, the buffer dropped; not open any more. A bus that is not
// open is left as it is.
void ChipSharp_Runtime_CanClose(chipsharp_i32 bus) CHIPSHARP_REENTRANT;

// ---- Failure output and the stops (chip) ----------------------------------------------------------------------------
//
// A program that does what .NET throws an exception for says so (the architecture's failures file has .NET's
// messages: "Unhandled exception. System.IndexOutOfRangeException: ...") and stops as a failure. How a program stops
// is what a debugger or a simulator (rp2040js, avr8js, chipsim) tells apart, the same way on every chip:
//
//   it ended    the chip sleeps with nothing left to wake it: the Cortex-M's WFI (its events may still run: interrupts
//               stay on), the AVR's SLEEP with interrupts off, the STM8's HALT (or WFI with no interrupt left to
//               come), the Padauk's STOPSYS or STOPEXE
//   it failed   the chip stops at its breakpoint: the Cortex-M's BKPT, the AVR's BREAK, the STM8's BREAK; the
//               Padauk, which has none, runs its RESET instruction, which a simulator stops at (on the chip it starts
//               the program again)

// Where the failure messages go, a piece at a time, text in RAM: the console when the chip has one (sent before it
// returns, polling: interrupts may be off), else nowhere. The architecture's runtime has an empty weak one.
void chipsharp_failure_write(const char *text, chipsharp_count count);

// What runs before the program stops, either way: the console sends what it still holds. Empty unless the chip's
// runtime has one (the architecture's is weak).
void chipsharp_before_halt(void);

// The program has ended: chipsharp_before_halt, then sleep with nothing left to wake the chip (above).
CHIPSHARP_NORETURN void chipsharp_halt(void);

// The program failed: chipsharp_before_halt, then the failure stop: the breakpoint, or the Padauk's RESET (above).
CHIPSHARP_NORETURN void chipsharp_halt_failure(void);

// A pin, port, bus, frequency or mode the chip does not have, or a peripheral used before it was set up: "Unhandled
// exception. " and the text (".NET's exception type: message"), with the numbers n0 to n3 in place of {0} to {3}, as
// string.Format writes them, where chipsharp_failure_write writes; then chipsharp_halt_failure.
CHIPSHARP_NORETURN void chipsharp_hardware_failure(CHIPSHARP_MESSAGE_CHAR *text, chipsharp_i32 n0, chipsharp_i32 n1, chipsharp_i32 n2, chipsharp_i32 n3);

#endif
