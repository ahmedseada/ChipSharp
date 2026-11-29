using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>
/// The stable lists an image's externals and data symbols are indexed in (<see cref="BytecodeFormat"/>'s externals and
/// data-symbol tables): a firmware made for live upload, flashed once, has every function of <see cref="Externals"/> up to
/// the version it was built with, and its loader refuses an image of a later <see cref="Version"/> that needs one it lacks
/// ("re-flash the interpreter firmware"). Both lists only ever grow at their ends, and each growth is a new
/// <see cref="Version"/>: an index never changes its meaning. So an image says the lowest version whose list has every
/// external it calls (<see cref="VersionNeeded"/>), and a firmware takes an image of its own version or an earlier one.
/// </summary>
public static class BytecodeAbi
{
    /// <summary>
    /// The version of the lists: how many times they have grown, from 1 (2: memcpy, memmove, memset and the heap's lock;
    /// 3: the functions the interrupts' entries call first, which clear the pin, timer and uart events).
    /// </summary>
    public const int Version = 3;

    /// <summary>The version the first firmware for live upload was built with: no image says an earlier one.</summary>
    public const int FirstLiveVersion = 2;

    /// <summary>How many functions <see cref="Externals"/> had in each version, from version 1: the list only grows.</summary>
    public static IReadOnlyList<int> ExternalCounts { get; } = [307, 313, 316];

    /// <summary>The version that added the function of index <paramref name="index"/> to <see cref="Externals"/>.</summary>
    public static int VersionOf(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        for (var version = 1; version <= ExternalCounts.Count; version++)
        {
            if (index < ExternalCounts[version - 1])
            {
                return version;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(index), index, $"The stable list has {Externals.Count} functions.");
    }

    /// <summary>
    /// The version an image whose externals have the stable indexes <paramref name="indexes"/> says it needs: the lowest
    /// whose list has every one (one not in the list, null, has no version: a firmware for live upload refuses it), and
    /// never below <see cref="FirstLiveVersion"/>; so a program that calls none of a version's new functions runs on the
    /// firmware of the version before.
    /// </summary>
    public static int VersionNeeded(IEnumerable<int?> indexes)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        var version = FirstLiveVersion;
        foreach (var index in indexes)
        {
            if (index is { } i)
            {
                version = Math.Max(version, VersionOf(i));
            }
        }

        return version;
    }

    /// <summary>What the C symbol of a runtime function the program's C# calls starts with.</summary>
    public const string RuntimePrefix = "ChipSharp_Runtime_";

