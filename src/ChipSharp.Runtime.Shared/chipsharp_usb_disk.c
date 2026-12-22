// ChipSharp runtime, shared by the chips whose console is their own USB port: a USB drive beside the console
// (ChipSharp.Hardware's UsbDisk, which ChipSharp.Components' UsbDrive serves from a block device). Only the build of a
// program that uses it has this file (chipsharp_usb_disk.h). Not yet tried on a real board.
//
// Include-free, like every chipsharp_*.c file. Written from:
//
//   "BOT"   USB Mass Storage Class, Bulk-Only Transport, revision 1.0
//           (https://www.usb.org/sites/default/files/usbmassbulk_10.pdf)
//   "SCSI"  Seagate's SCSI Commands Reference Manual, 100293068, Rev. K, for the block commands of SPC and SBC
//           (https://www.seagate.com/files/staticfiles/support/docs/manual/Interface%20manuals/100293068k.pdf)
//   "UFI"   USB Mass Storage Class, UFI Command Specification, revision 1.0, for READ FORMAT CAPACITIES, which Windows
//           sends, and the sense codes (https://www.usb.org/sites/default/files/usbmass-ufi10.pdf)
//
// What the program has, and what it has not. This file does the protocol, in the USB interrupt: the PC's commands are
// checked and answered here, and only a whole block to read or to store is handed to the program, which serves it from
// Main (UsbDiskRequest, then Take or Give, then Complete). So no code of the program's runs in the interrupt, and a slow
// flash holds up the PC's transfer (NAKed) and nothing else. This file touches no memory of the program's but the block
// the program hands over: where a block is kept, and that it is not the program's own flash, is the block device's.
//
// The PC is not trusted. Every length and block number it sends is checked before it is used:
//
//   a command block wrapper   exactly 31 bytes, its signature, no reserved bit, unit 0, a command of 1 to 16 bytes (BOT
//                             6.2); any other halts both endpoints until the PC's Reset Recovery (6.6.1, 5.3.4)
//   a block range             lba <= blocks and count <= blocks - lba, which cannot overflow; else ILLEGAL REQUEST
//   the data's length         what the command moves against what the wrapper says, as BOT 6.7's thirteen cases: less is
//                             moved and the rest refused with a STALL and counted in the residue; more, or the other
//                             direction, is a phase error and moves nothing
//   the data's packets        64 bytes each, since only whole blocks are ever taken; a shorter one is a phase error
//
// A request the program has taken is its own until it completes it or the PC resets the drive; after that whatever the
// program hands over for it is refused (taken), so that a block that came late is not stored as another.
//
// Not as BOT has it: the device has no serial number (4.1.1 asks for one, different on every device; the chips' unique
// numbers are not read here), so that a PC may know a drive by the port it is in.

typedef unsigned char u8;
typedef unsigned int u32;

// chipsharp_usb_class.c's and the chip's
void chipsharp_usb_class_ready(u32 pipe);
u32 chipsharp_usb_mask(void);
void chipsharp_usb_unmask(u32 state);

#define PIPE_DISK 2u

// chipsharp_usb_class.c's answers for a pipe's next packet
#define NO_PACKET 0xffffffffu
#define STALL_NOW 0xfffffffeu
#define ROOM_STALL 2

// chipsharp_usb_setup's answers
#define USB_STALL 0
#define USB_SEND 1
#define USB_STATUS 3

#define BLOCK 512u
#define PACKET 64u

#define COMMAND_BYTES 31u // the command block wrapper (BOT 5.1), and its signature "USBC"
#define COMMAND_SIGNATURE 0x43425355u
#define STATUS_BYTES 13u  // the command status wrapper (BOT 5.2), and its signature "USBS"
#define STATUS_SIGNATURE 0x53425355u

// bCSWStatus (BOT Table 5.3)
#define PASSED 0u
#define FAILED 1u
#define PHASE_ERROR 2u

