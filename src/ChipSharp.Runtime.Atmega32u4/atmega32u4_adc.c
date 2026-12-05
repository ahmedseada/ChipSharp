// ChipSharp runtime for the ATmega32U4: the analog inputs (ChipSharp.Hardware.Adc), by pin: A0-A5 (18-23: ADC7, ADC6,
// ADC5, ADC4, ADC1, ADC0) and D4, D6, D8, D9, D10, D12 (ADC8, ADC10, ADC11, ADC12, ADC13, ADC9), the Leonardo's (its
// pins_arduino.h's analog_pin_to_channel_PGM; DS Table 24-4: MUX5:0 000000-000111 ADC0-ADC7, 100000-100101 ADC8-ADC13,
// MUX5 in ADCSRB). Which of them the board has, and how the messages name them and the board, is atmega32u4_board.h's,
// which the runtime writes from the target's file. Not yet tried on a real board.
//
// Freestanding, like atmega32u4_runtime.c; the Uno's atmega328p_adc.c on this chip's inputs. The ADC converts one
// input at a time, in 10 bits, against AVcc, the board's 5 V, so that 0 V reads 0 and 5 V 1023; its clock is 16 MHz /
// 128, 125 kHz: a conversion takes 13 of its clocks, 104 microseconds (25, 200 us, the first).
//
//   ChipSharp_Runtime_AdcInput         Adc.Input: the pin made an analog input: no output, no pull-up, and its digital
//                                      input off (DIDR0 for ADC0-ADC7, DIDR2 for ADC8-ADC13: DS 24.9.5, 24.9.6)
//   ChipSharp_Runtime_AdcRead          Adc.Read and Volts: one conversion of the pin's input, 0 to 1023
//   ChipSharp_Runtime_AdcTemperature   not read: the sensor wants the 2.56 V reference and a calibration the datasheet
//                                      does not give (DS 24.6); chipsharp check refuses Adc.Temperature
//                                      ("adcTemperature": false), so a program never comes here
//   ChipSharp_Runtime_AdcReference     the voltage that reads as 1024: 5 V (AVcc)
//   ChipSharp_Runtime_AdcFullScale     1024
//
// Interrupts stay on while the ADC converts; a handler's conversion that comes meanwhile is the handler's, and the
// program's starts again, as on the Uno. A pin that is not an analog input, or one read before Adc.Input, stops the
// program (chipsharp_hardware_failure, atmega32u4_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "atmega32u4_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define PRR0 0x64
#define PRR0_ADC 0x01u

#define ADCL 0x78
#define ADCH 0x79
#define ADCSRA 0x7a
#define ADCSRB 0x7b
#define ADMUX 0x7c
#define DIDR2 0x7d
#define DIDR0 0x7e
#define ADEN 0x80u
#define ADSC 0x40u
#define ADPS_128 0x07u
#define REFERENCE_AVCC 0x40u // REFS0: AVcc, with the capacitor on AREF
#define MUX5 0x20u           // in ADCSRB

#define DDR_REGISTER 1u
#define PORT_REGISTER 2u
#define PIN_COUNT 24
#define NONE 0xffu

typedef const __flash char flash_char;

#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_adc" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In atmega32u4_failures.c and atmega32u4_runtime.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);
u8 chipsharp_pin_port(i32 pin, u8 *mask);

// The ADC's input of each pin, 0-23 (MUX5:0, MUX5 as bit 5); NONE for a pin with none.
static const __flash u8 channels[PIN_COUNT] = {
    NONE, NONE, NONE, NONE, 0x20, NONE, 0x22, NONE, // D4 ADC8, D6 ADC10
    0x23, 0x24, 0x25, NONE, 0x21, NONE,             // D8 ADC11, D9 ADC12, D10 ADC13, D12 ADC9
    NONE, NONE, NONE, NONE,
    0x07, 0x06, 0x05, 0x04, 0x01, 0x00,             // A0-A5: ADC7, ADC6, ADC5, ADC4, ADC1, ADC0
};

static u32 analog_pins; // bit n: pin n is an analog input

// Conversions started so far (wrapping): a handler that converts while the program waits for its own adds one.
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

// One conversion of channel (MUX5:0) against AVcc, 0 to 1023.
static i32 convert(u8 channel)
{
    for (;;)
    {
        u8 sreg = interrupts_off();
        if ((REG(ADCSRA) & ADEN) == 0)
        {
            REG(PRR0) &= (u8)~PRR0_ADC;
            REG(ADCSRA) = ADEN | ADPS_128;
        }

        // a conversion this code interrupted (in a handler) ends first: the ADC converts one input at a time
        while ((REG(ADCSRA) & ADSC) != 0)
        {
        }

        REG(ADCSRB) = channel & MUX5;
        REG(ADMUX) = REFERENCE_AVCC | (channel & 0x1fu);
        REG(ADCSRA) |= ADSC;
        u8 mine = ++conversions;
        interrupts_back(sreg);
        while ((REG(ADCSRA) & ADSC) != 0)
        {
        }

        sreg = interrupts_off();
        if (conversions == mine)
        {
            u8 low = REG(ADCL); // ADCL first: it holds ADCH until ADCH is read
            u8 high = REG(ADCH);
            interrupts_back(sreg);
            return (i32)((u16)high << 8 | low);
        }

        interrupts_back(sreg); // a handler converted meanwhile, after this one: the result is the handler's
    }
}

// The pin's channel, after checking that it is one of the board's analog inputs.
static u8 channel_of(i32 pin)
{
    if ((u32)pin >= PIN_COUNT || (ATMEGA32U4_ANALOG_MASK & (1ul << (u8)pin)) == 0 || channels[(u8)pin] == NONE)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} is not an analog input: on " ATMEGA32U4_BOARD
            " they are " ATMEGA32U4_ANALOG_PINS ". (Parameter 'pin')"), pin, 0, 0, 0);
    }

    return channels[(u8)pin];
}

void ChipSharp_Runtime_AdcInput(i32 pin)
{
    u8 channel = channel_of(pin);
    u8 mask;
    u8 port = chipsharp_pin_port(pin, &mask);
    u8 sreg = interrupts_off();
    REG(port + DDR_REGISTER) &= (u8)~mask;
    REG(port + PORT_REGISTER) &= (u8)~mask;
    if ((channel & MUX5) != 0)
    {
        REG(DIDR2) |= (u8)(1u << (channel & 0x07u)); // ADC8D-ADC13D: bits 0-5
    }
    else
    {
        REG(DIDR0) |= (u8)(1u << channel); // ADC0D-ADC7D: bits 0-7
    }

    analog_pins |= 1ul << (u8)pin;
    interrupts_back(sreg);
}

i32 ChipSharp_Runtime_AdcRead(i32 pin)
{
    u8 channel = channel_of(pin);
    if ((analog_pins & (1ul << (u8)pin)) == 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is not an analog input yet: call "
            "Adc.Input({0}) first."), pin, 0, 0, 0);
    }

    return convert(channel);
}

double ChipSharp_Runtime_AdcTemperature(void)
{
    return 0.0;
}

double ChipSharp_Runtime_AdcReference(void)
{
    return 5.0;
}

i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return 1024;
}
