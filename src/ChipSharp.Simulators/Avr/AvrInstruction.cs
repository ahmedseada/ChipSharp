// The MIT License (MIT)
//
// Copyright (c) 2019-2025 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/cpu/instruction.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#: the arithmetic is on ints, as
// JavaScript's bit operators work on 32-bit ints, and a value stored in the data space keeps its low 8 bits, as the
// Uint8Array keeps them; dataView's 16-bit reads and writes are little-endian byte pairs of Data; progBytes is
// AvrCpu.ProgByte. Where avr8js reads past the end of a typed array it gets undefined, which a store, or a |, & or ^,
// turns into 0, and a typed array drops a write past its end: here such a read gives 0 and such a write is dropped,
// and a PC outside the program memory runs no instruction, as an undefined opcode matches none. ELPM Z+'s RAMPZ wrap
// is x % 0 on a chip of less than 64 KB, NaN in JavaScript, stored as 0: here 0. Not the same: a RET or RETI that
// pops its return address from outside the data space makes avr8js's PC NaN; here those bytes read as 0. The decode
// order, the arithmetic, the flags (avr8js's quirks among them) and the cycle counts are avr8js's, so that a program
// runs cycle for cycle as it does in tools/avr-sim.

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The AVR instruction set, as avr8js's avrInstruction runs it. Instruction timing is the ATmega328P's (the Instruction
/// Set Summary at the end of its datasheet); reference: Microchip's AVR Instruction Set Manual (Atmel-0856).
/// </summary>
public static class AvrInstruction
{
    private static bool IsTwoWordInstruction(int opcode) =>
        // LDS
        (opcode & 0xfe0f) == 0x9000 ||
        // STS
        (opcode & 0xfe0f) == 0x9200 ||
        // CALL
        (opcode & 0xfe0e) == 0x940e ||
        // JMP
        (opcode & 0xfe0e) == 0x940c;

    /// <summary>
    /// Runs the instruction at <see cref="AvrCpu.Pc"/>: its effect on the registers, the data space and the flags, the
    /// PC moved past it (or to where it jumps) and its clock cycles added to <see cref="AvrCpu.Cycles"/>. The caller
    /// then calls <see cref="AvrCpu.Tick"/>, as avr8js's loop does.
    /// </summary>
    public static void Execute(AvrCpu cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        var data = cpu.Data;
        if ((uint)cpu.Pc >= (uint)cpu.ProgMem.Length)
        {
            // outside the program memory avr8js's opcode is undefined, which matches no instruction
            cpu.Pc = (cpu.Pc + 1) % cpu.ProgMem.Length;
            cpu.Cycles++;
            return;
        }

        int opcode = cpu.ProgMem[cpu.Pc];

        if ((opcode & 0xfc00) == 0x1c00)
        {
            // ADC, 0001 11rd dddd rrrr
            int d = data[(opcode & 0x1f0) >> 4];
            int r = data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int sum = d + r + (data[95] & 1);
            int R = sum & 255;
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xc0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((R ^ r) & (d ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (sum & 256) != 0 ? 1 : 0;
            // H from bit 0, as avr8js has it (the AVR takes it from bit 3); so in ADD, CP, CPC, CPI, NEG, SBC, SBCI,
            // SBIW, SUB and SUBI
            sreg |= (1 & ((d & r) | (r & ~R) | (~R & d))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfc00) == 0xc00)
        {
            // ADD, 0000 11rd dddd rrrr
            int d = data[(opcode & 0x1f0) >> 4];
            int r = data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int R = (d + r) & 255;
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xc0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((R ^ r) & (R ^ d) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= ((d + r) & 256) != 0 ? 1 : 0;
            sreg |= (1 & ((d & r) | (r & ~R) | (~R & d))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xff00) == 0x9600)
        {
            // ADIW, 1001 0110 KKdd KKKK
            int addr = 2 * ((opcode & 0x30) >> 4) + 24;
            int value = Get16(data, addr);
            int R = (value + ((opcode & 0xf) | ((opcode & 0xc0) >> 2))) & 0xffff;
            Set16(data, addr, R);
            int sreg = data[95] & 0xe0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (0x8000 & R) != 0 ? 4 : 0;
            sreg |= (~value & R & 0x8000) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (~R & value & 0x8000) != 0 ? 1 : 0;
            data[95] = (byte)sreg;
            cpu.Cycles++;
        }
        else if ((opcode & 0xfc00) == 0x2000)
        {
            // AND, 0010 00rd dddd rrrr
            int R = data[(opcode & 0x1f0) >> 4] & data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xe1;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xf000) == 0x7000)
        {
            // ANDI, 0111 KKKK dddd KKKK
            int R = data[((opcode & 0xf0) >> 4) + 16] & ((opcode & 0xf) | ((opcode & 0xf00) >> 4));
            data[((opcode & 0xf0) >> 4) + 16] = (byte)R;
            int sreg = data[95] & 0xe1;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfe0f) == 0x9405)
        {
            // ASR, 1001 010d dddd 0101
            int value = data[(opcode & 0x1f0) >> 4];
            int R = (value >>> 1) | (128 & value);
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xe0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= value & 1;
            sreg |= (((sreg >> 2) & 1) ^ (sreg & 1)) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xff8f) == 0x9488)
        {
            // BCLR, 1001 0100 1sss 1000
            data[95] &= (byte)~(1 << ((opcode & 0x70) >> 4));
        }
        else if ((opcode & 0xfe08) == 0xf800)
        {
            // BLD, 1111 100d dddd 0bbb
            int b = opcode & 7;
            int d = (opcode & 0x1f0) >> 4;
            data[d] = (byte)((~(1 << b) & data[d]) | (((data[95] >> 6) & 1) << b));
        }
        else if ((opcode & 0xfc00) == 0xf400)
        {
            // BRBC, 1111 01kk kkkk ksss
            if ((data[95] & (1 << (opcode & 7))) == 0)
            {
                cpu.Pc = cpu.Pc + (((opcode & 0x1f8) >> 3) - ((opcode & 0x200) != 0 ? 0x40 : 0));
                cpu.Cycles++;
            }
        }
        else if ((opcode & 0xfc00) == 0xf000)
        {
            // BRBS, 1111 00kk kkkk ksss
            if ((data[95] & (1 << (opcode & 7))) != 0)
            {
                cpu.Pc = cpu.Pc + (((opcode & 0x1f8) >> 3) - ((opcode & 0x200) != 0 ? 0x40 : 0));
                cpu.Cycles++;
            }
        }
        else if ((opcode & 0xff8f) == 0x9408)
        {
            // BSET, 1001 0100 0sss 1000
            data[95] |= (byte)(1 << ((opcode & 0x70) >> 4));
        }
        else if ((opcode & 0xfe08) == 0xfa00)
        {
            // BST, 1111 101d dddd 0bbb
            int d = data[(opcode & 0x1f0) >> 4];
            int b = opcode & 7;
            data[95] = (byte)((data[95] & 0xbf) | (((d >> b) & 1) != 0 ? 0x40 : 0));
        }
        else if ((opcode & 0xfe0e) == 0x940e)
        {
            // CALL, 1001 010k kkkk 111k kkkk kkkk kkkk kkkk
            int k = Math.Max(0, NextWord(cpu)) | ((opcode & 1) << 16) | ((opcode & 0x1f0) << 13);
            int ret = cpu.Pc + 2;
            int sp = Get16(data, 93);
            bool pc22Bits = cpu.Pc22Bits;
            Store(data, sp, 255 & ret);
            Store(data, sp - 1, (ret >> 8) & 255);
            if (pc22Bits)
            {
                Store(data, sp - 2, (ret >> 16) & 255);
            }

            Set16(data, 93, sp - (pc22Bits ? 3 : 2));
            cpu.Pc = k - 1;
            cpu.Cycles += pc22Bits ? 4 : 3;
        }
        else if ((opcode & 0xff00) == 0x9800)
        {
            // CBI, 1001 1000 AAAA Abbb
            int A = opcode & 0xf8;
            int b = opcode & 7;
            int R = cpu.ReadData((A >> 3) + 32);
            int mask = 1 << b;
            cpu.WriteData((A >> 3) + 32, (byte)(R & ~mask), (byte)mask);
        }
        else if ((opcode & 0xfe0f) == 0x9400)
        {
            // COM, 1001 010d dddd 0000
            int d = (opcode & 0x1f0) >> 4;
            int R = 255 - data[d];
            data[d] = (byte)R;
            int sreg = (data[95] & 0xe1) | 1;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfc00) == 0x1400)
        {
            // CP, 0001 01rd dddd rrrr
            int val1 = data[(opcode & 0x1f0) >> 4];
            int val2 = data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int R = val1 - val2;
            int sreg = data[95] & 0xc0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= val2 > val1 ? 1 : 0;
            sreg |= (1 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfc00) == 0x400)
        {
            // CPC, 0000 01rd dddd rrrr
            int arg1 = data[(opcode & 0x1f0) >> 4];
            int arg2 = data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int sreg = data[95];
            int r = arg1 - arg2 - (sreg & 1);
            // r is -256 when the byte is 0 (0 - 255 - 1): Z is then cleared, as avr8js has it; so in SBC and SBCI
            sreg = (sreg & 0xc0) | (r == 0 && ((sreg >> 1) & 1) != 0 ? 2 : 0) | (arg2 + (sreg & 1) > arg1 ? 1 : 0);
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= ((arg1 ^ arg2) & (arg1 ^ r) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (1 & ((~arg1 & arg2) | (arg2 & r) | (r & ~arg1))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xf000) == 0x3000)
        {
            // CPI, 0011 KKKK dddd KKKK
            int arg1 = data[((opcode & 0xf0) >> 4) + 16];
            int arg2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
            int r = arg1 - arg2;
            int sreg = data[95] & 0xc0;
            sreg |= r != 0 ? 0 : 2;
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= ((arg1 ^ arg2) & (arg1 ^ r) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= arg2 > arg1 ? 1 : 0;
            sreg |= (1 & ((~arg1 & arg2) | (arg2 & r) | (r & ~arg1))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfc00) == 0x1000)
        {
            // CPSE, 0001 00rd dddd rrrr
            if (data[(opcode & 0x1f0) >> 4] == data[(opcode & 0xf) | ((opcode & 0x200) >> 5)])
            {
                int nextOpcode = NextWord(cpu);
                int skipSize = IsTwoWordInstruction(nextOpcode) ? 2 : 1;
                cpu.Pc += skipSize;
                cpu.Cycles += skipSize;
            }
        }
        else if ((opcode & 0xfe0f) == 0x940a)
        {
            // DEC, 1001 010d dddd 1010
            int value = data[(opcode & 0x1f0) >> 4];
            int R = value - 1;
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xe1;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= 128 == value ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if (opcode == 0x9519)
        {
            // EICALL, 1001 0101 0001 1001
            int retAddr = cpu.Pc + 1;
            int sp = Get16(data, 93);
            int eind = data[0x5c];
            Store(data, sp, retAddr & 255);
            Store(data, sp - 1, (retAddr >> 8) & 255);
            Store(data, sp - 2, (retAddr >> 16) & 255);
            Set16(data, 93, sp - 3);
            cpu.Pc = ((eind << 16) | Get16(data, 30)) - 1;
            cpu.Cycles += 3;
        }
        else if (opcode == 0x9419)
        {
            // EIJMP, 1001 0100 0001 1001
            int eind = data[0x5c];
            cpu.Pc = ((eind << 16) | Get16(data, 30)) - 1;
            cpu.Cycles++;
        }
        else if (opcode == 0x95d8)
        {
            // ELPM, 1001 0101 1101 1000
            int rampz = data[0x5b];
            data[0] = ProgByte(cpu, (rampz << 16) | Get16(data, 30));
            cpu.Cycles += 2;
        }
        else if ((opcode & 0xfe0f) == 0x9006)
        {
            // ELPM(REG), 1001 000d dddd 0110
            int rampz = data[0x5b];
            data[(opcode & 0x1f0) >> 4] = ProgByte(cpu, (rampz << 16) | Get16(data, 30));
            cpu.Cycles += 2;
        }
        else if ((opcode & 0xfe0f) == 0x9007)
        {
            // ELPM(INC), 1001 000d dddd 0111
            int rampz = data[0x5b];
            int i = Get16(data, 30);
            data[(opcode & 0x1f0) >> 4] = ProgByte(cpu, (rampz << 16) | i);
            Set16(data, 30, i + 1);
            if (i == 0xffff)
            {
                // under 64 KB of program memory avr8js divides by 0 here (NaN, stored as 0)
                int banks = cpu.ProgBytesLength >> 16;
                data[0x5b] = banks == 0 ? (byte)0 : (byte)((rampz + 1) % banks);
            }

            cpu.Cycles += 2;
        }
        else if ((opcode & 0xfc00) == 0x2400)
        {
            // EOR, 0010 01rd dddd rrrr
            int R = data[(opcode & 0x1f0) >> 4] ^ data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xe1;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xff88) == 0x308)
        {
            // FMUL, 0000 0011 0ddd 1rrr
            int v1 = data[((opcode & 0x70) >> 4) + 16];
            int v2 = data[(opcode & 7) + 16];
            int R = (v1 * v2) << 1;
            Set16(data, 0, R);
            data[95] = (byte)((data[95] & 0xfc) | ((0xffff & R) != 0 ? 0 : 2) | (((v1 * v2) & 0x8000) != 0 ? 1 : 0));
            cpu.Cycles++;
        }
        else if ((opcode & 0xff88) == 0x380)
        {
            // FMULS, 0000 0011 1ddd 0rrr
            int v1 = (sbyte)data[((opcode & 0x70) >> 4) + 16];
            int v2 = (sbyte)data[(opcode & 7) + 16];
            int R = (v1 * v2) << 1;
            Set16(data, 0, R);
            data[95] = (byte)((data[95] & 0xfc) | ((0xffff & R) != 0 ? 0 : 2) | (((v1 * v2) & 0x8000) != 0 ? 1 : 0));
            cpu.Cycles++;
        }
        else if ((opcode & 0xff88) == 0x388)
        {
            // FMULSU, 0000 0011 1ddd 1rrr
            int v1 = (sbyte)data[((opcode & 0x70) >> 4) + 16];
            int v2 = data[(opcode & 7) + 16];
            int R = (v1 * v2) << 1;
            Set16(data, 0, R);
            // Z set when the product is not 0, as avr8js has it
            data[95] = (byte)((data[95] & 0xfc) | ((0xffff & R) != 0 ? 2 : 0) | (((v1 * v2) & 0x8000) != 0 ? 1 : 0));
            cpu.Cycles++;
        }
        else if (opcode == 0x9509)
        {
            // ICALL, 1001 0101 0000 1001
            int retAddr = cpu.Pc + 1;
            int sp = Get16(data, 93);
            bool pc22Bits = cpu.Pc22Bits;
            Store(data, sp, retAddr & 255);
            Store(data, sp - 1, (retAddr >> 8) & 255);
            if (pc22Bits)
            {
                Store(data, sp - 2, (retAddr >> 16) & 255);
            }

            Set16(data, 93, sp - (pc22Bits ? 3 : 2));
            cpu.Pc = Get16(data, 30) - 1;
            cpu.Cycles += pc22Bits ? 3 : 2;
        }
        else if (opcode == 0x9409)
        {
            // IJMP, 1001 0100 0000 1001
            cpu.Pc = Get16(data, 30) - 1;
            cpu.Cycles++;
        }
        else if ((opcode & 0xf800) == 0xb000)
        {
            // IN, 1011 0AAd dddd AAAA
            byte i = cpu.ReadData(((opcode & 0xf) | ((opcode & 0x600) >> 5)) + 32);
            data[(opcode & 0x1f0) >> 4] = i;
        }
        else if ((opcode & 0xfe0f) == 0x9403)
        {
            // INC, 1001 010d dddd 0011
            int d = data[(opcode & 0x1f0) >> 4];
            int r = (d + 1) & 255;
            data[(opcode & 0x1f0) >> 4] = (byte)r;
            int sreg = data[95] & 0xe1;
            sreg |= r != 0 ? 0 : 2;
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= 127 == d ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfe0e) == 0x940c)
        {
            // JMP, 1001 010k kkkk 110k kkkk kkkk kkkk kkkk
            cpu.Pc = (Math.Max(0, NextWord(cpu)) | ((opcode & 1) << 16) | ((opcode & 0x1f0) << 13)) - 1;
            cpu.Cycles += 2;
        }
        else if ((opcode & 0xfe0f) == 0x9206)
        {
            // LAC, 1001 001r rrrr 0110
            int r = (opcode & 0x1f0) >> 4;
            int clear = data[r];
            int value = ReadData(cpu, Get16(data, 30));
            WriteData(cpu, Get16(data, 30), value & (255 - clear));
            data[r] = (byte)value;
        }
        else if ((opcode & 0xfe0f) == 0x9205)
        {
            // LAS, 1001 001r rrrr 0101
            int r = (opcode & 0x1f0) >> 4;
            int set = data[r];
            int value = ReadData(cpu, Get16(data, 30));
            WriteData(cpu, Get16(data, 30), value | set);
            data[r] = (byte)value;
        }
        else if ((opcode & 0xfe0f) == 0x9207)
        {
            // LAT, 1001 001r rrrr 0111
            int r = data[(opcode & 0x1f0) >> 4];
            int R = ReadData(cpu, Get16(data, 30));
            WriteData(cpu, Get16(data, 30), r ^ R);
            data[(opcode & 0x1f0) >> 4] = (byte)R;
        }
        else if ((opcode & 0xf000) == 0xe000)
        {
            // LDI, 1110 KKKK dddd KKKK
            data[((opcode & 0xf0) >> 4) + 16] = (byte)((opcode & 0xf) | ((opcode & 0xf00) >> 4));
        }
        else if ((opcode & 0xfe0f) == 0x9000)
        {
            // LDS, 1001 000d dddd 0000 kkkk kkkk kkkk kkkk
            cpu.Cycles++;
            byte value = ReadData(cpu, NextWord(cpu));
            data[(opcode & 0x1f0) >> 4] = value;
            cpu.Pc++;
        }
        else if ((opcode & 0xfe0f) == 0x900c)
        {
            // LDX, 1001 000d dddd 1100
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, Get16(data, 26));
        }
        else if ((opcode & 0xfe0f) == 0x900d)
        {
            // LDX(INC), 1001 000d dddd 1101
            int x = Get16(data, 26);
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, x);
            Set16(data, 26, x + 1);
        }
        else if ((opcode & 0xfe0f) == 0x900e)
        {
            // LDX(DEC), 1001 000d dddd 1110
            int x = Get16(data, 26) - 1;
            Set16(data, 26, x);
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, x);
        }
        else if ((opcode & 0xfe0f) == 0x8008)
        {
            // LDY, 1000 000d dddd 1000
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, Get16(data, 28));
        }
        else if ((opcode & 0xfe0f) == 0x9009)
        {
            // LDY(INC), 1001 000d dddd 1001
            int y = Get16(data, 28);
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, y);
            Set16(data, 28, y + 1);
        }
        else if ((opcode & 0xfe0f) == 0x900a)
        {
            // LDY(DEC), 1001 000d dddd 1010
            int y = Get16(data, 28) - 1;
            Set16(data, 28, y);
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, y);
        }
        else if ((opcode & 0xd208) == 0x8008 &&
                 ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
        {
            // LDDY, 10q0 qq0d dddd 1qqq
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu,
                Get16(data, 28) + ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)));
        }
        else if ((opcode & 0xfe0f) == 0x8000)
        {
            // LDZ, 1000 000d dddd 0000
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, Get16(data, 30));
        }
        else if ((opcode & 0xfe0f) == 0x9001)
        {
            // LDZ(INC), 1001 000d dddd 0001
            int z = Get16(data, 30);
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, z);
            Set16(data, 30, z + 1);
        }
        else if ((opcode & 0xfe0f) == 0x9002)
        {
            // LDZ(DEC), 1001 000d dddd 0010
            int z = Get16(data, 30) - 1;
            Set16(data, 30, z);
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu, z);
        }
        else if ((opcode & 0xd208) == 0x8000 &&
                 ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
        {
            // LDDZ, 10q0 qq0d dddd 0qqq
            cpu.Cycles++;
            data[(opcode & 0x1f0) >> 4] = ReadData(cpu,
                Get16(data, 30) + ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)));
        }
        else if (opcode == 0x95c8)
        {
            // LPM, 1001 0101 1100 1000
            data[0] = ProgByte(cpu, Get16(data, 30));
            cpu.Cycles += 2;
        }
        else if ((opcode & 0xfe0f) == 0x9004)
        {
            // LPM(REG), 1001 000d dddd 0100
            data[(opcode & 0x1f0) >> 4] = ProgByte(cpu, Get16(data, 30));
            cpu.Cycles += 2;
        }
        else if ((opcode & 0xfe0f) == 0x9005)
        {
            // LPM(INC), 1001 000d dddd 0101
            int i = Get16(data, 30);
            data[(opcode & 0x1f0) >> 4] = ProgByte(cpu, i);
            Set16(data, 30, i + 1);
            cpu.Cycles += 2;
        }
        else if ((opcode & 0xfe0f) == 0x9406)
        {
            // LSR, 1001 010d dddd 0110
            int value = data[(opcode & 0x1f0) >> 4];
            int R = value >>> 1;
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xe0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= value & 1;
            sreg |= (((sreg >> 2) & 1) ^ (sreg & 1)) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfc00) == 0x2c00)
        {
            // MOV, 0010 11rd dddd rrrr
            data[(opcode & 0x1f0) >> 4] = data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
        }
        else if ((opcode & 0xff00) == 0x100)
        {
            // MOVW, 0000 0001 dddd rrrr
            int r2 = 2 * (opcode & 0xf);
            int d2 = 2 * ((opcode & 0xf0) >> 4);
            data[d2] = data[r2];
            data[d2 + 1] = data[r2 + 1];
        }
        else if ((opcode & 0xfc00) == 0x9c00)
        {
            // MUL, 1001 11rd dddd rrrr
            int R = data[(opcode & 0x1f0) >> 4] * data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            Set16(data, 0, R);
            data[95] = (byte)((data[95] & 0xfc) | ((0xffff & R) != 0 ? 0 : 2) | ((0x8000 & R) != 0 ? 1 : 0));
            cpu.Cycles++;
        }
        else if ((opcode & 0xff00) == 0x200)
        {
            // MULS, 0000 0010 dddd rrrr
            int R = (sbyte)data[((opcode & 0xf0) >> 4) + 16] * (sbyte)data[(opcode & 0xf) + 16];
            Set16(data, 0, R);
            data[95] = (byte)((data[95] & 0xfc) | ((0xffff & R) != 0 ? 0 : 2) | ((0x8000 & R) != 0 ? 1 : 0));
            cpu.Cycles++;
        }
        else if ((opcode & 0xff88) == 0x300)
        {
            // MULSU, 0000 0011 0ddd 0rrr
            int R = (sbyte)data[((opcode & 0x70) >> 4) + 16] * data[(opcode & 7) + 16];
            Set16(data, 0, R);
            data[95] = (byte)((data[95] & 0xfc) | ((0xffff & R) != 0 ? 0 : 2) | ((0x8000 & R) != 0 ? 1 : 0));
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x9401)
        {
            // NEG, 1001 010d dddd 0001
            int d = (opcode & 0x1f0) >> 4;
            int value = data[d];
            int R = 0 - value;
            data[d] = (byte)R;
            int sreg = data[95] & 0xc0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            // R is never 128 (it is 0 or less), so V stays clear, as avr8js has it
            sreg |= 128 == R ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= R != 0 ? 1 : 0;
            sreg |= (1 & (R | value)) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if (opcode == 0)
        {
            // NOP, 0000 0000 0000 0000
        }
        else if ((opcode & 0xfc00) == 0x2800)
        {
            // OR, 0010 10rd dddd rrrr
            int R = data[(opcode & 0x1f0) >> 4] | data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xe1;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xf000) == 0x6000)
        {
            // SBR, 0110 KKKK dddd KKKK
            int R = data[((opcode & 0xf0) >> 4) + 16] | ((opcode & 0xf) | ((opcode & 0xf00) >> 4));
            data[((opcode & 0xf0) >> 4) + 16] = (byte)R;
            int sreg = data[95] & 0xe1;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xf800) == 0xb800)
        {
            // OUT, 1011 1AAr rrrr AAAA
            cpu.WriteData(((opcode & 0xf) | ((opcode & 0x600) >> 5)) + 32, data[(opcode & 0x1f0) >> 4]);
        }
        else if ((opcode & 0xfe0f) == 0x900f)
        {
            // POP, 1001 000d dddd 1111
            int value = Get16(data, 93) + 1;
            Set16(data, 93, value);
            data[(opcode & 0x1f0) >> 4] = Load(data, value);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x920f)
        {
            // PUSH, 1001 001d dddd 1111
            int value = Get16(data, 93);
            Store(data, value, data[(opcode & 0x1f0) >> 4]);
            Set16(data, 93, value - 1);
            cpu.Cycles++;
        }
        else if ((opcode & 0xf000) == 0xd000)
        {
            // RCALL, 1101 kkkk kkkk kkkk
            int k = (opcode & 0x7ff) - ((opcode & 0x800) != 0 ? 0x800 : 0);
            int retAddr = cpu.Pc + 1;
            int sp = Get16(data, 93);
            bool pc22Bits = cpu.Pc22Bits;
            Store(data, sp, 255 & retAddr);
            Store(data, sp - 1, (retAddr >> 8) & 255);
            if (pc22Bits)
            {
                Store(data, sp - 2, (retAddr >> 16) & 255);
            }

            Set16(data, 93, sp - (pc22Bits ? 3 : 2));
            cpu.Pc += k;
            cpu.Cycles += pc22Bits ? 3 : 2;
        }
        else if (opcode == 0x9508)
        {
            // RET, 1001 0101 0000 1000
            bool pc22Bits = cpu.Pc22Bits;
            int i = Get16(data, 93) + (pc22Bits ? 3 : 2);
            Set16(data, 93, i);
            cpu.Pc = (Load(data, i - 1) << 8) + Load(data, i) - 1;
            if (pc22Bits)
            {
                cpu.Pc |= Load(data, i - 2) << 16;
            }

            cpu.Cycles += pc22Bits ? 4 : 3;
        }
        else if (opcode == 0x9518)
        {
            // RETI, 1001 0101 0001 1000
            bool pc22Bits = cpu.Pc22Bits;
            int i = Get16(data, 93) + (pc22Bits ? 3 : 2);
            Set16(data, 93, i);
            cpu.Pc = (Load(data, i - 1) << 8) + Load(data, i) - 1;
            if (pc22Bits)
            {
                cpu.Pc |= Load(data, i - 2) << 16;
            }

            cpu.Cycles += pc22Bits ? 4 : 3;
            data[95] |= 0x80; // enable interrupts
        }
        else if ((opcode & 0xf000) == 0xc000)
        {
            // RJMP, 1100 kkkk kkkk kkkk
            cpu.Pc = cpu.Pc + ((opcode & 0x7ff) - ((opcode & 0x800) != 0 ? 0x800 : 0));
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x9407)
        {
            // ROR, 1001 010d dddd 0111
            int d = data[(opcode & 0x1f0) >> 4];
            int r = (d >>> 1) | ((data[95] & 1) << 7);
            data[(opcode & 0x1f0) >> 4] = (byte)r;
            int sreg = data[95] & 0xe0;
            sreg |= r != 0 ? 0 : 2;
            sreg |= (128 & r) != 0 ? 4 : 0;
            sreg |= (1 & d) != 0 ? 1 : 0;
            sreg |= (((sreg >> 2) & 1) ^ (sreg & 1)) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfc00) == 0x800)
        {
            // SBC, 0000 10rd dddd rrrr
            int val1 = data[(opcode & 0x1f0) >> 4];
            int val2 = data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int sreg = data[95];
            int R = val1 - val2 - (sreg & 1);
            data[(opcode & 0x1f0) >> 4] = (byte)R;
            sreg = (sreg & 0xc0) | (R == 0 && ((sreg >> 1) & 1) != 0 ? 2 : 0) | (val2 + (sreg & 1) > val1 ? 1 : 0);
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (1 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xf000) == 0x4000)
        {
            // SBCI, 0100 KKKK dddd KKKK
            int val1 = data[((opcode & 0xf0) >> 4) + 16];
            int val2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
            int sreg = data[95];
            int R = val1 - val2 - (sreg & 1);
            data[((opcode & 0xf0) >> 4) + 16] = (byte)R;
            sreg = (sreg & 0xc0) | (R == 0 && ((sreg >> 1) & 1) != 0 ? 2 : 0) | (val2 + (sreg & 1) > val1 ? 1 : 0);
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= (1 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xff00) == 0x9a00)
        {
            // SBI, 1001 1010 AAAA Abbb
            int target = ((opcode & 0xf8) >> 3) + 32;
            int mask = 1 << (opcode & 7);
            cpu.WriteData(target, (byte)(cpu.ReadData(target) | mask), (byte)mask);
            cpu.Cycles++;
        }
        else if ((opcode & 0xff00) == 0x9900)
        {
            // SBIC, 1001 1001 AAAA Abbb
            int value = cpu.ReadData(((opcode & 0xf8) >> 3) + 32);
            if ((value & (1 << (opcode & 7))) == 0)
            {
                int nextOpcode = NextWord(cpu);
                int skipSize = IsTwoWordInstruction(nextOpcode) ? 2 : 1;
                cpu.Cycles += skipSize;
                cpu.Pc += skipSize;
            }
        }
        else if ((opcode & 0xff00) == 0x9b00)
        {
            // SBIS, 1001 1011 AAAA Abbb
            int value = cpu.ReadData(((opcode & 0xf8) >> 3) + 32);
            if ((value & (1 << (opcode & 7))) != 0)
            {
                int nextOpcode = NextWord(cpu);
                int skipSize = IsTwoWordInstruction(nextOpcode) ? 2 : 1;
                cpu.Cycles += skipSize;
                cpu.Pc += skipSize;
            }
        }
        else if ((opcode & 0xff00) == 0x9700)
        {
            // SBIW, 1001 0111 KKdd KKKK
            int i = 2 * ((opcode & 0x30) >> 4) + 24;
            int a = Get16(data, i);
            int l = (opcode & 0xf) | ((opcode & 0xc0) >> 2);
            int R = a - l;
            Set16(data, i, R);
            int sreg = data[95] & 0xc0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (0x8000 & R) != 0 ? 4 : 0;
            sreg |= (a & ~R & 0x8000) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= l > a ? 1 : 0;
            sreg |= (1 & ((~a & l) | (l & R) | (R & ~a))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe08) == 0xfc00)
        {
            // SBRC, 1111 110r rrrr 0bbb
            if ((data[(opcode & 0x1f0) >> 4] & (1 << (opcode & 7))) == 0)
            {
                int nextOpcode = NextWord(cpu);
                int skipSize = IsTwoWordInstruction(nextOpcode) ? 2 : 1;
                cpu.Cycles += skipSize;
                cpu.Pc += skipSize;
            }
        }
        else if ((opcode & 0xfe08) == 0xfe00)
        {
            // SBRS, 1111 111r rrrr 0bbb
            if ((data[(opcode & 0x1f0) >> 4] & (1 << (opcode & 7))) != 0)
            {
                int nextOpcode = NextWord(cpu);
                int skipSize = IsTwoWordInstruction(nextOpcode) ? 2 : 1;
                cpu.Cycles += skipSize;
                cpu.Pc += skipSize;
            }
        }
        else if (opcode == 0x9588)
        {
            // SLEEP, 1001 0101 1000 1000
            // not implemented
        }
        else if (opcode == 0x95e8)
        {
            // SPM, 1001 0101 1110 1000
            // not implemented
        }
        else if (opcode == 0x95f8)
        {
            // SPM(INC), 1001 0101 1111 1000
            // not implemented
        }
        else if ((opcode & 0xfe0f) == 0x9200)
        {
            // STS, 1001 001d dddd 0000 kkkk kkkk kkkk kkkk
            int value = data[(opcode & 0x1f0) >> 4];
            int addr = NextWord(cpu);
            WriteData(cpu, addr, value);
            cpu.Pc++;
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x920c)
        {
            // STX, 1001 001r rrrr 1100
            WriteData(cpu, Get16(data, 26), data[(opcode & 0x1f0) >> 4]);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x920d)
        {
            // STX(INC), 1001 001r rrrr 1101
            int x = Get16(data, 26);
            WriteData(cpu, x, data[(opcode & 0x1f0) >> 4]);
            Set16(data, 26, x + 1);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x920e)
        {
            // STX(DEC), 1001 001r rrrr 1110
            int i = data[(opcode & 0x1f0) >> 4];
            int x = Get16(data, 26) - 1;
            Set16(data, 26, x);
            WriteData(cpu, x, i);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x8208)
        {
            // STY, 1000 001r rrrr 1000
            WriteData(cpu, Get16(data, 28), data[(opcode & 0x1f0) >> 4]);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x9209)
        {
            // STY(INC), 1001 001r rrrr 1001
            int i = data[(opcode & 0x1f0) >> 4];
            int y = Get16(data, 28);
            WriteData(cpu, y, i);
            Set16(data, 28, y + 1);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x920a)
        {
            // STY(DEC), 1001 001r rrrr 1010
            int i = data[(opcode & 0x1f0) >> 4];
            int y = Get16(data, 28) - 1;
            Set16(data, 28, y);
            WriteData(cpu, y, i);
            cpu.Cycles++;
        }
        else if ((opcode & 0xd208) == 0x8208 &&
                 ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
        {
            // STDY, 10q0 qq1r rrrr 1qqq
            WriteData(cpu,
                Get16(data, 28) + ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)),
                data[(opcode & 0x1f0) >> 4]);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x8200)
        {
            // STZ, 1000 001r rrrr 0000
            WriteData(cpu, Get16(data, 30), data[(opcode & 0x1f0) >> 4]);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x9201)
        {
            // STZ(INC), 1001 001r rrrr 0001
            int z = Get16(data, 30);
            WriteData(cpu, z, data[(opcode & 0x1f0) >> 4]);
            Set16(data, 30, z + 1);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfe0f) == 0x9202)
        {
            // STZ(DEC), 1001 001r rrrr 0010
            int i = data[(opcode & 0x1f0) >> 4];
            int z = Get16(data, 30) - 1;
            Set16(data, 30, z);
            WriteData(cpu, z, i);
            cpu.Cycles++;
        }
        else if ((opcode & 0xd208) == 0x8200 &&
                 ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)) != 0)
        {
            // STDZ, 10q0 qq1r rrrr 0qqq
            WriteData(cpu,
                Get16(data, 30) + ((opcode & 7) | ((opcode & 0xc00) >> 7) | ((opcode & 0x2000) >> 8)),
                data[(opcode & 0x1f0) >> 4]);
            cpu.Cycles++;
        }
        else if ((opcode & 0xfc00) == 0x1800)
        {
            // SUB, 0001 10rd dddd rrrr
            int val1 = data[(opcode & 0x1f0) >> 4];
            int val2 = data[(opcode & 0xf) | ((opcode & 0x200) >> 5)];
            int R = val1 - val2;

            data[(opcode & 0x1f0) >> 4] = (byte)R;
            int sreg = data[95] & 0xc0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= val2 > val1 ? 1 : 0;
            sreg |= (1 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xf000) == 0x5000)
        {
            // SUBI, 0101 KKKK dddd KKKK
            int val1 = data[((opcode & 0xf0) >> 4) + 16];
            int val2 = (opcode & 0xf) | ((opcode & 0xf00) >> 4);
            int R = val1 - val2;
            data[((opcode & 0xf0) >> 4) + 16] = (byte)R;
            int sreg = data[95] & 0xc0;
            sreg |= R != 0 ? 0 : 2;
            sreg |= (128 & R) != 0 ? 4 : 0;
            sreg |= ((val1 ^ val2) & (val1 ^ R) & 128) != 0 ? 8 : 0;
            sreg |= (((sreg >> 2) & 1) ^ ((sreg >> 3) & 1)) != 0 ? 0x10 : 0;
            sreg |= val2 > val1 ? 1 : 0;
            sreg |= (1 & ((~val1 & val2) | (val2 & R) | (R & ~val1))) != 0 ? 0x20 : 0;
            data[95] = (byte)sreg;
        }
        else if ((opcode & 0xfe0f) == 0x9402)
        {
            // SWAP, 1001 010d dddd 0010
            int d = (opcode & 0x1f0) >> 4;
            int i = data[d];
            data[d] = (byte)(((15 & i) << 4) | ((240 & i) >>> 4));
        }
        else if (opcode == 0x95a8)
        {
            // WDR, 1001 0101 1010 1000
            cpu.OnWatchdogReset();
        }
        else if ((opcode & 0xfe0f) == 0x9204)
        {
            // XCH, 1001 001r rrrr 0100
            int r = (opcode & 0x1f0) >> 4;
            int val1 = data[r];
            int val2 = Load(data, Get16(data, 30));
            Store(data, Get16(data, 30), val1);
            data[r] = (byte)val2;
        }

        cpu.Pc = (cpu.Pc + 1) % cpu.ProgMem.Length;
        cpu.Cycles++;
    }

    // dataView.getUint16(address, true): the little-endian word at address (a register pair, or SP)
    private static int Get16(byte[] data, int address) => data[address] | (data[address + 1] << 8);

    // dataView.setUint16(address, value, true) and setInt16: the low 16 bits of value, little-endian
    private static void Set16(byte[] data, int address, int value)
    {
        data[address] = (byte)value;
        data[address + 1] = (byte)(value >> 8);
    }

    // cpu.data[address] for an address worked out at run time (the stack, XCH): outside the data space avr8js reads
    // undefined (0 once stored) and its typed array drops the write
    private static byte Load(byte[] data, int address) => (uint)address < (uint)data.Length ? data[address] : (byte)0;

    private static void Store(byte[] data, int address, int value)
    {
        if ((uint)address < (uint)data.Length)
        {
            data[address] = (byte)value;
        }
    }

    // cpu.readData and cpu.writeData for an address worked out at run time (X, Y, Z, LDS, STS): outside the data
    // space avr8js's readData reads undefined (0 once stored) and its writeData's store is dropped
    private static byte ReadData(AvrCpu cpu, int address) =>
        (uint)address < (uint)cpu.Data.Length ? cpu.ReadData(address) : (byte)0;

    private static void WriteData(AvrCpu cpu, int address, int value)
    {
        if ((uint)address < (uint)cpu.Data.Length)
        {
            cpu.WriteData(address, (byte)value);
        }
    }

    // cpu.progBytes[address]: past the program memory's end avr8js reads undefined, 0 once stored
    private static byte ProgByte(AvrCpu cpu, int address) =>
        (uint)address < (uint)cpu.ProgBytesLength ? cpu.ProgByte(address) : (byte)0;

    // cpu.progMem[cpu.pc + 1], the instruction's second word: past the program memory's end avr8js reads undefined,
    // here -1, which is no two-word instruction and no address in the data space (and which CALL and JMP take as 0,
    // as undefined | k is k)
    private static int NextWord(AvrCpu cpu) => cpu.Pc + 1 < cpu.ProgMem.Length ? cpu.ProgMem[cpu.Pc + 1] : -1;
}
