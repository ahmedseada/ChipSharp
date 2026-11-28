/* SDCC 4.6.0, STM8: GCSE drops a store in a loop. Build: sdcc -mstm8 --opt-code-size --out-fmt-ihx gcse.c; run:
   ucsim_stm8 -t STM8S103 -q -S uart=1,out=uart.txt -G gcse.ihx < NUL. Each line of uart.txt is a report:
   2 hex digits of kind (1: an int printed), 8 of value. See report.txt. */
/* The tests' startup and console for a chip whose runtime is still to come: what the program writes goes to the
   test through cs_kind and cs_value, at each call of report() (see ChipConsole). */
#include <stdint.h>

#pragma disable_warning 85

volatile uint8_t cs_kind;
volatile uint32_t cs_value;
void report(void);
int32_t chipsharp_entry(void);

#define PUT(kind, value) do { cs_value = (uint32_t)(value); cs_kind = (kind); report(); } while (0)
#define LENGTH_OFFSET 2
#define DATA_OFFSET 8

#ifdef __SDCC_pdk14
#define STOP() __asm__("disgint\n stopsys")
#else
#define STOP() __asm__("sim\n halt")
#endif

/* fixed text's descriptors: a string's chars take one byte each, or two */
const uint8_t chipsharp_string_type = 1;
const uint8_t chipsharp_wide_string_type = 2;

static void write_string(const uint8_t *s)
{
    if (s == 0)
    {
        return;
    }

    uint8_t wide = *(const uint8_t *const *)s == &chipsharp_wide_string_type;
    uint16_t length = (uint16_t)*(const int32_t *)(s + LENGTH_OFFSET);
    const uint8_t *data = s + DATA_OFFSET;
    for (uint16_t i = 0; i < length; i++)
    {
        PUT(6, wide ? ((const uint16_t *)data)[i] : data[i]);
    }
}

/* what a function that checks the stack calls when it has run out */
void chipsharp_stack_overflow(void)
{
    PUT(13, 65535);
    STOP();
}

void ChipSharp_Runtime_IndexOutOfRange(void)
{
    PUT(13, 1);
    STOP();
}

void ChipSharp_Runtime_WriteLineBool(uint32_t p0)
{
    PUT(5, p0);
    PUT(8, 0);
}

void ChipSharp_Runtime_DivideByZero(void)
{
    PUT(13, 0);
    STOP();
}

void ChipSharp_Runtime_Overflow(void)
{
    PUT(13, 2);
    STOP();
}

void ChipSharp_Runtime_WriteLineInt32(uint32_t p0)
{
    PUT(1, p0);
    PUT(8, 0);
}

void ChipSharp_Runtime_WriteLineUInt32(uint32_t p0)
{
    PUT(2, p0);
    PUT(8, 0);
}

#ifdef __SDCC_pdk14
__sfr __at(0x03) CLKMD;
unsigned char __sdcc_external_startup(void) { CLKMD = 0x3c; return 0; }
#endif

void main(void)
{
    int32_t result = chipsharp_entry();
    PUT(12, (uint16_t)result);
    STOP();
}

/* The tests' report() for uCsim: each report on UART1 as ten hex digits (kind, value) and a newline. */
#include <stdint.h>

extern volatile uint8_t cs_kind;
extern volatile uint32_t cs_value;

#define UART1_SR (*(volatile uint8_t *)0x5230)
#define UART1_DR (*(volatile uint8_t *)0x5231)
#define UART1_BRR1 (*(volatile uint8_t *)0x5232)
#define UART1_BRR2 (*(volatile uint8_t *)0x5233)
#define UART1_CR2 (*(volatile uint8_t *)0x5235)

static void put(uint8_t value)
{
    while (!(UART1_SR & 0x80))
    {
    }

    UART1_DR = value;
}

static void hex(uint8_t value)
{
    put("0123456789abcdef"[value >> 4]);
    put("0123456789abcdef"[value & 15]);
}

void report(void)
{
    uint32_t value = cs_value;
    uint8_t kind = cs_kind;
    if (!(UART1_CR2 & 0x08))
    {
        UART1_BRR2 = 0x00;
        UART1_BRR1 = 0x01;
        UART1_CR2 = 0x08;
    }

    hex(kind);
    hex((uint8_t)(value >> 24));
    hex((uint8_t)(value >> 16));
    hex((uint8_t)(value >> 8));
    hex((uint8_t)value);
    put(10);
    if (kind == 12 || kind == 13)
    {
        while (!(UART1_SR & 0x40))
        {
        }
    }
}


