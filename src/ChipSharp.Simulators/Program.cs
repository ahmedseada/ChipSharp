// chipsim: runs an image on a simulated chip: the Padauk chips, the STM8S103, the ESP32s, the CH32V003 (see
// Simulation.Usage), the ATmega328P and ATmega32U4 as tools/avr-sim/run.mjs runs them (see Avr.AtmegaRun.Usage), the
// ATtiny85 as run.mjs --chip attiny85 runs it (see Avr.Attiny85Run.Usage), and the RP2040, the RP2350 and two chips
// wired together as tools/rp2040-sim's and tools/rp2350-sim's run.mjs and two-chips.mjs run them (Rp2/).
return ChipSharp.Simulators.Simulation.Command(args, Console.Out, Console.Error);
