//
// Copyright (c) 2010-2023 Antmicro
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
// Ported to C# from renode-infrastructure src/Emulator/Main/Utilities/EnumConverter.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace; nullable
// annotations off; the three converters reinterpret the enum's underlying bits (Unsafe.As) instead of compiling an
// Expression.Convert, with the same results: a value cut to the enum's width going in, sign-extended to 64 bits coming
// out of a signed enum.
//
#nullable disable
using System;
using System.Runtime.CompilerServices;

namespace ChipSharp.Simulators.Renode.Utilities
{
    static class EnumConverter<TEnum> where TEnum : struct, IConvertible
    {
        public static readonly Func<ulong, TEnum> ToEnum = GenerateEnumConverter();

        public static readonly Func<TEnum, uint> ToUInt32 = GenerateUInt32Converter();

        public static readonly Func<TEnum, ulong> ToUInt64 = GenerateUInt64Converter();

        // Renode compiles a conversion expression; this converts through the enum's underlying bits the same way
        // (a value wider than the enum's type is cut to it, a signed enum is sign-extended to 64 bits)
        private static Func<ulong, TEnum> GenerateEnumConverter()
        {
            return value =>
            {
                switch(Unsafe.SizeOf<TEnum>())
                {
                case 1:
                    var b = (byte)value;
                    return Unsafe.As<byte, TEnum>(ref b);
                case 2:
                    var s = (ushort)value;
                    return Unsafe.As<ushort, TEnum>(ref s);
                case 4:
                    var i = (uint)value;
                    return Unsafe.As<uint, TEnum>(ref i);
                default:
                    return Unsafe.As<ulong, TEnum>(ref value);
                }
            };
        }

        private static Func<TEnum, uint> GenerateUInt32Converter()
        {
            return value => (uint)ToUInt64(value);
        }

        private static Func<TEnum, ulong> GenerateUInt64Converter()
        {
            var signed = Type.GetTypeCode(Enum.GetUnderlyingType(typeof(TEnum))) is TypeCode.SByte or TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64;
            return value =>
            {
                switch(Unsafe.SizeOf<TEnum>())
                {
                case 1:
                    var b = Unsafe.As<TEnum, byte>(ref value);
                    return signed ? (ulong)(long)(sbyte)b : b;
                case 2:
                    var s = Unsafe.As<TEnum, ushort>(ref value);
                    return signed ? (ulong)(long)(short)s : s;
                case 4:
                    var i = Unsafe.As<TEnum, uint>(ref value);
                    return signed ? (ulong)(long)(int)i : i;
                default:
                    return Unsafe.As<TEnum, ulong>(ref value);
                }
            };
        }
    }
}
