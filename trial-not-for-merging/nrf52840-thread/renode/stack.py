# the most of the stack used so far: the RAM starts as zeros, so from the variables' end up, the first word that is not zero
def mc_stack_used():
    bus = self.Machine.SystemBus
    data = bus.ReadBytes(0x20008000, 0x38000)
    for i in range(0, len(data)):
        if data[i] != 0:
            print("stack used: %d bytes" % (0x38000 - i))
            return
    print("stack never used")
