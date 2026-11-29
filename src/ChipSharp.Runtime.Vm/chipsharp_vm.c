// ChipSharp's VM: runs a program's bytecode (ChipSharp.Bytecode's format, which the emitter writes from TIR) on the chip,
// with the chip's runtime. It calls the same runtime functions the native code calls (the hardware contract, Console,
// strings, the heap and its collector, Math, the failures with .NET's messages) through the thunks the glue writes for
// the program, and keeps its values as the native code does (C#'s arithmetic of every width, real addresses for
// pointers and references, the same layout of every struct, object and type descriptor), so that the runtime's C reads
// what the program made, and the program what the runtime made.
//
// Freestanding: no C library. Clang (the PC, the Cortex-M0+, RISC-V), Zig's clang (AVR) and SDCC (STM8) compile it.
//
// ---- The image ------------------------------------------------------------------------------------------------------
//
// chipsharp_bytecode.h (written from ChipSharp.Bytecode) has the layout: the 20-byte header ("CSBC", the version, the
// flags, the length, the CRC-32 of what follows it, the entry method), the info block and the sections. Before anything
// runs, chipsharp_vm_main checks the header (an image that is not one, of another version or for another chip, cut
// short or damaged stops the program with what is wrong, as a failure), places the statics (their starting values, the
// rest zero), copies the constant data that holds addresses to RAM and writes the addresses into it (the relocations),
// and sets the heap up with the statics' references as its roots.
//
// ---- Values, frames and calls ---------------------------------------------------------------------------------------
//
// The VM's stack (chipsharp_vm_stack, RAM) holds cells of 32 bits. A method runs in a frame, 8-byte aligned: its
// parameters (the arguments the caller pushed, moved up one cell when they did not start 8-byte aligned), its slots and
// temporaries, all zero when it starts, as the native code starts every slot at zero; then the record of its call
// (where to return, the caller's frame and record, where the result goes); then its operand stack. A call checks once
// that the callee's frame, record and deepest operand stack fit; past the end of the stack the program stops with
// "Stack overflow.", as .NET and the native stack checks say it. The loop never recurses in C: a call is a new frame, a
// return drops it, so the C stack the VM takes is the same however deep the program calls.
//
// ---- The collector ---------------------------------------------------------------------------------------------------
//
// The heap's collector (chipsharp_heap.c) reads the statics' references exactly (the image's roots), and the VM's stack
// as it reads the machine's: conservatively, every word in use (from the bottom to where the running method's operands
// end) that points into an object keeps it alive; chipsharp_scan_more is how it asks. Where a pointer has 8 bytes and a
// cell 4, a pointer may start at any cell, so the stack is read at both offsets. The loop stores where the operands end
// before every call of the runtime (which may allocate) and every new.
//
// ---- Interrupts ------------------------------------------------------------------------------------------------------
//
// An [Interrupt] method runs on a stack of its own (chipsharp_vm_irq_stack), so that Main's frames, which the loop holds
// in registers, are never touched. A handler makes no object (the whole-program pass refuses it), so the collector never
// needs to read that stack.
//
// ---- Dispatch ----------------------------------------------------------------------------------------------------------
//
// With clang and GCC, a table of label addresses (computed goto): each handler jumps to the next one's itself. With
// SDCC, which has none, and on an AVR (see VM_COMPUTED_GOTO), a switch in a loop; CHIPSHARP_VM_SWITCH asks for the switch with
// clang too (to measure both).
// The glue's chipsharp_vm_config.h says which opcodes the program uses (CHIPSHARP_VM_USES_<NAME> 1 and the labels'
// table CHIPSHARP_VM_LABELS), or CHIPSHARP_VM_ALL_OPCODES: only those handlers are compiled in.

#include "chipsharp_vm.h"
#include "chipsharp_vm_config.h"
#include "chipsharp_bytecode.h"
#if defined(CHIPSHARP_VM_LIVE)
#if defined(__AVR__)
#error "The live loader's program is in RAM on an AVR, where the VM reads its image from flash: no live upload there yet."
#endif
#include "chipsharp_live.h"
#endif

#if !defined(CHIPSHARP_VM_STACK_CELLS)
#define CHIPSHARP_VM_STACK_CELLS 1024u
#endif
#if !defined(CHIPSHARP_VM_IRQ_STACK_CELLS)
#define CHIPSHARP_VM_IRQ_STACK_CELLS 0u
#endif
#if !defined(CHIPSHARP_VM_STATICS_BYTES)
#define CHIPSHARP_VM_STATICS_BYTES 0u
#endif
#if !defined(CHIPSHARP_VM_CONST_RAM_BYTES)
#define CHIPSHARP_VM_CONST_RAM_BYTES 0u
#endif
#if !defined(CHIPSHARP_VM_ROOTS)
#define CHIPSHARP_VM_ROOTS 0u
#endif
#if !defined(CHIPSHARP_VM_HEAP)
#define CHIPSHARP_VM_HEAP 0
#endif

// (not on an AVR: the LLVM in Zig writes a label's address into a table as a byte address, where the AVR's IJMP takes a word
// address, so a table of labels jumps to twice where it should)
#if !defined(__SDCC) && !defined(__AVR__) && !defined(CHIPSHARP_VM_SWITCH)
#define VM_COMPUTED_GOTO 1
#else
#define VM_COMPUTED_GOTO 0
#endif

// The VM's own functions: static, but with SDCC global, so that its map lists each (static ones it counts in the
// function before them), for the size the memory report gives the VM
#if defined(__SDCC)
#define VM_PRIVATE
#else
#define VM_PRIVATE static
#endif

#if defined(CHIPSHARP_VM_ALL_OPCODES)
#define VM_USE(NAME) 1
#else
#define VM_USE(NAME) CHIPSHARP_VM_USES_##NAME
#endif

// ---- What the runtime gives -------------------------------------------------------------------------------------------

VM_NORETURN void chipsharp_stack_overflow(void);
VM_NORETURN void ChipSharp_Runtime_NullReference(void);
VM_NORETURN void ChipSharp_Runtime_IndexOutOfRange(void);
VM_NORETURN void ChipSharp_Runtime_DivideByZero(void);
VM_NORETURN void ChipSharp_Runtime_Overflow(void);
#if CHIPSHARP_VM_HEAP
typedef struct
{
    vm_uptr *start;
    vm_uptr count;
} vm_root;
void chipsharp_heap_initialize(const vm_root *roots, vm_uptr count);
void *chipsharp_new_object(const void *type);
void *chipsharp_new_array(const void *type, vm_i32 length);
extern void (*chipsharp_scan_more)(void (*scan)(vm_uptr *from, vm_uptr *to));
#endif
#if VM_DOUBLE64 && VM_USE(REM_F64)
double fmod(double x, double y);
#endif
#if VM_USE(REM_F32)
float fmodf(float x, float y);
#endif

// ---- The VM's memory ------------------------------------------------------------------------------------------------

// 8-byte aligned memory: a frame's slots may hold a long or a double, and a span of a stackalloc is aligned as an
// object on the heap is, so that MemoryMarshal.Cast of it works on a chip that checks alignment
typedef union
{
    vm_cell cell;
    vm_u64 align;
} vm_slot;

#define VM_SLOTS_OF_CELLS(cells) (((cells) + 1u) / 2u)
#define VM_SLOTS_OF_BYTES(bytes) (((bytes) + 7u) / 8u)

// On a chip the VM's stack is the last of RAM's variables (its own section, which the linker script puts at the end of
// .bss), right under the machine's stack where there is no heap between (the Uno, the CH32V003), which grows down toward
// it as the VM's grows up: the runtime's deepest calls (a double written as text takes about 900 bytes of the 2 KB) reach
// past the stack the target keeps ("link.stack") into the top of the VM's, which its frames seldom use, instead of into
// the variables.
#if defined(__AVR__) || defined(__arm__) || defined(__riscv)
#define VM_STACK_PLACE __attribute__((section(".chipsharp_vm_stack")))
#else
#define VM_STACK_PLACE
#endif
static vm_slot chipsharp_vm_stack[VM_SLOTS_OF_CELLS(CHIPSHARP_VM_STACK_CELLS)] VM_STACK_PLACE;
#if CHIPSHARP_VM_IRQ_STACK_CELLS > 0
static vm_slot chipsharp_vm_irq_stack[VM_SLOTS_OF_CELLS(CHIPSHARP_VM_IRQ_STACK_CELLS)];
#endif
#if CHIPSHARP_VM_STATICS_BYTES > 0
static vm_slot chipsharp_vm_statics[VM_SLOTS_OF_BYTES(CHIPSHARP_VM_STATICS_BYTES)];
#define VM_STATICS ((vm_u8 *)chipsharp_vm_statics)
#else
#define VM_STATICS ((vm_u8 *)0)
#endif
#if CHIPSHARP_VM_CONST_RAM_BYTES > 0
static vm_slot chipsharp_vm_const_ram[VM_SLOTS_OF_BYTES(CHIPSHARP_VM_CONST_RAM_BYTES)];
#endif
#if CHIPSHARP_VM_HEAP && CHIPSHARP_VM_ROOTS > 0
static vm_root chipsharp_vm_roots[CHIPSHARP_VM_ROOTS];
#endif

// Where the operands of Main's stack end, for the collector: set before every call of the runtime and every new.
static vm_cell *chipsharp_vm_top;

// The image the VM runs: the one built into the firmware, or, with the live loader (CHIPSHARP_VM_LIVE), the one it gives
static VM_IMAGE vm_u8 *chipsharp_vm_image;
static vm_u32 chipsharp_vm_image_size;

// ---- The image's tables --------------------------------------------------------------------------------------------
//
// Everything the VM reads of the image's layout is here and in chipsharp_vm_load (chipsharp_bytecode.h has the numbers):
// a SMALL image (CHIPSHARP_BC_FLAG_SMALL) has 16-bit info fields, 6-byte method entries, 16-bit relocations and roots;
// another has 32-bit ones and 12-byte method entries. The glue says which when it knows (CHIPSHARP_VM_IMAGE_SMALL, 1 or
// 0), and the VM then has the code of that one only; a VM for any image (live upload) reads the flag.

// The image's sections, found once its header is checked
static VM_IMAGE vm_u8 *chipsharp_vm_methods;
static vm_u16 chipsharp_vm_method_count;
#if defined(CHIPSHARP_VM_ABI_TABLES)
static VM_IMAGE vm_u8 *chipsharp_vm_externals;
static VM_IMAGE vm_u8 *chipsharp_vm_data_symbols;
#endif
static VM_IMAGE vm_u8 *chipsharp_vm_code;
#if defined(CHIPSHARP_VM_LIVE)
// (live: the interrupts' table, which says which method each IRQ runs)
static VM_IMAGE vm_u8 *chipsharp_vm_interrupts;
static volatile vm_u16 chipsharp_vm_interrupt_count;
#endif
static VM_IMAGE vm_u8 *chipsharp_vm_const;
static VM_IMAGE vm_u8 *chipsharp_vm_pool;
static vm_u32 chipsharp_vm_const_relocated; // where in the constant data the part in RAM starts
#if defined(CHIPSHARP_VM_IMAGE_SMALL)
#define VM_SMALL CHIPSHARP_VM_IMAGE_SMALL
#else
static vm_u8 chipsharp_vm_small;
#define VM_SMALL chipsharp_vm_small
#endif

// A method's entry: SMALL, u16 code, u8 parameters, u8 frame, u8 stack, u8 return cells | exported; else u32 code,
// u16 parameters, u16 frame, u16 stack, u8 return cells, u8 flags
#define METHOD_ENTRY(index)                                                                                            \
    (chipsharp_vm_methods + (vm_u32)(index) * (VM_SMALL ? CHIPSHARP_BC_SMALL_METHOD_ENTRY_SIZE : CHIPSHARP_BC_WIDE_METHOD_ENTRY_SIZE))
