// ChipSharp runtime, shared by every runtime of a target with a heap: catching exceptions. Only a program with a catch is
// built with it (the code generators add this file and chipsharp_catch.h to its code: ChipSharp.Abstractions'
// CatchRuntime); a program without one is built without it, exactly as before.
//
// Freestanding: no headers and no C library.
//
// ---- Handler frames ------------------------------------------------------------------------------------------------
//
// A try block with a catch or a filter, and a finally or fault an exception may have to pass through, sets up a handler
// frame on its function's stack where it starts (the frontend's ExceptionFrames: setjmp's way, which costs only in the
// functions that have one, and serves both code generators):
//
//   chipsharp_try_enter(frame, catches)  links the frame in front of the chain (chipsharp_frames) and keeps in it what
//                                        the function needs to go on from there later: the stack pointer, the return
//                                        address and the registers a function keeps for its caller (the assembly below,
//                                        one for each processor). It returns 0; when an exception comes to the frame it
//                                        returns again, 1, at the same place (returns_twice), the frame off the chain:
//                                        the function's own code then tests the exception against its catch clauses,
//                                        runs its filters, or runs its finally and throws the exception on
//   chipsharp_try_leave(frame)           the try block is left the normal way (its end, a return, break or goto out of
//                                        it): the frame comes off the chain
//   chipsharp_try_caught(frame)          the exception that came to the frame
//
// The frame is a slot of the function of FRAME_WORDS pointers (the frontend's ExceptionFrames.FrameWords):
//
//   previous   the frame of the try block around this one (in this function or a caller); null for the outermost
//   catches    what the frame's catch clauses take: null for none (a finally or a fault), CATCHES_ANY for anything (a
//              catch with no type or of Exception, or a filter, which only its code decides), else the type descriptors
//              of their types, null after the last
//   exception  the exception that came
//   context    the registers kept, as the processor's assembly lays them out
//
// While an interrupt's handler runs, the chain is empty (chipsharp_catch_isolate and _restore, which the interrupt's entry
// function calls around the handler): an exception there never goes back into the code the interrupt stopped.
//
// ---- The throw -----------------------------------------------------------------------------------------------------
//
//   ChipSharp_Runtime_Raise(exception)   C#'s throw (ChipSharp.Library's Exceptions.Thrown.Throw): when a frame of the
//                                        chain takes the exception, by its catches, goes to the innermost frame, which
//                                        tests it, or runs a finally, and throws it on to the next; returns when none
//                                        does, and the program says it as an exception nothing catches and stops, without
//                                        running a finally block (as a program without a catch does; .NET 10 runs them
//                                        after it says it)
//   ChipSharp_Runtime_Uncaught()         from here on, what a failure writes is written as it comes, not kept: what
//                                        Thrown.Throw says of an exception nothing catches
//
// ---- The runtime's failures ----------------------------------------------------------------------------------------
//
// Where .NET throws, the runtime's failures write .NET's text of an exception nothing catches ("Unhandled exception.
// System.IndexOutOfRangeException: Index was outside the bounds of the array.") and stop, from each chip's failures file.
// In a program with a catch the failures file sends its text here first (chipsharp_catch.h): chipsharp_catch_write keeps
// it while a frame is on the chain, and chipsharp_catch_failed, where the failure would stop, makes the exception the
// text names, of its type and with its message, through the program's own C# (chipsharp_failure_exception, which the
// frontend writes for the types a catch of the program can take: ChipSharp.Library's Exceptions.Failures). When a frame
// takes it, it is thrown like any other; else the text kept is written, and the failure stops as it always did. A text
// too long to keep is written as it comes, and its failure cannot be caught; so is a failure while the exception of
// another is made (out of memory, say), which then says the first one. Stack overflow and the heap's fatal errors are no
// exceptions (.NET does not let a program catch them): their text says so, and they stop as always.

typedef __UINTPTR_TYPE__ uintptr_t;

// The frame's size: the slot ExceptionFrames gives it, in pointers (on a 64-bit PC: 34 * 8 bytes)
#define FRAME_WORDS 34

// catches: a frame whose clauses take anything
#define CATCHES_ANY ((const void *const *)1)

typedef struct chipsharp_frame chipsharp_frame;

struct chipsharp_frame
{
    chipsharp_frame *previous;
    const void *const *catches;
    void *exception;
    uintptr_t context[FRAME_WORDS - 3];
};

_Static_assert(sizeof(chipsharp_frame) == FRAME_WORDS * sizeof(void *), "a frame is FRAME_WORDS pointers");

// A type descriptor, as far as the search reads it (see TirTypeDescriptor and chipsharp_heap.c's chipsharp_type)
typedef struct chipsharp_type chipsharp_type;

