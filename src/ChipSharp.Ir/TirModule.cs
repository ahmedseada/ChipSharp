namespace ChipSharp.Ir;

/// <summary>
/// A whole program in ChipSharp's intermediate representation (TIR): what the shared frontend and
/// middle produce from the IL, and what every code generator consumes: its functions and its globals.
/// Check it with <see cref="TirVerifier"/> and dump it with <see cref="TirPrinter"/>.
/// </summary>
public sealed class TirModule
{
    private readonly List<TirFunction> _functions = [];
    private readonly List<TirGlobal> _globals = [];
    private readonly List<TirTypeDescriptor> _types = [];

    public TirModule(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }

    /// <summary>Every function, defined and external, in the order they were added.</summary>
    public IReadOnlyList<TirFunction> Functions => _functions;

    /// <summary>Every global variable, in the order they were added.</summary>
    public IReadOnlyList<TirGlobal> Globals => _globals;

    /// <summary>Every type descriptor (classes, arrays and interfaces of objects on the heap), in the order they were added.</summary>
    public IReadOnlyList<TirTypeDescriptor> TypeDescriptors => _types;

    /// <summary>The function the program starts with (C#'s <c>Main</c>). It must be a defined function of this module.</summary>
    public TirFunction? EntryPoint { get; set; }

    /// <summary>
    /// True when the program uses the heap: a function makes an object (<c>newobject</c>, <c>newarray</c>) or calls a
    /// runtime function that makes objects or works on the heap (<see cref="TirFunction.MakesObjects"/>, e.g. System.GC's).
    /// A program that does not needs no heap: neither memory for one nor the garbage collector's code.
    /// </summary>
    public bool UsesHeap => _functions.Any(function => function.Blocks.Any(block => block.Instructions.Any(instruction =>
        instruction is TirNewObject or TirNewArray or TirCall { Callee.MakesObjects: true })));

    /// <summary>
    /// True when the program catches exceptions: its try blocks with a catch set up handler frames
    /// (<see cref="TirFunction.ReturnsTwice"/>), its throws and the runtime's failures look for them. The code generators
    /// then build it with the runtime's part for that (src/ChipSharp.Runtime.Shared/chipsharp_catch.c). False (the
    /// default) for a program without a catch, whose throw stops it.
    /// </summary>
    public bool CatchesExceptions { get; set; }

    /// <summary>
    /// Adds a function with a body; add its blocks with <see cref="TirFunction.AddBlock"/>.
    /// The function exists before its body, so calls to it (even from itself) can be built first.
    /// </summary>
    /// <param name="name">The C# display name, e.g. "Program.Square". The code generator makes the symbol name.</param>
    /// <param name="returnType">What it returns; <see cref="TirType.Void"/> for nothing.</param>
    /// <param name="parameters">Name and type of each parameter, e.g. <c>("n", TirType.I32)</c>.</param>
    public TirFunction AddFunction(string name, TirType returnType,
        params IEnumerable<(string Name, TirType Type)> parameters) =>
        Add(new TirFunction(this, TirFunctionKind.Defined, name, returnType, parameters));

    /// <summary>Adds a function with no body that the runtime implements, e.g. a print routine.</summary>
    /// <param name="name">The C# display name, e.g. "ChipSharp.Runtime.Print".</param>
    /// <param name="returnType">What it returns; <see cref="TirType.Void"/> for nothing.</param>
    /// <param name="parameters">Name and type of each parameter, e.g. <c>("value", TirType.I32)</c>.</param>
    public TirFunction AddExternalFunction(string name, TirType returnType,
        params IEnumerable<(string Name, TirType Type)> parameters) =>
        Add(new TirFunction(this, TirFunctionKind.External, name, returnType, parameters));