#define METHOD_CODE(entry) chipsharp_vm_method_code(entry)
#define METHOD_PARAMETERS(entry) (VM_SMALL ? (vm_u16)(entry)[2] : chipsharp_vm_u16((entry) + 4))
#define METHOD_FRAME(entry) (VM_SMALL ? (vm_u16)(entry)[3] : chipsharp_vm_u16((entry) + 6))
#define METHOD_STACK(entry) (VM_SMALL ? (vm_u16)(entry)[4] : chipsharp_vm_u16((entry) + 8))
#define METHOD_RETURN(entry) (VM_SMALL ? (vm_u8)((entry)[5] & 0x7Fu) : (entry)[10])

// ---- Reading the image ----------------------------------------------------------------------------------------------

VM_PRIVATE vm_u16 chipsharp_vm_u16(VM_IMAGE vm_u8 *p)
{
    return (vm_u16)(p[0] | ((vm_u16)p[1] << 8));
}

VM_PRIVATE vm_u32 chipsharp_vm_u32(VM_IMAGE vm_u8 *p)
{
    return (vm_u32)p[0] | ((vm_u32)p[1] << 8) | ((vm_u32)p[2] << 16) | ((vm_u32)p[3] << 24);
}

// An offset in the image: 16 bits where pointers have 16 (an image is smaller than 64 KB there)
#if VM_POINTER_BYTES == 2
typedef vm_u16 vm_offset;
#else
typedef vm_u32 vm_offset;
#endif

// Where a method's code starts, from its entry (as chipsharp_vm_info, not a ?: for SDCC)
VM_PRIVATE vm_u32 chipsharp_vm_method_code(VM_IMAGE vm_u8 *entry)
{
    vm_u32 value;
    if (VM_SMALL)
    {
        value = chipsharp_vm_u16(entry);
    }
    else
    {
        value = chipsharp_vm_u32(entry);
    }

    return value;
}

// Field i of the info block: u16 in a SMALL image, else u32
VM_PRIVATE vm_u32 chipsharp_vm_info(vm_u8 field)
{
    // (not a ?: of the two: SDCC 4.6's STM8 code for that leaves the high half of the u16's u32 undefined)
    vm_u32 value;
    if (VM_SMALL)
    {
        value = chipsharp_vm_u16(chipsharp_vm_image + CHIPSHARP_BC_INFO_OFFSET + 2u * field);
    }
    else
    {
        value = chipsharp_vm_u32(chipsharp_vm_image + CHIPSHARP_BC_INFO_OFFSET + 4u * field);
    }

    return value;
}

#define INFO(field) chipsharp_vm_info(CHIPSHARP_BC_INFO_##field)

// The CRC-32 of zlib (polynomial 0xEDB88320, reflected), a bit at a time: no table in flash.
VM_PRIVATE vm_u32 chipsharp_vm_crc32(VM_IMAGE vm_u8 *bytes, vm_u32 count)
{
    vm_u32 crc = 0xFFFFFFFFul;
    while (count-- > 0)
    {
        crc ^= *bytes++;
        for (vm_u8 bit = 0; bit < 8; bit++)
        {
            crc = (crc >> 1) ^ (0xEDB88320ul & (vm_u32)(0ul - (crc & 1ul)));
        }
    }

    return ~crc;
}

#define VM_INVALID "System.InvalidProgramException: The program's bytecode "

// On an AVR, the bit of an address that says it is 0x8000 plus a flash address (see VM_LOAD below)
#define VM_FLASH_BIT 0x8000u

// A pointer, for the loads of pointers (VM_LOAD(vm_bytes, ...))
typedef vm_u8 *vm_bytes;

// The address of byte offset of the constant data: in the image, or in RAM from the part with addresses on.
VM_PRIVATE vm_u8 *chipsharp_vm_constant(vm_u32 offset)
{
#if CHIPSHARP_VM_CONST_RAM_BYTES > 0
    if (offset >= chipsharp_vm_const_relocated)
    {
        return (vm_u8 *)chipsharp_vm_const_ram + (offset - chipsharp_vm_const_relocated);
    }
#endif

#if defined(__AVR__)
    return (vm_u8 *)((vm_uptr)(chipsharp_vm_const + offset) | VM_FLASH_BIT);
#else
    return (vm_u8 *)(vm_uptr)(chipsharp_vm_const + offset);
#endif
}

// Memory the program reads: on an AVR, an address with bit 15 set is 0x8000 plus a flash address (the image's constant
// data, read in place), as the native code and the runtime read constants there (READ, LPM); elsewhere, memory.
#if defined(__AVR__)
VM_PRIVATE void chipsharp_vm_read(void *to, const vm_u8 *from, vm_u16 count)
{
    vm_u8 *bytes = (vm_u8 *)to;
    if ((vm_uptr)from & VM_FLASH_BIT)
    {
        const __flash vm_u8 *flash = (const __flash vm_u8 *)((vm_uptr)from & ~(vm_uptr)VM_FLASH_BIT);
        for (vm_u16 i = 0; i < count; i++)
        {
            bytes[i] = flash[i];
        }
    }
    else
    {
        // a register of 16 bits is read low byte first, as the AVR wants
        for (vm_u16 i = 0; i < count; i++)
        {
            bytes[i] = ((const volatile vm_u8 *)from)[i];
        }
    }
}

#define VM_LOAD(TYPE, address)                                                                                         \
    ({                                                                                                                 \
        TYPE loaded_;                                                                                                  \
        chipsharp_vm_read(&loaded_, (const vm_u8 *)(address), sizeof(TYPE));                                           \
        loaded_;                                                                                                       \
    })
#define VM_READ_BYTES(to, from, count) chipsharp_vm_read((to), (from), (count))
#else
#define VM_LOAD(TYPE, address) (*(const volatile TYPE *)(address))
#define VM_READ_BYTES(to, from, count)                                                                                 \
    do                                                                                                                 \
    {                                                                                                                  \
        vm_u8 *to_ = (vm_u8 *)(to);                                                                                    \
        const vm_u8 *from_ = (from);                                                                                   \
        for (vm_u16 i_ = 0; i_ < (count); i_++)                                                                        \
        {                                                                                                              \
            to_[i_] = from_[i_];                                                                                       \
        }                                                                                                              \
    } while (0)
#endif

// A method's function word (LD_FN, a method table's slot, a delegate's method): odd, so that it is never an object's
// address (which the collector would follow) and never null.
#define VM_FUNCTION_WORD(method) ((vm_uptr)(method) * 2u + 1u)

// Checks the header and places what the image needs in RAM: an image that is not one, of another version, for
// another chip, cut short or damaged stops the program, as a failure, with what is wrong.
VM_PRIVATE void chipsharp_vm_load(void)
{
    VM_IMAGE vm_u8 *image = chipsharp_vm_image;
    if (chipsharp_vm_image_size < CHIPSHARP_BC_HEADER_SIZE + 2u * CHIPSHARP_BC_INFO_FIELDS
        || image[0] != CHIPSHARP_BYTECODE_MAGIC_0 || image[1] != CHIPSHARP_BYTECODE_MAGIC_1
        || image[2] != CHIPSHARP_BYTECODE_MAGIC_2 || image[3] != CHIPSHARP_BYTECODE_MAGIC_3)
    {
        VM_FAIL(VM_INVALID "is not ChipSharp's: it does not start with CSBC.");
    }

    if (chipsharp_vm_u16(image + CHIPSHARP_BC_HEADER_VERSION) != CHIPSHARP_BYTECODE_VERSION)
    {
        VM_FAIL(VM_INVALID "is of another version than this VM runs: build it again.");
    }

    vm_u32 length = chipsharp_vm_u32(image + CHIPSHARP_BC_HEADER_LENGTH);
    if (length < CHIPSHARP_BC_HEADER_SIZE + 2u * CHIPSHARP_BC_INFO_FIELDS || length > chipsharp_vm_image_size)
    {
        VM_FAIL(VM_INVALID "is cut short: its header gives more bytes than there are.");
    }

    if (chipsharp_vm_crc32(image + CHIPSHARP_BC_HEADER_SIZE, length - CHIPSHARP_BC_HEADER_SIZE)
        != chipsharp_vm_u32(image + CHIPSHARP_BC_HEADER_CRC))
    {
        VM_FAIL(VM_INVALID "is damaged: its CRC-32 is wrong.");
    }

    vm_u16 flags = chipsharp_vm_u16(image + CHIPSHARP_BC_HEADER_FLAGS);
    vm_u16 pointer = flags & CHIPSHARP_BC_FLAG_POINTER_SIZE_MASK;
    vm_u8 small = (flags & CHIPSHARP_BC_FLAG_SMALL) != 0;
    if ((VM_POINTER_BYTES == 2 ? pointer != CHIPSHARP_BC_POINTER_SIZE_2
            : VM_POINTER_BYTES == 4 ? pointer != CHIPSHARP_BC_POINTER_SIZE_4 : pointer != CHIPSHARP_BC_POINTER_SIZE_8)
        || ((flags & CHIPSHARP_BC_FLAG_BIG_ENDIAN) != 0) != VM_BIG_ENDIAN)
    {
        VM_FAIL(VM_INVALID "is for another chip: its pointers or its byte order are not this chip's.");
    }

#if defined(CHIPSHARP_VM_IMAGE_SMALL)
    if (small != CHIPSHARP_VM_IMAGE_SMALL)
    {
        VM_FAIL(VM_INVALID "is of another size than this VM was built for: build it again.");
    }
#else
    chipsharp_vm_small = small;
#endif
#define small VM_SMALL

    // the sections, one after another: methods, externals, data symbols, interrupts, relocations, roots, the statics'
    // starting values; then at the next multiple of 8 the pool, at the next the constant data; then the code
    // (in 16 bits where pointers have 16: an image there is under 64 KB, and SDCC's STM8 code for this walk in 32 bits
    // went wrong)
    vm_offset at = CHIPSHARP_BC_INFO_OFFSET + (small ? 2u : 4u) * CHIPSHARP_BC_INFO_FIELDS;
    chipsharp_vm_method_count = (vm_u16)INFO(METHOD_COUNT);
    chipsharp_vm_methods = image + at;
    at += (vm_offset)chipsharp_vm_method_count
        * (vm_offset)(small ? CHIPSHARP_BC_SMALL_METHOD_ENTRY_SIZE : CHIPSHARP_BC_WIDE_METHOD_ENTRY_SIZE);
#if defined(CHIPSHARP_VM_ABI_TABLES)
    chipsharp_vm_externals = image + at;
#endif
    at += (vm_offset)INFO(EXTERNAL_COUNT) * CHIPSHARP_BC_EXTERNAL_ENTRY_SIZE;
#if defined(CHIPSHARP_VM_ABI_TABLES)
    chipsharp_vm_data_symbols = image + at;
#endif
    at += (vm_offset)INFO(DATA_SYMBOL_COUNT) * CHIPSHARP_BC_DATA_SYMBOL_ENTRY_SIZE;
#if defined(CHIPSHARP_VM_LIVE)
    chipsharp_vm_interrupts = image + at;
    chipsharp_vm_interrupt_count = (vm_u16)INFO(INTERRUPT_COUNT);
#endif
    at += (vm_offset)INFO(INTERRUPT_COUNT) * CHIPSHARP_BC_INTERRUPT_ENTRY_SIZE;
    VM_IMAGE vm_u8 *relocations = image + at;
    vm_offset relocation_count = (vm_offset)INFO(RELOCATION_COUNT);
    at += relocation_count * (small ? 2u : 4u);
    VM_IMAGE vm_u8 *roots = image + at;
    vm_offset root_count = (vm_offset)INFO(ROOT_COUNT);
    at += root_count * (small ? 4u : 8u);
    VM_IMAGE vm_u8 *statics_init = image + at;
    vm_offset statics_init_size = (vm_offset)INFO(STATICS_INIT_SIZE);
    at += statics_init_size;
    at = (vm_offset)((at + 7u) / 8u * 8u);
    chipsharp_vm_pool = image + at;
    at += (vm_offset)INFO(POOL_COUNT) * CHIPSHARP_BC_POOL_ENTRY_SIZE;
    at = (vm_offset)((at + 7u) / 8u * 8u);
    chipsharp_vm_const = image + at;
    vm_offset const_size = (vm_offset)INFO(CONST_SIZE);
    at += const_size;
    chipsharp_vm_code = image + at;
    at += (vm_offset)INFO(CODE_SIZE);
    at += (vm_offset)INFO(NAMES_SIZE);
    chipsharp_vm_const_relocated = INFO(CONST_RELOCATED_START);
    vm_u32 statics = INFO(STATICS_SIZE);
    vm_u32 relocated = const_size - chipsharp_vm_const_relocated;
    if (at != (vm_offset)length || chipsharp_vm_const_relocated > const_size)
    {
        VM_FAIL(VM_INVALID "is damaged: its sections do not add up to its length.");
    }

    if (chipsharp_vm_u16(image + CHIPSHARP_BC_HEADER_ENTRY) >= chipsharp_vm_method_count
        || statics > CHIPSHARP_VM_STATICS_BYTES || relocated > CHIPSHARP_VM_CONST_RAM_BYTES || root_count > CHIPSHARP_VM_ROOTS
        || ((flags & CHIPSHARP_BC_FLAG_USES_HEAP) != 0 && !CHIPSHARP_VM_HEAP))
    {
        VM_FAIL(VM_INVALID "needs more than this VM has: its entry, statics, constants, roots or heap.");
    }

#if CHIPSHARP_VM_STATICS_BYTES > 0
    // the statics: their starting values, then zeros
    for (vm_u32 i = 0; i < statics_init_size; i++)
    {
        VM_STATICS[i] = statics_init[i];
    }
#else
    (void)statics_init;
#endif

#if CHIPSHARP_VM_CONST_RAM_BYTES > 0
    // the constant data that holds addresses, in RAM, and the addresses written into it
    {
        vm_u8 *to = (vm_u8 *)chipsharp_vm_const_ram;
        VM_IMAGE vm_u8 *from = chipsharp_vm_const + chipsharp_vm_const_relocated;
        for (vm_u32 i = 0; i < relocated; i++)
        {
            to[i] = from[i];
        }

        for (vm_u32 r = 0; r < relocation_count; r++)
        {
            // SMALL: u16, the field's offset in pointer-sized words (in bytes where pointers have 2: the layout aligns
            // nothing there, as on an AVR and the STM8, so a field may start at any byte), the kind in bits 14 and 15;
            // else u32, the offset in bytes, the kind in bits 30 and 31
            vm_u32 offset;
            vm_u8 kind;
            if (small)
            {
                vm_u16 entry = chipsharp_vm_u16(relocations + 2u * r);
                offset = (vm_u32)(entry & CHIPSHARP_BC_SMALL_RELOCATION_OFFSET_MASK) * (VM_POINTER_BYTES == 2 ? 1u : VM_POINTER_BYTES);
                kind = (vm_u8)(entry >> CHIPSHARP_BC_SMALL_RELOCATION_KIND_SHIFT);
            }
            else
            {
                vm_u32 entry = chipsharp_vm_u32(relocations + 4u * r);
                offset = entry & CHIPSHARP_BC_WIDE_RELOCATION_OFFSET_MASK;
                kind = (vm_u8)(entry >> CHIPSHARP_BC_WIDE_RELOCATION_KIND_SHIFT);
            }

            if (offset < chipsharp_vm_const_relocated || offset - chipsharp_vm_const_relocated + VM_POINTER_BYTES > relocated)
            {
                VM_FAIL(VM_INVALID "is damaged: a relocation is outside its constant data.");
            }

            vm_uptr *field = (vm_uptr *)(to + (offset - chipsharp_vm_const_relocated));
            vm_uptr value = *field;
            switch (kind)
            {
            case CHIPSHARP_BC_RELOCATION_CONST:
                *field = (vm_uptr)chipsharp_vm_constant((vm_u32)value);
                break;
            case CHIPSHARP_BC_RELOCATION_STATICS:
                *field = (vm_uptr)(VM_STATICS + value);
                break;
            case CHIPSHARP_BC_RELOCATION_SYMBOL:
#if defined(CHIPSHARP_VM_ABI_TABLES)
                *field = (vm_uptr)chipsharp_vm_symbols[chipsharp_vm_u16(chipsharp_vm_data_symbols + 2u * value)];
#else
                *field = (vm_uptr)chipsharp_vm_symbols[value];
#endif
                break;
            default:
                *field = VM_FUNCTION_WORD(value);
                break;
            }
        }
    }
#else
    (void)relocations;
#endif

#if CHIPSHARP_VM_HEAP && CHIPSHARP_VM_ROOTS > 0
    // the statics' references, the collector's roots: SMALL, two u16 (the offset, the count); else two u32
    for (vm_u32 r = 0; r < root_count; r++)
    {
        chipsharp_vm_roots[r].start = (vm_uptr *)(VM_STATICS + (small ? chipsharp_vm_u16(roots + 4u * r)
                                                                         : chipsharp_vm_u32(roots + 8u * r)));
        chipsharp_vm_roots[r].count = small ? chipsharp_vm_u16(roots + 4u * r + 2u) : chipsharp_vm_u32(roots + 8u * r + 4u);
    }
#else
    (void)roots;
#endif
#undef small
}

