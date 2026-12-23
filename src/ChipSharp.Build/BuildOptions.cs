using ChipSharp.Toolchain.Clang;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Build;

/// <summary>How <see cref="ChipSharpBuilder"/> builds a program. Every setting is optional.</summary>
public sealed record BuildOptions
{
    /// <summary>The target a build is for when none is given: the PC ChipSharp runs on.</summary>
    public const string DefaultTarget = "host";

    /// <summary>The target to build for, e.g. "host" or "pico". Default: <see cref="DefaultTarget"/>.</summary>
    public string Target { get; init; } = DefaultTarget;

    /// <summary>
    /// The folder with the target files. When not set: the environment variable CHIPSHARP_TARGETS, then the
    /// "targets" folder next to the running program (chipsharp.exe ships them there).
    /// </summary>
    public string? TargetsFolder { get; init; }

    /// <summary>
    /// The folder the program (or the chip image) is written to. It is created when missing; files of the same name
    /// are replaced. When not set: chipsharp-output\&lt;target&gt; under the current folder.
    /// </summary>
    public string? OutputFolder { get; init; }

    /// <summary>
    /// The program's file name without extension, e.g. "Blink" for Blink.uf2. When not set: the assembly's name.
    /// </summary>
    public string? ProgramName { get; init; }

    /// <summary>
    /// Also write what the program went through into the output folder: its TIR (&lt;program&gt;.tir), the files the
    /// code generator wrote (e.g. the .ll) and, when the target packages an image, the linked program it was made from.
    /// </summary>
    public bool KeepIntermediates { get; init; }

    /// <summary>
    /// Check the whole heap after every collection (<c>chipsharp build --verify-heap</c>): every block, type descriptor
    /// and reference, the marks and the free lists; a program whose heap is corrupted stops, saying what is wrong and
    /// where. For finding bugs: each collection takes about twice as long.
    /// </summary>
    public bool VerifyHeap { get; init; }

    /// <summary>
    /// Take what the toolchain compiled before from the build cache, and keep what it compiles there (the default; see
    /// <see cref="ClangToolchainOptions.UseCache"/>). False (<c>chipsharp build --no-cache</c>) compiles everything.
    /// </summary>
    public bool UseCache { get; init; } = true;

    /// <summary>clang itself, for the toolchains that run it; see <see cref="ClangToolchainOptions.ClangPath"/>.</summary>
    public string? ClangPath { get; init; }

    /// <summary>The folder with LLVM's tools; see <see cref="ClangToolchainOptions.LlvmBinFolder"/>.</summary>
    public string? LlvmBinFolder { get; init; }

    /// <summary>SDCC (sdcc.exe or its folder), for the toolchain "sdcc"; see <see cref="SdccToolchainOptions.SdccPath"/>.</summary>
    public string? SdccPath { get; init; }

    /// <summary>
    /// How the program runs on the chip (<c>chipsharp build --engine</c>): <see cref="Engines.Native"/>, compiled to the
    /// chip's code by the target's "backend", or <see cref="Engines.Interpreter"/>, compiled to ChipSharp's bytecode and
    /// run by the VM, which is linked with the chip's runtime as the native code is. When not set: the target's
    /// "engine", else native.
    /// </summary>
    public string? Engine { get; init; }

    /// <summary>
    /// On a Padauk target, which back end builds the program (<c>chipsharp build --backend</c>):
    /// <see cref="PadaukBackends.Own"/>, ChipSharp's own code generator, assembler and linker, or
    /// <see cref="PadaukBackends.Sdcc"/>, through C and SDCC. When not set: the target's <c>"padauk.backend"</c>. Refused
    /// on any other target (<see cref="PadaukBackends.Apply"/>).
    /// </summary>
    public string? Backend { get; init; }

    /// <summary>
    /// With the engine "interpreter": a firmware for live upload (<c>chipsharp build --live-loader</c>), with the chip's
    /// live loader, a VM that runs any program it takes (every opcode, the runtime's functions by the stable lists'
    /// indexes, the most RAM the chip gives) and the program built into it until one is uploaded. Without it, the
    /// firmware has the VM of the program's own opcodes and functions only, and no loader.
    /// </summary>
    public bool LiveLoader { get; init; }

    /// <summary>
    /// What the build writes: the target's program (the default), or, with <see cref="BuildEmit.Bytecode"/>
    /// (<c>chipsharp build --emit bytecode</c>), the program as ChipSharp bytecode for the target, &lt;program&gt;.csbc,
    /// which the interpreter engine runs. A target whose "backend" is "bytecode" always writes bytecode.
    /// </summary>
    public BuildEmit Emit { get; init; }
}

/// <summary>What a build writes (<see cref="BuildOptions.Emit"/>).</summary>
public enum BuildEmit
{
    /// <summary>The target's program: its code generator, toolchain and image.</summary>
    Native,

    /// <summary>A ChipSharp bytecode image for the target (.csbc).</summary>
    Bytecode,
}
