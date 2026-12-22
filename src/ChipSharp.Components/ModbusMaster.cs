using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Modbus RTU master on an RS485 bus (or any serial line): reads and writes the coils and registers of the meters,
/// relay boards, drives and controllers on it. The board's serial port goes to an RS485 transceiver (a MAX485 or MAX3485
/// module), whose driver-enable pin the port switches by itself:
/// <code>
/// var modbus = new ModbusMaster(port: 1, tx: 4, rx: 5, baud: 9600, driverEnable: 6);
/// Span&lt;ushort&gt; values = stackalloc ushort[2];
/// if (modbus.ReadRegisters(unit: 17, address: 107, values))       // two holding registers
///     Console.WriteLine($"{values[0]} {values[1]}");
/// else
///     Console.WriteLine(modbus.Error);                             // Timeout, Checksum, IllegalAddress, ...
/// modbus.WriteCoil(unit: 17, address: 172, on: true);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The frames and their times are "MODBUS over Serial Line Specification and Implementation Guide" V1.02 (2006-12-20), the
/// functions "MODBUS Application Protocol Specification" V1.1b3 (2012-04-26), both at https://www.modbus.org. A request is
/// the unit's address, a function, its data and a 16-bit CRC (<see cref="Crc16.Modbus(ReadOnlySpan{byte})"/>), the low byte
/// first; the unit answers in kind, or with the function's top bit set and a number that says why not (chapter 7), which
/// becomes <see cref="Error"/>.
/// </para>
/// <para>
/// Addresses count from 0, as on the wire. A device's manual may count from 1, or write 40108 for holding register 107: take
/// 1 (or 40001) off.
/// </para>
/// <para>
/// The port is opened with 8 data bits, even parity and one stop bit, Modbus RTU's own format (2.5.1); without a parity bit
/// the specification has two stop bits, and so does this. Many devices are set to 8N1 all the same: open the port yourself
/// for that, or for any other setting, and give the port alone (<see cref="ModbusMaster(int, int)"/>).
/// </para>
/// <para>
/// Before each request the line has been quiet for 3.5 characters (1.75 ms above 19200 baud, 2.5.1.1). Then the unit has
/// the response time-out, a second unless said, for the first byte of its answer, and the bytes after it may take twice
/// and a half their time. A wrong CRC, a length that is not the one asked for, an answer to something else and an answer
/// cut short each say false. Bytes before the answer, as a transceiver makes them when it turns round, are passed over, and
/// so is the answer of another unit. Nothing is tried again by itself: the program knows best whether to. An answer has
/// nothing in it that says which request it is to, so give a slow unit more time (<see cref="Timeout"/>) than it ever
/// takes: one that comes after its time is taken for the answer to the next request like it.
/// </para>
/// <para>
/// Tie the transceiver's /RE to its DE, so that the board does not hear itself. Where it does (/RE to ground), its own
/// request comes back first; that is told from an answer by when it comes, before a unit may answer, and by what it is, so
/// that a write that no unit heard is not taken for one that was answered.
/// </para>
/// <para>
/// The port's driver-enable pin (<see cref="Uart.DriverEnable"/>) is not on the ESP8266: open its port yourself, and use a
/// transceiver module that turns round by itself. The nRF52840 has no odd parity, and holds the bus two characters longer than
/// it sends, so a unit must not answer a single write there sooner than 4.1 characters after it. A program that uses
/// <see cref="Wifi"/> on an ESP32 is built with ESP-IDF, whose runtime has none of the frame formats, <c>DriverEnable</c>
/// and <c>WaitSent</c> yet: <c>chipsharp check</c> says so.
/// </para>
/// <para>
/// A struct of 20 bytes, no heap and no buffer: a frame's bytes go straight from and to the program's span, so its values
/// may be partly written when a member says false. Nothing stops the program; a unit, an address or a count out of range
/// says false and sends nothing (<see cref="ModbusError.Argument"/>). Every wait ends. The members wait for the answer, so an
/// interrupt handler cannot call them.
/// </para>
/// <para>
/// How far it is proven: <see cref="ModbusMasterCore{TLine}"/> runs on the simulated Pico (rp2040js) against a model of a
/// unit written from the specifications (tools/rp2040-sim/devices/modbus-unit.mjs), its frames being the specifications'
/// own examples. It has not been tried on a real bus.
/// </para>
/// </remarks>
public struct ModbusMaster
{
    private ModbusMasterCore<SerialLine> _core;