// ---- The collector's roots ------------------------------------------------------------------------------------------

#if CHIPSHARP_VM_HEAP
// Main's frames and operands, up to where they are in use, read conservatively.
VM_PRIVATE void chipsharp_vm_scan(void (*scan)(vm_uptr *from, vm_uptr *to))
{
    vm_uptr *from = (vm_uptr *)chipsharp_vm_stack;
    vm_uptr *to = (vm_uptr *)((vm_uptr)chipsharp_vm_top & ~(vm_uptr)(sizeof(vm_uptr) - 1u));
    scan(from, to);
#if VM_POINTER_BYTES == 8
    // a pointer of 8 bytes may start at any cell
    scan((vm_uptr *)((vm_u8 *)from + 4), (vm_uptr *)((vm_u8 *)chipsharp_vm_top - 4));
#endif
}
#endif

// ---- C#'s arithmetic --------------------------------------------------------------------------------------------------

#if VM_DOUBLE64
typedef double vm_wide_float;
#else
typedef float vm_wide_float;
#endif

#if VM_USE(F2I) || VM_USE(F2U) || VM_USE(F2L) || VM_USE(F2UL) || VM_USE(D2I) || VM_USE(D2U) || VM_USE(D2L) || VM_USE(D2UL)
// A float made an integer as .NET makes it: rounded toward zero, NaN 0, saturated to the integer's range (bits 32 or
// 64; unsigned or not).
VM_PRIVATE vm_u64 chipsharp_vm_float_to_integer(vm_wide_float value, vm_u8 bits, vm_u8 is_unsigned)
{
    if (is_unsigned)
    {
        if (!(value >= 0.0))
        {
            return 0;
        }

        if (value >= (bits == 64 ? 18446744073709551616.0 : 4294967296.0))
        {
            return bits == 64 ? ~(vm_u64)0 : 0xFFFFFFFFul;
        }

        return (vm_u64)value;
    }

    if (value != value)
    {
        return 0;
    }

    vm_wide_float limit = bits == 64 ? 9223372036854775808.0 : 2147483648.0;
    if (value <= -limit)
    {
        return bits == 64 ? (vm_u64)1 << 63 : 0x80000000ul;
    }

    if (value >= limit)
    {
        return bits == 64 ? ((vm_u64)1 << 63) - 1u : 0x7FFFFFFFul;
    }

    return bits == 64 ? (vm_u64)(vm_i64)value : (vm_u64)(vm_u32)(vm_i32)value;
}
#endif

// ---- The loop ---------------------------------------------------------------------------------------------------------

// With the live loader: what the loader said when the VM last asked (GO_ON, HALT or RESTART), and how many steps
// (calls and backward jumps) until it asks again; a run of Main stops at a step when the loader says other than GO_ON
#if defined(CHIPSHARP_VM_LIVE)
#define VM_POLL_STEPS 64u
static vm_u8 chipsharp_vm_outcome;
static vm_u8 chipsharp_vm_steps = 1;
// What the loader said while Main waited in a delay (chipsharp_vm_live_delay), for its next step
static vm_u8 chipsharp_vm_pending = CHIPSHARP_LIVE_GO_ON;
#define VM_POLL()                                                                                                      \
    do                                                                                                                 \
    {                                                                                                                  \
        if (top == &chipsharp_vm_top && --chipsharp_vm_steps == 0)                                                    \
        {                                                                                                              \
            chipsharp_vm_steps = VM_POLL_STEPS;                                                                       \
            chipsharp_vm_outcome = chipsharp_vm_pending;                                                               \
            chipsharp_vm_pending = CHIPSHARP_LIVE_GO_ON;                                                               \
            if (chipsharp_vm_outcome == CHIPSHARP_LIVE_GO_ON)                                                          \
            {                                                                                                          \
                chipsharp_vm_outcome = chipsharp_live_poll();                                                          \
            }                                                                                                          \
                                                                                                                       \
            if (chipsharp_vm_outcome != CHIPSHARP_LIVE_GO_ON)                                                          \
            {                                                                                                          \
                return 0;                                                                                              \
            }                                                                                                          \
        }                                                                                                              \
    } while (0)

// A delay of Main's (a handler never waits): waited VM_DELAY_SLICE_US at a time, the loader polled between the slices,
// so that the host's frames are read as they come in a delay of any length (the console's receive buffer holds a
// fraction of a frame of 256 bytes: at 115200 baud a slice brings 46 bytes), and a stop or another program comes at once,
// at Main's next step. A delay of less than a slice, or of none or less (the runtime's own failure), is the runtime's.
#define VM_DELAY_SLICE_US 4000ul
VM_PRIVATE void chipsharp_vm_delay(vm_u32 count, vm_u8 milliseconds)
{
    if (milliseconds)
    {
        ChipSharp_Runtime_DelayMilliseconds((chipsharp_i32)count);
    }
    else
    {
        ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)count);
    }
}

void chipsharp_vm_live_delay(vm_u32 count, vm_u8 milliseconds)
{
    vm_u32 slice = milliseconds ? VM_DELAY_SLICE_US / 1000ul : VM_DELAY_SLICE_US;
    if ((vm_i32)count <= (vm_i32)slice)
    {
        chipsharp_vm_delay(count, milliseconds);
        return;
    }

    while (chipsharp_vm_pending == CHIPSHARP_LIVE_GO_ON)
    {
        if (count <= slice)
        {
            chipsharp_vm_delay(count, milliseconds);
            return;
        }

        chipsharp_vm_delay(slice, milliseconds);
        count -= slice;
        chipsharp_vm_pending = chipsharp_live_poll();
        if (chipsharp_vm_pending != CHIPSHARP_LIVE_GO_ON)
        {
            chipsharp_vm_steps = 1; // Main's next step stops the program
        }
    }
}

// Console.Read of Main's: it waits for the program's input with the loader polled (the runtime's waits without, reading
// the input through the loader once a byte has come: chipsharp_live_console_byte); when the loader says stop or run
// meanwhile, it ends there, as at the end of the input (-1), and Main's next step stops the program.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void);
vm_i32 chipsharp_vm_live_console_read(void)
{
    while (chipsharp_vm_pending == CHIPSHARP_LIVE_GO_ON)
    {
        if (chipsharp_live_console_waiting())
        {
            return ChipSharp_Runtime_ConsoleRead();
        }

        chipsharp_vm_pending = chipsharp_live_poll();
        if (chipsharp_vm_pending != CHIPSHARP_LIVE_GO_ON)
        {
            chipsharp_vm_steps = 1;
            break;
        }

        ChipSharp_Runtime_DelayMicroseconds(100);
    }

    return -1;
}
#else
#define VM_POLL() ((void)0)
#endif

// The record of a call, after the callee's frame
typedef struct vm_record
{
    VM_IMAGE vm_u8 *pc;          // where the caller goes on; 0: the VM's entry called it
    vm_cell *fp;                 // the caller's frame
    struct vm_record *record;    // the caller's record
    vm_cell *result;             // where the result goes: where the arguments were
    VM_IMAGE vm_u8 *method;      // the caller's entry in the method table
} vm_record;

#define VM_RECORD_CELLS ((sizeof(vm_record) + 3u) / 4u)

