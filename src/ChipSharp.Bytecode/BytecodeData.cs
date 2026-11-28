using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>Where a global is: in the constant data or in the statics, at a byte offset.</summary>
internal readonly record struct Place(bool Constant, long Offset);

/// <summary>A relocation of the constant data: the offset of its pointer-sized field and its kind.</summary>
internal readonly record struct Relocation(long Offset, RelocationKind Kind);

/// <summary>
/// The image's data, laid out for the target as the native code generators lay it out (<see cref="TirLayout"/>, the
/// descriptors as <see cref="TirTypeDescriptor"/> says): the constant data, relocation-free first (constant bytes and
/// tables, the descriptors' reference offsets and names), then what holds addresses (descriptors with their interface
/// maps and method tables, constant objects such as string literals, objects with fields); the statics (the variable
/// globals, those that start with a value first); the roots (the runs of refs in the statics); the pool of 8-byte
/// constants (filled while the methods are written).
/// </summary>
internal sealed class BytecodeData
{
    private readonly EmitContext _context;
    private readonly Dictionary<long, int> _poolIndex = [];

    private BytecodeData(EmitContext context)
    {
        _context = context;
    }

    public byte[] Const { get; private set; } = [];

    /// <summary>Where in <see cref="Const"/> the part with relocations starts.</summary>
    public long ConstRelocatedStart { get; private set; }

    public List<Relocation> Relocations { get; } = [];

    public Dictionary<TirGlobal, Place> Globals { get; } = [];

    /// <summary>Where each descriptor the image defines is in the constant data.</summary>
    public Dictionary<TirTypeDescriptor, long> Types { get; } = [];

    public long StaticsSize { get; private set; }

    /// <summary>The statics' first bytes, as they start (the rest start at zero).</summary>
    public byte[] StaticsInit { get; private set; } = [];

    public List<(long Offset, long Count)> Roots { get; } = [];

    /// <summary>The pool's entries, as 8-byte values (written in the target's byte order).</summary>
    public List<long> Pool { get; } = [];

    /// <summary>The index of the pool entry of the 8 bytes <paramref name="bits"/>, added when new.</summary>
    public int PoolIndex(long bits)
    {
        if (!_poolIndex.TryGetValue(bits, out var index))
        {
            index = Pool.Count;
            Pool.Add(bits);
            _poolIndex[bits] = index;
        }

        return index;
    }

    public static BytecodeData Build(EmitContext context)
    {
        var data = new BytecodeData(context);
        data.LayOutConst();
        data.LayOutStatics();
        return data;
    }

