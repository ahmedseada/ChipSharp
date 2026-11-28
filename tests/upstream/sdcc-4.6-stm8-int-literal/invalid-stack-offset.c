#include <stdint.h>
/* SDCC's warnings of what the code below does on purpose: an address of constant data (in code memory) is an
   (84: every variable here starts with a value) */
struct ChipSharp_Array
{
    uint32_t length;
};
struct cs_a16_i32
{
    uint32_t e[16];
};
static uint32_t Program_Divi(uint32_t p_a, uint32_t p_b);
static uint8_t *ChipSharp_Array_Data(struct ChipSharp_Array p_array);
static uint32_t ChipSharp_Division_Rem(uint32_t p_left, uint32_t p_right);
static void Program_Main(void)
{
    {
    }
    {
    }
    {
    }
}
static void Program_F0(uint32_t p_k)
{
    uint8_t s_V_0;
    uint16_t s_V_2;
    uint16_t s_V_3;
    uint32_t s_V_6;
    uint32_t s_V_7;
    uint16_t s_V_8 = 0;
    uint32_t s_V_9 = 0;
    {
        struct ChipSharp_Array t24;
        uint32_t t26 = p_k + 4;
        uint32_t t28 = t26 & 15;
        uint8_t *t29 = ChipSharp_Array_Data(t24);
        uint32_t t31 = ((uint32_t *)t29)[(int16_t)t28];
        uint16_t t32 = (uint16_t)t31;
        s_V_2 = t32;
IL_00b4:
    {
        uint32_t t127 = s_V_7;
        uint32_t t129 = p_k & 3;
        uint32_t t131 = t129 + 2;
        uint8_t t132 = (int32_t)t127 < (int32_t)t131;
        if (!t132) goto IL_00bd;
    }
    {
    }
    {
        uint16_t t98 = s_V_3;
        s_V_8 = t98;
        uint16_t t99 = s_V_8;
        uint32_t t100 = (uint32_t)(int16_t)t99;
        uint8_t t102 = t100 == 0;
        if (t102) goto IL_009d;
    }
    {
        uint16_t t103 = s_V_2;
        uint16_t t104 = s_V_8;
        uint32_t t105 = (uint32_t)(int16_t)t103;
        uint32_t t106 = (uint32_t)(int16_t)t104;
        uint32_t t107 = ChipSharp_Division_Rem(t105, t106);
    }
IL_009d:
    {
    }
    {
    }
    {
        goto IL_00b4;
    }
IL_00bd:
    {
    }
    {
    }
IL_015c:
        uint32_t t184 = s_V_9;
        uint16_t t185 = s_V_3;
        uint16_t t186 = s_V_3;
        uint16_t t187 = (uint16_t)(t185 ^ t186);
        uint32_t t188 = (uint32_t)t187;
        uint8_t t189 = (int32_t)t184 <= (int32_t)t188;
        if (!t189) goto IL_0132;
    }
        uint8_t t192 = s_V_0;
        uint16_t t193 = s_V_2;
        uint32_t t194 = (uint32_t)(int8_t)t192;
        uint32_t t195 = (uint32_t)(int16_t)t193;
        uint32_t t196 = t194 - t195;
        uint32_t t197 = s_V_6;
        uint32_t t198 = s_V_6;
        uint32_t t199 = t197 ^ t198;
        uint32_t t200 = Program_Divi(t196, t199);
IL_0132:
        uint8_t t205 = s_V_0;
        uint16_t t206 = s_V_2;
        uint32_t t207 = (uint32_t)(int8_t)t205;
        uint32_t t208 = (uint32_t)(int16_t)t206;
        uint32_t t209 = t207 - t208;
        uint32_t t210 = s_V_6;
        uint32_t t211 = s_V_6;
        uint32_t t212 = t210 ^ t211;
        uint32_t t213 = Program_Divi(t209, t212);
        uint32_t t214 = s_V_9;
        uint32_t t216 = t214 + 1;
        s_V_9 = t216;
        goto IL_015c;
}