    /// <summary>
    /// Adds a global variable, printed as <c>@name</c>. It starts at zero (every byte zero, for structs and arrays
    /// too) unless <paramref name="initialValue"/> is given.
    /// </summary>
    /// <param name="name">The C# display name, e.g. "Program.counter"; unique within the module.</param>
    /// <param name="type">What it holds: any type but void.</param>
    /// <param name="initialValue">
    /// The value it starts with: a constant of the global's type (so a scalar, never a ptr), made with
    /// <c>new TirConst(...)</c> and not added to any block. Null for zero.
    /// </param>
    public TirGlobal AddGlobal(string name, TirType type, TirConst? initialValue = null)
    {
        CheckNewGlobal(name);
        ArgumentNullException.ThrowIfNull(type);
        if (type == TirType.Void)
        {
            throw new TirException($"Module '{Name}': global @{name} cannot have type void.");
        }

        if (initialValue is not null && initialValue.Type != type)
        {
            throw new TirException($"Module '{Name}': global @{name} holds {type}, but its initial value is " +
                $"{initialValue.Type}.");
        }

        if (initialValue is { Block: { } block })
        {
            throw new TirException($"Module '{Name}': the initial value of global @{name}, " +
                $"'{TirPrinter.Print(initialValue)}', is an instruction of block '{block.Name}' of function " +
                $"'{block.Function.Name}'; give a constant that is in no block.");
        }

        var global = new TirGlobal(this, _globals.Count, name, type, initialValue, data: null);
        _globals.Add(global);
        return global;
    }

    /// <summary>
    /// Adds read-only data, printed as <c>constant [5 x i8] @name = c"hello"</c>: a global of type <c>[n x i8]</c>
    /// that holds <paramref name="data"/> from the start, and that nothing may write (the verifier refuses a store
    /// it can see). A code generator puts it with the code: in flash on a chip. Code reaches it through its address,
    /// like any global's.
    /// </summary>
    /// <param name="name">A display name, unique within the module among all globals, e.g. "&lt;text 0&gt;".</param>
    /// <param name="data">Its bytes: at least one.</param>
    public TirGlobal AddConstant(string name, IEnumerable<byte> data)
    {
        CheckNewGlobal(name);
        ArgumentNullException.ThrowIfNull(data);
        byte[] bytes = [.. data];
        if (bytes.Length == 0)
        {
            throw new TirException($"Module '{Name}': constant @{name} has no bytes; it needs at least one.");
        }

        var global = new TirGlobal(this, _globals.Count, name, new TirArrayType(TirType.I8, bytes.Length), null, bytes);
        _globals.Add(global);
        return global;
    }

    /// <summary>
    /// Adds a constant object, printed as <c>constant object string @&lt;text 0&gt; = 5, c"hello"</c>: an array object
    /// of <paramref name="type"/> that is read-only data (flash on a chip), never on the heap, so the garbage collector never
    /// marks it. Its header is the descriptor's address, its length field <paramref name="length"/>, and its elements
    /// (from <see cref="TirLayout.ArrayDataOffset"/>, as on the heap) <paramref name="elements"/>. Its address
    /// (<see cref="TirGlobalAddress"/>) is a ref, like any object's. C#'s string literals are such objects.
    /// </summary>
    /// <param name="name">A display name, unique within the module among all globals, e.g. "&lt;text 0&gt;".</param>
    /// <param name="type">The array type of the object, a descriptor of this module.</param>
    /// <param name="length">What its length field holds.</param>
    /// <param name="elements">The bytes of its elements, none too.</param>
    public TirGlobal AddConstantObject(string name, TirTypeDescriptor type, int length, IEnumerable<byte> elements)
    {
        CheckNewGlobal(name);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(elements);
        if (type.Module != this || !type.IsArray)
        {
            throw new TirException($"Module '{Name}': constant object @{name} must be of an array type of this module, " +
                $"not {type.Kind.ToString().ToLowerInvariant()} {type.Name}.");
        }

        byte[] bytes = [.. elements];
        var global = new TirGlobal(this, _globals.Count, name, new TirArrayType(TirType.I8, Math.Max(bytes.Length, 1)), null,
            bytes, objectType: type, objectLength: length);
        _globals.Add(global);
        return global;
    }

