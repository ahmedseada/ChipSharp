namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Memory"/>: each member is one runtime function, a number read at
/// once (src/ChipSharp.Runtime.Shared/chipsharp_heap.c; on an ESP-IDF build the glue's SystemFreeMemory). A program that
/// reads one uses the heap (ChipSharp.Frontend's KnownExternals.UsesHeap), as one that calls System.GC's methods does.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Memory))]
internal static class Memory
{
    public static long HeapFree => Runtime.GcHeapFree();

    public static long HeapSize => Runtime.GcHeapSize();

    public static long SystemFree => Runtime.SystemFreeMemory();
}
