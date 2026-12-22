namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATmega328P of the Arduino Uno and Nano (and the chip on its own: atmega328p-bare-16mhz, atmega328p-bare at
/// --clock 8000000), as tools/avr-sim/run.mjs runs it: 32 KB of flash, 2 KB of RAM (data addresses 0x100-0x8ff), ports
/// B, C and D named as on the Uno's headers (D0-D13, A0-A5; PB6, PB7 and PC6 by port), timers 0, 1 and 2, USART0, the
/// TWI, the SPI controller and the ADC (A0-A7, the Nano's A6 and A7 in no port), on avr8js's configurations.
/// </summary>
public sealed class Atmega328pChip : AtmegaChip
{
    /// <summary>run.mjs's tables for the ATmega328P.</summary>
    public static AtmegaBoard Board { get; } = new(
        Name: "ATmega328P",
        Command: "atmega328p",
        U4: false,
        SramBytes: 2 * 1024,
        Ports:
        [
            ('B', AvrIoPort.PortBConfig, ["D8", "D9", "D10", "D11", "D12", "D13", "PB6", "PB7"]),
            ('C', AvrIoPort.PortCConfig, ["A0", "A1", "A2", "A3", "A4", "A5", "PC6", null]),
            ('D', AvrIoPort.PortDConfig, ["D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7"]),
        ],
        Timers: [AvrTimer.Timer0Config, AvrTimer.Timer1Config, AvrTimer.Timer2Config],
        PwmPins: new Dictionary<string, (int Tccra, int Mask, int Timer)>(StringComparer.Ordinal)
        {
            ["D6"] = (0x44, 0xc0, 0), // OC0A
            ["D5"] = (0x44, 0x30, 0), // OC0B
            ["D9"] = (0x80, 0xc0, 1), // OC1A
            ["D10"] = (0x80, 0x30, 1), // OC1B
            ["D11"] = (0xb0, 0xc0, 2), // OC2A
            ["D3"] = (0xb0, 0x30, 2), // OC2B
        },
        Usart: "USART0",
        UsartConfig: AvrUsart.Usart0Config,
        Twi: AvrTwi.TwiConfig,
        Spi: AvrSpi.SpiConfig,
        Adc: AvrAdc.AdcConfig,
        Eeprom: AvrEeprom.EepromConfig);

    /// <summary>The chip, set up for <paramref name="options"/> (see <see cref="AtmegaChip"/>).</summary>
    public Atmega328pChip(AtmegaOptions options, AtmegaImage image, Action<string> log)
        : base(Board, options, image, log)
    {
    }
}