// What comes next
#define STAGE_COMMAND 0u // a command block wrapper
#define STAGE_FROM_PC 1u // the block's packets
#define STAGE_PROGRAM 2u // the program's part: job
#define STAGE_TO_PC 3u   // the block's packets, or an answer's
#define STAGE_STATUS 4u  // the command status wrapper
#define STAGE_BROKEN 5u  // nothing but the PC's Reset Recovery

// The program's part (UsbDiskRequest of ChipSharp.Hardware)
#define JOB_READ 1u
#define JOB_WRITE 2u
#define JOB_FLUSH 3u
#define JOB_EJECT 4u

// Sense keys (SCSI 2.4) and additional sense codes, their qualifiers 0 (UFI Table 51)
#define NOT_READY 2u
#define MEDIUM_ERROR 3u
#define ILLEGAL_REQUEST 5u
#define UNIT_ATTENTION 6u
#define DATA_PROTECT 7u
#define WRITE_FAULT 0x03u
#define READ_ERROR 0x11u
#define INVALID_COMMAND 0x20u
#define OUT_OF_RANGE 0x21u
#define INVALID_FIELD 0x24u
#define WRITE_PROTECTED 0x27u
#define MEDIUM_CHANGED 0x28u
#define MEDIUM_NOT_PRESENT 0x3au

// The medium: UsbDiskOpen's
static u32 blocks;
static u8 writable;
static u8 present;   // open, and the PC has not ejected it
static u8 attention; // the PC has not heard yet that the medium is a new one

// The command under way
static u8 block[BLOCK] __attribute__((aligned(4))); // the block, or an answer's bytes
static u32 at, length;  // the block's bytes that have come or gone, and those that go
static u32 lba, more;   // the block, and how many follow it
static u32 tag;
static u32 expected;    // bytes the PC still expects to move
static u32 unstored;    // bytes that came and were not stored
static u8 to_pc;        // the direction the PC expects
static u8 stage, job, status;
static u8 stall_in, stall_out; // to do before anything else on that endpoint
static u8 status_went;         // the last packet to the PC was a status (its fields stay until the next command)
static u8 sense_key, sense_code;
static volatile u8 taken;      // the program has the request
static volatile u8 configured;

static const u8 max_lun[1] = {0};

// "Direct access, removable" (SCSI 3.6.2: type 0, RMB), no version claimed, response format 2, 31 bytes after the first 5
static const u8 inquiry[36] = {
    0, 0x80, 0, 2, 31, 0, 0, 0,
    'C', 'h', 'i', 'p', 'S', 'h', 'r', 'p',
    'U', 'S', 'B', ' ', 'd', 'r', 'i', 'v', 'e', ' ', ' ', ' ', ' ', ' ', ' ', ' ',
    '1', '.', '0', '0',
};

static u32 big16(const u8 *from)
{
    return (u32)from[0] << 8 | from[1];
}

static u32 big32(const u8 *from)
{
    return big16(from) << 16 | big16(from + 2);
}

static u32 little32(const volatile u8 *from)
{
    return (u32)from[0] | (u32)from[1] << 8 | (u32)from[2] << 16 | (u32)from[3] << 24;
}

static void put_big32(u8 *to, u32 value)
{
    to[0] = (u8)(value >> 24);
    to[1] = (u8)(value >> 16);
    to[2] = (u8)(value >> 8);
    to[3] = (u8)value;
}

static void put_little32(volatile u8 *to, u32 value)
{
    to[0] = (u8)value;
    to[1] = (u8)(value >> 8);
    to[2] = (u8)(value >> 16);
    to[3] = (u8)(value >> 24);
}

static void copy(volatile u8 *to, const volatile u8 *from, u32 count)
{
    for (u32 i = 0; i < count; i++)
    {
        to[i] = from[i];
    }
}

// ---- A command's end -------------------------------------------------------------------------------------------------

// The command is over: its status goes, after a STALL of what the PC still expects to move (BOT 6.7.2, 6.7.3: a device
// that moves less than the PC expects halts the endpoint).
static void finish(void)
{
    stage = STAGE_STATUS;
    taken = 0;
    if (expected != 0)
    {
        stall_in = to_pc;
        stall_out = !to_pc;
    }
}

