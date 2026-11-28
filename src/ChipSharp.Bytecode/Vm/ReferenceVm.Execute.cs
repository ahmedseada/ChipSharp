using System.Buffers.Binary;

namespace ChipSharp.Bytecode.Vm;

public sealed partial class ReferenceVm
{
    private readonly Stack<Frame> _frames = new();
    private long _sp;
    private long _fp;

    /// <summary>A method that called another and waits for it: where it goes on, its frame, and where the result goes.</summary>
    private readonly record struct Frame(int Method, int ReturnPc, long Fp, long ResultAt);

    private const string DivideByZero = "System.DivideByZeroException: Attempted to divide by zero.";
    private const string Overflow = "System.OverflowException: Arithmetic operation resulted in an overflow.";

    private int Execute()
    {
        var code = _image.Bytes;
        var entry = _image.Methods[_image.Entry];
        _fp = (_stackBase + 7) / 8 * 8;
        Fill(_fp, 0, 4L * entry.FrameCells);
        _sp = _fp + 4L * entry.FrameCells;
        var method = _image.Entry;
        var pc = (int)_methodCode[method];
        long count = 0;
        var limit = _options.InstructionLimit;
        var p = PointerSize;

        while (true)
        {
            if (limit > 0 && ++count > limit)
            {
                Stop($"The program ran more than {limit} instructions.\r\n", 2);
            }

            // the method's operand stack stays within the cells its entry says: what the C VM checks once, at the call
            var running = _image.Methods[method];
            var depth = (_sp - _fp) / 4 - running.FrameCells;
            if (depth < 0 || depth > running.MaxStack)
            {
                Fail($"System.InvalidProgramException: {_image.MethodName(method)} has {depth} cells on its operand stack at " +
                    $"{pc - _methodCode[method]}, outside the 0 to {running.MaxStack} of its method entry.");
            }

            var op = (Opcode)code[pc];
            var operand = pc + 1;
            pc += OpcodeTable.Of(op).Size;
            switch (op)
            {
                case Opcode.Nop:
                    break;
                case Opcode.Pop:
                    _sp -= 4;
                    break;
                case Opcode.Pop2:
                    _sp -= 8;
                    break;
                case Opcode.PopN:
                    _sp -= 4L * code[operand];
                    break;
                case Opcode.Dup:
                    PushI(I32(_sp - 4));
                    break;
                case Opcode.Dup2:
                    PushL(I64(_sp - 8));
                    break;

                case Opcode.Ret:
                {
                    var returnCells = _image.Methods[method].ReturnCells;
                    if (_frames.Count == 0)
                    {
                        return returnCells == 1 ? I32(_sp - 4) : 0;
                    }

                    var frame = _frames.Pop();
                    Move(frame.ResultAt, _sp - 4L * returnCells, 4L * returnCells);
                    _sp = frame.ResultAt + 4L * returnCells;
                    _fp = frame.Fp;
                    method = frame.Method;
                    pc = frame.ReturnPc;
                    break;
                }

                case Opcode.Call:
                    method = Call(method, pc, code[operand]);
                    pc = (int)_methodCode[method];
                    break;
                case Opcode.CallW:
                    method = Call(method, pc, U16At(code, operand));
                    pc = (int)_methodCode[method];
                    break;
                case Opcode.CallI:
                {
                    var argumentBytes = 4L * code[operand];
                    var at = _sp - argumentBytes - 4L * (p == 8 ? 2 : 1);
                    var callee = MethodOf(Pointer(at));
                    Move(at, at + 4L * (p == 8 ? 2 : 1), argumentBytes);
                    _sp -= 4L * (p == 8 ? 2 : 1);
                    method = Call(method, pc, callee);
                    pc = (int)_methodCode[method];
                    break;
                }

                case Opcode.CallExt:
                    CallExternal(code[operand]);
                    break;
                case Opcode.CallExtW:
                    CallExternal(U16At(code, operand));
                    break;

                case Opcode.JmpS8:
                    pc += (sbyte)code[operand];
                    break;
                case Opcode.JmpS16:
                    pc += (short)U16At(code, operand);
                    break;
                case Opcode.BrTrueS8:
                    if (PopI() != 0)
                    {
                        pc += (sbyte)code[operand];
                    }

                    break;
                case Opcode.BrTrueS16:
                    if (PopI() != 0)
                    {
                        pc += (short)U16At(code, operand);
                    }

                    break;
                case Opcode.BrFalseS8:
                    if (PopI() == 0)
                    {
                        pc += (sbyte)code[operand];
                    }

                    break;
                case Opcode.BrFalseS16:
                    if (PopI() == 0)
                    {
                        pc += (short)U16At(code, operand);
                    }

                    break;
                case >= Opcode.BeqS8 and <= Opcode.BgeUS8:
                {
                    var b = PopI();
                    var a = PopI();
                    if (CompareI32((int)(op - Opcode.BeqS8), a, b))
                    {
                        pc += (sbyte)code[operand];
                    }

                    break;
                }

                case Opcode.NullChk:
                    if (Pointer(_sp - 4L * (p == 8 ? 2 : 1)) == 0)
                    {
                        Fail("System.NullReferenceException: Object reference not set to an instance of an object.");
                    }

                    break;
                case Opcode.NewObj:
                    PushP(NewObject(PopP()));
                    break;
                case Opcode.NewArr:
                {
                    var descriptor = PopP();
                    PushP(NewArray(descriptor, PopI()));
                    break;
                }

                // constants and addresses
                case >= Opcode.LdcI32M1 and <= Opcode.LdcI32_8:
                    PushI((int)op - (int)Opcode.LdcI32_0);
                    break;
                case Opcode.LdcI32S8:
                    PushI((sbyte)code[operand]);
                    break;
                case Opcode.LdcI32S16:
                    PushI((short)U16At(code, operand));
                    break;
                case Opcode.LdcI32 or Opcode.LdcF32:
                    PushI(BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(operand)));
                    break;
                case Opcode.LdcI64S8:
                    PushL((sbyte)code[operand]);
                    break;
                case Opcode.LdcI64S32:
                    PushL(BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(operand)));
                    break;
                case Opcode.LdcI64 or Opcode.LdcF64:
                    PushL(BinaryPrimitives.ReadInt64LittleEndian(code.AsSpan(operand)));
                    break;
                case Opcode.Ldk64:
                    PushL(I64(_poolBase + 8L * code[operand]));
                    break;
                case Opcode.Ldk64W:
                    PushL(I64(_poolBase + 8L * U16At(code, operand)));
                    break;
                case Opcode.LdNull:
                    PushP(0);
                    break;
                case Opcode.ZeroN:
                    Fill(_sp, 0, 4L * code[operand]);
                    _sp += 4L * code[operand];
                    Check();
                    break;
                case Opcode.ZeroNW:
                    Fill(_sp, 0, 4L * U16At(code, operand));
                    _sp += 4L * U16At(code, operand);
                    Check();
                    break;
                case Opcode.LdFn:
                    PushP(FunctionWord(U16At(code, operand)));
                    break;
                case Opcode.LdSym:
                    PushP(_symbols[code[operand]]);
                    break;
                case Opcode.AddrK:
                    PushP(_constBase + U16At(code, operand));
                    break;
                case Opcode.AddrKW:
                    PushP(_constBase + U32At(code, operand));
                    break;
                case Opcode.AddrG:
                    PushP(_staticsBase + U16At(code, operand));
                    break;
                case Opcode.AddrGW:
                    PushP(_staticsBase + U32At(code, operand));
                    break;
                case Opcode.AddrL:
                    PushP(_fp + 4L * code[operand]);
                    break;
                case Opcode.AddrLW:
                    PushP(_fp + 4L * U16At(code, operand));
                    break;

                // locals and statics
                case >= Opcode.LdL0 and <= Opcode.LdL7:
                    PushI(I32(_fp + 4L * (op - Opcode.LdL0)));
                    break;
                case >= Opcode.StL0 and <= Opcode.StL7:
                    SetI32(_fp + 4L * (op - Opcode.StL0), PopI());
                    break;
                case Opcode.LdL:
                    PushI(I32(_fp + 4L * code[operand]));
                    break;
                case Opcode.LdLW:
                    PushI(I32(_fp + 4L * U16At(code, operand)));
                    break;
                case Opcode.StL:
                    SetI32(_fp + 4L * code[operand], PopI());
                    break;
                case Opcode.StLW:
                    SetI32(_fp + 4L * U16At(code, operand), PopI());
                    break;
                case Opcode.LdLL:
                    PushL(I64(_fp + 4L * code[operand]));
                    break;
                case Opcode.LdLLW:
                    PushL(I64(_fp + 4L * U16At(code, operand)));
                    break;
                case Opcode.StLL:
                    SetI64(_fp + 4L * code[operand], PopL());
                    break;
                case Opcode.StLLW:
                    SetI64(_fp + 4L * U16At(code, operand), PopL());
                    break;
                case Opcode.IncL:
                {
                    var at = _fp + 4L * code[operand];
                    SetI32(at, unchecked(I32(at) + (sbyte)code[operand + 1]));
                    break;
                }

                case Opcode.LdGI32:
                    PushI(I32(_staticsBase + U16At(code, operand)));
                    break;
                case Opcode.StGI32:
                    SetI32(_staticsBase + U16At(code, operand), PopI());
                    break;
                case Opcode.CheckIndex or Opcode.CheckIndexOrNull:
                {
                    var index = PopI();
                    _sp -= ArrayValueBytes;
                    if ((uint)index >= (uint)I32(_sp + p))
                    {
                        Fail(op == Opcode.CheckIndexOrNull && Pointer(_sp) == 0
                            ? "System.NullReferenceException: Object reference not set to an instance of an object."
                            : "System.IndexOutOfRangeException: Index was outside the bounds of the array.");
                    }

                    break;
                }

                case Opcode.LengthOrNull:
                {
                    _sp -= ArrayValueBytes;
                    if (Pointer(_sp) == 0)
                    {
                        Fail("System.NullReferenceException: Object reference not set to an instance of an object.");
                    }

                    PushI(I32(_sp + p));
                    break;
                }

                case Opcode.LdLN:
                {
                    var bytes = 4L * code[operand + 1];
                    Move(_sp, _fp + 4L * code[operand], bytes);
                    _sp += bytes;
                    Check();
                    break;
                }

                case Opcode.StLN:
                {
                    var bytes = 4L * code[operand + 1];
                    _sp -= bytes;
                    Move(_fp + 4L * code[operand], _sp, bytes);
                    break;
                }

                // memory
                case Opcode.LdI8:
                    PushI((sbyte)U8(PopP()));
                    break;
                case Opcode.LdU8:
                    PushI(U8(PopP()));
                    break;
                case Opcode.LdI16 or Opcode.LdUI16:
                    PushI((short)U16(PopP()));
                    break;
                case Opcode.LdU16:
                    PushI(U16(PopP()));
                    break;
                case Opcode.LdI32 or Opcode.LdUI32:
                    PushI(I32(PopP()));
                    break;
                case Opcode.LdI64 or Opcode.LdUI64:
                    PushL(I64(PopP()));
                    break;
                case Opcode.LdP or Opcode.LdUP:
                    PushP(Pointer(PopP()));
                    break;
                case Opcode.LdAgg or Opcode.LdAggW:
                {
                    var bytes = op == Opcode.LdAgg ? code[operand] : U16At(code, operand);
                    var from = PopP();
                    var cells = (bytes + 3) / 4;
                    Fill(_sp, 0, 4L * cells);
                    Move(_sp, from, bytes);
                    _sp += 4L * cells;
                    Check();
                    break;
                }

                case Opcode.StI8:
                {
                    var value = PopI();
                    SetU8(PopP(), (byte)value);
                    break;
                }

                case Opcode.StI16 or Opcode.StUI16:
                {
                    var value = PopI();
                    SetU16(PopP(), (ushort)value);
                    break;
                }

                case Opcode.StI32 or Opcode.StUI32:
                {
                    var value = PopI();
                    SetI32(PopP(), value);
                    break;
                }

                case Opcode.StI64 or Opcode.StUI64:
                {
                    var value = PopL();
                    SetI64(PopP(), value);
                    break;
                }

                case Opcode.StP or Opcode.StUP:
                {
                    var value = PopP();
                    SetPointer(PopP(), value);
                    break;
                }

                case Opcode.StAgg or Opcode.StAggW:
                {
                    var bytes = op == Opcode.StAgg ? code[operand] : U16At(code, operand);
                    var cells = (bytes + 3) / 4;
                    _sp -= 4L * cells;
                    var value = _sp;
                    Move(PopP(), value, bytes);
                    break;
                }

                case Opcode.StRI8:
                {
                    var address = PopP();
                    SetU8(address, (byte)PopI());
                    break;
                }

                case Opcode.StRI16:
                {
                    var address = PopP();
                    SetU16(address, (ushort)PopI());
                    break;
                }

                case Opcode.StRI32:
                {
                    var address = PopP();
                    SetI32(address, PopI());
                    break;
                }

                case Opcode.StRI64:
                {
                    var address = PopP();
                    SetI64(address, PopL());
                    break;
                }

                case Opcode.StRP:
                {
                    var address = PopP();
                    SetPointer(address, PopP());
                    break;
                }

                case Opcode.StRAgg or Opcode.StRAggW:
                {
                    var bytes = op == Opcode.StRAgg ? code[operand] : U16At(code, operand);
                    var address = PopP();
                    _sp -= 4L * ((bytes + 3) / 4);
                    Move(address, _sp, bytes);
                    break;
                }

                case Opcode.StRFI32:
                {
                    var address = PopP() + code[operand];
                    SetI32(address, PopI());
                    break;
                }

                case Opcode.StRFP:
                {
                    var address = PopP() + code[operand];
                    SetPointer(address, PopP());
                    break;
                }

                case Opcode.AddrOff:
                    PushP(PopP() + code[operand]);
                    break;
                case Opcode.AddrOffW:
                    PushP(PopP() + U16At(code, operand));
                    break;
                case Opcode.AddrSub:
                    PushP(PopP() - code[operand]);
                    break;
                case Opcode.AddrIdx or Opcode.AddrIdxW:
                {
                    long size = op == Opcode.AddrIdx ? code[operand] : U16At(code, operand);
                    var index = PopI();
                    PushP(Wrap(PopP() + index * size));
                    break;
                }

                case Opcode.LdFI32:
                    PushI(I32(PopP() + code[operand]));
                    break;
                case Opcode.LdFP:
                    PushP(Pointer(PopP() + code[operand]));
                    break;

                // i32 arithmetic
                case >= Opcode.AddI32 and <= Opcode.ShrUI32:
                {
                    var b = PopI();
                    var a = PopI();
                    PushI(ArithmeticI32(op, a, b));
                    break;
                }

                case Opcode.AddI32S8:
                    PushI(unchecked(PopI() + (sbyte)code[operand]));
                    break;
                case Opcode.EqzI32:
                    PushI(PopI() == 0 ? 1 : 0);
                    break;

                case >= Opcode.AddI64 and <= Opcode.ShrUI64:
                {
                    var b = PopL();
                    var a = PopL();
                    PushL(ArithmeticI64(op, a, b));
                    break;
                }

                case >= Opcode.AddF32 and <= Opcode.RemF32:
                {
                    var b = PopF();
                    var a = PopF();
                    PushF(op switch
                    {
                        Opcode.AddF32 => a + b,
                        Opcode.SubF32 => a - b,
                        Opcode.MulF32 => a * b,
                        Opcode.DivF32 => a / b,
                        _ => a % b,
                    });
                    break;
                }

                case >= Opcode.AddF64 and <= Opcode.RemF64:
                {
                    var b = PopD();
                    var a = PopD();
                    PushD(op switch
                    {
                        Opcode.AddF64 => a + b,
                        Opcode.SubF64 => a - b,
                        Opcode.MulF64 => a * b,
                        Opcode.DivF64 => a / b,
                        _ => a % b,
                    });
                    break;
                }

                case >= Opcode.EqI32 and <= Opcode.GeUI32:
                {
                    var b = PopI();
                    var a = PopI();
                    PushI(CompareI32(op - Opcode.EqI32, a, b) ? 1 : 0);
                    break;
                }

                case >= Opcode.EqI64 and <= Opcode.GeUI64:
                {
                    var b = PopL();
                    var a = PopL();
                    PushI(CompareI64(op - Opcode.EqI64, a, b) ? 1 : 0);
                    break;
                }

                case >= Opcode.EqF32 and <= Opcode.GeF32:
                {
                    var b = PopF();
                    var a = PopF();
                    PushI(CompareFloat(op - Opcode.EqF32, a, b) ? 1 : 0);
                    break;
                }

                case >= Opcode.EqF64 and <= Opcode.GeF64:
                {
                    var b = PopD();
                    var a = PopD();
                    PushI(CompareFloat(op - Opcode.EqF64, a, b) ? 1 : 0);
                    break;
                }

                // conversions
                case Opcode.Sext8:
                    PushI((sbyte)PopI());
                    break;
                case Opcode.Sext16:
                    PushI((short)PopI());
                    break;
                case Opcode.Zext8:
                    PushI((byte)PopI());
                    break;
                case Opcode.Zext16:
                    PushI((ushort)PopI());
                    break;
                case Opcode.I2L:
                    PushL(PopI());
                    break;
                case Opcode.U2L:
                    PushL((uint)PopI());
                    break;
                case Opcode.L2I:
                    PushI((int)PopL());
                    break;
                case Opcode.I2F:
                    PushF(PopI());
                    break;
                case Opcode.U2F:
                    PushF((uint)PopI());
                    break;
                case Opcode.L2F:
                    PushF(PopL());
                    break;
                case Opcode.UL2F:
                    PushF((ulong)PopL());
                    break;
                case Opcode.I2D:
                    PushD(PopI());
                    break;
                case Opcode.U2D:
                    PushD((uint)PopI());
                    break;
                case Opcode.L2D:
                    PushD(PopL());
                    break;
                case Opcode.UL2D:
                    PushD((ulong)PopL());
                    break;
                case Opcode.F2I:
                    PushI((int)PopF());
                    break;
                case Opcode.F2U:
                    PushI((int)(uint)PopF());
                    break;
                case Opcode.F2L:
                    PushL((long)PopF());
                    break;
                case Opcode.F2UL:
                    PushL((long)(ulong)PopF());
                    break;
                case Opcode.D2I:
                    PushI((int)PopD());
                    break;
                case Opcode.D2U:
                    PushI((int)(uint)PopD());
                    break;
                case Opcode.D2L:
                    PushL((long)PopD());
                    break;
                case Opcode.D2UL:
                    PushL((long)(ulong)PopD());
                    break;
                case Opcode.F2D:
                    PushD(PopF());
                    break;
                case Opcode.D2F:
                    PushF((float)PopD());
                    break;
                case Opcode.SatI8:
                    PushI(Math.Clamp(PopI(), sbyte.MinValue, sbyte.MaxValue));
                    break;
                case Opcode.SatU8:
                    PushI((sbyte)(byte)Math.Clamp(PopI(), 0, byte.MaxValue));
                    break;
                case Opcode.SatI16:
                    PushI(Math.Clamp(PopI(), short.MinValue, short.MaxValue));
                    break;
                case Opcode.SatU16:
                    PushI((short)(ushort)Math.Clamp(PopI(), 0, ushort.MaxValue));
                    break;

                default:
                    Fail($"System.InvalidProgramException: the opcode 0x{(int)op:X2} at {pc - 1} is not one the reference VM runs.");
                    break;
            }
        }
    }

    /// <summary>Calls <paramref name="callee"/>: its arguments, on top, start its frame (8-byte aligned), the rest zero.</summary>
    private int Call(int caller, int returnPc, int callee)
    {
        var entry = _image.Methods[callee];
        var argumentBytes = 4L * entry.ParameterCells;
        var resultAt = _sp - argumentBytes;
        var frame = (resultAt + 7) / 8 * 8;
        Move(frame, resultAt, argumentBytes);
        Fill(frame + argumentBytes, 0, 4L * entry.FrameCells - argumentBytes);
        _frames.Push(new Frame(caller, returnPc, _fp, resultAt));
        _fp = frame;
        _sp = frame + 4L * entry.FrameCells;
        if (_sp + 4L * entry.MaxStack > _stackEnd)
        {
            Stop("Stack overflow.\r\n", unchecked((int)0xC00000FD));
        }

        return callee;
    }

    private void CallExternal(int index)
    {
        var external = _image.Externals[index];
        var cells = external.ArgumentCells(PointerSize);
        var values = new long[external.Parameters.Count];
        var at = _sp - 4L * cells;
        for (var i = 0; i < values.Length; i++)
        {
            switch (external.Parameters[i])
            {
                case ExternalSignature.Int32 or ExternalSignature.Float32:
                    values[i] = I32(at);
                    at += 4;
                    break;
                case ExternalSignature.Int64 or ExternalSignature.Float64:
                    values[i] = I64(at);
                    at += 8;
                    break;
                case ExternalSignature.Pointer or ExternalSignature.NativeInt:
                    values[i] = PointerSize == 8 ? I64(at)
                        : external.Parameters[i] == ExternalSignature.Pointer ? (uint)I32(at) : I32(at);
                    at += PointerSize == 8 ? 8 : 4;
                    break;
                default:
                    Fail($"System.NotSupportedException: the external {_image.ExternalName(index)} takes a struct.");
                    break;
            }
        }

        _sp -= 4L * cells;
        var result = _externals[index](this, new VmArgs(values));
        switch (external.Returns)
        {
            case ExternalSignature.Int32 or ExternalSignature.Float32:
                PushI((int)result);
                break;
            case ExternalSignature.Int64 or ExternalSignature.Float64:
                PushL(result);
                break;
            case ExternalSignature.Pointer or ExternalSignature.NativeInt:
                PushP(result);
                break;
        }
    }

    private static int ArithmeticI32(Opcode op, int a, int b) => unchecked(op switch
    {
        Opcode.AddI32 => a + b,
        Opcode.SubI32 => a - b,
        Opcode.MulI32 => a * b,
        Opcode.DivI32 => b == 0 ? throw DivisionFailure(DivideByZero) : a == int.MinValue && b == -1 ? throw DivisionFailure(Overflow) : a / b,
        Opcode.DivUI32 => b == 0 ? throw DivisionFailure(DivideByZero) : (int)((uint)a / (uint)b),
        Opcode.RemI32 => b == 0 ? throw DivisionFailure(DivideByZero) : a == int.MinValue && b == -1 ? throw DivisionFailure(Overflow) : a % b,
        Opcode.RemUI32 => b == 0 ? throw DivisionFailure(DivideByZero) : (int)((uint)a % (uint)b),
        Opcode.AndI32 => a & b,
        Opcode.OrI32 => a | b,
        Opcode.XorI32 => a ^ b,
        Opcode.ShlI32 => a << (b & 31),
        Opcode.ShrI32 => a >> (b & 31),
        _ => (int)((uint)a >> (b & 31)),
    });

    private static long ArithmeticI64(Opcode op, long a, long b) => unchecked(op switch
    {
        Opcode.AddI64 => a + b,
        Opcode.SubI64 => a - b,
        Opcode.MulI64 => a * b,
        Opcode.DivI64 => b == 0 ? throw DivisionFailure(DivideByZero) : a == long.MinValue && b == -1 ? throw DivisionFailure(Overflow) : a / b,
        Opcode.DivUI64 => b == 0 ? throw DivisionFailure(DivideByZero) : (long)((ulong)a / (ulong)b),
        Opcode.RemI64 => b == 0 ? throw DivisionFailure(DivideByZero) : a == long.MinValue && b == -1 ? throw DivisionFailure(Overflow) : a % b,
        Opcode.RemUI64 => b == 0 ? throw DivisionFailure(DivideByZero) : (long)((ulong)a % (ulong)b),
        Opcode.AndI64 => a & b,
        Opcode.OrI64 => a | b,
        Opcode.XorI64 => a ^ b,
        Opcode.ShlI64 => a << (int)(b & 63),
        Opcode.ShrI64 => a >> (int)(b & 63),
        _ => (long)((ulong)a >> (int)(b & 63)),
    });

    /// <summary>A division's failure, which <see cref="Execute"/>'s caller turns into the program's stop.</summary>
    private static DivisionException DivisionFailure(string message) => new(message);

    private sealed class DivisionException(string message) : Exception(message);

    private static bool CompareI32(int comparison, int a, int b) => comparison switch
    {
        0 => a == b,
        1 => a != b,
        2 => a < b,
        3 => a <= b,
        4 => a > b,
        5 => a >= b,
        6 => (uint)a < (uint)b,
        7 => (uint)a <= (uint)b,
        8 => (uint)a > (uint)b,
        _ => (uint)a >= (uint)b,
    };

    private static bool CompareI64(int comparison, long a, long b) => comparison switch
    {
        0 => a == b,
        1 => a != b,
        2 => a < b,
        3 => a <= b,
        4 => a > b,
        5 => a >= b,
        6 => (ulong)a < (ulong)b,
        7 => (ulong)a <= (ulong)b,
        8 => (ulong)a > (ulong)b,
        _ => (ulong)a >= (ulong)b,
    };

    private static bool CompareFloat(int comparison, double a, double b) => comparison switch
    {
        0 => a == b,
        1 => a != b,
        2 => a < b,
        3 => a <= b,
        4 => a > b,
        _ => a >= b,
    };

    /// <summary>The bytes of an array value (TIR's ChipSharp.Array { ptr data, i32 length }) on the stack.</summary>
    private long ArrayValueBytes => 4L * (((PointerSize + 4 + PointerSize - 1) / PointerSize * PointerSize + 3) / 4);

    private long Wrap(long address) => PointerSize == 8 ? address : (uint)address;

    private void Check()
    {
        if (_sp > _stackEnd)
        {
            Stop("Stack overflow.\r\n", unchecked((int)0xC00000FD));
        }
    }

    private void PushI(int value)
    {
        SetI32(_sp, value);
        _sp += 4;
    }

    private int PopI()
    {
        _sp -= 4;
        return I32(_sp);
    }

    private void PushL(long value)
    {
        SetI64(_sp, value);
        _sp += 8;
    }

    private long PopL()
    {
        _sp -= 8;
        return I64(_sp);
    }

    private void PushP(long value)
    {
        if (PointerSize == 8)
        {
            PushL(value);
        }
        else
        {
            PushI((int)value);
        }
    }

    private long PopP() => PointerSize == 8 ? PopL() : (uint)PopI();

    private void PushF(float value) => PushI(BitConverter.SingleToInt32Bits(value));

    private float PopF() => BitConverter.Int32BitsToSingle(PopI());

    private void PushD(double value) => PushL(BitConverter.DoubleToInt64Bits(value));

    private double PopD() => BitConverter.Int64BitsToDouble(PopL());

    private static int U16At(byte[] code, int at) => BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(at));

    private static long U32At(byte[] code, int at) => BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(at));
}
