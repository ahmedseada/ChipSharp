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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/eeprom.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVREEPROM is AvrEeprom,
// AVREEPROMConfig the record AvrEepromConfig, EEPROMBackend the interface IAvrEepromBackend and EEPROMMemoryBackend
// AvrEepromMemoryBackend; eepromConfig is a static member of AvrEeprom; the memory backend reads 0 past its end and
// ignores a write or an erase there, as a JavaScript Uint8Array does (undefined, stored as 0); the cycle counts are longs.

namespace ChipSharp.Simulators.Avr;

/// <summary>Where the EEPROM's bytes are kept (avr8js's EEPROMBackend).</summary>
public interface IAvrEepromBackend
{
    /// <summary>The byte at <paramref name="addr"/>.</summary>
    byte ReadMemory(int addr);

    /// <summary>Writes <paramref name="value"/> at <paramref name="addr"/> (a write only clears bits).</summary>
    void WriteMemory(int addr, byte value);

    /// <summary>Erases the byte at <paramref name="addr"/> (to 0xFF).</summary>
    void EraseMemory(int addr);
}

/// <summary>The EEPROM's bytes in memory, erased (0xFF) at start (avr8js's EEPROMMemoryBackend).</summary>
public sealed class AvrEepromMemoryBackend : IAvrEepromBackend
{
    /// <summary>An erased EEPROM of <paramref name="size"/> bytes.</summary>
    public AvrEepromMemoryBackend(int size)
    {
        Memory = new byte[size];
        Array.Fill(Memory, (byte)0xff);
    }

    /// <summary>The bytes.</summary>
    public byte[] Memory { get; }

    /// <inheritdoc/>
    public byte ReadMemory(int addr) => addr < Memory.Length ? Memory[addr] : (byte)0;

    /// <inheritdoc/>
    public void WriteMemory(int addr, byte value)
    {
        if (addr < Memory.Length)
        {
            Memory[addr] &= value;
        }
    }

    /// <inheritdoc/>
    public void EraseMemory(int addr)
    {
        if (addr < Memory.Length)
        {
            Memory[addr] = 0xff;
        }
    }
}

/// <summary>The EEPROM's vector, registers and timings (avr8js's AVREEPROMConfig).</summary>
/// <param name="EepromReadyInterrupt">The EEPROM ready interrupt's vector.</param>
/// <param name="EECR">The EECR register.</param>
/// <param name="EEDR">The EEDR register.</param>
/// <param name="EEARL">The EEARL register.</param>
/// <param name="EEARH">The EEARH register.</param>
/// <param name="EraseCycles">The amount of clock cycles erase takes.</param>
/// <param name="WriteCycles">The amount of clock cycles a write takes.</param>
public sealed record AvrEepromConfig(int EepromReadyInterrupt, int EECR, int EEDR, int EEARL, int EEARH,
    long EraseCycles, long WriteCycles);

/// <summary>The EEPROM (avr8js's AVREEPROM): read, erase and write, the EEMPE timing and the ready interrupt.</summary>
public sealed class AvrEeprom
{
    /// <summary>The ATmega328P's EEPROM (avr8js's eepromConfig).</summary>
    public static readonly AvrEepromConfig EepromConfig = new(
        EepromReadyInterrupt: 0x2c,
        EECR: 0x3f,
        EEDR: 0x40,
        EEARL: 0x41,
        EEARH: 0x42,
        EraseCycles: 28800, // 1.8ms at 16MHz
        WriteCycles: 28800); // 1.8ms at 16MHz

    private const int EERE = 1 << 0;
    private const int EEPE = 1 << 1;
    private const int EEMPE = 1 << 2;
    private const int EERIE = 1 << 3;
    private const int EEPM0 = 1 << 4;
    private const int EEPM1 = 1 << 5;
    private const int EECR_WRITE_MASK = EEPE | EEMPE | EERIE | EEPM0 | EEPM1;

