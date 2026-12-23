# The Renode side of the ARMv7-M core differential (README.md): run inside Renode 1.17.1's monitor by
# `python "execfile('<this file>')"`. It reads the cases file that the environment variable ARMV7M_CASES names, runs
# each case for the CPU ARMV7M_CPU names on Renode's own CPU, stepped one instruction at a time with cpu.Step, and writes
# the state after every step to the file ARMV7M_TRACE names, in the format the C# runner writes (cs/CoreRun.cs).
# Each case gets a machine of its own, made from <cpu>.repl in the folder ARMV7M_SCRIPTS names: one machine at a time
# (a second machine's time does not advance while its CPU is stepped), and none left from an earlier case (Renode
# 1.17.1 can crash in a case that runs after another on the same machine, even after a reset). ARMV7M_SKIP skips that
# many of the CPU's first cases: the C# runner starts Renode again after the case where one of its models threw, which
# ends Renode. IronPython 2.7.
import clr
from System import Convert, Environment
from System.Reflection import BindingFlags
from Antmicro.Renode.Core import EmulationManager
from Antmicro.Renode.Peripherals.CPU import RegisterValue

emulation = EmulationManager.Instance.CurrentEmulation
casesPath = Environment.GetEnvironmentVariable("ARMV7M_CASES")
tracePath = Environment.GetEnvironmentVariable("ARMV7M_TRACE")
cpuType = Environment.GetEnvironmentVariable("ARMV7M_CPU")
scripts = Environment.GetEnvironmentVariable("ARMV7M_SCRIPTS")

# CortexMRegisters' numbers in Renode 1.17.1 (CortexMRegisters.cs)
CONTROL = 18
BASEPRI = 19
FPCCR = 23
FPCAR = 24
XPSR = 25
PRIMASK = 28
FAULTMASK = 30
FPSCR = 74
S0 = 75
MSP = 107
PSP = 108
PRIVATE = BindingFlags.NonPublic | BindingFlags.Instance


def hexs(value):
    return "%x" % (value & 0xffffffff)


class Case(object):
    def __init__(self, name, cpu):
        self.name = name
        self.cpu = cpu
        self.memory = []
        self.registers = []
        self.events = {}
        self.steps = 0
        self.range = None
        self.hashes = []


def read_cases(path):
    cases = []
    case = None
    for line in open(path):
        words = line.split()
        if not words or words[0].startswith("#"):
            continue
        kind = words[0]
        if kind == "case":
            case = Case(words[1], words[2])
        elif kind == "mem":
            case.memory.append((int(words[1], 16), words[2]))
        elif kind == "reg":
            case.registers.append((words[1], int(words[2], 16)))
        elif kind == "irq":
            case.events.setdefault(int(words[1]), []).append((int(words[2]), int(words[3]) != 0))
        elif kind == "range":
            case.range = (int(words[1], 16), int(words[2], 16))
        elif kind == "hash":
            case.hashes.append((int(words[1], 16), int(words[2], 16)))
        elif kind == "steps":
            case.steps = int(words[1])
        elif kind == "end":
            cases.append(case)
            case = None
    return cases


def fnv(data):
    h = 0x811c9dc5
    for b in data:
        h = ((h ^ (b & 0xff)) * 0x01000193) & 0xffffffff
    return h


