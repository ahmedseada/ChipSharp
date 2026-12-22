namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATmega32U4 of the Pro Micro (5 V, 16 MHz), as tools/avr-sim/run.mjs runs it with --chip atmega32u4, modelled from
/// its datasheet (ATmega16U4/32U4, Atmel-7766J 04/2016) on avr8js's peripherals: 32 KB of flash, 2.5 KB of SRAM (data
/// addresses 0x100-0xaff), 1 KB of EEPROM; ports B, C, D, E and F named by the Leonardo's numbers (D0 PD2, D1 PD3, D2 PD1,
/// D3 PD0, D4 PD4, D5 PC6, D6 PD7, D7 PE6, D8-D11 PB4-PB7, D12 PD6, D13 PC7, D14 PB3, D15 PB1, D16 PB2, D17 PB0, A0-A3
/// PF7-PF4, A4 PF1, A5 PF0, D30 PD5); INT0-INT3 on PD0-PD3, INT6 on PE6, PCINT0 on port B; USART1; timers 0, 1 and 3
/// on this chip's addresses and vectors; the TWI, SPI and the ADC on its vectors (the ADC's input from MUX5 in ADCSRB's
/// bit 5); the watchdog and the clock prescaler; the USB device controller and a USB host (<see cref="Usb32u4"/>).
/// </summary>
public sealed class Atmega32u4Chip : AtmegaChip
{
    private const int PortB = 0x25; // avr8js's portBConfig.PORT, portCConfig.PORT, portDConfig.PORT
    private const int PortC = 0x28;
    private const int PortD = 0x2b;

    /// <summary>run.mjs's tables for the ATmega32U4.</summary>
    public static AtmegaBoard Board { get; } = new(
        Name: "ATmega32U4",
        Command: "atmega32u4",
        U4: true,
        SramBytes: 2560,
        Ports:
        [
            // the ATmega32U4's interrupts (DS Table 9-1, avr-libc's __vector_<n> at word address 2n): INT0-INT3 and INT6,
            // PCINT0 on port B; avr8js's configurations, with this chip's vectors and EICRB for INT6
            ('B', AvrIoPort.PortBConfig with { PinChange = AvrIoPort.PCINT0 with { PinChangeInterrupt = 0x12 }, ExternalInterrupts = [] },
                ["D17", "D15", "D16", "D14", "D8", "D9", "D10", "D11"]),
            ('C', AvrIoPort.PortCConfig with { PinChange = null, ExternalInterrupts = [] }, [null, null, null, null, null, null, "D5", "D13"]),
            ('D', AvrIoPort.PortDConfig with { PinChange = null, ExternalInterrupts = [External(0, 0), External(1, 2), External(2, 4), External(3, 6)] },
                ["D3", "D2", "D0", "D1", "D4", "D30", "D12", "D6"]),
            ('E', AvrIoPort.PortEConfig with { ExternalInterrupts = [null, null, null, null, null, null, External(6, 4, 0x6a)] },
                [null, null, "PE2", null, null, null, "D7", null]),
            ('F', AvrIoPort.PortFConfig with { ExternalInterrupts = [] }, ["A5", "A4", null, null, "A3", "A2", "A1", "A0"]),
        ],
        // the timers 0, 1 and 3: avr8js's, on this chip's vectors (DS Table 9-1: TIMER1 CAPT 17 ... TIMER0 OVF 24, TIMER3
        // CAPT 32 ... OVF 36; word address 2 * (vector - 1)), registers (Timer3: TCCR3A 0x90 ... OCR3C 0x9c, TIFR3 0x38,
        // TIMSK3 0x71) and compare pins (OC0A PB7, OC0B PD0, OC1A PB5, OC1B PB6, OC1C PB7, OC3A PC6); compare C's bits
        // are bit 3 of TIFRn and TIMSKn
        Timers:
        [
            AvrTimer.Timer0Config with
            {
                CompAInterrupt = 0x2a, CompBInterrupt = 0x2c, OvfInterrupt = 0x2e, CompPortA = PortB, CompPinA = 7,
                CompPortB = PortD, CompPinB = 0, ExternalClockPort = PortD, ExternalClockPin = 7,
            },
            AvrTimer.Timer1Config with
            {
                CaptureInterrupt = 0x20, CompAInterrupt = 0x22, CompBInterrupt = 0x24, CompCInterrupt = 0x26,
                OvfInterrupt = 0x28, OCRC = 0x8c, OCFC = 0x08, OCIEC = 0x08, CompPortA = PortB, CompPinA = 5,
                CompPortB = PortB, CompPinB = 6, CompPortC = PortB, CompPinC = 7, ExternalClockPort = PortD,
                ExternalClockPin = 6,
            },
            AvrTimer.Timer1Config with
            {
                CaptureInterrupt = 0x3e, CompAInterrupt = 0x40, CompBInterrupt = 0x42, CompCInterrupt = 0x44,
                OvfInterrupt = 0x46, TIFR = 0x38, OCRA = 0x98, OCRB = 0x9a, OCRC = 0x9c, ICR = 0x96, TCNT = 0x94,
                TCCRA = 0x90, TCCRB = 0x91, TCCRC = 0x92, TIMSK = 0x71, OCFC = 0x08, OCIEC = 0x08, CompPortA = PortC,
                CompPinA = 6, CompPortB = 0, CompPinB = 0, CompPortC = 0, CompPinC = 0, ExternalClockPort = 0,
                ExternalClockPin = 0,
            },
        ],
        PwmPins: new Dictionary<string, (int Tccra, int Mask, int Timer)>(StringComparer.Ordinal)
        {
            ["D11"] = (0x44, 0xc0, 0), // OC0A
            ["D3"] = (0x44, 0x30, 0), // OC0B
            ["D9"] = (0x80, 0xc0, 1), // OC1A
            ["D10"] = (0x80, 0x30, 1), // OC1B
            ["D5"] = (0x90, 0xc0, 3), // OC3A
        },
        // USART1: UCSR1A 0xc8 ... UDR1 0xce, vectors 26-28
        Usart: "USART1",
        UsartConfig: new AvrUsartConfig(RxCompleteInterrupt: 0x32, DataRegisterEmptyInterrupt: 0x34, TxCompleteInterrupt: 0x36,
            UCSRA: 0xc8, UCSRB: 0xc9, UCSRC: 0xca, UBRRL: 0xcc, UBRRH: 0xcd, UDR: 0xce),
        Twi: AvrTwi.TwiConfig with { TwiInterrupt = 0x48 },
        Spi: AvrSpi.SpiConfig with { SpiInterrupt = 0x30 },
        Adc: AvrAdc.AdcConfig with { AdcInterrupt = 0x3a, NumChannels = 14, MuxInputMask = 0x3f },
        // the EEPROM's EE_READY is vector 31 (word address 0x3c)
        Eeprom: AvrEeprom.EepromConfig with { EepromReadyInterrupt = 0x3c });

    /// <summary>The chip, set up for <paramref name="options"/> (see <see cref="AtmegaChip"/>).</summary>
    public Atmega32u4Chip(AtmegaOptions options, AtmegaImage image, Action<string> log)
        : base(Board, options, image, log)
    {
    }

    // An external interrupt (run.mjs's external): avr8js's INT0 with this one's EICR, bit, ISC bits and vector.
    private static AvrExternalInterrupt External(int index, int iscOffset, int eicr = 0x69) =>
        AvrIoPort.INT0 with { EICR = eicr, Index = index, IscOffset = iscOffset, Interrupt = 2 * (index + 1) };
}
