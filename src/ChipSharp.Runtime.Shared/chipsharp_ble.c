// ChipSharp runtime, shared by every runtime with a Bluetooth LE radio: the core of ChipSharp.Hardware's Ble and
// BleSerial, what ChipSharp.Library's ChipRuntime.Ble... functions are on a target whose file says "ble": true. The
// radio itself is a small layer of each runtime's own under it (the port, below): on the PC the stand-in with its
// scripted phone (src/ChipSharp.Runtime.Windows/chipsharp_ble_windows.c); on the nRF52840 Nordic's SoftDevice S140 6.1.1
// (src/ChipSharp.Runtime.Nrf52840/nrf52840_ble.c, in a program linked for it: the beacon and the peripheral); on the
// ESP32-S3 and the ESP32 ESP-IDF's NimBLE host (src/ChipSharp.Runtime.EspIdf/espidf_ble.c, in the ESP-IDF build a program
// that uses Ble is built with: Bluetooth LE step 7). Every port runs this same file, so what the PC's tests show of it
// is what each chip does.
//
// Freestanding: no headers and no C library; no heap (every table below is static, sized here), so a program without a
// heap has it all. A program that never calls Ble or BleSerial links none of it (each function and variable is in a
// section of its own, which the linker drops when nothing uses it).
//
// ---- What it keeps --------------------------------------------------------------------------------------------------
//
//   the GATT table          the program's characteristics (CHIPSHARP_BLE_CHARACTERISTICS of them, 8 unless the runtime
//                           says otherwise), numbered 0, 1, 2 ... in the order Ble.Characteristic added them, each in its
//                           service (the services in the order the program first named them); then, after
//                           BleSerial.Open, the Nordic UART Service's RX and TX
//   each characteristic's   its value (what a phone reads: the last one the program or the phone wrote, at most its
//                           maxLength, at most 20 bytes), the phone's writes that wait for Ble.Read (4 deep: a fifth
//                           drops the oldest; a write of no bytes is not queued), and whether the phone subscribed
//   BleSerial's buffer      256 bytes the phone wrote to RX wait for BleSerial.Read; those that come while it is full
//                           are lost, as on a UART. What the program writes goes out as TX's notifications, 20 bytes each
//   the connection          one phone at a time; a new connection starts with every subscription off, and so does the
//                           next one after a disconnect
//   the advertising data    built here, as the radio sends it (Bluetooth Core Specification v5.4, Vol 3, Part C, 11:
//                           each AD structure is its length, its AD type, its data; Core Specification Supplement v11,
//                           Part A; Assigned Numbers 2.3, "Common Data Types"):
//                             02 01 06            Flags (AD type 0x01, CSS Part A 1.3): LE General Discoverable Mode
//                                                 (bit 1) and BR/EDR Not Supported (bit 2)
//                             n+1 09 <name>       Complete Local Name (0x09, CSS Part A 1.2): the name's UTF-8
//                             d+1 FF <data>       Manufacturer Specific Data (0xFF, CSS Part A 1.4): a beacon's bytes,
//                                                 the company identifier first, low byte first
//                           31 bytes at most (legacy advertising's AdvData, Core v5.4 Vol 6, Part B, 2.3.1.1-2.3.1.4): so
//                           a name has 1 to 26 bytes, and a name and manufacturer data 24 together
//   the messages            what only the runtime can see stops the program with the exception .NET would throw
//                           (chipsharp_fail, each runtime's failures file): a characteristic after the table was built,
//                           a ninth one, a number that is none of the program's characteristics, a value longer than its
//                           maxLength, a beacon that becomes a peripheral and the other way round, Ble.Start and
//                           BleSerial.Open both. ChipSharp.Library checked the names, the UUIDs, access and maxLength
//                           already; they are checked here again only so that no length can overrun a table
//
// The UUIDs come as Bluetooth sends them, the least significant byte first: 2 bytes for one of 4 hex digits ("180F"),
// 16 for one of 32. Two UUIDs are the same when their bytes are ("180f" and "180F" are one service). The Nordic UART
// Service is Nordic's: service 6E400001-B5A3-F393-E0A9-E50E24DCCA9E, RX 6E400002-... (the phone writes it, with or
// without a response), TX 6E400003-... (the chip notifies it) (nRF Connect SDK, "Nordic UART Service (NUS)",
// https://docs.nordicsemi.com/bundle/ncs-latest/page/nrf/libraries/bluetooth/services/nus.html).
//
// ---- The port: what each radio layer gives this core ----------------------------------------------------------------
//
// A port defines these eleven functions; the core calls them from the program's own code, never while it holds the
// lock, and never from an interrupt handler (check refuses the members that wait there). A characteristic is named by
// its index: the program's number (0, 1, ...), or CHIPSHARP_BLE_RX (-1) and CHIPSHARP_BLE_TX (-2) for BleSerial's.
// The bytes the core passes (names, UUIDs, advertising data, values) are lent for the call: a port that needs them
// later copies them (the SoftDevice reads its advertising buffer for as long as it advertises).
//
//   chipsharp_ble_port_begin()            the program's first call of a member of Ble or BleSerial: the port gets
//                                         ready (the PC reads its script here; a chip may start nothing yet)
//   chipsharp_ble_port_poll()             each call that asks without waiting (IsConnected, Read, IsSubscribed;
//                                         BleSerial's Read, ReadByte, Available and Connected), before it answers: the
//                                         port takes in what happened (the PC moves its clock 1 ms and plays the steps
//                                         due; a stack whose events come in their own interrupt or task has nothing to do)
//   chipsharp_ble_port_service(uuid, n)   the GATT table, each time the radio starts as a peripheral (Ble.Start,
//   chipsharp_ble_port_characteristic(    BleSerial.Open, and again after Ble.Stop): each service, then each of its
//       index, uuid, n, access,           characteristics, in order, the Nordic UART Service last; access 1 read, 2 write,
//       max_length)                       4 notify. The table is the same every time (it is fixed once built): a port that
//                                         keeps it while its radio is off adds it once
//   chipsharp_ble_port_advertise(         advertise these bytes (the data above) every 100 ms, connectable or as a
//       connectable, name, name_count,    beacon; the name is also the GAP Device Name a phone reads. The radio comes up
//       data, data_count)                 first when it is off (after the table, for a peripheral). Again: the new bytes
//                                         instead. After a disconnect the port advertises again by itself, as it was
//                                         last told, until chipsharp_ble_port_stop
//   chipsharp_ble_port_value(index,       the value a phone reads from now on (Ble.Write); may come before the radio
//       data, count)                      is up, when a port that keeps values in its stack takes them from the table
//                                         (chipsharp_ble_value) as it adds it
//   chipsharp_ble_port_notify(index,      a notification of these bytes, at most 20, to the connected phone, which
//       data, count)                      subscribed: it waits while the stack's queue is full
//   chipsharp_ble_port_flush()            waits until every notification given is out (BleSerial.Flush)
//   chipsharp_ble_port_stop()             no advertising, no phone, the radio off (Ble.Stop, when it is on)
//   chipsharp_ble_port_lock()             a critical section around the state below, which the radio's events
//   chipsharp_ble_port_unlock()           change from the stack's own context: nothing on the PC; the SoftDevice's SWI2
//                                         priority masked on the nRF52840; a spinlock on the ESP32s
//
// And the port tells the core what the phone did, from its event handlers (each takes the lock itself, waits for
// nothing and allocates nothing), after its stack accepted it (the stack refuses a write to a characteristic without
// Write, or longer than its maxLength, as an ATT error):
//
//   chipsharp_ble_connected()             a phone connected (every subscription starts off)
//   chipsharp_ble_disconnected()          it went (its subscriptions end); the port advertises again
//   chipsharp_ble_subscribed(index, on)   it turned the characteristic's notifications on (1) or off (0)
//   chipsharp_ble_written(index, data,    it wrote these bytes: the value from now on, and one more for Ble.Read; to
//       count)                            RX, bytes for BleSerial.Read
//   chipsharp_ble_value(index, data)      the value a phone reads now, copied to data (room for 20): its length
//   chipsharp_ble_uuid(index, &count)     the characteristic's UUID, count bytes (2 or 16)
//
// How the ports to come map to it: the SoftDevice S140 (nRF52840, steps 3 to 6) enables itself at the first advertise
// (sd_softdevice_enable, sd_ble_enable), adds the table with sd_ble_gatts_service_add and
// sd_ble_gatts_characteristic_add (initial values from chipsharp_ble_value), advertises with
// sd_ble_gap_adv_set_configure and sd_ble_gap_adv_start (again on BLE_GAP_EVT_DISCONNECTED), sets values with
// sd_ble_gatts_value_set, notifies with sd_ble_gatts_hvx, and its SWI2 event pump calls chipsharp_ble_connected,
// _disconnected, _subscribed (a CCCD written) and _written. ESP-IDF's NimBLE (step 7: espidf_ble.c) builds
// ble_gatt_svc_def arrays in static memory from the table, advertises with ble_gap_adv_set_data and ble_gap_adv_start
// (again on BLE_GAP_EVENT_DISCONNECT), answers reads from chipsharp_ble_value in its access callback, notifies with
// ble_gatts_notify_custom, and its GAP and access callbacks, in the host's task, call the same four; its lock is a
// spinlock, as the host's task runs on core 0 and the program's on core 1.