    /// <summary>
    /// Opens UART <paramref name="port"/> on the pins <paramref name="tx"/> and <paramref name="rx"/> at
    /// <paramref name="baud"/> bits per second (19200 is Modbus's own) with 8 data bits and <paramref name="parity"/>, and
    /// two stop bits without one, and makes <paramref name="driverEnable"/> the transceiver's driver-enable pin (-1: a
    /// module that has none). Nothing is sent yet. <c>chipsharp check</c> does not hold these pins to the board's: it does
    /// those of a program's own <c>Uart.Open</c> and <c>Uart.DriverEnable</c>, with <see cref="ModbusMaster(int, int)"/>.
    /// </summary>
    public ModbusMaster(int port, int tx, int rx, int baud = 19_200, int driverEnable = -1, UartParity parity = UartParity.Even)
    {
        Uart.Open(port, tx, rx, baud, parity, dataBits: 8, parity == UartParity.None ? UartStopBits.Two : UartStopBits.One);
        if (driverEnable >= 0)
        {
            Uart.DriverEnable(port, driverEnable);
        }

        _core = new ModbusMasterCore<SerialLine>(new SerialLine(port), baud);
    }

    /// <summary>
    /// On UART <paramref name="port"/> as the program has opened it, at <paramref name="baud"/> and in any format, with a
    /// driver-enable pin of its own if there is one (<see cref="Uart.DriverEnable"/>). Nothing is sent yet.
    /// </summary>
    public ModbusMaster(int port, int baud) => _core = new ModbusMasterCore<SerialLine>(new SerialLine(port), baud);

    /// <summary>Why the last call failed; <see cref="ModbusError.None"/> when it did not.</summary>
    public readonly ModbusError Error => _core.Error;

    /// <summary>How long a unit has for the first byte of its answer, in milliseconds: 1000 unless said, 1 to 60_000.</summary>
    public void Timeout(int milliseconds) => _core.Timeout(milliseconds);

    /// <summary>
    /// Reads as many coils (outputs a master can also write) as <paramref name="coils"/> has places, 1 to 2000, from
    /// <paramref name="address"/> on, of unit <paramref name="unit"/> (1 to 247): function 1.
    /// </summary>
    public bool ReadCoils(int unit, int address, Span<bool> coils) => _core.ReadCoils(unit, address, coils);

    /// <summary>Reads discrete inputs, 1 to 2000, as <see cref="ReadCoils"/> reads coils: function 2.</summary>
    public bool ReadInputs(int unit, int address, Span<bool> inputs) => _core.ReadInputs(unit, address, inputs);

    /// <summary>
    /// Reads as many holding registers as <paramref name="registers"/> has places, 1 to 125, from <paramref name="address"/>
    /// on, of unit <paramref name="unit"/> (1 to 247): function 3.
    /// </summary>
    public bool ReadRegisters(int unit, int address, Span<ushort> registers) => _core.ReadRegisters(unit, address, registers);

    /// <summary>Reads input registers, 1 to 125, as <see cref="ReadRegisters"/> reads holding registers: function 4.</summary>
    public bool ReadInputRegisters(int unit, int address, Span<ushort> registers) =>
        _core.ReadInputRegisters(unit, address, registers);

    /// <summary>One holding register, 0 to 65535, or -1 when it could not be read (<see cref="Error"/> says why).</summary>
    public int ReadRegister(int unit, int address) => _core.ReadRegister(unit, address);

    /// <summary>One input register, 0 to 65535, or -1 when it could not be read (<see cref="Error"/> says why).</summary>
    public int ReadInputRegister(int unit, int address) => _core.ReadInputRegister(unit, address);

