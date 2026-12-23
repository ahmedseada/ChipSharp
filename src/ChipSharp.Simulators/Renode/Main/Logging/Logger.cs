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
// Ported to C# from renode-infrastructure src/Emulator/Main/Logging/Logger.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace; nullable
// annotations off; Renode's backends replaced by one hook (Output) and a level (MinimumLogLevel): with no hook a line
// is not formatted; the extension methods keep their names (Log, NoisyLog, DebugLog, InfoLog, WarningLog, ErrorLog,
// LogUnhandledRead, LogUnhandledWrite) and messages, each one params overload for Renode's five; no tracing or
// profiling.
//
#nullable disable
using System;
using System.Globalization;

using ChipSharp.Simulators.Renode.Peripherals;

namespace ChipSharp.Simulators.Renode.Logging
{
    // Renode's logger sends each line to its backends (the monitor, a file); here a line goes to Output, a hook, when
    // one is set and the line's level is at least MinimumLogLevel. With no hook nothing is formatted: logging costs a
    // comparison. The hook is the process's, as Renode's logger is: what sets it takes the lines of every model.
    public static class Logger
    {
        /// <summary>Where the lines go: the element that logged (null for none), the level, the text; null for nowhere.</summary>
        public static Action<IEmulationElement, LogLevel, string> Output { get; set; }

        /// <summary>The lowest level that goes to <see cref="Output"/>; Renode's default is Info.</summary>
        public static LogLevel MinimumLogLevel { get; set; } = DefaultLogLevel;

        public static readonly LogLevel DefaultLogLevel = LogLevel.Info;

        public static void Log(LogLevel type, string message, params object[] args)
        {
            LogAs(null, type, message, args);
        }

        public static void Error(string message)
        {
            Log(LogLevel.Error, message);
        }

        public static void Warning(string message)
        {
            Log(LogLevel.Warning, message);
        }

        public static void Info(string message)
        {
            Log(LogLevel.Info, message);
        }

        public static void Debug(string message)
        {
            Log(LogLevel.Debug, message);
        }

        public static void Noisy(string message)
        {
            Log(LogLevel.Noisy, message);
        }

        public static void ErrorLog(this IEmulationElement e, string message, params object[] args)
        {
            LogAs(e, LogLevel.Error, message, args);
        }

        public static void WarningLog(this IEmulationElement e, string message, params object[] args)
        {
            LogAs(e, LogLevel.Warning, message, args);
        }

        public static void InfoLog(this IEmulationElement e, string message, params object[] args)
        {
            LogAs(e, LogLevel.Info, message, args);
        }

        public static void DebugLog(this IEmulationElement e, string message, params object[] args)
        {
            LogAs(e, LogLevel.Debug, message, args);
        }

        public static void NoisyLog(this IEmulationElement e, string message, params object[] args)
        {
            LogAs(e, LogLevel.Noisy, message, args);
        }

        public static void Log(this IEmulationElement e, LogLevel type, string message, params object[] args)
        {
            LogAs(e, type, message, args);
        }

        public static void LogAs(object o, LogLevel type, string message, params object[] args)
        {
            var output = Output;
            if(output == null || type < MinimumLogLevel)
            {
                return;
            }
            // as Renode's: a message given no arguments is printed as it is, not formatted
            var text = args == null || args.Length == 0 ? message : string.Format(CultureInfo.InvariantCulture, message, args);
            output(o as IEmulationElement, type, text);
        }

        public static void LogUnhandledRead(this IPeripheral peripheral, long offset)
        {
            var registerName = "";
            if(peripheral is IHasMappedRegisters mapped)
            {
                registerName = $" ({mapped.OffsetToString(offset)})";
            }
            peripheral.Log(LogLevel.Warning, "Unhandled read from offset 0x{0:X}{1}.", offset, registerName);
        }

        public static void LogUnhandledWrite(this IPeripheral peripheral, long offset, ulong value)
        {
            var registerName = "";
            if(peripheral is IHasMappedRegisters mapped)
            {
                registerName = $" ({mapped.OffsetToString(offset)})";
            }
            peripheral.Log(LogLevel.Warning, "Unhandled write to offset 0x{0:X}{1}, value 0x{2:X}.", offset, registerName, value);
        }
    }
}
