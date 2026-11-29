// ChipSharp's live loader: a program in ChipSharp's bytecode, uploaded over the console's serial link while the
// interpreter firmware runs (chipsharp run --live), stored, checked, and run by the VM in place of the one before,
// without flashing the firmware again. chipsharp_live.c is the loader, the same on every chip; each chip's runtime has
// the hooks below (<chip>_live.c: where the program is kept, how that memory is written, the console's input). The
// host's side is src/ChipSharp.Live (LiveProtocol.cs has the same protocol, from the PC's side).
//
// Freestanding: chipsharp_hardware.h and nothing else, no C library. Clang (Arm, RISC-V, AVR) and SDCC (STM8)
// compile it.
//
// ---- The bytecode image -----------------------------------------------------------------------------------------------
//
// As src/ChipSharp.Bytecode's chipsharp_bytecode.h has it (format 2, CHIPSHARP_BC_...): a 20-byte header,
// little-endian: "CSBC" (4 bytes), the format version (u16), flags (u16; 0x20 SMALL), the image's whole length, header
// included (u32), the CRC-32 (IEEE 802.3, as zlib's crc32) of everything after the header (u32), the entry method's
// index (u16), reserved (u16); then the info block, 15 fields of 2 bytes each in a SMALL image, else 4 (field 0 the
// ABI version the image was compiled for, 2 the methods' count, 3 the externals'); then the sections one after the
// other, the methods first (6 bytes an entry in a SMALL image, else 12), then the externals (6 bytes an entry: the
// external's index in the ABI's stable list, u16, 0xFFFF for one that is not in it; its signature, u32: 3 bits a
// value, the result's in bits 0-2, then each parameter's). The loader checks the magic, the length and the CRC, then
// that the firmware can run it: the format version it reads (2), the firmware's ABI or an earlier one
// (chipsharp_live_abi; the stable lists only grow, so an earlier version's indexes mean the same), every
// external in the ABI, there in the firmware and with the same signature (chipsharp_live_signature); and asks the VM
// (chipsharp_live_accepts) whatever else it needs to know (each opcode). A program the firmware cannot run is refused
// (CHIPSHARP_LIVE_NAK_REFUSED), and the one before runs on.
//
// ---- The protocol -----------------------------------------------------------------------------------------------------
//
// On the console's serial link (8N1 at the console's speed, 115200 baud; the ESP32-C5's USB Serial/JTAG has none), in
// both directions, among the program's own console text. Every message is a frame:
//
//   FF 43 53 4C   type   seq   length (u16)   payload (length bytes)   CRC-32 (u32) of type, seq, length and payload
//
// all little-endian. The start, 0xFF then "CSL", cannot come from Console.Write by accident: the console writes UTF-8,
// in which 0xFF never appears (nor does a byte typed at a terminal); a program that writes raw bytes to the console's
// UART would have to write these four and a good CRC. The host sends a command and waits for its answer, which has the
// same seq, before it sends the next (so the chip's receive buffer never overflows, even while it erases flash with
// interrupts off); it sends a command again when no answer came (1 s), or when the answer is a NAK for a bad frame.
//
//   host -> chip                                        chip -> host
//   'H' hello                                           'i' info: protocol version (u8, 1), store kind (u8: 0 RAM, 1
//                                                           flash, 2 EEPROM), the most bytes a write carries (u16), the
//                                                           largest image (u32), the firmware's ABI id (u32), state (u8:
//                                                           0 no program, 1 running, 2 stopped), where the program
//                                                           came from (u8: 0 none, 1 uploaded, 2 built into the
//                                                           firmware), 0 (u16), the program's length (u32) and the CRC
//                                                           in its header (u32): 24 bytes
//   'B' begin: the image's length (u32)                 'a' ack, or 'n' nak
//   'W' write: offset (u32), then bytes                 'a' ack: the bytes received so far (u32)
//   'V' verify                                          'a' ack: the image is whole, its CRC right, and the VM can run it
//   'R' run                                             'a' ack, then the program starts: the one verified, or again
//                                                           the one there was
//   'S' stop                                            'a' ack, then the program stops until run
//
// A nak's payload: the reason (u8, CHIPSHARP_LIVE_NAK_...) and a number that goes with it (u32). An upload is begin,
// the writes in order (offset 0 first, each after the one before; the last one again is taken, and not written twice),
// verify and run; the program before runs on until run, and stays when anything fails (the VM's poll is called the
// whole time, and its answers are sent between the program's steps).
//
// ---- Where the program is kept ----------------------------------------------------------------------------------------
//
// Two slots in the chip's store (a reserved flash region, or EEPROM), each a slot header (the firmware's stamp, u32;
// the image's length, u32; the upload's generation, u32, one more than the program before's) and the image. An upload
// goes into the slot that does not hold the program; its first hold bytes (the slot header and the image's header)
// wait in RAM and are written last, after verify, when run commits it: so a slot holds a whole, checked image or
// nothing a start-up takes, and the program before stays where it is until then. Run then clears the old slot's start.
// At start-up the loader takes the slot whose header has the firmware's stamp (a program uploaded to other firmware is
// not taken), whose image's CRC is right and, of two such (the power went between the commit and the clearing), the
// later generation; else the program built into the firmware, if it has one. A chip whose store the VM cannot read in
// place (an AVR's EEPROM, the ESP32-C5's flash, which this runtime does not map) has the program copied into RAM to
// run.