    /// <summary>
    /// Switches one coil: function 5. Unit 0 is every unit at once, which none answers: true then says only that the
    /// request has gone, 100 ms ago, so that each has had the time to act on it.
    /// </summary>
    public bool WriteCoil(int unit, int address, bool on) => _core.WriteCoil(unit, address, on);

    /// <summary>Writes one holding register, 0 to 65535: function 6. Unit 0 is every unit, as for <see cref="WriteCoil"/>.</summary>
    public bool WriteRegister(int unit, int address, int value) => _core.WriteRegister(unit, address, value);

    /// <summary>Switches the coils from <paramref name="address"/> on, 1 to 1968 of them: function 15. Unit 0 is every unit.</summary>
    public bool WriteCoils(int unit, int address, params ReadOnlySpan<bool> coils) => _core.WriteCoils(unit, address, coils);

    /// <summary>Writes the holding registers from <paramref name="address"/> on, 1 to 123 of them: function 16. Unit 0 is every unit.</summary>
    public bool WriteRegisters(int unit, int address, params ReadOnlySpan<ushort> values) =>
        _core.WriteRegisters(unit, address, values);
}

/// <summary>Why a <see cref="ModbusMaster"/>'s call failed: the unit's own numbers (application protocol, chapter 7), and five of the master's.</summary>
public enum ModbusError
{
    /// <summary>Nothing failed.</summary>
    None = 0,

    /// <summary>The unit does not have this function.</summary>
    IllegalFunction = 1,

    /// <summary>The unit has no such address, or not that many from it on.</summary>
    IllegalAddress = 2,

    /// <summary>The unit does not take this value.</summary>
    IllegalValue = 3,

    /// <summary>The unit failed while it did what was asked.</summary>
    DeviceFailure = 4,

    /// <summary>The unit has begun something long and has not finished it.</summary>
    Acknowledge = 5,

    /// <summary>The unit is busy with something long: ask again later.</summary>
    DeviceBusy = 6,

    /// <summary>The unit found an error in its own memory.</summary>
    MemoryParity = 8,

    /// <summary>A gateway has no way to the unit.</summary>
    GatewayPath = 10,

    /// <summary>A gateway's unit did not answer it.</summary>
    GatewayTarget = 11,

    /// <summary>No answer in time, or one cut short: the wiring (A and B the wrong way round), the unit's address, the baud rate or the parity.</summary>
    Timeout = 256,

    /// <summary>An answer whose CRC was wrong: noise, or two units with one address.</summary>
    Checksum = 257,

    /// <summary>An answer that does not fit the request: another length, address or value.</summary>
    Answer = 258,

    /// <summary>The line did not fall quiet for a request: something else sends on it.</summary>
    Noise = 259,

    /// <summary>A unit, an address, a count or a value out of range: nothing was sent.</summary>
    Argument = 260,
}

/// <summary>
/// The logic of <see cref="ModbusMaster"/> over any <see cref="ISerialLine"/>: the requests, the answers and the times.
/// <see cref="ModbusMaster"/> runs it over a <see cref="SerialLine"/>; a test on .NET runs it over a fake unit. Its members do
/// what <see cref="ModbusMaster"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each line type as a template, with no heap and no boxing (<c>where TLine : struct</c>).
/// </remarks>
public struct ModbusMasterCore<TLine> where TLine : struct, ISerialLine
{
    // the functions (application protocol, chapter 6)
    private const int Coils = 1;
    private const int Inputs = 2;
    private const int Holding = 3;
    private const int InputRegisters = 4;
    private const int OneCoil = 5;
    private const int OneRegister = 6;
    private const int ManyCoils = 15;
    private const int ManyRegisters = 16;
    private const int Refusal = 0x80;             // the function's top bit, in an exception's answer

    private const int CharacterBits = 11;         // serial line, 2.5.1
    private const int Turnaround = 100_000;       // after a request to every unit (2.4.1: 100 to 200 ms)

    // Until this many bits after a request nothing is an answer: a unit waits 3.5 characters (38.5 bits), and what the board
    // heard of itself comes at the latest once the RP2040's UART has seen 32 quiet bits
    private const int EchoBits = 34;