    private readonly AvrCpu _cpu;
    private readonly IAvrEepromBackend _backend;
    private readonly AvrEepromConfig _config;

    // Used to keep track on the last write to EEMPE. From the datasheet:
    // The EEMPE bit determines whether setting EEPE to one causes the EEPROM to be written.
    // When EEMPE is set, setting EEPE within four clock cycles will write data to the EEPROM
    // at the selected address If EEMPE is zero, setting EEPE will have no effect.
    private long _writeEnabledCycles;

    private long _writeCompleteCycles;

    // Interrupts
    private readonly AvrInterruptConfig EER;

    /// <summary>The EEPROM of <paramref name="cpu"/>, its bytes in <paramref name="backend"/>.</summary>
    public AvrEeprom(AvrCpu cpu, IAvrEepromBackend backend, AvrEepromConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(backend);
        _cpu = cpu;
        _backend = backend;
        _config = config ?? EepromConfig;
        EER = new AvrInterruptConfig(Address: _config.EepromReadyInterrupt, FlagRegister: _config.EECR, FlagMask: EEPE,
            EnableRegister: _config.EECR, EnableMask: EERIE, Constant: true, InverseFlag: true);

        _cpu.WriteHooks[_config.EECR] = (eecr, _, _, _) =>
        {
            var eearh = _config.EEARH;
            var eearl = _config.EEARL;
            var eecrAddress = _config.EECR;
            var eedrAddress = _config.EEDR;

            var addr = (_cpu.Data[eearh] << 8) | _cpu.Data[eearl];

            _cpu.Data[eecrAddress] = (byte)((_cpu.Data[eecrAddress] & ~EECR_WRITE_MASK) | (eecr & EECR_WRITE_MASK));
            _cpu.UpdateInterruptEnable(EER, eecr);

            if ((eecr & EERE) != 0)
            {
                _cpu.ClearInterrupt(EER);
            }

            if ((eecr & EEMPE) != 0)
            {
                const int eempeCycles = 4;
                _writeEnabledCycles = _cpu.Cycles + eempeCycles;
                _cpu.AddClockEvent(() =>
                {
                    _cpu.Data[eecrAddress] &= unchecked((byte)~EEMPE);
                }, eempeCycles);
            }

            // Read
            if ((eecr & EERE) != 0)
            {
                _cpu.Data[eedrAddress] = _backend.ReadMemory(addr);

                // When the EEPROM is read, the CPU is halted for four cycles before the
                // next instruction is executed.
                _cpu.Cycles += 4;
                return true;
            }

            // Write
            if ((eecr & EEPE) != 0)
            {
                //  If EEMPE is zero, setting EEPE will have no effect.
                if (_cpu.Cycles >= _writeEnabledCycles)
                {
                    _cpu.Data[eecrAddress] &= unchecked((byte)~EEPE);
                    return true;
                }

                // Check for write-in-progress
                if (_cpu.Cycles < _writeCompleteCycles)
                {
                    return true;
                }

                var eedr = _cpu.Data[eedrAddress];

                _writeCompleteCycles = _cpu.Cycles;

                // Erase
                if ((eecr & EEPM1) == 0)
                {
                    _backend.EraseMemory(addr);
                    _writeCompleteCycles += _config.EraseCycles;
                }

                // Write
                if ((eecr & EEPM0) == 0)
                {
                    _backend.WriteMemory(addr, eedr);
                    _writeCompleteCycles += _config.WriteCycles;
                }

                _cpu.Data[eecrAddress] |= EEPE;

                _cpu.AddClockEvent(() =>
                {
                    _cpu.SetInterruptFlag(EER);
                }, _writeCompleteCycles - _cpu.Cycles);

                // When EEPE has been set, the CPU is halted for two cycles before the
                // next instruction is executed.
                _cpu.Cycles += 2;
            }

            return true;
        };
    }
}