/* Fuzz51: C written by ChipSharp's c code generator for target 'stm8s103-board'. */

#include <stdint.h>
#include <stddef.h>

#ifdef __SDCC
/* SDCC's warnings of what the code below does on purpose: an address of constant data (in code memory) is an
   ordinary uint8_t * like any other, which nothing writes through (357); a branch whose condition is known,
   and the code it skips (110, 126); a value a loop carries, which it may take for one read before it is set
   (84: every variable here starts with a value) */
#pragma disable_warning 84
#pragma disable_warning 110
#pragma disable_warning 126
#pragma disable_warning 357
#endif

/* what the code below counts on, checked when it is compiled: the pointer size; two's complement, which
   signed operations read their operands in; an arithmetic shift right of a negative number; an int of at
   most 32 bits, so that a uint32_t is never made a (signed) int */
typedef char cs_pointer_size[sizeof(void *) == 2 ? 1 : -1];
typedef char cs_twos_complement[(int8_t)0xFF == -1
    && (int32_t)0xFFFFFFFFu == -1 ? 1 : -1];
typedef char cs_arithmetic_shift[(-2 >> 1) == -1 ? 1 : -1];
typedef char cs_int_width[(unsigned)-1 <= 0xFFFFFFFFu ? 1 : -1];
/* the C types as the target file says the compiler has them */
typedef char cs_target_types[sizeof(int) == 2
    && sizeof(long) == 4
    && sizeof(long long) == 8
    && sizeof(float) == 4
    && sizeof(void *) == 2
    && sizeof(void (*)(void)) == 2
    && (char)-1 > 0 ? 1 : -1];

struct ChipSharp_Array
{
    uint8_t *data_;
    uint32_t length;
};

struct cs_a16_i32
{
    uint32_t e[16];
};

/* the layout of every struct, as TIR lays it out on the target */
typedef char cs_layout_ChipSharp_Array[sizeof(struct ChipSharp_Array) == 6
    && offsetof(struct ChipSharp_Array, length) == 2 ? 1 : -1];
typedef char cs_layout_cs_a16_i32[sizeof(struct cs_a16_i32) == 64 ? 1 : -1];

/* the runtime's */
void ChipSharp_Runtime_IndexOutOfRange(void);
void ChipSharp_Runtime_WriteLineBool(uint32_t p_value);
void ChipSharp_Runtime_DivideByZero(void);
void ChipSharp_Runtime_Overflow(void);
void ChipSharp_Runtime_WriteLineInt32(uint32_t p_value);
void ChipSharp_Runtime_WriteLineUInt32(uint32_t p_value);

/* the program's */
static void Program_Main(void);
static void Program_F0(uint32_t p_k);
static void Program_F1(uint32_t p_k);
static uint32_t Program_Remi(uint32_t p_a, uint32_t p_b);
static void ChipSharp_Array_Make(struct ChipSharp_Array *cs_result, uint8_t *p_data, uint32_t p_length);
static void ChipSharp_Array_CheckIndex(struct ChipSharp_Array p_array, uint32_t p_index);
static uint32_t ChipSharp_Array_Length(struct ChipSharp_Array p_array);
static uint8_t *ChipSharp_Array_Data(struct ChipSharp_Array p_array);
static uint32_t ChipSharp_Division_Div(uint32_t p_left, uint32_t p_right);
static uint32_t ChipSharp_Division_Rem(uint32_t p_left, uint32_t p_right);

static uint32_t Program_input = 1;

static const struct cs_a16_i32 Program_Ints = { { 0, 1, (uint32_t)-1, 7, 127, 128, 255, (uint32_t)-128, 32767, (uint32_t)-32768, (uint32_t)65535, (uint32_t)2147483647, (uint32_t)-2147483648, (uint32_t)1000000007, (uint32_t)-123456789, (uint32_t)1437226410 } };