    private TLine _line;
    private ushort _bits;                         // the time of 16 bits, in microseconds; 0: no baud rate
    private ushort _crc;
    private ushort _error;
    private uint _quiet;                          // the time of 3.5 characters, from when the last byte was read: 0.13 s at 300 baud
    private int _timeout;
    private int _last;                            // when the line was last heard or used

    /// <summary>The logic over <paramref name="line"/>, whose speed is <paramref name="baud"/> (300 to 1_000_000).</summary>
    public ModbusMasterCore(TLine line, int baud)
    {
        _line = line;
        _bits = 0;
        _quiet = 0;
        _crc = 0;
        _error = 0;
        _timeout = 1_000_000;
        _last = line.Microseconds();
        if (baud is >= 300 and <= 1_000_000)
        {
            _bits = (ushort)(Divide(16_000_000, (uint)baud) + 1);
            // half a bit more than 3.5 characters or 1.75 ms: a port has a byte in the middle of its stop bit
            _quiet = (uint)(baud > 19_200 ? 1_777 : Time(CharacterBits * 7 + 1) >> 1);
        }
    }

    /// <inheritdoc cref="ModbusMaster.Error"/>
    public readonly ModbusError Error => (ModbusError)_error;

    /// <inheritdoc cref="ModbusMaster.Timeout"/>
    public void Timeout(int milliseconds) =>
        _timeout = 1_000 * (milliseconds < 1 ? 1 : milliseconds > 60_000 ? 60_000 : milliseconds);

    /// <inheritdoc cref="ModbusMaster.ReadCoils"/>
    public bool ReadCoils(int unit, int address, Span<bool> coils) => ReadBits(unit, Coils, address, coils);

    /// <inheritdoc cref="ModbusMaster.ReadInputs"/>
    public bool ReadInputs(int unit, int address, Span<bool> inputs) => ReadBits(unit, Inputs, address, inputs);

    /// <inheritdoc cref="ModbusMaster.ReadRegisters"/>
    public bool ReadRegisters(int unit, int address, Span<ushort> registers) => ReadWords(unit, Holding, address, registers);

    /// <inheritdoc cref="ModbusMaster.ReadInputRegisters"/>
    public bool ReadInputRegisters(int unit, int address, Span<ushort> registers) =>
        ReadWords(unit, InputRegisters, address, registers);

    /// <inheritdoc cref="ModbusMaster.ReadRegister"/>
    public int ReadRegister(int unit, int address) => ReadWord(unit, Holding, address);

    /// <inheritdoc cref="ModbusMaster.ReadInputRegister"/>
    public int ReadInputRegister(int unit, int address) => ReadWord(unit, InputRegisters, address);

    /// <inheritdoc cref="ModbusMaster.WriteCoil"/>
    public bool WriteCoil(int unit, int address, bool on) => Write(unit, OneCoil, address, on ? 0xFF00 : 0, 1, 1);

    /// <inheritdoc cref="ModbusMaster.WriteRegister"/>
    public bool WriteRegister(int unit, int address, int value) =>
        (uint)value <= 0xFFFF ? Write(unit, OneRegister, address, value, 1, 1) : Fail(ModbusError.Argument);

    /// <inheritdoc cref="ModbusMaster.WriteCoils"/>
    public bool WriteCoils(int unit, int address, params ReadOnlySpan<bool> coils)
    {
        if (!Begin(unit, ManyCoils, address, coils.Length, coils.Length, 1968, everyone: true))
        {
            return false;
        }

        // eight to a byte, the first in its lowest bit (6.11), the rest of the last one 0
        Send((coils.Length + 7) >> 3);
        for (var at = 0; at < coils.Length; at += 8)
        {
            var bits = 0;
            for (var i = 0; i < 8 && at + i < coils.Length; i++)
            {
                bits |= coils[at + i] ? 1 << i : 0;
            }

            Send(bits);
        }

        return Finish(unit, ManyCoils, address, coils.Length, default, default);
    }