typedef __UINT8_TYPE__ u8;
typedef __INT32_TYPE__ s32;

__attribute__((noreturn)) void chipsharp_fail(const char *message);

// The port's functions (see the top).
void chipsharp_ble_port_begin(void);
void chipsharp_ble_port_poll(void);
void chipsharp_ble_port_service(const u8 *uuid, s32 uuid_count);
void chipsharp_ble_port_characteristic(s32 index, const u8 *uuid, s32 uuid_count, s32 access, s32 max_length);
void chipsharp_ble_port_advertise(s32 connectable, const u8 *name, s32 name_count, const u8 *data, s32 data_count);
void chipsharp_ble_port_value(s32 index, const u8 *data, s32 count);
void chipsharp_ble_port_notify(s32 index, const u8 *data, s32 count);
void chipsharp_ble_port_flush(void);
void chipsharp_ble_port_stop(void);
void chipsharp_ble_port_lock(void);
void chipsharp_ble_port_unlock(void);

// The program's own characteristics: the radio's table holds this many (BleSerial's RX and TX are besides them).
#ifndef CHIPSHARP_BLE_CHARACTERISTICS
#define CHIPSHARP_BLE_CHARACTERISTICS 8
#endif

#define CHIPSHARP_BLE_RX (-1)
#define CHIPSHARP_BLE_TX (-2)