// An entry of the table of labels (computed goto)
typedef void *vm_label;

#if VM_COMPUTED_GOTO
#define VM_LABEL(NAME) [CHIPSHARP_OP_##NAME] = &&op_##NAME,
#define VM_LABEL3(NAME, CODE, OPERANDS) VM_LABEL(NAME)
#define CASE(NAME) op_##NAME:
#define NEXT goto *labels[*pc++]
#else
#define CASE(NAME) case CHIPSHARP_OP_##NAME:
#define NEXT break
#endif

#define U8() (pc += 1, pc[-1])
#define S8() ((vm_i8)U8())
#define U16() (pc += 2, (vm_u16)(pc[-2] | ((vm_u16)pc[-1] << 8)))
#define S16() ((vm_i16)U16())
#define U32() (pc += 4, chipsharp_vm_u32(pc - 4))

// The operand stack: sp is its first free cell
#define PUSH(value) (*sp++ = (vm_cell)(value))
#define POP() (*--sp)
#define TOP (sp[-1])
#define I32(cell) ((vm_i32)(cell))
#define PUSH64(value) (vm_set64(sp, (value)), sp += 2)
#define POP64() (sp -= 2, vm_get64(sp))
#define PUSHP(p) (vm_set_pointer(sp, (p)), sp += VM_POINTER_CELLS)
#define POPP() (sp -= VM_POINTER_CELLS, (vm_u8 *)vm_pointer(sp))
#define TOPP ((vm_u8 *)vm_pointer(sp - VM_POINTER_CELLS))
#define SETTOPP(p) vm_set_pointer(sp - VM_POINTER_CELLS, (p))