class Machine(object):
    def __init__(self, name):
        if emulation.TryGetMachine(name)[0]:
            monitor.Parse('mach rem "' + name + '"')
        monitor.Parse('mach create "' + name + '"')
        monitor.Parse('machine LoadPlatformDescription @' + scripts + '/' + cpuType + '.repl')
        self.machine = emulation[name]
        self.cpu = self.machine["sysbus.cpu"]
        self.nvic = self.machine["sysbus.nvic"]
        self.bus = self.machine["sysbus"]
        self.fpu = cpuType == "cortex-m4f"
        self.active = self.nvic.GetType().GetField("activeIRQs", PRIVATE)
        self.pending = self.nvic.GetType().GetField("pendingIRQs", PRIVATE)
        self.masked = self.nvic.GetType().GetField("maskedInterruptPresent", PRIVATE)

    def reg(self, number):
        return self.cpu.GetRegister(number).RawValue

    def set(self, number, value):
        self.cpu.SetRegister(number, RegisterValue.Create(value, 32))

    def copy(self, field):
        # an NVIC collection, copied; Renode's timer thread can change it meanwhile (SysTick), so again if it did
        for attempt in range(100):
            try:
                return list(field.GetValue(self.nvic))
            except SystemError:
                pass
        return list(field.GetValue(self.nvic))

    def state(self, step, start, startCount):
        words = ["S", str(step)]
        for i in range(16):
            words.append(hexs(self.reg(i)))
        words.append("x=" + hexs(self.reg(XPSR)))
        words.append("pm=" + hexs(self.reg(PRIMASK)))
        words.append("bp=" + hexs(self.reg(BASEPRI)))
        words.append("fm=" + hexs(self.reg(FAULTMASK)))
        words.append("ct=" + hexs(self.reg(CONTROL)))
        words.append("msp=" + hexs(self.reg(MSP)))
        words.append("psp=" + hexs(self.reg(PSP)))
        if self.fpu:
            words.append("fp=" + hexs(self.reg(FPSCR)))
            words.append("s=" + ",".join([hexs(self.reg(S0 + i)) for i in range(32)]))
            words.append("fpccr=" + hexs(self.reg(FPCCR)))
            words.append("fpcar=" + hexs(self.reg(FPCAR)))
        words.append("t=" + str(self.machine.ElapsedVirtualTime.TimeElapsed.Ticks - start))
        words.append("n=" + str(self.cpu.ExecutedInstructions - startCount))
        words.append("a=" + ",".join([str(i) for i in reversed(self.copy(self.active))]))
        words.append("p=" + ",".join([str(i) for i in self.copy(self.pending)]))
        words.append("irq=" + ("1" if self.nvic.IRQ.IsSet else "0"))
        words.append("wk=" + ("1" if self.masked.GetValue(self.nvic) else "0"))
        words.append("cfsr=" + hexs(self.cpu.FaultStatus))
        words.append("hfsr=" + hexs(self.bus.ReadDoubleWord(0xE000ED2C)))
        words.append("shcsr=" + hexs(self.bus.ReadDoubleWord(0xE000ED24)))
        return " ".join(words)

    def run(self, case, out):
        for (address, data) in case.memory:
            self.bus.WriteBytes(Convert.FromHexString(data), address)
        # VTOR first, then the PC through CortexM's PC property (which marks it set, so that Renode does not take PC
        # and SP from the vector table when the CPU starts, and sets the Thumb bit), then the rest
        for (name, value) in case.registers:
            if name == "vtor":
                self.cpu.VectorTableOffset = value
        for (name, value) in case.registers:
            if name == "pc":
                self.cpu.PC = RegisterValue.Create(value, 32)
        for (name, value) in case.registers:
            if name in ("vtor", "pc"):
                continue
            elif name == "xpsr":
                self.set(XPSR, value)
            elif name == "fpscr":
                self.set(FPSCR, value)
            elif name == "msp":
                self.set(MSP, value)
            elif name == "psp":
                self.set(PSP, value)
            elif name.startswith("s") and name != "sp":
                self.set(S0 + int(name[1:]), value)
            else:
                index = {"sp": 13, "lr": 14}.get(name)
                if index is None:
                    index = int(name[1:])
                self.set(index, value)
        start = self.machine.ElapsedVirtualTime.TimeElapsed.Ticks
        startCount = self.cpu.ExecutedInstructions
        out.write("CASE " + case.name + "\n")
        out.write(self.state(0, start, startCount) + "\n")
        for step in range(1, case.steps + 1):
            for (line, level) in case.events.get(step, []):
                self.nvic.OnGPIO(line, level)
            if case.range is not None:
                pc = self.reg(15)
                if pc < case.range[0] or pc >= case.range[1]:
                    self.set(15, case.range[0])
                    out.write("R " + hexs(case.range[0]) + "\n")
            before = self.machine.ElapsedVirtualTime.TimeElapsed.Ticks
            self.cpu.Step(1)
            if self.machine.ElapsedVirtualTime.TimeElapsed.Ticks - before > 10000:
                # Renode's CPU aborted (the log says why) and stopped the machine, whose time jumped to the end of the
                # quantum (a step is 10 ns otherwise): the case ends here
                out.write("X Renode aborted\n")
                return
            out.write(self.state(step, start, startCount) + "\n")
        for (address, length) in case.hashes:
            out.write("M " + hexs(address) + " " + hexs(fnv(self.bus.ReadBytes(address, length))) + "\n")


out = open(tracePath, "w")
try:
    skip = int(Environment.GetEnvironmentVariable("ARMV7M_SKIP") or "0")
    for case in read_cases(casesPath):
        if case.cpu == cpuType:
            if skip > 0:
                skip -= 1
                continue
            Machine("m").run(case, out)
            out.flush()
    out.write("END\n")
except Exception as error:
    import traceback
    out.write("ERROR " + str(error).replace("\n", " ") + "\n" + traceback.format_exc() + "\n")
out.close()