struct chipsharp_type
{
    unsigned int size;
    unsigned int element_size;
    unsigned int flags;
    unsigned int reference_count;
    const unsigned int *references;
    const chipsharp_type *base; // a class's base class; null for System.Object's direct heirs
};

// The innermost frame; the try blocks running, innermost first, through previous
chipsharp_frame *chipsharp_frames;

// In the assembly below: the frame set up (0), and its return again when an exception comes (1)
int chipsharp_try_enter(chipsharp_frame *frame, const void *const *catches);
__attribute__((noreturn)) void chipsharp_try_resume(chipsharp_frame *frame);

// The frontend's: the exception of a failure of the type kind (the place of its name in failure_types), with its
// message, and an argument exception's parameter and actual value (null when its message says none); null when no
// catch of the program can take one of that type
void *chipsharp_failure_exception(int kind, void *message, void *parameter, void *actual);

void chipsharp_try_leave(chipsharp_frame *frame)
{
    chipsharp_frames = frame->previous;
}

void *chipsharp_try_caught(chipsharp_frame *frame)
{
    return frame->exception;
}

// Around an interrupt's handler: the chain of the code it stopped is put aside, and back
void *chipsharp_catch_isolate(void)
{
    chipsharp_frame *frames = chipsharp_frames;
    chipsharp_frames = 0;
    return frames;
}

void chipsharp_catch_restore(void *frames)
{
    chipsharp_frames = (chipsharp_frame *)frames;
}

// True when the object (an exception: a class's object) is of the class type or of one derived from it
static int is_instance(const void *object, const chipsharp_type *type)
{
    for (const chipsharp_type *t = *(const chipsharp_type *const *)object; t != 0; t = t->base)
    {
        if (t == type)
        {
            return 1;
        }
    }

    return 0;
}

// True when a frame of the chain takes the exception, by its catches (a filter is taken to)
static int taken(const void *exception)
{
    for (const chipsharp_frame *frame = chipsharp_frames; frame != 0; frame = frame->previous)
    {
        if (frame->catches == CATCHES_ANY)
        {
            return 1;
        }

        for (const void *const *type = frame->catches; type != 0 && *type != 0; type++)
        {
            if (is_instance(exception, (const chipsharp_type *)*type))
            {
                return 1;
            }
        }
    }

    return 0;
}

// Goes to the innermost frame with the exception: its chipsharp_try_enter returns 1
__attribute__((noreturn)) static void unwind(void *exception)
{
    chipsharp_frame *frame = chipsharp_frames;
    chipsharp_frames = frame->previous;
    frame->exception = exception;
    chipsharp_try_resume(frame);
}

// ---- The failures' text --------------------------------------------------------------------------------------------

#if __SIZEOF_POINTER__ >= 8
#define KEPT 1024u
#else
#define KEPT 512u
#endif

static char kept[KEPT];
static unsigned int kept_count;

// The text of a failure is written as it comes: nothing can take it, it is too long to keep, or Uncaught said so
static unsigned char writing;

// The exception of a failure is being made: a failure meanwhile says the first one
static unsigned char making;

void ChipSharp_Runtime_Uncaught(void)
{
    writing = 1;
}

void chipsharp_catch_write(void (*write)(const char *bytes, unsigned int count), const char *bytes, unsigned int count)
{
    if (making)
    {
        return;
    }

    if (!writing && (chipsharp_frames == 0 || count > KEPT - kept_count))
    {
        writing = 1;
        write(kept, kept_count);
        kept_count = 0;
    }

    if (writing)
    {
        write(bytes, count);
        return;
    }

    for (unsigned int i = 0; i < count; i++)
    {
        kept[kept_count + i] = bytes[i];
    }

    kept_count += count;
}

// The types whose failures a catch can take, in the order of the frontend's ExceptionFrames.FailureTypes: "System."
// name "Exception"; the last three are the argument exceptions, whose message may name a parameter
static const char *const failure_types[] = {
    "IndexOutOfRange", "NullReference", "DivideByZero", "Overflow", "Arithmetic", "InvalidCast", "InvalidOperation",
    "Format", "OutOfMemory", "DataMisaligned", "PlatformNotSupported", "Argument", "ArgumentNull", "ArgumentOutOfRange",
};

#define FIRST_ARGUMENT 11

// The string objects of chipsharp_string.c: chars of 1 byte, or of 2 (UTF-16), from DATA on
extern const chipsharp_type chipsharp_string_type;
extern const chipsharp_type chipsharp_wide_string_type;
void *chipsharp_new_array(const chipsharp_type *type, __INT32_TYPE__ length);

#define DATA ((unsigned int)((sizeof(void *) + 4 + 7) / 8 * 8))