// Runs method, its arguments in the cells from base (8-byte aligned) on, on the stack up to end; returns its result's
// cells (at base). top: where the collector reads how far the stack is in use (Main's), or a place no one reads.
VM_PRIVATE vm_cell *chipsharp_vm_run(vm_u16 method, vm_cell *base, vm_cell *end, vm_cell **top)
{
#if VM_COMPUTED_GOTO
    // every byte that is no opcode the program uses is a bad one; then the handlers
#pragma GCC diagnostic push
#pragma GCC diagnostic ignored "-Woverride-init"
#if defined(__clang__)
#pragma clang diagnostic ignored "-Winitializer-overrides"
#endif
    // in flash on an AVR, with the image (RAM is 2 KB)
    static VM_IMAGE vm_label labels[256] = {
        [0 ... 255] = &&op_bad,
#if defined(CHIPSHARP_VM_ALL_OPCODES)
        CHIPSHARP_OPCODES(VM_LABEL3)
#else
        CHIPSHARP_VM_LABELS
#endif
    };
#pragma GCC diagnostic pop
#endif

    VM_IMAGE vm_u8 *pc = 0;
    VM_IMAGE vm_u8 *me = 0;   // the running method's entry
    vm_cell *fp = 0;          // its frame
    vm_record *record = 0;    // the record of its call
    vm_cell *sp = base;       // the caller's operands: the arguments end here
    vm_cell *arguments;
    vm_u16 callee = method;

call:
    // a call of callee: its arguments are the top cells of the caller's operands
    VM_POLL();
    {
        if (callee >= chipsharp_vm_method_count)
        {
            goto bad;
        }

        VM_IMAGE vm_u8 *entry = METHOD_ENTRY(callee);
        vm_u16 parameters = METHOD_PARAMETERS(entry);
        vm_u16 cells = METHOD_FRAME(entry);
        arguments = sp - parameters;
        vm_cell *frame = arguments;
        if (((vm_uptr)frame & 7u) != 0)
        {
            // the frame is 8-byte aligned: the arguments move up one cell
            frame++;
            for (vm_u16 i = parameters; i > 0; i--)
            {
                frame[i - 1] = arguments[i - 1];
            }
        }

        vm_record *new_record = (vm_record *)(((vm_uptr)(frame + cells) + sizeof(void *) - 1u)
            & ~(vm_uptr)(sizeof(void *) - 1u));
        vm_cell *operands = (vm_cell *)(new_record + 1);
        if (operands > end || (vm_uptr)(end - operands) < METHOD_STACK(entry))
        {
            chipsharp_stack_overflow();
        }

        for (vm_cell *cell = frame + parameters; cell < frame + cells; cell++)
        {
            *cell = 0;
        }

        new_record->pc = pc;
        new_record->fp = fp;
        new_record->record = record;
        new_record->result = arguments;
        new_record->method = me;
        fp = frame;
        record = new_record;
        me = entry;
        sp = operands;
        pc = chipsharp_vm_code + METHOD_CODE(entry);
    }

#if VM_COMPUTED_GOTO
    NEXT;
#else
    for (;;)
    {
        switch (*pc++)
        {
#endif

    // ---- control and calls
#if VM_USE(NOP)
    CASE(NOP)
        NEXT;
#endif
#if VM_USE(POP)
    CASE(POP)
        sp--;
        NEXT;
#endif
#if VM_USE(POP2)
    CASE(POP2)
        sp -= 2;
        NEXT;
#endif
#if VM_USE(POPN)
    CASE(POPN)
    {
        vm_u8 count = U8();
        sp -= count;
        NEXT;
    }
#endif
#if VM_USE(DUP)
    CASE(DUP)
        sp[0] = sp[-1];
        sp++;
        NEXT;
#endif
#if VM_USE(DUP2)
    CASE(DUP2)
        sp[0] = sp[-2];
        sp[1] = sp[-1];
        sp += 2;
        NEXT;
#endif
    CASE(RET)
    {
        // the result, on top, goes where the arguments were, which may be where the record is (a method with no
        // parameters and no slots): the record is read first
        vm_u8 cells = METHOD_RETURN(me);
        vm_cell *result = record->result;
        pc = record->pc;
        fp = record->fp;
        me = record->method;
        record = record->record;
        vm_cell *from = sp - cells;
        for (vm_u8 i = 0; i < cells; i++)
        {
            result[i] = from[i];
        }

        sp = result + cells;
        if (pc == 0)
        {
            return result;
        }

        NEXT;
    }
#if VM_USE(CALL)
    CASE(CALL)
        callee = U8();
        goto call;
#endif
#if VM_USE(CALL_W)
    CASE(CALL_W)
        callee = U16();
        goto call;
#endif
#if VM_USE(CALLI)
    CASE(CALLI)
    {
        // the function word is under the arguments: they move down in its place
        vm_u8 cells = U8();
        vm_cell *word = sp - cells - VM_POINTER_CELLS;
        vm_uptr function = (vm_uptr)vm_pointer(word);
        if ((function & 1u) == 0)
        {
            goto bad;
        }

        for (vm_u8 i = 0; i < cells; i++)
        {
            word[i] = word[i + VM_POINTER_CELLS];
        }

        sp -= VM_POINTER_CELLS;
        callee = (vm_u16)(function >> 1);
        goto call;
    }
#endif
#if VM_USE(CALL_EXT) || VM_USE(CALL_EXT_W)
#if VM_USE(CALL_EXT)
    CASE(CALL_EXT)
        callee = U8();
        goto call_external;
#endif
#if VM_USE(CALL_EXT_W)
    CASE(CALL_EXT_W)
        callee = U16();
        goto call_external;
#endif
    call_external:
    {
        // the thunk takes its arguments from the top of the operand stack and leaves its result there
        *top = sp;
#if defined(CHIPSHARP_VM_ABI_TABLES)
        sp = chipsharp_vm_natives[chipsharp_vm_u16(chipsharp_vm_externals + (vm_u32)callee * CHIPSHARP_BC_EXTERNAL_ENTRY_SIZE)](sp);
#else
        sp = chipsharp_vm_natives[callee](sp);
#endif
        NEXT;
    }
#endif
#if defined(CHIPSHARP_VM_LIVE)
#define JUMP(offset)                                                                                                   \
    do                                                                                                                 \
    {                                                                                                                  \
        pc += (offset);                                                                                                \
        if ((offset) < 0)                                                                                              \
        {                                                                                                              \
            VM_POLL();                                                                                                 \
        }                                                                                                              \
    } while (0)
#else
#define JUMP(offset) (pc += (offset))
#endif
#if VM_USE(JMP_S8)
    CASE(JMP_S8)
    {
        vm_i8 offset = S8();
        JUMP(offset);
        NEXT;
    }
#endif
#if VM_USE(JMP_S16)
    CASE(JMP_S16)
    {
        vm_i16 offset = S16();
        JUMP(offset);
        NEXT;
    }
#endif
#if VM_USE(BRTRUE_S8)
    CASE(BRTRUE_S8)
    {
        vm_i8 offset = S8();
        if (POP() != 0)
        {
            JUMP(offset);
        }

        NEXT;
    }
#endif
#if VM_USE(BRTRUE_S16)
    CASE(BRTRUE_S16)
    {
        vm_i16 offset = S16();
        if (POP() != 0)
        {
            JUMP(offset);
        }

        NEXT;
    }
#endif
#if VM_USE(BRFALSE_S8)
    CASE(BRFALSE_S8)
    {
        vm_i8 offset = S8();
        if (POP() == 0)
        {
            JUMP(offset);
        }

        NEXT;
    }
#endif
#if VM_USE(BRFALSE_S16)
    CASE(BRFALSE_S16)
    {
        vm_i16 offset = S16();
        if (POP() == 0)
        {
            JUMP(offset);
        }

        NEXT;
    }
#endif
#define BRANCH2(NAME, CONDITION)                                                                                       \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        vm_i8 offset = S8();                                                                                           \
        sp -= 2;                                                                                                       \
        vm_u32 a = sp[0];                                                                                              \
        vm_u32 b = sp[1];                                                                                              \
        if (CONDITION)                                                                                                 \
        {                                                                                                              \
            JUMP(offset);                                                                                              \
        }                                                                                                              \
                                                                                                                       \
        NEXT;                                                                                                          \
    }
#if VM_USE(BEQ_S8)
    BRANCH2(BEQ_S8, a == b)
#endif
#if VM_USE(BNE_S8)
    BRANCH2(BNE_S8, a != b)
#endif
#if VM_USE(BLT_S8)
    BRANCH2(BLT_S8, (vm_i32)a < (vm_i32)b)
#endif
#if VM_USE(BLE_S8)
    BRANCH2(BLE_S8, (vm_i32)a <= (vm_i32)b)
#endif
#if VM_USE(BGT_S8)
    BRANCH2(BGT_S8, (vm_i32)a > (vm_i32)b)
#endif
#if VM_USE(BGE_S8)
    BRANCH2(BGE_S8, (vm_i32)a >= (vm_i32)b)
#endif
#if VM_USE(BLTU_S8)
    BRANCH2(BLTU_S8, a < b)
#endif
#if VM_USE(BLEU_S8)
    BRANCH2(BLEU_S8, a <= b)
#endif
#if VM_USE(BGTU_S8)
    BRANCH2(BGTU_S8, a > b)
#endif
#if VM_USE(BGEU_S8)
    BRANCH2(BGEU_S8, a >= b)
#endif
#if VM_USE(NULLCHK)
    CASE(NULLCHK)
        if (TOPP == 0)
        {
            ChipSharp_Runtime_NullReference();
        }

        NEXT;
#endif
#if CHIPSHARP_VM_HEAP
#if VM_USE(NEWOBJ)
    CASE(NEWOBJ)
        *top = sp;
        SETTOPP(chipsharp_new_object(TOPP));
        NEXT;
#endif
#if VM_USE(NEWARR)
    CASE(NEWARR)
    {
        // the descriptor on top, the length under it
        const vm_u8 *type = POPP();
        vm_i32 length = I32(TOP);
        *top = sp;
        sp--;
        PUSHP(chipsharp_new_array(type, length));
        NEXT;
    }
#endif
#else
#if VM_USE(NEWOBJ)
    CASE(NEWOBJ)
#endif
#if VM_USE(NEWARR)
    CASE(NEWARR)
#endif
#if VM_USE(NEWOBJ) || VM_USE(NEWARR)
        goto bad;
#endif
#endif

    // ---- constants and addresses
#define CONSTANT(NAME, VALUE)                                                                                          \
    CASE(NAME)                                                                                                         \
        PUSH((vm_u32)(VALUE));                                                                                         \
        NEXT;
#if VM_USE(LDC_I32_M1)
    CONSTANT(LDC_I32_M1, 0xFFFFFFFFul)
#endif
#if VM_USE(LDC_I32_0)
    CONSTANT(LDC_I32_0, 0)
#endif
#if VM_USE(LDC_I32_1)
    CONSTANT(LDC_I32_1, 1)
#endif
#if VM_USE(LDC_I32_2)
    CONSTANT(LDC_I32_2, 2)
#endif
#if VM_USE(LDC_I32_3)
    CONSTANT(LDC_I32_3, 3)
#endif
#if VM_USE(LDC_I32_4)
    CONSTANT(LDC_I32_4, 4)
#endif
#if VM_USE(LDC_I32_5)
    CONSTANT(LDC_I32_5, 5)
#endif
#if VM_USE(LDC_I32_6)
    CONSTANT(LDC_I32_6, 6)
#endif
#if VM_USE(LDC_I32_7)
    CONSTANT(LDC_I32_7, 7)
#endif
#if VM_USE(LDC_I32_8)
    CONSTANT(LDC_I32_8, 8)
#endif
#if VM_USE(LDC_I32_S8)
    CASE(LDC_I32_S8)
        PUSH((vm_u32)(vm_i32)S8());
        NEXT;
#endif
#if VM_USE(LDC_I32_S16)
    CASE(LDC_I32_S16)
        PUSH((vm_u32)(vm_i32)S16());
        NEXT;
#endif
#if VM_USE(LDC_I32) || VM_USE(LDC_F32)
#if VM_USE(LDC_I32)
    CASE(LDC_I32)
#endif
#if VM_USE(LDC_F32)
    CASE(LDC_F32)
#endif
        PUSH(U32());
        NEXT;
#endif
#if VM_USE(LDC_I64_S8)
    CASE(LDC_I64_S8)
        PUSH64((vm_u64)(vm_i64)S8());
        NEXT;
#endif
#if VM_USE(LDC_I64_S32)
    CASE(LDC_I64_S32)
    {
        vm_i32 value = (vm_i32)U32();
        PUSH64((vm_u64)(vm_i64)value);
        NEXT;
    }
#endif
#if VM_USE(LDC_I64) || VM_USE(LDC_F64)
#if VM_USE(LDC_I64)
    CASE(LDC_I64)
#endif
#if VM_USE(LDC_F64)
    CASE(LDC_F64)
#endif
    {
        vm_u64 low = U32();
        vm_u64 high = U32();
        PUSH64(low | (high << 32));
        NEXT;
    }
#endif
#if VM_USE(LDK64) || VM_USE(LDK64_W)
#if VM_USE(LDK64)
    CASE(LDK64)
        callee = U8();
        goto load_pool;
#endif
#if VM_USE(LDK64_W)
    CASE(LDK64_W)
        callee = U16();
        goto load_pool;
#endif
    load_pool:
    {
        // 8 bytes in the chip's byte order: as two cells hold them
        VM_IMAGE vm_u8 *from = chipsharp_vm_pool + (vm_u32)callee * CHIPSHARP_BC_POOL_ENTRY_SIZE;
        vm_u8 *to = (vm_u8 *)sp;
        for (vm_u8 i = 0; i < 8; i++)
        {
            to[i] = from[i];
        }

        sp += 2;
        NEXT;
    }
#endif
#if VM_USE(LDNULL)
    CASE(LDNULL)
        PUSHP(0);
        NEXT;
#endif
#if VM_USE(ZERON) || VM_USE(ZERON_W)
#if VM_USE(ZERON)
    CASE(ZERON)
        callee = U8();
        goto zero_cells;
#endif
#if VM_USE(ZERON_W)
    CASE(ZERON_W)
        callee = U16();
        goto zero_cells;
#endif
    zero_cells:
        while (callee-- > 0)
        {
            PUSH(0);
        }

        NEXT;
#endif
#if VM_USE(LD_FN)
    CASE(LD_FN)
        PUSHP((const void *)VM_FUNCTION_WORD(U16()));
        NEXT;
#endif
#if VM_USE(LD_SYM)
    CASE(LD_SYM)
    {
        vm_u8 symbol = U8();
#if defined(CHIPSHARP_VM_ABI_TABLES)
        PUSHP(chipsharp_vm_symbols[chipsharp_vm_u16(chipsharp_vm_data_symbols + 2u * symbol)]);
#else
        PUSHP(chipsharp_vm_symbols[symbol]);
#endif
        NEXT;
    }
#endif
#if VM_USE(ADDR_K)
    CASE(ADDR_K)
        PUSHP(chipsharp_vm_constant(U16()));
        NEXT;
#endif
#if VM_USE(ADDR_K_W)
    CASE(ADDR_K_W)
        PUSHP(chipsharp_vm_constant(U32()));
        NEXT;
#endif
#if VM_USE(ADDR_G)
    CASE(ADDR_G)
        PUSHP(VM_STATICS + U16());
        NEXT;
#endif
#if VM_USE(ADDR_G_W)
    CASE(ADDR_G_W)
        PUSHP(VM_STATICS + U32());
        NEXT;
#endif
#if VM_USE(ADDR_L)
    CASE(ADDR_L)
        PUSHP(fp + U8());
        NEXT;
#endif
#if VM_USE(ADDR_L_W)
    CASE(ADDR_L_W)
        PUSHP(fp + U16());
        NEXT;
#endif

    // ---- locals and statics
#define LOCAL_LOAD(NAME, INDEX)                                                                                        \
    CASE(NAME)                                                                                                         \
        PUSH(fp[INDEX]);                                                                                               \
        NEXT;
#define LOCAL_STORE(NAME, INDEX)                                                                                       \
    CASE(NAME)                                                                                                         \
        fp[INDEX] = POP();                                                                                             \
        NEXT;
#if VM_USE(LD_L_0)
    LOCAL_LOAD(LD_L_0, 0)
#endif
#if VM_USE(LD_L_1)
    LOCAL_LOAD(LD_L_1, 1)
#endif
#if VM_USE(LD_L_2)
    LOCAL_LOAD(LD_L_2, 2)
#endif
#if VM_USE(LD_L_3)
    LOCAL_LOAD(LD_L_3, 3)
#endif
#if VM_USE(LD_L_4)
    LOCAL_LOAD(LD_L_4, 4)
#endif
#if VM_USE(LD_L_5)
    LOCAL_LOAD(LD_L_5, 5)
#endif
#if VM_USE(LD_L_6)
    LOCAL_LOAD(LD_L_6, 6)
#endif
#if VM_USE(LD_L_7)
    LOCAL_LOAD(LD_L_7, 7)
#endif
#if VM_USE(ST_L_0)
    LOCAL_STORE(ST_L_0, 0)
#endif
#if VM_USE(ST_L_1)
    LOCAL_STORE(ST_L_1, 1)
#endif
#if VM_USE(ST_L_2)
    LOCAL_STORE(ST_L_2, 2)
#endif
#if VM_USE(ST_L_3)
    LOCAL_STORE(ST_L_3, 3)
#endif
#if VM_USE(ST_L_4)
    LOCAL_STORE(ST_L_4, 4)
#endif
#if VM_USE(ST_L_5)
    LOCAL_STORE(ST_L_5, 5)
#endif
#if VM_USE(ST_L_6)
    LOCAL_STORE(ST_L_6, 6)
#endif
#if VM_USE(ST_L_7)
    LOCAL_STORE(ST_L_7, 7)
#endif
#if VM_USE(LD_L)
    LOCAL_LOAD(LD_L, U8())
#endif
#if VM_USE(LD_L_W)
    LOCAL_LOAD(LD_L_W, U16())
#endif
#if VM_USE(ST_L)
    CASE(ST_L)
    {
        vm_u8 index = U8();
        fp[index] = POP();
        NEXT;
    }
#endif
#if VM_USE(ST_L_W)
    CASE(ST_L_W)
    {
        vm_u16 index = U16();
        fp[index] = POP();
        NEXT;
    }
#endif
#if VM_USE(LD_LL)
    CASE(LD_LL)
    {
        vm_cell *from = fp + U8();
        sp[0] = from[0];
        sp[1] = from[1];
        sp += 2;
        NEXT;
    }
#endif
#if VM_USE(LD_LL_W)
    CASE(LD_LL_W)
    {
        vm_cell *from = fp + U16();
        sp[0] = from[0];
        sp[1] = from[1];
        sp += 2;
        NEXT;
    }
#endif
#if VM_USE(ST_LL)
    CASE(ST_LL)
    {
        vm_cell *to = fp + U8();
        sp -= 2;
        to[0] = sp[0];
        to[1] = sp[1];
        NEXT;
    }
#endif
#if VM_USE(ST_LL_W)
    CASE(ST_LL_W)
    {
        vm_cell *to = fp + U16();
        sp -= 2;
        to[0] = sp[0];
        to[1] = sp[1];
        NEXT;
    }
#endif
#if VM_USE(INC_L)
    CASE(INC_L)
    {
        vm_u8 index = U8();
        vm_i32 add = S8();
        fp[index] += (vm_u32)add;
        NEXT;
    }
#endif
#if VM_USE(LD_LN)
    CASE(LD_LN)
    {
        vm_cell *from = fp + U8();
        vm_u8 cells = U8();
        for (vm_u8 i = 0; i < cells; i++)
        {
            sp[i] = from[i];
        }

        sp += cells;
        NEXT;
    }
#endif
#if VM_USE(ST_LN)
    CASE(ST_LN)
    {
        vm_cell *to = fp + U8();
        vm_u8 cells = U8();
        sp -= cells;
        for (vm_u8 i = 0; i < cells; i++)
        {
            to[i] = sp[i];
        }

        NEXT;
    }
#endif
    // ---- an array value (TIR's ChipSharp.Array: its data pointer, then its i32 length, as memory holds them: two cells
    // with 4-byte pointers, four with 8-byte ones, the length at byte 8)
#define VM_ARRAY_CELLS (VM_POINTER_BYTES == 8 ? 4 : 2)
#define VM_ARRAY_LENGTH (VM_POINTER_BYTES == 8 ? 2 : 1)
#if VM_USE(CHECK_INDEX) || VM_USE(CHECK_INDEX_OR_NULL)
#if VM_USE(CHECK_INDEX)
    CASE(CHECK_INDEX)
        callee = 0;
        goto check_index;
#endif
#if VM_USE(CHECK_INDEX_OR_NULL)
    CASE(CHECK_INDEX_OR_NULL)
        callee = 1;
        goto check_index;
#endif
    check_index:
    {
        // an index outside the array: .NET's IndexOutOfRangeException, or, for an array that is null (its data pointer
        // 0), its NullReferenceException
        vm_u32 index = POP();
        sp -= VM_ARRAY_CELLS;
        if (index >= sp[VM_ARRAY_LENGTH])
        {
            if (callee && vm_pointer(sp) == 0)
            {
                ChipSharp_Runtime_NullReference();
            }

            ChipSharp_Runtime_IndexOutOfRange();
        }

        NEXT;
    }
#endif
#if VM_USE(LENGTH_OR_NULL)
    CASE(LENGTH_OR_NULL)
    {
        sp -= VM_ARRAY_CELLS;
        if (vm_pointer(sp) == 0)
        {
            ChipSharp_Runtime_NullReference();
        }

        vm_cell length = sp[VM_ARRAY_LENGTH];
        PUSH(length);
        NEXT;
    }
#endif
#if VM_USE(LD_G_I32)
    CASE(LD_G_I32)
        PUSH(*(vm_u32 *)(VM_STATICS + U16()));
        NEXT;
#endif
#if VM_USE(ST_G_I32)
    CASE(ST_G_I32)
    {
        vm_u16 offset = U16();
        *(vm_u32 *)(VM_STATICS + offset) = POP();
        NEXT;
    }
#endif

    // ---- memory: each load and store once, at its own width, in order (hardware registers work)
#define LOAD(NAME, TYPE, CELL)                                                                                         \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        TYPE value = VM_LOAD(TYPE, POPP());                                                                            \
        PUSH(CELL);                                                                                                    \
        NEXT;                                                                                                          \
    }
#if VM_USE(LD_I8)
    LOAD(LD_I8, vm_i8, (vm_u32)(vm_i32)value)
#endif
#if VM_USE(LD_U8)
    LOAD(LD_U8, vm_u8, (vm_u32)value)
#endif
#if VM_USE(LD_I16)
    LOAD(LD_I16, vm_i16, (vm_u32)(vm_i32)value)
#endif
#if VM_USE(LD_U16)
    LOAD(LD_U16, vm_u16, (vm_u32)value)
#endif
#if VM_USE(LD_I32)
    LOAD(LD_I32, vm_u32, value)
#endif
#if VM_USE(LD_I64)
    CASE(LD_I64)
    {
        vm_u64 value = VM_LOAD(vm_u64, POPP());
        PUSH64(value);
        NEXT;
    }
#endif
#if VM_USE(LD_P)
    CASE(LD_P)
    {
        vm_u8 *value = VM_LOAD(vm_bytes, POPP());
        PUSHP(value);
        NEXT;
    }
#endif
#if VM_USE(LD_AGG) || VM_USE(LD_AGG_W)
#if VM_USE(LD_AGG)
    CASE(LD_AGG)
        callee = U8();
        goto load_aggregate;
#endif
#if VM_USE(LD_AGG_W)
    CASE(LD_AGG_W)
        callee = U16();
        goto load_aggregate;
#endif
    load_aggregate:
    {
        // the bytes, in as many cells as hold them, the rest of the last zero
        const vm_u8 *from = POPP();
        vm_u16 cells = (vm_u16)((callee + 3u) / 4u);
        sp[cells - 1] = 0;
        VM_READ_BYTES(sp, from, callee);
        sp += cells;
        NEXT;
    }
#endif
#define LOAD_BYTES(NAME, COUNT, PUSHES)                                                                                \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        const vm_u8 *from = POPP();                                                                                    \
        vm_8_bytes v;                                                                                                  \
        v.bits = 0;                                                                                                    \
        VM_READ_BYTES(&v, from, (COUNT));                                                                              \
                                                                                                                       \
        PUSHES;                                                                                                        \
        NEXT;                                                                                                          \
    }