    /// <inheritdoc cref="ModbusMaster.WriteRegisters"/>
    public bool WriteRegisters(int unit, int address, params ReadOnlySpan<ushort> values)
    {
        if (!Begin(unit, ManyRegisters, address, values.Length, values.Length, 123, everyone: true))
        {
            return false;
        }

        Send(2 * values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            SendWord(values[i]);
        }

        return Finish(unit, ManyRegisters, address, values.Length, default, default);
    }

    private bool ReadBits(int unit, int function, int address, Span<bool> bits) =>
        Begin(unit, function, address, bits.Length, bits.Length, 2000, everyone: false)
        && Finish(unit, function, address, bits.Length, bits, default);

    private bool ReadWords(int unit, int function, int address, Span<ushort> words) =>
        Begin(unit, function, address, words.Length, words.Length, 125, everyone: false)
        && Finish(unit, function, address, words.Length, default, words);

    private int ReadWord(int unit, int function, int address)
    {
        Span<ushort> word = stackalloc ushort[1];
        return ReadWords(unit, function, address, word) ? word[0] : -1;
    }

    private bool Write(int unit, int function, int address, int value, int count, int most) =>
        Begin(unit, function, address, value, count, most, everyone: true)
        && Finish(unit, function, address, value, default, default);

    private bool Fail(ModbusError error)
    {
        _error = (ushort)error;
        return false;
    }

    /// <summary>
    /// Waits until the line has been quiet for 3.5 characters, then sends a request's first six bytes: the unit, the
    /// function, the address and <paramref name="value"/> (a value or a count).
    /// </summary>
    private bool Begin(int unit, int function, int address, int value, int count, int most, bool everyone)
    {
        if (_bits == 0 || unit < (everyone ? 0 : 1) || unit > 247 || address < 0 || count < 1 || count > most
            || address + count > 0x1_0000)
        {
            return Fail(ModbusError.Argument);
        }

        var from = _line.Microseconds();
        while (true)
        {
            var now = _line.Microseconds();
            if (_line.ReadByte() >= 0)
            {
                _last = now;                       // the rest of an answer that was given up, or someone else's
            }
            else if ((uint)(now - _last) >= _quiet)
            {
                break;
            }

            if ((uint)(now - from) >= (uint)_timeout + _quiet)
            {
                return Fail(ModbusError.Noise);
            }
        }

        _error = 0;
        _crc = Crc16.ModbusStart;
        Send(unit);
        Send(function);
        SendWord(address);
        SendWord(value);
        return true;
    }

    /// <summary>
    /// Sends the request's CRC and takes the answer. <paramref name="value"/> is what the request's fifth and sixth bytes
    /// were; the answer's data goes to the span the function reads into.
    /// </summary>
    private bool Finish(int unit, int function, int address, int value, Span<bool> bits, Span<ushort> words)
    {
        var crc = _crc;
        Send(crc & 0xFF);
        Send(crc >> 8);
        _line.WaitSent();
        var sent = _line.Microseconds();
        _last = sent;
        if (unit == 0)
        {
            _line.Wait(Turnaround);
            return true;
        }

        var good = Answer(unit, function, address, value, bits, words, sent, out var early);
        if (early && (!good || function is OneCoil or OneRegister))
        {
            // It came before a unit may answer and is no answer, or is the request word for word (as the answer to a single
            // write is): the board heard itself. The rest of that goes, and the answer is still to come
            while ((uint)(_line.Microseconds() - sent) < (uint)Time(EchoBits))
            {
                _line.ReadByte();
            }

            _error = 0;
            good = Answer(unit, function, address, value, bits, words, sent, out _);
        }

        return good;
    }