#define ACCESS_READ 1
#define ACCESS_WRITE 2
#define ACCESS_NOTIFY 4

#define NAME_BYTES 26        // an advertisement's 31, less the flags (3) and the name's header (2)
#define ADVERTISED_BYTES 24  // a name and manufacturer data together: 31, less the flags and two headers
#define ADVERTISING_BYTES 31 // legacy advertising data
#define VALUE_BYTES 20       // one packet of the default ATT_MTU (23) less ATT's header (3)
#define QUEUE_DEPTH 4        // the phone's writes that wait for Ble.Read, in each characteristic
#define SERIAL_BYTES 256u    // the bytes that wait for BleSerial.Read

#define ROLE_NONE 0
#define ROLE_BEACON 1
#define ROLE_PERIPHERAL 2

typedef struct
{
    u8 count;
    u8 bytes[VALUE_BYTES];
} value;

typedef struct
{
    u8 uuid[16];
    u8 uuid_count;
    u8 service;              // in services[], or SERIAL_SERVICE
    u8 access;
    u8 max_length;
    u8 subscribed;           // the connected phone has its notifications on
    value current;           // what a phone reads
    value queue[QUEUE_DEPTH];
    u8 queue_first;
    u8 queue_count;
} characteristic;

typedef struct
{
    u8 uuid[16];
    u8 uuid_count;
} service;

// The Nordic UART Service, the least significant byte first: 6E40000x-B5A3-F393-E0A9-E50E24DCCA9E, x = 1 the service,
// 2 RX, 3 TX (its byte 12).
static const u8 serial_uuid[16] = { 0x9E, 0xCA, 0xDC, 0x24, 0x0E, 0xE5, 0xA9, 0xE0, 0x93, 0xF3, 0xA3, 0xB5, 0x01, 0x00,
                                    0x40, 0x6E };
#define SERIAL_SERVICE 0xFFu