// True when the count bytes at text are the 0-ended word
static int is(const char *text, unsigned int count, const char *word)
{
    unsigned int i = 0;
    for (; i < count && word[i] != 0; i++)
    {
        if (text[i] != word[i])
        {
            return 0;
        }
    }

    return i == count && word[i] == 0;
}

// Where the 0-ended word is last in the count bytes at text, or count
static unsigned int last(const char *text, unsigned int count, const char *word)
{
    unsigned int length = 0;
    while (word[length] != 0)
    {
        length++;
    }

    for (unsigned int at = count >= length ? count - length + 1 : 0; at-- > 0;)
    {
        if (is(text + at, length, word))
        {
            return at;
        }
    }

    return count;
}

// The code point of UTF-8 at text[*i] (at most count bytes), *i past it
static unsigned int next(const char *text, unsigned int *i, unsigned int count)
{
    unsigned int c = (unsigned char)text[(*i)++];
    unsigned int more = c >= 0xF0u ? 3u : c >= 0xE0u ? 2u : c >= 0xC0u ? 1u : 0u;
    if (more > 0 && *i + more <= count)
    {
        c &= 0x3Fu >> more;
        while (more-- > 0)
        {
            c = (c << 6) | ((unsigned char)text[(*i)++] & 0x3Fu);
        }
    }

    return c;
}

// The count bytes of UTF-8 at text as a string object (on the heap)
static void *string_of(const char *text, unsigned int count)
{
    unsigned int length = 0;
    int wide = 0;
    for (unsigned int i = 0; i < count;)
    {
        unsigned int c = next(text, &i, count);
        length += c >= 0x10000u ? 2u : 1u;
        wide |= c >= 0x100u;
    }

    char *s = (char *)chipsharp_new_array(wide ? &chipsharp_wide_string_type : &chipsharp_string_type, (__INT32_TYPE__)length);
    unsigned int at = 0;
    for (unsigned int i = 0; i < count;)
    {
        unsigned int c = next(text, &i, count);
        if (!wide)
        {
            ((unsigned char *)(s + DATA))[at++] = (unsigned char)c;
        }
        else if (c >= 0x10000u)
        {
            ((unsigned short *)(void *)(s + DATA))[at++] = (unsigned short)(0xD800u + ((c - 0x10000u) >> 10));
            ((unsigned short *)(void *)(s + DATA))[at++] = (unsigned short)(0xDC00u + ((c - 0x10000u) & 0x3FFu));
        }
        else
        {
            ((unsigned short *)(void *)(s + DATA))[at++] = (unsigned short)c;
        }
    }

    return s;
}

// The exception the text kept names ("Unhandled exception. System.FormatException: message\r\n"), made by the program;
// null for any other text, or a type no catch of the program takes. An argument exception's message ends with the
// parameter's name, " (Parameter 'index')", and an ArgumentOutOfRangeException's may say the value after it, on a line of
// its own ("\r\nActual value was -1."): each comes apart, as the exception's constructor takes it.
static void *failure_exception(void)
{
    static const char unhandled[] = "Unhandled exception. System.";
    static const char exception[] = "Exception: ";
    static const char parameter_start[] = " (Parameter '";
    static const char actual_start[] = "\r\nActual value was ";
    const unsigned int start = sizeof unhandled - 1;
    if (kept_count < start + 2 || !is(kept, start, unhandled) || kept[kept_count - 2] != '\r'
        || kept[kept_count - 1] != '\n')
    {
        return 0;
    }

    // the type's name: what comes before "Exception: "
    unsigned int end = start;
    while (end + sizeof exception - 1 <= kept_count - 2 && !is(kept + end, sizeof exception - 1, exception))
    {
        end++;
    }

    if (end + sizeof exception - 1 > kept_count - 2)
    {
        return 0;
    }

    int kind = 0;
    while (kind < (int)(sizeof failure_types / sizeof failure_types[0]) && !is(kept + start, end - start, failure_types[kind]))
    {
        kind++;
    }

    if (kind == (int)(sizeof failure_types / sizeof failure_types[0]))
    {
        return 0;
    }

    const char *message = kept + end + sizeof exception - 1;
    unsigned int count = (unsigned int)(kept + kept_count - 2 - message);
    void *actual = 0;
    void *parameter = 0;
    if (kind >= FIRST_ARGUMENT)
    {
        unsigned int line = last(message, count, actual_start);
        if (line < count && message[count - 1] == '.')
        {
            actual = string_of(message + line + sizeof actual_start - 1, count - 1 - line - (sizeof actual_start - 1));
            count = line;
        }

        unsigned int name = last(message, count, parameter_start);
        if (name < count && count >= 2 && message[count - 2] == '\'' && message[count - 1] == ')')
        {
            parameter = string_of(message + name + sizeof parameter_start - 1, count - 2 - name - (sizeof parameter_start - 1));
            count = name;
        }
    }

    return chipsharp_failure_exception(kind, string_of(message, count), parameter, actual);
}