    /// <summary>
    /// Takes one answer to the request sent at <paramref name="sent"/>. <paramref name="early"/>: its first byte came before
    /// any unit may answer.
    /// </summary>
    private bool Answer(int unit, int function, int address, int value, Span<bool> bits, Span<ushort> words, int sent,
        out bool early)
    {
        // the unit and the function, whatever is before them; another unit's answer does not stop the time (2.4.1)
        var limit = (uint)_timeout;
        var got = Next(sent, limit);
        early = got >= 0 && (uint)(_last - sent) < (uint)Time(EchoBits);
        while (true)
        {
            if (got < 0)
            {
                return Fail(ModbusError.Timeout);
            }

            if (got != unit)
            {
                got = Next(sent, limit);
                continue;
            }

            _crc = Crc16.Modbus(Crc16.ModbusStart, (byte)unit);
            got = Next(sent, limit);
            if (got >= 0 && (got & ~Refusal) == function)
            {
                break;
            }
        }

        // what is still to come: a refusal's number, a read's count and data, a write's four bytes; and the CRC
        var refused = (got & Refusal) != 0;
        var count = bits.Length > 0 ? (bits.Length + 7) >> 3 : 2 * words.Length;
        var from = _last;
        limit = (uint)Time((refused ? 3 : count > 0 ? count + 3 : 6) * 28 + 64);
        var fits = true;
        if (refused)
        {
            var reason = Next(from, limit);
            _error = (ushort)(reason > 0 ? reason : (int)ModbusError.Answer);
        }
        else if (count > 0)
        {
            // the length on the wire is held to the one asked for, which is the span's
            if (Next(from, limit) != count)
            {
                return Fail((uint)(_line.Microseconds() - from) >= limit ? ModbusError.Timeout : ModbusError.Answer);
            }

            var high = 0;
            for (var i = 0; i < count; i++)
            {
                var data = Next(from, limit);
                if (data < 0)
                {
                    return Fail(ModbusError.Timeout);
                }

                if (words.Length > 0)
                {
                    if ((i & 1) != 0)
                    {
                        words[i >> 1] = (ushort)(high << 8 | data);
                    }

                    high = data;
                }
                else
                {
                    for (var bit = 0; bit < 8 && 8 * i + bit < bits.Length; bit++)
                    {
                        bits[8 * i + bit] = (data >> bit & 1) != 0;
                    }
                }
            }
        }
        else
        {
            fits = Next(from, limit) == address >> 8 & Next(from, limit) == (address & 0xFF)
                & Next(from, limit) == value >> 8 & Next(from, limit) == (value & 0xFF);
        }

        Next(from, limit);
        if (Next(from, limit) < 0)
        {
            return Fail(ModbusError.Timeout);
        }

        // the CRC of a frame with its own behind it is 0
        return _crc != 0 ? Fail(ModbusError.Checksum) : !fits ? Fail(ModbusError.Answer) : _error == 0;
    }

    /// <summary>The next byte, its CRC taken; -1 when <paramref name="limit"/> microseconds have gone since <paramref name="from"/>.</summary>
    private int Next(int from, uint limit)
    {
        while (true)
        {
            var value = _line.ReadByte();
            var now = _line.Microseconds();
            if (value >= 0)
            {
                _last = now;
                _crc = Crc16.Modbus(_crc, (byte)value);
                return value;
            }

            if ((uint)(now - from) >= limit)
            {
                return -1;
            }
        }
    }

    private void Send(int value)
    {
        _line.WriteByte((byte)value);
        _crc = Crc16.Modbus(_crc, (byte)value);
    }

    private void SendWord(int value)
    {
        Send(value >> 8);
        Send(value & 0xFF);
    }

    /// <summary>The time of <paramref name="bits"/> bits, in microseconds, not less.</summary>
    private readonly int Time(int bits) => (bits * _bits + 15) >> 4;

    /// <summary>
    /// <paramref name="dividend"/> / <paramref name="divisor"/> (not 0), a bit at a time: C#'s <c>/</c> by a variable brings
    /// the runtime's check of the divisor and its message, some 900 bytes on the Uno.
    /// </summary>
    private static uint Divide(uint dividend, uint divisor)
    {
        var quotient = 0u;
        for (var bit = 16; bit >= 0; bit--)
        {
            if (dividend >> bit >= divisor)
            {
                dividend -= divisor << bit;
                quotient |= 1u << bit;
            }
        }

        return quotient;
    }
}