static void fail(u32 key, u32 code)
{
    status = FAILED;
    sense_key = (u8)key;
    sense_code = (u8)code;
    finish();
}

// The PC and this device do not agree on what moves (BOT 6.7, cases 2, 3, 7, 8, 10 and 13; a packet that is too short).
static void phase_error(void)
{
    status = PHASE_ERROR;
    finish();
}

// Every command as at start-up, the medium as it is.
static void reset(void)
{
    stage = STAGE_COMMAND;
    stall_in = 0;
    stall_out = 0;
    status_went = 0;
    taken = 0;
    expected = 0;
}

// The medium goes, or another comes, under a command that needs it: the command fails.
static void medium_gone(void)
{
    if (stage == STAGE_FROM_PC || stage == STAGE_PROGRAM || stage == STAGE_TO_PC)
    {
        unstored = stage == STAGE_FROM_PC || (stage == STAGE_PROGRAM && job == JOB_WRITE) ? at : 0;
        fail(NOT_READY, MEDIUM_NOT_PRESENT);
    }
}

// ---- The commands ----------------------------------------------------------------------------------------------------

// The first count bytes of the block go to the PC, as many of them as the command allows.
static void answer(u32 count, u32 allowed)
{
    count = count < allowed ? count : allowed;
    if (count == 0)
    {
        finish();
    }
    else if (!to_pc || expected < count)
    {
        phase_error();
    }
    else
    {
        stage = STAGE_TO_PC;
        at = 0;
        length = count;
        more = 0;
    }
}

// Whether there is a medium, the same one the PC knows; else the command fails.
static int medium(void)
{
    if (!present)
    {
        fail(NOT_READY, MEDIUM_NOT_PRESENT);
        return 0;
    }

    if (attention)
    {
        attention = 0;
        fail(UNIT_ATTENTION, MEDIUM_CHANGED);
        return 0;
    }

    return 1;
}

// Whether a command's range of blocks, at bytes 2 to 5 and 7 to 8 of it, is on the medium; else the command fails.
static int range(const u8 *command)
{
    u32 first = big32(command + 2);
    if (first > blocks || big16(command + 7) > blocks - first)
    {
        fail(ILLEGAL_REQUEST, OUT_OF_RANGE);
        return 0;
    }

    return 1;
}

static void wait_for(u32 what)
{
    stage = STAGE_PROGRAM;
    job = (u8)what;
    taken = 0;
}

// READ (10) and WRITE (10) (SCSI 3.16, 3.60).
static void transfer(const u8 *command, u32 read)
{
    if (!medium())
    {
        return;
    }

    if (!read && !writable)
    {
        fail(DATA_PROTECT, WRITE_PROTECTED);
        return;
    }

    if (!range(command))
    {
        return;
    }

    u32 count = big16(command + 7);
    if (count == 0)
    {
        finish();
    }
    else if (to_pc != read || expected < count * BLOCK)
    {
        phase_error();
    }
    else
    {
        lba = big32(command + 2);
        more = count - 1u;
        at = 0;
        if (read)
        {
            wait_for(JOB_READ);
        }
        else
        {
            stage = STAGE_FROM_PC;
        }
    }
}

// The sense data of the command that failed (SCSI 2.4.1.2, fixed format: 18 bytes), once.
static void request_sense(const u8 *command)
{
    if ((command[1] & 1u) != 0) // DESC: the other format
    {
        fail(ILLEGAL_REQUEST, INVALID_FIELD);
        return;
    }

    if (sense_key == 0 && present && attention)
    {
        attention = 0;
        sense_key = UNIT_ATTENTION;
        sense_code = MEDIUM_CHANGED;
    }

    for (u32 i = 0; i < 18u; i++)
    {
        block[i] = 0;
    }

    block[0] = 0x70;
    block[2] = sense_key;
    block[7] = 10;
    block[12] = sense_code;
    sense_key = 0;
    sense_code = 0;
    answer(18, command[4]);
}

