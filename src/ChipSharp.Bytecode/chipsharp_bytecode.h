/* chipsharp_bytecode.h: ChipSharp bytecode for the C VM, version 2, with the stable lists of
   externals and data symbols of version 3.
   Written by ChipSharp.Bytecode.BytecodeHeader from src/ChipSharp.Bytecode (OpcodeTable, BytecodeFormat,
   BytecodeAbi), whose XML docs say what everything means; do not edit: a test keeps it the same as what those
   write (CHIPSHARP_REGENERATE=1 writes it). */
#ifndef CHIPSHARP_BYTECODE_H
#define CHIPSHARP_BYTECODE_H

/* ---- the image ---- */

#define CHIPSHARP_BYTECODE_VERSION 2
#define CHIPSHARP_BYTECODE_ABI 3
#define CHIPSHARP_BYTECODE_MAGIC_0 'C'
#define CHIPSHARP_BYTECODE_MAGIC_1 'S'
#define CHIPSHARP_BYTECODE_MAGIC_2 'B'
#define CHIPSHARP_BYTECODE_MAGIC_3 'C'

/* the header (all little-endian, read byte by byte) */
#define CHIPSHARP_BC_HEADER_MAGIC 0
#define CHIPSHARP_BC_HEADER_VERSION 4
#define CHIPSHARP_BC_HEADER_FLAGS 6
#define CHIPSHARP_BC_HEADER_LENGTH 8
#define CHIPSHARP_BC_HEADER_CRC 12
#define CHIPSHARP_BC_HEADER_ENTRY 16
#define CHIPSHARP_BC_HEADER_RESERVED 18
#define CHIPSHARP_BC_HEADER_SIZE 20

/* the info block: CHIPSHARP_BC_INFO_FIELDS fields from CHIPSHARP_BC_INFO_OFFSET, each u16 in a SMALL image, else
   u32; field i is at CHIPSHARP_BC_INFO_OFFSET + i * (SMALL ? 2 : 4). The sections follow it one after another:
   methods, externals, data symbols, interrupts, relocations, roots, statics' initial values, then at the next
   multiple of 8 the pool, at the next multiple of 8 the constant data, then the code and the names. */
#define CHIPSHARP_BC_INFO_OFFSET 20
#define CHIPSHARP_BC_INFO_FIELDS 15
#define CHIPSHARP_BC_INFO_ABI 0
#define CHIPSHARP_BC_INFO_MAX_ALIGNMENT 1
#define CHIPSHARP_BC_INFO_METHOD_COUNT 2
#define CHIPSHARP_BC_INFO_EXTERNAL_COUNT 3
#define CHIPSHARP_BC_INFO_DATA_SYMBOL_COUNT 4
#define CHIPSHARP_BC_INFO_INTERRUPT_COUNT 5
#define CHIPSHARP_BC_INFO_RELOCATION_COUNT 6
#define CHIPSHARP_BC_INFO_ROOT_COUNT 7
#define CHIPSHARP_BC_INFO_POOL_COUNT 8
#define CHIPSHARP_BC_INFO_STATICS_SIZE 9
#define CHIPSHARP_BC_INFO_STATICS_INIT_SIZE 10
#define CHIPSHARP_BC_INFO_CONST_SIZE 11
#define CHIPSHARP_BC_INFO_CONST_RELOCATED_START 12
#define CHIPSHARP_BC_INFO_CODE_SIZE 13
#define CHIPSHARP_BC_INFO_NAMES_SIZE 14

/* the header's flags */
#define CHIPSHARP_BC_FLAG_POINTER_SIZE_MASK 0x3
#define CHIPSHARP_BC_FLAG_BIG_ENDIAN 0x4
#define CHIPSHARP_BC_FLAG_USES_HEAP 0x8
#define CHIPSHARP_BC_FLAG_HAS_NAMES 0x10
#define CHIPSHARP_BC_FLAG_SMALL 0x20
#define CHIPSHARP_BC_POINTER_SIZE_2 0
#define CHIPSHARP_BC_POINTER_SIZE_4 1
#define CHIPSHARP_BC_POINTER_SIZE_8 2

/* a method entry: SMALL, 6 bytes: u16 code offset, u8 parameter cells, u8 frame cells, u8 stack cells, u8 return
   cells (bits 0-6) and exported (bit 7); else 12 bytes: u32 code offset, u16 parameter cells, u16 frame cells,
   u16 stack cells, u8 return cells, u8 flags */
#define CHIPSHARP_BC_SMALL_METHOD_ENTRY_SIZE 6
#define CHIPSHARP_BC_WIDE_METHOD_ENTRY_SIZE 12
#define CHIPSHARP_BC_SMALL_METHOD_EXPORTED 0x80
#define CHIPSHARP_BC_METHOD_FLAG_EXPORTED 0x1

/* an external: u16 its index in the stable list (or CHIPSHARP_BC_NOT_IN_ABI), u32 its signature: 3 bits a value,
   the result in bits 0-2, then each parameter's until a 0 (CHIPSHARP_BC_SIG_...) */
#define CHIPSHARP_BC_EXTERNAL_ENTRY_SIZE 6
#define CHIPSHARP_BC_SIGNATURE_PARAMETERS 9
#define CHIPSHARP_BC_SIG_VOID 0
#define CHIPSHARP_BC_SIG_INT32 1
#define CHIPSHARP_BC_SIG_INT64 2
#define CHIPSHARP_BC_SIG_FLOAT32 3
#define CHIPSHARP_BC_SIG_FLOAT64 4
#define CHIPSHARP_BC_SIG_POINTER 5
#define CHIPSHARP_BC_SIG_NATIVE_INT 6
#define CHIPSHARP_BC_SIG_AGGREGATE 7

/* a data symbol: u16 its index in the stable list; an interrupt: u16 the method, u16 its number */
#define CHIPSHARP_BC_DATA_SYMBOL_ENTRY_SIZE 2
#define CHIPSHARP_BC_INTERRUPT_ENTRY_SIZE 4
#define CHIPSHARP_BC_POOL_ENTRY_SIZE 8
#define CHIPSHARP_BC_NOT_IN_ABI 0xFFFF

/* a relocation: SMALL a u16, bits 0-13 the field's offset in the constant data in pointer-sized words (in bytes
   where a pointer has 2 bytes: the layout aligns nothing there), bits 14-15
   its kind; else a u32, bits 0-29 the offset in bytes, bits 30-31 the kind. A root: the offset of the first ref
   in the statics, then the count, each u16 (SMALL) or u32 */
#define CHIPSHARP_BC_SMALL_RELOCATION_OFFSET_MASK 0x3FFF
#define CHIPSHARP_BC_SMALL_RELOCATION_KIND_SHIFT 14
#define CHIPSHARP_BC_WIDE_RELOCATION_OFFSET_MASK 0x3FFFFFFF
#define CHIPSHARP_BC_WIDE_RELOCATION_KIND_SHIFT 30
#define CHIPSHARP_BC_RELOCATION_CONST 0
#define CHIPSHARP_BC_RELOCATION_STATICS 1
#define CHIPSHARP_BC_RELOCATION_SYMBOL 2
#define CHIPSHARP_BC_RELOCATION_METHOD 3

/* ---- the code ---- */

/* The operand formats: CHIPSHARP_OPERAND_FORMAT(NAME, BYTES), the bytes that follow an opcode. U8I8 is a u8, then
   an i8; U8U8 two u8s. A branch's offset counts from the end of the branch instruction. */
#define CHIPSHARP_OPERAND_FORMATS(CHIPSHARP_OPERAND_FORMAT) \
    CHIPSHARP_OPERAND_FORMAT(NONE, 0) \
    CHIPSHARP_OPERAND_FORMAT(U8, 1) \
    CHIPSHARP_OPERAND_FORMAT(U16, 2) \
    CHIPSHARP_OPERAND_FORMAT(U32, 4) \
    CHIPSHARP_OPERAND_FORMAT(I8, 1) \
    CHIPSHARP_OPERAND_FORMAT(I16, 2) \
    CHIPSHARP_OPERAND_FORMAT(I32, 4) \
    CHIPSHARP_OPERAND_FORMAT(I64, 8) \
    CHIPSHARP_OPERAND_FORMAT(U8I8, 2) \
    CHIPSHARP_OPERAND_FORMAT(U8U8, 2) \


/* The opcodes: CHIPSHARP_OPCODE(NAME, BYTE, OPERANDS), in byte order. The comment is the stack effect, deepest
   first: i one cell (i32; bool, i8, i16 sign-extended; nint and ptr with 2- or 4-byte pointers), l two cells
   (i64; nint with 8-byte pointers), f an f32, d an f64, p a ptr or ref (one cell, two with 8-byte pointers),
   a an aggregate's cells, ... a call's arguments or result (see OpcodeTable's XML docs). */
