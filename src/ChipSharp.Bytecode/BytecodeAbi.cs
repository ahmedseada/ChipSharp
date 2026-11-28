namespace ChipSharp.Bytecode;

/// <summary>
/// The stable lists an image's externals and data symbols are indexed in (<see cref="BytecodeFormat"/>'s externals and
/// data-symbol tables): a firmware made for live upload, flashed once, has every function of <see cref="Externals"/> up to
/// the version it was built with, and its loader refuses an image of a later <see cref="Version"/> that needs one it lacks
/// ("re-flash the interpreter firmware"). Both lists only ever grow at their ends, and each growth is a new
/// <see cref="Version"/>: an index never changes its meaning.
/// </summary>
public static class BytecodeAbi
{
    /// <summary>The version of the lists: how many times they have grown, from 1.</summary>
    public const int Version = 1;

    /// <summary>What every runtime function's C symbol starts with; <see cref="Externals"/> leaves it out.</summary>
    public const string RuntimePrefix = "ChipSharp_Runtime_";

    /// <summary>
    /// The runtime functions an image may call (CALL_EXT), by their C symbol without <see cref="RuntimePrefix"/>: version 1
    /// is the hardware contract's functions the program calls (in chipsharp_hardware.h's order), then every function of
    /// the shared runtime's C, in alphabetical order.
    /// </summary>
    public static IReadOnlyList<string> Externals { get; } =
    [
        "PinOutput", "PinInput", "PinInputPull", "PinWrite", "PinToggle", "PinRead", "DelayMilliseconds",
        "DelayMicroseconds", "RegisterRead", "RegisterWrite", "TimerEveryMilliseconds", "TimerEveryMicroseconds",
        "TimerAfterMilliseconds", "TimerAfterMicroseconds", "TimerStop", "PinWatch", "PinWatchRising",
        "PinWatchFalling", "PinUnwatch", "ClockUtcTicks", "ClockLocalTicks", "ClockStart", "ClockTimestamp",
        "ClockFrequency", "ClockElapsedTicks", "ClockTickCount64", "LocalUtcOffset", "ConsoleRead", "UartOpen",
        "UartWriteByte", "UartReadByte", "UartAvailable", "UartWatch", "UartUnwatch", "I2cOpen", "I2cWrite", "I2cRead",
        "SpiOpen", "SpiWrite", "SpiRead", "SpiTransfer", "AdcInput", "AdcRead", "AdcTemperature", "AdcReference",
        "AdcFullScale", "PwmOutput", "PwmDuty", "PwmPulse", "PwmStop", "AbsFloat32", "AbsFloat64", "AcosFloat32",
        "AcosFloat64", "AcoshFloat32", "AcoshFloat64", "ActionNull", "ArgumentInvalid", "ArgumentNegative",
        "ArgumentNotPositive", "ArgumentNullOf", "ArgumentOutOfRange", "ArgumentOutOfRangeOf", "ArithmeticNaN",
        "ArrayNull", "AsinFloat32", "AsinFloat64", "AsinhFloat32", "AsinhFloat64", "Atan2Float32", "Atan2Float64",
        "AtanFloat32", "AtanFloat64", "AtanhFloat32", "AtanhFloat64", "BitDecrementFloat32", "BitDecrementFloat64",
        "BitIncrementFloat32", "BitIncrementFloat64", "CbrtFloat32", "CbrtFloat64", "CeilingFloat32", "CeilingFloat64",
        "CharIsDigit", "CharIsLetter", "CharIsLetterOrDigit", "CharIsLower", "CharIsUpper", "CharIsWhiteSpace",
        "CharToLower", "CharToUpper", "ComparisonNull", "ConverterNull", "CopySignFloat32", "CopySignFloat64",
        "CosFloat32", "CosFloat64", "CoshFloat32", "CoshFloat64", "CountOutOfRange", "DataMisaligned", "DelegateTypes",
        "DestinationArrayNull", "DestinationArrayTooShort", "DestinationIndexBelowZero", "DestinationTooShort",
        "DivideByZero", "EnumCompareType", "ExpFloat32", "ExpFloat64", "FloorFloat32", "FloorFloat64",
        "FusedMultiplyAddFloat32", "FusedMultiplyAddFloat64", "GcCollect", "GcCollectionCount", "GcGetTotalMemory",
        "GcHeapSize", "GcKeepAlive", "GcTotalAllocatedBytes", "GcTotalMemory", "HeapInInterrupt",
        "HugeDestinationIndex", "HugeIndex", "HugeLength", "HugeSourceIndex", "IEEERemainderFloat32",
        "IEEERemainderFloat64", "ILogBFloat32", "ILogBFloat64", "IndexOutOfRange", "InvalidCast",
        "InvalidMidpointRounding", "InvalidOffsetLength", "LengthBelowZero", "LengthOutOfRange", "Log10Float32",
        "Log10Float64", "Log2Float32", "Log2Float64", "LogFloat32", "LogFloat64", "MatchNull", "MaxFloat32",
        "MaxFloat64", "MaxMagnitudeFloat32", "MaxMagnitudeFloat64", "MinFloat32", "MinFloat64", "MinMagnitudeFloat32",
        "MinMagnitudeFloat64", "MinMaxFloat32", "MinMaxFloat64", "MinMaxInt64", "MinMaxUInt64", "NegateOverflow",
        "NegativeIndex", "NegativeLength", "NegativeNewSize", "NullReference", "OutOfMemory", "Overflow", "ParseByte",
        "ParseInt16", "ParseInt32", "ParseInt64", "ParseSByte", "ParseUInt16", "ParseUInt32", "ParseUInt64",
        "PowFloat32", "PowFloat64", "ReciprocalEstimateFloat32", "ReciprocalEstimateFloat64",
        "ReciprocalSqrtEstimateFloat32", "ReciprocalSqrtEstimateFloat64", "RoundFloat32", "RoundFloat64",
        "RoundingDigits", "ScaleBFloat32", "ScaleBFloat64", "SinFloat32", "SinFloat64", "SinhFloat32", "SinhFloat64",
        "SourceArrayNull", "SourceArrayTooShort", "SourceIndexBelowZero", "SqrtFloat32", "SqrtFloat64",
        "StackOverflow", "StartIndexAtEnd", "StartIndexPastEnd", "StringAligned", "StringChar", "StringCompare",
        "StringCompareOrdinal", "StringCompareUsing", "StringConcat", "StringContains", "StringContainsChar",
        "StringContainsUsing", "StringEndsWith", "StringEndsWithChar", "StringEndsWithUsing", "StringEquals",
        "StringEqualsObject", "StringEqualsUsing", "StringHash", "StringIndexOf", "StringIndexOfChar",
        "StringIndexOfCharFrom", "StringIndexOfCharIn", "StringIndexOfFrom", "StringIndexOfFromUsing",
        "StringIndexOfUsing", "StringInsert", "StringIsNullOrEmpty", "StringIsNullOrWhiteSpace", "StringJoin",
        "StringLastIndexOf", "StringLastIndexOfChar", "StringLastIndexOfCharFrom", "StringLastIndexOfUsing",
        "StringNotEquals", "StringOfBool", "StringOfChar", "StringOfCharRange", "StringOfChars", "StringOfFloat32",
        "StringOfFloat64", "StringOfHex", "StringOfInt64", "StringOfName", "StringOfUInt64", "StringPadLeft",
        "StringPadLeftWith", "StringPadRight", "StringPadRightWith", "StringRemove", "StringRemoveCount",
        "StringRepeat", "StringReplace", "StringReplaceChar", "StringSpanChars", "StringSpanLength", "StringSplit",
        "StringStartsWith", "StringStartsWithChar", "StringStartsWithUsing", "StringSubstring", "StringSubstringOf",
        "StringToCharArray", "StringToLower", "StringToUpper", "StringTrim", "StringTrimChar", "StringTrimEnd",
        "StringTrimEndChar", "StringTrimStart", "StringTrimStartChar", "StringWideChars", "TanFloat32", "TanFloat64",
        "TanhFloat32", "TanhFloat64", "Throw", "ThrowText", "ThrowValue", "TimeSpanDurationOverflow", "TimeSpanNaN",
        "TimeSpanNaNDivisor", "TimeSpanNaNFactor", "TimeSpanOutOfRange", "TimeSpanOverflow", "TruncateFloat32",
        "TruncateFloat64", "TryParseByte", "TryParseInt16", "TryParseInt32", "TryParseInt64", "TryParseSByte",
        "TryParseUInt16", "TryParseUInt32", "TryParseUInt64", "Unhandled", "WriteBool", "WriteChar", "WriteChars",
        "WriteFloat32", "WriteFloat64", "WriteHexDigits", "WriteInt32", "WriteInt64", "WriteLine", "WriteLineBool",
        "WriteLineChar", "WriteLineFloat32", "WriteLineFloat64", "WriteLineInt32", "WriteLineInt64", "WriteLineString",
        "WriteLineUInt32", "WriteLineUInt64", "WriteString", "WriteUInt32", "WriteUInt64",
    ];

    /// <summary>The runtime's data an image may name (LD_SYM, SYMBOL relocations): the type descriptors the runtime defines.</summary>
    public static IReadOnlyList<string> DataSymbols { get; } = ["chipsharp_string_type", "chipsharp_wide_string_type"];

    /// <summary>The index of the runtime function with the C symbol <paramref name="symbol"/>; null when it is not in the list.</summary>
    public static int? ExternalIndex(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if (!symbol.StartsWith(RuntimePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var index = IndexOf(Externals, symbol[RuntimePrefix.Length..]);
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
