// ChipSharp runtime for the ATtiny85: the analog inputs (ChipSharp.Hardware.Adc), the board's: PB2 (ADC1), PB3 (ADC3)
// and PB4 (ADC2) by their pin numbers 2, 3 and 4 (DS Table 17-4; ADC0 is PB5, the reset, never read), and the chip's
// temperature sensor (ADC4). Which the board has, and how the messages name them and the board, is attiny85_board.h's,
// which the runtime writes from the target's file (its "pinFunctions.adc", "pinNames" and "boardName").
//
// Freestanding, like attiny85_runtime.c. The ADC converts one input at a time, in 10 bits, against a reference: Vcc, the
// board's 5 V, for the pins, so that 0 V reads 0 and 5 V 1023 (REFS2:0 000); the chip's 1.1 V for the temperature
// sensor, as the datasheet (17.12) asks (REFS2:0 010). Its clock is the chip's / 64 at 8 MHz, / 128 at 16.5 MHz (125 and
// 129 kHz: it wants 50 to 200 kHz for its 10 bits, DS 17.5): a conversion takes 13 of its clocks, about 100
// microseconds (25, 200 us, the first).
//
//   ChipSharp_Runtime_AdcInput         Adc.Input: a pin made an analog input: no output, no pull-up, and its digital
//                                      input off (DIDR0's bit of the same number: ADC1D is bit 2, ADC3D bit 3, ADC2D
//                                      bit 4), which would draw current between the levels
//   ChipSharp_Runtime_AdcRead          Adc.Read and Volts: one conversion of the pin's input, 0 to 1023
//   ChipSharp_Runtime_AdcTemperature   Adc.Temperature: one conversion of the sensor, in degrees Celsius, by the line
//                                      through the datasheet's typical readings (Table 17-2: 230 at -40 C, 300 at 25 C,
//                                      370 at 85 C): 1.12 a degree, 300 at 25 C, in 256ths of a degree. Not calibrated:
//                                      the datasheet says 10 degrees after one calibration point, a chip without one
//                                      can be more off
//   ChipSharp_Runtime_AdcReference     the voltage that reads as 1024: the board's 5 V (Vcc; USB's 5 V can be some
//                                      tenths off, and Volts with it)
//   ChipSharp_Runtime_AdcFullScale     1024: the reading the reference would be, for Adc.Volts
//
// Interrupts stay on while the ADC converts; an interrupt handler may read an input too: one that comes while the
// program's own conversion runs waits for it to end, then converts its own, and the program's starts again. Changing to
// the 1.1 V reference waits 1 ms first (DS Table 17-4, note 2), and the first conversion after any change of reference
// is dropped. The 2.56 V reference is not used: the contract's readings are against one reference a board has.
//
// A pin that is not an analog input, one read before Adc.Input, PB2 while the USI (I2C, SPI) has it, and the console's
// pin once the console has sent stop the program (chipsharp_hardware_failure, attiny85_failures.c) with a message that
// says what to do.

#include "chipsharp_hardware.h"
#include "attiny85_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define PRR 0x40
#define PRR_ADC 0x01u

#define DDRB 0x37
#define PORTB 0x38

#define ADCL 0x24
#define ADCH 0x25
#define ADCSRA 0x26
#define ADMUX 0x27
#define DIDR0 0x34
#define ADEN 0x80u
#define ADSC 0x40u
#define REFERENCE_VCC 0x00u  // REFS2:0 000: Vcc
#define REFERENCE_1V1 0x80u  // REFS2:0 010 (REFS1, bit 7): the internal 1.1 V
#define REFERENCE_MASK 0xd0u // REFS1, REFS0 (bits 7, 6) and REFS2 (bit 4)
#define TEMPERATURE 0x0fu    // MUX3:0 1111: ADC4, the temperature sensor

#define USICR 0x2d
#define USI_MODE 0x30u // USIWM1:0: anything but 00 is a two- or three-wire bus on PB0-PB2
#define USCK_PIN 2

typedef const __flash char flash_char;

#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_adc" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In attiny85_failures.c and attiny85_runtime.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);
void ChipSharp_Runtime_DelayMicroseconds(i32 microseconds);
void chipsharp_console_pin_check(i32 pin);

static u8 analog_pins; // bit n: pin n is an analog input

// Conversions started so far (wrapping): a handler that converts while the program waits for its own adds one, so
// that the program knows its result was taken over.
static volatile u8 conversions;