    private void LayOutConst()
    {
        var layout = _context.Layout;
        var word = _context.PointerSize;
        var wordAlign = layout.AlignmentOf(TirType.Ptr);
        var items = new List<(int Align, long Size, Action<ConstWriter> Write)>();
        var offsets = new List<long>();

        // where an item will be, once laid out: the index of its entry
        int Add(int align, long size, Action<ConstWriter> write)
        {
            items.Add((Math.Max(align, 1), size, write));
            return items.Count - 1;
        }

        long At(int item) => offsets[item];

        // the relocation-free part: constant bytes and tables, and the descriptors' references and names
        var globalItems = new Dictionary<TirGlobal, int>();
        foreach (var global in _context.Globals.Where(g => g.IsConstant && g.ObjectType is null && g.Header is null))
        {
            var g = global;
            globalItems[g] = Add(layout.AlignmentOf(g.Type), layout.SizeOf(g.Type), w =>
            {
                if (g.Data is { } bytes)
                {
                    w.Bytes([.. bytes]);
                }
                else if (g.Elements is { } elements)
                {
                    foreach (var element in elements)
                    {
                        w.Bytes(_context.Bytes(element));
                    }
                }
            });
        }

        var referenceItems = new Dictionary<TirTypeDescriptor, int>();
        var nameItems = new Dictionary<TirTypeDescriptor, int>();
        var internalTypes = _context.Types.Where(type => type.ExternalSymbol is null).ToList();
        foreach (var type in internalTypes)
        {
            var references = References(type);
            if (references.Count > 0)
            {
                referenceItems[type] = Add(layout.AlignmentOf(TirType.I32), references.Count * 4L, w =>
                {
                    foreach (var offset in references)
                    {
                        w.Integer(offset, 4);
                    }
                });
            }

            var name = Encoding.UTF8.GetBytes((type.RuntimeName ?? type.Name) + "\0");
            nameItems[type] = Add(1, name.Length, w => w.Bytes(name));
        }

        var relocatedFirst = items.Count;

        // the part with addresses: descriptors (with their interface maps), constant objects, objects with fields
        var descriptor = TirTypeDescriptor.Layout;
        var fieldOffsets = layout.OffsetsOf(descriptor);
        var typeItems = new Dictionary<TirTypeDescriptor, int>();
        var interfaceItems = new Dictionary<TirTypeDescriptor, (int Map, int[] Tables)>();
        foreach (var type in internalTypes)
        {
            var t = type;
            if (t.Interfaces.Count > 0)
            {
                var tables = t.Interfaces.Select(entry => Add(wordAlign, entry.Methods.Count * (long)word, w =>
                {
                    foreach (var method in entry.Methods)
                    {
                        w.Method(method);
                    }
                })).ToArray();
                var map = Add(wordAlign, t.Interfaces.Count * 2L * word, w =>
                {
                    for (var i = 0; i < t.Interfaces.Count; i++)
                    {
                        w.Type(t.Interfaces[i].Interface);
                        w.ConstAddress(At(interfaceItems[t].Tables[i]));
                    }
                });
                interfaceItems[t] = (map, tables);
            }

            var size = fieldOffsets[TirTypeDescriptor.VirtualsField] + t.VirtualMethods.Count * (long)word;
            typeItems[t] = Add(layout.AlignmentOf(descriptor), size, w =>
            {
                var (objectSize, elementSize, flags) = t.Kind switch
                {
                    TirTypeDescriptorKind.Class => (layout.SizeOf(t.ObjectType!), 0L, 0),
                    TirTypeDescriptorKind.Array => (layout.ArrayDataOffset, layout.SizeOf(t.ElementType!), 1),
                    _ => (0L, 0L, 2),
                };
                var start = w.Position;
                w.At(start + fieldOffsets[0]).Integer(objectSize, 4);
                w.At(start + fieldOffsets[1]).Integer(elementSize, 4);
                w.At(start + fieldOffsets[2]).Integer(flags, 4);
                w.At(start + fieldOffsets[3]).Integer(References(t).Count, 4);
                w.At(start + fieldOffsets[4]);
                if (referenceItems.TryGetValue(t, out var references))
                {
                    w.ConstAddress(At(references));
                }

                w.At(start + fieldOffsets[5]);
                if ((t.Base ?? t.ElementDescriptor) is { } linked)
                {
                    w.Type(linked);
                }

                w.At(start + fieldOffsets[6]).ConstAddress(At(nameItems[t]));
                w.At(start + fieldOffsets[7]);
                if (interfaceItems.TryGetValue(t, out var interfaces))
                {
                    w.ConstAddress(At(interfaces.Map));
                }

                w.At(start + fieldOffsets[8]).Integer(t.Interfaces.Count, 4);
                w.At(start + fieldOffsets[9]).Integer(t.VirtualMethods.Count, 4);
                w.At(start + fieldOffsets[TirTypeDescriptor.VirtualsField]);
                foreach (var method in t.VirtualMethods)
                {
                    w.Method(method);
                }
            });
        }

        foreach (var global in _context.Globals.Where(g => g.ObjectType is not null || g.Header is not null))
        {
            var g = global;
            if (g.ObjectType is { } arrayType)
            {
                var bytes = g.Data!;
                var align = Math.Max(layout.AlignmentOf(TirType.Ptr), layout.AlignmentOf(TirType.I32));
                globalItems[g] = Add(align, layout.ArrayDataOffset + bytes.Count, w =>
                {
                    var start = w.Position;
                    w.Type(arrayType);
                    w.At(start + layout.ArrayLengthOffset).Integer(g.ObjectLength, 4);
                    w.At(start + layout.ArrayDataOffset).Bytes([.. bytes]);
                });
                continue;
            }

            var structType = (TirStructType)g.Type;
            var offsets2 = layout.OffsetsOf(structType);
            globalItems[g] = Add(layout.AlignmentOf(structType), layout.SizeOf(structType), w =>
            {
                var start = w.Position;
                w.Type(g.Header!);
                for (var i = 1; i < structType.Fields.Count; i++)
                {
                    w.At(start + offsets2[i]);
                    switch (g.FieldValues?[i - 1])
                    {
                        case TirConst constant:
                            w.Bytes(_context.Bytes(constant));
                            break;
                        case TirGlobalAddress address:
                            w.ConstAddress(At(globalItems[address.Global]));
                            break;
                        case TirTypeAddress address:
                            w.Type(address.TypeDescriptor);
                            break;
                    }
                }
            });
        }

        // the offsets, in order; the relocated part starts at a multiple of 8
        long position = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (i == relocatedFirst)
            {
                position = Align(position, 8);
                ConstRelocatedStart = position;
            }

            position = Align(position, items[i].Align);
            offsets.Add(position);
            position += items[i].Size;
        }

