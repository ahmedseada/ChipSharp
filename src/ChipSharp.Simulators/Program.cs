// chipsim: runs an image on a simulated chip: the Padauk chips, the STM8S103, the ESP32s, the CH32V003 (see
// Simulation.Usage), the ATmega328P and ATmega32U4 as tools/avr-sim/run.mjs runs them (see Avr.AtmegaRun.Usage), and
// the ATtiny85 as run.mjs --chip attiny85 runs it (see Avr.Attiny85Run.Usage).
return ChipSharp.Simulators.Simulation.Command(args, Console.Out, Console.Error);