void chipsharp_catch_failed(void (*write)(const char *bytes, unsigned int count))
{
    if (!writing && !making)
    {
        making = 1;
        void *exception = failure_exception();
        making = 0;
        if (exception != 0 && taken(exception))
        {
            kept_count = 0;
            unwind(exception);
        }
    }

    // nothing takes it: the text, as it would have been written; a failure while making one says that one
    making = 0;
    writing = 1;
    write(kept, kept_count);
    kept_count = 0;
}

void ChipSharp_Runtime_Raise(void *exception)
{
    if (exception != 0 && taken(exception))
    {
        unwind(exception);
    }
}

// ---- Each processor's frame ----------------------------------------------------------------------------------------
//
// chipsharp_try_enter keeps what the C ABI says a function keeps for its caller, so that its second return finds the
// caller as the first did: the stack pointer, the return address and the callee-saved registers. The caller's own
// variables that its try block changes are in memory (the code generators make them volatile), so what the registers
// held when the try block started is right for every other one.

#if defined(__x86_64__) && defined(_WIN64)
// Windows x64: rbx, rbp, rdi, rsi, r12-r15, rsp (after the return), the return address, xmm6-xmm15 (unaligned stores:
// the slot is 8-byte aligned): 3 + 10 + 20 words
#define CONTEXT_WORDS 30
__asm__(
    "    .text\n"
    "    .globl chipsharp_try_enter\n"
    "    .def chipsharp_try_enter; .scl 2; .type 32; .endef\n"
    "    .p2align 4\n"
    "chipsharp_try_enter:\n"
    "    movq chipsharp_frames(%rip), %rax\n"
    "    movq %rax, 0(%rcx)\n"
    "    movq %rdx, 8(%rcx)\n"
    "    movq %rcx, chipsharp_frames(%rip)\n"
    "    movq %rbx, 24(%rcx)\n"
    "    movq %rbp, 32(%rcx)\n"
    "    movq %rdi, 40(%rcx)\n"
    "    movq %rsi, 48(%rcx)\n"
    "    movq %r12, 56(%rcx)\n"
    "    movq %r13, 64(%rcx)\n"
    "    movq %r14, 72(%rcx)\n"
    "    movq %r15, 80(%rcx)\n"
    "    leaq 8(%rsp), %rax\n"
    "    movq %rax, 88(%rcx)\n"
    "    movq (%rsp), %rax\n"
    "    movq %rax, 96(%rcx)\n"
    "    movdqu %xmm6, 104(%rcx)\n"
    "    movdqu %xmm7, 120(%rcx)\n"
    "    movdqu %xmm8, 136(%rcx)\n"
    "    movdqu %xmm9, 152(%rcx)\n"
    "    movdqu %xmm10, 168(%rcx)\n"
    "    movdqu %xmm11, 184(%rcx)\n"
    "    movdqu %xmm12, 200(%rcx)\n"
    "    movdqu %xmm13, 216(%rcx)\n"
    "    movdqu %xmm14, 232(%rcx)\n"
    "    movdqu %xmm15, 248(%rcx)\n"
    "    xorl %eax, %eax\n"
    "    ret\n"
    "    .globl chipsharp_try_resume\n"
    "    .def chipsharp_try_resume; .scl 2; .type 32; .endef\n"
    "    .p2align 4\n"
    "chipsharp_try_resume:\n"
    "    movq 24(%rcx), %rbx\n"
    "    movq 32(%rcx), %rbp\n"
    "    movq 40(%rcx), %rdi\n"
    "    movq 48(%rcx), %rsi\n"
    "    movq 56(%rcx), %r12\n"
    "    movq 64(%rcx), %r13\n"
    "    movq 72(%rcx), %r14\n"
    "    movq 80(%rcx), %r15\n"
    "    movdqu 104(%rcx), %xmm6\n"
    "    movdqu 120(%rcx), %xmm7\n"
    "    movdqu 136(%rcx), %xmm8\n"
    "    movdqu 152(%rcx), %xmm9\n"
    "    movdqu 168(%rcx), %xmm10\n"
    "    movdqu 184(%rcx), %xmm11\n"
    "    movdqu 200(%rcx), %xmm12\n"
    "    movdqu 216(%rcx), %xmm13\n"
    "    movdqu 232(%rcx), %xmm14\n"
    "    movdqu 248(%rcx), %xmm15\n"
    "    movq 88(%rcx), %rsp\n"
    "    movl $1, %eax\n"
    "    jmpq *96(%rcx)\n");

