// A TMC2209's one-wire port on the Uno's one port at 115200 baud: open, current, microsteps, read back.
using ChipSharp.Components;
using ChipSharp.Hardware;

Uart.Open(0, 1, 0, 115200);
var driver = new Tmc2209(port: 0);
var opened = driver.Open();
var current = opened && driver.Current(400);
var steps = current && driver.Microsteps(16);
var stall = driver.StallGuard;
var time = driver.StepTime;
var read = driver.Read(0x6c, out var chop);
Console.WriteLine($"tmc open {opened} current {current} steps {steps} stall {stall} time {time} read {read} chop {(int)(chop >> 24)}");