        if (relocatedFirst == items.Count)
        {
            ConstRelocatedStart = Align(position, 8);
        }

        var bytesOut = new byte[Align(position, 8)];
        var writer = new ConstWriter(_context, bytesOut, Relocations, type => Types[type]);
        foreach (var (type, item) in typeItems)
        {
            Types[type] = offsets[item];
        }

        for (var i = 0; i < items.Count; i++)
        {
            writer.At(offsets[i]);
            items[i].Write(writer);
        }

        foreach (var (global, item) in globalItems)
        {
            Globals[global] = new Place(true, offsets[item]);
        }

        Const = bytesOut;
        Relocations.Sort((a, b) => a.Offset.CompareTo(b.Offset));
    }

    private void LayOutStatics()
    {
        var layout = _context.Layout;
        var variables = _context.Globals.Where(g => !g.IsConstant).ToList();
        var ordered = variables.Where(g => g.InitialValue is not null || g.Elements is not null)
            .Concat(variables.Where(g => g.InitialValue is null && g.Elements is null)).ToList();
        long position = 0;
        var init = new List<byte>();
        foreach (var global in ordered)
        {
            position = Align(position, layout.AlignmentOf(global.Type));
            Globals[global] = new Place(false, position);
            var size = layout.SizeOf(global.Type);
            if (global.InitialValue is not null || global.Elements is not null)
            {
                while (init.Count < position)
                {
                    init.Add(0);
                }

                if (global.InitialValue is { } initial)
                {
                    init.AddRange(_context.Bytes(initial));
                }
                else
                {
                    foreach (var element in global.Elements!)
                    {
                        init.AddRange(_context.Bytes(element));
                    }
                }
            }

            var references = layout.ReferenceOffsets(global.Type);
            for (var i = 0; i < references.Count;)
            {
                var run = 1;
                while (i + run < references.Count && references[i + run] == references[i] + run * _context.PointerSize)
                {
                    run++;
                }

                Roots.Add((position + references[i], run));
                i += run;
            }

            position += size;
        }

        StaticsSize = Align(position, 8);
        StaticsInit = [.. init];
    }

    /// <summary>Where the refs of an object (a class) or of one element (an array) are, as the collector reads them.</summary>
    private IReadOnlyList<long> References(TirTypeDescriptor type) => type.Kind switch
    {
        TirTypeDescriptorKind.Class => _context.Layout.ReferenceOffsets(type.ObjectType!),
        TirTypeDescriptorKind.Array => _context.Layout.ReferenceOffsets(type.ElementType!),
        _ => [],
    };

    public static long Align(long value, long alignment) => (value + alignment - 1) / alignment * alignment;

    /// <summary>Writes the constant data's items into its bytes, recording the relocations of the addresses.</summary>
    private sealed class ConstWriter(EmitContext context, byte[] bytes, List<Relocation> relocations,
        Func<TirTypeDescriptor, long> typeOffset)
    {
        public long Position { get; private set; }

        public ConstWriter At(long position)
        {
            Position = position;
            return this;
        }

        public void Bytes(byte[] value)
        {
            value.CopyTo(bytes, Position);
            Position += value.Length;
        }

        public ConstWriter Integer(long value, int size)
        {
            context.Write(bytes.AsSpan((int)Position, size), value, size);
            Position += size;
            return this;
        }

        public void ConstAddress(long offset) => Pointer(offset, RelocationKind.Const);

        public void Type(TirTypeDescriptor type)
        {
            if (type.ExternalSymbol is { } symbol)
            {
                Pointer(context.DataSymbolIndex(symbol), RelocationKind.Symbol);
            }
            else
            {
                Pointer(typeOffset(type), RelocationKind.Const);
            }
        }

        public void Method(TirFunction? method)
        {
            if (method is null)
            {
                Position += context.PointerSize;
                return;
            }

            Pointer(context.MethodIndex[method], RelocationKind.Method);
        }

        private void Pointer(long value, RelocationKind kind)
        {
            relocations.Add(new Relocation(Position, kind));
            Integer(value, context.PointerSize);
        }
    }
}