#elif defined(__x86_64__) && defined(__ELF__)
// x86-64 System V (Linux, the host target there): the frame in rdi, the catches in rsi; rbx, rbp, r12-r15, rsp (after
// the return) and the return address: 8 words (no xmm register is kept for the caller in this ABI)
#define CONTEXT_WORDS 8
__asm__(
    "    .text\n"
    "    .globl chipsharp_try_enter\n"
    "    .type chipsharp_try_enter, @function\n"
    "    .p2align 4\n"
    "chipsharp_try_enter:\n"
    "    movq chipsharp_frames(%rip), %rax\n"
    "    movq %rax, 0(%rdi)\n"
    "    movq %rsi, 8(%rdi)\n"
    "    movq %rdi, chipsharp_frames(%rip)\n"
    "    movq %rbx, 24(%rdi)\n"
    "    movq %rbp, 32(%rdi)\n"
    "    movq %r12, 40(%rdi)\n"
    "    movq %r13, 48(%rdi)\n"
    "    movq %r14, 56(%rdi)\n"
    "    movq %r15, 64(%rdi)\n"
    "    leaq 8(%rsp), %rax\n"
    "    movq %rax, 72(%rdi)\n"
    "    movq (%rsp), %rax\n"
    "    movq %rax, 80(%rdi)\n"
    "    xorl %eax, %eax\n"
    "    ret\n"
    "    .globl chipsharp_try_resume\n"
    "    .type chipsharp_try_resume, @function\n"
    "    .p2align 4\n"
    "chipsharp_try_resume:\n"
    "    movq 24(%rdi), %rbx\n"
    "    movq 32(%rdi), %rbp\n"
    "    movq 40(%rdi), %r12\n"
    "    movq 48(%rdi), %r13\n"
    "    movq 56(%rdi), %r14\n"
    "    movq 64(%rdi), %r15\n"
    "    movq 72(%rdi), %rsp\n"
    "    movl $1, %eax\n"
    "    jmpq *80(%rdi)\n");

#elif defined(__thumb__) && !defined(__thumb2__)
// ARMv6-M (Thumb-1: the RP2040's Cortex-M0+): r4-r7, r8-r11 (through the low registers), sp and lr
#define CONTEXT_WORDS 10
__asm__(
    "    .syntax unified\n"
    "    .section .text.chipsharp_try_enter, \"ax\", %progbits\n"
    "    .global chipsharp_try_enter\n"
    "    .type chipsharp_try_enter, %function\n"
    "    .thumb_func\n"
    "    .p2align 2\n"
    "chipsharp_try_enter:\n"
    "    ldr r2, =chipsharp_frames\n"
    "    ldr r3, [r2]\n"
    "    str r3, [r0, #0]\n"
    "    str r1, [r0, #4]\n"
    "    str r0, [r2]\n"
    "    movs r2, r0\n"
    "    adds r2, #12\n"
    "    stmia r2!, {r4-r7}\n"
    "    mov r3, r8\n"
    "    str r3, [r2, #0]\n"
    "    mov r3, r9\n"
    "    str r3, [r2, #4]\n"
    "    mov r3, r10\n"
    "    str r3, [r2, #8]\n"
    "    mov r3, r11\n"
    "    str r3, [r2, #12]\n"
    "    mov r3, sp\n"
    "    str r3, [r2, #16]\n"
    "    mov r3, lr\n"
    "    str r3, [r2, #20]\n"
    "    movs r0, #0\n"
    "    bx lr\n"
    "    .ltorg\n"
    "    .size chipsharp_try_enter, . - chipsharp_try_enter\n"
    "    .section .text.chipsharp_try_resume, \"ax\", %progbits\n"
    "    .global chipsharp_try_resume\n"
    "    .type chipsharp_try_resume, %function\n"
    "    .thumb_func\n"
    "    .p2align 2\n"
    "chipsharp_try_resume:\n"
    "    movs r1, r0\n"
    "    adds r1, #28\n"
    "    ldr r2, [r1, #0]\n"
    "    mov r8, r2\n"
    "    ldr r2, [r1, #4]\n"
    "    mov r9, r2\n"
    "    ldr r2, [r1, #8]\n"
    "    mov r10, r2\n"
    "    ldr r2, [r1, #12]\n"
    "    mov r11, r2\n"
    "    ldr r2, [r1, #16]\n"
    "    mov sp, r2\n"
    "    ldr r2, [r1, #20]\n"
    "    mov lr, r2\n"
    "    adds r0, #12\n"
    "    ldmia r0!, {r4-r7}\n"
    "    movs r0, #1\n"
    "    bx lr\n"
    "    .size chipsharp_try_resume, . - chipsharp_try_resume\n");