#ifndef CHIPSHARP_LIVE_H
#define CHIPSHARP_LIVE_H

#include "chipsharp_hardware.h"

#if defined(__SDCC)
typedef unsigned int chipsharp_u16;
#else
typedef __UINT16_TYPE__ chipsharp_u16;
#endif

// The protocol's version, in hello's info.
#define CHIPSHARP_LIVE_PROTOCOL 1

// The frame's start, and its parts' sizes.
#define CHIPSHARP_LIVE_START0 0xFFu
#define CHIPSHARP_LIVE_START1 0x43u // 'C'
#define CHIPSHARP_LIVE_START2 0x53u // 'S'
#define CHIPSHARP_LIVE_START3 0x4Cu // 'L'

// Commands, from the host.
#define CHIPSHARP_LIVE_HELLO 0x48u  // 'H'
#define CHIPSHARP_LIVE_BEGIN 0x42u  // 'B'
#define CHIPSHARP_LIVE_WRITE 0x57u  // 'W'
#define CHIPSHARP_LIVE_VERIFY 0x56u // 'V'
#define CHIPSHARP_LIVE_RUN 0x52u    // 'R'
#define CHIPSHARP_LIVE_STOP 0x53u   // 'S'

// Answers, from the chip.
#define CHIPSHARP_LIVE_ACK 0x61u  // 'a'
#define CHIPSHARP_LIVE_NAK 0x6Eu  // 'n'
#define CHIPSHARP_LIVE_INFO 0x69u // 'i'

// Why a command was refused: a nak's first byte.
#define CHIPSHARP_LIVE_NAK_FRAME 1u     // the frame's CRC was wrong (send it again)
#define CHIPSHARP_LIVE_NAK_SIZE 2u      // the frame carries more than the loader takes (number: the most it takes)
#define CHIPSHARP_LIVE_NAK_COMMAND 3u   // no such command
#define CHIPSHARP_LIVE_NAK_ORDER 4u     // not now: a write or verify without a begin, a verify with bytes missing
#define CHIPSHARP_LIVE_NAK_TOO_BIG 5u   // the image is larger than the store's slots (number: the largest)
#define CHIPSHARP_LIVE_NAK_OFFSET 6u    // a write that is not the next (number: the offset expected)
#define CHIPSHARP_LIVE_NAK_STORE 7u     // the store could not be written (number: the offset in the slot)
#define CHIPSHARP_LIVE_NAK_MAGIC 8u     // not a ChipSharp bytecode image (no "CSBC")
#define CHIPSHARP_LIVE_NAK_LENGTH 9u    // the header's length is not begin's (number: the header's)
#define CHIPSHARP_LIVE_NAK_CRC 10u      // the image's CRC is wrong (number: the CRC of what arrived)
#define CHIPSHARP_LIVE_NAK_REFUSED 11u  // the firmware cannot run it (number: CHIPSHARP_LIVE_REFUSED_... | detail << 16)
#define CHIPSHARP_LIVE_NAK_NOTHING 12u  // run with no program to run