static void Program_Main(void)
{
    uint32_t s_V_0;

    {
        uint32_t t1 = *(volatile uint32_t *)&Program_input;
        s_V_0 = t1;
    }

IL_001a:
    {
        uint32_t t7 = s_V_0;
        uint32_t t9 = *(volatile uint32_t *)&Program_input;
        uint32_t t11 = t9 + 3;
        uint8_t t12 = (int32_t)t7 < (int32_t)t11;
        if (!t12) goto IL_0026;
    }

    /* IL_000a */
    {
        uint32_t t2 = s_V_0;
        Program_F0(t2);
        uint32_t t3 = s_V_0;
        Program_F1(t3);
        uint32_t t4 = s_V_0;
        uint32_t t6 = t4 + 1;
        s_V_0 = t6;
        goto IL_001a;
    }

IL_0026:
    return;
}

static void Program_F0(uint32_t p_k)
{
    uint8_t s_V_0;
    uint8_t s_V_1;
    uint16_t s_V_2;
    uint16_t s_V_3;
    uint16_t s_V_4;
    uint32_t s_V_5;
    uint32_t s_V_6;
    uint32_t s_V_7 = 0;
    uint32_t s_V_8 = 0;
    uint16_t s_V_9 = 0;
    uint8_t s_V_10 = 0;
    uint8_t s_V_11 = 0;
    uint32_t s_stack0_i32 = 0;

    {
        struct ChipSharp_Array t2;
        ChipSharp_Array_Make(&t2, (uint8_t *)&Program_Ints, 16);
        uint32_t t4 = p_k + 5;
        uint32_t t6 = t4 & 15;
        ChipSharp_Array_CheckIndex(t2, t6);
        uint8_t *t7 = ChipSharp_Array_Data(t2);
        uint32_t t9 = ((uint32_t *)t7)[(int16_t)t6];
        uint8_t t10 = (uint8_t)t9;
        s_V_0 = t10;
        struct ChipSharp_Array t13;
        ChipSharp_Array_Make(&t13, (uint8_t *)&Program_Ints, 16);
        uint32_t t15 = p_k + 12;
        uint32_t t17 = t15 & 15;
        ChipSharp_Array_CheckIndex(t13, t17);
        uint8_t *t18 = ChipSharp_Array_Data(t13);
        uint32_t t20 = ((uint32_t *)t18)[(int16_t)t17];
        uint8_t t21 = (uint8_t)t20;
        s_V_1 = t21;
        struct ChipSharp_Array t24;
        ChipSharp_Array_Make(&t24, (uint8_t *)&Program_Ints, 16);
        uint32_t t26 = p_k + 6;
        uint32_t t28 = t26 & 15;
        ChipSharp_Array_CheckIndex(t24, t28);
        uint8_t *t29 = ChipSharp_Array_Data(t24);
        uint32_t t31 = ((uint32_t *)t29)[(int16_t)t28];
        uint16_t t32 = (uint16_t)t31;
        s_V_2 = t32;
        struct ChipSharp_Array t35;
        ChipSharp_Array_Make(&t35, (uint8_t *)&Program_Ints, 16);
        uint32_t t37 = p_k + 7;
        uint32_t t39 = t37 & 15;
        ChipSharp_Array_CheckIndex(t35, t39);
        uint8_t *t40 = ChipSharp_Array_Data(t35);
        uint32_t t42 = ((uint32_t *)t40)[(int16_t)t39];
        uint16_t t43 = (uint16_t)t42;
        s_V_3 = t43;
        struct ChipSharp_Array t46;
        ChipSharp_Array_Make(&t46, (uint8_t *)&Program_Ints, 16);
        uint32_t t48 = p_k + 3;
        uint32_t t50 = t48 & 15;
        ChipSharp_Array_CheckIndex(t46, t50);
        uint8_t *t51 = ChipSharp_Array_Data(t46);
        uint32_t t53 = ((uint32_t *)t51)[(int16_t)t50];
        uint16_t t54 = (uint16_t)t53;
        s_V_4 = t54;
        struct ChipSharp_Array t57;
        ChipSharp_Array_Make(&t57, (uint8_t *)&Program_Ints, 16);
        uint32_t t59 = p_k + 2;
        uint32_t t61 = t59 & 15;
        ChipSharp_Array_CheckIndex(t57, t61);
        uint8_t *t62 = ChipSharp_Array_Data(t57);
        uint32_t t64 = ((uint32_t *)t62)[(int16_t)t61];
        s_V_5 = t64;
        struct ChipSharp_Array t67;
        ChipSharp_Array_Make(&t67, (uint8_t *)&Program_Ints, 16);
        uint32_t t69 = p_k + 12;
        uint32_t t71 = t69 & 15;
        ChipSharp_Array_CheckIndex(t67, t71);
        uint8_t *t72 = ChipSharp_Array_Data(t67);
        uint32_t t74 = ((uint32_t *)t72)[(int16_t)t71];
        s_V_6 = t74;
        uint16_t t75 = s_V_4;
        uint16_t t77 = (uint16_t)(t75 % 10);
        uint16_t t78 = s_V_4;
        uint32_t t79 = (uint32_t)t77;
        uint32_t t80 = (uint32_t)t78;
        uint8_t t81 = (int32_t)t79 > (int32_t)t80;
        if (!t81) goto IL_006e;
    }

    /* IL_0071 */
    s_stack0_i32 = 1;
    goto IL_0072;

IL_006e:
    s_stack0_i32 = 1;

IL_0072:
    {
        uint32_t t84 = s_stack0_i32;
        ChipSharp_Runtime_WriteLineBool(t84);
        uint16_t t85 = s_V_3;
        uint8_t t86 = s_V_0;
        uint32_t t87 = (uint32_t)t85;
        uint32_t t88 = (uint32_t)(int8_t)t86;
        uint32_t t89 = t87 * t88;
        uint16_t t90 = s_V_3;
        uint8_t t91 = (uint8_t)t90;
        uint32_t t92 = (uint32_t)(int8_t)t91;
        uint8_t t93 = (int32_t)t89 > (int32_t)t92;
        if (!t93) goto IL_007e;
    }

    /* IL_0081 */
    {
        uint8_t t96 = s_V_0;
        uint32_t t97 = (uint32_t)(int8_t)t96;
        s_stack0_i32 = t97;
        goto IL_0082;
    }

IL_007e:
    {
        uint16_t t94 = s_V_3;
        uint32_t t95 = (uint32_t)t94;
        s_stack0_i32 = t95;
    }

IL_0082:
    {
        uint8_t t98 = s_V_0;
        uint32_t t99 = s_stack0_i32;
        uint32_t t100 = (uint32_t)(int8_t)t98;
        uint8_t t101 = t99 != t100;
        if (!t101) goto IL_0085;
    }

    /* IL_0089 */
    {
        uint32_t t104 = s_V_6;
        s_stack0_i32 = t104;
        goto IL_008b;
    }

IL_0085:
    {
        uint16_t t102 = s_V_4;
        uint32_t t103 = (uint32_t)t102;
        s_stack0_i32 = t103;
    }

IL_008b:
    {
        uint32_t t105 = s_stack0_i32;
        uint32_t t107 = t105 % 7;
        uint16_t t108 = s_V_3;
        uint16_t t109 = s_V_3;
        uint32_t t110 = (uint32_t)t108;
        uint32_t t111 = (uint32_t)t109;
        uint32_t t112 = t110 * t111;
        uint16_t t113 = (uint16_t)t112;
        uint32_t t114 = (uint32_t)t113;
        uint8_t t115 = t107 != t114;
        if (!t115) goto IL_0093;
    }

    /* IL_009c */
    s_V_7 = (uint32_t)-1;

IL_00b2:
    {
        uint32_t t131 = s_V_7;
        uint32_t t133 = p_k & 3;
        uint32_t t135 = t133 + 3;
        uint8_t t136 = (int32_t)t131 < (int32_t)t135;
        if (!t136) goto IL_00bb;
    }

    /* IL_00a1 */
    {
        uint16_t t122 = s_V_2;
        uint32_t t123 = (uint32_t)(int16_t)t122;
        uint32_t t125 = t123 - 1;
        uint16_t t126 = (uint16_t)t125;
        s_V_2 = t126;
        s_V_3 = (uint16_t)-1;
        uint32_t t128 = s_V_7;
        uint32_t t130 = t128 + 1;
        s_V_7 = t130;
        goto IL_00b2;
    }

IL_0093:
    {
        uint16_t t116 = s_V_4;
        uint32_t t117 = (uint32_t)t116;
        uint32_t t119 = t117 - 1;
        uint16_t t120 = (uint16_t)t119;
        s_V_4 = t120;
    }

IL_00bb:
    {
        uint16_t t137 = s_V_2;
        uint32_t t138 = (uint32_t)(int16_t)t137;
        uint32_t t140 = t138 + 1;
        uint16_t t141 = (uint16_t)t140;
        s_V_2 = t141;
        s_V_8 = 0;
    }

IL_00e9:
    {
        uint32_t t167 = s_V_8;
        uint32_t t169 = p_k & 3;
        uint32_t t171 = t169 + 1;
        uint8_t t172 = (int32_t)t167 < (int32_t)t171;
        if (!t172) goto IL_00f2;
    }

    /* IL_00c5 */
    {
        uint32_t t143 = s_V_8;
        uint32_t t144 = s_V_8;
        uint32_t t145 = t143 - t144;
        uint16_t t146 = (uint16_t)t145;
        uint16_t t148 = (uint16_t)((int16_t)t146 % 1000);
        uint8_t t149 = (uint8_t)t148;
        uint8_t t151 = (uint8_t)((int8_t)t149 % -2);
        uint32_t t152 = (uint32_t)(int8_t)t151;
        s_V_5 = t152;
        uint16_t t153 = s_V_2;
        s_V_9 = t153;
        uint16_t t154 = s_V_9;
        uint32_t t155 = (uint32_t)(int16_t)t154;
        uint8_t t157 = t155 == 0;
        if (t157) goto IL_00e3;
    }

    /* IL_00dd */
    {
        uint16_t t158 = s_V_2;
        uint16_t t159 = s_V_9;
        uint32_t t160 = (uint32_t)(int16_t)t158;
        uint32_t t161 = (uint32_t)(int16_t)t159;
        uint32_t t162 = ChipSharp_Division_Div(t160, t161);
        uint16_t t163 = (uint16_t)t162;
        s_V_2 = t163;
    }

IL_00e3:
    {
        uint32_t t164 = s_V_8;
        uint32_t t166 = t164 + 1;
        s_V_8 = t166;
        goto IL_00e9;
    }

IL_00f2:
    {
        uint32_t t173 = s_V_5;
        uint8_t t174 = (uint8_t)t173;
        s_V_10 = t174;
        uint8_t t175 = s_V_10;
        uint32_t t176 = (uint32_t)(int8_t)t175;
        uint8_t t178 = t176 == 0;
        if (t178) goto IL_0101;
    }

    /* IL_00fb */
    {
        uint8_t t179 = s_V_0;
        uint8_t t180 = s_V_10;
        uint32_t t181 = (uint32_t)(int8_t)t179;
        uint32_t t182 = (uint32_t)(int8_t)t180;
        uint32_t t183 = ChipSharp_Division_Div(t181, t182);
        uint8_t t184 = (uint8_t)t183;
        s_V_0 = t184;
    }

IL_0101:
    {
        s_V_11 = 0;
        uint8_t t186 = s_V_11;
        uint8_t t188 = t186 == 0;
        if (t188) goto IL_010e;
    }

    /* IL_0108 */
    {
        uint16_t t189 = s_V_2;
        uint8_t t190 = s_V_11;
        uint16_t t191 = (uint16_t)t190;
        uint32_t t192 = (uint32_t)(int16_t)t189;
        uint32_t t193 = (uint32_t)(int16_t)t191;
        uint32_t t194 = ChipSharp_Division_Rem(t192, t193);
        uint16_t t195 = (uint16_t)t194;
        s_V_2 = t195;
    }

IL_010e:
    {
        uint8_t t196 = s_V_0;
        uint32_t t197 = (uint32_t)(int8_t)t196;
        ChipSharp_Runtime_WriteLineInt32(t197);
        uint8_t t198 = s_V_1;
        uint32_t t199 = (uint32_t)t198;
        ChipSharp_Runtime_WriteLineInt32(t199);
        uint16_t t200 = s_V_2;
        uint32_t t201 = (uint32_t)(int16_t)t200;
        ChipSharp_Runtime_WriteLineInt32(t201);
        uint16_t t202 = s_V_3;
        uint32_t t203 = (uint32_t)t202;
        ChipSharp_Runtime_WriteLineInt32(t203);
        uint16_t t204 = s_V_4;
        uint32_t t205 = (uint32_t)t204;
        ChipSharp_Runtime_WriteLineInt32(t205);
        uint32_t t206 = s_V_5;
        ChipSharp_Runtime_WriteLineInt32(t206);
        uint32_t t207 = s_V_6;
        ChipSharp_Runtime_WriteLineUInt32(t207);
        return;
    }
}

