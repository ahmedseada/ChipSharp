//
// Copyright (c) 2010-2025 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Utilities/Packets/DynamicPropertiesObject.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; nullable annotations off for the file
// (#nullable disable), as Renode's code has none. Nothing else.
//

#nullable disable

using System;
using System.Collections.Generic;
using System.Dynamic;

namespace ChipSharp.Simulators.Renode.Utilities.Packets
{
    public class DynamicPropertiesObject : DynamicObject
    {
        public DynamicPropertiesObject()
        {
            fields = new Dictionary<string, object>();
            setters = new Dictionary<string, Action<object>>();
            getters = new Dictionary<string, Func<object>>();
        }

        public void ProvideProperty(string name, Action<object> setter = null, Func<object> getter = null)
        {
            if(setter != null)
            {
                setters[name] = setter;
            }
            if(getter != null)
            {
                getters[name] = getter;
            }
        }

        public override bool TrySetMember(SetMemberBinder binder, object value)
        {
            if(setters.TryGetValue(binder.Name, out var setter))
            {
                setter(value);
                return true;
            }

            fields[binder.Name] = value;
            return true;
        }

        public override bool TryGetMember(GetMemberBinder binder, out object result)
        {
            if(getters.TryGetValue(binder.Name, out var getter))
            {
                result = getter();
                return true;
            }

            if(!fields.TryGetValue(binder.Name, out result))
            {
                return base.TryGetMember(binder, out result);
            }

            return true;
        }

        private readonly Dictionary<string, object> fields;

        private readonly Dictionary<string, Func<object>> getters;
        private readonly Dictionary<string, Action<object>> setters;
    }
}