// Why the firmware cannot run an image: the low half of a refusal's number, the high half the detail.
#define CHIPSHARP_LIVE_REFUSED_FORMAT 1u   // a format version the loader does not read (detail: it), or no info block
#define CHIPSHARP_LIVE_REFUSED_ABI 2u      // compiled for a later ABI (detail: the image's ABI version)
#define CHIPSHARP_LIVE_REFUSED_EXTERNAL 3u // an external not in the ABI's list (detail: its index in the image's table)
#define CHIPSHARP_LIVE_REFUSED_MISSING 4u  // an external the firmware does not have (detail: its ABI index)
#define CHIPSHARP_LIVE_REFUSED_OPCODE 5u   // an opcode the firmware does not have (the VM's; detail: the opcode)
#define CHIPSHARP_LIVE_REFUSED_SIGNATURE 6u // an external the firmware has with another signature (detail: its ABI index)

// What chipsharp_live_poll and chipsharp_live_wait tell the VM.
#define CHIPSHARP_LIVE_GO_ON 0u   // carry on with the program
#define CHIPSHARP_LIVE_HALT 1u    // stop the program (the host said so): call chipsharp_live_wait
#define CHIPSHARP_LIVE_RESTART 2u // start chipsharp_live_program's program from its entry, afresh

// The store's kinds, in hello's info.
#define CHIPSHARP_LIVE_KIND_RAM 0u
#define CHIPSHARP_LIVE_KIND_FLASH 1u
#define CHIPSHARP_LIVE_KIND_EEPROM 2u

// The image's header: its size, and where its fields are; the info block's fields the loader reads (chipsharp_bytecode.h's
// CHIPSHARP_BC_HEADER_... and CHIPSHARP_BC_INFO_...), and where the block ends.
#define CHIPSHARP_LIVE_HEADER 20u
#define CHIPSHARP_LIVE_HEADER_VERSION 4u
#define CHIPSHARP_LIVE_HEADER_FLAGS 6u
#define CHIPSHARP_LIVE_HEADER_LENGTH 8u
#define CHIPSHARP_LIVE_HEADER_CRC 12u
#define CHIPSHARP_LIVE_FORMAT 2u
#define CHIPSHARP_LIVE_FLAG_SMALL 0x20u
#define CHIPSHARP_LIVE_INFO_FIELDS 15u
#define CHIPSHARP_LIVE_INFO_ABI 0u
#define CHIPSHARP_LIVE_INFO_METHOD_COUNT 2u
#define CHIPSHARP_LIVE_INFO_EXTERNAL_COUNT 3u
#define CHIPSHARP_LIVE_METHOD_SMALL 6u
#define CHIPSHARP_LIVE_METHOD_WIDE 12u
#define CHIPSHARP_LIVE_EXTERNAL_SIZE 6u
#define CHIPSHARP_LIVE_NOT_IN_ABI 0xFFFFu

// What chipsharp_live_signature gives for an external the firmware does not have: no signature is (it has 30 bits).
#define CHIPSHARP_LIVE_NO_EXTERNAL 0xFFFFFFFFul

// A slot's own header: the stamp, the image's length, the generation.
#define CHIPSHARP_LIVE_SLOT_HEADER 12u

// ---- For the VM -------------------------------------------------------------------------------------------------------
//
// The VM calls chipsharp_live_start once, at start-up, then runs chipsharp_live_program's program (when there is one),
// calling chipsharp_live_poll between its steps, at least every millisecond, also while the program waits (a delay, a
// read of the console): the loader reads the console's input there, answers the host, and writes the store. When the
// poll says RESTART, the VM drops everything of the program it ran (the bytes it read from chipsharp_live_program too:
// they may be gone) and starts the program chipsharp_live_program gives now; when it says HALT, or the program has
// ended or failed, or there is none, it calls chipsharp_live_wait, which returns once the host says run.

// Finds the program to run: an uploaded one that is whole and was uploaded to firmware with this stamp, else the one
// built into the firmware (built_in, length bytes; 0 for none). The stamp tells this firmware from others: the VM's
// ABI id, or a hash of the firmware and its built-in program, so that flashing other firmware leaves out what was
// uploaded before.
void chipsharp_live_start(const chipsharp_u8 *built_in, chipsharp_u32 length, chipsharp_u32 stamp);

// The program to run, and its length; 0 when there is none.
const chipsharp_u8 *chipsharp_live_program(chipsharp_u32 *length);

// Reads the console's input and does what the host asks; GO_ON, HALT or RESTART.
chipsharp_u8 chipsharp_live_poll(void);

// Polls until the host says run, and there is a program to run: then RESTART (start it afresh).
chipsharp_u8 chipsharp_live_wait(void);