#elif defined(__thumb2__)
// ARMv7-M and ARMv8-M Mainline (Thumb-2: the Blue Pill's Cortex-M3, the Black Pill's and the nRF52840's M4F, the
// RP2350's M33): r4-r11, sp and lr, and with an FPU s16-s31
#if defined(__ARM_FP)
#define CONTEXT_WORDS 26
#define SAVE_FPU "    vstmia r2!, {s16-s31}\n"
#define LOAD_FPU "    vldmia r2!, {s16-s31}\n"
#else
#define CONTEXT_WORDS 10
#define SAVE_FPU ""
#define LOAD_FPU ""
#endif
__asm__(
    "    .syntax unified\n"
    "    .section .text.chipsharp_try_enter, \"ax\", %progbits\n"
    "    .global chipsharp_try_enter\n"
    "    .type chipsharp_try_enter, %function\n"
    "    .thumb_func\n"
    "    .p2align 2\n"
    "chipsharp_try_enter:\n"
    "    ldr r2, =chipsharp_frames\n"
    "    ldr r3, [r2]\n"
    "    str r3, [r0, #0]\n"
    "    str r1, [r0, #4]\n"
    "    str r0, [r2]\n"
    "    add r2, r0, #12\n"
    "    stmia r2!, {r4-r11}\n"
    "    mov r3, sp\n"
    "    stmia r2!, {r3, lr}\n"
    SAVE_FPU
    "    movs r0, #0\n"
    "    bx lr\n"
    "    .ltorg\n"
    "    .size chipsharp_try_enter, . - chipsharp_try_enter\n"
    "    .section .text.chipsharp_try_resume, \"ax\", %progbits\n"
    "    .global chipsharp_try_resume\n"
    "    .type chipsharp_try_resume, %function\n"
    "    .thumb_func\n"
    "    .p2align 2\n"
    "chipsharp_try_resume:\n"
    "    add r2, r0, #12\n"
    "    ldmia r2!, {r4-r11}\n"
    "    ldmia r2!, {r3, lr}\n"
    "    mov sp, r3\n"
    LOAD_FPU
    "    movs r0, #1\n"
    "    bx lr\n"
    "    .size chipsharp_try_resume, . - chipsharp_try_resume\n");

#elif defined(__riscv) && __riscv_xlen == 32
// RV32 (the ESP32-C3's, C5's and C6's): ra, sp, s0-s11
#if defined(__riscv_flen) || defined(__riscv_32e) || defined(__riscv_e)
#error "catching exceptions needs the frame of this RISC-V core (float registers or RV32E) in chipsharp_catch.c"
#endif
#define CONTEXT_WORDS 14
__asm__(
    "    .section .text.chipsharp_try_enter, \"ax\", @progbits\n"
    "    .global chipsharp_try_enter\n"
    "    .type chipsharp_try_enter, @function\n"
    "    .p2align 2\n"
    "chipsharp_try_enter:\n"
    "    lui t0, %hi(chipsharp_frames)\n"
    "    lw t1, %lo(chipsharp_frames)(t0)\n"
    "    sw t1, 0(a0)\n"
    "    sw a1, 4(a0)\n"
    "    sw a0, %lo(chipsharp_frames)(t0)\n"
    "    sw ra, 12(a0)\n"
    "    sw sp, 16(a0)\n"
    "    sw s0, 20(a0)\n"
    "    sw s1, 24(a0)\n"
    "    sw s2, 28(a0)\n"
    "    sw s3, 32(a0)\n"
    "    sw s4, 36(a0)\n"
    "    sw s5, 40(a0)\n"
    "    sw s6, 44(a0)\n"
    "    sw s7, 48(a0)\n"
    "    sw s8, 52(a0)\n"
    "    sw s9, 56(a0)\n"
    "    sw s10, 60(a0)\n"
    "    sw s11, 64(a0)\n"
    "    li a0, 0\n"
    "    ret\n"
    "    .size chipsharp_try_enter, . - chipsharp_try_enter\n"
    "    .section .text.chipsharp_try_resume, \"ax\", @progbits\n"
    "    .global chipsharp_try_resume\n"
    "    .type chipsharp_try_resume, @function\n"
    "    .p2align 2\n"
    "chipsharp_try_resume:\n"
    "    lw ra, 12(a0)\n"
    "    lw sp, 16(a0)\n"
    "    lw s0, 20(a0)\n"
    "    lw s1, 24(a0)\n"
    "    lw s2, 28(a0)\n"
    "    lw s3, 32(a0)\n"
    "    lw s4, 36(a0)\n"
    "    lw s5, 40(a0)\n"
    "    lw s6, 44(a0)\n"
    "    lw s7, 48(a0)\n"
    "    lw s8, 52(a0)\n"
    "    lw s9, 56(a0)\n"
    "    lw s10, 60(a0)\n"
    "    lw s11, 64(a0)\n"
    "    li a0, 1\n"
    "    ret\n"
    "    .size chipsharp_try_resume, . - chipsharp_try_resume\n");

