//
// Copyright (c) 2010-2026 Antmicro
//
// This file is licensed under the MIT License.
// Full license text is available in 'licenses/MIT.txt'.
//
// The MIT License (MIT)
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
//
// Ported to C# from renode-infrastructure src/Emulator/Main/Utilities/Packets/PresentIfAttribute.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none. Nothing else.
//

#nullable disable

using System;

namespace ChipSharp.Simulators.Renode.Utilities.Packets
{
    /// <summary>
    /// Indicates that the decorated field or property is conditional and should only be processed
    /// (serialized or deserialized) if a specific boolean condition is met. <br />
    /// The member referenced by <see cref="ConditionPropertyName"/> must be a property or field
    /// of type <see cref="bool"/> within the same class. It must only rely on data
    /// from fields that are located earlier in the binary representation of the struct
    /// </summary>
    /// <remarks>
    /// When the condition evaluates to <c>false</c>, this field is completely omitted from the binary stream. <br />
    /// This causes the byte offset of all subsequent fields to shift if they do not have
    /// explicit fixed offsets (e.g. <c>[Offset(bytes: 16)]</c>).
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false, AllowMultiple = false)]
    public sealed class PresentIfAttribute : Attribute
    {
        public PresentIfAttribute(string methodName, params object[] args)
        {
            this.MethodName = methodName;
            this.Args = args;
        }

        public object[] Args { get; }

        public string MethodName { get; }
    }
}