#if VM_USE(LDU_I16)
    LOAD_BYTES(LDU_I16, 2, { vm_u16 h; ((vm_u8 *)&h)[0] = ((vm_u8 *)&v)[0]; ((vm_u8 *)&h)[1] = ((vm_u8 *)&v)[1];
        PUSH((vm_u32)(vm_i32)(vm_i16)h); })
#endif
#if VM_USE(LDU_I32)
    LOAD_BYTES(LDU_I32, 4, PUSH(v.halves[0]))
#endif
#if VM_USE(LDU_I64)
    LOAD_BYTES(LDU_I64, 8, { sp[0] = v.halves[0]; sp[1] = v.halves[1]; sp += 2; })
#endif
#if VM_USE(LDU_P)
    LOAD_BYTES(LDU_P, VM_POINTER_BYTES, { vm_u8 *p; vm_u8 *b = (vm_u8 *)&p; for (vm_u8 k = 0; k < VM_POINTER_BYTES; k++) b[k] = ((vm_u8 *)&v)[k];
        PUSHP(p); })
#endif
#define STORE(NAME, TYPE)                                                                                              \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        vm_cell value = POP();                                                                                         \
        *(volatile TYPE *)POPP() = (TYPE)value;                                                                        \
        NEXT;                                                                                                          \
    }
#if VM_USE(ST_I8)
    STORE(ST_I8, vm_u8)
#endif
#if VM_USE(ST_I16)
    STORE(ST_I16, vm_u16)
#endif
#if VM_USE(ST_I32)
    STORE(ST_I32, vm_u32)
#endif
#if VM_USE(ST_I64)
    CASE(ST_I64)
    {
        vm_u64 value = POP64();
        *(volatile vm_u64 *)POPP() = value;
        NEXT;
    }
#endif
#if VM_USE(ST_P)
    CASE(ST_P)
    {
        vm_u8 *value = POPP();
        *(vm_u8 *volatile *)POPP() = value;
        NEXT;
    }
#endif
#if VM_USE(STU_I16) || (VM_POINTER_BYTES == 2 && VM_USE(STU_P))
#if VM_USE(STU_I16)
    CASE(STU_I16)
#endif
#if VM_POINTER_BYTES == 2 && VM_USE(STU_P)
    CASE(STU_P)
#endif
    {
        // the low 2 bytes of the cell, as memory holds a 16-bit value, at any address
        vm_u16 value = (vm_u16)POP();
        vm_u8 *to = POPP();
        to[0] = ((const vm_u8 *)&value)[0];
        to[1] = ((const vm_u8 *)&value)[1];
        NEXT;
    }
#endif
#if VM_USE(ST_AGG) || VM_USE(ST_AGG_W) || VM_USE(STU_I32) || VM_USE(STU_I64) || (VM_POINTER_BYTES != 2 && VM_USE(STU_P))
#if VM_USE(ST_AGG)
    CASE(ST_AGG)
        callee = U8();
        goto store_bytes;
#endif
#if VM_USE(ST_AGG_W)
    CASE(ST_AGG_W)
        callee = U16();
        goto store_bytes;
#endif
#if VM_USE(STU_I32)
    CASE(STU_I32)
        callee = 4;
        goto store_bytes;
#endif
#if VM_USE(STU_I64)
    CASE(STU_I64)
        callee = 8;
        goto store_bytes;
#endif
#if VM_POINTER_BYTES != 2 && VM_USE(STU_P)
    CASE(STU_P)
        callee = VM_POINTER_BYTES;
        goto store_bytes;
#endif
    store_bytes:
    {
        // callee bytes, as memory holds them in the cells on top, and the address under them
        vm_u16 cells = (vm_u16)((callee + 3u) / 4u);
        sp -= cells;
        const vm_u8 *from = (const vm_u8 *)sp;
        vm_u8 *to = POPP();
        for (vm_u16 i = 0; i < callee; i++)
        {
            to[i] = from[i];
        }

        NEXT;
    }
#endif
    // the reversed stores: the address on top, the value under it (TIR computes a store's address after its value)
#define STORE_REVERSED(NAME, TYPE)                                                                                     \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        vm_u8 *address = POPP();                                                                                       \
        *(volatile TYPE *)address = (TYPE)POP();                                                                       \
        NEXT;                                                                                                          \
    }
#if VM_USE(STR_I8)
    STORE_REVERSED(STR_I8, vm_u8)
#endif
#if VM_USE(STR_I16)
    STORE_REVERSED(STR_I16, vm_u16)
#endif
#if VM_USE(STR_I32)
    STORE_REVERSED(STR_I32, vm_u32)
#endif
#if VM_USE(STR_I64)
    CASE(STR_I64)
    {
        vm_u8 *address = POPP();
        *(volatile vm_u64 *)address = POP64();
        NEXT;
    }
#endif
#if VM_USE(STR_P)
    CASE(STR_P)
    {
        vm_u8 *address = POPP();
        *(vm_u8 *volatile *)address = POPP();
        NEXT;
    }
#endif
#if VM_USE(STR_AGG) || VM_USE(STR_AGG_W)
#if VM_USE(STR_AGG)
    CASE(STR_AGG)
        callee = U8();
        goto store_reversed_bytes;
#endif
#if VM_USE(STR_AGG_W)
    CASE(STR_AGG_W)
        callee = U16();
        goto store_reversed_bytes;
#endif
    store_reversed_bytes:
    {
        vm_u8 *to = POPP();
        vm_u16 cells = (vm_u16)((callee + 3u) / 4u);
        sp -= cells;
        const vm_u8 *from = (const vm_u8 *)sp;
        for (vm_u16 i = 0; i < callee; i++)
        {
            to[i] = from[i];
        }

        NEXT;
    }
#endif
#if VM_USE(STR_F_I32)
    CASE(STR_F_I32)
    {
        vm_u8 offset = U8();
        vm_u8 *address = POPP();
        *(volatile vm_u32 *)(address + offset) = POP();
        NEXT;
    }
#endif
#if VM_USE(STR_F_P)
    CASE(STR_F_P)
    {
        vm_u8 offset = U8();
        vm_u8 *address = POPP();
        *(vm_u8 *volatile *)(address + offset) = POPP();
        NEXT;
    }
#endif
#if VM_USE(ADDR_OFF)
    CASE(ADDR_OFF)
    {
        vm_u8 offset = U8();
        SETTOPP(TOPP + offset);
        NEXT;
    }
#endif
#if VM_USE(ADDR_OFF_W)
    CASE(ADDR_OFF_W)
    {
        vm_u16 offset = U16();
        SETTOPP(TOPP + offset);
        NEXT;
    }
#endif
#if VM_USE(ADDR_SUB)
    CASE(ADDR_SUB)
    {
        vm_u8 offset = U8();
        SETTOPP(TOPP - offset);
        NEXT;
    }
#endif
#if VM_USE(ADDR_IDX) || VM_USE(ADDR_IDX_W)
#if VM_USE(ADDR_IDX)
    CASE(ADDR_IDX)
        callee = U8();
        goto index_address;
#endif
#if VM_USE(ADDR_IDX_W)
    CASE(ADDR_IDX_W)
        callee = U16();
        goto index_address;
#endif
    index_address:
    {
        vm_i32 index = I32(POP());
        SETTOPP(TOPP + (vm_uptr)((vm_i32)index * (vm_i32)callee));
        NEXT;
    }
#endif
#if VM_USE(LD_F_I32)
    CASE(LD_F_I32)
    {
        vm_u8 offset = U8();
        vm_u32 value = VM_LOAD(vm_u32, POPP() + offset);
        PUSH(value);
        NEXT;
    }
#endif
#if VM_USE(LD_F_P)
    CASE(LD_F_P)
    {
        vm_u8 offset = U8();
        vm_u8 *value = VM_LOAD(vm_bytes, POPP() + offset);
        PUSHP(value);
        NEXT;
    }
#endif

    // ---- i32 arithmetic: unsigned, so it wraps around as C#'s unchecked arithmetic does
#define BINARY32(NAME, EXPRESSION)                                                                                     \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        vm_u32 b = POP();                                                                                              \
        vm_u32 a = TOP;                                                                                                \
        TOP = (vm_u32)(EXPRESSION);                                                                                    \
        NEXT;                                                                                                          \
    }
#if VM_USE(ADD_I32)
    BINARY32(ADD_I32, a + b)
#endif
#if VM_USE(SUB_I32)
    BINARY32(SUB_I32, a - b)
#endif
#if VM_USE(MUL_I32)
    BINARY32(MUL_I32, a * b)
#endif
#if VM_USE(DIV_I32) || VM_USE(REM_I32)
#if VM_USE(DIV_I32)
    CASE(DIV_I32)
        callee = 0;
        goto divide32;
#endif
#if VM_USE(REM_I32)
    CASE(REM_I32)
        callee = 1;
        goto divide32;
#endif
    divide32:
    {
        vm_i32 b = I32(POP());
        vm_i32 a = I32(TOP);
        if (b == 0)
        {
            ChipSharp_Runtime_DivideByZero();
        }

        if (b == -1 && a == (vm_i32)0x80000000ul)
        {
            ChipSharp_Runtime_Overflow();
        }

        TOP = (vm_u32)(callee ? a % b : a / b);
        NEXT;
    }
#endif
#if VM_USE(DIVU_I32) || VM_USE(REMU_I32)
#if VM_USE(DIVU_I32)
    CASE(DIVU_I32)
        callee = 0;
        goto divide32u;
#endif
#if VM_USE(REMU_I32)
    CASE(REMU_I32)
        callee = 1;
        goto divide32u;
#endif
    divide32u:
    {
        vm_u32 b = POP();
        if (b == 0)
        {
            ChipSharp_Runtime_DivideByZero();
        }

        TOP = callee ? TOP % b : TOP / b;
        NEXT;
    }
#endif
#if VM_USE(AND_I32)
    BINARY32(AND_I32, a & b)