// The next byte of the console's input that is not the loader's (the program's Console.Read reads these), or -1. A
// runtime's Console.Read reads the console through it where the loader is linked in (a weak reference: the RP2040's,
// the ESP32-C5's), so that the frames among the input are the loader's.
chipsharp_i32 chipsharp_live_console_byte(void);

// Whether a byte of the program's input is waiting (reading the input there is first): the VM waits for one, polling,
// before it calls the runtime's Console.Read, which would wait without polling.
chipsharp_u8 chipsharp_live_console_waiting(void);

// count bytes of the image an upload has brought, from offset on: for chipsharp_live_accepts to read its header and
// whatever tables say what it needs.
void chipsharp_live_read(chipsharp_u32 offset, chipsharp_u8 *bytes, chipsharp_u16 count);

// The VM's own, which the loader calls. The ABI version the firmware runs (chipsharp_bytecode.h's CHIPSHARP_BYTECODE_ABI;
// hello's info tells the host; 0 takes an image of any, without looking at its externals' signatures). The signature
// the firmware has for the external with ABI index index, packed as an image packs it (chipsharp_bytecode.h's
// CHIPSHARP_BC_SIG_..., 3 bits a value), or CHIPSHARP_LIVE_NO_EXTERNAL when the firmware does not have it (a function,
// so that a VM can keep its table where it likes: an AVR's in flash). Whether the VM has everything else the image an
// upload brought
// needs (length bytes, whole, of the firmware's ABI and with its externals), which it reads with chipsharp_live_read:
// 0 yes, else CHIPSHARP_LIVE_REFUSED_OPCODE (or a number of its own above the loader's) | the detail << 16, which the
// nak carries. A runtime compiled with clang has weak ones (ABI 0, every image taken, no external); with SDCC the VM
// must define them (the library's are a module that a definition of the VM's own takes the place of).
chipsharp_u32 chipsharp_live_abi(void);
chipsharp_u32 chipsharp_live_signature(chipsharp_u16 index);
chipsharp_u32 chipsharp_live_accepts(chipsharp_u32 length);

// ---- The chip's hooks (<chip>_live.c) ----------------------------------------------------------------------------------

// The store: how large a slot is (its header included), how many bytes at its start wait in RAM until run (a multiple
// of unit, at least 32), how many it programs at once (offsets are multiples of it), how many a write may carry, and
// its kind.
struct chipsharp_live_store
{
    chipsharp_u32 slot;
    chipsharp_u16 hold;
    chipsharp_u16 unit;
    chipsharp_u16 chunk;
    chipsharp_u8 kind;
};

extern const struct chipsharp_live_store chipsharp_live_store;

// Buffers the chip gives the loader, their sizes the store's: the hold bytes, one unit, and a frame's payload (chunk +
// 4 bytes).
extern chipsharp_u8 chipsharp_live_hold[];
extern chipsharp_u8 chipsharp_live_unit[];
extern chipsharp_u8 chipsharp_live_frame[];

// Starts the slot afresh: its first page erased (or, in EEPROM, its length cleared), so that nothing half written
// there is ever taken for a program. Also how run clears the old slot. 0 when done.
chipsharp_u8 chipsharp_live_store_clear(chipsharp_u8 slot);

// Programs unit bytes at offset (a multiple of unit) in the slot, erasing first what must be (a flash page the slot's
// writes have not reached before: offset a multiple of the erase size, not 0, which clear erased). 0 when done.
chipsharp_u8 chipsharp_live_store_program(chipsharp_u8 slot, chipsharp_u32 offset, const chipsharp_u8 *bytes);

// Reads count bytes at offset in the slot.
void chipsharp_live_store_read(chipsharp_u8 slot, chipsharp_u32 offset, chipsharp_u8 *bytes, chipsharp_u16 count);

// The slot's image (length bytes from the slot header on) for the VM: where it is, or a copy in RAM.
const chipsharp_u8 *chipsharp_live_store_map(chipsharp_u8 slot, chipsharp_u32 length);

// The largest image the chip runs: the slot less its header, or less where the copy in RAM has room for.
chipsharp_u32 chipsharp_live_capacity(void);

// The next byte of the console's input, or -1; never waits (the console starts receiving on the first call).
chipsharp_i32 chipsharp_live_receive(void);

// Waits about 100 microseconds (the loader's timeouts count them).
void chipsharp_live_tick(void);

#endif