    /// <summary>
    /// The runtime functions an image may call (CALL_EXT), by their C symbol: version 1 is the hardware contract's
    /// functions the program calls (in chipsharp_hardware.h's order), then every <see cref="RuntimePrefix"/> function of
    /// the shared runtime's C, in alphabetical order; version 2 adds the C library's memcpy, memmove and memset (the
    /// TIR's copies), chipsharp_fail and the heap's lock for interrupt handlers; version 3 the functions a target's
    /// interrupts table gives an event to run before the program's handler ("clear": the pin, timer and uart events').
    /// </summary>
    public static IReadOnlyList<string> Externals { get; } =
    [
        "ChipSharp_Runtime_PinOutput", "ChipSharp_Runtime_PinInput", "ChipSharp_Runtime_PinInputPull",
        "ChipSharp_Runtime_PinWrite", "ChipSharp_Runtime_PinToggle", "ChipSharp_Runtime_PinRead",
        "ChipSharp_Runtime_DelayMilliseconds", "ChipSharp_Runtime_DelayMicroseconds", "ChipSharp_Runtime_RegisterRead",
        "ChipSharp_Runtime_RegisterWrite", "ChipSharp_Runtime_TimerEveryMilliseconds",
        "ChipSharp_Runtime_TimerEveryMicroseconds", "ChipSharp_Runtime_TimerAfterMilliseconds",
        "ChipSharp_Runtime_TimerAfterMicroseconds", "ChipSharp_Runtime_TimerStop", "ChipSharp_Runtime_PinWatch",
        "ChipSharp_Runtime_PinWatchRising", "ChipSharp_Runtime_PinWatchFalling", "ChipSharp_Runtime_PinUnwatch",
        "ChipSharp_Runtime_ClockUtcTicks", "ChipSharp_Runtime_ClockLocalTicks", "ChipSharp_Runtime_ClockStart",
        "ChipSharp_Runtime_ClockTimestamp", "ChipSharp_Runtime_ClockFrequency", "ChipSharp_Runtime_ClockElapsedTicks",
        "ChipSharp_Runtime_ClockTickCount64", "ChipSharp_Runtime_LocalUtcOffset", "ChipSharp_Runtime_ConsoleRead",
        "ChipSharp_Runtime_UartOpen", "ChipSharp_Runtime_UartWriteByte", "ChipSharp_Runtime_UartReadByte",
        "ChipSharp_Runtime_UartAvailable", "ChipSharp_Runtime_UartWatch", "ChipSharp_Runtime_UartUnwatch",
        "ChipSharp_Runtime_I2cOpen", "ChipSharp_Runtime_I2cWrite", "ChipSharp_Runtime_I2cRead",
        "ChipSharp_Runtime_SpiOpen", "ChipSharp_Runtime_SpiWrite", "ChipSharp_Runtime_SpiRead",
        "ChipSharp_Runtime_SpiTransfer", "ChipSharp_Runtime_AdcInput", "ChipSharp_Runtime_AdcRead",
        "ChipSharp_Runtime_AdcTemperature", "ChipSharp_Runtime_AdcReference", "ChipSharp_Runtime_AdcFullScale",
        "ChipSharp_Runtime_PwmOutput", "ChipSharp_Runtime_PwmDuty", "ChipSharp_Runtime_PwmPulse",
        "ChipSharp_Runtime_PwmStop", "ChipSharp_Runtime_AbsFloat32", "ChipSharp_Runtime_AbsFloat64",
        "ChipSharp_Runtime_AcosFloat32", "ChipSharp_Runtime_AcosFloat64", "ChipSharp_Runtime_AcoshFloat32",
        "ChipSharp_Runtime_AcoshFloat64", "ChipSharp_Runtime_ActionNull", "ChipSharp_Runtime_ArgumentInvalid",
        "ChipSharp_Runtime_ArgumentNegative", "ChipSharp_Runtime_ArgumentNotPositive",
        "ChipSharp_Runtime_ArgumentNullOf", "ChipSharp_Runtime_ArgumentOutOfRange",
        "ChipSharp_Runtime_ArgumentOutOfRangeOf", "ChipSharp_Runtime_ArithmeticNaN", "ChipSharp_Runtime_ArrayNull",
        "ChipSharp_Runtime_AsinFloat32", "ChipSharp_Runtime_AsinFloat64", "ChipSharp_Runtime_AsinhFloat32",
        "ChipSharp_Runtime_AsinhFloat64", "ChipSharp_Runtime_Atan2Float32", "ChipSharp_Runtime_Atan2Float64",
        "ChipSharp_Runtime_AtanFloat32", "ChipSharp_Runtime_AtanFloat64", "ChipSharp_Runtime_AtanhFloat32",
        "ChipSharp_Runtime_AtanhFloat64", "ChipSharp_Runtime_BitDecrementFloat32",
        "ChipSharp_Runtime_BitDecrementFloat64", "ChipSharp_Runtime_BitIncrementFloat32",
        "ChipSharp_Runtime_BitIncrementFloat64", "ChipSharp_Runtime_CbrtFloat32", "ChipSharp_Runtime_CbrtFloat64",
        "ChipSharp_Runtime_CeilingFloat32", "ChipSharp_Runtime_CeilingFloat64", "ChipSharp_Runtime_CharIsDigit",
        "ChipSharp_Runtime_CharIsLetter", "ChipSharp_Runtime_CharIsLetterOrDigit", "ChipSharp_Runtime_CharIsLower",
        "ChipSharp_Runtime_CharIsUpper", "ChipSharp_Runtime_CharIsWhiteSpace", "ChipSharp_Runtime_CharToLower",
        "ChipSharp_Runtime_CharToUpper", "ChipSharp_Runtime_ComparisonNull", "ChipSharp_Runtime_ConverterNull",
        "ChipSharp_Runtime_CopySignFloat32", "ChipSharp_Runtime_CopySignFloat64", "ChipSharp_Runtime_CosFloat32",
        "ChipSharp_Runtime_CosFloat64", "ChipSharp_Runtime_CoshFloat32", "ChipSharp_Runtime_CoshFloat64",
        "ChipSharp_Runtime_CountOutOfRange", "ChipSharp_Runtime_DataMisaligned", "ChipSharp_Runtime_DelegateTypes",
        "ChipSharp_Runtime_DestinationArrayNull", "ChipSharp_Runtime_DestinationArrayTooShort",
        "ChipSharp_Runtime_DestinationIndexBelowZero", "ChipSharp_Runtime_DestinationTooShort",
        "ChipSharp_Runtime_DivideByZero", "ChipSharp_Runtime_EnumCompareType", "ChipSharp_Runtime_ExpFloat32",
        "ChipSharp_Runtime_ExpFloat64", "ChipSharp_Runtime_FloorFloat32", "ChipSharp_Runtime_FloorFloat64",
        "ChipSharp_Runtime_FusedMultiplyAddFloat32", "ChipSharp_Runtime_FusedMultiplyAddFloat64",
        "ChipSharp_Runtime_GcCollect", "ChipSharp_Runtime_GcCollectionCount", "ChipSharp_Runtime_GcGetTotalMemory",
        "ChipSharp_Runtime_GcHeapSize", "ChipSharp_Runtime_GcKeepAlive", "ChipSharp_Runtime_GcTotalAllocatedBytes",
        "ChipSharp_Runtime_GcTotalMemory", "ChipSharp_Runtime_HeapInInterrupt",
        "ChipSharp_Runtime_HugeDestinationIndex", "ChipSharp_Runtime_HugeIndex", "ChipSharp_Runtime_HugeLength",
        "ChipSharp_Runtime_HugeSourceIndex", "ChipSharp_Runtime_IEEERemainderFloat32",
        "ChipSharp_Runtime_IEEERemainderFloat64", "ChipSharp_Runtime_ILogBFloat32", "ChipSharp_Runtime_ILogBFloat64",
        "ChipSharp_Runtime_IndexOutOfRange", "ChipSharp_Runtime_InvalidCast",
        "ChipSharp_Runtime_InvalidMidpointRounding", "ChipSharp_Runtime_InvalidOffsetLength",
        "ChipSharp_Runtime_LengthBelowZero", "ChipSharp_Runtime_LengthOutOfRange", "ChipSharp_Runtime_Log10Float32",
        "ChipSharp_Runtime_Log10Float64", "ChipSharp_Runtime_Log2Float32", "ChipSharp_Runtime_Log2Float64",
        "ChipSharp_Runtime_LogFloat32", "ChipSharp_Runtime_LogFloat64", "ChipSharp_Runtime_MatchNull",
        "ChipSharp_Runtime_MaxFloat32", "ChipSharp_Runtime_MaxFloat64", "ChipSharp_Runtime_MaxMagnitudeFloat32",
        "ChipSharp_Runtime_MaxMagnitudeFloat64", "ChipSharp_Runtime_MinFloat32", "ChipSharp_Runtime_MinFloat64",
        "ChipSharp_Runtime_MinMagnitudeFloat32", "ChipSharp_Runtime_MinMagnitudeFloat64",
        "ChipSharp_Runtime_MinMaxFloat32", "ChipSharp_Runtime_MinMaxFloat64", "ChipSharp_Runtime_MinMaxInt64",
        "ChipSharp_Runtime_MinMaxUInt64", "ChipSharp_Runtime_NegateOverflow", "ChipSharp_Runtime_NegativeIndex",
        "ChipSharp_Runtime_NegativeLength", "ChipSharp_Runtime_NegativeNewSize", "ChipSharp_Runtime_NullReference",
        "ChipSharp_Runtime_OutOfMemory", "ChipSharp_Runtime_Overflow", "ChipSharp_Runtime_ParseByte",
        "ChipSharp_Runtime_ParseInt16", "ChipSharp_Runtime_ParseInt32", "ChipSharp_Runtime_ParseInt64",
        "ChipSharp_Runtime_ParseSByte", "ChipSharp_Runtime_ParseUInt16", "ChipSharp_Runtime_ParseUInt32",
        "ChipSharp_Runtime_ParseUInt64", "ChipSharp_Runtime_PowFloat32", "ChipSharp_Runtime_PowFloat64",
        "ChipSharp_Runtime_ReciprocalEstimateFloat32", "ChipSharp_Runtime_ReciprocalEstimateFloat64",
        "ChipSharp_Runtime_ReciprocalSqrtEstimateFloat32", "ChipSharp_Runtime_ReciprocalSqrtEstimateFloat64",
        "ChipSharp_Runtime_RoundFloat32", "ChipSharp_Runtime_RoundFloat64", "ChipSharp_Runtime_RoundingDigits",
        "ChipSharp_Runtime_ScaleBFloat32", "ChipSharp_Runtime_ScaleBFloat64", "ChipSharp_Runtime_SinFloat32",
        "ChipSharp_Runtime_SinFloat64", "ChipSharp_Runtime_SinhFloat32", "ChipSharp_Runtime_SinhFloat64",
        "ChipSharp_Runtime_SourceArrayNull", "ChipSharp_Runtime_SourceArrayTooShort",
        "ChipSharp_Runtime_SourceIndexBelowZero", "ChipSharp_Runtime_SqrtFloat32", "ChipSharp_Runtime_SqrtFloat64",
        "ChipSharp_Runtime_StackOverflow", "ChipSharp_Runtime_StartIndexAtEnd", "ChipSharp_Runtime_StartIndexPastEnd",
        "ChipSharp_Runtime_StringAligned", "ChipSharp_Runtime_StringChar", "ChipSharp_Runtime_StringCompare",
        "ChipSharp_Runtime_StringCompareOrdinal", "ChipSharp_Runtime_StringCompareUsing",
        "ChipSharp_Runtime_StringConcat", "ChipSharp_Runtime_StringContains", "ChipSharp_Runtime_StringContainsChar",
        "ChipSharp_Runtime_StringContainsUsing", "ChipSharp_Runtime_StringEndsWith",
        "ChipSharp_Runtime_StringEndsWithChar", "ChipSharp_Runtime_StringEndsWithUsing",
        "ChipSharp_Runtime_StringEquals", "ChipSharp_Runtime_StringEqualsObject",
        "ChipSharp_Runtime_StringEqualsUsing", "ChipSharp_Runtime_StringHash", "ChipSharp_Runtime_StringIndexOf",
        "ChipSharp_Runtime_StringIndexOfChar", "ChipSharp_Runtime_StringIndexOfCharFrom",
        "ChipSharp_Runtime_StringIndexOfCharIn", "ChipSharp_Runtime_StringIndexOfFrom",
        "ChipSharp_Runtime_StringIndexOfFromUsing", "ChipSharp_Runtime_StringIndexOfUsing",
        "ChipSharp_Runtime_StringInsert", "ChipSharp_Runtime_StringIsNullOrEmpty",
        "ChipSharp_Runtime_StringIsNullOrWhiteSpace", "ChipSharp_Runtime_StringJoin",
        "ChipSharp_Runtime_StringLastIndexOf", "ChipSharp_Runtime_StringLastIndexOfChar",
        "ChipSharp_Runtime_StringLastIndexOfCharFrom", "ChipSharp_Runtime_StringLastIndexOfUsing",
        "ChipSharp_Runtime_StringNotEquals", "ChipSharp_Runtime_StringOfBool", "ChipSharp_Runtime_StringOfChar",
        "ChipSharp_Runtime_StringOfCharRange", "ChipSharp_Runtime_StringOfChars", "ChipSharp_Runtime_StringOfFloat32",
        "ChipSharp_Runtime_StringOfFloat64", "ChipSharp_Runtime_StringOfHex", "ChipSharp_Runtime_StringOfInt64",
        "ChipSharp_Runtime_StringOfName", "ChipSharp_Runtime_StringOfUInt64", "ChipSharp_Runtime_StringPadLeft",
        "ChipSharp_Runtime_StringPadLeftWith", "ChipSharp_Runtime_StringPadRight",
        "ChipSharp_Runtime_StringPadRightWith", "ChipSharp_Runtime_StringRemove",
        "ChipSharp_Runtime_StringRemoveCount", "ChipSharp_Runtime_StringRepeat", "ChipSharp_Runtime_StringReplace",
        "ChipSharp_Runtime_StringReplaceChar", "ChipSharp_Runtime_StringSpanChars",
        "ChipSharp_Runtime_StringSpanLength", "ChipSharp_Runtime_StringSplit", "ChipSharp_Runtime_StringStartsWith",
        "ChipSharp_Runtime_StringStartsWithChar", "ChipSharp_Runtime_StringStartsWithUsing",
        "ChipSharp_Runtime_StringSubstring", "ChipSharp_Runtime_StringSubstringOf",
        "ChipSharp_Runtime_StringToCharArray", "ChipSharp_Runtime_StringToLower", "ChipSharp_Runtime_StringToUpper",
        "ChipSharp_Runtime_StringTrim", "ChipSharp_Runtime_StringTrimChar", "ChipSharp_Runtime_StringTrimEnd",
        "ChipSharp_Runtime_StringTrimEndChar", "ChipSharp_Runtime_StringTrimStart",
        "ChipSharp_Runtime_StringTrimStartChar", "ChipSharp_Runtime_StringWideChars", "ChipSharp_Runtime_TanFloat32",
        "ChipSharp_Runtime_TanFloat64", "ChipSharp_Runtime_TanhFloat32", "ChipSharp_Runtime_TanhFloat64",
        "ChipSharp_Runtime_Throw", "ChipSharp_Runtime_ThrowText", "ChipSharp_Runtime_ThrowValue",
        "ChipSharp_Runtime_TimeSpanDurationOverflow", "ChipSharp_Runtime_TimeSpanNaN",
        "ChipSharp_Runtime_TimeSpanNaNDivisor", "ChipSharp_Runtime_TimeSpanNaNFactor",
        "ChipSharp_Runtime_TimeSpanOutOfRange", "ChipSharp_Runtime_TimeSpanOverflow",
        "ChipSharp_Runtime_TruncateFloat32", "ChipSharp_Runtime_TruncateFloat64", "ChipSharp_Runtime_TryParseByte",
        "ChipSharp_Runtime_TryParseInt16", "ChipSharp_Runtime_TryParseInt32", "ChipSharp_Runtime_TryParseInt64",
        "ChipSharp_Runtime_TryParseSByte", "ChipSharp_Runtime_TryParseUInt16", "ChipSharp_Runtime_TryParseUInt32",
        "ChipSharp_Runtime_TryParseUInt64", "ChipSharp_Runtime_Unhandled", "ChipSharp_Runtime_WriteBool",
        "ChipSharp_Runtime_WriteChar", "ChipSharp_Runtime_WriteChars", "ChipSharp_Runtime_WriteFloat32",
        "ChipSharp_Runtime_WriteFloat64", "ChipSharp_Runtime_WriteHexDigits", "ChipSharp_Runtime_WriteInt32",
        "ChipSharp_Runtime_WriteInt64", "ChipSharp_Runtime_WriteLine", "ChipSharp_Runtime_WriteLineBool",
        "ChipSharp_Runtime_WriteLineChar", "ChipSharp_Runtime_WriteLineFloat32", "ChipSharp_Runtime_WriteLineFloat64",
        "ChipSharp_Runtime_WriteLineInt32", "ChipSharp_Runtime_WriteLineInt64", "ChipSharp_Runtime_WriteLineString",
        "ChipSharp_Runtime_WriteLineUInt32", "ChipSharp_Runtime_WriteLineUInt64", "ChipSharp_Runtime_WriteString",
        "ChipSharp_Runtime_WriteUInt32", "ChipSharp_Runtime_WriteUInt64", "memcpy", "memmove", "memset",
        "chipsharp_fail", "chipsharp_heap_lock", "chipsharp_heap_unlock",
        // version 3
        "chipsharp_clear_pin_event", "chipsharp_clear_timer_event", "chipsharp_clear_uart_event",
    ];