// The program's characteristics, then RX and TX.
static characteristic table[CHIPSHARP_BLE_CHARACTERISTICS + 2];
static s32 table_count;
static service services[CHIPSHARP_BLE_CHARACTERISTICS];
static s32 service_count;

static u8 begun;             // the port began
static u8 role;              // what the program made itself, for good: none yet, a beacon, a peripheral
static u8 serial;            // BleSerial.Open made it a peripheral: the Nordic UART Service is in its table
static u8 radio_on;          // advertising, or a phone connected; off before the first start and after Ble.Stop
static u8 connected;         // a phone is connected

static u8 serial_bytes[SERIAL_BYTES];
static unsigned int serial_first;
static unsigned int serial_count;

// ---- The messages ---------------------------------------------------------------------------------------------------

#define MESSAGE_SIZE 300u

typedef struct
{
    char text[MESSAGE_SIZE + 1];
    unsigned int count;
} message;

static void put(message *m, const char *text)
{
    while (*text != 0 && m->count < MESSAGE_SIZE)
    {
        m->text[m->count++] = *text++;
    }
}

static void put_int(message *m, s32 number)
{
    char digits[12];
    unsigned int magnitude = number < 0 ? 0u - (unsigned int)number : (unsigned int)number;
    int n = 0;
    do
    {
        digits[n++] = (char)('0' + magnitude % 10u);
        magnitude /= 10u;
    } while (magnitude != 0);

    if (number < 0)
    {
        put(m, "-");
    }

    while (n > 0)
    {
        char digit[2] = { digits[--n], 0 };
        put(m, digit);
    }
}

__attribute__((noreturn)) static void stop(message *m)
{
    m->text[m->count] = 0;
    chipsharp_fail(m->text);
}

// "System.<exception>: <text>" with nothing after it.
__attribute__((noreturn)) static void fail(const char *text)
{
    message m;
    m.count = 0;
    put(&m, text);
    stop(&m);
}

// An ArgumentOutOfRangeException's message with its parameter and the value, as ChipSharp.Library's Runtime.ThrowValue
// writes it.
__attribute__((noreturn)) static void fail_value(const char *text, const char *parameter, s32 actual)
{
    message m;
    m.count = 0;
    put(&m, "System.ArgumentOutOfRangeException: ");
    put(&m, text);
    put(&m, " (Parameter '");
    put(&m, parameter);
    put(&m, "')\r\nActual value was ");
    put_int(&m, actual);
    put(&m, ".");
    stop(&m);
}

#define BAD_NAME "System.ArgumentException: A Bluetooth LE name has 1 to 26 bytes of UTF-8: an advertisement holds 31, " \
    "less 3 for its flags and 2 for the name's header. (Parameter 'name')"
#define PERIPHERAL_ALREADY(member) "System.InvalidOperationException: " member " makes the program a beacon, and it is " \
    "a peripheral already (Ble.Start or BleSerial.Open): a program is one or the other."
#define BEACON_ALREADY(member) "System.InvalidOperationException: " member " makes the program a peripheral, and it is " \
    "a beacon already (Ble.Advertise): a program is one or the other."
#define BOTH_STARTS(member, first) "System.InvalidOperationException: " member " starts the radio as " first " does, " \
    "and " first " came first: a program calls one of them (BleSerial.Open keeps the characteristics added before it)."

static void check_name(const u8 *name, s32 count)
{
    if (name == 0 || count < 1 || count > NAME_BYTES)
    {
        fail(BAD_NAME);
    }
}

static void check_uuid(const u8 *uuid, s32 count, const char *parameter)
{
    if (uuid == 0 || (count != 2 && count != 16))
    {
        message m;
        m.count = 0;
        put(&m, "System.ArgumentException: A Bluetooth LE UUID is 4 hex digits (\"180F\") or 32 in the form 8-4-4-4-12 "
                "(\"6E400001-B5A3-F393-E0A9-E50E24DCCA9E\"). (Parameter '");
        put(&m, parameter);
        put(&m, "')");
        stop(&m);
    }
}