    /// <summary>
    /// Adds the descriptor of a class, printed as <c>type Program.Node = class Program.Node : System.Object</c>: its
    /// objects are laid out as <paramref name="objectType"/>, whose first field is the header and whose next fields are
    /// those of <paramref name="baseType"/>'s object type, in order (see <see cref="TirTypeDescriptor.ObjectStruct"/>).
    /// </summary>
    /// <param name="name">The C# name, e.g. "Program.Node"; unique among the module's descriptors.</param>
    /// <param name="objectType">The object type: the header (<see cref="TirTypeDescriptor.HeaderField"/>, a ptr), then the fields.</param>
    /// <param name="baseType">The base class, a class of this module; null for none (System.Object).</param>
    public TirTypeDescriptor AddClass(string name, TirStructType objectType, TirTypeDescriptor? baseType = null)
    {
        CheckNewType(name);
        ArgumentNullException.ThrowIfNull(objectType);
        if (objectType.Fields[0] is not { Name: TirTypeDescriptor.HeaderField } header || header.Type != TirType.Ptr)
        {
            throw new TirException($"Module '{Name}': class {name}'s object type {objectType} must start with the " +
                $"header, a ptr field named {TirTypeDescriptor.HeaderField}.");
        }

        if (baseType is not null)
        {
            if (baseType.Module != this || baseType.Kind != TirTypeDescriptorKind.Class)
            {
                throw new TirException($"Module '{Name}': the base of class {name} must be a class of this module, " +
                    $"not {baseType.Kind.ToString().ToLowerInvariant()} {baseType.Name}" +
                    (baseType.Module == this ? "." : $" of module '{baseType.Module.Name}'."));
            }

            var inherited = baseType.ObjectType!.Fields;
            if (inherited.Count > objectType.Fields.Count || inherited.Where((field, i) =>
                    field.Name != objectType.Fields[i].Name || field.Type != objectType.Fields[i].Type).Any())
            {
                throw new TirException($"Module '{Name}': class {name}'s object type {objectType} must start with the " +
                    $"fields of its base {baseType.Name}'s, {baseType.ObjectType}, in their order.");
            }
        }

        return AddType(new TirTypeDescriptor(this, _types.Count, name, TirTypeDescriptorKind.Class, objectType, null,
            baseType));
    }

    /// <summary>
    /// Adds the descriptor of an array type, printed as <c>type int[] = array of i32</c>: its objects hold a length and
    /// elements of <paramref name="elementType"/> (see <see cref="TirLayout.ArrayDataOffset"/>).
    /// </summary>
    /// <param name="name">The C# name, e.g. "int[]" or "Program.Node[]"; unique among the module's descriptors.</param>
    /// <param name="elementType">The type of each element: any type but void, ref for elements that are objects.</param>
    public TirTypeDescriptor AddArrayType(string name, TirType elementType)
    {
        CheckNewType(name);
        ArgumentNullException.ThrowIfNull(elementType);
        if (elementType == TirType.Void)
        {
            throw new TirException($"Module '{Name}': array type {name} cannot have elements of type void.");
        }

        return AddType(new TirTypeDescriptor(this, _types.Count, name, TirTypeDescriptorKind.Array, null, elementType,
            null));
    }

    /// <summary>Adds the descriptor of an interface, printed as <c>type Program.IShape = interface</c>.</summary>
    /// <param name="name">The C# name, e.g. "Program.IShape"; unique among the module's descriptors.</param>
    public TirTypeDescriptor AddInterface(string name)
    {
        CheckNewType(name);
        return AddType(new TirTypeDescriptor(this, _types.Count, name, TirTypeDescriptorKind.Interface, null, null, null));
    }