// START STOP UNIT (SCSI 3.49): LOEJ with START 0 is "eject", which the program hears of; the rest needs nothing done.
static void start_stop(const u8 *command)
{
    if ((command[4] & 0xf0u) == 0 && (command[4] & 3u) == 2u && present)
    {
        wait_for(JOB_EJECT);
    }
    else if ((command[4] & 1u) == 0 || medium())
    {
        finish();
    }
}

// MODE SENSE (SCSI 3.11, 3.12): the header alone (5.3), whose WP bit says a medium is read-only; no page.
static void mode_sense(u32 bytes, u32 place, u32 allowed)
{
    for (u32 i = 0; i < bytes; i++)
    {
        block[i] = 0;
    }

    block[place - 1u] = (u8)(bytes - place); // the bytes after the length
    block[place + 1u] = writable ? 0 : 0x80;
    answer(bytes, allowed);
}

static void capacities(u32 allowed)
{
    for (u32 i = 0; i < 12u; i++)
    {
        block[i] = 0;
    }

    block[3] = 8; // the list has one descriptor (UFI 4.10.1): the medium's blocks, "formatted", or "no cartridge"
    put_big32(block + 4, present ? blocks : 0);
    block[8] = present ? 2 : 3;
    block[10] = (u8)(BLOCK >> 8);
    answer(12, allowed);
}

static void execute(const u8 *command, u32 count)
{
    // a command of group 0 has 6 bytes, of 1 and 2 ten (SCSI 2.2); one cut short is none
    if (count < (command[0] < 0x20u ? 6u : 10u))
    {
        fail(ILLEGAL_REQUEST, INVALID_FIELD);
        return;
    }

    switch (command[0])
    {
    case 0x00: // TEST UNIT READY (SCSI 3.53)
        if (medium())
        {
            finish();
        }

        break;

    case 0x03:
        request_sense(command);
        break;

    case 0x12: // INQUIRY (SCSI 3.6): the standard data; it has no vital product data page
        if ((command[1] & 3u) != 0 || command[2] != 0)
        {
            fail(ILLEGAL_REQUEST, INVALID_FIELD);
        }
        else
        {
            copy(block, inquiry, sizeof inquiry);
            answer(sizeof inquiry, big16(command + 3));
        }

        break;

    case 0x1a: // MODE SENSE (6)
        mode_sense(4, 1, command[4]);
        break;

    case 0x5a: // MODE SENSE (10)
        mode_sense(8, 2, big16(command + 7));
        break;

    case 0x1b:
        start_stop(command);
        break;

    case 0x1e: // PREVENT ALLOW MEDIUM REMOVAL (UFI 4.6): there is no button to lock
        finish();
        break;

    case 0x23: // READ FORMAT CAPACITIES (UFI 4.10)
        capacities(big16(command + 7));
        break;

    case 0x25: // READ CAPACITY (10) (SCSI 3.22): the last block's number, and a block's bytes
        if (!medium())
        {
            break;
        }

        if ((command[8] & 1u) != 0 || big32(command + 2) != 0)
        {
            fail(ILLEGAL_REQUEST, INVALID_FIELD);
            break;
        }

        put_big32(block, blocks - 1u);
        put_big32(block + 4, BLOCK);
        answer(8, 8);
        break;

    case 0x28:
        transfer(command, 1);
        break;

    case 0x2a:
        transfer(command, 0);
        break;

    case 0x2f: // VERIFY (10) (SCSI 3.55): the range alone; not a comparison with data (BYTCHK)
        if (!medium())
        {
            break;
        }

        if ((command[1] & 6u) != 0)
        {
            fail(ILLEGAL_REQUEST, INVALID_FIELD);
        }
        else if (range(command))
        {
            finish();
        }

        break;

    case 0x35: // SYNCHRONIZE CACHE (10) (SCSI 3.51): what the program's device holds goes to its medium
        if (!medium() || !range(command))
        {
            break;
        }

        if (writable)
        {
            wait_for(JOB_FLUSH);
        }
        else
        {
            finish();
        }

        break;

    default:
        fail(ILLEGAL_REQUEST, INVALID_COMMAND);
        break;
    }
}

