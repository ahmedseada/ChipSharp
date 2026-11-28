using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace ChipSharp.Bytecode.Vm;

/// <summary>How a run of the reference VM went: what the program wrote, its exit code, and what it wrote on standard error.</summary>
public sealed record VmRun(byte[] Output, int ExitCode, string Errors)
{
    public string Text => Encoding.UTF8.GetString(Output);
}

/// <summary>How the reference VM runs an image.</summary>
public sealed record VmOptions
{
    /// <summary>The bytes of the VM's stack: the frames and operand stacks of the methods running.</summary>
    public int StackSize { get; init; } = 16 << 20;

    /// <summary>The most bytes the heap may grow to.</summary>
    public long HeapLimit { get; init; } = 1L << 30;

    /// <summary>What Console.Read reads (when <see cref="InputReader"/> is null).</summary>
    public string Input { get; init; } = "";

    /// <summary>Where Console.Read reads from, a char at a time when the program asks for one; null for <see cref="Input"/>.</summary>
    public TextReader? InputReader { get; init; }

    /// <summary>The most instructions it runs before it gives up (a program that never ends); 0 for no limit.</summary>
    public long InstructionLimit { get; init; }
}

/// <summary>
/// ChipSharp bytecode's reference VM, in C#: runs an image on the PC as the C VM runs it on a chip, to check the emitter
/// apart from the C VM. Its memory is one array of bytes, little-endian, whose indexes are the image's addresses (the
/// first 64 KB are never used, so that null is never an object): the constant data, relocated, the runtime's string
/// descriptors, the statics, the stack and the heap. The runtime's functions are C# (<see cref="VmRuntime"/>), the
/// console's output is collected as UTF-16 and written as UTF-8 as .NET's console writes it, and a failure ends the run
/// with exit code 1, as on the PC. The heap only grows: the programs it runs are short.
/// </summary>
public sealed partial class ReferenceVm : IVmHost
{
    private const long NullPage = 0x10000;

    private readonly BytecodeImage _image;
    private readonly VmOptions _options;
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _errors = new();
    private readonly VmFunction[] _externals;
    private readonly long[] _methodCode;
    private byte[] _memory;
    private long _constBase;
    private long _staticsBase;
    private long _stackBase;
    private long _stackEnd;
    private long _heapNext;
    private long _heapStart;
    private int _inputAt;

    private ReferenceVm(BytecodeImage image, VmOptions options)
    {
        _image = image;
        _options = options;
        if (image.PointerSize == 2)
        {
            throw new NotSupportedException("The reference VM runs images of 4-byte and 8-byte pointers.");
        }

        if (image.BigEndian)
        {
            throw new NotSupportedException("The reference VM runs little-endian images.");
        }

        PointerSize = image.PointerSize;
        ArrayLengthOffset = PointerSize;
        ArrayDataOffset = (PointerSize + 4 + 7) / 8 * 8;
        _memory = new byte[1 << 20];
        _methodCode = [.. image.Methods.Select(m => (long)(image.CodeOffset + m.CodeOffset))];
        _externals = new VmFunction[image.Externals.Count];
        Load();
        for (var i = 0; i < _externals.Length; i++)
        {
            var name = image.ExternalName(i);
            _externals[i] = VmRuntime.Find(name) ?? ((host, _) =>
                VmRuntime.Stop(host, $"System.NotSupportedException: the reference VM has no runtime function {name}."));
        }
    }

    public int PointerSize { get; }

    public int ArrayLengthOffset { get; }

    public int ArrayDataOffset { get; }

    public long StringType { get; private set; }

    public long WideStringType { get; private set; }

    /// <summary>Runs the image: its entry method, after the statics and the heap are set up.</summary>
    public static VmRun Run(byte[] image, VmOptions? options = null)
    {
        var vm = new ReferenceVm(BytecodeImage.Read(image), options ?? new VmOptions());
        int exitCode;
        try
        {
            exitCode = vm.Execute();
        }
        catch (VmExit exit)
        {
            exitCode = exit.ExitCode;
        }
        catch (DivisionException failure)
        {
            vm._errors.Append("Unhandled exception. ").Append(failure.Message).AppendLine();
            exitCode = 1;
        }

        return new VmRun(vm.Utf8Output(), exitCode, vm._errors.ToString());
    }

    // ---- memory ----