// The program's characteristic number index, or the program stops (ArgumentOutOfRangeException).
static characteristic *program_characteristic(s32 index)
{
    if (index >= 0 && index < table_count)
    {
        return &table[index];
    }

    if (table_count == 0)
    {
        fail_value("The program has no characteristics: Ble.Characteristic adds them, numbered from 0.", "characteristic",
                   index);
    }

    message m;
    m.count = 0;
    put(&m, "System.ArgumentOutOfRangeException: The program's characteristics are numbered 0 to ");
    put_int(&m, table_count - 1);
    put(&m, ", as Ble.Characteristic returned them. (Parameter 'characteristic')\r\nActual value was ");
    put_int(&m, index);
    put(&m, ".");
    stop(&m);
}

// ---- The table ------------------------------------------------------------------------------------------------------

static int same_uuid(const u8 *a, s32 a_count, const u8 *b, s32 b_count)
{
    if (a_count != b_count)
    {
        return 0;
    }

    for (s32 i = 0; i < a_count; i++)
    {
        if (a[i] != b[i])
        {
            return 0;
        }
    }

    return 1;
}

static void copy(u8 *to, const u8 *from, s32 count)
{
    for (s32 i = 0; i < count; i++)
    {
        to[i] = from[i];
    }
}

// The characteristic of an index the port names (the program's, RX or TX), or 0 for none.
static characteristic *entry(s32 index)
{
    if (index >= 0 && index < table_count)
    {
        return &table[index];
    }

    if (serial && index == CHIPSHARP_BLE_RX)
    {
        return &table[CHIPSHARP_BLE_CHARACTERISTICS];
    }

    if (serial && index == CHIPSHARP_BLE_TX)
    {
        return &table[CHIPSHARP_BLE_CHARACTERISTICS + 1];
    }

    return 0;
}

static void unsubscribe_all(void)
{
    for (s32 i = 0; i < CHIPSHARP_BLE_CHARACTERISTICS + 2; i++)
    {
        table[i].subscribed = 0;
    }
}

// The advertising data of a name and (data_count > 0) manufacturer data, into data: its length.
static s32 advertising(const u8 *name, s32 name_count, const u8 *data, s32 data_count, u8 *bytes)
{
    s32 n = 0;
    bytes[n++] = 0x02;
    bytes[n++] = 0x01;
    bytes[n++] = 0x06;
    bytes[n++] = (u8)(name_count + 1);
    bytes[n++] = 0x09;
    copy(bytes + n, name, name_count);
    n += name_count;
    if (data_count > 0)
    {
        bytes[n++] = (u8)(data_count + 1);
        bytes[n++] = 0xFF;
        copy(bytes + n, data, data_count);
        n += data_count;
    }

    return n;
}

// Brings the radio up as a peripheral: the table to the port, then the name advertised, connectable.
static void start(const u8 *name, s32 name_count)
{
    u8 bytes[ADVERTISING_BYTES];
    s32 count = advertising(name, name_count, 0, 0, bytes);
    chipsharp_ble_port_lock();
    radio_on = 1;
    connected = 0;
    unsubscribe_all();
    chipsharp_ble_port_unlock();
    for (s32 s = 0; s < service_count; s++)
    {
        chipsharp_ble_port_service(services[s].uuid, services[s].uuid_count);
        for (s32 i = 0; i < table_count; i++)
        {
            if (table[i].service == s)
            {
                chipsharp_ble_port_characteristic(i, table[i].uuid, table[i].uuid_count, table[i].access,
                                                  table[i].max_length);
            }
        }
    }

    if (serial)
    {
        const characteristic *rx = &table[CHIPSHARP_BLE_CHARACTERISTICS];
        const characteristic *tx = &table[CHIPSHARP_BLE_CHARACTERISTICS + 1];
        chipsharp_ble_port_service(serial_uuid, 16);
        chipsharp_ble_port_characteristic(CHIPSHARP_BLE_RX, rx->uuid, 16, rx->access, rx->max_length);
        chipsharp_ble_port_characteristic(CHIPSHARP_BLE_TX, tx->uuid, 16, tx->access, tx->max_length);
    }

    chipsharp_ble_port_advertise(1, name, name_count, bytes, count);
}

static void begin(void)
{
    if (!begun)
    {
        begun = 1;
        chipsharp_ble_port_begin();
    }
}