#endif
#if VM_USE(OR_I32)
    BINARY32(OR_I32, a | b)
#endif
#if VM_USE(XOR_I32)
    BINARY32(XOR_I32, a ^ b)
#endif
#if VM_USE(SHL_I32)
    BINARY32(SHL_I32, a << (b & 31u))
#endif
#if VM_USE(SHR_I32)
    BINARY32(SHR_I32, (vm_u32)((vm_i32)a >> (b & 31u)))
#endif
#if VM_USE(SHRU_I32)
    BINARY32(SHRU_I32, a >> (b & 31u))
#endif
#if VM_USE(ADD_I32_S8)
    CASE(ADD_I32_S8)
    {
        vm_i32 add = S8();
        TOP += (vm_u32)add;
        NEXT;
    }
#endif
#if VM_USE(EQZ_I32)
    CASE(EQZ_I32)
        TOP = TOP == 0;
        NEXT;
#endif

    // ---- i64
#define BINARY64(NAME, EXPRESSION)                                                                                     \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        vm_u64 b = POP64();                                                                                            \
        vm_u64 a = vm_get64(sp - 2);                                                                                   \
        vm_set64(sp - 2, (EXPRESSION));                                                                                \
        NEXT;                                                                                                          \
    }
#if VM_USE(ADD_I64)
    BINARY64(ADD_I64, a + b)
#endif
#if VM_USE(SUB_I64)
    BINARY64(SUB_I64, a - b)
#endif
#if VM_USE(MUL_I64)
    BINARY64(MUL_I64, a * b)
#endif
#if VM_USE(DIV_I64) || VM_USE(REM_I64)
#if VM_USE(DIV_I64)
    CASE(DIV_I64)
        callee = 0;
        goto divide64;
#endif
#if VM_USE(REM_I64)
    CASE(REM_I64)
        callee = 1;
        goto divide64;
#endif
    divide64:
    {
        vm_i64 b = (vm_i64)POP64();
        vm_i64 a = (vm_i64)vm_get64(sp - 2);
        if (b == 0)
        {
            ChipSharp_Runtime_DivideByZero();
        }

        if (b == -1 && (vm_u64)a == (vm_u64)1 << 63)
        {
            ChipSharp_Runtime_Overflow();
        }

        vm_set64(sp - 2, (vm_u64)(callee ? a % b : a / b));
        NEXT;
    }
#endif
#if VM_USE(DIVU_I64) || VM_USE(REMU_I64)
#if VM_USE(DIVU_I64)
    CASE(DIVU_I64)
        callee = 0;
        goto divide64u;
#endif
#if VM_USE(REMU_I64)
    CASE(REMU_I64)
        callee = 1;
        goto divide64u;
#endif
    divide64u:
    {
        vm_u64 b = POP64();
        vm_u64 a = vm_get64(sp - 2);
        if (b == 0)
        {
            ChipSharp_Runtime_DivideByZero();
        }

        vm_set64(sp - 2, callee ? a % b : a / b);
        NEXT;
    }
#endif
#if VM_USE(AND_I64)
    BINARY64(AND_I64, a & b)
#endif
#if VM_USE(OR_I64)
    BINARY64(OR_I64, a | b)
#endif
#if VM_USE(XOR_I64)
    BINARY64(XOR_I64, a ^ b)
#endif
#if VM_USE(SHL_I64)
    BINARY64(SHL_I64, a << (b & 63u))
#endif
#if VM_USE(SHR_I64)
    BINARY64(SHR_I64, (vm_u64)((vm_i64)a >> (b & 63u)))
#endif
#if VM_USE(SHRU_I64)
    BINARY64(SHRU_I64, a >> (b & 63u))
#endif

    // ---- floats: IEEE 754, each operation rounded once
#define BINARYF32(NAME, EXPRESSION)                                                                                    \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        float b = vm_f32(POP());                                                                                       \
        float a = vm_f32(TOP);                                                                                         \
        TOP = vm_f32_cell(EXPRESSION);                                                                                 \
        NEXT;                                                                                                          \
    }
#if VM_USE(ADD_F32)
    BINARYF32(ADD_F32, a + b)
#endif
#if VM_USE(SUB_F32)
    BINARYF32(SUB_F32, a - b)
#endif
#if VM_USE(MUL_F32)
    BINARYF32(MUL_F32, a * b)
#endif
#if VM_USE(DIV_F32)
    BINARYF32(DIV_F32, a / b)
#endif
#if VM_USE(REM_F32)
    BINARYF32(REM_F32, fmodf(a, b))
#endif
#if VM_DOUBLE64
#define BINARYF64(NAME, EXPRESSION)                                                                                    \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        sp -= 2;                                                                                                       \
        double b = vm_f64(sp);                                                                                         \
        double a = vm_f64(sp - 2);                                                                                     \
        vm_set_f64(sp - 2, (EXPRESSION));                                                                              \
        NEXT;                                                                                                          \
    }
#if VM_USE(ADD_F64)
    BINARYF64(ADD_F64, a + b)
#endif
#if VM_USE(SUB_F64)
    BINARYF64(SUB_F64, a - b)
#endif
#if VM_USE(MUL_F64)
    BINARYF64(MUL_F64, a * b)
#endif
#if VM_USE(DIV_F64)
    BINARYF64(DIV_F64, a / b)
#endif
#if VM_DOUBLE64 && VM_USE(REM_F64)
    BINARYF64(REM_F64, fmod(a, b))
#endif
#endif

    // ---- comparisons: a bool, 0 or 1
#define COMPARE32(NAME, CONDITION)                                                                                     \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        vm_u32 b = POP();                                                                                              \
        vm_u32 a = TOP;                                                                                                \
        TOP = (CONDITION) ? 1u : 0u;                                                                                   \
        NEXT;                                                                                                          \
    }
#if VM_USE(EQ_I32)
    COMPARE32(EQ_I32, a == b)
#endif
#if VM_USE(NE_I32)
    COMPARE32(NE_I32, a != b)
#endif
#if VM_USE(LT_I32)
    COMPARE32(LT_I32, (vm_i32)a < (vm_i32)b)
#endif
#if VM_USE(LE_I32)
    COMPARE32(LE_I32, (vm_i32)a <= (vm_i32)b)
#endif
#if VM_USE(GT_I32)
    COMPARE32(GT_I32, (vm_i32)a > (vm_i32)b)
#endif
#if VM_USE(GE_I32)
    COMPARE32(GE_I32, (vm_i32)a >= (vm_i32)b)
#endif
#if VM_USE(LTU_I32)
    COMPARE32(LTU_I32, a < b)
#endif
#if VM_USE(LEU_I32)
    COMPARE32(LEU_I32, a <= b)
#endif
#if VM_USE(GTU_I32)
    COMPARE32(GTU_I32, a > b)
#endif
#if VM_USE(GEU_I32)
    COMPARE32(GEU_I32, a >= b)
#endif
#define COMPARE64(NAME, CONDITION)                                                                                     \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        vm_u64 b = POP64();                                                                                            \
        vm_u64 a = POP64();                                                                                            \
        PUSH((CONDITION) ? 1u : 0u);                                                                                   \
        NEXT;                                                                                                          \
    }
#if VM_USE(EQ_I64)
    COMPARE64(EQ_I64, a == b)
#endif
#if VM_USE(NE_I64)
    COMPARE64(NE_I64, a != b)
#endif
#if VM_USE(LT_I64)
    COMPARE64(LT_I64, (vm_i64)a < (vm_i64)b)
#endif
#if VM_USE(LE_I64)
    COMPARE64(LE_I64, (vm_i64)a <= (vm_i64)b)
#endif
#if VM_USE(GT_I64)
    COMPARE64(GT_I64, (vm_i64)a > (vm_i64)b)
#endif
#if VM_USE(GE_I64)
    COMPARE64(GE_I64, (vm_i64)a >= (vm_i64)b)
#endif
#if VM_USE(LTU_I64)
    COMPARE64(LTU_I64, a < b)
#endif
#if VM_USE(LEU_I64)
    COMPARE64(LEU_I64, a <= b)
#endif
#if VM_USE(GTU_I64)
    COMPARE64(GTU_I64, a > b)
#endif
#if VM_USE(GEU_I64)
    COMPARE64(GEU_I64, a >= b)
#endif
#define COMPAREF32(NAME, CONDITION)                                                                                    \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        float b = vm_f32(POP());                                                                                       \
        float a = vm_f32(TOP);                                                                                         \
        TOP = (CONDITION) ? 1u : 0u;                                                                                   \
        NEXT;                                                                                                          \
    }
#if VM_USE(EQ_F32)
    COMPAREF32(EQ_F32, a == b)
#endif
#if VM_USE(NE_F32)
    COMPAREF32(NE_F32, !(a == b))
#endif
#if VM_USE(LT_F32)
    COMPAREF32(LT_F32, a < b)
#endif
#if VM_USE(LE_F32)
    COMPAREF32(LE_F32, a <= b)
#endif
#if VM_USE(GT_F32)
    COMPAREF32(GT_F32, a > b)
#endif
#if VM_USE(GE_F32)
    COMPAREF32(GE_F32, a >= b)
#endif
#if VM_DOUBLE64
#define COMPAREF64(NAME, CONDITION)                                                                                    \
    CASE(NAME)                                                                                                         \
    {                                                                                                                  \
        sp -= 4;                                                                                                       \
        double a = vm_f64(sp);                                                                                         \
        double b = vm_f64(sp + 2);                                                                                     \
        PUSH((CONDITION) ? 1u : 0u);                                                                                   \
        NEXT;                                                                                                          \
    }
#if VM_USE(EQ_F64)
    COMPAREF64(EQ_F64, a == b)
#endif
#if VM_USE(NE_F64)
    COMPAREF64(NE_F64, !(a == b))
#endif
#if VM_USE(LT_F64)
    COMPAREF64(LT_F64, a < b)
#endif
#if VM_USE(LE_F64)
    COMPAREF64(LE_F64, a <= b)
#endif
#if VM_USE(GT_F64)
    COMPAREF64(GT_F64, a > b)
#endif
#if VM_USE(GE_F64)
    COMPAREF64(GE_F64, a >= b)
#endif
#endif

    // ---- conversions
#if VM_USE(SEXT8)
    CASE(SEXT8)
        TOP = (vm_u32)(vm_i32)(vm_i8)TOP;
        NEXT;
#endif
#if VM_USE(SEXT16)
    CASE(SEXT16)
        TOP = (vm_u32)(vm_i32)(vm_i16)TOP;
        NEXT;
#endif
#if VM_USE(ZEXT8)
    CASE(ZEXT8)
        TOP = (vm_u8)TOP;
        NEXT;
#endif
#if VM_USE(ZEXT16)
    CASE(ZEXT16)
        TOP = (vm_u16)TOP;
        NEXT;
#endif
#if VM_USE(I2L)
    CASE(I2L)
    {
        vm_i32 a = I32(POP());
        PUSH64((vm_u64)(vm_i64)a);
        NEXT;
    }
#endif
#if VM_USE(U2L)
    CASE(U2L)
    {
        vm_u32 a = POP();
        PUSH64((vm_u64)a);
        NEXT;
    }
#endif
#if VM_USE(L2I)
    CASE(L2I)
    {
        vm_u64 a = POP64();
        PUSH((vm_u32)a);
        NEXT;
    }
#endif
#if VM_USE(I2F)
    CASE(I2F)
        TOP = vm_f32_cell((float)I32(TOP));
        NEXT;
#endif
#if VM_USE(U2F)
    CASE(U2F)
        TOP = vm_f32_cell((float)TOP);
        NEXT;
#endif
#if VM_USE(L2F)
    CASE(L2F)
    {
        vm_i64 a = (vm_i64)POP64();
        PUSH(vm_f32_cell((float)a));
        NEXT;
    }
#endif
#if VM_USE(UL2F)
    CASE(UL2F)
    {
        vm_u64 a = POP64();
        PUSH(vm_f32_cell((float)a));
        NEXT;
    }
