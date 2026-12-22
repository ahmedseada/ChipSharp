// Ported to C# from c1570/rp2350js src/rpchip.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: only the part of IRPChip that the ported code so far uses (logger, for
// BasePeripheral); ConsoleWarn added, where the library's console.warn writes (as Rp2040.RP2040.ConsoleWarn), so that a
// runner can send it to its own standard error. The chip's port (P4) grows it.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>What every RP2350 block asks of its chip: rp2350js's IRPChip, as far as the ported blocks use it.</summary>
public interface IRPChip
{
    ILogger Logger { get; }

    /// <summary>Where the library's console.warn writes (Node's standard error). Not rpchip.ts's: a hook.</summary>
    TextWriter ConsoleWarn { get; }
}