    /// <summary>The runtime's data an image may name (LD_SYM, SYMBOL relocations): the type descriptors the runtime defines.</summary>
    public static IReadOnlyList<string> DataSymbols { get; } = ["chipsharp_string_type", "chipsharp_wide_string_type"];

    /// <summary>
    /// The TIR signature of the function of <see cref="Externals"/> with the C symbol <paramref name="symbol"/>, as the
    /// programs call it (the frontend's types: a bool and a char as an i32, a string as a ref): what a firmware for live
    /// upload makes its thunk with, for any program uploaded later. Null for one no program has been seen to call
    /// (<see cref="BytecodeAbiSignatures"/>, which a test writes from the corpora's and the examples' calls).
    /// </summary>
    public static (TirType Result, IReadOnlyList<TirType> Parameters)? SignatureOf(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return BytecodeAbiSignatures.Table.TryGetValue(symbol, out var text) ? ParseSignature(text) : null;
    }

    /// <summary>A signature as <see cref="BytecodeAbiSignatures"/> writes it: the result's letter, a colon, a letter for each parameter.</summary>
    public static string SignatureText(TirType result, IEnumerable<TirType> parameters)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(parameters);
        return $"{Letter(result)}:{string.Concat(parameters.Select(Letter))}";
    }

    private static (TirType, IReadOnlyList<TirType>) ParseSignature(string text) =>
        (TypeOf(text[0]), [.. text[2..].Select(TypeOf)]);

    private static readonly (char Letter, TirType Type)[] Letters =
    [
        ('v', TirType.Void), ('b', TirType.Bool), ('c', TirType.I8), ('s', TirType.I16), ('i', TirType.I32),
        ('l', TirType.I64), ('f', TirType.F32), ('d', TirType.F64), ('n', TirType.NativeInt), ('p', TirType.Ptr),
        ('r', TirType.Ref),
    ];

    private static char Letter(TirType type) => Letters.FirstOrDefault(l => l.Type == type) is { Type: not null } found
        ? found.Letter
        : throw new ArgumentException($"A runtime function takes or gives a {type}, which the stable list's signatures do not write.");

    private static TirType TypeOf(char letter) => Letters.First(l => l.Letter == letter).Type;

    /// <summary>The index of the runtime function with the C symbol <paramref name="symbol"/>; null when it is not in the list.</summary>
    public static int? ExternalIndex(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        var index = IndexOf(Externals, symbol);
        return index < 0 ? null : index;
    }

    /// <summary>The index of the data symbol <paramref name="symbol"/>; null when it is not in the list.</summary>
    public static int? DataSymbolIndex(string symbol)
    {
        var index = IndexOf(DataSymbols, symbol);
        return index < 0 ? null : index;
    }

    private static int IndexOf(IReadOnlyList<string> list, string name)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}
