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
// Ported to C# from renode-infrastructure src/Emulator/Peripherals/Peripherals/STM32Series.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespaces; nullable
// annotations off. Nothing else.
//

#nullable disable

namespace ChipSharp.Simulators.Renode.Peripherals
{
    public enum STM32Series
    {
        /* For F0 series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32f0-series/documentation.html
         */
        F0,

        /* For F1 series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32f1-series/documentation.html
         */
        F1,

        /* For F4 series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32f4-series/documentation.html
         * */
        F4,

        /* For F7 series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32f7-series/documentation.html
         */
        F7,

        /* For H7 series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32h7-series/documentation.html
         */
        H7,

        /* For G0 series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32g0-series/documentation.html
         */
        G0,

        /* For L0 series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32l0-series.html
         */
        L0,

        /* For L1 series technical documentation and reference manual, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32l1-series/documentation.html
         */
        L1,

        /* For L5 series technical documentation and reference manual, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32l5-series/documentation.html
         */
        L5,

        /* For WBA series technical documentation and reference manuals, see
         * https://www.st.com/en/microcontrollers-microprocessors/stm32wba-series/documentation.html
         */
        WBA,
    }
}