    private void Load()
    {
        var image = _image;
        var at = NullPage;
        _constBase = at;
        at = Reserve(at, image.ConstSize);
        var poolBase = at;
        at = Reserve(at, image.PoolCount * 8L);
        image.Bytes.AsSpan(image.ConstOffset, image.ConstSize).CopyTo(_memory.AsSpan((int)_constBase));
        image.Bytes.AsSpan(image.PoolOffset, image.PoolCount * 8).CopyTo(_memory.AsSpan((int)poolBase));
        _poolBase = poolBase;

        // the runtime's data: the two string descriptors, laid out as TirTypeDescriptor says, and their name
        var descriptorSize = 4 * 4 + 6 * PointerSize;
        var name = at;
        at = Reserve(at, 16);
        Encoding.ASCII.GetBytes("System.String\0").CopyTo(_memory.AsSpan((int)name));
        StringType = at;
        at = Reserve(at, descriptorSize);
        WideStringType = at;
        at = Reserve(at, descriptorSize);
        foreach (var (descriptor, elementSize) in new[] { (StringType, 1), (WideStringType, 2) })
        {
            SetI32(descriptor, ArrayDataOffset);
            SetI32(descriptor + 4, elementSize);
            SetI32(descriptor + 8, 1);
            SetPointer(descriptor + 16 + 2 * PointerSize, name);
        }

        _symbols = [.. image.DataSymbols.Select(index => index < BytecodeAbi.DataSymbols.Count
            ? BytecodeAbi.DataSymbols[index] switch
            {
                "chipsharp_string_type" => StringType,
                "chipsharp_wide_string_type" => WideStringType,
                _ => 0,
            }
            : 0)];

        // the relocations of the constant data
        foreach (var (offset, kind) in image.Relocations)
        {
            var field = _constBase + offset;
            var value = Pointer(field);
            SetPointer(field, kind switch
            {
                RelocationKind.Const => _constBase + value,
                RelocationKind.Statics => 0, // set below, once the statics are placed
                RelocationKind.Symbol => _symbols[value],
                _ => FunctionWord((int)value),
            });
        }

        _staticsBase = at;
        at = Reserve(at, image.StaticsSize);
        image.Bytes.AsSpan(image.StaticsInitOffset, image.StaticsInitSize).CopyTo(_memory.AsSpan((int)_staticsBase));
        foreach (var (offset, kind) in image.Relocations.Where(r => r.Kind == RelocationKind.Statics))
        {
            var field = _constBase + offset;
            SetPointer(field, _staticsBase + Pointer(image.Bytes.AsSpan(image.ConstOffset + (int)offset)));
        }

        _stackBase = at;
        at = Reserve(at, _options.StackSize);
        _stackEnd = at;
        _heapStart = at;
        _heapNext = at;
    }

    private long _poolBase;
    private long[] _symbols = [];

    private long Reserve(long at, long bytes)
    {
        var end = (at + bytes + 7) / 8 * 8;
        Grow(end);
        return end;
    }

    private void Grow(long end)
    {
        if (end <= _memory.Length)
        {
            return;
        }

        if (end > Array.MaxLength)
        {
            Fail("System.OutOfMemoryException: Insufficient memory to continue the execution of the program.");
        }

        var size = Math.Min(Math.Max(end, (long)_memory.Length * 2), Array.MaxLength);
        Array.Resize(ref _memory, (int)size);
    }

    private long FunctionWord(int method) => (PointerSize == 8 ? 0x7F00_0000_0000_0000L : 0xF000_0000L) + method;

    private int MethodOf(long word)
    {
        var method = word - FunctionWord(0);
        if (method < 0 || method >= _image.Methods.Count)
        {
            Fail($"System.ExecutionEngineException: CALLI of 0x{word:X}, which is no method's function word.");
        }

        return (int)method;
    }

    private Span<byte> At(long address, int bytes)
    {
        if (address < NullPage || address + bytes > _memory.Length)
        {
            Fail($"System.AccessViolationException: the program read or wrote {bytes} bytes at 0x{address:X}, outside its " +
                "memory.");
        }

        return _memory.AsSpan((int)address, bytes);
    }

    public byte U8(long address) => At(address, 1)[0];

    public ushort U16(long address) => BinaryPrimitives.ReadUInt16LittleEndian(At(address, 2));

    public int I32(long address) => BinaryPrimitives.ReadInt32LittleEndian(At(address, 4));

    public long I64(long address) => BinaryPrimitives.ReadInt64LittleEndian(At(address, 8));

    public long Pointer(long address) => PointerSize == 8 ? I64(address) : (uint)I32(address);

    private long Pointer(ReadOnlySpan<byte> bytes) => PointerSize == 8
        ? BinaryPrimitives.ReadInt64LittleEndian(bytes)
        : BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    public void SetU8(long address, byte value) => At(address, 1)[0] = value;