#define CHIPSHARP_OPCODES(CHIPSHARP_OPCODE) \
    CHIPSHARP_OPCODE(NOP, 0x00, NONE) /* -> */ \
    CHIPSHARP_OPCODE(POP, 0x01, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(POP2, 0x02, NONE) /* l -> */ \
    CHIPSHARP_OPCODE(POPN, 0x03, U8) /* a -> */ \
    CHIPSHARP_OPCODE(DUP, 0x04, NONE) /* i -> i i */ \
    CHIPSHARP_OPCODE(DUP2, 0x05, NONE) /* l -> l l */ \
    CHIPSHARP_OPCODE(RET, 0x06, NONE) /* ... -> */ \
    CHIPSHARP_OPCODE(CALL, 0x07, U8) /* ... -> ... */ \
    CHIPSHARP_OPCODE(CALL_W, 0x08, U16) /* ... -> ... */ \
    CHIPSHARP_OPCODE(CALLI, 0x09, U8) /* p ... -> ... */ \
    CHIPSHARP_OPCODE(CALL_EXT, 0x0A, U8) /* ... -> ... */ \
    CHIPSHARP_OPCODE(CALL_EXT_W, 0x0B, U16) /* ... -> ... */ \
    CHIPSHARP_OPCODE(JMP_S8, 0x0C, I8) /* -> */ \
    CHIPSHARP_OPCODE(JMP_S16, 0x0D, I16) /* -> */ \
    CHIPSHARP_OPCODE(BRTRUE_S8, 0x0E, I8) /* i -> */ \
    CHIPSHARP_OPCODE(BRTRUE_S16, 0x0F, I16) /* i -> */ \
    CHIPSHARP_OPCODE(BRFALSE_S8, 0x10, I8) /* i -> */ \
    CHIPSHARP_OPCODE(BRFALSE_S16, 0x11, I16) /* i -> */ \
    CHIPSHARP_OPCODE(BEQ_S8, 0x12, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BNE_S8, 0x13, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BLT_S8, 0x14, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BLE_S8, 0x15, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BGT_S8, 0x16, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BGE_S8, 0x17, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BLTU_S8, 0x18, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BLEU_S8, 0x19, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BGTU_S8, 0x1A, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(BGEU_S8, 0x1B, I8) /* i i -> */ \
    CHIPSHARP_OPCODE(NULLCHK, 0x1C, NONE) /* p -> p */ \
    CHIPSHARP_OPCODE(NEWOBJ, 0x1D, NONE) /* p -> p */ \
    CHIPSHARP_OPCODE(NEWARR, 0x1E, NONE) /* i p -> p */ \
    CHIPSHARP_OPCODE(LDC_I32_M1, 0x20, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_0, 0x21, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_1, 0x22, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_2, 0x23, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_3, 0x24, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_4, 0x25, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_5, 0x26, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_6, 0x27, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_7, 0x28, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_8, 0x29, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_S8, 0x2A, I8) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32_S16, 0x2B, I16) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I32, 0x2C, I32) /* -> i */ \
    CHIPSHARP_OPCODE(LDC_I64_S8, 0x2D, I8) /* -> l */ \
    CHIPSHARP_OPCODE(LDC_I64_S32, 0x2E, I32) /* -> l */ \
    CHIPSHARP_OPCODE(LDC_I64, 0x2F, I64) /* -> l */ \
    CHIPSHARP_OPCODE(LDC_F32, 0x30, I32) /* -> f */ \
    CHIPSHARP_OPCODE(LDC_F64, 0x31, I64) /* -> d */ \
    CHIPSHARP_OPCODE(LDK64, 0x32, U8) /* -> l */ \
    CHIPSHARP_OPCODE(LDK64_W, 0x33, U16) /* -> l */ \
    CHIPSHARP_OPCODE(LDNULL, 0x34, NONE) /* -> p */ \
    CHIPSHARP_OPCODE(ZERON, 0x35, U8) /* -> a */ \
    CHIPSHARP_OPCODE(ZERON_W, 0x36, U16) /* -> a */ \
    CHIPSHARP_OPCODE(LD_FN, 0x37, U16) /* -> p */ \
    CHIPSHARP_OPCODE(LD_SYM, 0x38, U8) /* -> p */ \
    CHIPSHARP_OPCODE(ADDR_K, 0x39, U16) /* -> p */ \
    CHIPSHARP_OPCODE(ADDR_K_W, 0x3A, U32) /* -> p */ \
    CHIPSHARP_OPCODE(ADDR_G, 0x3B, U16) /* -> p */ \
    CHIPSHARP_OPCODE(ADDR_G_W, 0x3C, U32) /* -> p */ \
    CHIPSHARP_OPCODE(ADDR_L, 0x3D, U8) /* -> p */ \
    CHIPSHARP_OPCODE(ADDR_L_W, 0x3E, U16) /* -> p */ \
    CHIPSHARP_OPCODE(LD_L_0, 0x40, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_1, 0x41, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_2, 0x42, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_3, 0x43, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_4, 0x44, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_5, 0x45, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_6, 0x46, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_7, 0x47, NONE) /* -> i */ \
    CHIPSHARP_OPCODE(ST_L_0, 0x48, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_1, 0x49, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_2, 0x4A, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_3, 0x4B, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_4, 0x4C, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_5, 0x4D, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_6, 0x4E, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_7, 0x4F, NONE) /* i -> */ \
    CHIPSHARP_OPCODE(LD_L, 0x50, U8) /* -> i */ \
    CHIPSHARP_OPCODE(LD_L_W, 0x51, U16) /* -> i */ \
    CHIPSHARP_OPCODE(ST_L, 0x52, U8) /* i -> */ \
    CHIPSHARP_OPCODE(ST_L_W, 0x53, U16) /* i -> */ \
    CHIPSHARP_OPCODE(LD_LL, 0x54, U8) /* -> l */ \
    CHIPSHARP_OPCODE(LD_LL_W, 0x55, U16) /* -> l */ \
    CHIPSHARP_OPCODE(ST_LL, 0x56, U8) /* l -> */ \
    CHIPSHARP_OPCODE(ST_LL_W, 0x57, U16) /* l -> */ \
    CHIPSHARP_OPCODE(INC_L, 0x58, U8I8) /* -> */ \
    CHIPSHARP_OPCODE(LD_G_I32, 0x59, U16) /* -> i */ \
    CHIPSHARP_OPCODE(ST_G_I32, 0x5A, U16) /* i -> */ \
    CHIPSHARP_OPCODE(LD_LN, 0x5B, U8U8) /* -> a */ \
    CHIPSHARP_OPCODE(ST_LN, 0x5C, U8U8) /* a -> */ \
    CHIPSHARP_OPCODE(CHECK_INDEX, 0x5D, NONE) /* a i -> */ \
    CHIPSHARP_OPCODE(CHECK_INDEX_OR_NULL, 0x5E, NONE) /* a i -> */ \
    CHIPSHARP_OPCODE(LENGTH_OR_NULL, 0x5F, NONE) /* a -> i */ \
    CHIPSHARP_OPCODE(LD_I8, 0x60, NONE) /* p -> i */ \
    CHIPSHARP_OPCODE(LD_U8, 0x61, NONE) /* p -> i */ \
    CHIPSHARP_OPCODE(LD_I16, 0x62, NONE) /* p -> i */ \
    CHIPSHARP_OPCODE(LD_U16, 0x63, NONE) /* p -> i */ \
    CHIPSHARP_OPCODE(LD_I32, 0x64, NONE) /* p -> i */ \
    CHIPSHARP_OPCODE(LD_I64, 0x65, NONE) /* p -> l */ \
    CHIPSHARP_OPCODE(LD_P, 0x66, NONE) /* p -> p */ \
    CHIPSHARP_OPCODE(LD_AGG, 0x67, U8) /* p -> a */ \
    CHIPSHARP_OPCODE(LD_AGG_W, 0x68, U16) /* p -> a */ \
    CHIPSHARP_OPCODE(LDU_I16, 0x69, NONE) /* p -> i */ \
    CHIPSHARP_OPCODE(LDU_I32, 0x6A, NONE) /* p -> i */ \
    CHIPSHARP_OPCODE(LDU_I64, 0x6B, NONE) /* p -> l */ \
    CHIPSHARP_OPCODE(LDU_P, 0x6C, NONE) /* p -> p */ \
    CHIPSHARP_OPCODE(ST_I8, 0x6D, NONE) /* p i -> */ \
    CHIPSHARP_OPCODE(ST_I16, 0x6E, NONE) /* p i -> */ \
    CHIPSHARP_OPCODE(ST_I32, 0x6F, NONE) /* p i -> */ \
    CHIPSHARP_OPCODE(ST_I64, 0x70, NONE) /* p l -> */ \
    CHIPSHARP_OPCODE(ST_P, 0x71, NONE) /* p p -> */ \
    CHIPSHARP_OPCODE(ST_AGG, 0x72, U8) /* p a -> */ \
    CHIPSHARP_OPCODE(ST_AGG_W, 0x73, U16) /* p a -> */ \
    CHIPSHARP_OPCODE(STU_I16, 0x74, NONE) /* p i -> */ \
    CHIPSHARP_OPCODE(STU_I32, 0x75, NONE) /* p i -> */ \
    CHIPSHARP_OPCODE(STU_I64, 0x76, NONE) /* p l -> */ \
    CHIPSHARP_OPCODE(STU_P, 0x77, NONE) /* p p -> */ \
    CHIPSHARP_OPCODE(ADDR_OFF, 0x78, U8) /* p -> p */ \
    CHIPSHARP_OPCODE(ADDR_OFF_W, 0x79, U16) /* p -> p */ \
    CHIPSHARP_OPCODE(ADDR_SUB, 0x7A, U8) /* p -> p */ \
    CHIPSHARP_OPCODE(ADDR_IDX, 0x7B, U8) /* p i -> p */ \
    CHIPSHARP_OPCODE(ADDR_IDX_W, 0x7C, U16) /* p i -> p */ \
    CHIPSHARP_OPCODE(LD_F_I32, 0x7D, U8) /* p -> i */ \
    CHIPSHARP_OPCODE(LD_F_P, 0x7E, U8) /* p -> p */ \
    CHIPSHARP_OPCODE(ADD_I32, 0x80, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(SUB_I32, 0x81, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(MUL_I32, 0x82, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(DIV_I32, 0x83, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(DIVU_I32, 0x84, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(REM_I32, 0x85, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(REMU_I32, 0x86, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(AND_I32, 0x87, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(OR_I32, 0x88, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(XOR_I32, 0x89, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(SHL_I32, 0x8A, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(SHR_I32, 0x8B, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(SHRU_I32, 0x8C, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(ADD_I32_S8, 0x8D, I8) /* i -> i */ \
    CHIPSHARP_OPCODE(EQZ_I32, 0x8E, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(ADD_I64, 0x90, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(SUB_I64, 0x91, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(MUL_I64, 0x92, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(DIV_I64, 0x93, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(DIVU_I64, 0x94, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(REM_I64, 0x95, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(REMU_I64, 0x96, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(AND_I64, 0x97, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(OR_I64, 0x98, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(XOR_I64, 0x99, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(SHL_I64, 0x9A, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(SHR_I64, 0x9B, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(SHRU_I64, 0x9C, NONE) /* l l -> l */ \
    CHIPSHARP_OPCODE(ADD_F32, 0xA0, NONE) /* f f -> f */ \
    CHIPSHARP_OPCODE(SUB_F32, 0xA1, NONE) /* f f -> f */ \
    CHIPSHARP_OPCODE(MUL_F32, 0xA2, NONE) /* f f -> f */ \
    CHIPSHARP_OPCODE(DIV_F32, 0xA3, NONE) /* f f -> f */ \
    CHIPSHARP_OPCODE(REM_F32, 0xA4, NONE) /* f f -> f */ \
    CHIPSHARP_OPCODE(ADD_F64, 0xA5, NONE) /* d d -> d */ \
    CHIPSHARP_OPCODE(SUB_F64, 0xA6, NONE) /* d d -> d */ \
    CHIPSHARP_OPCODE(MUL_F64, 0xA7, NONE) /* d d -> d */ \
    CHIPSHARP_OPCODE(DIV_F64, 0xA8, NONE) /* d d -> d */ \
    CHIPSHARP_OPCODE(REM_F64, 0xA9, NONE) /* d d -> d */ \
    CHIPSHARP_OPCODE(EQ_I32, 0xB0, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(NE_I32, 0xB1, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(LT_I32, 0xB2, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(LE_I32, 0xB3, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(GT_I32, 0xB4, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(GE_I32, 0xB5, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(LTU_I32, 0xB6, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(LEU_I32, 0xB7, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(GTU_I32, 0xB8, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(GEU_I32, 0xB9, NONE) /* i i -> i */ \
    CHIPSHARP_OPCODE(EQ_I64, 0xBA, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(NE_I64, 0xBB, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(LT_I64, 0xBC, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(LE_I64, 0xBD, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(GT_I64, 0xBE, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(GE_I64, 0xBF, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(LTU_I64, 0xC0, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(LEU_I64, 0xC1, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(GTU_I64, 0xC2, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(GEU_I64, 0xC3, NONE) /* l l -> i */ \
    CHIPSHARP_OPCODE(EQ_F32, 0xC4, NONE) /* f f -> i */ \
    CHIPSHARP_OPCODE(NE_F32, 0xC5, NONE) /* f f -> i */ \
    CHIPSHARP_OPCODE(LT_F32, 0xC6, NONE) /* f f -> i */ \
    CHIPSHARP_OPCODE(LE_F32, 0xC7, NONE) /* f f -> i */ \
    CHIPSHARP_OPCODE(GT_F32, 0xC8, NONE) /* f f -> i */ \
    CHIPSHARP_OPCODE(GE_F32, 0xC9, NONE) /* f f -> i */ \
    CHIPSHARP_OPCODE(EQ_F64, 0xCA, NONE) /* d d -> i */ \
    CHIPSHARP_OPCODE(NE_F64, 0xCB, NONE) /* d d -> i */ \
    CHIPSHARP_OPCODE(LT_F64, 0xCC, NONE) /* d d -> i */ \
    CHIPSHARP_OPCODE(LE_F64, 0xCD, NONE) /* d d -> i */ \
    CHIPSHARP_OPCODE(GT_F64, 0xCE, NONE) /* d d -> i */ \
    CHIPSHARP_OPCODE(GE_F64, 0xCF, NONE) /* d d -> i */ \
    CHIPSHARP_OPCODE(SEXT8, 0xD0, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(SEXT16, 0xD1, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(ZEXT8, 0xD2, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(ZEXT16, 0xD3, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(I2L, 0xD4, NONE) /* i -> l */ \
    CHIPSHARP_OPCODE(U2L, 0xD5, NONE) /* i -> l */ \
    CHIPSHARP_OPCODE(L2I, 0xD6, NONE) /* l -> i */ \
    CHIPSHARP_OPCODE(I2F, 0xD7, NONE) /* i -> f */ \
    CHIPSHARP_OPCODE(U2F, 0xD8, NONE) /* i -> f */ \
    CHIPSHARP_OPCODE(L2F, 0xD9, NONE) /* l -> f */ \
    CHIPSHARP_OPCODE(UL2F, 0xDA, NONE) /* l -> f */ \
    CHIPSHARP_OPCODE(I2D, 0xDB, NONE) /* i -> d */ \
    CHIPSHARP_OPCODE(U2D, 0xDC, NONE) /* i -> d */ \
    CHIPSHARP_OPCODE(L2D, 0xDD, NONE) /* l -> d */ \
    CHIPSHARP_OPCODE(UL2D, 0xDE, NONE) /* l -> d */ \
    CHIPSHARP_OPCODE(F2I, 0xDF, NONE) /* f -> i */ \
    CHIPSHARP_OPCODE(F2U, 0xE0, NONE) /* f -> i */ \
    CHIPSHARP_OPCODE(F2L, 0xE1, NONE) /* f -> l */ \
    CHIPSHARP_OPCODE(F2UL, 0xE2, NONE) /* f -> l */ \
    CHIPSHARP_OPCODE(D2I, 0xE3, NONE) /* d -> i */ \
    CHIPSHARP_OPCODE(D2U, 0xE4, NONE) /* d -> i */ \
    CHIPSHARP_OPCODE(D2L, 0xE5, NONE) /* d -> l */ \
    CHIPSHARP_OPCODE(D2UL, 0xE6, NONE) /* d -> l */ \
    CHIPSHARP_OPCODE(F2D, 0xE7, NONE) /* f -> d */ \
    CHIPSHARP_OPCODE(D2F, 0xE8, NONE) /* d -> f */ \
    CHIPSHARP_OPCODE(SAT_I8, 0xE9, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(SAT_U8, 0xEA, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(SAT_I16, 0xEB, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(SAT_U16, 0xEC, NONE) /* i -> i */ \
    CHIPSHARP_OPCODE(STR_I8, 0xF0, NONE) /* i p -> */ \
    CHIPSHARP_OPCODE(STR_I16, 0xF1, NONE) /* i p -> */ \
    CHIPSHARP_OPCODE(STR_I32, 0xF2, NONE) /* i p -> */ \
    CHIPSHARP_OPCODE(STR_I64, 0xF3, NONE) /* l p -> */ \
    CHIPSHARP_OPCODE(STR_P, 0xF4, NONE) /* p p -> */ \
    CHIPSHARP_OPCODE(STR_AGG, 0xF5, U8) /* a p -> */ \
    CHIPSHARP_OPCODE(STR_AGG_W, 0xF6, U16) /* a p -> */ \
    CHIPSHARP_OPCODE(STR_F_I32, 0xF7, U8) /* i p -> */ \
    CHIPSHARP_OPCODE(STR_F_P, 0xF8, U8) /* p p -> */ \


/* each opcode's byte */
#define CHIPSHARP_OP_NOP 0x00
#define CHIPSHARP_OP_POP 0x01
#define CHIPSHARP_OP_POP2 0x02
#define CHIPSHARP_OP_POPN 0x03
#define CHIPSHARP_OP_DUP 0x04
#define CHIPSHARP_OP_DUP2 0x05
#define CHIPSHARP_OP_RET 0x06
#define CHIPSHARP_OP_CALL 0x07
#define CHIPSHARP_OP_CALL_W 0x08
#define CHIPSHARP_OP_CALLI 0x09
#define CHIPSHARP_OP_CALL_EXT 0x0A
#define CHIPSHARP_OP_CALL_EXT_W 0x0B
#define CHIPSHARP_OP_JMP_S8 0x0C
#define CHIPSHARP_OP_JMP_S16 0x0D
#define CHIPSHARP_OP_BRTRUE_S8 0x0E
#define CHIPSHARP_OP_BRTRUE_S16 0x0F
#define CHIPSHARP_OP_BRFALSE_S8 0x10
#define CHIPSHARP_OP_BRFALSE_S16 0x11
#define CHIPSHARP_OP_BEQ_S8 0x12
#define CHIPSHARP_OP_BNE_S8 0x13
#define CHIPSHARP_OP_BLT_S8 0x14
#define CHIPSHARP_OP_BLE_S8 0x15
#define CHIPSHARP_OP_BGT_S8 0x16
#define CHIPSHARP_OP_BGE_S8 0x17
#define CHIPSHARP_OP_BLTU_S8 0x18
#define CHIPSHARP_OP_BLEU_S8 0x19
#define CHIPSHARP_OP_BGTU_S8 0x1A
#define CHIPSHARP_OP_BGEU_S8 0x1B
#define CHIPSHARP_OP_NULLCHK 0x1C
#define CHIPSHARP_OP_NEWOBJ 0x1D
#define CHIPSHARP_OP_NEWARR 0x1E
#define CHIPSHARP_OP_LDC_I32_M1 0x20
#define CHIPSHARP_OP_LDC_I32_0 0x21
#define CHIPSHARP_OP_LDC_I32_1 0x22
#define CHIPSHARP_OP_LDC_I32_2 0x23
#define CHIPSHARP_OP_LDC_I32_3 0x24
#define CHIPSHARP_OP_LDC_I32_4 0x25
#define CHIPSHARP_OP_LDC_I32_5 0x26
#define CHIPSHARP_OP_LDC_I32_6 0x27
#define CHIPSHARP_OP_LDC_I32_7 0x28
#define CHIPSHARP_OP_LDC_I32_8 0x29
#define CHIPSHARP_OP_LDC_I32_S8 0x2A
#define CHIPSHARP_OP_LDC_I32_S16 0x2B
#define CHIPSHARP_OP_LDC_I32 0x2C
#define CHIPSHARP_OP_LDC_I64_S8 0x2D
#define CHIPSHARP_OP_LDC_I64_S32 0x2E
#define CHIPSHARP_OP_LDC_I64 0x2F
#define CHIPSHARP_OP_LDC_F32 0x30
#define CHIPSHARP_OP_LDC_F64 0x31
#define CHIPSHARP_OP_LDK64 0x32
#define CHIPSHARP_OP_LDK64_W 0x33
#define CHIPSHARP_OP_LDNULL 0x34
#define CHIPSHARP_OP_ZERON 0x35
#define CHIPSHARP_OP_ZERON_W 0x36
#define CHIPSHARP_OP_LD_FN 0x37
#define CHIPSHARP_OP_LD_SYM 0x38
#define CHIPSHARP_OP_ADDR_K 0x39
#define CHIPSHARP_OP_ADDR_K_W 0x3A
#define CHIPSHARP_OP_ADDR_G 0x3B
#define CHIPSHARP_OP_ADDR_G_W 0x3C
#define CHIPSHARP_OP_ADDR_L 0x3D
#define CHIPSHARP_OP_ADDR_L_W 0x3E
#define CHIPSHARP_OP_LD_L_0 0x40
#define CHIPSHARP_OP_LD_L_1 0x41
#define CHIPSHARP_OP_LD_L_2 0x42
#define CHIPSHARP_OP_LD_L_3 0x43
#define CHIPSHARP_OP_LD_L_4 0x44
#define CHIPSHARP_OP_LD_L_5 0x45
#define CHIPSHARP_OP_LD_L_6 0x46
#define CHIPSHARP_OP_LD_L_7 0x47
#define CHIPSHARP_OP_ST_L_0 0x48
#define CHIPSHARP_OP_ST_L_1 0x49
#define CHIPSHARP_OP_ST_L_2 0x4A
#define CHIPSHARP_OP_ST_L_3 0x4B
#define CHIPSHARP_OP_ST_L_4 0x4C
#define CHIPSHARP_OP_ST_L_5 0x4D
#define CHIPSHARP_OP_ST_L_6 0x4E
#define CHIPSHARP_OP_ST_L_7 0x4F
#define CHIPSHARP_OP_LD_L 0x50
#define CHIPSHARP_OP_LD_L_W 0x51
#define CHIPSHARP_OP_ST_L 0x52
#define CHIPSHARP_OP_ST_L_W 0x53
#define CHIPSHARP_OP_LD_LL 0x54
#define CHIPSHARP_OP_LD_LL_W 0x55
#define CHIPSHARP_OP_ST_LL 0x56
#define CHIPSHARP_OP_ST_LL_W 0x57
#define CHIPSHARP_OP_INC_L 0x58
#define CHIPSHARP_OP_LD_G_I32 0x59
#define CHIPSHARP_OP_ST_G_I32 0x5A
#define CHIPSHARP_OP_LD_LN 0x5B
#define CHIPSHARP_OP_ST_LN 0x5C
#define CHIPSHARP_OP_CHECK_INDEX 0x5D
#define CHIPSHARP_OP_CHECK_INDEX_OR_NULL 0x5E
#define CHIPSHARP_OP_LENGTH_OR_NULL 0x5F
#define CHIPSHARP_OP_LD_I8 0x60
#define CHIPSHARP_OP_LD_U8 0x61
#define CHIPSHARP_OP_LD_I16 0x62
#define CHIPSHARP_OP_LD_U16 0x63
#define CHIPSHARP_OP_LD_I32 0x64
#define CHIPSHARP_OP_LD_I64 0x65
#define CHIPSHARP_OP_LD_P 0x66
#define CHIPSHARP_OP_LD_AGG 0x67
#define CHIPSHARP_OP_LD_AGG_W 0x68
#define CHIPSHARP_OP_LDU_I16 0x69
#define CHIPSHARP_OP_LDU_I32 0x6A
#define CHIPSHARP_OP_LDU_I64 0x6B
#define CHIPSHARP_OP_LDU_P 0x6C
#define CHIPSHARP_OP_ST_I8 0x6D
#define CHIPSHARP_OP_ST_I16 0x6E
#define CHIPSHARP_OP_ST_I32 0x6F
#define CHIPSHARP_OP_ST_I64 0x70
#define CHIPSHARP_OP_ST_P 0x71
#define CHIPSHARP_OP_ST_AGG 0x72
#define CHIPSHARP_OP_ST_AGG_W 0x73
#define CHIPSHARP_OP_STU_I16 0x74
#define CHIPSHARP_OP_STU_I32 0x75
#define CHIPSHARP_OP_STU_I64 0x76
#define CHIPSHARP_OP_STU_P 0x77
#define CHIPSHARP_OP_ADDR_OFF 0x78
#define CHIPSHARP_OP_ADDR_OFF_W 0x79
#define CHIPSHARP_OP_ADDR_SUB 0x7A
#define CHIPSHARP_OP_ADDR_IDX 0x7B
#define CHIPSHARP_OP_ADDR_IDX_W 0x7C
#define CHIPSHARP_OP_LD_F_I32 0x7D
#define CHIPSHARP_OP_LD_F_P 0x7E
#define CHIPSHARP_OP_ADD_I32 0x80
#define CHIPSHARP_OP_SUB_I32 0x81
#define CHIPSHARP_OP_MUL_I32 0x82
#define CHIPSHARP_OP_DIV_I32 0x83
#define CHIPSHARP_OP_DIVU_I32 0x84
#define CHIPSHARP_OP_REM_I32 0x85
#define CHIPSHARP_OP_REMU_I32 0x86
#define CHIPSHARP_OP_AND_I32 0x87
#define CHIPSHARP_OP_OR_I32 0x88
#define CHIPSHARP_OP_XOR_I32 0x89
#define CHIPSHARP_OP_SHL_I32 0x8A
#define CHIPSHARP_OP_SHR_I32 0x8B
#define CHIPSHARP_OP_SHRU_I32 0x8C
#define CHIPSHARP_OP_ADD_I32_S8 0x8D
#define CHIPSHARP_OP_EQZ_I32 0x8E
#define CHIPSHARP_OP_ADD_I64 0x90
#define CHIPSHARP_OP_SUB_I64 0x91
#define CHIPSHARP_OP_MUL_I64 0x92
#define CHIPSHARP_OP_DIV_I64 0x93
#define CHIPSHARP_OP_DIVU_I64 0x94
#define CHIPSHARP_OP_REM_I64 0x95
#define CHIPSHARP_OP_REMU_I64 0x96
#define CHIPSHARP_OP_AND_I64 0x97
#define CHIPSHARP_OP_OR_I64 0x98
#define CHIPSHARP_OP_XOR_I64 0x99
#define CHIPSHARP_OP_SHL_I64 0x9A
#define CHIPSHARP_OP_SHR_I64 0x9B
#define CHIPSHARP_OP_SHRU_I64 0x9C
#define CHIPSHARP_OP_ADD_F32 0xA0
#define CHIPSHARP_OP_SUB_F32 0xA1
#define CHIPSHARP_OP_MUL_F32 0xA2
#define CHIPSHARP_OP_DIV_F32 0xA3
#define CHIPSHARP_OP_REM_F32 0xA4
#define CHIPSHARP_OP_ADD_F64 0xA5
#define CHIPSHARP_OP_SUB_F64 0xA6
#define CHIPSHARP_OP_MUL_F64 0xA7
#define CHIPSHARP_OP_DIV_F64 0xA8
#define CHIPSHARP_OP_REM_F64 0xA9
#define CHIPSHARP_OP_EQ_I32 0xB0
#define CHIPSHARP_OP_NE_I32 0xB1
#define CHIPSHARP_OP_LT_I32 0xB2
#define CHIPSHARP_OP_LE_I32 0xB3
#define CHIPSHARP_OP_GT_I32 0xB4
#define CHIPSHARP_OP_GE_I32 0xB5
#define CHIPSHARP_OP_LTU_I32 0xB6
#define CHIPSHARP_OP_LEU_I32 0xB7
#define CHIPSHARP_OP_GTU_I32 0xB8
#define CHIPSHARP_OP_GEU_I32 0xB9
#define CHIPSHARP_OP_EQ_I64 0xBA
#define CHIPSHARP_OP_NE_I64 0xBB
#define CHIPSHARP_OP_LT_I64 0xBC
#define CHIPSHARP_OP_LE_I64 0xBD
#define CHIPSHARP_OP_GT_I64 0xBE
#define CHIPSHARP_OP_GE_I64 0xBF
#define CHIPSHARP_OP_LTU_I64 0xC0
#define CHIPSHARP_OP_LEU_I64 0xC1
#define CHIPSHARP_OP_GTU_I64 0xC2
#define CHIPSHARP_OP_GEU_I64 0xC3
#define CHIPSHARP_OP_EQ_F32 0xC4
#define CHIPSHARP_OP_NE_F32 0xC5
#define CHIPSHARP_OP_LT_F32 0xC6
#define CHIPSHARP_OP_LE_F32 0xC7
#define CHIPSHARP_OP_GT_F32 0xC8
#define CHIPSHARP_OP_GE_F32 0xC9
#define CHIPSHARP_OP_EQ_F64 0xCA
#define CHIPSHARP_OP_NE_F64 0xCB
#define CHIPSHARP_OP_LT_F64 0xCC
#define CHIPSHARP_OP_LE_F64 0xCD
#define CHIPSHARP_OP_GT_F64 0xCE
#define CHIPSHARP_OP_GE_F64 0xCF
#define CHIPSHARP_OP_SEXT8 0xD0
#define CHIPSHARP_OP_SEXT16 0xD1
#define CHIPSHARP_OP_ZEXT8 0xD2
#define CHIPSHARP_OP_ZEXT16 0xD3
#define CHIPSHARP_OP_I2L 0xD4
#define CHIPSHARP_OP_U2L 0xD5
#define CHIPSHARP_OP_L2I 0xD6
#define CHIPSHARP_OP_I2F 0xD7
#define CHIPSHARP_OP_U2F 0xD8
#define CHIPSHARP_OP_L2F 0xD9
#define CHIPSHARP_OP_UL2F 0xDA
#define CHIPSHARP_OP_I2D 0xDB
#define CHIPSHARP_OP_U2D 0xDC
#define CHIPSHARP_OP_L2D 0xDD
#define CHIPSHARP_OP_UL2D 0xDE
#define CHIPSHARP_OP_F2I 0xDF
#define CHIPSHARP_OP_F2U 0xE0
#define CHIPSHARP_OP_F2L 0xE1
#define CHIPSHARP_OP_F2UL 0xE2
#define CHIPSHARP_OP_D2I 0xE3
#define CHIPSHARP_OP_D2U 0xE4
#define CHIPSHARP_OP_D2L 0xE5
#define CHIPSHARP_OP_D2UL 0xE6
#define CHIPSHARP_OP_F2D 0xE7
#define CHIPSHARP_OP_D2F 0xE8
#define CHIPSHARP_OP_SAT_I8 0xE9
#define CHIPSHARP_OP_SAT_U8 0xEA
#define CHIPSHARP_OP_SAT_I16 0xEB
#define CHIPSHARP_OP_SAT_U16 0xEC
#define CHIPSHARP_OP_STR_I8 0xF0
#define CHIPSHARP_OP_STR_I16 0xF1
#define CHIPSHARP_OP_STR_I32 0xF2
#define CHIPSHARP_OP_STR_I64 0xF3
#define CHIPSHARP_OP_STR_P 0xF4
#define CHIPSHARP_OP_STR_AGG 0xF5
#define CHIPSHARP_OP_STR_AGG_W 0xF6
#define CHIPSHARP_OP_STR_F_I32 0xF7
#define CHIPSHARP_OP_STR_F_P 0xF8

/* ---- the stable lists (version 3) ---- */

/* The runtime functions an image's externals table indexes, by their index: CHIPSHARP_ABI_EXTERNAL(INDEX, SYMBOL). */
#define CHIPSHARP_ABI_EXTERNALS(CHIPSHARP_ABI_EXTERNAL) \
    CHIPSHARP_ABI_EXTERNAL(0, ChipSharp_Runtime_PinOutput) \
    CHIPSHARP_ABI_EXTERNAL(1, ChipSharp_Runtime_PinInput) \
    CHIPSHARP_ABI_EXTERNAL(2, ChipSharp_Runtime_PinInputPull) \
    CHIPSHARP_ABI_EXTERNAL(3, ChipSharp_Runtime_PinWrite) \
    CHIPSHARP_ABI_EXTERNAL(4, ChipSharp_Runtime_PinToggle) \
    CHIPSHARP_ABI_EXTERNAL(5, ChipSharp_Runtime_PinRead) \
    CHIPSHARP_ABI_EXTERNAL(6, ChipSharp_Runtime_DelayMilliseconds) \
    CHIPSHARP_ABI_EXTERNAL(7, ChipSharp_Runtime_DelayMicroseconds) \
    CHIPSHARP_ABI_EXTERNAL(8, ChipSharp_Runtime_RegisterRead) \
    CHIPSHARP_ABI_EXTERNAL(9, ChipSharp_Runtime_RegisterWrite) \
    CHIPSHARP_ABI_EXTERNAL(10, ChipSharp_Runtime_TimerEveryMilliseconds) \
    CHIPSHARP_ABI_EXTERNAL(11, ChipSharp_Runtime_TimerEveryMicroseconds) \
    CHIPSHARP_ABI_EXTERNAL(12, ChipSharp_Runtime_TimerAfterMilliseconds) \
    CHIPSHARP_ABI_EXTERNAL(13, ChipSharp_Runtime_TimerAfterMicroseconds) \
    CHIPSHARP_ABI_EXTERNAL(14, ChipSharp_Runtime_TimerStop) \
    CHIPSHARP_ABI_EXTERNAL(15, ChipSharp_Runtime_PinWatch) \
    CHIPSHARP_ABI_EXTERNAL(16, ChipSharp_Runtime_PinWatchRising) \
    CHIPSHARP_ABI_EXTERNAL(17, ChipSharp_Runtime_PinWatchFalling) \
    CHIPSHARP_ABI_EXTERNAL(18, ChipSharp_Runtime_PinUnwatch) \
    CHIPSHARP_ABI_EXTERNAL(19, ChipSharp_Runtime_ClockUtcTicks) \
    CHIPSHARP_ABI_EXTERNAL(20, ChipSharp_Runtime_ClockLocalTicks) \
    CHIPSHARP_ABI_EXTERNAL(21, ChipSharp_Runtime_ClockStart) \
    CHIPSHARP_ABI_EXTERNAL(22, ChipSharp_Runtime_ClockTimestamp) \
    CHIPSHARP_ABI_EXTERNAL(23, ChipSharp_Runtime_ClockFrequency) \
    CHIPSHARP_ABI_EXTERNAL(24, ChipSharp_Runtime_ClockElapsedTicks) \
    CHIPSHARP_ABI_EXTERNAL(25, ChipSharp_Runtime_ClockTickCount64) \
    CHIPSHARP_ABI_EXTERNAL(26, ChipSharp_Runtime_LocalUtcOffset) \
    CHIPSHARP_ABI_EXTERNAL(27, ChipSharp_Runtime_ConsoleRead) \
    CHIPSHARP_ABI_EXTERNAL(28, ChipSharp_Runtime_UartOpen) \
    CHIPSHARP_ABI_EXTERNAL(29, ChipSharp_Runtime_UartWriteByte) \
    CHIPSHARP_ABI_EXTERNAL(30, ChipSharp_Runtime_UartReadByte) \
    CHIPSHARP_ABI_EXTERNAL(31, ChipSharp_Runtime_UartAvailable) \
    CHIPSHARP_ABI_EXTERNAL(32, ChipSharp_Runtime_UartWatch) \
    CHIPSHARP_ABI_EXTERNAL(33, ChipSharp_Runtime_UartUnwatch) \
    CHIPSHARP_ABI_EXTERNAL(34, ChipSharp_Runtime_I2cOpen) \
    CHIPSHARP_ABI_EXTERNAL(35, ChipSharp_Runtime_I2cWrite) \
    CHIPSHARP_ABI_EXTERNAL(36, ChipSharp_Runtime_I2cRead) \
    CHIPSHARP_ABI_EXTERNAL(37, ChipSharp_Runtime_SpiOpen) \
    CHIPSHARP_ABI_EXTERNAL(38, ChipSharp_Runtime_SpiWrite) \
    CHIPSHARP_ABI_EXTERNAL(39, ChipSharp_Runtime_SpiRead) \
    CHIPSHARP_ABI_EXTERNAL(40, ChipSharp_Runtime_SpiTransfer) \
    CHIPSHARP_ABI_EXTERNAL(41, ChipSharp_Runtime_AdcInput) \
    CHIPSHARP_ABI_EXTERNAL(42, ChipSharp_Runtime_AdcRead) \
    CHIPSHARP_ABI_EXTERNAL(43, ChipSharp_Runtime_AdcTemperature) \
    CHIPSHARP_ABI_EXTERNAL(44, ChipSharp_Runtime_AdcReference) \
    CHIPSHARP_ABI_EXTERNAL(45, ChipSharp_Runtime_AdcFullScale) \
    CHIPSHARP_ABI_EXTERNAL(46, ChipSharp_Runtime_PwmOutput) \
    CHIPSHARP_ABI_EXTERNAL(47, ChipSharp_Runtime_PwmDuty) \
    CHIPSHARP_ABI_EXTERNAL(48, ChipSharp_Runtime_PwmPulse) \
    CHIPSHARP_ABI_EXTERNAL(49, ChipSharp_Runtime_PwmStop) \
    CHIPSHARP_ABI_EXTERNAL(50, ChipSharp_Runtime_AbsFloat32) \
    CHIPSHARP_ABI_EXTERNAL(51, ChipSharp_Runtime_AbsFloat64) \
    CHIPSHARP_ABI_EXTERNAL(52, ChipSharp_Runtime_AcosFloat32) \
    CHIPSHARP_ABI_EXTERNAL(53, ChipSharp_Runtime_AcosFloat64) \
    CHIPSHARP_ABI_EXTERNAL(54, ChipSharp_Runtime_AcoshFloat32) \
    CHIPSHARP_ABI_EXTERNAL(55, ChipSharp_Runtime_AcoshFloat64) \
    CHIPSHARP_ABI_EXTERNAL(56, ChipSharp_Runtime_ActionNull) \
    CHIPSHARP_ABI_EXTERNAL(57, ChipSharp_Runtime_ArgumentInvalid) \
    CHIPSHARP_ABI_EXTERNAL(58, ChipSharp_Runtime_ArgumentNegative) \
    CHIPSHARP_ABI_EXTERNAL(59, ChipSharp_Runtime_ArgumentNotPositive) \
    CHIPSHARP_ABI_EXTERNAL(60, ChipSharp_Runtime_ArgumentNullOf) \
    CHIPSHARP_ABI_EXTERNAL(61, ChipSharp_Runtime_ArgumentOutOfRange) \
    CHIPSHARP_ABI_EXTERNAL(62, ChipSharp_Runtime_ArgumentOutOfRangeOf) \
    CHIPSHARP_ABI_EXTERNAL(63, ChipSharp_Runtime_ArithmeticNaN) \
    CHIPSHARP_ABI_EXTERNAL(64, ChipSharp_Runtime_ArrayNull) \
    CHIPSHARP_ABI_EXTERNAL(65, ChipSharp_Runtime_AsinFloat32) \
    CHIPSHARP_ABI_EXTERNAL(66, ChipSharp_Runtime_AsinFloat64) \
    CHIPSHARP_ABI_EXTERNAL(67, ChipSharp_Runtime_AsinhFloat32) \
    CHIPSHARP_ABI_EXTERNAL(68, ChipSharp_Runtime_AsinhFloat64) \
    CHIPSHARP_ABI_EXTERNAL(69, ChipSharp_Runtime_Atan2Float32) \
    CHIPSHARP_ABI_EXTERNAL(70, ChipSharp_Runtime_Atan2Float64) \
    CHIPSHARP_ABI_EXTERNAL(71, ChipSharp_Runtime_AtanFloat32) \
    CHIPSHARP_ABI_EXTERNAL(72, ChipSharp_Runtime_AtanFloat64) \
    CHIPSHARP_ABI_EXTERNAL(73, ChipSharp_Runtime_AtanhFloat32) \
    CHIPSHARP_ABI_EXTERNAL(74, ChipSharp_Runtime_AtanhFloat64) \
    CHIPSHARP_ABI_EXTERNAL(75, ChipSharp_Runtime_BitDecrementFloat32) \
    CHIPSHARP_ABI_EXTERNAL(76, ChipSharp_Runtime_BitDecrementFloat64) \
    CHIPSHARP_ABI_EXTERNAL(77, ChipSharp_Runtime_BitIncrementFloat32) \
    CHIPSHARP_ABI_EXTERNAL(78, ChipSharp_Runtime_BitIncrementFloat64) \
    CHIPSHARP_ABI_EXTERNAL(79, ChipSharp_Runtime_CbrtFloat32) \
    CHIPSHARP_ABI_EXTERNAL(80, ChipSharp_Runtime_CbrtFloat64) \
    CHIPSHARP_ABI_EXTERNAL(81, ChipSharp_Runtime_CeilingFloat32) \
    CHIPSHARP_ABI_EXTERNAL(82, ChipSharp_Runtime_CeilingFloat64) \
    CHIPSHARP_ABI_EXTERNAL(83, ChipSharp_Runtime_CharIsDigit) \
    CHIPSHARP_ABI_EXTERNAL(84, ChipSharp_Runtime_CharIsLetter) \
    CHIPSHARP_ABI_EXTERNAL(85, ChipSharp_Runtime_CharIsLetterOrDigit) \
    CHIPSHARP_ABI_EXTERNAL(86, ChipSharp_Runtime_CharIsLower) \
    CHIPSHARP_ABI_EXTERNAL(87, ChipSharp_Runtime_CharIsUpper) \
    CHIPSHARP_ABI_EXTERNAL(88, ChipSharp_Runtime_CharIsWhiteSpace) \
    CHIPSHARP_ABI_EXTERNAL(89, ChipSharp_Runtime_CharToLower) \
    CHIPSHARP_ABI_EXTERNAL(90, ChipSharp_Runtime_CharToUpper) \
    CHIPSHARP_ABI_EXTERNAL(91, ChipSharp_Runtime_ComparisonNull) \
    CHIPSHARP_ABI_EXTERNAL(92, ChipSharp_Runtime_ConverterNull) \
    CHIPSHARP_ABI_EXTERNAL(93, ChipSharp_Runtime_CopySignFloat32) \
    CHIPSHARP_ABI_EXTERNAL(94, ChipSharp_Runtime_CopySignFloat64) \
    CHIPSHARP_ABI_EXTERNAL(95, ChipSharp_Runtime_CosFloat32) \
    CHIPSHARP_ABI_EXTERNAL(96, ChipSharp_Runtime_CosFloat64) \
    CHIPSHARP_ABI_EXTERNAL(97, ChipSharp_Runtime_CoshFloat32) \
    CHIPSHARP_ABI_EXTERNAL(98, ChipSharp_Runtime_CoshFloat64) \
    CHIPSHARP_ABI_EXTERNAL(99, ChipSharp_Runtime_CountOutOfRange) \
    CHIPSHARP_ABI_EXTERNAL(100, ChipSharp_Runtime_DataMisaligned) \
    CHIPSHARP_ABI_EXTERNAL(101, ChipSharp_Runtime_DelegateTypes) \
    CHIPSHARP_ABI_EXTERNAL(102, ChipSharp_Runtime_DestinationArrayNull) \
    CHIPSHARP_ABI_EXTERNAL(103, ChipSharp_Runtime_DestinationArrayTooShort) \
    CHIPSHARP_ABI_EXTERNAL(104, ChipSharp_Runtime_DestinationIndexBelowZero) \
    CHIPSHARP_ABI_EXTERNAL(105, ChipSharp_Runtime_DestinationTooShort) \
    CHIPSHARP_ABI_EXTERNAL(106, ChipSharp_Runtime_DivideByZero) \
    CHIPSHARP_ABI_EXTERNAL(107, ChipSharp_Runtime_EnumCompareType) \
    CHIPSHARP_ABI_EXTERNAL(108, ChipSharp_Runtime_ExpFloat32) \
    CHIPSHARP_ABI_EXTERNAL(109, ChipSharp_Runtime_ExpFloat64) \
    CHIPSHARP_ABI_EXTERNAL(110, ChipSharp_Runtime_FloorFloat32) \
    CHIPSHARP_ABI_EXTERNAL(111, ChipSharp_Runtime_FloorFloat64) \
    CHIPSHARP_ABI_EXTERNAL(112, ChipSharp_Runtime_FusedMultiplyAddFloat32) \
    CHIPSHARP_ABI_EXTERNAL(113, ChipSharp_Runtime_FusedMultiplyAddFloat64) \
    CHIPSHARP_ABI_EXTERNAL(114, ChipSharp_Runtime_GcCollect) \
    CHIPSHARP_ABI_EXTERNAL(115, ChipSharp_Runtime_GcCollectionCount) \
    CHIPSHARP_ABI_EXTERNAL(116, ChipSharp_Runtime_GcGetTotalMemory) \
    CHIPSHARP_ABI_EXTERNAL(117, ChipSharp_Runtime_GcHeapSize) \
    CHIPSHARP_ABI_EXTERNAL(118, ChipSharp_Runtime_GcKeepAlive) \
    CHIPSHARP_ABI_EXTERNAL(119, ChipSharp_Runtime_GcTotalAllocatedBytes) \
    CHIPSHARP_ABI_EXTERNAL(120, ChipSharp_Runtime_GcTotalMemory) \
    CHIPSHARP_ABI_EXTERNAL(121, ChipSharp_Runtime_HeapInInterrupt) \
    CHIPSHARP_ABI_EXTERNAL(122, ChipSharp_Runtime_HugeDestinationIndex) \
    CHIPSHARP_ABI_EXTERNAL(123, ChipSharp_Runtime_HugeIndex) \
    CHIPSHARP_ABI_EXTERNAL(124, ChipSharp_Runtime_HugeLength) \
    CHIPSHARP_ABI_EXTERNAL(125, ChipSharp_Runtime_HugeSourceIndex) \
    CHIPSHARP_ABI_EXTERNAL(126, ChipSharp_Runtime_IEEERemainderFloat32) \
    CHIPSHARP_ABI_EXTERNAL(127, ChipSharp_Runtime_IEEERemainderFloat64) \
    CHIPSHARP_ABI_EXTERNAL(128, ChipSharp_Runtime_ILogBFloat32) \
    CHIPSHARP_ABI_EXTERNAL(129, ChipSharp_Runtime_ILogBFloat64) \
    CHIPSHARP_ABI_EXTERNAL(130, ChipSharp_Runtime_IndexOutOfRange) \
    CHIPSHARP_ABI_EXTERNAL(131, ChipSharp_Runtime_InvalidCast) \
    CHIPSHARP_ABI_EXTERNAL(132, ChipSharp_Runtime_InvalidMidpointRounding) \
    CHIPSHARP_ABI_EXTERNAL(133, ChipSharp_Runtime_InvalidOffsetLength) \
    CHIPSHARP_ABI_EXTERNAL(134, ChipSharp_Runtime_LengthBelowZero) \
    CHIPSHARP_ABI_EXTERNAL(135, ChipSharp_Runtime_LengthOutOfRange) \
    CHIPSHARP_ABI_EXTERNAL(136, ChipSharp_Runtime_Log10Float32) \
    CHIPSHARP_ABI_EXTERNAL(137, ChipSharp_Runtime_Log10Float64) \
    CHIPSHARP_ABI_EXTERNAL(138, ChipSharp_Runtime_Log2Float32) \
    CHIPSHARP_ABI_EXTERNAL(139, ChipSharp_Runtime_Log2Float64) \
    CHIPSHARP_ABI_EXTERNAL(140, ChipSharp_Runtime_LogFloat32) \
    CHIPSHARP_ABI_EXTERNAL(141, ChipSharp_Runtime_LogFloat64) \
    CHIPSHARP_ABI_EXTERNAL(142, ChipSharp_Runtime_MatchNull) \
    CHIPSHARP_ABI_EXTERNAL(143, ChipSharp_Runtime_MaxFloat32) \
    CHIPSHARP_ABI_EXTERNAL(144, ChipSharp_Runtime_MaxFloat64) \
    CHIPSHARP_ABI_EXTERNAL(145, ChipSharp_Runtime_MaxMagnitudeFloat32) \
    CHIPSHARP_ABI_EXTERNAL(146, ChipSharp_Runtime_MaxMagnitudeFloat64) \
    CHIPSHARP_ABI_EXTERNAL(147, ChipSharp_Runtime_MinFloat32) \
    CHIPSHARP_ABI_EXTERNAL(148, ChipSharp_Runtime_MinFloat64) \
    CHIPSHARP_ABI_EXTERNAL(149, ChipSharp_Runtime_MinMagnitudeFloat32) \
    CHIPSHARP_ABI_EXTERNAL(150, ChipSharp_Runtime_MinMagnitudeFloat64) \
    CHIPSHARP_ABI_EXTERNAL(151, ChipSharp_Runtime_MinMaxFloat32) \
    CHIPSHARP_ABI_EXTERNAL(152, ChipSharp_Runtime_MinMaxFloat64) \
    CHIPSHARP_ABI_EXTERNAL(153, ChipSharp_Runtime_MinMaxInt64) \
    CHIPSHARP_ABI_EXTERNAL(154, ChipSharp_Runtime_MinMaxUInt64) \
    CHIPSHARP_ABI_EXTERNAL(155, ChipSharp_Runtime_NegateOverflow) \
    CHIPSHARP_ABI_EXTERNAL(156, ChipSharp_Runtime_NegativeIndex) \
    CHIPSHARP_ABI_EXTERNAL(157, ChipSharp_Runtime_NegativeLength) \
    CHIPSHARP_ABI_EXTERNAL(158, ChipSharp_Runtime_NegativeNewSize) \
    CHIPSHARP_ABI_EXTERNAL(159, ChipSharp_Runtime_NullReference) \
    CHIPSHARP_ABI_EXTERNAL(160, ChipSharp_Runtime_OutOfMemory) \
    CHIPSHARP_ABI_EXTERNAL(161, ChipSharp_Runtime_Overflow) \
    CHIPSHARP_ABI_EXTERNAL(162, ChipSharp_Runtime_ParseByte) \
    CHIPSHARP_ABI_EXTERNAL(163, ChipSharp_Runtime_ParseInt16) \
    CHIPSHARP_ABI_EXTERNAL(164, ChipSharp_Runtime_ParseInt32) \
    CHIPSHARP_ABI_EXTERNAL(165, ChipSharp_Runtime_ParseInt64) \
    CHIPSHARP_ABI_EXTERNAL(166, ChipSharp_Runtime_ParseSByte) \
    CHIPSHARP_ABI_EXTERNAL(167, ChipSharp_Runtime_ParseUInt16) \
    CHIPSHARP_ABI_EXTERNAL(168, ChipSharp_Runtime_ParseUInt32) \
    CHIPSHARP_ABI_EXTERNAL(169, ChipSharp_Runtime_ParseUInt64) \
    CHIPSHARP_ABI_EXTERNAL(170, ChipSharp_Runtime_PowFloat32) \
    CHIPSHARP_ABI_EXTERNAL(171, ChipSharp_Runtime_PowFloat64) \
    CHIPSHARP_ABI_EXTERNAL(172, ChipSharp_Runtime_ReciprocalEstimateFloat32) \
    CHIPSHARP_ABI_EXTERNAL(173, ChipSharp_Runtime_ReciprocalEstimateFloat64) \
    CHIPSHARP_ABI_EXTERNAL(174, ChipSharp_Runtime_ReciprocalSqrtEstimateFloat32) \
    CHIPSHARP_ABI_EXTERNAL(175, ChipSharp_Runtime_ReciprocalSqrtEstimateFloat64) \
    CHIPSHARP_ABI_EXTERNAL(176, ChipSharp_Runtime_RoundFloat32) \
    CHIPSHARP_ABI_EXTERNAL(177, ChipSharp_Runtime_RoundFloat64) \
    CHIPSHARP_ABI_EXTERNAL(178, ChipSharp_Runtime_RoundingDigits) \
    CHIPSHARP_ABI_EXTERNAL(179, ChipSharp_Runtime_ScaleBFloat32) \
    CHIPSHARP_ABI_EXTERNAL(180, ChipSharp_Runtime_ScaleBFloat64) \
    CHIPSHARP_ABI_EXTERNAL(181, ChipSharp_Runtime_SinFloat32) \
    CHIPSHARP_ABI_EXTERNAL(182, ChipSharp_Runtime_SinFloat64) \
    CHIPSHARP_ABI_EXTERNAL(183, ChipSharp_Runtime_SinhFloat32) \
    CHIPSHARP_ABI_EXTERNAL(184, ChipSharp_Runtime_SinhFloat64) \
    CHIPSHARP_ABI_EXTERNAL(185, ChipSharp_Runtime_SourceArrayNull) \
    CHIPSHARP_ABI_EXTERNAL(186, ChipSharp_Runtime_SourceArrayTooShort) \
    CHIPSHARP_ABI_EXTERNAL(187, ChipSharp_Runtime_SourceIndexBelowZero) \
    CHIPSHARP_ABI_EXTERNAL(188, ChipSharp_Runtime_SqrtFloat32) \
    CHIPSHARP_ABI_EXTERNAL(189, ChipSharp_Runtime_SqrtFloat64) \
    CHIPSHARP_ABI_EXTERNAL(190, ChipSharp_Runtime_StackOverflow) \
    CHIPSHARP_ABI_EXTERNAL(191, ChipSharp_Runtime_StartIndexAtEnd) \
    CHIPSHARP_ABI_EXTERNAL(192, ChipSharp_Runtime_StartIndexPastEnd) \
    CHIPSHARP_ABI_EXTERNAL(193, ChipSharp_Runtime_StringAligned) \
    CHIPSHARP_ABI_EXTERNAL(194, ChipSharp_Runtime_StringChar) \
    CHIPSHARP_ABI_EXTERNAL(195, ChipSharp_Runtime_StringCompare) \
    CHIPSHARP_ABI_EXTERNAL(196, ChipSharp_Runtime_StringCompareOrdinal) \
    CHIPSHARP_ABI_EXTERNAL(197, ChipSharp_Runtime_StringCompareUsing) \
    CHIPSHARP_ABI_EXTERNAL(198, ChipSharp_Runtime_StringConcat) \
    CHIPSHARP_ABI_EXTERNAL(199, ChipSharp_Runtime_StringContains) \
    CHIPSHARP_ABI_EXTERNAL(200, ChipSharp_Runtime_StringContainsChar) \
    CHIPSHARP_ABI_EXTERNAL(201, ChipSharp_Runtime_StringContainsUsing) \
    CHIPSHARP_ABI_EXTERNAL(202, ChipSharp_Runtime_StringEndsWith) \
    CHIPSHARP_ABI_EXTERNAL(203, ChipSharp_Runtime_StringEndsWithChar) \
    CHIPSHARP_ABI_EXTERNAL(204, ChipSharp_Runtime_StringEndsWithUsing) \
    CHIPSHARP_ABI_EXTERNAL(205, ChipSharp_Runtime_StringEquals) \
    CHIPSHARP_ABI_EXTERNAL(206, ChipSharp_Runtime_StringEqualsObject) \
    CHIPSHARP_ABI_EXTERNAL(207, ChipSharp_Runtime_StringEqualsUsing) \
    CHIPSHARP_ABI_EXTERNAL(208, ChipSharp_Runtime_StringHash) \
    CHIPSHARP_ABI_EXTERNAL(209, ChipSharp_Runtime_StringIndexOf) \
    CHIPSHARP_ABI_EXTERNAL(210, ChipSharp_Runtime_StringIndexOfChar) \
    CHIPSHARP_ABI_EXTERNAL(211, ChipSharp_Runtime_StringIndexOfCharFrom) \
    CHIPSHARP_ABI_EXTERNAL(212, ChipSharp_Runtime_StringIndexOfCharIn) \
    CHIPSHARP_ABI_EXTERNAL(213, ChipSharp_Runtime_StringIndexOfFrom) \
    CHIPSHARP_ABI_EXTERNAL(214, ChipSharp_Runtime_StringIndexOfFromUsing) \
    CHIPSHARP_ABI_EXTERNAL(215, ChipSharp_Runtime_StringIndexOfUsing) \
    CHIPSHARP_ABI_EXTERNAL(216, ChipSharp_Runtime_StringInsert) \
    CHIPSHARP_ABI_EXTERNAL(217, ChipSharp_Runtime_StringIsNullOrEmpty) \
    CHIPSHARP_ABI_EXTERNAL(218, ChipSharp_Runtime_StringIsNullOrWhiteSpace) \
    CHIPSHARP_ABI_EXTERNAL(219, ChipSharp_Runtime_StringJoin) \
    CHIPSHARP_ABI_EXTERNAL(220, ChipSharp_Runtime_StringLastIndexOf) \
    CHIPSHARP_ABI_EXTERNAL(221, ChipSharp_Runtime_StringLastIndexOfChar) \
    CHIPSHARP_ABI_EXTERNAL(222, ChipSharp_Runtime_StringLastIndexOfCharFrom) \
    CHIPSHARP_ABI_EXTERNAL(223, ChipSharp_Runtime_StringLastIndexOfUsing) \
    CHIPSHARP_ABI_EXTERNAL(224, ChipSharp_Runtime_StringNotEquals) \
    CHIPSHARP_ABI_EXTERNAL(225, ChipSharp_Runtime_StringOfBool) \
    CHIPSHARP_ABI_EXTERNAL(226, ChipSharp_Runtime_StringOfChar) \
    CHIPSHARP_ABI_EXTERNAL(227, ChipSharp_Runtime_StringOfCharRange) \
    CHIPSHARP_ABI_EXTERNAL(228, ChipSharp_Runtime_StringOfChars) \
    CHIPSHARP_ABI_EXTERNAL(229, ChipSharp_Runtime_StringOfFloat32) \
    CHIPSHARP_ABI_EXTERNAL(230, ChipSharp_Runtime_StringOfFloat64) \
    CHIPSHARP_ABI_EXTERNAL(231, ChipSharp_Runtime_StringOfHex) \
    CHIPSHARP_ABI_EXTERNAL(232, ChipSharp_Runtime_StringOfInt64) \
    CHIPSHARP_ABI_EXTERNAL(233, ChipSharp_Runtime_StringOfName) \
    CHIPSHARP_ABI_EXTERNAL(234, ChipSharp_Runtime_StringOfUInt64) \
    CHIPSHARP_ABI_EXTERNAL(235, ChipSharp_Runtime_StringPadLeft) \
    CHIPSHARP_ABI_EXTERNAL(236, ChipSharp_Runtime_StringPadLeftWith) \
    CHIPSHARP_ABI_EXTERNAL(237, ChipSharp_Runtime_StringPadRight) \
    CHIPSHARP_ABI_EXTERNAL(238, ChipSharp_Runtime_StringPadRightWith) \
    CHIPSHARP_ABI_EXTERNAL(239, ChipSharp_Runtime_StringRemove) \
    CHIPSHARP_ABI_EXTERNAL(240, ChipSharp_Runtime_StringRemoveCount) \
    CHIPSHARP_ABI_EXTERNAL(241, ChipSharp_Runtime_StringRepeat) \
    CHIPSHARP_ABI_EXTERNAL(242, ChipSharp_Runtime_StringReplace) \
    CHIPSHARP_ABI_EXTERNAL(243, ChipSharp_Runtime_StringReplaceChar) \
    CHIPSHARP_ABI_EXTERNAL(244, ChipSharp_Runtime_StringSpanChars) \
    CHIPSHARP_ABI_EXTERNAL(245, ChipSharp_Runtime_StringSpanLength) \
    CHIPSHARP_ABI_EXTERNAL(246, ChipSharp_Runtime_StringSplit) \
    CHIPSHARP_ABI_EXTERNAL(247, ChipSharp_Runtime_StringStartsWith) \
    CHIPSHARP_ABI_EXTERNAL(248, ChipSharp_Runtime_StringStartsWithChar) \
    CHIPSHARP_ABI_EXTERNAL(249, ChipSharp_Runtime_StringStartsWithUsing) \
    CHIPSHARP_ABI_EXTERNAL(250, ChipSharp_Runtime_StringSubstring) \
    CHIPSHARP_ABI_EXTERNAL(251, ChipSharp_Runtime_StringSubstringOf) \
    CHIPSHARP_ABI_EXTERNAL(252, ChipSharp_Runtime_StringToCharArray) \
    CHIPSHARP_ABI_EXTERNAL(253, ChipSharp_Runtime_StringToLower) \
    CHIPSHARP_ABI_EXTERNAL(254, ChipSharp_Runtime_StringToUpper) \
    CHIPSHARP_ABI_EXTERNAL(255, ChipSharp_Runtime_StringTrim) \
    CHIPSHARP_ABI_EXTERNAL(256, ChipSharp_Runtime_StringTrimChar) \
    CHIPSHARP_ABI_EXTERNAL(257, ChipSharp_Runtime_StringTrimEnd) \
    CHIPSHARP_ABI_EXTERNAL(258, ChipSharp_Runtime_StringTrimEndChar) \
    CHIPSHARP_ABI_EXTERNAL(259, ChipSharp_Runtime_StringTrimStart) \
    CHIPSHARP_ABI_EXTERNAL(260, ChipSharp_Runtime_StringTrimStartChar) \
    CHIPSHARP_ABI_EXTERNAL(261, ChipSharp_Runtime_StringWideChars) \
    CHIPSHARP_ABI_EXTERNAL(262, ChipSharp_Runtime_TanFloat32) \
    CHIPSHARP_ABI_EXTERNAL(263, ChipSharp_Runtime_TanFloat64) \
    CHIPSHARP_ABI_EXTERNAL(264, ChipSharp_Runtime_TanhFloat32) \
    CHIPSHARP_ABI_EXTERNAL(265, ChipSharp_Runtime_TanhFloat64) \
    CHIPSHARP_ABI_EXTERNAL(266, ChipSharp_Runtime_Throw) \
    CHIPSHARP_ABI_EXTERNAL(267, ChipSharp_Runtime_ThrowText) \
    CHIPSHARP_ABI_EXTERNAL(268, ChipSharp_Runtime_ThrowValue) \
    CHIPSHARP_ABI_EXTERNAL(269, ChipSharp_Runtime_TimeSpanDurationOverflow) \
    CHIPSHARP_ABI_EXTERNAL(270, ChipSharp_Runtime_TimeSpanNaN) \
    CHIPSHARP_ABI_EXTERNAL(271, ChipSharp_Runtime_TimeSpanNaNDivisor) \
    CHIPSHARP_ABI_EXTERNAL(272, ChipSharp_Runtime_TimeSpanNaNFactor) \
    CHIPSHARP_ABI_EXTERNAL(273, ChipSharp_Runtime_TimeSpanOutOfRange) \
    CHIPSHARP_ABI_EXTERNAL(274, ChipSharp_Runtime_TimeSpanOverflow) \
    CHIPSHARP_ABI_EXTERNAL(275, ChipSharp_Runtime_TruncateFloat32) \
    CHIPSHARP_ABI_EXTERNAL(276, ChipSharp_Runtime_TruncateFloat64) \
    CHIPSHARP_ABI_EXTERNAL(277, ChipSharp_Runtime_TryParseByte) \
    CHIPSHARP_ABI_EXTERNAL(278, ChipSharp_Runtime_TryParseInt16) \
    CHIPSHARP_ABI_EXTERNAL(279, ChipSharp_Runtime_TryParseInt32) \
    CHIPSHARP_ABI_EXTERNAL(280, ChipSharp_Runtime_TryParseInt64) \
    CHIPSHARP_ABI_EXTERNAL(281, ChipSharp_Runtime_TryParseSByte) \
    CHIPSHARP_ABI_EXTERNAL(282, ChipSharp_Runtime_TryParseUInt16) \
    CHIPSHARP_ABI_EXTERNAL(283, ChipSharp_Runtime_TryParseUInt32) \
    CHIPSHARP_ABI_EXTERNAL(284, ChipSharp_Runtime_TryParseUInt64) \
    CHIPSHARP_ABI_EXTERNAL(285, ChipSharp_Runtime_Unhandled) \
    CHIPSHARP_ABI_EXTERNAL(286, ChipSharp_Runtime_WriteBool) \
    CHIPSHARP_ABI_EXTERNAL(287, ChipSharp_Runtime_WriteChar) \
    CHIPSHARP_ABI_EXTERNAL(288, ChipSharp_Runtime_WriteChars) \
    CHIPSHARP_ABI_EXTERNAL(289, ChipSharp_Runtime_WriteFloat32) \
    CHIPSHARP_ABI_EXTERNAL(290, ChipSharp_Runtime_WriteFloat64) \
    CHIPSHARP_ABI_EXTERNAL(291, ChipSharp_Runtime_WriteHexDigits) \
    CHIPSHARP_ABI_EXTERNAL(292, ChipSharp_Runtime_WriteInt32) \
    CHIPSHARP_ABI_EXTERNAL(293, ChipSharp_Runtime_WriteInt64) \
    CHIPSHARP_ABI_EXTERNAL(294, ChipSharp_Runtime_WriteLine) \
    CHIPSHARP_ABI_EXTERNAL(295, ChipSharp_Runtime_WriteLineBool) \
    CHIPSHARP_ABI_EXTERNAL(296, ChipSharp_Runtime_WriteLineChar) \
    CHIPSHARP_ABI_EXTERNAL(297, ChipSharp_Runtime_WriteLineFloat32) \
    CHIPSHARP_ABI_EXTERNAL(298, ChipSharp_Runtime_WriteLineFloat64) \
    CHIPSHARP_ABI_EXTERNAL(299, ChipSharp_Runtime_WriteLineInt32) \
    CHIPSHARP_ABI_EXTERNAL(300, ChipSharp_Runtime_WriteLineInt64) \
    CHIPSHARP_ABI_EXTERNAL(301, ChipSharp_Runtime_WriteLineString) \
    CHIPSHARP_ABI_EXTERNAL(302, ChipSharp_Runtime_WriteLineUInt32) \
    CHIPSHARP_ABI_EXTERNAL(303, ChipSharp_Runtime_WriteLineUInt64) \
    CHIPSHARP_ABI_EXTERNAL(304, ChipSharp_Runtime_WriteString) \
    CHIPSHARP_ABI_EXTERNAL(305, ChipSharp_Runtime_WriteUInt32) \
    CHIPSHARP_ABI_EXTERNAL(306, ChipSharp_Runtime_WriteUInt64) \
    CHIPSHARP_ABI_EXTERNAL(307, memcpy) \
    CHIPSHARP_ABI_EXTERNAL(308, memmove) \
    CHIPSHARP_ABI_EXTERNAL(309, memset) \
    CHIPSHARP_ABI_EXTERNAL(310, chipsharp_fail) \
    CHIPSHARP_ABI_EXTERNAL(311, chipsharp_heap_lock) \
    CHIPSHARP_ABI_EXTERNAL(312, chipsharp_heap_unlock) \
    CHIPSHARP_ABI_EXTERNAL(313, chipsharp_clear_pin_event) \
    CHIPSHARP_ABI_EXTERNAL(314, chipsharp_clear_timer_event) \
    CHIPSHARP_ABI_EXTERNAL(315, chipsharp_clear_uart_event) \

#define CHIPSHARP_ABI_EXTERNAL_COUNT 316

/* The runtime's data an image's data-symbol table indexes: CHIPSHARP_ABI_DATA_SYMBOL(INDEX, SYMBOL). */
#define CHIPSHARP_ABI_DATA_SYMBOLS(CHIPSHARP_ABI_DATA_SYMBOL) \
    CHIPSHARP_ABI_DATA_SYMBOL(0, chipsharp_string_type) \
    CHIPSHARP_ABI_DATA_SYMBOL(1, chipsharp_wide_string_type) \

#define CHIPSHARP_ABI_DATA_SYMBOL_COUNT 2

#endif