static void Program_F1(uint32_t p_k)
{
    uint8_t s_V_0;
    uint8_t s_V_1;
    uint16_t s_V_2;
    uint16_t s_V_3;
    uint16_t s_V_4;
    uint32_t s_V_5;
    uint32_t s_V_6;
    uint32_t s_V_7;
    uint32_t s_V_8 = 0;
    uint32_t s_stack0_i32 = 0;

    {
        struct ChipSharp_Array t2;
        ChipSharp_Array_Make(&t2, (uint8_t *)&Program_Ints, 16);
        uint32_t t4 = p_k + 10;
        uint32_t t6 = t4 & 15;
        ChipSharp_Array_CheckIndex(t2, t6);
        uint8_t *t7 = ChipSharp_Array_Data(t2);
        uint32_t t9 = ((uint32_t *)t7)[(int16_t)t6];
        uint8_t t10 = (uint8_t)t9;
        s_V_0 = t10;
        struct ChipSharp_Array t13;
        ChipSharp_Array_Make(&t13, (uint8_t *)&Program_Ints, 16);
        uint32_t t15 = p_k & 15;
        ChipSharp_Array_CheckIndex(t13, t15);
        uint8_t *t16 = ChipSharp_Array_Data(t13);
        uint32_t t18 = ((uint32_t *)t16)[(int16_t)t15];
        uint8_t t19 = (uint8_t)t18;
        s_V_1 = t19;
        struct ChipSharp_Array t22;
        ChipSharp_Array_Make(&t22, (uint8_t *)&Program_Ints, 16);
        uint32_t t24 = p_k + 12;
        uint32_t t26 = t24 & 15;
        ChipSharp_Array_CheckIndex(t22, t26);
        uint8_t *t27 = ChipSharp_Array_Data(t22);
        uint32_t t29 = ((uint32_t *)t27)[(int16_t)t26];
        uint16_t t30 = (uint16_t)t29;
        s_V_2 = t30;
        struct ChipSharp_Array t33;
        ChipSharp_Array_Make(&t33, (uint8_t *)&Program_Ints, 16);
        uint32_t t35 = p_k + 4;
        uint32_t t37 = t35 & 15;
        ChipSharp_Array_CheckIndex(t33, t37);
        uint8_t *t38 = ChipSharp_Array_Data(t33);
        uint32_t t40 = ((uint32_t *)t38)[(int16_t)t37];
        uint16_t t41 = (uint16_t)t40;
        s_V_3 = t41;
        struct ChipSharp_Array t44;
        ChipSharp_Array_Make(&t44, (uint8_t *)&Program_Ints, 16);
        uint32_t t46 = p_k + 5;
        uint32_t t48 = t46 & 15;
        ChipSharp_Array_CheckIndex(t44, t48);
        uint8_t *t49 = ChipSharp_Array_Data(t44);
        uint32_t t51 = ((uint32_t *)t49)[(int16_t)t48];
        uint16_t t52 = (uint16_t)t51;
        s_V_4 = t52;
        struct ChipSharp_Array t55;
        ChipSharp_Array_Make(&t55, (uint8_t *)&Program_Ints, 16);
        uint32_t t57 = p_k + 2;
        uint32_t t59 = t57 & 15;
        ChipSharp_Array_CheckIndex(t55, t59);
        uint8_t *t60 = ChipSharp_Array_Data(t55);
        uint32_t t62 = ((uint32_t *)t60)[(int16_t)t59];
        s_V_5 = t62;
        struct ChipSharp_Array t65;
        ChipSharp_Array_Make(&t65, (uint8_t *)&Program_Ints, 16);
        uint32_t t67 = p_k + 9;
        uint32_t t69 = t67 & 15;
        ChipSharp_Array_CheckIndex(t65, t69);
        uint8_t *t70 = ChipSharp_Array_Data(t65);
        uint32_t t72 = ((uint32_t *)t70)[(int16_t)t69];
        s_V_6 = t72;
        uint32_t t73 = s_V_6;
        uint32_t t75 = t73 - 1;
        s_V_6 = t75;
        s_V_7 = 1;
    }

IL_008d:
    {
        uint32_t t97 = s_V_7;
        uint32_t t99 = p_k & 3;
        uint32_t t101 = t99 + 2;
        uint8_t t102 = (int32_t)t97 < (int32_t)t101;
        if (!t102) goto IL_0096;
    }

    /* IL_006f */
    {
        uint16_t t77 = s_V_4;
        uint16_t t79 = (uint16_t)(t77 >> 8);
        uint32_t t80 = (uint32_t)t79;
        ChipSharp_Runtime_WriteLineInt32(t80);
        uint16_t t81 = s_V_3;
        uint32_t t82 = (uint32_t)t81;
        uint32_t t84 = t82 << 2;
        uint16_t t85 = (uint16_t)t84;
        uint32_t t86 = s_V_6;
        uint32_t t88 = 0 - t86;
        uint32_t t90 = t88 ^ (uint32_t)-1;
        uint32_t t91 = (uint32_t)(int16_t)t85;
        uint8_t t92 = t91 == t90;
        uint32_t t93 = (uint32_t)t92;
        ChipSharp_Runtime_WriteLineBool(t93);
        uint32_t t94 = s_V_7;
        uint32_t t96 = t94 + 1;
        s_V_7 = t96;
        goto IL_008d;
    }

IL_0096:
    {
        uint16_t t103 = s_V_2;
        uint32_t t104 = (uint32_t)(int16_t)t103;
        uint32_t t106 = t104 + 1;
        uint16_t t107 = (uint16_t)t106;
        s_V_2 = t107;
        s_V_8 = (uint32_t)-1;
    }

IL_00cb:
    {
        uint32_t t131 = s_V_8;
        uint32_t t133 = p_k & 3;
        uint32_t t135 = t133 + 4;
        uint8_t t136 = (int32_t)t131 < (int32_t)t135;
        if (!t136) goto IL_00d4;
    }

    /* IL_00a0 */
    {
        uint32_t t109 = s_V_8;
        uint32_t t111 = t109 ^ (uint32_t)-1;
        uint8_t t113 = (uint32_t)-536870912 == t111;
        if (!t113) goto IL_00aa;
    }

    /* IL_00ae */
    s_stack0_i32 = 0;
    goto IL_00af;

IL_00aa:
    {
        uint32_t t114 = s_V_5;
        s_stack0_i32 = t114;
    }

IL_00af:
    {
        uint32_t t116 = s_stack0_i32;
        s_V_5 = t116;
        ChipSharp_Runtime_WriteLineUInt32(0);
        uint32_t t118 = s_V_5;
        uint8_t t119 = s_V_0;
        uint8_t t120 = s_V_1;
        uint16_t t121 = (uint16_t)(int8_t)t119;
        uint16_t t122 = (uint16_t)t120;
        uint16_t t123 = (uint16_t)(t121 - t122);
        uint32_t t124 = (uint32_t)(int16_t)t123;
        uint32_t t126 = (uint32_t)((int32_t)t124 >> 29);
        uint32_t t127 = t118 & t126;
        ChipSharp_Runtime_WriteLineInt32(t127);
        uint32_t t128 = s_V_8;
        uint32_t t130 = t128 + 1;
        s_V_8 = t130;
        goto IL_00cb;
    }

IL_00d4:
    {
        uint8_t t137 = s_V_0;
        uint32_t t138 = s_V_6;
        uint32_t t139 = (uint32_t)(int8_t)t137;
        uint32_t t140 = Program_Remi(t139, t138);
        ChipSharp_Runtime_WriteLineInt32(t140);
        uint8_t t141 = s_V_0;
        uint16_t t142 = (uint16_t)(int8_t)t141;
        uint16_t t144 = (uint16_t)(t142 + 1);
        uint8_t t145 = (uint8_t)t144;
        s_V_0 = t145;
        uint8_t t146 = s_V_0;
        uint32_t t147 = (uint32_t)(int8_t)t146;
        ChipSharp_Runtime_WriteLineInt32(t147);
        uint8_t t148 = s_V_1;
        uint32_t t149 = (uint32_t)t148;
        ChipSharp_Runtime_WriteLineInt32(t149);
        uint16_t t150 = s_V_2;
        uint32_t t151 = (uint32_t)(int16_t)t150;
        ChipSharp_Runtime_WriteLineInt32(t151);
        uint16_t t152 = s_V_3;
        uint32_t t153 = (uint32_t)t152;
        ChipSharp_Runtime_WriteLineInt32(t153);
        uint16_t t154 = s_V_4;
        uint32_t t155 = (uint32_t)t154;
        ChipSharp_Runtime_WriteLineInt32(t155);
        uint32_t t156 = s_V_5;
        ChipSharp_Runtime_WriteLineInt32(t156);
        uint32_t t157 = s_V_6;
        ChipSharp_Runtime_WriteLineUInt32(t157);
        return;
    }
}

