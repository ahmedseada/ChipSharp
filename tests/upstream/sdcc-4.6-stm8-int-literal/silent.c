/* Fuzz81: C written by ChipSharp's c code generator for target 'stm8s103-board'. */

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


struct ChipSharp_Array
{
    uint8_t *data_;
    uint32_t length;
};

struct cs_a16_i32
{
    uint32_t e[16];
};


/* the runtime's */
void ChipSharp_Runtime_IndexOutOfRange(void);
void ChipSharp_Runtime_WriteLineInt32(uint32_t p_value);

/* the program's */
static void Program_Main(void);
static void Program_F0(uint32_t p_k);
static void Program_F1(uint32_t p_k);
static uint32_t Program_Divi(uint32_t p_a, uint32_t p_b);
static uint32_t Program_Remi(uint32_t p_a, uint32_t p_b);
static void ChipSharp_Array_Make(struct ChipSharp_Array *cs_result, uint8_t *p_data, uint32_t p_length);
static void ChipSharp_Array_CheckIndex(struct ChipSharp_Array p_array, uint32_t p_index);
static uint32_t ChipSharp_Array_Length(struct ChipSharp_Array p_array);
static uint8_t *ChipSharp_Array_Data(struct ChipSharp_Array p_array);
static uint32_t ChipSharp_Division_RemUnsigned(uint32_t p_left, uint32_t p_right);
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
    uint16_t s_V_6 = 0;
    uint32_t s_stack0_i32;
    uint16_t s_stack1_i32 = 0;

    {
        struct ChipSharp_Array t2;
        ChipSharp_Array_Make(&t2, (uint8_t *)&Program_Ints, 16);
        struct ChipSharp_Array t33;
        ChipSharp_Array_Make(&t33, (uint8_t *)&Program_Ints, 16);
        uint32_t t35 = p_k + 13;
        uint32_t t37 = t35 & 15;
        ChipSharp_Array_CheckIndex(t33, t37);
        uint8_t *t38 = ChipSharp_Array_Data(t33);
        uint32_t t40 = ((uint32_t *)t38)[(int16_t)t37];
        uint16_t t41 = (uint16_t)t40;
        s_V_3 = t41;
        struct ChipSharp_Array t44;
        ChipSharp_Array_Make(&t44, (uint8_t *)&Program_Ints, 16);
        uint32_t t46 = p_k + 12;
        uint32_t t48 = t46 & 15;
        ChipSharp_Array_CheckIndex(t44, t48);
        uint8_t *t49 = ChipSharp_Array_Data(t44);
        uint32_t t51 = ((uint32_t *)t49)[(int16_t)t48];
        uint16_t t52 = (uint16_t)t51;
        s_V_4 = t52;
        struct ChipSharp_Array t55;
        ChipSharp_Array_Make(&t55, (uint8_t *)&Program_Ints, 16);
        uint32_t t57 = p_k + 5;
        uint32_t t59 = t57 & 15;
        ChipSharp_Array_CheckIndex(t55, t59);
        uint8_t *t60 = ChipSharp_Array_Data(t55);
        uint32_t t62 = ((uint32_t *)t60)[(int16_t)t59];
        struct ChipSharp_Array t65;
        ChipSharp_Array_Make(&t65, (uint8_t *)&Program_Ints, 16);
        uint32_t t67 = p_k + 3;
        uint32_t t69 = t67 & 15;
        ChipSharp_Array_CheckIndex(t65, t69);
        uint8_t *t70 = ChipSharp_Array_Data(t65);
        uint32_t t72 = ((uint32_t *)t70)[(int16_t)t69];
        s_V_5 = t72;
        uint32_t t73 = s_V_5;
        uint8_t t74 = s_V_1;
        uint32_t t75 = (uint32_t)t74;
        uint8_t t76 = t73 != t75;
        s_stack0_i32 = t62;
        if (!t76) goto IL_0067;
    }

IL_0067:
    {
        uint8_t t77 = s_V_0;
        uint16_t t78 = (uint16_t)(int8_t)t77;
        s_stack1_i32 = t78;
    }