#endif
#if VM_DOUBLE64
#if VM_USE(I2D)
    CASE(I2D)
    {
        vm_i32 a = I32(POP());
        vm_set_f64(sp, (double)a);
        sp += 2;
        NEXT;
    }
#endif
#if VM_USE(U2D)
    CASE(U2D)
    {
        vm_u32 a = POP();
        vm_set_f64(sp, (double)a);
        sp += 2;
        NEXT;
    }
#endif
#if VM_USE(L2D)
    CASE(L2D)
        vm_set_f64(sp - 2, (double)(vm_i64)vm_get64(sp - 2));
        NEXT;
#endif
#if VM_USE(UL2D)
    CASE(UL2D)
        vm_set_f64(sp - 2, (double)vm_get64(sp - 2));
        NEXT;
#endif
#if VM_USE(D2I)
    CASE(D2I)
    {
        vm_u32 value = (vm_u32)chipsharp_vm_float_to_integer(vm_f64(sp - 2), 32, 0);
        sp -= 2;
        PUSH(value);
    }
        NEXT;
#endif
#if VM_USE(D2U)
    CASE(D2U)
    {
        vm_u32 value = (vm_u32)chipsharp_vm_float_to_integer(vm_f64(sp - 2), 32, 1);
        sp -= 2;
        PUSH(value);
    }
        NEXT;
#endif
#if VM_USE(D2L)
    CASE(D2L)
        vm_set64(sp - 2, chipsharp_vm_float_to_integer(vm_f64(sp - 2), 64, 0));
        NEXT;
#endif
#if VM_USE(D2UL)
    CASE(D2UL)
        vm_set64(sp - 2, chipsharp_vm_float_to_integer(vm_f64(sp - 2), 64, 1));
        NEXT;
#endif
#if VM_USE(F2D)
    CASE(F2D)
    {
        float a = vm_f32(POP());
        vm_set_f64(sp, (double)a);
        sp += 2;
        NEXT;
    }
#endif
#if VM_USE(D2F)
    CASE(D2F)
    {
        sp -= 2;
        double a = vm_f64(sp);
        PUSH(vm_f32_cell((float)a));
        NEXT;
    }
#endif
#endif
#if VM_USE(F2I)
    CASE(F2I)
        TOP = (vm_u32)chipsharp_vm_float_to_integer(vm_f32(TOP), 32, 0);
        NEXT;
#endif
#if VM_USE(F2U)
    CASE(F2U)
        TOP = (vm_u32)chipsharp_vm_float_to_integer(vm_f32(TOP), 32, 1);
        NEXT;
#endif
#if VM_USE(F2L)
    CASE(F2L)
    {
        float a = vm_f32(POP());
        PUSH64(chipsharp_vm_float_to_integer(a, 64, 0));
        NEXT;
    }
#endif
#if VM_USE(F2UL)
    CASE(F2UL)
    {
        float a = vm_f32(POP());
        PUSH64(chipsharp_vm_float_to_integer(a, 64, 1));
        NEXT;
    }
#endif
#if VM_USE(SAT_I8)
    CASE(SAT_I8)
    {
        vm_i32 a = I32(TOP);
        TOP = (vm_u32)(a < -128 ? -128 : a > 127 ? 127 : a);
        NEXT;
    }
#endif
#if VM_USE(SAT_U8)
    CASE(SAT_U8)
    {
        vm_i32 a = I32(TOP);
        TOP = (vm_u32)(vm_i32)(vm_i8)(vm_u8)(a < 0 ? 0 : a > 255 ? 255 : a);
        NEXT;
    }
#endif
#if VM_USE(SAT_I16)
    CASE(SAT_I16)
    {
        vm_i32 a = I32(TOP);
        TOP = (vm_u32)(a < -32768 ? -32768 : a > 32767 ? 32767 : a);
        NEXT;
    }
#endif
#if VM_USE(SAT_U16)
    CASE(SAT_U16)
    {
        vm_i32 a = I32(TOP);
        TOP = (vm_u32)(vm_i32)(vm_i16)(vm_u16)(a < 0 ? 0 : a > 65535 ? 65535 : a);
        NEXT;
    }
#endif

#if VM_COMPUTED_GOTO && defined(CHIPSHARP_VM_ALL_OPCODES) && !VM_DOUBLE64
    // a chip whose C has no 64-bit double (SDCC's, an AVR's without -mdouble=64) runs no program that has one
op_ADD_F64:
op_SUB_F64:
op_MUL_F64:
op_DIV_F64:
op_REM_F64:
op_EQ_F64:
op_NE_F64:
op_LT_F64:
op_LE_F64:
op_GT_F64:
op_GE_F64:
op_I2D:
op_U2D:
op_L2D:
op_UL2D:
op_D2I:
op_D2U:
op_D2L:
op_D2UL:
op_F2D:
op_D2F:
    goto bad;
#endif
#if VM_COMPUTED_GOTO
op_bad:
#else
        default:
            goto bad;
        }
    }
#endif
bad:
    VM_FAIL(VM_INVALID "has an instruction or a method this VM does not have.");
}

// ---- The entry points -------------------------------------------------------------------------------------------------

// Loads the image (chipsharp_vm_image) and runs its Main; its result (0 for none). With the live loader, 0 also when
// the loader stopped it (chipsharp_vm_outcome says why).
VM_PRIVATE vm_i32 chipsharp_vm_start(void)
{
    chipsharp_vm_load();
#if CHIPSHARP_VM_HEAP
    chipsharp_scan_more = chipsharp_vm_scan;
#if CHIPSHARP_VM_ROOTS > 0
    chipsharp_heap_initialize(chipsharp_vm_roots, INFO(ROOT_COUNT));
#else
    chipsharp_heap_initialize(0, 0);
#endif
#endif
    vm_cell *base = (vm_cell *)chipsharp_vm_stack;
    chipsharp_vm_top = base;
    vm_u16 entry = chipsharp_vm_u16(chipsharp_vm_image + CHIPSHARP_BC_HEADER_ENTRY);
    vm_cell *result = chipsharp_vm_run(entry, base, base + CHIPSHARP_VM_STACK_CELLS, &chipsharp_vm_top);
    return result == 0 || METHOD_RETURN(METHOD_ENTRY(entry)) == 0 ? 0 : (vm_i32)result[0];
}

#if defined(CHIPSHARP_VM_LIVE)
// The live loader's firmware: the program the loader gives (an upload, else the one built in), run until it ends or
// the loader says stop or run another; then what the host says next.
vm_i32 chipsharp_vm_main(void)
{
    chipsharp_live_start(chipsharp_bytecode_image, chipsharp_bytecode_image_length, CHIPSHARP_VM_LIVE_STAMP);
    for (;;)
    {
        chipsharp_u32 length;
        const chipsharp_u8 *program = chipsharp_live_program(&length);
        if (program != 0)
        {
            chipsharp_vm_interrupt_count = 0;
            chipsharp_vm_image = program;
            chipsharp_vm_image_size = length;
            chipsharp_vm_outcome = CHIPSHARP_LIVE_GO_ON;
            chipsharp_vm_pending = CHIPSHARP_LIVE_GO_ON;
            chipsharp_vm_steps = 1;
            chipsharp_vm_start();
            if (chipsharp_vm_outcome == CHIPSHARP_LIVE_RESTART)
            {
                continue;
            }
        }

        chipsharp_live_wait();
    }
}

// The firmware's ABI: the stable lists' version its tables are indexed by.
chipsharp_u32 chipsharp_live_abi(void)
{
    return CHIPSHARP_BYTECODE_ABI;
}

// The signature the firmware has for the external with ABI index index (the glue's table), or none.
chipsharp_u32 chipsharp_live_signature(chipsharp_u16 index)
{
    return index < CHIPSHARP_ABI_EXTERNAL_COUNT ? chipsharp_vm_signatures[index] : CHIPSHARP_LIVE_NO_EXTERNAL;
}

// Whether this VM has what the image an upload brought needs: its pointers and byte order, its statics, constants
// with addresses and roots within the VM's RAM, a heap if it uses one. (Every opcode is in a firmware for live upload.)
#define VM_REFUSED_CHIP 16ul
#define VM_REFUSED_RAM 17ul
#define VM_REFUSED_HEAP 18ul
chipsharp_u32 chipsharp_live_accepts(chipsharp_u32 length)
{
    chipsharp_u8 header[CHIPSHARP_BC_HEADER_SIZE + 4u * CHIPSHARP_BC_INFO_FIELDS];
    (void)length;
    chipsharp_live_read(0, header, sizeof header);
    vm_u16 flags = chipsharp_vm_u16(header + CHIPSHARP_BC_HEADER_FLAGS);
    vm_u16 pointer = flags & CHIPSHARP_BC_FLAG_POINTER_SIZE_MASK;
    if ((VM_POINTER_BYTES == 2 ? pointer != CHIPSHARP_BC_POINTER_SIZE_2
            : VM_POINTER_BYTES == 4 ? pointer != CHIPSHARP_BC_POINTER_SIZE_4 : pointer != CHIPSHARP_BC_POINTER_SIZE_8)
        || ((flags & CHIPSHARP_BC_FLAG_BIG_ENDIAN) != 0) != VM_BIG_ENDIAN)
    {
        return VM_REFUSED_CHIP;
    }

    if ((flags & CHIPSHARP_BC_FLAG_USES_HEAP) != 0 && !CHIPSHARP_VM_HEAP)
    {
        return VM_REFUSED_HEAP;
    }

    vm_u8 small = (flags & CHIPSHARP_BC_FLAG_SMALL) != 0;
    vm_u32 info[CHIPSHARP_BC_INFO_FIELDS];
    for (vm_u8 i = 0; i < CHIPSHARP_BC_INFO_FIELDS; i++)
    {
        const chipsharp_u8 *at = header + CHIPSHARP_BC_INFO_OFFSET + (small ? 2u : 4u) * i;
        if (small)
        {
            info[i] = chipsharp_vm_u16(at);
        }
        else
        {
            info[i] = chipsharp_vm_u32(at);
        }
    }

    if (info[CHIPSHARP_BC_INFO_STATICS_SIZE] > CHIPSHARP_VM_STATICS_BYTES
        || info[CHIPSHARP_BC_INFO_CONST_SIZE] - info[CHIPSHARP_BC_INFO_CONST_RELOCATED_START] > CHIPSHARP_VM_CONST_RAM_BYTES
        || info[CHIPSHARP_BC_INFO_ROOT_COUNT] > CHIPSHARP_VM_ROOTS)
    {
        return VM_REFUSED_RAM;
    }

    return 0;
}
#else
vm_i32 chipsharp_vm_main(void)
{
    chipsharp_vm_image = chipsharp_bytecode_image;
    chipsharp_vm_image_size = chipsharp_bytecode_image_length;
    return chipsharp_vm_start();
}
#endif

#if CHIPSHARP_VM_IRQ_STACK_CELLS > 0
void chipsharp_vm_interrupt(vm_u16 method)
{
    vm_cell *top;
    vm_cell *base = (vm_cell *)chipsharp_vm_irq_stack;
    chipsharp_vm_run(method, base, base + CHIPSHARP_VM_IRQ_STACK_CELLS, &top);
}
#endif

#if defined(CHIPSHARP_VM_LIVE) && CHIPSHARP_VM_IRQ_STACK_CELLS > 0
// The live loader's firmware has an entry for every interrupt of the chip's (chipsharp_isr_irq<n>, the glue's): it runs
// the method the program's interrupts' table gives for the IRQ, if any; 0 when there is none (the program before
// started the event, or none did: the glue's entry then clears it, so that it does not come again at once).
vm_u8 chipsharp_vm_interrupt_irq(vm_u16 irq)
{
    vm_u16 count = chipsharp_vm_interrupt_count;
    for (vm_u16 i = 0; i < count; i++)
    {
        VM_IMAGE vm_u8 *entry = chipsharp_vm_interrupts + (vm_u32)i * CHIPSHARP_BC_INTERRUPT_ENTRY_SIZE;
        if (chipsharp_vm_u16(entry + 2) == irq)
        {
            chipsharp_vm_interrupt(chipsharp_vm_u16(entry));
            return 1;
        }
    }

    return 0;
}
#endif