static uint32_t Program_Remi(uint32_t p_a, uint32_t p_b)
{
    {
        uint8_t t1 = p_b == 0;
        if (t1) goto IL_0013;
    }

    /* IL_0003 */
    {
        uint8_t t3 = p_b != (uint32_t)-1;
        if (t3) goto IL_000f;
    }

    /* IL_0007 */
    {
        uint8_t t5 = p_a == (uint32_t)-2147483648;
        if (!t5) goto IL_000f;
    }

IL_0013:
    return p_a;

IL_000f:
    {
        uint32_t t6 = ChipSharp_Division_Rem(p_a, p_b);
        return t6;
    }
}

static void ChipSharp_Array_Make(struct ChipSharp_Array *cs_result, uint8_t *p_data, uint32_t p_length)
{
    struct ChipSharp_Array s_array = { 0 };

    s_array.data_ = p_data;
    s_array.length = p_length;
    *cs_result = s_array;
    return;
}

static void ChipSharp_Array_CheckIndex(struct ChipSharp_Array p_array, uint32_t p_index)
{
    {
        uint32_t t0 = ChipSharp_Array_Length(p_array);
        uint8_t t1 = p_index < t0;
        if (!t1) goto out_of_range;
    }

    /* in_range */
    return;

out_of_range:
    ChipSharp_Runtime_IndexOutOfRange();
    return;
}