// A packet where a command block wrapper belongs.
static void command_came(const volatile u8 *from, u32 count)
{
    if (count != COMMAND_BYTES || little32(from) != COMMAND_SIGNATURE || (from[12] & 0x7fu) != 0 || from[13] != 0
        || from[14] == 0 || from[14] > 16u)
    {
        stage = STAGE_BROKEN;
        return;
    }

    u8 command[16];
    u32 bytes = from[14];
    for (u32 i = 0; i < sizeof command; i++)
    {
        command[i] = i < bytes ? from[15u + i] : 0;
    }

    tag = little32(from + 4);
    expected = little32(from + 8);
    to_pc = from[12] >> 7;
    status = PASSED;
    unstored = 0;
    if (command[0] != 0x03)
    {
        sense_key = 0; // kept for the REQUEST SENSE that comes next, no longer
        sense_code = 0;
    }

    execute(command, bytes);
}

// ---- The pipe --------------------------------------------------------------------------------------------------------

// The next packet of the bulk IN endpoint, which is free: chipsharp_usb_class.c's take.
u32 chipsharp_usb_disk_take(volatile u8 *to)
{
    if (stage == STAGE_BROKEN || stall_in)
    {
        stall_in = 0;
        return STALL_NOW;
    }

    if (stage == STAGE_TO_PC)
    {
        u32 count = length - at;
        count = count < PACKET ? count : PACKET;
        copy(to, block + at, count);
        status_went = 0;
        at += count;
        expected -= count; // answer and transfer made sure of expected >= what goes
        if (at == length)
        {
            if (more == 0)
            {
                finish();
            }
            else
            {
                more--;
                lba++;
                wait_for(JOB_READ);
            }
        }

        return count;
    }

    if (stage == STAGE_STATUS)
    {
        put_little32(to, STATUS_SIGNATURE);
        put_little32(to + 4, tag);
        put_little32(to + 8, expected + unstored);
        to[12] = status;
        stage = STAGE_COMMAND;
        status_went = 1;
        return STATUS_BYTES;
    }

    return NO_PACKET;
}

// The PC cleared the IN endpoint's halt while a packet waited there, which is gone: a status goes again, for a PC that
// clears both endpoints after a STALL of one.
void chipsharp_usb_disk_again(void)
{
    if (status_went && stage == STAGE_COMMAND)
    {
        stage = STAGE_STATUS;
    }
}

int chipsharp_usb_disk_room(void)
{
    if (stage == STAGE_BROKEN || stall_out)
    {
        stall_out = 0;
        return ROOM_STALL;
    }

    return stage == STAGE_COMMAND || stage == STAGE_FROM_PC;
}

// A packet of the bulk OUT endpoint: count bytes, at most 64.
void chipsharp_usb_disk_put(const volatile u8 *from, u32 count)
{
    if (stall_out)
    {
        return; // data of a command that has failed since its room was made: the STALL comes next
    }

    if (stage == STAGE_COMMAND)
    {
        command_came(from, count);
    }
    else if (stage == STAGE_FROM_PC)
    {
        if (count != PACKET)
        {
            phase_error();
            return;
        }

        copy(block + at, from, PACKET); // at is a multiple of 64 below 512
        at += PACKET;
        expected -= PACKET;             // of whole blocks, all of them expected (transfer)
        if (at == BLOCK)
        {
            wait_for(JOB_WRITE);
        }
    }
}

// ---- The requests to the interface, and the bus --------------------------------------------------------------------------