// ---- Ble ------------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_BleAdvertise(const u8 *name, s32 name_count, const u8 *data, s32 data_count)
{
    begin();
    check_name(name, name_count);
    if (data_count != 0 && (data == 0 || data_count < 2 || name_count + data_count > ADVERTISED_BYTES))
    {
        fail("System.ArgumentException: A Bluetooth LE name and its manufacturer data have at most 24 bytes together: an "
             "advertisement holds 31, less 3 for its flags and 2 for each one's header. (Parameter 'manufacturerData')");
    }

    if (role == ROLE_PERIPHERAL)
    {
        fail(PERIPHERAL_ALREADY("Ble.Advertise"));
    }

    u8 bytes[ADVERTISING_BYTES];
    s32 count = advertising(name, name_count, data, data_count, bytes);
    role = ROLE_BEACON;
    radio_on = 1;
    chipsharp_ble_port_advertise(0, name, name_count, bytes, count);
}

s32 ChipSharp_Runtime_BleCharacteristic(const u8 *service_uuid, s32 service_uuid_count, const u8 *uuid, s32 uuid_count,
                                        s32 access, s32 max_length)
{
    begin();
    check_uuid(service_uuid, service_uuid_count, "service");
    check_uuid(uuid, uuid_count, "uuid");
    if (access < 1 || access > (ACCESS_READ | ACCESS_WRITE | ACCESS_NOTIFY))
    {
        fail_value("A characteristic's access is BleAccess.Read, Write or Notify, or several of them combined with |.",
                   "access", access);
    }

    if (max_length < 1 || max_length > VALUE_BYTES)
    {
        fail_value("A characteristic's maxLength is 1 to 20 bytes: one packet of the default MTU (23) less the 3 of its "
                   "header.", "maxLength", max_length);
    }

    if (role == ROLE_PERIPHERAL)
    {
        fail("System.InvalidOperationException: Ble.Characteristic comes before Ble.Start and BleSerial.Open: they "
             "build the GATT table, which then stays as it is.");
    }

    if (table_count == CHIPSHARP_BLE_CHARACTERISTICS)
    {
        s32 next = CHIPSHARP_BLE_CHARACTERISTICS + 1;
        s32 tens = next % 100;
        message m;
        m.count = 0;
        put(&m, "System.InvalidOperationException: The radio's GATT table holds ");
        put_int(&m, CHIPSHARP_BLE_CHARACTERISTICS);
        put(&m, " characteristics, and this would be the ");
        put_int(&m, next);
        put(&m, tens >= 11 && tens <= 13 ? "th." : next % 10 == 1 ? "st." : next % 10 == 2 ? "nd." : next % 10 == 3 ? "rd." : "th.");
        stop(&m);
    }

    s32 s = 0;
    while (s < service_count && !same_uuid(services[s].uuid, services[s].uuid_count, service_uuid, service_uuid_count))
    {
        s++;
    }

    if (s == service_count)
    {
        copy(services[s].uuid, service_uuid, service_uuid_count);
        services[s].uuid_count = (u8)service_uuid_count;
        service_count++;
    }

    characteristic *c = &table[table_count];
    copy(c->uuid, uuid, uuid_count);
    c->uuid_count = (u8)uuid_count;
    c->service = (u8)s;
    c->access = (u8)access;
    c->max_length = (u8)max_length;
    return table_count++;
}

void ChipSharp_Runtime_BleStart(const u8 *name, s32 name_count)
{
    begin();
    check_name(name, name_count);
    if (role == ROLE_BEACON)
    {
        fail(BEACON_ALREADY("Ble.Start"));
    }

    if (role == ROLE_PERIPHERAL && serial)
    {
        fail(BOTH_STARTS("Ble.Start", "BleSerial.Open"));
    }

    if (role == ROLE_PERIPHERAL && radio_on)
    {
        return;
    }

    role = ROLE_PERIPHERAL;
    start(name, name_count);
}

void ChipSharp_Runtime_BleStop(void)
{
    begin();
    if (!radio_on)
    {
        return;
    }

    chipsharp_ble_port_lock();
    radio_on = 0;
    connected = 0;
    unsubscribe_all();
    chipsharp_ble_port_unlock();
    chipsharp_ble_port_stop();
}