    /// <summary>
    /// Adds a global array, printed as <c>global [4 x i32] @name = [1, 2, 0, 0]</c>, or as <c>constant ...</c> when
    /// it is read-only: a table that nothing may write (the verifier refuses a store it can see), which a code
    /// generator puts with the code, in flash on a chip, like <see cref="AddConstant"/>'s bytes. Either starts with
    /// <paramref name="elements"/>, or at zero.
    /// </summary>
    /// <param name="name">The C# display name, e.g. "Program.Digits"; unique within the module.</param>
    /// <param name="type">The array, of any element type (structs too, when it starts at zero).</param>
    /// <param name="elements">
    /// One constant of the element type per element, made with <c>new TirConst(...)</c> and not added to any block (so
    /// the elements are bools, integers or floats); null for every element zero.
    /// </param>
    /// <param name="isConstant">True for read-only data.</param>
    /// <summary>
    /// Adds a constant object outside the heap, printed as <c>@name</c>: a struct of <paramref name="type"/> whose first
    /// field, a ptr, holds the address of <paramref name="header"/> (as an object's header does) and whose other fields
    /// are zero, such as the empty array of a type, which <c>Array.Empty&lt;T&gt;()</c> gives. A type test reads its
    /// header like any object's; the collector never marks it, as it is not in the heap. Read-only data, in flash on a
    /// chip.
    /// </summary>
    public TirGlobal AddObject(string name, TirStructType type, TirTypeDescriptor header)
    {
        CheckNewGlobal(name);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(header);
        if (type.Fields.Count == 0 || type.Fields[0].Type != TirType.Ptr)
        {
            throw new TirException($"Module '{Name}': object @{name} is {type}, whose first field is not a ptr for its " +
                "header.");
        }

        if (header.Module != this)
        {
            throw new TirException($"Module '{Name}': object @{name} has the header {header} of module " +
                $"'{header.Module.Name}'.");
        }

        var global = new TirGlobal(this, _globals.Count, name, type, null, null, null, isConstant: true, header);
        _globals.Add(global);
        return global;
    }

    /// <summary>
    /// Adds a constant object outside the heap like <see cref="AddObject(string, TirStructType, TirTypeDescriptor)"/>,
    /// whose other fields hold <paramref name="fields"/>, one per field after the header, in order: a constant (in no
    /// block), the address of a constant global (<c>globaladdr</c>: a string literal is a ref) or of a type descriptor
    /// (<c>typeaddr</c>), each not added to any block; null for a field that is zero. Printed as
    /// <c>constant %T @name = object Header { ... }</c>, such as the object <c>typeof(X)</c> gives.
    /// </summary>
    public TirGlobal AddObject(string name, TirStructType type, TirTypeDescriptor header, IReadOnlyList<TirValue?> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (type is not null && fields.Count != type.Fields.Count - 1)
        {
            throw new TirException($"Module '{Name}': object @{name} is {type}, which has {type.Fields.Count - 1} fields " +
                $"after its header, but it is given {fields.Count}.");
        }

        for (var i = 0; type is not null && i < fields.Count; i++)
        {
            var field = type.Fields[i + 1];
            var (valueType, fits) = fields[i] switch
            {
                null => (field.Type, true),
                TirConst { Block: null } constant => (constant.Type, constant.Type == field.Type),
                TirGlobalAddress { Block: null, Global: { IsConstant: true } target } address =>
                    (address.Type, target.Module == this && (field.Type == TirType.Ref || field.Type == TirType.Ptr)),
                TirTypeAddress { Block: null, TypeDescriptor: var descriptor } =>
                    (TirType.Ptr, descriptor.Module == this && field.Type == TirType.Ptr),
                var other => (other.Type, false),
            };
            if (!fits)
            {
                throw new TirException($"Module '{Name}': field {field.Name} of object @{name} is {field.Type}; it " +
                    $"cannot hold a {fields[i]!.GetType().Name} ({valueType}): give a constant, or the address of a " +
                    "constant global or a type descriptor of this module, in no block.");
            }
        }

        var made = AddObject(name, type!, header);
        made.FieldValues = [.. fields];
        return made;
    }