    public void SetU16(long address, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(At(address, 2), value);

    public void SetI32(long address, int value) => BinaryPrimitives.WriteInt32LittleEndian(At(address, 4), value);

    public void SetI64(long address, long value) => BinaryPrimitives.WriteInt64LittleEndian(At(address, 8), value);

    public void SetPointer(long address, long value)
    {
        if (PointerSize == 8)
        {
            SetI64(address, value);
        }
        else
        {
            SetI32(address, (int)value);
        }
    }

    /// <summary>Copies <paramref name="bytes"/> bytes, as memmove does (the two may overlap).</summary>
    public void Move(long to, long from, long bytes)
    {
        if (bytes > 0)
        {
            At(from, (int)bytes).CopyTo(At(to, (int)bytes));
        }
    }

    public void Fill(long to, byte value, long bytes)
    {
        if (bytes > 0)
        {
            At(to, (int)bytes).Fill(value);
        }
    }

    // ---- the heap ----

    /// <summary>The bytes the objects made so far take, each rounded up to 8.</summary>
    public long HeapUsed => _heapNext - _heapStart;

    private long Allocate(long bytes)
    {
        var size = Math.Max(8, (bytes + 7) / 8 * 8);
        if (_heapNext + size - _heapStart > _options.HeapLimit)
        {
            Fail("System.OutOfMemoryException: Insufficient memory to continue the execution of the program.");
        }

        var address = _heapNext;
        Grow(address + size);
        _heapNext += size;
        return address;
    }

    public long NewObject(long descriptor)
    {
        var size = (uint)I32(descriptor);
        var address = Allocate(size);
        SetPointer(address, descriptor);
        return address;
    }

    public long NewArray(long descriptor, int length)
    {
        if (length < 0)
        {
            Fail("System.OverflowException: Arithmetic operation resulted in an overflow.");
        }

        var elementSize = (uint)I32(descriptor + 4);
        var address = Allocate(ArrayDataOffset + (long)length * elementSize);
        SetPointer(address, descriptor);
        SetI32(address + ArrayLengthOffset, length);
        return address;
    }

    // ---- text ----

    public string? ReadString(long address)
    {
        if (address == 0)
        {
            return null;
        }

        var length = I32(address + ArrayLengthOffset);
        var wide = Pointer(address) == WideStringType || I32(Pointer(address) + 4) == 2;
        var chars = new char[length];
        var data = address + ArrayDataOffset;
        for (var i = 0; i < length; i++)
        {
            chars[i] = wide ? (char)U16(data + 2 * i) : (char)U8(data + i);
        }

        return new string(chars);
    }

    public long MakeString(ReadOnlySpan<char> text)
    {
        var wide = false;
        foreach (var c in text)
        {
            wide |= c >= 0x100;
        }

        var address = NewArray(wide ? WideStringType : StringType, text.Length);
        var data = address + ArrayDataOffset;
        for (var i = 0; i < text.Length; i++)
        {
            if (wide)
            {
                SetU16(data + 2 * i, text[i]);
            }
            else
            {
                SetU8(data + i, (byte)text[i]);
            }
        }

        return address;
    }

    public string CString(long address)
    {
        var bytes = new List<byte>();
        for (var at = address; U8(at) != 0; at++)
        {
            bytes.Add(U8(at));
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }

    public string TypeName(long descriptor) => CString(Pointer(descriptor + 16 + 2L * PointerSize));

    public void Write(ReadOnlySpan<char> text) => _output.Append(text);

    public int ReadConsole() => _options.InputReader is { } reader ? reader.Read()
        : _inputAt < _options.Input.Length ? _options.Input[_inputAt++] : -1;

    [DoesNotReturn]
    public void Fail(string message)
    {
        _errors.Append("Unhandled exception. ").Append(message).Append("\r\n");
        throw new VmExit(1);
    }

    /// <summary>Stops the program with the text a native runtime writes for it (e.g. "Stack overflow.") and the exit code.</summary>
    [DoesNotReturn]
    public void Stop(string text, int exitCode)
    {
        _errors.Append(text);
        throw new VmExit(exitCode);
    }

    /// <summary>The console's output as UTF-8, as .NET's console writes it: a lone surrogate is U+FFFD, one at the end is dropped.</summary>
    private byte[] Utf8Output()
    {
        var text = _output.ToString();
        if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
        {
            text = text[..^1];
        }

        return new UTF8Encoding(false).GetBytes(text);
    }

    private sealed class VmExit(int exitCode) : Exception($"The program stopped with exit code {exitCode}.")
    {
        public int ExitCode { get; } = exitCode;
    }
}