s32 ChipSharp_Runtime_BleConnected(void)
{
    begin();
    chipsharp_ble_port_poll();
    chipsharp_ble_port_lock();
    s32 result = connected;
    chipsharp_ble_port_unlock();
    return result;
}

void ChipSharp_Runtime_BleWrite(s32 index, const u8 *data, s32 count)
{
    begin();
    characteristic *c = program_characteristic(index);
    if (count < 0 || count > c->max_length)
    {
        message m;
        m.count = 0;
        put(&m, "System.ArgumentException: Characteristic ");
        put_int(&m, index);
        put(&m, " takes at most ");
        put_int(&m, c->max_length);
        put(&m, " bytes (its maxLength), and the value has ");
        put_int(&m, count);
        put(&m, ". (Parameter 'value')");
        stop(&m);
    }

    chipsharp_ble_port_lock();
    copy(c->current.bytes, data, count);
    c->current.count = (u8)count;
    s32 notify = connected && c->subscribed;
    chipsharp_ble_port_unlock();
    chipsharp_ble_port_value(index, data, count);
    if (notify)
    {
        chipsharp_ble_port_notify(index, data, count);
    }
}

// The oldest of the phone's writes, as many of its bytes as the buffer holds: how many it copied, as Stream.Read returns
// the bytes it put in a span (a write is one value, so the bytes past the buffer go with it); 0 when none waits, and for
// a buffer of no bytes, which takes nothing.
s32 ChipSharp_Runtime_BleRead(s32 index, u8 *data, s32 count)
{
    begin();
    characteristic *c = program_characteristic(index);
    chipsharp_ble_port_poll();
    if (count <= 0)
    {
        return 0;
    }

    chipsharp_ble_port_lock();
    s32 copied = 0;
    if (c->queue_count != 0)
    {
        const value *oldest = &c->queue[c->queue_first];
        copied = oldest->count < count ? oldest->count : count;
        copy(data, oldest->bytes, copied);
        c->queue_first = (u8)((c->queue_first + 1) % QUEUE_DEPTH);
        c->queue_count--;
    }

    chipsharp_ble_port_unlock();
    return copied;
}

s32 ChipSharp_Runtime_BleSubscribed(s32 index)
{
    begin();
    characteristic *c = program_characteristic(index);
    chipsharp_ble_port_poll();
    chipsharp_ble_port_lock();
    s32 result = connected && c->subscribed;
    chipsharp_ble_port_unlock();
    return result;
}

// ---- BleSerial ------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_BleSerialOpen(const u8 *name, s32 name_count)
{
    begin();
    check_name(name, name_count);
    if (role == ROLE_BEACON)
    {
        fail(BEACON_ALREADY("BleSerial.Open"));
    }

    if (role == ROLE_PERIPHERAL && !serial)
    {
        fail(BOTH_STARTS("BleSerial.Open", "Ble.Start"));
    }

    if (role == ROLE_PERIPHERAL && radio_on)
    {
        return;
    }

    characteristic *rx = &table[CHIPSHARP_BLE_CHARACTERISTICS];
    characteristic *tx = &table[CHIPSHARP_BLE_CHARACTERISTICS + 1];
    copy(rx->uuid, serial_uuid, 16);
    rx->uuid[12] = 0x02;
    rx->uuid_count = 16;
    rx->service = SERIAL_SERVICE;
    rx->access = ACCESS_WRITE;
    rx->max_length = VALUE_BYTES;
    copy(tx->uuid, serial_uuid, 16);
    tx->uuid[12] = 0x03;
    tx->uuid_count = 16;
    tx->service = SERIAL_SERVICE;
    tx->access = ACCESS_NOTIFY;
    tx->max_length = VALUE_BYTES;
    role = ROLE_PERIPHERAL;
    serial = 1;
    start(name, name_count);
}

void ChipSharp_Runtime_BleSerialWrite(const u8 *data, s32 count)
{
    begin();
    const characteristic *tx = &table[CHIPSHARP_BLE_CHARACTERISTICS + 1];
    for (s32 sent = 0; sent < count;)
    {
        chipsharp_ble_port_lock();
        s32 open = serial && connected && tx->subscribed;
        chipsharp_ble_port_unlock();
        if (!open)
        {
            return; // no phone that listens: the rest is dropped
        }

        s32 piece = count - sent < VALUE_BYTES ? count - sent : VALUE_BYTES;
        chipsharp_ble_port_notify(CHIPSHARP_BLE_TX, data + sent, piece);
        sent += piece;
    }
}

