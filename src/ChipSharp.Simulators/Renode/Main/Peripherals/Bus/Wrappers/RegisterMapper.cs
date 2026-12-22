//
// Copyright (c) 2010-2026 Antmicro
// Copyright (c) 2011-2015 Realtime Embedded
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/Bus/Wrappers/RegisterMapper.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off; the search for enums marked RegistersDescription (none of the ported models has one) left out: the
// fallback, the nested enums named "...register...", is the search; Misc.GetAllNestedTypes is a private method of the
// class.
//
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

using ChipSharp.Simulators.Renode.Exceptions;

namespace ChipSharp.Simulators.Renode.Peripherals.Bus.Wrappers
{
    public class RegisterMapper
    {
        public RegisterMapper(Type type, string tag = null)
        {
            tagString = tag is null ? "" : $" in \"{tag}\"";
            if(type.IsEnum)
            {
                RegisterEnumMapping(type);
                return;
            }

            // Renode first looks for enums marked with its RegistersDescription attribute, which no ported model has;
            // its fallback, the nested enums whose name says "register", is the whole search here
            var types = GetAllNestedTypes(type);
            var interestingEnums = types.Where(t => t.BaseType == typeof(Enum) && t.Name.Contains("register", StringComparison.CurrentCultureIgnoreCase)).ToList();

            foreach(var interestingEnum in interestingEnums)
            {
                RegisterEnumMapping(interestingEnum);
            }
        }

        public void RegisterEnumMapping(Type @enum, int offset = 0)
        {
            if(!@enum.IsEnum)
            {
                throw new RecoverableException("@enum parameter must be an enum type");
            }

            foreach(var value in @enum.GetEnumValues())
            {
                var l = Convert.ToInt64(value) + offset;
                var s = Enum.GetName(@enum, value);

                if(!map.ContainsKey(l))
                {
                    map.Add(l, s);
                }
            }
        }

        public string ToString(long offset)
        {
            string name;
            if(!map.ContainsKey(offset))
            {
                var closestCandidates = map.Keys.Where(k => k < offset).ToList();
                if(closestCandidates.Count > 0)
                {
                    var closest = closestCandidates.Max();
                    name = $"{map[closest]}+0x{offset - closest:x}{tagString}";
                }
                else
                {
                    name = $"unknown{tagString}";
                }
            }
            else
            {
                name = map[offset];
            }

            return name;
        }

        // Renode's Misc.GetAllNestedTypes: the type's nested types and those of its base types
        private static IEnumerable<Type> GetAllNestedTypes(Type t)
        {
            if(t == null)
            {
                return Enumerable.Empty<Type>();
            }
            return t.GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Union(GetAllNestedTypes(t.BaseType));
        }

        private readonly string tagString;
        private readonly Dictionary<long, string> map = new Dictionary<long, string>();
    }
}