// BOT 3.1 and 3.2, each with exactly the fields they say; -1 for a standard request, which the console's code answers.
int chipsharp_usb_disk_setup(const u8 *setup, const u8 **data, u32 *length_to_send)
{
    u32 value = (u32)setup[2] | (u32)setup[3] << 8;
    u32 asked = (u32)setup[6] | (u32)setup[7] << 8;
    if (setup[0] == 0xa1u)
    {
        *data = max_lun;
        *length_to_send = sizeof max_lun;
        return setup[1] == 0xfeu && value == 0 && asked == 1u ? USB_SEND : USB_STALL;
    }

    if (setup[0] == 0x21u)
    {
        if (setup[1] != 0xffu || value != 0 || asked != 0)
        {
            return USB_STALL;
        }

        reset(); // the halts stay, until the PC clears them (BOT 3.1)
        chipsharp_usb_class_ready(PIPE_DISK);
        return USB_STATUS;
    }

    return (setup[0] & 0x60u) == 0 ? -1 : USB_STALL;
}

// SET_CONFIGURATION (on is its value) and a bus reset (0).
void chipsharp_usb_disk_configured(u32 on)
{
    reset();
    sense_key = 0;
    sense_code = 0;
    attention = present;
    configured = (u8)on;
}

// The program ended: its medium goes with it, so that the PC does not wait for a block that never comes.
void chipsharp_usb_disk_release(void)
{
    u32 state = chipsharp_usb_mask();
    present = 0;
    medium_gone();
    if (configured)
    {
        chipsharp_usb_class_ready(PIPE_DISK);
    }

    chipsharp_usb_unmask(state);
}

// ---- The hardware contract's functions (chipsharp_hardware.h, which says what each does; ChipSharp.Library has checked
// the lengths) ---------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_UsbDiskOpen(int count, int may_write)
{
    u32 state = chipsharp_usb_mask();
    medium_gone();
    blocks = (u32)count;
    writable = may_write != 0;
    present = 1;
    attention = 1;
    if (configured)
    {
        chipsharp_usb_class_ready(PIPE_DISK);
    }

    chipsharp_usb_unmask(state);
}

void ChipSharp_Runtime_UsbDiskClose(void)
{
    chipsharp_usb_disk_release();
}

int ChipSharp_Runtime_UsbDiskRequest(void)
{
    u32 state = chipsharp_usb_mask();
    int what = 0;
    if (stage == STAGE_PROGRAM)
    {
        taken = 1;
        what = job;
    }

    chipsharp_usb_unmask(state);
    return what;
}

int ChipSharp_Runtime_UsbDiskBlock(void)
{
    return (int)lba;
}

int ChipSharp_Runtime_UsbDiskTake(u8 *to)
{
    u32 state = chipsharp_usb_mask();
    int has = taken && job == JOB_WRITE;
    if (has)
    {
        copy(to, block, BLOCK);
    }

    chipsharp_usb_unmask(state);
    return has;
}

int ChipSharp_Runtime_UsbDiskGive(const u8 *from)
{
    u32 state = chipsharp_usb_mask();
    int wanted = taken && job == JOB_READ;
    if (wanted)
    {
        copy(block, from, BLOCK);
        taken = 0;
        stage = STAGE_TO_PC;
        at = 0;
        length = BLOCK;
        chipsharp_usb_class_ready(PIPE_DISK);
    }

    chipsharp_usb_unmask(state);
    return wanted;
}

void ChipSharp_Runtime_UsbDiskComplete(int done)
{
    u32 state = chipsharp_usb_mask();
    if (taken)
    {
        taken = 0;
        if (job == JOB_READ)
        {
            fail(MEDIUM_ERROR, READ_ERROR); // the block it gave would have ended the request
        }
        else if (!done)
        {
            unstored = job == JOB_WRITE ? BLOCK : 0;
            fail(MEDIUM_ERROR, WRITE_FAULT);
        }
        else if (job == JOB_WRITE && more != 0)
        {
            more--;
            lba++;
            at = 0;
            stage = STAGE_FROM_PC;
        }
        else
        {
            present = job == JOB_EJECT ? 0 : present;
            finish();
        }

        chipsharp_usb_class_ready(PIPE_DISK);
    }

    chipsharp_usb_unmask(state);
}

int ChipSharp_Runtime_UsbDiskConnected(void)
{
    return configured != 0;
}