    public TirGlobal AddArray(string name, TirArrayType type, IEnumerable<TirConst>? elements, bool isConstant)
    {
        CheckNewGlobal(name);
        ArgumentNullException.ThrowIfNull(type);
        TirConst[]? values = elements is null ? null : [.. elements];
        if (values is not null && values.Length != type.Count)
        {
            throw new TirException($"Module '{Name}': global array @{name} is {type}, but it is given " +
                $"{values.Length} elements.");
        }

        foreach (var value in values ?? [])
        {
            if (value.Type != type.Element)
            {
                throw new TirException($"Module '{Name}': global array @{name} holds {type.Element}, but one of its " +
                    $"elements is {value.Type}.");
            }

            if (value.Block is { } block)
            {
                throw new TirException($"Module '{Name}': an element of global array @{name}, " +
                    $"'{TirPrinter.Print(value)}', is an instruction of block '{block.Name}' of function " +
                    $"'{block.Function.Name}'; give constants that are in no block.");
            }
        }

        var global = new TirGlobal(this, _globals.Count, name, type, null, null, values, isConstant);
        _globals.Add(global);
        return global;
    }

    /// <summary>
    /// Every struct type the module uses (in its globals, function signatures, slots and instructions, also inside
    /// arrays and other structs), each once, in the order first met, with the structs a struct's fields hold before
    /// it. A code generator declares them in this order; <see cref="TirPrinter"/> lists them so.
    /// </summary>
    public IReadOnlyList<TirStructType> FindStructTypes()
    {
        var found = new List<TirStructType>();
        var seen = new HashSet<TirStructType>();

        void Visit(TirType type)
        {
            switch (type)
            {
                case TirArrayType array:
                    Visit(array.Element);
                    break;

                case TirStructType structType when seen.Add(structType):
                    foreach (var field in structType.Fields)
                    {
                        Visit(field.Type);
                    }

                    found.Add(structType);
                    break;
            }
        }

        foreach (var global in _globals)
        {
            Visit(global.Type);
        }

        foreach (var type in _types)
        {
            if ((type.ObjectType ?? type.ElementType) is { } held)
            {
                Visit(held);
            }
        }

        foreach (var function in _functions)
        {
            Visit(function.ReturnType);
            foreach (var parameter in function.Parameters)
            {
                Visit(parameter.Type);
            }

            foreach (var slot in function.Slots)
            {
                Visit(slot.Type);
            }

            foreach (var instruction in function.Blocks.SelectMany(b => b.Instructions))
            {
                Visit(instruction.Type);
                switch (instruction)
                {
                    case TirFieldAddress field:
                        Visit(field.StructType);
                        break;

                    case TirElementAddress element:
                        Visit(element.ElementType);
                        break;

                    case TirSizeOf size:
                        Visit(size.OfType);
                        break;

                    case TirArrayData data:
                        Visit(data.ElementType);
                        break;
                }

                foreach (var operand in instruction.Operands)
                {
                    Visit(operand.Type);
                }
            }
        }

        return found;
    }

    public override string ToString() => Name;

    private void CheckNewGlobal(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_globals.Any(g => g.Name == name))
        {
            throw new TirException($"Module '{Name}' already has a global named @{name}.");
        }
    }

    private void CheckNewType(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_types.Any(t => t.Name == name))
        {
            throw new TirException($"Module '{Name}' already has a type descriptor named {name}.");
        }
    }

    private TirTypeDescriptor AddType(TirTypeDescriptor type)
    {
        _types.Add(type);
        return type;
    }

    private TirFunction Add(TirFunction function)
    {
        _functions.Add(function);
        return function;
    }
}