IL_006b:
    {
        uint16_t t80 = s_stack1_i32;
        uint8_t t81 = (uint8_t)t80;
        uint16_t t89 = s_V_2;
        uint8_t t90 = s_V_1;
        uint8_t t92 = (uint8_t)(t90 & 31);
        uint16_t t93 = (uint16_t)t92;
        uint16_t t94 = (uint16_t)((unsigned)t89 << (t93 & 15));
        s_V_6 = t94;
        uint16_t t95 = s_V_6;
        uint32_t t96 = (uint32_t)(int16_t)t95;
        uint8_t t98 = t96 == 0;
        if (t98) goto IL_0093;
    }


IL_0093:
    {
        ChipSharp_Runtime_WriteLineInt32(255);
        goto IL_00a7;
    }

IL_00a1:

IL_00a7:
    {
        uint16_t t114 = s_stack1_i32;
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
    uint32_t s_V_9 = 0;
    uint32_t s_V_10 = 0;
    uint32_t s_stack0_i32 = 0;
    uint32_t s_stack1_i32 = 0;
    uint16_t s_stack2_i32 = 0;

    {
        struct ChipSharp_Array t2;
        ChipSharp_Array_Make(&t2, (uint8_t *)&Program_Ints, 16);
        struct ChipSharp_Array t24;
        ChipSharp_Array_Make(&t24, (uint8_t *)&Program_Ints, 16);
        uint32_t t26 = p_k + 8;
        uint32_t t28 = t26 & 15;
        ChipSharp_Array_CheckIndex(t24, t28);
        uint8_t *t29 = ChipSharp_Array_Data(t24);
        uint32_t t31 = ((uint32_t *)t29)[(int16_t)t28];
        uint16_t t32 = (uint16_t)t31;
        s_V_2 = t32;
        struct ChipSharp_Array t35;
        ChipSharp_Array_Make(&t35, (uint8_t *)&Program_Ints, 16);
        uint32_t t37 = p_k + 11;
        uint32_t t39 = t37 & 15;
        ChipSharp_Array_CheckIndex(t35, t39);
        uint8_t *t40 = ChipSharp_Array_Data(t35);
        uint32_t t42 = ((uint32_t *)t40)[(int16_t)t39];
    }

IL_009c:
    {
        uint32_t t107 = s_V_7;
        uint32_t t109 = p_k & 3;
        uint32_t t111 = t109 + 3;
        uint8_t t112 = (int32_t)t107 < (int32_t)t111;
        if (!t112) goto IL_00a5;
    }

    /* IL_006d */
    {
        uint8_t t76 = s_V_1;
        uint16_t t77 = (uint16_t)t76;
        uint16_t t79 = (uint16_t)(t77 - 1);
        uint8_t t80 = (uint8_t)t79;
        s_V_1 = t80;
        uint32_t t81 = s_V_7;
        uint8_t t82 = s_V_0;
        uint32_t t83 = (uint32_t)(int8_t)t82;
        uint32_t t84 = t81 + t83;
        uint16_t t85 = s_V_4;
        uint32_t t86 = (uint32_t)t85;
        uint32_t t88 = (uint32_t)((int32_t)t86 >> 20);
        uint8_t t89 = t84 != t88;
        if (!t89) goto IL_007d;
    }

    /* IL_0081 */
    {
        uint16_t t91 = s_V_2;
        uint32_t t92 = s_V_5;
        uint32_t t93 = s_V_5;
        uint32_t t94 = t92 - t93;
        uint32_t t95 = (uint32_t)(int16_t)t91;
        uint32_t t96 = t95 & t94;
        s_stack0_i32 = t96;
        goto IL_0088;
    }

IL_007d:
    {
        uint32_t t90 = s_V_6;
        s_stack0_i32 = t90;
    }

IL_0088:
    {
        uint32_t t97 = s_stack0_i32;
        s_V_6 = t97;
        uint16_t t98 = s_V_2;
        uint32_t t99 = s_V_5;
        uint32_t t100 = s_V_5;
        uint32_t t101 = t99 - t100;
        uint32_t t102 = (uint32_t)(int16_t)t98;
        uint32_t t103 = t102 & t101;
        ChipSharp_Runtime_WriteLineInt32(t103);
        uint32_t t104 = s_V_7;
        uint32_t t106 = t104 + 1;
        s_V_7 = t106;
        goto IL_009c;
    }

IL_00a5:
    s_V_8 = (uint32_t)-2;

IL_00ed:
    {
        uint32_t t165 = s_V_8;
        uint32_t t167 = p_k & 3;
        uint32_t t169 = t167 + 4;
        goto IL_0109;
    }

IL_0101:
    {
        uint32_t t176 = s_V_5;
        uint16_t t177 = s_V_4;
        uint32_t t178 = (uint32_t)t177;
        uint32_t t179 = t176 ^ t178;
        s_stack0_i32 = t179;
    }

IL_0109:
    {
        uint32_t t182 = s_stack0_i32;
        uint32_t t184 = t182 ^ (uint32_t)-1;
        s_V_6 = t184;
        s_V_9 = 0;
    }

IL_015a:
    {
        uint32_t t235 = s_V_9;
        uint32_t t237 = p_k & 3;
        uint32_t t239 = t237 + 4;
        uint8_t t240 = (int32_t)t235 < (int32_t)t239;
        if (!t240) goto IL_0163;
    }
IL_0146:
    {
        uint32_t t224 = s_V_10;
        uint32_t t226 = p_k & 3;
        uint32_t t228 = t226 + 3;
        uint8_t t229 = (int32_t)t224 < (int32_t)t228;
        if (!t229) goto IL_014f;
    }

    /* IL_0116 */
    {
        uint32_t t187 = s_V_9;
        uint32_t t211 = s_stack1_i32;
        uint16_t t212 = s_stack2_i32;
        uint32_t t213 = (uint32_t)t212;
        uint32_t t214 = t211 + t213;
        uint8_t t215 = (uint8_t)t214;
        uint32_t t216 = s_stack0_i32;
        uint16_t t217 = (uint16_t)t216;
        uint16_t t218 = (uint16_t)(int8_t)t215;
        uint16_t t219 = (uint16_t)((unsigned)t217 * (unsigned)t218);
        uint8_t t220 = (uint8_t)t219;
        s_V_0 = t220;
        uint32_t t221 = s_V_10;
        uint32_t t223 = t221 + 1;
        s_V_10 = t223;
        goto IL_0146;
    }

IL_014f:
    {
        uint32_t t230 = s_V_5;
        uint16_t t231 = (uint16_t)t230;
        s_V_4 = t231;
        uint32_t t232 = s_V_9;
        uint32_t t234 = t232 + 1;
        s_V_9 = t234;
        goto IL_015a;
    }

IL_0163:
    {
        uint8_t t241 = s_V_0;
        uint8_t t242 = s_V_0;
        return;
    }
}

static uint32_t Program_Divi(uint32_t p_a, uint32_t p_b)
{
    {
        uint8_t t1 = p_b == 0;
        if (t1) goto IL_0013;
    }

    /* IL_0003 */

    /* IL_0007 */
    {
        uint8_t t5 = p_a == (uint32_t)-2147483648;
        if (!t5) goto IL_000f;
    }

IL_0013:
    return p_a;

IL_000f:
    {
        uint32_t t6 = ChipSharp_Division_Div(p_a, p_b);
        return t6;
    }
}

static uint32_t Program_Remi(uint32_t p_a, uint32_t p_b)
{
    {
        uint8_t t5 = p_a == (uint32_t)-2147483648;
        if (!t5) goto IL_000f;
    }

IL_0013:
    return p_a;

IL_000f:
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
}

static uint32_t ChipSharp_Division_RemUnsigned(uint32_t p_left, uint32_t p_right)
{

divide:
    {
        uint32_t t3 = p_left % p_right;
        return t3;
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
    return 0;

divide:
    {
        uint32_t t3 = (uint32_t)((int32_t)p_left % (int32_t)p_right);
        return t3;
    }
}