static uint32_t ChipSharp_Array_Length(struct ChipSharp_Array p_array)
{
    struct ChipSharp_Array s_array;

    {
        s_array = p_array;
        uint32_t t2 = s_array.length;
        return t2;
    }
}

static uint8_t *ChipSharp_Array_Data(struct ChipSharp_Array p_array)
{
    struct ChipSharp_Array s_array;

    {
        s_array = p_array;
        uint8_t *t2 = s_array.data_;
        return t2;
    }
}

static uint32_t ChipSharp_Division_Div(uint32_t p_left, uint32_t p_right)
{
    {
        uint8_t t1 = p_right == 0;
        if (!t1) goto not_zero;
    }

    /* by_zero */
    ChipSharp_Runtime_DivideByZero();
    return 0;

not_zero:
    {
        uint8_t t5 = p_right == (uint32_t)-1;
        if (!t5) goto divide;
    }

    /* by_minus_one */
    {
        uint32_t t7 = 0 - p_left;
        uint8_t t8 = p_left == t7;
        if (!t8) goto divide;
    }

    /* own_negative */
    {
        uint8_t t10 = p_left == 0;
        if (t10) goto divide;
    }

    /* overflow */
    ChipSharp_Runtime_Overflow();
    return 0;

divide:
    {
        uint32_t t3 = (uint32_t)((int32_t)p_left / (int32_t)p_right);
        return t3;
    }
}

static uint32_t ChipSharp_Division_Rem(uint32_t p_left, uint32_t p_right)
{
    {
        uint8_t t1 = p_right == 0;
        if (!t1) goto not_zero;
    }

    /* by_zero */
    ChipSharp_Runtime_DivideByZero();
    return 0;

not_zero:
    {
        uint8_t t5 = p_right == (uint32_t)-1;
        if (!t5) goto divide;
    }

    /* by_minus_one */
    {
        uint32_t t7 = 0 - p_left;
        uint8_t t8 = p_left == t7;
        if (!t8) goto divide;
    }

    /* own_negative */
    {
        uint8_t t10 = p_left == 0;
        if (t10) goto divide;
    }

    /* overflow */
    ChipSharp_Runtime_Overflow();
    return 0;

divide:
    {
        uint32_t t3 = (uint32_t)((int32_t)p_left % (int32_t)p_right);
        return t3;
    }
}

/* the program's entry, which the runtime's startup calls: Main's result, 0 for a void Main */
int32_t chipsharp_entry(void)
{
    Program_Main();
    return 0;
}
