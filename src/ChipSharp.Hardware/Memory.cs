namespace ChipSharp.Hardware;

/// <summary>
/// How much memory is free: ChipSharp's heap, where the program's objects are (the garbage collector's), and on an
/// ESP-IDF build ESP-IDF's own RAM, which its Wi-Fi driver and network stack take from.
/// <code>
/// Console.WriteLine($"heap: {Memory.HeapFree} of {Memory.HeapSize} bytes free");
/// Console.WriteLine($"ESP-IDF: {Memory.SystemFree} bytes of internal RAM free");   // 0 where there is no ESP-IDF
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Each is a number read at once: no object is made, so a program may read them anywhere, in an interrupt handler too.
/// They are about the heap, so a program that reads one has a heap, as one that calls <c>GC.GetTotalMemory</c> has:
/// on a target without a heap (the Uno, the PFS154, the STM8S103, ...) <c>chipsharp check</c> refuses them. They run in
/// the native code (the llvm and c code generators), not in the interpreter.
/// </para>
/// <para>
/// These members run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Memory
{
    /// <summary>
    /// The bytes of the heap not taken by objects: its free blocks, which new objects take. Garbage the collector has
    /// not collected yet still counts as taken (as <c>GC.GetTotalMemory(false)</c> counts it), so after
    /// <c>GC.Collect()</c> this is all the live objects leave. Free memory can be in pieces: an object as big as this may
    /// still not fit (the collector never moves objects).
    /// </summary>
    public static long HeapFree => throw ChipOnly.Method("Memory.HeapFree");

    /// <summary>
    /// The bytes the heap has for objects (the target's <c>"heap"</c>, less the collector's own bitmaps and mark stack;
    /// with a heap in several RAMs all of them, a PSRAM that answered included). The same throughout a run.
    /// </summary>
    public static long HeapSize => throw ChipOnly.Method("Memory.HeapSize");

    /// <summary>
    /// On an ESP-IDF build (a program that uses Wifi on the ESP32-S3 or the ESP32), the bytes of internal RAM ESP-IDF's
    /// own heap has free for byte-addressable data (<c>heap_caps_get_free_size(MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT)</c>):
    /// what is left for Wi-Fi, the network stack and FreeRTOS beside the program's heap and stack. 0 where nothing but
    /// ChipSharp takes RAM: a freestanding chip and the PC, whose heap is ChipSharp's alone.
    /// </summary>
    public static long SystemFree => throw ChipOnly.Method("Memory.SystemFree");
}