static u8 interrupts_off(void)
{
    u8 sreg = REG(SREG);
    __asm__ volatile("cli" ::: "memory");
    return sreg;
}

static void interrupts_back(u8 sreg)
{
    __asm__ volatile("" ::: "memory");
    REG(SREG) = sreg;
}

// One conversion of input (MUX) against reference (REFS), 0 to 1023.
static i32 convert(u8 reference, u8 input)
{
    u8 drop = 0; // the conversion after a change of reference
    for (;;)
    {
        u8 sreg = interrupts_off();
        if ((REG(ADCSRA) & ADEN) == 0)
        {
            REG(PRR) &= (u8)~PRR_ADC;
            REG(ADCSRA) = ADEN | ATTINY85_ADC_PRESCALER;
        }

        // a conversion this code interrupted (in a handler) ends first: the ADC converts one input at a time
        while ((REG(ADCSRA) & ADSC) != 0)
        {
        }

        if ((REG(ADMUX) & REFERENCE_MASK) != reference)
        {
            REG(ADMUX) = reference | input;
            drop = 1;
            if (reference == REFERENCE_1V1)
            {
                interrupts_back(sreg);
                ChipSharp_Runtime_DelayMicroseconds(1000);
                continue;
            }
        }

        REG(ADMUX) = reference | input;
        REG(ADCSRA) |= ADSC;
        u8 mine = ++conversions;
        interrupts_back(sreg);
        while ((REG(ADCSRA) & ADSC) != 0)
        {
        }

        sreg = interrupts_off();
        u8 own = conversions == mine; // else a handler converted meanwhile, after this one: the result is the handler's
        if (own && !drop)
        {
            u8 low = REG(ADCL); // ADCL first: it holds ADCH until ADCH is read
            u8 high = REG(ADCH);
            interrupts_back(sreg);
            return (i32)((u16)high << 8 | low);
        }

        drop = own ? 0 : drop;
        interrupts_back(sreg);
    }
}

// The pin's bit, for an analog input of the board's.
static u8 bit_of(i32 pin)
{
    if ((u32)pin >= 8 || (ATTINY85_ANALOG_MASK & (1u << (u8)pin)) == 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} is not an analog input: on " ATTINY85_BOARD
            " they are " ATTINY85_ANALOG_PINS ". (Parameter 'pin')"), pin, 0, 0, 0);
    }

    return (u8)(1u << (u8)pin);
}

// The ADC's input of a pin of the board's (DS Table 17-4): PB2 ADC1, PB3 ADC3, PB4 ADC2.
static u8 channel_of(i32 pin)
{
    return pin == 2 ? 1u : pin == 3 ? 3u : 2u;
}

void ChipSharp_Runtime_AdcInput(i32 pin)
{
    u8 bit = bit_of(pin);
    if (pin == USCK_PIN && (REG(USICR) & USI_MODE) != 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is the USI's clock (SCL or SCK: I2c.Open "
            "or Spi.Open), so it cannot be an analog input while the bus is open."), pin, 0, 0, 0);
    }

    chipsharp_console_pin_check(pin);
    u8 sreg = interrupts_off();
    REG(DDRB) &= (u8)~bit;
    REG(PORTB) &= (u8)~bit;
    REG(DIDR0) |= bit;
    analog_pins |= bit;
    interrupts_back(sreg);
}

i32 ChipSharp_Runtime_AdcRead(i32 pin)
{
    u8 bit = bit_of(pin);
    if ((analog_pins & bit) == 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is not an analog input yet: call "
            "Adc.Input({0}) first."), pin, 0, 0, 0);
    }

    return convert(REFERENCE_VCC, channel_of(pin));
}

// The temperature in 256ths of a degree, made a double without the float arithmetic's functions (the double add,
// multiply and divide take 3 to 4 KB each, half the chip's flash): the whole number converted (__floatsidf), then its
// exponent less 8, which divides it by 256 exactly.
double ChipSharp_Runtime_AdcTemperature(void)
{
    i32 reading = convert(REFERENCE_1V1, TEMPERATURE);
    i32 scaled = (25L << 8) + (reading - 300) * 6400L / 28; // 25 + (reading - 300) / 1.12, times 256
    union
    {
        double value;
        unsigned long long bits;
    } degrees;
    degrees.value = (double)scaled;
    if (scaled != 0)
    {
        degrees.bits -= 8ull << 52;
    }

    return degrees.value;
}

double ChipSharp_Runtime_AdcReference(void)
{
    return 5.0;
}

i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return 1024;
}
