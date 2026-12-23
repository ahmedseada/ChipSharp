using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's Thread files and OpenThread's sources (<see cref="IThreadRuntime"/>): those whose code calls a
/// function of ChipSharp.Hardware.ThreadNetwork's, in the target's copy <see cref="ThreadBuild.On"/> made for them. A build
/// adds them for such a program only, so every other program is compiled from exactly the files it was before.
/// </summary>
public static class ThreadRuntime
{
    /// <summary>
    /// The source tree <paramref name="runtime"/> has for <paramref name="target"/> when <paramref name="module"/> uses
    /// ThreadNetwork; none otherwise.
    /// </summary>
    /// <exception cref="ChipSharpException">A source tree is not installed.</exception>
    public static IReadOnlyList<SourceLibrary> Libraries(IArchRuntime runtime, TirModule module, TargetDescription target,
        Func<string, string?>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        return runtime is IThreadRuntime thread && ThreadBuild.IsOn(target) && ThreadBuild.UsedBy(module)
            ? [thread.Thread(target, environment ?? Environment.GetEnvironmentVariable)]
            : [];
    }
}