s32 ChipSharp_Runtime_BleSerialRead(u8 *data, s32 count)
{
    begin();
    chipsharp_ble_port_poll();
    chipsharp_ble_port_lock();
    s32 moved = 0;
    while (moved < count && serial_count != 0)
    {
        data[moved++] = serial_bytes[serial_first];
        serial_first = (serial_first + 1u) % SERIAL_BYTES;
        serial_count--;
    }

    chipsharp_ble_port_unlock();
    return moved;
}

s32 ChipSharp_Runtime_BleSerialAvailable(void)
{
    begin();
    chipsharp_ble_port_poll();
    chipsharp_ble_port_lock();
    s32 result = (s32)serial_count;
    chipsharp_ble_port_unlock();
    return result;
}

void ChipSharp_Runtime_BleSerialFlush(void)
{
    begin();
    chipsharp_ble_port_lock();
    s32 open = serial && connected;
    chipsharp_ble_port_unlock();
    if (open)
    {
        chipsharp_ble_port_flush();
    }
}

s32 ChipSharp_Runtime_BleSerialConnected(void)
{
    begin();
    chipsharp_ble_port_poll();
    chipsharp_ble_port_lock();
    s32 result = serial && connected && table[CHIPSHARP_BLE_CHARACTERISTICS + 1].subscribed;
    chipsharp_ble_port_unlock();
    return result;
}

// ---- What the port tells the core -----------------------------------------------------------------------------------

void chipsharp_ble_connected(void)
{
    chipsharp_ble_port_lock();
    if (radio_on && role == ROLE_PERIPHERAL)
    {
        connected = 1;
        unsubscribe_all();
    }

    chipsharp_ble_port_unlock();
}

void chipsharp_ble_disconnected(void)
{
    chipsharp_ble_port_lock();
    connected = 0;
    unsubscribe_all();
    chipsharp_ble_port_unlock();
}

void chipsharp_ble_subscribed(s32 index, s32 on)
{
    chipsharp_ble_port_lock();
    characteristic *c = entry(index);
    if (c != 0 && connected && (c->access & ACCESS_NOTIFY) != 0)
    {
        c->subscribed = on != 0;
    }

    chipsharp_ble_port_unlock();
}

void chipsharp_ble_written(s32 index, const u8 *data, s32 count)
{
    chipsharp_ble_port_lock();
    characteristic *c = entry(index);
    if (index == CHIPSHARP_BLE_RX && c != 0)
    {
        for (s32 i = 0; i < count && serial_count < SERIAL_BYTES; i++)
        {
            serial_bytes[(serial_first + serial_count) % SERIAL_BYTES] = data[i];
            serial_count++;
        }
    }
    else if (index >= 0 && c != 0 && (c->access & ACCESS_WRITE) != 0 && count >= 0 && count <= c->max_length)
    {
        copy(c->current.bytes, data, count);
        c->current.count = (u8)count;
        if (count > 0)
        {
            if (c->queue_count == QUEUE_DEPTH)
            {
                // full: the oldest goes
                c->queue_first = (u8)((c->queue_first + 1) % QUEUE_DEPTH);
                c->queue_count--;
            }

            value *newest = &c->queue[(c->queue_first + c->queue_count) % QUEUE_DEPTH];
            copy(newest->bytes, data, count);
            newest->count = (u8)count;
            c->queue_count++;
        }
    }

    chipsharp_ble_port_unlock();
}

s32 chipsharp_ble_value(s32 index, u8 *data)
{
    chipsharp_ble_port_lock();
    const characteristic *c = entry(index);
    s32 count = c != 0 ? c->current.count : 0;
    if (c != 0)
    {
        copy(data, c->current.bytes, count);
    }

    chipsharp_ble_port_unlock();
    return count;
}

const u8 *chipsharp_ble_uuid(s32 index, s32 *count)
{
    const characteristic *c = entry(index);
    *count = c != 0 ? c->uuid_count : 0;
    return c != 0 ? c->uuid : 0;
}
