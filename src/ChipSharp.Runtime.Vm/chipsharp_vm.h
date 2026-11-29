// ChipSharp's VM: what the VM (chipsharp_vm.c) and the glue the "vm" code generator writes for each program
// (src/ChipSharp.Backend.Vm: the image, the thunks of the runtime's functions the program calls, the addresses of the
// runtime's data it names, the interrupt entries) share.
//
// Freestanding: no other header, no C library. Clang, Zig's clang (AVR) and SDCC (STM8) compile it; C's int may have 16
// bits, so every number here has its width.

#ifndef CHIPSHARP_VM_H
#define CHIPSHARP_VM_H

#if defined(__SDCC)
typedef unsigned char vm_u8;
typedef signed char vm_i8;
typedef unsigned int vm_u16;
typedef int vm_i16;
typedef unsigned long vm_u32;
typedef long vm_i32;
typedef unsigned long long vm_u64;
typedef long long vm_i64;
typedef unsigned int vm_uptr;
typedef unsigned int vm_size;
#define VM_NORETURN _Noreturn
#define VM_INLINE static
#define VM_POINTER_BYTES 2
#else
typedef __UINT8_TYPE__ vm_u8;
typedef __INT8_TYPE__ vm_i8;
typedef __UINT16_TYPE__ vm_u16;
typedef __INT16_TYPE__ vm_i16;
typedef __UINT32_TYPE__ vm_u32;
typedef __INT32_TYPE__ vm_i32;
typedef __UINT64_TYPE__ vm_u64;
typedef __INT64_TYPE__ vm_i64;
typedef __UINTPTR_TYPE__ vm_uptr;
typedef __SIZE_TYPE__ vm_size;
#define VM_NORETURN __attribute__((noreturn))
#define VM_INLINE static inline __attribute__((always_inline))
#define VM_POINTER_BYTES __SIZEOF_POINTER__
#endif

#if defined(__SDCC_stm8) || (defined(__BYTE_ORDER__) && __BYTE_ORDER__ == __ORDER_BIG_ENDIAN__)
#define VM_BIG_ENDIAN 1
#else
#define VM_BIG_ENDIAN 0
#endif

// Whether C's double is C#'s (64 bits): SDCC's has 32, and there a program with a double is refused before it is built.
#if defined(__SDCC)
#define VM_DOUBLE64 0
#else
#define VM_DOUBLE64 (__SIZEOF_DOUBLE__ == 8)
#endif

// The image (bytecode, its tables and constant data) is read where it is: on an AVR from flash, with LPM (__flash);
// elsewhere as ordinary constant memory.
#if defined(__AVR__)
#define VM_IMAGE const __flash
#else
#define VM_IMAGE const
#endif

// A cell of the operand stack and of a frame: 32 bits, untagged (ChipSharp.Bytecode's Opcode). An i32, f32, bool, i8,
// i16 (sign-extended) and a pointer of 2 or 4 bytes take one; an i64, f64 and a pointer of 8 bytes two, their 8 bytes in
// the order memory holds them on the chip.
typedef vm_u32 vm_cell;
#define VM_POINTER_CELLS (VM_POINTER_BYTES == 8 ? 2 : 1)

typedef union
{
    vm_u32 bits;
    float value;
} vm_f32_bits;

typedef union
{
    vm_u64 bits;
    vm_u32 halves[2];
#if VM_DOUBLE64
    double value;
#endif
#if VM_POINTER_BYTES == 8
    void *pointer;
#endif
} vm_8_bytes;

// Two cells as the 8 bytes they hold, and back
VM_INLINE vm_u64 vm_get64(const vm_cell *cells)
{
    vm_8_bytes v;
    v.halves[0] = cells[0];
    v.halves[1] = cells[1];
    return v.bits;
}

VM_INLINE void vm_set64(vm_cell *cells, vm_u64 value)
{
    vm_8_bytes v;
    v.bits = value;
    cells[0] = v.halves[0];
    cells[1] = v.halves[1];
}

VM_INLINE float vm_f32(vm_cell cell)
{
    vm_f32_bits v;
    v.bits = cell;
    return v.value;
}

VM_INLINE vm_cell vm_f32_cell(float value)
{
    vm_f32_bits v;
    v.value = value;
    return v.bits;
}

