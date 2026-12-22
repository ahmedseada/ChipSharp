namespace ChipSharp.Library;

/// <summary>
/// The runtime functions of <see cref="Memory"/> (ChipSharp.Hardware's Memory): the heap's free bytes and its size, in
/// src/ChipSharp.Runtime.Shared/chipsharp_heap.c (every target with a heap), and the system's free RAM, 0 there and
/// ESP-IDF's free internal RAM in an ESP-IDF build's glue (src/ChipSharp.Runtime.EspIdf/espidf_xtensa.c). On .NET they
/// give .NET's nearest: the memory its collector may use, less what GC.GetTotalMemory counts.
/// </summary>
internal static partial class Runtime
{
    /// <summary>The bytes of the heap's free blocks: its blocks less those of the objects not known to be garbage.</summary>
    public static long GcHeapFree() => System.Math.Max(0L, GcHeapSize() - System.GC.GetTotalMemory(false));

    /// <summary>The bytes the heap has for objects (its blocks).</summary>
    public static long GcHeapSize() => System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    /// <summary>The system's free RAM outside the heap: ESP-IDF's free internal RAM on an ESP-IDF build, else 0.</summary>
    public static long SystemFreeMemory() => 0;
}
