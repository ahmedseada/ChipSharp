//
// Copyright (c) 2010-2023 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Utilities/IfWrapper.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace; nullable
// annotations off. Nothing else.
//
#nullable disable
using System;

namespace ChipSharp.Simulators.Renode.Utilities
{
    /// <summary>
    /// Wrapper class for fluent conditional actions.
    /// </summary>
    public class IfWrapper<T>
    {
        /// <summary>
        /// The constructor.
        /// </summary>
        /// <param name="value">The object instance being wrapped.</param>
        /// <param name="condition">The condition which will be used by
        ///   <see cref="Then"/> and <see cref="Else"/>.</param>
        public IfWrapper(T value, bool condition)
        {
            this.value = value;
            this.condition = condition;
        }

        /// <summary>
        /// Executes the specified action on the wrapped object if the condition is true.
        /// </summary>
        /// <param name="action">The action to execute.</param>
        /// <returns>The current <see cref="IfWrapper{T}"/> instance.</returns>
        public IfWrapper<T> Then(Action<T> action)
        {
            if(condition)
            {
                action(value);
            }
            return this;
        }

        /// <summary>
        /// Executes the specified action on the wrapped object if the condition is false.
        /// </summary>
        /// <param name="action">The action to execute.</param>
        /// <returns>The wrapped object.</returns>
        public T Else(Action<T> action)
        {
            if(!condition)
            {
                action(value);
            }
            return value;
        }

        /// <summary>
        /// Ends the conditional block and returns the wrapped object.
        /// </summary>
        /// <returns>The wrapped object.</returns>
        public T EndIf()
        {
            return value;
        }

        private readonly T value;
        private readonly bool condition;
    }
}