#if VM_DOUBLE64
VM_INLINE double vm_f64(const vm_cell *cells)
{
    vm_8_bytes v;
    v.halves[0] = cells[0];
    v.halves[1] = cells[1];
    return v.value;
}

VM_INLINE void vm_set_f64(vm_cell *cells, double value)
{
    vm_8_bytes v;
    v.value = value;
    cells[0] = v.halves[0];
    cells[1] = v.halves[1];
}
#endif

// A pointer in its cells, and back
#if VM_POINTER_BYTES == 8
VM_INLINE void *vm_pointer(const vm_cell *cells)
{
    vm_8_bytes v;
    v.halves[0] = cells[0];
    v.halves[1] = cells[1];
    return v.pointer;
}

VM_INLINE void vm_set_pointer(vm_cell *cells, const void *pointer)
{
    vm_8_bytes v;
    v.pointer = (void *)pointer;
    cells[0] = v.halves[0];
    cells[1] = v.halves[1];
}
#else
#define vm_pointer(cells) ((void *)(vm_uptr)(cells)[0])
#define vm_set_pointer(cells, p) ((cells)[0] = (vm_cell)(vm_uptr)(p))
#endif

// A function of the runtime (the hardware contract, Console, strings, the heap, Math, the failures) the program calls,
// through the thunk the glue writes for it: given the top of the operand stack, it takes its arguments from the cells
// under it (the first argument deepest), calls the function, puts its result, if any, where they were, and returns
// the new top.
typedef vm_cell *(*vm_native)(vm_cell *top);

// The runtime's failure with its text ("System.InvalidProgramException: ..."), which it writes after "Unhandled
// exception. ", and the program stops. VM_FAIL(text) gives it a literal: on an AVR in flash, at 0x8000 plus its flash
// address, as the AVR's runtime reads text there (RAM has 2 KB), elsewhere as it is.
VM_NORETURN void chipsharp_fail(const char *message);
#if defined(__AVR__)
#define VM_FAIL(text)                                                                                                  \
    chipsharp_fail((const char *)((vm_uptr)(__extension__({                                                            \
        static const __flash char vm_text_[] = text;                                                                   \
        vm_text_;                                                                                                      \
    })) | 0x8000u))
#else
#define VM_FAIL(text) chipsharp_fail(text)
#endif

// What the glue gives the VM (src/ChipSharp.Backend.Vm writes it for each program): the image (8-byte aligned), the
// thunks of its externals and the addresses of its data symbols, in the order of the image's tables (or of the stable
// lists, CHIPSHARP_VM_ABI_TABLES: a firmware for live upload)
extern VM_IMAGE vm_u8 chipsharp_bytecode_image[];
extern const vm_u32 chipsharp_bytecode_image_length;
// (in flash on an AVR too, as the image: VM_IMAGE)
typedef const void *vm_address;
extern VM_IMAGE vm_native chipsharp_vm_natives[];
extern VM_IMAGE vm_address chipsharp_vm_symbols[];

// The VM's entry points: the program's Main (the glue's chipsharp_entry calls it), and an [Interrupt] handler's method
// (the glue's chipsharp_isr_irq<n> calls it), on the interrupts' stack of its own.
vm_i32 chipsharp_vm_main(void);
void chipsharp_vm_interrupt(vm_u16 method);

// With the live loader (CHIPSHARP_VM_LIVE): the tables are by the stable lists' indexes (CHIPSHARP_VM_ABI_TABLES), the
// signature of each external the firmware has (chipsharp_bytecode.h's packing; 0xFFFFFFFF for none), and the entry of an
// interrupt by its IRQ, which runs the method the program's table names.
extern VM_IMAGE vm_u32 chipsharp_vm_signatures[];
vm_u8 chipsharp_vm_interrupt_irq(vm_u16 irq);
// and the delays of the program (Timing.Delay..., the glue's thunks of ChipSharp_Runtime_DelayMilliseconds and
// ...Microseconds: count of them, milliseconds 1 or 0), waited in slices with the loader polled between them
void chipsharp_vm_live_delay(vm_u32 count, vm_u8 milliseconds);
// and its Console.Read (the thunk of ChipSharp_Runtime_ConsoleRead), which waits for input with the loader polled
vm_i32 chipsharp_vm_live_console_read(void);

#endif