#elif defined(__XTENSA__) && defined(__XTENSA_WINDOWED_ABI__)
// Xtensa with register windows (the ESP32's and the ESP32-S3's LX6 and LX7). A caller's registers live in its window of
// the register file, not on the stack, until something spills them; so chipsharp_try_enter first spills every window to
// the frames' save areas on the stack (chipsharp_spill_registers, xtensa_startup.S, as the collector does before it reads
// the stack), then keeps in the frame what of them its caller needs back: newlib's setjmp for Xtensa does the same, and
// this is its layout (newlib's libc/machine/xtensa/setjmp.S, Cadence's BSD-style license; its jmp_buf is the context
// here):
//   0-3    the caller's a0-a3, from the base save area below this function's stack pointer
//   4-11   the caller's a4-a7 (a call8 caller) or a4-a11 (a call12 caller), from its extra save area
//   12-15  the save area at the caller's stack pointer (its caller's a0-a3)
//   16     this function's return address, with the caller's window increment in bits 31-30
// chipsharp_try_resume makes its own window the only one (WINDOWSTART), puts them back where the window underflow
// handlers read them, and returns 1 with the return address kept: the RETW underflows into the caller, as from the first
// return. The interrupts' entry keeps the 16 bytes below a stack pointer (xtensa_vectors.S), which this writes.
#define CONTEXT_WORDS 17
__asm__(
    "    .section .text.chipsharp_try_enter, \"ax\"\n"
    "    .literal_position\n"
    "    .global chipsharp_try_enter\n"
    "    .type chipsharp_try_enter, @function\n"
    "    .align 4\n"
    "chipsharp_try_enter:\n"
    "    entry a1, 16\n"
    "    call4 chipsharp_spill_registers\n"
    "    movi a4, chipsharp_frames\n"
    "    l32i a5, a4, 0\n"
    "    s32i a5, a2, 0\n"
    "    s32i a3, a2, 4\n"
    "    s32i a2, a4, 0\n"
    "    addi a2, a2, 12\n"
    "    addi a5, a1, -16\n"
    "    l32i a3, a5, 0\n"
    "    l32i a4, a5, 4\n"
    "    s32i a3, a2, 0\n"
    "    s32i a4, a2, 4\n"
    "    l32i a3, a5, 8\n"
    "    l32i a4, a5, 12\n"
    "    s32i a3, a2, 8\n"
    "    s32i a4, a2, 12\n"
    "    extui a3, a0, 30, 2\n"
    "    blti a3, 2, 2f\n"
    "    l32i a7, a1, 4\n"
    "    slli a4, a3, 4\n"
    "    sub a5, a7, a4\n"
    "    addi a6, a2, 16\n"
    "    addi a7, a7, -16\n"
    "1:  l32i a3, a5, 0\n"
    "    l32i a4, a5, 4\n"
    "    s32i a3, a6, 0\n"
    "    s32i a4, a6, 4\n"
    "    l32i a3, a5, 8\n"
    "    l32i a4, a5, 12\n"
    "    s32i a3, a6, 8\n"
    "    s32i a4, a6, 12\n"
    "    addi a5, a5, 16\n"
    "    addi a6, a6, 16\n"
    "    blt a5, a7, 1b\n"
    "2:  l32i a3, a1, 0\n"
    "    l32i a4, a1, 4\n"
    "    s32i a3, a2, 48\n"
    "    s32i a4, a2, 52\n"
    "    l32i a3, a1, 8\n"
    "    l32i a4, a1, 12\n"
    "    s32i a3, a2, 56\n"
    "    s32i a4, a2, 60\n"
    "    s32i a0, a2, 64\n"
    "    movi a2, 0\n"
    "    retw\n"
    "    .size chipsharp_try_enter, . - chipsharp_try_enter\n"
    "    .section .text.chipsharp_try_resume, \"ax\"\n"
    "    .global chipsharp_try_resume\n"
    "    .type chipsharp_try_resume, @function\n"
    "    .align 4\n"
    "chipsharp_try_resume:\n"
    "    entry a1, 16\n"
#if defined(CHIPSHARP_ESP_IDF)
    // An ESP-IDF build (src/ChipSharp.Abstractions/EspIdfBuild.cs): the WINDOWSTART write in a critical section, PS.EXCM
    // set around it (0x10, xtensa/corebits.h PS_EXCM) and PS back after, as ESP-IDF's own longjmp does it ("after a
    // FreeRTOS context switch in IDF, the values of WINDOWBASE and WINDOWSTART are not guaranteed to be the same":
    // ESP-IDF v6.1.1's components/esp_rom/patches/esp_rom_longjmp.S, __wrap_longjmp); a7 keeps PS until then
    "    rsr a7, PS\n"
    "    movi a5, 0x10\n"
    "    or a5, a7, a5\n"
    "    wsr a5, PS\n"
    "    rsync\n"
#endif
    "    rsr a5, WINDOWBASE\n"
    "    ssl a5\n"
    "    movi a4, 1\n"
    "    sll a4, a4\n"
    "    wsr a4, WINDOWSTART\n"
    "    rsync\n"
#if defined(CHIPSHARP_ESP_IDF)
    "    wsr a7, PS\n"
    "    rsync\n"
#endif
    "    addi a2, a2, 12\n"
    "    l32i a0, a2, 64\n"
    "    addi a7, a1, -16\n"
    "    l32i a4, a2, 0\n"
    "    l32i a5, a2, 4\n"
    "    s32i a4, a7, 0\n"
    "    s32i a5, a7, 4\n"
    "    l32i a4, a2, 8\n"
    "    l32i a5, a2, 12\n"
    "    s32i a4, a7, 8\n"
    "    s32i a5, a7, 12\n"
    "    extui a7, a0, 30, 2\n"
    "    blti a7, 2, 2f\n"
    "    l32i a8, a2, 52\n"
    "    slli a4, a7, 4\n"
    "    sub a6, a8, a4\n"
    "    addi a5, a2, 16\n"
    "    addi a8, a8, -16\n"
    "1:  l32i a7, a5, 0\n"
    "    l32i a4, a5, 4\n"
    "    s32i a7, a6, 0\n"
    "    s32i a4, a6, 4\n"
    "    l32i a7, a5, 8\n"
    "    l32i a4, a5, 12\n"
    "    s32i a7, a6, 8\n"
    "    s32i a4, a6, 12\n"
    "    addi a5, a5, 16\n"
    "    addi a6, a6, 16\n"
    "    blt a6, a8, 1b\n"
    "2:  l32i a7, a2, 4\n"
    "    addi a7, a7, -16\n"
    "    l32i a4, a2, 48\n"
    "    l32i a5, a2, 52\n"
    "    s32i a4, a7, 0\n"
    "    s32i a5, a7, 4\n"
    "    l32i a4, a2, 56\n"
    "    l32i a5, a2, 60\n"
    "    s32i a4, a7, 8\n"
    "    s32i a5, a7, 12\n"
    "    movi a2, 1\n"
    "    retw\n"
    "    .size chipsharp_try_resume, . - chipsharp_try_resume\n");

#elif defined(__XTENSA__) && defined(__XTENSA_CALL0_ABI__)
// Xtensa with the call0 ABI (the ESP8266's L106): a0 (the return address), a1 (the stack pointer), a12-a15
#define CONTEXT_WORDS 6
__asm__(
    "    .section .text.chipsharp_try_enter, \"ax\"\n"
    "    .literal_position\n"
    "    .global chipsharp_try_enter\n"
    "    .type chipsharp_try_enter, @function\n"
    "    .align 4\n"
    "chipsharp_try_enter:\n"
    "    movi a4, chipsharp_frames\n"
    "    l32i a5, a4, 0\n"
    "    s32i a5, a2, 0\n"
    "    s32i a3, a2, 4\n"
    "    s32i a2, a4, 0\n"
    "    s32i a0, a2, 12\n"
    "    s32i a1, a2, 16\n"
    "    s32i a12, a2, 20\n"
    "    s32i a13, a2, 24\n"
    "    s32i a14, a2, 28\n"
    "    s32i a15, a2, 32\n"
    "    movi a2, 0\n"
    "    ret\n"
    "    .size chipsharp_try_enter, . - chipsharp_try_enter\n"
    "    .section .text.chipsharp_try_resume, \"ax\"\n"
    "    .global chipsharp_try_resume\n"
    "    .type chipsharp_try_resume, @function\n"
    "    .align 4\n"
    "chipsharp_try_resume:\n"
    "    l32i a0, a2, 12\n"
    "    l32i a1, a2, 16\n"
    "    l32i a12, a2, 20\n"
    "    l32i a13, a2, 24\n"
    "    l32i a14, a2, 28\n"
    "    l32i a15, a2, 32\n"
    "    movi a2, 1\n"
    "    ret\n"
    "    .size chipsharp_try_resume, . - chipsharp_try_resume\n");

#else
#error "catching exceptions needs this processor's handler frame in chipsharp_catch.c (x86-64 Windows and Linux, ARMv6-M, ARMv7-M, RV32, Xtensa)"
#endif

_Static_assert(3 + CONTEXT_WORDS <= FRAME_WORDS, "the processor's context fits a frame");
